using Loc=TogetherNotice.LocalText;
using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace TaoyuanTogether
{
    internal sealed partial class Panel
    {
        // A grid expressed in UI units. A face is indivisible across pages and lines.
        // Actual glyph widths are checked once per visible run / font size at draw time.
        const string NoStart="，。、；：！？…％‰）】》〉」』〕］｝”’.,;:!?%)]} ";
        const string NoEnd="（【《〈「『〔［｛“‘([{";
        static bool Word(char c)=>c<0x300&&(char.IsLetterOrDigit(c)||c=='_'||c=='\'');
        static float Letter(char c){
            if(c>=256)return 16;
            if("WM@%#&mw".IndexOf(c)>=0)return 16;
            if("ilI., :|!;'".IndexOf(c)>=0)return 6;
            if(char.IsUpper(c))return 13;
            return 10;
        }
        static float Glyph(string s,int i,out int next){
            var mood=ChatMoods.At(s,i);
            next=i+(mood<0?1:ChatMoods.Choices[mood].Token.Length);
            return mood<0?Letter(s[i]):IconAdvance;
        }
        static bool Combining(char c)=>c>=0x300&&char.GetUnicodeCategory(c) is
            UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark or UnicodeCategory.SpacingCombiningMark;
        internal static int LineEnd(string text,int start,float limit,out float width){
            int wordBreak=start,boundary=start;float atBreak=0,atBoundary=0;
            width=0;
            for(int i=start;i<text.Length;){
                float step=Glyph(text,i,out int next);
                bool icon=next>i+1;
                while(next<text.Length&&Combining(text[next]))next++;
                if(i>start&&width+step>limit){
                    if(wordBreak>start&&atBreak>=limit*.47f){width=atBreak;return wordBreak;}
                    if(boundary>start){width=atBoundary;return boundary;}
                    return i;
                }
                width+=step;
                if(next==text.Length)return next;
                char right=text[next];
                if((icon||NoEnd.IndexOf(text[i])<0)&&NoStart.IndexOf(right)<0){
                    boundary=next;atBoundary=width;
                    if(icon||!Word(right)||!Word(text[i])){wordBreak=next;atBreak=width;}
                }
                i=next;
            }
            return text.Length;
        }
        // Cache the token boundaries for the passive feed, speech and scrollback.
        // Never cache drafts, and discard both caches on exit from the room.
        readonly record struct Run(string Text,int Icon,float Width);
        readonly Dictionary<string,Run[]> chatRuns=new();
        readonly Dictionary<(string,int),int> measured=new();
        GUIContent probe;
        bool measureFailed;
        void ResetTypesetting(){chatRuns.Clear();measured.Clear();probe=null;}
        Run[] SplitRuns(string s,bool draft){
            if(!draft&&chatRuns.TryGetValue(s,out var previous))return previous;
            var parts=new List<Run>(4);
            int a=0;float width=0;
            for(int i=0;i<s.Length;){
                int icon=ChatMoods.At(s,i);
                if(icon<0){width+=Letter(s[i++]);continue;}
                if(i>a)parts.Add(new Run(s.Substring(a,i-a),-1,width));
                parts.Add(new Run(null,icon,IconAdvance));
                i+=ChatMoods.Choices[icon].Token.Length;a=i;width=0;
            }
            if(a<s.Length)parts.Add(new Run(s.Substring(a),-1,width));
            var runs=parts.ToArray();
            if(!draft){
                if(chatRuns.Count>=192)chatRuns.Clear();
                chatRuns[s]=runs;
            }
            return runs;
        }
        void ChatRun(float x,float y,float width,float height,string value,int size,Color color,bool draft){
            if(width<=0||string.IsNullOrEmpty(value))return;
            if(draft||measureFailed){Text(x,y,width,height,value,size,color);return;}
            int font=Math.Max(10,Mathf.RoundToInt(size*scale));
            int allowance=Mathf.RoundToInt(width*scale);
            style.fontStyle=FontStyle.Normal;style.alignment=TextAnchor.MiddleLeft;
            try{
                // The native label skin has its own padding. Shrink only when the
                // fallback font would actually clip, even at fractional DPI.
                for(;font>7;font--){
                    if(!measured.TryGetValue((value,font),out int need)){
                        if(measured.Count>=512)measured.Clear();
                        probe??=new GUIContent();probe.text=value;style.fontSize=font;
                        need=(int)Math.Ceiling(style.CalcSize(probe).x);
                        measured[(value,font)]=need;
                    }
                    if(need<=allowance)break;
                }
            }catch(Exception e){
                measureFailed=true;Entry.Warn(Loc.T("聊天改用预设字宽","Using fallback chat spacing"),e);
                Text(x,y,width,height,value,size,color);return;
            }
            style.fontSize=font;GUI.color=color;
            GUI.Label(R(x,y,width,height),value,style);GUI.color=Color.white;
        }
        void MarkedText(float x,float y,float width,float h,string s,int size,Color color,bool draft=false){
            if(Event.current.type!=EventType.Repaint||string.IsNullOrEmpty(s))return;
            if(s.IndexOf('[')<0){ChatRun(x,y,width,h,s,size,color,draft);return;}
            var parts=SplitRuns(s,draft);float offset=0;
            for(int n=0;n<parts.Length;n++){
                var run=parts[n];if(offset>=width)return;
                if(run.Icon<0){
                    float available=n==parts.Length-1?width-offset:Math.Min(run.Width+4,width-offset);
                    ChatRun(x+offset,y,available,h,run.Text,size,color,draft);
                }else{
                    if(offset+IconAdvance>width)return;
                    float cx=x+offset+IconAdvance/2,cy=y+h/2;
                    if(!MoodIcon(run.Icon,cx,cy,Mathf.Min(22,h-2),color.a)){
                        Box(cx-14,cy-9,28,18,Opacity(Mint,color.a));
                        string name=ChatMoods.Choices[run.Icon].Name;
                        Text(cx-14,cy-10,28,20,name.Length>2?name.Substring(0,2):name,11,Opacity(Pine,color.a),true);
                    }
                }
                offset+=run.Width;
            }
        }
    }
}