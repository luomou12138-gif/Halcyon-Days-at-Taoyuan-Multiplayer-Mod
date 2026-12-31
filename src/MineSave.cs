using Loc=TogetherNotice.LocalText;
using System;
using System.IO;
using X.Inventory;
using X.Save;
using ItemList=Il2CppSystem.Collections.Generic.List<InventoryItem>;

namespace TaoyuanTogether
{
    internal static partial class Profiles
    {
        // A procedural floor is temporary. Each newly loaded floor has a separate
        // set of locks. Persist a visitor on the farm using the native exit's
        // one-for-one stone conversion, without modifying the live inventory.
        internal static bool LevelKey(int id)=>id is >=10001 and <=10005;
        internal static InventoryItem ExitItem(InventoryItem item){
            if(LevelKey(item.itemID)&&item.itemAmount>0)
                return new InventoryItem{itemID=2001,itemAmount=item.itemAmount};
            return item;
        }
        static void MineCheckpoint(DataSlot slot,byte level){
            if(!MineParty.IsLevel(level))return;
            var bag=InventoryManager.Instance?.playerBag?.itemList;
            if(bag==null||slot?.dataDict==null)throw new InvalidDataException(Loc.T("矿内背包尚未就绪。","Mine bag not ready."));
            bool position=false,inventory=false;
            var records=slot.dataDict.GetEnumerator();
            while(records.MoveNext()){
                var d=records.Current.Value;if(d==null)continue;
                var coords=d.characterPosDict;
                if(coords!=null&&coords.ContainsKey("Player")&&d.currentSceneName==Scenes.Keys[level]){
                    d.currentSceneName=Scenes.Keys[Scenes.Farm];
                    coords["Player"]=new SerializableVector3(UnityEngine.Vector3.zero);
                    position=true;
                }
                var bags=d.inventoryDict;if(bags==null)continue;
                var sets=bags.GetEnumerator();string playerKey=null;
                while(sets.MoveNext()){
                    var list=sets.Current.Value;
                    if(list!=null&&list.Pointer==bag.Pointer){playerKey=sets.Current.Key;break;}
                }
                if(playerKey==null)continue;
                int count=bag.Count;
                var saved=new ItemList(count);
                for(int i=0;i<count;i++)saved.Add(ExitItem(bag[i]));
                bags[playerKey]=saved;inventory=true;
            }
            if(!position||!inventory)throw new InvalidDataException(Loc.T("矿内存档结构不匹配，已保留原记录。","Mine save format differs. Original kept."));
        }
    }
}
