using System;
using System.IO;
using System.Linq;
using X.Inventory;
using Loc=TogetherNotice.LocalText;

namespace TaoyuanTogether
{
    internal sealed partial class Parcels
    {
        // A full bag disables new trades even if paying would free a slot. Never
        // assume future space. Only the usable range of an upgraded bag counts.
        // The first real item is covered by the loan weapon on a mine trip.
        // A market quote, automatic payment or parcel must not spend it.
        internal static int TradeStart=>Session.I?.Mine.FirstSlot==true?1:0;
        internal static bool HasTradeSlot(){
            var im=InventoryManager.Instance;var list=im?.playerBag?.itemList;
            if(list==null||im.playerBagSize<1||im.playerBagSize>512||im.playerBagSize>list.Count)return false;
            for(int i=TradeStart,n=im.playerBagSize;i<n;i++)if(list[i].itemID<=0)return true;
            return false;
        }
        internal static string FullBag=>Loc.T("背包已满，腾出一格后可交易。","Bag full. Free a slot to trade.");
        internal static string TheirFullBag=>Loc.T("对方背包已满，暂不能交易。","Their bag is full. Try again later.");
        internal static string FullTrade=>Loc.T("有一方背包已满，交易已取消。","Trade canceled. One bag is full.");
        internal bool OpenSlot(Member m)=>m!=null&&(m==room.Self?HasTradeSlot():m.BagSpace);

        // Reliable on change only. Peers see one bit of state, not stock, bag
        // contents or player progress. Both ends recheck before an actual debit.
        double spaceAt;
        void PollSpace(){
            if(Session.Now<spaceAt||room.Self==null)return;
            spaceAt=Session.Now+.25;
            bool available=HasTradeSlot();
            if(available==room.Self.BagSpace)return;
            room.Self.BagSpace=available;
            if(room.Host)RelaySpace(room.Self);
            else room.Send(Op.TradeSpace,w=>w.Write(available));
        }
        void RelaySpace(Member m){
            room.Cast(Op.TradeSpace,w=>{w.Write(m.Id);w.Write(m.BagSpace);},m);
            if(m.BagSpace)return;
            // Only pending invitations can be canceled. Already-paid receipts
            // keep their original delivery/recovery path.
            foreach(var q in requests.Where(x=>x.For(m)).ToArray())Cancel(q,FullTrade);
        }
        internal void ReadSpace(Member sender,BinaryReader r){
            if(room.Host){
                bool free=r.ReadBoolean();r.End();
                if(sender.BagSpace==free||!sender.SpaceRate.Allow(Session.Now,9,1))return;
                sender.BagSpace=free;RelaySpace(sender);
            }else{
                byte who=r.ReadByte();bool free=r.ReadBoolean();r.End();
                if(room.People.TryGetValue(who,out var m)&&m!=room.Self)m.BagSpace=free;
            }
        }

        // A purchase is collected later, but its entire quantity must fit now.
        // Account for earlier uncollected purchases, without touching the bag.
        internal static int TradeRoom(int id,System.Collections.Generic.SortedList<int,int> prior){
            var bag=Inventory();
            if(bag==null||!bag.Any(p=>p.itemID<=0))return 0;
            if(prior!=null)foreach(var row in prior)
                if(!Apply(bag,0,0,row.Key,row.Value,-1))return 0;
            return RoomFor(id,bag);
        }
    }
}
