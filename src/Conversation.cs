using System;
using System.IO;
using UnityEngine;

namespace TaoyuanTogether
{
    internal static partial class Hooks
    {
        static void TalkingTo(NPCFunction __0){
            try{if(__0&&S?.Online==true&&S.Client)S.Village.BeginTalk((int)__0.npcName);}
            catch(Exception e){Entry.Warn("读取交谈对象",e);}
        }
        static void ConversationClosed(){if(S?.Client==true)S.Village.ClosingTalk();}
    }

    internal sealed partial class Village
    {
        // Only the host holds movement. A visit can request a nearby character
        // by native id, never a position, route, shop, dialogue or affinity.
        sealed class Hold
        {
            internal NPCMovement Body;
            internal Vector3 Anchor;
            internal bool Paused,Walking;
            internal byte Map;
            internal X.Astar.MovementStep First;
            internal int Day,From;
        }
        readonly Hold[] holds=new Hold[Count];
        int localTalk=-1;
        byte localMap=255;
        double firstTalk,renewTalk,closeTalk;
        bool sentTalk;
        Vector2 speakerAt;
        internal void BeginTalk(int id){
            if(id<0||id>=Count||!room.Client||!room.Online||!InWorld||!Fresh)return;
            var t=tracks[id];
            if(!t.Known||t.Latest.Map!=room.Scene||!t.Latest.Has(Draw)||t.Latest.Has(Sleep))return;
            if(localTalk==id&&localMap==room.Scene){closeTalk=0;return;}
            localTalk=id;localMap=room.Scene;firstTalk=Session.Now;
            speakerAt=t.Body?(Vector2)t.Body.transform.position:t.Latest.At;
            renewTalk=closeTalk=0;
        }
        internal void ClosingTalk(){
            if(localTalk>=0)closeTalk=Session.Now+.18;
        }
        void ClientConversation(double now){
            if(localTalk<0)return;
            var state=room.Player?room.Player.currentGameState:MainGameState.Transition;
            bool active=state is MainGameState.NPCTalking or MainGameState.NPCTrading;
            // Closing a line (or opening a gift/shop panel) is not a goodbye.
            // The native interaction button returns to Playing on the next frame.
            bool closed=closeTalk>0&&now>=closeTalk;
            bool ended=!active&&state!=MainGameState.OtherUI&&(closed||now-firstTalk>.8);
            if(!InWorld||localMap!=room.Scene||ended){
                localTalk=-1;closeTalk=0;
                if(sentTalk&&room.Online)room.Send(Op.TalkToNpc,w=>w.Write(byte.MaxValue));
                sentTalk=false;return;
            }
            if(now<renewTalk)return;
            renewTalk=now+1;sentTalk=true;
            byte who=(byte)localTalk;
            room.Send(Op.TalkToNpc,w=>w.Write(who));
        }
        // A host changing maps does not end another player's conversation.
        // Keep the same anchor and continue to require a fresh nearby speaker.
        // Let native cutscenes, festivals and the overnight sequence take over.
        bool HostMayHold=>InWorld||room.Player&&!room.InMenu&&room.Scene!=40&&!room.Clock.PassingNight&&
            room.Player.currentGameState==MainGameState.Transition;
        internal void ReadTalk(Member visitor,BinaryReader reader){
            byte id=reader.ReadByte();reader.End();
            Packet.Require(id==255||id<Count);
            if(visitor==null||!visitor.Ready||visitor==room.Self)return;
            if(id==255){visitor.Talking=-1;return;}
            double now=Session.Now;
            if(!visitor.TalkRate.Allow(now,6,1)||!HostMayHold||visitor.Cinematic||!Scenes.Visible(visitor.Map)
               ||visitor.LastPose<=0||now-visitor.LastPose>3)return;
            var h=holds[id];
            if(h==null){
                var list=NPCManager.Instance?.npcMovements;if(list==null)return;
                for(int i=0;i<list.Count;i++){
                    var m=list[i];
                    if(!m||!m.npcFunction||(int)m.npcFunction.npcName!=id)continue;
                    if(Scenes.Id(m.currentScene)!=visitor.Map||m.state==NPCActionState.Sleep||m.isBossFight||
                       !m.gameObject.activeInHierarchy||((Vector2)m.transform.position-visitor.Pos).sqrMagnitude>25)return;
                    h=new Hold{Body=m,Map=visitor.Map,Anchor=m.transform.position,Paused=m.gameClockPause,Walking=m.isMoving};
                    WatchRoute(h);holds[id]=h;Force();break;
                }
            }
            if(h==null||h.Map!=visitor.Map||((Vector2)h.Anchor-visitor.Pos).sqrMagnitude>25)return;
            visitor.Talking=id;visitor.TalkUntil=now+3.25;
            Pin(h);
        }
        bool Held(NPCMovement movement){
            if(!movement||!movement.npcFunction)return false;
            int id=(int)movement.npcFunction.npcName;
            return id>=0&&id<Count&&holds[id]?.Body==movement;
        }
        static void SetPosture(NPCMovement m,bool walking){
            // The native animation picker also writes isMoving based on
            // direction. Clear its input for the idle clip, keep the facing
            // vector for the subsequent route step and for the network.
            var face=m.dir;
            if(!walking)m.dir=Vector2.zero;
            try{m.SwitchBasicAnimation();}
            finally{m.dir=face;m.isMoving=walking;}
        }
        static void Pin(Hold h){
            var m=h.Body;if(!m)return;
            m.gameClockPause=true;
            if(m.isMoving){
                m.isMoving=false;
                if(m.anim&&m.gameObject.activeInHierarchy)SetPosture(m,false);
            }
            if(m.rb)m.rb.position=(Vector2)h.Anchor;
            m.transform.position=h.Anchor;
        }
        // Native movement steps are stamped with an in-day arrival time.
        // If a conversation outlasts that time the native walker attempts
        // one whole tile per frame. Keep the route, never change the clock.
        static int DateOf(TimeManager t)=>t.gameYear*1000+t.gameSeason*100+t.gameDay;
        static void WatchRoute(Hold h){
            if(!h.Walking)return;
            try{
                var steps=h.Body.movementStepStack;
                var clock=TimeManager.Instance;
                if(!clock||steps==null||steps.Count==0)return;
                h.Day=DateOf(clock);
                h.From=clock.GetGameTime_Full.TotalSeconds_TwoHours;
                h.First=steps.Peek();
            }catch(Exception e){Entry.Warn("读取村民当前路线",e);}
        }
        static void ResumeRoute(Hold h){
            if(h.First==null)return;
            try{
                var path=h.Body.movementStepStack;
                var clock=TimeManager.Instance;
                if(!clock||DateOf(clock)!=h.Day||path==null||path.Count<1||path.Count>4096||
                   path.Peek()?.Pointer!=h.First.Pointer)return;
                int now=clock.GetGameTime_Full.TotalSeconds_TwoHours;
                if(now<=h.From)return;
                const int quarter=15*60,period=8*quarter;
                int first=-1,last=-1,pace=0;
                var it=path.GetEnumerator();
                while(it.MoveNext()){
                    var step=it.Current;
                    if(step==null||step.twoHour is <0 or >11||step.quarter is <0 or >7||step.second is <0 or >=quarter)return;
                    // The native clock orders the midnight period after 23:59.
                    int eta=(step.twoHour==0?12:step.twoHour)*period+step.quarter*quarter+step.second;
                    if(eta<last)return;
                    if(first<0)first=eta;
                    else if(pace==0&&eta>first)pace=eta-first;
                    last=eta;
                }
                if(first<0||first>now)return;
                // Leave time for the unfinished tile and the first queued one.
                // Shift every following deadline equally, without wrapping days.
                int stride=pace>0?Math.Clamp(pace,1,period/8):41;
                float fraction=Mathf.Clamp01(Vector2.Distance(h.Anchor,h.Body.nextWorldPosition));
                int delay=Math.Min(now-first+Mathf.CeilToInt(stride*(1+fraction)),13*period-1-last);
                if(delay<=0)return;
                it=path.GetEnumerator();
                while(it.MoveNext()){
                    var step=it.Current;
                    int eta=(step.twoHour==0?12:step.twoHour)*period+step.quarter*quarter+step.second+delay;
                    step.twoHour=eta/period%12;
                    step.quarter=eta%period/quarter;
                    step.second=eta%quarter;
                }
            }catch(Exception e){Entry.Warn("恢复村民行走",e);}
        }
        void ReleaseHold(int id){
            var h=holds[id];if(h==null)return;
            holds[id]=null;Force();var m=h.Body;if(!m)return;
            m.gameClockPause=h.Paused;
            if(h.Walking&&m.state!=NPCActionState.Sleep&&Scenes.Id(m.currentScene)==h.Map){
                if(!m.isBossFight&&HostMayHold)ResumeRoute(h);
                m.isMoving=true;
                if(m.anim&&m.gameObject.activeInHierarchy)m.SwitchBasicAnimation();
            }
        }
        void StopTalking(){
            localTalk=-1;localMap=255;renewTalk=closeTalk=0;sentTalk=false;
            for(int i=0;i<Count;i++)ReleaseHold(i);
        }
        void HostConversations(){
            double now=Session.Now;
            for(int i=0;i<Count;i++){
                var h=holds[i];if(h==null)continue;
                bool keep=false;
                if(HostMayHold&&h.Body&&h.Body.state!=NPCActionState.Sleep&&!h.Body.isBossFight&&Scenes.Id(h.Body.currentScene)==h.Map){
                    foreach(var m in room.People.Values){
                        if(!m.Ready||m.Talking!=i||m.Cinematic||m.Map!=h.Map||m.TalkUntil<=now||m.LastPose<=0||
                          now-m.LastPose>3||((Vector2)h.Anchor-m.Pos).sqrMagnitude>25)continue;
                        keep=true;break;
                    }
                }
                if(keep)Pin(h);else ReleaseHold(i);
            }
        }
    }
}
