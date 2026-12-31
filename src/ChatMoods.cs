using Loc=TogetherNotice.LocalText;
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Sprites;

namespace TaoyuanTogether
{
    // Short, readable tokens in the ordinary chat packet. Only the local game's
    // loaded sprite atlas is used. Numeric sprite names repeat in unrelated sheets.
    internal sealed class ChatMoods
    {
        internal sealed class Face
        {
            internal readonly string Name,Token,Sheet,Timing;
            internal readonly int Width,Height;
            internal Face(string name,string label,string sheet,int width,int height,string timing="0")
            {Name=Loc.T(name,label);Token="["+name+"]";Sheet=sheet;Width=width;Height=height;Timing=timing;}
        }
        internal static readonly Face[] Choices={
            new("抱拳了","Bow","3_0",25,20,"0000101011"),
            new("喜欢","Love","5Like_0",20,20,"0000010000"),
            new("怒","Mad","6Mad__0",20,20,"0000011000"),
            new("乐","Joy","4Happy_0",20,20,"0000101011"),
            new("无语","Really?","9Silence_0",20,20,"0000101011"),
            new("叹气","Sigh","12Sigh_0",20,20,"0000012222"),
            new("拽","Cool","15Swagger_0",20,20,"0000101011"),
            new("丧","Down","16Depressed_0",20,20,"0000101011"),
            new("大哭","Cry","17Cry_0",20,20,"0000101011"),
            new("忍住不哭","Hold it","18_0",25,20,"0000101011"),
            new("可爱","Cute","19_0",25,20,"0000101011"),
            new("懵","Huh?","20Stunned_0",20,20,"0000011111"),
            new("骂骂咧咧","Grumble","22_0",25,20,"0000101011"),
            new("流汗","Sweat","23_0",25,20,"0000101011"),
            new("窃笑","Hehe","24Chuckle_0",20,20,"0000101011"),
            new("唾弃","Ugh","25CastAside_0",20,20,"0000001111"),
            new("微笑","Smile","10Smile_0",20,20,"0000101011"),
            new("害羞","Blush","21Shy_0",20,20,"0000101011"),
            new("眨眼","Wink","26_0",25,20,"0000101011"),
            new("吃惊","Whoa","8_0",25,20,"0000111100"),
            new("疑问","Why?","1Confusion2_0",20,20,"0000101011"),
            new("感叹","Wow!","2ExclamationMark_0",20,20,"0000101011"),
            new("得意","Proud","14Proud_0",20,20,"0000101011"),
            new("泄气","Drained","13Dispirited__0",20,20,"0000011111"),
            new("难过","Sad","7Sad__2_0",20,20,"0000011111"),
            new("头晕","Dizzy","MoodBubble_27Dizziness_1",22,18,"0000123444"),
            new("凌乱","Lost","MoodBubble_0Chaos2_1",24,20,"0001201211"),
            new("困了","Sleepy","MoodBubble_28Sleepy_1",22,18,"0000123455"),
            new("脱钩","Missed","MoodBubble_29FishDecoupling_1",22,18,"0000112344"),
            new("聊天","Chat","11Talk_1",20,20,"0000123455"),
            new("底图","Bubble","MoodBubbleBg3.1",24,20)
        };
        internal static int Count=>Choices.Length-1;
        // Sprite names and 8 Hz timing come from the installed native MoodBubble
        // clips. Index them during the existing one-time avatar pass. A message only
        // carries its short token; no animator, texture copy or per-frame lookup scan.
        const int Stride=6;
        static readonly Dictionary<uint,(int id,int frame,string name)> Sprites=new();
        static readonly Dictionary<char,int> Initials=new();
        static ChatMoods(){
            for(int i=0;i<Choices.Length;i++){
                var face=Choices[i];
                if(i==Count){Sprites[Looks.NameIndex(face.Sheet)]=(i,0,face.Sheet);continue;}
                Initials.Add(face.Token[1],i);
                var prefix=face.Sheet.Substring(0,face.Sheet.LastIndexOf('_')+1);
                foreach(char value in face.Timing){
                    string name=prefix+value;
                    Sprites[Looks.NameIndex(name)]=(i,value-'0',name);
                }
            }
        }
        readonly Sprite[] icons=new Sprite[Choices.Length];
        readonly Sprite[] frames=new Sprite[Choices.Length*Stride];
        internal int Ready{get;private set;}
        internal void Track(uint key,string name,Sprite sprite){
            if(!Sprites.TryGetValue(key,out var part)||part.name!=name||!sprite)return;
            var f=Choices[part.id];int index=part.id*Stride+part.frame;
            if(frames[index])return;
            var r=sprite.rect;
            if(r.width!=f.Width||r.height!=f.Height)return;
            frames[index]=sprite;
            if(f.Sheet==name&&!icons[part.id]){icons[part.id]=sprite;Ready++;}
        }
        internal Sprite Get(int id)=>id>=0&&id<=Count?icons[id]:null;
        internal Sprite Frame(int id,double elapsed){
            if(id<0||id>=Count)return Get(id);
            var seq=Choices[id].Timing;
            int t=(int)(Math.Max(0,elapsed)*8%seq.Length);
            var pic=frames[id*Stride+seq[t]-'0'];
            return pic?pic:icons[id];
        }
        internal void Reset(){Array.Clear(icons,0,icons.Length);Array.Clear(frames,0,frames.Length);Ready=0;}
        internal static int At(string text,int pos){
            if(pos<0||pos+2>=text.Length||text[pos]!='['||!Initials.TryGetValue(text[pos+1],out var i))return -1;
            string key=Choices[i].Token;
            return pos+key.Length<=text.Length&&string.CompareOrdinal(text,pos,key,0,key.Length)==0?i:-1;
        }
        internal static int Next(string text,int pos){
            int i=At(text,pos);
            return Math.Min(text.Length,pos+(i<0?1:Choices[i].Token.Length));
        }
        internal static int Prev(string text,int pos){
            if(pos<=0)return 0;
            if(pos<=text.Length&&text[pos-1]==']')for(int k=pos-3;k>=Math.Max(0,pos-6);k--){
                int i=At(text,k);if(i>=0&&k+Choices[i].Token.Length==pos)return k;
            }
            return pos-1;
        }
    }

    internal sealed partial class Panel
    {
        const int IconsPerPage=16;
        const float IconAdvance=31;
        int moodPage;
        bool iconProblem;
        bool InsertIcon(int id){
            if(id<0||id>=ChatMoods.Count||focus!=WriteTo.Chat||ComposingNow())return false;
            string token=ChatMoods.Choices[id].Token;
            FlushTyping();
            if((selected?0:chat.Length)+token.Length>Session.ChatLimit){
                ChatIssue(Loc.T("剩余字数放不下这个表情。","No room left for this emote."));return false;
            }
            TypeText(token);enterFrame=-1;issueEnd=0;
            return true;
        }
        void DrawMoodLayer(Sprite s,float cx,float cy,float unit,float alpha){
            var uv=DataUtility.GetOuterUV(s);
            if(uv.z<=uv.x||uv.w<=uv.y)return;
            var box=s.rect;var pad=DataUtility.GetPadding(s);
            float w=unit*(box.width-pad.x-pad.z),h=unit*(box.height-pad.y-pad.w);
            var r=R(cx+unit*(pad.x-box.width*.5f),cy+unit*(pad.w-box.height*.5f),w,h);
            if(r.width<=0||r.height<=0)return;
            float tw=r.width/(uv.z-uv.x),th=r.height/(uv.w-uv.y);
            var old=GUI.color;
            GUI.BeginGroup(r);
            try{
                GUI.color=new Color(1,1,1,alpha);
                GUI.DrawTexture(new Rect(-uv.x*tw,-(1-uv.w)*th,tw,th),s.texture);
            }finally{GUI.EndGroup();GUI.color=old;}
        }
        bool MoodIcon(int id,float x,float y,float size,float opacity=1){
            if(Event.current.type!=EventType.Repaint||iconProblem)return false;
            try{
                var bg=room.Looks.Moods.Get(ChatMoods.Count);
                var pic=room.Looks.Moods.Frame(id,Session.Now);
                if(!bg||!pic||!bg.texture||!pic.texture)return false;
                DrawMoodLayer(bg,x,y,size/20,opacity);DrawMoodLayer(pic,x,y,size/20,opacity);
                return true;
            }catch(Exception e){
                iconProblem=true;Entry.Warn(Loc.T("表情显示切换为文字","Using text for emotes"),e);return false;
            }
        }
        void MoodPicker(float x,float y,float width,bool dark){
            float step=(width-12)/8;
            Box(x,y,width,175,dark?Pine:Tan);
            int from=moodPage*IconsPerPage;
            for(int i=0;i<IconsPerPage&&from+i<ChatMoods.Count;i++){
                float a=x+6+i%8*step,b=y+6+i/8*69;
                var m=ChatMoods.Choices[from+i];
                if(Button(a,b,step-4,65,"",dark)){
                    if(directMood){if(room.Say(m.Token)){Hide();return;}}
                    else InsertIcon(from+i);
                }
                MoodIcon(from+i,a+(step-4)/2,b+21,32);
                Text(a+1,b+39,step-6,23,m.Name,14,dark?Cream:Ink,true);
            }
            Text(x+11,y+143,width-220,28,directMood?Loc.T("点一下就发，不会清空聊天草稿。","Click to send. Your draft stays."):Loc.T("点选插入，可连续选。Esc 返回聊天记录。","Click to insert. Esc returns to chat."),14,dark?Mint:Dim);
            if(Button(x+width-210,y+142,97,28,Loc.T("常用表情","Favorites"),moodPage==0))moodPage=0;
            if(Button(x+width-108,y+142,99,28,Loc.T("更多表情","More"),moodPage==1))moodPage=1;
        }
        void TogglePicker(){
            if(ComposingNow())return;
            moodPage=0;emojiPicker=!emojiPicker;enterFrame=-1;
        }
    }
}
