using Loc=TogetherNotice.LocalText;
using System;
using System.IO;
using X.Save;
using X.Transition;

namespace TaoyuanTogether
{
    internal static partial class Profiles
    {
        // Host writes a new native table-save in the separate mod farm, not the original.
        // Reserve its name in the ledger first so a crash can be reconciled on restart.
        // Every native Save As following a host settlement inherits its receipt.
        // An older branch must not keep issuing rewards against the current ledger.
        // Use file ancestry, not last-write times (copying a save changes those).
        static string settlingSlot;
        static string MarketTag(string slot){
            if(!ValidName(slot))return "";
            string path=MapPath(slot)+".market";
            return File.Exists(path)?File.ReadAllText(path).Trim():"";
        }
        internal static bool ConsistentMarket(string head){
            if(string.IsNullOrEmpty(head))return true;
            return ValidName(head)&&MarketTag(SourceName)==head;
        }
        static void LinkMarket(string previous,string slot){
            if(slot==settlingSlot||previous==slot)return;
            string tag=MarketTag(previous);
            string path=MapPath(slot)+".market";
            if(tag.Length!=0||File.Exists(path))SafeWrite(path,tag);
        }
        internal static string ExchangeSlot(){
            var name=SaveLoadUtils.GenerateSaveFileName();
            if(!name.EndsWith(".save",StringComparison.OrdinalIgnoreCase))name+=".save";
            if(!ValidName(name)||File.Exists(Path.Combine(Farms,name)))throw new IOException(Loc.T("请稍后重试另存。","Try saving a new copy later."));
            return name;
        }
        internal static bool MarketSaved(string file){
            if(!ValidName(file))return false;
            string path=Path.Combine(Farms,file);
            return File.Exists(path)&&new FileInfo(path).Length>=8192&&File.Exists(MapPath(file))&&ReadId(MapPath(file))==World&&MarketTag(file)==file;
        }
        internal static bool CommitExchange(string file,bool directGift=false,Func<DataSlot,bool> matches=null){
            var s=Session.I;
            if(!s.Host||!s.CanSave||s.World.Busy||s.Mine.Busy||s.Clock.Locked||Writing||InVisit||
               (!directGift&&(s.Scene!=Scenes.Farm||s.Player.currentGameState!=MainGameState.Playing))||
               !ValidName(file)||File.Exists(Path.Combine(Farms,file)))return false;
            var sv=SaveLoadManager.Instance;var tm=TransitionManager.Instance;
            if(!tm||!sv||sv.jsonFolder!=Farms||!HandReady(false))return false;
            var previous=tm.saveType;var map=tm.tableSaveScene;long start=Traffic.Start;
            try{
                SafeWrite(MapPath(file)+".market",file);
                settlingSlot=file;Writing=true;
                tm.SaveType=SaveType.Table;tm.TableSaveScene=Scenes.Keys[s.Scene];
                CollectScene(s);
                var data=sv.GetDataSlot(SaveType.Table);
                if(directGift)MineCheckpoint(data,s.Scene);
                Personal.VerifyRole(data);
                Personal.VerifyContainers(Personal.Inventory(data));
                if(matches!=null&&!matches(data))return false;
                sv.SaveToFile(file,data,SaveType.Table);
                if(!MarketSaved(file))return false;
                DataSlotIndex.SetSelectSaveFileName(file);
                return true;
            }catch(Exception e){Entry.Warn(Loc.T("物品交接存档未能确认","Could not verify the item transfer save"),e);return MarketSaved(file);}
            finally{settlingSlot=null;Writing=false;tm.TableSaveScene=map;tm.SaveType=previous;s.Stats.Saved(start);}
        }
    }

    internal sealed partial class Parcels
    {
        // The visitor has a separate save. If a shared chest only changes in
        // RAM, leaving before the next desk save loses deposits or repeats takes.
        // Stage the owner's receipt in the existing host ledger and bind it to
        // the exact new farm slot before authorizing delivery.
        internal bool CanStore=>room.Host&&room.Online&&Enabled&&!OlderMarket&&Local==null&&
            book.Staging==Guid.Empty&&room.CanSave&&room.Player.currentGameState==MainGameState.Playing;
        internal bool HasBoxReceipt(Guid id)=>book?.BoxOrders.ContainsKey(id)==true;
        internal bool IsBoxOwner(Guid id,string owner)=>book!=null&&book.BoxOrders.TryGetValue(id,out var key)&&key==owner;
        internal void ClearBoxReceipt(Guid id){
            if(book!=null&&book.BoxOrders.Remove(id))Save();
        }
        internal bool CommitBox(Guid id,string owner,Func<DataSlot,bool> matches){
            if(!CanStore||id==Guid.Empty||string.IsNullOrWhiteSpace(owner)||book.Personal.ContainsKey(id)||HasBoxReceipt(id))return false;
            bool done=false;
            try{
                book.Staging=id;
                book.HostSlot=Profiles.ExchangeSlot();
                book.BoxOrders[id]=owner;
                if(!Save()||!Profiles.CommitExchange(book.HostSlot,true,matches))return false;
                book.MarketHead=book.HostSlot;
                done=true;
                return true;
            }catch(Exception e){Entry.Warn(Loc.T("共享箱结算未完成","Shared chest settlement failed"),e);return false;}
            finally{
                book.Staging=Guid.Empty;book.HostSlot=null;
                if(!done)book.BoxOrders.Remove(id);
                Save();
            }
        }
        internal bool CanSettle=>Enabled&&room.Online&&room.CanSave&&!room.Outstanding&&Local==null&&
            (!room.Host||room.Scene==Scenes.Farm&&room.Player.currentGameState==MainGameState.Playing);
        internal bool HasRewardSlot(int index,int item,int n)=>index>=0&&index<512&&MarketGoods.Reward(item,n)&&Slot(item,n,index)==index;
        internal bool MarketReceipt(Guid id,int item,int n,bool incoming)
            =>Enabled&&book.Personal.TryGetValue(id,out var p)&&p.Market&&!p.Swap&&p.Stage==(incoming?3:2)&&p.Item==item&&p.Amount==n;
        internal bool MarketMove(Guid id,int item,int n,bool incoming,int chosen=-1){
            if(!Enabled||id==Guid.Empty||!(incoming?MarketGoods.Settlement(item,n):MarketGoods.Reward(item,n)))return false;
            if(book.Personal.ContainsKey(id))return MarketReceipt(id,item,n,incoming);
            if(!CanSettle||!HasTradeSlot())return false;
            if(!incoming&&(!room.Self.Can(Rights.Transfer)||!HasRewardSlot(chosen,item,n)))return false;
            int slot=incoming?ReceivingSlot(item,n):chosen;
            if(slot<0)return false;
            return MoveStack(id,new Slip{Item=item,Amount=n,Market=true,Stage=incoming?3:2,Partner=Loc.T("接单市场","Job board")},slot);
        }
    }
}
