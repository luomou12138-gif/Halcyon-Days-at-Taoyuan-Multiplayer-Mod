using Loc=TogetherNotice.LocalText;
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using X.Inventory;

namespace TaoyuanTogether
{
    internal sealed partial class MineParty
    {
        // The host serializes normal mineral nodes and ordinary two-way gates. Only
        // the acting game's native method can spend a key or roll a harvest. No item
        // type, item quantity, damage or quest progress is accepted from the wire.
        const byte Done=255;
        const uint Gate=0x80000000u;
        sealed class Site {
            internal uint Key;
            internal Stone Rock;
            internal Mine_Door A,B;
            internal Vector2 Point;
            internal Mine_Door Door(int n)=>n==(int)(Key>>4&15)?A:B;
        }
        sealed class Action {
            internal Chamber Place;
            internal uint Key,Number;
            internal int Tool;
            internal bool Multi;
            internal Vector3 Position;
            internal Member Actor;
            internal double Until;
            internal void Write(BinaryWriter w){
                Place.Write(w);w.Write(Key);w.Write(Number);
            }
            internal static Action Read(BinaryReader r)=>new Action{Place=Chamber.Read(r),Key=r.ReadUInt32(),Number=r.ReadUInt32()};
        }
        sealed class History {
            internal uint Layout;
            internal readonly Dictionary<uint,byte> Values=new();
            internal readonly Dictionary<uint,Action> Locks=new();
        }
        readonly History[] history=new History[5];
        readonly Dictionary<uint,Site> sites=new();
        readonly Dictionary<IntPtr,uint> stoneKeys=new(),gateKeys=new();
        readonly Dictionary<uint,Action> pendingWork=new();
        readonly List<uint> obsolete=new();
        bool executing,gatesKnown;
        uint serial;
        double nextWorkCheck;
        internal bool Busy=>pendingWork.Count!=0;
        void ClearHistory(int i){history[i]=null;ClearFights(i+33);}
        void ClearLocal(){
            sites.Clear();stoneKeys.Clear();gateKeys.Clear();pendingWork.Clear();
            gatesKnown=executing=false;nextWorkCheck=0;
        }
        History Ledger(Chamber c){
            if(!c.Valid||seeds[c.Map-33]!=c.Seed)return null;
            var log=history[c.Map-33]??=new History{Layout=c.Layout};
            return log.Layout==c.Layout?log:null;
        }
        internal void Spawned(MineRoomGenerator g,Mine_Room q){
            if(!g||g!=generator||!q||run==0||q.roomIndex<0||q.roomIndex>=16)return;
            var origin=q.transform.position;
            foreach(var s in q.GetComponentsInChildren<Stone>(true)){
                if(!s||s.hasKey||s.keyItemID>0||s.transform==q.transform)continue;
                int id=s.stoneDetails?.seedID??0;
                if(id is not (>=2101 and <=2110 or >=2201 and <=2204))continue;
                var pos=s.transform.position;
                int x=Mathf.RoundToInt((pos.x-origin.x)*4)+100,y=Mathf.RoundToInt((pos.y-origin.y)*4)+64;
                if(x<0||x>=256||y<0||y>=256)continue;
                uint key=(uint)(q.roomIndex<<24|x<<16|y<<8|(id-2100));
                if(sites.TryAdd(key,new Site{Key=key,Rock=s,Point=pos}))stoneKeys[s.Pointer]=key;
            }
        }
        void IndexGates(){
            if(!generator||gatesKnown)return;
            var rooms=generator.rooms;
            bool ready=true;
            for(int i=0;i<rooms.Count;i++){
                var q=rooms[i];if(!q||q.currentRoomType==RoomType.BossRoom)continue;
                foreach(var t in q.GetComponentsInChildren<Mine_Teleport>(true)){
                    if(!t)continue;
                    var other=t.targetRoom;
                    if(!other){ready=false;continue;}
                    int j=other.roomIndex;
                    if(j<0||j>=rooms.Count||i==j||other.currentRoomType==RoomType.BossRoom)continue;
                    var root=t.transform.parent;
                    if(!root)continue;
                    var d=root.GetComponentInChildren<Mine_Door>(true);
                    if(!d||d.isDoorToBoss||d.keyItemID!=10001+level-33)continue;
                    uint key=Gate|(uint)(Math.Min(i,j)<<4|Math.Max(i,j));
                    if(!sites.TryGetValue(key,out var entry))sites[key]=entry=new Site{Key=key};
                    if(i<j)entry.A=d;else entry.B=d;
                    gateKeys[d.Pointer]=key;
                }
            }
            gatesKnown=ready;
        }
        static bool GateKey(uint k)=>(k&Gate)!=0;
        static bool Applies(uint k,int n){
            if(GateKey(k))return (k&0x7fffff00)==0&&(k>>4&15)<(k&15)&&((k>>4&15)==n||(k&15)==n);
            return k>>24==n&&(k&255) is >=1 and <=10 or >=101 and <=104;
        }
        bool IsHere(Chamber c)=>room.Online&&c.Valid&&c==room.Self.Cave&&c.Map==room.Scene&&c.Seed==run&&c.Layout==layout;
        void WorkTick(){
            if(!gatesKnown&&Session.Now>=nextWorkCheck){
                nextWorkCheck=Session.Now+.45;
                IndexGates();
                if(gatesKnown)ApplyAll(room.Self.Cave);
            }
            if(pendingWork.Count==0)return;
            obsolete.Clear();
            foreach(var e in pendingWork)if(!IsHere(e.Value.Place)||Session.Now>=e.Value.Until)obsolete.Add(e.Key);
            foreach(var k in obsolete)pendingWork.Remove(k);
        }
        static void Unlock(Mine_Door d){
            if(d&&!d.isDoorToBoss&&!d.isUnlocking&&d.lockDoor&&d.lockDoor.activeSelf)d.UnlockDoor(false);
        }
        void Apply(uint key,byte value){
            if(!sites.TryGetValue(key,out var s)||value==0)return;
            if(GateKey(key)){
                if(value==Done){Unlock(s.A);Unlock(s.B);}
                return;
            }
            var x=s.Rock;
            if(!x||x.hasKey||x.keyItemID>0)return;
            if(value==Done){
                // Hide only this native node. Running its harvest effect again would
                // duplicate drops, XP and any rolled treasure on every participant.
                if(x.gameObject.activeSelf)x.gameObject.SetActive(false);
            }else if(x.harvestActionCount<value)x.harvestActionCount=value;
        }
        void ApplyAll(Chamber c){
            if(!IsHere(c))return;
            var log=Ledger(c);if(log==null)return;
            foreach(var e in log.Values)if(Applies(e.Key,c.Index))Apply(e.Key,e.Value);
        }

        // Some level prefabs leave isDoorToBoss false on the statue-room side.
        // The linked destination, not the label alone, determines the rule. The
        // way out must remain usable after the host withdraws permission.
        static bool LeadsToBoss(Mine_Door door,Mine_Room source){
            if(!source||source.currentRoomType==RoomType.BossRoom)return false;
            if(door.isDoorToBoss)return true;
            foreach(var t in source.GetComponentsInChildren<Mine_Teleport>(true)){
                if(!t||!t.targetRoom||t.targetRoom.currentRoomType!=RoomType.BossRoom)continue;
                var root=t.transform.parent;
                if(root&&root.GetComponentInChildren<Mine_Door>(true)==door)return true;
            }
            return false;
        }
        internal bool MayCross(Mine_Teleport passage,Collider2D other){
            if(!room.Client||!room.Online||room.Scene!=37||!passage||!passage.targetRoom||
               passage.targetRoom.currentRoomType!=RoomType.BossRoom||room.Self.Can(Rights.Ending))return true;
            if(other&&room.Player&&(other.transform==room.Player.transform||other.transform.IsChildOf(room.Player.transform)))
                room.Note(Loc.T("进入火凰首领室需要房主开放「结局剧情与道具」。","Ask the host to allow endings before entering the Fire Phoenix room."));
            return false;
        }
        bool WaitForRoom(){
            room.Note(Loc.T("矿室尚未同步，请稍等。若仍不同步，回矿口重新进入。","Waiting for room sync. Re-enter from the mine entrance if needed."));
            return false;
        }
        // Personal key nodes, treasure and boss gates stay on the native path.
        // Ordinary sites require a matching shared room even during transitions.
        internal bool OpenDoor(Mine_Door door){
            if(executing||!room.Online||!IsLevel(room.Scene)||!door)return true;
            if(!gatesKnown)IndexGates();
            if(!gateKeys.TryGetValue(door.Pointer,out uint key)){
                var source=door.GetComponentInParent<Mine_Room>();
                if(source&&source.currentRoomType==RoomType.BossRoom)return true;
                if(door.isDoorToBoss||LeadsToBoss(door,source))return room.Scene!=37||Traveler.EndingAllowed();
                if(door.keyItemID!=10001+room.Scene-33)return true;
                return WaitForRoom();
            }
            if(!IsHere(room.Self.Cave))return WaitForRoom();
            if(!door.lockDoor||!door.lockDoor.activeSelf||door.isUnlocking)return false;
            if(InventoryManager.Instance.GetBagAmount(door.keyItemID)<1){room.Note(Loc.T("需要这一层的耀石才能开门。","You need a light stone from this floor."));return false;}
            BeginWork(new Action{Key=key});return false;
        }
        internal bool Strike(Stone s,ItemDetails item,Vector3 position,bool multi){
            if(executing||!room.Online||!IsLevel(room.Scene)||!s||s.hasKey||s.keyItemID>0)return true;
            if(s.stoneDetails?.seedID is not (>=2101 and <=2110 or >=2201 and <=2204))return true;
            if(!IsHere(room.Self.Cave)||!stoneKeys.TryGetValue(s.Pointer,out uint key))return WaitForRoom();
            if(!s.gameObject.activeInHierarchy)return false;
            if(!multi&&(item==null||s.stoneDetails==null||s.stoneDetails.CheckToolAvailable(item.itemID)<=0))return true;
            BeginWork(new Action{Key=key,Tool=item?.itemID??0,Position=position,Multi=multi});
            return false;
        }
        void BeginWork(Action a){
            var me=room.Self;
            if(!me.Can(Rights.Mine)){room.Note(Loc.T("房主未开放「共同采矿与开门」。","Ask the host for mining access."));return;}
            if(room.Clock.Planning||pendingWork.Count>=16||pendingWork.ContainsKey(a.Key))return;
            a.Place=me.Cave;a.Number=++serial;a.Actor=me;a.Until=Session.Now+3;
            if(!Applies(a.Key,a.Place.Index))return;
            var log=Ledger(a.Place);
            if(log==null){room.Note(Loc.T("矿室布局不同，请从矿口重新进入。","Room layouts differ. Re-enter from the mine entrance."));return;}
            if(log.Values.TryGetValue(a.Key,out byte value)&&value==Done){
                Apply(a.Key,value);return;
            }
            if(room.Host){
                if(!Reserve(me,a,log))return;
                Submit(me,a,Execute(a));
            }else{
                pendingWork[a.Key]=a;
                room.Send(Op.MineUse,a.Write);
            }
        }
        bool Reserve(Member actor,Action a,History log){
            if(log==null||!actor.Ready||actor.Cave!=a.Place||actor.Map!=a.Place.Map||!actor.Can(Rights.Mine)||
               !Applies(a.Key,a.Place.Index)||a.Place.Kind==(byte)RoomType.BossRoom||room.Clock.Planning)return false;
            if(actor!=room.Self&&(Session.Now-actor.LastPose>3.5||!actor.MineRate.Allow(Session.Now,26,2)))return false;
            if(log.Values.TryGetValue(a.Key,out var value)&&value==Done)return false;
            if(log.Locks.TryGetValue(a.Key,out var owner)&&Session.Now<owner.Until)return false;
            if(log.Locks.Count>=32){
                obsolete.Clear();
                foreach(var e in log.Locks)if(Session.Now>=e.Value.Until)obsolete.Add(e.Key);
                foreach(uint old in obsolete)log.Locks.Remove(old);
                if(log.Locks.Count>=32)return false;
            }
            if(log.Values.Count>=4096)return false;
            if(a.Place.SameFloor(room.Self.Cave)&&generator){
                if(a.Place.Index>=generator.rooms.Count)return false;
                if(!gatesKnown)IndexGates();
                if(sites.TryGetValue(a.Key,out var site)){
                    Vector2 point=site.Point;
                    if(GateKey(a.Key)){
                        var d=site.Door(a.Place.Index);if(!d||d.isDoorToBoss)return false;
                        point=d.transform.position;
                    }
                    if((actor.Pos-point).sqrMagnitude>6*6)return false;
                }else if(GateKey(a.Key)||generator.rooms[a.Place.Index].hasGenerateStone)return false;
            }
            a.Actor=actor;a.Until=Session.Now+4;log.Locks[a.Key]=a;return true;
        }
        byte Execute(Action a){
            if(!IsHere(a.Place)||!room.Self.Can(Rights.Mine)||!room.Player||room.Clock.Planning||
                room.Player.currentGameState is MainGameState.Timeline or MainGameState.Transition||
                !sites.TryGetValue(a.Key,out var site))return 0;
            var here=room.Player.transform.position;
            try{
                executing=true;
                if(GateKey(a.Key)){
                    var d=site.Door(a.Place.Index);
                    if(!d||d.isDoorToBoss||d.isUnlocking||!d.lockDoor||!d.lockDoor.activeSelf||
                        (d.transform.position-here).sqrMagnitude>25||d.keyItemID!=10001+level-33)return 0;
                    var inv=InventoryManager.Instance;
                    int old=inv.GetBagAmount(d.keyItemID);if(old<1)return 0;
                    d.UnlockDoor(true);
                    return inv.GetBagAmount(d.keyItemID)==old-1?Done:(byte)0;
                }
                var s=site.Rock;
                if(!s||!s.gameObject.activeInHierarchy||s.hasKey||s.keyItemID>0||s.stoneDetails==null||
                    (site.Point-(Vector2)here).sqrMagnitude>25)return 0;
                int was=s.harvestActionCount;
                int target=0;
                if(a.Multi){
                    var multi=s.GetComponent<Stone_MultiTool>();if(!multi)return 0;
                    multi.MultiToolHarvestItem(a.Position);
                }else{
                    var item=SharedWorld.Detail(a.Tool);
                    if(item==null||s.stoneDetails.CheckToolAvailable(a.Tool)<=0)return 0;
                    target=s.stoneDetails.GetTotalRequireCount(a.Tool);
                    s.ProcessToolAction(item,a.Position);
                }
                if(!s||!s.gameObject.activeSelf)return Done;
                int now=s.harvestActionCount;
                if(a.Multi||target>0&&now>=target)return Done;
                return now>was?(byte)Math.Clamp(now,1,64):(byte)0;
            }catch(Exception e){Entry.Warn(Loc.T("共同采矿","Mining"),e);return 0;}
            finally{executing=false;}
        }

        void Submit(Member actor,Action a,byte value){
            var log=Ledger(a.Place);
            if(log==null||!log.Locks.TryGetValue(a.Key,out var held)||actor!=held.Actor||held.Number!=a.Number||held.Place!=a.Place)return;
            log.Locks.Remove(a.Key);
            if(value==0||value!=Done&&(GateKey(a.Key)||value>64))return;
            if(log.Values.TryGetValue(a.Key,out byte old)&&value<=old)return;
            log.Values[a.Key]=value;
            if(a.Place.SameFloor(room.Self.Cave)&&(actor!=room.Self||GateKey(a.Key)))Apply(a.Key,value);
            foreach(var p in room.People.Values){
                if(p==room.Self||!p.Ready||!a.Place.SameFloor(p.Cave))continue;
                room.SendTo(p,Op.MineState,w=>{
                    a.Place.Write(w);w.Write(actor.Id);w.Write((ushort)1);w.Write(a.Key);w.Write(value);
                });
            }
        }
        void OnArrival(Member actor){
            var place=actor.Cave;
            var log=Ledger(place);if(log==null)return;
            if(actor==room.Self){ApplyAll(place);return;}
            if(log.Values.Count==0)return;
            int count=0;foreach(var e in log.Values)if(Applies(e.Key,place.Index))count++;
            if(count==0)return;
            room.SendTo(actor,Op.MineState,w=>{
                place.Write(w);w.Write((byte)255);w.Write((ushort)count);
                foreach(var e in log.Values)if(Applies(e.Key,place.Index)){w.Write(e.Key);w.Write(e.Value);}
            });
        }
        void ReadWork(Member source,Op op,BinaryReader r){
            if(op==Op.MineState){
                Packet.Require(room.Client);
                var place=Chamber.Read(r);byte id=r.ReadByte();int count=r.Count(4096);
                if(!room.Self.Cave.SameFloor(place))return;
                var log=Ledger(place);if(log==null)return;
                for(int i=0;i<count;i++){
                    uint key=r.ReadUInt32();byte value=r.ReadByte();
                    if(!Applies(key,place.Index)||value==0||value!=Done&&(GateKey(key)||value>64))continue;
                    if(log.Values.TryGetValue(key,out byte old)&&old>=value)continue;
                    if(log.Values.Count>=4096)continue;
                    log.Values[key]=value;
                    if(id!=room.Self.Id||GateKey(key))Apply(key,value);
                }
                r.End();return;
            }
            var a=Action.Read(r);
            if(op==Op.MineGrant){
                Packet.Require(room.Client);
                bool ok=r.ReadBoolean();r.End();
                if(!pendingWork.TryGetValue(a.Key,out var mine)||a.Number!=mine.Number||a.Place!=mine.Place)return;
                pendingWork.Remove(a.Key);
                if(!ok){
                    if(IsHere(mine.Place))room.Note(Loc.T("矿点或门已更新，请靠近后再试。","Ore or gate changed. Move closer and retry."));return;
                }
                byte change=Session.Now<mine.Until?Execute(mine):(byte)0;
                room.Send(Op.MineResult,w=>{mine.Write(w);w.Write(change);});
                return;
            }
            Packet.Require(room.Host);
            if(op==Op.MineUse){
                r.End();
                bool ok=source.Cave==a.Place&&Reserve(source,a,Ledger(a.Place));
                room.SendTo(source,Op.MineGrant,w=>{a.Write(w);w.Write(ok);});
                return;
            }
            Packet.Require(op==Op.MineResult);byte result=r.ReadByte();r.End();
            Submit(source,a,result);
        }
    }
}
