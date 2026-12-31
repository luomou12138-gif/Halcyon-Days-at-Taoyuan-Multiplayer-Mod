using System;
using System.IO;
using UnityEngine;

namespace TaoyuanTogether
{
    internal sealed partial class MineParty
    {
        // Motion is disposable and local to the current chamber. All damage,
        // participation, HP and death messages use the reliable channel.
        uint motionSerial;
        double nextMotion;
        readonly record struct PoseRow(uint Key,short X,short Y,byte State,byte Left);
        readonly PoseRow[] poses=new PoseRow[FoeLimit];
        static short Pixel(float x)=>(short)Math.Clamp(Mathf.RoundToInt(x*32),-32767,32767);
        void MotionTick(Battle b,double now){
            if(!b.Synced||!Present(b.Mask,room.Self.Id)||(b.Mask&(b.Mask-1))==0)return;
            if(b.Leader!=room.Self.Id){
                float step=Math.Min(1f,Time.unscaledDeltaTime*21f);
                foreach(var f in b.Foes.Values){
                    if(f.Dead||!f.Body||f.Seen<=0||now-f.Seen>.48)continue;
                    var e=f.Body;
                    if(e.isDead||!e.isPlaying||!e.gameObject.activeInHierarchy)continue;
                    var t=e.transform;Vector3 p=t.position;
                    var offset=f.Destination-(Vector2)p;
                    if(offset.sqrMagnitude>.0004f){
                        var v=(Vector2)p+offset*(offset.sqrMagnitude>5?1f:step);
                        if(e.rb)e.rb.position=v;else t.position=new Vector3(v.x,v.y,p.z);
                    }
                    var s=t.localScale;
                    if((s.x<0)!=(f.Facing==1)){s.x=-s.x;t.localScale=s;}
                }
                return;
            }
            if(now<nextMotion)return;
            nextMotion=now+.105;
            int n=0;
            foreach(var f in b.Foes.Values){
                var e=f.Body;
                if(f.Dead||!e||!e.isPlaying||e.isDead||!e.gameObject.activeInHierarchy)continue;
                var t=e.transform;Vector2 p=t.position;
                byte dir=(byte)(t.localScale.x<0?1:0),state=(byte)e.animState;
                if(now-f.Sent<.75&&f.Facing==dir&&f.Anim==state&&(p-f.LastSent).sqrMagnitude<.0009f)continue;
                poses[n++]=new PoseRow(f.Key,Pixel(p.x),Pixel(p.y),state,dir);
                f.Sent=now;f.LastSent=p;f.Facing=dir;f.Anim=state;
            }
            if(n>0)ShareMotion(b,++motionSerial,n);
        }
        void ShareMotion(Battle b,uint frame,int count){
            void Write(BinaryWriter w,uint visit){
                b.C.Write(w);w.Write(visit);w.Write(frame);w.Write(b.Leader);w.Write((byte)count);
                for(int i=0;i<count;i++){
                    var p=poses[i];w.Write(p.Key);w.Write(p.X);w.Write(p.Y);w.Write(p.State);w.Write(p.Left);
                }
            }
            if(room.Client)room.Send(Op.FightMotion,w=>Write(w,b.Visit),false);
            else foreach(var m in room.People.Values)
                if(m!=room.Self&&m.Id!=b.Leader&&IsFighter(m,b.C))room.SendTo(m,Op.FightMotion,w=>Write(w,m.VisitToken),false);
        }
        void ReadMotion(Member from,Chamber c,uint visit,BinaryReader r){
            uint frame=r.ReadUInt32();byte lead=r.ReadByte();int n=r.ReadByte();
            if(n==0||n>poses.Length||!battles.TryGetValue(c,out var b)||lead!=b.Leader||frame<=b.LastFrame)return;
            if(room.Host){
                if(from==null||from.Id!=lead||from.VisitToken!=visit||!IsFighter(from,c)||!from.MotionRate.Allow(Session.Now,20))return;
            }else if(local!=b||visit!=b.Visit||lead==room.Self.Id||!IsHere(c))return;
            for(int i=0;i<n;i++)poses[i]=new PoseRow(r.ReadUInt32(),r.ReadInt16(),r.ReadInt16(),r.ReadByte(),r.ReadByte());
            r.End();b.LastFrame=frame;
            if(room.Host){ShareMotion(b,frame,n);return;}
            for(int i=0;i<n;i++){
                var p=poses[i];
                if(!b.Foes.TryGetValue(p.Key,out var f)||!f.Body||f.Dead)continue;
                Vector2 point=new Vector2(p.X,p.Y)/32f;
                if((point-(Vector2)f.Body.transform.position).sqrMagnitude>128*128)continue;
                f.Destination=point;f.Facing=p.Left;f.Anim=p.State;f.Seen=Session.Now;
            }
        }
    }
}
