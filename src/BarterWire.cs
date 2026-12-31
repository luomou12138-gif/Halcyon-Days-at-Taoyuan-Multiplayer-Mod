using System;
using System.IO;
using System.Linq;
using Loc=TogetherNotice.LocalText;

namespace TaoyuanTogether
{
    internal sealed partial class Board
    {
        // Each online seller has three slots. Other visitors' private
        // identifiers and balances stay off the broadcast.
        internal void WelcomeBuyer(Member who){SyncHost();SendShops();ProbeSwaps(who);}
        void SendShops(Member target=null)
        {
            if(!room.Host)return;
            foreach(var m in room.People.Values){
                if(m==room.Self||!m.Ready||target!=null&&m!=target)continue;
                PacketTo(m,Action.Stalls,w=>{
                    w.Write(Trading);
                    w.Write((byte)(Trading?Stalls.Count:0));
                    if(!Trading)return;
                    foreach(var p in Stalls){
                        w.Write(p.Id.ToByteArray());w.Write(p.Rev);
                        w.Write(p.Give);w.Write((byte)p.Units);w.Write(p.Want);w.Write((byte)p.Price);
                        w.Write((ushort)p.Stock);w.Write((ushort)p.Limit);
                        w.Write((ushort)ledger.Posts.Find(x=>x.Id==p.Id).Bought(m.Key));w.Write((ushort)p.Held);w.Write(p.Seller);
                    }
                });
            }
        }
        void ShopList(BinaryReader r)
        {
            bool enabled=r.ReadBoolean();int n=r.ReadByte();Packet.Require(n<=MaxStalls*Session.Capacity&&(enabled||n==0));
            Stalls.Clear();
            for(int i=0;i<n;i++){
                var p=new Stall(new Guid(r.Exact(16)),r.ReadInt32(),r.ReadInt32(),r.ReadByte(),r.ReadInt32(),r.ReadByte(),
                    r.ReadUInt16(),r.ReadUInt16(),r.ReadUInt16(),r.ReadUInt16(),r.ReadByte());
                if(p.Seller>=Session.Capacity||Stalls.Count(x=>x.Seller==p.Seller)>=MaxStalls||
                   p.Id==Guid.Empty||p.Rev<=0||Stalls.Any(x=>x.Id==p.Id)||p.Held>p.Stock||
                    !ValidTerms(p.Give,p.Units,p.Want,p.Price,p.Stock,p.Limit)||
                    p.Bought>MaxStock||p.Limit>0&&p.Bought>p.Limit)enabled=false;
                if(enabled)Stalls.Add(p);
            }
            r.End();Trading=enabled&&room.Gifts.Enabled;
            if(!Trading)Stalls.Clear();
        }
        internal bool ExchangeLots(Stall shown,int lots)
        {
            if(!room.Online||shown==null||IsMine(shown)||!Trading||Buying||!room.Self.Can(Rights.Transfer))return false;
            if(lots<=0||lots>shown.Remaining||lots>MaxStock/shown.Price||!Stalls.Contains(shown))
                return Problem(Loc.T("库存或限购已变化，请重新选择。","Stock or limit changed. Check the listing again."));
            var seller=SellerOf(shown);
            if(seller==null||!seller.Can(Rights.Transfer))return Problem(Loc.T("该挂牌已暂停。","This listing is paused."));
            if(!seller.BagSpace)return Problem(Parcels.TheirFullBag);
            if(Parcels.TradeRoom(shown.Give,Income)<lots*shown.Units)
                return Problem(Loc.T("背包空间不足，请先整理背包或领取已有物品。","Make space for your pending goods and this trade."));
            if(!room.Gifts.CanSettle||room.Clock.Planning||!Parcels.Fits(shown.Want,shown.Price*lots,0,0))
                return Problem(Loc.T("请检查付款物品和保存状态。","Check payment and whether you can save."));
            var order=new Intention(Guid.NewGuid(),shown,lots,Session.Now+18);
            request=order;
            if(room.Host){ReserveSwap(room.Self,order.Token,shown.Id,shown.Rev,lots);return request!=null;}
            PacketTo(null,Action.Buy,w=>{
                w.Write(order.Token.ToByteArray());w.Write(shown.Id.ToByteArray());w.Write(shown.Rev);w.Write((ushort)lots);
            });
            return true;
        }
        enum Outcome:byte {Changed,Blocked,Busy,Failed,Done,Full,HostFull}
        void Result(Member who,Guid token,Outcome status){
            if(who==room.Self){OnResult(token,status);return;}
            PacketTo(who,Action.Outcome,w=>{w.Write(token.ToByteArray());w.Write((byte)status);});
        }
        void OnResult(Guid token,Outcome status)
        {
            if(listing?.Job.Token==token){
                listing=null;
                if(status==Outcome.Done){room.Note(Loc.T("上架成功，货物已从背包转入市场。","Listed. Goods moved to market."));return;}
                room.Note(status==Outcome.Full?Parcels.FullBag:status==Outcome.Blocked?
                    Loc.T("房主未开放「传物与市场」。","Trading disabled by the host."):
                    Loc.T("挂牌未完成，请核对物品、空位和挂牌数量。","Not listed. Check stock, space and active listings."));return;
            }
            if(request?.Token!=token)return;
            var order=request;request=null;
            if(status==Outcome.Done){
                room.TradeNotice(order.Terms.Give,order.Lots*order.Terms.Units);
                return;
            }
            room.Note(status switch{
                Outcome.Full=>Parcels.FullBag,
                Outcome.HostFull=>Parcels.TheirFullBag,
                Outcome.Blocked=>Loc.T("房主未开放「传物与市场」。","Trading disabled by the host."),
                Outcome.Busy=>Loc.T("上一笔正在核对，请稍候。","Previous trade still being checked."),
                Outcome.Changed=>Loc.T("挂牌已变化、售罄或达到限购。","Listing changed, sold out or at your limit."),
                _=>Loc.T("交换未完成，请检查背包和保存状态。","Trade not completed. Check your bag and save.")
            });
        }
        void ReserveSwap(Member m,Guid token,Guid id,int rev,int lots,Member checkedSeller=null)
        {
            if(!HostReady||m==null||!m.Ready||!Known(m.Key)||!m.Can(Rights.Transfer)){
                if(m!=null)Result(m,token,Outcome.Blocked);return;
            }
            if(token==Guid.Empty||id==Guid.Empty||lots<1||rev<=0){Result(m,token,Outcome.Changed);return;}
            foreach(var live in ledger.Posts){
                if(live.Id==token){Result(m,token,Outcome.Changed);return;}
                foreach(var old in live.Pending){
                    if(old.Buyer==m.Key){
                        if(m!=room.Self&&old.Token==token&&live.Id==id)AskSwap(m,live,old);
                        else Result(m,token,Outcome.Busy);
                        return;
                    }
                    if(old.Id==token||old.Token==token){Result(m,token,Outcome.Changed);return;}
                }
            }
            var p=ledger.Posts.Find(v=>v.Id==id&&!v.Closed&&v.Rev==rev);
            if(p==null||m.Key==p.Seller||!FreshToken(token)||lots>p.Free||lots>MaxStock/p.Price||p.Limit>0&&lots>p.Limit-p.Bought(m.Key)){
                Result(m,token,Outcome.Changed);if(m!=room.Self)SendShops(m);return;
            }
            var seller=SellerByKey(p.Seller);
            if(seller==null||!seller.Can(Rights.Transfer)||checkedSeller!=null&&seller!=checkedSeller){
                Result(m,token,Outcome.Blocked);return;
            }
            if(!room.Gifts.OpenSlot(m)){Result(m,token,Outcome.Full);return;}
            if(!room.Gifts.OpenSlot(seller)){Result(m,token,Outcome.HostFull);return;}
            if(seller!=room.Self){
                if(checkedSeller==null){CheckSeller(seller,m,p,token,lots);return;}
            }else{
                var proceeds=new System.Collections.Generic.SortedList<int,int>(ownRevenue);
                foreach(var open in ledger.Posts)if(open.Seller=="host"&&open.Pending.Count>0){
                    proceeds.TryGetValue(open.Want,out int pending);
                    proceeds[open.Want]=pending+open.Reserved*open.Price;
                }
                if(Parcels.TradeRoom(p.Want,proceeds)<lots*p.Price){Result(m,token,Outcome.HostFull);return;}
            }
            var hold=new Hold{Id=Guid.NewGuid(),Token=token,Buyer=m.Key,Lots=lots};
            p.Pending.Add(hold);p.Rev++;
            // Persist BEFORE permission to debit. A dropped response cannot reopen stock.
            if(!WriteShop(false)){Result(m,token,Outcome.Failed);return;}
            if(m==room.Self){
                var intent=request;
                bool paid=intent!=null&&intent.Token==token&&intent.Until>Session.Now&&intent.Terms.Id==id&&intent.Lots==lots&&
                    Parcels.TradeRoom(p.Give,Income)>=p.Units*lots&&room.Gifts.Swap(hold.Id,p.Want,p.Price*lots,0,0);
                ConfirmSwap(m,hold.Id,paid);
            }else AskSwap(m,p,hold);
        }
        void AskSwap(Member buyer,Offer p,Hold h)
        {
            PacketTo(buyer,Action.Swap,w=>{
                w.Write(h.Id.ToByteArray());w.Write(h.Token.ToByteArray());w.Write(p.Id.ToByteArray());
                w.Write(p.Give);w.Write((byte)p.Units);w.Write(p.Want);w.Write((byte)p.Price);w.Write((ushort)h.Lots);
            });
        }
        void PrepareSwap(BinaryReader r)
        {
            var id=new Guid(r.Exact(16));var token=new Guid(r.Exact(16));var offer=new Guid(r.Exact(16));
            int give=r.ReadInt32(),units=r.ReadByte(),want=r.ReadInt32(),price=r.ReadByte(),lots=r.ReadUInt16();
            r.End();
            if(!room.Gifts.Enabled)return; // An unreadable wallet cannot deny a prior receipt.
            bool valid=id!=Guid.Empty&&token!=Guid.Empty&&offer!=Guid.Empty&&ValidTerms(give,units,want,price,lots,0)&&lots<=MaxStock/price;
            bool ok=valid&&room.Gifts.SwapReceipt(id,want,price*lots,give,units*lots);
            var intent=request;var p=intent?.Terms;
            if(!ok&&valid&&intent!=null&&intent.Token==token&&Buying&&Trading&&room.Self.Can(Rights.Transfer)&&
                p.Id==offer&&p.Give==give&&p.Units==units&&p.Want==want&&p.Price==price&&intent.Lots==lots&&lots<=p.Remaining){
                var seller=SellerOf(p);
                ok=seller!=null&&seller!=room.Self&&seller.Can(Rights.Transfer)&&seller.BagSpace&&room.Gifts.Swap(id,want,price*lots,give,units*lots);
            }
            if(intent?.Token==token)request=intent with {Until=ok?intent.Until:0};
            PacketTo(null,Action.SwapAck,w=>{w.Write(id.ToByteArray());w.Write(ok);});
        }
        void ConfirmSwap(Member buyer,Guid id,bool paid)
        {
            if(!HostReady||buyer==null||!buyer.Ready)return;
            for(int i=0;i<ledger.Posts.Count;i++){
                var p=ledger.Posts[i];
                var h=p.Pending.Find(v=>v.Id==id&&v.Buyer==buyer.Key);
                if(h==null)continue;
                p.Pending.Remove(h);p.Rev++;
                if(paid){
                    p.Stock-=h.Lots;p.Buyers[h.Buyer]=p.Bought(h.Buyer)+h.Lots;
                    PaySeller(p,p.Want,h.Lots*p.Price);
                    if(buyer==room.Self)AddBalance(p.Give,h.Lots*p.Units);
                }else if(p.Closed){
                    p.Stock-=h.Lots;PaySeller(p,p.Give,h.Lots*p.Units,true);
                }
                if(p.Stock==0)ledger.Posts.RemoveAt(i);
                if(!WriteShop())return;
                Result(buyer,h.Token,paid?Outcome.Done:Outcome.Failed);
                if(p.Seller!="host")DeliverProceeds(SellerByKey(p.Seller));
                else if(paid)room.TradeNotice(p.Want,h.Lots*p.Price,buyer.Name);
                return;
            }
        }
        void ProbeSwaps(Member target=null)
        {
            if(!HostReady||ledger.Posts.Count==0&&ledger.Deposits.Count==0&&ledger.Payable.Count==0)return;
            if(target==null){
                if(Session.Now<nextProbe)return;
                nextProbe=Session.Now+4;
            }
            foreach(var d in ledger.Deposits){
                var seller=target??SellerByKey(d.Post.Seller);
                if(seller!=null&&seller.Ready&&seller.Key==d.Post.Seller)AskDeposit(seller,d);
            }
            if(ledger.Payable.Count>0){
                if(target!=null)DeliverProceeds(target);
                else foreach(var m in room.People.Values)DeliverProceeds(m);
            }
            foreach(var p in ledger.Posts)foreach(var h in p.Pending){
                if(h.Buyer=="host")continue;
                var buyer=target??room.People.Values.FirstOrDefault(x=>x.Key==h.Buyer);
                if(buyer!=null&&buyer.Ready&&buyer.Key==h.Buyer)AskSwap(buyer,p,h);
            }
        }
        void ReadSwap(Action action,Member m,BinaryReader r)
        {
            if(room.Host){
                if(m==null||!m.MarketRate.Allow(Session.Now,25,3))return;
                if(action==Action.ListGoods){StartDeposit(m,ReadListing(r));return;}
                if(action==Action.StockAck){
                    var id=new Guid(r.Exact(16));bool paid=r.ReadBoolean();r.End();FinishDeposit(m,id,paid);return;
                }
                if(action==Action.Withdraw){
                    var id=new Guid(r.Exact(16));int rev=r.ReadInt32();r.End();Withdraw(m,id,rev);return;
                }
                if(action==Action.ProceedsAck){var id=new Guid(r.Exact(16));r.End();SaleAck(m,id);return;}
                if(action==Action.SpaceAck){var nonce=new Guid(r.Exact(16));bool ok=r.ReadBoolean();r.End();SellerSpace(m,nonce,ok);return;}
                if(action==Action.Buy){
                    var token=new Guid(r.Exact(16));var offer=new Guid(r.Exact(16));int version=r.ReadInt32(),lots=r.ReadUInt16();
                    r.End();ReserveSwap(m,token,offer,version,lots);return;
                }
                if(action==Action.SwapAck){
                    var id=new Guid(r.Exact(16));bool ok=r.ReadBoolean();r.End();ConfirmSwap(m,id,ok);return;
                }
            }else{
                if(action==Action.CheckStock){CheckDeposit(r);return;}
                if(action==Action.Proceeds){CreditSale(r);return;}
                if(action==Action.CheckSpace){ReadSpaceQuery(r);return;}
                if(action==Action.Stalls){ShopList(r);return;}
                if(action==Action.Swap){PrepareSwap(r);return;}
                if(action==Action.Outcome){
                    var token=new Guid(r.Exact(16));var outcome=(Outcome)r.ReadByte();
                    r.End();OnResult(token,outcome);return;
                }
            }
            throw new InvalidDataException();
        }
    }
}
