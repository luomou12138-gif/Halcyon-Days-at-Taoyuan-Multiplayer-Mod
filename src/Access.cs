using Loc=TogetherNotice.LocalText;
using System;
using System.Collections.Generic;
using System.Linq;

namespace TaoyuanTogether
{
    [Flags]
    internal enum Rights:ushort
    {
        Plant=1,Harvest=2,Clear=4,Place=8,Pick=16,ViewBox=32,Deposit=64,Take=128,Transfer=256,
        Special=512,Ending=1024,Mine=2048,Shovel=4096,
        Default=Plant|Harvest|Clear|Transfer|Mine,All=8191
    }
    internal sealed partial class Session
    {
        // Keyed by the guest's identity within this session, not the recycled 1..3 seat.
        readonly Dictionary<string,Rights> grants=new();
        internal Rights DefaultAccess{get;private set;}=Rights.Default;
        internal void SetDefaultAccess(Rights value){
            if(!Host)return;
            DefaultAccess=NormalizeAccess(value);
            Note(Loc.T("默认设置已保存。要修改在线访客，请从权限对象里选择玩家。","Defaults saved. Select a player above to change their access now."));
        }
        internal void UseDefaultAccess(Member m){
            if(!Host||m==null||m==Self||!m.Ready||!People.TryGetValue(m.Id,out var live)||live!=m)return;
            SetAccess(m,DefaultAccess);grants.Remove(m.Key);
        }
        internal Rights OnArrival(string key)=>grants.TryGetValue(key,out var personal)?personal:DefaultAccess;
        internal static Rights ForTool(ItemType type)=>type switch{
            ItemType.ToolBasket=>Rights.Harvest,
            ItemType.ToolShovel=>Rights.Shovel,
            ItemType.ToolSickle or ItemType.ToolAxe or ItemType.ToolPickaxe=>Rights.Clear,
            ItemType.Furniture=>Rights.Place,
            _=>Rights.Plant
        };
        internal static Rights NormalizeAccess(Rights value)
        {
            value&=Rights.All;
            if((value&Rights.ViewBox)==0)value&=~(Rights.Deposit|Rights.Take);
            return value;
        }
        internal static Rights ToggleAccess(Rights old,Rights flag)
        {
            var value=old^flag;
            if((old&flag)==0 && flag is Rights.Take or Rights.Deposit)value|=Rights.ViewBox;
            return NormalizeAccess(value);
        }
        internal void SetAccess(Member m,Rights value)
        {
            if(!Host||m==null||m==Self||!m.Ready||!People.TryGetValue(m.Id,out var current)||m!=current)return;
            value=NormalizeAccess(value);
            if(m.Rights==value)return;
            var delta=value^m.Rights;
            m.Rights=grants[m.Key]=value;
            BroadcastRoster();
            string detail=Panel.AccessChange(delta,value);
            Note(m.Name+"  ·  "+detail);
        }
    }
    internal sealed partial class Panel
    {
        static readonly (Rights key,string name)[] grantsUI={
            (Rights.Plant,Loc.T("耕种与浇水","Farm & water")),(Rights.Harvest,Loc.T("采收","Harvest")),(Rights.Clear,Loc.T("清草、枯木与碎石","Clear debris")),
            (Rights.Pick,Loc.T("拾取地上物品","Pick up drops")),(Rights.Place,Loc.T("放置家具","Place furniture")),(Rights.Transfer,Loc.T("传物与市场","Trade & market")),
            (Rights.ViewBox,Loc.T("查看箱子","View chests")),(Rights.Deposit,Loc.T("存入箱子","Deposit")),(Rights.Take,Loc.T("从箱子取物","Withdraw")),
            (Rights.Special,Loc.T("特殊物品","Special items")),(Rights.Ending,Loc.T("结局剧情与道具","Ending events")),(Rights.Mine,Loc.T("共同采矿与开门","Mine & open gates")),
            (Rights.Shovel,Loc.T("铲地与铲苗","Uproot crops"))
        };
        static readonly string[] grantTips={
            Loc.T("允许锄地、播种、施肥和浇水。种子、肥料和水由操作者自己提供。","Till, sow, fertilize and water using your own supplies."),
            Loc.T("收成直接进采收者背包。关闭地面拾取不会阻止采收。","Crops go straight to the harvester, even with ground pickup off."),
            Loc.T("割草、清枯木和碎石所得直接进干活者背包，不受地面拾取限制。","Weeds, stumps and rocks pay the worker directly, even with pickup off."),
            Loc.T("只控制按 G 拾取地上的普通物品。割草和采收的产物仍归干活的人。","Only controls G pickup. Clearing and harvesting still pay the worker."),
            Loc.T("使用访客自己的家具摆放，需房主在同一农场或同一间屋内。","Place your own furniture while the host is on the same farm or in the room."),
            Loc.T("允许近距离传物、参加委托与以物易物。关键、活动、DLC 和特殊物品不能交换。","Trade nearby, use jobs and barter. Key, event, DLC and special goods are excluded."),
            Loc.T("查看房主的箱子。关闭时，同时收回存入和取出权限。","View shared chests. Turning this off also blocks deposits and withdrawals."),
            Loc.T("允许从背包存入普通物品。开启时自动允许查看，取出仍需单独授权。","Deposit ordinary items. Includes viewing, but withdrawals stay separate."),
            Loc.T("允许取出箱内普通物品。开启时自动允许查看，不会自动开放存入。","Withdraw ordinary items. Includes viewing, but deposits stay separate."),
            Loc.T("允许从访客箱取回和使用镜像中的特殊物品。结局物品单独控制。","Use special items from your mirror. Ending items have their own rule."),
            Loc.T("允许使用结局道具和触发相关剧情。仅在需要时为这位访客开启。","Allow ending items and events. Enable only when needed for this guest."),
            Loc.T("允许接受组队下矿邀请、开采普通矿点和用自己的耀石开普通门。","Join a mine party, gather ore and use your own stones on gates."),
            Loc.T("允许用铲子清除耕地及其作物和肥料。铲掉作物没有收成。","Shovels remove tilled soil, plants and fertilizer without a harvest.")
        };
        internal static string AccessChange(Rights delta,Rights current)
        {
            foreach(var (key,label) in grantsUI)if(key==delta)
                return Loc.English?label+((current&key)==key?" enabled.":" disabled."):
                    ((current&key)==key?"已开放":"已关闭")+"「"+label+"」。";
            return current==0?Loc.T("已切换为仅查看。","View only."):current==Rights.Default?Loc.T("已恢复默认权限。","Default permissions restored."):Loc.T("已调整多项权限，按 F2 查看「农事与权限」。","Permissions changed. Press F2 to review Farm access.");
        }
        Member selectedGuest;
        bool accessPicker;
        int accessListStamp;
        double forceUntil;
        void ChangeAccess(Member target,Rights value)
        {
            forceUntil=0;
            if(target==null)room.SetDefaultAccess(value);
            else room.SetAccess(target,value);
        }
        void AccessPage()
        {
            var me=room.Self;
            bool mine=MineParty.IsLevel(room.Scene);
            if(room.Host){
                if(selectedGuest!=null&&(!selectedGuest.Ready||!room.People.TryGetValue(selectedGuest.Id,out var live)||live!=selectedGuest)){
                    selectedGuest=null;hot=0;forceUntil=0;accessPicker=true;
                }
                var target=selectedGuest==null?Loc.T("新访客默认","New guests"):Fit(selectedGuest.Name,175)+"  #"+selectedGuest.Id;
                if(Button(32,129,267,34,target+(accessPicker?"   ▲":"   ▼"),true)){
                    accessPicker=!accessPicker;forceUntil=0;hot=0;return;
                }
                string hint=accessPicker?Loc.T("选择权限对象","Select a player"):
                    selectedGuest==null?Loc.T("仅用于新访客。点左侧选择在线玩家。","For new arrivals. Select a player to edit live."):
                    Loc.T("仅改这位玩家，立即生效，重连保留。","Applied live until the room closes.");
                Text(311,129,mine?261:405,34,Fit(hint,mine?258:402),14,Ink);
                if(accessPicker){
                    // A join/leave between mouse down and up must not re-target a click.
                    int stamp=1;
                    for(byte i=1;i<Session.Capacity;i++)
                        if(room.People.TryGetValue(i,out var guest)&&guest.Ready)stamp=unchecked(stamp*31+guest.GetHashCode());
                    if(stamp!=accessListStamp){hot=0;accessListStamp=stamp;}
                    Box(32,170,684,275,Tan);
                    if(Button(46,182,656,43,Loc.T("新访客默认    ·    加入时使用","New guest defaults    ·    On arrival"),selectedGuest==null)){
                        selectedGuest=null;accessPicker=false;hot=0;return;
                    }
                    int seat=0;
                    for(byte i=1;i<Session.Capacity;i++){
                        if(!room.People.TryGetValue(i,out var m)||!m.Ready)continue;
                        if(Button(46,234+seat++*50,656,42,Fit(m.Name,360)+"  #"+m.Id+Loc.T("     ·    在线","     ·    Online"),selectedGuest==m)){
                            selectedGuest=m;accessPicker=false;hot=0;return;
                        }
                    }
                    Text(51,397,644,33,seat==0?Loc.T("当前没有访客，仍可设置默认权限。","No guests yet. You can still configure defaults."):
                        Loc.T("对在线玩家的修改将立即生效，无需重新进房。","Access changes take effect immediately."),15,Dim,true);
                    return;
                }
            }else Text(32,129,526,34,Loc.T("我的权限    ·    由房主设置","My access    ·    Set by host"),18,Jade,false,true);
            var who=room.Host?selectedGuest:me;
            var rights=who==null?room.DefaultAccess:who.Rights;
            if(mine&&Button(577,129,139,33,Loc.T("矿区说明","Mine guide"))){caveHelp=true;return;}
            string tip=room.Farm.ViewingHome?Loc.T("双方在同一间屋内","Together indoors"):room.Farm.Status;
            tip=mine?Loc.T("矿区内需要在同一矿室，才能一起采矿或交换物品。","Meet in the same mine chamber to mine or trade together."):
                tip+Loc.T("    ·    清理和采收所得直接进干活者背包，地面拾取单独控制。","    ·    Farm yields go to workers. Ground pickup is separate.");
            for(int i=0;i<grantsUI.Length;i++){
                var (flag,label)=grantsUI[i];bool on=(rights&flag)==flag;
                float x=32+230*(i%3),y=170+(i/3)*38;
                if(R(x,y,224,34).Contains(UnityEngine.Event.current.mousePosition))tip=grantTips[i];
                if(room.Host){
                    if(Button(x,y,224,34,label+"   "+(on?Loc.T("开","On"):Loc.T("关","Off")),on)){
                        ChangeAccess(who,Session.ToggleAccess(rights,flag));
                    }
                }else{
                    Box(x,y,224,34,on?Mint:Tan);
                    Text(x,y,224,34,label+"   "+(on?Loc.T("允许","Yes"):Loc.T("未开放","No")),15,on?Jade:Dim,true,on);
                }
            }
            if(room.Host){
                if(Button(32,363,149,36,Loc.T("仅查看","View only")))ChangeAccess(who,0);
                if(Button(189,363,152,36,Loc.T("恢复默认","Reset")))ChangeAccess(who,Rights.Default);
                if(who!=null&&Button(349,363,147,36,Loc.T("用新访客设置","Use preset"))){
                    room.UseDefaultAccess(who);forceUntil=0;
                }
                bool confirm=forceUntil>Session.Now;
                if(room.People.Count>1&&Button(504,363,212,36,confirm?Loc.T("确认全员过夜","Confirm for all"):Loc.T("强制全员过夜","Force sleep for all"),false,!room.Clock.Planning&&room.CanSave,confirm)){
                    if(confirm){forceUntil=0;room.Clock.ForceRest();}
                    else{forceUntil=Session.Now+5;room.Note(Loc.T("再点一次会跳过投票，等大家结束操作并保存后进入次日。","Press again to skip the vote. Everyone saves before the next day."),5);}
                }
            }else{
                var world=room.World;
                if(Button(32,363,214,36,Loc.T("拾取附近物品","Pick up nearby"),true,world.Nearest()!=null&&me.Can(Rights.Pick)&&!world.Busy&&room.CanSave))world.Pick();
                if(Button(255,363,225,36,Loc.T("打开附近公共箱","Open shared chest"),false,world.NearestBox()!=null&&me.Can(Rights.ViewBox)&&!world.Busy&&room.CanSave))world.OpenContainer();
                if(Button(489,363,227,36,Loc.T("重新同步农田","Resync farm"),false,room.Farm.Together&&!room.Farm.Finalizing))room.Farm.Resync();
            }
            Box(32,407,684,42,Tan);
            Text(42,408,664,39,Fit(tip,657),14,Ink);
        }
    }
}
