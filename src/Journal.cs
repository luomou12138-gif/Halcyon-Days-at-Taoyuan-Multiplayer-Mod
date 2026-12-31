using Loc=TogetherNotice.LocalText;
using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Collections.Generic;
using X.Quest;

namespace TaoyuanTogether
{
    // No protocol operation takes, completes, or awards a quest. Only the opted-in label,
    // its counters and one eligible item request are shared. Gifts still need both players.
    internal sealed class Journal
    {
        readonly Session room;
        readonly HashSet<int> finished=new();
        readonly HashSet<int> inProgress=new();
        double next;
        bool lastShared;
        internal bool Share;
        internal string Mine="",MyNote="";
        internal Journal(Session room){this.room=room;}
        internal void Clear(){next=0;Share=false;Mine=MyNote="";lastShared=false;finished.Clear();inProgress.Clear();}
        internal bool Finishing(QuestManager q,int id)
        {
            if(!room.Online)return true;
            if(inProgress.Contains(id)||finished.Contains(id))return false;
            var list=q.receivedQuestList;
            if(list==null)return true;
            for(int i=0;i<list.Count;i++)if(list[i]?.questID==id){
                inProgress.Add(id);return true;
            }
            // A scripted ending may also call ActualFinishQuest for quests that are not in the ordinary log.
            return true;
        }
        internal void Finished(int id)
        {
            if(!room.Online || !inProgress.Remove(id))return;
            var q=QuestManager.Instance;
            if(q && q.receivedQuestList!=null){
                for(int i=0;i<q.receivedQuestList.Count;i++)if(q.receivedQuestList[i]?.questID==id)return;
            }
            finished.Add(id);next=0;
            if(room.Client)room.SaveSoon();
        }
        internal void Taken(int id){
            if(!room.Online)return;
            finished.Remove(id);next=0;
            if(room.Client)room.SaveSoon();
        }
        static string Objective(QuestDetails q)
        {
            if(q==null)return "";
            // The authored objective includes where and when to trigger an event.
            // The NPC's live location can be somewhere else entirely.
            string Plain(string input){
                if(string.IsNullOrWhiteSpace(input)||input.StartsWith("No translation"))return "";
                return Packet.Clean(System.Text.RegularExpressions.Regex.Replace(input,"<[^>]{0,80}>","").Replace('\n',' '),104);
            }
            try{
                var task=Plain(q.TargetDescription());
                var finish=Plain(q.FinishText);
                if(task=="")return finish;
                if(finish==""||finish==task||task.Contains(finish))return task;
                return Packet.Clean(task+"   "+finish,136);
            }catch(Exception){return "";}
        }
        string Label(QuestDetails q,out int item,out int missing)
        {
            item=missing=0;
            if(q==null)return "";
            var s=q.QuestName;
            if(string.IsNullOrWhiteSpace(s)||s.StartsWith("No translation"))s=Loc.T("任务 ","Quest ")+q.questID;
            var result=new StringBuilder(Packet.Clean(s,32));
            var now=q.currentAmount;var goal=q.targetAmount;
            var ids=q.targetID;var byClass=q.useSecID;
            int npc=q.targetType is QuestTargetType.NPCTalk or QuestTargetType.Friendship && ids!=null&&ids.Length>0?ids[0]:(int)q.consignor;
            if(npc<0||npc>=28)npc=(int)q.consignor;
            if(npc>=0&&npc<28){
                result.Append(q.targetType==QuestTargetType.NPCTalk?Loc.T("  找 ","  Find "):"  ").Append(room.Bonds.NpcName(npc));
                var place=room.Village.Location(npc);
                if(place!="")result.Append(Loc.T(" · 现处"," · At ")).Append(place);
            }
            if(now!=null && goal!=null)
                for(int i=0;i<Math.Min(3,Math.Min(now.Length,goal.Length));i++)if(goal[i]>0){
                    int have=Math.Clamp(now[i],0,goal[i]);
                    // A secondary ID is a class of items, not a concrete inventory ID.
                    if(q.targetType==QuestTargetType.ItemCollect && ids!=null && i<ids.Length &&
                       (byClass==null || i>=byClass.Length || !byClass[i]) && Parcels.Item(ids[i])!=null){
                        result.Append("  ").Append(Packet.Clean(Parcels.Title(ids[i]),10));
                        if(item==0&&have<goal[i]){item=ids[i];missing=Math.Min(20,goal[i]-have);}
                    }
                    result.Append("  ").Append(have).Append('/').Append(goal[i]);
                }
            if(q.timeLimit>0&&q.timeLimit<9999&&q.endTime!=null&&q.endTime.Year>0&&TimeManager.Instance){
                var nowTime=TimeManager.Instance.GetGameTime_Full;
                int remaining=q.endTime.TotalDays-nowTime.TotalDays;
                if(remaining<=365)
                    result.Append(remaining>0?Loc.T("  余 ","  Due in ")+remaining+Loc.T(" 天"," days"):remaining<0||q.CheckTimeout(nowTime)?Loc.T("  已到期","  Expired"):Loc.T("  今日到期","  Due today"));
            }
            return Packet.Clean(result.ToString(),64);
        }
        public void Tick()
        {
            if(Session.Now<next)return;
            next=Session.Now+1.2;
            var q=QuestManager.Instance;
            if(q==null || q.receivedQuestList==null)return;
            QuestDetails pinned=null;
            for(int i=0;i<q.receivedQuestList.Count;i++)if(q.receivedQuestList[i]?.questID==q.currentPinnedID){pinned=q.receivedQuestList[i];break;}
            Mine=Label(pinned,out int item,out int missing);
            MyNote=Objective(pinned);
            string label=Share?Mine:"",note=Share&&label!=""?MyNote:"";
            if(!Share)item=missing=0;
            var self=room.Self;
            if(label==self.Goal && note==self.GoalNote && item==self.NeededItem && missing==self.NeededCount && lastShared==Share)return;
            self.Goal=label;self.GoalNote=note;self.NeededItem=item;self.NeededCount=missing;lastShared=Share;
            if(room.Host)room.Cast(Op.Goal,w=>Write(w,self,true));
            else room.Send(Op.Goal,w=>Write(w,self,false));
        }
        static void Write(BinaryWriter w,Member owner,bool withId)
        {
            if(withId)w.Write(owner.Id);
            w.Text(owner.Goal,64);w.Text(owner.GoalNote,136);w.Write(owner.NeededItem);w.Write((byte)owner.NeededCount);
        }
        static void ReadGoal(Member owner,BinaryReader r)
        {
            string label=r.Text(64),note=r.Text(136);int item=r.Int(0,300000);int missing=r.ReadByte();r.End();
            Packet.Require((note.Length==0||label.Length>0)&&missing<=20 && (item==0)==(missing==0) && (item==0||label.Length>0));
            if(owner==null)return;
            owner.Goal=label;owner.GoalNote=note;owner.NeededItem=item;owner.NeededCount=missing;
        }
        public void Toggle(){Share=!Share;next=0;Tick();}
        public void Resend(Member newcomer)
        {
            foreach(var m in room.People.Values)if(m!=newcomer && m.Ready && m.Goal!="")
                room.SendTo(newcomer,Op.Goal,w=>Write(w,m,true));
        }
        public void Read(Member sender,BinaryReader r)
        {
            if(room.Host){
                if(!sender.Activity.Allow(Session.Now,8,2))return;
                ReadGoal(sender,r);
                room.Cast(Op.Goal,w=>Write(w,sender,true),sender);
            }else{
                byte id=r.ReadByte();Packet.Require(id<Session.Capacity);
                room.People.TryGetValue(id,out var p);
                ReadGoal(p==room.Self?null:p,r);
            }
        }
        internal static void RebaseDeadlines(TimeManager time,int year,int season,int day)
        {
            var q=QuestManager.Instance;if(!q || q.receivedQuestList==null)return;
            int local=time.GetGameTime_Full.TotalDays;
            for(int i=0;i<q.receivedQuestList.Count;i++){
                var task=q.receivedQuestList[i];
                var end=task?.endTime;
                if(task==null||task.timeLimit<=0||end==null||end.Year<=0)continue;
                int days=Math.Clamp(end.TotalDays-local,0,365);
                end.Year=year;end.Season=season;end.Day=day+days;end.CarryCheck();
            }
        }
    }
}
