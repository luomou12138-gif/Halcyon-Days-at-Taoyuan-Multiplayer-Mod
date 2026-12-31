using Loc=TogetherNotice.LocalText;
using System;
using System.Linq;
using UnityEngine;

namespace TaoyuanTogether
{
    internal sealed partial class Panel
    {
        bool caveHelp;
        void RoomContent()
        {
            for(int j=0;j<RoomTabs.Length;j++){
                int i=RoomTabs[j];
                bool notify=i==5&&room.Gifts.Incoming;
                if(Button(32+115*j,83,109,36,Titles[i]+(notify?"  •":""),Tab==i)){
                    caveHelp=false;
                    if(i!=Tab)ResetMarket();
                    accessPicker=false;Tab=i;viewing=null;taskOwner=null;forceUntil=0;kick=null;confirmLeave=netDetail=giftConfirm=false;showCode=false;PickFocus();itemRefresh=0;
                }
            }
            if(Tab==0)People();
            else if(Tab==1){if(room.World.Box!=null||room.World.LoadingBox)ContainerPage();else if(caveHelp&&MineParty.IsLevel(room.Scene))CavePage();else AccessPage();}
            else if(Tab==2)Tasks();
            else if(Tab==4)Talk();
            else if(Tab==5)HandOver();
            else Market();
        }
        void People()
        {
            if(tripPage&&(room.Mine.HasInvite||room.Mine.CanInvite)){TeamPage();return;}
            if(ProgressPage())return;
            if(netDetail){DiagnosticsPage();return;}
            if(Button(32,132,125,36,Loc.T("网络诊断","Network"))){netDetail=true;showCode=false;return;}
            if(Button(166,132,133,36,radar?Loc.T("小地图 开","Pins on"):Loc.T("小地图 关","Pins off"),radar))radar=!radar;
            if(room.Host){
                string code=room.Code;if(code=="")showCode=false;
                if(code=="")Text(318,132,390,36,Loc.T("中继接入中…","Connecting…"),15,Dim);
                else{
                    Text(315,132,134,36,Loc.T("仅限私下分享","Private code"),14,Dim,true);
                    if(Button(452,132,108,36,showCode?Loc.T("隐藏","Hide"):Loc.T("显示","Show")))showCode=!showCode;
                    if(Button(570,132,146,36,Loc.T("复制房间码","Copy code"),true))Copy(code,true);
                }
                if(showCode){
                    Box(32,184,683,190,Tan);int row=0;
                    foreach(var line in Rows(code,595))Text(53,195+row++*35,635,35,line,16,Ink);
                    Text(32,378,686,28,Loc.T("分行仅供阅读，输入时无需换行。请勿公开直播房间码。","Code wraps for display only. Keep it off public streams."),15,Dim,true);
                    if(Button(245,412,259,37,Loc.T("隐藏并返回成员列表","Hide & return to party"),true))showCode=false;
                    return;
                }
            }else{
                Text(300,132,118,36,Profiles.LastSaved,14,Dim,true);
                if(Button(419,132,123,36,Loc.T("箱子位置","Find chest")))room.Note(Traveler.LocationHelp,5);
                if(Button(551,132,165,36,Loc.T("保存访客进度","Save guest"),true,room.CanSave))Profiles.Checkpoint(true);
            }
            float y=180;int guests=0,agreed=0;
            for(byte id=0;id<Session.Capacity;id++){
                if(!room.People.TryGetValue(id,out var m))continue;
                if(m.Id!=0){guests++;if(m.Rest&&m.Ready)agreed++;}
                Box(31,y,685,39,m==room.Self?Mint:Tan);Box(31,y,5,39,Accents[m.Id]);
                Text(45,y,199,39,Fit(m.Name+(m==room.Self&&m.Name!="我"&&m.Name!="Me"?Loc.T("  ·  我","  ·  Me"):""),192),16,Ink,false,true);
                Text(242,y,135,39,m.Place,MineParty.IsLevel(m.Map)?13:15,Pine);
                string status=m.Id==0?(m.Rest?Loc.T("房主 · 已准备","Host · Ready"):Loc.T("房主","Host")):!m.Ready?Loc.T("载入中","Loading"):m.Rest?Loc.T("已准备","Ready"):Loc.T("未准备","Waiting");
                Text(379,y,room.Host&&m.Id!=0?71:137,39,status,room.Host&&m.Id!=0?13:15,m.Rest?Jade:Dim);
                if(room.Host&&m.Id!=0){
                    if(Button(449,y+4,63,31,Loc.T("进度","Stats"),false,m.Ready)){viewing=m;room.RequestProgress(m);return;}
                    if(Button(516,y+4,73,31,Loc.T("权限","Access"),false,m.Ready)){accessPicker=false;selectedGuest=m;Tab=1;caveHelp=false;PickFocus();}
                    bool confirmKick=kick==m&&Session.Now<kickUntil;
                    if(Button(607,y+4,98,31,confirmKick?Loc.T("确认请离","Remove?"):Loc.T("请离","Kick"),false,true,confirmKick)){
                        if(confirmKick){room.Kick(m.Id);kick=null;}
                        else{kick=m;kickUntil=Session.Now+5;}
                    }
                }else if(m.Npc>=0||m.Stage>0)Text(516,y,191,39,Fit(room.Bonds.Description(m),184),14,Dim,true);
                y+=43;
            }
            Rule(354);
            bool alone=guests==0;
            string night=room.Clock.Planning?room.Clock.PlanLabel:alone?
                Loc.T("房间里只有你。选择睡觉会结束今天，结算后在家醒来。","You are alone. Sleeping ends today. Wake at home after the day summary."):
                (agreed+(room.Owner.Rest?1:0))+" / "+(guests+1)+Loc.T(" 人已准备睡觉    全员准备后结束今天，结算后在家醒来。"," ready for bed. When all are ready, the day ends and everyone wakes at home.");
            Text(32,355,683,32,night,15,Jade,true);
            string ready=room.Self.Rest?Loc.T("取消准备","Cancel ready"):alone?Loc.T("睡到明早","Sleep until morning"):Loc.T("准备睡觉","Ready for bed");
            if(Button(32,391,207,39,ready,!room.Self.Rest,room.Free&&!room.Clock.HoldSummary&&!room.Clock.Locked))room.SetRest(!room.Self.Rest);
            if(room.Client){
                if(room.Mine.HasInvite){
                    if(Button(249,391,215,39,Loc.T("查看下矿邀请","Mine invite"),true)){tripPage=true;return;}
                }else if(Button(249,391,215,39,Loc.T("去房主的农场","Go to farm"),false,room.CanGoFarm))room.GoFarm();
                Text(32,433,684,26,Loc.T("离开时保存访客角色，并把个人进度同步到独立单机档。","Leaving saves this visitor and updates your separate solo copy."),14,Dim,true);
            }else{
                bool farm=room.Scene==Scenes.Farm;
                if(room.Scene==38&&room.Mine.CanInvite){
                    if(Button(251,391,213,39,room.Mine.HasInvite?Loc.T("查看下矿队伍","View mine party"):Loc.T("组队下矿","Mine party"),true)){tripPage=true;return;}
                }else if(Button(251,391,213,39,Loc.T("保存为新存档","Create new save"),true,farm&&room.CanSave))Profiles.SaveFarm();
                string hint=!farm?Loc.T("回到农场后可创建新存档。关闭房间不会自动保存农场。","Return to the farm to save. Closing the room does not save your farm."):
                    Loc.T("新建一份同游存档，旧档保留。下次读取最新的一份。","Creates a separate co-op save. Keeps older saves. Load the newest next time.");
                if(farm&&Profiles.HostSaved!="")hint+=Loc.T("    上次保存 ","    Saved ")+Profiles.HostSaved;
                Text(32,433,684,26,hint,14,Dim,true);
            }
            string title=room.Host?(confirmLeave?Loc.T("确认关闭房间","Close room?"):Loc.T("关闭房间","Close room")):(confirmLeave?Loc.T("保存并返回标题","Save & exit"):Loc.T("离开房间","Leave room"));
            if(Button(474,391,242,39,title,false,room.Host||room.CanSave,confirmLeave)){
                if(!confirmLeave){confirmLeave=true;room.Note(room.Host?Loc.T("关闭房间不会替房主保存。请先保存为新存档，或再点一次关闭。","Closing won't save the farm. Save first or click again to close."):Loc.T("将保存访客进度并同步个人资料到单机档。再点一次确认。","Save guest and sync to your solo copy? Click again to confirm."));}
                else if(room.Host)room.Stop(Loc.T("已关闭房间。","Room closed."),true);
                else room.LeaveNormally();
            }
        }
        void CavePage()
        {
            var me=room.Self;
            Text(32,132,508,38,me.Place+"    ·    "+(me.Cave.Valid?Loc.T("洞内同行","Mining together"):Loc.T("个人矿洞","Solo mine")),19,Jade,false,true);
            if(Button(550,133,166,36,Loc.T("返回权限","Back to access"))){caveHelp=false;return;}
            Box(32,184,683,137,Tan);
            Text(49,190,651,35,Loc.T("共同探索    同一矿室才显示队友动作、地上物品和传物。","Same room   See friends and drops, and trade items."),16,Ink);
            Text(49,231,651,35,Loc.T("矿点与门    普通矿点共享，普通门由开门者使用自己的耀石。","Share ore. Whoever opens a gate spends their own stones."),16,Ink);
            Text(49,272,651,35,Loc.T("共斗    小怪各掉一份，首领奖励和通关只归房主。","Personal mob drops. Only the host gets boss loot and progress."),16,Ink);
            string msg=room.Mine.InTrip?(room.Mine.PartySize+Loc.T(" 人队伍  ·  本层血量固定  ·  临时装备出洞自动还原"," players  ·  Fixed floor HP  ·  Loan gear expires on exit")):!me.Cave.Valid?Loc.T("请一起离开矿层，再从矿口进入。","Leave the floor together and re-enter at the mine entrance."):
                me.Can(Rights.Mine)?Loc.T("全员离开这一层后，下次会生成新的矿洞。","A fresh layout appears after everyone leaves this floor."):Loc.T("房主未开放共同采矿和开门。","The host has not enabled mining and gates.");
            Text(32,329,683,34,msg,16,Jade,true,true);
            if(room.Client){
                if(Button(32,385,222,44,Loc.T("拾取附近物品","Pick up"),true,room.World.Nearest()!=null&&me.Can(Rights.Pick)&&!room.World.Busy&&room.CanSave))room.World.Pick();
                Text(265,385,450,44,Loc.T("房主开放拾取后，靠近普通掉落按 G。","With permission, press G to pick up ordinary drops."),15,Dim,true);
            }else Text(32,385,683,44,Loc.T("F3 标记房间内的位置。按 M 查看矿区地图和队友头像。","F3 marks a spot in this room. M shows the mine map and portraits."),15,Dim,true);
        }
        Member taskOwner;
        void TaskDetail(Member m)
        {
            string title=m==room.Self?room.Journal.Mine:m.Goal;
            string note=m==room.Self?room.Journal.MyNote:m.GoalNote;
            Text(32,129,488,36,Fit(m.Name,150)+Loc.T(" 的追踪任务    ·    ","'s quest   ·   ")+room.Clock.TimeLabel,17,Jade,false,true);
            if(Button(546,129,169,36,Loc.T("返回任务列表","Quest list")))taskOwner=null;
            Box(32,176,683,72,Mint);
            int line=0;
            foreach(var row in Rows(title,606).Take(2))Text(49,181+30*line++,642,30,row,16,Pine,false,true);
            if(note=="")note=Loc.T("这个任务没有额外的目标说明。","No further instructions for this quest.");
            line=0;
            foreach(var row in Rows(note,614).Take(4))Text(45,258+31*line++,663,31,row,16,Ink);
            Rule(394);
            bool help=m!=room.Self&&m.NeededItem>0&&m.NeededCount>0;
            Text(33,404,help?494:680,35,Loc.T("请按任务提示前往指定地点，村民的位置会随时辰变化。","Follow the quest to its location. Villagers move throughout the day."),15,Dim);
            if(help&&Button(544,402,171,40,Loc.T("帮一把","Help"),true)){taskOwner=null;HelpWithTask(m);}
        }
        void Tasks()
        {
            if(taskOwner!=null){
                if(room.People.TryGetValue(taskOwner.Id,out var p)&&p==taskOwner&&p.Ready&&
                   (p==room.Self?room.Journal.Mine:p.Goal)!=""){TaskDetail(p);return;}
                taskOwner=null;
            }
            var b=room.Board;
            Text(32,127,455,36,Loc.T("追踪任务     ·     ","Tracking   ·   ")+room.Clock.TimeLabel,17,Jade,false,true);
            if(Button(503,128,212,33,room.Journal.Share?Loc.T("关闭我的任务分享","Stop sharing"):Loc.T("分享我的追踪任务","Share my quest"),room.Journal.Share))room.Journal.Toggle();
            float y=169;
            foreach(var m in room.People.Values.Where(x=>x.Ready).OrderBy(x=>x.Id)){
                Box(32,y,683,34,m==room.Self?Mint:Tan);
                Text(43,y,139,34,Fit(m.Name+(m==room.Self&&m.Name!="我"&&m.Name!="Me"?Loc.T(" · 我"," · Me"):""),130),15,Pine,false,true);
                string what=m==room.Self?room.Journal.Mine:m.Goal;
                bool help=m!=room.Self && m.NeededItem>0 && m.NeededCount>0 && what!="";
                float width=711-187-(help?81:0)-65;
                Text(187,y,width,34,what==""?(m==room.Self?Loc.T("未追踪任务","No active quest"):Loc.T("未分享目标","Not shared")):Fit(what,width-4),15,Ink);
                if(what!=""&&Button(187+width,y+3,60,28,Loc.T("详情","View")))taskOwner=m;
                if(help&&Button(631,y+3,74,28,Loc.T("帮一把","Help"),true))HelpWithTask(m);
                y+=38;
            }
            Rule(327);
            Text(32,336,452,45,Loc.T("接单市场     ·     ","Job board   ·   ")+(b.Available?b.Caption:Loc.T("暂未开放","Not available")),18,Jade,false,true);
            if(Button(507,339,207,41,Loc.T("进入接单市场","Open jobs"),true,b.Available)){Tab=6;ResetMarket();PickFocus();}
            Text(32,394,684,28,Loc.T("点「详情」查看地点和时辰。剧情任务由每个角色自行完成。","View shows place and time. Complete your own story quests."),15,Ink);
            Text(32,426,684,26,Loc.T("想请人帮忙？去市场发单，选好工作、格数和奖励，等一人接单。","Need help? Post a job with a tile count and reward for one player."),14,Dim);
        }
    }
}
