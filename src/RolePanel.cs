using Loc=TogetherNotice.LocalText;
using System;
using UnityEngine;

namespace TaoyuanTogether
{
    internal sealed partial class Panel
    {
        bool importMode;
        Profiles.Slot chosenRole;
        string[] singleNames=Array.Empty<string>();
        int roleIndex;
        double roleConfirmed;
        void ChooseHome(int direction,bool reload=false){
            chosenRole=null;roleConfirmed=0;
            try{
                if(reload){singleNames=Array.Empty<string>();roleIndex=0;singleNames=Profiles.ListOriginals();}
                if(singleNames.Length==0){room.Note(Loc.T("没有找到完整的单机档。请先在原版正常保存，或选择「新建 / 续玩」。","No complete solo save. Save in the original game first or choose New / Resume."));return;}
                roleIndex=(roleIndex+direction+singleNames.Length)%singleNames.Length;
                chosenRole=Profiles.PreviewOriginal(singleNames[roleIndex]);
            }catch(Exception e){Entry.Warn(Loc.T("读取所选单机档","Read selected solo save"),e);room.Note(e is System.IO.InvalidDataException?e.Message:Loc.T("该存档无法读取，请换一个正常的存档。","Cannot read this save. Pick another."));}
        }
        void JoinVisitor(){
            if(room.Active||room.Finishing||string.IsNullOrWhiteSpace(invite))return;
            if(importMode){
                if(chosenRole==null){room.Note(Loc.T("请先选择一个单机档。","Choose a solo save first."));return;}
                if(Session.Now>=roleConfirmed){
                    roleConfirmed=Session.Now+9;
                    room.Note(Loc.T("创建单机角色副本，其他农场的访客箱留在原档。再按一次确认。","Other farms' guest chests stay in the original. Click again to copy."),9);return;
                }
            }
            roleConfirmed=0;
            room.Join(invite,importMode?chosenRole:Profiles.NewVisitor(visitorName.Trim(),visitorStyle,visitorGender));
        }
        void VisitorTitle(){
            Text(32,82,189,38,Loc.T("加入农场","Join a farm"),22,Jade,false,true);
            if(Button(216,84,159,36,Loc.T("新建 / 续玩","New / Resume"),!importMode)){importMode=false;roleConfirmed=0;PickFocus();}
            if(Button(384,84,152,36,Loc.T("导入单机档","Import save"),importMode)){importMode=true;ChooseHome(0,true);PickFocus();}
            if(Button(545,84,170,36,Loc.T("离线访客镜像","Offline guest saves")))ToggleMirrors();
            if(importMode){
                Text(32,130,683,28,Loc.T("首次导入会建立独立同游角色档，原档不动。退房后可在 Steam 单机继续读副本。","Import creates a guest copy. Play that copy in Steam after leaving. Original stays intact."),15,Dim);
                if(Button(32,170,48,46,"‹",false,singleNames.Length>1))ChooseHome(-1);
                Box(82,170,512,46,Tan);
                string count=singleNames.Length==0?"":(roleIndex+1)+" / "+singleNames.Length+"   ";
                Text(90,170,493,46,Fit(count+(chosenRole?.Label??(singleNames.Length==0?Loc.T("未找到可用单机档","No solo saves found"):Loc.T("这份存档无法导入","This save cannot be imported"))),488),16,Pine,true,true);
                if(Button(599,170,48,46,"›",false,singleNames.Length>1))ChooseHome(1);
                if(Button(653,170,62,46,Loc.T("刷新","Refresh")))ChooseHome(0,true);
                string note=singleNames.Length==0?Loc.T("请先在单机正常保存一次，或选「新建 / 续玩」。","Save once in solo play first, or choose New / Resume."):
                    chosenRole==null?Loc.T("请核对版本或换一份存档。原档保留。  ","Check the version or try another save. Original kept.  ")+singleNames[roleIndex]:
                    Loc.T("复制来源  ","Copy from  ")+chosenRole.File;
                Text(32,219,680,24,Fit(note,676),14,Dim);
            }else{
                Text(32,130,680,28,Loc.T("首次从零开始，退房时建立自己的单机档。重返同一农场会续玩原角色。","Start fresh. Leaving creates a solo save. Revisit this farm to resume."),15,Dim);
                Field(32,172,237,44,WriteTo.Visitor,Loc.T("新角色名字，默认游人","Name (default Traveler)"));
                if(Button(281,172,110,44,visitorGender==Gender.Male?Loc.T("男  ›","Male  ›"):visitorGender==Gender.Female?Loc.T("女  ›","Female  ›"):Loc.T("保密  ›","Private  ›")))
                    visitorGender=(Gender)(((int)visitorGender+1)%3);
                if(Button(406,172,43,44,"‹"))visitorStyle=(visitorStyle+11)%12;
                Box(449,172,221,44,Tan);
                Text(449,172,221,44,Loc.T("初始外观  ","Look  ")+(visitorStyle+1)+" / 12",16,Pine,true);
                if(Button(670,172,44,44,"›"))visitorStyle=(visitorStyle+1)%12;
                Text(32,219,683,24,Loc.T("已有角色会自动续玩。访客箱在家门口的农具架右侧，走近按 G。","Existing guests resume automatically. Press G beside the chest right of the tool rack."),14,Dim);
            }
            Text(32,247,245,28,Loc.T("房间码","Room code"),15,Pine,false,true);
            Field(32,277,532,43,WriteTo.Invite,Loc.T("粘贴朋友发来的 TY1 房间码","Paste your friend's TY1 room code"));
            if(Button(574,277,140,43,Loc.T("从剪贴板粘贴","Paste")))Paste(WriteTo.Invite);
            string label=importMode?(Session.Now<roleConfirmed?Loc.T("确认复制并加入","Copy & join"):Loc.T("导入并加入","Import & join")):Loc.T("进入房间","Join room");
            try{var t=Invitation.Parse(invite);if(!t.IsSteam)label+="    ·    "+(t.IsRelay?Loc.T("中继  ","Relay  "):Loc.T("直连  ","Direct  "))+t.Endpoint;}catch{}
            if(Button(32,334,683,46,label,true,!string.IsNullOrWhiteSpace(invite)&&(!importMode||chosenRole!=null)))JoinVisitor();
            Rule(397);Text(32,408,502,40,Loc.T("做房主请先正常读档，在能自由走动时按 F2 开房。","To host, load a save and press F2 when you can walk."),15,Dim);
            if(Button(544,408,171,39,Loc.T("补入房主存档","Add host saves")))Profiles.ImportAndRefresh();
        }
    }
}
