using Loc=TogetherNotice.LocalText;
using System;
using System.IO;
using UnityEngine;

namespace TaoyuanTogether
{
    internal sealed partial class Session
    {
        double leaveUntil,leaveTry;
        string leavingReason;
        internal bool Finishing=>leavingReason!=null;
        // Never persist provisional predicted work, an unresolved world debit, or
        // a half-finished night just because the transport is going away.
        internal bool Outstanding=>Farm.Pending>0||Farm.Finalizing||World.Busy||Mine.Busy||
            Clock.Locked||Clock.HoldSummary||Scene==40||Gifts.Staging!=Guid.Empty;
        internal bool LeaveNormally(){
            if(!Client||!Online||!Profiles.Entered)return false;
            if(Outstanding){Note(Loc.T("物品、农事或过夜正在结算。完成后再离开。","Please finish the trade, farm action or night before leaving."));return false;}
            if(!Profiles.Checkpoint(true,leaving:true))return false;
            Stop(Loc.T("已保存访客进度。","Guest progress saved."),true,true);return true;
        }
        string FinalizeGuest(string reason,bool saved){
            // A missed final checkpoint may only export the last confirmed revision.
            // The displayed timestamp is never the time of an unsuccessful attempt.
            if(Profiles.InVisit&&Profiles.Entered){
                if(!saved)reason+=Loc.T(" 未能保存最后的操作，仅保留上次成功记录（"," Last action not saved. Last good save (")+Profiles.LastSaved+"）。";
                if(!string.IsNullOrEmpty(Traveler.LastFingerprint)&&!Profiles.LoadError){
                    Profiles.SyncHome();Traveler.MirrorCopy();
                    reason+=" "+Profiles.HomeResult;
                }
            }
            return reason;
        }
        void DelayedDeparture(){
            if(!Finishing)return;
            if(!Profiles.InVisit||Profiles.Returning||InMenu){leavingReason=null;return;}
            if(Now<leaveTry&&!quitting)return;
            leaveTry=Now+.45;
            bool complete=Profiles.Checkpoint(false,leaving:true);
            if(!complete&&Now<leaveUntil&&!quitting)return;
            string reason=leavingReason;leavingReason=null;
            Note(FinalizeGuest(reason,complete),14);
            if(!quitting){willReturn=true;returnAt=Now+.2;backTry=0;}
        }
        internal bool OnBackToMenu(){
            if(fromGame||Profiles.Returning)return true;
            if(Finishing){Note(Loc.T("正在保存离房前的角色进度。","Saving your guest before you leave."));return false;}
            if(Profiles.InVisit&&Profiles.Entered){
                if(Outstanding||!Profiles.Checkpoint(true,leaving:true)){
                    Note(Loc.T("当前操作尚未安全保存。请等结算结束后再返回标题。","Still saving. Wait before returning to the title."),7);return false;
                }
                if(Traveler.Mirroring){Profiles.SyncHome();Note(Profiles.HomeResult,10);}
                if(Active)Stop(Loc.T("已保存并退出联机。","Saved and left multiplayer."),false,true);
            }else if(Active)Stop(Loc.T("已退出联机。","Left multiplayer."),false);
            if(Profiles.InVisit)Profiles.Returning=true;
            return true;
        }
    }
}
