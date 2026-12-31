using Loc=TogetherNotice.LocalText;
using System;
using System.IO;
using System.Linq;

namespace TaoyuanTogether
{
    internal sealed partial class Board
    {
        void PacketTo(Member who,Action action,System.Action<BinaryWriter> body){
            void Write(BinaryWriter w){w.Write((byte)action);body(w);}
            if(room.Client)room.Send(Op.Market,Write);
            else room.SendTo(who,Op.Market,Write);
        }
        bool Permit(Member m)=>Available&&m!=null&&m.Ready&&m.Can(Rights.Transfer);
        internal bool Publish(int kind,int n,int slot,int item,int amount){
            var m=room.Self;
            if(!room.Online||!Permit(m)){room.Note(Loc.T("需房主开放「传物与市场」。","Ask the host for Trade & market."));return false;}
            if(!Parcels.HasTradeSlot()){room.Note(Parcels.FullBag);return false;}
            if(Posting){room.Note(Loc.T("正在核对上一笔发布。","Checking the previous post."));return false;}
            if(!BarterGoods.Allows(item)||!Shape(kind,n,item,amount)||!room.Gifts.HasRewardSlot(slot,item,amount)){
                room.Note(Loc.T("只能选择背包里的普通可交易物品，关键道具不能作奖励。","Choose an ordinary tradable item. No key items."));return false;
            }
            if(!room.Gifts.CanSettle){room.Note(Loc.T("请在能保存时操作。房主需回到农场。","Wait until saving is safe and the host is at the farm."));return false;}
            var intent=new Request(Guid.NewGuid(),kind,n,slot,item,amount,Session.Now+18);
            draft=intent;
            if(room.Host)return Reserve(m,intent);
            PacketTo(null,Action.Post,w=>{w.Write(intent.Id.ToByteArray());WriteOffer(w,kind,n,slot,item,amount);});
            room.Note(Loc.T("已提交订单，等待奖励入库。","Job submitted. Checking reward."));return true;
        }
        static void WriteOffer(BinaryWriter w,int k,int n,int slot,int item,int amount){
            w.Write((byte)k);w.Write((byte)n);w.Write((ushort)slot);w.Write(item);w.Write((byte)amount);
        }
        static Request ReadOffer(BinaryReader r,Guid token){
            var req=new Request(token,r.ReadByte(),r.ReadByte(),r.ReadUInt16(),r.ReadInt32(),r.ReadByte(),0);r.End();return req;
        }
        bool Reserve(Member sender,Request request){
            bool Bad(string why){
                if(sender==room.Self)draft=null;
                else PacketTo(sender,Action.Declined,w=>w.Write(request.Id.ToByteArray()));
                room.Notice(sender,why);return false;
            }
            if(!Permit(sender))return Bad(Loc.T("发布需要传物与市场权限。","You need Trade & market access."));
            if(!BarterGoods.Allows(request.Item)||!Shape(request.Kind,request.Needed,request.Item,request.Amount)||request.Slot<0||request.Slot>=512||
                request.Id==Guid.Empty)return Bad(Loc.T("发布失败。关键、特殊和未收录的物品不能作奖励。","Key, special and unlisted items cannot be rewards."));
            if(orders.Count>=Capacity)return Bad(Loc.T("市场已有 24 笔订单，请先处理已有订单。","Board full. Finish one of the 24 jobs first."));
            if(orders.Any(x=>x.Token==request.Id||x.Id==request.Id||x.Payment==request.Id||!x.Paid&&x.Publisher==sender.Key))
                return Bad(Loc.T("已有订单正在核对。","A job is being verified."));
            var o=new Listing{Id=Guid.NewGuid(),Token=request.Id,Payment=Guid.NewGuid(),Version=1,Publisher=sender.Key,
                Name=sender.Name,Slot=request.Slot,Kind=request.Kind,Required=request.Needed,Item=request.Item,Amount=request.Amount};
            orders.Add(o);
            if(!Store()){orders.Remove(o);return Bad(Loc.T("订单未保存，未扣除物品。","Job not saved. No items spent."));}
            AskDebit(sender,o);return sender!=room.Self||o.Paid&&Available;
        }
        void AskDebit(Member sender,Listing o){
            if(sender==room.Self){
                ReceiveDeposit(sender,o.Id,Deposit(o.Id,o.Token,o.Kind,o.Required,o.Slot,o.Item,o.Amount));return;
            }
            PacketTo(sender,Action.Debit,w=>{
                w.Write(o.Id.ToByteArray());w.Write(o.Token.ToByteArray());WriteOffer(w,o.Kind,o.Required,o.Slot,o.Item,o.Amount);
            });
        }
        bool Deposit(Guid id,Guid token,int kind,int required,int slot,int item,int amount){
            if(!Shape(kind,required,item,amount)||id==Guid.Empty)return false;
            if(room.Gifts.MarketReceipt(id,item,amount,false))return true;
            var req=draft;
            if(req==null||req.Id!=token)return false;
            draft=null;
            if(req.Expiry<Session.Now||req.Kind!=kind||req.Needed!=required||req.Slot!=slot||
               req.Item!=item||req.Amount!=amount||!Permit(room.Self))return false;
            return room.Gifts.MarketMove(id,item,amount,false,slot);
        }
        void ReceiveDeposit(Member sender,Guid id,bool paid){
            var o=orders.Find(x=>x.Id==id);
            if(o==null||o.Paid||o.Publisher!=sender.Key||!Shape(o.Kind,o.Required,o.Item,o.Amount))return;
            if(!paid){
                orders.Remove(o);if(Persist())room.Notice(sender,Loc.T("奖励未入库，发布已取消。请检查背包和保存状态。","Reward not reserved. Check your bag and save."));return;
            }
            o.Paid=true;
            if(MarketGoods.OldBait(o.Item))o.Refund=true;
            if(Persist())room.Notice(sender,Loc.T("已发布","Posted ")+o.Summary+Loc.T("，奖励已托管。",". Reward held.")+(sender==room.Self?Loc.T("下次请读最新农场档。","Load the latest farm save next time."):""));
        }
        internal bool Act(Card card,Action action){
            if(!room.Online||!Available||card==null)return false;
            if(action==Action.Claim||action==Action.Cancel){
                if(action==Action.Claim&&!card.Due||action==Action.Cancel&&!card.Owner)return false;
                if(action==Action.Claim&&(!room.Gifts.CanSettle||!Parcels.HasTradeSlot())){
                    room.Note(Loc.T("请先腾出背包空位，在能保存时领取。房主需回到农场。","Free bag space and wait for a safe save with host on farm."));return false;
                }
                claiming=card.Id;claimExpires=Session.Now+18;
            }
            if(room.Host)return Execute(room.Self,action,card.Id,card.Version);
            PacketTo(null,action,w=>{w.Write(card.Id.ToByteArray());w.Write(card.Version);});return true;
        }
        bool Execute(Member m,Action act,Guid id,int version){
            bool Fail(string text){room.Notice(m,text);return false;}
            if(!Available||!m.Ready)return false;
            var o=orders.Find(x=>x.Id==id&&x.Paid);
            if(o==null||o.Version!=version)return Fail(Loc.T("订单状态已变化，请重新查看。","Job changed. Check the board again."));
            if(!Shape(o.Kind,o.Required,o.Item,o.Amount))return Fail(Loc.T("奖励不符合规则，已暂停结算。","Invalid reward. Payout paused."));
            if(act==Action.Claim){
                if(o.Due!=m.Key||!o.Refund&&!Permit(m))return Fail(Loc.T("尚未完成，或缺少领取权限。","Job unfinished or permission missing."));
                Pay(m,o);return true;
            }
            if(o.Done||o.Refund)return Fail(Loc.T("订单已锁定，只能由收款人领取。","Only the recipient can claim this reward."));
            string tip;
            switch(act){
                case Action.Take:
                    if(m.Key==o.Publisher)return Fail(Loc.T("不能接自己发布的订单。","You cannot take your own job."));
                    if(!m.Can(Needed(o.Kind)))return Fail(Loc.T("需要传物与市场权限，以及对应的农事权限。","You need trade and relevant farm permissions."));
                    if(o.Assigned||o.Excluded.Contains(m.Key))return Fail(Loc.T("此单已被接走或发布者已撤回你的接单。","Job taken or your assignment was revoked."));
                    if(orders.Any(v=>v.Worker==m.Key))return Fail(Loc.T("每人同时只能接一单，请先完成并领取，或放弃当前订单。","Finish and claim or quit your current job first."));
                    o.Worker=m.Key;o.TakenBy=m.Name;tip=Loc.T("已接单。到房主农场","Accepted. On the host's farm, ")+o.Summary+"。";break;
                case Action.Revoke:
                case Action.GiveUp:
                    if(!o.Assigned||m.Key!=(act==Action.Revoke?o.Publisher:o.Worker))return Fail(Loc.T("无法撤回这份接单。","Cannot revoke this assignment."));
                    if(act==Action.Revoke){
                        if(o.Excluded.Count>=2048)return Fail(Loc.T("请先重新开放此单。","Reopen this job first."));
                        o.Excluded.Add(o.Worker);
                    }
                    o.Worker=o.TakenBy="";o.Plots.Clear();
                    tip=act==Action.Revoke?Loc.T("接单已撤回。原接单人暂不能抢回，其他人可以接单。","Reopened. The previous worker must wait for approval."):Loc.T("已放弃，订单重新开放。","Job released. Others can take it.");break;
                case Action.Reset:
                    if(m.Key!=o.Publisher||o.Assigned||o.Excluded.Count==0)return false;
                    o.Excluded.Clear();tip=Loc.T("已允许被撤回的玩家重新接单。","Previous worker allowed again.");break;
                case Action.Cancel:
                    if(m.Key!=o.Publisher||o.Assigned)return Fail(Loc.T("请先撤回现有接单。","Revoke the assignment first."));
                    o.Refund=true;tip=Loc.T("已撤单，奖励退回给发布者。","Job canceled. Reward returned to poster.");break;
                default:return false;
            }
            o.Version++;
            if(!Persist())return false;
            room.Notice(m,tip);
            if(o.Refund)Pay(m,o);
            return true;
        }
        void Pay(Member who,Listing o){
            if(o.Due!=who.Key||!MarketGoods.Settlement(o.Item,o.Amount))return;
            if(who==room.Self){Paid(who,o.Id,o.Payment,ReceivePay(o.Id,o.Payment,o.Item,o.Amount,o.Refund));return;}
            PacketTo(who,Action.Credit,w=>{
                w.Write(o.Id.ToByteArray());w.Write(o.Payment.ToByteArray());w.Write(o.Item);w.Write((byte)o.Amount);w.Write(o.Refund);
            });
        }
        bool ReceivePay(Guid id,Guid payment,int item,int amount,bool refund){
            if(!MarketGoods.Settlement(item,amount)||payment==Guid.Empty||id==Guid.Empty)return false;
            if(room.Gifts.MarketReceipt(payment,item,amount,true))return true;
            var v=Cards.FirstOrDefault(c=>c.Id==id);
            if(v==null||!v.Due||v.Refund!=refund||v.Item!=item||v.Amount!=amount||
               !v.Refund&&!Permit(room.Self)||claiming!=id||claimExpires<Session.Now)return false;
            claiming=Guid.Empty;
            return room.Gifts.MarketMove(payment,item,amount,true);
        }
        void Paid(Member m,Guid id,Guid payment,bool ok){
            var o=orders.Find(v=>v.Id==id);
            if(o==null||!o.Paid||o.Due!=m.Key||o.Payment!=payment)return;
            if(!ok){room.Notice(m,Loc.T("奖励仍保留在市场。请在背包有空位且能够保存时领取。","Reward held. Free a bag slot and claim when safe."));return;}
            orders.Remove(o);
            if(Persist())room.Notice(m,(o.Refund?Loc.T("已退回 ","Refunded "):Loc.T("领取成功 ","Claimed "))+Parcels.Title(o.Item)+" × "+o.Amount+(m==room.Self?Loc.T("，已另存农场。",". New farm save created."):"。"));
        }
    }
}
