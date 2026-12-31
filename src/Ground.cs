using Loc=TogetherNotice.LocalText;
using System;
using System.Linq;
using System.IO;
using System.Collections.Generic;
using UnityEngine;
using X.Inventory;
using Obj=UnityEngine.Object;
using GameItem=X.Inventory.Item;

namespace TaoyuanTogether
{
    internal sealed partial class SharedWorld
    {
        internal sealed class Drop
        {
            internal int Token,Item,Amount;
            internal short X,Y;
            internal bool CanTake;
            internal GameItem Source;
            internal Collider2D Pickup;
            internal GameObject Icon;
            internal Vector2 At=>new Vector2(X/32f,Y/32f);
            internal void Remove(){if(Icon){Icon.SetActive(false);Obj.Destroy(Icon);}Icon=null;}
        }
        sealed class Hidden
        {
            internal SpriteRenderer Sprite;
            internal GameObject Label;
            internal void Restore(){if(Sprite)Sprite.enabled=true;if(Label)Label.SetActive(true);}
        }
        readonly Dictionary<int,Drop> owned=new(),shown=new();
        readonly Dictionary<IntPtr,int> tokens=new();
        readonly Dictionary<IntPtr,Hidden> hidden=new();
        readonly HashSet<IntPtr> personal=new();
        readonly Dictionary<Member,Dictionary<int,Drop>> sent=new();
        // Reuse temporary collections between scans. Published Drop instances
        // remain immutable while a visitor's last sent view references them.
        readonly HashSet<IntPtr> keepDrops=new();
        readonly List<IntPtr> expiredDrops=new();
        readonly List<Member> dropAudience=new(Session.Capacity),goneAudience=new(Session.Capacity);
        readonly List<int> deletedDrops=new();
        readonly List<Drop> revisedDrops=new();
        readonly Dictionary<int,bool> pickupTypes=new();
        readonly List<(float range,int token)> dropOrder=new();
        readonly Dictionary<int,Drop> inRange=new();
        double scanAt,quietUntil,hideAt,lastDrops;
        int serial;
        byte liveMap=255;
        internal int DropCount=>room.Host?owned.Count:shown.Count;
        internal bool Shared=>room.Online&&MineParty.Together(room.Owner,room.Self)&&room.Self?.Map==room.Scene&&Scenes.Visible(room.Scene);
        bool Projecting=>room.Client&&Shared&&liveMap==room.Scene&&lastDrops>0&&Session.Now-lastDrops<5;
        internal void Forget(GameItem x)
        {
            if(!x)return;
            if(tokens.Remove(x.Pointer,out var t))owned.Remove(t);
            if(hidden.Remove(x.Pointer,out var old))old.Restore();
            scanAt=0;
        }
        internal void Initialized(GameItem x){
            if(!x)return;
            personal.Remove(x.Pointer);Forget(x);
            if(room.Mine.PrivateDrop){personal.Add(x.Pointer);return;}
            // Native loot created by this character after the shared scene has loaded
            // remains their own. Do not hide newly dropped tools or personal harvest.
            if(room.Client&&Projecting&&room.Player&&room.Player.currentGameState is not (MainGameState.Transition or MainGameState.Timeline))personal.Add(x.Pointer);
        }
        internal bool AllowNative(GameItem x){
            if(!x||!room.Client||!room.Online||personal.Contains(x.Pointer))return true;
            if(room.Scene==Scenes.Farm)return false;
            return !Projecting||!hidden.ContainsKey(x.Pointer);
        }
        internal bool AllowTrigger(Collider2D hit)=>!room.Client||!room.Online||!hit||AllowNative(hit.GetComponentInParent<GameItem>());
        static bool Collectible(GameItem x)
        {
            if(!x||x.isReleased||!x.gameObject.activeInHierarchy||x.itemAmount<1||x.itemAmount>99||x.otherDataIndex!=0)return false;
            var c=x.GetComponent<Collider2D>();
            return c&&c.enabled&&SafeStack(x.itemID);
        }
        void ResetGround()
        {
            foreach(var d in shown.Values)d.Remove();
            foreach(var h in hidden.Values)h.Restore();
            hidden.Clear();owned.Clear();tokens.Clear();shown.Clear();sent.Clear();
            keepDrops.Clear();expiredDrops.Clear();dropAudience.Clear();goneAudience.Clear();
            deletedDrops.Clear();revisedDrops.Clear();pickupTypes.Clear();dropOrder.Clear();inRange.Clear();
            nextHint=lastDrops=hideAt=scanAt=quietUntil=0;lastHint="";liveMap=255;
        }
        // Pooled instances are given a fresh token in Init. A stale pickup cannot take
        // the next item that happens to occupy the same pool entry.
        void Scan()
        {
            var parent=ItemManager.Instance?.itemParent;if(!parent)return;
            keepDrops.Clear();expiredDrops.Clear();pickupTypes.Clear();
            var bounds=room.Mine.ActiveBounds();
            foreach(var item in parent.GetComponentsInChildren<GameItem>(false)){
                if(!item||item.isReleased||personal.Contains(item.Pointer))continue;
                int amount=item.itemAmount,id=item.itemID;
                var sprite=item.itemSpriteRenderer;
                if(amount<=0||id<=0||id>300000||!sprite||!sprite.enabled)continue;
                var pos=item.transform.position;if(!float.IsFinite(pos.x)||!float.IsFinite(pos.y))continue;
                if(bounds.HasValue&&!bounds.Value.Contains(new Vector3(pos.x,pos.y,bounds.Value.center.z)))continue;
                var ptr=item.Pointer;keepDrops.Add(ptr);
                if(!tokens.TryGetValue(ptr,out var token))tokens[ptr]=token=++serial;
                short x=Village.Q(pos.x),y=Village.Q(pos.y);
                amount=Math.Min(amount,1000000);
                owned.TryGetValue(token,out var old);
                var collider=old?.Pickup;
                if(!collider)collider=item.GetComponent<Collider2D>();
                // This is a display hint only. CheckDrop repeats Collectible
                // against the real object before promising and committing a pickup.
                if(!pickupTypes.TryGetValue(id,out bool allowed))pickupTypes[id]=allowed=SafeStack(id);
                bool canTake=allowed&&amount<=99&&item.otherDataIndex==0&&collider&&collider.enabled;
                if(old!=null&&old.X==x&&old.Y==y&&old.Item==id&&old.Amount==amount&&old.CanTake==canTake&&old.Pickup==collider)continue;
                owned[token]=new Drop{Source=item,Token=token,Pickup=collider,X=x,Y=y,Amount=amount,Item=id,CanTake=canTake};
            }
            foreach(var ptr in tokens.Keys)if(!keepDrops.Contains(ptr))expiredDrops.Add(ptr);
            foreach(var ptr in expiredDrops){owned.Remove(tokens[ptr]);tokens.Remove(ptr);}
        }
        internal void SceneChange(bool local=true)
        {
            ResetGround();CloseContainer();pendingBox=null;if(local)personal.Clear();
        }
        Dictionary<int,Drop> NearDrops(Vector2 pos){
            if(owned.Count<=512)return owned;
            dropOrder.Clear();inRange.Clear();
            foreach(var d in owned.Values)dropOrder.Add(((d.At-pos).sqrMagnitude,d.Token));
            dropOrder.Sort();
            for(int i=0;i<512;i++){
                int token=dropOrder[i].token;
                inRange[token]=owned[token];
            }
            return inRange;
        }
        void GroundTick()
        {
            double now=Session.Now;
            if(liveMap!=255&&(!Shared||room.Scene!=liveMap)){SceneChange(room.Scene!=liveMap);}
            if(!Shared||!room.Player||room.Player.currentGameState is MainGameState.Transition or MainGameState.Timeline)return;
            if(room.Host){
                if(now<scanAt)return;
                scanAt=now+.35;
                dropAudience.Clear();goneAudience.Clear();
                foreach(var p in room.People.Values)
                    if(p!=room.Self&&p.Ready&&MineParty.Together(p,room.Self)&&now-p.LastPose<3.5)dropAudience.Add(p);
                foreach(var old in sent.Keys)if(!dropAudience.Contains(old))goneAudience.Add(old);
                foreach(var old in goneAudience)sent.Remove(old);
                if(dropAudience.Count==0)return;
                liveMap=room.Scene;Scan();
                bool heartbeat=now>=quietUntil;if(heartbeat)quietUntil=now+1.6;
                foreach(var m in dropAudience){
                    bool reset=!sent.TryGetValue(m,out var last);
                    if(reset)sent[m]=last=new Dictionary<int,Drop>();
                    var visible=NearDrops(m.Pos);
                    deletedDrops.Clear();revisedDrops.Clear();
                    foreach(int token in last.Keys)if(!visible.ContainsKey(token))deletedDrops.Add(token);
                    foreach(var d in visible.Values)if(!last.TryGetValue(d.Token,out var old)||old!=d)revisedDrops.Add(d);
                    if(!heartbeat&&!reset&&deletedDrops.Count==0&&revisedDrops.Count==0)continue;
                    var bytes=Packet.Make(Op.WorldDrops,w=>{
                        w.Write(room.Scene);if(MineParty.IsLevel(room.Scene))room.Self.Cave.Write(w);
                        w.Write(reset);w.Write((ushort)deletedDrops.Count);
                        foreach(var id in deletedDrops)w.Write(id);
                        w.Write((ushort)revisedDrops.Count);
                        foreach(var d in revisedDrops){
                            w.Write(d.Token);w.Write(d.X);w.Write(d.Y);w.Write(d.Item);w.Write(d.Amount);w.Write(d.CanTake);
                        }
                    });
                    if(!room.SendData(m.Link,bytes)){sent.Remove(m);continue;}
                    foreach(int key in deletedDrops)last.Remove(key);
                    foreach(var d in revisedDrops)last[d.Token]=d;
                }
            }else{
                if(!Projecting){
                    if(lastDrops>0)ResetGround();
                    if(now>=askDrops){room.Send(Op.DropsAgain);askDrops=now+2;}
                    return;
                }
                if(MineParty.IsLevel(room.Scene)||now<hideAt)return;hideAt=now+.35;
                // The host farm is authoritative. Keep native drops alive for the visitor's
                // local save, but hide duplicates and block the local automatic pickup path.
                var parent=ItemManager.Instance?.itemParent;if(!parent)return;
                foreach(var x in parent.GetComponentsInChildren<GameItem>(false)){
                    if(!x||x.isReleased||personal.Contains(x.Pointer)||hidden.ContainsKey(x.Pointer))continue;
                    if(room.Scene!=Scenes.Farm&&!shown.Values.Any(d=>d.Item==x.itemID&&(d.At-(Vector2)x.transform.position).sqrMagnitude<.02f))continue;
                    var h=new Hidden();
                    var sr=x.itemSpriteRenderer;if(sr&&sr.enabled){h.Sprite=sr;sr.enabled=false;}
                    if(x.amountTextObj&&x.amountTextObj.activeSelf){h.Label=x.amountTextObj;h.Label.SetActive(false);}
                    hidden[x.Pointer]=h;
                }
            }
        }
        void ReadDrops(BinaryReader r)
        {
            byte map=r.ReadByte();
            if(MineParty.IsLevel(map)&&Chamber.Read(r)!=room.Self.Cave)return;
            bool start=r.ReadBoolean();
            if(map!=room.Scene||!Shared)return;
            if(start||liveMap!=map)ResetGround();
            if(!start&&liveMap==255){
                if(Session.Now>=askDrops){room.Send(Op.DropsAgain);askDrops=Session.Now+1;}
                return;
            }
            liveMap=map;lastDrops=Session.Now;
            int n=r.Count(512);
            for(int i=0;i<n;i++)if(shown.Remove(r.Int(1,int.MaxValue),out var old))old.Remove();
            n=r.Count(512);
            for(int i=0;i<n;i++){
                var d=new Drop{Token=r.Int(1,int.MaxValue),X=r.ReadInt16(),Y=r.ReadInt16(),Item=r.Int(1,300000),Amount=r.Int(1,1000000),CanTake=r.ReadBoolean()};
                if(shown.TryGetValue(d.Token,out var prev)){
                    if(prev.Item!=d.Item)prev.Remove();else d.Icon=prev.Icon;
                }else Packet.Require(shown.Count<512);
                shown[d.Token]=d;
                if(!d.Icon){
                    var sprite=InventoryManager.Instance?.GetItemDetails(d.Item)?.itemIcon;
                    if(!sprite)continue;
                    d.Icon=new GameObject(Loc.T("同游地面物品 ","Co-op drop ")+d.Token);
                    var sr=d.Icon.AddComponent<SpriteRenderer>();sr.sprite=sprite;sr.sortingLayerName="Instance";sr.sortingOrder=1;
                    sr.transform.localScale=Vector3.one*(.68f/Mathf.Max(.1f,Mathf.Max(sprite.bounds.size.x,sprite.bounds.size.y)));
                }
                d.Icon.transform.position=d.At;
            }
            r.End();
        }
        double askDrops;
        internal Drop Nearest()
        {
            if(!Projecting||room.Self==null)return null;
            const float radius=2.35f*2.35f;float min=radius;Drop choice=null;bool prefer=room.Self.Can(Rights.Pick);
            foreach(var d in shown.Values){
                float dst=(d.At-room.Self.Pos).sqrMagnitude;
                if(dst>=radius||!d.Icon)continue;
                if(prefer&&choice!=null&&d.CanTake!=choice.CanTake){if(!d.CanTake)continue;}
                else if(dst>=min)continue;
                min=dst;choice=d;
            }
            return choice;
        }
        // Only the passive HUD hint is cached. Actual interactions always repeat
        // their current distance, permissions and item checks on both peers.
        double nextHint;
        string lastHint="";
        Rights lastRights;
        internal string HudHint(){
            if(!Shared||room.Self==null)return "";
            if(Session.Now>=nextHint||lastRights!=room.Self.Rights){
                nextHint=Session.Now+.12;lastRights=room.Self.Rights;
                lastHint=Prompt;
            }
            return lastHint;
        }
        internal string Prompt
        {
            get{
                if(!room.Client||!room.Free||!Shared)return "";
                if(Busy)return Loc.T("正在核对物品…","Checking items…");
                var d=Nearest();
                if(d!=null)return (!room.Self.Can(Rights.Pick)?Loc.T("仅可见  ·  ","View only  ·  "):!d.CanTake?Loc.T("房主专用  ·  ","Host only  ·  "):Loc.T("G  拾取  ","G   Pick up  "))+ItemName(d.Item)+" × "+d.Amount;
                if(NearestBox()!=null)return room.Self.Can(Rights.ViewBox)?Loc.T("G  打开房主的箱子","G   Open host's chest"):Loc.T("箱子  ·  房主尚未开放查看","Chest  ·  View access required");
                return "";
            }
        }
        internal void Interact()
        {
            if(!room.Client||!room.CanSave||!Shared)return;
            if(Nearest()!=null)Pick();else if(NearestBox()!=null)OpenContainer();
        }
        internal void Pick()
        {
            var d=Nearest();if(d==null){room.Note(Loc.T("靠近房主的地面物品再拾取。","Move closer to the host's drops."));return;}
            if(!room.Self.Can(Rights.Pick)){room.Note(Loc.T("地面物品只可见，需房主开放拾取。","Ask the host to enable pickup in Access."));return;}
            if(!d.CanTake){room.Note(Loc.T("特殊物品由房主处理。","The host handles special items."));return;}
            Start(new ActionData{Kind=ActionKind.Pick,Token=d.Token,Item=d.Item,Amount=d.Amount,X=d.X,Y=d.Y});
        }
        string CheckDrop(Member m,ActionData a,bool commit)
        {
            if(!owned.TryGetValue(a.Token,out var d)||d.Item!=a.Item||d.Amount!=a.Amount||d.X!=a.X||d.Y!=a.Y)
                return Loc.T("物品已被拾取或位置发生变化。","Already picked up or moved.");
            var x=d.Source;
            if(!Collectible(x)||x.itemID!=a.Item||x.itemAmount!=a.Amount||!tokens.TryGetValue(x.Pointer,out var now)||now!=d.Token||
               ((Vector2)x.transform.position-d.At).sqrMagnitude>.04f||((Vector2)x.transform.position-m.Pos).sqrMagnitude>2.7f*2.7f)
               return Loc.T("物品已移动，请走近后再试。","Item moved. Step closer and try again.");
            if(!commit)return null;
            var mgr=ItemManager.Instance;
            if(!mgr||mgr.itemPool==null)return Loc.T("暂时无法拾取。","Can't pick this up yet.");
            var obj=x.gameObject;
            x.isReleased=true;
            try{
                if(x.amountTextObj)mgr.DisableAmountUI(x.amountTextObj);
                mgr.itemPool.Release(obj);
            }catch(Exception e){
                if(obj&&obj.activeInHierarchy){x.isReleased=false;throw;}
                Entry.Warn(Loc.T("地面物品已回收","Drop collected"),e);
            }
            if(obj&&obj.activeInHierarchy){x.isReleased=false;return Loc.T("物品尚未回收。","Could not collect item.");}
            Forget(x);return null;
        }
    }
}
