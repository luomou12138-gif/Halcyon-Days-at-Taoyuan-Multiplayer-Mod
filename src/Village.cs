using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace TaoyuanTogether
{
    // A snapshot owns only the village's physical state. Native conversations, gifts,
    // personal story events and social records are still evaluated by each character.
    internal sealed partial class Village
    {
        const int Count=28;
        const byte Walk=1, Sleep=2, Draw=4, Collide=8, Shadow=16, Interact=32, Trade=64;
        struct Pose
        {
            internal byte Id,Map,Flags,Shop;
            internal short X,Y;
            internal sbyte Dx,Dy;
            internal int Action;
            internal bool Has(byte flag)=>(Flags&flag)!=0;
            internal Vector2 At=>new Vector2(X/32f,Y/32f);
            internal Vector2 Dir=>new Vector2(Dx/100f,Dy/100f);
            internal bool Same(Pose p)=>Map==p.Map && X==p.X&&Y==p.Y&&Dx==p.Dx&&Dy==p.Dy&&Flags==p.Flags&&Shop==p.Shop&&Action==p.Action;
            // NPC id comes from the packet's presence mask. Each entry is still
            // independent of all earlier packets, even on a lossy connection.
            public void Write(BinaryWriter w){
                int direction=(Dx,Dy) switch{
                    (0,0)=>0,(0,-100)=>1,(-100,0)=>2,(100,0)=>3,(0,100)=>4,_=>5
                };
                w.Write((ushort)((Map==255?63:Map)|(Flags<<6)|(direction<<13)));
                w.Write(X);w.Write(Y);
                if(direction==5){w.Write(Dx);w.Write(Dy);}
                w.Write7BitEncodedInt(((Action+1)<<4)|(Shop==99?15:Shop));
            }
            internal static Pose Read(BinaryReader r,byte id){
                int bits=r.ReadUInt16(),dir=bits>>13;
                byte map=(byte)(bits&63);
                var p=new Pose{Id=id,Map=map==63?(byte)255:map,Flags=(byte)((bits>>6)&127),
                    X=r.ReadInt16(),Y=r.ReadInt16()};
                switch(dir){
                    case 0:break;
                    case 1:p.Dy=-100;break;
                    case 2:p.Dx=-100;break;
                    case 3:p.Dx=100;break;
                    case 4:p.Dy=100;break;
                    case 5:p.Dx=r.ReadSByte();p.Dy=r.ReadSByte();break;
                    default:throw new InvalidDataException();
                }
                int extra=r.Read7BitEncodedInt();
                p.Shop=(byte)((extra&15)==15?99:extra&15);
                p.Action=(extra>>4)-1;
                Packet.Require(p.Id<Count&&(Scenes.Visible(p.Map)||p.Map==255)&&(p.Shop<=9||p.Shop==99)&&
                    p.Action is >=-1 and <=10000000&&Math.Abs((int)p.Dx)<=100&&Math.Abs((int)p.Dy)<=100);
                return p;
            }
        }
        sealed class Track
        {
            internal NPCMovement Body;
            internal Pose Latest;
            internal Vector2 From;
            internal double Time,Span;
            internal bool Known,Controlled,Recheck;
            internal byte AppliedMap=255,Panel=255,Flags,Candidate=255;
            internal double Since;
            internal int AppliedAction=-2;
            internal uint Seq,Applied;
            internal Vector2 Sample(double now)=>Span<=0?Latest.At:Vector2.Lerp(From,Latest.At,(float)((now-Time)/Span));
            internal void Receive(Pose p,uint seq,double now){
                var from=Sample(now);
                bool step=Known&&Latest.Map==p.Map&&now-Time<.75&&(from-p.At).sqrMagnitude<9;
                From=step?from:p.At;
                Span=step?Math.Clamp(now-Time,.085,.24):0;
                Time=now;Known=true;Latest=p;Seq=seq;
            }
        }
        readonly Session room;
        readonly Track[] tracks=Enumerable.Range(0,Count).Select(_=>new Track()).ToArray();
        readonly HashSet<IntPtr> controlled=new();
        double next,last,received,lookup;
        uint outgoing,incoming;
        ulong lastAudience;
        byte lastScene=255;
        bool applying;
        internal int VisibleCount{get;private set;}
        internal bool Fresh=>room.Online&&room.Client&&received>0&&(Session.Now-received<4||room.Owner?.Cinematic==true);
        internal void ResumeView(){
            if(received<=0)return;
            // Keep the latest valid projection until the host's new full
            // snapshot. Never switch briefly to a guest's unrelated schedule.
            received=Session.Now;
            foreach(var t in tracks)if(t.Known){t.Time=received;t.Span=0;t.Recheck=true;}
        }
        internal Village(Session session){room=session;}
        internal void Force(){next=last=0;}
        bool InWorld=>room.Player&&Scenes.Visible(room.Scene)&&
            room.Player.currentGameState is not(MainGameState.Transition or MainGameState.Timeline or MainGameState.Festival);
        bool Allowed=>InWorld;
        internal bool Owns(NPCMovement n)=>room.Host?Held(n):applying&&n&&controlled.Contains(n.Pointer);
        // The native schedule may re-show a remote NPC after a scene callback.
        // Wake only the affected track, even if no pose packet has changed.
        internal void VisibilityUpdated(NPCMovement m){
            if(!Owns(m)||!m.npcFunction)return;
            int id=(int)m.npcFunction.npcName;
            if(id>=0&&id<Count&&tracks[id].Body==m)tracks[id].Recheck=true;
        }
        internal string Location(int id)
        {
            if(id<0||id>=Count||(!room.Host&&!Fresh))return "";
            var t=tracks[id];return t.Known&&Scenes.Visible(t.Latest.Map)?Scenes.Name(t.Latest.Map):"";
        }
        internal void Clear(){
            StopTalking();
            applying=false;controlled.Clear();
            for(int i=0;i<Count;i++)tracks[i]=new Track();
            incoming=outgoing=0;lastAudience=0;last=next=received=lookup=0;VisibleCount=0;lastScene=255;
        }
        static sbyte Unit(float f)=>(sbyte)Mathf.Clamp(Mathf.RoundToInt(f*100),-100,100);
        internal static short Q(float f)=>(short)Mathf.Clamp(Mathf.RoundToInt(f*32),short.MinValue,short.MaxValue);
        static Pose Observe(NPCMovement m,int id,byte scene)
        {
            var f=m.npcFunction;var v=m.transform.position;var d=m.dir;var map=Scenes.Id(m.currentScene);
            if(!Scenes.Visible(map))map=255;
            bool elsewhere=map!=scene, active=m.gameObject.activeInHierarchy;
            int action=m.actionExecutor?.currentAction?.actionID??-1;
            int shop=(int)f.currentShopName;
            return new Pose{Id=(byte)id,Map=map,X=Q(v.x),Y=Q(v.y),Dx=Unit(d.x),Dy=Unit(d.y),
                Shop=(byte)(shop>=0&&shop<=9?shop:99),Action=action>=0&&action<=10000000?action:-1,
                Flags=(byte)((m.isMoving?Walk:0)|(m.state==NPCActionState.Sleep?Sleep:0)|
                    (active&&(elsewhere||m.spriteRenderer?.enabled==true)?Draw:0)|
                    (active&&(elsewhere||m.coll?.enabled==true)?Collide:0)|
                    (m.showShadow?Shadow:0)|(m.actionInteractable?Interact:0)|(f.isTradeTime?Trade:0))};
        }
        internal void Tick()
        {
            if(room.Client){
                ClientConversation(Session.Now);
                if(applying&&!Fresh&&Allowed){
                    applying=false;controlled.Clear();
                    foreach(var t in tracks)t.Controlled=false;
                    var npcs=NPCManager.Instance;
                    if(npcs){npcs.UpdateNPCScheduleAfterRestoreData();npcs.CheckNPCVisiable();}
                }
                return;
            }
            double now=Session.Now;
            HostConversations();
            if(now<next||!InWorld||room.People.Count<2)return;
            next=now+.16;
            var list=NPCManager.Instance?.npcMovements;if(list==null||list.Count==0)return;
            // Complete per-NPC records let a lost change heal on the next full refresh.
            // Keep the full timer independent of walking or the quiet tracks could expire.
            // Off-screen walking is only needed by the overview. Map changes
            // still travel immediately. Refresh on arrival even if no NPC moved.
            ulong audience=0;
            foreach(var person in room.People.Values)
                if(person!=room.Self&&person.Ready&&Scenes.Visible(person.Map))
                    audience|=1UL<<person.Map;
            bool all=last==0||now-last>=.95||room.Scene!=lastScene||audience!=lastAudience;
            lastAudience=audience;
            uint seen=0,send=0;
            for(int i=0;i<list.Count;i++){
                var m=list[i];if(!m||!m.npcFunction)continue;
                int id=(int)m.npcFunction.npcName;
                if(id<0||id>=Count||(seen&(1u<<id))!=0)continue;
                var t=tracks[id];var p=Observe(m,id,room.Scene);
                // A route may briefly visit an intermediate map between two movement steps.
                // Keep the previous complete state until the new scene has settled.
                if(t.Known&&t.Latest.Map!=p.Map){
                    if(t.Candidate!=p.Map||t.Since==0){t.Candidate=p.Map;t.Since=now;}
                    if(now-t.Since<.34)p=t.Latest;
                    else t.Since=0;
                }else t.Since=0;
                bool observed=p.Map<64&&(audience&(1UL<<p.Map))!=0;
                if(all||!t.Known||t.Latest.Map!=p.Map||observed&&!t.Latest.Same(p)){
                    send|=1u<<id;
                }
                t.Known=true;t.Latest=p;
                seen|=1u<<id;
            }
            if(send==0)return;
            if(all)last=now;
            lastScene=room.Scene;
            room.Cast(Op.Village,w=>{
                w.Write(++outgoing);w.Write(send);
                for(int i=0;i<Count;i++)if((send&(1u<<i))!=0)tracks[i].Latest.Write(w);
            },null,false);
        }
        internal void Read(BinaryReader r)
        {
            uint index=r.ReadUInt32();if(index<=incoming)return;
            uint present=r.ReadUInt32();Packet.Require(present!=0&&(present>>Count)==0);
            Span<Pose> poses=stackalloc Pose[Count];int n=0;
            for(byte i=0;i<Count;i++)if((present&(1u<<i))!=0)poses[n++]=Pose.Read(r,i);
            r.End();received=Session.Now;incoming=index;
            for(int i=0;i<n;i++)tracks[poses[i].Id].Receive(poses[i],index,received);
        }
        void Bind(double now)
        {
            var list=NPCManager.Instance?.npcMovements;if(list==null)return;
            lookup=now+1;
            for(int i=0;i<list.Count;i++){
                var m=list[i];if(!m||!m.npcFunction)continue;
                int id=(int)m.npcFunction.npcName;if(id<0||id>=Count)continue;
                var t=tracks[id];
                if(t.Body!=m){
                    if(t.Body!=null)controlled.Remove(t.Body.Pointer);
                    t.Body=m;t.Controlled=false;
                }
            }
        }
        internal void Late()
        {
            if(room.Host){HostConversations();return;}
            if(!room.Client||!Fresh)return;
            if(!Allowed){if(applying){applying=false;lookup=0;foreach(var t in tracks)t.Controlled=false;controlled.Clear();}return;}
            double now=Session.Now;
            if(now>=lookup||lastScene!=room.Scene)Bind(now);
            applying=true;lastScene=room.Scene;VisibleCount=0;
            for(int i=0;i<Count;i++){
                var t=tracks[i];var m=t.Body;if(!m||!t.Known)continue;
                if(now-t.Time>=4&&room.Owner?.Cinematic!=true){if(t.Controlled)controlled.Remove(m.Pointer);t.Controlled=false;continue;}
                var p=t.Latest;
                bool speaking=localTalk==i&&p.Map==localMap&&p.Has(Draw);
                if(speaking)p.Flags=(byte)(p.Flags&~Walk);
                bool here=p.Map==room.Scene&&p.Has(Draw);
                if(here)VisibleCount++;
                bool first=!t.Controlled,change=first||t.AppliedMap!=p.Map||t.Panel!=room.Scene;
                if(!change&&t.Applied==t.Seq&&!here&&!t.Recheck)continue;
                if(!change&&Scenes.Visible(p.Map)&&m.currentScene!=Scenes.Keys[p.Map])change=true;
                if(first){
                    m.ForceStopMovement();m.StopAllCoroutines();controlled.Add(m.Pointer);t.Controlled=true;
                }
                bool pose=change||t.Applied!=t.Seq||t.Recheck||p.Flags!=t.Flags;
                if(change)m.currentScene=Scenes.Visible(p.Map)?Scenes.Keys[p.Map]:"";
                var v=t.Sample(now);
                if(!here)v=p.At;
                if(speaking){
                    // No local scheduling or jump while the start message
                    // is in flight. Converge gently to the stopped actor.
                    if(!t.Latest.Has(Walk))speakerAt=Vector2.MoveTowards(speakerAt,p.At,Time.unscaledDeltaTime*2f);
                    v=speakerAt;
                }
                if(pose){
                    m.currentGridPosition=new Vector3Int(Mathf.FloorToInt(v.x),Mathf.FloorToInt(v.y),0);
                    m.dir=p.Dir;m.isMoving=p.Has(Walk);
                    m.state=p.Has(Sleep)?NPCActionState.Sleep:NPCActionState.Normal;
                    var f=m.npcFunction;
                    if(f){
                        if((int)f.currentShopName!=p.Shop)f.BindShop((NPCShopName)p.Shop);
                        f.isTradeTime=p.Has(Trade);
                    }
                }
                if(m.rb)m.rb.position=v;
                var tr=m.transform;tr.position=new Vector3(v.x,v.y,tr.position.z);
                if(change)m.CheckVisiable();
                if(here&&m.spriteRenderer&&!m.spriteRenderer.enabled)m.spriteRenderer.enabled=true;
                if(pose){
                    if(here&&(change||p.Action!=t.AppliedAction)){
                        var a=p.Action>=0?m.actionsDataList?.GetActionDetailsByID(p.Action):null;
                        if(a!=null)m.ApplyActionVisual(a);
                        else{m.canPlayStopAnimation=false;m.stopAnimationClip=null;}
                    }
                    m.actionInteractable=p.Has(Interact);m.showShadow=p.Has(Shadow);
                    if(m.spriteRenderer&&m.spriteRenderer.enabled!=here)m.spriteRenderer.enabled=here;
                    if(m.coll&&m.coll.enabled!=(here&&p.Has(Collide)))m.coll.enabled=here&&p.Has(Collide);
                    if(m.shadowObj&&m.shadowObj.activeSelf!=(here&&p.Has(Shadow)))m.shadowObj.SetActive(here&&p.Has(Shadow));
                    if(here&&m.anim&&(change||p.Has(Walk)||p.Flags!=t.Flags||p.Action!=t.AppliedAction||!m.canPlayStopAnimation))
                        SetPosture(m,p.Has(Walk));
                    t.Recheck=false;t.Applied=t.Seq;t.AppliedMap=p.Map;t.Flags=p.Flags;t.AppliedAction=p.Action;t.Panel=room.Scene;
                }
            }
        }
    }
}
