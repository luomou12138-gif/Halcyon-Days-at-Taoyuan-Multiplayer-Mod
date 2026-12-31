using Loc=TogetherNotice.LocalText;
using System;
using System.IO;
using UnityEngine;
using X.PlayerInfo;
using X.Quest;
using X.Transition;
namespace TaoyuanTogether
{
    internal sealed partial class ClockSync
    {
        readonly Session room;
        double next,verifyLight;
        LightShift shift;
        float lightStep;
        byte litScene=255;
        int litDate=-1,litWeather=-1;
        LightShift litShift;
        internal string TimeLabel{
            get{
                var t=TimeManager.Instance;
                if(!received&&(!room.Host||!t))return Loc.T("校准时钟中","Syncing clock");
                int d=room.Host?t.gameDay:day,h=room.Host?t.gameTwoHour:hour,q=room.Host?t.gameQuarter:quarter;
                if(Loc.English)return $"Day {d}   {Loc.Hours[Math.Max(h,0)%12]}  Q{q}";
                return $"第 {d} 日   {"子丑寅卯辰巳午未申酉戌亥"[Math.Max(h,0)%12]}时 {q} 刻";
            }
        }
        internal void SceneChanged(){litScene=255;verifyLight=0;blending=null;sunMap=255;}
        int year,season,day,hour,quarter,second,weather,elapsed;
        bool pending,received,applied,paused;
        int sentDate,bedDate;
        bool asked,started,crossed,groupWake;
        SleepType rest;
        double autoAt,startedAt;
        internal bool PassingNight {get;private set;}
        internal bool HoldSummary=>room.Client && room.Online && (bedDate!=0||room.Scene==40);
        int TargetDate=>year*1000+season*100+day;
        static int Today(TimeManager t)=>t.gameYear*1000+t.gameSeason*100+t.gameDay;
        internal bool Waiting=>room.Client && !applied;
        internal bool Paused=>room.Client&&paused;
        internal ClockSync(Session session){room=session;}
        internal void Clear(){next=0;pending=received=applied=paused=false;sentDate=0;SceneChanged();litDate=-1;ResetNight();ResetPlan();}
        void ResetNight(){bedDate=0;asked=started=PassingNight=crossed=groupWake=preparedHere=false;autoAt=startedAt=0;rest=SleepType.NormalSleep;}
        // Sleeping outside would otherwise reuse the shop or farm's coordinates indoors.
        static Vector3 Bed(byte map)
        {
            var house=X.Craft.CraftingManager.Instance;
            if(house){
                var p=house.GetBedPos(Scenes.Keys[map]);
                if(float.IsFinite(p.x)&&float.IsFinite(p.y)&&Math.Abs(p.x)<45&&Math.Abs(p.y)<45)return p;
                return house.GetDoorPos(Scenes.Keys[map]);
            }
            return Vector3.zero;
        }
        internal void SummaryOpened()
        {
            var t=TimeManager.Instance;
            if(!t)return;
            if(room.Host){
                var type=TransitionManager.Instance.currentSleepType;
                if(committing)summaryAt=Session.Now+1.5;
                room.Cast(Op.Night,w=>{w.Write(Today(t));w.Write((byte)type);});
                return;
            }
            if(bedDate==0)bedDate=Today(t);
            started=true;
            if(!asked)room.SetRest(true);room.Note(Loc.T("已进入个人结算，等待房主跨日。","Day summary open. Waiting for the host."),10);
        }
        internal void ReadNight(BinaryReader r)
        {
            int date=r.Int(1000,10000999);byte type=r.ReadByte();r.End();Packet.Require(type<=3);
            if(asked)return;
            if(bedDate==0)bedDate=date;
            rest=type==(byte)SleepType.OutOfSleepTime?SleepType.OutOfSleepTime:SleepType.NormalSleep;
            asked=true;plan=0;room.Note(Loc.T("正在进入个人过夜结算。","Opening your day summary."),6);
        }
        // Let the native night routines award contributions, progress quests, play personal
        // events and schedule weddings. Do not allow a visitor to run a day ahead of the host.
        bool NightTick(TimeManager t)
        {
            if(bedDate==0)return false;
            if(room.Scene==40){
                if(crossed || !received || TargetDate==bedDate || Session.Now<autoAt)return true;
                autoAt=Session.Now+.25;
                var screen=UnityEngine.Object.FindObjectOfType<CountContributeCanvasUI>();
                if(!screen||!screen.canLoadingGame||screen.isLoaddingGame)return true;
                t.nextDayWeather=weather;
                var tm=TransitionManager.Instance;
                if(groupWake&&tm){
                    var home=Scenes.Id(tm.playerHouseSceneName);
                    if(home>=15&&home<=17)tm.playerSleepPos=Bed(home);
                }
                crossed=true;
                screen.CrossDay();
                return true;
            }
            if(crossed){
                if(!Scenes.Visible(room.Scene)||!room.Player||room.Player.currentGameState==MainGameState.Transition)return true;
                if(groupWake && room.Scene>=15 && room.Scene<=17)
                    EventHandler.CallMoveToPosition(Bed(room.Scene));
                room.SaveSoon();room.Self.Rest=false;ResetNight();SceneChanged();
                room.Note(Loc.T("新的一天开始了，个人结算已完成。","New day. Your summary is complete."));return false;
            }
            if(!asked)return true;
            if(started&&Session.Now-startedAt>28 && room.CanSave){
                ResetNight();room.Note(Loc.T("未能进入个人结算，正在校准日期。","Couldn't open day summary. Syncing date."));return false;
            }
            if(started||!room.CanSave)return true;
            room.Panel.Hide();
            if(!preparedHere)Profiles.Checkpoint(false);
            preparedHere=false;
            // A group vote can begin anywhere, including an arbitrary
            // point in the house. Resolve the actual bed after the transition.
            started=true;startedAt=Session.Now;groupWake=true;
            PassingNight=true;
            try{EventHandler.CallPlayerSleepEvent(rest);}finally{PassingNight=false;}
            return true;
        }
        internal void Force(){next=0;}
        internal void Read(BinaryReader r)
        {
            year=r.Int(1,10000);season=r.Int(0,4);day=r.Int(1,60);
            hour=r.Int(0,24);quarter=r.Int(0,60);second=r.Int(0,10000);
            weather=r.Int(0,12);elapsed=r.Int(0,1000000);paused=r.ReadBoolean();
            byte light=r.ReadByte();Packet.Require(light<=2);
            shift=(LightShift)light;lightStep=r.Real(3600);ReadSun(r);
            r.End();pending=received=true;
        }
        internal void Tick()
        {
            var t=TimeManager.Instance;if(!t)return;
            VoteTick(t);if(room.Client)BlendSun();
            if(room.Host){
                if(Session.Now<next||t.gameDay<1||!Scenes.Visible(room.Scene))return;
                next=Session.Now+.7;
                int today=t.gameYear*1000+t.gameSeason*100+t.gameDay;
                if(sentDate!=0 && sentDate!=today){
                    foreach(var p in room.People.Values)p.Rest=false;
                    room.BroadcastRoster();room.Farm.SceneChange();
                }
                sentDate=today;
                room.Cast(Op.Clock,w=>{
                    w.Write(t.gameYear);w.Write(t.gameSeason);w.Write(t.gameDay);w.Write(t.gameTwoHour);
                    w.Write(t.gameQuarter);w.Write(t.gameSecond);w.Write(t.gameWeather);w.Write(t.daysPass);w.Write(t.gameClockPause);
                    w.Write((byte)t.GetCurrentLightShift());w.Write(t.lightQuarterDifference);WriteSun(w);
                });
            }
            else if(!NightTick(t) && received && pending && Scenes.Visible(room.Scene) && room.Player && room.Player.currentGameState is not (MainGameState.Transition or MainGameState.Timeline)){
                pending=false;
                bool date=t.gameYear!=year||t.gameSeason!=season||t.gameDay!=day;
                bool hourChanged=!applied||date||t.gameTwoHour!=hour||t.gameWeather!=weather;
                bool partChanged=hourChanged||t.gameQuarter!=quarter;
                bool morning=applied && date;
                if(date&&!applied && (Profiles.Imported||Today(t)>TargetDate))Journal.RebaseDeadlines(t,year,season,day);
                t.gameYear=year;t.gameSeason=season;t.gameDay=day;t.gameWeather=weather;
                t.gameTwoHour=hour;t.gameQuarter=quarter;t.gameSecond=second;t.daysPass=elapsed;
                // Joining changes the date without running a new-day event.
                // Stock must use the host's calendar before the first purchase,
                // otherwise native RestoreData restocks on a same-day reload.
                // Keep the rest of the guest day (quests, gifts and sleep) intact.
                if(date&&!applied&&room.Client&&Profiles.InVisit&&season>=0&&season<4&&day>=1&&day<=30){
                    try{
                        var shops=ShopManager.Instance;
                        if(shops&&shops.shopRuntimeDict?.Count>0)shops.RefreshAllShopInventory(season,day);
                    }catch(Exception e){Entry.Warn(Loc.T("加入农场时核对商店补货日期","Checking shop date on arrival"),e);}
                }
                if(morning){
                    room.Self.Rest=false;
                    room.Farm.SceneChange(guestDawn:true);
                    EventHandler.CallGameDayEvent(day,season,year,weather);
                    PlayerAttributes.Instance?.SleepRecoveryEvent(SleepType.NormalSleep);
                    room.Note(Loc.T("新的一天开始了。","A new day has begun."));
                }
                if(hourChanged)EventHandler.CallGameTwoHourEvent(year,season,day,hour,weather);
                if(partChanged)EventHandler.CallGameQuarterTimeEvent(quarter,hour,day,season);
                SyncLight(t);
                applied=true;
            }
        }
        // Native CrossDay may already have updated the date before the host packet is applied.
        // Refresh by scene and authoritative shift, independently of the daily reward event.
        void SyncLight(TimeManager t)
        {
            var light=LightManager.Instance;if(!light||!room.Player||TransitionManager.Instance?.isFade==true)return;
            bool reset=litScene!=room.Scene||litDate!=TargetDate||litWeather!=weather;
            bool edge=litShift!=shift||light.currentLightShift!=shift||light.currentWeather!=weather||light.currentSeason!=season;
            bool verify=verifyLight>0&&Session.Now>=verifyLight;
            t.lightQuarterDifference=lightStep;
            if(!reset&&!edge&&!verify){BeginSun(false);return;}
            if(reset||edge){
                EventHandler.CallLightShiftChangeEvent(season,weather,shift,lightStep);
                verifyLight=Session.Now+1.15;
            }else verifyLight=0;
            if(reset||verify){
                var lamps=light.sceneLights;
                if(lamps!=null)for(int i=0;i<lamps.Count;i++){var lamp=lamps[i];if(lamp)lamp.KillActiveTweens();}
                light.AllLightsChangeImme(season,weather,shift);
            }
            litDate=TargetDate;litScene=room.Scene;litWeather=weather;litShift=shift;BeginSun(reset||verify);
        }
    }
}
