using System;
using System.Collections.Generic;
using UnityEngine;

namespace TaoyuanTogether
{
    // An on-screen view of the ordinary, host-confirmed chat line. There is deliberately
    // no new packet for speaking, for choosing an expression, or for the fade animation.
    internal sealed class Balloon
    {
        internal readonly record struct Row(string Body,float Width);
        internal readonly List<Row> Rows=new(3);
        internal readonly string Original;
        internal readonly int Icon;
        internal readonly double Start,Until,Interval;
        internal readonly byte Scene;
        internal readonly Chamber Cave;
        internal Balloon(string body,double now,byte scene,Chamber cave){
            Original=body;Scene=scene;Cave=cave;Start=now;
            int first=ChatMoods.At(body,0);
            Icon=first>=0&&ChatMoods.Choices[first].Token==body?first:-1;
            if(Icon>=0){Interval=3;Until=now+Interval;return;}
            const float limit=288;
            for(int start=0;start<body.Length;){
                int end=Panel.LineEnd(body,start,limit,out var width);
                Rows.Add(new Row(body.Substring(start,end-start),width));
                start=end;
            }
            Interval=Rows.Count<=1?3.8:Rows.Count==2?5:3.2;
            Until=Start+Math.Max(1,(Rows.Count+1)/2)*Interval;
        }
        internal int RowIndex(double now)=>Math.Max(0,2*(int)((now-Start)/Interval));
        internal float Alpha(double now)=>Math.Clamp((float)Math.Min((now-Start)*14,(Until-now)/.45),0,1);
    }

    internal sealed partial class Panel
    {
        bool muteHeads;
        readonly Rect[] balloons=new Rect[Session.Capacity];
        double lastBalloon;
        internal void Hear(Member actor,string body,double now){
            if(muteHeads||!room.Online||actor==null||body.Length==0||!Scenes.Visible(room.Scene))return;
            if(actor.Map!=room.Scene||actor!=room.Self&&!MineParty.Together(actor,room.Self))return;
            actor.Bubble=new Balloon(body,now,room.Scene,actor.Cave);
            lastBalloon=Math.Max(lastBalloon,actor.Bubble.Until);
        }
        internal void ClearBubbles(){
            lastBalloon=0;
            foreach(var m in room.People.Values)m.Bubble=null;
        }
        // On-screen positions are recomputed from interpolated actor positions, so
        // walking does not send extra traffic. Reserve separate rows for close actors.
        internal static Rect PlaceSpeech(float anchor,float bottom,float width,float height,float wide,
                                         Rect[] used,int n){
            float x=Math.Clamp(anchor-width*.5f,6,Math.Max(6,wide-width-6));
            float y=Math.Max(6,bottom-height);
            for(int pass=0;pass<n;pass++){
                bool moved=false;
                for(int j=0;j<n;j++){
                    var prev=used[j];
                    if(x>=prev.xMax+5||x+width<=prev.xMin-5||y>=prev.yMax+7||y+height<=prev.yMin-7)continue;
                    if(prev.yMin>height+12)y=prev.yMin-height-8;
                    else if(prev.xMax+width+11<wide)x=prev.xMax+6;
                    else if(prev.xMin>width+11)x=prev.xMin-width-6;
                    else continue;
                    moved=true;
                }
                if(!moved)break;
            }
            return new Rect(Mathf.Round(x),Mathf.Round(y),width,height);
        }
        void DrawVoices(Camera camera,float w,float h){
            if(muteHeads||!room.Free||MapShown||Event.current.type!=EventType.Repaint)return;
            double now=Session.Now;if(now>=lastBalloon)return;
            int used=0;
            for(byte seat=0;seat<Session.Capacity;seat++){
                if(!room.People.TryGetValue(seat,out var actor)||actor.Bubble==null)continue;
                var b=actor.Bubble;
                bool own=actor==room.Self;
                if(!actor.Ready||now>=b.Until||b.Scene!=room.Scene||
                   (!own&&!MineParty.Together(actor,room.Self))||MineParty.IsLevel(room.Scene)&&b.Cave!=actor.Cave){
                    actor.Bubble=null;continue;
                }
                if(!own&&actor.Replica?.Visible!=true||own&&!room.Player)continue;
                var pivot=own?room.Player.transform.position:actor.Replica.Position;
                var screen=camera.WorldToScreenPoint(pivot+new Vector3(0,2.42f,0));
                float x=screen.x/scale,bottom=h-screen.y/scale;
                if(screen.z<=0||x<0||x>w||bottom<0||bottom>h)continue;
                float alpha=b.Alpha(now);if(alpha<=0)continue;
                float age=(float)(now-b.Start);
                bottom-=own?8:35;
                bottom+=Math.Max(0,1-age*6)*5f;
                if(b.Icon>=0){
                    var box=PlaceSpeech(x,bottom,72,55,w,balloons,used);
                    balloons[used++]=box;
                    float size=age<.14f?37+age*102:age<.27f?51-(age-.14f)*31:47;
                    if(!MoodIcon(b.Icon,box.x+36,box.y+26,size,alpha)){
                        Box(box.x,box.y+7,72,36,Opacity(Cream,alpha));
                        Text(box.x+1,box.y+7,70,36,ChatMoods.Choices[b.Icon].Name,14,Opacity(Ink,alpha),true);
                    }
                    continue;
                }
                int from=b.RowIndex(now);
                if(from>=b.Rows.Count)continue;
                int rows=Math.Min(2,b.Rows.Count-from);
                float width=b.Rows[from].Width;
                if(rows>1)width=Math.Max(width,b.Rows[from+1].Width);
                var r=PlaceSpeech(x,bottom,Math.Max(58,width+33),14+26*rows,w,balloons,used);
                balloons[used++]=r;
                SpeechBox(r,x,alpha,Accents[seat]);
                for(int line=0;line<rows;line++){
                    var row=b.Rows[from+line];float left=r.x+Math.Max(11,(r.width-row.Width)*.5f);
                    MarkedText(left,r.y+6+line*26,r.xMax-left-5,26,row.Body,16,Opacity(Ink,alpha));
                }
            }
        }
        void SpeechBox(Rect r,float anchor,float alpha,Color accent){
            float x=r.x,y=r.y,w=r.width,h=r.height;
            Color edge=Opacity(Pine,alpha),fill=Opacity(Cream,alpha),shadow=Opacity(Tag,alpha*.44f);
            Box(x+4,y+4,w-3,h,shadow);
            // Pixel-stepped corners, small tail and participant-coloured notch.
            Box(x+5,y,w-10,h,edge);Box(x,y+5,w,h-10,edge);Box(x+2,y+2,w-4,h-4,edge);
            Box(x+6,y+2,w-12,h-4,fill);Box(x+2,y+6,w-4,h-12,fill);Box(x+4,y+4,w-8,h-8,fill);
            Box(x+4,y+9,3,h-18,Opacity(accent,alpha));
            float t=Math.Clamp(anchor,x+13,x+w-13);
            Box(t-8,y+h-2,16,5,edge);Box(t-5,y+h+3,10,3,edge);Box(t-2,y+h+6,4,2,edge);
            Box(t-6,y+h-3,12,4,fill);Box(t-3,y+h+1,6,3,fill);
        }
    }
}
