using Loc=TogetherNotice.LocalText;
using System;
using System.Linq;
using System.Collections.Generic;
using X.Inventory;
using UnityEngine;

namespace TaoyuanTogether
{
    internal sealed partial class Panel
    {
        bool giftConfirm,skipIcon;
        int giftIndex=-1,giftPage,giftCount=1,giftId;
        byte recipient=255;
        Member selectedRecipient;
        double itemRefresh;
        SharedWorld.BagEntry[] bagSlots=Array.Empty<SharedWorld.BagEntry>();
        bool parcelFilter;
        void ItemIcon(int id,float x,float y,float size)
        {
            if(Event.current.type!=EventType.Repaint)return;
            if(!skipIcon)try{
                var sprite=InventoryManager.Instance.GetItemDetails(id)?.itemIcon;
                if(sprite && sprite.texture){
                    var tex=sprite.texture;var src=sprite.textureRect;
                    if(src.width>0&&src.height>0){
                        // Use a clipped atlas instead of Unity's stripped DrawTextureWithTexCoords wrapper.
                        float ratio=size/Mathf.Max(src.width,src.height),w=src.width*ratio,h=src.height*ratio;
                        var area=R(x+(size-w)/2,y+(size-h)/2,w,h);
                        if(tex.width==src.width&&tex.height==src.height)GUI.DrawTexture(area,tex);
                        else {
                            float sx=area.width/src.width,sy=area.height/src.height;
                            GUI.BeginGroup(area);
                            try{GUI.DrawTexture(new Rect(-src.x*sx,-(tex.height-src.yMax)*sy,tex.width*sx,tex.height*sy),tex);}
                            finally{GUI.EndGroup();}
                        }
                        return;
                    }
                }
            }catch(Exception e){skipIcon=true;Entry.Warn(Loc.T("传物图标改用文字","Using labels for item icons"),e);}
            string label=SharedWorld.ItemName(id);
            Box(x+3,y+3,size-6,size-6,Jade);
            Text(x+3,y+3,size-6,size-6,label.Length>0?label.Substring(0,1):Loc.T("物","Item"),18,Cream,true,true);
        }
        // A task shortcut only prepares the existing two-step hand-off. It never
        // spends an item, accepts anything, or advances someone else's quest.
        void HelpWithTask(Member who)
        {
            if(!room.Online||who==null||who==room.Self||!who.Ready||who.Goal==""||who.NeededItem<=0||who.NeededCount<1)return;
            if(!room.Gifts.Enabled || room.Gifts.Local!=null){room.Note(Loc.T("请先处理当前传物，再帮队友。","Finish your trade before helping a friend."));return;}
            if(!Parcels.HasTradeSlot()){room.Note(Parcels.FullBag);return;}
            if(!who.BagSpace){room.Note(Parcels.TheirFullBag);return;}
            var bag=Parcels.Stacks().ToArray();
            int index=-1;
            for(int j=0;j<bag.Length;j++)if(bag[j].id==who.NeededItem&&(index<0||bag[j].amount>bag[index].amount))index=j;
            if(index<0){room.Note(Loc.T("背包里没有这项委托需要的可送物品。","No matching items in your bag."));return;}
            giftIndex=bag[index].slot;giftPage=giftIndex/30;giftId=bag[index].id;
            giftCount=Math.Min(Math.Min(20,who.NeededCount),bag[index].amount);
            selectedRecipient=who;recipient=who.Id;giftConfirm=false;itemRefresh=0;
            Tab=5;PickFocus();
            room.Note(room.Gifts.Near(room.Self,who)?Loc.T("已选好物品和数量。请确认后再递出。","Item and amount set. Confirm to send."):Loc.T("已选好物品，请走到队友身旁再递出。","Item selected. Move closer to send."));
        }
        void HandOver()
        {
            var gifts=room.Gifts;var wait=gifts.Local;
            if(wait!=null)Text(32,130,355,36,Loc.T("递给队友","Give items"),21,Jade,false,true);
            if(gifts.OlderMarket){Text(34,210,686,66,Parcels.OldTrade,17,Red,true);return;}
            if(!gifts.Enabled){
                Text(34,210,686,54,Loc.T("传物记录暂时无法读取，已暂停传物。","Trades paused. Can't read the trade record."),18,Red,true);return;
            }
            if(wait!=null){
                bool incoming=gifts.Incoming,space=!incoming||Parcels.Space(wait.Item,wait.Amount);
                Box(32,186,683,146,Tan);
                Text(42,191,666,33,incoming?wait.From.Name+Loc.T(" 想递给你"," offers you"):Loc.T("等待 ","Waiting for ")+wait.To.Name+Loc.T(" 确认"," to accept"),18,Jade,true,true);
                ItemIcon(wait.Item,349,229,49);
                Text(42,279,666,40,wait.Details,20,Pine,true,true);
                if(incoming){
                    if(Button(32,346,331,44,Loc.T("婉拒","Decline")))gifts.Answer(false);
                    if(Button(382,346,333,44,space?Loc.T("确认收下","Accept"):Loc.T("背包已满","Bag full"),true,space&&room.CanSave&&gifts.Near(wait.From,wait.To)))gifts.Answer(true);
                }else if(Button(220,346,308,44,Loc.T("撤回","Cancel")))gifts.Answer(false);
                Text(32,402,683,30,(space?Loc.T("请站在一起。","Stand closer together."):Loc.T("请先腾出一格，对方还没扣物品。","Free one slot. The sender still has the item."))+Loc.T("还有 ","Accept in ")+Math.Max(0,(int)Math.Ceiling(wait.Until-Session.Now))+Loc.T(" 秒可以确认。"," s."),15,space?Dim:Red,true);
                return;
            }
            var people=room.People.Values.Where(p=>p.Ready&&p!=room.Self).OrderBy(p=>p.Id).ToArray();
            if(people.Length==0){
                Text(32,231,683,41,Loc.T("等待同伴加入后，就能互相递物。","Trade when a friend joins."),18,Dim,true);return;
            }
            if(!people.Any(p=>p.Id==recipient&&p==selectedRecipient)){
                if(selectedRecipient!=null){giftIndex=-1;giftCount=1;giftPage=0;}
                selectedRecipient=people.FirstOrDefault(p=>p.BagSpace&&gifts.Near(p,room.Self))??people.FirstOrDefault(p=>p.BagSpace)??people[0];
                recipient=selectedRecipient.Id;giftConfirm=false;
            }
            for(int i=0;i<people.Length;i++){
                var p=people[i];bool close=gifts.Near(room.Self,p);
                string status=!p.Can(Rights.Transfer)?Loc.T(" · 未开放"," · Off"):!p.BagSpace?Loc.T(" · 满包"," · Full"):close?"":Loc.T(" · 较远"," · Far");
                if(Button(32+i*230,131,222,36,Fit(p.Name,141)+status,recipient==p.Id)){
                    selectedRecipient=p;recipient=p.Id;giftConfirm=false;
                }
            }
            var slots=MyBag(true);
            int slot=Grid(slots,ref giftPage,giftIndex,Loc.T("我的背包","My bag"));
            if(slot!=giftIndex||slot>=0&&slots[slot].Id!=giftId){
                giftIndex=slot;giftId=slot>=0?slots[slot].Id:0;giftCount=1;giftConfirm=false;
            }
            bool allowed=room.Self.Can(Rights.Transfer)&&selectedRecipient.Can(Rights.Transfer);
            bool near=gifts.Near(room.Self,selectedRecipient);
            string blocked=!room.Self.BagSpace?Parcels.FullBag:!selectedRecipient.BagSpace?Parcels.TheirFullBag:null;
            if(blocked!=null)giftConfirm=false;
            if(slot>=0){
                int max=Math.Min(20,slots[slot].Count);
                int n=Quantity(giftCount,max);
                if(n!=giftCount){giftCount=n;giftConfirm=false;}
                string cta=blocked!=null?(!room.Self.BagSpace?Loc.T("背包已满","Bag full"):Loc.T("对方背包已满","Their bag is full")):!allowed?Loc.T("未开放传物","Trades off"):!near?Loc.T("请靠近对方","Move closer"):giftConfirm?Loc.T("确认递出 ","Give ")+giftCount+Loc.T(" 份"," items"):Loc.T("递给 ","To ")+Fit(selectedRecipient.Name,168);
                if(Button(382,379,334,40,cta,true,blocked==null&&allowed&&near&&room.CanSave&&!room.World.Busy)){
                    if(giftConfirm){giftConfirm=false;gifts.Offer(recipient,giftId,giftCount,slot);itemRefresh=0;}
                    else giftConfirm=true;
                }
            }else Text(32,379,684,40,Loc.T("从背包选一格物品，灰色物品不可传递。","Select a bag slot. Gray items cannot be sent."),16,Dim,true);
            Text(32,426,684,29,blocked!=null?blocked:!allowed?Loc.T("房主可在「农事与权限」给双方开放传物。","Ask the host to enable trades for both players in Farm access."):Loc.T("相距 4 格以内，每次最多 20 份。对方确认收下后才扣除。","Stay within 4 tiles. Up to 20 items. Items leave your bag on acceptance."),15,Dim);
        }
        SharedWorld.BagEntry[] MyBag(bool parcels)
        {
            if(parcelFilter==parcels&&Session.Now<itemRefresh)return bagSlots;
            parcelFilter=parcels;itemRefresh=Session.Now+.24;
            var inv=InventoryManager.Instance;var list=inv?.playerBag?.itemList;
            int n=list==null?0:Math.Min(inv.playerBagSize,list.Count);
            if(bagSlots.Length!=n)bagSlots=new SharedWorld.BagEntry[n];
            for(int i=0;i<n;i++){
                var x=list[i];
                bool valid=i>=Parcels.TradeStart&&x.itemID>0&&x.itemAmount>0;
                bagSlots[i]=valid?new SharedWorld.BagEntry(x.itemID,x.itemAmount,x.otherDataIndex==0&&
                    (parcels?Parcels.Item(x.itemID)!=null:SharedWorld.SafeStack(x.itemID))):default;
            }
            return bagSlots;
        }
        int Grid(SharedWorld.BagEntry[] list,ref int page,int selected,string title)
        {
            const int cols=10,n=30;
            int pages=Math.Max(1,(list.Length+n-1)/n);
            page=Math.Clamp(page,0,pages-1);
            if(selected>=list.Length||selected<0||!list[selected].Allowed||selected/n!=page)selected=-1;
            int hover=-1,filled=0;
            for(int i=0;i<n;i++){
                int slot=i+n*page;
                float x=32+i%cols*55,y=178+i/cols*54;
                if(slot>=list.Length)continue;
                var a=list[slot];if(a.Id>0)filled++;
                bool focus=slot==selected;
                if(R(x,y,51,50).Contains(Event.current.mousePosition))hover=slot;
                if(Button(x,y,51,50,"",focus,a.Allowed))selected=slot;
                Box(x+2,y+2,47,46,focus?C(255,237,175):a.Allowed?Cream:Tan);
                if(a.Id<=0)continue;
                ItemIcon(a.Id,x+6,y+3,38);
                if(!a.Allowed)Box(x+2,y+2,47,46,new Color(.72f,.71f,.65f,.57f));
                if(a.Count>1){
                    string number=a.Count.ToString();
                    float width=10+number.Length*8;
                    Box(x+49-width,y+31,width,17,Tag);
                    Text(x+49-width,y+30,width,18,number,12,Cream,true,true);
                }
            }
            Box(591,178,124,158,Tan);
            Text(595,181,116,33,title,15,Pine,true,true);
            Text(595,217,116,32,(page+1)+" / "+pages+Loc.T(" 页"," pages"),15,Ink,true);
            if(Button(598,256,51,36,"‹",false,page>0)){page--;selected=-1;}
            if(Button(657,256,51,36,"›",false,page+1<pages)){page++;selected=-1;}
            Text(594,299,118,30,Loc.T("本页 ","Here ")+filled+Loc.T(" 格有物"," occupied"),13,Dim,true);
            int show=hover>=0&&list[hover].Id>0?hover:selected;
            string name=show<0?Loc.T("选择物品","Select an item"):(Loc.T("第 ","Slot ")+(show+1)+Loc.T(" 格     ","     ")+SharedWorld.ItemName(list[show].Id)+"    × "+list[show].Count+
                (list[show].Allowed?selected==show?Loc.T("    已选","   Selected"):"":Loc.T("    不可移动","   Fixed")));
            Text(34,338,680,34,Fit(name,675),16,show<0?Dim:Pine,false,show>=0);return selected;
        }
        int Quantity(int amount,int max)
        {
            amount=Math.Clamp(amount,1,Math.Max(1,max));
            Text(32,379,65,40,Loc.T("数量","Qty"),16,Ink);
            if(Button(98,379,51,40,"−",false,amount>1))amount--;
            Box(157,379,62,40,Tan);Text(157,379,62,40,amount.ToString(),17,Pine,true,true);
            if(Button(227,379,51,40,"+",false,amount<max))amount++;
            if(Button(286,379,78,40,Loc.T("最多","Max")))amount=max;
            return amount;
        }
        int storagePage,storageSlot=-1,storageCount=1,storageId;
        bool deposit,storageConfirm;
        void ResetStorage()
        {
            storagePage=0;storageSlot=-1;storageId=0;storageCount=1;storageConfirm=false;itemRefresh=0;
        }
        void ContainerPage()
        {
            var world=room.World;var box=world.Box;
            if(Button(32,131,177,36,Loc.T("‹  农事与权限","‹  Farm access"))){world.CloseContainer();ResetStorage();return;}
            if(box==null){Text(32,252,682,39,Loc.T("正在读取箱子…","Loading chest…"),17,Jade,true);return;}
            bool canStore=room.Self.Can(Rights.Deposit),canTake=room.Self.Can(Rights.Take);
            if(deposit&&!canStore){deposit=false;ResetStorage();}
            if(Button(217,131,169,36,Loc.T("箱内物品","Chest contents"),!deposit)){deposit=false;ResetStorage();}
            if(Button(394,131,174,36,Loc.T("从背包存入","From bag"),deposit,canStore)){deposit=true;ResetStorage();}
            if(Button(576,131,139,36,world.LoadingBox?Loc.T("读取中","Loading"):Loc.T("刷新","Refresh"),false,!world.LoadingBox&&!world.Busy))world.RefreshBox();
            var slots=deposit?MyBag(false):box.Slots;
            int slot=Grid(slots,ref storagePage,storageSlot,deposit?Loc.T("我的背包","My bag"):Fit(SharedWorld.ItemName(box.Id),108));
            if(slot!=storageSlot||slot>=0&&slots[slot].Id!=storageId){
                storageSlot=slot;storageId=slot>=0?slots[slot].Id:0;storageCount=1;storageConfirm=false;
            }
            bool allowed=deposit?canStore:canTake;
            if(slot<0||!allowed){
                Text(32,379,684,40,!allowed?Loc.T("房主未开放取物，当前仅可查看。","View only. The host has not enabled withdrawals."):deposit?Loc.T("请选择要存入的物品。","Choose an item to deposit."):Loc.T("请选择要取出的物品。","Choose an item to withdraw."),16,Dim,true);
            }else{
                int n=Quantity(storageCount,Math.Min(99,slots[slot].Count));
                if(n!=storageCount){storageCount=n;storageConfirm=false;}
                string text=world.Busy?Loc.T("交接中…","Moving…"):(storageConfirm?Loc.T("确认","Confirm"):"")+(deposit?Loc.T("存入","Deposit"):Loc.T("取出","Take"))+"  × "+storageCount;
                if(Button(382,379,334,40,text,true,!world.Busy&&!world.LoadingBox&&room.CanSave)){
                    if(storageConfirm){world.Store(deposit,slot,storageId,storageCount);ResetStorage();}
                    else storageConfirm=true;
                }
            }
            Text(32,426,683,30,Loc.T("共 ","Total ")+box.Slots.Length+Loc.T(" 格     ","     ")+(canStore?Loc.T("可存入","Deposit on"):Loc.T("禁止存入","Deposit off"))+"    "+(canTake?Loc.T("可取出","Take on"):Loc.T("禁止取出","Take off"))+Loc.T("     特殊物品由房主处理","   Host handles special items"),14,Dim);
        }
    }
}
