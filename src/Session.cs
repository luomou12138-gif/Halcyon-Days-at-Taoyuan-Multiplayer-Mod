using Loc=TogetherNotice.LocalText;
using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;
using X.Map;
using X.PlayerInfo;
using X.Transition;
using Obj=UnityEngine.Object;

namespace TaoyuanTogether
{
    internal sealed class Member
    {
        internal string Key,Name,Goal="",GoalNote="";
        internal Rights Rights=Rights.Default;
        internal bool Can(Rights flag)=>Id==0||(Rights&flag)==flag;
        internal byte Id,Map=255;
        internal Link Link;
        internal bool Ready,Rest,BagSpace,Cinematic;
        internal uint CinematicMark;
        internal int Talking=-1;
        internal double TalkUntil;
        internal readonly Limit TalkRate=new();
        internal readonly Limit SpaceRate=new();
        internal int Npc=-1;
        internal byte Stage;
        internal uint Sequence,WorkSerial;
        internal float Jitter;
        internal int Samples,PeakLag,QueuedMs=-1;
        internal int Lag,Actions,NeededItem,NeededCount;
        internal ProgressCard Card;
        internal double ProfileAt;
        internal double LastPose,LastTraffic,Joined,LiveAt,LastVisual,OverviewAt;
        internal Vector2 Pos;
        internal Avatar Replica;
        internal Balloon Bubble;
        internal Appearance Face;
        internal string MapTag="",MapTagName;
        internal byte MapTagScene;
        internal readonly Portrait Portrait=new();
        internal readonly Limit AppearanceRate=new(),MarketRate=new();
        internal readonly Limit Commands=new(),Speech=new(),Signals=new(),Activity=new(),Requests=new();
        internal Chamber Cave;
        internal readonly Limit CaveRate=new(),MineRate=new(),TripRate=new(),StrikeRate=new(),MotionRate=new(),BattleRate=new();
        internal Chamber FightRoom;
        internal bool Combatant;
        internal uint VisitToken,LastStrike;
        internal string Place=>!Ready?Loc.T("进村中","Joining"):Cave.Valid&&Cave.Map==Map?Scenes.Name(Map)+" · "+Cave.Title:Scenes.Name(Map);
        internal bool InFarm=>Ready && Map==Scenes.Farm;
        internal bool Near(Member other,float range)=>MineParty.Together(this,other) && Scenes.Visible(Map) && (Pos-other.Pos).sqrMagnitude<=range*range;
        internal void Drop(){Bubble=null;Replica?.Remove();Replica=null;}
    }
    internal sealed partial class Session
    {
        internal const int Capacity=4;
        internal static Session I;
        internal static double Now=>Traffic.Millis*0.001;
        internal readonly Dictionary<byte,Member> People=new();
        readonly Dictionary<Link,Member> pending=new();
        readonly List<(Link link,double expires)> closing=new();
        internal readonly Panel Panel;
        internal readonly Journal Journal;
        internal readonly Board Board;
        internal readonly Parcels Gifts;
        internal readonly Bonds Bonds;
        internal readonly Fields Farm;
        internal readonly Looks Looks;
        internal readonly ClockSync Clock;
        internal readonly Village Village;
        internal readonly SharedWorld World;
        internal readonly MineParty Mine;
        internal Member Self;
        internal Member Owner=>People.TryGetValue(0,out var p)?p:null;
        internal Wire Net;
        internal bool Host=>Net?.Host==true;
        internal bool Client=>Net!=null && !Net.Host;
        internal bool Online=>Net!=null && Self?.Ready==true;
        internal bool Active=>Net!=null;
        internal bool Free=>Player && Player.currentGameState is MainGameState.Playing or MainGameState.PlayerRiding;
        internal bool CanSave=>Free && Scenes.Visible(Scene) && !Player.inputDisable && TransitionManager.Instance && !TransitionManager.Instance.isFade && !Player.isHurting && Farm.Pending==0 && !Farm.Finalizing;
        internal void SaveSoon(double delay=2)=>nextSave=Math.Min(nextSave,Now+delay);
        internal bool CanOpen=>Free && Scenes.Visible(Scene) && !MineParty.IsLevel(Scene) && !Profiles.InVisit && !Active && !Player.inputDisable;
        internal bool InMenu=>Scene<=1;
        internal byte Scene=255;
        internal Player Player;
        internal string Status=Loc.T("未联机","Offline"),Tip="";
        internal double TipUntil;
        internal int Ping;
        internal string Name=>Self?.Name??"";
        internal string Mode=>Net?.Invite.IsSteam==true?"Steam":Net?.Invite.IsRelay==true?Loc.T("中继","Relay"):Loc.T("直连","Direct");
        internal bool RoomReady=>Host&&(!Net.Invite.IsRelay||Net is DirectWire direct&&direct.Serving);
        internal string Code=>RoomReady ? Net.Invite.Code : "";
        internal string ChatName(byte id)=>People.TryGetValue(id,out var m)?m.Name:Loc.T("村友","Friend");
        Link remote;
        Profiles.Slot joinSlot;
        double started,lastData,heartbeat,nextPose,stableSince,nextPoll,returnAt,nextSave;
        bool admitted,announced,readySent,quitting,willReturn,wasInWorld,oldBackground,fromGame,accessReady;
        uint seq;
        
        internal Session()
        {
            Panel=new Panel(this);Journal=new Journal(this);Bonds=new Bonds(this);
            Gifts=new Parcels(this);Board=new Board(this);
            Farm=new Fields(this);Looks=new Looks(this);Clock=new ClockSync(this);Village=new Village(this);World=new SharedWorld(this);Mine=new MineParty(this);
        }
        internal void Note(string line,double seconds=4)
        {
            Tip=Packet.Clean(line,134);TipUntil=Now+seconds;
            if(string.IsNullOrEmpty(Tip))return;
        }
        internal void Notice(Member m,string line)
        {
            if(m==Self)Note(line);
            else if(m?.Link!=null)SendTo(m,Op.Notice,w=>w.Text(line,104));
        }
        internal void NotifyAll(string message)
        {
            Note(message);
            if(Host)Cast(Op.Notice,w=>w.Text(message,104));
        }
        static string Short(Exception ex)=>ex is FormatException || ex is InvalidOperationException || ex is InvalidDataException
            ?Packet.Clean(ex.Message,92): ex is System.Net.Sockets.SocketException?Loc.T("无法使用该地址或端口，请检查网卡和端口是否被占用。","Address or port in use. Check adapter and port."):Loc.T("操作未完成，请查看 BepInEx 日志。","Action failed. Check the BepInEx log.");
        static string PlayerTitle()
        {
            var p=PlayerAttributes.Instance;var n=p?Packet.Clean(p.PlayerName,16):"";
            return n==""?Loc.T("村友","Friend"):n;
        }
        void SetNet(Wire wire)
        {
            Stats=new Traffic();Net=wire;Mine.Reset(wire.Host);wire.Opened=Open;wire.Closed=Close;wire.Packet=Receive;
            started=lastData=Now;
            nextSave=started+120;
            seq=0;heartbeat=nextPose=nextAppearance=nextExpiry=restAt=0;appearanceWarning=false;
            oldBackground=Application.runInBackground;Application.runInBackground=true;
            stageEnds=0;MiniGames=0;admitted=announced=readySent=false;Ping=0;ClearChat();
        }
        internal void Create(string address=null,int port=Invitation.Port,string outside=null,int publicPort=0,string service=null)
        {
            if(!CanOpen){Note(Loc.T("请先进入存档，在能自由走动时开房。","Load a save and host when you can walk."));return;}
            try{
                RequireLicense();Profiles.OpenWorld();
                Self=new Member{Id=0,BagSpace=Parcels.HasTradeSlot(),Rights=Rights.All,Key="host",Name=PlayerTitle(),Ready=true,Map=Scene,Pos=Player.transform.position,Joined=Now};
                People[0]=Self;
                Bonds.Open(Profiles.World);
                if(service!=null)SetNet(DirectWire.Through(RelayAccess.Parse(service)));
                else if(address==null)SetNet(new SteamWire());
                else {
                    if(port<1024 || port>65535 || !IPAddress.TryParse(address,out var ip)||!Invitation.Usable(ip))throw new FormatException(Loc.T("请选择本机 IPv4 地址和有效端口。","Choose a local IPv4 address and valid port."));
                    IPAddress advertised=null;
                    if(!string.IsNullOrWhiteSpace(outside)){
                        if(!IPAddress.TryParse(outside,out advertised)||!Invitation.Usable(advertised)||publicPort<1024||publicPort>65535)
                            throw new FormatException(Loc.T("外网地址或端口格式不对。","Check public address and port format."));
                    }
                    SetNet(DirectWire.Listen(new IPEndPoint(ip,port),advertised,publicPort));
                }
                Bonds.Refresh();Gifts.Open();World.Open();Board.Open();Farm.SceneChange();Journal.Share=true;Status=Loc.T("已开房","Hosting");
                accessReady=RoomReady;
                Panel.Lobby();Note(accessReady?Loc.T("房间已开放。请把房间码私发给同行的朋友。","Room open. Share your code privately."):Loc.T("正在连接中继，请等待接入确认。","Waiting for the relay to confirm access."));
                Entry.Info(Loc.T("已创建 ","Opened ")+Mode+Loc.T(" 房间。"," room."));
            }catch(Exception e){
                Entry.Warn(Loc.T("开房失败","Could not host"),e);if(Active)Stop(Loc.T("开房失败","Could not host"),false);else{EndProofs();Self=null;People.Clear();Profiles.Reset();Bonds.Reset();}
                Note(Short(e),7);Panel.LicenseNotice(e);
            }
        }
        internal void Join(string code,Profiles.Slot slot)
        {
            if(Active||Profiles.InVisit)return;
            if(!InMenu || slot==null){Note(Loc.T("请在标题页创建访客角色或续玩。","Create or resume a guest at the title."));return;}
            try{
                var invite=Invitation.Parse(code);
                RequireLicense();
                if(invite.IsSteam && invite.Steam==Account)throw new FormatException(Loc.T("房主和访客需要使用不同的 Steam 账号。","Host and guests need separate Steam accounts."));
                joinSlot=slot;
                SetNet(invite.IsSteam?(Wire)new SteamWire(invite):DirectWire.Join(invite));
                Status=Loc.T("正在连接房主","Joining host");Note(Loc.T("正在连接，请稍候。","Connecting. Please wait."));
            }catch(Exception e){if(!Active)EndProofs();Entry.Warn(Loc.T("加入失败 ","Join failed ")+e.GetType().Name);Note(Short(e),7);Panel.LicenseNotice(e);}
        }
        void Open(Link link)
        {
            if(Host){
                if(!link.Active || pending.Count>=Wire.MaxLinks){link.Close();return;}
                pending[link]=new Member{Link=link,Joined=Now,LastTraffic=Now};
            }
            else if(Client){
                remote=link;Status=Loc.T("正在核对版本","Checking versions");
                Send(Op.Hello,w=>{
                    w.Write(Packet.Protocol);w.Write(Entry.Build);w.Write(Net.Invite.Token);
                    w.Write(Account);
                });
            }else link.Close();
        }
        void Close(Link link)
        {
            if(Host)Remove(link);
            else if(Client && link==remote)Stop(link.Fault??Loc.T("房主已断开连接。","Host disconnected."),true);
        }
        void Remove(Link link)
        {
            ReleaseProof(link);pending.Remove(link);
            var m=People.Values.FirstOrDefault(v=>v.Link==link);
            if(m==null)return;
            Mine.Departed(m);m.Drop();People.Remove(m.Id);Bonds.Depart(m);Gifts.Depart(m);World.Depart(m);Farm.Depart(m.Id);
            if(m.Ready){BroadcastRoster();Board.LeavingSeller(m);NotifyAll(m.Name+Loc.T(" 离开了村子。"," left the village."));}
        }
        void Reject(Link l,string reason)
        {
            if(l==null)return;
            l.Send(Packet.Make(Op.Leave,w=>w.Text(reason,100)),true);
            Remove(l);closing.Add((l,Now+.45));
        }
        internal void Kick(byte id)
        {
            if(Host&&id!=0 && People.TryGetValue(id,out var m))Reject(m.Link,Loc.T("房主已请你离开。","The host removed you."));
        }
        internal void Send(Op op,Action<BinaryWriter> write=null,bool reliable=true)
        {
            if(Client && remote!=null)SendData(remote,Packet.Make(op,write),reliable);
        }
        internal void SendTo(Member m,Op op,Action<BinaryWriter> write=null,bool reliable=true)
        {
            if(Host && m!=null && m!=Self)SendData(m.Link,Packet.Make(op,write),reliable);
        }
        internal void Cast(Op op,Action<BinaryWriter> write=null,Member except=null,bool reliable=true)
        {
            if(!Host||People.Count<=1)return;
            var bytes=Packet.Make(op,write);
            foreach(var m in People.Values)if(m!=Self && m!=except && m.Ready)SendData(m.Link,bytes,reliable);
        }
        void Receive(Link link,byte[] packet)
        {
            if(!Active || packet.Length<1)return;
            Stats.In(packet.Length);
            Member from=null;
            try{
                using var r=new BinaryReader(new MemoryStream(packet,false),Packet.Utf8);
                Op op=(Op)r.ReadByte();
                if(Host){
                    if(pending.TryGetValue(link,out var waiting)){
                        if(op==Op.Leave){Remove(link);link.Close();return;}
                        if(op==Op.Hello&&!proofs.ContainsKey(link))Hello(waiting,r);
                        else ProofPacket(link,op,r);
                        return;
                    }
                    foreach(var candidate in People.Values)if(candidate.Link==link){from=candidate;break;}
                    if(from==null)return;
                    if(!from.Commands.Allow(Now,150))throw new InvalidDataException();
                    from.LastTraffic=Now;
                    if(op==Op.Leave){Remove(link);link.Close();return;}
                    if(op==Op.Ping){ReplyPing(link,r);return;}
                    if(op==Op.Pong){Stats.ReadReply(from,r);return;}
                    if(!from.Ready){
                        if(op!=Op.Ready)throw new InvalidDataException();
                        Ready(from,r);return;
                    }
                }else{
                    if(link!=remote)return;
                    lastData=Now;
                    if(op==Op.Leave){Stop(Loc.Remote(r.Text(100)),true);return;}
                    if(!admitted&&(op==Op.Challenge||op==Op.Ticket)){ProofPacket(link,op,r);return;}
                    if(op==Op.Admit&&!admitted&&Certified(link)){Admit(r);return;}
                    if(!admitted)throw new InvalidDataException();
                    if(op==Op.Pong){Stats.ReadReply(Owner,r);Ping=Owner.Lag;return;}
                    if(op==Op.Ping){ReplyPing(link,r);return;}
                    if(op==Op.Roster){Roster(r);return;}
                    if(op==Op.Notice){Note(Loc.Remote(r.Text(104)));return;}
                    if(!Online && op is Op.Pose or Op.Location or Op.Village or Op.WorldDrops)return;
                    if(!Online)throw new InvalidDataException();
                    from=Owner;
                }
                switch(op){
                    case Op.Pose:case Op.Location:ReadPose(from,r,op==Op.Pose,packet);break;
                    case Op.Portrait:ReadAppearance(from,r);break;
                    case Op.Village:Packet.Require(Client);Village.Read(r);break;
                    case Op.TalkToNpc:Packet.Require(Host);Village.ReadTalk(from,r);break;
                    case Op.Cinematic:ReadCinematic(from,r);break;
                    case Op.Expedition:Mine.ReadTrip(from,r);break;
                    case Op.Fight:case Op.FightMotion:case Op.FightHit:case Op.FightReady:
                        Mine.ReadFight(from,op,r);break;
                    case Op.MineSeeds:case Op.Chamber:case Op.MineUse:case Op.MineGrant:case Op.MineResult:case Op.MineState:
                        Mine.Read(from,op,r);break;
                    case Op.WorldDrops:case Op.DropsAgain:case Op.WorldRequest:case Op.WorldConfirm:case Op.WorldReceipt:
                    case Op.WorldReply:case Op.WorldSettle:case Op.WorldAck:case Op.BoxView:World.Read(from,op,r);break;
                    case Op.Travel:ReadTravel(from,r);break;
                    case Op.SleepPlan:Packet.Require(Client);Clock.ReadPlan(r);break;
                    case Op.SleepReady:Packet.Require(Host);Clock.Prepared(from,r);break;
                    case Op.Night:Packet.Require(Client);Clock.ReadNight(r);break;
                    case Op.Chat:ReadChat(from,r);break;
                    case Op.Flag:ReadPoint(from,r);break;
                    case Op.Rest:
                        Packet.Require(Host);from.Rest=r.ReadBoolean();BroadcastRoster();break;
                    case Op.Goal:Journal.Read(from,r);break;
                    case Op.Progress:ProgressPacket(from,r);break;
                    case Op.TradeSpace:Gifts.ReadSpace(from,r);break;
                    case Op.Market:Board.Read(from,r);break;
                    case Op.GiftOffer:case Op.GiftAsk:case Op.GiftReply:case Op.GiftCredit:case Op.GiftClose:
                    case Op.GiftPay:case Op.GiftPaid:case Op.GiftDone:Gifts.Read(from,op,r);break;
                    case Op.Clock:Packet.Require(Client);Clock.Read(r);break;
                    case Op.HomeReady:case Op.Field:case Op.Delta:case Op.Work:case Op.Settled:case Op.RequestMap:case Op.MapReady:case Op.Arrange:
                        Farm.Read(from,op,r);break;
                    case Op.Reserve:case Op.Permit:case Op.Status:
                        Bonds.Read(from,op,r);break;
                    default:throw new InvalidDataException(Loc.T("协议不匹配","Protocol mismatch"));
                }
            }catch(Exception e){
                Entry.Warn(Loc.T("联机消息未处理 ","Unhandled multiplayer message ")+(Op)packet[0],e);
                if(Host)Reject(link,Loc.T("同步中断，请核对双方模组和游戏版本。","Sync interrupted. Check game and mod versions."));
                else if(Client)Stop(!announced&&(e is InvalidOperationException||e is InvalidDataException)&&!string.IsNullOrWhiteSpace(e.Message)?Short(e):Loc.T("未能完成同步，请核对游戏与模组版本。","Sync failed. Check game and mod versions."),true);
            }
        }
        void Hello(Member m,BinaryReader r)
        {
            var protocol=r.ReadUInt16();
            var build=r.Exact(16);
            if(!CryptographicOperations.FixedTimeEquals(Net.Invite.Token,r.Exact(16))){Reject(m.Link,Loc.T("房间码已过期或有误。","Room code expired or invalid."));return;}
            if(protocol!=Packet.Protocol || !Entry.Build.SequenceEqual(build)){Reject(m.Link,Loc.T("游戏或模组版本不一致，请双方更新到同一版本。","Use matching game and mod versions."));return;}
            ulong peer=r.ReadUInt64();r.End();
            if(People.Count>=Capacity){Reject(m.Link,Loc.T("房间已满，最多 4 人。","Room full. Maximum 4 players."));return;}
            if(Scene==40){Reject(m.Link,Loc.T("房主正在过夜，请在次日再加入。","Host is sleeping. Join the next day."));return;}
            Challenge(m.Link,peer,m);
        }
        void AcceptGuest(Member m){
            var key=m.Key;
            if(!pending.ContainsKey(m.Link)||!Certified(m.Link))return;
            if(People.Count>=Capacity){Reject(m.Link,Loc.T("房间已满，最多 4 人。","Room full. Maximum 4 players."));return;}
            if(Scene==40){Reject(m.Link,Loc.T("房主正在过夜，请在次日再加入。","Host is sleeping. Join the next day."));return;}
            if(People.Values.Any(p=>p.Key==key)){Reject(m.Link,Loc.T("这位访客已经在线。","This guest is already online."));return;}
            m.Key=key;
            m.Rights=OnArrival(key);
            m.Id=(byte)Enumerable.Range(1,Capacity-1).First(n=>!People.ContainsKey((byte)n));
            pending.Remove(m.Link);People.Add(m.Id,m);
            SendTo(m,Op.Admit,w=>{w.Write(m.Id);w.Write(Profiles.World.ToByteArray());w.Text(Name,16);Mine.WriteSeeds(w);});
        }
        void Admit(BinaryReader r)
        {
            byte id=r.ReadByte();
            var world=new Guid(r.Exact(16));var host=r.Text(16);Mine.ReadSeeds(r);r.End();
            Packet.Require(id>0&&id<Capacity&&world!=Guid.Empty);
            Self=new Member{Id=id,Key=Profiles.LocalKey(),Name=joinSlot.Name,Joined=Now};
            People[id]=Self;People[0]=new Member{Id=0,Name=host,Ready=true,Link=remote};
            admitted=true;Status=Loc.T("正在载入访客档","Loading guest save");stableSince=Now;
            Profiles.Visit(world,joinSlot);Panel.Hide();
        }
        void Ready(Member m,BinaryReader r)
        {
            string name=r.Text(16);if(name!="")m.Name=name;
            if(m.Name=="")m.Name=Loc.T("村友","Friend");
            if(People.Values.Any(p=>p!=m && p.Ready && p.Name==m.Name)){
                var stem=m.Name.Substring(0,Math.Min(m.Name.Length,12));
                int suffix=2;
                do{m.Name=stem+"·"+suffix++;}while(People.Values.Any(p=>p!=m && p.Ready && p.Name==m.Name));
            }
            int npc=r.Int(-1,127);byte stage=r.ReadByte();m.Card=ProgressCard.Read(r);m.BagSpace=r.ReadBoolean();r.End();
            if(Scene==40){Reject(m.Link,Loc.T("房主正在过夜，请在次日再加入。","Host is sleeping. Join the next day."));return;}
            if(!Bonds.Arrive(m,npc,stage,out string reason)){Reject(m.Link,reason);return;}
            m.Rights=OnArrival(m.Key);m.Ready=true;m.Joined=Now;m.LiveAt=Now+1.2;
            BroadcastRoster();NotifyAll(m.Name+Loc.T(" 来到村里。"," joined the village."));
            SceneWelcome(m);Clock.Force();Clock.SendPlan(m);Mine.Joined(m);Village.Force();Journal.Resend(m);Board.Send(m);Board.WelcomeBuyer(m);
            foreach(var other in People.Values)if(other.Ready&&other!=m)PublishFace(other,m);
            Entry.Info(Loc.T("访客已加入，人数 ","Guest joined. Players ")+People.Count);
        }
        internal void BroadcastRoster()
        {
            if(!Host)return;
            Bonds.Describe();
            MiniGames=NativeMiniGames();
            Cast(Op.Roster,w=>{
                w.Write(MiniGames);
                w.Write((byte)People.Values.Count(p=>p.Ready));
                foreach(var p in People.Values.Where(p=>p.Ready)){
                    w.Write(p.Id);w.Text(p.Name,16);w.Write(p.Rest);w.Write(p.Npc);w.Write(p.Stage);w.Write((ushort)p.Rights);w.Write(p.BagSpace);
                }
                Bonds.WriteLocks(w);
            });
        }
        void Roster(BinaryReader r)
        {
            byte mini=r.ReadByte();Packet.Require((mini&~MiniAll)==0);
            byte n=r.ReadByte();Packet.Require(n>=2&&n<=Capacity&&readySent);
            var oldAccess=Self.Rights;
            var set=new HashSet<byte>();
            for(int i=0;i<n;i++){
                byte id=r.ReadByte();Packet.Require(id<Capacity&&set.Add(id));
                if(!People.TryGetValue(id,out var p))People[id]=p=new Member{Id=id};
                p.Name=r.Text(16);p.Rest=r.ReadBoolean();p.Npc=r.Int(-1,127);p.Stage=r.ReadByte();p.Rights=(Rights)r.ReadUInt16();Packet.Require((p.Rights&~Rights.All)==0);p.Ready=true;
                bool available=r.ReadBoolean();if(p!=Self)p.BagSpace=available;
            }
            Packet.Require(set.Contains(0)&&set.Contains(Self.Id));
            Bonds.ReadLocks(r);r.End();MiniGames=mini;
            // The roster already contains the authoritative settings. The guest
            // can render the change in its own language without a second packet.
            if(announced&&Self.Rights!=oldAccess)
                Note(Loc.T("房主","Host · ")+Panel.AccessChange(oldAccess^Self.Rights,Self.Rights));
            foreach(var k in People.Keys.Where(id=>!set.Contains(id)).ToArray()){Gifts.Depart(People[k]);People[k].Drop();People.Remove(k);}
            if(!announced){
                Profiles.ConfirmArrival();
                Stats.LoadingUntil=Now+1.2;announced=true;Status=Loc.T("已加入","Connected");Profiles.Entered=true;Profiles.RememberVisit(Account);if(Profiles.Imported)SaveSoon(1.5);
                Panel.Hide();Note(Loc.T("已加入 ","Joined ")+Owner.Name+Loc.T(" 的农场。F2 查看队友和访客存档。","'s farm. F2 for party and saves."),6);
                Farm.SceneChange();Journal.Clear();Bonds.Refresh();Gifts.Open();World.Open();
                Entry.Info(Loc.T("访客档已进入房间。","Guest save joined the room."));
            }
        }
    }
}
