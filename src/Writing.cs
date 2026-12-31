using Loc=TogetherNotice.LocalText;
using System;
using System.Text;
using System.Linq;
using UnityEngine;

namespace TaoyuanTogether
{
    // This player build has the IMGUI text-editor helpers stripped. Only read
    // text while a field of our own is focused, with explicit clipboard actions.
    internal sealed partial class Panel
    {
        enum WriteTo {None,Invite,Port,Ip,External,Chat,Relay,Visitor,TradeAmount}
        WriteTo focus;
        bool showCode,selected,compositionSupported=true;
        IMECompositionMode savedIme;
        string composing="";
        int caret;
        double lastComposing=-20,nextRepeat;
        KeyCode repeated;
        void PickFocus()=>Focus(vault||mirrorList||Traveler.Mirroring?WriteTo.None:room.Active?(room.Online&&Tab==4?WriteTo.Chat:WriteTo.None):
            room.InMenu&&!Profiles.InVisit?WriteTo.Invite:viaRelay?WriteTo.Relay:WriteTo.None);
        string Current(WriteTo id)=>id switch{
            WriteTo.TradeAmount=>marketDigits,WriteTo.Visitor=>visitorName,WriteTo.Invite=>invite,WriteTo.Port=>port,WriteTo.External=>publicPort,WriteTo.Ip=>outside,WriteTo.Chat=>chat,WriteTo.Relay=>gateCode,_=>""
        };
        bool HumanText=>focus is WriteTo.Chat or WriteTo.Visitor;
        int activatedFrame=-1,enterFrame=-1,lastEventFrame=-1,legacyFrame=-1;
        string legacy="";
        // IMGUI KeyDown carries the committed Unicode characters on this player.
        // Keep IME pre-edit separate. Use the legacy buffer only as a same-frame fallback.
        void FlushTyping(){
            if(legacyFrame<0||legacyFrame==Time.frameCount)return;
            string raw=legacy;
            bool apply=legacyFrame!=lastEventFrame&&HumanText&&Open&&Application.isFocused;
            legacy="";legacyFrame=-1;
            if(apply&&raw.Length>0){TypeText(raw);enterFrame=-1;}
        }
        void BeginTyping(){
            enterFrame=legacyFrame=lastEventFrame=-1;activatedFrame=Time.frameCount;
            legacy="";lastComposing=-20;
        }
        void CaptureTyped(Event e){
            if(!Open||!HumanText||!Application.isFocused||e.type!=EventType.KeyDown)return;
            char c=e.character;
            if(c==0||char.IsControl(c)||e.control||e.alt||e.command)return;
            int f=Time.frameCount;
            if(f==activatedFrame&&(c=='t'||c=='T')){e.Use();return;}
            if(!Accept(c)){e.Use();return;}
            // Unity sends key press events with character=0 while composing,
            // then separate key events for each character of the chosen candidate.
            if(composing.Length!=0&&c<128){e.Use();return;}
            TypeText(c.ToString());lastEventFrame=f;enterFrame=-1;
            if(c>127){composing="";lastComposing=Session.Now;}
            e.Use();
        }
        void MaintainIME(){
            if(!HumanText||!Open||!Application.isFocused)return;
            try{
                if(Input.imeCompositionMode!=IMECompositionMode.On)Input.imeCompositionMode=IMECompositionMode.On;
                if(compositionSupported)composing=Input.compositionString??"";
            }catch{compositionSupported=false;composing="";}
            if(composing.Length>0){lastComposing=Session.Now;enterFrame=-1;}
        }
        void SuspendTyping(){
            enterFrame=legacyFrame=-1;legacy=composing="";
        }
        void TextTick(){
            FlushTyping();
            MaintainIME();
            if(enterFrame<0||enterFrame==Time.frameCount)return;
            enterFrame=-1;
            if(!HumanText||!Open||ComposingNow())return;
            if(focus==WriteTo.Chat)Post();
            else Focus(WriteTo.Invite);
        }
        void Focus(WriteTo id)
        {
            BeginTyping();
            focus=id;caret=Current(id).Length;selected=false;composing="";repeated=KeyCode.None;openedAt=Session.Now;
            if(wasIme && id==WriteTo.None){
                try{Input.imeCompositionMode=savedIme;}catch{}
                wasIme=false;
            }else if(id!=WriteTo.None){
                try{
                    if(!wasIme){savedIme=Input.imeCompositionMode;wasIme=true;}
                    Input.imeCompositionMode=id is WriteTo.Chat or WriteTo.Visitor?IMECompositionMode.On:IMECompositionMode.Off;
                }catch{}
            }
        }
        int MaxLen=>focus switch{WriteTo.TradeAmount=>4,WriteTo.Visitor=>8,WriteTo.Chat=>Session.ChatLimit,WriteTo.Invite=>150,WriteTo.Relay=>77,WriteTo.Ip=>15,_=>5};
        void Put(string s,int pos)
        {
            switch(focus){
                case WriteTo.TradeAmount:marketDigits=s;saleArmed=false;break;
                case WriteTo.Visitor:visitorName=s;break;
                case WriteTo.Invite:invite=s;break;
                case WriteTo.Relay:gateCode=s;break;
                case WriteTo.Chat:chat=s;break;
                case WriteTo.Ip:outside=s;break;
                case WriteTo.External:publicPort=s;break;
                case WriteTo.Port:port=s;break;
            }
            selected=false;caret=Math.Clamp(pos,0,s.Length);openedAt=Session.Now;
        }
        bool Accept(char c)
        {
            if(char.IsControl(c)||char.IsSurrogate(c)||char.GetUnicodeCategory(c)==System.Globalization.UnicodeCategory.Format)return false;
            if(focus is WriteTo.Chat or WriteTo.Visitor)return c!='<' && c!='>';
            if(c>='0' && c<='9')return true;
            if(focus is WriteTo.Invite or WriteTo.Relay)return (c>='a'&&c<='z')||(c>='A'&&c<='Z')||c=='-'||c=='_';
            return focus==WriteTo.Ip&&c=='.';
        }
        void TypeText(string raw)
        {
            if(string.IsNullOrEmpty(raw)||focus==WriteTo.None)return;
            if(focus==WriteTo.Chat&&raw.Length>1&&(raw.IndexOf('\r')>=0||raw.IndexOf('\n')>=0||raw.IndexOf('\t')>=0))
                raw=raw.Replace("\r\n"," ").Replace('\r',' ').Replace('\n',' ').Replace('\t',' ');
            string old=selected?"":Current(focus);
            int start=selected?0:Math.Min(old.Length,caret);
            var b=new StringBuilder();
            for(int i=0;i<raw.Length;){
                int next=focus==WriteTo.Chat?ChatMoods.Next(raw,i):i+1;
                if(old.Length+b.Length+(next-i)>MaxLen){
                    if(focus==WriteTo.Chat)ChatIssue(Loc.T("最多 120 字，超出部分没有加入草稿。","120 character limit. Extra text not added."));
                    break;
                }
                if(next>i+1)b.Append(raw,i,next-i);
                else if(Accept(raw[i]))b.Append(raw[i]);
                i=next;
            }
            if(b.Length>0)Put(old.Insert(start,b.ToString()),start+b.Length);
        }
        void Erase(bool back)
        {
            var s=Current(focus);
            if(selected){Put("",0);return;}
            int index=back?(focus==WriteTo.Chat?ChatMoods.Prev(s,caret):caret-1):caret;
            int end=back?caret:focus==WriteTo.Chat?ChatMoods.Next(s,caret):Math.Min(s.Length,caret+1);
            if(index>=0&&index<s.Length&&end>index)Put(s.Remove(index,end-index),index);
        }
        bool Copy(string text,bool code)
        {
            try{
                GUIUtility.systemCopyBuffer=text;
                if(code)room.Note(Loc.T("已复制房间码。朋友在标题按 F2 即可加入。","Code copied. Friends press F2 at the title to join."));
                return true;
            }catch{
                if(code)showCode=true;
                room.Note(code?Loc.T("剪贴板不可用，可以手动复制已显示的房间码。","Clipboard unavailable. Copy the displayed room code manually."):Loc.T("剪贴板不可用。","Clipboard unavailable."));
                return false;
            }
        }
        void Paste(WriteTo id,bool replace=true)
        {
            try{
                string s=GUIUtility.systemCopyBuffer??"";
                if(id==WriteTo.Invite){
                    if(s.Length>200)throw new FormatException();
                    s=Invitation.Parse(s.Trim()).Code;
                }else if(id==WriteTo.Relay)s=RelayAccess.Parse(s).Code;
                else if(s.Length>MaxLen)s=s.Substring(0,MaxLen);
                if(id!=focus)Focus(id);
                if(replace||id==WriteTo.Invite||id==WriteTo.Relay)selected=true;
                TypeText(s);
            }catch(FormatException){room.Note(id==WriteTo.Relay?Loc.T("请先复制完整的 TYG1 中继接入码。","Copy the full TYG1 access code first."):Loc.T("请先复制完整的 TY1 房间码。","Copy the full TY1 room code first."));}
            catch{room.Note(Loc.T("无法粘贴，请点输入框后直接键入。","Can't paste. Click the field and type the code."));}
        }
        bool Key(KeyCode code)
        {
            if(Input.GetKeyDown(code)){nextRepeat=Session.Now+.42;repeated=code;return true;}
            if(repeated==code&&Input.GetKey(code)&&Session.Now>=nextRepeat){nextRepeat=Session.Now+.05;return true;}
            return false;
        }
        void ReadKeyboard()
        {
            if(EditingAmount&&(!room.Online||Tab!=6||vault||marketMode!=2&&marketMode!=3))EndNumber(true);
            if(room.Active && !(room.Online&&(quickChat||Tab==4&&!vault||EditingAmount))){
                if(focus!=WriteTo.None)Focus(WriteTo.None);return;
            }
            if(room.Online && !vault && (quickChat||Tab==4) && focus!=WriteTo.Chat)Focus(WriteTo.Chat);
            if(focus==WriteTo.None)return;
            if(HumanText){
                TextTick();
                if(!Open||!HumanText)return;
            }
            if(Input.GetKey(KeyCode.LeftControl)||Input.GetKey(KeyCode.RightControl)){
                if(Input.GetKeyDown(KeyCode.V))Paste(focus,false);
                if(Input.GetKeyDown(KeyCode.A))selected=true;
                if(Input.GetKeyDown(KeyCode.C)||Input.GetKeyDown(KeyCode.X)){
                    string s=Current(focus);if(s.Length>0&&Copy(s,false)&&Input.GetKeyDown(KeyCode.X))Put("",0);
                }
                return;
            }
            string typed=Input.inputString??"";
            if(HumanText){
                if(composing.Length==0&&lastEventFrame!=Time.frameCount&&typed.Length>0&&Time.frameCount!=activatedFrame){
                    // Preserve the ordinary English/digit path on configurations without character events.
                    string valueOnly=new string(typed.Where(Accept).ToArray());
                    if(valueOnly.Length>0){legacy=valueOnly;legacyFrame=Time.frameCount;}
                }
            }else TypeText(typed);
            if(composing.Length>0 || Session.Now-lastComposing<.1)return;
            var value=Current(focus);
            if(focus==WriteTo.Chat&&Input.GetKeyDown(KeyCode.UpArrow))Recall(1);
            else if(focus==WriteTo.Chat&&Input.GetKeyDown(KeyCode.DownArrow))Recall(-1);
            else if(focus==WriteTo.Chat&&Input.GetKeyDown(KeyCode.PageUp))ScrollChat(VisibleRows-1);
            else if(focus==WriteTo.Chat&&Input.GetKeyDown(KeyCode.PageDown))ScrollChat(1-VisibleRows);
            else if(Key(KeyCode.Backspace))Erase(true);
            else if(Key(KeyCode.Delete))Erase(false);
            else if(Key(KeyCode.LeftArrow))Put(value,selected?0:focus==WriteTo.Chat?ChatMoods.Prev(value,caret):caret-1);
            else if(Key(KeyCode.RightArrow))Put(value,selected?value.Length:focus==WriteTo.Chat?ChatMoods.Next(value,caret):caret+1);
            else if(Input.GetKeyDown(KeyCode.Home))Put(value,0);
            else if(Input.GetKeyDown(KeyCode.End))Put(value,value.Length);
            else if(Input.GetKeyDown(KeyCode.Tab)&&direct&&!room.Active&&!room.InMenu)
                Focus(!advanced?WriteTo.Port:focus==WriteTo.Port?WriteTo.Ip:focus==WriteTo.Ip?WriteTo.External:WriteTo.Port);
            else if(Input.GetKeyDown(KeyCode.Return)||Input.GetKeyDown(KeyCode.KeypadEnter)){
                if(HumanText&&Time.frameCount!=activatedFrame&&typed.All(char.IsControl)&&!ComposingNow())
                    enterFrame=Time.frameCount;
                else if(EditingAmount)EndNumber();
                else if(focus==WriteTo.Invite&&room.InMenu&&!room.Active)JoinVisitor();
            }
        }
        // Approximate advance for the game's system fallback font. Leave space for the caret.
        static float Advance(char ch)=>ch>=256?16f:"iI.ll1, :|!r".Contains(ch)?5.6f:char.IsUpper(ch)?11.8f:9.3f;
        static System.Collections.Generic.IEnumerable<string> Rows(string value,float width)
        {
            int start=0;float x=0;
            for(int i=0;i<value.Length;i++){
                float d=Advance(value[i]);
                if(x+d>width&&i>start){yield return value.Substring(start,i-start);x=0;start=i;}
                x+=d;
            }
            if(start<value.Length)yield return value.Substring(start);
        }
        static string Fit(string value,float width)
        {
            float x=0;
            for(int i=0;i<value.Length;i++){
                x+=Advance(value[i]);
                if(x>width)return value.Substring(0,Math.Max(0,i-1))+"…";
            }
            return value;
        }
        void Field(float x,float y,float w,float h,WriteTo id,string hint="")
        {
            var evt=Event.current;var area=R(x,y,w,h);
            string value=Current(id);
            bool active=focus==id;
            string before=active?value.Substring(0,Math.Min(value.Length,caret)):"";
            string pre=active?composing:"";
            int start=0;
            float offset=0;
            float Step(string str,int p,out int n){
                if(id==WriteTo.Chat)return Glyph(str,p,out n);
                n=p+1;return Advance(str[p]);
            }
            for(int p=0;p<before.Length;)offset+=Step(before,p,out p);
            foreach(char c in pre)offset+=Advance(c);
            while(start<before.Length&&offset>w-35)offset-=Step(before,start,out start);
            if(area.Contains(evt.mousePosition)&&evt.type==EventType.MouseDown&&evt.button==0){
                Focus(id);int i=start;float here=10;
                while(i<value.Length){
                    float d=Step(value,i,out int n);
                    if(here+d/2>=(evt.mousePosition.x-area.x)/scale)break;
                    here+=d;i=n;
                }
                caret=i;selected=evt.clickCount>=2;evt.Use();
            }
            if(evt.type!=EventType.Repaint)return;
            if((id==WriteTo.Chat||id==WriteTo.Visitor)&&active&&Application.isFocused){
                try{Input.compositionCursorPos=new Vector2(area.x+(offset+10)*scale,area.y+area.height);}catch{}
            }
            Box(x,y,w,h,active?Pine:Tan);
            if(active)Box(x,y+h-2,w,2,Gold);
            if(active&&selected)Box(x+5,y+5,w-10,h-10,C(61,118,107));
            bool blink=active&&!selected&&((Session.Now-openedAt)%1.0<.62);
            string display=active?before.Substring(start)+pre+(blink?"|":"")+value.Substring(before.Length):value;
            if(id==WriteTo.Relay&&value.Length>0)display=Loc.T("接入码  ·  ","Access code  ·  ")+value.Length+Loc.T(" / 77  位  "," / 77 chars  ")+(blink?"|":"");
            if(value.Length==0&&pre.Length==0)
                Text(x+9,y,w-17,h,(blink?"| ":"")+hint,15,active?Mint:Dim);
            else if(id==WriteTo.Chat)MarkedText(x+7,y,w-14,h,display,16,active?Cream:Ink,true);
            else Text(x+7,y,w-14,h,display,16,active?Cream:Ink);
        }
    }
}

