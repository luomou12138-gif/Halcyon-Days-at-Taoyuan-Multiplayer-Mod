using System;
using System.Linq;
using System.Collections.Generic;
using X.Inventory;
using Loc=TogetherNotice.LocalText;

namespace TaoyuanTogether
{
    internal sealed partial class Parcels
    {
        // The post, removal of money owed and two-sided guest exchange all use
        // the existing save receipt. No independent save between debit and credit.
        internal bool SwapReceipt(Guid id,int give,int count,int get,int amount)
            =>Enabled&&book.Personal.TryGetValue(id,out var p)&&p.Market&&p.Swap&&p.Claimed==null&&
              p.Item==give&&p.Amount==count&&p.Received==get&&p.Units==amount;
        static InventoryItem[] Inventory()
        {
            var im=InventoryManager.Instance;var list=im?.playerBag?.itemList;
            if(list==null||im.playerBagSize<1||im.playerBagSize>512||im.playerBagSize>list.Count)return null;
            var all=new InventoryItem[im.playerBagSize];
            for(int i=0;i<all.Length;i++)all[i]=list[i];
            return all;
        }
        internal static int Stock(int item)
        {
            if(!BarterGoods.Allows(item))return 0;
            var im=InventoryManager.Instance;var list=im?.playerBag?.itemList;
            if(list==null)return 0;
            int n=0;
            for(int i=TradeStart;i<Math.Min(list.Count,im.playerBagSize);i++){
                var p=list[i];
                if(p.itemID==item&&p.otherDataIndex==0&&p.itemAmount>0&&p.itemAmount<=1000000)
                    n=Math.Min(Board.MaxStock,n+p.itemAmount);
            }
            return n;
        }
        internal static int RoomFor(int item)=>RoomFor(item,Inventory());
        static int RoomFor(int item,InventoryItem[] all)
        {
            if(all==null||!BarterGoods.Allows(item))return 0;
            int n=0,limit=BarterGoods.Limit(item);
            for(int i=TradeStart;i<all.Length;i++){
                var p=all[i];
                if(p.itemID<=0)n+=limit;
                else if(p.itemID==item&&p.otherDataIndex==0&&p.itemAmount>0&&p.itemAmount<limit)n+=limit-p.itemAmount;
            }
            return Math.Min(Board.MaxStock,n);
        }
        static bool Apply(InventoryItem[] all,int give,int count,int get,int amount,int preferred)
        {
            if(all==null||give==get||count<0||amount<0||count>Board.MaxStock||amount>Board.MaxStock||
               (give==0)!=(count==0)||(get==0)!=(amount==0)||give!=0&&!BarterGoods.Allows(give)||
               get!=0&&!BarterGoods.Allows(get))return false;
            if(count>0){
                if(preferred>=0&&(preferred<TradeStart||preferred>=all.Length||all[preferred].itemID!=give||!BarterGoods.Stack(all[preferred])))return false;
                // Prefer smaller stacks. Trade eligibility is checked before any debit.
                var order=Enumerable.Range(0,all.Length).Where(i=>i>=TradeStart&&all[i].itemID==give&&all[i].itemAmount>0&&
                    all[i].itemAmount<=1000000&&all[i].otherDataIndex==0)
                    .OrderBy(i=>i==preferred?-1:all[i].itemAmount).ToArray();
                foreach(int i in order){
                    int take=Math.Min(all[i].itemAmount,count);
                    all[i].itemAmount-=take;count-=take;
                    if(all[i].itemAmount==0)all[i]=default;
                    if(count==0)break;
                }
                if(count!=0)return false;
            }
            if(amount==0)return true;
            int limit=BarterGoods.Limit(get);
            for(int pass=0;pass<2&&amount!=0;pass++)for(int i=TradeStart;i<all.Length&&amount!=0;i++){
                var p=all[i];
                if(pass==0){
                    if(p.itemID!=get||p.otherDataIndex!=0||p.itemAmount<=0||p.itemAmount>=limit)continue;
                }else{
                    if(p.itemID>0)continue;
                    p=new InventoryItem{itemID=get};
                }
                int take=Math.Min(limit-p.itemAmount,amount);
                p.itemAmount+=take;all[i]=p;amount-=take;
            }
            return amount==0;
        }
        internal static bool Fits(int give,int count,int get,int amount,int preferred=-1)
            =>Apply(Inventory(),give,count,get,amount,preferred);
        static bool Same(InventoryItem a,InventoryItem b)=>a.itemID==b.itemID&&a.itemAmount==b.itemAmount&&a.otherDataIndex==b.otherDataIndex;
        // Positive rows hold a paid purchase. Negative rows represent successful
        // manual collections. Both use the same checkpoint and recovery key as
        // the bag change. Guest ledgers are scoped by character AND farm.
        internal readonly System.Collections.Generic.SortedList<int,int> Purchases=new();
        void RestorePurchases(){
            Purchases.Clear();
            if(!room.Client||book==null)return;
            var totals=new System.Collections.Generic.Dictionary<int,long>();
            foreach(var p in book.Personal.Values){
                if(p?.Claimed!=null){
                    if(!p.Market||!p.Swap||p.Stage!=3||p.Collection!=0||p.Item!=0||p.Amount!=0||
                        p.Received!=0||p.Units!=0||!ValidCollection(p.Claimed))
                        throw new System.IO.InvalidDataException("Invalid market collection");
                    foreach(var row in p.Claimed){
                        totals.TryGetValue(row.Key,out long prior);
                        totals[row.Key]=prior-row.Value;
                    }
                    continue;
                }
                if(p?.Partner=="barter-sale"){
                    if(!p.Market||!p.Swap||p.Stage!=3||p.Item!=0||p.Amount!=0||p.Claimed!=null||p.Collection!=p.Units||
                       p.Units<=0||p.Units>Board.MaxStock||!BarterGoods.Allows(p.Received))
                        throw new System.IO.InvalidDataException("Invalid seller credit");
                    totals.TryGetValue(p.Received,out long previous);
                    totals[p.Received]=previous+p.Units;
                    continue;
                }
                if(p?.Collection==0)continue;
                if(p==null||!p.Market||!p.Swap||!BarterGoods.Allows(p.Received)||
                    p.Units<=0||p.Units>Board.MaxStock||
                    (p.Collection==p.Units? p.Stage!=2||p.Item==0||p.Item==p.Received||p.Amount<=0||!BarterGoods.Allows(p.Item):
                        p.Collection!=-p.Units||p.Stage!=3||p.Item!=0||p.Amount!=0))
                    throw new System.IO.InvalidDataException("Invalid market credit");
                totals.TryGetValue(p.Received,out long held);
                totals[p.Received]=held+p.Collection;
            }
            if(totals.Values.Any(n=>n<0||n>1000000000))throw new System.IO.InvalidDataException("Invalid market balance");
            foreach(var row in totals)if(row.Value>0)Purchases.Add(row.Key,(int)row.Value);
        }
        // A seller receipt never moves a bag stack. Only an explicit collection
        // does. Keep its original ID after collection to acknowledge retries.
        internal bool SellerCredit(Guid id,int item,int amount,out bool fresh){
            fresh=false;
            if(!room.Client||!Enabled||book.Staging!=Guid.Empty||id==Guid.Empty||
               !BarterGoods.Allows(item)||amount<=0||amount>Board.MaxStock)return false;
            if(book.Personal.TryGetValue(id,out var old))
                return old!=null&&old.Partner=="barter-sale"&&old.Market&&old.Stage==3&&old.Received==item&&old.Collection==amount;
            Purchases.TryGetValue(item,out int prior);
            if(prior>1000000000-amount)return false;
            book.Personal[id]=new Slip{Market=true,Swap=true,Stage=3,Received=item,Units=amount,
                Collection=amount,Partner="barter-sale"};
            if(!Save()){book.Personal.Remove(id);return false;}
            Purchases[item]=prior+amount;fresh=true;return true;
        }
        // Several types may be ready together. Simulate all stacks in the same
        // bag copy, so an empty slot can never be promised to two different goods.
        internal static Dictionary<int,int> PlanCollection(SortedList<int,int> due){
            var result=new Dictionary<int,int>();
            var plan=Inventory();if(plan==null)return result;
            foreach(var row in due){
                if(row.Value<=0||!BarterGoods.Allows(row.Key))continue;
                int amount=Math.Min(row.Value,RoomFor(row.Key,plan));
                if(amount<1)continue;
                if(!Apply(plan,0,0,row.Key,amount,-1))return new Dictionary<int,int>();
                result.Add(row.Key,amount);
            }
            return result;
        }
        static bool ValidCollection(Dictionary<int,int> rows)
            =>rows!=null&&rows.Count>0&&rows.Count<=512&&rows.All(row=>
              row.Value>0&&row.Value<=Board.MaxStock&&BarterGoods.Allows(row.Key));
        internal bool Collected(Guid id,Dictionary<int,int> rows)
            =>Enabled&&book.Personal.TryGetValue(id,out var receipt)&&receipt!=null&&
              receipt.Market&&receipt.Swap&&receipt.Stage==3&&receipt.Claimed!=null&&
              receipt.Claimed.Count==rows.Count&&rows.All(row=>receipt.Claimed.TryGetValue(row.Key,out int n)&&n==row.Value);
        internal bool TakeCollection(Guid id,Dictionary<int,int> rows){
            if(!Enabled||!HasTradeSlot()||id==Guid.Empty||!ValidCollection(rows)||!CanSettle||OlderMarket||
                room.Clock.Planning||room.Finishing||book.Personal.ContainsKey(id))return false;
            var before=Inventory();if(before==null)return false;
            var plan=(InventoryItem[])before.Clone();
            foreach(var row in rows){
                if(!room.Board.Income.TryGetValue(row.Key,out int n)||n<row.Value||
                    !Apply(plan,0,0,row.Key,row.Value,-1))return false;
            }
            return SaveChange(id,new Slip{Swap=true,Market=true,Claimed=rows,Stage=3,Partner="barter"},before,plan);
        }
        internal bool CollectPurchase(int item,int amount){
            if(!room.Client||!HasTradeSlot()||amount<=0||!Purchases.TryGetValue(item,out int due)||amount>due)return false;
            return ChangeGoods(Guid.NewGuid(),0,0,item,amount,-1,true);
        }
        internal bool Swap(Guid id,int give,int count,int get,int amount,int preferred=-1)
            =>ChangeGoods(id,give,count,get,amount,preferred,false);
        bool ChangeGoods(Guid id,int give,int count,int get,int amount,int preferred,bool claim)
        {
            if(!Enabled||id==Guid.Empty)return false;
            if(book.Personal.ContainsKey(id))return !claim&&SwapReceipt(id,give,count,get,amount);
            if(!CanSettle||OlderMarket||room.Clock.Planning||room.Finishing||!claim&&!room.Self.Can(Rights.Transfer))return false;
            bool posting=room.Client&&!claim&&give>0&&get==0&&amount==0;
            bool buyer=room.Client&&!claim&&!posting;
            if(!claim&&!HasTradeSlot())return false;
            int delta=0,next=0;
            if(room.Client&&!posting){
                if(!BarterGoods.Allows(get)||amount<=0||amount>Board.MaxStock)return false;
                if(buyer&&(give==0||give==get||count<=0||TradeRoom(get,Purchases)<amount))return false;
                delta=claim?-amount:amount;
                Purchases.TryGetValue(get,out int due);
                next=due+delta;
                if(next<0||next>1000000000)return false;
            }
            var before=Inventory();if(before==null)return false;
            var plan=(InventoryItem[])before.Clone();
            // On a purchase only remove payment. The other side of this exchange
            // remains under Collect even if there is room in the buyer's bag.
            if(!Apply(plan,give,count,buyer?0:get,buyer?0:amount,preferred))return false;
            return SaveChange(id,new Slip{Swap=true,Market=true,Item=give,Amount=count,Received=get,Units=amount,
                Collection=delta,Stage=buyer||get==0?2:3,Partner="barter"},before,plan);
        }
        bool SaveChange(Guid id,Slip change,InventoryItem[] before,InventoryItem[] plan)
        {
            var bag=InventoryManager.Instance.playerBag.itemList;
            bool ok=false,changedBag=false;
            try{
                string file=room.Host?Profiles.ExchangeSlot():null;
                book.Personal[id]=change;
                book.Staging=id;book.HostSlot=file;
                if(!Save())return false;
                changedBag=true;
                for(int i=0;i<before.Length;i++)if(!Same(before[i],plan[i])){
                    if(!Same(before[i],bag[i]))return false;
                    bag[i]=plan[i];if(!Same(bag[i],plan[i]))return false;
                }
                EventHandler.CallUpdateInventoryUI(InventoryLocation.PlayerBagPanel);
                if(room.Host?!Profiles.CommitExchange(file):!Profiles.Checkpoint(false))return false;
                ok=true;
                if(room.Host)book.MarketHead=file;
                else{
                    void Adjust(int item,int units){
                        Purchases.TryGetValue(item,out int current);
                        int left=current+units;
                        if(left==0)Purchases.Remove(item);else Purchases[item]=left;
                    }
                    if(change.Claimed!=null)foreach(var row in change.Claimed)Adjust(row.Key,-row.Value);
                    else if(change.Collection!=0)Adjust(change.Received,change.Collection);
                }
                return true;
            }catch(Exception e){Entry.Warn(Loc.T("以物易物未完成","Barter not completed"),e);return false;}
            finally{
                book.Staging=Guid.Empty;book.HostSlot=null;
                if(!ok){
                    book.Personal.Remove(id);
                    if(changedBag){
                        for(int i=0;i<before.Length;i++)if(!Same(before[i],plan[i]))bag[i]=before[i];
                        EventHandler.CallUpdateInventoryUI(InventoryLocation.PlayerBagPanel);
                    }
                }
                // A failed final rewrite leaves the staging receipt on disk. It is
                // checked against that exact save on open before any later trade.
                Save();
            }
        }
    }
}
