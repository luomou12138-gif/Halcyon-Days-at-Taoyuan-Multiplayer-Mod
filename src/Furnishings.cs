using Loc=TogetherNotice.LocalText;
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using X.Craft;
using Obj=UnityEngine.Object;

namespace TaoyuanTogether
{
    internal sealed partial class Fields
    {
        // Furniture in the visitor's save remains owned by that visitor. While viewing the
        // host farm only sprites and simple solid footprints are projected. No inventory,
        // container key, animal storage, controller or saveable object is reconstructed.
        sealed class Prop
        {
            internal short X,Y,DX,DY;
            internal ushort Width,Height;
            internal int Id;
            internal Part[] Layers;
            internal GameObject Display;
            internal (short,short,int) Key=>(X,Y,Id);
            internal Vector3 At=>new Vector3(X/32f,Y/32f,0);
            internal bool Same(Prop other){
                if(Width!=other.Width||Height!=other.Height||DX!=other.DX||DY!=other.DY||Layers.Length!=other.Layers.Length)return false;
                for(int i=0;i<Layers.Length;i++)if(!Layers[i].Equals(other.Layers[i]))return false;
                return true;
            }
            internal void Remove(){if(Display){Display.SetActive(false);Obj.Destroy(Display);}Display=null;}
            internal void Write(BinaryWriter w){
                w.Write(X);w.Write(Y);w.Write(Id);w.Write(DX);w.Write(DY);w.Write(Width);w.Write(Height);
                w.Write((byte)Layers.Length);
                foreach(var layer in Layers)layer.Write(w);
            }
            internal static Prop Read(BinaryReader r){
                var p=new Prop{X=r.ReadInt16(),Y=r.ReadInt16(),Id=r.Int(1,300000),DX=r.ReadInt16(),DY=r.ReadInt16(),Width=r.ReadUInt16(),Height=r.ReadUInt16()};
                int n=r.ReadByte();
                Packet.Require(n>0&&n<=MaxLayers&&Math.Abs((int)p.X)<=8192&&Math.Abs((int)p.Y)<=8192&&
                    Math.Abs((int)p.DX)<=512&&Math.Abs((int)p.DY)<=512&&p.Width<=768&&p.Height<=768);
                p.Layers=new Part[n];
                for(int i=0;i<n;i++)p.Layers[i]=Part.Read(r);
                return p;
            }
        }
        const int MaxProps=11000,MaxLayers=24,MaxPieces=16500;
        readonly Dictionary<(short,short,int),Prop> projected=new();
        readonly List<Prop> staging=new();
        readonly Queue<Prop> building=new();
        readonly HashSet<int> knownProps=new();
        readonly List<Renderer> hiddenObjects=new();
        readonly List<Collider2D> hiddenTriggers=new();
        readonly HashSet<byte> wantsProps=new();
        readonly List<Furniture> nativeFurniture=new();
        bool furnitureReady;
        IEnumerator<int> publishing;
        readonly HashSet<Member> propAudience=new();
        double propSendAt;
        void IndexFurniture(GameObject o){
            var f=o.GetComponent<Furniture>();
            if(f&&f.furnitureDetails!=null)nativeFurniture.Add(f);
        }
        internal IReadOnlyList<Furniture> LocalFurniture(){
            if(furnitureReady)return nativeFurniture;
            nativeFurniture.Clear();
            // Farm loads share LiveIndex with crops. Houses usually have few roots.
            // An edit invalidates the snapshot, so a transaction can find new boxes.
            if(room.Scene==Scenes.Farm){
                foreach(var f in Obj.FindObjectsOfType<Furniture>())
                    if(f&&f.furnitureDetails!=null&&f.gameObject.scene.name==Scenes.Keys[room.Scene])nativeFurniture.Add(f);
            }else{
                var scene=UnityEngine.SceneManagement.SceneManager.GetActiveScene();
                if(scene.name!=Scenes.Keys[room.Scene])return nativeFurniture;
                foreach(var go in scene.GetRootGameObjects())if(go&&go.activeInHierarchy)
                    foreach(var f in go.GetComponentsInChildren<Furniture>(false))if(f&&f.furnitureDetails!=null)nativeFurniture.Add(f);
            }
            furnitureReady=true;
            return nativeFurniture;
        }
        internal void ForgetFurniture()=>furnitureReady=false;
        int propSeq,arrival,pieces,lastCount=-1,renderedProps,unresolved;
        bool arranging,dirtyProps,hiding;
        double propsAt,watchProps;
        internal int FurnitureCount=>room.Host?lastCount:renderedProps;
        internal int MissingFurniture=>unresolved;
        static short Pack(float d,float scale=32)=> (short)Math.Clamp((int)Math.Round(d*scale),-32767,32767);
        internal void PropChanged(){
            if(!room.Host||room.Scene!=Scenes.Farm&&!ViewingHome)return;
            ForgetFurniture();dirtyProps=true;propsAt=Session.Now+.45;
        }
        void ClearProps(){
            nativeFurniture.Clear();furnitureReady=false;publishing?.Dispose();publishing=null;propAudience.Clear();propSendAt=0;
            foreach(var p in projected.Values)p.Remove();
            projected.Clear();staging.Clear();building.Clear();wantsProps.Clear();knownProps.Clear();
            foreach(var sr in hiddenObjects)if(sr)sr.enabled=true;
            foreach(var c in hiddenTriggers)if(c)c.enabled=true;
            hiddenObjects.Clear();hiddenTriggers.Clear();hiding=false;
            arranging=dirtyProps=false;propSeq=arrival=pieces=unresolved=renderedProps=0;lastCount=-1;propsAt=watchProps=0;
        }
        IEnumerable<Furniture> Present(){
            foreach(var f in LocalFurniture().ToArray()){
                if(!f||!f.gameObject.activeInHierarchy||f.furnitureDetails==null||f.gameObject.scene.name!=Scenes.Keys[room.Scene])continue;
                // A bound native chest has a separate, private landmark on each client.
                if(f.furnitureDetails.furnitureID==NativeChest.Kind&&NativeChest.Linked(f))continue;
                if(ViewingHome&&f.furnitureDetails.furnitureCategory is FurnitureCategory.Bed or FurnitureCategory.FarmTools or FurnitureCategory.Shed or FurnitureCategory.BuildingUnderConstruction)continue;
                yield return f;
            }
        }
        static int CountProps(CraftingManager c){
            int n=0;
            if(c.itemParent)n+=c.itemParent.childCount;
            if(c.floorTilemap)n+=c.floorTilemap.transform.childCount;
            if(c.railingTilemap)n+=c.railingTilemap.transform.childCount;
            return n;
        }
        void PropTick(){
            if(!ViewingHome&&(!SameFarm||!Synced))return;
            var mgr=CraftingManager.Instance;if(!mgr)return;
            if(room.Host){
                if(!ViewingHome&&watchers.Count==0)return;
                if(Session.Now>watchProps){
                    watchProps=Session.Now+1.4;
                    int count=CountProps(mgr);
                    if(count!=lastCount){if(lastCount>=0)ForgetFurniture();lastCount=count;dirtyProps=true;}
                }
                if(publishing!=null){PublishProps();return;}
                if(Session.Now<propsAt||(!dirtyProps&&wantsProps.Count==0))return;
                propsAt=Session.Now+1.2;
                var group=room.People.Values.Where(p=>p!=room.Self&&p.Ready&&p.Map==room.Scene&&(ViewingHome||watchers.Contains(p.Id))&&(dirtyProps||wantsProps.Contains(p.Id))).ToArray();
                dirtyProps=false;wantsProps.Clear();
                if(group.Length>0){propAudience.UnionWith(group);publishing=SendProps(group).GetEnumerator();PublishProps();}
                return;
            }
            if(ViewingHome&&!hiding&&Session.Now>propsAt){propsAt=Session.Now+4;room.Send(Op.HomeReady);}
            if((!arranging&&building.Count==0)||!room.Looks.Loaded)return;
            if(arranging){arranging=false;Arrange(mgr);}
            if(building.Count==0)return;
            // Keep large farms responsive. Display batches without a second world script.
            long drawStart=Traffic.Start;
            for(int i=0;i<48&&building.Count>0;i++){
                if(i>0&&Traffic.Elapsed(drawStart)>3)break;
                var piece=building.Dequeue();
                if(!piece.Display)try{Construct(piece);}catch(Exception ex){piece.Remove();if(++unresolved<2)Entry.Warn(Loc.T("无法显示部分摆设","Some furniture can't be shown"),ex);}
            }
            if(building.Count==0)Entry.Info(Loc.T("房主农场摆设显示 ","Host furniture visible ")+renderedProps+Loc.T("，缺少本地图像 ",", missing local sprites ")+unresolved+"。");
        }
        static Prop CaptureProp(Furniture f)
        {
            var at=f.transform.position;var desc=f.furnitureDetails;
            if(desc.furnitureID<=0||desc.furnitureID>300000||Math.Abs(at.x)>250||Math.Abs(at.y)>250)return null;
            var p=new Prop{X=Pack(at.x),Y=Pack(at.y),Id=desc.furnitureID};
            var list=new List<Part>();
            foreach(var sr in f.GetComponentsInChildren<SpriteRenderer>(false)){
                if(!sr||!sr.enabled||!sr.sprite||sr.color.a<.01f||sr.GetComponentInParent<ShedAnimal>())continue;
                var part=Part.Take(sr,at,Looks.NameIndex(sr.sprite.name));
                if(sr.sortingLayerName=="Stuff2"||desc.furnitureType is FurnitureType.Floor or FurnitureType.Carpet)part.Flags|=4;
                list.Add(part);if(list.Count>=MaxLayers)break;
            }
            if(list.Count==0)return null;
            p.Layers=list.ToArray();
            // Gates can be crossed freely. Never duplicate an interaction trigger.
            if(desc.furnitureType is not FurnitureType.Floor and not FurnitureType.Carpet&&!f.GetComponent<RailingDoor>()){
                var c=f.GetComponent<BoxCollider2D>();
                if(c&&c.enabled&&!c.isTrigger){
                    var a=c.bounds;var d=a.center-at;
                    if(a.size.x<=12&&a.size.y<=12&&Math.Abs(d.x)<=8&&Math.Abs(d.y)<=8){
                        p.DX=Pack(d.x,64);p.DY=Pack(d.y,64);p.Width=(ushort)Pack(a.size.x,64);p.Height=(ushort)Pack(a.size.y,64);
                    }
                }
            }
            return p;
        }
        void PublishProps(){
            if(Session.Now<propSendAt)return;
            long timer=Traffic.Start;
            try{
                while(publishing.MoveNext()){
                    if(publishing.Current<0){propSendAt=Session.Now+.03;return;}
                    if(Traffic.Elapsed(timer)>3)return;
                }
            }catch(Exception e){Entry.Warn(Loc.T("摆设外观未能发送","Could not send furniture appearance"),e);dirtyProps=true;}
            publishing.Dispose();publishing=null;propAudience.Clear();
        }
        IEnumerable<int> SendProps(Member[] targets)
        {
            var list=new List<Prop>();int count=0;
            foreach(var f in Present()){
                var piece=CaptureProp(f);if(piece==null)continue;
                count+=piece.Layers.Length;if(count>MaxPieces||list.Count>=MaxProps){room.Note(Loc.T("农场摆设过多，只同步部分外观。","Too many decorations. Some may be hidden."));break;}
                list.Add(piece);yield return 1;
            }
            int pos=0,part=0;
            do{
                int first=pos,bytes=0;
                while(pos<list.Count&&bytes<8192&&pos-first<512){
                    bytes+=19+list[pos].Layers.Length*18;pos++;
                }
                var packet=Packet.Make(Op.Arrange,w=>{
                    w.Write(room.Scene);w.Write(generation);w.Write((byte)part);w.Write(pos==list.Count);w.Write((ushort)(pos-first));
                    for(int i=first;i<pos;i++)list[i].Write(w);
                });
                foreach(var target in targets){
                    if(!propAudience.Contains(target)||!target.Ready||target.Map!=room.Scene||!room.People.TryGetValue(target.Id,out var current)||current!=target)continue;
                    if(ViewingHome||watchers.Contains(target.Id))room.SendData(target.Link,packet);
                }
                part++;
                if(pos<list.Count)yield return -1;
            }while(pos<list.Count);
            Entry.Info(Loc.T("已同步 ","Synced ")+list.Count+Loc.T(" 件农场摆设外观。"," farm decorations."));
        }
        void ReadProps(BinaryReader r)
        {
            if(r.ReadByte()!=room.Scene)return;
            int version=r.ReadInt32();
            if(!ViewingHome&&(!SameFarm||(!Synced&&!Finalizing)||version!=expect))return;
            int index=r.ReadByte();bool last=r.ReadBoolean();int n=r.Count(900);
            if(index==0){arrival=pieces=0;staging.Clear();arranging=false;}
            Packet.Require(index==arrival++&&index<96&&n+staging.Count<=MaxProps);
            for(int i=0;i<n;i++){
                var p=Prop.Read(r);pieces+=p.Layers.Length;Packet.Require(pieces<=MaxPieces);staging.Add(p);
            }
            r.End();
            if(last)arranging=true;
        }
        void Arrange(CraftingManager mgr){
            if(knownProps.Count==0){
                var defs=mgr.craftingDataList_SO.craftingDetailsList;
                for(int i=0;i<defs.Count;i++)if(defs[i]!=null)knownProps.Add(defs[i].furnitureID);
            }
            if(!hiding){
                hiding=true;
                foreach(var f in Present()){
                    foreach(var sr in f.GetComponentsInChildren<SpriteRenderer>(false))
                        if(sr&&sr.enabled&&!sr.GetComponentInParent<ShedAnimal>()){hiddenObjects.Add(sr);sr.enabled=false;}
                    foreach(var c in f.GetComponentsInChildren<Collider2D>(false))
                        if(c&&c.enabled&&!c.GetComponentInParent<ShedAnimal>()){hiddenTriggers.Add(c);c.enabled=false;}
                }
            }
            var keep=new HashSet<(short,short,int)>();building.Clear();
            foreach(var p in staging){
                if(!knownProps.Contains(p.Id)||!keep.Add(p.Key))continue;
                if(!ViewingHome&&!cells.ContainsKey(Soil.KeyOf(Mathf.FloorToInt(p.At.x),Mathf.FloorToInt(p.At.y)))){keep.Remove(p.Key);continue;}
                if(projected.TryGetValue(p.Key,out var old)){
                    if(old.Display&&old.Same(p))continue;
                    old.Remove();
                }
                projected[p.Key]=p;building.Enqueue(p);
            }
            foreach(var key in projected.Keys.Where(x=>!keep.Contains(x)).ToArray()){
                projected[key].Remove();projected.Remove(key);
            }
            staging.Clear();renderedProps=projected.Values.Count(p=>p.Display);unresolved=0;
        }
        void Construct(Prop p){
            var go=p.Display=new GameObject(Loc.T("同游摆设 ","Co-op furniture ")+p.Id);
            go.transform.position=p.At;
            int n=0;
            foreach(var layer in p.Layers){
                var image=room.Looks.Resolve(layer.Sprite,Frame.Count);
                if(!image||image.pixelsPerUnit<1||image.bounds.size.x>36||image.bounds.size.y>36)continue;
                var child=new GameObject(Loc.T("图层","Layer"));var t=child.transform;t.SetParent(go.transform,false);
                t.localPosition=new Vector3(layer.X/1024f,layer.Y/1024f,0);
                t.localScale=new Vector3(layer.ScaleX/32f,layer.ScaleY/32f,1);
                t.localRotation=Quaternion.Euler(0,0,layer.Turn/80f);
                var sr=child.AddComponent<SpriteRenderer>();sr.sprite=image;
                var body=room.Looks.Sources[0];if(body)sr.sharedMaterial=body.sharedMaterial;
                sr.flipX=(layer.Flags&1)!=0;sr.flipY=(layer.Flags&2)!=0;sr.sortingOrder=layer.Order;
                sr.sortingLayerName=(layer.Flags&4)!=0?"Stuff2":"Instance";
                sr.color=new Color(layer.R/255f,layer.G/255f,layer.B/255f,layer.A/255f);
                n++;
            }
            if(n==0){p.Remove();unresolved++;return;}
            if(p.Width>0&&p.Height>0){
                var coll=go.AddComponent<BoxCollider2D>();
                coll.size=new Vector2(p.Width/64f,p.Height/64f);coll.offset=new Vector2(p.DX/64f,p.DY/64f);
            }
            renderedProps++;
        }
    }
}
