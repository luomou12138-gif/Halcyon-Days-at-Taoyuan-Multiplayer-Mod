using Loc=TogetherNotice.LocalText;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace TaoyuanTogether
{
    internal sealed partial class Session
    {
        readonly ILicense license=new SteamLicense();
        internal ulong Account{get;private set;}
        double nextAccount,nextMirrorCheck;
        ulong mirrorAccount;
        bool mirrorBlocked;
        internal void BeginMirror(ulong user){
            mirrorAccount=user;mirrorBlocked=false;nextMirrorCheck=Now+6;
        }
        bool CheckMirror(){
            if(!Traveler.Mirroring||!Profiles.InVisit||Profiles.Returning)return true;
            if(Profiles.LoadError)mirrorBlocked=true;
            if(!mirrorBlocked&&Now>=nextMirrorCheck){
                nextMirrorCheck=Now+10;
                try{mirrorBlocked=license.Account(false)!=mirrorAccount;}
                catch(Exception e){Entry.Warn(Loc.T("镜像账号状态已变化","Mirror account changed"),e);Panel.LicenseNotice(e,true);mirrorBlocked=true;}
            }
            if(!mirrorBlocked)return true;
            if(!InMenu&&Player&&Player.currentGameState!=MainGameState.Transition&&
                X.Transition.TransitionManager.Instance&&!X.Transition.TransitionManager.Instance.isFade){
                if(!Profiles.LoadError&&Profiles.Entered)Profiles.Checkpoint(false,leaving:true);
                Panel.Hide();Profiles.Returning=true;
                Note(Profiles.LoadError?Loc.T("镜像载入核对失败，已保留原存档。","Mirror check failed. Original save kept."):Loc.T("账号或许可状态已变化，镜像已暂停。请用原账号重新验证。","Account or license changed. Verify again with the original account."),12);
                EventHandler.CallBackToMenuEvent();
            }
            return false;
        }
        internal bool MirrorBlocked=>mirrorBlocked&&Traveler.Mirroring;
        sealed class Proof
        {
            internal Link Link;
            internal ulong Peer;
            internal uint Handle;
            internal byte[] Ticket;
            internal bool Sent,Began,Valid,Confirmed,Finished;
            internal Member Visitor;
        }
        readonly Dictionary<Link,Proof> proofs=new();
        internal ulong MirrorAccount(){
            ulong user=license.Account(false);
            Profiles.SelectIdentity(user,false);
            return user;
        }
        void RequireLicense(){
            if(Active||Profiles.InVisit)throw new InvalidOperationException(Loc.T("请先退出本次游玩。","Exit the current game first."));
            var id=license.Account(true);
            if(!SteamLicense.Individual(id))throw new InvalidOperationException(Loc.T("需要有效的 Steam 账号。","A valid Steam account is required."));
            license.Listen();
            Account=id;nextAccount=Now+8;
        }
        void ReleaseProof(Link link){
            if(!proofs.Remove(link,out var auth))return;
            try{if(auth.Began)license.End(auth.Peer);}catch(Exception e){Entry.Warn(Loc.T("结束 Steam 验证","End Steam verification"),e);}
            try{if(auth.Handle!=0)license.Cancel(auth.Handle);}catch(Exception e){Entry.Warn(Loc.T("撤回 Steam 票据","Cancel Steam ticket"),e);}
            if(auth.Ticket!=null)CryptographicOperations.ZeroMemory(auth.Ticket);
        }
        void EndProofs(){
            foreach(var link in proofs.Keys.ToArray())ReleaseProof(link);
            Account=0;nextAccount=0;
            license.Dispose();
        }
        void FailProof(Link link,string reason){
            if(Host)Reject(link,reason);
            else if(Client)Stop(reason,true);
        }
        void Challenge(Link link,ulong peer,Member visitor){
            if(peer==Account||!SteamLicense.Individual(peer)||link.PeerId!=0&&link.PeerId!=peer||
               Client&&Net.Invite.IsSteam&&Net.Invite.Steam!=peer||proofs.ContainsKey(link)||proofs.Values.Any(v=>v.Peer==peer)){
                FailProof(link,Loc.T("请使用不同且已验证的 Steam 账号，每个账号只能加入一次。","Use different verified Steam accounts. One seat per account."));return;
            }
            var state=new Proof{Link=link,Peer=peer,Visitor=visitor};
            proofs.Add(link,state);
            if(Host)SendTo(visitor,Op.Challenge,w=>w.Write(Account));
            else Status=Loc.T("正在验证双方的 Steam 许可","Checking both Steam licenses");
            state.Handle=license.Issue(peer,out state.Ticket);
            if(state.Handle==0||state.Ticket==null||state.Ticket.Length<1||state.Ticket.Length>SteamLicense.MaxTicket)
                FailProof(link,Loc.T("Steam 未签发有效票据，请检查账号和游戏许可。","No Steam ticket. Check account and license."));
        }
        bool Certified(Link link)=>link!=null&&proofs.TryGetValue(link,out var proof)&&proof.Finished;
        void ProofPacket(Link link,Op op,BinaryReader r){
            if(op==Op.Challenge&&Client){
                ulong id=r.ReadUInt64();r.End();Challenge(link,id,null);return;
            }
            if(!proofs.TryGetValue(link,out var proof)||proof.Finished)throw new InvalidDataException();
            if(op==Op.Ticket&&!proof.Began){
                int n=r.ReadUInt16();Packet.Require(n>0&&n<=SteamLicense.MaxTicket);
                var bytes=r.Exact(n);r.End();
                try{proof.Began=license.Begin(proof.Peer,bytes);}
                finally{CryptographicOperations.ZeroMemory(bytes);}
                if(!proof.Began)FailProof(link,Loc.T("对方的 Steam 票据未通过验证。","Other player's Steam ticket failed verification."));
                return;
            }
            if(op==Op.Verified&&Host&&proof.Sent&&!proof.Confirmed){
                var key=new Guid(r.Exact(16));Packet.Require(key!=Guid.Empty);
                proof.Visitor.Key=key.ToString("N");proof.Visitor.Name=r.Text(16);r.End();
                proof.Confirmed=true;FinishProof(proof);return;
            }
            throw new InvalidDataException();
        }
        void FinishProof(Proof proof){
            if(!proof.Valid||!proof.Sent||proof.Finished)return;
            if(Client){
                Profiles.SelectIdentity(Account,true);
                Send(Op.Verified,w=>{w.Write(Guid.ParseExact(Profiles.LocalKey(),"N").ToByteArray());w.Text(joinSlot.Name,16);});
                proof.Finished=true;Status=Loc.T("双方已验证，正在等房主确认","Verified. Waiting for host.");return;
            }
            if(!proof.Confirmed)return;
            var m=proof.Visitor;
            try{m.Key=Profiles.BindGuest(proof.Peer,m.Key);}
            catch(Exception e){FailProof(proof.Link,e is InvalidOperationException?e.Message:Loc.T("无法保存访客身份，请房主检查同游数据。","Cannot save guest ID. Host should check mod data."));return;}
            proof.Finished=true;AcceptGuest(m);
        }
        void CheckProofs(){
            try{
                if(Now>=nextAccount){
                    nextAccount=Now+8;
                    if(license.Account(true)!=Account){Stop(Loc.T("Steam 账号已改变，请重新验证后加入。","Steam account changed. Verify again."),true);return;}
                }
                for(int k=0;k<32&&Active&&license.Poll(out var e);k++){
                    Proof state=null;
                    foreach(var p in proofs.Values){
                        if(e.Issued?p.Handle!=0&&p.Handle==e.Id:p.Began&&p.Peer==e.Id){state=p;break;}
                    }
                    if(state==null)continue; // Other game features can use the same callback queue.
                    if(e.Issued){
                        if(e.Result!=1){FailProof(state.Link,Loc.T("Steam 无法签发本次入房票据。","Steam could not issue a ticket."));continue;}
                        if(state.Sent)continue;
                        var packet=Packet.Make(Op.Ticket,w=>{w.Write((ushort)state.Ticket.Length);w.Write(state.Ticket);});
                        CryptographicOperations.ZeroMemory(state.Ticket);state.Ticket=null;
                        state.Sent=true;SendData(state.Link,packet,true);
                    }else{
                        if(e.Result!=0){
                            FailProof(state.Link,e.Result==2?Loc.T("对方没有本作的有效 Steam 许可。","Other player has no valid Steam license."):Loc.T("对方的 Steam 验证失效，已终止本次联机。","Steam verification expired. Session ended."));continue;
                        }
                        state.Valid=true;
                    }
                    FinishProof(state);
                }
            }catch(Exception e){
                Entry.Warn(Loc.T("Steam 授权检查未通过","Steam license check failed"),e);
                bool afterReturn=Profiles.InVisit;
                if(Active)Stop(e is InvalidOperationException?Short(e):Loc.T("无法验证 Steam 许可，联机已结束。","Could not verify Steam license. Session ended."),true);
                Panel.LicenseNotice(e,afterReturn);
            }
        }
    }
}
