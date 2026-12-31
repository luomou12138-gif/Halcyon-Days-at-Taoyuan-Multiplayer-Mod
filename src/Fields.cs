using Loc=TogetherNotice.LocalText;
using System;
using System.IO;
using System.IO.Compression;
using System.Buffers;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Tilemaps;
using X.Map;
using X.CropPlant;
using X.Inventory;
using Obj=UnityEngine.Object;

namespace TaoyuanTogether
{
    // Only primitive cultivated tile state crosses the network. No save blobs, Unity references, file names or polymorphic objects.
    internal struct Soil
    {
        public short X,Y;
        public int Seed;
        public short Dug,Wet,Age;
        public int Harvest;
        public byte Flags;
        public ulong Fertilizer;
        public int Key=>KeyOf(X,Y);
        internal static int KeyOf(int x,int y)=>(x<<16)|(ushort)y;
        public bool Same(Soil o)=>Seed==o.Seed&&Dug==o.Dug&&Wet==o.Wet&&Age==o.Age&&Harvest==o.Harvest&&Flags==o.Flags&&Fertilizer==o.Fertilizer;
        public uint Version=>unchecked((uint)((Seed*397+Age)*769+(Dug+2)*31+(Wet+2)*197+Harvest*613+Flags)^(uint)Fertilizer^(uint)(Fertilizer>>32)*523);
        public static Soil Sample(TileDetails z,bool manure=true)
        {
            Soil s=new Soil{X=(short)z.gridX,Y=(short)z.gridY,Seed=z.seedID,Dug=(short)z.daySinceDug,Wet=(short)z.daySinceWatered,
                Age=(short)z.growthDays,Harvest=z.lastHarvestDay,Flags=(byte)((z.canDig?1:0)|(z.isSecondGrowth?2:0)|(z.isUpdateSeed?4:0))};
            if(manure && (s.Dug>=0 || s.Seed>=0)){
                var levels=z.manureLevel;var days=z.manureExitDays;
                if(levels!=null&&days!=null &&levels.Length>=4&&days.Length>=4){
                    s.Flags|=8;
                    for(int i=0;i<4;i++)s.Fertilizer|=((ulong)(byte)(levels[i]+1)<<i*8)|((ulong)(byte)(days[i]+1)<<(32+i*8));
                }
            }
            return s;
        }
        public void Write(BinaryWriter w)
        {
            w.Write(X);w.Write(Y);w.Write(Seed);w.Write(Dug);w.Write(Wet);w.Write(Age);w.Write(Harvest);w.Write(Flags);
            if((Flags&8)!=0)w.Write(Fertilizer);
        }
        public static Soil Read(BinaryReader r)
        {
            Soil s=new Soil{X=r.ReadInt16(),Y=r.ReadInt16(),Seed=r.ReadInt32(),Dug=r.ReadInt16(),Wet=r.ReadInt16(),Age=r.ReadInt16(),Harvest=r.ReadInt32(),Flags=r.ReadByte()};
            if((s.Flags&8)!=0)s.Fertilizer=r.ReadUInt64();
            Packet.Require(s.X>=-256&&s.X<=256&&s.Y>=-256&&s.Y<=256&&s.Seed>=-1&&s.Seed<1000000&&s.Age>=-1&&s.Dug>=-1&&s.Wet>=-1&&s.Flags<16);
            return s;
        }
        public void Put(TileDetails z)
        {
            z.daySinceDug=Dug;z.daySinceWatered=Wet;z.seedID=Seed;z.growthDays=Age;z.lastHarvestDay=Harvest;
            z.canDig=(Flags&1)!=0;z.isSecondGrowth=(Flags&2)!=0;z.isUpdateSeed=(Flags&4)!=0;
            var levels=z.manureLevel;var days=z.manureExitDays;
            if(levels!=null && days!=null&&levels.Length>=4&&days.Length>=4){
                for(int i=0;i<4;i++){
                    levels[i]=(Flags&8)==0?0:(byte)(Fertilizer>>(i*8))-1;
                    days[i]=(byte)(Fertilizer>>(32+i*8))-1;
                }
            }
        }
    }
    internal sealed partial class Fields
    {
        readonly Session room;
        readonly Dictionary<int,TileDetails> cells=new();
        readonly Dictionary<int,Soil> state=new();
        readonly List<int> order=new();
        readonly HashSet<int> changes=new();
        readonly List<int> dirtyCells=new(320);
        readonly List<Soil> outgoing=new(320);
        readonly HashSet<int> allowedSeeds=new();
        readonly Dictionary<int,HashSet<int>> mixedSeeds=new();
        readonly Dictionary<int,Flower> blossoms=new();
        void ObserveFlower(Flower flower){
            if(!room.Host||!flower)return;
            var tile=flower.currentTile;
            if(tile==null||!mixedSeeds.ContainsKey(tile.seedID))return;
            int key=Soil.KeyOf(tile.gridX,tile.gridY);
            blossoms[key]=flower;changes.Add(key);
        }
        internal void FlowerShown(PlantManager manager,TileDetails tile){
            if(!room.Host||room.Scene!=Scenes.Farm||tile==null||!mixedSeeds.ContainsKey(tile.seedID))return;
            var parent=manager?.cropParent;
            if(!parent||parent.childCount==0)return;
            var obj=parent.GetChild(parent.childCount-1);
            if(obj)ObserveFlower(obj.GetComponentInChildren<Flower>(true));
        }
        // A mixed flower seed can show a different cultivar on each native
        // instantiation. Project the exact bloom already chosen on this farm.
        // Keep the host tile and its original save untouched. Concrete seeds are
        // native plant IDs, so neither the packet nor the private save grows.
        Soil SharedSoil(TileDetails z){
            var s=Soil.Sample(z);
            if(room.Host&&s.Seed>0&&mixedSeeds.TryGetValue(s.Seed,out var variants)&&
               blossoms.TryGetValue(s.Key,out var flower)&&flower&&flower.gameObject.activeInHierarchy&&
               flower.currentTile?.Pointer==z.Pointer){
                int choice=flower.flowerDetails?.seedID??0;
                if(variants.Contains(choice)&&allowedSeeds.Contains(choice))s.Seed=choice;
            }
            return s;
        }
        readonly HashSet<byte> watchers=new(),packedPeers=new();
        readonly Dictionary<int,GameObject> visuals=new();
        readonly Dictionary<int,Soil> incoming=new();
        int generation,expect,startChunk,scan,requestId,receiveBytes;
        readonly List<Soil> difference=new();
        bool deltaOnly;
        int skippedSeeds,applyIndex;
        IEnumerator<int> indexing,tileBuilder;
        bool rebuildAll,reconcileDayGrass;
        double slowest;
        internal bool Finalizing{get;private set;}
        sealed class StreamMap
        {
            public Member Guest;
            public int Request,Part,Bytes;
            public bool Compressed;
            public double Cpu,MaxMs;
            public readonly HashSet<int> Changed=new();
        }
        readonly Dictionary<byte,StreamMap> transfers=new();
        double streamAt;
        double receiveCpu;
        const int Chunk=640;
        bool rebuilt,applying;
        double earliest,askAt,flushAt,checkAt;
        internal int Total=>cells.Count;
        internal bool Synced{get;private set;}
        bool SameFarm=>room.Online&&room.Scene==Scenes.Farm&&room.Owner?.Map==Scenes.Farm;
        internal bool Together=>room.Online&&(room.Host?room.Scene==Scenes.Farm||FarmAudience:room.Scene==Scenes.Farm&&room.Owner?.Ready==true);
        internal string Status=>room.Scene!=Scenes.Farm&&!room.Host?Loc.T("回农场即可劳作","Return to the farm to work"):room.Host&&RemoteFarm&&!FarmAudience?Loc.T("访客可在农场劳作","Guests can work at the farm"):Synced?Loc.T("农田已同步","Farm synced"):Loc.T("正在同步农田","Syncing farm");
        internal Fields(Session room){this.room=room;}
        public void Clear(bool keepJobs=false)
        {
            reconcileDayGrass=false;Finalizing=false;tileBuilder?.Dispose();tileBuilder=null;indexing?.Dispose();indexing=null;deltaOnly=false;difference.Clear();transfers.Clear();requestId++;cells.Clear();state.Clear();order.Clear();changes.Clear();visuals.Clear();watchers.Clear();packedPeers.Clear();incoming.Clear();
            allowedSeeds.Clear();mixedSeeds.Clear();blossoms.Clear();Synced=false;startChunk=scan=0;rebuilt=applying=false;expect=0;if(!keepJobs)ClearJobs();ClearProps();
        }
        public void SceneChange(bool guestDawn=false,bool keepJobs=false){
            Clear(keepJobs);earliest=Session.Now+.85;askAt=0;generation++;
            reconcileDayGrass=guestDawn&&room.Client&&Together;
        }
        public void OtherScene(Member m,byte map)
        {
            if(room.Host){Depart(m.Id);}
            else if(m.Id==0){SceneChange(keepJobs:room.Scene==Scenes.Farm);}
        }
        public void Depart(byte id){
            watchers.Remove(id);packedPeers.Remove(id);transfers.Remove(id);wantsProps.Remove(id);
            propAudience.RemoveWhere(m=>m.Id==id);
        }
        IEnumerable<int> Populate(GridMapManager g)
        {
            cells.EnsureCapacity(10500);order.EnsureCapacity(10500);
            state.EnsureCapacity(10500);incoming.EnsureCapacity(10500);
            var iter=g.GetAllTileDetailsInScene("01.Farm").GetEnumerator();
            var move=iter.Cast<Il2CppSystem.Collections.IEnumerator>();
            while(move.MoveNext()){
                var tile=iter.Current;if(tile==null)continue;
                int key=Soil.KeyOf(tile.gridX,tile.gridY);
                if(!cells.TryAdd(key,tile))continue;
                order.Add(key);yield return 1;
            }
            yield return -1;
            var source=PlantManager.Instance.cropData;
            allowedSeeds.Add(-1);allowedSeeds.Add(0);
            var seeds0=source.cropDetailsList;
            for(int i=0;i<seeds0.Count;i++){
                allowedSeeds.Add(seeds0[i].seedID);
                if((i&31)==31)yield return 1;
            }
            yield return 1;
            var seeds1=source.flowerDetailsList;
            for(int i=0;i<seeds1.Count;i++){
                var flower=seeds1[i];allowedSeeds.Add(flower.seedID);
                if(room.Host&&flower.IsDistributionSeed()&&flower.variantDistributionPool!=null){
                    var options=flower.variantDistributionPool;
                    var pool=new HashSet<int>();
                    for(int j=0;j<options.Count;j++)pool.Add(options[j]);
                    if(pool.Count>0)mixedSeeds[flower.seedID]=pool;
                }
                if((i&31)==31)yield return 1;
            }
            yield return 1;
            var seeds2=source.treeDetailsList;
            for(int i=0;i<seeds2.Count;i++){
                allowedSeeds.Add(seeds2[i].seedID);
                if((i&31)==31)yield return 1;
            }
            yield return 1;
            var seeds3=source.farmTreeDetails;
            for(int i=0;i<seeds3.Count;i++){
                allowedSeeds.Add(seeds3[i].seedID);
                if((i&31)==31)yield return 1;
            }
            yield return 1;
            var seeds4=source.fruitTreeDetailsList;
            for(int i=0;i<seeds4.Count;i++){
                allowedSeeds.Add(seeds4[i].seedID);
                if((i&31)==31)yield return 1;
            }
            yield return 1;
            var seeds5=source.stoneDetailsList;
            for(int i=0;i<seeds5.Count;i++){
                allowedSeeds.Add(seeds5[i].seedID);
                if((i&31)==31)yield return 1;
            }
            yield return 1;
            var seeds6=source.herbDetailsList;
            for(int i=0;i<seeds6.Count;i++){
                allowedSeeds.Add(seeds6[i].seedID);
                if((i&31)==31)yield return 1;
            }
            yield return 1;
            if(cells.Count==0)throw new InvalidDataException(Loc.T("没有读到农场格子","No field tiles found"));
            yield return -1;
            order.Sort((a,b)=>{int k=((short)a).CompareTo((short)b);return k!=0?k:(a>>16).CompareTo(b>>16);});
            yield return -1;
            if(room.Host&&!RemoteFarm)foreach(var step in LiveIndex())yield return step;
        }
        bool BuildIndex(GridMapManager g){
            long start=Traffic.Start;
            try{
                tileBuilder??=Populate(g).GetEnumerator();
                int limit=640;
                while(tileBuilder.MoveNext()){
                    if(tileBuilder.Current<0||--limit==0||Traffic.Elapsed(start)>=3.0)return false;
                }
                tileBuilder.Dispose();tileBuilder=null;
                rebuilt=true;Synced=room.Host;return true;
            }catch{
                tileBuilder?.Dispose();tileBuilder=null;cells.Clear();order.Clear();visuals.Clear();allowedSeeds.Clear();mixedSeeds.Clear();blossoms.Clear();
                earliest=Session.Now+1.0;throw;
            }
        }
        // Only the host uses this fallback to recover a target missing from the
        // normal live index. Plants and stones can have different scene parents.
        void IndexVisuals()
        {
            visuals.Clear();
            foreach(var crop in Obj.FindObjectsOfType<Crop>()){
                var z=crop.currentTile;
                if(z!=null)visuals[Soil.KeyOf(z.gridX,z.gridY)]=crop.gameObject;
            }
            foreach(var rock in Obj.FindObjectsOfType<Stone>()){
                var z=rock.currentTile;
                if(z!=null)visuals[Soil.KeyOf(z.gridX,z.gridY)]=rock.gameObject;
            }
        }
        internal void Resync()
        {
            if(room.Client&&Together&&!Finalizing){
                Synced=false;askAt=0;startChunk=0;requestId++;incoming.Clear();room.Note(Loc.T("正在重新读取房主的农田。","Syncing the host's farm again."));
            }
        }
        public void Tick()
        {
            if(ViewingHome){if(Session.Now>=earliest&&room.Player)PropTick();if(!RemoteFarm)return;}
            if(!Together || Session.Now<earliest || !room.Player)return;
            var g=GridMapManager.Instance;
            if(!g||!PlantManager.Instance||PlantManager.Instance.cropData==null||!RemoteFarm&&(!g.currentGrid||!PlantManager.Instance.cropParent))return;
            if(!rebuilt&&(!RemoteFarm&&!room.Free||!BuildIndex(g)))return;
            if(Finalizing){CommitBatch();return;}
            if(!RemoteFarm)PropTick();
            if(!room.Host){
                if(!Synced && Session.Now>=askAt && room.Owner.LastPose>0){
                    askAt=Session.Now+4;startChunk=0;requestId++;room.Send(Op.RequestMap,w=>{w.Write(requestId);w.Write(compression);});
                }
                TickJobs();return;
            }
            if(transfers.Count>0 && Session.Now>=streamAt){
                streamAt=Session.Now+.025;
                foreach(var batch in transfers.Values.ToArray())SendPart(batch);
            }
            if(watchers.Count==0)return;
            if(Session.Now>checkAt){
                checkAt=Session.Now+.05;
                // Reconcile mutations made by game code that bypass the normal tool events.
                for(int i=0;i<96&&order.Count>0;i++){
                    if(scan>=order.Count)scan=0;
                    int key=order[scan++];
                    var tile=cells[key];
                    if(!state.TryGetValue(key,out var old)||(old.Seed!=tile.seedID&&old.Seed!=SharedSoil(tile).Seed)||old.Age!=tile.growthDays||old.Wet!=tile.daySinceWatered||old.Dug!=tile.daySinceDug||old.Harvest!=tile.lastHarvestDay)
                        changes.Add(key);
                }
            }
            if(Session.Now>=flushAt&&changes.Count>0){
                flushAt=Session.Now+.08;
                // Snapshot at most one outgoing packet. A day change can touch the
                // entire field, so avoid copying all remaining keys at every flush.
                var diff=outgoing;diff.Clear();dirtyCells.Clear();
                foreach(var key in changes){
                    dirtyCells.Add(key);
                    if(dirtyCells.Count==320)break;
                }
                foreach(var key in dirtyCells){
                    changes.Remove(key);
                    if(!cells.TryGetValue(key,out var tile))continue;
                    var sample=SharedSoil(tile);
                    if(!state.TryGetValue(key,out var old)||!old.Same(sample)){
                        diff.Add(sample);state[key]=sample;
                        foreach(var job in transfers.Values)job.Changed.Add(key);
                    }
                }
                if(diff.Count>=12)diff.Sort(static (a,b)=>a.Y==b.Y?a.X.CompareTo(b.X):a.Y.CompareTo(b.Y));
                if(diff.Count>0)foreach(byte id in watchers)if(room.People.TryGetValue(id,out var m)&&m.InFarm)
                    SendDelta(m,diff);
            }
        }
        internal void Mark(TileDetails z)
        {
            if(applying||!room.Host||room.Scene!=Scenes.Farm||!rebuilt||z==null||(watchers.Count==0&&transfers.Count==0))return;
            int key=Soil.KeyOf(z.gridX,z.gridY);changes.Add(key);
            foreach(var job in transfers.Values)job.Changed.Add(key);
        }
        void SendDelta(Member m,List<Soil> diff)
        {
            room.SendTo(m,Op.Delta,w=>{
                w.Write(generation);WriteDelta(w,diff,packedPeers.Contains(m.Id));
            });
        }
        // Keep individual tool actions compact. Larger edits use the same bounded,
        // independently decodable runs as the initial field snapshot.
        internal static void WriteDelta(BinaryWriter w,List<Soil> diff,bool allowCodec){
            Packet.Require(diff.Count is >=1 and <=320);
            if(diff.Count>=12){
                w.Write((ushort)0);PackField(w,diff,allowCodec);return;
            }
            w.Write((ushort)diff.Count);
            foreach(var s in diff)s.Write(w);
        }
        internal static List<Soil> ReadDelta(BinaryReader r){
            int n=r.Count(11);
            if(n==0){
                var batch=UnpackField(r);
                Packet.Require(batch.Count is >=12 and <=320);
                return batch;
            }
            var list=new List<Soil>(n);
            for(int i=0;i<n;i++)list.Add(Soil.Read(r));
            r.End();return list;
        }
        // Each run advances X on a single row. Never trust client tile counts or skip end checks.
        internal static void WriteRuns(BinaryWriter w,List<Soil> batch)
        {
            w.Write((ushort)batch.Count);
            for(int i=0;i<batch.Count;){
                var head=batch[i];int n=1;
                while(n<256&&i+n<batch.Count){
                    var s=batch[i+n];
                    if(s.X!=head.X+n||s.Y!=head.Y||!head.Same(s))break;
                    n++;
                }
                w.Write((byte)(n-1));head.Write(w);i+=n;
            }
        }
        internal static List<Soil> ReadRuns(BinaryReader r)
        {
            int count=r.Count(Chunk);Packet.Require(count>0);
            var list=new List<Soil>(count);
            while(list.Count<count){
                int n=1+r.ReadByte();var v=Soil.Read(r);
                Packet.Require(n<=count-list.Count && v.X+n-1<=256);
                for(int i=0;i<n;i++){list.Add(v);v.X++;}
            }
            r.End();return list;
        }
        // No inter-packet dictionary or cross-room state. Even a fully fertilized
        // field cannot expand beyond 640 * (1 run byte + 27 soil bytes) + count.
        const int MaxRunBytes=2+Chunk*28;
        static bool compression;
        // Load and validate the optional game runtime codec before joining a room.
        // Both peers can fall back to plain runs if their runtime lacks the codec.
        internal static void PrepareCodec(){
            try{
                var source=new byte[512];
                var target=new byte[512];
                if(!BrotliEncoder.TryCompress(source,target,out int n,1,16))return;
                using var decoder=new BrotliDecoder();
                compression=decoder.Decompress(target.AsSpan(0,n),source,out int used,out int made)==OperationStatus.Done&&used==n&&made==source.Length;
            }catch(Exception ex){
                compression=false;Entry.Warn(Loc.T("农田同步使用基础格式","Using basic field format"),ex);
            }
        }
        internal static void PackField(BinaryWriter writer,List<Soil> cells,bool canCompress=true){
            Packet.Require(cells.Count>0&&cells.Count<=Chunk);
            if(!compression||!canCompress){writer.Write((ushort)0);WriteRuns(writer,cells);return;}
            var pool=ArrayPool<byte>.Shared;
            byte[] raw=pool.Rent(MaxRunBytes),packed=pool.Rent(MaxRunBytes);
            try{
                using var buffer=new MemoryStream(raw,0,MaxRunBytes,true);
                using(var runs=new BinaryWriter(buffer,Packet.Utf8,true))WriteRuns(runs,cells);
                int size=checked((int)buffer.Position);
                if(size>=180 && BrotliEncoder.TryCompress(raw.AsSpan(0,size),packed.AsSpan(0,size-1),out int made,1,16)){
                    writer.Write((ushort)size);writer.Write(packed,0,made);
                }else{
                    writer.Write((ushort)0);writer.Write(raw,0,size);
                }
            }finally{pool.Return(raw);pool.Return(packed);}
        }
        internal static List<Soil> UnpackField(BinaryReader reader){
            int size=reader.Count(MaxRunBytes);
            int left=checked((int)(reader.BaseStream.Length-reader.BaseStream.Position));
            Packet.Require(left>0&&left<=MaxRunBytes);
            if(size==0)return ReadRuns(reader);
            Packet.Require(compression&&left<size);
            var pool=ArrayPool<byte>.Shared;
            byte[] packed=pool.Rent(left),raw=pool.Rent(size);
            try{
                int read=0;
                while(read<left){
                    int count=reader.Read(packed,read,left-read);Packet.Require(count>0);read+=count;
                }
                using var decoder=new BrotliDecoder();
                var status=decoder.Decompress(packed.AsSpan(0,left),raw.AsSpan(0,size),out int used,out int made);
                Packet.Require(status==OperationStatus.Done&&used==left&&made==size);
                using var decoded=new BinaryReader(new MemoryStream(raw,0,size,false),Packet.Utf8);
                return ReadRuns(decoded);
            }finally{pool.Return(packed);pool.Return(raw);}
        }
        void SendPart(StreamMap job)
        {
            var m=job.Guest;
            if(!rebuilt||!room.Host||!Together||!m.InFarm||!m.Ready){transfers.Remove(m.Id);return;}
            long t=Traffic.Start;
            var batch=new List<Soil>(Chunk);
            int n=(order.Count+Chunk-1)/Chunk;
            int first=job.Part*Chunk,last=Math.Min(order.Count,first+Chunk);
            for(int i=first;i<last;i++){
                int k=order[i];var s=SharedSoil(cells[k]);batch.Add(s);
                if(watchers.Count>0&&state.TryGetValue(k,out var old)&&!old.Same(s))changes.Add(k);
                else state[k]=s;
            }
            var bytes=Packet.Make(Op.Field,w=>{
                w.Write(job.Request);w.Write(generation);w.Write((ushort)job.Part);w.Write((ushort)n);PackField(w,batch,job.Compressed);
            });
            room.SendData(m.Link,bytes);job.Bytes+=bytes.Length;
            var ms=Traffic.Elapsed(t);job.Cpu+=ms;job.MaxMs=Math.Max(job.MaxMs,ms);
            if(++job.Part<n)return;
            transfers.Remove(m.Id);watchers.Add(m.Id);wantsProps.Add(m.Id);
            // Deltas committed while another player was still downloading must follow its last chunk.
            if(job.Changed.Count>0){
                var fix=new List<Soil>(320);
                foreach(var k in job.Changed){
                    if(cells.TryGetValue(k,out var tile))fix.Add(SharedSoil(tile));
                    if(fix.Count==320){SendDelta(m,fix);fix.Clear();}
                }
                if(fix.Count>0)SendDelta(m,fix);
            }
            room.Stats.SlowestBatch=job.MaxMs;room.Stats.Snapshot(job.Bytes,job.Cpu);
        }
        void Full(BinaryReader r)
        {
            if(!Together||!rebuilt||Synced||Finalizing||r.ReadInt32()!=requestId)return;
            long timer=Traffic.Start;
            int gen=r.ReadInt32(),idx=r.Count(48),n=r.Count(48);
            Packet.Require(n==(cells.Count+Chunk-1)/Chunk);
            if(idx==0){incoming.Clear();difference.Clear();deltaOnly=false;skippedSeeds=0;slowest=0;expect=gen;startChunk=0;receiveBytes=0;receiveCpu=0;}
            Packet.Require(idx==startChunk&&idx<n&&gen==expect);
            var batch=UnpackField(r);
            foreach(var s in batch){
                Packet.Require(cells.TryGetValue(s.Key,out var cell)&&incoming.TryAdd(s.Key,s));
                if(!allowedSeeds.Contains(s.Seed)){skippedSeeds++;continue;}
                if(!s.Same(Soil.Sample(cell)))difference.Add(s);
            }
            startChunk++;askAt=Session.Now+8;
            receiveBytes+=(int)r.BaseStream.Length;
            TrackCost(timer);
            if(startChunk<n)return;
            Packet.Require(incoming.Count==cells.Count);
            Finalizing=true;applyIndex=0;
            rebuildAll=false;
            if(visuals.Count==0){indexing=LiveIndex().GetEnumerator();}
        }
        void TrackCost(long timer)
        {
            double d=Traffic.Elapsed(timer);receiveCpu+=d;slowest=Math.Max(slowest,d);
        }
        // A farm has both root-level crops and multiple crop parents. Use each
        // component's actual tile. Walk the farm in batches, without seven separate
        // scene-wide object searches or any scans of the persistent UI and menus.
        IEnumerable<int> LiveIndex()
        {
            var scene=UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            nativeFurniture.Clear();furnitureReady=false;
            var roots=scene.GetRootGameObjects();
            var todo=new Stack<GameObject>(roots.Length);
            for(int i=0;i<roots.Length;i++){
                todo.Push(roots[i]);
                if((i&63)==63)yield return 1;
            }
            while(todo.Count>0){
                var o=todo.Pop();if(!o||!o.activeInHierarchy)continue;
                var z=o.GetComponent<Crop>()?.currentTile??o.GetComponent<Stone>()?.currentTile;
                if(z==null){
                    var flower=o.GetComponent<Flower>();
                    if(flower){z=flower.currentTile;ObserveFlower(flower);}
                }
                if(z==null&&!room.Host)
                    z=o.GetComponent<Herb>()?.currentTile??
                        o.GetComponent<FarmTree>()?.currentTile??o.GetComponent<FruitTree>()?.currentTile??
                        o.GetComponent<global::Tree>()?.currentTile;
                if(z!=null){
                    int key=Soil.KeyOf(z.gridX,z.gridY);
                    // A native full redraw can retain a loose farm rock and
                    // also create its replacement under the new crop parent.
                    // Resolve only verified duplicates on the visiting farm.
                    if(room.Client&&z.seedID>=4401&&z.seedID<=4405&&
                       visuals.TryGetValue(key,out var other)&&other&&other!=o&&other.activeInHierarchy){
                        var a=other.GetComponent<Stone>();var b=o.GetComponent<Stone>();
                        if(a&&b&&a.currentTile!=null&&a.currentTile.seedID==z.seedID&&
                           a.stoneDetails?.seedID==z.seedID&&b.stoneDetails?.seedID==z.seedID&&
                           a.currentTile.gridX==z.gridX&&a.currentTile.gridY==z.gridY){
                            bool keepOld=other.transform.parent&&!o.transform.parent;
                            var duplicate=keepOld?o:other;
                            duplicate.SetActive(false);Obj.Destroy(duplicate);
                            if(keepOld)continue;
                        }
                    }
                    visuals[key]=o;
                }
                else{
                    IndexFurniture(o);
                    var t=o.transform;
                    for(int i=t.childCount-1;i>=0;i--){
                        if(!t)break;
                        if(i<t.childCount){var c=t.GetChild(i);if(c)todo.Push(c.gameObject);}
                        if((i&31)==31)yield return 1;
                    }
                }
                yield return 1;
            }
            furnitureReady=true;
        }
        // On a date correction, the native day event can seed grass on the
        // visiting farm without creating a GameObject. The fresh scene index
        // has already run. When the host still has an empty tile there, only
        // the soil record needs correcting. Keep the fallback in all other cases.
        bool DayGrassWithoutObject(int previous,int next)=>
            reconcileDayGrass&&!deltaOnly&&next==-1&&(previous==4310||previous==4319);
        // Validate the complete snapshot, then patch only changed cells. A full native
        // redraw is reserved for a missing old object or an unsupported plant renderer.
        void CommitBatch()
        {
            long timer=Traffic.Start;
            applying=true;
            try{
                if(indexing!=null){
                    int remaining=240;
                    while(indexing.MoveNext())if(indexing.Current<0||--remaining==0||Traffic.Elapsed(timer)>=4.5)return;
                    indexing.Dispose();indexing=null;return;
                }
                if(applyIndex<difference.Count){
                    int end=Math.Min(applyIndex+72,difference.Count);
                    while(applyIndex<end){
                        var v=difference[applyIndex++];var z=cells[v.Key];var old=Soil.Sample(z);
                        if(old.Same(v))continue;
                        v.Put(z);
                        if(old.Seed>0&&old.Seed!=v.Seed&&!visuals.ContainsKey(v.Key)&&
                           !DayGrassWithoutObject(old.Seed,v.Seed))rebuildAll=true;
                        if(!rebuildAll){
                            try{
                                Display(z,old,v);
                                if(v.Seed>0&&old.Seed!=v.Seed&&!visuals.ContainsKey(v.Key))rebuildAll=true;
                            }catch(Exception e){Entry.Warn(Loc.T("局部更新作物改用原生刷新","Using native crop refresh"),e);rebuildAll=true;}
                        }
                        if(Traffic.Elapsed(timer)>4.5)break;
                    }
                    return;
                }
                if(rebuildAll){
                    rebuildAll=false;GridMapManager.Instance.RefreshMap();visuals.Clear();
                    indexing=LiveIndex().GetEnumerator();return;
                }
                if(deltaOnly){
                    deltaOnly=false;Finalizing=false;Synced=true;difference.Clear();applyIndex=0;return;
                }
                state.Clear();foreach(var pair in incoming)if(allowedSeeds.Contains(pair.Value.Seed))state[pair.Key]=pair.Value;
                reconcileDayGrass=false;Finalizing=false;Synced=true;startChunk=0;
                room.Send(Op.MapReady,w=>w.Write(expect));
                room.Note(skippedSeeds>0?Loc.T("农田已同步，有 ","Farm synced. Kept ")+skippedSeeds+Loc.T(" 个未知种植节点已保留。"," unknown planting records."):Loc.T("农田已同步，可以和房主一起劳作了。","Farm synced. You can work together now."));
                room.Stats.SlowestBatch=Math.Max(slowest,Traffic.Elapsed(timer));
                room.Stats.Snapshot(receiveBytes,receiveCpu+Traffic.Elapsed(timer));
                Entry.Info((Loc.English?$"Received {incoming.Count} tiles, updated {difference.Count}, unknown {skippedSeeds}, slowest batch {Math.Max(slowest,Traffic.Elapsed(timer)):F1} ms.":$"访客收到 {incoming.Count} 格，变化 {difference.Count}，未识别 {skippedSeeds}，最慢批次 {Math.Max(slowest,Traffic.Elapsed(timer)):F1} ms。"));
                difference.Clear();incoming.Clear();
            }finally{TrackCost(timer);applying=false;}
        }
        void Delta(BinaryReader r)
        {
            if(!Together||(!Synced&&!Finalizing)||r.ReadInt32()!=expect)return;
            var list=ReadDelta(r);
            foreach(var tile in list)Packet.Require(cells.ContainsKey(tile.Key));
            // A burst must not call RefreshMap once per packet. Queue validated cells
            // in arrival order behind any snapshot in progress and let the existing
            // frame budget drain them. Never replace the map with a partial snapshot.
            if(Finalizing||list.Count>24){
                if(!Finalizing){
                    difference.Clear();applyIndex=0;rebuildAll=false;
                    deltaOnly=Finalizing=true;Synced=false;
                }
                if(applyIndex>=3072){
                    difference.RemoveRange(0,applyIndex);applyIndex=0;
                }
                Packet.Require(difference.Count+list.Count<=49152);
                var target=deltaOnly?state:incoming;
                foreach(var tile in list){
                    if(!allowedSeeds.Contains(tile.Seed))continue;
                    target[tile.Key]=tile;difference.Add(tile);
                }
                return;
            }
            applying=true;
            try{
                foreach(var tile in list){
                    if(!allowedSeeds.Contains(tile.Seed))continue;
                    var z=cells[tile.Key];var old=Soil.Sample(z);state[tile.Key]=tile;
                    if(old.Same(tile))continue;
                    tile.Put(z);Display(z,old,tile);
                }
            }finally{applying=false;}
        }
        void Display(TileDetails z,Soil old,Soil fresh)
        {
            var g=GridMapManager.Instance;
            var v=new Vector3Int(z.gridX,z.gridY,0);
            if(fresh.Dug>=0)g.SetDigGround(z);else if(old.Dug>=0 && g.digTilemap)g.digTilemap.SetTile(v,null);
            if(fresh.Wet>=0)g.SetWaterGround(z);else if(old.Wet>=0 && g.waterTilemap)g.waterTilemap.SetTile(v,null);
            if(old.Fertilizer!=fresh.Fertilizer && g.manureTilemap!=null){
                for(int i=0;i<Math.Min(g.manureTilemap.Length,4);i++){
                    var map=g.manureTilemap[i];if(!map)continue;
                    if(z.manureLevel!=null && z.manureLevel.Length>i && z.manureLevel[i]>0)g.SetManureGround(z,(ManureType)i);
                    else map.SetTile(v,null);
                }
            }
            if(old.Seed==fresh.Seed && old.Age==fresh.Age && old.Harvest==fresh.Harvest)return;
            if(visuals.Remove(fresh.Key,out var previous) && previous){previous.SetActive(false);Obj.Destroy(previous);}
            if(fresh.Seed>0){
                var pm=PlantManager.Instance;int before=pm.cropParent.childCount;
                pm.OnPlantSeedEvent(fresh.Seed,z);
                if(pm.cropParent.childCount>before)visuals[fresh.Key]=pm.cropParent.GetChild(pm.cropParent.childCount-1).gameObject;
            }
        }
        internal void Read(Member sender,Op op,BinaryReader r)
        {
            if(room.Host){
                switch(op){
                    case Op.HomeReady:
                        r.End();if(ViewingHome&&sender.Map==room.Scene&&sender.Requests.Allow(Session.Now,4,10))wantsProps.Add(sender.Id);break;
                    case Op.RequestMap:
                        int req=r.ReadInt32();bool compress=r.ReadBoolean();r.End();
                        if(!sender.Requests.Allow(Session.Now,3,10)||!sender.InFarm||!Together)return;
                        watchers.Remove(sender.Id);wantsProps.Remove(sender.Id);propAudience.Remove(sender);
                        if(compress)packedPeers.Add(sender.Id);else packedPeers.Remove(sender.Id);
                        transfers[sender.Id]=new StreamMap{Guest=sender,Request=req,Compressed=compress};break;
                    case Op.MapReady:r.ReadInt32();r.End();break;
                    case Op.Work:Execute(sender,r);break;
                    default:throw new InvalidDataException();
                }
            }else switch(op){
                case Op.Field:Full(r);break;
                case Op.Arrange:ReadProps(r);break;
                case Op.Delta:Delta(r);break;
                case Op.Settled:ReceiveJob(r);break;
                default:throw new InvalidDataException();
            }
        }
    }
}
