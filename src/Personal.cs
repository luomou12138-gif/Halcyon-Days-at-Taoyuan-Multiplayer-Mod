using Loc=TogetherNotice.LocalText;
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using X.Save;
using X.Inventory;
using Items=Il2CppSystem.Collections.Generic.List<InventoryItem>;

namespace TaoyuanTogether
{
    // Copy only fields that belong to the person. Never replace the destination dataDict,
    // quest lists, clock, player location, farm, structures, chests, spouse or cutscenes.
    internal static class Personal
    {
        const string Bag="PlayerBagTemp(Clone)",Quick="QKeyBag";
        internal static IEnumerable<GameSaveData> Groups(DataSlot slot){
            var it=slot.dataDict.GetEnumerator();
            while(it.MoveNext())if(it.Current.Value!=null)yield return it.Current.Value;
        }
        internal static GameSaveData Inventory(DataSlot slot)=>Groups(slot).Single(s=>s.inventoryDict?.ContainsKey(Bag)==true);
        static bool Has(InventoryItem it)=>it.itemID>0&&it.itemAmount>0;
        // Watering tools keep their water level here. It is not a reference to
        // another world's item data. Never allow this exception in trades.
        internal static bool ToolWater(InventoryItem x){
            int capacity=x.itemID switch {1041=>50,1042=>60,1043=>72,1044=>108,1045=>150,_=>-1};
            return capacity>0&&x.itemAmount==1&&x.otherDataIndex>=0&&x.otherDataIndex<=capacity
                &&SharedWorld.Detail(x.itemID)?.itemType==ItemType.ToolBucket&&Traveler.LaneOf(x.itemID)==Traveler.Lane.Ordinary;
        }
        internal static bool Portable(InventoryItem it){
            if(!Has(it))return false;
            if(SharedWorld.Detail(it.itemID)==null)throw new InvalidDataException(Loc.T("有未识别的物品，已保留两份存档。","Unknown item. Both saves kept."));
            // The native equipment table also uses -1 for a pack without custom data.
            return Traveler.Mobile(it)||ToolWater(it)||it.itemID>=1951&&it.itemID<=1953&&it.itemAmount==1&&it.otherDataIndex==-1;
        }
        static void Take(Items home,Items guest,List<InventoryItem> loose,int limit=int.MaxValue){
            if(home==null||guest==null||home.Count>512||guest.Count>512||home.Count<=0||guest.Count<=0)
                throw new InvalidDataException(Loc.T("角色背包结构不匹配。","Incompatible bag layout."));
            for(int i=0;i<home.Count;i++)if(Portable(home[i]))home[i]=default;
            for(int i=0;i<guest.Count;i++){
                var it=guest[i];if(!Portable(it))continue;
                if(i<limit&&i<home.Count&&!Has(home[i]))home[i]=it;
                else loose.Add(it);
            }
        }
        // Save lists have 50 entries even when only 20 can be used. Loading a save
        // clears the locked tail. Equipment, not the list length, defines capacity.
        internal static int Capacity(Items equipment){
            int slots=20;
            if(equipment!=null)for(int i=0;i<equipment.Count;i++){
                var eq=equipment[i];
                if(eq.itemAmount>0&&eq.itemID>=1951&&eq.itemID<=1953)
                    slots=Math.Max(slots,20+10*(eq.itemID-1950));
            }
            return slots;
        }
        const string Rack=ChestIdentity.RackKey;
        // The native starter rack belongs to the character. A missing key means
        // "initialize on first farm entry", whereas ten empty slots mean "taken".
        // Do not touch the farm's regular storage, the co-op chest or other racks.
        static void CopyRack(GameSaveData home, GameSaveData guest){
            var src=guest.inventoryDict;
            if(!src.ContainsKey(Rack))return;
            var a=src[Rack];
            if(a==null||a.Count!=10)throw new InvalidDataException(Loc.T("农具架规格发生变化，已保留两份存档。","Tool rack size changed. Both saves kept."));
            var copy=new Items();
            for(int i=0;i<a.Count;i++)copy.Add(a[i]);
            home.inventoryDict[Rack]=copy;
            ChestIdentity.CompleteRack(home,guest);
        }
        // Older visitors could export all tools except a filled bucket. Only
        // restore an actual saved bucket from a matching, unchanged solo copy.
        internal static bool RestoreWater(DataSlot role,DataSlot old){
            var inv=Inventory(role);
            var e=inv.inventoryDict.GetEnumerator();
            while(e.MoveNext()){
                var a=e.Current.Value;if(a==null)continue;
                for(int i=0;i<a.Count;i++)if(Has(a[i])&&a[i].itemID is >=1041 and <=1045)return false;
            }
            var prev=Inventory(old).inventoryDict[Bag];
            var bag=inv.inventoryDict[Bag];int n=Math.Min(bag.Count,Capacity(inv.equipmentBag));
            for(int i=0;i<prev.Count;i++){
                var x=prev[i];if(!ToolWater(x)||x.otherDataIndex<=0)continue;
                for(int j=0;j<n;j++){
                    int at=(i+j)%n;if(Has(bag[at]))continue;
                    bag[at]=x;return true;
                }
                throw new InvalidDataException(Loc.T("旧版角色背包已满，水桶保留在单机副本。","Bag full. Saved bucket kept in solo copy."));
            }
            return false;
        }
        // A legacy solo export may contain a full tool set without ever
        // having saved the starter rack. Only mark a *missing* rack as used.
        internal static bool MissingRack(DataSlot role){
            var inv=Inventory(role);if(inv.inventoryDict.ContainsKey(Rack))return ChestIdentity.CompleteRack(inv);
            var found=new HashSet<int>();var e=inv.inventoryDict.GetEnumerator();
            while(e.MoveNext()){
                var a=e.Current.Value;if(a==null)continue;
                for(int i=0;i<a.Count;i++)if(Has(a[i])&&a[i].itemID%10 is >=1 and <=5)found.Add(a[i].itemID/10);
            }
            if(!new[]{100,101,102,103,104,105,107,108}.All(found.Contains))return false;
            var empty=new Items();for(int i=0;i<10;i++)empty.Add(default);
            inv.inventoryDict[Rack]=empty;ChestIdentity.CompleteRack(inv);return true;
        }
        static void BagData(GameSaveData home,GameSaveData guest,List<InventoryItem> spare){
            var loose=new List<InventoryItem>();
            var left=home.inventoryDict;var right=guest.inventoryDict;
            var bag=left[Bag];
            if(left.ContainsKey(Quick)&&right.ContainsKey(Quick))Take(left[Quick],right[Quick],loose);
            if(home.equipmentBag!=null&&guest.equipmentBag!=null)Take(home.equipmentBag,guest.equipmentBag,loose);
            int limit=Math.Min(bag.Count,Capacity(home.equipmentBag));
            Take(bag,right[Bag],loose,limit);
            for(int i=limit;i<bag.Count;i++)if(Has(bag[i])){
                loose.Insert(0,bag[i]);bag[i]=default;
            }
            foreach(var it in loose){
                int n=0;while(n<limit&&Has(bag[n]))n++;
                if(n<limit){bag[n]=it;continue;}
                if(spare!=null&&Traveler.Mobile(it)&&Traveler.LaneOf(it.itemID)==Traveler.Lane.Ordinary){spare.Add(it);continue;}
                throw new InvalidDataException(Loc.T("可用背包格不足，已保留两份存档。请整理背包。","Not enough free slots. Both saves kept. Sort your bag."));
            }
            home.cookingLearnedList=guest.cookingLearnedList;
            home.dictionaryItem=guest.dictionaryItem;
        }
        // A bed save names the previous day. Only two table snapshots
        // with the same calendar date can share a daily gift limit.
        static bool SameDay(DataSlot left,DataSlot right){
            var a=Groups(left).SingleOrDefault(g=>g.timeDict!=null);
            var b=Groups(right).SingleOrDefault(g=>g.timeDict!=null);
            if(a?.saveType!=SaveType.Table||b?.saveType!=SaveType.Table)return false;
            foreach(var key in new[]{"gameYear","gameSeason","gameDay"}){
                if(!a.timeDict.ContainsKey(key)||!b.timeDict.ContainsKey(key)||a.timeDict[key]!=b.timeDict[key])return false;
            }
            return true;
        }
        static void Social(GameSaveData a,GameSaveData b,bool sameDay){
            if(a.npcSocialStates.Length!=b.npcSocialStates.Length||a.npcChatRecord?.Length!=b.npcChatRecord?.Length)
                throw new InvalidDataException(Loc.T("村民记忆版本不一致。","Villager memory versions differ."));
            for(int i=0;i<a.npcSocialStates.Length;i++){
                var l=a.npcSocialStates[i];var r=b.npcSocialStates[i];if(l==null||r==null)continue;
                l.affinity=r.affinity;l.isBirthdayKnown=r.isBirthdayKnown;l.sentGiftIds=r.sentGiftIds;
                // Never reopen an already spent allowance, import a shop's
                // stock, or touch quests, dialogue choices and other players.
                if(sameDay&&a.npcDailyDataDict?.ContainsKey(i)==true&&b.npcDailyDataDict?.ContainsKey(i)==true&&
                    a.npcDailyDataDict[i]!=null&&b.npcDailyDataDict[i]?.canGift==false)
                    a.npcDailyDataDict[i].canGift=false;
                if(a.npcChatRecord!=null&&i<a.npcChatRecord.Length)a.npcChatRecord[i]=b.npcChatRecord[i];
            }
        }
        internal static void Merge(DataSlot destination,DataSlot source,List<InventoryItem> spare=null,bool copyLetter=false){
            bool bag=false,social=false,skills=false;
            var items=destination.dataDict.GetEnumerator();
            while(items.MoveNext()){
                var pair=items.Current;var a=pair.Value;
                if(a==null||!source.dataDict.ContainsKey(pair.Key))continue;
                var b=source.dataDict[pair.Key];if(b==null)continue;
                if(a.inventoryDict?.ContainsKey(Bag)==true&&b.inventoryDict?.ContainsKey(Bag)==true){
                    CopyRack(a,b);ChestIdentity.CompleteRack(a,b);BagData(a,b,spare);bag=true;
                }
                if(copyLetter&&a.mailHasSent!=null&&b.mailHasSent!=null)Welcome.CopyMail(a,b);
                if(a.npcSocialStates!=null&&b.npcSocialStates!=null){Social(a,b,SameDay(destination,source));social=true;}
                if(a.totalEXP!=null&&b.totalEXP!=null&&a.totalEXP.Length==b.totalEXP.Length){
                    a.totalEXP=b.totalEXP;a.skillLearned=b.skillLearned;
                    a.fishingGameBestRecord=Math.Max(a.fishingGameBestRecord,b.fishingGameBestRecord);
                    skills=true;
                }
                if(a.craftingLearnedList!=null&&b.craftingLearnedList!=null)a.craftingLearnedList=b.craftingLearnedList;
                if(a.characterData!=null&&b.characterData!=null){
                    a.playerHealthDict=b.playerHealthDict;
                    a.totalContributeValue=b.totalContributeValue;
                }
            }
            if(!bag||!social||!skills)throw new InvalidDataException(Loc.T("存档缺少角色记录，不能安全同步。","Missing character data. Sync stopped."));
        }
        static string Content(Items list){
            if(list==null)return "-";
            var text=new System.Text.StringBuilder();
            for(int i=0;i<list.Count;i++){
                var it=list[i];if(!Has(it))continue;
                text.Append(i).Append('/').Append(it.itemID).Append('/').Append(it.itemAmount).Append('/').Append(it.otherDataIndex).Append(',');
            }
            return text.ToString();
        }
        internal static void VerifyContainers(GameSaveData inv,System.Text.StringBuilder snapshot=null){
            // The installed game reads ten equipment positions and one quick
            // slot. Do not mistake a truncated character file for an empty bag.
            var bags=inv?.inventoryDict;
            if(bags==null||!bags.ContainsKey(Bag)||bags[Bag]?.Count is null or <20 or >512||
               inv.equipmentBag?.Count is null or <10 or >512||bags[Bag].Count<Capacity(inv.equipmentBag)||
               !bags.ContainsKey(Quick)||bags[Quick]?.Count!=1||
               bags.ContainsKey("ContributeBox")&&bags["ContributeBox"]?.Count is null or <1)
                throw new InvalidDataException(Loc.T("背包、装备或快捷栏记录不完整，已保留原档。","Incomplete bag, equipment or quick slot. Original save preserved."));
            // Player-owned lists are not furniture. In particular, the player,
            // quick slot and contribution box have no timer or color by design.
            var it=inv.inventoryDict.GetEnumerator();
            while(it.MoveNext()){
                var key=it.Current.Key;
                if(key==Bag||key==Quick||key=="ContributeBox")continue;
                bool color=inv.inventoryColorDict!=null&&inv.inventoryColorDict.ContainsKey(key);
                bool time=inv.inventorTimeSpanDict!=null&&inv.inventorTimeSpanDict.ContainsKey(key);
                // All other bags come from boxDataDict, including machines,
                // exterior decorations and farm buckets. Unknown names cannot
                // be used as an exemption when both metadata entries are gone.
                if(!color||!time||it.Current.Value==null||key==Rack&&it.Current.Value.Count!=10)
                    throw new InvalidDataException(Loc.T("容器资料不完整，已停止写回并保留原档。","Incomplete storage data. The original save was preserved."));
                if(snapshot==null)continue;
                var ts=inv.inventorTimeSpanDict[key];
                snapshot.Append('|').Append(key).Append('#').Append(inv.inventoryColorDict[key]);
                if(ts==null)snapshot.Append("/none");
                else snapshot.Append('/').Append(ts.Year).Append('/').Append(ts.Season).Append('/').Append(ts.Day)
                    .Append('/').Append(ts.TwoHours).Append('/').Append(ts.Quarters).Append('/').Append(ts.Seconds);
            }
        }
        // Check complete playable saves, not the new-character stub which
        // the game fills during its prologue. Old slots may legitimately
        // have no diary, daily NPC data or saved scene name.
        internal static void VerifyRole(DataSlot d)
        {
            if(d?.dataDict==null)throw Incomplete("角色", "character");
            var rows=Groups(d).ToArray();
            GameSaveData One(Func<GameSaveData,bool> match,string cn,string en){
                GameSaveData found=null;
                foreach(var row in rows)if(match(row)){
                    if(found!=null)throw Incomplete(cn,en);
                    found=row;
                }
                return found??throw Incomplete(cn,en);
            }
            var clock=One(x=>x.timeDict!=null,"时间","clock").timeDict;
            foreach(var key in new[]{"gameYear","gameSeason","gameDay","gameTwoHour","gameQuarter","gameSecond","gameWeather"})
                if(!clock.ContainsKey(key))throw Incomplete("时间","clock");
            var hp=One(x=>x.characterData!=null,"角色","character").playerHealthDict;
            if(hp==null||!hp.ContainsKey("currentHpValue")||!hp.ContainsKey("currentEnergyValue")||
                !float.IsFinite(hp["currentHpValue"])||!float.IsFinite(hp["currentEnergyValue"]))
                throw Incomplete("体力和精力","health and energy");
            var pos=One(x=>x.characterPosDict!=null,"位置","position").characterPosDict;
            var v=pos.ContainsKey("Player")?pos["Player"]:null;
            if(v==null||!float.IsFinite(v.x)||!float.IsFinite(v.y)||!float.IsFinite(v.z))
                throw Incomplete("位置","position");
            var npc=One(x=>x.npcSocialStates!=null,"村民","villagers");
            if(npc.npcSocialStates.Length<28||npc.npcChatRecord?.Length!=npc.npcSocialStates.Length)
                throw Incomplete("村民记忆","villager memories");
            for(int i=0;i<28;i++)if(npc.npcSocialStates[i]==null||npc.npcChatRecord[i]==null)
                throw Incomplete("村民记忆","villager memories");
            var progress=One(x=>x.totalEXP!=null,"经验","experience");
            if(progress.totalEXP.Length<7||progress.skillLearned==null)throw Incomplete("技能","skills");
            if(One(x=>x.inventoryDict?.ContainsKey(Bag)==true,"背包","inventory").cookingLearnedList==null)
                throw Incomplete("食谱","recipes");
            One(x=>x.craftingLearnedList!=null,"图谱","blueprints");
            One(x=>x.receivedQuest!=null,"任务","quests");
            One(x=>x.finishTimelineID!=null,"剧情","story");
            One(x=>x.firstLoadDict!=null,"地图","map");
        }
        static InvalidDataException Incomplete(string cn,string en)=>new InvalidDataException(
            Loc.English?$"Missing or invalid {en} data. Original save preserved.":$"存档中的{cn}记录缺失或异常。已停止并保留原档。");
        // Run before the player leaves the menu. The metadata fix here is on
        // the in-memory inspection copy only, never on an original save file.
        internal static void Preflight(DataSlot d){
            VerifyRole(d);
            var inv=Inventory(d);
            ChestIdentity.CompleteRack(inv);
            VerifyContainers(inv);
        }
        static void BookIds(System.Text.StringBuilder text,string key,Il2CppSystem.Collections.Generic.List<int> ids){
            if(ids==null)return;
            text.Append('|').Append(key).Append('[');
            for(int i=0;i<ids.Count;i++)text.Append(ids[i]).Append(',');
            text.Append(']');
        }
        internal static string Snapshot(DataSlot d){
            var inv=Inventory(d);
            var text=new System.Text.StringBuilder(Content(inv.inventoryDict[Bag]));
            text.Append('|').Append(Content(inv.equipmentBag));
            VerifyContainers(inv,text);
            var it=inv.inventoryDict.GetEnumerator();
            while(it.MoveNext())if(it.Current.Key!=Bag)text.Append('|').Append(it.Current.Key).Append('=').Append(Content(it.Current.Value));
            foreach(var g in Groups(d)){
                if(g.timeDict!=null){
                    var t=g.timeDict.GetEnumerator();
                    while(t.MoveNext())text.Append(t.Current.Key).Append(t.Current.Value);
                }
                if(g.npcSocialStates!=null)for(int i=0;i<g.npcSocialStates.Length;i++){
                    var npc=g.npcSocialStates[i];
                    text.Append('/').Append(npc?.affinity).Append('/').Append(npc?.isBirthdayKnown);
                    if(npc?.sentGiftIds?.Count>0)BookIds(text,"gift",npc.sentGiftIds);
                    if(g.npcDailyDataDict?.ContainsKey(i)==true)text.Append('/').Append(g.npcDailyDataDict[i]?.canGift);
                }
                if(g.totalEXP!=null)for(int i=0;i<g.totalEXP.Length;i++)text.Append('/').Append(g.totalEXP[i]);
                BookIds(text,"cook",g.cookingLearnedList);
                BookIds(text,"craft",g.craftingLearnedList);
                BookIds(text,"events",g.finishTimelineID);
                if(g.firstLoadDict!=null&&g.firstLoadDict.ContainsKey("01.Farm"))text.Append("|farm:").Append(g.firstLoadDict["01.Farm"]);
                text.Append(g.currentSceneName).Append(g.tileDetailsSaveDict?.Count).Append(g.finishTimelineID?.Count)
                    .Append(g.receivedQuest?.Count).Append(g.cookingLearnedList?.Count).Append(g.skillLearned?.Count);
            }
            return text.ToString();
        }
    }
}
