using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Loc=TogetherNotice.LocalText;

namespace TaoyuanTogether
{
    internal sealed partial class Board
    {
        internal const int MaxStalls=3,MaxStock=9999;
        internal sealed record Stall(Guid Id,int Rev,int Give,int Units,int Want,int Price,int Stock,int Limit,int Bought,int Held,byte Seller=0)
        {
            internal int Free=>Stock-Held;
            internal int Remaining=>Math.Max(0,Limit==0?Free:Math.Min(Free,Limit-Bought));
        }
        sealed class Hold
        {
            public Guid Id {get;set;}
            public Guid Token {get;set;}
            public string Buyer {get;set;}
            public int Lots {get;set;}
        }
        sealed class Offer
        {
            public Guid Id {get;set;}
            public string Seller {get;set;}="host"; // v0.7.3.1 only had host listings.
            public int Rev {get;set;}=1;
            public int Give {get;set;}
            public int Units {get;set;}
            public int Want {get;set;}
            public int Price {get;set;}
            public int Stock {get;set;}
            public int Original {get;set;}
            public int Limit {get;set;}
            public bool Closed {get;set;}
            public Dictionary<string,int> Buyers {get;set;}=new();
            public List<Hold> Pending {get;set;}=new();
            internal int Reserved=>Pending.Sum(h=>h.Lots);
            internal int Free=>Stock-Reserved;
            internal int Bought(string key)=>Buyers.TryGetValue(key,out var n)?n:0;
            internal Stall ViewFor(string key,byte seat=0)=>new(Id,Rev,Give,Units,Want,Price,Stock,Limit,Bought(key),Reserved,seat);
        }
        sealed class HostChange
        {
            public Guid Id {get;set;}
            public Offer Post {get;set;}
            public int Collect {get;set;}
            public Dictionary<int,int> Claimed {get;set;}
            public int Amount {get;set;}
        }
        sealed class Exchange
        {
            public List<Offer> Posts {get;set;}=new();
            public List<DepositRequest> Deposits {get;set;}=new();
            public List<Proceeds> Payable {get;set;}=new();
            public Dictionary<int,int> Balance {get;set;}=new();
            public HostChange Stage {get;set;}
        }
        sealed record Intention(Guid Token,Stall Terms,int Lots,double Until);
        Exchange ledger;
        string shopPath;
        double nextProbe;
        Intention request;
        internal bool Buying=>request!=null&&Session.Now<request.Until||listing!=null&&Session.Now<listing.Until;
        internal bool Trading{get;private set;}
        internal readonly List<Stall> Stalls=new();
        readonly SortedList<int,int> ownRevenue=new();
        internal SortedList<int,int> Income=>room.Client?room.Gifts.Purchases:ownRevenue;
        void CloseShop()
        {
            shopPath=null;ledger=null;Stalls.Clear();ownRevenue.Clear();Trading=false;request=null;listing=null;spaceChecks.Clear();nextProbe=0;
        }
        internal static bool ValidTerms(int give,int units,int want,int price,int stock,int limit)
            =>give!=want&&BarterGoods.Allows(give)&&BarterGoods.Allows(want)&&
              units>0&&units<=99&&price>0&&price<=99&&stock>=1&&stock<=MaxStock&&
              stock<=MaxStock/units&&limit>=0&&limit<=MaxStock;
        static bool Valid(Offer post,HashSet<Guid> ids)
        {
            if(post==null||!Known(post.Seller)||!ids.Add(post.Id)||post.Rev<=0||post.Rev>=int.MaxValue-1||
                !ValidTerms(post.Give,post.Units,post.Want,post.Price,post.Original,post.Limit)||
                post.Limit>post.Original||post.Stock<=0||post.Stock>post.Original||
                post.Buyers==null||post.Pending==null||post.Pending.Count>MaxStock||post.Buyers.Count>MaxStock||
                post.Buyers.Any(p=>!Known(p.Key)||p.Key==post.Seller||p.Value<=0||p.Value>post.Original||
                    post.Limit>0&&p.Value>post.Limit))return false;
            var who=new HashSet<string>();
            foreach(var h in post.Pending){
                if(h==null||!ids.Add(h.Id)||!ids.Add(h.Token)||!Known(h.Buyer)||h.Buyer==post.Seller||
                    !who.Add(h.Buyer)||h.Lots<=0||h.Lots>post.Stock||h.Lots>MaxStock/post.Price||
                    post.Limit>0&&post.Bought(h.Buyer)+h.Lots>post.Limit)return false;
            }
            int sold=post.Buyers.Values.Sum();
            return post.Free>=0&&(post.Closed?post.Free==0&&sold+post.Stock<=post.Original:sold+post.Stock==post.Original);
        }
        static bool Valid(Exchange data)
        {
            if(data==null||data.Balance==null||data.Posts==null||data.Posts.Count>1024||
               data.Balance.Any(x=>!BarterGoods.Allows(x.Key)||x.Value<=0||x.Value>1000000000))return false;
            var ids=new HashSet<Guid>{Guid.Empty};
            foreach(var p in data.Posts)if(!Valid(p,ids))return false;
            if(!ValidateSellers(data,ids))return false;
            int live=data.Posts.Count(p=>p.Seller=="host"&&!p.Closed);
            var s=data.Stage;
            if(s==null)return true;
            if(!ids.Add(s.Id))return false;
            if(s.Claimed!=null)return s.Post==null&&s.Collect==0&&s.Amount==0&&s.Claimed.Count>0&&s.Claimed.Count<=512&&
                s.Claimed.All(row=>row.Value>0&&row.Value<=MaxStock&&data.Balance.TryGetValue(row.Key,out int ready)&&ready>=row.Value);
            if(s.Amount<1||s.Amount>MaxStock)return false;
            return s.Post==null?
                data.Balance.TryGetValue(s.Collect,out var n)&&n>=s.Amount:
                s.Post.Seller=="host"&&live<MaxStalls&&s.Collect==0&&Valid(s.Post,ids)&&s.Post.Stock==s.Post.Original&&
                s.Post.Pending.Count==0&&!s.Post.Closed&&s.Amount==s.Post.Units*s.Post.Stock;
        }
        void OpenShop()
        {
            CloseShop();
            if(!room.Host||!room.Gifts.Enabled||room.Gifts.OlderMarket)return;
            shopPath=Path.Combine(Profiles.HostFolder,Profiles.World.ToString("N")+".barter.json");
            try{
                if(File.Exists(shopPath)&&new FileInfo(shopPath).Length>8*1024*1024)throw new InvalidDataException();
                var data=File.Exists(shopPath)?JsonSerializer.Deserialize<Exchange>(File.ReadAllText(shopPath)):new Exchange();
                if(!Valid(data))throw new InvalidDataException("Invalid barter journal");
                ledger=data;Trading=true;
                if(ledger.Stage!=null)ReconcileHost();
                else SyncHost();
                RecoverHostBuyer();
            }catch(Exception e){CloseShop();Entry.Warn(Loc.T("挂牌记录异常，已保留原文件","Barter data unavailable. Original retained."),e);}
        }
        void SyncHost()
        {
            Stalls.Clear();ownRevenue.Clear();
            if(!Trading||ledger==null)return;
            foreach(var p in ledger.Posts){
                if(p.Closed)continue;
                var seller=SellerByKey(p.Seller);
                if(seller!=null)Stalls.Add(p.ViewFor("host",seller.Id));
            }
            foreach(var value in ledger.Balance)ownRevenue.Add(value.Key,value.Value);
        }
        bool WriteShop(bool publish=true)
        {
            if(!room.Host||!Trading||ledger==null)return false;
            try{
                if(!Valid(ledger))throw new InvalidDataException("Incomplete barter commit");
                Profiles.SafeWrite(shopPath,JsonSerializer.Serialize(ledger));
            }catch(Exception e){
                Trading=false;SyncHost();SendShops();
                Entry.Warn(Loc.T("保存挂牌失败","Could not save barter"),e);
                room.Note(Loc.T("挂牌暂停。重开房间时将核对上一笔存档。","Barter paused. Reopen the room to check the last save."),7);return false;
            }
            SyncHost();if(publish)SendShops();
            return true;
        }
        int Balance(int id)=>ledger.Balance.TryGetValue(id,out var n)?n:0;
        void AddBalance(int item,int units)
        {
            if(units==0)return;
            int next=checked(Balance(item)+units);
            if(next==0)ledger.Balance.Remove(item);
            else ledger.Balance[item]=next;
        }
        bool ReconcileHost()
        {
            var op=ledger.Stage;
            if(op==null)return false;
            var post=op.Post;
            bool committed=op.Claimed!=null?room.Gifts.Collected(op.Id,op.Claimed):
                post!=null?room.Gifts.SwapReceipt(op.Id,post.Give,op.Amount,0,0):
                room.Gifts.SwapReceipt(op.Id,0,0,op.Collect,op.Amount);
            if(committed){
                if(op.Claimed!=null)foreach(var row in op.Claimed)AddBalance(row.Key,-row.Value);
                else if(post!=null)ledger.Posts.Add(post);else AddBalance(op.Collect,-op.Amount);
            }
            ledger.Stage=null;
            return WriteShop(committed&&post!=null)&&committed;
        }
        bool HostReady=>room.Online&&room.Host&&Trading&&ledger!=null&&ledger.Stage==null&&!room.Gifts.OlderMarket;
        bool Problem(string text){room.Note(text,5);return false;}
        internal bool ListBarter(int slot,int give,int units,int want,int price,int lots,int limit)
        {
            if(!Trading||!room.Online||Buying||room.Host&&!HostReady||!room.Self.Can(Rights.Transfer)||slot<0||slot>=512)return false;
            if(!Parcels.HasTradeSlot())return Problem(Parcels.FullBag);
            if(OwnCount>=MaxStalls)return Problem(Loc.T("最多同时挂三单，请先下架一单。","Three listings are active. Remove one first."));
            if(!ValidTerms(give,units,want,price,lots,limit)||limit>lots)
                return Problem(Loc.T("只能交换不同的普通物品。请检查数量与限购。","Choose two different allowed items and check quantities."));
            if(!room.Gifts.CanSettle||room.Clock.Planning||!Parcels.Fits(give,units*lots,0,0,slot))
                return Problem(Loc.T("请回农场，确认库存充足且可以保存。","Be on the farm with enough stock and ready to save."));
            var p=new Offer{Id=Guid.NewGuid(),Give=give,Units=units,Want=want,Price=price,Stock=lots,Original=lots,Limit=limit};
            if(room.Client)return RequestListing(p,slot);
            var op=new HostChange{Id=Guid.NewGuid(),Post=p,Amount=units*lots};
            ledger.Stage=op;
            if(!WriteShop(false))return false;
            room.Gifts.Swap(op.Id,give,op.Amount,0,0,slot);
            if(!ReconcileHost())return Problem(Loc.T("未能确认挂牌，请核对存档后再试。","Listing not confirmed. Check your save and try again."));
            room.Note(Loc.T("上架成功，货物已从背包转入市场。","Listed. Stock moved from your bag to the market."));return true;
        }
        internal bool TakeDown(Stall card)
        {
            if(!Trading||!room.Online||card==null||!IsMine(card)||!Stalls.Contains(card))return false;
            if(room.Client){
                PacketTo(null,Action.Withdraw,w=>{w.Write(card.Id.ToByteArray());w.Write(card.Rev);});
                return true;
            }
            return Withdraw(room.Self,card.Id,card.Rev);
        }
        bool Withdraw(Member who,Guid post,int rev){
            if(!HostReady||who==null||!who.Ready)return false;
            var p=ledger.Posts.Find(k=>!k.Closed&&k.Seller==who.Key&&k.Id==post&&k.Rev==rev);
            if(p==null){SendShops(who);return false;}
            // A disconnected buyer may already have saved. Only unreserved stock
            // is returned immediately. The rest settles with the same transaction ID.
            int unsold=p.Free;
            PaySeller(p,p.Give,p.Units*unsold,true);p.Stock-=unsold;p.Closed=true;p.Rev++;
            if(p.Stock==0)ledger.Posts.Remove(p);
            if(!WriteShop())return false;
            if(who!=room.Self){DeliverProceeds(who);return true;}
            room.Note(p.Stock>0?Loc.T("已下架。余货已放入「待领取」，未确认的交易将在重连时核对。","Removed. Unreserved goods are ready. Pending trades resolve on rejoin."):
                Loc.T("已下架，请在「待领取」里取回余货。","Removed. Find your unsold stock under Collect."));return true;
        }
        // Still an explicit collection. Only the rows that fit share one native
        // save and receipt. A partial or failed claim leaves the rest in the ledger.
        internal bool CollectReady(){
            if(!room.Online||Buying||Income.Count==0||!room.Gifts.CanSettle||
               room.Clock.Planning||room.Finishing||room.Host&&!HostReady)return false;
            if(!Parcels.HasTradeSlot())return Problem(Parcels.FullBag);
            var rows=Parcels.PlanCollection(Income);
            if(rows.Count==0)return Problem(Loc.T("背包已满，物品仍在市场。","Bag full. Your goods are safe in the market."));
            Guid id=Guid.NewGuid();
            if(room.Host){
                ledger.Stage=new HostChange{Id=id,Claimed=rows};
                if(!WriteShop(false))return false;
            }
            bool saved=room.Gifts.TakeCollection(id,rows);
            if(room.Host)saved=ReconcileHost();
            if(!saved)return Problem(Loc.T("未能确认领取，请核对背包和市场。","Collection not confirmed. Check your bag and market."));
            room.Note(Income.Count==0?Loc.T("已全部收进背包。","All goods collected."):
                Loc.T("已收进背包，装不下的部分留在市场。","Collected what fits. The rest stays in the market."));return true;
        }
        internal bool CollectBarter(int item,int amount)
        {
            if(!Parcels.HasTradeSlot())return Problem(Parcels.FullBag);
            if(room.Client){
                if(!room.Online||Buying||!room.Gifts.CollectPurchase(item,amount))
                    return Problem(Loc.T("暂时无法领取，请检查背包或稍后再试。物品仍在市场。","Make room or try again when saving is available. Your items are safe here."));
                room.Note(Loc.T("已领到背包  ","Collected  ")+SharedWorld.ItemName(item)+" × "+amount);return true;
            }
            if(!HostReady||amount<=0||amount>MaxStock||amount>Balance(item)||!BarterGoods.Allows(item))return false;
            if(!room.Gifts.CanSettle||room.Clock.Planning||!Parcels.Fits(0,0,item,amount))
                return Problem(Loc.T("请回到农场，确保能保存并留出背包空间。","Return to the farm with bag space and wait until you can save."));
            var op=new HostChange{Id=Guid.NewGuid(),Collect=item,Amount=amount};
            ledger.Stage=op;
            if(!WriteShop(false))return false;
            room.Gifts.Swap(op.Id,0,0,item,amount);
            if(!ReconcileHost())return Problem(Loc.T("未能确认领取，请核对存档后再试。","Collection not confirmed. Check your save and try again."));
            room.Note(Loc.T("已收进背包  ","Collected  ")+SharedWorld.ItemName(item)+" × "+amount);
            return true;
        }
    }
}
