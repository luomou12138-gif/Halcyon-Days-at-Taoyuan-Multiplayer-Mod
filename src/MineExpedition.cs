using Loc=TogetherNotice.LocalText;
using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using X.Map;
using X.PlayerInfo;

namespace TaoyuanTogether
{
    internal sealed partial class MineParty
    {
        const byte Entrance=38;
        enum Invite:byte { Offer,Answer,Check,Confirm,Launch,Clear,WaitAtFarm,StandDown }
        // Readiness belongs to this connection. A dropped player must sit out
        // the rest of this expedition, even after a new connection gets its slot.
        internal enum Answer:byte { Waiting,Yes,No,Guide,Access,Busy,Fire,NotHere }
        readonly Dictionary<Member,Answer> requests=new();
        readonly HashSet<Member> confirmations=new();
        readonly HashSet<string> expeditionKeys=new(StringComparer.Ordinal);
        byte expeditionMap,teamCount;
        int requestId;
        bool checking,inTransit,returnToFarm;
        readonly HashSet<string> sittingOut=new(StringComparer.Ordinal);
        internal bool WaitingAtFarm{get;private set;}
        double offerUntil,commitAfter,teamCheck;
        Kit teamKit;
        internal byte OfferedFloor{get;private set;}
        internal Answer MyReply{get;private set;}
        internal bool HasInvite=>OfferedFloor!=0;
        internal bool Confirming=>checking;
        internal int SecondsLeft=>Math.Max(0,(int)Math.Ceiling(offerUntil-Session.Now));
        internal bool CanInvite=>room.Host&&room.Scene==Entrance&&expeditionMap==0;
        internal bool InTrip=>expeditionMap!=0&&room.Scene==expeditionMap;
        internal int PartySize=>teamCount;
        internal int Accepts=>requests.Count(x=>x.Value==Answer.Yes);
        internal Answer ReplyOf(Member m)=>requests.TryGetValue(m,out var status)?status:Answer.NotHere;
        internal bool Guided{
            get{
                var timeline=X.Timeline.TimelineManager.Instance;
                return timeline&&timeline.finishTimelineID!=null&&timeline.finishTimelineID.Contains(115);
            }
        }
        static string Explain(Answer a)=>a switch{
            Answer.Guide=>Loc.T("请先到矿山找盛武强，再完成矿口的楚有风引导。","Meet Sheng Wuqiang, then finish Chu Youfeng's mine entrance tutorial."),
            Answer.Access=>Loc.T("请房主先开放共同采矿权限。","Ask the host for mining permission."),
            Answer.Fire=>Loc.T("进入火之洞需要房主开放结局权限。","The Fire Cave requires ending permission."),
            _=>Loc.T("先结束对话、交易或转场，回到安全地点再集合。","Finish any dialogue, trade or travel, then join from a safe area.")
        };
        internal Answer CheckInvite(byte map){
            if(!IsLevel(map)||!room.Online||room.Self==null||room.Clock.Planning||room.Clock.Locked||
                !room.CanSave||room.Outstanding||room.Self.Rest||!room.Player||room.Player.isHurting||IsLevel(room.Scene))return Answer.Busy;
            if(!Guided)return Answer.Guide;
            if(!room.Self.Can(Rights.Mine))return Answer.Access;
            if(map==37&&!room.Self.Can(Rights.Ending))return Answer.Fire;
            var health=PlayerAttributes.Instance;
            return health&&!health.isDead&&health.currentHpValue>0?Answer.Yes:Answer.Busy;
        }
        MineEntrance_DoorController entranceDoors;
        internal bool DoorAvailable(byte map){
            if(!CanInvite||!IsLevel(map)||!Guided||map-33>OwnerStage())return false;
            if(!entranceDoors)entranceDoors=UnityEngine.Object.FindObjectOfType<MineEntrance_DoorController>();
            var doors=entranceDoors;
            int i=map-33;
            if(!doors||doors.lockObjs==null||doors.lockObjs.Length<=i||!doors.lockObjs[i]||doors.lockObjs[i].activeInHierarchy)return false;
            foreach(var p in room.People.Values)if(p.Ready&&p.Map==map)return false;
            return strength[i]==0;
        }
        internal string InviteHint=>Explain(CheckInvite(OfferedFloor));
        internal Kit Preview=>ReadKit();
        bool OnTeam(Member p,int map)=>!room.Host||map!=expeditionMap||p==room.Self||p.Key!=null&&expeditionKeys.Contains(p.Key);
        static void Head(BinaryWriter w,Invite op,int id,byte map){w.Write((byte)op);w.Write(id);w.Write(map);}
        void Tell(Member p,Invite op,byte map){
            room.SendTo(p,Op.Expedition,w=>{
                Head(w,op,requestId,map);
                if(op==Invite.Launch){
                    w.Write(teamCount);w.Write(teamKit.Weapon);w.Write(teamKit.Armor);w.Write(seeds[map-33]);
                }
            });
        }
        void Reply(Invite op,Answer answer){
            room.Send(Op.Expedition,w=>{Head(w,op,requestId,OfferedFloor);w.Write((byte)answer);});
        }
        void CloseOffer(){
            checking=false;OfferedFloor=0;MyReply=Answer.Waiting;offerUntil=commitAfter=0;
            requests.Clear();confirmations.Clear();
        }
        internal void CancelInvite(){
            if(room.Host&&HasInvite)foreach(var m in requests.Keys)
                if(Current(m))Tell(m,Invite.Clear,OfferedFloor);
            CloseOffer();
        }
        void ResetTrip(){
            ClearKit();CloseOffer();expeditionKeys.Clear();
            inTransit=WaitingAtFarm=returnToFarm=false;sittingOut.Clear();expeditionMap=teamCount=0;requestId=0;teamKit=default;teamCheck=0;
        }
        bool Current(Member m)=>m.Ready&&room.People.TryGetValue(m.Id,out var now)&&now==m;
        internal bool InviteTeam(byte map){
            if(HasInvite||!DoorAvailable(map))return false;
            var check=CheckInvite(map);
            if(check!=Answer.Yes){room.Note(Explain(check));return false;}
            requestId=Roll();OfferedFloor=map;offerUntil=Session.Now+60;
            foreach(var m in room.People.Values){
                if(m==room.Self||!m.Ready)continue;
                if(!m.Can(Rights.Mine)){requests[m]=Answer.Access;continue;}
                if(map==37&&!m.Can(Rights.Ending)){requests[m]=Answer.Fire;continue;}
                requests[m]=Answer.Waiting;Tell(m,Invite.Offer,map);
            }
            if(!requests.Values.Contains(Answer.Waiting)){
                CloseOffer();room.Note(Loc.T("没有可邀请的在线访客，请检查采矿和结局权限。","No eligible guests. Check mining and ending permissions."),5);return false;
            }
            return true;
        }
        internal void AnswerInvite(bool yes){
            if(!room.Client||!HasInvite||checking)return;
            var a=yes?CheckInvite(OfferedFloor):Answer.No;
            if(yes&&a!=Answer.Yes)room.Note(Explain(a),6);
            MyReply=a;Reply(Invite.Answer,a);
            if(!yes){CloseOffer();room.Panel.Hide();}
            else if(a==Answer.Yes)room.Note(Loc.T("已准备好，出发前请留在安全地点。","Ready. Stay in a safe area until departure."));
        }
        internal void DepartTeam(){
            if(!room.Host||!HasInvite||checking||Accepts<1)return;
            if(!DoorAvailable(OfferedFloor)||CheckInvite(OfferedFloor)!=Answer.Yes){CancelInvite();return;}
            checking=true;offerUntil=Session.Now+9;confirmations.Clear();
            foreach(var m in requests.Keys)if(Current(m))Tell(m,requests[m]==Answer.Yes?Invite.Check:Invite.Clear,OfferedFloor);
        }
        bool Approved(Member m,byte map)=>Current(m)&&m.Can(Rights.Mine)&&(map!=37||m.Can(Rights.Ending))&&!m.Rest&&!IsLevel(m.Map);
        void LaunchTeam(){
            var map=OfferedFloor;
            if(!checking||!DoorAvailable(map)||CheckInvite(map)!=Answer.Yes||confirmations.Count==0||
                confirmations.Any(m=>!Approved(m,map))){CancelInvite();return;}
            teamKit=ReadKit();teamCount=(byte)(confirmations.Count+1);
            strength[map-33]=teamCount;
            expeditionKeys.Clear();
            foreach(var m in confirmations){
                expeditionKeys.Add(m.Key);
                Tell(m,Invite.Launch,map);
            }
            CloseOffer();TravelToMine(map);
        }
        void TravelToMine(byte map){
            expeditionMap=map;inTransit=true;teamCheck=Session.Now+24;
            room.Panel.Hide();
            // The five native entrance Teleports all use (0,0,0). Room generation,
            // transition locks, key cleanup and scene saves stay on their native path.
            EventHandler.CallTransitionEvent(Scenes.Keys[map],Vector3.zero);
        }
        internal void Departed(Member p){
            if(room.Host&&expeditionMap!=0&&!string.IsNullOrEmpty(p?.Key)&&expeditionKeys.Remove(p.Key))
                sittingOut.Add(p.Key);
        }
        void WelcomeBack(Member p){
            if(room.Host&&expeditionMap!=0&&sittingOut.Contains(p.Key))
                Tell(p,Invite.WaitAtFarm,expeditionMap);
        }
        internal bool CheckTravel(string scene){
            if(!room.Client||!room.Online||!WaitingAtFarm||!IsLevel(Scenes.Id(scene)))return true;
            room.Note(Loc.T("这趟探险还没结束。请等房主下次在矿口组队。","This run is still active. Wait for the next mine invitation."),5);return false;
        }
        void TripTick(){
            if(returnToFarm&&room.Client&&room.CanSave&&!room.Outstanding){
                returnToFarm=false;
                if(room.Scene!=Scenes.Farm){
                    room.Panel.Hide();
                    EventHandler.CallTransitionEvent(Scenes.Keys[Scenes.Farm],Vector3.zero);
                    return;
                }
            }
            if(expeditionMap!=0){
                if(room.Scene==expeditionMap){
                    inTransit=false;
                    if(room.Free&&room.Self.Cave.Valid){
                        if(room.Client&&room.Self.Can(Rights.Mine)&&(expeditionMap!=37||room.Self.Can(Rights.Ending))&&loan==default&&teamKit!=default&&CanAssist(room.Self,room.Self.Cave))EquipLoan(teamKit);
                    }
                    if(room.Client&&(!room.Self.Can(Rights.Mine)||expeditionMap==37&&!room.Self.Can(Rights.Ending)))ClearKit();
                }else if(!inTransit||Session.Now>teamCheck){
                    if(room.Host){
                        foreach(var p in room.People.Values)if(p!=room.Self&&p.Ready&&(OnTeam(p,expeditionMap)||sittingOut.Contains(p.Key)))Tell(p,Invite.StandDown,expeditionMap);
                    }
                    ResetTrip();
                }
            }
            if(!HasInvite)return;
            if(Session.Now>=offerUntil){
                CancelInvite();room.Note(Loc.T("本次下矿邀请已结束，未传送。","Mine invitation expired. No travel."));return;
            }
            if(!room.Host)return;
            if(room.Scene!=Entrance||room.Clock.Planning){CancelInvite();return;}
            bool pending=false,changed=false;
            foreach(var pair in requests){
                if(pair.Value is not (Answer.Waiting or Answer.Yes))continue;
                if(!Approved(pair.Key,OfferedFloor)){changed=true;break;}
                if(pair.Value==Answer.Waiting)pending=true;
            }
            if(changed){
                foreach(var m in requests.Keys.ToArray())if(!Approved(m,OfferedFloor)){
                    if(Current(m))Tell(m,Invite.Clear,OfferedFloor);
                    requests[m]=Answer.NotHere;confirmations.Remove(m);
                }
                return;
            }
            if(checking){
                if(Accepts==0)CancelInvite();
                else if(confirmations.Count==Accepts)LaunchTeam();
            }else if(!pending&&Accepts>0){
                if(commitAfter==0)commitAfter=Session.Now+.75;
                else if(Session.Now>=commitAfter)DepartTeam();
            }else commitAfter=0;
        }
        internal void ReadTrip(Member from,BinaryReader r){
            var op=(Invite)r.ReadByte();int id=r.Int(1,int.MaxValue);byte map=r.ReadByte();
            Packet.Require(IsLevel(map));
            if(room.Host){
                Packet.Require(op is Invite.Answer or Invite.Confirm);
                var a=(Answer)r.ReadByte();r.End();
                if(from==null||!from.TripRate.Allow(Session.Now,8,2)||id!=requestId||a>Answer.NotHere)return;
                if(OfferedFloor!=map||!requests.ContainsKey(from)||!Approved(from,map))return;
                if(op==Invite.Answer&&!checking){requests[from]=a;return;}
                if(op==Invite.Confirm&&checking&&requests[from]==Answer.Yes){
                    if(a==Answer.Yes)confirmations.Add(from);
                    else{requests[from]=a;confirmations.Remove(from);Tell(from,Invite.Clear,map);}
                }
                return;
            }
            if(op==Invite.WaitAtFarm){
                r.End();ResetTrip();requestId=id;WaitingAtFarm=returnToFarm=true;
                room.Note(Loc.T("已返回农场。本趟矿队仍在探险，请等下一次邀请。","Back at the farm. This party is still exploring. Join the next run."),8);
                return;
            }
            if(op==Invite.Offer){
                r.End();if(InTrip||inTransit)return;
                CloseOffer();WaitingAtFarm=false;requestId=id;OfferedFloor=map;offerUntil=Session.Now+60;
                var a=CheckInvite(map);
                if(a==Answer.Guide||a==Answer.Access||a==Answer.Fire){
                    MyReply=a;Reply(Invite.Answer,a);room.Note(Explain(a),9);
                }else room.Note(Loc.T("房主邀请你下矿。按 F2 查看队伍，确认后会传送。","Mine party invitation. F2 to review and accept travel."),9);
                return;
            }
            if(id!=requestId)return;
            if(op==Invite.StandDown){
                r.End();
                bool back=map==expeditionMap&&room.Scene==map;
                ResetTrip();returnToFarm=back;
                if(back)room.Note(Loc.T("房主已离洞，队伍解散，安全后返回农场。","The host left. Returning to the farm when safe."),5);
                return;
            }
            if(map!=OfferedFloor)return;
            if(op==Invite.Clear){r.End();CloseOffer();return;}
            if(op==Invite.Check){
                r.End();if(MyReply!=Answer.Yes)return;
                var a=CheckInvite(map);
                if(a==Answer.Yes&&!Profiles.Checkpoint(false))a=Answer.Busy;
                checking=a==Answer.Yes;Reply(Invite.Confirm,a);
                if(a!=Answer.Yes){CloseOffer();room.Note(Explain(a));}
                return;
            }
            Packet.Require(op==Invite.Launch);
            byte count=r.ReadByte();var kit=new Kit(r.Int(0,300000),r.Int(0,300000));int seed=r.Int(1,int.MaxValue);r.End();
            if(count is <2 or >4||!ValidKit(kit)||MyReply!=Answer.Yes||seed!=seeds[map-33]||
                !checking||CheckInvite(map)!=Answer.Yes){
                CloseOffer();room.Note(Loc.T("集合条件有变，已留在原地。","Conditions changed. You have not moved."));return;
            }
            teamKit=kit;teamCount=count;strength[map-33]=teamCount;
            CloseOffer();TravelToMine(map);
        }
    }
}
