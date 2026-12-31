using System;
using UnityEngine;
using Loc=TogetherNotice.LocalText;

namespace TaoyuanTogether
{
    internal sealed partial class Panel
    {
        bool exchangeTab,saleArmed,quoteFits;
        Board.Stall picking,removing;
        int saleSlot=-1,saleGive,saleWant,saleUnits=1,salePrice=1,saleLots=1,saleLimit;
        int stallPage,offerPage,catalogPage,payoutPage,stockQuote,tradeRoom;
        double quoteRefresh;
        void ResetBarter(){
            if(EditingAmount)EndNumber(true);
            stallPage=0;exchangeTab=false;saleArmed=false;saleSlot=-1;picking=removing=null;
            saleGive=saleWant=saleLimit=offerPage=catalogPage=shelfGroup=payoutPage=stockQuote=0;
            saleUnits=salePrice=saleLots=1;quoteRefresh=shelfRefresh=0;loadedGroup=-1;
        }
        void BackToStalls(){int page=stallPage;ResetMarket();stallPage=page;exchangeTab=true;}
        static string TradeName(int id,int count,int width=145)=>Fit(SharedWorld.ItemName(id),width)+" × "+count;
        static readonly Color SlotRim=C(193,173,132),SlotShade=C(220,207,174),SlotFace=C(255,251,232);
        void MarketIcon(int id,int x,int y,int size,bool chosen=false){
            Box(x,y,size,size,chosen?Jade:SlotRim);
            Box(x+2,y+2,size-4,size-4,SlotShade);
            Box(x+3,y+4,size-6,size-7,SlotFace);
            if(id>0)ItemIcon(id,x+6,y+6,size-12);
            else Text(x,y,size,size,"＋",24,Dim,true);
        }
        void StallList()
        {
            var b=room.Board;
            bool allowed=room.Self.Can(Rights.Transfer),space=room.Self.BagSpace;
            int count=b.Income.Count,own=b.OwnCount;
            int pages=Math.Max(1,(b.Stalls.Count+2)/3);
            stallPage=Math.Clamp(stallPage,0,pages-1);
            Text(269,130,107,34,Loc.T("我的 ","Mine ")+own+" / "+Board.MaxStalls,15,Pine,true,true);
            if(Button(382,130,152,34,Loc.T("待领取","Collect")+(count>0?"  "+count:""),count>0,count>0)){
                marketMode=4;payoutPage=0;return;
            }
            string next=!allowed?Loc.T("未开放","Disabled"):!space?Loc.T("背包已满","Bag full"):
                b.Buying?Loc.T("确认中","Pending"):own>=Board.MaxStalls?Loc.T("我的挂牌已满","All slots used"):Loc.T("＋ 新挂牌","+ List goods");
            if(Button(544,130,172,34,next,true,allowed&&space&&!b.Buying&&own<Board.MaxStalls)){
                BackToStalls();marketMode=2;return;
            }
            if(b.Stalls.Count==0){
                Box(32,181,684,222,Tan);
                Text(50,232,648,41,Loc.T("还没有挂牌","No listings yet"),19,Pine,true,true);
                Text(49,278,650,37,count>0?Loc.T("交易所得请在「待领取」中收取。","Your items are ready under Collect."):
                   Loc.T("每人可以挂三单。点击「新挂牌」选择物品。","Everyone has three slots. Choose List goods to get started."),16,Dim,true);
            }
            for(int i=0;i<3&&stallPage*3+i<b.Stalls.Count;i++){
                var p=b.Stalls[stallPage*3+i];int y=175+i*80;
                bool mine=b.IsMine(p);var seller=b.SellerOf(p);
                Box(32,y,684,73,i%2==0?Tan:Paper);
                int left=mine?p.Give:p.Want,right=mine?p.Want:p.Give;
                MarketIcon(left,44,y+9,55);
                Text(111,y+4,188,34,TradeName(left,mine?p.Units:p.Price,118),17,Pine,false,true);
                Text(111,y+37,172,28,mine?Loc.T("我的挂牌","My listing"):Loc.T("卖家  ","Seller  ")+Fit(seller?.Name??"—",110),14,mine?Jade:Dim);
                Text(277,y+13,33,46,"→",20,Jade,true,true);
                MarketIcon(right,318,y+9,55);
                Text(385,y+4,193,34,TradeName(right,mine?p.Price:p.Units,121),17,Pine,false,true);
                string cap=p.Limit==0?Loc.T("不限","No cap"):Loc.T("限购 ","Cap ")+p.Limit;
                string stock=Loc.T("余 ","Left ")+p.Free+Loc.T(" 份","");
                Text(385,y+37,190,28,stock+"  ·  "+cap,14,Dim);
                if(mine){
                    bool armed=removing==p&&Session.Now<marketUntil;
                    if(Button(583,y+16,118,41,armed?Loc.T("确认下架","Confirm"):Loc.T("下架","Delist"),false,true,armed)){
                        if(!armed){removing=p;marketUntil=Session.Now+5;}
                        else{removing=null;b.TakeDown(p);}
                        return;
                    }
                }else{
                    bool sellerOK=seller!=null&&seller.Can(Rights.Transfer);
                    string action=b.Buying?Loc.T("确认中","Pending"):!allowed?Loc.T("未开放","Disabled"):
                        !sellerOK?Loc.T("已暂停","Paused"):!space?Loc.T("背包已满","Bag full"):!seller.BagSpace?Loc.T("卖家满包","Seller full"):
                        p.Remaining>0?Loc.T("交换","Trade"):p.Free==0?Loc.T("结算中","Pending"):Loc.T("已达限购","Cap met");
                    if(Button(583,y+16,118,41,action,true,!b.Buying&&p.Remaining>0&&allowed&&space&&sellerOK&&seller.BagSpace)){
                        picking=p;marketMode=3;quoteRefresh=0;saleLots=1;return;
                    }
                }
            }
            string tip=!space?Parcels.FullBag:!allowed?Loc.T("房主未开放「传物与市场」。","Trading is disabled."):
                Loc.T("交换所得、货款和下架余货都在「待领取」。","Collect trades, payments and returned stock here.");
            Text(32,420,pages>1?443:684,34,tip,14,Dim,pages==1);
            if(pages>1){
                if(Button(486,420,76,34,Loc.T("上页","Prev"),false,stallPage>0)){removing=null;stallPage--;}
                Text(565,420,72,34,(stallPage+1)+" / "+pages,15,Ink,true,true);
                if(Button(640,420,76,34,Loc.T("下页","Next"),false,stallPage+1<pages)){removing=null;stallPage++;}
            }
        }
        void BarterPage(){
            if(marketMode!=4&&!room.Board.Trading){BackToStalls();return;}
            if(marketMode==5||marketMode==6){ChooseGoods(marketMode==6);return;}
            if(Button(597,127,119,33,Loc.T("返回市场","Back"))){BackToStalls();return;}
            if(marketMode==2)PostBarter();
            else if(marketMode==3)TradeBarter();
            else if(marketMode==4)Payout();
        }
        void ItemPicker(int x,int id,int mode){
            bool offer=mode==5;
            string title=offer?Loc.T("每份给出","Give per lot"):Loc.T("每份收取","Ask per lot");
            if(Button(x,173,317,89,"",false,true)){
                EndNumber();marketMode=mode;saleArmed=false;shelfRefresh=0;
            }
            Box(x+1,174,315,85,Tan);
            MarketIcon(id,x+10,184,66);
            Text(x+90,181,194,29,title,14,Dim);
            Text(x+90,210,194,39,id==0?(offer?Loc.T("从背包选择","Select from bag"):Loc.T("从目录选择","Browse catalog")):Fit(SharedWorld.ItemName(id),180),
                18,Pine,false,true);
            Text(x+282,189,27,54,"›",24,Dim,true);
        }
        void PostBarter(){
            Text(32,127,536,34,Loc.T("新挂牌","List goods"),19,Jade,false,true);
            Text(142,128,418,32,Loc.T("点物品更换，点数字可输入","Select goods and click a number to type."),14,Dim);
            ItemPicker(32,saleGive,5);ItemPicker(399,saleWant,6);
            Text(349,181,50,69,"→",24,Jade,true,true);
            bool refresh=Session.Now>=quoteRefresh;
            if(refresh){stockQuote=Parcels.Stock(saleGive);quoteRefresh=Session.Now+.28;}
            Text(33,271,94,36,Loc.T("给出数量","Give"),15,Pine);
            int units=AmountBox(129,271,220,36,QuantityFor.Give,saleUnits,1,Math.Min(99,stockQuote),true);
            Text(400,271,94,36,Loc.T("收取数量","Ask"),15,Pine);
            int price=AmountBox(496,271,220,36,QuantityFor.Want,salePrice,1,saleWant==0?0:99,true);
            int capacity=stockQuote/units;
            Text(33,318,94,36,Loc.T("挂牌份数","Lots"),15,Pine);
            int lots=AmountBox(129,318,135,36,QuantityFor.Stock,saleLots,1,capacity);
            if(Button(270,318,79,36,Loc.T("最多","Max"),false,capacity>0)){
                EndNumber();lots=capacity;
            }
            Text(400,318,94,36,Loc.T("每人限购","Cap each"),15,Pine);
            int limit=AmountBox(496,318,135,36,QuantityFor.Limit,saleLimit,0,lots);
            if(Button(637,318,79,36,Loc.T("不限","No cap"),false,limit!=0||editing==QuantityFor.Limit)){
                EndNumber();limit=0;
            }
            bool changed=units!=saleUnits||price!=salePrice||lots!=saleLots||limit!=saleLimit;
            if(changed||Session.Now>marketUntil)saleArmed=false;
            saleUnits=units;salePrice=price;saleLots=lots;saleLimit=limit;
            bool ready=saleGive>0&&saleWant>0&&capacity>=lots;
            if(refresh||changed)quoteFits=ready&&Parcels.Fits(saleGive,units*lots,0,0,saleSlot);
            string why=!room.Self.Can(Rights.Transfer)?Loc.T("房主未开放市场","Trading disabled"):
                room.Board.Buying?Loc.T("确认中","Pending"):room.Board.OwnCount>=Board.MaxStalls?Loc.T("我的挂牌已满","All slots used"):
                !room.Self.BagSpace?Parcels.FullBag:!room.Board.Trading?Loc.T("市场暂不可用","Market unavailable"):
                saleGive<=0?Loc.T("请选择给出的物品","Pick goods to offer"):saleWant<=0?Loc.T("请选择想换的物品","Pick the payment"):
                !quoteFits?Loc.T("请重新选择背包物品","Check bag stock"):
                BadAmount?Loc.T("请输入范围内的数量","Check the amount"):
                !room.Gifts.CanSettle||room.Clock.Planning?Loc.T("回到农场后挂牌","Return to the farm"):null;
            string info=ready?Loc.T("共扣下 ","Reserve ")+TradeName(saleGive,units*lots,155)+
                Loc.T("     售完可收 ","     Earn up to ")+TradeName(saleWant,price*lots,155):
                Loc.T("挂牌先扣下货物，下架后可领回余货。","Stock is reserved when listed. Delist to reclaim unsold goods.");
            if(BadAmount)info=Loc.T("可输入 ","Enter ")+amountMin+" – "+amountMax;
            Text(32,366,684,34,info,15,BadAmount?Red:Dim,true);
            if(Button(32,409,684,43,why??(saleArmed?Loc.T("确认扣下货物并挂牌","Confirm and reserve stock"):Loc.T("挂牌","List goods")),true,why==null)){
                if(!saleArmed){EndNumber();saleArmed=true;marketUntil=Session.Now+6;return;}
                if(room.Board.ListBarter(saleSlot,saleGive,units,saleWant,price,lots,limit))BackToStalls();
                else{saleArmed=false;quoteRefresh=0;}
            }
        }
        void TradeBarter(){
            var p=picking;var b=room.Board;
            Text(32,126,506,35,Loc.T("以物易物","Barter"),20,Jade,false,true);
            if(p==null||b.IsMine(p)||!b.Stalls.Contains(p)||b.SellerOf(p)?.Can(Rights.Transfer)!=true){
                if(EditingAmount)EndNumber(true);
                Text(32,242,684,40,Loc.T("挂牌已变化或售罄，请返回重新选择。","This offer changed or sold out. Go back and pick again."),16,Red,true);return;
            }
            bool refresh=Session.Now>=quoteRefresh;
            if(refresh){
                stockQuote=Parcels.Stock(p.Want);
                tradeRoom=Parcels.TradeRoom(p.Give,b.Income);
                quoteRefresh=Session.Now+.28;
            }
            bool sellerSpace=b.SellerOf(p)?.BagSpace==true;
            int cap=!room.Self.BagSpace||!sellerSpace?0:Math.Min(p.Remaining,Math.Min(stockQuote/p.Price,tradeRoom/p.Units));
            string blocked=!room.Self.BagSpace?Loc.T("背包已满","Bag full"):!sellerSpace?Loc.T("卖家背包已满","Seller bag full"):
                tradeRoom<p.Units?Loc.T("背包空间不足","Not enough space"):null;
            Box(32,172,684,113,Tan);
            MarketIcon(p.Want,50,187,82);
            Text(147,185,186,27,Loc.T("每份付出","Pay per lot"),14,Dim);
            Text(147,211,200,38,TradeName(p.Want,p.Price,135),18,Pine,false,true);
            Text(147,246,186,26,Loc.T("背包有 ","In bag ")+stockQuote,14,Dim);
            Box(342,226,64,2,C(185,152,86));
            Box(350,208,48,38,Tan);
            Text(350,204,48,43,Loc.T("换","→"),20,Jade,true,true);
            MarketIcon(p.Give,418,187,82);
            Text(516,185,186,27,Loc.T("每份换得","Receive per lot"),14,Dim);
            Text(516,211,191,38,TradeName(p.Give,p.Units,132),18,Pine,false,true);
            Text(516,246,188,26,Loc.T("库存 ","In stock ")+(p.Free*p.Units)+Loc.T(" 件"," items"),14,Dim);
            string availability=p.Limit==0?Loc.T("不限购","No cap"):
                Loc.T("每人限购 ","Limit ")+p.Limit+Loc.T(" 份"," lots")+Loc.T("    已换 ","    Bought ")+p.Bought;
            Text(33,295,196,31,Loc.T("交换份数","Lots to trade"),16,Pine,false,true);
            Text(210,295,506,31,availability+Loc.T("     本次最多 ","     Max now ")+cap+Loc.T(" 份",""),15,Dim,false,false);
            int lots=AmountBox(186,332,257,42,QuantityFor.Buy,saleLots,1,cap,true);
            if(Button(451,332,111,42,Loc.T("最多","Max"),false,cap>0)){EndNumber();lots=cap;}
            saleLots=lots;
            string why=!room.Self.Can(Rights.Transfer)?Loc.T("房主未开放市场","Trading disabled"):
                b.Buying?Loc.T("正在交换…","Trading…"):blocked!=null?blocked:cap==0?Loc.T("付款物品不足","Not enough goods"):
                BadAmount?Loc.T("核对份数","Check lots"):!room.Gifts.CanSettle||room.Clock.Planning?Loc.T("等待保存","Wait to save"):null;
            string totals=Loc.T("付出 ","Pay ")+TradeName(p.Want,p.Price*lots,111)+
                Loc.T("    换得 ","    Get ")+TradeName(p.Give,p.Units*lots,111);
            if(BadAmount)totals=Loc.T("请输入 1 到 ","Enter 1 to ")+cap+Loc.T(" 之间的份数。"," lots.");
            Rule(390);
            Text(32,395,467,31,blocked!=null?(sellerSpace?Loc.T("请先腾出足够的背包空位。","Free room for this trade first."):Parcels.TheirFullBag):cap==0?Loc.T("请准备好付款物品后再交换。","Bring enough goods to pay for a lot."):totals,
                15,BadAmount?Red:Pine,false,true);
            Text(32,425,466,26,Loc.T("成交后请在市场「待领取」中收取物品。","Choose Collect in Market after trading."),14,Dim);
            if(Button(515,399,201,50,why??Loc.T("确认交换","Confirm trade"),true,why==null)){
                EndNumber();
                if(b.ExchangeLots(p,lots))BackToStalls();else quoteRefresh=0;
            }
        }
        void Payout(){
            var b=room.Board;var money=b.Income;
            Text(32,127,393,34,Loc.T("待领取    ·    物品、货款与退款","Collect goods and payments"),18,Jade,false,true);
            if(money.Count==0){
                Text(32,243,684,39,Loc.T("已经全部收进背包。","Everything has been collected."),17,Pine,true);return;
            }
            const int n=4;
            int pages=(money.Count+n-1)/n;
            payoutPage=Math.Clamp(payoutPage,0,pages-1);
            bool can=room.Self.BagSpace&&room.Gifts.CanSettle&&!room.Clock.Planning&&!b.Buying;
            if(money.Count>1&&Button(437,127,152,33,Loc.T("全部收取","Collect all"),true,can)){
                if(b.CollectReady())itemRefresh=0;
                return;
            }
            for(int i=0;i<n;i++){
                int index=payoutPage*n+i;
                if(index>=money.Count)break;
                int item=money.Keys[index],due=money.Values[index],y=175+i*59;
                Box(32,y,684,53,Tan);ItemIcon(item,44,y+5,42);
                Text(101,y,394,53,TradeName(item,due,249),16,Pine,false,true);
                if(Button(508,y+7,192,39,Loc.T("收进背包","Collect"),true,can)){
                    int qty=Math.Min(due,Parcels.RoomFor(item));
                    if(qty==0)room.Note(Loc.T("请先整理背包，余货保留在这里。","Make room in your bag. Goods are safe here."));
                    else if(b.CollectBarter(item,qty))itemRefresh=0;
                    return;
                }
            }
            Text(32,420,487,34,!room.Self.BagSpace?Loc.T("背包已满。物品留在这里，腾出一格再领。","Bag full. Free a slot. Your goods stay here."):can?Loc.T("装不下的部分继续保留在这里。","Anything that won't fit stays here."):room.Host?Loc.T("回到农场，等可以保存时再领取。","Return to the farm when saving is available."):Loc.T("请等当前操作完成再领取。","Finish the current action to collect."),14,Dim);
            if(Button(536,420,47,34,"‹",false,payoutPage>0))payoutPage--;
            Text(588,420,75,34,(payoutPage+1)+" / "+pages,15,Pine,true);
            if(Button(668,420,47,34,"›",false,payoutPage+1<pages))payoutPage++;
        }
    }
}
