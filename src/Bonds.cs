using Loc=TogetherNotice.LocalText;
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json;
using Il2CppInterop.Runtime.InteropTypes.Arrays;

namespace TaoyuanTogether
{
    // Each world has one registry on its host. Personal NPC affinity, dialogue and dating days stay in native saves.
    internal sealed class Registry
    {
        internal bool Unavailable;
        public Dictionary<int,string> Promises {get;set;}=new();
        // Legacy player contracts are retained for rollback only, never consulted.
        public Dictionary<string,string> Partners {get;set;}=new();
        public Dictionary<string,string> Names {get;set;}=new();
        public Dictionary<string,int> Dates {get;set;}=new();
    }
    internal sealed class Bonds
    {
        readonly Session room;
        Registry book;
        string file;
        readonly Dictionary<int,string> temporary=new();
        readonly Dictionary<int,double> until=new();
        readonly HashSet<int> occupied=new();
        int permit=-1,waiting=-1;
        double deadline,next;
        MarriageProcess_NPCSelect choices;
        internal Bonds(Session session){room=session;}
        static string BookPath(Guid world)=>Path.Combine(Profiles.HostFolder,world.ToString("N")+".json");
        static Registry Load(string path)
        {
            var data=File.Exists(path)?JsonSerializer.Deserialize<Registry>(File.ReadAllText(path)):new Registry();
            if(data?.Promises==null||data.Names==null||data.Partners==null)throw new InvalidDataException(Loc.T("该农场的婚约登记文件无法读取。","Can't read this farm's engagement record."));
            data.Dates??=new();return data;
        }
        // The host can keep playing after closing the room. Keep its promises in
        // force even then. Read the current slot only and never change the ledger here.
        Registry ClosedRoom()
        {
            if(room.Active||Profiles.InVisit)return null;
            try{
                var id=Profiles.LinkedWorld();
                return id==Guid.Empty?null:Load(BookPath(id));
            }catch(Exception e){
                Entry.Warn(Loc.T("读取同游婚约失败","Could not load engagements"),e);
                room.Note(Loc.T("请检查这座农场的婚约登记文件，暂时无法提亲。","Check this farm's engagement file before proposing."));
                return new Registry{Unavailable=true};
            }
        }
        static bool Locked(Registry data,int id)=>data!=null && (data.Unavailable||
            data.Promises.TryGetValue(id,out var holder)&&holder!="host");
        internal void Open(Guid world)
        {
            Reset();
            file=BookPath(world);
            book=Load(file);
            var c=LocalNpc();
            if(!Arrive(room.Self,c.id,c.stage,out string problem))throw new InvalidOperationException(problem);
        }
        void Save()=>Profiles.SafeWrite(file,JsonSerializer.Serialize(book));
        internal void Reset()
        {
            temporary.Clear();until.Clear();occupied.Clear();
            permit=waiting=-1;choices=null;
            next=deadline=0;book=null;file=null;
        }
        internal (int id,byte stage) LocalNpc()
        {
            var n=NPCManager.Instance;
            if(n && n.IsPlayerMarried())return(n.GetSpouseID(),5);
            var c=MarriageProcessManager.Instance?.currentContext;
            if(c==null)return(-1,0);
            return ((int)c.stage>=3?c.targetNpcId:-1,(byte)c.stage);
        }
        internal string NpcName(int id)
        {
            var list=NPCManager.Instance?.npcDataList_SO?.npcList;
            if(list!=null && id>=0 && id<list.Count && list[id]!=null)return Packet.Clean(list[id].LocalizationName,16);
            return Loc.T("村民 ","Villager ")+id;
        }
        internal string Description(Member who)
        {
            if(who.Npc>=0)return (who.Stage==5?Loc.T("已成婚  ·  ","Married · "):Loc.T("已定亲  ·  ","Engaged · "))+NpcName(who.Npc);
            if(who.Stage>0)return Loc.T("正在筹备亲事","Wedding planned");
            return Loc.T("尚无婚约","No engagement");
        }
        bool Validate(int id,byte stage)
        {
            var states=NPCManager.Instance?.npcSocialStates;
            return stage<=5 && ((stage<3 && id==-1)||(stage>=3 && id>=0 && states!=null && id<states.Length && states[id]!=null));
        }
        bool HeldByOther(string key,int npc)
        {
            return book.Promises.TryGetValue(npc,out var owner)&&owner!=key ||
                temporary.TryGetValue(npc,out var pending)&&pending!=key;
        }
        internal bool Arrive(Member m,int id,byte stage,out string reason)
        {
            reason="";
            if(!Validate(id,stage)){reason=Loc.T("无法核对角色的婚姻状态。","Can't confirm this character's relationship status.");return false;}
            if(id>=0 && HeldByOther(m.Key,id)){reason=NpcName(id)+Loc.T(" 已和其他玩家定亲，无法同时登记两份婚约。"," is already engaged to another player.");return false;}
            bool dirty=!book.Names.TryGetValue(m.Key,out string oldName)||m.Name!=oldName;
            book.Names[m.Key]=m.Name;
            foreach(int other in book.Promises.Where(x=>x.Value==m.Key && x.Key!=id).Select(x=>x.Key).ToArray()){book.Promises.Remove(other);dirty=true;}
            if(id>=0){
                if(!book.Promises.ContainsKey(id)){book.Promises[id]=m.Key;dirty=true;}
                temporary.Remove(id);until.Remove(id);
            }
            m.Npc=id;m.Stage=stage;
            if(dirty)Save();
            return true;
        }
        internal void Describe()
        {
            if(book==null)return;
            occupied.Clear();
            foreach(int id in book.Promises.Keys.Concat(temporary.Keys))occupied.Add(id);
        }
        internal void WriteLocks(BinaryWriter w){w.Write((byte)occupied.Count);foreach(int n in occupied)w.Write((byte)n);}
        internal void ReadLocks(BinaryReader r)
        {
            occupied.Clear();int count=r.ReadByte();Packet.Require(count<=128);
            for(int i=0;i<count;i++)occupied.Add(r.ReadByte());
        }
        internal void Refresh()
        {
            if(!room.Online||!NPCManager.Instance)return;
            var c=LocalNpc();var me=room.Self;
            if(c.id==me.Npc && c.stage==me.Stage){if(room.Host)Describe();return;}
            if(room.Host){
                if(!Arrive(me,c.id,c.stage,out var why))room.Note(why);
                else room.BroadcastRoster();
            }else{
                room.Send(Op.Status,w=>{w.Write(c.id);w.Write(c.stage);});
            }
        }
        internal void Tick()
        {
            if(Session.Now<next)return;
            next=Session.Now+.65;
            if(room.Free || room.Player&&room.Player.currentGameState==MainGameState.Timeline&&
                MarriageProcessManager.Instance?.currentContext!=null)Refresh();
            if(room.Host){
                foreach(int npc in until.Where(p=>Session.Now>p.Value).Select(p=>p.Key).ToArray()){
                    temporary.Remove(npc);until.Remove(npc);room.BroadcastRoster();
                }
            }
            if(deadline!=0 && Session.Now>deadline){permit=waiting=-1;choices=null;deadline=0;}
        }
        internal void Depart(Member m)
        {
            foreach(int id in temporary.Where(a=>a.Value==m.Key).Select(a=>a.Key).ToArray()){temporary.Remove(id);until.Remove(id);}
        }
        bool Forbidden(int npc)
        {
            if(!room.Online)return Locked(ClosedRoom(),npc);
            if(room.Host)return HeldByOther(room.Self.Key,npc);
            return occupied.Contains(npc)&&npc!=room.Self.Npc&&npc!=permit;
        }
        internal void Filter(MarriageProcess_NPCSelect panel,Il2CppStructArray<bool> options)
        {
            if(options==null||panel.npcIndexList==null)return;
            var offline=room.Online?null:ClosedRoom();
            for(int i=0;i<Math.Min(options.Length,panel.npcIndexList.Count);i++){
                int npc=panel.npcIndexList[i];
                if(room.Online?Forbidden(npc):Locked(offline,npc))options[i]=false;
            }
        }
        static int Selection(MarriageProcess_NPCSelect panel)
        {
            var list=panel.npcIndexList;int i=panel.selectedIndex;
            return list!=null && i>=0 && i<list.Count?list[i]:-1;
        }
        bool Reserve(Member who,int id)
        {
            if(!Validate(id,3)||HeldByOther(who.Key,id)||who.Npc>=0&&who.Npc!=id)return false;
            if(temporary.Any(x=>x.Value==who.Key&&x.Key!=id))return false;
            temporary[id]=who.Key;until[id]=Session.Now+25;room.BroadcastRoster();return true;
        }
        internal bool Confirm(MarriageProcess_NPCSelect panel)
        {
            int id=Selection(panel);
            if(!room.Online){
                if(!Forbidden(id))return true;
                room.Note(Loc.T("这座农场已有相关婚约，请先开房查看「同行」。","An engagement exists here. Host the farm and check Party."));return false;
            }
            if(id<0 || Forbidden(id)){room.Note(Loc.T("这份婚约无法登记，请换一位可选的村民。","Cannot register this match. Choose another villager."));return false;}
            if(room.Host)return Reserve(room.Self,id);
            if(permit==id)return true;
            if(waiting>=0)return false;
            waiting=id;choices=panel;deadline=Session.Now+8;
            room.Send(Op.Reserve,w=>w.Write(id));return false;
        }
        internal bool CheckTarget(int id)
        {
            if(id<0)return true;
            if(!room.Online){
                if(!Forbidden(id))return true;
                room.Note(Loc.T("已有同游婚约，不能同时登记新的对象。","End your current engagement before choosing another partner."));return false;
            }
            if(!Forbidden(id) && (room.Host?Reserve(room.Self,id):permit==id||room.Self.Npc==id))return true;
            room.Note(Loc.T("请通过媒人的选人界面确认婚约。","Confirm the match with the matchmaker."));return false;
        }
        internal bool CheckWedding()
        {
            var c=MarriageProcessManager.Instance?.currentContext;
            if(c==null)return true;
            if(Forbidden(c.targetNpcId)){room.Note(Loc.T("该村民已有婚约，已停止本次登记。","This villager is already engaged."));return false;}
            return true;
        }
        internal bool CanEnterMatchmaker(int timeline)
        {
            if(timeline!=148 && timeline!=149)return true;
            var offline=room.Online?null:ClosedRoom();
            if(offline?.Unavailable==true)return false;
            if(timeline!=149||(room.Online?occupied.Count==0:offline==null||offline.Promises.Count==0))return true;
            var panel=UnityEngine.Object.FindObjectOfType<MarriageProcess_NPCSelect>();
            if(!panel||panel.npcIndexList==null)return true;
            var choices=panel.GetNPCSelectable();
            if(choices==null)return true;
            for(int i=0;i<choices.Length;i++)if(choices[i])return true;
            return false;
        }
        internal void Read(Member sender,Op op,BinaryReader r)
        {
            if(room.Host){
                if(!sender.Activity.Allow(Session.Now,16,3))return;
                switch(op){
                    case Op.Reserve:{
                        int id=r.Int(0,127);r.End();
                        bool approved=Reserve(sender,id);
                        room.SendTo(sender,Op.Permit,w=>{w.Write(id);w.Write(approved);});break;}
                    case Op.Status:{
                        int id=r.Int(-1,127);byte st=r.ReadByte();r.End();
                        if(st>=3 && sender.Npc!=id && (!temporary.TryGetValue(id,out var holder)||holder!=sender.Key))
                            throw new InvalidDataException(Loc.T("尚未获得登记许可","Approval required"));
                        if(!Arrive(sender,id,st,out string reason))room.Notice(sender,reason);
                        room.BroadcastRoster();break;}
                    default:throw new InvalidDataException();
                }
            }else switch(op){
                case Op.Permit:{
                    int id=r.Int(0,127);bool ok=r.ReadBoolean();r.End();
                    if(waiting!=id||deadline<Session.Now)return;
                    waiting=-1;
                    if(!ok){room.Note(Loc.T("这位村民已收到其他提亲。","Someone else has already proposed to this villager."));return;}
                    var panel=choices;choices=null;
                    if(!panel || !panel.isActiveAndEnabled || Selection(panel)!=id){room.Note(Loc.T("提亲选择已变更，未继续。","Your choice changed. Proposal canceled."));return;}
                    permit=id;deadline=Session.Now+25;panel.ConfirmEvent();break;}
                default:throw new InvalidDataException();
            }
        }
    }
}
