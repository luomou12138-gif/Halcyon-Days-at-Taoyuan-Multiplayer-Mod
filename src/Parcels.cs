using Loc=TogetherNotice.LocalText;
using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Text.Json;
using X.Inventory;

namespace TaoyuanTogether
{
    // The names and counters shown here come from the local inventory. No save
    // objects, item metadata, money, quest items or marriage items are sent.
    internal sealed partial class Parcels
    {
        const int Max=20;
        internal sealed class Pending
        {
            internal Guid Id;
            internal Member From,To;
            internal int Item,Amount,Slot=-1;
            internal double Until;
            internal bool For(Member p)=>p==From||p==To;
            internal string Details=>Title(Item)+"  ×  "+Amount;
        }
        sealed class Route
        {
            public string From {get;set;}
            public string To {get;set;}
            public bool Paid {get;set;}
        }
        sealed class Slip
        {
            public int Item {get;set;}
            public int Amount {get;set;}
            public string Partner {get;set;}
            public bool Market {get;set;}
            public bool Swap {get;set;}
            public int Received {get;set;}
            public int Collection {get;set;}
            [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
            public Dictionary<int,int> Claimed {get;set;}
            public int Units {get;set;}
            public int Stage {get;set;}  // 1=recipient consent, 2=debited, 3=delivered
        }
        sealed class Ledger
        {
            public Dictionary<Guid,Slip> Personal {get;set;}=new();
            public Guid Staging {get;set;}
            public string HostSlot {get;set;}
            public string MarketHead {get;set;}
            public Dictionary<Guid,string> BoxOrders {get;set;}=new();
            public Dictionary<Guid,Route> Deliveries {get;set;}=new();
        }
        Ledger book;
        string path;
        readonly Session room;
        readonly List<Pending> requests=new();
        internal Pending Local;
        internal bool Incoming=>Local!=null&&Local.To==room.Self;
        internal bool Enabled=>book!=null;
        internal bool OlderMarket{get;private set;}
        internal static string OldTrade=>Loc.T("这是交易前的旧存档。请让房主读取最新的同游档后再传物。","Older save. Ask the host to load the latest co-op save.");
        internal Guid Staging=>book?.Staging??Guid.Empty;
        double poll,offerAfter,bagReminder;
        internal Parcels(Session session){room=session;}
        internal void Clear()
        {
            Purchases.Clear();requests.Clear();Local=null;OlderMarket=false;book=null;path=null;spaceAt=poll=offerAfter=bagReminder=0;
        }
        internal void Open()
        {
            Clear();
            path=room.Host?Path.Combine(Profiles.HostFolder,Profiles.World.ToString("N")+".items.json")
                :Path.Combine(Profiles.VisitorFolder,"items.json");
            try{
                var saved=File.Exists(path)?JsonSerializer.Deserialize<Ledger>(File.ReadAllText(path)):new Ledger();
                if(saved?.Personal==null||saved.Deliveries==null||saved.BoxOrders==null)throw new InvalidDataException();
                book=saved;
                if(book.Staging!=Guid.Empty){
                    Guid id=book.Staging;
                    bool savedStack=room.Host?Profiles.MarketSaved(book.HostSlot):Traveler.LastParcel==id;
                    if(savedStack&&room.Host)book.MarketHead=book.HostSlot;
                    if(!savedStack)book.BoxOrders.Remove(id);
                    if(!savedStack&&book.Personal.TryGetValue(id,out var p)){
                        if(p.Stage==2||p.Market)book.Personal.Remove(id);
                        else if(p.Stage==3)p.Stage=1;
                    }
                    book.Staging=Guid.Empty;book.HostSlot=null;
                    if(!Save())book=null;
                }
                OlderMarket=book!=null&&room.Host&&!Profiles.ConsistentMarket(book.MarketHead);
                RestorePurchases();
            }catch(Exception e){book=null;Entry.Warn(Loc.T("传物记录无法读取，已停用传物。","Cannot read trade records. Trades disabled."),e);}
        }
        bool Save()
        {
            try{Profiles.SafeWrite(path,JsonSerializer.Serialize(book));return true;}
            catch(Exception e){Entry.Warn(Loc.T("传物记录无法写入。","Can't write trade record."),e);room.Note(Loc.T("传物记录无法写入，请检查磁盘空间。","Could not save trades. Check disk space."));return false;}
        }
        // World drops, shared boxes and gifts use the same catalog. Softwood
        // and common ores stay shareable. A seed and plain feathers are also
        // ordinary field supplies, outside the shop's smaller seed selection.
        internal static bool Transferable(ItemDetails it)
            =>BasicStack(it)&&(BarterGoods.Listed(it.itemID)||it.itemID is 4006 or 5908);
        static bool BasicStack(ItemDetails it)
        {
            if(it==null||it.itemID==10000||!it.stackable||!it.canTrade||!it.canDropped||!it.canCarried||Traveler.Policy(it)!=Traveler.Lane.Ordinary)return false;
            return it.itemType is ItemType.SeedCrop or ItemType.SeedFlower or ItemType.SeedGrass or ItemType.SeedTree
                or ItemType.UpdateSeedCrop or ItemType.Food or ItemType.Fruit or ItemType.Flower or ItemType.Resource
                or ItemType.MedicinalHerb or ItemType.Manure or ItemType.Fish or ItemType.Shrimp or ItemType.Shellfish or ItemType.Crab
                or ItemType.AnimalFeed or ItemType.FishingBait or ItemType.CookingMaterials or ItemType.Drink or ItemType.Medicine;
        }
        internal static ItemDetails Item(int id)
        {
            if(id<1||id>300000||!InventoryManager.Instance)return null;
            var it=InventoryManager.Instance.GetItemDetails(id);
            return it!=null&&it.itemID==id&&Transferable(it)?it:null;
        }
        // Only used after the payer's saved receipt has been confirmed. Never
        // reopen a new invitation or allow these legacy items as new rewards.
        static bool PriorReceipt(int id)=>(id is 3098 or 5206 or 7912 or 7913 or 7914 or 9174)
            &&BasicStack(SharedWorld.Detail(id));
        internal static string Title(int id)=>Packet.Clean(SharedWorld.Detail(id)?.ItemName??Loc.T("物品","Item"),24);
        internal static IEnumerable<(int slot,int id,int amount)> Stacks()
        {
            var inv=InventoryManager.Instance;
            if(!inv||inv.playerBag?.itemList==null)yield break;
            var bag=inv.playerBag.itemList;
            for(int i=TradeStart;i<Math.Min(inv.playerBagSize,bag.Count);i++){
                var a=bag[i];
                if(a.itemAmount>0 && a.otherDataIndex==0 && a.itemID>0 && Item(a.itemID)!=null)
                    yield return (i,a.itemID,a.itemAmount);
            }
        }
        static int Slot(int id,int n,int chosen=-1)
        {
            foreach(var s in Stacks())if((chosen<0||chosen==s.slot)&&s.id==id&&s.amount>=n)return s.slot;
            return -1;
        }
        internal static bool Space(int id,int amount)=>HasTradeSlot()&&ReceivingSlot(id,amount)>=0;
        static int ReceivingSlot(int id,int amount)
        {
            var inv=InventoryManager.Instance;
            if(!inv||inv.playerBag?.itemList==null)return -1;
            var bag=inv.playerBag.itemList;int empty=-1;
            for(int i=TradeStart;i<Math.Min(inv.playerBagSize,bag.Count);i++){
                var x=bag[i];
                if(x.itemID<=0||x.itemAmount<=0){if(empty<0)empty=i;}
                else if(x.itemID==id&&x.otherDataIndex==0&&x.itemAmount<=99-amount)return i;
            }
            return empty;
        }
        // Persist the intended state first. The portable progress file records the
        // transaction that actually reached the guest save, including across a mirror trip.
        bool MoveStack(Guid id,Slip change,int slot)
        {
            if(OlderMarket||(!room.Client&&!room.Host)||book.Staging!=Guid.Empty)return false;
            var im=InventoryManager.Instance;var list=im?.playerBag?.itemList;
            if(list==null||slot<TradeStart||slot>=Math.Min(im.playerBagSize,list.Count))return false;
            var before=list[slot];bool incoming=change.Stage==3,ok=false;
            int expected=(before.itemID==change.Item?before.itemAmount:0)+(incoming?change.Amount:-change.Amount);
            if(expected<0)return false;
            book.Personal.TryGetValue(id,out var previous);
            try{
                if(incoming)im.AddItemAtIndex(change.Item,slot,change.Amount,0,true);
                else EventHandler.CallRemoveItemInBagEvent(slot,change.Amount);
                var after=list[slot];
                if(expected==0?after.itemID>0&&after.itemAmount>0:
                    after.itemID!=change.Item||after.itemAmount!=expected||after.otherDataIndex!=0)return false;
                book.Personal[id]=change;
                // A direct gift changes the host bag just as a market payment does.
                // Acknowledge only once the native slot and receipt agree.
                bool home=room.Host;
                book.Staging=id;
                if(home)book.HostSlot=Profiles.ExchangeSlot();
                if(!Save()||(room.Client&&!Profiles.Checkpoint(false))||home&&!Profiles.CommitExchange(book.HostSlot,directGift:!change.Market))return false;
                if(home)book.MarketHead=book.HostSlot;
                ok=true;
                return true;
            }catch(Exception e){Entry.Warn(Loc.T("交接物品未能保存","Trade save failed"),e);return false;}
            finally{
                book.Staging=Guid.Empty;book.HostSlot=null;
                if(!ok){
                    list[slot]=before;
                    if(previous==null)book.Personal.Remove(id);else book.Personal[id]=previous;
                    Save();EventHandler.CallUpdateInventoryUI(InventoryLocation.PlayerBagPanel);
                }else Save();
            }
        }
        internal bool Near(Member a,Member b)
        {
            return a!=null&&b!=null&&a!=b&&a.Ready&&b.Ready&&a.Near(b,4)&&
                (a==room.Self||Session.Now-a.LastPose<2.5)&&(b==room.Self||Session.Now-b.LastPose<2.5);
        }
        void Send(Member target,Op op,Guid key,Action<BinaryWriter> extra=null)
        {
            void Body(BinaryWriter w){w.Write(key.ToByteArray());extra?.Invoke(w);}
            if(room.Host)room.SendTo(target,op,Body);else room.Send(op,Body);
        }
        internal void Offer(byte target,int id,int count,int chosen=-1)
        {
            if(!Enabled||!room.Online||Local!=null||room.World.Busy||room.Clock.Planning||Session.Now<offerAfter)return;
            if(OlderMarket){room.Note(OldTrade);return;}
            if(!room.Self.Can(Rights.Transfer)||!room.People.TryGetValue(target,out var dest)||!dest.Can(Rights.Transfer)){room.Note(Loc.T("房主尚未开放双方传物。","Host must enable trading for both players."));return;}
            if(!HasTradeSlot()){room.Note(FullBag);return;}
            if(!OpenSlot(dest)){room.Note(TheirFullBag);return;}
            if(!room.CanSave||!Near(room.Self,dest)){
                room.Note(Loc.T("请两人回到可以行动的状态，站在彼此附近。","Stand close when you can both move."));return;
            }
            if(count<1||count>Max||Slot(id,count,chosen)<0){room.Note(Loc.T("物品或数量已改变。","Item or amount changed."));return;}
            offerAfter=Session.Now+1;
            var req=Local=new Pending{Id=Guid.NewGuid(),From=room.Self,To=dest,Slot=chosen,Amount=count,Item=id,Until=Session.Now+42};
            room.Note(Loc.T("等待 ","Waiting for ")+dest.Name+Loc.T(" 收下 "," accepted ")+req.Details+"。",5);
            if(room.Host)Start(req);
            else Send(null,Op.GiftOffer,req.Id,w=>{w.Write(target);w.Write(id);w.Write((byte)count);});
        }
        void Start(Pending req)
        {
            if(OlderMarket&&req.For(room.Self)){Close(req.From,req.Id,OldTrade);return;}
            if(!Enabled||room.Clock.Planning||!req.From.Can(Rights.Transfer)||!req.To.Can(Rights.Transfer)||!Near(req.From,req.To)||req.Id==Guid.Empty||book.Deliveries.ContainsKey(req.Id)||
               book.Personal.ContainsKey(req.Id)||requests.Any(p=>p.Id==req.Id||p.For(req.From)||p.For(req.To))||
               Item(req.Item)==null||req.Amount<1||req.Amount>Max){
                Close(req.From,req.Id,Loc.T("对方正忙、距离太远或物品不可传递。","Player busy, too far away, or item restricted."));return;
            }
            if(!OpenSlot(req.From)||!OpenSlot(req.To)){
                Close(req.From,req.Id,!OpenSlot(req.From)?FullBag:TheirFullBag);return;
            }
            requests.Add(req);
            if(req.To==room.Self)Show(req);
            else Send(req.To,Op.GiftAsk,req.Id,w=>{w.Write(req.From.Id);w.Write(req.Item);w.Write((byte)req.Amount);});
        }
        void Show(Pending req)
        {
            if(!Space(req.Item,req.Amount)||!OpenSlot(req.From)){
                if(room.Host)Cancel(req,FullTrade);
                else{spaceAt=0;PollSpace();Send(null,Op.GiftReply,req.Id,w=>w.Write(false));}
                return;
            }
            if(!Enabled||Local!=null||room.Clock.Planning||room.World.Busy||book.Personal.ContainsKey(req.Id)||Item(req.Item)==null){
                if(room.Host)Cancel(req,Loc.T("对方正在处理其他物品。","Other player is handling items."));
                else Send(null,Op.GiftReply,req.Id,w=>w.Write(false));
                return;
            }
            Local=req;room.Note(req.From.Name+Loc.T(" 想递给你 "," offers you ")+req.Details+Loc.T("，按 F2 查看。",". Press F2."),10);
        }
        internal void Answer(bool yes)
        {
            var req=Local;if(req==null)return;
            if(yes&&Incoming){
                if(!room.CanSave||!Near(req.From,req.To)){
                    room.Note(Loc.T("请在能自由走动时靠近对方，再确认收下。","Move closer when free, then accept."));return;
                }
                if(!OpenSlot(req.From)){room.Note(TheirFullBag);return;}
                if(!Space(req.Item,req.Amount)){
                    room.Note(Loc.T("背包已满，请先腾出一格。对方尚未扣除物品。","Free a bag slot. The sender still has the items."));return;
                }
                book.Personal[req.Id]=new Slip{Stage=1,Item=req.Item,Amount=req.Amount,Partner=req.From.Name};
                if(!Save()){book.Personal.Remove(req.Id);return;}
                Local=null;
            }else{
                yes=false;Local=null;
            }
            if(room.Host)Resolve(room.Self,req,yes);
            else Send(null,Op.GiftReply,req.Id,w=>w.Write(yes));
        }
        void Resolve(Member actor,Pending req,bool accept)
        {
            if(!requests.Contains(req)||!req.For(actor))return;
            if(accept&&(!OpenSlot(req.From)||!OpenSlot(req.To))){Cancel(req,FullTrade);return;}
            if(!accept||!req.From.Can(Rights.Transfer)||!req.To.Can(Rights.Transfer)||actor!=req.To||req.Until<Session.Now||!Near(req.From,req.To)){
                Cancel(req,accept?Loc.T("传物条件已改变。","Trade conditions changed."):Loc.T("本次传物已取消。","Trade canceled."));return;
            }
            requests.Remove(req);
            book.Deliveries[req.Id]=new Route{From=req.From.Key,To=req.To.Key};
            if(!Save()){
                book.Deliveries.Remove(req.Id);Cancel(req,Loc.T("无法暂存此次传物。","Cannot stage this trade."));return;
            }
            AskForPayment(req.From,req.Id);
        }
        void Close(Member member,Guid id,string note)
        {
            if(member==room.Self)Finish(id,note);
            else if(member!=null)Send(member,Op.GiftClose,id,w=>w.Text(note,64));
        }
        void Finish(Guid id,string text)
        {
            if(Local?.Id==id)Local=null;
            if(book!=null && book.Personal.TryGetValue(id,out var line)&&line.Stage==1){
                book.Personal.Remove(id);Save();
            }
            if(text!="")room.Note(text);
        }
        void Cancel(Pending req,string message)
        {
            requests.Remove(req);Close(req.From,req.Id,message);Close(req.To,req.Id,message);
        }
        void AskForPayment(Member sender,Guid id)
        {
            if(sender==room.Self)Paid(sender,id,Debit(id));
            else Send(sender,Op.GiftPay,id);
        }
        bool Debit(Guid id)
        {
            if(!Enabled)return false;
            if(book.Personal.TryGetValue(id,out var paid))return !paid.Market&&paid.Stage==2;
            if(Local?.Id!=id||Incoming)return false;
            var intent=Local;Local=null;
            if(!HasTradeSlot()||!OpenSlot(intent.To))return false;
            if(!room.Self.Can(Rights.Transfer)||!intent.To.Can(Rights.Transfer)||!room.CanSave||Session.Now>intent.Until||!Near(intent.From,intent.To))return false;
            int slot=Slot(intent.Item,intent.Amount,intent.Slot);
            if(slot<0)return false;
            var entry=new Slip{Item=intent.Item,Amount=intent.Amount,Partner=intent.To.Name,Stage=2};
            if(!MoveStack(id,entry,slot))return false;
            room.Note(Loc.T("已交出 ","Sent ")+intent.Details+Loc.T("，等待对方入袋。",". Waiting for delivery."));return true;
        }
        Member Online(string key)=>room.People.Values.FirstOrDefault(p=>p.Ready&&p.Key==key);
        void Paid(Member sender,Guid id,bool paid)
        {
            if(!book.Deliveries.TryGetValue(id,out var route)||route.From!=sender.Key||route.Paid)return;
            if(!paid){
                book.Deliveries.Remove(id);Save();
                Close(sender,id,Loc.T("传物已取消，未扣除物品。","Canceled. No items spent."));Close(Online(route.To),id,Loc.T("传物未完成，请重新发起。","Trade incomplete. Try again."));
                return;
            }
            route.Paid=true;
            if(!Save()){route.Paid=false;return;}
            SendDelivery(Online(route.To),id);
        }
        void SendDelivery(Member target,Guid id)
        {
            if(target==null)return;
            if(target==room.Self){if(Credit(id))Done(target,id);}
            else Send(target,Op.GiftCredit,id);
        }
        bool Credit(Guid id)
        {
            if(!Enabled||!book.Personal.TryGetValue(id,out var entry)||entry.Market||entry.Stage==2)return false;
            if(entry.Stage==3)return true;
            if(entry.Stage!=1||entry.Amount<1||entry.Amount>Max||(Item(entry.Item)==null&&!PriorReceipt(entry.Item))||!room.CanSave)return false;
            int slot=HasTradeSlot()?ReceivingSlot(entry.Item,entry.Amount):-1;
            if(slot<0){
                if(Session.Now>bagReminder){room.Note(Loc.T("有一份已签收物品等待入袋，请腾出背包空位。","Free a slot for an accepted item."));bagReminder=Session.Now+25;}
                return false;
            }
            var done=new Slip{Item=entry.Item,Amount=entry.Amount,Partner=entry.Partner,Stage=3};
            if(!MoveStack(id,done,slot))return false;
            room.Note(Loc.T("收到 ","Received from ")+entry.Partner+Loc.T(" 的 "," · ")+Title(entry.Item)+" × "+entry.Amount+"。",7);
            return true;
        }
        void Done(Member to,Guid id)
        {
            if(!book.Deliveries.TryGetValue(id,out var route)||!route.Paid||route.To!=to.Key)return;
            book.Deliveries.Remove(id);Save();
            Close(Online(route.From),id,Loc.T("对方已收下物品。","Item received by the other player."));
        }
        internal void Depart(Member p)
        {
            if(room.Host)foreach(var q in requests.Where(r=>r.For(p)).ToArray())Cancel(q,Loc.T("队友离线，此次传物已取消。","Player offline. Trade canceled."));
            if(Local!=null&&Local.For(p))Local=null;
        }
        internal void Tick()
        {
            if(!room.Online)return;
            PollSpace();
            if(!Enabled||Session.Now<poll)return;
            poll=Session.Now+2.5;
            if(Local!=null&&Local.Until<Session.Now){Local=null;room.Note(Loc.T("传物邀请已过期。","Trade offer expired."));}
            if(!room.Host)return;
            foreach(var q in requests.Where(p=>p.Until<Session.Now).ToArray())Cancel(q,Loc.T("传物邀请已过期。","Trade offer expired."));
            foreach(var item in book.Deliveries.ToArray()){
                var p=item.Value;
                if(p.Paid)SendDelivery(Online(p.To),item.Key);
                else if(Online(p.From) is Member payer)AskForPayment(payer,item.Key);
            }
        }
        internal void Read(Member sender,Op op,BinaryReader r)
        {
            var id=new Guid(r.Exact(16));Packet.Require(id!=Guid.Empty);
            if(room.Host){
                if(!Enabled||!sender.Activity.Allow(Session.Now,15,3))return;
                switch(op){
                    case Op.GiftOffer:{
                        byte target=r.ReadByte();int item=r.Int(1,300000);byte amount=r.ReadByte();r.End();
                        if(!room.People.TryGetValue(target,out var to)){Close(sender,id,Loc.T("队友已经离开。","Player has left."));return;}
                        Start(new Pending{Id=id,From=sender,To=to,Item=item,Amount=amount,Until=Session.Now+40});break;}
                    case Op.GiftReply:{
                        bool yes=r.ReadBoolean();r.End();var p=requests.FirstOrDefault(x=>x.Id==id);
                        if(p!=null)Resolve(sender,p,yes);else if(!book.Deliveries.ContainsKey(id))Close(sender,id,Loc.T("传物邀请已失效。","Offer no longer valid."));break;}
                    case Op.GiftPaid:{bool yes=r.ReadBoolean();r.End();Paid(sender,id,yes);break;}
                    case Op.GiftDone:r.End();Done(sender,id);break;
                    default:throw new InvalidDataException();
                }
            }else switch(op){
                case Op.GiftAsk:{
                    byte who=r.ReadByte();int item=r.Int(1,300000);byte amount=r.ReadByte();r.End();
                    if(!room.People.TryGetValue(who,out var from)||amount==0||amount>Max)return;
                    Show(new Pending{Id=id,From=from,To=room.Self,Item=item,Amount=amount,Until=Session.Now+39});break;}
                case Op.GiftPay:{r.End();bool paid=Debit(id);Send(null,Op.GiftPaid,id,w=>w.Write(paid));break;}
                case Op.GiftCredit:r.End();if(Credit(id))Send(null,Op.GiftDone,id);break;
                case Op.GiftClose:Finish(id,Loc.Remote(r.Text(64)));r.End();break;
                default:throw new InvalidDataException();
            }
        }
    }
}

