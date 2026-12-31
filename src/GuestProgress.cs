using Loc=TogetherNotice.LocalText;
using System;
using System.IO;
using UnityEngine;
using X.Inventory;
using X.Skill;
using X.Timeline;

namespace TaoyuanTogether
{
    // One compact summary on join. Refresh is explicit, private to the host and
    // rate-limited. No inventory contents, relationships, slot names or local paths.
    internal readonly record struct ProgressCard(bool Imported,int Skills,int Total,int Recipes,int Chapters,int Known,int Bag){
        internal static void Write(BinaryWriter w){
            var skills=SkillManager.Instance;
            var inv=InventoryManager.Instance;
            int count=0,recipes=0;long total=0;
            var flags=skills?.skillIsLearn;
            var exp=skills?.totalEXP;
            var foods=inv?.cookingDataList_SO?.cookingDetailsList;
            if(flags!=null)for(int i=0;i<flags.Length;i++)if(flags[i])count++;
            if(exp!=null)for(int i=0;i<exp.Length;i++)total+=Math.Max(0,exp[i]);
            if(foods!=null)for(int i=0;i<foods.Count;i++)if(foods[i]?.isLearned==true)recipes++;
            w.Write(Profiles.ImportedRole);
            w.Write(Math.Min(4096,count));w.Write((int)Math.Min(int.MaxValue,total));w.Write(Math.Min(4096,recipes));
            w.Write(Math.Clamp(TimelineManager.Instance?.finishTimelineID?.Count??0,0,100000));
            w.Write(Math.Clamp(inv?.dictionaryItem?.Count??0,0,300000));w.Write(Math.Clamp(inv?.playerBagSize??0,0,512));
        }
        internal static ProgressCard Read(BinaryReader r)=>new(r.ReadBoolean(),r.Int(0,4096),r.Int(0,int.MaxValue),r.Int(0,4096),
            r.Int(0,100000),r.Int(0,300000),r.Int(0,512));
    }
    internal sealed partial class Session
    {
        double lastProgress;
        internal void RequestProgress(Member target){
            if(!Host||target==null||!target.Ready||target==Self||Now<target.ProfileAt+3)return;
            target.ProfileAt=Now;SendTo(target,Op.Progress);
        }
        void ProgressPacket(Member actor,BinaryReader r){
            if(Client){
                r.End();
                if(Now-lastProgress<2||!Online)return;
                lastProgress=Now;Send(Op.Progress,ProgressCard.Write);
            }else{
                if(!actor.Activity.Allow(Now,8,1))return;
                var p=ProgressCard.Read(r);r.End();actor.Card=p;
            }
        }
    }
    internal sealed partial class Panel
    {
        Member viewing;
        bool ProgressPage(){
            var m=viewing;
            if(!room.Host||m==null||!m.Ready||!room.People.TryGetValue(m.Id,out var live)||live!=m){viewing=null;return false;}
            var s=m.Card;
            Text(32,129,378,39,Fit(m.Name+Loc.T(" 的进度","'s progress"),353),21,Jade,false,true);
            if(Button(436,131,132,36,Loc.T("刷新","Refresh"),false,Session.Now>=m.ProfileAt+3))room.RequestProgress(m);
            if(Button(578,131,138,36,Loc.T("返回成员","Party"),true)){viewing=null;return true;}
            Text(32,173,681,30,(s.Imported?Loc.T("导入单机角色","Imported character"):Loc.T("同游新建角色","New co-op character"))+Loc.T("    ·    当前位于 ","    ·    In ")+m.Place,16,Dim);
            void Metric(int i,string label,int n){
                int x=32+i%3*230,y=213+i/3*81;
                Box(x,y,222,73,Tan);Text(x+3,y+3,216,26,label,15,Dim,true);
                Text(x+3,y+27,216,39,n.ToString("N0"),21,Pine,true,true);
            }
            Metric(0,Loc.T("已学技能","Skills"),s.Skills);Metric(1,Loc.T("累计经验","Total XP"),s.Total);Metric(2,Loc.T("已学菜谱","Recipes"),s.Recipes);
            Metric(3,Loc.T("完成剧情片段","Story scenes"),s.Chapters);Metric(4,Loc.T("图鉴记录","Journal entries"),s.Known);Metric(5,Loc.T("背包格数","Bag slots"),s.Bag);
            Text(32,380,677,30,Loc.T("只显示进度概览。队友的存档、物品清单和好感记录留在本机。","Summary only. Saves, item lists and friendships stay on each player's PC."),15,Dim);
            if(Button(32,414,684,34,Loc.T("设置这位访客的权限","Set guest access"),true)){selectedGuest=m;viewing=null;Tab=1;caveHelp=false;PickFocus();}
            return true;
        }
    }
}
