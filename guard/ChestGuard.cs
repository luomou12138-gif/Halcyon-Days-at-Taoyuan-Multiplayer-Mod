using BepInEx;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using System;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using X.Craft;
[assembly:AssemblyTitle("Taoyuan Together · Guest chest protection")]
[assembly:AssemblyVersion("0.7.3.2")]

namespace TaoyuanChest
{
    // This Steam-only companion never starts a session, changes the current save
    // or writes to the guest ledger. A legacy rack is completed only in memory.
    [BepInPlugin("com.taoyuan.guestchest","Taoyuan Guest Chest","0.7.3.2")]
    [BepInProcess("-X-.exe")]
    public sealed class Guard:BasePlugin
    {
        static Action<string> note;
        static bool Same(string a,string b)=>string.Equals(a,b,StringComparison.OrdinalIgnoreCase);
        static bool Regular(string p)=>!string.IsNullOrEmpty(p)&&(File.GetAttributes(p)&FileAttributes.ReparsePoint)==0;
        static bool Verified(string root,string path,long size,string digest){
            string f=Path.Combine(root,path);
            if(!File.Exists(f)||new FileInfo(f).Length!=size)return false;
            using var hash=SHA256.Create();
            using var input=File.OpenRead(f);
            return Same(Convert.ToHexString(hash.ComputeHash(input)),digest);
        }
        public override void Load(){
            var patch=new Harmony("com.taoyuan.guestchest");
            try{
                note=s=>Log.LogInfo(s);
                string root=Paths.GameRootPath;
                if(!Verified(root,"GameAssembly.dll",46246400,"690F13538891A1752B17A6DC5A456FBEC1DBE1773280D48908883649C3F41A6F")||
                  !Verified(root,@"-X-_Data\il2cpp_data\Metadata\global-metadata.dat",11733416,"4A084862CF84E0B234B44F9F44CB0861DC722D550D1A57F58791FB3FB261FF8B")){
                    Log.LogWarning("Unsupported build. No chest hooks applied.");return;
                }
                var check=AccessTools.Method(typeof(Furniture),"RemoveCheck",new[]{typeof(bool)});
                var remove=AccessTools.Method(typeof(Furniture),"RemoveFurniture",new[]{typeof(bool)});
                if(check?.ReturnType!=typeof(bool)||remove?.ReturnType!=typeof(void))throw new MissingMethodException();
                patch.Patch(check,new HarmonyMethod(typeof(Guard),nameof(Check)));
                patch.Patch(remove,new HarmonyMethod(typeof(Guard),nameof(Remove)));
                var restore=AccessTools.Method(typeof(X.Inventory.InventoryManager),"RestoreData",new[]{typeof(X.Save.GameSaveData)});
                if(restore==null)throw new MissingMethodException("InventoryManager.RestoreData");
                patch.Patch(restore,new HarmonyMethod(typeof(Guard),nameof(Rack)){priority=Priority.First});
                var yard=AccessTools.Method(typeof(CraftingManager),"OnAfterSceneLoadEvent");
            if(yard==null)throw new MissingMethodException("CraftingManager.OnAfterSceneLoadEvent");
            patch.Patch(yard,new HarmonyMethod(typeof(Guard),nameof(Yard)){priority=Priority.First});
            note("Ready. Linked chest protection and legacy guest rack compatibility.");
            }catch(Exception e){
                try{patch.UnpatchSelf();}catch{}
                Log.LogWarning("Guard skipped. "+e.GetType().Name);
            }
        }

        static string ReadRoot(){
            var location=Path.Combine(Paths.PluginPath,"TaoyuanChestGuard.data");
            if(!File.Exists(location)||!Regular(location)||new FileInfo(location).Length>4096)return null;
            return File.ReadAllText(location).Trim();
        }
        static readonly Func<string> DataRoot=ReadRoot;
        static void Yard(CraftingManager __instance){
            try{
                if(TaoyuanTogether.ChestIdentity.PrepareYard(__instance,DataRoot))
                    note("Kept the linked guest chest on first entry to the starter yard.");
            }catch(Exception e){note("Yard check skipped. "+e.GetType().Name);}
        }
        static void Rack(X.Save.GameSaveData __0){
            try{
                if(TaoyuanTogether.ChestIdentity.RepairLinkedRack(__0,DataRoot))
                    note("Repaired missing FarmToolRack0 metadata in memory. Save normally to retain it.");
            }catch(Exception e){note("Rack check skipped. "+e.GetType().Name);}
        }
        static bool Protected(Furniture prop)=>TaoyuanTogether.ChestIdentity.Matches(prop,DataRoot);
        static bool Check(Furniture __instance,ref bool __result){
            if(!Protected(__instance))return true;
            __result=false;return false;
        }
        static bool Remove(Furniture __instance)=>!Protected(__instance);
    }
}
