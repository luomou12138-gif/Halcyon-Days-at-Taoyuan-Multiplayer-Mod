using System;
using UnityEngine;
using Loc=TogetherNotice.LocalText;

namespace TaoyuanTogether
{
    internal sealed partial class Panel
    {
        enum QuantityFor {None,Give,Want,Stock,Limit,Buy}
        QuantityFor editing;
        string marketDigits="";
        int originalValue,amountMin,amountMax;
        bool EditingAmount=>focus==WriteTo.TradeAmount&&editing!=QuantityFor.None;
        void ActivateNumber(QuantityFor code,int value,int min,int max){
            if(max<min)return;
            if(EditingAmount)EndNumber();
            editing=code;originalValue=value;amountMin=min;amountMax=max;
            marketDigits=value.ToString();Focus(WriteTo.TradeAmount);selected=true;
            saleArmed=false;
        }
        void EndNumber(bool restore=false){
            if(!EditingAmount){editing=QuantityFor.None;return;}
            int next=restore||!int.TryParse(marketDigits,out int typed)?originalValue:typed;
            int amount=Math.Clamp(next,amountMin,Math.Max(amountMax,amountMin));
            switch(editing){
                case QuantityFor.Give:saleUnits=amount;break;
                case QuantityFor.Want:salePrice=amount;break;
                case QuantityFor.Limit:saleLimit=amount;break;
                case QuantityFor.Buy:case QuantityFor.Stock:saleLots=amount;break;
            }
            editing=QuantityFor.None;marketDigits="";Focus(WriteTo.None);
            quoteRefresh=0;saleArmed=false;
        }
        // Typing updates the quote. Enter only completes editing. It never sends a trade.
        int AmountBox(int x,int y,int width,int height,QuantityFor code,int value,int min,int max,bool step=false){
            int cap=Math.Max(min,max);value=Math.Clamp(value,min,cap);
            bool active=EditingAmount&&editing==code;
            if(active){
                amountMin=min;amountMax=cap;
                if(int.TryParse(marketDigits,out int typed))value=Math.Clamp(typed,min,cap);
            }
            bool can=max>=min;
            if(step&&Button(x,y,42,height,"−",false,can&&value>min)){
                EndNumber();value--;active=false;
            }
            int l=step?x+47:x,w=step?width-94:width;
            if(Button(l,y,w,height,"",false,can)){
                if(!active)ActivateNumber(code,value,min,max);
                else selected=true;
            }
            string title=active?marketDigits+(selected||((Session.Now-openedAt)%1.0)>.56?"":"|"):
                !can?"0":value==0?Loc.T("不限","No limit"):value.ToString();
            Box(l,y,w,height,active?Gold:C(205,194,160));
            Box(l+1,y+1,w-2,height-2,active?selected?Mint:Jade:Cream);
            Text(l+2,y,w-4,height,title,code==QuantityFor.Buy?21:17,active&&!selected?Cream:Pine,true,true);
            if(step&&Button(x+width-42,y,42,height,"+",false,can&&value<cap)){
                EndNumber();value++;
            }
            return value;
        }
        bool BadAmount{
            get{
                if(!EditingAmount)return false;
                return !int.TryParse(marketDigits,out int n)||n<amountMin||n>amountMax;
            }
        }
    }
}
