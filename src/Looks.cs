using Loc=TogetherNotice.LocalText;
using System;
using System.IO;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Obj=UnityEngine.Object;
namespace TaoyuanTogether
{
    internal struct Part:IEquatable<Part>
    {
        public uint Sprite;
        public short X,Y,Turn;
        public sbyte ScaleX,ScaleY,Order;
        public byte Flags,R,G,B,A;
        public bool Equals(Part o)=>o.Sprite==Sprite&&o.X==X&&o.Y==Y&&o.Turn==Turn&&o.ScaleX==ScaleX&&o.ScaleY==ScaleY&&o.Order==Order&&o.Flags==Flags&&o.R==R&&o.G==G&&o.B==B&&o.A==A;
        static short Offset(float v)=>(short)Math.Clamp((int)Math.Round(v*1024),-8192,8192);
        static sbyte Scale(float v)=>(sbyte)Math.Clamp((int)Math.Round(v*32),-96,96);
        static byte Channel(float c)=>(byte)Math.Clamp((int)Math.Round(c*255),0,255);
        public static Part Take(SpriteRenderer sr,Vector3 pos,uint key)
        {
            var t=sr.transform;var d=t.position-pos;var c=sr.color;
            // A mirrored parent (including a 180° Y rotation) is lost if only Euler Z is read.
            var u=t.TransformVector(Vector3.right);var v=t.TransformVector(Vector3.up);
            float sx=Mathf.Sqrt(u.x*u.x+u.y*u.y),sy=Mathf.Sqrt(v.x*v.x+v.y*v.y);
            if(u.x*v.y-u.y*v.x<0)sy=-sy;
            float turn=Mathf.Atan2(u.y,u.x)*Mathf.Rad2Deg;
            return new Part{Sprite=key,X=Offset(d.x),Y=Offset(d.y),ScaleX=Scale(sx),ScaleY=Scale(sy),
                Turn=(short)Math.Round(turn*80),Order=(sbyte)Math.Clamp(sr.sortingOrder,-120,120),
                Flags=(byte)((sr.flipX?1:0)|(sr.flipY?2:0)),R=Channel(c.r),G=Channel(c.g),B=Channel(c.b),A=Channel(c.a)};
        }
        // Each layer stands alone. Omit its default transform and tint without any
        // dependence on the previous packet. A dropped pose cannot corrupt the next one.
        internal void WriteLayer(BinaryWriter w){
            byte mode=(byte)(Flags&3);
            if(X!=0||Y!=0)mode|=4;
            if(ScaleX!=32||ScaleY!=32)mode|=8;
            if(Turn!=0)mode|=16;
            if(Order!=0)mode|=32;
            if(R!=255||G!=255||B!=255)mode|=64;
            if(A!=255)mode|=128;
            w.Write(Sprite);w.Write(mode);
            if((mode&4)!=0){w.Write(X);w.Write(Y);}
            if((mode&8)!=0){w.Write(ScaleX);w.Write(ScaleY);}
            if((mode&16)!=0)w.Write(Turn);
            if((mode&32)!=0)w.Write(Order);
            if((mode&64)!=0){w.Write(R);w.Write(G);w.Write(B);}
            if((mode&128)!=0)w.Write(A);
        }
        internal static Part ReadLayer(BinaryReader r){
            var p=new Part{Sprite=r.ReadUInt32(),ScaleX=32,ScaleY=32,R=255,G=255,B=255,A=255};
            byte mode=r.ReadByte();p.Flags=(byte)(mode&3);
            if((mode&4)!=0){p.X=r.ReadInt16();p.Y=r.ReadInt16();}
            if((mode&8)!=0){p.ScaleX=r.ReadSByte();p.ScaleY=r.ReadSByte();}
            if((mode&16)!=0)p.Turn=r.ReadInt16();
            if((mode&32)!=0)p.Order=r.ReadSByte();
            if((mode&64)!=0){p.R=r.ReadByte();p.G=r.ReadByte();p.B=r.ReadByte();}
            if((mode&128)!=0)p.A=r.ReadByte();
            Packet.Require(p.Sprite!=0 && p.X>=-8192&&p.X<=8192&&p.Y>=-8192&&p.Y<=8192&&p.ScaleX>=-96&&p.ScaleX<=96&&p.ScaleY>=-96&&p.ScaleY<=96);
            return p;
        }
        public void Write(BinaryWriter w){
            w.Write(Sprite);w.Write(X);w.Write(Y);w.Write(ScaleX);w.Write(ScaleY);w.Write(Turn);w.Write(Order);w.Write(Flags);
            w.Write(R);w.Write(G);w.Write(B);w.Write(A);
        }
        public static Part Read(BinaryReader r){
            var p=new Part{Sprite=r.ReadUInt32(),X=r.ReadInt16(),Y=r.ReadInt16(),ScaleX=r.ReadSByte(),ScaleY=r.ReadSByte(),
                Turn=r.ReadInt16(),Order=r.ReadSByte(),Flags=r.ReadByte(),R=r.ReadByte(),G=r.ReadByte(),B=r.ReadByte(),A=r.ReadByte()};
            Packet.Require(p.X>=-8192&&p.X<=8192&&p.Y>=-8192&&p.Y<=8192&&p.ScaleX>=-96&&p.ScaleX<=96&&p.ScaleY>=-96&&p.ScaleY<=96);
            return p;
        }
    }
    internal sealed class Frame
    {
        public const int Count=16;
        internal byte Facing=255,Stroke=255;
        internal bool Same(Frame other){
            if(other==null||Facing!=other.Facing||Stroke!=other.Stroke)return false;
            for(int i=0;i<Count;i++)if(!Items[i].Equals(other.Items[i]))return false;
            return true;
        }
        public readonly Part[] Items=new Part[Count];
        public void Write(BinaryWriter w){
            ushort mask=0;
            for(int i=0;i<Count;i++)if(Items[i].Sprite!=0)mask|=(ushort)(1<<i);
            w.Write(Facing);w.Write(Stroke);w.Write(mask);
            for(int i=0;i<Count;i++)if(Items[i].Sprite!=0)Items[i].WriteLayer(w);
        }
        public static Frame Read(BinaryReader r){
            var f=new Frame{Facing=r.ReadByte(),Stroke=r.ReadByte()};
            Packet.Require((f.Facing<4||f.Facing==255)&&(f.Stroke<=63||f.Stroke==255));
            int mask=r.ReadUInt16();
            for(int i=0;i<Count;i++)if((mask & (1<<i))!=0)f.Items[i]=Part.ReadLayer(r);
            return f;
        }
    }
    internal sealed class Looks
    {
        readonly Session room;
        internal Looks(Session s){room=s;}
        internal static readonly string[] Names={"Body","Clothes2","Arm","Sleeves","Eyebrow","Eye","Pupil","Hair","HairAccessories","Headwear","RideAnimal","RideAnimalHead","Tool","HarvestFishItem","HoldItem","Shadow"};
        internal readonly SpriteRenderer[] Sources=new SpriteRenderer[Frame.Count];
        readonly Dictionary<uint,Sprite> byName=new(48000);
        readonly Dictionary<int,uint> captured=new();
        Il2CppArrayBase<Sprite> loading;
        int index;
        Player sourcePlayer;
        Frame previous,sample=new();
        Vector3 lastPos;
        byte lastScene,aim=255;
        internal Direction CurrentAim=>aim<4?(Direction)aim:Direction.Down;
        double repeatAt,aimUntil;
        static readonly string[] Directions={"Up","Down","Left","Right"};
        internal void Aim(ValidationResults input){
            if(!room.Online||input?.itemDetails==null||input.mouseDir<0||(int)input.mouseDir>3)return;
            if(input.itemDetails.itemType is ItemType.ToolHoe or ItemType.ToolShovel or ItemType.ToolBucket or ItemType.ToolAxe or ItemType.ToolSickle or ItemType.ToolPickaxe or ItemType.ToolBasket){
                aim=(byte)input.mouseDir;aimUntil=Session.Now+1.3;
            }
        }
        static byte DirectionOf(string name){
            for(byte d=0;d<4;d++)if(name.Contains("_"+Directions[d]+"_")||name.Contains("-"+Directions[d]+"_"))return d;
            return 255;
        }
        static uint Directed(string name,byte dir){
            if(dir>=4)return NameIndex(name);
            foreach(var s in Directions){
                if(name.Contains("_"+s+"_"))return NameIndex(name.Replace("_"+s+"_","_"+Directions[dir]+"_"));
                if(name.Contains("-"+s+"_"))return NameIndex(name.Replace("-"+s+"_","-"+Directions[dir]+"_"));
                if(name.EndsWith("_"+s,StringComparison.Ordinal))return NameIndex(name.Substring(0,name.Length-s.Length)+Directions[dir]);
            }
            return NameIndex(name);
        }
        
        internal readonly ChatMoods Moods=new();
        public int Known=>byName.Count;
        public bool Loaded=>loading==null && byName.Count>0;
        internal static uint NameIndex(string name)
        {
            // Stable, compact lookup key. No game sprites are sent.
            uint k=2166136261;foreach(char c in name)k=unchecked((k^c)*16777619);return k==0?1:k;
        }
        public void Tick()
        {
            if(!room.Player)return;
            if(!sourcePlayer || room.Player!=sourcePlayer || !Sources[0]){
                Array.Clear(Sources,0,Sources.Length);sourcePlayer=room.Player;
                foreach(var sr in sourcePlayer.GetComponentsInChildren<SpriteRenderer>(true)){
                    var i=Array.IndexOf(Names,sr.name);
                    if(i>=0)Sources[i]=sr;
                }
            }
            if(byName.Count==0&&loading==null){
                loading=Resources.FindObjectsOfTypeAll<Sprite>();index=0;
            }
            if(loading!=null){
                int end=Math.Min(loading.Length,index+1200);
                for(;index<end;index++){
                    var sprite=loading[index];if(!sprite)continue;
                    var name=sprite.name;var key=NameIndex(name);
                    Moods.Track(key,name,sprite);
                    if(!byName.TryGetValue(key,out var old)||!old)byName[key]=sprite;
                }
                if(index==loading.Length){loading=null;Entry.Info(Loc.T("角色图层索引已建立，共 ","Character layers indexed. Found ")+byName.Count+Loc.T(" 个本地精灵名。"," local sprites."));}
            }
        }
        public Sprite Resolve(uint key,int part)
        {
            if(byName.TryGetValue(key,out var sr)&&sr && sr.rect.width<=512 && sr.rect.height<=512)return sr;
            // Never replace an unresolved remote sprite with the local player's facing.
            if(part<Frame.Count && Sources[part] && Sources[part].sprite && NameIndex(Sources[part].sprite.name)==key)return Sources[part].sprite;
            return null;
        }
        internal void Invalidate()=>repeatAt=0;
        public byte[] Record(Player player,byte id,byte scene,uint number)
        {
            var pos=player.transform.position;
            var frame=sample;
            Array.Clear(frame.Items);frame.Facing=frame.Stroke=255;
            var body=Sources[0]?Sources[0].sprite:null;
            string name=body?body.name:"";
            bool correct=false;
            if(name.Contains("_Tool_")||name.Contains("_Reap_")||name.Contains("_Water_")||name.Contains("_Pull_")){
                var facing=DirectionOf(name);
                // The fallback below can only reconstruct Tool_ clips. Other work actions use
                // their own names and still carry the complete set of direction-specific layers.
                if(name.Contains("_Tool_")&&byte.TryParse(name.Substring(name.LastIndexOf('_')+1),out byte phase)&&phase<=63)frame.Stroke=phase;
                // Some clips use the right frame mirrored for left. Keep their actual transform.
                if(aim<4&&Session.Now<aimUntil&&facing<4&&facing!=aim && !(aim>=2&&facing>=2)
                    && byName.ContainsKey(Directed(name,aim))){correct=true;facing=aim;}
                frame.Facing=facing;
            }
            for(int i=0;i<Frame.Count;i++){
                var sr=Sources[i];if(!sr || !sr.enabled || !sr.gameObject.activeInHierarchy)continue;
                var sprite=sr.sprite;if(!sprite)continue;
                var sid=sprite.GetInstanceID();
                if(!captured.TryGetValue(sid,out var key)){key=NameIndex(sprite.name);captured[sid]=key;byName[key]=sprite;}
                if(correct && (i<10||i==12)){
                    uint adjusted=Directed(sprite.name,frame.Facing);
                    if(byName.ContainsKey(adjusted))key=adjusted;
                }
                frame.Items[i]=Part.Take(sr,pos,key);
            }
            if(scene==lastScene && (lastPos-pos).sqrMagnitude<.000001f && Session.Now<repeatAt && frame.Same(previous))return null;
            sample=previous??new Frame();
            previous=frame;lastPos=pos;lastScene=scene;repeatAt=Session.Now+.8;
            return Packet.Make(Op.Pose,w=>{w.Write(id);w.Write(number);w.Write(scene);w.Write(pos.x);w.Write(pos.y);frame.Write(w);});
        }
        public void Clear()
        {
            previous=null;aim=255;aimUntil=repeatAt=0;sourcePlayer=null;byName.Clear();Moods.Reset();captured.Clear();loading=null;Array.Clear(Sources,0,Sources.Length);
        }
    }
    // Visual replica only. No Player, scripts, colliders, input, pickups or saveable components are cloned.
    internal sealed class Avatar
    {
        readonly Looks looks;
        readonly Member owner;
        readonly SpriteRenderer[] parts=new SpriteRenderer[Frame.Count];
        GameObject root;
        Frame pending,applied;
        Vector2 dest;
        bool shown;
        public int VisibleCount{get;private set;}
        public bool Visible=>shown&&root&&VisibleCount>0;
        public Vector3 Position=>root?root.transform.position:(Vector3)dest;
        public Avatar(Looks looks,Member owner){this.looks=looks;this.owner=owner;}
        void Init()
        {
            applied=null;root=new GameObject(Loc.T("桃源同游 · ","Taoyuan Together · ")+owner.Id);Obj.DontDestroyOnLoad(root);
            root.SetActive(false);
            var outer=root.AddComponent<SortingGroup>();
            outer.sortingLayerName="Instance";outer.sortingOrder=0;
            var inner=new GameObject("Player layers");
            inner.transform.SetParent(root.transform,false);
            var group=inner.AddComponent<SortingGroup>();group.sortingLayerName="Instance";group.sortingOrder=0;
            for(int i=0;i<Frame.Count;i++){
                var go=new GameObject("Peer "+Looks.Names[i]);
                go.transform.SetParent(i<12?inner.transform:root.transform,false);
                var sr=parts[i]=go.AddComponent<SpriteRenderer>();sr.enabled=false;
                var origin=looks.Sources[i];
                if(origin){go.layer=origin.gameObject.layer;sr.sharedMaterial=origin.sharedMaterial;sr.sortingLayerID=origin.sortingLayerID;}
                else sr.sortingLayerName="Instance";
            }
        }
        public void Set(Frame f,Vector2 pos){pending=f;dest=pos;}
        internal void Update(bool visible)
        {
            if(!visible){if(root&&shown)root.SetActive(false);shown=false;return;}
            if(!root){if(!looks.Loaded)return;Init();}
            var t=root.transform;
            Vector3 target=new Vector3(dest.x,dest.y,0);
            if(!shown || (target-t.position).sqrMagnitude>6.25f)t.position=target;
            else t.position=Vector3.Lerp(t.position,target,1f-Mathf.Exp(-Time.unscaledDeltaTime*17f));
            if(!shown){root.SetActive(true);shown=true;}
            if(pending==null)return;
            int seen=0;
            for(int i=0;i<Frame.Count;i++){
                var p=pending.Items[i];var sr=parts[i];
                if(applied!=null&&p.Equals(applied.Items[i])){
                    if(p.Sprite==0||p.A==0)continue;
                    if(sr.enabled&&sr.sprite){seen++;continue;}
                }
                if(p.Sprite==0 || p.A==0){sr.enabled=false;continue;}
                var sprite=looks.Resolve(p.Sprite,i);
                if(!sprite && pending.Facing<4 && pending.Stroke<=63 && (i==0||i==2||i==1||i==3)){
                    var old=sr.sprite;
                    if(old){
                        int split=old.name.IndexOf('_');
                        if(split>0)sprite=looks.Resolve(Looks.NameIndex(old.name.Substring(0,split)+"_"+Looks.Names[i]+"_Tool_"+((Direction)pending.Facing)+"_"+pending.Stroke),i);
                    }
                }
                if(!sprite){sr.enabled=false;continue;}
                sr.sprite=sprite;sr.flipX=(p.Flags&1)!=0;sr.flipY=(p.Flags&2)!=0;
                sr.sortingOrder=p.Order;sr.color=new Color(p.R/255f,p.G/255f,p.B/255f,p.A/255f);
                var tr=sr.transform;tr.localPosition=new Vector3(p.X/1024f,p.Y/1024f,0);
                tr.localScale=new Vector3(p.ScaleX/32f,p.ScaleY/32f,1);
                tr.localRotation=Quaternion.Euler(0,0,p.Turn/80f);
                sr.enabled=true;seen++;
            }
            VisibleCount=seen;applied=pending;pending=null;
        }
        public void Remove(){if(root)Obj.Destroy(root);root=null;shown=false;}
    }
}
