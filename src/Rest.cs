using Loc=TogetherNotice.LocalText;
using System;
using System.Linq;
using System.IO;
using System.Collections.Generic;
using UnityEngine;
using X.Transition;

namespace TaoyuanTogether
{
    internal sealed partial class ClockSync
    {
        readonly HashSet<Member> prepared=new();
        uint plan,serial;
        double beginAt,abandonAt,summaryAt,hostStarted;
        int homeDay;
        bool force,preparedHere,committing,hostCrossed;
        internal bool Locked=>room.Online&&(committing||preparedHere);
        internal bool Planning=>plan!=0||committing;
        internal string PlanLabel=>committing?Loc.T("过夜结算中…","Ending day…"):plan!=0?
            (force?Loc.T("房主已确认强制过夜","Host forced sleep"):Loc.T("全员同意过夜","Everyone ready"))+"  ·  "+(Session.Now<beginAt?Loc.T("即将结算","Night soon"):Loc.T("等待大家结束操作并保存","Waiting for everyone to save")):"";
        bool CanRest=>room.CanSave&&!room.Mine.Busy&&!room.World.Busy&&room.Gifts.Local==null&&room.Player.currentGameState==MainGameState.Playing;
        internal void ForceRest()
        {
            if(!room.Host||!room.Online||Planning||!CanRest){room.Note(Loc.T("请先结束当前操作，再强制过夜。","Finish your current action before forcing sleep."));return;}
            BeginPlan(true);
        }
        void BeginPlan(bool forced)
        {
            force=forced;plan=++serial;if(plan==0)plan=++serial;
            prepared.Clear();preparedHere=false;beginAt=Session.Now+2.5;abandonAt=Session.Now+60;
            foreach(var p in room.People.Values)if(p!=room.Self&&p.Ready)SendPlan(p);
            room.Note(forced?Loc.T("已确认强制过夜。等队友结束当前操作并保存后开始。","Forced sleep confirmed. Waiting for players to finish and save."):Loc.T("全员同意，即将一起过夜。","Everyone agreed. The day will end soon."),6);
        }
        internal void SendPlan(Member p)
        {
            if(plan!=0)room.SendTo(p,Op.SleepPlan,w=>{w.Write(plan);w.Write(force);});
        }
        void ResetPlan()
        {
            plan=0;force=preparedHere=committing=hostCrossed=false;prepared.Clear();
            homeDay=0;beginAt=abandonAt=summaryAt=hostStarted=0;
        }
        void CancelPlan(string why,bool revoke=false)
        {
            ResetPlan();
            if(room.Host){
                if(revoke){foreach(var m in room.People.Values)m.Rest=false;room.BroadcastRoster();}
                room.Cast(Op.SleepPlan,w=>{w.Write(0u);w.Write(false);});room.NotifyAll(why);
            }
        }
        internal void ReadPlan(BinaryReader r)
        {
            uint nextPlan=r.ReadUInt32();bool forced=r.ReadBoolean();r.End();
            ResetPlan();plan=nextPlan;force=forced;
            if(plan==0)return;
            beginAt=Session.Now+2;abandonAt=Session.Now+70;
            room.Note(force?Loc.T("房主发起强制过夜，结束当前操作后将自动保存并结算。","Host forced sleep. Finish your action to save and end the day."):Loc.T("全员同意过夜，稍后将自动保存并结算。","Everyone agreed. Saving and ending the day soon."),6);
        }
        internal void Prepared(Member who,BinaryReader r)
        {
            uint token=r.ReadUInt32();bool yes=r.ReadBoolean();r.End();
            if(token==0||plan!=token||committing)return;
            if(yes)prepared.Add(who);
            else CancelPlan(who.Name+Loc.T(" 还不能保存，本次过夜已取消。"," can't save yet. Sleep canceled."),true);
        }
        void VoteTick(TimeManager t)
        {
            if(room.Client){
                if(plan==0||asked||committing)return;
                if(Session.Now>abandonAt){ResetPlan();return;}
                if(preparedHere||Session.Now<beginAt||(!force&&!room.Self.Rest)||!CanRest)return;
                room.Panel.Hide();
                preparedHere=Profiles.Checkpoint(false);
                room.Send(Op.SleepReady,w=>{w.Write(plan);w.Write(preparedHere);});
                if(!preparedHere)ResetPlan();
                return;
            }
            if(committing){
                if(room.Scene==40){
                    if(hostCrossed||summaryAt==0||Session.Now<summaryAt)return;
                    var screen=UnityEngine.Object.FindObjectOfType<CountContributeCanvasUI>();
                    if(!screen||!screen.canLoadingGame||screen.isLoaddingGame)return;
                    var tm=TransitionManager.Instance;
                    if(tm){
                        byte home=Scenes.Id(tm.playerHouseSceneName);if(home>=15&&home<=17)tm.playerSleepPos=Bed(home);
                    }
                    hostCrossed=true;screen.CrossDay();
                }else if(Scenes.Visible(room.Scene)&&room.Player&&room.Player.currentGameState!=MainGameState.Transition){
                    if(Today(t)!=homeDay){
                        if(room.Scene>=15&&room.Scene<=17)EventHandler.CallMoveToPosition(Bed(room.Scene));
                        ResetPlan();SceneChanged();
                    }else if(Session.Now-hostStarted>55&&CanRest)CancelPlan(Loc.T("未进入结算，已取消这次过夜。","Night did not start. Sleep canceled."),true);
                }
                return;
            }
            bool agreed=room.Self.Rest&&room.People.Values.All(p=>p.Ready&&p.Rest);
            if(plan==0){if(agreed)BeginPlan(false);return;}
            if(!force&&!agreed){CancelPlan(Loc.T("有人撤回或新访客加入，过夜已暂停。","Sleep paused. Vote changed or a guest joined."));return;}
            if(Session.Now>abandonAt){CancelPlan(Loc.T("有角色仍在剧情或操作中，已取消这次过夜。","Player in a cutscene or busy. Sleep canceled."),true);return;}
            if(Session.Now<beginAt||!CanRest||room.People.Values.Any(p=>p!=room.Self&&(!p.Ready||!prepared.Contains(p))))return;
            room.Panel.Hide();hostStarted=Session.Now;homeDay=Today(t);committing=true;
            PassingNight=true;
            try{EventHandler.CallPlayerSleepEvent(SleepType.NormalSleep);}
            catch(Exception e){Entry.Warn(Loc.T("过夜未开始","Night did not start"),e);CancelPlan(Loc.T("无法开始过夜，请稍后再试。","Could not start the night. Try again."),true);}
            finally{PassingNight=false;}
        }
    }
}
