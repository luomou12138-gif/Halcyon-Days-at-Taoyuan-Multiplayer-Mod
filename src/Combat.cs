using Loc=TogetherNotice.LocalText;
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using X.PlayerInfo;
using X.Map;

namespace TaoyuanTogether
{
    // A floor gets one difficulty when the first player enters its generated
    // instance. Presence can change the audience and loot, never HP. Neither
    // the native enemy tables nor the character's boss flags are rewritten.
    internal sealed partial class MineParty
    {
        const int FoeLimit=96;
        const byte NoLeader=255;
        readonly byte[] strength=new byte[5];
        readonly Dictionary<Chamber,Battle> battles=new();
        readonly Dictionary<IntPtr,Foe> activeFoes=new();
        readonly List<Chamber> staleBattles=new();
        Battle local;
        uint tokenSerial,strikeSerial;
        double nextRoster,nextFind,nextHealth,warningAt;
        byte bossStage=5;
        bool readingBase;
        IntPtr nativeHit;
        int lootSeed;

        internal static int ScaledHP(int raw,bool boss,int n){
            int scale=boss?n switch {2=>175,3=>300,4=>400,_=>100}:100+60*(Math.Clamp(n,1,4)-1);
            return (int)Math.Clamp(((long)raw*scale+50)/100,1,4000000);
        }
        static bool BossId(int id)=>id is >=5701 and <=5705;
        static bool IsBossRoom(Chamber c)=>c.Kind==(byte)RoomType.BossRoom;
        static bool CanAssist(Member p,Chamber c)=>p.Can(Rights.Mine)&&(c.Map!=37||!IsBossRoom(c)||p.Can(Rights.Ending));
        bool IsFighter(Member p,Chamber c)=>p!=null&&p.Ready&&p.Map==c.Map&&p.Cave==c&&p.FightRoom==c&&p.Combatant&&CanAssist(p,c)&&OnTeam(p,c.Map);
        static bool Present(byte mask,byte id)=>id<Session.Capacity&&(mask&(1<<id))!=0;

        sealed class Battle
        {
            internal Chamber C;
            internal byte Size,Mask,Leader=NoLeader;
            internal uint Visit,LastFrame;
            internal bool Synced;
            internal readonly Dictionary<uint,Foe> Foes=new();
        }
        sealed class Foe
        {
            internal uint Key;
            internal int Id,Raw,Max;
            internal float Left;
            internal bool Dead,Known;
            internal Enemy Body;
            internal bool Boss=>BossId(Id);
            internal Vector2 Destination,LastSent;
            internal double Seen,Sent;
            internal byte Facing,Anim;
        }
        void ResetBattle(){
            bossStage=5;nextRoster=0;strikeSerial=tokenSerial=0;
            nativeHit=IntPtr.Zero;lootSeed=0;motionSerial=0;
            Array.Clear(strength,0,strength.Length);battles.Clear();
        }
        void ClearFights(int map){
            if(local!=null&&local.C.Map==map)UnbindBattle();
            strength[map-33]=0;
            staleBattles.Clear();
            foreach(var c in battles.Keys)if(c.Map==map)staleBattles.Add(c);
            foreach(var c in staleBattles)battles.Remove(c);
        }
        void UnbindBattle(){
            foreach(var f in activeFoes.Values){f.Body=null;f.Seen=f.Sent=0;}
            activeFoes.Clear();local=null;nextFind=nextHealth=nextMotion=0;
        }
        byte Difficulty(Chamber c){
            if(!room.Host)return strength[c.Map-33];
            ref byte count=ref strength[c.Map-33];
            if(count==0){
                count=(byte)(expeditionMap==c.Map&&teamCount>0?teamCount:1);
            }
            return count;
        }
        Battle BattleAt(Chamber c){
            if(!c.Valid||c.Seed!=seeds[c.Map-33]||Ledger(c)==null)return null;
            if(!battles.TryGetValue(c,out var b)){
                if(battles.Count>=80)return null;
                battles[c]=b=new Battle{C=c,Size=Difficulty(c)};
            }
            return b;
        }
        byte OwnerStage(){
            var map=GridMapManager.Instance;
            return map?(byte)Math.Clamp((int)map.CurrentBossName,0,5):bossStage;
        }
        void ReadBossStage(BinaryReader r){
            bossStage=r.ReadByte();Packet.Require(bossStage<=5);AlignBossRoom();
        }
        internal void AlignBossRoom(){
            if(!room.Client||!generator||!IsLevel(level)||!room.Active)return;
            bool allowed=level!=37||room.Self?.Can(Rights.Ending)==true;
            generator.currentHasBossEnemy=allowed&&level-33==bossStage;
        }
        internal void PrepareIntro(BossRoomDirectorController controller,ref bool show,ref EnemyDetails details){
            if(!room.Client||!room.Online||!generator||!IsLevel(level)||!controller)return;
            AlignBossRoom();
            if(!generator.currentHasBossEnemy){show=false;return;}
            int expected=5701+bossStage;
            if(details?.enemyID!=expected){
                foreach(var data in Resources.FindObjectsOfTypeAll<EnemyDataList_SO>()){
                    if(!data)continue;
                    var d=data.GetBossDetails((BossName)bossStage);
                    if(d?.enemyID==expected){details=d;break;}
                }
            }
            show=details?.enemyID==expected;
        }
        internal bool VisitorInMine=>room.Client&&room.Online&&IsLevel(room.Scene);
        internal bool InArena=>VisitorInMine&&room.Self.Cave.Valid&&IsBossRoom(room.Self.Cave);
        internal bool PrivateDrop=>room.Online&&IsLevel(room.Scene)&&
            (nativeHit!=IntPtr.Zero||room.Self.Cave.Valid&&IsBossRoom(room.Self.Cave));

        void SweepFights(){
            if(Session.Now<nextRoster)return;
            nextRoster=Session.Now+.18;
            byte stage=OwnerStage();
            if(stage!=bossStage){
                bossStage=stage;
                if(room.People.Count>1)room.Cast(Op.MineSeeds,WriteSeeds);
            }
            if(battles.Count==0)return;
            foreach(var b in battles.Values)if(b.Mask!=0)Roster(b);
        }
        void Roster(Battle b,Member resync=null){
            byte mask=0,lead=NoLeader;
            foreach(var m in room.People.Values)if(IsFighter(m,b.C)){
                mask|=(byte)(1<<m.Id);if(m.Id<lead)lead=m.Id;
            }
            bool changed=b.Mask!=mask||!b.Synced;
            if(!changed&&resync==null)return;
            if(b.Leader!=lead)b.LastFrame=0;
            b.Mask=mask;b.Leader=lead;b.Synced=true;
            foreach(var p in room.People.Values){
                if(p==room.Self||p.FightRoom!=b.C||p.Cave!=b.C||!p.Ready||!changed&&p!=resync)continue;
                room.SendTo(p,Op.FightReady,w=>{
                    b.C.Write(w);w.Write(p.VisitToken);w.Write(b.Size);w.Write(mask);w.Write(lead);
                });
                if(p==resync)foreach(var f in b.Foes.Values)
                    if(f.Dead||f.Left!=f.Max)SendState(b,f,p,0,0);
            }
        }
        void SendReady(Member self,Battle b,bool alive){
            self.FightRoom=b.C;self.Combatant=alive;self.VisitToken=++tokenSerial;b.Visit=self.VisitToken;
            if(room.Host)Roster(b,self);
            else{
                b.Synced=false;
                room.Send(Op.FightReady,w=>{b.C.Write(w);w.Write(self.VisitToken);w.Write(alive);});
            }
        }
        void FightTick(Chamber c,Mine_Room q){
            var self=room.Self;
            bool entering=local==null||local.C!=c;
            if(entering){
                UnbindBattle();local=BattleAt(c);if(local==null)return;
                local.LastFrame=0;
            }
            var hp=PlayerAttributes.Instance;
            bool alive=room.Player&&room.Player.currentGameState is not (MainGameState.Transition or MainGameState.Timeline)
                &&hp&&!hp.isDead&&hp.currentHpValue>0&&CanAssist(self,c);
            if(entering||self.FightRoom!=c||self.Combatant!=alive)SendReady(self,local,alive);
            double now=Session.Now;
            if(now>=nextFind){
                nextFind=now+(IsBossRoom(c)?.55:2.0);
                foreach(var e in q.GetComponentsInChildren<Enemy>(true))
                    if(e&&!e.isDead&&e.currentEnemyDetails?.enemyID>0)Bind(e);
            }
            if(now>=nextHealth){
                nextHealth=now+.22;
                foreach(var f in local.Foes.Values){
                    if(!f.Body||!f.Body.gameObject.activeInHierarchy)continue;
                    if(f.Dead){if(!f.Body.isDead)HideDead(f);continue;}
                    if(!local.Synced||f.Body.isDead||f.Body.currentHealth<=0)continue;
                    if(f.Max!=ScaledHP(f.Raw,f.Boss,local.Size)||Math.Abs(f.Body.currentHealth-f.Left)>.01f)Paint(f);
                }
            }
            MotionTick(local,now);
        }
        // The native spawn container stays at its grid location while its Enemy
        // walks. Never key by current position, list order or native pointer.
        static uint Finger(Enemy e,int id){
            if(BossId(id))return (uint)id;
            var t=e.transform.parent;if(!t)return 0;
            var v=t.position;
            uint h=Add(Add(Add(2166136261u,id),Mathf.RoundToInt(v.x*32)),Mathf.RoundToInt(v.y*32));
            return h|0x80000000u;
        }
        Foe Bind(Enemy e){
            if(!e||local==null||!IsHere(local.C)||e.isDead)return null;
            if(activeFoes.TryGetValue(e.Pointer,out var known)&&known.Body==e)return known;
            int id=e.currentEnemyDetails?.enemyID??0;if(id<=0||e.currentHealth<=0)return null;
            if(BossId(id)&&(!IsBossRoom(local.C)||id!=5701+local.C.Map-33))return null;
            var q=e.GetComponentInParent<Mine_Room>();
            if(!q||q.roomIndex!=local.C.Index)return null;
            uint key=Finger(e,id);if(key==0)return null;
            int raw;
            readingBase=true;try{raw=e.FullHealth;}finally{readingBase=false;}
            if(raw<=0||raw>1000000)return null;
            if(!local.Foes.TryGetValue(key,out var f)){
                if(local.Foes.Count>=FoeLimit)return null;
                int max=ScaledHP(raw,BossId(id),local.Size);
                f=local.Foes[key]=new Foe{Key=key,Id=id,Raw=raw,Left=max,Max=max};
            }
            if(f.Id!=id||f.Raw!=raw||f.Body&&f.Body!=e&&!f.Body.isDead)return null;
            f.Body=e;activeFoes[e.Pointer]=f;
            if(f.Dead)HideDead(f);else Paint(f);
            return f;
        }
        internal void AdjustMax(Enemy e,ref int max){
            if(readingBase||local==null||e==null)return;
            if(activeFoes.TryGetValue(e.Pointer,out var f)&&f.Body==e&&f.Max>0)max=f.Max;
        }
        internal void DrawBar(Enemy e){
            if(local==null||!e||!activeFoes.TryGetValue(e.Pointer,out var f)||f.Body!=e||f.Dead)return;
            if(f.Boss)EventHandler.CallUpdateBossHealthBarUI(e.currentHealth,f.Max);
            else if(e.currentHPBar)e.currentHPBar.UpdateBar(e.currentHealth,f.Max);
        }
        void Paint(Foe f){
            if(f.Dead||!f.Body||f.Body.isDead)return;
            int max=ScaledHP(f.Raw,f.Boss,local.Size);
            if(max!=f.Max){
                // A client can learn the floor strength after the room loaded.
                // This runs once before the first snapshot, never on roster changes.
                if(!f.Known)f.Left=max;
                f.Max=max;
            }
            f.Body.currentHealth=Math.Clamp(f.Left,.001f,f.Max);
            DrawBar(f.Body);
        }
        static void HideDead(Foe f){
            var e=f.Body;if(!e)return;
            e.currentHealth=0;e.isDead=true;
            if(f.Boss)EventHandler.CallShowBossHealthBarUI(false);
            else if(e.currentHPBar)e.ShowHealthBar(false);
            e.gameObject.SetActive(false);
        }
        internal bool LocalStrike(Enemy e,float damage,bool crit,bool last){
            if(!room.Online||!IsLevel(room.Scene)||!e||nativeHit==e.Pointer)return true;
            if(!float.IsFinite(damage)||damage<=0||damage>1000000||e.isDead)return false;
            if(local==null||!IsHere(local.C))return false;
            var f=Bind(e);
            if(f==null)return !BossId(e.currentEnemyDetails?.enemyID??0)&&e.GetComponentInParent<Mine_Room>()==null;
            if(f.Dead||!room.Self.Combatant||room.Clock.Planning)return false;
            if(f.Boss&&(!room.Self.Can(Rights.Ending)&&room.Scene==37||!Present(local.Mask,0))){
                if(Session.Now>=warningAt){warningAt=Session.Now+3;
                    room.Note(Loc.T("等房主进入首领室后再一起攻击。","Wait for the host to join this boss room."));}
                return false;
            }
            if(room.Host){Resolve(local,f,room.Self,damage,crit,last);return false;}
            if(!local.Synced||!Present(local.Mask,room.Self.Id))return false;
            room.Send(Op.FightHit,w=>{
                local.C.Write(w);w.Write(local.Visit);w.Write(++strikeSerial);
                w.Write(f.Key);w.Write(f.Id);w.Write(f.Raw);w.Write(damage);w.Write(crit);w.Write(last);
            });
            return false;
        }
        void Resolve(Battle b,Foe f,Member actor,float damage,bool crit,bool last){
            if(f.Dead||!IsFighter(actor,b.C)||room.Clock.Planning||damage<=0)return;
            bool onMap=local==b&&IsHere(b.C);
            if(f.Boss&&(!onMap||!IsFighter(room.Self,b.C)||!f.Body||!f.Body.isPlaying))return;
            if(onMap&&f.Body&&(f.Body.isDead||!f.Body.gameObject.activeInHierarchy))return;
            if(onMap&&f.Body&&actor!=room.Self&&((Vector2)f.Body.transform.position-actor.Pos).sqrMagnitude>42*42)return;
            Roster(b);
            float was=f.Left;
            float next=Math.Max(0,was-damage);
            if(next>=was)return;
            bool lethal=next<=0;
            int seed=lethal&&!f.Boss?Roll():0;
            byte flags=(byte)(1|(crit?2:0)|(lethal?4:0));
            f.Left=next;f.Known=true;f.Dead=lethal;
            if(onMap&&f.Body){
                if(IsFighter(room.Self,b.C))Replay(f,was,crit,seed,last&&b.Size==1&&actor==room.Self);
                else if(lethal)HideDead(f);else Paint(f);
            }
            foreach(var p in room.People.Values)if(p!=room.Self&&p.Ready&&p.Cave==b.C&&p.FightRoom==b.C)
                SendState(b,f,p,IsFighter(p,b.C)?flags:(byte)0,IsFighter(p,b.C)?seed:0);
        }
        // Only the host creates a kill. Each recipient runs at most one native
        // death/XP/harvest, using a single scoped reward roll for the party.
        // Snapshots never carry a roll. No item IDs or grants come from a guest.
        void Replay(Foe f,float before,bool crit,int seed,bool last=false){
            var e=f.Body;if(!e||e.isDead)return;
            if(f.Dead&&f.Boss&&room.Client){FinishAssist(f);return;}
            var previous=nativeHit;int prior=lootSeed;
            try{
                nativeHit=e.Pointer;lootSeed=seed;
                e.currentHealth=before;
                e.GetHurt(f.Dead?before+1:Math.Max(.001f,before-f.Left),crit,last);
                if(e&&!f.Dead&&!e.isDead)Paint(f);
            }finally{nativeHit=previous;lootSeed=prior;}
        }
        void FinishAssist(Foe f){
            var q=f.Body.GetComponentInParent<Mine_Room>();
            HideDead(f);
            if(q){
                var controller=q.GetComponentInChildren<BossRoomDirectorController>(true);
                if(controller&&controller.teleportArray)controller.teleportArray.UnlockTeleport(true);
                if(controller&&controller.mine_DisplayStand)controller.mine_DisplayStand.gameObject.SetActive(false);
            }
            room.Note(Loc.T("共斗成功。首领奖励和剧情由房主结算，可使用传送阵离开。","Boss defeated. Only the host receives rewards and story progress. Use the portal to leave."),6);
        }
        internal void RollFor(Enemy e,ref SeedScope scope){
            if(e&&nativeHit==e.Pointer&&lootSeed>0)scope.Set(lootSeed);
        }
        internal void Heal(Enemy e){
            if(!room.Host||local==null||!e||!activeFoes.TryGetValue(e.Pointer,out var f)||!f.Boss||f.Dead)return;
            float next=Math.Clamp(e.currentHealth,f.Left,f.Max);if(next==f.Left)return;
            f.Left=next;Paint(f);
            foreach(var p in room.People.Values)if(p!=room.Self&&p.Ready&&p.Cave==local.C&&p.FightRoom==local.C)
                SendState(local,f,p,0,0);
        }
        void SendState(Battle b,Foe f,Member p,byte flags,int seed){
            room.SendTo(p,Op.Fight,w=>{
                b.C.Write(w);w.Write(p.VisitToken);w.Write(f.Key);w.Write(f.Id);w.Write(f.Raw);
                w.Write(f.Left);w.Write(flags);w.Write(seed);
            });
        }
        void ReceiveState(Chamber c,uint visit,BinaryReader r){
            uint key=r.ReadUInt32();int id=r.Int(1,300000),raw=r.Int(1,1000000);
            float left=r.Real(4000000);byte flags=r.ReadByte();int seed=r.Int(0,int.MaxValue);r.End();
            if(local==null||!local.Synced||local.C!=c||visit!=local.Visit||!IsHere(c))return;
            int max=ScaledHP(raw,BossId(id),local.Size);
            if(left<0||left>max||flags>7||key==0)return;
            if(!local.Foes.TryGetValue(key,out var f)){
                if(local.Foes.Count>=FoeLimit)return;
                local.Foes[key]=f=new Foe{Key=key,Id=id,Raw=raw,Max=max,Left=max};
            }
            if(f.Id!=id||f.Raw!=raw||f.Dead)return;
            float before=f.Left;f.Left=left;f.Max=max;f.Known=true;f.Dead=left<=0;
            if(!f.Body||f.Body.isDead)return;
            if((flags&1)!=0&&before>left&&(!f.Dead||f.Boss||seed>0))Replay(f,before,(flags&2)!=0,seed);
            else if(f.Dead)HideDead(f);else Paint(f);
        }
        void ReceiveStrike(Member from,Chamber c,uint visit,BinaryReader r){
            uint serial=r.ReadUInt32(),key=r.ReadUInt32();
            int id=r.Int(1,300000),raw=r.Int(1,1000000);float damage=r.Real(1000000);
            bool crit=r.ReadBoolean(),last=r.ReadBoolean();r.End();
            if(from==null||!IsFighter(from,c)||visit!=from.VisitToken||serial<=from.LastStrike||
                Session.Now-from.LastPose>3.5||!from.StrikeRate.Allow(Session.Now,60)||damage<=0||key==0)return;
            from.LastStrike=serial;
            if(!battles.TryGetValue(c,out var b))return;
            if(!b.Foes.TryGetValue(key,out var f)){
                if(local==b&&IsHere(c)){
                    var q=generator.rooms[c.Index];
                    foreach(var e in q.GetComponentsInChildren<Enemy>(true))if(e&&e.currentEnemyDetails?.enemyID==id)Bind(e);
                    if(!b.Foes.TryGetValue(key,out f))return;
                }else{
                    // No host body here: only track a regular creature in the
                    // sender's own room. A boss can never be killed remotely.
                    if(BossId(id)||id<5000||id>=5700||(key&0x80000000u)==0||b.Foes.Count>=FoeLimit)return;
                    int max=ScaledHP(raw,false,b.Size);
                    b.Foes[key]=f=new Foe{Key=key,Id=id,Raw=raw,Left=max,Max=max};
                }
            }
            if(f.Id!=id||f.Raw!=raw||f.Dead)return;
            Resolve(b,f,from,damage,crit,last);
        }
        internal void ReadFight(Member from,Op op,BinaryReader r){
            var c=Chamber.Read(r);var visit=r.ReadUInt32();
            if(op==Op.FightHit){Packet.Require(room.Host);ReceiveStrike(from,c,visit,r);return;}
            if(op==Op.Fight){Packet.Require(room.Client);ReceiveState(c,visit,r);return;}
            if(op==Op.FightMotion){ReadMotion(from,c,visit,r);return;}
            if(room.Host){
                bool alive=r.ReadBoolean();r.End();
                if(from==null||from.Cave!=c||visit<=from.VisitToken||!from.BattleRate.Allow(Session.Now,20,2))return;
                var b=BattleAt(c);if(b==null)return;
                from.FightRoom=c;from.VisitToken=visit;from.Combatant=alive;
                Roster(b,from);return;
            }
            byte n=r.ReadByte(),mask=r.ReadByte(),lead=r.ReadByte();r.End();
            Packet.Require(n>=1&&n<=4&&mask<16&&(lead==NoLeader||Present(mask,lead)));
            if(local==null||local.C!=c||local.Visit!=visit||!IsHere(c))return;
            if(local.Leader!=lead)local.LastFrame=0;
            strength[c.Map-33]=local.Size=n;local.Mask=mask;local.Leader=lead;local.Synced=true;
            foreach(var f in local.Foes.Values)if(f.Body&&!f.Dead)Paint(f);
        }
    }

    internal static partial class Hooks
    {
        static bool SharedHit(Enemy __instance,float __0,bool __1,bool __2){
            try{return S?.Mine.LocalStrike(__instance,__0,__1,__2)??true;}
            catch(Exception ex){Entry.Warn("Co-op damage",ex);return S?.Online!=true||!MineParty.IsLevel(S.Scene);}
        }
        static void SharedHealth(Enemy __instance,ref int __result)=>S?.Mine.AdjustMax(__instance,ref __result);
        static void SharedBar(Enemy __instance)=>S?.Mine.DrawBar(__instance);
        static void PrivateRoll(Enemy __instance,out MineParty.SeedScope __state){
            __state=default;S?.Mine.RollFor(__instance,ref __state);
        }
        static void EndRoll(MineParty.SeedScope __state)=>__state.Restore();
        static bool BossVictory()=>S?.Mine.VisitorInMine!=true;
        static bool Treasure()=>S?.Mine.InArena!=true;
        static bool LeaderHeal()=>S?.Mine.VisitorInMine!=true;
        static void AfterHeal(BossEnemy __instance)=>S?.Mine.Heal(__instance);
        static void GoingToRoom()=>S?.Mine.AlignBossRoom();
        static void PrepareBoss(BossRoomDirectorController __instance,ref bool __0,ref EnemyDetails __1){
            try{S?.Mine.PrepareIntro(__instance,ref __0,ref __1);}
            catch(Exception e){Entry.Warn("Co-op boss entrance",e);}
        }
    }
}
