using Loc=TogetherNotice.LocalText;
using System;
using System.Linq;
using System.IO;
using System.Diagnostics;
namespace TaoyuanTogether
{
    internal sealed class Traffic
    {
        internal int Tx,Rx,Peak,LastField,Fields,Skips,LoadPeak,FacePackets,FaceBytes;
        internal double LoadingUntil=Session.Now+1.2,SlowestBatch;
        internal double FrameMs,SaveMs,SyncMs;
        int tx,rx;
        double stamp,maxTick;
        long last,saveStart,saveEnd;
        internal int SaveLag,QueuePeak;
        internal void Saved(long timer){
            SaveMs=Elapsed(timer);
            saveEnd=Millis;
            saveStart=saveEnd-(long)Math.Ceiling(SaveMs);
        }
        internal bool Overlap(long start)=>start>0&&saveEnd>0&&start<=saveEnd&&Millis>=saveStart;
        internal void ReadReply(Member peer,BinaryReader r){
            long echoed=r.ReadInt64();
            int other=r.ReadInt16();
            byte flags=r.ReadByte();bool saved=(flags&1)!=0;
            r.End();
            int took=peer.Link?.WaitMs??-1;
            Packet.Require(other is >= -1 and <=9999&&flags<4);
            int before=peer.Samples;
            Record(peer,echoed,(flags&2)!=0);
            if(before==peer.Samples)return;
            peer.QueuedMs=took>=0&&other>=0?Math.Min(peer.Lag,took+other):-1;
            QueuePeak=Math.Max(QueuePeak,peer.QueuedMs);
            if(saved||Overlap(echoed))SaveLag=Math.Max(SaveLag,peer.Lag);
        }
        internal static long Start=>Stopwatch.GetTimestamp();
        // Ping carries the sender's monotonic millisecond stamp, echoed verbatim.
        // The two clocks are never subtracted from one another. On Windows the
        // coarse uptime tick can otherwise turn small frame waits into 0/16/31 ms.
        internal static long Millis=>(long)(Start*(1000d/Stopwatch.Frequency));
        internal static double Elapsed(long t)=>(Start-t)*1000.0/Stopwatch.Frequency;
        internal void Step()
        {
            var at=Start;
            if(last!=0)maxTick=Math.Max(maxTick,(at-last)*1000.0/Stopwatch.Frequency);
            last=at;
            double now=Session.Now,delta=now-stamp;
            if(stamp==0){stamp=now;return;}
            if(delta<1)return;
            Tx=(int)(tx/delta);Rx=(int)(rx/delta);Peak=Math.Max(Peak,Math.Max(Tx,Rx));
            FrameMs=maxTick;maxTick=0;stamp=now;tx=rx=0;
        }
        internal void In(int size)=>rx+=size;
        internal void Out(int size)=>tx+=size;
        internal void Replaced(int size){Skips++;tx=Math.Max(0,tx-size);}
        internal void Snapshot(int bytes,double time){
            LastField=bytes;Fields++;SyncMs=time;
            Entry.Info((Loc.English?$"Farm snapshot #{Fields} · {bytes} bytes · main thread {time:F1} ms":$"农田快照 #{Fields} · {bytes} 字节 · 主线程 {time:F1} ms"));
        }
        internal void Record(Member peer,long stamp,bool loading=false)
        {
            long end=Millis;
            if(stamp<=0||stamp>end)return;
            int v=(int)Math.Min(end-stamp,9999);
            if(loading||!peer.Ready||!Session.I.Online||stamp*.001<Math.Max(LoadingUntil,peer.LiveAt)||peer.LastPose<=0){
                LoadPeak=Math.Max(LoadPeak,v);return;
            }
            if(peer.Samples>0)peer.Jitter=peer.Samples==1?Math.Abs(peer.Lag-v):.75f*peer.Jitter+.25f*Math.Abs(peer.Lag-v);
            peer.Samples++;peer.Lag=v;peer.PeakLag=Math.Max(peer.PeakLag,v);
        }
    }
    internal sealed partial class Session
    {
        internal Traffic Stats=new();
        void ReplyPing(Link link,BinaryReader r){
            long stamp=r.ReadInt64();r.End();
            SendData(link,Packet.Make(Op.Pong,w=>{
                w.Write(stamp);w.Write((short)link.WaitMs);
                bool loading=Now<Stats.LoadingUntil||!Online;
                w.Write((byte)((Stats.Overlap(link.Arrived)?1:0)|(loading?2:0)));
            }));
        }
        internal bool SendData(Link l,byte[] data,bool reliable=true)
        {
            if(l==null)return false;
            if(l.Send(data,reliable)){
                if(l.ReplacedLength>0)Stats.Replaced(l.ReplacedLength);
                Stats.Out(data.Length);
                if(data[0]==(byte)Op.Portrait){Stats.FacePackets++;Stats.FaceBytes+=data.Length;}
                return true;
            }
            if(!reliable)Stats.Skips++;
            return false;
        }
    }
    internal sealed partial class Panel
    {
        void DiagnosticsPage()
        {
            var s=room.Stats;
            Text(32,135,350,34,room.Mode+Loc.T("    ·    网络与本机耗时","   ·   Network and timing"),19,Jade,false,true);
            if(Button(398,133,162,36,ShowFaces?Loc.T("地图头像  开","Portraits on"):Loc.T("地图头像  关","Portraits off"),ShowFaces))SetFaces(!ShowFaces);
            if(Button(574,133,140,36,Loc.T("返回成员","Party")))netDetail=false;
            int i=0;
            foreach(var m in room.People.Values.Where(x=>x.Ready&&x!=room.Self&&x.Link!=null).OrderBy(x=>x.Id)){
                string line=m.Samples==0?Loc.T("测量中","Measuring"):(Loc.English?$"RTT {m.Lag}   Jitter {m.Jitter:F0}   Peak {m.PeakLag}":$"往返 {m.Lag}    波动 {m.Jitter:F0}    最高 {m.PeakLag}")+(m.QueuedMs>=0?(Loc.English?$"   Queue {m.QueuedMs}":$"    排队 {m.QueuedMs}"):"")+" ms";
                Box(32,179+i*34,682,31,Tan);
                Text(44,179+i*34,210,31,Fit(m.Name,195),15,Pine);
                Text(255,179+i*34,450,31,line,15,Ink);i++;
            }
            if(i==0)Text(34,190,680,30,Loc.T("等待队友连接后开始测量往返延迟。","Round-trip timing starts when a friend joins."),16,Dim);
            Text(34,290,685,30,(Loc.English?$"Up {s.Tx/1024f:F1} KB/s   Down {s.Rx/1024f:F1} KB/s   Peak {s.Peak/1024f:F1} KB/s   Load {s.LoadPeak} ms":$"发送 {s.Tx/1024f:F1} KB/s    接收 {s.Rx/1024f:F1} KB/s    单向峰值 {s.Peak/1024f:F1} KB/s    载入峰值 {s.LoadPeak} ms"),16,Ink);
            Text(34,326,685,30,(Loc.English?$"Max frame (1s) {s.FrameMs:F0} ms    Last save {s.SaveMs:F0} ms    Skipped {s.Skips}":$"最近一秒最大帧间隔 {s.FrameMs:F0} ms      上次保存 {s.SaveMs:F0} ms      跳过快照 {s.Skips}"),16,Ink);
            Text(34,362,685,30,(Loc.English?$"Farm syncs {s.Fields}   Last {s.LastField/1024f:F1} KB   Total {s.SyncMs:F1} ms   Slowest {s.SlowestBatch:F1} ms":$"农田全量 {s.Fields} 次      最近 {s.LastField/1024f:F1} KB      累计 {s.SyncMs:F1} ms   最慢批次 {s.SlowestBatch:F1} ms"),16,Ink);
            Text(34,400,685,27,(Loc.English?$"Portraits sent   {s.FacePackets} packets   {s.FaceBytes} bytes   World map only":$"本房间发出的头像资料   {s.FacePackets} 条    共 {s.FaceBytes} 字节     仅大地图显示头像。"),14,Dim);
            string wait=room.Mode=="Steam"?Loc.T("Steam 往返包含游戏处理时间","Steam RTT includes game processing"):(Loc.English?$"Peak queue time {s.QueuePeak} ms":$"两端等游戏处理的排队峰值 {s.QueuePeak} ms");
            string overlap=s.SaveLag>0?(Loc.English?$"RTT peak during saves {s.SaveLag} ms":$"与保存重叠的往返峰值 {s.SaveLag} ms"):Loc.T("尚无与保存重叠的采样","No samples during saves yet");
            Text(34,428,685,25,wait+"    ·    "+overlap,14,Dim);
        }
    }
}
