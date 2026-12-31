using Loc=TogetherNotice.LocalText;
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using RNG=UnityEngine.Random;

namespace TaoyuanTogether
{
    // Room indices are only meaningful within one generated instance. Scene coordinates
    // alone are insufficient, even on the same level.
    internal readonly record struct Chamber(byte Map,int Seed,uint Layout,byte Index,byte Kind)
    {
        internal bool Valid=>MineParty.IsLevel(Map)&&Seed>0&&Layout!=0&&Index<16&&Kind<=3;
        internal bool SameFloor(Chamber b)=>Valid&&Map==b.Map&&Seed==b.Seed&&Layout==b.Layout;
        internal string Title=>Kind switch{
            (byte)RoomType.BossRoom=>Loc.T("首领室","Boss"),
            (byte)RoomType.StatueRoom=>Loc.T("神像室","Shrine"),
            _=>Loc.T("第","Room ")+(Index+1)+Loc.T("室","")
        };
        internal void Write(BinaryWriter w){
            w.Write(Map);w.Write(Seed);w.Write(Layout);w.Write(Index);w.Write(Kind);
        }
        internal static Chamber Read(BinaryReader r){
            var c=new Chamber(r.ReadByte(),r.ReadInt32(),r.ReadUInt32(),r.ReadByte(),r.ReadByte());
            Packet.Require(c.Valid);return c;
        }
    }

    internal sealed partial class MineParty
    {
        readonly Session room;
        readonly int[] seeds=new int[5];
        readonly bool[] visited=new bool[5];
        readonly double[] emptySince=new double[5];
        double checkAt;
        byte level;
        int run,index;
        uint layout;
        MineRoomGenerator generator;
        internal MineMapUI Map;
        internal MineParty(Session session){room=session;}
        internal static bool IsLevel(int scene)=>scene>=33&&scene<=37;
        internal static bool Together(Member a,Member b){
            if(a==null||b==null||a.Map!=b.Map)return false;
            if(!IsLevel(a.Map))return true;
            return a.Cave.Map==a.Map&&a.Cave.Valid&&a.Cave==b.Cave;
        }
        internal static void Forget(Member p){
            if(p==null||!p.Cave.Valid)return;
            p.Cave=default;p.FightRoom=default;p.Combatant=false;p.MapTag="";
        }
        static int Roll()=>System.Random.Shared.Next(1,int.MaxValue);
        internal void Reset(bool opening=false){
            ClearLayer();Map=null;checkAt=0;
            ResetBattle();ResetTrip();
            for(int i=0;i<5;i++){seeds[i]=opening?Roll():0;visited[i]=false;emptySince[i]=0;ClearHistory(i);}
        }
        internal void WriteSeeds(BinaryWriter w){foreach(int seed in seeds)w.Write(seed);w.Write(OwnerStage());}
        internal void ReadSeeds(BinaryReader r){
            for(int i=0;i<5;i++){
                int seed=r.Int(1,int.MaxValue);
                if(seeds[i]!=seed){ClearHistory(i);seeds[i]=seed;}
            }
            ReadBossStage(r);
        }
        void Sweep(){
            if(Session.Now<checkAt)return;
            checkAt=Session.Now+.35;
            int active=0;
            foreach(var p in room.People.Values)if(p.Ready&&IsLevel(p.Map))active|=1<<(p.Map-33);
            bool changed=false;
            for(int i=0;i<5;i++){
                if((active&(1<<i))!=0){visited[i]=true;emptySince[i]=0;continue;}
                if(!visited[i])continue;
                if(emptySince[i]==0){emptySince[i]=Session.Now;continue;}
                if(Session.Now-emptySince[i]<.85)continue;
                visited[i]=false;emptySince[i]=0;seeds[i]=Roll();ClearHistory(i);changed=true;
            }
            if(changed)room.Cast(Op.MineSeeds,WriteSeeds);
        }
        internal struct SeedScope{
            internal bool Active;
            internal RNG.State Saved;
            internal void Set(int seed){
                Saved=RNG.state;Active=true;RNG.InitState(seed);
            }
            internal void Restore(){if(Active){RNG.state=Saved;Active=false;}}
        }
        // The synchronous native generators run on the game thread. Scope RNG changes
        // tightly, including nested calls for the first room, and restore before returning.
        internal void Begin(MineRoomGenerator g,ref SeedScope scope){
            if(!room.Active||room.Self==null||!g)return;
            byte map=Scenes.Id(g.gameObject.scene.name);
            if(!IsLevel(map)||seeds[map-33]==0)return;
            ClearLayer();level=map;run=seeds[map-33];generator=g;index=0;
            scope.Set(run);
        }
        internal void BeforeItems(MineRoomGenerator g,Mine_Room q,ref SeedScope scope){
            if(!g||!generator||generator!=g||!q||run==0||q.roomIndex<0||q.roomIndex>=16)return;
            scope.Set(unchecked(run*397^(q.roomIndex+1)*73471));
        }
        static uint Add(uint h,int k)=>unchecked((h^(uint)k)*16777619u);
        internal void Built(MineRoomGenerator g){
            if(!g||generator!=g||g.rooms==null)return;
            var list=g.rooms;int n=list.Count;
            if(n<1||n>16)return;
            uint h=Add(2166136261,n);
            for(int i=0;i<n;i++){
                var q=list[i];if(!q||q.roomIndex!=i)return;
                var p=q.transform.position;
                h=Add(h,(int)q.currentRoomType);h=Add(h,(int)q.currentWallType);
                h=Add(Add(h,Mathf.RoundToInt(p.x*32)),Mathf.RoundToInt(p.y*32));
                foreach(char c in q.name)h=Add(h,c);
            }
            layout=h==0?1:h;AlignBossRoom();
        }
        internal Bounds? ActiveBounds(){
            if(!IsLevel(room.Scene)||!generator||level!=room.Scene||index<0||index>=generator.rooms.Count)return null;
            var bound=generator.rooms[index]?.cameraBound;
            return bound&&bound.enabled&&bound.bounds.size.x>1?bound.bounds:null;
        }
        internal void Reached(int number){
            if(number<0||number>=16||!generator)return;
            index=number;
        }
        void ClearLayer(){
            ClearLocal();UnbindBattle();generator=null;level=0;run=index=0;layout=0;
        }
        internal void SceneChanged(){
            Forget(room.Self);
            if(level!=0&&(!generator||room.Scene!=level&&Scenes.Visible(room.Scene)))ClearLayer();
        }
        internal void Tick(){
            TripTick();
            if(room.Host){Sweep();SweepFights();}
            if(!IsLevel(room.Scene))return;
            if(!generator||level!=room.Scene||layout==0||run!=seeds[level-33]||index>=generator.rooms.Count){
                Forget(room.Self);return;
            }
            var q=generator.rooms[index];
            if(!q)return;
            var here=new Chamber(level,run,layout,(byte)index,(byte)q.currentRoomType);
            if(room.Self.Cave!=here){
                Changed(room.Self,here);SendRoom(room.Self);
                if(room.Host)OnArrival(room.Self);else ApplyAll(here);
            }
            FightTick(here,q);
            WorkTick();
        }
        void Changed(Member actor,Chamber place){
            actor.FightRoom=default;actor.Combatant=false;actor.Cave=place;actor.MapTag="";
            actor.LastVisual=actor.OverviewAt=0;
            if(actor!=room.Self)room.World.OtherScene(actor);
            else room.World.SceneChange(false);
            room.RefreshPose();
        }
        void SendRoom(Member p,Member only=null){
            void Write(BinaryWriter w){w.Write(p.Id);p.Cave.Write(w);}
            if(room.Client)room.Send(Op.Chamber,Write);
            else if(only!=null)room.SendTo(only,Op.Chamber,Write);
            else room.Cast(Op.Chamber,Write,p);
        }
        internal void Joined(Member p){
            // A level may have emptied while a visitor was still loading.
            room.SendTo(p,Op.MineSeeds,WriteSeeds);
            WelcomeBack(p);
            foreach(var m in room.People.Values)
                if(p!=m&&m.Ready&&m.Cave.Valid&&m.Map==m.Cave.Map)SendRoom(m,p);
        }
        internal void Read(Member source,Op op,BinaryReader r){
            if(op==Op.MineSeeds){Packet.Require(room.Client);ReadSeeds(r);r.End();return;}
            if(op==Op.Chamber){
                byte id=r.ReadByte();var c=Chamber.Read(r);r.End();
                if(!room.People.TryGetValue(id,out var actor)||!actor.Ready||actor==room.Self)return;
                if(room.Host&&(actor!=source||!actor.CaveRate.Allow(Session.Now,12,2)))return;
                if(c.Seed!=seeds[c.Map-33]||actor.Cave==c)return;
                Changed(actor,c);
                if(room.Host){SendRoom(actor);OnArrival(actor);}
                return;
            }
            ReadWork(source,op,r);
        }
    }
}
