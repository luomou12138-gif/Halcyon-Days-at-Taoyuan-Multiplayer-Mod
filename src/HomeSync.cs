using Loc=TogetherNotice.LocalText;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using UnityEngine;
using X.Save;
using X.Transition;
using X.Inventory;

namespace TaoyuanTogether
{
    internal static partial class Profiles
    {
        sealed class Binding {
            public int LinkVersion {get;set;}
            public string LinkDigest {get;set;}="";
            public Guid Farm {get;set;}
            public string Owner {get;set;}
            public string File {get;set;}
            public string Origin {get;set;}="";
            public int OriginBox {get;set;}
            public bool OriginYard {get;set;}
            public string Replica {get;set;}="";
            public List<string> Superseded {get;set;}=new();
            public string Home {get;set;}="";
            public string Persona {get;set;}="";
            public string Planned {get;set;}="";
            public string PlannedPersona {get;set;}="";
            public bool Created {get;set;}
            public bool ToolState {get;set;}
            public ChestLink Chest {get;set;}
            public ChestLink PlannedChest {get;set;}
        }
        static Binding binding;
        internal static bool LoadError;
        static string HomePath=>Path.Combine(Originals,CleanFile(binding.File));
        static string BindingPath=>Path.Combine(VisitorFolder,"home.json");
        static string Template=>Path.Combine(VisitorFolder,"home.base");
        static string TransferDraft=>"home-write.save";
        static bool writingHome;
        static bool replaceFromHome;
        static string incomingFile,checkedHome;
        internal static int ChestNumber=>binding?.Chest?.Number??NativeChest.Candidate(World);
        internal static string ChestLabel=>Loc.T("访客箱  #","Guest chest #")+ChestNumber;
        internal static bool ChestRemoved=>binding?.Chest?.Removed==true;
        internal static string ChestHint{
            get{
                if(ChestRemoved)return Loc.T("单机箱已拆除，保留同游私人箱。","Solo chest removed. Your private chest is safe.");
                var file=Path.GetFileNameWithoutExtension(HomeName);
                var tail=file.Length>8?file.Substring(file.Length-8):file;
                string where=binding?.Chest==null?Loc.T("同步时关联原生箱","Link on sync"):
                    binding.Chest.Yard?Loc.T("农具架右侧","Right of tool rack"):Loc.T("住宅内","Indoors");
                return Loc.T("单机角色档尾号  ","Solo save ending  ")+tail+"    "+where+
                    Loc.T("  ·  50 格    特殊物品留在同游","   ·  50 slots   Special items stay in co-op");
            }
        }
        internal static bool ImportedRole{get;private set;}
        internal static bool IncomingHome{get;private set;}
        internal static string HomeResult{get;private set;}="";
        internal static bool Exported{get;private set;}
        internal static string HomeName=>binding?.File??"";
        internal static string[] ListOriginals(){
            if(!IsMenu||InVisit||!Directory.Exists(Originals))return Array.Empty<string>();
            return new DirectoryInfo(Originals).EnumerateFiles("*.save")
                .Where(f=>ValidName(f.Name)&&(f.Attributes&FileAttributes.ReparsePoint)==0&&f.Length>=8192)
                .OrderByDescending(f=>f.LastWriteTimeUtc).Select(f=>f.Name).ToArray();
        }
        static string SingleFile(string file){
            string path=Path.Combine(Originals,CleanFile(file));
            var info=new FileInfo(path);
            if(!info.Exists||info.Length<8192||(info.Attributes&FileAttributes.ReparsePoint)!=0)
                throw new InvalidDataException(Loc.T("绑定的单机档不存在或不完整。已停止写入。","Linked save missing or incomplete. Sync stopped."));
            return path;
        }
        internal static Slot PreviewOriginal(string file){
            if(!IsMenu||InVisit)return null;
            string path=SingleFile(file);
            var d=RoleData.Read(path,out var info);
            Personal.Preflight(d);
            if(info.characterData==null||string.IsNullOrWhiteSpace(info.GetDataTime()))
                throw new InvalidDataException(Loc.T("请先用正常保存过的单机档。","Use a solo save that has been saved normally."));
            var role=NewVisitor(info.characterData.playerName,0,info.characterData.gender);
            if(role==null)return null;
            role.Personal=true;role.File=file;role.Path=path;role.Stamp=Traveler.Fingerprint(path);
            role.Label=role.Name+" · "+info.GetDataTime().Replace("<br>","")+" · "+info.GetDataPlayTime();
            return role;
        }
        static Binding ReadBinding(){
            if(new FileInfo(BindingPath).Length>262144)throw CorruptLink();
            using var doc=JsonDocument.Parse(File.ReadAllBytes(BindingPath));
            if(!ChestIdentity.ValidBinding(doc.RootElement))throw CorruptLink();
            return doc.RootElement.Deserialize<Binding>();
        }
        static InvalidDataException CorruptLink()=>new InvalidDataException(Loc.T("单机绑定或访客箱记录不完整，请保留同游数据目录和单机档。","Incomplete solo link or guest chest record. Keep both your co-op folder and solo save."));
        static void StoreBinding(){
            binding.LinkVersion=1;
            binding.LinkDigest=ChestIdentity.LinkDigest(JsonSerializer.SerializeToElement(binding));
            SafeWrite(BindingPath,JsonSerializer.Serialize(binding));
        }
        static void ClearHome(){
            LoadError=false;binding=null;writingHome=replaceFromHome=IncomingHome=ImportedRole=Exported=false;
            incomingFile=checkedHome=null;
        }
        static void BackupCopy(string source,string destination){
            var draft=destination+"."+Guid.NewGuid().ToString("N")+".new";
            File.Copy(source,draft);
            if(Traveler.Fingerprint(draft)!=Traveler.Fingerprint(source))throw new IOException(Loc.T("备份校验失败。","Backup check failed."));
            File.Move(draft,destination,true);
        }
        // Auto-Cloud can replace a local file before launch. A byte-for-byte
        // return to a superseded revision is not evidence of new progress.
        static void RetireHome(string next){
            string old=binding.Home;
            if(string.IsNullOrEmpty(old)||old==next)return;
            var known=binding.Superseded??=new List<string>();
            known.Remove(old);known.Add(old);
            if(known.Count>16)known.RemoveRange(0,known.Count-16);
        }
        static void ValidateIncoming(string current){
            string previous=Path.Combine(VisitorFolder,"home.previous");
            if(binding.Superseded?.Contains(current)==true||File.Exists(previous)&&Traveler.Fingerprint(previous)==current)
                throw new InvalidOperationException(Loc.T("单机角色档回到了已用过的旧版本。请先核对 Steam 云进度，两份存档都已保留。","This is an older copy of the linked save. Check Steam Cloud first. Both saves were kept."));
            var solo=RoleData.Read(SingleFile(binding.File),out var incoming);
            Personal.Preflight(solo);
            var reference=Traveler.CurrentFile;
            if(!string.IsNullOrEmpty(reference)&&File.Exists(reference)){
                RoleData.Read(reference,out var last);
                var a=last?.characterData;var b=incoming?.characterData;
                if(a==null||b==null||a.gender!=b.gender||!string.Equals(a.playerName,b.playerName,StringComparison.Ordinal))
                    throw new InvalidOperationException(Loc.T("同名存档的角色资料不一致，未合并。请核对角色档和 Steam 云进度。","Character mismatch in the linked slot. Check the character and Steam Cloud. Nothing merged."));
            }
            // Check the physical chest in the private read, before loading.
            // A conflict must leave the menu intact, before loading a scene.
            if(binding.Chest!=null&&!binding.Chest.Removed)
                NativeChest.Preview(solo,binding.Chest,Traveler.PersonalChest);
            checkedHome=current;
        }
        static void OpenHome(Slot slot,bool fresh){
            ClearHome();HomeResult="";
            bool tracked=Traveler.LastFingerprint!="";
            bool linked=File.Exists(BindingPath);
            InvalidDataException BrokenLink()=>new InvalidDataException(Loc.T("访客角色、箱子记录或单机绑定缺失。已停止载入，请保留整个同游数据目录。","Guest, chest or solo link data is missing. Load stopped. Keep the entire co-op data folder."));
            // A failed first join can leave an unused link. It is not evidence of a
            // completed visit. A published role, however, must never become a new one.
            if(fresh&&tracked||!linked&&(Traveler.LinkedFile!=""||File.Exists(Template)&&(tracked||File.Exists(Path.Combine(VisitorFolder,TransferDraft)))))throw BrokenLink();
            if(fresh&&linked){
                var prior=ReadBinding();
                if(prior==null||prior.Owner!=LocalKey()||prior.Farm!=World||!string.IsNullOrEmpty(prior.Home)||
                    !string.IsNullOrEmpty(prior.Persona)||!string.IsNullOrEmpty(prior.Planned)||prior.Chest!=null)throw BrokenLink();
            }
            if(!fresh&&linked){
                binding=ReadBinding();
                if(binding==null||binding.Farm!=World||binding.Owner!=LocalKey()||!ValidName(binding.File)||
                    string.Equals(binding.File,binding.Origin,StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException(Loc.T("同游角色档绑定需要核对。","Check the link to your guest save."));
                if(Traveler.LinkedFile!=""&&!string.Equals(Traveler.LinkedFile,binding.File,StringComparison.OrdinalIgnoreCase))throw BrokenLink();
                if(!tracked&&(!string.IsNullOrEmpty(binding.Persona)||!string.IsNullOrEmpty(binding.Home)||!string.IsNullOrEmpty(binding.Planned)||binding.Chest!=null))throw BrokenLink();
                if(!string.IsNullOrEmpty(binding.Home)&&(binding.Home.Length!=64||binding.Persona?.Length!=64))throw BrokenLink();
                if(slot?.Personal==true&&slot.File!=binding.File&&slot.File!=binding.Origin)
                    throw new InvalidOperationException(Loc.T("本农场已有绑定角色。请选「自动续玩」，不会覆盖另一个单机档。","A character is linked here. Use Resume to protect your other save."));
                ImportedRole=!binding.Created;
                if(!string.IsNullOrEmpty(binding.Planned)&&File.Exists(HomePath)&&Traveler.Fingerprint(SingleFile(binding.File))==binding.Planned){
                    if(binding.PlannedPersona?.Length!=64)throw BrokenLink();
                    if(binding.PlannedPersona==Traveler.LastFingerprint)NativeChest.CheckSavedCargo(binding.PlannedChest,Traveler.PersonalChest);
                    RememberReplica();RetireHome(binding.Planned);binding.Home=binding.Planned;binding.Persona=binding.PlannedPersona;
                    binding.Chest=binding.PlannedChest;binding.PlannedChest=null;
                    binding.Planned=binding.PlannedPersona="";StoreBinding();
                }
                if(binding.Persona==Traveler.LastFingerprint)NativeChest.CheckSavedCargo(binding.Chest,Traveler.PersonalChest);
                if(!string.IsNullOrWhiteSpace(binding.Home)){
                    string current=Traveler.Fingerprint(SingleFile(binding.File));
                    if(current!=binding.Home){
                        if(binding.Persona!=Traveler.LastFingerprint)
                            throw new InvalidOperationException(Loc.T("单机和做客两边都有新进度，已保留双方存档，未自动覆盖。","Both saves changed. Kept both without merging."));
                        ValidateIncoming(current);replaceFromHome=true;
                    }
                }
                return;
            }
            // A legacy unbound visit has no known original. Never infer one by nickname.
            if(!fresh&&slot?.Personal==true)throw new InvalidOperationException(Loc.T("这座农场已有旧访客。请自动续玩，将建立独立单机档。","Existing guest found. Resume to create a separate solo save."));
            ImportedRole=fresh&&slot?.Personal==true;
            binding=new Binding{Farm=World,Owner=LocalKey(),Created=!ImportedRole,ToolState=fresh};
            if(ImportedRole){
                string home=SingleFile(slot.File);
                if(Traveler.Fingerprint(home)!=slot.Stamp)throw new InvalidOperationException(Loc.T("选择后单机档已变更，请重新选择。","Save changed. Select it again."));
                binding.Origin=slot.File;
                binding.OriginBox=ChestIdentity.Lookup(Root,slot.File,out bool outside);
                binding.OriginYard=binding.OriginBox!=0&&outside;
                BackupCopy(home,Template);
            }
            {
                string name=SaveLoadUtils.GenerateSaveFileName();
                binding.File=CleanFile(name.EndsWith(".save",StringComparison.OrdinalIgnoreCase)?name:name+".save");
                if(!ImportedRole&&fresh&&File.Exists(Template))File.Move(Template,Template+".old",true);
                if(File.Exists(HomePath)||string.Equals(binding.File,binding.Origin,StringComparison.OrdinalIgnoreCase))throw new IOException(Loc.T("新单机档同名，请重新加入。","Save name in use. Please rejoin."));
                if(!fresh)BackupCopy(Path.Combine(VisitorFolder,VisitorFile),Template);
            }
            StoreBinding();
        }
        static string WriteSnapshot(SaveLoadManager sv,DataSlot data){
            if(!InVisit||sv==null||sv.jsonFolder!=VisitorFolder||writingHome||Writing)
                throw new InvalidOperationException(Loc.T("保存目录未就绪。","Save folder not ready."));
            Personal.VerifyRole(data);
            Personal.VerifyContainers(Personal.Inventory(data));
            string path=Path.Combine(VisitorFolder,TransferDraft);
            var selected=DataSlotIndex.currentSaveFileName;
            try{
                writingHome=true;
                if(File.Exists(path))File.Move(path,path+".old",true);
                sv.SaveToFile(TransferDraft,data,SaveType.Table);
                if(!File.Exists(path)||new FileInfo(path).Length<8192)throw new IOException(Loc.T("未得到单机存档副本。","No solo save copy found."));
                return path;
            }finally{
                writingHome=false;
                if(DataSlotIndex.currentSaveFileName!=selected)DataSlotIndex.SetSelectSaveFileName(selected);
            }
        }
        // New visitors need their own untouched world template, captured before
        // Ready/Roster, the first host map or the first synchronized game clock.
        internal static void CaptureBirth(){
            if(binding==null||!binding.Created||!Imported||File.Exists(Template))return;
            var sv=SaveLoadManager.Instance;var tm=TransitionManager.Instance;
            var kind=tm.saveType;var scene=tm.tableSaveScene;
            try{
                tm.TableSaveScene=Scenes.Keys[Session.I.Scene];tm.SaveType=SaveType.Table;
                CollectScene(Session.I);
                var data=sv.GetDataSlot(SaveType.Table);
                var file=WriteSnapshot(sv,data);
                Personal.Inventory(RoleData.Read(file));
                File.Move(file,Template,true);
            }finally{tm.TableSaveScene=scene;tm.SaveType=kind;}
        }
        // Only a separate staging file is changed before the load. If the join is
        // cancelled the last confirmed visitor and single-player saves still match.
        internal static void PrepareRoleLoad(SaveLoadManager sv,ref string name){
            if(binding==null)return;
            bool switched=Traveler.Pending;
            if(Imported||!replaceFromHome&&!switched){
                bool legacy=!Imported&&!binding.ToolState&&!binding.Created&&binding.Persona==Traveler.LastFingerprint&&
                    !string.IsNullOrEmpty(binding.Home)&&File.Exists(HomePath)&&Traveler.Fingerprint(HomePath)==binding.Home;
                if(!legacy&&!(Imported&&ImportedRole))return;
                var role=RoleData.Read(Path.Combine(VisitorFolder,VisitorFile));
                bool fork=Imported&&ImportedRole&&binding.OriginBox!=0;
                if(fork)NativeChest.SeparateSource(role,binding.OriginBox,binding.OriginYard);
                bool restored=legacy&&Personal.RestoreWater(role,RoleData.Read(SingleFile(binding.File)));
                if(Personal.MissingRack(role)||restored||fork){
                    if(Personal.Snapshot(RoleData.Read(WriteSnapshot(sv,role)))!=Personal.Snapshot(role))
                        throw new InvalidDataException(Loc.T("农具架存档核对未通过。","Tool rack check failed."));
                    // ConfirmArrival will publish this staging file, even if
                    // the first autosave has not run yet. Keep home.base intact.
                    if(fork)BackupCopy(Path.Combine(VisitorFolder,TransferDraft),Path.Combine(VisitorFolder,Staged));
                    name=TransferDraft;
                }
                return;
            }
            string input=replaceFromHome?SingleFile(binding.File):Traveler.CurrentFile;
            string stamp=Traveler.Fingerprint(input);
            if(replaceFromHome&&stamp!=checkedHome)
                throw new InvalidOperationException(Loc.T("单机档在载入前发生变化，取消合并。","Solo save changed during entry. Merge canceled."));
            var home=RoleData.Read(input);
            Personal.Preflight(home);
            var target=RoleData.Read(Path.Combine(VisitorFolder,VisitorFile));
            Personal.Merge(target,home,copyLetter:!replaceFromHome);
            Personal.MissingRack(target);
            var path=WriteSnapshot(sv,target);
            if(Personal.Snapshot(RoleData.Read(path))!=Personal.Snapshot(target)||stamp!=Traveler.Fingerprint(input))
                throw new InvalidDataException(Loc.T("角色资料在载入时有变动。","Character changed during loading."));
            if(replaceFromHome){
                binding.Chest=NativeChest.Import(home,binding.Chest,Traveler.PersonalChest);
                IncomingHome=true;incomingFile=stamp;
            }
            name=TransferDraft;
        }
        internal static void MarkPersonalSave(){
            if(binding==null)return;
            if(!binding.ToolState){binding.ToolState=true;StoreBinding();}
            if(incomingFile==null)return;
            RememberReplica();RetireHome(incomingFile);binding.Home=incomingFile;
            StoreBinding();incomingFile=null;
        }
        static void ReplaceHome(string source,string target,string old,string stamp,string backup){
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            string stage=target+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{
                using(var from=File.OpenRead(source))
                using(var to=new FileStream(stage,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                    from.CopyTo(to);to.Flush(true);
                }
                if(Traveler.Fingerprint(stage)!=stamp)throw new IOException(Loc.T("新档校验未通过。","New save check failed."));
                if(string.IsNullOrEmpty(old)){File.Move(stage,target);return;}
                if(!File.Exists(target)||(File.GetAttributes(target)&FileAttributes.ReparsePoint)!=0||Traveler.Fingerprint(target)!=old)
                    throw new InvalidOperationException(Loc.T("单机档已有改动，未覆盖。","Solo save changed. No overwrite."));
                BackupCopy(target,backup);
                if(Traveler.Fingerprint(backup)!=old||Traveler.Fingerprint(target)!=old)throw new IOException(Loc.T("保存期间原档发生变化。","Source changed during saving."));
                // Capture the exact replaced file on the destination volume.
                // A cloud writer might have changed it after the last check.
                string displaced=stage+".displaced";
                File.Replace(stage,target,displaced);
                if(Traveler.Fingerprint(displaced)!=old){
                    // Preserve the external revision, the guest snapshot and
                    // the last verified backup. Do not roll back a newer writer.
                    if(File.Exists(target)&&Traveler.Fingerprint(target)==stamp)
                        File.Replace(displaced,target,stage+".unmerged");
                    throw new InvalidOperationException(Loc.T("写入时发现另一份单机进度，已分开保留，请先检查云存档。","A concurrent save was detected. Revisions kept separately. Check Steam Cloud."));
                }
                try{File.Delete(displaced);}catch(IOException e){Entry.Warn(Loc.T("临时备份仍在存档目录","Temporary backup kept in save folder"),e);}
            }finally{if(File.Exists(stage))File.Delete(stage);}
        }
        // The launcher may hold an unchanged, never-hosted copy of the same
        // character. Remember its last published bytes separately. Accepting
        // a new solo save must not invalidate the old copy's identity.
        static void RememberReplica(){
            if(string.IsNullOrEmpty(binding.Replica)&&!string.IsNullOrEmpty(binding.Home))
                binding.Replica=binding.Home;
        }
        static void PublishReplica(string source,string stamp,string old){
            try{
                var farm=Path.Combine(Farms,binding.File);
                if(File.Exists(MapPath(binding.File)))return;
                if(!File.Exists(farm))ReplaceHome(source,farm,"",stamp,null);
                else{
                    if((File.GetAttributes(farm)&FileAttributes.ReparsePoint)!=0)return;
                    string copy=Traveler.Fingerprint(farm);
                    if(copy!=stamp){
                        if(copy!=binding.Replica&&copy!=old)return;
                        ReplaceHome(source,farm,copy,stamp,Path.Combine(VisitorFolder,"mod.previous"));
                    }
                }
                if(binding.Replica!=stamp){binding.Replica=stamp;StoreBinding();}
            }catch(Exception e){Entry.Warn(Loc.T("独立同游副本保持不变","Separate co-op copy unchanged"),e);}
        }
        internal static bool SyncHome(){
            if(!InVisit||!Entered||binding==null||Writing||writingHome)return false;
            if(Exported)return true;
            string current=Traveler.LastFingerprint;
            if(string.IsNullOrEmpty(current))return false;
            try{
                if(binding.Persona==current&&!string.IsNullOrEmpty(binding.Home)&&File.Exists(HomePath)&&Traveler.Fingerprint(HomePath)==binding.Home){
                    PublishReplica(HomePath,binding.Home,binding.Home);
                    Exported=true;HomeResult=Loc.T("单机进度已是最新。","Solo progress is current.");return true;
                }
                string old=binding.Home;
                string target=HomePath;
                string origin=string.IsNullOrEmpty(old)?Template:SingleFile(binding.File);
                string actor=Traveler.CurrentFile;
                if(!File.Exists(origin)||!File.Exists(actor)||Traveler.Fingerprint(actor)!=current)
                    throw new InvalidOperationException(Loc.T("缺少与本次进度匹配的存档。","No save matches this progress."));
                if(string.IsNullOrEmpty(old)?File.Exists(target):Traveler.Fingerprint(origin)!=old)
                    throw new InvalidOperationException(Loc.T("单机档也已变更，保留两份进度，未覆盖。","Solo save also changed. Kept both versions."));
                var home=RoleData.Read(origin);
                Personal.Preflight(home);
                if(string.IsNullOrEmpty(old)&&ImportedRole)NativeChest.SeparateSource(home,binding.OriginBox,binding.OriginYard);
                var guest=RoleData.Read(actor);
                var spare=new List<InventoryItem>();
                Personal.Merge(home,guest,spare);
                // A linked vanilla chest is the solo game's view of the same content.
                var shipped=NativeChest.Export(home,binding.Chest,World,Traveler.PersonalChest,spare);
                if(spare.Count>0&&(shipped==null||shipped.Removed||shipped.Extra.Count!=spare.Count))
                    throw new InvalidDataException(Loc.T("单机背包已满，家中访客箱暂不可用。未覆盖原档。","Bag full and home chest unavailable. Solo save unchanged."));
                string snapshot=Personal.Snapshot(home);
                string outgoing=WriteSnapshot(SaveLoadManager.Instance,home);
                var written=RoleData.Read(outgoing);
                NativeChest.VerifyWritten(written,shipped);
                if(Personal.Snapshot(written)!=snapshot)
                    throw new InvalidOperationException(Loc.T("写入后角色核对未通过。","Character check failed after saving."));
                string stamp=Traveler.Fingerprint(outgoing);
                RememberReplica();binding.Planned=stamp;binding.PlannedPersona=current;binding.PlannedChest=shipped;StoreBinding();
                ReplaceHome(outgoing,target,old,stamp,Path.Combine(VisitorFolder,"home.previous"));
                bool first=binding.Chest==null;
                binding.Chest=shipped;binding.PlannedChest=null;
                RetireHome(stamp);binding.Persona=current;binding.Home=stamp;binding.Planned=binding.PlannedPersona="";
                StoreBinding();Exported=true;
                HomeResult=binding.Created?Loc.T("已更新独立单机角色档。","Updated your new solo save."):Loc.T("已更新同游角色副本。","Guest copy updated.");
                if(shipped==null)HomeResult+=Loc.T(" 家中没有合适空位，访客箱留在同游。"," No space at home. Chest stays in co-op.");
                else if(shipped.Removed)HomeResult+=Loc.T(" 单机箱已拆除，保留同游私人箱。"," Solo chest removed. Private chest kept.");
                else if(first)HomeResult+=(shipped.Yard?Loc.T(" 农具架右侧已关联访客箱 #"," Linked a chest right of the tool rack #"):
                    Loc.T(" 住宅内已关联访客箱 #"," Linked an indoor chest #"))+shipped.Number+Loc.T("。",".");
                if(spare.Count>0)HomeResult+=Loc.T(" 背包已满，另有 "," Bag full. Moved ")+spare.Count+Loc.T(" 格物品转入单机访客箱。"," stacks to the solo chest.");
                PublishReplica(outgoing,stamp,old);
                return true;
            }catch(Exception e){
                Entry.Warn(Loc.T("单机进度未写回，保留访客快照","Solo sync failed. Guest snapshot kept"),e);
                HomeResult=e is InvalidOperationException or InvalidDataException?e.Message+Loc.T(" 访客档已保留。"," Guest save kept."):Loc.T("访客档已保存，写回单机失败，原档已保留。","Guest saved. Solo sync failed. Original retained.");
                return false;
            }
        }
    }

    internal static partial class Traveler
    {
        internal static string LastFingerprint=>data?.Fingerprint??"";
        internal static string CurrentFile=>data==null?null:Source(data);
        internal static void ImportedItems(){
            if(Mirroring||!Profiles.ImportedRole&&!Profiles.IncomingHome)return;
            var inv=InventoryManager.Instance;
            var bag=inv?.playerBag?.itemList;
            if(bag==null)return;
            // Items tied to another world's object dictionaries cannot safely travel.
            // Keep them in the single-player original. Mark special items as restricted.
            for(int i=0;i<bag.Count;i++){
                var x=bag[i];if(x.itemID<=0||x.itemAmount<=0)continue;
                if(Profiles.Imported&&!Personal.Portable(x)){bag[i]=default;continue;}
                if(LaneOf(x.itemID)==Lane.Special&&!data.Permits.Contains(x.itemID))data.Permits.Add(x.itemID);
            }
            EventHandler.CallUpdateInventoryUI(InventoryLocation.PlayerBagPanel);
        }
    }
}
