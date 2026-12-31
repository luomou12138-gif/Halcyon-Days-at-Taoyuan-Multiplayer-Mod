using Loc=TogetherNotice.LocalText;
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using X.Craft;
using X.Map;
using X.Inventory;
using Obj=UnityEngine.Object;
using GameBox=global::Box;

namespace TaoyuanTogether
{
    internal sealed partial class Fields
    {
        internal (short X,short Y,int Id)? FindStorage(Vector2 at)
        {
            float range=2.6f*2.6f;(short,short,int)? best=null;
            foreach(var p in projected.Values){
                if(p.Id<6001||p.Id>6003||!p.Display)continue;
                float d=(at-(Vector2)p.At).sqrMagnitude;
                if(d<range){range=d;best=p.Key;}
            }
            return best;
        }
        internal bool ViewingHome=>room.Online&&room.Scene>=15&&room.Scene<=17&&room.Owner?.Map==room.Scene;
        internal bool CanBuild=>Together&&Synced||ViewingHome&&Session.Now>=earliest;
    }

    internal sealed partial class SharedWorld
    {
        internal readonly struct BagEntry
        {
            internal readonly int Id,Count;
            internal readonly bool Allowed;
            internal BagEntry(int id,int n,bool ok){Id=id;Count=n;Allowed=ok;}
        }
        internal sealed class Container
        {
            internal short X,Y;
            internal int Id,Revision;
            internal BagEntry[] Slots;
            internal Vector2 At=>new Vector2(X/32f,Y/32f);
            internal ActionData Request(ActionKind kind)=>new ActionData{Kind=kind,Container=Id,X=X,Y=Y,Revision=Revision};
        }
        internal Container Box{get;private set;}
        ActionData pendingBox;
        double boxUntil,boxWatch,boxNext;
        internal bool LoadingBox=>pendingBox!=null;
        internal bool Placing{get;private set;}
        internal bool CoverCost(int slot,int count)=>Placing&&slot==0&&count==1;
        internal Container NearestBox()
        {
            if(!room.Client||!room.Farm.CanBuild||!Shared)return null;
            var p=room.Farm.FindStorage(room.Self.Pos);
            if(p==null)return null;
            return new Container{X=p.Value.X,Y=p.Value.Y,Id=p.Value.Id};
        }
        internal void OpenContainer()
        {
            if(!room.Client||!room.Online||!room.CanSave)return;
            if(!room.Self.Can(Rights.ViewBox)){room.Note(Loc.T("房主尚未开放查看箱子。","Ask the host for chest access."));return;}
            var near=NearestBox();if(near==null){room.Note(Loc.T("请靠近房主的木箱、竹编箱或高级木箱。","Approach the host's wood, bamboo or large chest."));return;}
            if(Busy||!enabled||LoadingBox)return;
            room.Panel.ShowContainer();
            Query(near);
        }
        void Query(Container origin)
        {
            if(Session.Now<boxNext||pendingBox!=null)return;
            pendingBox=origin.Request(ActionKind.Inspect);pendingBox.Map=room.Scene;
            boxUntil=Session.Now+7;boxNext=Session.Now+.3;boxWatch=Session.Now+2.4;
            room.Send(Op.WorldRequest,pendingBox.Write);
        }
        internal void RefreshBox(){if(Box!=null&&enabled&&!Busy)Query(Box);}
        internal void CloseContainer(){Box=null;pendingBox=null;boxNext=0;}
        void BoxTick()
        {
            if(!room.Client||(!LoadingBox&&Box==null))return;
            if(!Shared||!room.Self.Can(Rights.ViewBox)||!room.Panel.Open||room.Panel.Tab!=1||
               (Box!=null&&(Box.At-room.Self.Pos).sqrMagnitude>9)){CloseContainer();return;}
            if(LoadingBox&&Session.Now>boxUntil){CloseContainer();room.Note(Loc.T("箱子已关闭，请重新靠近后再试。","Chest closed. Move closer and retry."));return;}
            if(Session.Now>=boxWatch&&room.CanSave)RefreshBox();
        }
        internal void Store(bool deposit,int slot,int item,int count)
        {
            if(Box==null||LoadingBox||!Shared)return;
            var a=Box.Request(deposit?ActionKind.Deposit:ActionKind.Take);
            a.Slot=slot;a.Item=item;a.Amount=count;
            if(!deposit&&(slot<0||slot>=Box.Slots.Length||Box.Slots[slot].Id!=item||!Box.Slots[slot].Allowed||Box.Slots[slot].Count<count)){
                room.Note(Loc.T("箱内物品有变化，请重新选择。","Contents changed. Select again."));return;
            }
            Start(a);
        }
        void ReadContainer(BinaryReader r)
        {
            Guid id=new Guid(r.Exact(16));
            if(pendingBox?.Id!=id||!room.Self.Can(Rights.ViewBox)||!Shared)return;
            var a=pendingBox;pendingBox=null;
            if(!room.Panel.Open||room.Panel.Tab!=1||a.Map!=room.Scene)return;
            var box=new Container{X=a.X,Y=a.Y,Id=a.Container,Revision=r.ReadInt32(),Slots=new BagEntry[r.Count(160)]};
            for(int i=0;i<box.Slots.Length;i++){
                int item=r.Int(0,300000),count=r.Int(0,1000000);bool ok=r.ReadBoolean();
                box.Slots[i]=new BagEntry(item,count,ok&&item>0&&SafeStack(item));
            }
            r.End();Box=box;
        }
        GameBox FindBox(ActionData a)
        {
            if(a.Container<6001||a.Container>6003)return null;
            foreach(var f in room.Farm.LocalFurniture()){
                if(!f||!f.gameObject.activeInHierarchy||f.gameObject.scene.name!=Scenes.Keys[a.Map]||f.furnitureDetails?.furnitureType!=FurnitureType.Box||f.furnitureDetails.furnitureID!=a.Container)continue;
                var p=f.transform.position;
                if(Village.Q(p.x)!=a.X||Village.Q(p.y)!=a.Y)continue;
                return f.GetComponentInChildren<GameBox>();
            }
            return null;
        }
        string SaveBoxChange(Member visitor,ActionData action,GameBox box,int index,int n){
            var bag=box.boxBagData.itemList;
            var before=bag[index];
            bool saved=false;
            try{
                var expected=n==0?new InventoryItem():new InventoryItem{itemID=action.Item,itemAmount=n,otherDataIndex=0};
                bag[index]=expected;
                bool Same(InventoryItem it)=>it.itemID==expected.itemID&&it.itemAmount==n&&it.otherDataIndex==0;
                string key="Box"+box.boxIndex;
                if(Same(bag[index]))saved=room.Gifts.CommitBox(action.Id,visitor.Key,data=>{
                    var all=Personal.Inventory(data).inventoryDict;
                    if(!all.ContainsKey(key))return false;
                    var items=all[key];
                    return items!=null&&items.Count==bag.Count&&index<items.Count&&Same(items[index]);
                });
                return saved?null:Loc.T("公共箱未能保存，本次存取已取消。","Could not save the shared chest. Transfer cancelled.");
            }finally{
                if(!saved)bag[index]=before;
            }
        }

        string CheckContainer(Member m,ActionData a,bool commit)
        {
            if(!room.Farm.CanBuild||a.Container<6001||a.Container>6003||
               (m.Pos-new Vector2(a.X/32f,a.Y/32f)).sqrMagnitude>9)return Loc.T("请靠近箱子后再试。","Move closer to the chest.");
            var box=FindBox(a);
            if(box&&a.Container==NativeChest.Kind&&NativeChest.InSerialRange(box.boxIndex)&&NativeChest.Linked(box.GetComponentInParent<Furniture>()))return Loc.T("这是私人访客箱，不能作为公共箱打开。","Private guest chest. Shared access does not apply.");
            var bag=box?.boxBagData?.itemList;
            if(!box||bag==null||bag.Count<1||bag.Count>160)return Loc.T("箱子已移动或尚未准备好。","Chest moved or not ready.");
            int revision=box.GetInstanceID();
            int free=-1,match=-1;
            for(int i=0;i<bag.Count;i++){
                var x=bag[i];
                revision=unchecked(((revision*37+x.itemID)*37+x.itemAmount)*37+x.otherDataIndex);
                if(x.itemID<=0||x.itemAmount<=0){if(free<0)free=i;}
                else if(x.itemID==a.Item&&x.otherDataIndex==0&&x.itemAmount<=99-a.Amount&&match<0)match=i;
            }
            if(a.Kind==ActionKind.Inspect){
                room.SendTo(m,Op.BoxView,w=>{
                    w.Write(a.Id.ToByteArray());w.Write(revision);w.Write((ushort)bag.Count);
                    for(int i=0;i<bag.Count;i++){
                        var x=bag[i];bool occupied=x.itemID>0&&x.itemID<=300000&&x.itemAmount>0;
                        w.Write(occupied?x.itemID:0);w.Write(occupied?Math.Min(1000000,x.itemAmount):0);
                        w.Write(occupied&&x.otherDataIndex==0&&SafeStack(x.itemID));
                    }
                });
                return null;
            }
            if(room.Gifts.OlderMarket)return Loc.T("请房主读取最新同游档，再存取公共箱。","Load the latest co-op save to use shared storage.");
            if(!room.Gifts.CanStore)return Loc.T("房主正忙或存档未就绪，公共箱暂时只可查看。","Host busy or save unavailable. Shared chest is view only.");
            if(a.Revision!=revision)return Loc.T("箱子内容已变化，请刷新后重新选择。","Contents changed. Refresh and select again.");
            if(a.Kind==ActionKind.Deposit){
                int to=match>=0?match:free;
                if(to<0)return Loc.T("箱子空间不足。","Chest full.");
                if(commit){
                    int n=a.Amount+(match<0?0:bag[to].itemAmount);
                    return SaveBoxChange(m,a,box,to,n);
                }
            }else{
                if(a.Slot<0||a.Slot>=bag.Count)return Loc.T("请重新选择箱内物品。","Select the item again.");
                var old=bag[a.Slot];int rest=old.itemAmount-a.Amount;
                if(old.itemID!=a.Item||old.otherDataIndex!=0||rest<0)return Loc.T("箱内物品不足。","Not enough items in the chest.");
                if(commit){
                    return SaveBoxChange(m,a,box,a.Slot,rest);
                }
            }
            return null;
        }

        internal void Place(ValidationResults v)
        {
            if(!room.Client||!room.Online||Busy||v?.itemDetails==null)return;
            if(!room.Self.Can(Rights.Place)){room.Note(Loc.T("房主尚未允许你放置家具。","Furniture placement needs host approval."));return;}
            if(!room.Farm.CanBuild){room.Note(Loc.T("请与房主在同一农场或屋内，等待同步完成。","Join the host at the farm or indoors. Wait for sync."));return;}
            var points=v.executionPoint;var valid=v.gridValidate;
            if(v.fromQSlot||v.bagIndex<0||points==null||points.Length<1||v.rotateIndex<0||v.rotateIndex>3){
                room.Note(Loc.T("请从背包选择家具，再选一个可摆放的位置。","Select furniture in your bag and choose a valid spot."));return;
            }
            if(valid!=null)for(int i=0;i<valid.Length;i++)if(!valid[i]){room.Note(Loc.T("请选一块空地。","Pick a clear space."));return;}
            var p=points[0];if(Math.Abs((long)p.x)>256||Math.Abs((long)p.y)>256)return;
            Start(new ActionData{Kind=ActionKind.Place,Slot=v.bagIndex,Item=v.itemDetails.itemID,Amount=1,
                X=(short)p.x,Y=(short)p.y,Rotate=(byte)v.rotateIndex});
        }
        string CheckPlacement(Member m,ActionData a,bool commit)
        {
            if(!room.Farm.CanBuild||Math.Abs((int)a.X)>256||Math.Abs((int)a.Y)>256||
                (m.Pos-new Vector2(a.X+.5f,a.Y+.5f)).sqrMagnitude>36)return Loc.T("请站到摆放点附近。","Move closer to the spot.");
            var c=CraftingManager.Instance;var map=GridMapManager.Instance;var it=Detail(a.Item);
            var def=c?.craftingDataList_SO?.GetCraftingDetailsFromFurniture(a.Item);
            if(!c||!map||it?.itemType!=ItemType.Furniture||def==null||def.furnitureID!=a.Item||def.buildPrefab==null||a.Rotate>=def.buildPrefab.Length||
               def.furnitureCategory is FurnitureCategory.Shed or FurnitureCategory.BuildingUnderConstruction or FurnitureCategory.Bed or FurnitureCategory.FarmTools ||
               def.furnitureType is FurnitureType.Railing or FurnitureType.Floor or FurnitureType.Carpet)
               return Loc.T("建筑、地面、栏杆、床和生产设施请由房主放置。","Buildings, floors, fences, beds and machines are host-only.");
            if((a.Rotate!=0&&!def.canRotate)||!def.buildPrefab[a.Rotate])return Loc.T("这个方向不可用。","Invalid direction.");
            var size=def.GetFurnitureSize(a.Rotate);
            int width=Mathf.CeilToInt(size.x),height=Mathf.CeilToInt(size.y);
            if(width<1||height<1||width>12||height>12)return Loc.T("无法核对家具尺寸。","Could not verify furniture size.");
            var tool=new ToolFurniture();
            for(int y=0;y<height;y++)for(int x=0;x<width;x++){
                int px=a.X+x,py=a.Y+y;
                var tile=map.GetTileDetailsCurrentScene(new Vector3Int(px,py,0));
                if(tile==null||!tile.canPlaceFurniture||tile.seedID>0||tile.instanceFurnitureID>0||
                   def.furniturePlace==null||(int)tile.furniturePlace<0||(int)tile.furniturePlace>=def.furniturePlace.Length||
                   !def.furniturePlace[(int)tile.furniturePlace]||!tool.CoreValidationLogic(px,py,def,it))
                    return Loc.T("该位置不适合放置，或已被占用。","Invalid or occupied space.");
                foreach(var player in room.People.Values)if(player.Ready&&player.Map==a.Map&&
                    Mathf.FloorToInt(player.Pos.x)==px&&Mathf.FloorToInt(player.Pos.y)==py)return Loc.T("摆放位置有人，请先让开。","Someone is standing here.");
            }
            if(!commit)return null;
            // The native builder charges the bag slot synchronously. Only the visitor
            // pays, so suppress that single host-side cost, and verify slot zero on exit.
            var bag=InventoryManager.Instance.playerBag.itemList;
            if(bag==null||bag.Count==0)return Loc.T("房主背包未就绪。","Host bag not ready.");
            var saved=bag[0];
            var prior=new HashSet<int>(room.Farm.LocalFurniture().Where(f=>f).Select(f=>f.GetInstanceID()));
            Placing=true;
            try{c.OnBuildFurnitureEvent(new Vector2Int(a.X,a.Y),a.Item,0,a.Rotate);}
            finally{
                Placing=false;
                var now=bag[0];
                if(now.itemID!=saved.itemID||now.itemAmount!=saved.itemAmount||now.otherDataIndex!=saved.otherDataIndex){
                    bag[0]=saved;EventHandler.CallUpdateInventoryUI(InventoryLocation.PlayerBagPanel);
                }
            }
            room.Farm.ForgetFurniture();
            if(!room.Farm.LocalFurniture().Any(f=>f&&f.furnitureDetails?.furnitureID==a.Item&&
                f.gameObject.scene.name==Scenes.Keys[a.Map]&&!prior.Contains(f.GetInstanceID())))return Loc.T("未能放置家具。","Could not place furniture.");
            room.Farm.PropChanged();return null;
        }
    }
}
