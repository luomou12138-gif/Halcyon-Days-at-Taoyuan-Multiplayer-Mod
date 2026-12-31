using System;
using UnityEngine;
using X.Map;
using X.CropPlant;
using X.Inventory;

namespace TaoyuanTogether
{
    internal sealed partial class Fields
    {
        // Pickaxe/axe/sickle hits come from the live swing collider. Their Use()
        // stubs are shared by other IL2CPP classes, so never patch those stubs.
        internal bool Hit(ToolTrigger trigger,Collider2D other)
        {
            if(!room.Client||!Profiles.InVisit||room.Scene!=Scenes.Farm||!trigger||!other)return true;
            var tool=trigger.item;
            if(tool==null||tool.itemType is not (ItemType.ToolAxe or ItemType.ToolPickaxe or ItemType.ToolSickle))return true;
            if(!Synced||!SameFarm||!room.Online)return false;
            if(tool.itemType!=ItemType.ToolSickle)return true;
            var grass=other.GetComponentInParent<Crop>();
            if(grass&&QueueHit(grass.currentTile,tool))trigger.HitItem=true;
            return false;
        }
        internal bool RockHit(Stone rock,ItemDetails tool)
        {
            if(!room.Client||!Profiles.InVisit||room.Scene!=Scenes.Farm)return true;
            if(Synced && SameFarm && room.Online && rock && tool!=null && tool.itemType is ItemType.ToolAxe or ItemType.ToolPickaxe)
                QueueHit(rock.currentTile,tool);
            return false;
        }
        bool QueueHit(TileDetails tile,ItemDetails tool)
        {
            if(tile==null||!room.Self.Can(Rights.Clear))return false;
            int key=Soil.KeyOf(tile.gridX,tile.gridY);
            if(!state.TryGetValue(key,out var soil)||busy.Contains(key)||!ValidTool(tool))return false;
            if(tool.itemType==ItemType.ToolSickle?(soil.Seed<4310||soil.Seed>4319):(soil.Seed<4401||soil.Seed>4405))return false;
            if(swing!=null && swing.Item!=tool.itemID)SendSwing();
            if(swing==null)swing=new Job{Item=tool.itemID,Slot=-1,Kind=ToolTypeExtension.ToToolType(tool.itemType),Face=room.Looks.CurrentAim,Start=Session.Now};
            if(swing.Keys.Count<(tool.itemType==ItemType.ToolSickle?9:1)){
                busy.Add(key);swing.Keys.Add(key);return true;
            }
            return false;
        }
        void SendSwing()
        {
            var pending=swing;swing=null;
            if(pending!=null && pending.Keys.Count>0)Submit(pending);
        }
        bool ClearBrush(TileDetails tile,ItemDetails tool,Vector2 at)
        {
            int key=Soil.KeyOf(tile.gridX,tile.gridY);
            if(!visuals.TryGetValue(key,out var go)||!go||!go.activeSelf){
                IndexVisuals();
                if(!visuals.TryGetValue(key,out go)||!go||!go.activeSelf)return false;
            }
            if(tool.itemType==ItemType.ToolSickle){
                if(tile.seedID<4310||tile.seedID>4319)return false;
                var crop=go.GetComponent<Crop>();
                if(!crop||crop.currentTile==null||crop.currentTile.seedID!=tile.seedID||crop.cropDetails==null||
                    !crop.cropDetails.CheckToolAvailable(tool.itemID))return false;
                int prev=tile.seedID;
                collecting=true;
                crop.ProcessToolAction(at);
                return tile.seedID!=prev;
            }
            if(tile.seedID<4401||tile.seedID>4405)return false;
            var rock=go.GetComponent<Stone>();
            if(!rock||rock.currentTile==null||rock.currentTile.seedID!=tile.seedID||rock.stoneDetails==null||rock.hasKey)return false;
            int x=tile.gridX,y=tile.gridY;
            bool can=tool.itemType==ItemType.ToolAxe
                ?new ToolAxe().CoreValidationLogic(x,y,tool.itemID)
                :new ToolPickaxe().CoreValidationLogic(x,y,tool.itemID);
            if(!can)return false;
            int before=rock.harvestActionCount,old=tile.seedID;
            collecting=true;rock.ProcessToolAction(tool,at);
            return old!=tile.seedID||!rock||rock.harvestActionCount!=before;
        }
        static bool ApplyFertilizer(TileDetails z,ItemDetails item,GridMapManager g)
        {
            var action=new ToolManure();
            int id=item.itemID;
            if(z.daySinceDug<0 || !action.CoreValidationLogic(z.gridX,z.gridY,id))return false;
            var type=action.GetManureType(id);int index=(int)type;
            int level=action.GetManureLevel(id,type);int lifetime=action.GetMaxManureDay(type,level);
            if(index<0||index>=4||z.manureLevel==null||z.manureLevel.Length<=index||z.manureExitDays==null||z.manureExitDays.Length<=index)return false;
            z.manureLevel[index]=level;z.manureExitDays[index]=lifetime;
            g.SetManureGround(z,type);g.UpdateTileDetails(z);
            return true;
        }
    }
}

