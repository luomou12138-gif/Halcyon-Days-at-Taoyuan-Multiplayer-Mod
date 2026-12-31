using Loc=TogetherNotice.LocalText;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using X.Save;
using X.Craft;
using X.Inventory;
using Items=Il2CppSystem.Collections.Generic.List<InventoryItem>;
using Parts=Il2CppSystem.Collections.Generic.List<SceneFurniture>;

namespace TaoyuanTogether
{
    // This is a native advanced wooden chest. Only a single tagged container in the
    // bound personal save participates. No invented item ID or foreign component
    // ever reaches the game. Nothing in this file is part of the wire protocol.
    internal sealed class ChestLink
    {
        public int Number {get;set;}
        public bool Removed {get;set;}
        public bool Yard {get;set;}
        public List<Traveler.Stack> Shared {get;set;}=new();
        public List<Traveler.Stack> Extra {get;set;}=new();
    }

    internal static class NativeChest
    {
        internal const int Kind=6003,Capacity=50,Tint=7;
        const int First=100000,Range=900000;
        internal static int Candidate(Guid farm){
            // The serial is a local, human-readable label, separate from the item ID.
            uint suffix=BitConverter.ToUInt32(farm.ToByteArray(),0);
            foreach(char c in Profiles.LocalKey())suffix=unchecked(suffix*31+c);
            return First+(int)(suffix%Range);
        }
        internal static bool InSerialRange(int number)=>number>=First&&number<First+Range;
        static readonly Func<string> DataRoot=()=>Profiles.Root;
        internal static bool Linked(Furniture prop)=>!Profiles.InVisit&&(FarmLocker.Owns(prop)||ChestIdentity.Matches(prop,DataRoot));
        static string Key(int n)=>"Box"+n.ToString(System.Globalization.CultureInfo.InvariantCulture);
        static GameSaveData House(DataSlot home)=>Personal.Groups(home).SingleOrDefault(v=>v.sceneFurnitureDict!=null);
        static bool Stored(InventoryItem x)=>x.itemID>0&&x.itemAmount>0;
        static bool Normal(InventoryItem x)=>Stored(x)&&x.otherDataIndex==0&&x.itemAmount<=1000000&&Traveler.LaneOf(x.itemID)==Traveler.Lane.Ordinary;
        static void VerifyLink(ChestLink link)
        {
            if(link.Number<First||link.Number>=First+Range||link.Shared==null||link.Extra==null||link.Shared.Count+link.Extra.Count>Capacity||
                link.Shared.Any(t=>t==null||t.Slot<0||t.Slot>=4096||t.Amount<1||t.Amount>1000000||t.Id<=0)||
                link.Extra.Any(t=>t==null||t.Slot<0||t.Slot>=Capacity||t.Amount<1||t.Amount>1000000||t.Id<=0)||
                link.Extra.Select(t=>t.Slot).Distinct().Count()!=link.Extra.Count||
                link.Shared.Select(t=>t.Slot).Distinct().Count()!=link.Shared.Count)
                throw new InvalidDataException(Loc.T("访客箱编号或记录异常，已保留两个存档。","Chest ID or record invalid. Both saves kept."));
        }
        // A matching native role and the last published chest must agree. An
        // omitted/cleared cargo list is not evidence that someone withdrew it.
        internal static void CheckSavedCargo(ChestLink link,List<Traveler.Stack> cargo)
        {
            if(link==null||link.Removed)return;
            VerifyLink(link);
            foreach(var old in link.Shared)
                if(!cargo.Any(t=>t.Slot==old.Slot&&t.Id==old.Id&&t.Amount==old.Amount))
                    throw new InvalidDataException(Loc.T("访客箱记录与上次保存不一致，已保留两份进度。","Guest chest data differs from the last save. Both copies were kept."));
        }
        static int Find(GameSaveData furniture,int number,out SceneFurniture found)=>Find(furniture,number,out found,out _);
        static int Find(GameSaveData furniture,int number,out SceneFurniture found,out string scene)
        {
            int count=0;found=null;scene=null;
            var e=furniture.sceneFurnitureDict.GetEnumerator();
            while(e.MoveNext()){
                var pieces=e.Current.Value;if(pieces==null)continue;
                for(int j=0;j<pieces.Count;j++){
                    var piece=pieces[j];
                    if(piece==null||piece.bagDataIndex!=number||piece.itemID<6001||piece.itemID>6003)continue;
                    found=piece;scene=e.Current.Key;count++;
                }
            }
            return count;
        }
        // The same one-cell grass patch was surveyed against the three house
        // outlines in the supported game build. In the private solo copy it is a
        // standard 6003 saved by the game. Do not edit the terrain or other props.
        static bool YardSite(DataSlot home,GameSaveData map,out Parts parts,out Vector3 point)
        {
            parts=null;
            point=Traveler.ChestPoint;
            if(map==null||map.playerHouseLevel<1||map.playerHouseLevel>3)return false;
            string farm=Scenes.Keys[Scenes.Farm];
            var all=map.sceneFurnitureDict;
            if(all==null||!all.ContainsKey(farm)||all[farm]==null||all[farm].Count>12000)return false;
            string key=Traveler.TileX+"x"+Traveler.TileY+"y"+farm;
            foreach(var data in Personal.Groups(home)){
                var grid=data.tileDetailsSaveDict;
                if(grid!=null&&grid.ContainsKey(key)){
                    var cell=grid[key];
                    if(cell==null||cell.gridX!=Traveler.TileX||cell.gridY!=Traveler.TileY||
                        cell.instanceFurnitureID>0||cell.groundFurnitureID>0||cell.seedID>0)return false;
                }
                var pending=data.sceneUnderBuildingFurnitureDict;
                if(pending==null||!pending.ContainsKey(farm)||pending[farm]==null)continue;
                var list=pending[farm];
                for(int i=0;i<list.Count;i++){
                    var p=list[i];if(p?.position==null)return false;
                    var at=p.position.ToVector3();
                    if(!float.IsFinite(at.x)||!float.IsFinite(at.y)||
                        Math.Abs(point.x-at.x)<8&&Math.Abs(point.y-at.y)<8)return false;
                }
            }
            var existing=all[farm];var tool=new ToolFurniture();
            for(int i=0;i<existing.Count;i++){
                var prop=existing[i];if(prop?.position==null)return false;
                var at=prop.position.ToVector3();
                if(!float.IsFinite(at.x)||!float.IsFinite(at.y))return false;
                float dx=Math.Abs(point.x-at.x),dy=Math.Abs(point.y-at.y);
                if(dx>=20||dy>=20)continue;
                var it=SharedWorld.Detail(prop.itemID);
                if(it==null||prop.rotateIndex<0||prop.rotateIndex>3)return false;
                var def=tool.GetFurnitureDetails(it);if(def==null)return false;
                var size=def.GetFurnitureSize(prop.rotateIndex);
                if(dx<Math.Max(1.5f,Math.Abs(size.x)*.5f+.51f)&&dy<Math.Max(1.5f,Math.Abs(size.y)))return false;
            }
            parts=existing;
            return true;
        }
        // Validated in all three house interiors. If a room has been rearranged,
        // keep a clearance around its existing furniture and defer the gift if needed.
        static bool Site(GameSaveData g,out Parts parts,out Vector3 point)
        {
            point=default;parts=null;
            if(g==null||g.playerHouseLevel<1||g.playerHouseLevel>3)return false;
            string scene=Scenes.Keys[14+g.playerHouseLevel];
            if(!g.sceneFurnitureDict.ContainsKey(scene))return false;
            var list=g.sceneFurnitureDict[scene];
            if(list==null||list.Count>3000)return false;
            var under=g.sceneUnderBuildingFurnitureDict;
            if(under!=null&&under.ContainsKey(scene)&&under[scene]?.Count>0)return false;
            var tool=new ToolFurniture();
            var points=new[]{-4,3,-3,2,4};
            foreach(int x in points){
                var p=new Vector3(x+.5f,-2,0);
                bool free=true;
                for(int i=0;i<list.Count;i++){
                    var a=list[i];if(a?.position==null)return false;
                    Vector3 v=a.position.ToVector3();
                    if(!float.IsFinite(v.x)||!float.IsFinite(v.y))return false;
                    float w=2,h=2;
                    var it=SharedWorld.Detail(a.itemID);
                    if(it!=null&&a.rotateIndex>=0&&a.rotateIndex<4){
                        var def=tool.GetFurnitureDetails(it);
                        if(def!=null){
                            var size=def.GetFurnitureSize(a.rotateIndex);
                            w=Math.Max(w,Math.Abs(size.x)*.5f+.51f);
                            h=Math.Max(h,Math.Abs(size.y));
                        }
                    }
                    if(Math.Abs(p.x-v.x)<w&&Math.Abs(p.y-v.y)<h){free=false;break;}
                }
                if(free){parts=list;point=p;return true;}
            }
            return false;
        }
        // First entry normally rebuilds the scene's furniture list, even when
        // the slot already has a saved chest. Only initialize a verified empty
        // starter yard (or its single, exact legacy binding). Never mark other
        // scenes as visited or edit terrain, prologue, quests or the game clock.
        static GameSaveData FarmFlags(DataSlot slot){
            string farm=Scenes.Keys[Scenes.Farm];
            return Personal.Groups(slot).SingleOrDefault(g=>g.firstLoadDict!=null&&g.firstLoadDict.ContainsKey(farm));
        }
        static bool SaveYard(DataSlot slot,Parts parts,int n,Vector3 point){
            var grid=FarmFlags(slot);string farm=Scenes.Keys[Scenes.Farm];
            if(grid==null)return false;
            if(grid.firstLoadDict[farm]){
                if(parts.Count!=0||grid.tileDetailsSaveDict==null||grid.tileDetailsSaveDict.Count<1)return false;
                grid.firstLoadDict[farm]=false;
            }
            parts.Add(new SceneFurniture{itemID=Kind,position=new SerializableVector3(point),rotateIndex=0,bagDataIndex=n});
            return true;
        }
        // Match the same physical location as the standalone chest guard.
        // A serial alone must never select a different native storage box.
        static bool BoundSite(SceneFurniture piece,string scene,bool yard){
            if(piece?.itemID!=Kind||piece.position==null)return false;
            var point=piece.position.ToVector3();
            if(!float.IsFinite(point.x)||!float.IsFinite(point.y)||!float.IsFinite(point.z))return false;
            if(!yard)return scene==Scenes.Keys[15]||scene==Scenes.Keys[16]||scene==Scenes.Keys[17];
            var expected=Traveler.ChestPoint;
            return scene==Scenes.Keys[Scenes.Farm]&&Math.Abs(point.x-expected.x)<.08f&&Math.Abs(point.y-expected.y)<.08f;
        }
        static void CheckSlots(Items items,bool checkCatalog=true){
            if(items==null)return;
            for(int i=0;i<items.Count;i++){
                var entry=items[i];
                // A zero amount may be a just emptied native slot.
                if(entry.itemAmount<0||entry.itemAmount>1000000||
                   entry.itemAmount>0&&(entry.itemID<=0||entry.itemID>300000||checkCatalog&&SharedWorld.Detail(entry.itemID)==null))
                    throw new InvalidDataException(Loc.T("访客箱中有异常数量或未知物品，已停止同步并保留两份存档。","Invalid amount or unknown guest chest item. Both saves kept."));
            }
        }
        // Only a fresh copy for another farm reaches here. A serial by itself
        // cannot identify personal property. Require the source slot's real
        // binding, exactly one matching prop, the correct scene and full bag.
        internal static void SeparateSource(DataSlot copy,int n,bool yard){
            if(n==0)return;
            var error=new InvalidDataException(Loc.T("原角色的访客箱位置或容量不符，未复制。请保留原档。","Source guest chest could not be verified. Original kept."));
            var map=House(copy);
            if(!InSerialRange(n)||map==null||Find(map,n,out var piece,out var room)!=1||!BoundSite(piece,room,yard))throw error;
            var inv=Personal.Inventory(copy);
            string key=Key(n);
            if(!inv.inventoryDict.ContainsKey(key)||inv.inventoryDict[key]?.Count!=Capacity||
               inv.inventoryColorDict==null||!inv.inventoryColorDict.ContainsKey(key)||
               inv.inventorTimeSpanDict==null||!inv.inventorTimeSpanDict.ContainsKey(key))throw error;
            CheckSlots(inv.inventoryDict[key]);
            var all=map.sceneFurnitureDict;
            foreach(string scene in yard?new[]{Scenes.Keys[Scenes.Farm]}:new[]{Scenes.Keys[15],Scenes.Keys[16],Scenes.Keys[17]}){
                if(!all.ContainsKey(scene)||all[scene]==null)continue;
                var list=all[scene];
                for(int j=0;j<list.Count;j++){
                    var p=list[j];
                    if(p==null||p.itemID!=Kind||p.bagDataIndex!=n)continue;
                    list.RemoveAt(j);
                    inv.inventoryDict.Remove(key);inv.inventoryColorDict.Remove(key);inv.inventorTimeSpanDict.Remove(key);
                    if(Find(map,n,out _)!=0||inv.inventoryDict.ContainsKey(key))throw error;
                    return;
                }
            }
            throw error;
        }
        static bool RestorePosition(DataSlot home,GameSaveData map,ChestLink state,Items list,bool preview){
            // A pre-fix first farm entry can have discarded just the furniture.
            // Match the old ledger slot by slot. Reuse the native contents as-is.
            if(!state.Yard||list?.Count!=Capacity||state.Shared.Count+state.Extra.Count==0)return false;
            var inv=Personal.Inventory(home);string key=Key(state.Number);
            if(inv.inventoryColorDict==null||!inv.inventoryColorDict.ContainsKey(key)||inv.inventoryColorDict[key]!=Tint||
                inv.inventorTimeSpanDict==null||!inv.inventorTimeSpanDict.ContainsKey(key)||inv.inventorTimeSpanDict[key]!=null)return false;
            var expected=state.Extra.Concat(state.Shared).ToArray();int next=0;
            for(int i=0;i<list.Count;i++){
                var it=list[i];if(!Stored(it))continue;
                if((preview?it.otherDataIndex!=0:!Normal(it))||next>=expected.Length||it.itemID!=expected[next].Id||it.itemAmount!=expected[next].Amount)return false;
                next++;
            }
            return next==expected.Length&&YardSite(home,map,out var all,out var pos)&&SaveYard(home,all,state.Number,pos);
        }
        static Items Resolve(DataSlot home,ChestLink link,out bool missing,bool recover=false,bool preview=false)
        {
            VerifyLink(link);
            var map=House(home);
            if(map==null)throw new InvalidDataException(Loc.T("单机家具清单无法识别，未覆盖存档。","Unknown furniture data. Solo save unchanged."));
            int count=Find(map,link.Number,out var scene,out var room);
            var inv=Personal.Inventory(home);
            var key=Key(link.Number);
            var list=inv.inventoryDict.ContainsKey(key)?inv.inventoryDict[key]:null;
            CheckSlots(list,!preview);
            if(recover&&count==0&&RestorePosition(home,map,link,list,preview))count=Find(map,link.Number,out scene,out room);
            missing=count==0;
            if(missing){
                if(link.Shared.Count>0||link.Extra.Count>0)
                    throw new InvalidDataException(Loc.T("已绑定的单机访客箱丢失，保留箱中记录及两份进度。","Linked solo chest missing. Contents and both saves kept."));
                if(list!=null)for(int i=0;i<list.Count;i++)if(Stored(list[i]))
                    throw new InvalidDataException(Loc.T("单机访客箱位置缺失，但仍有物品。已暂停同步并保留两份进度。","Chest missing with items left. Sync paused. Both saves kept."));
                return null;
            }
            if(count!=1||scene.itemID!=Kind||inv.inventoryColorDict==null||!inv.inventoryColorDict.ContainsKey(key)||inv.inventorTimeSpanDict==null||!inv.inventorTimeSpanDict.ContainsKey(key)||list==null||list.Count!=Capacity)
                throw new InvalidDataException(Loc.T("单机访客箱编号冲突或容量有变化。已保留两份存档。","Solo chest ID or size changed. Both saves kept."));
            if(!BoundSite(scene,room,link.Yard))
                throw new InvalidDataException(Loc.T("访客箱位置和绑定记录不符，已停止同步并保留两份存档。","Guest chest location changed. Both saves kept."));
            if(link.Yard){
                string farm=Scenes.Keys[Scenes.Farm];
                var grid=FarmFlags(home);
                if(grid==null)throw new InvalidDataException(Loc.T("无法确认农场初始状态。","Could not verify farm initialization."));
                if(grid.firstLoadDict[farm]){
                    if(!recover||map.sceneFurnitureDict[farm].Count!=1||grid.tileDetailsSaveDict?.Count is null or 0)
                        throw new InvalidDataException(Loc.T("无法确认访客箱位置。","Could not verify chest placement."));
                    grid.firstLoadDict[farm]=false;
                }
            }
            return list;
        }
        internal static ChestLink Export(DataSlot home,ChestLink current,Guid world,List<Traveler.Stack> cargo,List<InventoryItem> spare=null)
        {
            if(current?.Removed==true)return current;
            var inv=Personal.Inventory(home);
            int n=current?.Number??Candidate(world);
            Items native;bool yard=current?.Yard==true;
            if(current==null){
                var map=House(home);
                if(inv.inventoryColorDict==null||inv.inventorTimeSpanDict==null)return null;
                yard=YardSite(home,map,out var pieces,out var pos);
                for(int i=0;i<256;i++){
                    if(!inv.inventoryDict.ContainsKey(Key(n))&&!inv.inventoryColorDict.ContainsKey(Key(n))&&!inv.inventorTimeSpanDict.ContainsKey(Key(n))&&Find(map,n,out _)==0)break;
                    n=First+(n-First+1)%Range;
                    if(i==255)return null;
                }
                if(yard)yard=SaveYard(home,pieces,n,pos);
                if(!yard){
                    if(!Site(map,out pieces,out pos))return null;
                    pieces.Add(new SceneFurniture{itemID=Kind,position=new SerializableVector3(pos),rotateIndex=0,bagDataIndex=n});
                }
                native=new Items();
                for(int i=0;i<Capacity;i++)native.Add(default);
                inv.inventoryDict.Add(Key(n),native);
                inv.inventoryColorDict.Add(Key(n),Tint);
                inv.inventorTimeSpanDict.Add(Key(n),null);
            }else{
                native=Resolve(home,current,out bool missing,true);
                if(missing)throw new InvalidDataException(Loc.T("单机访客箱已变化，请先重新载入单机进度。","Chest changed. Reload your solo save first."));
            }
            var result=new ChestLink{Number=n,Yard=yard};
            // Non-portable and unique stacks remain exactly where vanilla put them.
            for(int i=0;i<Capacity;i++)if(Normal(native[i]))native[i]=default;
            int next=0;
            if(spare!=null)foreach(var x in spare){
                while(next<Capacity&&Stored(native[next]))next++;
                if(next>=Capacity||!Normal(x))throw new InvalidDataException(Loc.T("单机背包与访客箱的空间不足，两份进度已保留。","Bag and guest chest full. Both saves kept."));
                native[next]=x;
                result.Extra.Add(new Traveler.Stack{Slot=next++,Id=x.itemID,Amount=x.itemAmount});
            }
            foreach(var t in cargo.OrderBy(v=>v.Slot)){
                if(Traveler.LaneOf(t.Id)!=Traveler.Lane.Ordinary)continue;
                while(next<Capacity&&Stored(native[next]))next++;
                if(next>=Capacity)break;
                native[next++]=new InventoryItem{itemID=t.Id,itemAmount=t.Amount};
                result.Shared.Add(t.Copy());
            }
            return result;
        }
        internal static void VerifyWritten(DataSlot saved,ChestLink state)
        {
            if(state==null||state.Removed)return;
            var native=Resolve(saved,state,out _);
            if(native==null)throw new InvalidDataException(Loc.T("未能保存原生访客箱。","Could not save the native guest chest."));
            int j=0;var expected=state.Extra.Concat(state.Shared).ToArray();
            for(int i=0;i<native.Count;i++){
                var it=native[i];if(!Normal(it))continue;
                if(j>=expected.Length||it.itemID!=expected[j].Id||it.itemAmount!=expected[j].Amount)
                    throw new InvalidDataException(Loc.T("访客箱内容校验未通过。","Guest chest contents check failed."));
                j++;
            }
            if(j!=expected.Length)throw new InvalidDataException(Loc.T("访客箱保存数量不一致。","Saved chest count mismatch."));
        }
        // At the title screen there is no InventoryManager yet. Never
        // classify a stack or change the visitor's cargo before the game
        // has loaded its item catalog. Import repeats all of these checks.
        internal static void Preview(DataSlot home,ChestLink link,List<Traveler.Stack> cargo){
            if(link==null||link.Removed)return;
            CheckSavedCargo(link,cargo);
            Resolve(home,link,out _,true,true);
        }
        internal static ChestLink Import(DataSlot home,ChestLink state,List<Traveler.Stack> cargo)
        {
            if(state==null||state.Removed)return state;
            var native=Resolve(home,state,out bool missing,true);
            // Replace only the exact stacks that previously crossed. A day in the
            // original game can consume, split or reorder them. Never add two totals.
            var retained=cargo.Select(t=>t.Copy()).ToList();
            foreach(var old in state.Shared){
                if(retained.RemoveAll(t=>t.Slot==old.Slot&&t.Id==old.Id&&t.Amount==old.Amount)!=1)
                    throw new InvalidDataException(Loc.T("访客箱两边都有新进度，未自动覆盖。","Both chests changed. No automatic overwrite."));
            }
            var result=new ChestLink{Number=state.Number,Removed=missing,Yard=state.Yard};
            if(!missing){
                var used=retained.Select(t=>t.Slot).ToHashSet();
                int next=0;
                for(int i=0;i<native.Count;i++){
                    var it=native[i];if(!Normal(it))continue;
                    while(next<4096&&used.Contains(next))next++;
                    if(next>=4096)throw new InvalidDataException(Loc.T("访客箱空间不足，已保留两份进度。","Guest chest full. Both saves kept."));
                    var t=new Traveler.Stack{Id=it.itemID,Amount=it.itemAmount,Slot=next++};
                    retained.Add(t);result.Shared.Add(t.Copy());
                }
            }
            cargo.Clear();cargo.AddRange(retained);
            return result;
        }
    }
    internal static partial class Traveler
    {
        internal static List<Stack> PersonalChest=>data?.Chest??throw new InvalidOperationException(Loc.T("访客箱未就绪。","Guest chest not ready."));
    }
}
