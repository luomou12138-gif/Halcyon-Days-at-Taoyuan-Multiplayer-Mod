using System;
using System.IO;
using System.Collections.Generic;
using System.Text.Json;
using X.Craft;
using X.Save;
using X.Inventory;

namespace TaoyuanTogether
{
    // Shared by the Steam companion and the co-op client. A six-digit number
    // is only a fast rejection test. Ownership always comes from a binding.
    internal static class ChestIdentity
    {
        static string file;
        static int bound;
        static bool outdoors;
        static bool Same(string a,string b)=>string.Equals(a,b,StringComparison.OrdinalIgnoreCase);
        static bool Regular(string p)=>!string.IsNullOrEmpty(p)&&(File.GetAttributes(p)&FileAttributes.ReparsePoint)==0;
        // v1 checks only for accidental damage to the saved link. A
        // legacy link has neither field. Bindings with partial metadata
        // must not select an unrelated chest or create a second one.
        internal static string LinkDigest(JsonElement root){
            using var bytes=new MemoryStream();
            using(var json=new Utf8JsonWriter(bytes)){
                json.WriteStartObject();
                foreach(var p in root.EnumerateObject())if(p.Name!="LinkDigest")p.WriteTo(json);
                json.WriteEndObject();
            }
            using var sha=System.Security.Cryptography.SHA256.Create();
            return Convert.ToHexString(sha.ComputeHash(bytes.ToArray()));
        }
        internal static bool ValidBinding(JsonElement root){
            if(root.ValueKind!=JsonValueKind.Object)return false;
            bool tagged=root.TryGetProperty("LinkVersion",out var version);
            bool sealedLink=root.TryGetProperty("LinkDigest",out var digest);
            if(!tagged&&!sealedLink)return true;
            return tagged&&sealedLink&&version.ValueKind==JsonValueKind.Number&&version.TryGetInt32(out int v)&&v==1&&
                digest.ValueKind==JsonValueKind.String&&Same(digest.GetString(),LinkDigest(root));
        }
        static int Binding(string path,string owner,Guid farm,string selected,out bool yard,bool checkRack){
            yard=false;
            var f=Path.Combine(path,"home.json");
            if(!File.Exists(f)||!Regular(path)||!Regular(f)||new FileInfo(f).Length>262144)return 0;
            using var doc=JsonDocument.Parse(File.ReadAllBytes(f));
            var data=doc.RootElement;
            if(!ValidBinding(data)||!Same(data.GetProperty("File").GetString(),selected)||
              !Same(data.GetProperty("Owner").GetString(),owner)||data.GetProperty("Farm").GetGuid()!=farm||
              (data.TryGetProperty("Origin",out var original)&&Same(original.GetString(),selected)))return 0;
            if(!data.TryGetProperty("Chest",out var chest)||chest.ValueKind!=JsonValueKind.Object||
               chest.GetProperty("Removed").GetBoolean()){
                // Legacy roles with no place for a box may still have the
                // original rack defect. Match exact exported bytes as well.
                if(!checkRack||!data.TryGetProperty("Home",out var digest)||digest.GetString()?.Length!=64)return 0;
                var dir=SaveLoadManager.Instance?.jsonFolder;
                if(string.IsNullOrEmpty(dir)||!Path.IsPathFullyQualified(dir)||dir.StartsWith(@"\\"))return 0;
                string slot=Path.Combine(dir,selected);
                if(!File.Exists(slot)||!Regular(slot))return 0;
                using var input=File.OpenRead(slot);
                using var sha=System.Security.Cryptography.SHA256.Create();
                return Same(digest.GetString(),Convert.ToHexString(sha.ComputeHash(input)))?-1:0;
            }
            int n=chest.GetProperty("Number").GetInt32();
            yard=chest.TryGetProperty("Yard",out var field)&&field.ValueKind==JsonValueKind.True;
            return n>=100000&&n<1000000?n:0;
        }
        static IEnumerable<string> Owners(string root){
            string id=Path.Combine(root,"player.id");
            var seen=new HashSet<Guid>();
            if(File.Exists(id)&&Regular(id)&&new FileInfo(id).Length<=100&&
               Guid.TryParseExact(File.ReadAllText(id).Trim(),"N",out Guid key)&&key!=Guid.Empty&&seen.Add(key))yield return key.ToString("N");
            string accounts=Path.Combine(root,"Accounts");
            if(!Directory.Exists(accounts)||!Regular(accounts))yield break;
            foreach(string file in Directory.EnumerateFiles(accounts,"*.id")){
                var tag=Path.GetFileNameWithoutExtension(file);
                if(tag.Length!=64||!Regular(file)||new FileInfo(file).Length>100||!Array.TrueForAll(tag.ToCharArray(),Uri.IsHexDigit))continue;
                if(Guid.TryParseExact(File.ReadAllText(file).Trim(),"N",out var account)&&account!=Guid.Empty&&seen.Add(account))
                    yield return account.ToString("N");
            }
        }
        internal static int Lookup(string root,string selected,out bool isYard,bool checkRack=false){
            isYard=false;
            if(string.IsNullOrEmpty(root)||string.IsNullOrEmpty(selected)||selected.Length>100||!Same(Path.GetFileName(selected),selected)
               ||selected.IndexOfAny(Path.GetInvalidFileNameChars())>=0||!selected.EndsWith(".save",StringComparison.OrdinalIgnoreCase))return 0;
            if(!Path.IsPathFullyQualified(root)||root.StartsWith(@"\\")||!Same(Path.GetFileName(root),"TaoyuanTogether_Data"))return 0;
            string visitors=Path.Combine(root,"Visitors");
            if(!Directory.Exists(visitors)||!Regular(root)||!Regular(visitors))return 0;
            int match=0;
            var owners=new List<string>(Owners(root));
            foreach(string dir in Directory.EnumerateDirectories(visitors)){
                if(!Guid.TryParseExact(Path.GetFileName(dir),"N",out Guid farm)||farm==Guid.Empty||!Regular(dir))continue;
                foreach(string owner in owners){
                    foreach(string path in new[]{Path.Combine(dir,owner),dir}){
                        try{
                            int candidate=Binding(path,owner,farm,selected,out bool yard,checkRack);
                            if(candidate==0)continue;
                            if(match!=0)return 0; // ambiguous, even if the six-digit labels coincide
                            match=candidate;isYard=yard;
                        }catch(Exception){/* Unknown entries cannot identify a chest. */}
                    }
                }
            }
            return match;
        }
        // Before first entry the native furniture collector replaces the
        // entire starter yard. Only protect an exact, unambiguous legacy export.
        internal static bool PrepareYard(CraftingManager craft,Func<string> dataRoot){
            const string farm="01.Farm";
            if(!craft||UnityEngine.SceneManagement.SceneManager.GetActiveScene().name!=farm)return false;
            var flags=craft.firstLoadDict;var map=craft.sceneFurnitureDict;
            if(flags==null||!flags.ContainsKey(farm)||!flags[farm]||map==null||!map.ContainsKey(farm)||map[farm]?.Count!=1)return false;
            var f=map[farm][0];
            if(f?.itemID!=6003||f.position==null||f.bagDataIndex<100000||f.bagDataIndex>=1000000)return false;
            var at=f.position.ToVector3();
            if(!(Math.Abs(at.x-39.5f)<.08f&&Math.Abs(at.y+45.625f)<.08f))return false;
            var n=Lookup(dataRoot(),DataSlotIndex.currentSaveFileName,out bool yard);
            if(!yard||n!=f.bagDataIndex)return false;
            var boxes=InventoryManager.Instance?.boxDataDict;
            var key="Box"+n.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if(boxes==null||!boxes.ContainsKey(key)||boxes[key]?.itemList?.Count!=50)return false;
            flags[farm]=false;
            return true;
        }
        internal const string RackKey="FarmToolRack0";
        // Vanilla treats each non-player container as three parallel entries.
        // Preserve existing values, even the native null time marker.
        internal static bool CompleteRack(GameSaveData inv,GameSaveData source=null){
            if(inv?.inventoryDict==null||!inv.inventoryDict.ContainsKey(RackKey))return false;
            if(inv.inventoryDict[RackKey]?.Count!=10||inv.inventoryColorDict==null||inv.inventorTimeSpanDict==null)return false;
            bool changed=false;
            if(!inv.inventoryColorDict.ContainsKey(RackKey)){
                var colors=source?.inventoryColorDict;
                inv.inventoryColorDict.Add(RackKey,colors!=null&&colors.ContainsKey(RackKey)?colors[RackKey]:5); // Observed native starter rack color.
                changed=true;
            }
            if(!inv.inventorTimeSpanDict.ContainsKey(RackKey)){
                var timers=source?.inventorTimeSpanDict;
                inv.inventorTimeSpanDict.Add(RackKey,timers!=null&&timers.ContainsKey(RackKey)?timers[RackKey]:null);
                changed=true;
            }
            return changed;
        }
        // Repair a linked legacy export in memory only, before the game's
        // inventory reader indexes these dictionaries. Do not scan ordinary saves.
        internal static bool RepairLinkedRack(GameSaveData inv,Func<string> dataRoot){
            if(inv?.inventoryDict==null||!inv.inventoryDict.ContainsKey(RackKey)||
               inv.inventoryColorDict==null||inv.inventorTimeSpanDict==null||
               inv.inventoryColorDict.ContainsKey(RackKey)&&inv.inventorTimeSpanDict.ContainsKey(RackKey))return false;
            string selected=DataSlotIndex.currentSaveFileName;
            int n=Lookup(dataRoot(),selected,out _,true);
            if(n==-1)return CompleteRack(inv);
            if(n<=0)return false;
            string key="Box"+n.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if(!inv.inventoryDict.ContainsKey(key)||inv.inventoryDict[key]?.Count!=50)return false;
            return CompleteRack(inv);
        }
        internal static bool At(Furniture prop,int number,bool yard)
        {
            if(number<=0||!prop||prop.furnitureDetails?.furnitureID!=6003)return false;
            var native=prop.GetComponentInChildren<Box>(true);
            if(!native||native.boxIndex!=number)return false;
            var scene=prop.gameObject.scene.name;
            if(!yard)return scene=="11.Home_LV1"||scene=="12.Home_LV2"||scene=="13.Home_LV3";
            var p=prop.transform.position;
            return scene=="01.Farm"&&Math.Abs(p.x-39.5f)<.08f&&Math.Abs(p.y+45.625f)<.08f;
        }
        internal static bool Matches(Furniture prop,Func<string> dataRoot)
        {
            try{
                if(!prop||prop.furnitureDetails?.furnitureID!=6003)return false;
                var box=prop.GetComponentInChildren<Box>(true);
                if(!box||box.boxIndex<100000||box.boxIndex>=1000000)return false;
                var scene=prop.gameObject.scene.name;
                if(scene!="01.Farm"&&scene!="11.Home_LV1"&&scene!="12.Home_LV2"&&scene!="13.Home_LV3")return false;
                var selected=DataSlotIndex.currentSaveFileName;
                if(string.IsNullOrEmpty(selected))return false;
                if(!Same(selected,file)){
                    var root=dataRoot();
                    if(string.IsNullOrEmpty(root))return false;
                    int n=Lookup(root,selected,out bool yard);
                    bound=n;outdoors=yard;file=selected;
                }
                return At(prop,bound,outdoors);
            }catch(Exception){return false;}
        }
    }
}
