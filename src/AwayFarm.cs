using Loc=TogetherNotice.LocalText;
using System;
using UnityEngine;
using X.Map;
using X.Inventory;
using X.CropPlant;
using Obj=UnityEngine.Object;

namespace TaoyuanTogether
{
    internal sealed partial class Fields
    {
        // GridMapManager keeps TileDetails for all maps in persistent storage.
        // Its currentGrid, tilemaps, UpdateTileDetails, tools and cropParent are
        // scene-local. Never call them with a farm coordinate while away.
        bool RemoteFarm=>room.Host&&room.Scene!=Scenes.Farm;
        bool FarmAudience{
            get{
                foreach(var m in room.People.Values)if(m!=room.Self&&m.InFarm)return true;
                return false;
            }
        }
        bool CanShovel(TileDetails z,PlantManager pm){
            if(z==null||z.daySinceDug<0||!z.NoFurniture()||z.canGenerateDiggableSand)return false;
            if(z.seedID<=0)return true;
            if(!pm||!allowedSeeds.Contains(z.seedID))return false;
            var crop=pm.GetCropDetails(z.seedID);
            return crop!=null?crop.isCrop:pm.GetFlowerDetails(z.seedID)!=null;
        }
        bool OffSite(TileDetails z,ItemDetails it){
            if(!RemoteFarm||!room.Online||!z.NoFurniture())return false;
            var pm=PlantManager.Instance;if(!pm)return false;
            int id=it.itemID;
            switch(it.itemType){
                case ItemType.ToolShovel:
                    if(!CanShovel(z,pm))return false;
                    // Match ToolShovel: un-tilled, dry, no crop, no fertilizer.
                    new Soil{Dug=-1,Wet=-1,Age=-1,Seed=-1,Harvest=-1,Flags=1}.Put(z);
                    blossoms.Remove(Soil.KeyOf(z.gridX,z.gridY));return true;
                case ItemType.ToolHoe:
                    if(!z.canDig||z.daySinceDug>=0||z.seedID>0)return false;
                    z.daySinceDug=0;z.canDig=false;return true;
                case ItemType.ToolBucket:
                    if(z.daySinceDug<0||z.daySinceWatered==0)return false;
                    z.daySinceWatered=0;return true;
                case ItemType.SeedCrop:case ItemType.SeedFlower:case ItemType.UpdateSeedCrop:{
                    if(z.daySinceDug<0||z.seedID>0)return false;
                    var tool=new ToolSeed();bool upgraded=tool.CheckIsUpdateSeed(it.itemType);
                    int basic=tool.GetBasicSeedID(id,upgraded);
                    if(!allowedSeeds.Contains(basic)||basic<=0||!pm.SeedSeasonAvailable(basic))return false;
                    if(it.itemType==ItemType.SeedFlower){
                        var flower=pm.GetFlowerDetails(basic);if(flower==null)return false;
                        if(flower.IsDistributionSeed()){
                            int resolved=flower.GetRandomDistributionSeed();
                            if(!mixedSeeds.TryGetValue(basic,out var choices)||!choices.Contains(resolved)||!allowedSeeds.Contains(resolved))return false;
                            basic=resolved;
                        }
                    }else if(pm.GetCropDetails(basic)==null)return false;
                    z.seedID=basic;z.isUpdateSeed=upgraded;z.growthDays=0;z.isSecondGrowth=false;
                    z.lastHarvestDay=-1;z.canDig=false;return true;
                }
                case ItemType.Manure:{
                    if(z.daySinceDug<0||z.seedID>0||!z.NoManure())return false;
                    var manure=new ToolManure();var kind=manure.GetManureType(id);
                    int j=(int)kind,grade=manure.GetManureLevel(id,kind);
                    if(j is <0 or >3||z.manureLevel==null||j>=z.manureLevel.Length||z.manureExitDays==null||j>=z.manureExitDays.Length)return false;
                    int days=manure.GetMaxManureDay(kind,grade);
                    z.manureLevel[j]=grade;z.manureExitDays[j]=days;return true;
                }
                case ItemType.ToolBasket:return PickOffSite(z,id,pm);
                default:return false;
            }
        }
        bool PickOffSite(TileDetails z,int tool,PlantManager pm){
            if(z.seedID<=0||z.daySinceDug<0||!allowedSeeds.Contains(z.seedID))return false;
            var crop=pm.GetCropDetails(z.seedID);
            var flower=crop==null?pm.GetFlowerDetails(z.seedID):null;
            if(crop==null&&flower==null)return false;
            if(crop!=null&&(!crop.isCrop||!crop.CheckToolAvailable(tool)))return false;
            int days=crop!=null?crop.TotalGrowthDays:flower.TotalGrowthDays;
            int regrow=crop!=null?crop.daysToRegrow:flower.daysToRegrow;
            if(days<1||z.growthDays<days)return false;
            int total=0;foreach(var n in harvest.Values)total+=n;
            // Ask the game's own harvest table for the yield. Never display a
            // crop in the host's current scene or let drops hit their bag.
            var tmp=new GameObject("FarmYield");tmp.SetActive(false);
            try{
                collecting=true;
                if(crop!=null){
                    var sample=tmp.AddComponent<Crop>();
                    sample.currentTile=z;sample.cropDetails=crop;sample.SpawnHarvestItems();
                }else{
                    var sample=tmp.AddComponent<Flower>();
                    sample.currentTile=z;sample.flowerDetails=flower;sample.SpawnHarvestItems();
                }
            }finally{collecting=false;Obj.Destroy(tmp);}
            foreach(var n in harvest.Values)total-=n;
            if(total>=0)return false;
            if(regrow>0){
                z.isSecondGrowth=true;z.growthDays=Math.Max(0,days-regrow);
                z.lastHarvestDay=TimeManager.Instance.GetGameDay;
            }else{
                z.seedID=-1;z.isUpdateSeed=z.isSecondGrowth=false;
                z.growthDays=-1;z.lastHarvestDay=-1;
            }
            return true;
        }
    }
}
