using System;
using X.Mail;
using X.Save;
using Loc=TogetherNotice.LocalText;
using Events=Il2CppSystem.Collections.Generic.List<AfterMailEvent>;
using Letters=Il2CppSystem.Collections.Generic.List<MailDetails>;

namespace TaoyuanTogether
{
    // A native information-only letter, recorded inside each co-op character.
    // Never shares quest letters between roles, gives items or occupies a bag slot.
    internal static class Welcome
    {
        internal const int Letter=782512;
        static double checkAfter;
        static bool complete;
        internal static void Reset(){checkAfter=0;complete=false;}
        static int Index(Letters letters)
        {
            for(int i=0;i<letters.Count;i++)if(letters[i]?.mailID==Letter)return i;
            return -1;
        }
        internal static void Tick()
        {
            if(complete||Session.Now<checkAfter)return;
            checkAfter=Session.Now+.5;
            var room=Session.I;
            if(room==null||!room.CanSave||room.Finishing||Profiles.Returning||
               Profiles.InVisit&&!Traveler.InUse||!Profiles.InVisit&&room.Client)return;
            var sv=SaveLoadManager.Instance;
            if(!sv||sv.jsonFolder!=(Profiles.InVisit?Profiles.VisitorFolder:Profiles.Farms))return;
            var mm=MailManager.Instance;
            if(!mm||!mm.mailDataList_SO||mm.mailHasSent==null||mm.receivedMailList==null)return;
            try{
                if(!mm.mailHasSent.Contains(Letter)){
                    if(Index(mm.receivedMailList)<0){
                        var mail=new MailDetails();
                        mail.CloneMail(mm.mailDataList_SO.GetMail(1001));
                        mail.mailID=Letter;mail.retentionDays=999;mail.daysDelay=0;
                        mail.mailEvents=new Events();
                        mm.receivedMailList.Add(mail);
                    }
                    mm.mailHasSent.Add(Letter);
                    if(Traveler.Mirroring)Traveler.SaveSoon();
                    else if(Traveler.InUse)room.SaveSoon(.5);
                    room.Note(Traveler.LocationHelp,7);
                }
                complete=true;
            }catch(Exception ex){checkAfter=Session.Now+8;Entry.Warn("Guest chest note",ex);}
        }
        internal static string Body(bool guest)
        {
            string text=Loc.T("家门口，农具架右边的绿地上，<br>有一只访客箱。走近按 G 存取。<br>大家共用一只箱，各有五十格，<br>只看得到自己存的东西。<br>在自己家里也可按 F5 开箱。",
                "Find the guest chest on the grass<br>just right of the tool rack at home.<br>Press G nearby. Everyone sees the chest,<br>but each has 50 private slots.<br>F5 also works inside your farmhouse.");
            if(guest)text+=Loc.T("<br>做客和离线镜像共用这份收纳。","<br>Shared with your offline mirror.");
            return text;
        }
        internal static void CopyMail(GameSaveData target,GameSaveData source)
        {
            var a=target.mailHasSent;var b=source.mailHasSent;
            var inbox=target.receivedMailList;var previous=source.receivedMailList;
            if(a==null||b==null||inbox==null||previous==null||!b.Contains(Letter))return;
            int old=Index(inbox),next=Index(previous);
            if(old>=0)inbox.RemoveAt(old);
            if(!a.Contains(Letter))a.Add(Letter);
            if(next>=0)inbox.Add(previous[next]);
        }
    }
    internal static partial class Hooks
    {
        static void WelcomeTitle(MailPanelButton __instance,MailDetails __0){
            if(__0?.mailID==Welcome.Letter&&__instance&&__instance.nameText)
                __instance.nameText.text=Loc.T("同游 · 访客箱","Guest chest");
        }
        static void WelcomePage(MailPanel __instance,MailDetails __0){
            if(__0?.mailID!=Welcome.Letter||!__instance||!__instance.mailText)return;
            var label=__instance.mailText;
            string rotate=(label.text??"").StartsWith("<rotate=90>",StringComparison.Ordinal)?"<rotate=90>":"";
            label.text=rotate+Welcome.Body(Profiles.InVisit);
        }
    }
}
