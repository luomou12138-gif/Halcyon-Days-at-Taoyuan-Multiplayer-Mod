using Loc=TogetherNotice.LocalText;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using UnityEngine;
using X.Map;
using X.Save;
using X.Quest;
using X.Transition;
using X.Inventory;
using X.Skill;
using TaoyuanTogether;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
[assembly:AssemblyTitle("Taoyuan Together")]
[assembly:AssemblyVersion("0.7.3.2")]
[assembly:AssemblyInformationalVersion("0.7.3.2-test")]
namespace TaoyuanTogether
{
    [BepInPlugin("com.taoyuan.together", "Taoyuan Together", "0.7.3.2")]
    [BepInProcess("-X-.exe")]
    public sealed class Entry:BasePlugin
    {
        static ManualLogSource log;
        internal static byte[] Build;
        static Harmony hooks;
        public override void Load()
        {
            log=Log;
            try{
                string root=Paths.GameRootPath;
                using var sha=SHA256.Create();
                using var f=File.OpenRead(Path.Combine(root,"GameAssembly.dll"));
                using var meta=File.OpenRead(Path.Combine(root,"-X-_Data","il2cpp_data","Metadata","global-metadata.dat"));
                Build=sha.ComputeHash(f).Take(8).Concat(sha.ComputeHash(meta).Take(8)).ToArray();
                if(Convert.ToHexString(Build)!="690F13538891A1754A084862CF84E0B2"){
                    log.LogWarning(Loc.T("此版模组与游戏版本不匹配，未加载。","This mod does not match the game build. Mod skipped."));return;
                }
                Fields.PrepareCodec();
                Profiles.Import();
                hooks=new Harmony("com.taoyuan.together");
                Hooks.Attach(hooks);
                Session.I=new Session();
                Wire.Diagnostics=e=>log.LogWarning(Loc.T("直连握手未完成 ","Direct connection setup incomplete ")+e.GetType().Name);
                AddComponent<Heartbeat>();
                Info(Loc.T("已就绪。F2 打开联机面板。游戏指纹 ","Ready. F2 opens multiplayer. Game build ")+Convert.ToHexString(Build));
            }catch(Exception e){
                try{hooks?.UnpatchSelf();}catch{}
                log.LogError(Loc.T("未启用联机，游戏接口不匹配。","Multiplayer disabled. Game interface mismatch.")+e);
            }
        }
        internal static void Info(string s)=>log?.LogInfo(s);
        internal static void Warn(string s,Exception e=null)=>log?.LogWarning(s+(e==null?"":" "+e));
    }

    public sealed class Heartbeat:MonoBehaviour
    {
        public Heartbeat(IntPtr ptr):base(ptr){}
        static double logNext;
        public void Update(){try{Session.I.Update();}catch(Exception e){Problem(e,"Update");}}
        public void LateUpdate(){try{Session.I.LateUpdate();}catch(Exception e){Problem(e,"LateUpdate");}}
        public void OnGUI(){try{Session.I.Panel.Draw();}catch(Exception e){Problem(e,"OnGUI");}}
        public void OnApplicationQuit(){Session.I?.Shutdown();}
        static void Problem(Exception e,string stage)
        {
            if(Session.Now<logNext)return;
            logNext=Session.Now+8;Entry.Warn(stage,e);
        }
    }

    internal static partial class Hooks
    {
        internal static void Attach(Harmony h)
        {
            void Patch(Type type,string method,string pre=null,string post=null,Type[] signature=null)
            {
                var m=AccessTools.Method(type,method,signature)??throw new MissingMethodException(type.FullName,method);
                h.Patch(m,pre==null?null:new HarmonyMethod(typeof(Hooks),pre),
                          post==null?null:new HarmonyMethod(typeof(Hooks),post));
            }
            Patch(typeof(MenuRecoredManager),"Awake",null,nameof(MenuPath));
            Patch(typeof(MenuRecoredManager),"Start",nameof(MenuPath));
            Patch(typeof(MenuRecoredManager),"ReadAllSaveFiles",nameof(MenuPath));
            Patch(typeof(MenuRecoredManager),"CreatNewRecord",nameof(MenuPath));
            Patch(typeof(SaveLoadManager),"Awake",null,nameof(Redirect));
            Patch(typeof(SaveLoadManager),"Load",nameof(BeforeLoad));
            Patch(typeof(InventoryManager),"RestoreData",nameof(PrepareRack));
            Patch(typeof(X.Craft.CraftingManager),"OnAfterSceneLoadEvent",nameof(PrepareYard));
            Patch(typeof(SaveLoadUtils),"CreateSaveFileInfo",nameof(InspectRole));
            Patch(typeof(SaveLoadManager),"Save",nameof(NativeSave));
            Patch(typeof(SaveLoadManager),"SystemSave",nameof(OriginalOnly));
            Patch(typeof(SaveLoadManager),"CopySave",nameof(OriginalOnly));
            Patch(typeof(SaveLoadManager),"DeleteSave",nameof(DeleteOnlyHere));
            Patch(typeof(SaveLoadManager),"SaveToFile",nameof(SafePath),nameof(Saved));
            Patch(typeof(AchievementManager),"SyncAchievementsToSteam",nameof(OriginalOnly));
            Patch(typeof(AchievementManager),"Unlock",nameof(OriginalOnly));
            Patch(typeof(TimeManager),"FixedUpdate",nameof(LocalClock));
            // Leave all native map methods untouched. The pause event is also fired by Esc.
            foreach(string method in new[]{"Update","FixedUpdate","OnGameQuarterTimeEvent"})
                Patch(typeof(NPCMovement),method,nameof(LocalMovement));
            foreach(string method in new[]{"CheckVisiable","SetActiveInScene","SetInactiveInScene"})
                Patch(typeof(NPCMovement),method,null,nameof(VisibilityUpdated));
            Patch(typeof(EventHandler),"CallInteractWithNPCEvent",null,nameof(TalkingTo));
            Patch(typeof(EventHandler),"CallCloseDialogueUIEvent",null,nameof(ConversationClosed));
            Patch(typeof(EventHandler),"CallPlayerSleepEvent",nameof(Rest));
            Patch(typeof(CountContributeCanvasUI),"Update",nameof(VisitorSummary));
            Patch(typeof(EventHandler),"CallBackToMenuEvent",nameof(BackToMenu));
            Patch(typeof(CursorManager),"HandleToolUsage",nameof(InputFree));
            Patch(typeof(Player),"PlayerInput",nameof(PlayerInput));
            foreach(var keyMethod in new[]{"GetKeyDown","GetKeyUp","GetKey"})
                Patch(typeof(GameInputManager),keyMethod,nameof(Keys));
            Patch(typeof(X.Inventory.Item),"Init",nameof(ItemInit));
            Patch(typeof(ItemPickUp),"OnTriggerEnter2D",nameof(ItemTrigger));
            Patch(typeof(InventoryManager),"AddItemFromScene",nameof(ItemToBag));
            Patch(typeof(InventoryManager),"OnRemoveItemInBagEvent",nameof(Cost));
            Patch(typeof(InventoryManager),"OnLearnBlueprintEvent",null,nameof(BookLearned));
            Patch(typeof(GamePrefsSettingsManager),"UpdateGameSettingsPref",null,nameof(MiniOptions));
            Patch(typeof(PlayerPrefs),"GetInt",null,nameof(MiniPref),new[]{typeof(string)});
            Patch(typeof(PlayerPrefs),"GetInt",null,nameof(MiniPref),new[]{typeof(string),typeof(int)});
            Patch(typeof(ToolBlueprint),"Use",nameof(MiniStart),nameof(MiniEnd));
            Patch(typeof(CookingGamesManager),"OnCookingGameEvent",nameof(MiniStart),nameof(MiniEnd));
            Patch(typeof(TangramGameManager),"OnTangramGameEvent",nameof(MiniStart),nameof(MiniEnd));
            Patch(typeof(HerbGameManager),"OnFindHerbGameEvent",nameof(MiniStart),nameof(MiniEnd));
            Patch(typeof(CookingGamesManager),"LearnCookbookEvent",nameof(CookbookFinished));
            Patch(typeof(EventHandler),"CallRemoveItemInBagEvent",nameof(Cost));
            Patch(typeof(QuestManager),"ActualFinishQuest",nameof(QuestFinish),nameof(QuestFinished));
            Patch(typeof(QuestManager),"TakeQuest",null,nameof(QuestTaken));
            Patch(typeof(MarriageProcess_NPCSelect),"GetNPCSelectable",null,nameof(FilterAvailable));
            Patch(typeof(X.Timeline.TimelineManager),"CheckPlayable",null,nameof(Matchmaker));
            Patch(typeof(MarriageProcess_NPCSelect),"ConfirmEvent",nameof(Choose),nameof(AfterWedding));
            Patch(typeof(MarriageProcessManager),"SetTargetNPC",nameof(SetTarget),nameof(AfterWedding));
            Patch(typeof(MarriageProcessManager),"ScheduledWedding",nameof(Wedding),nameof(AfterWedding));
            Patch(typeof(MarriageProcessManager),"FinalizeWeddingEvent",nameof(Wedding),nameof(AfterWedding));
            foreach(var type in new[]{typeof(ToolHoe),typeof(ToolShovel),typeof(ToolBucket),typeof(ToolSeed),typeof(ToolBasket),typeof(ToolManure)})
                Patch(type,"Use",nameof(Tool),nameof(ToolDone));
            Patch(typeof(MailPanelButton),"UpdateBtn",null,nameof(WelcomeTitle));
            Patch(typeof(MailPanel),"OpenMailPageEvent",null,nameof(WelcomePage));
            Patch(typeof(X.Craft.CraftingManager),"OnBuildFurnitureEvent",null,nameof(PropChange));
            Patch(typeof(X.Craft.CraftingManager),"OnBuildFarmBuildingEvent",null,nameof(PropChange));
            Patch(typeof(Furniture),"RemoveCheck",nameof(CanRemoveChest),null,new[]{typeof(bool)});
            Patch(typeof(Furniture),"RemoveFurniture",nameof(ProtectChest),nameof(PropChange),new[]{typeof(bool)});
            Patch(typeof(ToolTrigger),"OnTriggerEnter2D",nameof(FarmHit));
            Patch(typeof(EventHandler),"CallTransitionEvent",nameof(MineTravel));
            // Native UI navigation may dispatch the slot methods directly.
            // Protect the actual take/place paths as well as mouse events.
            foreach(string command in new[]{"OnPointerDown","SecInteractionKeyDown","RightClickEvent",
                "PickUpItem","PlaceItem","TryMergeItem","PlaceOneItem","QuickAddCurrentItemInBag"})
                Patch(typeof(SlotUI),command,nameof(LoanNoMove));
            Patch(typeof(SlotUI),"LeftClickEvent",nameof(LoanClick));
            Patch(typeof(InventoryManager),"SwitchToolBarEvent",nameof(LoanKeepRow));
            Patch(typeof(InventoryUI),"ClickOrganizeBagButton",nameof(LoanKeepRow));
            Patch(typeof(InventoryManager),"OrganizeInventoryItem",nameof(LoanOrganize));
            Patch(typeof(EventHandler),"CallItemSelectedEvent",nameof(LoanSelect),nameof(LoanSelected));
            Patch(typeof(InventoryUI),"OnUpdateInventoryUI",null,nameof(LoanDisplay));
            Patch(typeof(SlotUI),"OnPointerClick",nameof(LoanClick));
            Patch(typeof(SlotUI_ToolBar),"LeftClickEvent",nameof(LoanClick));
            Patch(typeof(SlotUI_Bag),"QuickPutEvent",nameof(LoanNoMove));
            Patch(typeof(SlotUI),"QuickAddItemInOtherBag",nameof(LoanNoMove));
            Patch(typeof(X.PlayerInfo.PlayerAttributes),"OnUpdatePlayerEquipmentAttribute",null,nameof(LoanCostume));
            Patch(typeof(X.PlayerInfo.PlayerAttributes),"GetDefensivePower",null,nameof(LoanDef));
            Patch(typeof(X.PlayerInfo.PlayerAttributes),"GetMaxHpValue",null,nameof(LoanHP));
            Patch(typeof(X.PlayerInfo.PlayerAttributes),"GetMaxEnergyValue",null,nameof(LoanEnergy));
            Patch(typeof(Enemy),"GetHurt",nameof(SharedHit));
            Patch(typeof(Boss_Lushu),"GetHurt",nameof(SharedHit));
            Patch(typeof(Enemy),"get_FullHealth",null,nameof(SharedHealth));
            Patch(typeof(Enemy),"UpdateHealthBar",null,nameof(SharedBar));
            Patch(typeof(BossEnemy),"UpdateHealthBar",null,nameof(SharedBar));
            Patch(typeof(Enemy),"SpawnHarvestItems",nameof(PrivateRoll),nameof(EndRoll));
            Patch(typeof(BossEnemy),"BossHealSkill",nameof(LeaderHeal),nameof(AfterHeal));
            Patch(typeof(BossEnemy),"DeadEvent",nameof(BossVictory));
            Patch(typeof(Boss_JiuWeiHu),"DeadEvent",nameof(BossVictory));
            Patch(typeof(Boss_FengHuang),"DeadEvent",nameof(BossVictory));
            Patch(typeof(BossRoom_Timeline),"SpawnHarvestItems",nameof(BossVictory));
            Patch(typeof(BossRoomDirectorController),"StartBossDeadAnim",nameof(BossVictory));
            Patch(typeof(Mine_Treasure),"GetTreasure",nameof(Treasure));
            Patch(typeof(BossRoomDirectorController),"FirstTimeEnteringBossRoom",nameof(PrepareBoss));
            Patch(typeof(MineRoomGenerator),"OnMineRoomTransitionEvent",nameof(GoingToRoom));
            Patch(typeof(MineRoomGenerator),"CoreGenerationLogic",nameof(MineStart),nameof(MineBuilt));
            Patch(typeof(MineRoomGenerator),"GenerateItems",nameof(MineSpawn),nameof(MineSpawned));
            Patch(typeof(MineMapUI),"OnGenerateMineMap",null,nameof(MineMap));
            Patch(typeof(MineMapUI),"OnMineMiniMapTransitionEvent",null,nameof(ChamberChanged));
            Patch(typeof(Mine_Door),"UnlockDoor",nameof(UnlockMine));
            Patch(typeof(Mine_Teleport),"OnTriggerEnter2D",nameof(CheckMineEntry));
            Patch(typeof(Stone),"ProcessToolAction",nameof(StoneHit));
            Patch(typeof(Stone_MultiTool),"MultiToolHarvestItem",nameof(ClearMine));
            Patch(typeof(global::Tree),"ProcessToolAction",nameof(TreeHit));
            Patch(typeof(SkillManager),"GetEXP",nameof(SkillGain));
            foreach(string method in new[]{"UpdateTileDetails","ResetTile","SetWaterGround","SetDigGround","SetManureGround"})
                Patch(typeof(GridMapManager),method,null,nameof(Dirty));
            // Crop and Flower share a native drop routine in this game build.
            // Capture the common spawn event once. Never detour the two aliases.
            Patch(typeof(Crop),"AfterSpawnEvent",nameof(CropChanged));
            Patch(typeof(Flower),"AfterSpawnEvent",nameof(FlowerChanged));
            Patch(typeof(X.CropPlant.PlantManager),"DisplayFlower",null,nameof(FlowerShown));
            Patch(typeof(EventHandler),"CallInstantiateItemInScene",nameof(Spawn),null,new[]{typeof(int),typeof(Vector3),typeof(Vector3),typeof(int)});
            Patch(typeof(EventHandler),"CallHarvestAtPlayerPosition",nameof(DirectLoot),null,new[]{typeof(int),typeof(int)});
            Patch(typeof(InventoryManager),"WearingEquipment",nameof(Wear));
            Patch(typeof(ToolUseItem),"Use",nameof(AllowItem));
            Patch(typeof(X.Timeline.TimelineManager),"PlayCutscene",nameof(AllowStory));
            Patch(typeof(X.Timeline.TimelineManager),"StartTimeline",nameof(ResumePlayingStory));
            Patch(typeof(X.Timeline.TimelineManager),"CheckPlayableAfterSleep",null,nameof(CheckStory));
            Patch(typeof(ToolController),"UseTool",nameof(AllowTool));
            Patch(typeof(ToolController),"UseQKeyTool",nameof(AllowTool));
        }
        static Session S=>Session.I;
        static bool MineTravel(string __0)=>S?.Mine.CheckTravel(__0)??true;
        static void MineStart(MineRoomGenerator __instance,out MineParty.SeedScope __state){
            __state=default;
            try{S?.Mine.Begin(__instance,ref __state);}catch(Exception e){__state.Restore();Entry.Warn(Loc.T("矿区引用","Mine reference"),e);}
        }
        static void MineBuilt(MineRoomGenerator __instance,MineParty.SeedScope __state){
            __state.Restore();
            try{if(S?.Active==true)S.Mine.Built(__instance);}catch(Exception e){Entry.Warn(Loc.T("矿区布局","Mine layout"),e);}
        }
        static void MineSpawn(MineRoomGenerator __instance,Mine_Room __0,out MineParty.SeedScope __state){
            __state=default;
            try{S?.Mine.BeforeItems(__instance,__0,ref __state);}catch(Exception e){__state.Restore();Entry.Warn(Loc.T("矿室引用","Room reference"),e);}
        }
        static void MineSpawned(MineRoomGenerator __instance,Mine_Room __0,MineParty.SeedScope __state){
            __state.Restore();
            try{if(S?.Active==true)S.Mine.Spawned(__instance,__0);}catch(Exception e){Entry.Warn(Loc.T("矿室布局","Room layout"),e);}
        }
        static void MineMap(MineMapUI __instance){if(S!=null)S.Mine.Map=__instance;}
        static void ChamberChanged(MineMapUI __instance,int __0){if(S!=null){S.Mine.Map=__instance;S.Mine.Reached(__0);}}
        static void MenuPath(MenuRecoredManager __instance)=>Profiles.PointMenu(__instance);
        static bool DeleteOnlyHere(SaveLoadManager __instance,string __0)=>!Profiles.InVisit&&__instance.jsonFolder==Profiles.Farms&&Profiles.ValidName(__0);
        static void Redirect(SaveLoadManager __instance)=>Profiles.Redirect(__instance);
        static void InspectRole(string __0,X.Save.DataSlot __2)=>RoleData.ReadSlot(__0,__2);
        static void PrepareYard(X.Craft.CraftingManager __instance){
            if(Profiles.InVisit)return;
            try{ChestIdentity.PrepareYard(__instance,()=>Profiles.Root);}
            catch(Exception ex){Entry.Warn(Loc.T("核对访客箱位置","Check linked chest placement"),ex);}
        }
        static void PrepareRack(X.Save.GameSaveData __0){
            try{
                bool repaired=Profiles.InVisit?ChestIdentity.CompleteRack(__0):
                    ChestIdentity.RepairLinkedRack(__0,()=>Profiles.Root);
                if(repaired)Entry.Info("Restored missing starter rack metadata for the linked character.");
            }catch(Exception ex){Entry.Warn("核对访客农具架",ex);}
        }
        static bool BeforeLoad(SaveLoadManager __instance,ref string __0)
        {
            Welcome.Reset();Profiles.Redirect(__instance);
            if(!Profiles.InVisit){
                if(__instance.jsonFolder!=Profiles.Farms||!Profiles.ValidName(__0))return false;
                Profiles.Loading(__0);return true;
            }
            if(__0!=Profiles.VisitorFile||__instance.jsonFolder!=Profiles.VisitorFolder)return false;
            try{Profiles.PrepareRoleLoad(__instance,ref __0);}
            catch(Exception e){Entry.Warn(Loc.T("载入个人进度失败","Could not load character progress"),e);Profiles.LoadError=true;}
            return true;
        }
        static bool OriginalOnly()=>!Profiles.InVisit;
        static bool NativeSave(){
            if(Traveler.Mirroring)Traveler.SaveSoon();
            return !Profiles.InVisit;
        }
        static bool Wear(InventoryManager __instance,int __0){
            var list=__instance?.playerBag?.itemList;
            return !Profiles.InVisit||list==null||__0<0||__0>=list.Count||Traveler.CanUse(list[__0].itemID);
        }
        static bool AllowItem(ValidationResults __0)=>Traveler.CanUse(__0?.itemDetails?.itemID??0);
        static bool AllowStory(int __0)=>Traveler.CanPlay(__0);
        // The help book can outlive the cutscene that opened it on arrival.
        // Its Escape path then tries to resume a director with an invalid graph.
        // Leave legitimate paused stories and all solo play to the game.
        static bool ResumePlayingStory(X.Timeline.TimelineManager __instance){
            if(S?.Online!=true&&!Profiles.InVisit)return true;
            if(!__instance||!__instance.currentTimelineIsDone||__instance.currentTimeline!=null)return true;
            var director=__instance.currentDirector;
            return director&&director.playableGraph.IsValid();
        }
        static void CheckStory(ref TimelineDetails __result){if(__result!=null&&!Traveler.CanPlay(__result.timelineID))__result=null;}
        static bool SafePath(SaveLoadManager __instance,string __0)=>Profiles.CanWrite(__instance,__0);
        static void Saved(string __0)
        {
            try{if(S!=null && !Profiles.InVisit)Profiles.LinkSave(__0);}
            catch(Exception e){Entry.Warn(Loc.T("保存农场标识失败","Could not save farm ID"),e);}
        }
        static void VisibilityUpdated(NPCMovement __instance)=>S?.Village.VisibilityUpdated(__instance);
        static bool LocalMovement(NPCMovement __instance)=>S?.Village.Owns(__instance)!=true;
        static bool LocalClock()=>!Profiles.InVisit || !Profiles.Entered || Traveler.Mirroring;
        static bool Rest(SleepType __0)=>S?.TrySleep(__0)??true;
        static bool VisitorSummary()=>S?.Clock.HoldSummary!=true;
        static bool BackToMenu()=>S?.OnBackToMenu()??true;
        static bool CanRemoveChest(Furniture __instance,ref bool __result){
            if(!NativeChest.Linked(__instance))return true;
            __result=false;return false;
        }
        static bool ProtectChest(Furniture __instance)=>!NativeChest.Linked(__instance);
        static void PropChange()=>S?.Farm.PropChanged();
        static bool InputFree()=>S?.Panel.BlockInput!=true;
        static bool PlayerInput(Player __instance)
        {
            if(InputFree())return true;
            __instance.inputX=__instance.inputY=0;
            __instance.movementInput=Vector2.zero;
            return false;
        }
        static void ItemInit(X.Inventory.Item __instance)=>S?.World.Initialized(__instance);
        static bool ItemTrigger(Collider2D __0)=>S?.World.AllowTrigger(__0)??true;
        static bool ItemToBag(X.Inventory.Item __0)=>S?.World.AllowNative(__0)??true;
        static void BookLearned(int __0)=>Traveler.LearnedBook(__0);
        static void CookbookFinished(CookingGamesManager __instance)=>Traveler.LearnedBook(__instance?.currentCookingDetails?.blueprintID??0);
        static bool Cost(int __0,int __1)=>S?.World.CoverCost(__0,__1)!=true;
        static bool Keys(ref bool __result)
        {
            if(InputFree())return true;
            __result=false;
            return false;
        }
        static bool QuestFinish(QuestManager __instance,int __0)=>Traveler.CanComplete(__0)&&(S?.Journal.Finishing(__instance,__0)??true);
        static void QuestFinished(int __0)=>S?.Journal.Finished(__0);
        static void QuestTaken(int __0)=>S?.Journal.Taken(__0);
        static void FilterAvailable(MarriageProcess_NPCSelect __instance,Il2CppStructArray<bool> __result)=>S?.Bonds.Filter(__instance,__result);
        static void Matchmaker(ref int __result){
            if(!Traveler.CanPlay(__result)){__result=-1;return;}
            if(S!=null && !S.Bonds.CanEnterMatchmaker(__result)){
                __result=-1;S.Note(S.Online?Loc.T("当前没有可登记的对象，提亲任务会保留。","No eligible match. Your proposal quest stays open."):Loc.T("同游婚约仍有效，请开房查看「同行」。","Your engagement is active. Host the farm and check Party."));
            }
        }
        static bool Choose(MarriageProcess_NPCSelect __instance)=>S?.Bonds.Confirm(__instance)??true;
        static bool SetTarget(int __0)=>S?.Bonds.CheckTarget(__0)??true;
        static bool Wedding()=>S?.Bonds.CheckWedding()??true;
        static void AfterWedding(){
            if(S?.Online!=true)return;
            S.Bonds.Refresh();if(S.Client)S.SaveSoon();
        }
        static bool Tool(ValidationResults __0,Vector2 __1)=>S?.Farm.BeforeTool(__0,__1)??true;
        static void ToolDone(ValidationResults __0)=>S?.Farm.AfterTool(__0);
        static bool Spawn(int __0,int __3)=>S?.Farm.TakeLoot(__0,__3)!=true;
        static bool DirectLoot(int __0,int __1)=>S?.Farm.TakeLoot(__0,__1)!=true;
        static bool AllowTool(ValidationResults __0){if(S?.Mine.BindWeapon(__0)==false||!AllowItem(__0))return false;S?.Looks.Aim(__0);return S?.Farm.Allow(__0)??true;}
        static bool FarmHit(ToolTrigger __instance,Collider2D __0)=>S?.Farm.Hit(__instance,__0)??true;
        static bool CheckMineEntry(Mine_Teleport __instance,Collider2D __0)=>S?.Mine.MayCross(__instance,__0)!=false;
        static bool UnlockMine(Mine_Door __instance,bool __0)=>!__0||S?.Mine.OpenDoor(__instance)!=false;
        static bool ClearMine(Stone_MultiTool __instance,Vector3 __0)=>S?.Mine.Strike(__instance,null,__0,true)!=false;
        static bool StoneHit(Stone __instance,ItemDetails __0,Vector3 __1){
            if(S?.Mine.Strike(__instance,__0,__1,false)==false)return false;
            return S?.Farm.RockHit(__instance,__0)??true;
        }
        static bool TreeHit(){
            if(S?.Client!=true||!Profiles.InVisit||S.Scene!=Scenes.Farm)return true;
            S.Note(Loc.T("农场的成树暂由房主处理。","Only the host can cut down mature trees."));return false;
        }
        static bool SkillGain(SkillType __0,int __1)=>S?.Farm.SaveExperience(__0,__1)!=true;
        static void Dirty(TileDetails __0)=>S?.Farm.Mark(__0);
        static void CropChanged(Crop __instance){if(S?.Host==true)S.Farm.Mark(__instance.currentTile);}
        static void FlowerShown(X.CropPlant.PlantManager __instance,TileDetails __0)=>S?.Farm.FlowerShown(__instance,__0);
        static void FlowerChanged(Flower __instance){if(S?.Host==true)S.Farm.Mark(__instance.currentTile);}
    }
}

