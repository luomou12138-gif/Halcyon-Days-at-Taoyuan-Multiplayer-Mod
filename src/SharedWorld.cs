using Loc=TogetherNotice.LocalText;
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Collections.Generic;
using System.Security.Cryptography;
using X.Inventory;
using UnityEngine;

namespace TaoyuanTogether
{
    // Only an explicitly requested action may change an inventory. The host owns the
    // ground, furniture and storage. Visitors own their own backpack and local receipt.
    internal sealed partial class SharedWorld
    {
        internal enum ActionKind:byte {Inspect,Pick,Place,Deposit,Take}
        internal sealed class ActionData
        {
            public Guid Id{get;set;}=Guid.NewGuid();
            public ActionKind Kind{get;set;}
            public int Item{get;set;}
            public int Amount{get;set;}
            public int Token{get;set;}
            public int Container{get;set;}
            public int Slot{get;set;}=-1;
            public int Revision{get;set;}
            public short X{get;set;}
            public short Y{get;set;}
            public byte Map{get;set;}
            public byte Rotate{get;set;}
            internal bool Outgoing=>Kind==ActionKind.Place||Kind==ActionKind.Deposit;
            internal Rights Permission=>Kind switch{
                ActionKind.Pick=>Rights.Pick,ActionKind.Place=>Rights.Place,ActionKind.Deposit=>Rights.ViewBox|Rights.Deposit,
                ActionKind.Take=>Rights.ViewBox|Rights.Take,_=>Rights.ViewBox
            };
            internal void Write(BinaryWriter w)
            {
                w.Write(Id.ToByteArray());w.Write((byte)Kind);w.Write(Map);w.Write(X);w.Write(Y);
                w.Write(Item);w.Write((byte)Amount);w.Write(Slot);w.Write(Container);w.Write(Token);w.Write(Rotate);w.Write(Revision);
            }
            internal static ActionData Read(BinaryReader r)
            {
                var a=new ActionData{Id=new Guid(r.Exact(16)),Kind=(ActionKind)r.ReadByte(),Map=r.ReadByte(),X=r.ReadInt16(),Y=r.ReadInt16(),
                    Item=r.Int(0,300000),Amount=r.ReadByte(),Slot=r.Int(-1,511),Container=r.Int(0,300000),Token=r.Int(0,int.MaxValue),Rotate=r.ReadByte(),Revision=r.ReadInt32()};
                r.End();Packet.Require(a.Id!=Guid.Empty&&a.Kind<=ActionKind.Take&&Scenes.Visible(a.Map)&&a.Rotate<4&&a.Amount<=99);
                return a;
            }
        }
        // Guard 1 means the debit save may have been committed; 2 similarly for a credit.
        // A digest of the staged native file lets a restart distinguish the two outcomes.
        sealed class Receipt
        {
            public ActionData Action{get;set;}
            public int Guard{get;set;}
            public string Stamp{get;set;}
            public bool? Accepted{get;set;}
            public string Message{get;set;}
        }
        readonly Session room;
        readonly Dictionary<Member,(ActionData action,double until)> offers=new();
        readonly Dictionary<Member,Limit> requestLimit=new();
        Dictionary<Guid,string> completed;
        readonly HashSet<Guid> recent=new();
        readonly Queue<Guid> history=new();
        bool enabled;
        string file;
        Receipt receipt;
        ActionData intent;
        double expiry,recoverAt,remindAt,after;
        internal bool Busy=>intent!=null||receipt?.Action!=null;
        internal SharedWorld(Session session){room=session;}
        // An autosave, a mirror trip or an exit may supersede this exact
        // file before the final receipt is cleared. Carry its phase with
        // the native checkpoint. A refund shares the debit id, not its phase.
        internal void RecordAction(Traveler.Cargo next,string stamp){
            if(receipt?.Action==null||receipt.Guard is not (1 or 2)||receipt.Stamp!=stamp)return;
            next.LastWorldAction=receipt.Action.Id;
            next.LastWorldPhase=receipt.Guard;
        }
        internal void Open()
        {
            Clear();
            file=room.Host?Path.Combine(Profiles.HostFolder,Profiles.World.ToString("N")+".world.json"):Path.Combine(Profiles.VisitorFolder,"world.json");
            try{
                if(room.Host){
                    completed=File.Exists(file)?JsonSerializer.Deserialize<Dictionary<Guid,string>>(File.ReadAllText(file)):new();
                    if(completed==null)throw new InvalidDataException();
                }else{
                    receipt=File.Exists(file)?JsonSerializer.Deserialize<Receipt>(File.ReadAllText(file)):new();
                    if(receipt==null)throw new InvalidDataException();
                    if(receipt.Guard!=0){
                        if(receipt.Guard is not (1 or 2)||receipt.Action==null||receipt.Action.Id==Guid.Empty||receipt.Stamp?.Length!=64)
                            throw new InvalidDataException();
                        bool changed=Traveler.CommittedWorld(receipt.Action.Id,receipt.Guard)||
                            receipt.Stamp==Traveler.Fingerprint(Path.Combine(Profiles.VisitorFolder,Profiles.VisitorFile));
                        if((receipt.Guard==1&&!changed)||(receipt.Guard==2&&changed))receipt=new Receipt();
                        receipt.Guard=0;receipt.Stamp=null;WriteReceipt();
                    }
                    if(receipt.Action!=null)room.Note(Loc.T("正在核对上次未完成的物品操作。","Checking a pending item action."));
                }
                enabled=true;
            }catch(Exception e){Problem(e);}
        }
        void WriteReceipt()=>Profiles.SafeWrite(file,JsonSerializer.Serialize(receipt));
        void SaveHost()=>Profiles.SafeWrite(file,JsonSerializer.Serialize(completed));
        void Problem(Exception e){
            Entry.Warn(Loc.T("物品交接记录异常","Item record error"),e);enabled=false;
            room.Note(Loc.T("物品交接记录无法读写，本次已暂停地面、家具和箱子的操作。","Cannot read item records. Drops, furniture and chests paused."),9);
        }
        internal void Clear()
        {
            SceneChange();offers.Clear();requestLimit.Clear();recent.Clear();history.Clear();serial=0;
            completed=null;enabled=false;file=null;receipt=null;intent=null;recoverAt=after=remindAt=expiry=askDrops=0;
        }
        internal void Depart(Member m){sent.Remove(m);offers.Remove(m);requestLimit.Remove(m);}
        internal void OtherScene(Member m){if(room.Host){sent.Remove(m);offers.Remove(m);}else if(m.Id==0)SceneChange(false);}
        internal static ItemDetails Detail(int id)
        {
            if(id<=0||id>300000||!InventoryManager.Instance)return null;
            var it=InventoryManager.Instance.GetItemDetails(id);
            return it?.itemID==id?it:null;
        }
        internal static string ItemName(int id)
        {
            var name=Packet.Clean(Detail(id)?.ItemName,24);
            return name==""||name.StartsWith("No translation")?Loc.T("物品 ","Item ")+id:name;
        }
        internal static bool SafeStack(int id)
        {
            var it=Detail(id);if(it==null)return false;
            if(it.itemType==ItemType.Furniture)return it.stackable&&BarterGoods.Eligible(it);
            return Parcels.Transferable(it);
        }
        static bool GoodItem(ActionData a)
        {
            if(a.Amount<1||a.Amount>99)return false;
            if(a.Kind==ActionKind.Place){
                var it=Detail(a.Item);return a.Amount==1&&it?.itemType==ItemType.Furniture&&BarterGoods.Eligible(it);
            }
            return SafeStack(a.Item);
        }
        static int BagSlot(ActionData a,bool credit)
        {
            var im=InventoryManager.Instance;var bag=im?.playerBag?.itemList;if(bag==null)return -1;
            int n=Math.Min(im.playerBagSize,bag.Count);
            if(!credit){
                if(a.Slot<Parcels.TradeStart||a.Slot>=n)return -1;
                var x=bag[a.Slot];return x.itemID==a.Item&&x.itemAmount>=a.Amount&&x.otherDataIndex==0?a.Slot:-1;
            }
            bool stack=Detail(a.Item)?.stackable==true;
            int empty=-1;
            for(int i=Parcels.TradeStart;i<n;i++){
                var x=bag[i];
                if(stack&&x.itemID==a.Item&&x.otherDataIndex==0&&x.itemAmount>0&&x.itemAmount<=99-a.Amount)return i;
                if(empty<0&&(x.itemID<=0||x.itemAmount<=0))empty=i;
            }
            return empty;
        }
        void Start(ActionData a)
        {
            if(!room.Client||!room.Online||Session.Now<after)return;
            if(!enabled){room.Note(Loc.T("物品交接已暂停，请检查记录。","Items paused. Check the record."));return;}
            if(Busy){room.Note(Loc.T("请等上一次物品交接完成。","Wait for the current transfer."));return;}
            if(!room.CanSave||!Shared||room.Gifts.Local!=null){room.Note(Loc.T("请与房主在同一场景，空闲时操作。","Wait until free in the host's area."));return;}
            if(!room.Self.Can(a.Permission)){room.Note(Loc.T("房主未开放这项权限。","Ask the host for permission."));return;}
            if(!GoodItem(a)){room.Note(Loc.T("这类物品暂由房主处理。","Only the host can handle this."));return;}
            if(BagSlot(a,!a.Outgoing)<0){room.Note(a.Outgoing?Loc.T("背包格或数量已变化。","Slot or amount changed."):Loc.T("请先在背包留出空位。","Free a bag slot first."));return;}
            after=Session.Now+.32;a.Map=room.Scene;intent=a;expiry=Session.Now+10;
            room.Send(Op.WorldRequest,a.Write);
        }
        bool MoveBag(ActionData a,bool credit)
        {
            int slot=BagSlot(a,credit);if(slot<0||!room.CanSave)return false;
            var inv=InventoryManager.Instance;var bag=inv.playerBag.itemList;var before=bag[slot];
            bool saved=false;
            try{
                int n=inv.GetBagAmount(a.Item);
                if(credit)inv.AddItemAtIndex(a.Item,slot,a.Amount,0,true);
                else EventHandler.CallRemoveItemInBagEvent(slot,a.Amount);
                if(inv.GetBagAmount(a.Item)!=n+(credit?a.Amount:-a.Amount))return false;
                saved=Profiles.Checkpoint(false,fingerprint=>{
                    receipt.Guard=credit?2:1;receipt.Stamp=fingerprint;WriteReceipt();
                });
                return saved;
            }finally{
                if(!saved){
                    bag[slot]=before;EventHandler.CallUpdateInventoryUI(InventoryLocation.PlayerBagPanel);
                }
                receipt.Guard=0;receipt.Stamp=null;
            }
        }
        void Confirm(Guid id)
        {
            if(!room.Client)return;
            if(intent?.Id!=id||!enabled){
                if(receipt?.Action?.Id!=id)room.Send(Op.WorldReceipt,w=>{w.Write(id.ToByteArray());w.Write(false);});
                return;
            }
            var a=intent;intent=null;
            bool yes=Session.Now<expiry&&room.Self.Can(a.Permission)&&room.CanSave&&Shared&&a.Map==room.Scene&&
                GoodItem(a)&&BagSlot(a,!a.Outgoing)>=0;
            if(yes)try{
                receipt=new Receipt{Action=a};
                if(a.Outgoing)yes=MoveBag(a,false);
                if(yes)WriteReceipt();
            }catch(Exception e){Problem(e);yes=false;}
            if(!yes){
                if(enabled){
                    receipt=new Receipt();try{WriteReceipt();}catch(Exception e){Problem(e);}
                    room.Note(Loc.T("物品、场景或权限变化，本次操作已取消。","Item, place or access changed. Canceled."));
                }
            }
            room.Send(Op.WorldReceipt,w=>{w.Write(id.ToByteArray());w.Write(yes);});
            recoverAt=Session.Now+4;
        }
        void Resolve(Guid id,bool ok,string message)
        {
            if(intent?.Id==id){
                if(!ok){intent=null;room.Note(message,5);}
                return;
            }
            if(receipt?.Action?.Id!=id||receipt.Accepted.HasValue||!enabled)return;
            receipt.Accepted=ok;receipt.Message=message;
            try{WriteReceipt();}catch(Exception e){Problem(e);}
            recoverAt=0;
        }
        void Settle()
        {
            if(!enabled||receipt?.Action==null||Session.Now<recoverAt)return;
            var a=receipt.Action;
            if(!receipt.Accepted.HasValue){
                recoverAt=Session.Now+4;room.Send(Op.WorldSettle,w=>w.Write(a.Id.ToByteArray()));return;
            }
            if(!room.CanSave)return;
            bool ok=receipt.Accepted.Value;
            if(ok!=a.Outgoing){
                if(!GoodItem(a)||!MoveBag(a,true)){
                    recoverAt=Session.Now+1.5;
                    if(Session.Now>remindAt){remindAt=Session.Now+10;room.Note(Loc.T("有物品待入袋，请留一个背包空格并确保能保存。","Free a bag slot and wait until you can save."),7);}
                    return;
                }
            }
            // The person who receives this message can run a different UI language.
            // Render item names and the quantity here, using their game language.
            string label=ok?Success(a):receipt.Message;
            receipt=new Receipt();WriteReceipt();
            room.Send(Op.WorldAck,w=>w.Write(a.Id.ToByteArray()));
            room.Note(label,4);
            if(Box!=null&&a.Kind is ActionKind.Take or ActionKind.Deposit)RefreshBox();
        }
        static string Success(ActionData a)=>a.Kind switch{
            ActionKind.Place=>Loc.T("已放置 ","Placed ")+ItemName(a.Item)+Loc.T("，由房主保存农场。",". Host saves the farm."),
            ActionKind.Deposit=>Loc.T("已存入 ","Deposited ")+ItemName(a.Item)+" × "+a.Amount,
            ActionKind.Take=>Loc.T("已取出 ","Withdrew ")+ItemName(a.Item)+" × "+a.Amount,
            _=>Loc.T("已拾取 ","Picked up ")+ItemName(a.Item)+" × "+a.Amount
        };
        string Check(Member m,ActionData a,bool commit)
        {
            if(!enabled)return Loc.T("房主已暂停物品操作。","Host paused item actions.");
            if(!m.Ready||!m.Can(a.Permission))return Loc.T("房主未开放这项权限。","Ask the host for permission.");
            if(!room.CanSave||room.Scene!=a.Map||m.Map!=a.Map||!MineParty.Together(m,room.Self)||!Scenes.Visible(a.Map)||Session.Now-m.LastPose>2.5)
                return Loc.T("房主正忙或双方不在同一场景。","Host busy or in another area.");
            if(a.Kind!=ActionKind.Inspect&&!GoodItem(a))return Loc.T("该物品不能在联机中移动。","Can't move this item in co-op.");
            return a.Kind switch{
                ActionKind.Pick=>CheckDrop(m,a,commit),
                ActionKind.Place=>CheckPlacement(m,a,commit),
                _=>CheckContainer(m,a,commit)
            };
        }
        void Reply(Member m,Guid id,bool ok,string text)
        {
            room.SendTo(m,Op.WorldReply,w=>{w.Write(id.ToByteArray());w.Write(ok);w.Text(text,76);});
        }
        void Offer(Member m,ActionData a)
        {
            if(!requestLimit.TryGetValue(m,out var throttle))requestLimit[m]=throttle=new Limit();
            if(!throttle.Allow(Session.Now,10,2)){Reply(m,a.Id,false,Loc.T("操作太快，请稍后再试。","Too fast. Try again shortly."));return;}
            if(recent.Contains(a.Id)||completed?.ContainsKey(a.Id)==true||room.Gifts.HasBoxReceipt(a.Id)||offers.Values.Any(x=>x.action.Id==a.Id)){Reply(m,a.Id,false,Loc.T("重复请求已忽略。","Duplicate request ignored."));return;}
            string failure=Check(m,a,false);
            if(failure!=null){Reply(m,a.Id,false,failure);return;}
            if(a.Kind==ActionKind.Inspect)return;
            if(offers.TryGetValue(m,out var old)&&old.until>Session.Now){Reply(m,a.Id,false,Loc.T("前一次操作尚未结束。","Previous action still pending."));return;}
            offers[m]=(a,Session.Now+12);
            room.SendTo(m,Op.WorldConfirm,w=>w.Write(a.Id.ToByteArray()));
        }
        void Commit(Member m,Guid id,bool yes)
        {
            if(!offers.TryGetValue(m,out var offer)||offer.action.Id!=id)return;
            offers.Remove(m);
            if(!yes)return;
            var a=offer.action;
            string failure=Session.Now>=offer.until?Loc.T("操作已过期。","Action expired."):Check(m,a,true);
            if(failure!=null){Reply(m,id,false,failure);return;}
            if(a.Kind is not (ActionKind.Deposit or ActionKind.Take)){
                completed[id]=m.Key;
                try{SaveHost();}catch(Exception e){Problem(e);}
            }
            Reply(m,id,true,Success(a));
            if(a.Kind!=ActionKind.Pick)room.Note(m.Name+"  "+Success(a),3);
        }
        internal void Tick()
        {
            GroundTick();BoxTick();
            if(!room.Client)return;
            if(intent!=null&&Session.Now>=expiry){intent=null;room.Note(Loc.T("请求已过期，没有扣除物品。","Request expired. No items spent."));}
            try{Settle();}catch(Exception e){Problem(e);}
        }
        internal void Read(Member m,Op op,BinaryReader r)
        {
            if(op==Op.WorldDrops){Packet.Require(room.Client);ReadDrops(r);return;}
            if(op==Op.DropsAgain){Packet.Require(room.Host);r.End();if(m.Activity.Allow(Session.Now,4,2))sent.Remove(m);return;}
            if(op==Op.WorldRequest){
                Packet.Require(room.Host);var a=ActionData.Read(r);
                try{Offer(m,a);}catch(Exception e){Entry.Warn(Loc.T("核对物品","Checking item"),e);Reply(m,a.Id,false,Loc.T("物品暂时不可用。","Item unavailable."));}
                return;
            }
            if(op==Op.BoxView){Packet.Require(room.Client);ReadContainer(r);return;}
            Guid id=new Guid(r.Exact(16));Packet.Require(id!=Guid.Empty);
            if(room.Host){
                if(op==Op.WorldReceipt){
                    bool yes=r.ReadBoolean();r.End();
                    try{Commit(m,id,yes);}catch(Exception e){Entry.Warn(Loc.T("物品操作","Item action"),e);Reply(m,id,false,Loc.T("未完成物品操作。","Item action incomplete."));}
                }else if(op==Op.WorldSettle){
                    r.End();if(completed==null)return;
                    if(offers.TryGetValue(m,out var offer)&&offer.action.Id==id)offers.Remove(m);
                    // A missing ledger is not proof of a failed deposit. Retain the
                    // visitor's pending receipt until the host can read both records.
                    bool ok=completed.TryGetValue(id,out var key)&&key==m.Key||room.Gifts.IsBoxOwner(id,m.Key);
                    if(!ok&&(!enabled||!room.Gifts.Enabled))return;
                    Reply(m,id,ok,ok?Loc.T("已确认上次物品交接。","Last transfer confirmed."):Loc.T("上次操作未完成，已核对物品。","Last action incomplete. Items checked."));
                }else if(op==Op.WorldAck){
                    r.End();
                    bool box=room.Gifts.IsBoxOwner(id,m.Key);
                    if(box||(completed!=null&&completed.TryGetValue(id,out var key)&&key==m.Key)){
                        recent.Add(id);history.Enqueue(id);if(history.Count>1024)recent.Remove(history.Dequeue());
                        if(box)room.Gifts.ClearBoxReceipt(id);
                        else{completed.Remove(id);try{SaveHost();}catch(Exception e){Problem(e);}}
                    }
                }else throw new InvalidDataException();
            }else if(op==Op.WorldConfirm){r.End();Confirm(id);}
            else if(op==Op.WorldReply){
                bool ok=r.ReadBoolean();string s=Loc.Remote(r.Text(76));r.End();
                if(pendingBox?.Id==id){pendingBox=null;CloseContainer();room.Note(s);return;}
                Resolve(id,ok,s);
            }else throw new InvalidDataException();
        }
    }
}
