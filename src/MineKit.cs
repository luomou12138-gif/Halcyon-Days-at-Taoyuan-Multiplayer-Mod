using Loc=TogetherNotice.LocalText;
using System;
using UnityEngine;
using X.Inventory;
using X.PlayerInfo;
using Il2CppInterop.Runtime.InteropTypes.Arrays;

namespace TaoyuanTogether
{
    // Only override how slot zero is drawn and selected. Neither inventory
    // nor equipment receives a loan object, even during native checkpoints.
    internal sealed partial class MineParty
    {
        internal readonly record struct Kit(int Weapon,int Armor);
        Kit loan;
        int previousSelection=-1;
        bool costumed,applyingKit;
        AnimatorDetails originalCloth,originalSleeves;
        float armorDef,armorHP,armorEnergy;
        internal int LoanWeapon=>loan.Weapon;
        internal int LoanArmor=>loan.Armor;
        internal bool Borrowing=>!applyingKit&&room.Online&&room.Client&&IsLevel(room.Scene)&&room.Scene==expeditionMap;
        internal bool FirstSlot=>Borrowing&&loan.Weapon>0;
        static bool WeaponId(int id){
            if(id<=0||id>300000)return false;
            var item=SharedWorld.Detail(id);
            return item!=null&&string.IsNullOrEmpty(item.dlcID)&&
                item.itemType is ItemType.WeaponSword or ItemType.WeaponDagger or ItemType.WeaponKnife or ItemType.WeaponPike;
        }
        static int Worn(){
            var list=InventoryManager.Instance?.equipmentBag;
            int i=(int)EquipmentType.Armor;
            if(list==null||i>=list.Count)return 0;
            var x=list[i];return x.itemAmount>0?x.itemID:0;
        }
        static Kit ReadKit(){
            var im=InventoryManager.Instance;
            var bag=im?.playerBag?.itemList;
            if(bag==null)return default;
            int selected=CursorManager.Instance?.CurrentSelectIndex??-1;
            int weapon=0,armor=Worn();
            for(int i=0;i<Math.Min(im.playerBagSize,bag.Count);i++){
                var x=bag[i];if(x.itemAmount<=0||!WeaponId(x.itemID))continue;
                if(i==selected){weapon=x.itemID;break;}
                if(weapon==0)weapon=x.itemID;
            }
            var gear=armor>0?SharedWorld.Detail(armor):null;
            if(gear==null||gear.itemType!=ItemType.Armor||!string.IsNullOrEmpty(gear.dlcID))armor=0;
            return new Kit(weapon,armor);
        }
        static bool ValidKit(Kit k){
            if(k.Weapon!=0&&!WeaponId(k.Weapon))return false;
            if(k.Armor==0)return true;
            if(k.Armor<0||k.Armor>300000)return false;
            var a=SharedWorld.Detail(k.Armor);
            return a!=null&&a.itemType==ItemType.Armor&&string.IsNullOrEmpty(a.dlcID);
        }
        internal void EquipLoan(Kit k){
            if(!Borrowing||loan!=default||k==default||!ValidKit(k))return;
            var pa=PlayerAttributes.Instance;var im=InventoryManager.Instance;
            if(!pa||!im||!im.equipmentDataList_SO||!pa.animatorOverride)return;
            loan=k;
            try{
                if(k.Armor!=0)WearLoan(pa,im);
                if(k.Weapon!=0){
                    previousSelection=CursorManager.Instance?.CurrentSelectIndex??-1;
                    EventHandler.CallUpdateInventoryUI(InventoryLocation.PlayerBagPanel);
                    SelectLoan();
                }
                room.Note(Loc.T("共斗装备已生效，武器在第一格。离洞自动还原。","Party kit active. Use slot 1. Your gear returns on exit."),5);
            }catch(Exception ex){ClearKit();Entry.Warn("Party kit",ex);}
        }
        void WearLoan(PlayerAttributes pa,InventoryManager im){
            if(applyingKit||loan.Armor<=0||!pa||!pa.animatorOverride)return;
            var data=im.equipmentDataList_SO;
            var armor=data.GetArmorDetails(loan.Armor);if(armor==null)return;
            int own=Worn();var saved=own>0?data.GetArmorDetails(own):null;
            armorDef=armor.armorDefensivePower-(saved?.armorDefensivePower??0);
            armorHP=armor.armorMaxHPAdd-(saved?.armorMaxHPAdd??0);
            armorEnergy=armor.armorMaxEnergyAdd-(saved?.armorMaxEnergyAdd??0);
            int id=armor.armorAnimatorID;
            var list=pa.animatorDataList;
            var cloth=list.GetClothes2Animator(id);var sleeves=list.GetSleevesAnimator(id);
            var current=pa.GetCurrentAnimatorDetails;
            if(cloth==null||sleeves==null||current==null||current.Length<7)return;
            if(!costumed||current[4]?.animatorID!=id){
                originalCloth=current[4];originalSleeves=current[6];
            }
            costumed=true;
            Dress(pa,cloth,sleeves);
        }
        void Dress(PlayerAttributes pa,AnimatorDetails cloth,AnimatorDetails sleeves){
            var src=pa.GetCurrentAnimatorDetails;if(src==null||src.Length<7)return;
            var view=new Il2CppReferenceArray<AnimatorDetails>(src.Length);
            for(int i=0;i<src.Length;i++)view[i]=src[i];
            view[(int)PartName.Clothes2]=cloth;view[(int)PartName.Sleeves]=sleeves;
            applyingKit=true;
            try{pa.animatorOverride.ChangeAnimator(view);}finally{applyingKit=false;}
        }
        internal void Refit(PlayerAttributes pa){
            if(!Borrowing||loan.Armor==0||!pa||!InventoryManager.Instance)return;
            try{WearLoan(pa,InventoryManager.Instance);}catch(Exception ex){Entry.Warn("Party costume",ex);}
        }
        internal float DefenceBonus=>Borrowing?armorDef:0;
        internal float LifeBonus=>Borrowing?armorHP:0;
        internal float EnergyBonus=>Borrowing?armorEnergy:0;
        internal void ClearKit(){
            if(loan==default&&!costumed)return;
            bool wasWeapon=loan.Weapon>0;
            loan=default;armorDef=armorHP=armorEnergy=0;
            try{
                var pa=PlayerAttributes.Instance;
                if(pa&&costumed&&pa.animatorOverride&&originalCloth!=null&&originalSleeves!=null)
                    Dress(pa,originalCloth,originalSleeves);
                if(pa&&costumed){
                    pa.currentHpValue=Math.Min(pa.currentHpValue,pa.GetMaxHpValue());
                    pa.currentEnergyValue=Math.Min(pa.currentEnergyValue,pa.GetMaxEnergyValue());
                }
                if(wasWeapon&&InventoryManager.Instance&&room.Player){
                    EventHandler.CallUpdateInventoryUI(InventoryLocation.PlayerBagPanel);
                    var cur=CursorManager.Instance;
                    if(cur&&cur.CurrentSelectIndex==0){
                        var bag=InventoryManager.Instance.playerBag.itemList;
                        int i=previousSelection>=0&&previousSelection<bag.Count?previousSelection:0;
                        var a=bag[i];
                        var item=a.itemID>0&&a.itemAmount>0?SharedWorld.Detail(a.itemID):null;
                        EventHandler.CallItemSelectedEvent(item,i);
                        if(item!=null&&ToolController.Instance)ToolController.Instance.SetCurrentTool(item);
                    }
                }
            }catch(Exception ex){Entry.Warn("Restore party view",ex);}
            finally{originalCloth=originalSleeves=null;costumed=false;previousSelection=-1;}
        }
        // Selecting an icon alone does not update ToolController.currentTool.
        // Use the original weapon implementation both on selection and when
        // validation is regenerated (e.g. keyboard selection, repeated use).
        internal void SyncTool(ItemDetails item,int index){
            if(!FirstSlot||index<0)return;
            var tc=ToolController.Instance;
            if(index==0)item=SharedWorld.Detail(loan.Weapon);
            if(!tc||item==null||tc.runningToolCoroutine!=null)return;
            tc.SetCurrentTool(item);
        }
        internal bool BindWeapon(ValidationResults v){
            if(!FirstSlot||v==null||v.fromQSlot||v.bagIndex!=0)return true;
            var c=CursorManager.Instance;
            if(!c||c.CurrentSelectIndex!=0)return true;
            var tc=ToolController.Instance;
            var item=SharedWorld.Detail(loan.Weapon);
            if(!tc||item==null)return false;
            v.itemDetails=item;
            if(tc.currentTool?.TryCast<ToolWeapon>()==null)tc.SetCurrentTool(item);
            // Some native weapons report the harvesting swing enum. The
            // concrete handler is the authority for the attack, not that enum.
            return tc.currentTool?.TryCast<ToolWeapon>()!=null;
        }
        internal void SelectLoan(){
            if(FirstSlot)EventHandler.CallItemSelectedEvent(SharedWorld.Detail(loan.Weapon),0);
        }
        internal void LoanIcon(InventoryUI ui){
            if(!FirstSlot||!ui)return;
            var x=SharedWorld.Detail(loan.Weapon);if(x==null)return;
            if(ui.playerSlots!=null&&ui.playerSlots.Length>0&&ui.playerSlots[0])ui.playerSlots[0].UpdateSlot(x,1,0);
            if(ui.toolBarSlots!=null&&ui.toolBarSlots.Length>0&&ui.toolBarSlots[0])ui.toolBarSlots[0].UpdateSlot(x,1,0);
        }
        internal bool IsLoanSlot(SlotUI s)=>FirstSlot&&s&&s.slotIndex==0&&s.slotType is SlotType.Bag or SlotType.ToolBar;
    }
    internal static partial class Hooks
    {
        static void LoanSelect(ref ItemDetails __0,int __1){
            if(__1==0&&S?.Mine.FirstSlot==true)__0=SharedWorld.Detail(S.Mine.LoanWeapon);
        }
        static void LoanSelected(ItemDetails __0,int __1){
            if(S?.Mine.FirstSlot==true)S.Mine.SyncTool(__0,__1);
        }
        static void LoanDisplay(InventoryUI __instance)=>S?.Mine.LoanIcon(__instance);
        static bool LoanClick(SlotUI __instance){
            if(S?.Mine.IsLoanSlot(__instance)!=true)return true;
            if(S.Free)S.Mine.SelectLoan();
            return false;
        }
        static bool LoanNoMove(SlotUI __instance)=>S?.Mine.IsLoanSlot(__instance)!=true;
        static bool LoanKeepRow(){
            if(S?.Mine.FirstSlot!=true)return true;
            S.Note(Loc.T("共斗武器占用第一格，离洞后可整理背包和切换整行。","Finish the mine trip before sorting or switching rows. Slot 1 holds a borrowed weapon."));
            return false;
        }
        static bool LoanOrganize(InventoryLocation __0,SlotType __1)
            =>(__0!=InventoryLocation.PlayerBagPanel&&__1!=SlotType.Bag)||LoanKeepRow();
        static void LoanCostume(PlayerAttributes __instance)=>S?.Mine.Refit(__instance);
        static void LoanDef(ref float __result){if(S?.Mine.LoanArmor>0)__result=Math.Max(0,__result+S.Mine.DefenceBonus);}
        static void LoanHP(ref float __result){if(S?.Mine.LoanArmor>0)__result=Math.Max(1,__result+S.Mine.LifeBonus);}
        static void LoanEnergy(ref float __result){if(S?.Mine.LoanArmor>0)__result=Math.Max(1,__result+S.Mine.EnergyBonus);}
    }
}
