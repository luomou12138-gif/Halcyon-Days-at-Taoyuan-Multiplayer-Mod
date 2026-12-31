using Loc=TogetherNotice.LocalText;
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BepInEx;
using UnityEngine;
using UnityEngine.SceneManagement;
using X.Save;
using X.Transition;
using Obj=UnityEngine.Object;

namespace TaoyuanTogether
{
    // Native single-player saves are never transmitted. Visitors load a private per-farm copy.
    internal static partial class Profiles
    {
        internal static readonly string Root=Path.Combine(Paths.GameRootPath,"TaoyuanTogether_Data");
        internal static string HostFolder=>Path.Combine(Root,"Worlds");
        internal static string Farms=>Path.Combine(Root,"Farms")+Path.DirectorySeparatorChar;
        internal static string Originals=>Path.Combine(Application.persistentDataPath,"jtnxrzlm");
        internal static string VisitorFolder,SourceName,VisitorFile;
        internal static bool InVisit,Writing,Returning,Entered,Imported;
        static string localCode;
        const string Committed="visitor.save",Staged="arriving.save",Draft="writing.save";
        internal static Guid World;
        internal static double LastWrite;
        internal static string LastSaved="",HostSaved="";
        static string loadedFarm;
        internal static void ToTitle(){loadedFarm=null;HostSaved="";FarmLocker.Load(null);}
        static int savedCount;
        static double hostNext;
        internal static void Loading(string slot){
            if(!InVisit){loadedFarm=slot;HostSaved="";FarmLocker.Load(slot);}
        }
        internal static bool IsMenu=>Scenes.Id(SceneManager.GetActiveScene().name)<2;
        internal static int Import(bool force=false)
        {
            // Only native save slots, never Steam's cloud manifest or any other files.
            // Keep a marker even for an empty profile so deleting a modded slot sticks.
            string marker=Path.Combine(Root,"imported.txt");
            Directory.CreateDirectory(Farms);
            if(!force&&File.Exists(marker))return 0;
            int count=0;
            if(Directory.Exists(Originals)){
                foreach(var f in new DirectoryInfo(Originals).EnumerateFiles("*.save")){
                    if((f.Attributes&FileAttributes.ReparsePoint)!=0||!string.Equals(f.Extension,".save",StringComparison.OrdinalIgnoreCase))continue;
                    var dest=Path.Combine(Farms,CleanFile(f.Name));
                    if(File.Exists(dest))continue;
                    var tmp=dest+".initial";
                    File.Copy(f.FullName,tmp,true);File.Move(tmp,dest);
                    count++;
                }
            }
            SafeWrite(marker,DateTime.UtcNow.ToString("O"));
            Entry.Info(Loc.T("向独立存档目录补入 ","Added ")+count+Loc.T(" 个新存档。"," new saves."));
            return count;
        }
        internal static void PointMenu(MenuRecoredManager menu)
        {
            if(menu)menu.jsonFolder=creating?VisitorFolder:Farms;
        }
        internal static List<Slot> ImportAndRefresh()
        {
            try{
                int added=Import(true);
                var menu=Obj.FindObjectOfType<MenuRecoredManager>();
                if(menu){PointMenu(menu);menu.ReadAllSaveFiles();menu.UpdateSaveSlotsUI(menu.currentPage);}
                Session.I.Note(Loc.T("已导入 ","Imported ")+added+Loc.T(" 个新存档。已有同名档保持不变。"," new saves. Existing files unchanged."));
            }catch(Exception e){Entry.Warn(Loc.T("无法导入","Import failed"),e);Session.I.Note(Loc.T("导入失败，原单机档未更改。","Import failed. Your original save is safe."));}
            return Slots();
        }
        internal static void SafeWrite(string path,string text)
        {
            var tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            try{
                using(var output=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                    var bytes=Encoding.UTF8.GetBytes(text);
                    output.Write(bytes,0,bytes.Length);
                    output.Flush(true);
                }
                File.Move(tmp,path,true);
            }finally{if(File.Exists(tmp))File.Delete(tmp);}
        }
        static Guid ReadId(string file)
        {
            if(File.Exists(file))return Guid.ParseExact(File.ReadAllText(file).Trim(),"N");
            var id=Guid.NewGuid();SafeWrite(file,id.ToString("N"));return id;
        }
        static string Hash(string value)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
        internal static string BoxPath(string name)=>MapPath(name)+".chest";
        static string MapPath(string name)=>Path.Combine(HostFolder,"Slots",Hash(Path.GetFileName(name).ToLowerInvariant())+".id");
        // Inspect an existing farm while playing it after closing the lobby. This must
        // not create an identity for a fresh slot or associate it with a previous host.
        internal static Guid LinkedWorld()
        {
            if(InVisit || IsMenu) return Guid.Empty;
            var sv=SaveLoadManager.Instance;
            if(!sv || sv.jsonFolder!=Farms)return Guid.Empty;
            var slot=ValidName(loadedFarm)?loadedFarm:DataSlotIndex.currentSaveFileName;
            if(!ValidName(slot))return Guid.Empty;
            var path=MapPath(slot);
            return File.Exists(path)?Guid.ParseExact(File.ReadAllText(path).Trim(),"N"):Guid.Empty;
        }
        internal static string LocalKey()
        {
            if(localCode==null)localCode=ReadId(Path.Combine(Root,"player.id")).ToString("N");
            return localCode;
        }
        static string CleanFile(string name)
        {
            if(string.IsNullOrWhiteSpace(name)||!name.EndsWith(".save",StringComparison.OrdinalIgnoreCase)||name!=Path.GetFileName(name)
                ||name.Contains(':')||name.IndexOfAny(Path.GetInvalidFileNameChars())>=0)
                throw new InvalidDataException(Loc.T("游戏还没有可用的存档。","No game saves available yet."));
            return name;
        }
        internal static void OpenWorld()
        {
            var sv=SaveLoadManager.Instance;
            if(!sv||sv.jsonFolder!=Farms)throw new InvalidOperationException(Loc.T("没有进入独立同游档，本次不开房。","Load a separate co-op save before hosting."));
            var slot=CleanFile(DataSlotIndex.currentSaveFileName);
            string source=Path.Combine(sv.jsonFolder,slot);
            if(!File.Exists(source)||new FileInfo(source).Length<8192) throw new InvalidDataException(Loc.T("请先完成开场并正常保存一次，再创建房间。","Finish the intro and save normally once before hosting."));
            var id=ReadId(MapPath(slot));
            var backup=Path.Combine(Root,"Backups",id.ToString("N"));
            Directory.CreateDirectory(backup);
            var dest=Path.Combine(backup,DateTime.UtcNow.ToString("yyyyMMdd_HHmmss_fff")+".save");
            File.Copy(source,dest,false);
            // Only rotate snapshots made by this mod, never the original slot.
            foreach(var f in new DirectoryInfo(backup).GetFiles("????????_??????_???.save").OrderByDescending(f=>f.Name).Skip(6))
                if(System.Text.RegularExpressions.Regex.IsMatch(f.Name,@"^\d{8}_\d{6}_\d{3}\.save$")){try{f.Delete();}catch(IOException){}}
            World=id;SourceName=slot;loadedFarm=slot;hostNext=0;
        }
        internal static void LinkSave(string file)
        {
            if(InVisit || !ValidName(file))return;
            var slot=CleanFile(file);
            var sv=SaveLoadManager.Instance;
            if(!sv||sv.jsonFolder!=Farms||!File.Exists(Path.Combine(Farms,slot)))return;
            // Native Save As can create another slot after the room has already closed.
            Guid link=World;
            if(link==Guid.Empty&&!string.IsNullOrWhiteSpace(loadedFarm)&&File.Exists(MapPath(loadedFarm)))
                link=ReadId(MapPath(loadedFarm));
            if(link!=Guid.Empty){
                string idPath=MapPath(slot);
                if(!File.Exists(idPath))SafeWrite(idPath,link.ToString("N"));
                else if(ReadId(idPath)!=link)throw new InvalidOperationException(Loc.T("该存档属于另一座农场。","This save belongs to another farm."));
                LinkMarket(loadedFarm,slot);
                SourceName=loadedFarm=slot;
            }
            try{FarmLocker.SavedAs(slot);}catch(Exception e){Entry.Warn("Guest chest Save As",e);}
            savedCount++;HostSaved=DateTime.Now.ToString("HH:mm:ss");
        }
        // Native collectors search globally, even in completely unfurnished scenes.
        // An online guest can skip only an already empty category with no component
        // on this map. Count inactive children too, so dynamic or hidden work sites
        // take the native path. Never skip removal of the last recorded piece.
        static (bool furniture,bool sites) NeededCollectors(Session room,X.Craft.CraftingManager craft)
        {
            if(!InVisit||!room.Client||Traveler.Mirroring||!Scenes.Visible(room.Scene))return (true,true);
            try{
                var scene=SceneManager.GetActiveScene();
                string key=Scenes.Keys[room.Scene];
                if(!scene.isLoaded||scene.name!=key||craft.itemParent.gameObject.scene.name!=key||
                    scene.rootCount<=0||scene.rootCount>4500)return (true,true);
                for(int i=0;i<SceneManager.sceneCount;i++){
                    var loaded=SceneManager.GetSceneAt(i);
                    if(loaded.isLoaded&&loaded.name!=key&&Scenes.Visible(Scenes.Id(loaded.name)))return (true,true);
                }
                var list=craft.sceneFurnitureDict;
                var sites=craft.sceneUnderBuildingFurnitureDict;
                bool f=list==null||!list.ContainsKey(key)||list[key]?.Count!=0;
                bool b=sites==null||!sites.ContainsKey(key)||sites[key]?.Count!=0;
                if(f&&b)return (true,true);
                var roots=scene.GetRootGameObjects();
                if(roots==null||roots.Length!=scene.rootCount)return (true,true);
                foreach(var go in roots){
                    if(!go)return (true,true);
                    if(!f&&go.GetComponentInChildren<Furniture>(true))f=true;
                    if(!b&&go.GetComponentInChildren<BuildingCounter>(true))b=true;
                    if(f&&b)break;
                }
                return (f,b);
            }catch{return (true,true);}
        }
        // SaveLoadManager serializes managers as-is. A desk collects scene state first.
        // Do the same for an in-place checkpoint, without firing a scene unload.
        static void CollectScene(Session room)
        {
            var craft=X.Craft.CraftingManager.Instance;
            if(craft&&craft.itemParent){
                var needed=NeededCollectors(room,craft);
                if(needed.furniture){craft.GetAllSceneFurnitures();}
                if(needed.sites){craft.GetAllSceneUnderBuildingFurnitures();}
            }
            var items=X.Inventory.ItemManager.Instance;
            var current=room.Player?.currentScene;
            if(items&&current!=null&&current.sceneName==Scenes.Keys[room.Scene])items.GetAllSceneItems(current);
        }
        internal static bool SaveFarm()
        {
            var room=Session.I;
            if(!room.Host||InVisit||Writing||!room.CanSave||room.Scene!=Scenes.Farm||room.Player.currentGameState!=MainGameState.Playing||!HandReady(false)){
                room.Note(Loc.T("请先回到农场，能自由走动时再另存。","Return to the farm and wait until you can move to save."));return false;
            }
            if(Session.Now<hostNext){room.Note(Loc.T("刚刚另存过，请稍后再试。","Just saved. Please wait."));return false;}
            long timer=Traffic.Start;
            var sv=SaveLoadManager.Instance;var tm=TransitionManager.Instance;
            if(!sv||!tm||sv.jsonFolder!=Farms)return false;
            int before=savedCount;
            var oldType=tm.saveType;var oldScene=tm.tableSaveScene;
            try{
                hostNext=Session.Now+5;Writing=true;
                tm.TableSaveScene=Scenes.Keys[room.Scene];
                tm.SaveType=SaveType.Table;
                CollectScene(room);
                sv.Save(SaveType.Table);
                if(before==savedCount){room.Note(Loc.T("尚未收到写入确认，请检查同游存档。","Save not confirmed. Check your co-op files."));return false;}
                room.Note(Loc.T("已另存同游进度，下次请读最新档。","New co-op save made. Load the latest next time."));return true;
            }catch(Exception e){Entry.Warn(Loc.T("另存失败","Save as failed"),e);room.Note(Loc.T("无法另存，请检查空间，用桌案重试。","Check free space. Try again at the desk."));return false;}
            finally{room.Stats.Saved(timer);Writing=false;tm.TableSaveScene=oldScene;tm.SaveType=oldType;}
        }
        internal sealed class Slot
        {
            internal string File,Name,Label,Path,Stamp;
            internal bool Personal;
            internal MenuRecoredManager Menu;
            internal int Style;
            internal Gender Gender;
        }
        internal static List<Slot> Slots()
        {
            var result=new List<Slot>();
            if(!IsMenu)return result;
            var menu=Obj.FindObjectOfType<MenuRecoredManager>();
            if(menu==null){
                foreach(var item in Resources.FindObjectsOfTypeAll<MenuRecoredManager>()){
                    if(item && !string.IsNullOrEmpty(item.jsonFolder)){menu=item;break;}
                }
            }
            if(menu==null || string.IsNullOrEmpty(menu.jsonFolder))return result;
            if(menu.jsonFolder!=Farms){PointMenu(menu);menu.ReadAllSaveFiles();}
            if(menu.saveFiles==null || menu.saveFiles.Count==0)menu.ReadAllSaveFiles();
            for(int i=0;i<menu.saveFiles.Count;i++){
                var f=menu.saveFiles[i];
                if(f?.characterData==null || string.IsNullOrWhiteSpace(f.FileName))continue;
                var time=f.GetDataTime();
                if(string.IsNullOrWhiteSpace(time))continue; // the new-character stub has no playable world yet
                var file=CleanFile(f.FileName);
                string path=Path.Combine(menu.jsonFolder,file);
                if(!File.Exists(path)||new FileInfo(path).Length<8192)continue;
                var nickname=Packet.Clean(f.characterData.playerName,16);
                if(nickname=="")nickname=Loc.T("游人","Traveler");
                result.Add(new Slot{File=file,Menu=menu,Path=path,Name=nickname,Label=nickname+"  ·  "+time.Replace("<br>","")+"  ·  "+f.GetDataPlayTime()});
            }
            return result;
        }
        // A guest is born on this farm. The host never sends a save or a path.
        internal static Slot NewVisitor(string name,int style,Gender gender)
        {
            var menu=Obj.FindObjectOfType<MenuRecoredManager>(true);
            if(!menu || !menu.animatorData_SO)return null;
            return new Slot{Menu=menu,Name=Packet.Clean(name,8),Style=style,Gender=gender};
        }
        static CharacterCustomizationData Fresh(Slot s)
        {
            var db=s.Menu.animatorData_SO;
            var body=db.GetInitialBodyAnimators();
            var hair=db.GetInitialDecorativeParts(DecorativePartName.Hair);
            var eyes=db.GetInitialDecorativeParts(DecorativePartName.Eye);
            var brows=db.GetInitialDecorativeParts(DecorativePartName.Eyebrow);
            var cloth=db.GetInitialClothesAnimators();
            int k=Math.Clamp(s.Style,0,99);
            var c=new CharacterCustomizationData{
                playerName=string.IsNullOrEmpty(s.Name)?Loc.T("游人","Traveler"):s.Name,gender=s.Gender,bodyID=body[k%body.Count].animatorID,
                hairID=hair[k%hair.Count].id,eyeID=eyes[k%eyes.Count].id,eyebrowID=brows[k%brows.Count].id,
                lastClothAnimID=cloth[k%cloth.Count].animatorID
            };
            c.SetColors(new Color(.20f,.14f,.11f),new Color(.30f,.19f,.14f),new Color(.18f,.13f,.12f));
            return c;
        }
        static bool creating;
        internal static void Visit(Guid world,Slot slot)
        {
            if(!IsMenu || slot?.Menu==null || world==Guid.Empty)
                throw new InvalidOperationException(Loc.T("请回到标题加入。","Join from the title screen."));
            World=world;SourceName=null;
            VisitorFolder=VisitorDirectory(world);
            Directory.CreateDirectory(VisitorFolder);
            Traveler.Prepare(false);
            VisitorFile=Committed;
            var path=Path.Combine(VisitorFolder,VisitorFile);
            Imported=!File.Exists(path);
            OpenHome(slot,Imported);
            if(Imported){
                VisitorFile=Staged;
                path=Path.Combine(VisitorFolder,Staged);
                if(File.Exists(path))File.Move(path,path+".previous",true);
                if(ImportedRole)BackupCopy(Template,path);
                else{
                    var character=Fresh(slot);
                    var menu=slot.Menu;
                    try{
                        creating=true;menu.jsonFolder=VisitorFolder;
                        menu.CreatNewRecord(character,Staged);
                    }finally{creating=false;menu.jsonFolder=Farms;}
                }
                if(!File.Exists(path)||new FileInfo(path).Length==0)
                    throw new IOException(Loc.T("未能创建独立访客角色。","Couldn't create a separate guest."));
            }
            if(!Imported||ImportedRole)Personal.Preflight(RoleData.Read(path));
            InVisit=true;Writing=Returning=Entered=false;LastWrite=Session.Now;
            LastSaved=Imported?Loc.T("首次到访","First visit"):File.GetLastWriteTime(path).ToString("HH:mm:ss");
            DataSlotIndex.SetSelectSaveFileName(VisitorFile);
            slot.Menu.StartCoroutine(slot.Menu.LoadPersistantScene());
        }
        internal static void ConfirmArrival()
        {
            if(!InVisit||Entered||VisitorFile!=Staged)return;
            File.Move(Path.Combine(VisitorFolder,Staged),Path.Combine(VisitorFolder,Committed));
            VisitorFile=Committed;
            DataSlotIndex.SetSelectSaveFileName(Committed);
        }
        internal static void Redirect(SaveLoadManager sv)
        {
            sv.jsonFolder=InVisit&&!string.IsNullOrEmpty(VisitorFolder)?VisitorFolder:Farms;
        }
        internal static bool CanWrite(SaveLoadManager sv,string file)
        {
            if(!InVisit)return sv.jsonFolder==Farms && ValidName(file);
            return (Writing&&file==Draft||writingHome&&file==TransferDraft)&&sv.jsonFolder==VisitorFolder;
        }
        internal static bool ValidName(string name)
        {
            if(string.IsNullOrEmpty(name))return false;
            return name==Path.GetFileName(name)&&name.IndexOfAny(Path.GetInvalidFileNameChars())<0&&name.EndsWith(".save",StringComparison.OrdinalIgnoreCase);
        }
        // An open barter shop holds real player stock outside the bag. The
        // native close path returns only unaccepted offers on both sides.
        // Do not close the panel to service an ordinary periodic checkpoint.
        static bool ShopReady(Session room,bool leaving)
        {
            try{
                var manager=Obj.FindObjectOfType<X.Inventory.InventoryPanelManager>(true);
                if(!manager||!manager.isTrading)return room.Player.currentGameState!=MainGameState.NPCTrading;
                if(!leaving||room.Outstanding)return false;
                var ui=manager.npcTradeUI;
                if(!ui||!ui.gameObject.activeInHierarchy||ui.currentPanel!=NPCTradeType.Trade)return false;
                var trade=ui.trade_TradePanel;
                if(!trade||!trade.gameObject.activeInHierarchy)return false;
                if(trade.confirmationPopup&&trade.confirmationPopup.activeInHierarchy)trade.CloseDoubleCheckPanelUI();
                if(!ui.CheckClosable())return false;
                manager.CloseTradingPanel();
                return !manager.isTrading&&room.CanSave;
            }catch(Exception ex){Entry.Warn(Loc.T("退出前归还交换台物品","Return shop offers before leaving"),ex);return false;}
        }
        // Picking up a stack really removes it from the native inventory.
        // The cursor is not included in a table save. Do not take it from
        // the player during play. On exit use the exact native close path.
        static bool HandReady(bool leaving)
        {
            try{
                var panel=Obj.FindObjectOfType<X.Inventory.InventoryUI>(true);
                if(!panel||panel.handSlot?.isHoldingItem!=true)return true;
                if(!leaving)return false;
                var hand=panel.handSlot;
                if(hand.itemDetails==null||hand.amount<=0)return false;
                int id=hand.itemDetails.itemID;
                var inv=X.Inventory.InventoryManager.Instance;
                if(!inv||id<=0)return false;
                bool bag=hand.sourceSlotType==SlotType.Bag;
                long needed=bag?(long)inv.GetBagAmount(id)+hand.amount:0;
                if(!panel.IsReturningItemWhenClosing()||panel.handSlot?.isHoldingItem==true)return false;
                return !bag||inv.GetBagAmount(id)==needed;
            }catch(Exception ex){Entry.Warn("退出前归还手持物品",ex);return false;}
        }
        // A gift placed in the native selection tray is only a preview.
        // Its item is still in the real bag. Never submit it on shutdown
        // and never treat unrelated OtherUI states as safe save points.
        static bool SelectingGift()
        {
            try{
                var panel=Obj.FindObjectOfType<X.Inventory.InventoryPanelManager>(true);
                return panel&&panel.isOpenGifting&&!panel.isTrading&&!panel.isOpenMarriageGiftPanel&&
                    panel.giftingPanel&&panel.giftingPanel.gameObject.activeInHierarchy;
            }catch(Exception e){Entry.Warn("退出前检查赠礼窗口",e);return false;}
        }
        internal static bool Checkpoint(bool show,Action<string> beforeCommitFingerprint=null,bool leaving=false)
        {
            var room=Session.I;
            // A plain conversation, like the pause menu, can close while the
            // last completed actions are still unsaved. Only the normal trade
            // counter may be dismissed here, never a pending world change,
            // crafting order, cutscene, minigame or transition.
            bool paused=leaving&&room.Player&&
                (room.Player.currentGameState is MainGameState.PausePanel or MainGameState.NPCTalking or MainGameState.NPCTrading||
                 room.Player.currentGameState==MainGameState.OtherUI&&SelectingGift())&&
                !room.Outstanding&&
                Scenes.Visible(room.Scene)&&!room.Player.isHurting&&TransitionManager.Instance&&!TransitionManager.Instance.isFade&&
                room.Farm.Pending==0&&!room.Farm.Finalizing&&!room.Clock.Locked;
            if(!InVisit||!Entered||Returning || (!room.CanSave&&!paused) || Writing){
                if(show)room.Note(Loc.T("请在可以自由走动时保存访客进度。","Save when you can move freely."));
                return false;
            }
            long timer=Traffic.Start;
            var sv=SaveLoadManager.Instance;
            var tm=TransitionManager.Instance;
            if(!sv||!tm||sv.jsonFolder!=VisitorFolder)return false;
            if(!HandReady(leaving)){
                if(show)room.Note(Loc.T("请先把鼠标上的物品放回背包，再保存。","Put the held item back in your bag before saving."));
                return false;
            }
            if(!ShopReady(room,leaving)){
                if(show)room.Note(Loc.T("请先关掉交易窗口，再保存。","Close the trade window before saving."));
                return false;
            }
            var oldType=tm.saveType;var oldScene=tm.tableSaveScene;
            try{
                Writing=true;
                Traveler.FinishPendingCommit();
                tm.TableSaveScene=Scenes.Keys[room.Scene];
                tm.SaveType=SaveType.Table;
                CollectScene(room);
                var data=sv.GetDataSlot(SaveType.Table);
                MineCheckpoint(data,room.Scene);
                Personal.VerifyRole(data);
                Personal.VerifyContainers(Personal.Inventory(data));
                string path=Path.Combine(VisitorFolder,VisitorFile);
                string draft=Path.Combine(VisitorFolder,Draft);
                if(File.Exists(draft))File.Move(draft,draft+".old",true);
                sv.SaveToFile(Draft,data,SaveType.Table);
                if(!File.Exists(draft)||new FileInfo(draft).Length<8192)
                    throw new IOException(Loc.T("未写入联机角色档","Co-op character save not written"));
                // Never publish a new journal against a short or unwritten slot.
                using(var flush=new FileStream(draft,FileMode.Open,FileAccess.Write,FileShare.Read))flush.Flush(true);
                if(File.Exists(path))BackupCopy(path,Path.Combine(VisitorFolder,Traveler.Mirroring?"mirror.previous.save":"previous.save"));
                // The item receipt and cargo journal refer to this same closed file.
                string fingerprint=Traveler.Fingerprint(draft);
                beforeCommitFingerprint?.Invoke(fingerprint);
                Traveler.Stage(fingerprint);
                File.Move(draft,path,true);Traveler.Commit();room.CheckpointDone();Exported=false;
                try{MarkPersonalSave();}catch(Exception e){Entry.Warn(Loc.T("单机绑定尚未提交","Solo link not committed"),e);}
                LastWrite=Session.Now;
                LastSaved=DateTime.Now.ToString("HH:mm:ss");
                if(show)room.Note(Traveler.Mirroring?Loc.T("已保存离线镜像、背包和访客箱。","Offline mirror, bag and chest saved."):Loc.T("已保存本农场的访客角色、背包和访客箱。","Guest, bag and chest saved for this farm."));
                return true;
            }catch(Exception e){
                LastWrite=Session.Now-60;
                Entry.Warn(Loc.T("联机角色保存失败","Guest save failed"),e);room.Note(Loc.T("访客存档失败，单机档未改动。","Guest save failed. Solo save unchanged."));return false;
            }
            finally{
                room.Stats.Saved(timer);Writing=false;tm.TableSaveScene=oldScene;tm.SaveType=oldType;
                if(DataSlotIndex.currentSaveFileName!=VisitorFile)DataSlotIndex.SetSelectSaveFileName(VisitorFile);
            }
        }
        internal static void Reset()
        {
            Traveler.Clear();ClearHome();World=Guid.Empty;VisitorFolder=VisitorFile=SourceName=null;
            InVisit=Writing=Returning=Entered=Imported=false;
        }
    }
}
