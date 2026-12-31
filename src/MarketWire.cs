using System;
using System.IO;
using System.Collections.Generic;

namespace TaoyuanTogether
{
    internal sealed partial class Board
    {
        // No raw account, slot, owner key, payment id, guest profile or exclusion list
        // in a public view. Only the issuer receives a request for its chosen slot.
        readonly List<Card> scratch=new();
        internal void Send(Member target=null){
            if(!room.Host)return;
            foreach(var m in room.People.Values){
                if(m==room.Self||!m.Ready||target!=null&&m!=target)continue;
                View(m,scratch);
                PacketTo(m,Action.List,w=>{
                    w.Write(Available);w.Write((byte)scratch.Count);
                    foreach(var v in scratch){
                        w.Write(v.Id.ToByteArray());w.Write(v.Version);
                        w.Write((byte)v.Kind);w.Write((byte)v.Required);w.Write((byte)v.Count);w.Write(v.Item);w.Write((byte)v.Amount);
                        w.Text(v.Name,16);w.Text(v.Worker,16);
                        w.Write((byte)((v.Owner?1:0)|(v.Mine?2:0)|(v.Blocked?4:0)|(v.CanReset&&v.Owner?8:0)|(v.Refund?16:0)));
                    }
                });
            }
        }
        // Update only the count and identity of changed orders during ordinary work.
        void SendCounts(){
            if(changed.Count==0)return;
            room.Cast(Op.Market,w=>{
                w.Write((byte)Action.Counts);w.Write((byte)changed.Count);
                foreach(var id in changed){
                    var o=orders.Find(x=>x.Id==id);
                    w.Write(id.ToByteArray());w.Write(o.Version);w.Write((byte)o.Plots.Count);
                }
            });
        }
        void ReadCounts(BinaryReader r){
            int n=r.ReadByte();Packet.Require(n>0&&n<=Capacity);
            for(int i=0;i<n;i++){
                var id=new Guid(r.Exact(16));int rev=r.ReadInt32(),done=r.ReadByte();
                int at=Cards.FindIndex(x=>x.Id==id&&x.Version==rev);
                if(at<0)continue;
                var v=Cards[at];if(!v.Assigned||done<=v.Count||done>=v.Required)continue;
                Cards[at]=v with{Count=done};
            }
            r.End();
        }
        void ReadList(BinaryReader r){
            bool available=r.ReadBoolean();int n=r.ReadByte();
            Packet.Require(n<=Capacity&&(available||n==0));
            scratch.Clear();int jobs=0;var unique=new HashSet<Guid>();
            for(int i=0;i<n;i++){
                var id=new Guid(r.Exact(16));int version=r.ReadInt32();
                int kind=r.ReadByte(),size=r.ReadByte(),count=r.ReadByte(),item=r.ReadInt32(),amount=r.ReadByte();
                string name=r.Text(16),worker=r.Text(16);int bits=r.ReadByte();
                var v=new Card(id,version,kind,size,count,item,amount,name,worker,
                    (bits&1)!=0,(bits&2)!=0,(bits&4)!=0,(bits&8)!=0,(bits&16)!=0);
                Packet.Require(id!=Guid.Empty&&unique.Add(id)&&version>0&&bits<=31&&name!=""&&
                    count<=size&&(v.Assigned||count==0)&&(!v.Mine||v.Assigned&&!v.Owner&&++jobs==1)&&
                    (!v.Refund||v.Owner&&!v.Assigned));
                // A stale client may see an unsupported item. Do not expose or pay it.
                if(!Shape(kind,size,item,amount)){available=false;continue;}
                scratch.Add(v);
            }
            r.End();
            Cards.Clear();Available=available&&room.Gifts.Enabled;
            if(Available)Cards.AddRange(scratch);
        }
        internal void Read(Member m,BinaryReader r){
            var action=(Action)r.ReadByte();
            if(action>=Action.Stalls){ReadSwap(action,m,r);return;}
            if(room.Host){
                if(!m.MarketRate.Allow(Session.Now,25,3))return;
                var id=new Guid(r.Exact(16));Packet.Require(id!=Guid.Empty);
                switch(action){
                    case Action.Post:Reserve(m,ReadOffer(r,id));return;
                    case Action.Take:case Action.Revoke:case Action.GiveUp:case Action.Reset:case Action.Cancel:case Action.Claim:
                        int rev=r.ReadInt32();r.End();Execute(m,action,id,rev);return;
                    case Action.DebitAck:{bool ok=r.ReadBoolean();r.End();if(Available)ReceiveDeposit(m,id,ok);return;}
                    case Action.CreditAck:{var pay=new Guid(r.Exact(16));bool ok=r.ReadBoolean();r.End();if(Available)Paid(m,id,pay,ok);return;}
                    default:throw new InvalidDataException();
                }
            }
            switch(action){
                case Action.List:ReadList(r);return;
                case Action.Counts:ReadCounts(r);return;
                case Action.Declined:{
                    var token=new Guid(r.Exact(16));r.End();
                    if(draft?.Id==token)draft=null;
                    return;
                }
                case Action.Debit:{
                    var id=new Guid(r.Exact(16));var req=ReadOffer(r,new Guid(r.Exact(16)));
                    bool ok=Deposit(id,req.Id,req.Kind,req.Needed,req.Slot,req.Item,req.Amount);
                    PacketTo(null,Action.DebitAck,w=>{w.Write(id.ToByteArray());w.Write(ok);});return;
                }
                case Action.Credit:{
                    var id=new Guid(r.Exact(16));var pay=new Guid(r.Exact(16));
                    int item=r.ReadInt32(),amount=r.ReadByte();bool refund=r.ReadBoolean();r.End();
                    bool ok=ReceivePay(id,pay,item,amount,refund);
                    PacketTo(null,Action.CreditAck,w=>{w.Write(id.ToByteArray());w.Write(pay.ToByteArray());w.Write(ok);});return;
                }
                default:throw new InvalidDataException();
            }
        }
    }
}
