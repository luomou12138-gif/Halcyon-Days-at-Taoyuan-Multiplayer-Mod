using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Loc=TogetherNotice.LocalText;

namespace TaoyuanTogether
{
    internal sealed partial class Board
    {
        // The host associates escrow with the stable visitor key. Only current
        // seat numbers are published in the UI. Offline stalls are suspended.
        sealed class DepositRequest {
            public Guid Token {get;set;}
            public int Slot {get;set;}
            public Offer Post {get;set;}
        }
        sealed class Proceeds {
            public Guid Id {get;set;}
            public string Seller {get;set;}
            public int Item {get;set;}
            public int Count {get;set;}
            public bool Return {get;set;}
        }
        sealed record ListingIntent(DepositRequest Job,double Until);
        ListingIntent listing;
        internal int OwnCount=>Stalls.Count(IsMine);
        internal bool IsMine(Stall card)=>card!=null&&room.Self!=null&&card.Seller==room.Self.Id;
        internal Member SellerOf(Stall card)=>card!=null&&room.People.TryGetValue(card.Seller,out var m)&&m.Ready?m:null;
        Member SellerByKey(string key)=>room.People.Values.FirstOrDefault(m=>m.Ready&&m.Key==key);
        static bool ValidateSellers(Exchange data,HashSet<Guid> ids){
            if(data.Deposits==null||data.Payable==null||data.Deposits.Count>1024||data.Payable.Count>8192)return false;
            var active=new Dictionary<string,int>();
            bool Count(string key){
                active.TryGetValue(key,out int n);
                active[key]=n+1;return n<MaxStalls;
            }
            foreach(var post in data.Posts)if(!post.Closed&&!Count(post.Seller))return false;
            var pending=new HashSet<string>();
            foreach(var d in data.Deposits){
                if(d==null||d.Slot<0||d.Slot>=512||!ids.Add(d.Token)||!Valid(d.Post,ids))return false;
                var p=d.Post;
                if(p.Seller=="host"||p.Closed||p.Rev!=1||p.Stock!=p.Original||p.Pending.Count>0||
                   !pending.Add(p.Seller)||!Count(p.Seller))return false;
            }
            foreach(var c in data.Payable){
                if(c==null||!ids.Add(c.Id)||!Known(c.Seller)||c.Seller=="host"||
                   !BarterGoods.Allows(c.Item)||c.Count<1||c.Count>MaxStock)return false;
            }
            return true;
        }
        internal void LeavingSeller(Member m){
            if(!HostReady||m==null)return;
            spaceChecks.Remove(m.Key);
            SyncHost();SendShops();
        }
        static void WriteListing(BinaryWriter w,DepositRequest d){
            var p=d.Post;
            w.Write(d.Token.ToByteArray());w.Write((ushort)d.Slot);
            w.Write(p.Give);w.Write((byte)p.Units);w.Write(p.Want);w.Write((byte)p.Price);
            w.Write((ushort)p.Original);w.Write((ushort)p.Limit);
        }
        static DepositRequest ReadListing(BinaryReader r){
            var d=new DepositRequest{Token=new Guid(r.Exact(16)),Slot=r.ReadUInt16()};
            var p=d.Post=new Offer{Give=r.ReadInt32(),Units=r.ReadByte(),Want=r.ReadInt32(),Price=r.ReadByte(),
                Original=r.ReadUInt16(),Limit=r.ReadUInt16()};
            p.Stock=p.Original;r.End();
            return d;
        }
        bool RequestListing(Offer p,int slot){
            var job=new DepositRequest{Token=Guid.NewGuid(),Slot=slot,Post=p};
            listing=new ListingIntent(job,Session.Now+18);
            PacketTo(null,Action.ListGoods,w=>WriteListing(w,job));return true;
        }
        void StartDeposit(Member seller,DepositRequest d){
            var p=d.Post;
            if(!HostReady||seller==null||!seller.Ready||seller==room.Self||!Known(seller.Key)||!seller.Can(Rights.Transfer)){
                if(seller!=null)Result(seller,d.Token,Outcome.Blocked);return;
            }
            if(!seller.BagSpace){Result(seller,d.Token,Outcome.Full);return;}
            if(d.Token==Guid.Empty||d.Slot>=512||!ValidTerms(p.Give,p.Units,p.Want,p.Price,p.Stock,p.Limit)||p.Limit>p.Stock||
               ledger.Posts.Count>=1024||ledger.Posts.Count(x=>x.Seller==seller.Key&&!x.Closed)>=MaxStalls){
                Result(seller,d.Token,Outcome.Changed);SendShops(seller);return;
            }
            var old=ledger.Deposits.Find(x=>x.Post.Seller==seller.Key);
            if(old!=null){
                if(old.Token==d.Token)AskDeposit(seller,old);
                else Result(seller,d.Token,Outcome.Busy);
                return;
            }
            if(!FreshToken(d.Token)){Result(seller,d.Token,Outcome.Changed);return;}
            p.Seller=seller.Key;p.Id=Guid.NewGuid();
            ledger.Deposits.Add(d);
            if(WriteShop(false))AskDeposit(seller,d);
        }
        bool FreshToken(Guid token)=>token!=Guid.Empty&&ledger.Deposits.All(d=>d.Token!=token&&d.Post.Id!=token)
            &&ledger.Payable.All(c=>c.Id!=token)&&ledger.Posts.All(p=>p.Id!=token&&p.Pending.All(h=>h.Id!=token&&h.Token!=token));
        void AskDeposit(Member seller,DepositRequest d){
            PacketTo(seller,Action.CheckStock,w=>{w.Write(d.Post.Id.ToByteArray());WriteListing(w,d);});
        }
        void CheckDeposit(BinaryReader r){
            var id=new Guid(r.Exact(16));var d=ReadListing(r);var p=d.Post;
            if(!room.Gifts.Enabled||id==Guid.Empty)return;
            var local=listing?.Job;var terms=local?.Post;
            bool valid=ValidTerms(p.Give,p.Units,p.Want,p.Price,p.Stock,p.Limit)&&p.Limit<=p.Stock;
            bool paid=valid&&room.Gifts.SwapReceipt(id,p.Give,p.Stock*p.Units,0,0);
            if(!paid&&valid&&Trading&&room.Self.Can(Rights.Transfer)&&local!=null&&listing.Until>Session.Now&&
               local.Token==d.Token&&local.Slot==d.Slot&&OwnCount<MaxStalls&&
               terms.Give==p.Give&&terms.Want==p.Want&&terms.Price==p.Price&&terms.Units==p.Units&&
               terms.Stock==p.Stock&&terms.Limit==p.Limit&&Parcels.HasTradeSlot())
                paid=room.Gifts.Swap(id,p.Give,p.Units*p.Stock,0,0,d.Slot);
            if(local?.Token==d.Token)listing=listing with {Until=paid?listing.Until:0};
            PacketTo(null,Action.StockAck,w=>{w.Write(id.ToByteArray());w.Write(paid);});
        }
        void FinishDeposit(Member m,Guid id,bool paid){
            if(!HostReady||m==null||!m.Ready)return;
            var d=ledger.Deposits.Find(v=>v.Post.Id==id&&v.Post.Seller==m.Key);
            if(d==null)return;
            ledger.Deposits.Remove(d);
            if(paid){
                if(m.Can(Rights.Transfer))ledger.Posts.Add(d.Post);
                else PaySeller(d.Post,d.Post.Give,d.Post.Units*d.Post.Stock,true);
            }
            if(!WriteShop())return;
            Result(m,d.Token,!paid?Outcome.Failed:m.Can(Rights.Transfer)?Outcome.Done:Outcome.Blocked);
            DeliverProceeds(m);
        }
        // Seller proceeds and refunds are durable, addressed messages. They
        // stay in host escrow until the seller records the unique credit locally.
        void PaySeller(Offer post,int item,int count,bool refund=false){
            if(count<=0)return;
            if(post.Seller=="host"){AddBalance(item,count);return;}
            ledger.Payable.Add(new Proceeds{Id=Guid.NewGuid(),Seller=post.Seller,Item=item,Count=count,Return=refund});
        }
        void DeliverProceeds(Member m){
            if(!HostReady||m==null||m==room.Self||!m.Ready)return;
            int n=0;
            foreach(var c in ledger.Payable){
                if(c.Seller!=m.Key)continue;
                PacketTo(m,Action.Proceeds,w=>{w.Write(c.Id.ToByteArray());w.Write(c.Item);w.Write((ushort)c.Count);w.Write(c.Return);});
                if(++n>=6)break;
            }
        }
        void CreditSale(BinaryReader r){
            var id=new Guid(r.Exact(16));int item=r.ReadInt32(),count=r.ReadUInt16();bool refund=r.ReadBoolean();r.End();
            if(!room.Gifts.SellerCredit(id,item,count,out bool fresh))return;
            if(fresh){
                if(refund)room.Note(Loc.T("余货已退回市场，请点「待领取」。","Unsold stock returned. Open Collect."));
                else room.TradeNotice(item,count);
            }
            PacketTo(null,Action.ProceedsAck,w=>w.Write(id.ToByteArray()));
        }
        void SaleAck(Member m,Guid id){
            if(!HostReady||m==null||!m.Ready)return;
            int i=ledger.Payable.FindIndex(x=>x.Id==id&&x.Seller==m.Key);
            if(i>=0){ledger.Payable.RemoveAt(i);WriteShop(false);}
        }
        void RecoverHostBuyer(){
            if(!HostReady)return;
            foreach(var p in ledger.Posts.ToArray()){
                var h=p.Pending.Find(x=>x.Buyer=="host");
                if(h==null)continue;
                ConfirmSwap(room.Self,h.Id,room.Gifts.SwapReceipt(h.Id,p.Want,p.Price*h.Lots,0,0));
            }
        }
        // A guest seller confirms space against the actual local bag and
        // uncollected proceeds. No inventory rows travel across the network.
        sealed record SpaceCheck(Member Buyer,Guid Token,Guid Post,int Rev,int Lots,Guid Nonce,double Until);
        readonly Dictionary<string,SpaceCheck> spaceChecks=new();
        void CheckSeller(Member seller,Member buyer,Offer p,Guid token,int lots){
            if(spaceChecks.TryGetValue(seller.Key,out var old)&&old.Until>Session.Now||
               ledger.Posts.Any(x=>x.Seller==seller.Key&&x.Pending.Count>0)||ledger.Payable.Any(x=>x.Seller==seller.Key)){
                Result(buyer,token,Outcome.Busy);DeliverProceeds(seller);return;
            }
            var nonce=Guid.NewGuid();
            spaceChecks[seller.Key]=new SpaceCheck(buyer,token,p.Id,p.Rev,lots,nonce,Session.Now+9);
            PacketTo(seller,Action.CheckSpace,w=>{
                w.Write(nonce.ToByteArray());w.Write(p.Id.ToByteArray());w.Write(p.Rev);w.Write((ushort)lots);
            });
        }
        void ReadSpaceQuery(BinaryReader r){
            var nonce=new Guid(r.Exact(16));var id=new Guid(r.Exact(16));int rev=r.ReadInt32(),lots=r.ReadUInt16();r.End();
            var p=Stalls.Find(x=>x.Id==id&&x.Rev==rev&&IsMine(x));
            bool free=p!=null&&Trading&&room.Gifts.Enabled&&room.Self.Can(Rights.Transfer)&&
                lots>=1&&lots<=p.Free&&lots<=MaxStock/p.Price&&Parcels.TradeRoom(p.Want,Income)>=p.Price*lots;
            PacketTo(null,Action.SpaceAck,w=>{w.Write(nonce.ToByteArray());w.Write(free);});
        }
        void SellerSpace(Member seller,Guid nonce,bool free){
            if(!HostReady||seller==null||!seller.Ready||!spaceChecks.TryGetValue(seller.Key,out var check)||check.Nonce!=nonce)return;
            spaceChecks.Remove(seller.Key);
            var m=check.Buyer;
            if(!room.People.TryGetValue(m.Id,out var live)||live!=m||!m.Ready)return;
            if(!free||Session.Now>check.Until||ledger.Payable.Any(c=>c.Seller==seller.Key)){
                Result(m,check.Token,free?Outcome.Busy:Outcome.HostFull);return;
            }
            ReserveSwap(m,check.Token,check.Post,check.Rev,check.Lots,seller);
        }
    }
}
