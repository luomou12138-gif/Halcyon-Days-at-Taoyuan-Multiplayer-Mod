using Loc=TogetherNotice.LocalText;
using System;
using System.Collections.Generic;
using System.Linq;
using X.Inventory;

namespace TaoyuanTogether
{
    internal static partial class Traveler
    {
        // Store only a native book id, never a save index, recipe material or HUD
        // state. The in-game learning event still decides success and pays for the book.
        static bool PortableBook(CookingDetails dish){
            if(dish==null||dish.blueprintID<=0||dish.foodID<=0)return false;
            var book=SharedWorld.Detail(dish.blueprintID);
            if(book?.itemType!=ItemType.Cookbook||!string.IsNullOrEmpty(book.dlcID))return false;
            var food=SharedWorld.Detail(dish.foodID);
            return food!=null&&string.IsNullOrEmpty(food.dlcID);
        }
        static int[] Learned(InventoryManager im){
            var list=im.cookingDataList_SO?.cookingDetailsList;
            if(list==null||list.Count==0)return data.Cookbooks;
            var learned=new HashSet<int>(data.Cookbooks);
            int n=list.Count;
            for(int i=0;i<n;i++){
                var d=list[i];
                if(d!=null&&d.isLearned&&PortableBook(d))learned.Add(d.blueprintID);
            }
            return learned.OrderBy(v=>v).ToArray();
        }
        static bool RestoreCookbooks(InventoryManager im){
            if(data.Cookbooks.Length==0)return true;
            var list=im.cookingDataList_SO?.cookingDetailsList;
            if(list==null||list.Count==0)return false;
            var known=new HashSet<int>(data.Cookbooks);
            int n=list.Count;
            for(int i=0;i<n;i++){
                var d=list[i];
                if(d==null||d.isLearned||!known.Contains(d.blueprintID)||!PortableBook(d))continue;
                // Learning twice could consume another bag slot or award experience.
                // Reconcile knowledge only; the native save records this on checkpoint.
                d.isLearned=true;portableChange=true;
            }
            return true;
        }
        // CraftingManager, not InventoryManager, owns the native crafting
        // list. Building/floor plans use this same ledger. Construction
        // contracts and the farm's actual buildings never pass through it.
        static bool PortableBlueprint(CraftingDetails plan){
            if(plan==null||plan.blueprintID<=0||plan.furnitureID<=0)return false;
            var page=SharedWorld.Detail(plan.blueprintID);
            if(page?.itemType!=ItemType.FurnitureBlueprint||!string.IsNullOrEmpty(page.dlcID))return false;
            var target=SharedWorld.Detail(plan.furnitureID);
            return target!=null&&string.IsNullOrEmpty(target.dlcID);
        }
        static int[] LearnedBlueprints(){
            var all=X.Craft.CraftingManager.Instance?.craftingDataList_SO?.craftingDetailsList;
            if(all==null||all.Count==0)return data.Blueprints;
            var known=new HashSet<int>(data.Blueprints);
            int n=all.Count;
            for(int i=0;i<n;i++){
                var plan=all[i];
                if(plan!=null&&plan.isLearned&&PortableBlueprint(plan))known.Add(plan.blueprintID);
            }
            return known.OrderBy(x=>x).ToArray();
        }
        static bool RestoreBlueprints(){
            if(data.Blueprints.Length==0)return true;
            var db=X.Craft.CraftingManager.Instance?.craftingDataList_SO;
            if(db?.craftingDetailsList==null||db.craftingDetailsList.Count==0)return false;
            foreach(var id in data.Blueprints){
                var plan=db.GetCraftingDetailsFromBlueprint(id);
                if(plan==null||plan.isLearned||!PortableBlueprint(plan))continue;
                plan.isLearned=true;portableChange=true;
            }
            return true;
        }
        internal static void LearnedBook(int book){
            if(!InUse||book<=0)return;
            try{
                var item=SharedWorld.Detail(book);
                if(item?.itemType==ItemType.FurnitureBlueprint){
                    var d=X.Craft.CraftingManager.Instance?.craftingDataList_SO?.GetCraftingDetailsFromBlueprint(book);
                    if(PortableBlueprint(d)){
                        if(Mirroring)SaveSoon();else Room.SaveSoon(1.5);
                    }
                    return;
                }
                if(item?.itemType!=ItemType.Cookbook)return;
                var dish=InventoryManager.Instance?.cookingDataList_SO?.GetCookingDetailsFromBlueprint(book);
                // The native minigame can publish its event before setting isLearned.
                // Queue the save here, then verify isLearned in Learned at commit time.
                if(!PortableBook(dish))return;
                if(Mirroring)SaveSoon();else Room.SaveSoon(1.5);
            }catch(Exception e){Entry.Warn(Loc.T("菜谱和图谱将在下一次保存时核对","Will check recipes at the next save"),e);}
        }
    }
}
