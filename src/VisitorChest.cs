using Loc=TogetherNotice.LocalText;
using System;
using System.Collections.Generic;
using System.Linq;
using X.Inventory;
using X.Craft;
using UnityEngine;
using Obj=UnityEngine.Object;

namespace TaoyuanTogether
{
    internal static partial class Traveler
    {
        // One fixed landmark per farm scene, visible to all. There is no network prop,
        // selectable item, game furniture, building cost or movable position.
        internal const int TileX=39,TileY=-46;
        internal static Vector2 ChestPoint=>new Vector2(TileX+.5f,TileY+.375f);
        internal static string LocationHelp=>Loc.T("访客箱在农具架右边的绿地上。走近按 G，住宅内也可按 F5。","Press G by the chest right of the tool rack, or F5 inside your farmhouse.");
        static bool HasRole=>Room!=null&&Room.Player&&!Profiles.Returning&&!Room.Finishing&&
            (Profiles.InVisit?InUse:!Room.Client&&!Room.InMenu);
        static bool LocalFarm=>HasRole&&Room.Scene==Scenes.Farm;
        // These are the three farmhouse interiors in build 25930170. The yard,
        // shops, NPC homes, mines and other indoor maps are never shortcuts.
        internal static bool AtHome=>HasRole&&Room.Scene>=15&&Room.Scene<=17&&Room.Free;
        internal static bool CanReachChest=>AtHome||NearChest;
        static bool ChestReady=>CanReachChest&&Room.CanSave&&!Room.World.Busy&&Room.Gifts.Local==null&&!Room.Clock.Planning&&!Room.Mine.Busy;
        internal static bool NearChest=>LocalFarm&&((chest&&chest.activeInHierarchy)||(physical&&physical.gameObject.activeInHierarchy))&&Room.Free&&
            ((Vector2)Room.Player.transform.position-ChestPoint).sqrMagnitude<=1.25f*1.25f;
        internal static bool OpenLocker(){
            if(!ChestReady)return false;
            if(InUse)return true;
            try{if(FarmLocker.Open())return true;}
            catch(Exception e){Entry.Warn("Host locker",e);}
            if(FarmLocker.NativeOnly){Room.Note(Loc.T("箱内有带独立数据的物品，请走近木箱用原版交互键打开。","Use the native chest interaction for items with custom data."));return false;}
            Room.Note(Loc.T("无法核对访客箱，未改动收纳。","Cannot verify this chest. Contents unchanged."));return false;
        }
        static List<Stack> Contents()=>InUse?data.Chest:FarmLocker.Read();
        static bool Unlocked(Lane lane)=>InUse?Allowed(lane):lane!=Lane.Local;
        static GameObject chest;
        static Box physical; // A borrowed reference only. Never destroy game furniture.
        static bool artFailed;
        static double chestUpdate;
        internal const int NormalSlots=NativeChest.Capacity;
        internal static int Used=>InUse?data.Chest.Count:FarmLocker.Used;
        internal static string ChestCapacity{
            get{
                int extra=data?.Chest.Count(v=>v.Slot>=NormalSlots)??0;
                return extra>0?(Loc.English?$"{Used-extra} / {NormalSlots}   + Held {extra}":$"{Used-extra} / {NormalSlots}   ＋ 暂存 {extra}"):$"{Used} / {NormalSlots}";
            }
        }
        // Refer to the three static renderers in the installed game's wooden chest.
        // Never instantiate Box (it registers real bag data), the lid animator or
        // the placeable prop. Materials, sprites and the palette remain game-owned.
        static GameObject CreateChest(){
            var item=InventoryManager.Instance?.GetItemDetails(NativeChest.Kind);
            if(item==null)return null;
            var options=new ToolFurniture().GetFurnitureDetails(item)?.buildPrefab;
            if(options==null||options.Length==0||!options[0])return null;
            var model=options[0];var box=model.GetComponentInChildren<Box>(true);
            var wood=model.GetComponent<SpriteRenderer>();
            if(!wood||!wood.sprite||!box)return null;
            var root=new GameObject("TaoyuanTogether.GuestChest");
            try{
                root.transform.position=ChestPoint;
                // Keep the seal and shadow in the same world sort as the wood.
                // A positive order on the seal alone draws it over a player in front.
                var sort=root.AddComponent<UnityEngine.Rendering.SortingGroup>();
                sort.sortingLayerID=wood.sortingLayerID;sort.sortingOrder=wood.sortingOrder;
                void Layer(SpriteRenderer source,int order,Color tint){
                    if(!source||!source.sprite)return;
                    GameObject part=root;
                    if(source!=wood){
                        part=new GameObject(source.name);
                        part.transform.SetParent(root.transform,false);
                        part.transform.localPosition=model.transform.InverseTransformPoint(source.transform.position);
                        part.transform.localScale=source.transform.localScale;
                        part.transform.localRotation=source.transform.localRotation;
                    }
                    part.layer=source.gameObject.layer;
                    var copy=part.AddComponent<SpriteRenderer>();
                    copy.sprite=source.sprite;copy.sharedMaterial=source.sharedMaterial;
                    copy.sortingLayerID=source.sortingLayerID;copy.sortingOrder=order;
                    copy.flipX=source.flipX;copy.flipY=source.flipY;copy.color=tint;
                }
                Layer(wood,wood.sortingOrder,wood.color);
                if(box.paperColors!=null&&box.paperColors.Length>NativeChest.Tint)
                    Layer(box.paperSprite,wood.sortingOrder+1,box.paperColors[NativeChest.Tint]);
                foreach(var child in model.GetComponentsInChildren<SpriteRenderer>(true))
                    if(child&&child.name=="Shadow"&&child.transform.parent==model.transform)
                        Layer(child,wood.sortingOrder-1,child.color);
                return root;
            }catch{Obj.Destroy(root);throw;}
        }
        static void RemoveChest(){
            physical=null;FarmLocker.Forget();
            if(chest)Obj.Destroy(chest);chest=null;
            artFailed=false;chestUpdate=0;
        }
        internal static void ChestStep(){
            if(Session.Now<chestUpdate)return;chestUpdate=Session.Now+.3;
            if(!LocalFarm){
                physical=null;
                if(chest){chest.SetActive(false);Obj.Destroy(chest);chest=null;}
                return;
            }
            if(artFailed)return;
            try{
                if(FarmLocker.OnLawn){
                    if(chest){chest.SetActive(false);Obj.Destroy(chest);chest=null;}
                    if(!physical){
                        foreach(var b in Obj.FindObjectsOfType<Box>()){
                            if(b&&FarmLocker.Owns(b.GetComponentInParent<Furniture>())){physical=b;break;}
                        }
                        if(!physical)chestUpdate=Session.Now+2;
                    }
                    return;
                }
                physical=null;
                if(!chest){
                    // Recheck the actual map once on arrival. Never overwrite a tile
                    // if a future update or another mod has repurposed the site.
                    var map=X.Map.GridMapManager.Instance;
                    if(!map)return;
                    var tile=map.GetTileDetailsCurrentScene(new Vector3Int(TileX,TileY,0));
                    if(tile==null)return;
                    if(tile.groundType!=GroundType.Grass||tile.canPlaceFurniture||tile.canDig||tile.isNPCRoad||
                       tile.instanceFurnitureID>0||tile.seedID>0||tile.groundFurnitureID>0||tile.canPlantTree||tile.canPlantBamboo||tile.canGrowGrasses){
                        chestUpdate=Session.Now+8;
                        Room.Note(Loc.T("访客箱地块已变化，未覆盖现有物品。","Guest chest site changed. Nothing was overwritten."));return;
                    }
                    chest=CreateChest();if(!chest)return;
                }
                chest.transform.position=ChestPoint;
            }catch(Exception e){artFailed=true;Entry.Warn(Loc.T("绘制私人访客箱","Drawing the private chest"),e);}
        }
        internal static SharedWorld.BagEntry[] Entries(bool fromBag)
        {
            if(!CanReachChest)return Array.Empty<SharedWorld.BagEntry>();
            var inv=InventoryManager.Instance;var bag=inv?.playerBag?.itemList;
            int count=fromBag?(bag==null?0:Math.Min(bag.Count,inv.playerBagSize)):BoxSize;
            var items=new SharedWorld.BagEntry[count];
            if(fromBag){
                for(int i=0;i<count;i++){
                    var x=bag[i];if(x.itemID>0&&x.itemAmount>0)items[i]=new SharedWorld.BagEntry(x.itemID,x.itemAmount,Mobile(x));
                }
            }else{
                var stacks=Contents();if(stacks==null)return Array.Empty<SharedWorld.BagEntry>();
                foreach(var x in stacks)items[x.Slot]=new SharedWorld.BagEntry(x.Id,x.Amount,Unlocked(LaneOf(x.Id)));
            }
            return items;
        }
        internal static bool Move(bool deposit,int slot,int id,int amount)
        {
            if(!ChestReady){
                Room.Note(Loc.T("请先完成当前操作。","Finish your current action first."));return false;
            }
            var inv=InventoryManager.Instance;var bag=inv?.playerBag?.itemList;
            var def=SharedWorld.Detail(id);if(bag==null||def==null||amount<=0||amount>1000000)return false;
            var lane=Policy(def);if(lane==Lane.Local||!deposit&&!Unlocked(lane)){Room.Note(Loc.T("该物品仅可留在原世界，或需要房主授权。","World-bound or requires host approval."));return false;}
            int n=Math.Min(bag.Count,inv.playerBagSize),target=-1;
            var old=Contents();if(old==null)return false;
            var next=old.Select(s=>s.Copy()).ToList();
            InventoryItem change;
            if(deposit){
                if(slot<0||slot>=n)return false;
                var from=bag[slot];
                if(from.itemID!=id||!Mobile(from)||amount>from.itemAmount||!def.stackable&&amount!=from.itemAmount)return false;
                var match=def.stackable?next.FirstOrDefault(s=>s.Slot<NormalSlots&&s.Id==id&&s.Amount<=99-amount):null;
                if(match!=null)match.Amount+=amount;
                else{
                    int to=FreeSlot(next,NormalSlots);if(to<0){Room.Note(Loc.T("访客箱已满，请先取出一些物品。","Guest chest full. Take something out first."));return false;}
                    next.Add(new Stack{Slot=to,Id=id,Amount=amount});
                }
                target=slot;change=amount==from.itemAmount?new InventoryItem():new InventoryItem{itemID=id,itemAmount=from.itemAmount-amount};
            }else{
                var x=next.FirstOrDefault(s=>s.Slot==slot&&s.Id==id);
                if(x==null||x.Amount<amount||!def.stackable&&x.Amount!=amount)return false;
                int empty=-1;
                for(int i=0;i<n;i++){
                    var to=bag[i];if(to.itemID<=0){if(empty<0)empty=i;continue;}
                    if(def.stackable&&to.itemID==id&&to.otherDataIndex==0&&to.itemAmount>0&&to.itemAmount<=99-amount){target=i;break;}
                }
                if(target<0)target=empty;
                if(target<0){Room.Note(Loc.T("背包空间不足，物品仍在访客箱里。","Bag full. Item kept in the chest."));return false;}
                change=new InventoryItem{itemID=id,itemAmount=amount+(target==empty?0:bag[target].itemAmount)};
                x.Amount-=amount;if(x.Amount==0)next.Remove(x);
            }
            var previous=bag[target];bool saved=false;
            bool guest=InUse;
            bool mark=guest&&!deposit&&!Mirroring&&lane!=Lane.Ordinary&&!data.Permits.Contains(id);
            try{
                bag[target]=change;
                if(guest)data.Chest=next;
                if(mark)data.Permits.Add(id);
                EventHandler.CallUpdateInventoryUI(InventoryLocation.PlayerBagPanel);
                saved=guest?Profiles.Checkpoint(false):FarmLocker.Write(next);
                if(!saved){Room.Note(Loc.T("未能保存，已撤回这次存取。","Save failed. Move undone."));return false;}
                Room.Note((deposit?Loc.T("已存入访客箱  ","Stored  "):Loc.T("已取回背包  ","Retrieved  "))+SharedWorld.ItemName(id)+" × "+amount);
                return true;
            }finally{
                if(!saved){
                    bag[target]=previous;if(guest)data.Chest=old;
                    if(mark)data.Permits.Remove(id);
                    EventHandler.CallUpdateInventoryUI(InventoryLocation.PlayerBagPanel);
                }
            }
        }
    }
}
