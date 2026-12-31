using Loc=TogetherNotice.LocalText;
using System;
using UnityEngine;

namespace TaoyuanTogether
{
    internal sealed partial class Panel
    {
        bool tripPage;
        byte chosenCave=33;
        static string TeamReply(MineParty.Answer a)=>a switch{
            MineParty.Answer.Yes=>Loc.T("已同意","Ready"),
            MineParty.Answer.No=>Loc.T("已婉拒","Declined"),
            MineParty.Answer.Guide=>Loc.T("未完成矿口引导","Tutorial needed"),
            MineParty.Answer.Access=>Loc.T("未开放采矿","No mining access"),
            MineParty.Answer.Fire=>Loc.T("未开放结局","No ending access"),
            MineParty.Answer.Busy=>Loc.T("暂时无法出发","Busy"),
            MineParty.Answer.NotHere=>Loc.T("未加入","Not joining"),
            _=>Loc.T("等待答复","Invited")
        };
        static string GearLabel(int id,string empty){
            if(id<=0)return empty;
            return SharedWorld.Detail(id)?.itemName??empty;
        }
        void TeamPage(){
            var mine=room.Mine;
            byte map=mine.HasInvite?mine.OfferedFloor:chosenCave;
            string title=mine.HasInvite?Scenes.Name(map)+Loc.T("   ·   下矿邀请","   ·   Mine invite"):Loc.T("组队下矿","Mine party");
            Text(32,130,496,42,title,21,Jade,false,true);
            if(Button(550,133,166,36,Loc.T("返回同行","Back to party"))){tripPage=false;return;}
            if(!room.Host){
                Box(32,184,683,144,Tan);
                Text(48,192,651,32,Loc.T("同意后会传送至房主选择的矿层。","Accept to travel to the floor chosen by the host."),17,Jade,false,true);
                Text(48,231,651,32,Loc.T("武器借用第 1 格，护甲临时换装。出洞自动恢复。","Borrowed gear uses slot 1 and your armor view. Restored on exit."),15,Ink);
                Text(48,268,651,35,Loc.T("小怪各掉一份，首领奖励和通关记录只归房主。","Personal mob drops. Only the host earns boss loot and progress."),15,Ink);
                var state=mine.CheckInvite(map);
                var waiting=mine.MyReply==MineParty.Answer.Yes;
                string note=state!=MineParty.Answer.Yes?mine.InviteHint:waiting?Loc.T("已同意，正在等待集合。","Accepted. Waiting for departure."):
                    Loc.T("不会替你完成主线或解锁新的矿层。","This will not advance your story or unlock floors.");
                Text(33,340,680,42,note,15,Jade,true);
                if(Button(32,396,221,44,waiting?Loc.T("取消准备","Withdraw"):Loc.T("暂不参加","Decline"),false,!mine.Confirming))mine.AnswerInvite(false);
                if(Button(263,396,452,44,(waiting?Loc.T("已准备","Ready"):Loc.T("同意并传送","Accept travel"))+"   ·   "+mine.SecondsLeft+"s",true,!waiting&&!mine.Confirming&&state==MineParty.Answer.Yes))mine.AnswerInvite(true);
                return;
            }
            if(mine.HasInvite){
                int row=0;
                foreach(var m in room.People.Values){
                    if(m==room.Self)continue;
                    int y=183+row++*45;var answer=mine.ReplyOf(m);
                    Box(32,y,683,39,answer==MineParty.Answer.Yes?Mint:Tan);
                    Text(47,y,343,39,Fit(m.Name,330),16,Ink,false,true);
                    Text(404,y,295,39,TeamReply(answer),16,Jade,true,true);
                }
                Text(32,324,683,28,Loc.T("全员答复后自动出发。也可只带已同意的队员先走。","Auto-depart after replies, or start with ready players."),15,Dim,true);
                Text(32,353,683,28,Loc.T("本队 ","Party of ")+(1+mine.Accepts)+Loc.T(" 人    本层血量固定，分开探索也不变。","   ·   Fixed HP for this floor, even in separate rooms."),15,Jade,true);
                if(Button(32,396,221,44,Loc.T("取消邀请","Cancel invite")))mine.CancelInvite();
                if(Button(263,396,452,44,(mine.Confirming?Loc.T("正在集合","Gathering"):Loc.T("带已同意的队员出发","Start with ready players"))+"   ·   "+mine.SecondsLeft+"s",true,!mine.Confirming&&mine.Accepts>0))mine.DepartTeam();
                return;
            }
            var loadout=mine.Preview;
            Text(32,177,683,27,Loc.T("选择已解锁且没有人探索的矿层","Choose an unlocked, unoccupied floor"),16,Ink,false,true);
            for(byte i=0;i<5;i++){
                byte floor=(byte)(33+i);
                if(Button(32+138*i,210,131,40,Scenes.Name(floor),floor==chosenCave,mine.DoorAvailable(floor)))chosenCave=floor;
            }
            Box(32,265,683,93,Tan);
            string gear=GearLabel(loadout.Weapon,Loc.T("用自己的武器","Own weapon"))+"   ·   "+GearLabel(loadout.Armor,Loc.T("用自己的护甲","Own armor"));
            Text(48,271,650,34,Fit(Loc.T("队员借用    ","Party gear    ")+gear,641),16,Jade,false,true);
            Text(48,309,650,37,Loc.T("优先借用你手持的武器，未持武器时取背包第一把。","Your selected weapon is used, or the first one in your bag."),15,Ink);
            Text(32,362,683,29,mine.Guided?Loc.T("队员需完成矿口引导。火之洞还需开放结局权限。","Mine tutorial required. Fire Cave also needs ending access."):Loc.T("请先完成矿口的楚有风引导。","Finish Chu Youfeng's entrance tutorial first."),15,Dim,true);
            if(Button(32,400,683,43,Loc.T("邀请队友前往  ·  ","Invite to  ·  ")+Scenes.Name(map),true,mine.DoorAvailable(map)&&room.CanSave))mine.InviteTeam(map);
        }
    }
}
