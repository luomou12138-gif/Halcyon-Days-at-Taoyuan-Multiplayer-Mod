using Loc=TogetherNotice.LocalText;
using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using X.Inventory;

namespace TaoyuanTogether
{
    internal sealed partial class Board
    {
        internal static readonly string[] Kinds={Loc.T("翻土","Till"),Loc.T("播种","Sow"),Loc.T("浇水","Water"),Loc.T("采收","Harvest")};
        internal static readonly int[] Sizes={4,8,16,32,64};
        const int Capacity=24;
        readonly Session room;
        string path;
        internal enum Action:byte {List,Post,Take,Revoke,GiveUp,Reset,Cancel,Claim,Debit,DebitAck,Credit,CreditAck,Declined,Counts,Stalls,Buy,Swap,SwapAck,Outcome,ListGoods,CheckStock,StockAck,Withdraw,Proceeds,ProceedsAck,CheckSpace,SpaceAck}
        internal sealed class Listing
        {
            public Guid Id {get;set;}
            public Guid Token {get;set;}
            public Guid Payment {get;set;}
            public int Version {get;set;}
            public int Kind {get;set;}
            public int Required {get;set;}
            public int Item {get;set;}
            public int Amount {get;set;}
            public int Slot {get;set;}
            public string Publisher {get;set;}
            public string Name {get;set;}
            public string Worker {get;set;}="";
            public string TakenBy {get;set;}="";
            public HashSet<int> Plots {get;set;}=new();
            public HashSet<string> Excluded {get;set;}=new();
            public bool Paid {get;set;}
            public bool Refund {get;set;}
            internal bool Assigned=>Worker!="";
            internal bool Done=>Assigned&&Plots.Count==Required;
            internal string Due=>Refund?Publisher:Done?Worker:"";
            internal string Summary=>Kinds[Kind]+" "+Required+Loc.T(" 格"," plots");
        }
        internal sealed record Card(Guid Id,int Version,int Kind,int Required,int Count,int Item,int Amount,string Name,string Worker,
            bool Owner,bool Mine,bool Blocked,bool CanReset,bool Refund){
            internal bool Assigned=>Worker!="";
            internal bool Done=>Assigned&&Count==Required;
            internal bool Due=>Refund?Owner:Done&&Mine;
            internal string Title=>Kinds[Kind]+"  "+Required+Loc.T(" 格"," plots");
        }
        sealed record Request(Guid Id,int Kind,int Needed,int Slot,int Item,int Amount,double Expiry);
        Request draft;
        Guid claiming;
        double claimExpires;
        List<Listing> orders=new();
        internal readonly List<Card> Cards=new();
        internal bool Available{get;private set;}
        internal bool Watching{get;private set;}
        internal bool HasJob=>Cards.Any(v=>v.Mine);
        internal bool Posting=>draft!=null&&Session.Now<draft.Expiry;
        internal string Caption{
            get{
                var v=Cards.FirstOrDefault(o=>o.Mine);
                return v==null?Loc.T("可接 ","Open ")+Cards.Count(o=>!o.Assigned&&!o.Owner&&!o.Blocked&&!o.Refund)+Loc.T(" 单"," jobs"):
                    v.Done?Loc.T("已完成，点击领取奖励","Done · Collect reward"):Kinds[v.Kind]+"   "+v.Count+" / "+v.Required+Loc.T(" 格"," plots");
            }
        }
        readonly HashSet<Guid> changed=new();
        bool dirty,entire;double flush,recheck;
        internal Board(Session s){room=s;}
        internal void Close(){
            CloseShop();
            if(dirty&&Available&&path!=null)Store();
            path=null;orders.Clear();Cards.Clear();draft=null;claiming=Guid.Empty;
            Watching=dirty=Available=entire=false;changed.Clear();flush=recheck=claimExpires=0;
        }
        static bool Shape(int k,int n,int item,int amount)=>k>=0&&k<Kinds.Length&&Sizes.Contains(n)&&MarketGoods.Settlement(item,amount);
        static bool Known(string id)=>id=="host"||Guid.TryParseExact(id,"N",out var v)&&v!=Guid.Empty;
        internal void Open(){
            Close();
            OpenShop();
            path=Path.Combine(Profiles.HostFolder,Profiles.World.ToString("N")+".market.json");
            try{
                if(File.Exists(path)){
                    if(new FileInfo(path).Length>1024*1024)throw new InvalidDataException();
                    var list=JsonSerializer.Deserialize<List<Listing>>(File.ReadAllText(path));
                    if(list==null||list.Count>Capacity)throw new InvalidDataException();
                    var ids=new HashSet<Guid>{Guid.Empty};var occupied=new HashSet<string>();
                    foreach(var o in list){
                        if(o==null||!ids.Add(o.Id)||!ids.Add(o.Payment)||!ids.Add(o.Token)||o.Version<1||!Known(o.Publisher)||
                            string.IsNullOrWhiteSpace(o.Name)||o.Excluded==null||o.Excluded.Count>2048||o.Plots==null||o.Plots.Count>o.Required||
                            o.Slot<0||o.Slot>=512||!Shape(o.Kind,o.Required,o.Item,o.Amount)||
                            o.Assigned&&(!o.Paid||o.Refund||o.Worker==o.Publisher||!Known(o.Worker)||!occupied.Add(o.Worker)||string.IsNullOrWhiteSpace(o.TakenBy))||
                            !o.Assigned&&o.Plots.Count>0||o.Refund&&!o.Paid)
                            throw new InvalidDataException();
                    }
                    orders=list;
                    foreach(var o in orders)if(o.Paid&&!o.Done&&!o.Refund&&MarketGoods.OldBait(o.Item)){
                        o.Worker=o.TakenBy="";o.Plots.Clear();o.Refund=true;o.Version++;dirty=true;
                    }
                    if(dirty&&!Store())throw new IOException();
                }
                Available=room.Gifts.Enabled&&!room.Gifts.OlderMarket;Refresh();
            }catch(Exception e){Entry.Warn(Loc.T("市场记录无法打开，已保留原文件","Can't open the job record. Original kept"),e);Available=false;}
        }
        void Refresh(){
            Watching=Available&&orders.Any(o=>o.Paid&&o.Assigned&&!o.Done);
            View(room.Self,Cards);
        }
        bool Store(){
            try{Profiles.SafeWrite(path,JsonSerializer.Serialize(orders));dirty=false;return true;}
            catch(Exception e){Entry.Warn(Loc.T("订单保存失败","Could not save job"),e);room.Note(Loc.T("订单暂时无法保存，已暂停市场。","Jobs paused. Could not save the latest change."),8);return false;}
        }
        // A failed commit stops new commands. The previous durable version and all
        // inventory receipts remain intact for reconciliation on the next open.
        bool Persist(){
            if(!Store()){Available=Watching=dirty=false;Cards.Clear();Send();return false;}
            Refresh();Send();changed.Clear();entire=false;return true;
        }
        internal static Rights Needed(int k)=>Rights.Transfer|(k==3?Rights.Harvest:Rights.Plant);
        internal void Changed(Member worker,Soil old,Soil now,ItemType item){
            if(!Watching||worker==null||!worker.Ready||!worker.InFarm||old.Key!=now.Key)return;
            Listing order=null;
            foreach(var o in orders)if(o.Paid&&o.Worker==worker.Key&&!o.Done){order=o;break;}
            if(order==null||!worker.Can(Needed(order.Kind))||order.Plots.Contains(old.Key))return;
            bool ok=order.Kind switch{
                0=>item==ItemType.ToolHoe&&old.Dug<0&&now.Dug>=0,
                1=>(item is ItemType.SeedCrop or ItemType.SeedFlower or ItemType.UpdateSeedCrop)&&old.Seed<=0&&now.Seed>0,
                2=>item==ItemType.ToolBucket&&old.Wet!=0&&now.Wet==0,
                3=>item==ItemType.ToolBasket&&old.Seed>0&&(old.Seed!=now.Seed||old.Harvest!=now.Harvest||old.Age!=now.Age),
                _=>false
            };
            if(!ok)return;
            order.Plots.Add(old.Key);dirty=true;changed.Add(order.Id);
            if(order.Done){entire=true;order.Version++;flush=0;Watching=orders.Any(v=>v.Assigned&&!v.Done);}
        }
        internal void Tick(){
            ProbeSwaps();
            if(!room.Host||!Available)return;
            double now=Session.Now;
            if(dirty&&now>=flush){
                flush=now+.55;
                if(entire){if(!Persist())return;}
                else if(Store()){Refresh();SendCounts();changed.Clear();}
                else{Available=Watching=dirty=false;Cards.Clear();Send();return;}
            }
            if(now<recheck)return;
            recheck=now+4;
            for(int i=orders.Count-1;i>=0&&Available;i--){
                var o=orders[i];if(o.Paid)continue;
                var sender=room.People.Values.FirstOrDefault(v=>v.Ready&&v.Key==o.Publisher);
                if(sender!=null)AskDebit(sender,o);
            }
        }
        void View(Member who,List<Card> output){
            output.Clear();if(!Available||who==null)return;
            foreach(var o in orders){
                if(!o.Paid||o.Refund&&who.Key!=o.Publisher)continue;
                output.Add(new Card(o.Id,o.Version,o.Kind,o.Required,o.Plots.Count,o.Item,o.Amount,o.Name,o.TakenBy,
                    who.Key==o.Publisher,who.Key==o.Worker,o.Excluded.Contains(who.Key),o.Excluded.Count>0,o.Refund));
            }
        }
    }
}
