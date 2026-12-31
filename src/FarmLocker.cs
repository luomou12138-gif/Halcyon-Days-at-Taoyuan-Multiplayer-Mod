using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using X.Inventory;
using X.Mail;
using X.Craft;
using Loc=TogetherNotice.LocalText;
using Items=Il2CppSystem.Collections.Generic.List<InventoryItem>;

namespace TaoyuanTogether
{
    // The host stores this inventory in the SAME native snapshot as their bag.
    // We reserve a numbered Box key, never spawn furniture or change the tile.
    // The farm's own mail history carries a private key, not an external global ID.
    internal static class FarmLocker
    {
        const int Marker=5200000;
        static InventoryBag_SO storage;
        static string key;
        internal static int Used{get;private set;}
        internal static int Number{get;private set;}
        // A guest character can also be loaded as a host in the launcher.
        // Reuse their exact native chest, including on an explicit Save As.
        static string origin;
        static int linked;
        static bool yard,failed;
        internal static bool OnLawn=>!Profiles.InVisit&&linked>0&&yard;
        internal static bool Owns(Furniture prop){
            try{return linked>0&&!Profiles.InVisit&&ChestIdentity.At(prop,linked,yard);}
            catch(Exception){return false;}
        }
        internal static void Load(string slot){
            Forget();origin=null;linked=0;yard=failed=false;
            if(!Profiles.ValidName(slot))return;
            try{
                origin=slot;
                linked=ChestIdentity.Lookup(Profiles.Root,slot,out yard);
                if(linked!=0)return;
                var marker=Profiles.BoxPath(slot);
                if(!File.Exists(marker))return;
                if(new FileInfo(marker).Length>1024||(File.GetAttributes(marker)&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException();
                var rows=File.ReadAllLines(marker);
                if(rows.Length!=3||!Profiles.ValidName(rows[0])||rows[1]!=slot||rows[2]!=Traveler.Fingerprint(Path.Combine(Profiles.Farms,slot)))
                    throw new InvalidDataException();
                origin=rows[0];
                linked=ChestIdentity.Lookup(Profiles.Root,origin,out yard);
                if(linked==0)throw new InvalidDataException();
            }catch(Exception e){failed=true;Entry.Warn("Guest chest binding",e);}
        }
        internal static void SavedAs(string slot){
            if(failed||Profiles.InVisit||linked<=0||string.IsNullOrEmpty(origin)||origin==slot)return;
            Profiles.SafeWrite(Profiles.BoxPath(slot),origin+"\n"+slot+"\n"+Traveler.Fingerprint(Path.Combine(Profiles.Farms,slot)));
        }
        static bool VerifiedProp(){
            var all=CraftingManager.Instance?.sceneFurnitureDict;
            if(all==null)return false;
            int count=0;
            var it=all.GetEnumerator();
            while(it.MoveNext()){
                var pair=it.Current;var list=pair.Value;if(list==null)continue;
                for(int j=0;j<list.Count;j++){
                    var p=list[j];if(p==null||p.bagDataIndex!=linked||p.itemID<6001||p.itemID>6003)continue;
                    if(p.itemID!=NativeChest.Kind||p.position==null)return false;
                    if(yard){
                        if(pair.Key!=Scenes.Keys[Scenes.Farm]||!(Vector3.Distance(p.position.ToVector3(),Traveler.ChestPoint)<.08f))return false;
                    }else if(pair.Key!=Scenes.Keys[15]&&pair.Key!=Scenes.Keys[16]&&pair.Key!=Scenes.Keys[17])return false;
                    count++;
                }
            }
            return count==1;
        }
        internal static bool NativeOnly{get;private set;}
        internal static void Forget(){storage=null;key=null;Number=Used=0;}
        internal static bool Open()
        {
            NativeOnly=false;
            if(Profiles.InVisit||failed||!Traveler.CanReachChest)return false;
            var inv=InventoryManager.Instance;var mail=MailManager.Instance;
            if(!inv||!mail||inv.BoxDataDict==null||mail.mailHasSent==null)return false;
            var boxes=inv.BoxDataDict;var sent=mail.mailHasSent;
            int serial=0;
            for(int i=0;i<sent.Count;i++){
                int candidate=sent[i]-Marker;
                if(!NativeChest.InSerialRange(candidate))continue;
                if(serial!=0&&candidate!=serial)return false;
                serial=candidate;
            }
            if(linked>0){
                // An old, non-empty virtual host locker must remain accessible
                // by G / F5. The real one still has its native interaction.
                if(serial>0&&serial!=linked){
                    if(!boxes.ContainsKey(Key(serial)))return false;
                    var legacy=boxes[Key(serial)]?.itemList;if(legacy?.Count!=NativeChest.Capacity)return false;
                    bool empty=true;
                    for(int i=0;i<legacy.Count;i++)if(legacy[i].itemID>0){empty=false;break;}
                    if(empty)serial=0;
                }
                if(serial==0||serial==linked){
                    if(!VerifiedProp())return false;
                    serial=linked;
                }
            }
            if(serial==0){
                serial=NativeChest.Candidate(Profiles.LinkedWorld());
                for(int i=0;i<256&&boxes.ContainsKey(Key(serial));i++)serial=100000+(serial-99999)%900000;
                if(boxes.ContainsKey(Key(serial)))return false;
                var blank=ScriptableObject.CreateInstance<InventoryBag_SO>();
                blank.name=Key(serial);blank.boxColorIndex=NativeChest.Tint;
                var contents=blank.itemList=new Items();
                for(int i=0;i<NativeChest.Capacity;i++)contents.Add(default);
                boxes.Add(blank.name,blank);
                try{sent.Add(Marker+serial);}
                catch{boxes.Remove(blank.name);UnityEngine.Object.Destroy(blank);throw;}
            }
            var name=Key(serial);
            if(!boxes.ContainsKey(name))return false;
            var box=boxes[name];
            if(!box||box.itemList?.Count!=NativeChest.Capacity)return false;
            int filled=0;
            for(int i=0;i<NativeChest.Capacity;i++){
                var x=box.itemList[i];if(x.itemID<=0)continue;
                if(!Traveler.Mobile(x)){NativeOnly=serial==linked;return false;}filled++;
            }
            storage=box;key=name;Number=serial;Used=filled;return true;
        }
        static string Key(int serial)=>"Box"+serial.ToString(System.Globalization.CultureInfo.InvariantCulture);
        static Items Contents{
            get{
                if(Profiles.InVisit||!storage||!Traveler.CanReachChest)return null;
                var boxes=InventoryManager.Instance?.BoxDataDict;
                if(boxes==null||key==null||!boxes.ContainsKey(key)||boxes[key]!=storage)return null;
                var list=storage.itemList;
                return list?.Count==NativeChest.Capacity?list:null;
            }
        }
        internal static List<Traveler.Stack> Read()
        {
            var list=Contents;if(list==null)return null;
            var result=new List<Traveler.Stack>();
            for(int i=0;i<NativeChest.Capacity;i++){
                var it=list[i];if(it.itemID<=0)continue;
                if(!Traveler.Mobile(it))return null;
                result.Add(new Traveler.Stack{Slot=i,Id=it.itemID,Amount=it.itemAmount});
            }
            return result;
        }
        internal static bool Write(List<Traveler.Stack> stacks)
        {
            var list=Contents;if(list==null)return false;
            var next=new InventoryItem[NativeChest.Capacity];
            foreach(var x in stacks){
                if(x.Slot<0||x.Slot>=next.Length||next[x.Slot].itemID>0)return false;
                next[x.Slot]=new InventoryItem{itemID=x.Id,itemAmount=x.Amount};
                if(!Traveler.Mobile(next[x.Slot]))return false;
            }
            var old=new InventoryItem[next.Length];
            for(int i=0;i<old.Length;i++)old[i]=list[i];
            try{
                for(int i=0;i<next.Length;i++)if(old[i].itemID!=next[i].itemID||old[i].itemAmount!=next[i].itemAmount)list[i]=next[i];
                Used=stacks.Count;return true;
            }catch{
                for(int i=0;i<old.Length;i++)list[i]=old[i];
                throw;
            }
        }
    }
}