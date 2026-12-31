using Loc=TogetherNotice.LocalText;
using System;
using System.Linq;
using System.IO;
using UnityEngine;
using UnityEngine.SceneManagement;
using X.PlayerInfo;
using X.Transition;
using Obj=UnityEngine.Object;
namespace TaoyuanTogether
{
    internal sealed partial class Session
    {
        double backTry,lastFlag,nextExpiry,restAt;
        readonly System.Collections.Generic.List<Member> expired=new(Wire.MaxLinks);
        // Check the same expiry limits without two per-frame LINQ snapshots.
        void ExpireMembers(){
            double now=Now;if(now<nextExpiry)return;
            nextExpiry=now+.2;expired.Clear();
            foreach(var p in pending.Values)if(now-p.Joined>(proofs.ContainsKey(p.Link)?40:10))expired.Add(p);
            foreach(var m in expired){Remove(m.Link);m.Link.Close();}
            expired.Clear();
            foreach(var p in People.Values)if(p!=Self&&now-p.LastTraffic>(p.Ready?32:1800))expired.Add(p);
            foreach(var m in expired)Reject(m.Link,Loc.T("网络连接超时。","Connection timed out."));
            expired.Clear();
        }
        // A completed manual save or durable trade also satisfies any older autosave.
        internal void CheckpointDone(){if(Client)nextSave=Now+120;}
        void Autosave(){
            if(!Client||!Player)return;
            double now=Now;
            if(Player.isMoving||!Free||Farm.Finalizing||Farm.Pending>0)restAt=now+.45;
            if(now<nextSave||!CanSave||Clock.Waiting)return;
            // Only automatic saves wait for a pause in play. Never delay a transaction,
            // a departure or an overnight save, and cap continuous walking at six seconds.
            if(now<nextSave+6&&(now<restAt||World.Busy||Gifts.Local!=null||Mine.Busy||Clock.Planning))return;
            nextSave=now+20;
            Profiles.Checkpoint(false);
        }
        internal Vector2 Marker;
        internal byte MarkerMap,MarkerId;
        internal double MarkerUntil;
        internal bool HasMarker=>Online && MarkerMap==Scene && Now<MarkerUntil &&
            (!MineParty.IsLevel(Scene)||People.TryGetValue(MarkerId,out var p)&&p.Cave==markerCave&&MineParty.Together(Self,p));
        Chamber markerCave;
        void PollGame()
        {
            if(Now<nextPoll)return;
            nextPoll=Now+.12;
            var current=Scenes.Id(SceneManager.GetActiveScene().name);
            if(!Player && current>1)Player=Obj.FindObjectOfType<Player>();
            if(current!=Scene){
                Panel.ClearBubbles();Scene=current;stableSince=Now;Clock.SceneChanged();Stats.LoadingUntil=Now+1.2;
                if(Scene<=1){
                    Player=null;Welcome.Reset();Profiles.ToTitle();
                    if(wasInWorld && Active)Stop(Loc.T("已返回标题。","Back at the title."),false);
                    if(Profiles.InVisit && wasInWorld){Profiles.Reset();willReturn=false;leavingReason=null;}
                    wasInWorld=false;
                }else wasInWorld=true;
                if(Online){
                    Farm.SceneChange();World.SceneChange();Self.Map=Scene;Mine.SceneChanged();
                    AnnounceTravel();
                    if(Scene==40)Clock.SummaryOpened();
                }
            }
            if(!Free)stableSince=Now;
            if(Active&&Player&&Player.currentGameState==MainGameState.Transition)
                Stats.LoadingUntil=Math.Max(Stats.LoadingUntil,Now+.35);
            if(willReturn && Now>returnAt && Now>backTry){
                backTry=Now+3;
                if(InMenu && (wasInWorld || Now>returnAt+15)){
                    Profiles.Reset();willReturn=false;
                }
                else if((Scene==40 && TransitionManager.Instance&&!TransitionManager.Instance.isFade) ||
                    (Scenes.Visible(Scene) && Player && Player.currentGameState!=MainGameState.Transition)){
                    Profiles.Returning=true;
                    try{fromGame=true;EventHandler.CallBackToMenuEvent();}finally{fromGame=false;}
                }
            }
        }
        internal void Update()
        {
            PollGame();
            if(Finishing){DelayedDeparture();return;}
            if(!CheckMirror())return;
            Panel.InputTick();
            if(Profiles.InVisit)Traveler.Step();
            Welcome.Tick();Traveler.ChestStep();
            Wire w=Net;
            if(w==null)return;
            CheckProofs();if(Net!=w)return;
            Stats.Step();
            try{w.Poll();}catch(Exception e){Entry.Warn(Loc.T("网络轮询失败","Network poll failed"),e);Stop(Loc.T("网络中断。","Connection lost."),true);return;}
            if(Net!=w)return;
            if(!string.IsNullOrEmpty(w.Error)){Stop(w.Error,true);return;}
            if(Host){
                if(w.Invite.IsRelay && accessReady!=RoomReady){
                    accessReady=RoomReady;
                    Note(accessReady?Loc.T("房间已开放。请把房间码私发给同行的朋友。","Room open. Share your code privately."):Loc.T("正在尝试重新接入中继，请稍候。","Reconnecting to relay. Please wait."));
                }
                for(int i=closing.Count-1;i>=0;i--)if(Now>closing[i].expires){closing[i].link.Close();closing.RemoveAt(i);}
                ExpireMembers();
            }else{
                if(!admitted && Now-started>45){Stop(Loc.T("验证超时，请确认双方的 Steam 在线。","Verification timed out. Check Steam on both PCs."),true);return;}
                if(admitted && Now-lastData>38){Stop(Loc.T("与房主的连接超时。","Host connection timed out."),true);return;}
                if(admitted && !announced){
                    if(Now-started>1800){Stop(Loc.T("载入时间过长，请重新加入。","Load took too long. Rejoin the room."),true);return;}
                    if(!readySent && Free && Scenes.Visible(Scene) && Now-stableSince>1 && !Player.inputDisable){
                        if(X.Save.SaveLoadManager.Instance.jsonFolder!=Profiles.VisitorFolder){Stop(Loc.T("访客档目录不正确，已停止加入。","Wrong guest folder. Join canceled."),true);return;}
                        try{
                            if(Profiles.LoadError)throw new InvalidOperationException(Loc.T("单机与访客进度无法衔接。","Cannot sync solo and guest progress."));
                            Traveler.Apply();if(!Traveler.Ready)return;Profiles.CaptureBirth();
                        }
                        catch(Exception ex){Entry.Warn(Loc.T("载入访客个人进度","Loading guest progress"),ex);Stop(Loc.T("无法核对个人物品，已中止加入并保留访客档。","Item check failed. Join canceled. Guest save kept."),true);return;}
                        readySent=true;Self.Name=PlayerTitle();Self.Map=Scene;Self.Pos=Player.transform.position;
                        var c=Bonds.LocalNpc();
                        Self.BagSpace=Parcels.HasTradeSlot();
                        Send(Op.Ready,b=>{b.Text(Self.Name,16);b.Write(c.id);b.Write(c.stage);ProgressCard.Write(b);b.Write(Self.BagSpace);});
                    }
                }
            }
            if(Now>heartbeat){
                heartbeat=Now+2;
                if(Host){
                    foreach(var m in People.Values)if(m!=Self)SendTo(m,Op.Ping,b=>b.Write(Traffic.Millis));
                }else if(admitted)Send(Op.Ping,b=>b.Write(Traffic.Millis));
            }
            if(!Online)return;
            SceneVisibility();
            if(!Self.Cinematic&&Player)Self.Pos=Player.transform.position;
            Self.Map=Scene;
            Mine.Tick();Autosave();
            Clock.Tick();Village.Tick();Journal.Tick();Bonds.Tick();Farm.Tick();World.Tick();Board.Tick();Gifts.Tick();
            if(Online){Looks.Tick();ShareAppearance();}
        }
        internal void LateUpdate()
        {
            if(!Online)return;
            SceneVisibility();
            foreach(var m in People.Values){
                if(m==Self||!m.Ready)continue;
                m.Replica?.Update(!Self.Cinematic&&!m.Cinematic&&MineParty.Together(Self,m)&&m.LastVisual>0&&Scenes.Visible(Scene)&&Now-m.LastVisual<3.5);
            }
            Village.Late();Panel.MapTick();
            if(Self.Cinematic||Now<nextPose || (Host&&People.Count==1))return;
            if(!Player||!Scenes.Visible(Scene))return;
            bool near=false;
            foreach(var m in People.Values)if(m!=Self&&m.Ready&&MineParty.Together(Self,m)){near=true;break;}
            nextPose=Now+(!near?.18:Player.currentGameState==MainGameState.PlayerUseTool?.033:.067);
            // No sprite capture while everyone else is in other maps.
            byte[] data=near?Looks.Record(Player,Self.Id,Scene,++seq):null;
            if(near&&data==null)return;
            if(!near)++seq;
            var pos=(Vector2)Player.transform.position;
            if(Host)RoutePose(Self,data,seq,Scene,pos);
            else SendData(remote,data??Track(Self.Id,seq,Scene,pos),false);
        }
        static byte[] Track(byte id,uint number,byte map,Vector2 pos)=>
            Packet.Make(Op.Location,w=>{w.Write(id);w.Write(number);w.Write(map);w.Write(pos.x);w.Write(pos.y);});
        void RoutePose(Member actor,byte[] full,uint number,byte map,Vector2 pos){
            byte[] point=null;
            foreach(var to in People.Values){
                if(to==Self||to==actor||!to.Ready)continue;
                if(MineParty.Together(to,actor)&&full!=null){SendData(to.Link,full,false);continue;}
                if(full!=null&&Now<actor.OverviewAt)continue;
                point??=Track(actor.Id,number,map,pos);
                SendData(to.Link,point,false);
            }
            if(point!=null)actor.OverviewAt=Now+.18;
        }
        internal void RefreshPose()=>NewView();
        void NewView(){
            nextPose=0;Looks.Invalidate();
        }
        void AnnounceTravel()
        {
            NewView();uint number=++seq;
            void SendTravel(BinaryWriter w){w.Write(Self.Id);w.Write(number);w.Write(Scene);}
            if(Host)Cast(Op.Travel,SendTravel);else Send(Op.Travel,SendTravel);
        }
        void ReadTravel(Member sender,BinaryReader r)
        {
            byte id=r.ReadByte();uint n=r.ReadUInt32();byte scene=r.ReadByte();r.End();
            Packet.Require((!Host||id==sender.Id)&&(scene<Scenes.Keys.Length||scene==255));
            if(!People.TryGetValue(id,out var m)||m==Self||!m.Ready||n<=m.Sequence)return;
            if(m.Map!=scene){Farm.OtherScene(m,scene);World.OtherScene(m);if(m.Cave.Map!=scene)MineParty.Forget(m);}
            m.Talking=-1;m.Bubble=null;m.Sequence=n;m.Map=scene;m.LastPose=m.LastVisual=m.OverviewAt=0;m.LiveAt=Now+1.2;if(scene==Scene)NewView();
            if(Host)Cast(Op.Travel,w=>{w.Write(id);w.Write(n);w.Write(scene);},m);
        }
        void ReadPose(Member sender,BinaryReader r,bool full,byte[] packet)
        {
            byte id=r.ReadByte();if(Host)Packet.Require(id==sender.Id);
            if(!People.TryGetValue(id,out var m)||m==Self||!m.Ready)return;
            uint number=r.ReadUInt32();
            if(m.Cinematic||number<=m.Sequence)return;
            byte map=r.ReadByte();Packet.Require(Scenes.Visible(map));
            var pos=new Vector2(r.Real(),r.Real());
            var picture=full?Frame.Read(r):null;r.End();
            if(m.Map!=map){
                Farm.OtherScene(m,map);World.OtherScene(m);if(m.Cave.Map!=map)MineParty.Forget(m);m.LiveAt=Now+1.2;m.LastVisual=m.OverviewAt=0;
                if(map==Scene)NewView();
            }
            m.Map=map;m.Pos=pos;m.LastPose=Now;m.Sequence=number;
            if(full){
                m.LastVisual=Now;
                m.Replica??=new Avatar(Looks,m);m.Replica.Set(picture,pos);
            }
            if(Host&&People.Count>2)RoutePose(m,full?packet:null,number,map,pos);
        }
        internal void PlacePoint()
        {
            if(!Online||!Free||Now-lastFlag<1.3)return;
            lastFlag=Now;var cam=Camera.main;
            Vector2 pos=Self.Pos;
            if(cam){var candidate=(Vector2)cam.ScreenToWorldPoint(Input.mousePosition);if((pos-candidate).sqrMagnitude<900)pos=candidate;}
            if(Host)Point(Self,Scene,pos);else Send(Op.Flag,w=>{w.Write(Scene);w.Write(pos.x);w.Write(pos.y);});
        }
        void ReadPoint(Member sender,BinaryReader r)
        {
            if(!Host){byte id=r.ReadByte();if(!People.TryGetValue(id,out sender))return;}
            var map=r.ReadByte();var point=new Vector2(r.Real(),r.Real());r.End();
            if(Host && (!sender.Signals.Allow(Now,4,3)||sender.Map!=map||(sender.Pos-point).sqrMagnitude>1225))return;
            Point(sender,map,point);
        }
        void Point(Member who,byte map,Vector2 pos)
        {
            if(Host)Cast(Op.Flag,w=>{w.Write(who.Id);w.Write(map);w.Write(pos.x);w.Write(pos.y);});
            Marker=pos;MarkerMap=map;MarkerId=who.Id;markerCave=who.Cave;MarkerUntil=Now+12;
            Note((Loc.English?$"{who.Name} marked {Scenes.Name(map)}  ({Mathf.FloorToInt(pos.x)}, {Mathf.FloorToInt(pos.y)})":$"{who.Name} 标记了{Scenes.Name(map)}  ({Mathf.FloorToInt(pos.x)}, {Mathf.FloorToInt(pos.y)})"));
        }
        internal bool CanGoFarm=>Client&&Online&&Owner?.Ready==true&&CanSave&&!Clock.Planning&&!Clock.Locked&&!Outstanding&&
            !MineParty.IsLevel(Scene)&&(Scene!=Scenes.Farm||Owner.InFarm);
        internal void GoFarm()
        {
            if(!CanGoFarm){Note(Loc.T("请先离开矿层，结束对话或交易，再返回农场。","Leave the mine and finish dialogue or trades before returning."));return;}
            if(!Owner.InFarm){
                Panel.Hide();EventHandler.CallTransitionEvent(Scenes.Keys[Scenes.Farm],Vector3.zero);return;
            }
            var pos=Owner.Pos;
            if(Now-Owner.LastPose>2 || pos.x < -100 || pos.x>110 || pos.y< -120 || pos.y>90){Note(Loc.T("房主位置尚未同步。","Host location pending."));return;}
            Panel.Hide();
            if(Scene==Scenes.Farm)EventHandler.CallMoveToPosition(new Vector3(pos.x,pos.y,0));
            else EventHandler.CallTransitionEvent(Scenes.Keys[Scenes.Farm],new Vector3(pos.x,pos.y,0));
        }
        internal void SetRest(bool value)
        {
            if(!Online)return;
            Self.Rest=value;
            if(Host)BroadcastRoster();else Send(Op.Rest,w=>w.Write(value));
            Note(value?Loc.T("已准备睡觉。全员准备后开始结算，开始前可取消。","Ready to sleep. Cancel before everyone starts the night."):Loc.T("已取消睡觉准备。","No longer ready for bed."));
        }
        internal bool TrySleep(SleepType type)
        {
            if(!Online)return true;
            if(type!=SleepType.NormalSleep||Clock.PassingNight)return true;
            if(Host&&People.Count<=1)return true;
            if(!Clock.Planning)SetRest(true);
            return false;
        }
        internal void Stop(string reason,bool returnToMenu,bool saved=false)
        {
            var wire=Net;if(wire==null)return;
            Mine.ClearKit();
            bool visitor=Client && Profiles.InVisit;
            bool ready=visitor&&Profiles.Entered&&!Profiles.Returning;
            bool pendingExit=ready&&Outstanding;
            if(ready&&!saved&&!pendingExit)saved=Profiles.Checkpoint(false,leaving:true);
            bool delayed=ready&&!saved&&!pendingExit&&returnToMenu&&!quitting&&!InMenu;
            if(delayed){
                leavingReason=reason;leaveUntil=Now+10;leaveTry=Now+.15;
                reason+=Loc.T(" 已离房，正在本地保存角色进度。"," Left room. Saving your character locally.");
            }
            if(Host)Cast(Op.Leave,w=>w.Text(reason==Loc.T("已关闭房间。","Room closed.")?Loc.T("房主关闭了房间。","The host closed the room."):reason,100));
            else if(remote!=null)Send(Op.Leave);
            EndProofs();Net=null;
            try{wire.Dispose();}catch(Exception e){Entry.Warn(Loc.T("关闭网络","Close network"),e);}
            if(!quitting)Application.runInBackground=oldBackground;
            if(ready&&!delayed)reason=FinalizeGuest(reason,saved);
            foreach(var p in People.Values)p.Drop();
            grants.Clear();DefaultAccess=Rights.Default;People.Clear();pending.Clear();closing.Clear();remote=null;Self=null;
            joinSlot=null;admitted=announced=readySent=false;
            Farm.Clear();Clock.Clear();Village.Clear();World.Clear();Mine.Reset();Bonds.Reset();Journal.Clear();Board.Close();Gifts.Clear();Looks.Clear();
            MarkerUntil=0;Status=Loc.T("未联机","Offline");
            if(visitor && !quitting){
                if(returnToMenu&&!delayed){willReturn=true;returnAt=Now+.25;backTry=0;}
            }else if(!Profiles.InVisit)Profiles.Reset();
            Panel.Offline();ClearChat();Note(reason,8);
            Entry.Info(Loc.T("网络会话结束。","Session ended."));
        }
        internal void Shutdown(){quitting=true;try{if(Finishing)DelayedDeparture();if(Traveler.Mirroring&&Profiles.Entered&&!Profiles.Returning&&Profiles.Checkpoint(false,leaving:true))Profiles.SyncHome();if(Active)Stop(Loc.T("已退出游戏。","Game closed."),false);}catch(Exception e){Entry.Warn(Loc.T("离开联机","Leaving multiplayer"),e);}}
    }
}
