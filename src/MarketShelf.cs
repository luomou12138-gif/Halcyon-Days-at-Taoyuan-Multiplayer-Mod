using System;
using UnityEngine;
using X.Inventory;
using Loc=TogetherNotice.LocalText;

namespace TaoyuanTogether
{
    internal sealed partial class Panel
    {
        static string Describe(SharedWorld.BagEntry p,bool catalog=false)
        {
            if(p.Id<=0)return Loc.T("空格","Empty");
            return SharedWorld.ItemName(p.Id)+(catalog?"":"   × "+p.Count)+
                (p.Allowed?"":Loc.T("     不可用于市场","     Ineligible"));
        }
        int ShelfGrid(SharedWorld.BagEntry[] list,ref int page,int selected,float top,int rows,string title,out int hover)
        {
            int n=10*rows,pages=Math.Max(1,(list.Length+n-1)/n);
            page=Math.Clamp(page,0,pages-1);hover=-1;
            if(selected<0||selected>=list.Length||selected/n!=page||!list[selected].Allowed)selected=-1;
            for(int i=0;i<n;i++){
                int slot=i+page*n;
                float x=32+i%10*55,y=top+i/10*48;
                if(slot>=list.Length){Box(x,y,51,44,Tan);continue;}
                var p=list[slot];bool active=slot==selected;
                if(p.Id>0&&R(x,y,51,44).Contains(Event.current.mousePosition))hover=slot;
                if(Button(x,y,51,44,"",active,p.Allowed))selected=slot;
                Box(x+2,y+2,47,40,active?C(255,237,175):p.Allowed?Cream:Tan);
                if(p.Id<=0)continue;
                ItemIcon(p.Id,x+8,y+3,35);
                if(!p.Allowed)Box(x+2,y+2,47,40,new Color(.72f,.71f,.65f,.57f));
                if(p.Count>1){
                    string number=p.Count.ToString();
                    float w=Math.Min(49,8+number.Length*8);
                    Box(x+49-w,y+25,w,17,Tag);
                    Text(x+49-w,y+24,w,18,number,12,Cream,true,true);
                }
            }
            float h=48*rows-4,mid=top+h/2;
            Box(591,top,125,h,Tan);
            Text(595,mid-45,117,24,title,15,Pine,true,true);
            Text(595,mid-21,117,23,(page+1)+" / "+pages,14,Ink,true);
            if(Button(598,mid+6,51,35,"‹",false,page>0)){page--;selected=-1;}
            if(Button(657,mid+6,51,35,"›",false,page+1<pages)){page++;selected=-1;}
            return selected;
        }
        double shelfRefresh;
        SharedWorld.BagEntry[] shelfBag=Array.Empty<SharedWorld.BagEntry>();
        SharedWorld.BagEntry[] groupGoods=Array.Empty<SharedWorld.BagEntry>();
        int shelfGroup,loadedGroup=-1;
        void ChooseGoods(bool catalog){
            Text(32,127,526,34,catalog?Loc.T("选择想收到的物品","What would you like to receive?"):Loc.T("从背包选择要给出的物品","Choose goods from your bag"),18,Jade,false,true);
            if(Button(582,127,134,33,Loc.T("返回挂牌","Back"))){marketMode=2;return;}
            if(catalog){
                for(int k=0;k<BarterGoods.Groups.Length;k++){
                    if(Button(32+k*76,170,72,33,BarterGoods.Groups[k],shelfGroup==k)){
                        shelfGroup=k;catalogPage=0;
                    }
                }
                if(loadedGroup!=shelfGroup){
                    var ids=BarterGoods.Shelf[shelfGroup];
                    groupGoods=new SharedWorld.BagEntry[ids.Length];
                    for(int j=0;j<ids.Length;j++)groupGoods[j]=new SharedWorld.BagEntry(ids[j],1,BarterGoods.Allows(ids[j]));
                    loadedGroup=shelfGroup;
                }
            }else{
                Text(32,170,684,33,Loc.T("普通材料、农产和制作成品可换。同种物品可从多格合并扣取。","Use ordinary resources, produce and crafts. Matching stacks can be combined."),15,Dim);
                if(Session.Now>=shelfRefresh){
                    shelfRefresh=Session.Now+.25;
                    var im=InventoryManager.Instance;var bag=im?.playerBag?.itemList;
                    int n=bag==null?0:Math.Min(im.playerBagSize,bag.Count);
                    if(shelfBag.Length!=n)shelfBag=new SharedWorld.BagEntry[n];
                    for(int i=0;i<n;i++){
                        var p=bag[i];
                        shelfBag[i]=i>=Parcels.TradeStart&&p.itemID>0&&p.itemAmount>0?new SharedWorld.BagEntry(p.itemID,p.itemAmount,BarterGoods.Stack(p)):default;
                    }
                }
            }
            var goods=catalog?groupGoods:shelfBag;
            int page=catalog?catalogPage:offerPage;
            int selected=ShelfGrid(goods,ref page,-1,213,4,catalog?Loc.T("物品目录","Catalog"):Loc.T("我的背包","My bag"),out int hover);
            if(catalog)catalogPage=page;else offerPage=page;
            bool same=hover>=0&&goods[hover].Id==(catalog?saleGive:saleWant);
            string tip=hover>=0?Describe(goods[hover],catalog)+(same?Loc.T("   请选不同的物品","   Choose different goods"):""):
                Loc.T("点击选择。关键、活动、DLC 和特殊物品不能挂牌。","Click to select. Key, event, DLC and special items are excluded.");
            Text(32,410,684,40,Fit(tip,680),16,same?Red:Dim);
            if(selected<0)return;
            int item=goods[selected].Id;
            if(item==(catalog?saleGive:saleWant)){
                room.Note(Loc.T("请选两种不同的物品。","Choose two different items."));return;
            }
            if(catalog){saleWant=item;salePrice=1;}
            else{saleGive=item;saleSlot=selected;saleUnits=saleLots=1;saleLimit=0;}
            marketMode=2;saleArmed=false;quoteRefresh=0;
        }
    }
}
