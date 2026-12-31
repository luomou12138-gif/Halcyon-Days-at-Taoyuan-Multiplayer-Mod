using Loc=TogetherNotice.LocalText;
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using X.Map;
using X.CropPlant;
using X.Inventory;
using X.Quest;
using X.Skill;

namespace TaoyuanTogether
{
    internal sealed partial class Fields
    {
        sealed class Job
        {
            public int Item,Slot;
            public ToolType Kind;
            public Direction Face;
            public List<int> Keys=new();
            public double Start;
        }
        readonly Dictionary<uint,Job> outstanding=new();
        readonly HashSet<int> busy=new();
        readonly Dictionary<int,Soil> hostBefore=new();
        readonly Dictionary<int,int> harvest=new();
        readonly Dictionary<SkillType,int> experience=new();
        Job swing;
        readonly Dictionary<byte,double> rate=new();
        uint jobId;
        bool collecting,executing;
        internal string LastAction="";
        internal int Pending=>outstanding.Count;
        void ClearJobs(){swing=null;busy.Clear();outstanding.Clear();harvest.Clear();experience.Clear();collecting=executing=false;rate.Clear();}
        void TickJobs()
        {
            if(swing!=null && Session.Now-swing.Start>=.065)SendSwing();
            if(outstanding.Count==0)return;
            foreach(var id in outstanding.Where(p=>Session.Now-p.Value.Start>12).Select(p=>p.Key).ToArray()){
                foreach(int key in outstanding[id].Keys)busy.Remove(key);
                outstanding.Remove(id);room.Note(Loc.T("农活确认超时，正在校对农田。","Farm reply late. Checking the field."));Resync();
            }
        }
        static bool Supported(ItemType kind)=>kind is ItemType.ToolHoe or ItemType.ToolShovel or ItemType.ToolBucket or ItemType.SeedCrop or ItemType.UpdateSeedCrop or ItemType.SeedFlower or ItemType.ToolBasket
            or ItemType.ToolSickle or ItemType.ToolAxe or ItemType.ToolPickaxe or ItemType.Manure;
        static bool LocalItem(ToolType type)=>type is ToolType.UseItem or ToolType.Equipment or ToolType.FishingRod or ToolType.AnimalFeed;
        internal bool Allow(ValidationResults input)
        {
            if(!room.Client || !room.Online || input?.itemDetails==null)return true;
            if(input.itemDetails.itemType==ItemType.Furniture&&(room.Scene==Scenes.Farm||room.Scene is >=15 and <=17)){
                room.World.Place(input);return false;
            }
            if(room.Scene!=Scenes.Farm)return true;
            var item=input.itemDetails;
            // Learning affects the reader, never the shared terrain. Native
            // use checks still decide level, duplicates and book consumption.
            if(item.itemType is ItemType.Cookbook or ItemType.FurnitureBlueprint)return true;
            if(LocalItem(ToolTypeExtension.ToToolType(item.itemType)))return true;
            if(!room.Self.Can(Session.ForTool(item.itemType))){room.Note(Loc.T("房主未开放这项操作，见「权限」。","Ask the host for access to this action."));return false;}
            if(!SameFarm&&Session.ForTool(item.itemType)==Rights.Clear){
                room.Note(Loc.T("清理杂草和石头需要房主回农场。耕种和采收可以继续。","Clearing debris needs the host here. Planting and harvesting can continue."));return false;
            }
            if(!Supported(item.itemType)&&item.itemType!=ItemType.Furniture){room.Note(Loc.T("这类农场操作暂由房主完成。","Only the host can do that here."));return false;}
            if(!Synced||!Together){room.Note(Loc.T("请等农田同步完成后再操作。","Wait for farm sync to finish."));return false;}
            return true;
        }
        static List<Vector2Int> Points(ValidationResults v)
        {
            var a=v?.executionPoint;var ok=v?.gridValidate;
            var points=new List<Vector2Int>();
            if(a==null)return points;
            for(int i=0;i<Math.Min(a.Length,64);i++){
                if(ok!=null && (i>=ok.Length || !ok[i]))continue;
                points.Add(a[i]);
            }
            return points;
        }
        internal bool BeforeTool(ValidationResults v,Vector2 pos)
        {
            if(room.Host&&!executing){
                hostBefore.Clear();
                if(room.Board.Watching&&Synced&&room.Scene==Scenes.Farm)
                    foreach(var c in Points(v)){
                        int key=Soil.KeyOf(c.x,c.y);
                        if(cells.TryGetValue(key,out var z))hostBefore[key]=SharedSoil(z);
                    }
            }
            if(!room.Client||room.Scene!=Scenes.Farm||!Profiles.InVisit)return true;
            if(!room.Online||!Synced||!Together||v?.itemDetails==null)return false;
            var item=v.itemDetails;
            if(!Supported(item.itemType))return false;
            var kind=ToolTypeExtension.ToToolType(item.itemType);
            var bag=InventoryManager.Instance.playerBag.itemList;
            if(v.fromQSlot || v.bagIndex<0 || v.bagIndex>=bag.Count || bag[v.bagIndex].itemID!=item.itemID){
                room.Note(Loc.T("联机农具和种子请放在常规工具栏使用。","Use tools and seeds from the normal toolbar."));return false;
            }
            var stack=bag[v.bagIndex];
            var coords=Points(v);
            if(kind==ToolType.Bucket){
                var bucket=new ToolBucket();
                if(coords.Count==1 && bucket.WaterFillingCheck(coords[0]))return true;
            }
            bool spends=kind==ToolType.BasicSeed||kind==ToolType.Manure;
            int available=kind==ToolType.Bucket?stack.otherDataIndex:spends?stack.itemAmount:64;
            if(kind==ToolType.Bucket||spends)
                foreach(var j in outstanding.Values)if(j.Slot==v.bagIndex)available-=j.Keys.Count;
            if(available<=0){room.Note(kind==ToolType.Bucket?Loc.T("水桶空了，先到水边打水。","Bucket empty. Refill it by the water."):Loc.T("背包里的数量不够了。","Not enough in your bag."));return false;}
            var req=new Job{Slot=v.bagIndex,Item=item.itemID,Kind=kind,Face=v.mouseDir,Start=Session.Now};
            foreach(var c in coords){
                int key=Soil.KeyOf(c.x,c.y);
                if(!state.ContainsKey(key)||busy.Contains(key)||!cells.ContainsKey(key))continue;
                busy.Add(key);req.Keys.Add(key);
                if(req.Keys.Count>=Math.Min(available,49))break;
            }
            if(req.Keys.Count==0)return false;
            Submit(req);return false;
        }
        void Submit(Job req)
        {
            uint serial=++jobId;outstanding.Add(serial,req);
            room.Send(Op.Work,w=>{
                w.Write(serial);w.Write(expect);w.Write(req.Item);w.Write((byte)req.Face);w.Write((byte)req.Keys.Count);
                foreach(int k in req.Keys){w.Write(k);w.Write(state[k].Version);}
            });
        }
        internal void AfterTool(ValidationResults v)
        {
            if(!room.Host||!Synced||executing||room.Scene!=Scenes.Farm||v==null)return;
            foreach(var c in Points(v))changes.Add(Soil.KeyOf(c.x,c.y));
            if(room.Board.Watching&&v.itemDetails!=null)
                foreach(var pair in hostBefore)
                    if(cells.TryGetValue(pair.Key,out var z))room.Board.Changed(room.Self,pair.Value,SharedSoil(z),v.itemDetails.itemType);
            hostBefore.Clear();
        }
        internal bool TakeLoot(int id,int amount)
        {
            if(!collecting || !room.Host || id<=0 || amount<1 || amount>999 || harvest.Count>=64)return false;
            if(harvest.TryGetValue(id,out int n))harvest[id]=n+amount;else harvest[id]=amount;
            return true;
        }
        internal bool SaveExperience(SkillType type,int amount)
        {
            if(!collecting || !room.Host || (int)type<0 || (int)type>6 || amount<1 || amount>5000)return false;
            experience.TryGetValue(type,out int total);
            experience[type]=Math.Min(50000,total+amount);return true;
        }
        static bool ValidTool(ItemDetails it)
        {
            if(it==null||!Supported(it.itemType))return false;
            return it.itemID switch{
                >=1001 and <=1005=>it.itemType==ItemType.ToolAxe,
                >=1011 and <=1015=>it.itemType==ItemType.ToolHoe,
                >=1021 and <=1025=>it.itemType==ItemType.ToolPickaxe,
                1031=>it.itemType==ItemType.ToolSickle,
                1071=>it.itemType==ItemType.ToolShovel,
                >=1041 and <=1045=>it.itemType==ItemType.ToolBucket,
                >=1051 and <=1055=>it.itemType==ItemType.ToolBasket,
                >=3901 and <=3910=>it.itemType==ItemType.Manure,
                _=>it.itemType is ItemType.SeedCrop or ItemType.UpdateSeedCrop or ItemType.SeedFlower
            };
        }
        void Execute(Member who,BinaryReader r)
        {
            uint serial=r.ReadUInt32();int gen=r.ReadInt32();int id=r.Int(1,999999);byte face=r.ReadByte();Packet.Require(face<=3);byte n=r.ReadByte();
            Packet.Require(n>0&&n<=49);
            var request=new Dictionary<int,uint>();
            for(int i=0;i<n;i++)Packet.Require(request.TryAdd(r.ReadInt32(),r.ReadUInt32()));
            r.End();
            if(serial<=who.WorkSerial)return;
            who.WorkSerial=serial;
            harvest.Clear();experience.Clear();
            var truth=new List<Soil>();
            int accepted=0;string reason="";
            if(!Together||!who.InFarm||!watchers.Contains(who.Id)||!Synced||gen!=generation||Session.Now-who.LastPose>3)
                reason=Loc.T("请等待农田同步完成后再试。","Wait for farm sync and try again.");
            else if(!room.Player||room.Player.currentGameState==MainGameState.Transition||!RemoteFarm&&room.Player.currentGameState==MainGameState.Timeline||room.Clock.Planning)
                reason=Loc.T("房主正在过场，请稍候。","Host in cutscene. Please wait.");
            else if(rate.TryGetValue(who.Id,out var last) && Session.Now-last<.050)
                reason=Loc.T("操作太快，请稍候。","Slow down. Try again soon.");
            else{
                var item=InventoryManager.Instance.GetItemDetails(id);
                if(!ValidTool(item))reason=Loc.T("该道具无法用于共同耕作。","Can't use that item for shared farm work.");
                else if(!who.Can(Session.ForTool(item.itemType)))reason=Loc.T("房主未开放这项农活。","The host hasn't enabled this task.");
                else{
                    var size=item.itemUseScope;
                    int max=Math.Clamp(Math.Abs(size.x*size.y),1,49);
                    if(item.itemType==ItemType.ToolSickle)max=9;
                    rate[who.Id]=Session.Now;
                    foreach(var pair in request){
                        int key=pair.Key;
                        if(!cells.TryGetValue(key,out var z))continue;
                        var old=SharedSoil(z);
                        var delta=who.Pos-new Vector2(z.gridX+.5f,z.gridY+.5f);
                        float reach=Math.Clamp(Math.Max(Math.Abs(size.x),Math.Abs(size.y))+2.3f,3.5f,9);
                        if(pair.Value==old.Version && delta.sqrMagnitude<=reach*reach && accepted<max){
                            try{
                                executing=true;
                                if(ApplyWork(z,item,who.Pos,(Direction)face)){
                                    accepted++;who.Actions++;
                                    if(room.Board.Watching)room.Board.Changed(who,old,SharedSoil(z),item.itemType);
                                }
                            }
                            catch(Exception e){Entry.Warn(Loc.T("原版农具未执行","Native tool did not run"),e);reason=Loc.T("原版农具拒绝了本次操作。","The game refused this tool action.");}
                            finally{executing=collecting=false;}
                        }
                        truth.Add(SharedSoil(z));changes.Add(key);
                    }
                    if(accepted==0 && reason=="")reason=item.itemType==ItemType.Manure?
                        Loc.T("这格暂时不能施肥。请在翻土后、播种前试试，肥料未扣除。","Fertilize after tilling, before sowing. Nothing spent."):Loc.T("目标已变化或不符合条件，未扣除物品。","Tile changed or invalid. No items spent.");
                }
            }
            room.SendTo(who,Op.Settled,w=>{
                w.Write(serial);w.Write((byte)accepted);w.Text(reason,56);w.Write((byte)harvest.Count);
                foreach(var a in harvest){w.Write(a.Key);w.Write(a.Value);}
                w.Write((byte)experience.Count);
                foreach(var a in experience){w.Write((byte)a.Key);w.Write(a.Value);}
            });
            if(truth.Count>0)SendDelta(who,truth);
            LastAction=Loc.T("访客 ","Guest ")+who.Id+Loc.T(" 道具 "," Item ")+id+Loc.T(" 通过 "," Accepted ")+accepted+"/"+n;
        }
        static ValidationResults Single(ItemDetails it,int x,int y,Direction face)
        {
            return new ValidationResults{itemDetails=it,executionPoint=new Vector2Int[]{new Vector2Int(x,y)},
                gridValidate=new bool[]{true},reversedScope=it.itemUseScope,bagIndex=0,mouseDir=face};
        }
        bool ApplyWork(TileDetails z,ItemDetails it,Vector2 at,Direction face)
        {
            if(RemoteFarm)return OffSite(z,it);
            var g=GridMapManager.Instance;var pm=PlantManager.Instance;
            int x=z.gridX,y=z.gridY,id=it.itemID;
            switch(it.itemType)
            {
                case ItemType.ToolShovel:{
                    if(!CanShovel(z,pm))return false;
                    var tool=new ToolShovel();
                    if(!tool.CoreValidationLogic(x,y,id))return false;
                    // Use the native crop removal path on the loaded farm. Never
                    // call a tool with a farm coordinate in another scene.
                    collecting=true;tool.Use(Single(it,x,y,face),at);
                    return z.daySinceDug<0&&z.seedID<=0;}
                case ItemType.ToolHoe:
                    if(z.daySinceDug>=0||z.seedID>0||!z.canDig||!new ToolHoe().CoreValidationLogic(x,y,id))return false;
                    z.daySinceDug=0;z.canDig=false;g.SetDigGround(z);g.UpdateTileDetails(z);return true;
                case ItemType.ToolBucket:
                    if(z.daySinceDug<0 || z.daySinceWatered==0 || !new ToolBucket().CoreValidationLogic(x,y))return false;
                    z.daySinceWatered=0;g.SetWaterGround(z);g.UpdateTileDetails(z);return true;
                case ItemType.SeedCrop:case ItemType.SeedFlower:case ItemType.UpdateSeedCrop:{
                    if(z.daySinceDug<0||z.seedID>0)return false;
                    var seed=new ToolSeed();bool prime=seed.CheckIsUpdateSeed(it.itemType);
                    int actual=seed.GetBasicSeedID(id,prime);
                    if(!allowedSeeds.Contains(actual)||!seed.CoreValidationLogic(x,y,actual))return false;
                    z.seedID=actual;z.isUpdateSeed=prime;z.growthDays=0;z.isSecondGrowth=false;z.lastHarvestDay=-1;z.canDig=false;
                    g.UpdateTileDetails(z);pm.OnPlantSeedEvent(actual,z);return true;}
                case ItemType.ToolBasket:{
                    var basket=new ToolBasket();
                    if(z.seedID<=0||!basket.CoreValidationLogic(x,y,id))return false;
                    var old=SharedSoil(z);
                    collecting=true;basket.Use(Single(it,x,y,face),at);
                    return !old.Same(SharedSoil(z))||harvest.Count>0;}
                case ItemType.Manure:return ApplyFertilizer(z,it,g);
                case ItemType.ToolPickaxe:case ItemType.ToolAxe:case ItemType.ToolSickle:
                    return ClearBrush(z,it,at);
                default:return false;
            }
        }
        void ReceiveJob(BinaryReader r)
        {
            uint serial=r.ReadUInt32();int count=r.ReadByte();var why=Loc.Remote(r.Text(56));
            int n=r.ReadByte();Packet.Require(n<=64);
            var loot=new List<(int id,int amount)>();
            for(int i=0;i<n;i++)loot.Add((r.Int(1,999999),r.Int(1,9999)));
            int earned=r.ReadByte();Packet.Require(earned<=7);
            var xp=new Dictionary<SkillType,int>();
            for(int i=0;i<earned;i++){
                byte skill=r.ReadByte();Packet.Require(skill<7 && xp.TryAdd((SkillType)skill,r.Int(1,50000)));
            }
            r.End();
            if(!outstanding.Remove(serial,out var req))return;
            foreach(var k in req.Keys)busy.Remove(k);
            Packet.Require(count<=req.Keys.Count);
            LastAction=Loc.T("道具 ","Item ")+req.Item+Loc.T(" 通过 "," Accepted ")+count+"/"+req.Keys.Count+Loc.T(" 掉落 "," Drops ")+n;
            if(count==0){if(why!="")room.Note(why);return;}
            var inv=InventoryManager.Instance;
            var list=inv.playerBag.itemList;
            int slot=req.Slot;
            if(slot<0 || slot>=list.Count || list[slot].itemID!=req.Item){
                slot=-1;
                for(int i=0;i<list.Count;i++)if(list[i].itemID==req.Item){slot=i;break;}
            }
            if(slot>=0){
                if(req.Kind==ToolType.BasicSeed||req.Kind==ToolType.Manure)EventHandler.CallRemoveItemInBagEvent(slot,Math.Min(count,list[slot].itemAmount));
                if(req.Kind==ToolType.Bucket)inv.UseToolBucketEvent(slot,Math.Min(count,list[slot].otherDataIndex));
            }
            room.Self.Actions+=count;
            foreach(var drop in loot){
                var item=inv.GetItemDetails(drop.id);
                if(item==null||item.itemID!=drop.id||!string.IsNullOrEmpty(item.dlcID))continue;
                EventHandler.CallHarvestAtPlayerPosition(drop.id,drop.amount);
            }
            foreach(var skill in xp)SkillManager.Instance.GetEXP(skill.Key,skill.Value);
            if(loot.Count>0||req.Kind is ToolType.BasicSeed or ToolType.Manure)room.SaveSoon(8);
            if(why!="")room.Note(why);
        }
    }
}

