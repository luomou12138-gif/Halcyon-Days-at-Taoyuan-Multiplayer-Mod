using Loc=TogetherNotice.LocalText;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Obj=UnityEngine.Object;

namespace TaoyuanTogether
{
    internal sealed partial class Panel
    {
        readonly Session room;
        internal bool Open;
        internal bool BlockInput=>Open || room.Finishing || room.MirrorBlocked || Traveler.Pending || room.Clock?.Locked==true || Session.Now<releaseAt;
        bool direct,advanced,confirmLeave,wasIme,viaRelay;
        string gateCode="";
        double releaseAt,openedAt;
        internal int Tab;
        string invite="",outside="",publicPort=Invitation.Port.ToString(),chat="",port=Invitation.Port.ToString();
        string visitorName="";
        int visitorStyle;
        Gender visitorGender;
        string[] addresses;
        int address;
        Member kick;
        double kickUntil;
        bool netDetail;
        bool uiReady;
        GameObject shield;
        GUIStyle style;
        float scale,x0,y0;
        int hot,control;
        const float Width=748,Height=516;
        static readonly Color Jade=C(27,78,69), Pine=C(19,60,54), Mint=C(218,235,220),Ink=C(38,61,52),Paper=C(251,246,229),
            Tan=C(238,229,205),Dim=C(97,113,98),Gold=C(238,193,112),Cream=C(255,252,239),Red=C(159,66,47),Line=C(211,205,181),
            Veil=new Color(.03f,.09f,.08f,.52f),Tag=new Color(.07f,.19f,.16f,.88f);
        static Color C(int r,int g,int b)=>new Color(r/255f,g/255f,b/255f,1);
        static readonly Color[] Accents={C(230,178,82),C(95,192,151),C(119,171,224),C(235,144,126)};
        static readonly int[] RoomTabs={0,1,2,4,5,6};
        static readonly string[] Titles={Loc.T("同行","Party"),Loc.T("农事与权限","Farm access"),Loc.T("任务","Quests"),"",Loc.T("聊天","Chat"),Loc.T("传物","Give"),Loc.T("市场","Market")};
        public Panel(Session s){room=s;ReadChatOptions();}
        public void Lobby(){Tab=0;confirmLeave=false;ResetMarket();kick=null;selectedGuest=null;accessPicker=false;caveHelp=false;Focus(WriteTo.None);showCode=false;gateCode="";}
        public void Offline(){Hide();ClearMap();Lobby();netDetail=false;chat="";}
        void Shield(bool on)
        {
            try{
                if(on&&!shield){
                    shield=new GameObject(Loc.T("同游 · 交互遮罩","Together · Input shield"));
                    Obj.DontDestroyOnLoad(shield);
                    var canvas=shield.AddComponent<Canvas>();canvas.renderMode=RenderMode.ScreenSpaceOverlay;canvas.sortingOrder=32620;
                    shield.AddComponent<GraphicRaycaster>();
                    var layer=new GameObject(Loc.T("防止点击穿透","Block clicks behind panel"));
                    layer.transform.SetParent(shield.transform,false);
                    var image=layer.AddComponent<UnityEngine.UI.Image>();image.color=new Color(0,0,0,0);image.raycastTarget=true;
                    var rect=image.rectTransform;rect.anchorMin=Vector2.zero;rect.anchorMax=Vector2.one;
                    rect.offsetMin=rect.offsetMax=Vector2.zero;
                }
                if(shield)shield.SetActive(on);
            }catch(Exception e){Entry.Warn(Loc.T("面板遮罩","Panel shield"),e);}
        }
        public void Show()
        {
            directMood=emojiPicker=false;deferredKey=KeyCode.None;quickChat=false;Open=true;hot=0;taskOwner=null;forceUntil=0;mirrorList=vault=false;confirmLeave=false;showCode=false;
            netDetail=false;kick=viewing=null;
            if(!room.Active&&!room.InMenu&&addresses==null)addresses=Invitation.Addresses().ToArray();
            Shield(true);
            if(room.Gifts.Incoming)Tab=5;
            tripPage=room.Online&&room.Mine.HasInvite;if(tripPage)Tab=0;
            giftConfirm=false;itemRefresh=0;prizeConfirm=saleArmed=false;confirmingOrder=Guid.Empty;removing=null;
            PickFocus();
        }
        internal void ShowContainer(){Show();Tab=1;deposit=false;ResetStorage();PickFocus();}
        public void Hide()
        {
            if(EditingAmount)EndNumber(true);
            room.World.CloseContainer();
            if(Open)releaseAt=Session.Now+.2;
            failedCheck=TogetherNotice.Cause.None;pressed=TogetherNotice.SupportPage.Choice.None;
            accessPicker=phraseMenu=false;roleConfirmed=0;directMood=emojiPicker=false;deferredKey=KeyCode.None;quickChat=false;Open=false;hot=0;showCode=mirrorList=vault=false;Shield(false);Focus(WriteTo.None);
        }
        public void InputTick()
        {
            if(vault&&!Traveler.CanReachChest){Hide();return;}
            if(!Application.isFocused){SuspendTyping();deferredKey=KeyCode.None;return;}
            if(LicenseInput()||HandleChat())return;
            if(Traveler.AtHome&&Input.GetKeyDown(KeyCode.F5)&&!Modified()&&NativeKeyFree(KeyCode.F5)){
                if(vault)Hide();
                else if(!Open&&MayAct())ShowVault();
                return;
            }
            if(!Open&&Traveler.NearChest&&Input.GetKeyDown(KeyCode.G)&&MayAct()&&NativeKeyFree(KeyCode.G)){ShowVault();return;}
            if(HotKey(KeyCode.F2,KeyCode.F8)){
                if(Open)Hide();else Show();return;
            }
            if(Open){
                if(Input.GetKeyDown(KeyCode.Escape)){if(accessPicker){accessPicker=false;hot=0;}else if(EditingAmount)EndNumber(true);else if(emojiPicker)emojiPicker=false;else if(!ComposingNow())Hide();return;}
                ReadKeyboard();
            }else if(room.Online){
                if(Input.GetKeyDown(KeyCode.G)&&MayAct()&&NativeKeyFree(KeyCode.G))room.World.Interact();
                if(HotKey(KeyCode.F3,KeyCode.F6)&&MayAct())room.PlacePoint();
            }
        }
        void Init()
        {
            style=new GUIStyle(GUI.skin.label);
            style.richText=false;style.wordWrap=false;style.clipping=TextClipping.Clip;
            style.normal.textColor=Color.white;
            uiReady=true;
        }
        Rect R(float x,float y,float w,float h)=>new Rect(Mathf.Round(x0+x*scale),Mathf.Round(y0+y*scale),Mathf.Round(w*scale),Mathf.Round(h*scale));
        static void Fill(Rect rect,Color c)
        {
            if(Event.current.type!=EventType.Repaint)return;
            GUI.color=c;GUI.DrawTexture(rect,Texture2D.whiteTexture);GUI.color=Color.white;
        }
        void Box(float x,float y,float w,float h,Color c)=>Fill(R(x,y,w,h),c);
        void Text(float x,float y,float w,float h,string s,int size,Color c,bool center=false,bool bold=false)
        {
            if(Event.current.type!=EventType.Repaint || string.IsNullOrEmpty(s))return;
            int font=Math.Max(10,Mathf.RoundToInt(size*scale));
            style.alignment=center?TextAnchor.MiddleCenter:TextAnchor.MiddleLeft;
            style.fontStyle=bold?FontStyle.Bold:FontStyle.Normal;
            // English captions often use more space than their Chinese equivalents.
            // Cache by font size and weight. Never measure passive gameplay labels here.
            if(Loc.English && Open && !quickChat && !measureFailed && w>0 && s.Length*size>w*.9f){
                int available=Mathf.RoundToInt(w*scale);
                int minimum=Math.Max(8,Mathf.RoundToInt(Math.Min(size,11)*scale));
                try {
                    for(;font>minimum;font--){
                        int key=bold?-font:font;
                        if(!measured.TryGetValue((s,key),out int needed)){
                            if(measured.Count>=512)measured.Clear();
                            probe??=new GUIContent();probe.text=s;style.fontSize=font;
                            needed=(int)Math.Ceiling(style.CalcSize(probe).x);
                            measured[(s,key)]=needed;
                        }
                        if(needed<=available)break;
                    }
                }catch(Exception e){measureFailed=true;Entry.Warn("Using fixed label sizes",e);}
            }
            style.fontSize=font;
            GUI.color=c;GUI.Label(R(x,y,w,h),s,style);GUI.color=Color.white;
        }
        void Rule(float y)=>Box(30,y,Width-60,1,Line);
        bool Button(float x,float y,float w,float h,string label,bool primary=false,bool enabled=true,bool danger=false)
        {
            Rect rect=R(x,y,w,h);var e=Event.current;
            int id=++control;
            bool over=enabled && rect.Contains(e.mousePosition);
            Color bg=!enabled?Tan:danger?Red:primary?Jade:Mint;
            var fg=!enabled?Dim:danger||primary?Cream:Pine;
            if(over)bg=Color.Lerp(bg,hot==id?Color.black:Gold,hot==id?.13f:.26f);
            Fill(rect,bg);
            Box(x,y+h-2,w,2,!enabled?Line:danger?C(118,46,35):primary?Pine:C(151,189,162));
            Text(x+3,y,w-6,h-1,label,16,fg,true,primary||danger);
            if(over && e.type==EventType.MouseDown && e.button==0){hot=id;e.Use();}
            if(e.type==EventType.MouseUp && hot==id && e.button==0){hot=0;e.Use();return over;}
            return false;
        }
        public void Draw()
        {
            if(room==null || SystemInfo.graphicsDeviceType==UnityEngine.Rendering.GraphicsDeviceType.Null)return;
            var evt=Event.current;
            if(evt==null || evt.type==EventType.Layout)return;
            if(evt.type==EventType.KeyDown){CaptureTyped(evt);return;}
            if(!Open&&!room.Online&&!room.InMenu&&!Traveler.InUse&&!Traveler.NearChest&&Session.Now>room.TipUntil)return;
            if(!uiReady)Init();
            var old=GUI.color;
            try{
                GUI.color=Color.white;
                scale=Mathf.Clamp(Mathf.Min(Screen.width/1050f,Screen.height/710f),.65f,1.5f);
                x0=y0=0;control=0;
                if(!Open){Hud();if(room.InMenu&&!Profiles.InVisit&&!Open)DrawPanelPointer(evt,menuBadge:true);return;}
                if(failedCheck!=TogetherNotice.Cause.None){DrawLicense(evt);return;}
                if(quickChat){FloatingChat(evt);return;}
                Fill(new Rect(0,0,Screen.width,Screen.height),Veil);
                scale=Mathf.Min(1.55f,Mathf.Min((Screen.width-42)/Width,(Screen.height-54)/Height));
                x0=Mathf.Round((Screen.width-Width*scale)*.5f);y0=Mathf.Round((Screen.height-Height*scale)*.5f);
                Box(6,8,Width,Height,new Color(.03f,.08f,.06f,.35f));
                Box(-3,-3,Width+6,Height+6,Pine);Box(0,0,Width,Height,Paper);
                Box(0,0,Width,68,Jade);Box(0,66,Width,2,Gold);
                Box(26,18,33,33,Red);Text(26,17,33,33,Loc.T("村","T"),19,Cream,true,true);
                Text(70,3,241,35,Loc.T("桃源同游","Taoyuan Together"),Loc.English?21:24,Cream,false,true);
                Text(70,36,253,23,Loc.Contact,14,Mint);
                Text(315,13,219,38,room.Online?room.Mode+" / " +(room.Host?Loc.T("房主","Host"):Loc.T("访客","Guest"))+" / "+room.People.Count+Loc.T(" 人同行"," here"):Loc.T("联机测试版   0.7.3.2","Co-op beta   0.7.3.2"),15,Gold);
                Text(536,13,126,38,room.Online?(room.Host?room.RoomReady?Loc.T("房间已开放","Room open"):Loc.T("正在连接中继","Relay…"):room.Ping+" ms"):Loc.T("F2   收起面板","F2   Close"),14,Cream,true);
                if(Button(665,16,60,35,Loc.T("收起","Close"))){Hide();return;}
                if(vault&&Traveler.CanReachChest)VaultPanel();
                else if(Traveler.Mirroring&&Traveler.InUse)MirrorHome();
                else if(room.Online)RoomContent();else OfflineContent();
                Box(0,466,Width,50,Tan);
                string info=Session.Now<room.TipUntil?room.Tip:Traveler.AtHome?
                    Loc.T("F5  访客箱（仅住宅内）    F2  收起面板    屋外走近访客箱按 G","F5  Guest chest inside your home    F2  Close    G  By the outdoor chest"):Traveler.Mirroring?Loc.T("离线镜像    F2 保存与离开    靠近访客箱按 G","Offline   F2 Save / exit   G by your chest"):room.Online?Loc.T("「·」表情   F1 聊天   F2 面板   F3 标记   走近按 G 拾取或开箱","` Emotes   F1 Chat   F2 Menu   F3 Pin   G Pick up / open nearby"):Loc.T("同一 Steam 账号自动续玩。退房后同步到独立同游角色档，源档不变。","Auto-resume with the same Steam account. Exit saves a separate copy.");
                Text(25,467,Width-50,46,Fit(info,Width-61),15,Ink);
                DrawPanelPointer(evt);
            }finally{GUI.color=old;}
        }
        int shownPing=-1,shownCount;
        bool shownHost;
        string sessionLabel,cachedGoal,goalLabel;
        void Hud()
        {
            float w=Screen.width/scale,h=Screen.height/scale;
            if(room.InMenu && !Profiles.InVisit){
                if(Button(w-226,20,204,39,room.Active?Loc.T("正在连接…","Connecting…"):Loc.T("F2   桃源同游","F2   Taoyuan Together"),true))Show();
                Box(w-226,59,204,25,Tag);Text(w-226,59,204,25,Loc.T("退房时同步个人进度","Sync progress on exit"),13,Mint,true);
            }
            if(Traveler.InUse&&Traveler.Mirroring){
                Box(w*.5f-126,12,252,30,Tag);Text(w*.5f-126,12,252,30,Loc.T("离线镜像    F2 进度    G 近处开箱","Offline   F2 Menu   G Nearby chest"),14,Cream,true);
            }
            if(Traveler.NearChest&&!MapShown){
                Box(w*.5f-104,h-158,208,33,Tag);
                Text(w*.5f-104,h-158,208,33,Loc.T("G  打开访客箱","G  Open guest chest"),15,Cream,true);
            }
            if(room.Online){
                float header=(w-190)*.5f;
                Box(header,12,190,30,Tag);
                Box(header+10,23,8,8,room.Farm.Synced?Gold:Mint);
                if(shownPing!=room.Ping||shownCount!=room.People.Count||shownHost!=room.Host){
                    shownPing=room.Ping;shownCount=room.People.Count;shownHost=room.Host;
                    sessionLabel=Loc.T("同游  ","Co-op  ")+shownCount+"/4     F2  "+(shownHost?Loc.T("房主","Host"):shownPing+" ms");
                }
                Text(header+25,12,162,30,sessionLabel,14,Cream);
                if(room.Gifts.Incoming){Box(header-25,46,240,32,Jade);Text(header-16,46,224,32,Loc.T("队友想递给你物品   F2 查看","Item offer   F2 to view"),15,Cream,true);}
                if(Event.current.type==EventType.Repaint){
                    CompanionLabels(w,h);
                    var prompt=room.Client&&!MapShown&&room.Free&&!Traveler.NearChest?room.World.HudHint():"";
                    if(FeedVisible&&!MapShown&&room.Free){
                        float bottom=ChatBottom()/scale;
                        if(Traveler.NearChest||!string.IsNullOrEmpty(prompt))bottom=Mathf.Min(bottom,h-165);
                        RecentChat(w,bottom);
                    }
                    if(room.Client&&!MapShown&&room.Free){
                        if(!string.IsNullOrEmpty(prompt)){
                            float pw=Mathf.Clamp(58+prompt.Length*15,164,Mathf.Min(500,w-24));
                            Box((w-pw)/2,h-158,pw,33,Tag);Text((w-pw)/2+6,h-158,pw-12,33,Fit(prompt,pw-14),15,Cream,true);
                        }
                        string goal=room.Owner?.Goal;
                        if(!string.IsNullOrEmpty(goal)&&Session.Now>room.TipUntil&&!room.Gifts.Incoming&&!FeedVisible){
                            if(goal!=cachedGoal){cachedGoal=goal;goalLabel=Loc.T("房主  ·  ","Host  ·  ")+goal;}
                            string info=goalLabel;
                            float length=Mathf.Min(w-460,Mathf.Clamp(info.Length*15+29,190,470));
                            Box((w-length)/2,45,length,28,Tag);Text((w-length)/2+5,45,length-10,28,Fit(info,length-16),14,Gold,true);
                        }
                    }
                    var camera=Camera.main;
                    if(camera&&!MapShown){
                        foreach(var p in room.People.Values){
                            if(p==room.Self||p.Replica?.Visible!=true)continue;
                            var at=camera.WorldToScreenPoint(p.Replica.Position+new Vector3(0,2.42f,0));
                            float x=at.x/scale,y=h-at.y/scale;
                            if(at.z<=0||x<0||x>w||y<0||y>h)continue;
                            string name=p.Name+(p.Rest?Loc.T(" · 已准备睡觉"," · Ready"):"");
                            float width=Mathf.Clamp(29+name.Length*15,68,226);
                            Box(x-width/2,y-25,width,26,Tag);Box(x-width/2,y-25,3,26,Accents[p.Id]);
                            Text(x-width/2+3,y-25,width-6,26,name,14,Cream,true);
                        }
                        DrawVoices(camera,w,h);
                        if(room.HasMarker){
                            var at=camera.WorldToScreenPoint(new Vector3(room.Marker.x,room.Marker.y,0));
                            float x=Mathf.Clamp(at.x/scale,74,w-74),y=Mathf.Clamp(h-at.y/scale,60,h-60);
                            Box(x-56,y-38,112,26,Tag);Text(x-56,y-38,112,26,room.ChatName(room.MarkerId)+Loc.T(" 标记"," ping"),14,Gold,true);
                            Box(x-2,y-10,4,20,Gold);Box(x-10,y-2,20,4,Gold);
                        }
                    }
                }
            }
            if(Session.Now<room.TipUntil && room.Tip.Length>0){
                float width=Mathf.Clamp(room.Tip.Length*16+40,200,w-40),left=(w-width)/2;
                float lineY=room.Online&&room.Gifts.Incoming?82:48;
                Box(left,lineY,width,36,Tag);Text(left+7,lineY,width-14,36,Fit(room.Tip,width-19),15,Cream,true);
            }
        }
        void OfflineContent()
        {
            if(room.Active||Profiles.InVisit){
                Text(42,140,660,60,room.Active?room.Status:Loc.T("正在返回标题","Returning to title"),24,Jade,true,true);
                Text(42,202,660,45,Loc.T("正在等待游戏完成载入。请勿切换存档。","Loading. Do not switch saves."),16,Dim,true);
                if(room.Client && !Profiles.InVisit && Button(293,300,160,42,Loc.T("取消连接","Cancel")))room.Stop(Loc.T("已取消连接。","Connection canceled."),false);
                return;
            }
            if(room.InMenu){
                if(mirrorList){MirrorList();return;}
                VisitorTitle();
                return;
            }
            if(addresses==null)addresses=Invitation.Addresses().ToArray();
            Text(32,85,550,38,Loc.T("邀请朋友来你的农场","Invite friends to your farm"),22,Jade,false,true);
            if(Button(32,139,205,44,Loc.T("Steam 联机","Steam"),!direct&&!viaRelay)){viaRelay=direct=false;PickFocus();}
            if(Button(246,139,266,44,Loc.T("局域网 / 虚拟局域网 / 直连","LAN / VPN / Direct"),direct)){direct=true;viaRelay=false;PickFocus();}
            if(Button(521,139,193,44,Loc.T("自建中继","Private relay"),viaRelay)){direct=false;viaRelay=true;PickFocus();}
            if(viaRelay){
                Text(32,198,681,32,Loc.T("私人中继需单独部署。这里只填给房主的接入码。","Set up your own relay first. Paste the host access code here."),16,Ink);
                Field(32,244,515,42,WriteTo.Relay,Loc.T("服务提供的 TYG1 接入码","TYG1 relay access code"));
                if(Button(560,244,154,42,Loc.T("粘贴接入码","Paste code")))Paste(WriteTo.Relay);
                Box(32,299,682,62,Tan);
                string status=Loc.T("房主和访客都通过中继连接，无需在家里的路由器上映射端口。","Everyone connects via the relay. No router port forwarding required.");
                try{status=Loc.T("中继地址  ","Relay  ")+RelayAccess.Parse(gateCode).Endpoint+Loc.T("     接入码格式正确","   Valid code format");}catch(FormatException){}
                Text(44,302,654,27,status,15,Jade);
                Text(44,329,654,27,Loc.T("开房后只分享 TY1R 房间码。请勿转发中继接入码。","Share only the TY1R room code. Keep the relay access code private."),15,Dim);
            }else if(!direct){
                Text(32,201,680,31,Loc.T("开房后复制房间码，朋友在标题画面按 F2 粘贴加入。","Share the code after hosting. Guests press F2 at the title to join."),17,Ink);
                Text(32,237,680,28,Loc.T("双方需要登录各自的 Steam 账号，游戏与模组版本一致。","Use separate Steam accounts with matching game and mod versions."),16,Dim);
                Box(32,287,682,72,Tan);
                Text(48,293,650,29,Loc.T("农田由你主持。开房时自动备份当前磁盘存档。","You host. The last save on disk is backed up when you open a room."),16,Jade,false,true);
                Text(48,323,650,28,Loc.T("在同游档里照常保存，原单机档保留。只邀请信任的朋友。","Save in your co-op copy. Only invite people you trust."),15,Dim);
            }else{
                Text(32,193,666,27,Loc.T("选择本机网卡地址。跨网可用双方能互通的虚拟局域网地址。","Choose a local or virtual LAN address your guests can reach."),15,Dim);
                if(Button(32,231,289,38,(addresses?[address]??"127.0.0.1")+Loc.T("    切换网卡","   Switch")))address=(address+1)%addresses.Length;
                Text(337,231,78,38,Loc.T("端口","Port"),15,Ink,true);
                Field(410,231,93,38,WriteTo.Port);
                if(Button(516,231,198,38,advanced?Loc.T("收起公网设置","Hide public IP"):Loc.T("填写映射地址","Public IP"))){advanced=!advanced;Focus(advanced?WriteTo.Ip:WriteTo.Port);}
                if(advanced){
                    Text(32,281,682,26,Loc.T("仅用于已配置端口映射的网络。房间码将使用下方的外网地址。","For forwarded ports only. Room code will include this address."),14,Dim);
                    Field(32,315,335,37,WriteTo.Ip,Loc.T("外网 IPv4 地址","Public IPv4"));Field(380,315,153,37,WriteTo.External,Loc.T("外部端口","Ext. port"));
                }else Text(32,296,680,45,Loc.T("直连使用 TCP 和 TLS，模组不会自动修改路由器或防火墙。","Direct uses TLS over TCP. Your router and firewall stay unchanged."),15,Dim);
            }
            if(Button(32,388,682,46,room.CanOpen?Loc.T("备份存档并开房","Back up & host"):MineParty.IsLevel(room.Scene)?Loc.T("请先返回矿口，再和队友一起下矿","Meet at the mine entrance first"):Loc.T("请先回到可以自由走动的场景","Return to a place where you can move freely"),true,room.CanOpen)){
                int.TryParse(port,out var n);int.TryParse(publicPort,out var pub);
                room.Create(direct?addresses[address]:null,n,direct&&advanced?outside:null,pub,viaRelay?gateCode:null);
            }
        }
    }
}

