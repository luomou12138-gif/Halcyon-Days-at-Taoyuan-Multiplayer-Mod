using Loc=TogetherNotice.LocalText;
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

namespace TaoyuanTogether
{
    internal sealed partial class Panel
    {
        // The compact editor reuses the panel input shield, caret, IME and final cursor
        // pass. The passive feed never owns focus or receives a pointer event.
        int VisibleRows=>quickChat?4:7;
        const float FeedWidth=540,LineStep=25;
        readonly record struct ChatRow(Session.ChatMessage Message,string Author,string Text,bool First,bool Last);
        readonly List<ChatRow> chatRows=new(128);
        readonly List<string> sentText=new(20);
        static readonly string[] quickPhrases={Loc.T("来我这里","Come here!"),Loc.T("来农场帮忙","Help on the farm?"),Loc.T("一起采收","Let's harvest!"),Loc.T("准备睡觉吗？","Ready to sleep?")};
        string savedDraft="",issue="";
        double issueEnd;
        int recall=-1,scroll;
        long rendered=-1;
        bool quickChat,emojiPicker,directMood,phraseMenu;
        KeyCode deferredKey;
        int keyFrame;
        double keyTime;
        internal void ResetChat(){
            rendered=-1;chatRows.Clear();ResetTypesetting();sentText.Clear();issueEnd=0;
            chat=issue=savedDraft="";recall=-1;scroll=0;phraseMenu=quickChat=emojiPicker=directMood=false;deferredKey=KeyCode.None;SuspendTyping();
        }
        internal void ChatIssue(string message){issue=message;issueEnd=Session.Now+2.8;}
        internal static bool KeyFree(KeyCode key){
            if(key is not (KeyCode.T or KeyCode.Return or KeyCode.KeypadEnter or KeyCode.F1 or KeyCode.BackQuote))return false;
            return NativeKeyFree(key);
        }
        static bool NativeKeyFree(KeyCode key){
            try{
                var map=GameInputManager.KeyMapping;
                // 25930170 binds G to UI_垃圾桶 in inventory only (index 28).
                // MayAct() excludes native menus. Any gameplay rebind still wins.
                if(map!=null)for(int i=0,n=map.Count;i<n;i++)if(map[i]==key&&(key!=KeyCode.G||i!=28))return false;
                return true;
            }catch{return false;}
        }
        bool MayAct(){
            if(!room.CanSave||room.Clock.Locked||MapShown||Traveler.Pending||Session.Now<releaseAt)return false;
            var ui=MineParty.IsLevel(room.Scene)?room.Mine.Map:null;
            if(ui&&ui.fullMap&&ui.fullMap.activeInHierarchy)return false;
            var events=EventSystem.current;
            var target=events?events.currentSelectedGameObject:null;
            if(target&&(target.GetComponent("TMP_InputField")||target.GetComponent("InputField")))return false;
            return true;
        }
        static bool Modified()=>Input.GetKey(KeyCode.LeftAlt)||Input.GetKey(KeyCode.RightAlt)||
            Input.GetKey(KeyCode.LeftControl)||Input.GetKey(KeyCode.RightControl)||Input.GetKey(KeyCode.LeftWindows)||Input.GetKey(KeyCode.RightWindows);
        // Respect native rebindings, including when the player uses a non-default layout.
        static bool HotKey(KeyCode key,KeyCode compat)=>
            Input.GetKeyDown(key)&&!Modified()&&NativeKeyFree(key)||
            Input.GetKeyDown(compat)&&!Modified()&&NativeKeyFree(compat);
        KeyCode ChatShortcut(){
            KeyCode key=Input.GetKeyDown(KeyCode.T)?KeyCode.T:Input.GetKeyDown(KeyCode.Return)?KeyCode.Return:
                Input.GetKeyDown(KeyCode.KeypadEnter)?KeyCode.KeypadEnter:Input.GetKeyDown(KeyCode.F1)?KeyCode.F1:
                Input.GetKeyDown(KeyCode.BackQuote)?KeyCode.BackQuote:KeyCode.None;
            if(key==KeyCode.None||!Application.isFocused||Modified())return KeyCode.None;
            return KeyFree(key)?key:KeyCode.None;
        }
        void OpenChat(){
            phraseMenu=directMood=emojiPicker=false;quickChat=true;Open=true;scroll=hot=0;recall=-1;issueEnd=0;
            Shield(true);Focus(WriteTo.Chat);
        }
        void OpenMoods(){
            phraseMenu=false;directMood=emojiPicker=quickChat=Open=true;hot=moodPage=0;issueEnd=0;
            Shield(true);Focus(WriteTo.None);
        }
        bool HandleChat(){
            if(quickChat){
                if(!room.Online||!room.Free||room.Clock.Locked||MapShown){Hide();return true;}
                if(!Application.isFocused)return true;
                if(Input.GetKeyDown(KeyCode.Escape)){
                    if(directMood)Hide();else if(phraseMenu)phraseMenu=false;else if(emojiPicker)emojiPicker=false;else if(!ComposingNow())Hide();return true;
                }
                if(HotKey(KeyCode.F2,KeyCode.F8)){Hide();Show();Tab=4;PickFocus();return true;}
                if(directMood){
                    if(Input.GetKeyDown(KeyCode.BackQuote)&&!Modified()&&KeyFree(KeyCode.BackQuote))Hide();
                    return true;
                }
                ReadKeyboard();return true;
            }
            if(Open||!room.Online){deferredKey=KeyCode.None;return false;}
            if(deferredKey!=KeyCode.None){
                var key=deferredKey;
                if(Session.Now-keyTime>2||Modified()||!MayAct()||!KeyFree(key)){deferredKey=KeyCode.None;return false;}
                if(keyFrame==Time.frameCount||Input.GetKey(key))return true;
                deferredKey=KeyCode.None;
                // Wait until key release before changing the IME focus or opening a popup.
                if(key==KeyCode.BackQuote)OpenMoods();
                else OpenChat();
                return true;
            }
            var request=ChatShortcut();
            if(request==KeyCode.None||!MayAct())return false;
            if(request is KeyCode.F1 or KeyCode.BackQuote){deferredKey=request;keyFrame=Time.frameCount;keyTime=Session.Now;}
            else OpenChat();
            return true;
        }
        bool ComposingNow(){
            if(focus!=WriteTo.Chat&&focus!=WriteTo.Visitor)return false;
            if(composing.Length>0||Session.Now-lastComposing<.15)return true;
            try{return compositionSupported&&!string.IsNullOrEmpty(Input.compositionString);}catch{return false;}
        }
        void Recall(int direction){
            if(sentText.Count==0)return;
            if(recall<0)savedDraft=chat;
            recall=Math.Clamp(recall+direction,-1,sentText.Count-1);
            var s=recall<0?savedDraft:sentText[sentText.Count-1-recall];Put(s,s.Length);
        }
        void Post(){
            if(ComposingNow())return;
            if(string.IsNullOrWhiteSpace(chat)){if(quickChat)Hide();return;}
            if(!room.Say(chat))return;
            string text=Session.MessageBody(chat);
            if(sentText.Count==0||sentText[sentText.Count-1]!=text){
                if(sentText.Count>=20)sentText.RemoveAt(0);
                sentText.Add(text);
            }
            issueEnd=0;emojiPicker=false;chat=savedDraft="";recall=-1;scroll=0;
            if(quickChat)Hide();else Focus(WriteTo.Chat);
        }
        // Cache line breaks when a message arrives, not every OnGUI pass. Preserve
        // the anchored bottom row while the player is reading older messages.
        void SyncRows(){
            if(rendered==room.ChatRevision){scroll=Math.Clamp(scroll,0,Math.Max(0,chatRows.Count-VisibleRows));return;}
            long anchored=0;int remaining=0;
            if(scroll>0&&chatRows.Count>scroll){
                int j=chatRows.Count-scroll-1;
                anchored=chatRows[j].Message.Number;
                while(j+1<chatRows.Count&&chatRows[++j].Message.Number==anchored)remaining++;
            }
            // Rows never change after a room has accepted a line. Trim only the
            // messages that left the history and wrap each new line once.
            var log=room.ChatLog;
            if(log.Count==0)chatRows.Clear();
            else if(chatRows.Count>0){
                int stale=0;long first=log[0].Number;
                while(stale<chatRows.Count&&chatRows[stale].Message.Number<first)stale++;
                if(stale>0)chatRows.RemoveRange(0,stale);
            }
            int next=log.Count;
            while(next>0&&log[next-1].Number>rendered)next--;
            for(int l=next;l<log.Count;l++){
                var line=log[l];
                string label=Fit(line.Name??Loc.T("村友","Friend"),113);
                for(int start=0;start<line.Body.Length;){
                    int end=LineEnd(line.Body,start,364,out _);
                    chatRows.Add(new ChatRow(line,label,line.Body.Substring(start,end-start),start==0,end==line.Body.Length));
                    start=end;
                }
            }
            rendered=room.ChatRevision;
            if(anchored>0){
                scroll=chatRows.Count;
                for(int i=chatRows.Count-1;i>=0;i--)if(chatRows[i].Message.Number==anchored){scroll=chatRows.Count-1-i+remaining;break;}
            }
            scroll=Math.Clamp(scroll,0,Math.Max(0,chatRows.Count-VisibleRows));
        }
        void ScrollChat(int rows){
            SyncRows();scroll=Math.Clamp(scroll+rows,0,Math.Max(0,chatRows.Count-VisibleRows));
        }

        static Color Opacity(Color value,float alpha)=>new Color(value.r,value.g,value.b,value.a*alpha);
        bool FeedVisible=>!hideFeed&&room.ChatLog.Count>0&&Session.Now-room.ChatLog[room.ChatLog.Count-1].Added<9;
        void RecentChat(float w,float bottom){
            if(!FeedVisible||MapShown||!room.Free)return;
            SyncRows();
            int start=chatRows.Count,used=0,messages=0;
            for(int i=chatRows.Count-1;i>=0;i--){
                var line=chatRows[i];if(Session.Now-line.Message.Added>=9)break;
                if(!line.First)continue;
                int n=start-i;
                if(messages>0&&(messages>=3||used+n>4))break;
                start=i;used+=n;messages++;
                if(used>=4)break;
            }
            if(start==chatRows.Count)return;
            float x=(w-FeedWidth)*.5f;
            int end=Math.Min(chatRows.Count,start+4);
            float top=bottom-(end-start)*LineStep-6;
            for(int i=start;i<end;i++){
                var row=chatRows[i];var msg=row.Message;
                float a=Mathf.Clamp01((float)(9-(Session.Now-msg.Added))*.62f);
                float y=top+(i-start)*LineStep;
                if(msg.IsTrade&&hideTrades)continue;
                var accent=Opacity(msg.IsTrade?Gold:Accents[msg.Id],a);
                Box(x,y,FeedWidth,LineStep,Opacity(Tag,a*.92f));
                Box(x,y,3,LineStep,accent);
                if(row.First)Text(x+12,y,120,LineStep,row.Author,14,accent,false,true);
                bool cut=i==end-1&&!row.Last;
                MarkedText(x+135,y,FeedWidth-148,LineStep,cut?row.Text+"…":row.Text,15,Opacity(Cream,a));
                if(row.Last)top+=2;
            }
        }
        void ChatRows(float x,float y,float width,bool dark){
            if(emojiPicker){MoodPicker(x,y,width,dark);return;}
            SyncRows();var evt=Event.current;
            float height=VisibleRows*LineStep;
            Box(x,y,width,height,dark?new Color(.055f,.15f,.132f,.93f):Tan);
            if(evt.type==EventType.ScrollWheel&&R(x,y,width,height).Contains(evt.mousePosition)){
                ScrollChat(evt.delta.y>0?-3:3);evt.Use();
            }
            if(evt.type!=EventType.Repaint)return;
            if(chatRows.Count==0){
                Text(x,y+height*.5f-32,width,34,Loc.T("和同伴说句话","Chat with friends"),18,dark?Mint:Jade,true,true);
                Text(x,y+height*.5f+2,width,28,Loc.T("只有当前房间的玩家能看到","Only players in this room can read this chat."),14,dark?Mint:Dim,true);
                return;
            }
            int end=chatRows.Count-scroll,first=Math.Max(0,end-VisibleRows);
            for(int i=first;i<end;i++){
                var row=chatRows[i];var m=row.Message;
                float line=y+(i-first)*LineStep;
                var accent=m.IsTrade?Gold:Accents[m.Id];
                Box(x+5,line+1,3,LineStep-2,accent);
                if(row.First||i==first){
                    Text(x+14,line,dark?92:120,LineStep,dark?Fit(row.Author,87):row.Author,14,dark?accent:Pine,false,true);
                    Text(x+width-62,line,55,LineStep,m.Time,12,dark?Mint:Dim,true);
                }
                MarkedText(x+(dark?110:140),line,width-(dark?174:207),LineStep,row.Text,15,dark?Cream:Ink);
            }
            if(chatRows.Count>VisibleRows){
                float knob=height*VisibleRows/chatRows.Count;
                Box(x+width-4,y,3,height,dark?Pine:Line);
                Box(x+width-4,y+(height-knob)*(1-scroll/(float)(chatRows.Count-VisibleRows)),3,knob,dark?Gold:Jade);
            }
        }
        void ChatNavigation(float x,float y,float width,bool dark){
            string hint=Session.Now<issueEnd?issue:dark?Loc.T("↑ ↓  历史发言    滚轮 / PgUp、PgDn  翻页","↑ ↓ History   Wheel / PgUp / PgDn to scroll"):Loc.T("↑ ↓ 历史发言    滚轮翻页    「·」快捷表情","↑ ↓ History   Wheel to scroll   ` Emotes");
            if(!dark&&Session.Now>=issueEnd)DisplayToggles(x,y);
            else Text(x,y,width-246,28,hint,13,Session.Now<issueEnd?(dark?Gold:Red):(dark?Mint:Dim));
            int left=Session.ChatLimit-chat.Length;
            Text(x+width-243,y,85,28,left<=12?Loc.T("还可输 ","Left ")+left+Loc.T(" 字"," chars"):chat.Length+" / "+Session.ChatLimit,13,left<=12?(dark?Gold:Red):(dark?Cream:Dim),true);
            if(Button(x+width-153,y,71,28,Loc.T("上页","Back"),false,scroll+VisibleRows<chatRows.Count))ScrollChat(VisibleRows-1);
            if(Button(x+width-77,y,77,28,Loc.T("最新","Latest"),false,scroll>0))scroll=0;
        }
        const float ChatWidth=566,ChatHeight=188;
        ToolbarAutoRepositionController toolbar;
        double findToolbar;
        // A hidden toolbar may be relocated by the game. During a move use
        // a stable lower edge; never follow a tween across the centre.
        float ChatBottom(){
            float h=Screen.height,fallback=h*.855f;
            try{
                if(!toolbar&&Session.Now>=findToolbar){
                    findToolbar=Session.Now+2;
                    toolbar=UnityEngine.Object.FindObjectOfType<ToolbarAutoRepositionController>();
                }
                if(!toolbar)return fallback;
                if(toolbar.isOnTop)return h-16;
                var bar=toolbar.hotbarRect;
                if(!bar||!bar.gameObject.activeInHierarchy)return fallback;
                var canvas=bar.GetComponentInParent<Canvas>();
                Camera cam=canvas&&canvas.renderMode!=RenderMode.ScreenSpaceOverlay?canvas.worldCamera:null;
                Vector3 edge=bar.TransformPoint(new Vector3(0,bar.rect.yMax,0));
                float py=h-RectTransformUtility.WorldToScreenPoint(cam,edge).y;
                if(py>h*.62f&&py<h*.98f)return py-Mathf.Max(8,h*.014f);
            }catch(Exception){toolbar=null;findToolbar=Session.Now+5;}
            return fallback;
        }
        static Rect ChatBounds(float sw,float sh,float bottom,float height){
            float s=Mathf.Clamp(sh/850f,.88f,1.42f);
            s=Mathf.Min(s,Mathf.Min((sw-24)/ChatWidth,(bottom-12)/height));
            s=Mathf.Max(.1f,s);
            return new Rect(Mathf.Round((sw-ChatWidth*s)*.5f),Mathf.Round(bottom-height*s),ChatWidth*s,height*s);
        }
        void DockChat(float height){
            var area=ChatBounds(Screen.width,Screen.height,ChatBottom(),height);
            x0=area.x;y0=area.y;scale=area.width/ChatWidth;
            Box(0,0,ChatWidth,height,Tag);
            Box(0,0,ChatWidth,2,Gold);
        }
        void DirectMoods(Event evt){
            const float height=222;
            DockChat(height);
            Text(13,4,106,33,Loc.T("快捷表情","Emotes"),16,Cream,false,true);
            Text(114,5,349,33,Session.Now<issueEnd?issue:Loc.T("点选即发送，按 Esc 收起","Pick one to send. Esc closes."),14,Session.Now<issueEnd?Gold:Mint);
            if(Button(479,7,76,27,Loc.T("收起","Close"))){Hide();return;}
            MoodPicker(10,38,546,true);
            if(Open)DrawPanelPointer(evt,ChatWidth,height);
        }
        void SendPhrase(int index){
            if(ComposingNow()||index<0||index>=quickPhrases.Length)return;
            if(!room.Say(quickPhrases[index]))return;
            scroll=0;issueEnd=0;phraseMenu=false;enterFrame=-1;
            // Preserve both the existing draft and its cursor.
            if(string.IsNullOrEmpty(chat))Hide();
        }
        void FloatingChat(Event evt){
            if(directMood){DirectMoods(evt);return;}
            float height=ChatHeight+(emojiPicker?75:0);
            DockChat(height);
            if(Session.Now<issueEnd){
                Text(12,5,307,30,Fit(issue,301),14,Gold);
            }else{
                Text(13,4,101,31,Loc.T("同游聊天","Room chat"),16,Cream,false,true);
                Text(113,5,105,30,Loc.T("回车发送","Enter to send"),13,Mint);
                Text(222,5,89,30,chat.Length+" / "+Session.ChatLimit,13,Session.ChatLimit-chat.Length<=12?Gold:Mint,true);
            }
            if(Button(317,6,79,28,phraseMenu?Loc.T("返回","Back"):Loc.T("喊话","Quick"),phraseMenu,!ComposingNow())){
                emojiPicker=false;phraseMenu=!phraseMenu;enterFrame=-1;hot=0;return;
            }
            if(Button(402,6,72,28,Loc.T("最新","Latest"),false,scroll>0||phraseMenu||emojiPicker)){
                scroll=0;phraseMenu=emojiPicker=false;return;
            }
            if(Button(480,6,76,28,Loc.T("收起","Close"))){Hide();return;}
            if(phraseMenu){
                Box(10,38,546,100,Pine);
                for(int i=0;i<quickPhrases.Length;i++){
                    if(Button(16+270*(i%2),44+46*(i/2),264,42,quickPhrases[i],false,!ComposingNow())){SendPhrase(i);return;}
                }
            }else ChatRows(10,38,546,true);
            float y=height-44;
            Field(10,y,309,36,WriteTo.Chat,Loc.T("说点什么…","Say something…"));
            if(Button(325,y,69,36,emojiPicker?Loc.T("记录","Back"):Loc.T("表情","Emote"),emojiPicker,!ComposingNow())){
                phraseMenu=false;TogglePicker();
            }
            if(Button(400,y,66,36,Loc.T("粘贴","Paste"),false,!ComposingNow()))Paste(WriteTo.Chat,false);
            if(Button(472,y,84,36,Loc.T("发送","Send"),true,!string.IsNullOrWhiteSpace(chat)&&!ComposingNow()))Post();
            if(Open)DrawPanelPointer(evt,ChatWidth,height);
        }
        void Talk(){
            ChatRows(32,132,683,false);
            ChatNavigation(32,314,683,false);
            Text(32,352,683,36,Loc.T("在游戏里按 F1 聊天或喊话。滚轮翻页，方向键回看发言。","F1 opens chat and quick messages. Scroll to read or use ↑ ↓ to recall."),15,Dim,true);
            Field(32,401,397,44,WriteTo.Chat,Loc.T("按回车发送给房间里的同伴","Enter to send to this room"));
            if(Button(437,401,78,44,emojiPicker?Loc.T("记录","Log"):Loc.T("表情","Emotes"),emojiPicker))TogglePicker();
            if(Button(523,401,85,44,Loc.T("粘贴","Paste")))Paste(WriteTo.Chat,false);
            if(Button(618,401,98,44,Loc.T("发送","Send"),true,!string.IsNullOrWhiteSpace(chat)))Post();
        }
    }
}
