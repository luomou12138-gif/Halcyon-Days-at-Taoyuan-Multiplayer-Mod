using Loc=TogetherNotice.LocalText;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using X.Inventory;
using X.PlayerInfo;
using UnityEngine;

namespace TaoyuanTogether
{
    // Neither native saves nor the personal inventory journal are wire messages.
    // Every participant has one two-way backpack and one private chest per farm.
    internal static partial class Traveler
    {
        internal enum Lane {Ordinary,Special,Finale,Local}
        internal sealed class Stack
        {
            public int Slot{get;set;}
            public int Id{get;set;}
            public int Amount{get;set;}
            public Stack Copy()=>new Stack{Slot=Slot,Id=Id,Amount=Amount};
        }
        internal sealed class Memory
        {
            public int Index{get;set;}
            public int Affinity{get;set;}
            public bool Birthday{get;set;}
            public int Group{get;set;}
            public int Line{get;set;}
            public int[] Gifts{get;set;}=Array.Empty<int>();
        }
        internal sealed class Cargo
        {
            public int Version{get;set;}=1;
            public Guid World{get;set;}
            public string Profile{get;set;}
            public string Host{get;set;}
            public string Name{get;set;}
            public bool FromMirror{get;set;}
            public bool PlayedOffline{get;set;}
            public DateTime LastSave{get;set;}
            public string Fingerprint{get;set;}
            public string ContentsV1{get;set;}
            // The other character snapshot is not overwritten on a world switch.
            // Remember the exact file that can supply that world's map on return.
            public string Alternate{get;set;}="";
            public string LinkedFile{get;set;}="";
            public Guid LastParcel{get;set;}
            public Guid LastWorldAction{get;set;}
            public int LastWorldPhase{get;set;}
            public List<Stack> Bag{get;set;}=new();
            public List<Stack> Chest{get;set;}=new();
            public List<Memory> Social{get;set;}=new();
            public int[] Cookbooks{get;set;}=Array.Empty<int>();
            public int[] Blueprints{get;set;}=Array.Empty<int>();
            public List<int> Permits{get;set;}=new();
        }
        static Cargo data;
        static string folder,alternateStamp;
        internal static string LinkedFile=>data?.LinkedFile??"";
        static Session Room=>Session.I;
        static string Journal=>Path.Combine(folder,"traveler.json");
        static string Staging=>Path.Combine(folder,"traveler.pending.json");
        internal static bool Mirroring{get;private set;}
        internal static Guid LastParcel=>data?.LastParcel??Guid.Empty;
        internal static bool CommittedWorld(Guid id,int phase)=>id!=Guid.Empty&&data?.LastWorldAction==id&&data.LastWorldPhase==phase;
        internal static bool HasIndependentWorld=>data?.PlayedOffline==true;
        internal static bool Ready{get;private set;}
        internal static bool InUse=>Profiles.InVisit&&data!=null&&Ready&&Profiles.Entered&&!Profiles.Returning;
        internal static bool Pending=>Profiles.InVisit&&data!=null&&!Ready&&data.LastSave!=default&&Mirroring!=data.FromMirror;
        internal static string HostName=>data?.Host??"";
        internal static int BoxSize=>Math.Max(NormalSlots,data?.Chest.Count>0?data.Chest.Max(x=>x.Slot)+1:0);
        static double nextSave,loadAt;
        static bool portableChange;
        internal static Lane Policy(ItemDetails it)
        {
            if(it==null||it.itemID<=0||it.itemID>300000||!string.IsNullOrEmpty(it.dlcID))return Lane.Local;
            if(it.itemID is 5709 or 5710 or 10022)return Lane.Finale;
            return it.itemType switch{
                ItemType.Animal or ItemType.Mount or ItemType.MarriageItem_Usable or ItemType.MarriageItem_Unusable
                    or ItemType.QuestItem or ItemType.QuestItem_Usable or ItemType.Key=>Lane.Local,
                ItemType.Pet or ItemType.Pages or ItemType.OtherworldPage or ItemType.Valuables or ItemType.BuildContract
                    or ItemType.RemoveContract or ItemType.MoveContract or ItemType.ContributionVoucher or ItemType.Coin
                    or ItemType.TeleportJewelry or ItemType.PetalJewelry or ItemType.Chest or ItemType.RareMaterials
                    or ItemType.RareResources or ItemType.PreciousMedicine=>Lane.Special,
                _=>Lane.Ordinary
            };
        }
        internal static Lane LaneOf(int id)=>Policy(SharedWorld.Detail(id));
        internal static bool Mobile(InventoryItem x)=>x.itemID>0&&x.itemID<=300000&&x.itemAmount>0&&x.itemAmount<=1000000&&x.otherDataIndex==0&&LaneOf(x.itemID)!=Lane.Local;
        internal static bool Allowed(Lane policy)
        {
            if(policy==Lane.Local)return false;
            if(Mirroring||policy==Lane.Ordinary)return true;
            var m=Room?.Self;
            return Room?.Online==true&&m!=null&&m.Can(policy==Lane.Finale?Rights.Ending:Rights.Special);
        }
        internal static bool CanUse(int id)
        {
            if(!Profiles.InVisit||Mirroring||id<=0)return true;
            if(id is 5709 or 5710 or 10022)return EndingAllowed();
            if((Profiles.ImportedRole||Profiles.IncomingHome||data?.Permits?.Contains(id)==true)&&LaneOf(id)==Lane.Special&&!Allowed(Lane.Special)){
                Room.Note(Loc.T("这个特殊物品来自镜像，需房主开放「特殊物品」。","Ask the host for Special items to use this mirror item."));return false;
            }
            return true;
        }
        internal static bool EndingAllowed()
        {
            if(!Profiles.InVisit||Mirroring||Room.Online&&Room.Self.Can(Rights.Ending))return true;
            Room.Note(Loc.T("结局相关道具和剧情需要房主在「农事与权限」中授权。","The host must allow ending items and events in Farm access."),6);
            return false;
        }
        internal static bool CanPlay(int id)=>id<140||id>147||EndingAllowed();
        internal static bool CanComplete(int quest)=>quest is not (140 or 141 or 144)||EndingAllowed();
        internal static string Fingerprint(string path){
            // Read the same SHA-256 digest in pooled blocks. A visitor save is several
            // megabytes and the default stream hashing path reads only 4 KiB at a time.
            const int block=128*1024;
            using var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,1,FileOptions.SequentialScan);
            using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            byte[] buffer=System.Buffers.ArrayPool<byte>.Shared.Rent(block);
            try{
                int n;
                while((n=file.Read(buffer,0,block))>0)hash.AppendData(buffer,0,n);
                return Convert.ToHexString(hash.GetHashAndReset());
            }finally{System.Buffers.ArrayPool<byte>.Shared.Return(buffer,true);}
        }
        // A valid native-file digest alone cannot detect a truncated (yet
        // parseable) chest, bag or social list in the companion record.
        // Freeze the v1 field order independently of locale and JSON layout.
        // Optional on old records. Detects accidental damage, not authorship.
        static string Contents(Cargo value){
            using var bytes=new MemoryStream();
            using var w=new BinaryWriter(bytes,System.Text.Encoding.UTF8,true);
            void Items(List<Stack> stacks){
                w.Write(stacks.Count);
                foreach(var s in stacks){w.Write(s.Slot);w.Write(s.Id);w.Write(s.Amount);}
            }
            void Ids(IList<int> ids){
                w.Write(ids.Count);foreach(int id in ids)w.Write(id);
            }
            w.Write(1);w.Write(value.World.ToByteArray());w.Write(value.Profile??"");
            w.Write(value.FromMirror);w.Write(value.PlayedOffline);w.Write(value.LastSave.Ticks);
            w.Write(value.Fingerprint??"");w.Write(value.Alternate??"");w.Write(value.LinkedFile??"");
            w.Write(value.LastParcel.ToByteArray());w.Write(value.LastWorldAction.ToByteArray());w.Write(value.LastWorldPhase);
            Items(value.Bag);Items(value.Chest);w.Write(value.Social.Count);
            foreach(var row in value.Social){
                w.Write(row.Index);w.Write(row.Affinity);w.Write(row.Birthday);
                w.Write(row.Group);w.Write(row.Line);Ids(row.Gifts);
            }
            Ids(value.Cookbooks);Ids(value.Blueprints);Ids(value.Permits);
            w.Flush();
            return Convert.ToHexString(SHA256.HashData(bytes.GetBuffer().AsSpan(0,(int)bytes.Length)));
        }
        static Cargo ReadFile(string file,Guid world)
        {
            using var json=JsonDocument.Parse(File.ReadAllText(file));
            var root=json.RootElement;
            bool Rows(string name)=>root.ValueKind==JsonValueKind.Object&&root.TryGetProperty(name,out var x)&&x.ValueKind==JsonValueKind.Array;
            if(!Rows(nameof(Cargo.Bag))||!Rows(nameof(Cargo.Chest))||!Rows(nameof(Cargo.Social)))
                throw new InvalidDataException(Loc.T("访客物品或村民记录不完整。请保留同游数据目录，未覆盖存档。","Guest inventory or villager data is incomplete. Keep the co-op data folder. No save was overwritten."));
            var d=JsonSerializer.Deserialize<Cargo>(root);
            if(d==null||d.Version!=1||d.World!=world||d.Profile!=Profiles.LocalKey()||d.Chest==null||d.Bag==null||d.Social==null||
                d.Fingerprint?.Length!=64||d.LastSave==default||!string.IsNullOrEmpty(d.Alternate)&&d.Alternate.Length!=64||
                d.Cookbooks==null||d.Cookbooks.Length>512||d.Cookbooks.Any(id=>id<=0||id>300000)||
               d.Blueprints==null||d.Blueprints.Length>2048||d.Blueprints.Any(id=>id<=0||id>300000)||
                d.LastWorldPhase<0||d.LastWorldPhase>2||(d.LastWorldAction==Guid.Empty)!=(d.LastWorldPhase==0)||
               d.Permits==null||d.Bag.Count>512||d.Chest.Count>4096||d.Social.Count>28||d.Permits.Count>4096||
                d.Bag.Any(x=>!Valid(x,512))||d.Chest.Any(x=>!Valid(x,4096))||
                d.Bag.Select(x=>x.Slot).Distinct().Count()!=d.Bag.Count||d.Chest.Select(x=>x.Slot).Distinct().Count()!=d.Chest.Count||
                d.Social.Any(x=>x==null||x.Index<0||x.Index>=28||x.Gifts==null||x.Gifts.Length>10000||x.Affinity< -100000||x.Affinity>1000000||
                    x.Group< -1||x.Line< -1||x.Group>1000000||x.Line>1000000)||
                d.Social.Select(x=>x.Index).Distinct().Count()!=d.Social.Count)
                throw new InvalidDataException(Loc.T("访客个人记录不完整或身份不符，已保留原文件。","Guest record incomplete or wrong account. Original kept."));
            if(root.TryGetProperty(nameof(Cargo.ContentsV1),out _)&&(d.ContentsV1?.Length!=64||Contents(d)!=d.ContentsV1))
                throw new InvalidDataException(Loc.T("角色记录校验不一致。已保留存档，请检查同游备份。","Guest record mismatch. Saves kept. Please check your co-op backup."));
            return d;
        }
        static bool Valid(Stack s,int slots)=>s!=null&&s.Slot>=0&&s.Slot<slots&&s.Id>0&&s.Id<=300000&&s.Amount>0&&s.Amount<=1000000;
        static string Source(Cargo c)=>Path.Combine(folder,c.FromMirror?Profiles.MirrorFile:Profiles.OnlineFile);
        internal static void Prepare(bool mirror)
        {
            Clear();folder=Profiles.VisitorFolder;alternateStamp="";
            if(File.Exists(Staging)){
                var pending=ReadFile(Staging,Profiles.World);
                if(File.Exists(Source(pending))&&Fingerprint(Source(pending))==pending.Fingerprint)File.Move(Staging,Journal,true);
            }
            var saved=File.Exists(Journal)?ReadFile(Journal,Profiles.World):null;
            if(saved!=null){
                string src=Source(saved);
                if(!File.Exists(src)||Fingerprint(src)!=saved.Fingerprint)throw new InvalidDataException(Loc.T("访客档与个人记录不匹配，已阻止覆盖。","Guest data mismatch. No overwrite."));
                if(saved.FromMirror!=mirror){
                    if(saved.PlayedOffline||saved.FromMirror){
                        var next=Path.Combine(folder,mirror?Profiles.MirrorFile:Profiles.OnlineFile);
                        if(!File.Exists(next)||new FileInfo(next).Length<8192||
                            !string.IsNullOrEmpty(saved.Alternate)&&Fingerprint(next)!=saved.Alternate)
                            throw new InvalidDataException(Loc.T("之前玩过的角色档缺失或已被替换。已保留现有进度，未重建世界。","A previous character save is missing or was replaced. Progress was kept. No world was reset."));
                    }
                    alternateStamp=saved.Fingerprint;
                }else alternateStamp=saved.Alternate??"";
            }
            data=saved??new Cargo{World=Profiles.World,Profile=Profiles.LocalKey()};
            Mirroring=mirror;Ready=false;nextSave=Session.Now+45;loadAt=Session.Now;portableChange=false;
            if(!mirror&&Room?.Owner!=null)data.Host=Packet.Clean(Room.Owner.Name,16);
        }
        internal static void Clear(){
            RemoveChest();pendingCommit=false;data=staged=null;folder=alternateStamp=null;Mirroring=Ready=portableChange=false;nextSave=loadAt=0;
        }
        internal static void Apply()
        {
            if(data==null||Ready)return;
            var inv=InventoryManager.Instance;var npc=NPCManager.Instance;
            if(!inv||inv.playerBag?.itemList==null||!npc||npc.npcSocialStates==null||npc.npcChatRecord==null)return;
            if(!RestoreCookbooks(inv)||!RestoreBlueprints())return;
            if(Pending&&!Profiles.IncomingHome){
                var bag=inv.playerBag.itemList;int n=Math.Min(bag.Count,inv.playerBagSize);
                if(n<=0||n>512)return;
                var result=new InventoryItem[n];
                for(int i=0;i<n;i++){
                    var old=bag[i];
                    // Never move a reference into a source world's animal or custom data tables.
                    result[i]=Mobile(old)||Profiles.LevelKey(old.itemID)?new InventoryItem():old;
                }
                var chest=data.Chest.Select(x=>x.Copy()).ToList();
                int retained=0,carried=0;
                foreach(var x in data.Bag.OrderBy(x=>x.Slot)){
                    var lane=LaneOf(x.Id);
                    if(lane==Lane.Local)throw new InvalidDataException(Loc.T("背包里有当前版本无法识别的物品。","Unrecognized item in bag."));
                    int slot=x.Slot;
                    if(slot>=n||result[slot].itemID>0)slot=Array.FindIndex(result,v=>v.itemID<=0);
                    if(slot<0||!Mirroring&&lane!=Lane.Ordinary){
                        int free=FreeSlot(chest,4096);if(free<0)throw new InvalidDataException(Loc.T("访客箱已满，请先整理镜像的背包。","Guest chest full. Sort your mirror bag first."));
                        var entry=x.Copy();entry.Slot=free;chest.Add(entry);retained++;continue;
                    }
                    result[slot]=new InventoryItem{itemID=x.Id,itemAmount=x.Amount,otherDataIndex=0};carried++;
                }
                for(int i=0;i<n;i++)bag[i]=result[i];
                data.Chest=chest;
                foreach(var x in data.Social){
                    if(x.Index>=npc.npcSocialStates.Length||x.Index>=npc.npcChatRecord.Length)continue;
                    var state=npc.npcSocialStates[x.Index];if(state==null)continue;
                    state.affinity=x.Affinity;state.isBirthdayKnown=x.Birthday;
                    foreach(int gift in x.Gifts)if(gift>0&&gift<=300000&&!state.HasGivenGift(gift))state.RecordSentGift(gift);
                    var talk=npc.npcChatRecord[x.Index];if(talk!=null){talk.groupIndex=x.Group;talk.dialogueIndex=x.Line;}
                }
                EventHandler.CallUpdateInventoryUI(InventoryLocation.PlayerBagPanel);
                portableChange=true;
                Entry.Info((Loc.English?$"Guest loaded · Bag {carried} slots · Held {retained} · Villager memories {data.Social.Count}":$"访客个人进度已切换 · 背包 {carried} 格 · 暂存 {retained} 格 · 村民记忆 {data.Social.Count} 人。"));
            }
            ImportedItems();Ready=true;
        }
        // Save the complete portrait of portable data before replacing the native file.
        // A pending journal is adopted on restart only if its corresponding native file committed.
        internal static void Stage(string fingerprint)
        {
            if(data==null)return;
            if(!Ready){Apply();if(!Ready)throw new InvalidOperationException(Loc.T("角色尚未准备好。","Character not ready."));}
            var inv=InventoryManager.Instance;var npc=NPCManager.Instance;
            if(!inv||inv.playerBag?.itemList==null||!npc||npc.npcSocialStates==null||npc.npcChatRecord==null)
                throw new InvalidOperationException(Loc.T("暂时无法保存个人进度。","Can't save personal progress yet."));
            var list=inv.playerBag.itemList;int n=Math.Min(inv.playerBagSize,list.Count);
            if(n<=0||n>512)throw new InvalidDataException(Loc.T("背包尚未就绪。","Bag not ready."));
            var items=new List<Stack>();
            bool leavingMine=MineParty.IsLevel(Room.Scene);
            for(int i=0;i<n;i++){
                var x=list[i];if(leavingMine)x=Profiles.ExitItem(x);
                if(Mobile(x))items.Add(new Stack{Slot=i,Id=x.itemID,Amount=x.itemAmount});
            }
            var social=new List<Memory>();
            for(int i=0;i<Math.Min(28,Math.Min(npc.npcSocialStates.Length,npc.npcChatRecord.Length));i++){
                var s=npc.npcSocialStates[i];var talk=npc.npcChatRecord[i];if(s==null)continue;
                var gifts=s.sentGiftIds;
                int[] ids=new int[gifts?.Count??0];for(int j=0;j<ids.Length;j++)ids[j]=gifts[j];
                social.Add(new Memory{Index=i,Affinity=s.affinity,Birthday=s.isBirthdayKnown,Group=talk?.groupIndex??-1,Line=talk?.dialogueIndex??-1,Gifts=ids});
            }
            var next=new Cargo{World=Profiles.World,Profile=Profiles.LocalKey(),Host=data.Host,Name=Packet.Clean(PlayerAttributes.Instance?.PlayerName,16),
                FromMirror=Mirroring,PlayedOffline=data.PlayedOffline||Mirroring,LastSave=DateTime.UtcNow,
                Alternate=alternateStamp??"",LinkedFile=Profiles.HomeName,
                LastParcel=Room.Gifts.Staging!=Guid.Empty?Room.Gifts.Staging:data.LastParcel,
                 LastWorldAction=data.LastWorldAction,LastWorldPhase=data.LastWorldPhase,
                Bag=items,Chest=data.Chest,Social=social,Cookbooks=Learned(inv),Blueprints=LearnedBlueprints(),Permits=data.Permits,Fingerprint=fingerprint};
            if(!Mirroring)Room.World.RecordAction(next,fingerprint);
            next.ContentsV1=Contents(next);
            Profiles.SafeWrite(Staging,JsonSerializer.Serialize(next));
            staged=next;
        }
        // If the native file was published but renaming its journal failed,
        // .pending is the ONLY durable pointer to this revision. Preserve it
        // before creating the next draft, backup or item receipt.
        static bool pendingCommit;
        internal static void FinishPendingCommit(){
            if(!pendingCommit)return;
            var file=File.Exists(Staging)?Staging:Journal;
            var saved=ReadFile(file,Profiles.World);
            if(saved.Fingerprint!=data?.Fingerprint||saved.FromMirror!=data.FromMirror||
               saved.LastSave!=data.LastSave||saved.LastParcel!=data.LastParcel||saved.ContentsV1!=data.ContentsV1||
               Fingerprint(Source(saved))!=saved.Fingerprint)
                throw new InvalidDataException(Loc.T("上次保存的个人记录与角色档不匹配。已保留现有文件。","The last personal record does not match the character save. Both files were kept."));
            if(file==Staging)File.Move(Staging,Journal,true);
            pendingCommit=false;
        }
        static Cargo staged;
        internal static void Commit(){
            if(data==null||staged==null)return;
            data=staged;staged=null;portableChange=false;
            try{File.Move(Staging,Journal,true);}
            catch(Exception ex){pendingCommit=true;Entry.Warn(Loc.T("已保留个人进度待核对记录","Pending personal progress kept for review"),ex);}
            nextSave=Session.Now+45;
        }
        internal static void MirrorCopy()
        {
            if(data==null||Mirroring||data.PlayedOffline||data.LastSave==default||!Profiles.Entered)return;
            string src=Path.Combine(folder,Profiles.OnlineFile),dest=Path.Combine(folder,Profiles.MirrorFile);
            try{
                if(!File.Exists(src)||new FileInfo(src).Length<8192)return;
                File.Copy(src,dest+".new",true);File.Move(dest+".new",dest,true);
            }catch(Exception e){Entry.Warn(Loc.T("离线镜像将在首次使用时建立","Mirror will be created on first use"),e);}
        }
        internal static void SaveSoon(){if(Mirroring)nextSave=Math.Min(nextSave,Session.Now+.65);}
        internal static void Step()
        {
            if(!Profiles.InVisit||Profiles.Returning||data==null)return;
            if(Mirroring&&!Profiles.Entered){
                if(!Room.CanSave||Session.Now<loadAt+1)return;
                try{Apply();if(!Ready)return;}
                catch(Exception e){
                    // CheckMirror returns safely to the title next tick. A partial
                    // inventory must never be promoted to an entered visitor.
                    Profiles.LoadError=true;
                    Entry.Warn(Loc.T("载入镜像个人记录失败","Could not apply offline guest data"),e);
                    return;
                }
                Profiles.Entered=true;nextSave=Session.Now+1.2;
                Room.Note(Loc.T("离线镜像已载入。走近农具架右侧的访客箱按 G，按 F2 保存退出。","Mirror loaded. Press G by the chest at the rack. F2 to save and exit."),7);
            }
            if(!InUse)return;
            if(portableChange){if(!Mirroring)Room.SaveSoon(.8);portableChange=false;}
            if(Mirroring&&Session.Now>=nextSave&&Room.CanSave){
                nextSave=Session.Now+20;Profiles.Checkpoint(false);
            }
        }
        static int FreeSlot(List<Stack> stacks,int max)
        {
            var occupied=stacks.Select(x=>x.Slot).ToHashSet();
            for(int i=0;i<max;i++)if(!occupied.Contains(i))return i;return -1;
        }
    }
}
