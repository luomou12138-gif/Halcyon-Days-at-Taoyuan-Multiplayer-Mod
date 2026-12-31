using Loc=TogetherNotice.LocalText;
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace TaoyuanTogether
{
    internal sealed partial class Panel
    {
        bool mirrorList,vault;
        int mirrorPage;
        List<Profiles.MirrorEntry> mirrors;
        double refreshVault;
        SharedWorld.BagEntry[] vaultSlots;
        void ToggleMirrors(){
            mirrorList=!mirrorList;mirrorPage=0;
            if(mirrorList){
                try{mirrors=Profiles.Mirrors();Focus(WriteTo.None);}
                catch(Exception e){mirrors=null;mirrorList=false;room.Note(e is InvalidOperationException?e.Message:Loc.T("未能核对本机镜像。","Could not verify this local mirror."));PickFocus();LicenseNotice(e);}
            }else PickFocus();
        }
        void MirrorList()
        {
            Text(32,82,406,39,Loc.T("离线访客镜像","Offline guest saves"),21,Jade,false,true);
            if(Button(540,84,175,36,Loc.T("返回联机","Multiplayer"))){ToggleMirrors();return;}
            Text(32,126,688,31,Loc.T("选择到访过的农场。离线的地形、建筑、任务和结局只留在镜像。","Choose a farm. Land, buildings, quests and endings stay offline."),16,Dim);
            if(mirrors==null||mirrors.Count==0){
                Text(32,219,684,44,Loc.T("用同一账号联网做客并保存后，才会显示对应镜像。","Visit and save online with this account to create a mirror."),17,Dim,true);return;
            }
            int pages=(mirrors.Count+3)/4;
            for(int i=0;i<4;i++){
                int k=mirrorPage*4+i;if(k>=mirrors.Count)break;
                var entry=mirrors[k];float y=166+i*52;
                Box(32,y,684,47,Tan);Box(32,y,4,47,Jade);
                Text(45,y,215,47,Fit(entry.Host+Loc.T(" 的农场","'s farm"),212),16,Pine,false,true);
                Text(263,y,126,47,Fit(entry.Name,118),15,Ink);
                Text(391,y,174,47,entry.Date.ToString("yyyy-MM-dd  HH:mm"),14,Dim,true);
                if(Button(574,y+5,131,36,Loc.T("离线进入","Play offline"),true)){
                    if(Profiles.EnterMirror(entry.World))mirrorList=false;
                    return;
                }
            }
            if(Button(32,385,85,34,Loc.T("上一页","Prev"),false,mirrorPage>0))mirrorPage--;
            Text(118,385,78,34,(mirrorPage+1)+" / "+pages,14,Ink,true);
            if(Button(198,385,85,34,Loc.T("下一页","Next"),false,mirrorPage+1<pages))mirrorPage++;
            Text(299,385,418,34,Loc.T("每位访客在每座农场都有独立的镜像和箱子。","Each guest has a mirror and private chest for each farm."),15,Jade,true);
            Text(32,425,685,28,Loc.T("双向保留背包、私人箱、已学食谱与村民记忆。特殊物品需房主授权。","Sync bag, chest, recipes and villager memories. Special items need approval."),14,Dim);
        }
        void MirrorHome()
        {
            Text(32,86,670,38,Loc.T("离线镜像    /    ","Offline   /   ")+Fit(Traveler.HostName==""?Loc.T("访客农场","Guest farm"):Traveler.HostName+Loc.T(" 的农场","'s farm"),410),21,Jade,false,true);
            Box(32,144,684,115,Tan);DrawBoxIcon(50,155,89);
            Text(154,151,330,34,Profiles.ChestLabel+"    "+Traveler.ChestCapacity,19,Pine,false,true);
            Text(154,190,387,27,Loc.T("仅你可用，存取会同时保存背包和箱子。","Only you can use this chest. Moving items saves both inventories."),15,Ink);
            Text(154,220,534,25,Traveler.LocationHelp,14,Dim);
            Text(546,175,148,41,Loc.T("农具架右侧","Right of rack"),16,Jade,true,true);
            Text(32,279,684,34,Loc.T("在线和离线共用普通物品、已学食谱和村民记忆。特殊物品先暂存到私人箱。","Items, recipes and memories sync. Special items stay in your chest for review."),15,Ink);
            Text(32,317,684,32,Loc.T("本地地形、摆设、任务、婚约和结局不会带到房主的农场。","Land, furniture, quests, engagements and endings stay in this mirror."),15,Dim);
            Text(32,354,684,31,Loc.T("最近保存    ","Last save   ")+Profiles.LastSaved,15,Pine);
            if(Button(32,399,323,44,Loc.T("保存离线镜像","Save mirror"),true,room.CanSave))Profiles.Checkpoint(true);
            if(Button(367,399,349,44,Loc.T("保存并返回标题","Save & exit"),false,room.CanSave))Profiles.TryLeaveMirror(true);
        }
        void DrawBoxIcon(float x,float y,float size)
        {
            if(Event.current.type!=EventType.Repaint)return;
            ItemIcon(NativeChest.Kind,x,y,size);
        }
        internal void ShowVault()
        {
            if(!Traveler.OpenLocker())return;
            if(!Open)Show();
            room.World.CloseContainer();vault=true;deposit=false;ResetStorage();refreshVault=0;Focus(WriteTo.None);
        }
        void VaultPanel()
        {
            DrawBoxIcon(32,77,42);
            if(!Traveler.CanReachChest){Hide();return;}
            string lockerLabel=Traveler.InUse?Profiles.ChestLabel:Loc.T("访客箱  #","Guest chest #")+FarmLocker.Number;
            Text(86,81,452,36,lockerLabel+Loc.T("    ·    我的物品    ","    ·    My items    ")+Traveler.ChestCapacity,18,Jade,false,true);
            Text(528,81,187,36,Loc.T("仅自己可见","Private contents"),15,Dim,true);
            if(Button(32,129,160,36,Loc.T("关上箱子","Close chest"))){ResetStorage();Hide();return;}
            if(Button(201,129,249,36,Loc.T("从访客箱取出","From private chest"),!deposit)){deposit=false;ResetStorage();refreshVault=0;}
            if(Button(459,129,257,36,Loc.T("从背包存入","From bag"),deposit)){deposit=true;ResetStorage();refreshVault=0;}
            if(Session.Now>=refreshVault||vaultSlots==null){vaultSlots=Traveler.Entries(deposit);refreshVault=Session.Now+.23;}
            var slots=vaultSlots;
            int slot=Grid(slots,ref storagePage,storageSlot,deposit?Loc.T("我的背包","My bag"):Loc.T("访客箱","Guest chest"));
            if(slot!=storageSlot||slot>=0&&slots[slot].Id!=storageId){
                storageSlot=slot;storageId=slot>=0?slots[slot].Id:0;storageCount=1;storageConfirm=false;
            }
            if(slot>=0){
                bool split=SharedWorld.Detail(storageId)?.stackable==true;
                int n;
                if(split)n=Quantity(storageCount,Math.Min(99,slots[slot].Count));
                else{n=slots[slot].Count;Text(33,379,321,40,Loc.T("整件移动，保留原有数量","Whole stacks only"),15,Ink);}
                if(n!=storageCount){storageCount=n;storageConfirm=false;}
                string label=(storageConfirm?Loc.T("确认","Confirm"):"")+(deposit?Loc.T("存入","Deposit"):Loc.T("取出","Take"))+"  × "+storageCount;
                if(Button(382,379,334,40,label,true,room.CanSave&&!room.World.Busy)){
                    if(storageConfirm){Traveler.Move(deposit,slot,storageId,storageCount);ResetStorage();refreshVault=0;}
                    else storageConfirm=true;
                }
            }else Text(32,378,684,40,deposit?Loc.T("选择一格物品。任务专属和关联原世界的物品不能存入。","Choose a slot. Quest items and world-bound items stay put."):Loc.T("选择要取出的物品。联机时灰色物品需房主授权。","Choose a slot. Gray items need host approval online."),15,Dim,true);
            Text(32,425,684,30,Traveler.InUse?Profiles.ChestHint:Loc.T("箱内物品和背包随农场一起保存。关闭房间前请先保存进度。","Your chest and bag save with the farm. Save before closing the room."),14,Dim);
        }
    }
}
