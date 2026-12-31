using Loc=TogetherNotice.LocalText;
using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using Command=TaoyuanTogether.Board.Action;

namespace TaoyuanTogether
{
    internal sealed partial class Panel
    {
        int marketMode,marketFilter,marketPage,marketKind,marketSize=1;
        int prizeSlot=-1,prizePage,prizeCount=1,prizeItem;
        Guid confirmingOrder;
        Command confirmingAction;
        double marketUntil;
        bool prizeConfirm;
        readonly List<Board.Card> filteredOrders=new();
        SharedWorld.BagEntry[] offers=Array.Empty<SharedWorld.BagEntry>();
        void ResetMarket(){
            ResetBarter();
            marketMode=marketFilter=marketPage=prizePage=prizeItem=0;
            prizeSlot=-1;prizeCount=1;itemRefresh=0;prizeConfirm=false;
            confirmingOrder=Guid.Empty;filteredOrders.Clear();
        }
        bool OrderButton(Board.Card v,Command cmd,string word,int x,int y,int width,bool confirm=false,bool enabled=true){
            bool active=confirm&&confirmingOrder==v.Id&&confirmingAction==cmd&&Session.Now<marketUntil;
            if(!Button(x,y,width,37,active?Loc.T("确认","Confirm"):word,!confirm,enabled,active))return false;
            if(confirm&&!active){
                confirmingOrder=v.Id;confirmingAction=cmd;marketUntil=Session.Now+5;
                room.Note(cmd switch{
                    Command.Revoke=>Loc.T("再次确认将清空本单进度。原接单人暂时不能再接此单。","Confirm to clear progress and block reassignment to this player."),
                    Command.Cancel=>Loc.T("再次确认将撤单，奖励退回发布者。","Confirm to cancel and return the reward."),
                    _=>Loc.T("再次确认将放弃本单进度。","Confirm to give up your progress.")
                });return true;
            }
            confirmingOrder=Guid.Empty;room.Board.Act(v,cmd);itemRefresh=0;return true;
        }
        void Market(){
            var b=room.Board;var me=room.Self;
            if(marketMode==1){WorkChoice();return;}
            if(marketMode>=2){BarterPage();return;}
            if(Button(32,130,113,34,Loc.T("农事委托","Farm jobs"),!exchangeTab)){ResetMarket();return;}
            if(Button(151,130,113,34,Loc.T("以物易物","Barter"),exchangeTab)){ResetMarket();exchangeTab=true;return;}
            if(exchangeTab&&b.Income.Count>0&&!b.Trading){
                if(Button(519,130,197,34,Loc.T("待领取","Collect")+"  "+b.Income.Count,true)){marketMode=4;return;}
            }
            if(!(exchangeTab?b.Trading:b.Available)){
                Text(32,225,684,42,room.Gifts.OlderMarket?
                    Loc.T("这个档早于上次市场结算。请读最新同游档再开房。","Load the latest co-op save. This save predates a settlement."):
                    Loc.T("暂时无法核对市场记录，未扣除物品。","Market unavailable. No goods have been taken."),17,Dim,true);
                return;
            }
            if(exchangeTab){StallList();return;}
            void Filter(int i,int x,int w,string label){
                if(Button(x,130,w,34,label,marketFilter==i)){
                    marketFilter=i;marketPage=0;confirmingOrder=Guid.Empty;
                }
            }
            Filter(0,285,62,Loc.T("全部","All"));Filter(1,353,90,Loc.T("我发布的","Posted"));Filter(2,449,90,Loc.T("我接的","Taken"));
            if(Button(552,130,164,34,!me.BagSpace?Loc.T("背包已满","Bag full"):b.Posting?Loc.T("正在提交…","Posting…"):Loc.T("＋ 发布委托","+ Post job"),true,me.BagSpace&&!b.Posting&&me.Can(Rights.Transfer))){
                ResetMarket();marketMode=1;return;
            }
            filteredOrders.Clear();
            foreach(var v in b.Cards)if(marketFilter==0||marketFilter==1&&v.Owner||marketFilter==2&&v.Mine)filteredOrders.Add(v);
            int n=filteredOrders.Count,pages=Math.Max(1,(n+2)/3);
            marketPage=Math.Clamp(marketPage,0,pages-1);
            if(n==0){
                Text(32,236,682,42,marketFilter==2?Loc.T("还没接单，去「全部」看看。","No active job. Browse All jobs."):marketFilter==1?Loc.T("还没有你发布的订单。","You haven't posted a job yet."):Loc.T("暂无农事委托","No jobs posted"),20,Jade,true,true);
                Text(32,282,682,32,Loc.T("大家都能发单。每单限一人，每人同时只能接一单。","Anyone can post. One worker per job and one job per player."),16,Dim,true);
            }
            for(int i=0;i<3;i++){
                int index=marketPage*3+i;if(index>=n)break;
                var v=filteredOrders[index];int y=177+79*i;
                Box(32,y,683,72,v.Mine?Mint:Tan);Box(32,y,4,72,v.Due?Gold:v.Owner?Pine:Jade);
                Text(46,y+3,166,33,v.Title,18,Pine,false,true);
                ItemIcon(v.Item,217,y+5,30);
                string prize=Fit(Parcels.Title(v.Item),133)+" × "+v.Amount;
                Text(253,y+3,218,33,prize,16,Ink);
                string state=v.Refund?Loc.T("待退回","Refund due"):v.Done?Loc.T("已完成 · ","Done · ")+v.Worker:v.Assigned?v.Worker+" · "+v.Count+"/"+v.Required:v.Blocked?Loc.T("已撤回你的接单","Assignment revoked"):Loc.T("等待接单","Available");
                Text(46,y+35,414,29,Fit(Loc.T("发布人 ","By ")+v.Name+"     ·     "+state,404),14,Dim);
                if(v.Assigned){Box(45,y+65,404,3,Line);Box(45,y+65,404f*v.Count/v.Required,3,v.Done?Gold:Jade);}
                if(v.Due)OrderButton(v,Command.Claim,!me.BagSpace?Loc.T("背包已满","Bag full"):v.Refund?Loc.T("领取退款","Get refund"):Loc.T("领取奖励","Collect"),551,y+17,148,false,me.BagSpace&&(v.Refund||me.Can(Rights.Transfer)));
                else if(v.Done)Text(489,y,210,72,Loc.T("等待接单人领取","Claim pending"),15,Jade,true);
                else if(v.Owner){
                    if(v.Assigned)OrderButton(v,Command.Revoke,Loc.T("撤回接单","Reassign"),551,y+17,148,true);
                    else{
                        if(v.CanReset)OrderButton(v,Command.Reset,Loc.T("解除限制","Unblock"),472,y+17,111);
                        OrderButton(v,Command.Cancel,Loc.T("撤单退款","Cancel job"),591,y+17,108,true);
                    }
                }else if(v.Mine)OrderButton(v,Command.GiveUp,Loc.T("放弃接单","Give up"),551,y+17,148,true);
                else{
                    string why=v.Assigned?Loc.T("已被接走","Taken"):v.Blocked?Loc.T("暂不可接","Unavailable"):b.HasJob?Loc.T("已有接单","Job active"):!me.Can(Board.Needed(v.Kind))?Loc.T("缺少权限","No access"):Loc.T("接单","Take job");
                    OrderButton(v,Command.Take,why,551,y+17,148,false,why==Loc.T("接单","Take job"));
                }
            }
            string tip=!me.BagSpace?Parcels.FullBag:!me.Can(Rights.Transfer)?Loc.T("房主未开放「传物与市场」。","Ask the host for Trade & market."):
                room.Host?Loc.T("收付奖励需在农场，会另存同游档。请读最新档。","Pay on the farm. Use the newest farm save next time."):Loc.T("在房主农场干活。同一格只计一次，完成后在这里领取。","Work on the host farm. Each tile counts once. Collect here.");
            Text(32,419,499,35,tip,14,Dim);
            if(Button(536,419,47,34,"‹",false,marketPage>0))marketPage--;
            Text(588,419,75,34,(marketPage+1)+" / "+pages,15,Pine,true);
            if(Button(668,419,47,34,"›",false,marketPage+1<pages))marketPage++;
        }
        void WorkChoice(){
            Text(32,127,388,32,Loc.T("发布农事委托","Post a farm job"),18,Jade,false,true);
            if(Button(582,127,134,33,Loc.T("返回市场","Market"))){ResetMarket();return;}
            Text(32,169,80,34,Loc.T("农事","Task"),15,Ink,false,true);
            for(int i=0;i<Board.Kinds.Length;i++){
                if(Button(116+i*152,168,144,34,Board.Kinds[i],marketKind==i)){
                    marketKind=i;prizeConfirm=false;
                }
            }
            Text(32,209,80,34,Loc.T("格数","Plots"),15,Ink,false,true);
            for(int i=0;i<Board.Sizes.Length;i++){
                if(Button(116+i*122,208,112,34,Board.Sizes[i].ToString(),marketSize==i)){
                    marketSize=i;prizeConfirm=false;
                }
            }
            var bag=MyBag(true);
            if(offers.Length!=bag.Length)offers=new SharedWorld.BagEntry[bag.Length];
            for(int i=0;i<bag.Length;i++){
                var a=bag[i];
                offers[i]=a.Allowed&&(!MarketGoods.Listed(a.Id)||!BarterGoods.Listed(a.Id))?new SharedWorld.BagEntry(a.Id,a.Count,false):a;
            }
            int slot=ShelfGrid(offers,ref prizePage,prizeSlot,251,2,Loc.T("背包奖励","Reward"),out int hover);
            int id=slot>=0?offers[slot].Id:0;
            if(slot!=prizeSlot||id!=prizeItem){prizeSlot=slot;prizeItem=id;prizeCount=1;prizeConfirm=false;}
            string task=Board.Kinds[marketKind]+" "+Board.Sizes[marketSize]+Loc.T(" 格"," plots");
            string desc=hover>=0?Describe(offers[hover]):id==0?Loc.T("从背包点选一份奖励。灰色格不可用。","Pick a reward. Dim slots cannot be used."):Describe(offers[slot]);
            Text(32,348,684,28,Fit(desc,670),15,id==0?Dim:Pine);
            if(id>0){
                int qty=Quantity(prizeCount,Math.Min(20,offers[slot].Count));
                if(qty!=prizeCount){prizeConfirm=false;prizeCount=qty;}
                bool can=room.Self.BagSpace&&room.Gifts.CanSettle&&room.Self.Can(Rights.Transfer)&&!room.Board.Posting&&room.Board.Available;
                string label=!room.Self.BagSpace?Parcels.FullBag:!can?(room.Host?Loc.T("回农场后可发布","Return to farm"):Loc.T("等待可以保存","Wait to save")):
                    !prizeConfirm?Loc.T("发布 · ","Post · ")+task:Loc.T("确认扣下 ","Reserve ")+Fit(Parcels.Title(id),137)+" × "+qty;
                if(Button(382,379,334,40,label,true,can)){
                    if(!prizeConfirm)prizeConfirm=true;
                    else if(room.Board.Publish(marketKind,Board.Sizes[marketSize],slot,id,qty)){ResetMarket();marketFilter=1;}
                    else{prizeConfirm=false;itemRefresh=0;}
                }
            }else{
                Text(32,379,310,40,task,16,Pine,false,true);
                Button(382,379,334,40,Loc.T("选好奖励后发布","Choose a reward"),false,false);
            }
            Text(32,425,684,29,Loc.T("每单一人。奖励先从背包扣下，撤单后可领回。","One worker per job. Rewards are held until completion or cancellation."),14,Dim);
        }
    }
}
