using Loc=TogetherNotice.LocalText;
using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Net.Security;
using System.Security.Authentication;
using System.Threading;
using System.Threading.Tasks;

namespace TaoyuanTogether
{
    // A room exists only in memory. The code contains a random admission token and
    // either a Steam identity, or an IP endpoint plus a pin for an ephemeral TLS certificate.
    internal sealed class Invitation
    {
        public const int Port = 27631;
        public readonly byte[] Token, Pin;
        public readonly ulong Steam;
        public readonly IPEndPoint Endpoint;
        public bool IsSteam => Steam != 0;
        internal readonly RelayAccess Gate;
        internal readonly byte[] Route;
        internal bool IsRelay=>Gate!=null;
        public Invitation(ulong steam, IPEndPoint endpoint, byte[] pin, byte[] secret = null,RelayAccess gate=null,byte[] route=null)
        {
            Steam=steam; Endpoint=endpoint; Pin=pin; Token=secret??RandomNumberGenerator.GetBytes(16);
            Gate=gate;Route=route;
        }
        string encodedCode;
        public string Code
        {
            get {
                if(encodedCode!=null)return encodedCode;
                using var s = new MemoryStream();
                using var w = new BinaryWriter(s);
                if(IsSteam) w.Write(Steam);
                else {
                    w.Write(Endpoint.Address.GetAddressBytes());w.Write((ushort)Endpoint.Port);
                    if(IsRelay){w.Write(Gate.Pin);w.Write(Route);}
                    w.Write(Pin);
                }
                w.Write(Token);
                return encodedCode=(IsSteam?"TY1S-":IsRelay?"TY1R-":"TY1D-")+Convert.ToBase64String(s.ToArray()).TrimEnd('=').Replace('/','_').Replace('+','-');
            }
        }
        public static Invitation Parse(string text)
        {
            text=(text??"").Trim();
            if(text.Length>150 || (!text.StartsWith("TY1S-",StringComparison.Ordinal) && !text.StartsWith("TY1D-",StringComparison.Ordinal)&& !text.StartsWith("TY1R-",StringComparison.Ordinal)))throw Invalid();
            string data=text.Substring(5).Replace('_','/').Replace('-','+');
            byte[] bytes;
            try {bytes=Convert.FromBase64String(data.PadRight((data.Length+3)/4*4,'='));}
            catch(FormatException) {throw Invalid();}
            using var r = new BinaryReader(new MemoryStream(bytes));
            if(text[3]=='S' && bytes.Length==24)
            {
                ulong id=r.ReadUInt64();
                if((id>>32)!=0x01100001 || (uint)id==0)throw Invalid();
                return new Invitation(id,null,null,r.ReadBytes(16));
            }
            if(text[3]=='D' && bytes.Length==54||text[3]=='R' && bytes.Length==102)
            {
                var ip=new IPAddress(r.ReadBytes(4));
                int port=r.ReadUInt16();
                if(!Usable(ip) || port<1024)throw Invalid();
                var endpoint=new IPEndPoint(ip,port);
                if(text[3]=='R'){
                    var gate=new RelayAccess(endpoint,r.ReadBytes(32));var route=r.ReadBytes(16);
                    return new Invitation(0,endpoint,r.ReadBytes(32),r.ReadBytes(16),gate,route);
                }
                return new Invitation(0,endpoint,r.ReadBytes(32),r.ReadBytes(16));
            }
            throw Invalid();
        }
        static FormatException Invalid() => new FormatException(Loc.T("房间码无效，请复制完整的 TY1 开头的房间码。","Invalid code. Copy the full TY1 room code."));
        public static bool Usable(IPAddress ip)
        {
            var b=ip.GetAddressBytes();
            return b.Length==4 && b[0]!=0 && b[0]<224 && !(b[0]==169 && b[1]==254) && b[3]!=255;
        }
        public static IEnumerable<string> Addresses()
        {
            var list=new List<string>();
            try {
                foreach(var nic in NetworkInterface.GetAllNetworkInterfaces())
                if(nic.OperationalStatus==OperationalStatus.Up && nic.NetworkInterfaceType!=NetworkInterfaceType.Loopback)
                foreach(var ua in nic.GetIPProperties().UnicastAddresses)
                if(Usable(ua.Address))list.Add(ua.Address.ToString());
            } catch(NetworkInformationException){}
            list.Add("127.0.0.1");
            return list.Distinct();
        }
    }

    internal abstract class Link
    {
        public abstract bool Active { get; }
        public abstract bool Send(byte[] data,bool reliable);
        public abstract void Close();
        public string Fault;
        internal ulong PeerId;
        // The direct and relay readers know when a complete frame reached this process.
        // Steam callbacks expose only the dispatch time, so their wait remains unknown.
        internal long Arrived;
        internal int ReplacedLength;
        internal int WaitMs=>Arrived<=0?-1:(int)Math.Clamp(Traffic.Millis-Arrived,0,9999);
    }
    internal abstract class Wire : IDisposable
    {
        public const int MaxPacket=49152;
        public const int MaxLinks=8;
        public Invitation Invite {get;protected set;}
        public bool Host {get;protected set;}
        public volatile string Error;
        internal static Action<Exception> Diagnostics;
        public Action<Link> Opened,Closed;
        public Action<Link,byte[]> Packet;
        public abstract void Poll();
        public abstract void Dispose();
    }

    // One reader and one writer per peer. All Unity callbacks are dispatched by Poll on the main thread.
    internal sealed partial class DirectWire:Wire
    {
        readonly CancellationTokenSource stop=new();
        readonly ConcurrentQueue<(Peer peer,byte[] bytes,int evt,long received)> pending=new();
        readonly ConcurrentDictionary<Peer,byte> peers=new();
        TcpListener listener;
        int handshakes,queued;
        X509Certificate2 cert;
        RSA key;
        // One writer consumes the queue outside the Unity thread. A new visual pose
        // may replace one still waiting for that player, but may never pass a reliable
        // message (notably a tool, a trade or a map transition). Deltas stay ordered.
        internal sealed class SendQueue
        {
            internal enum Result { Dropped, Added, Replaced, Full }
            readonly (byte[] data,bool fence)[] items=new (byte[],bool)[128];
            int head,count,waiting;
            internal Result Put(byte[] data,bool reliable,out int replaced){
                replaced=0;
                lock(items){
                    if(!reliable){
                        if(data.Length>1&&(data[0]==(byte)Op.Pose||data[0]==(byte)Op.Location)){
                            for(int i=count-1;i>=0;i--){
                                ref var old=ref items[(head+i)%items.Length];
                                if(old.fence)break;
                                if(old.data.Length<2||old.data[0]!=data[0]||old.data[1]!=data[1])continue;
                                replaced=old.data.Length;waiting+=data.Length-replaced;old.data=data;
                                return Result.Replaced;
                            }
                        }
                        if(count>6||waiting>50000)return Result.Dropped;
                    }
                    if(count==items.Length||waiting+data.Length>2000000)return Result.Full;
                    items[(head+count)%items.Length]=(data,reliable);
                    count++;waiting+=data.Length;return Result.Added;
                }
            }
            internal byte[] Take(){
                lock(items){
                    if(count==0)return null;
                    var data=items[head].data;items[head]=default;
                    head=(head+1)%items.Length;count--;waiting-=data.Length;return data;
                }
            }
        }
        internal sealed class Peer:Link
        {
            readonly DirectWire wire;
            readonly TcpClient client;
            readonly SslStream stream;
            readonly SendQueue outbound=new();
            readonly SemaphoreSlim wake=new(0);
            readonly CancellationTokenSource cancel = new();
            int closed;
            public override bool Active => Volatile.Read(ref closed)==0;
            public Peer(DirectWire w,TcpClient tcp,SslStream ssl){wire=w;client=tcp;stream=ssl;}
            public override bool Send(byte[] data,bool reliable)
            {
                if(!Active||data.Length<1||data.Length>MaxPacket)return false;
                var result=outbound.Put(data,reliable,out ReplacedLength);
                if(result==SendQueue.Result.Full){Close();return false;}
                if(result==SendQueue.Result.Added)wake.Release();
                return result==SendQueue.Result.Added||result==SendQueue.Result.Replaced;
            }
            public override void Close()
            {
                if(Interlocked.Exchange(ref closed,1)!=0)return;
                cancel.Cancel();
                try {client.Close();stream.Dispose();} catch{}
                wire.peers.TryRemove(this,out _);
                wire.pending.Enqueue((this,null,2,0));
            }
            async Task ReadFully(Memory<byte> buf)
            {
                int pos=0;
                while(pos<buf.Length)
                {
                    int n=await stream.ReadAsync(buf.Slice(pos),cancel.Token).ConfigureAwait(false);
                    if(n==0)throw new EndOfStreamException();
                    pos+=n;
                }
            }
            public async Task Read()
            {
                try{
                    var length=new byte[2];
                    while(Active){
                        await ReadFully(length).ConfigureAwait(false);
                        int n=length[0]|(length[1]<<8);
                        if(n<1 || n>MaxPacket)break;
                        byte[] packet=new byte[n];
                        await ReadFully(packet).ConfigureAwait(false);
                        if(Interlocked.Increment(ref wire.queued)>512){Interlocked.Decrement(ref wire.queued);break;}
                        wire.pending.Enqueue((this,packet,1,Traffic.Millis));
                    }
                }catch(Exception e)when(e is IOException || e is SocketException || e is ObjectDisposedException || e is OperationCanceledException){}
                finally{Close();}
            }
            public async Task Write()
            {
                try{
                    var encoded=new byte[MaxPacket+2];
                    while(Active){
                        await wake.WaitAsync(cancel.Token).ConfigureAwait(false);
                        var packet=outbound.Take();if(packet==null)continue;
                        encoded[0]=(byte)packet.Length;encoded[1]=(byte)(packet.Length>>8);
                        Buffer.BlockCopy(packet,0,encoded,2,packet.Length);
                        await stream.WriteAsync(encoded.AsMemory(0,packet.Length+2),cancel.Token).ConfigureAwait(false);
                    }
                }catch(Exception e)when(e is IOException || e is SocketException || e is ObjectDisposedException || e is OperationCanceledException){}
                finally{Close();}
            }
        }
        public static DirectWire Listen(IPEndPoint endpoint,IPAddress advertised=null,int publicPort=0)
        {
            var w=new DirectWire{Host=true};
            try{
                w.key=RSA.Create(2048);
                w.cert=RelayAccess.Certificate(w.key,"TaoyuanTogether");
                w.listener=new TcpListener(endpoint);
                w.listener.Server.ExclusiveAddressUse=true;
                w.listener.Start(8);
                var bound=(IPEndPoint)w.listener.LocalEndpoint;
                w.Invite=new Invitation(0,new IPEndPoint(advertised??bound.Address,publicPort>0?publicPort:bound.Port),w.cert.GetCertHash(HashAlgorithmName.SHA256));
                _=Task.Run(w.AcceptLoop);
                return w;
            }catch{w.Dispose();throw;}
        }
        public static DirectWire Join(Invitation invite)
        {
            var w=new DirectWire{Invite=invite};
            _=Task.Run(()=>w.Connect(new TcpClient(AddressFamily.InterNetwork)));
            return w;
        }
        async Task AcceptLoop()
        {
            try{
                while(!stop.IsCancellationRequested)
                {
                    var client=await listener.AcceptTcpClientAsync(stop.Token).ConfigureAwait(false);
                    if(peers.Count+Volatile.Read(ref handshakes)>=MaxLinks){client.Dispose();continue;}
                    _=Connect(client);
                }
            }catch(Exception e){if(!stop.IsCancellationRequested)Error=Loc.T("监听已停止 (","Listener closed (")+e.GetType().Name+")";}
        }
        async Task Connect(TcpClient client,Stream tunnel=null)
        {
            Interlocked.Increment(ref handshakes);
            try{
                using var timeout=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                timeout.CancelAfter(TimeSpan.FromSeconds(Invite.IsRelay?21:10));
                client.NoDelay=true;
                if(!Host){
                    if(Invite.IsRelay)tunnel=await OpenGate(client,false,timeout.Token).ConfigureAwait(false);
                    else await client.ConnectAsync(Invite.Endpoint.Address,Invite.Endpoint.Port,timeout.Token).ConfigureAwait(false);
                }
                var ssl=new SslStream(tunnel??client.GetStream(),false);
                if(Host)
                    await ssl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions{
                        ServerCertificate=cert,ClientCertificateRequired=false,EnabledSslProtocols=SslProtocols.Tls12|SslProtocols.Tls13
                    },timeout.Token).ConfigureAwait(false);
                else
                    await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions{
                        TargetHost="TaoyuanTogether",EnabledSslProtocols=SslProtocols.Tls12|SslProtocols.Tls13,
                        RemoteCertificateValidationCallback=(sender,remote,chain,errors)=>remote!=null &&
                            CryptographicOperations.FixedTimeEquals(Invite.Pin,remote.GetCertHash(HashAlgorithmName.SHA256))
                    },timeout.Token).ConfigureAwait(false);
                var peer=new Peer(this,client,ssl);
                peers.TryAdd(peer,0);
                if(stop.IsCancellationRequested){peer.Close();return;}
                pending.Enqueue((peer,null,0,0));
                _=peer.Write();_=peer.Read();
            } catch(Exception e){
                if(!stop.IsCancellationRequested)Diagnostics?.Invoke(e);
                client.Dispose();
                if(!Host && !stop.IsCancellationRequested)
                    Error=e is AuthenticationException?Loc.T("房间证书不匹配，请让房主重新复制房间码。","Room certificate mismatch. Ask for a fresh code."):
                       Invite.IsRelay?Loc.T("中继连接未完成，请让房主确认服务在线并重新复制房间码。","Relay not ready. Ask the host to check it and copy a new code."):
                       Loc.T("直连未成功，请检查房间码、网络和 TCP 端口。","Check the room code, network and TCP port.");
            } finally{Interlocked.Decrement(ref handshakes);}
        }
        public override void Poll()
        {
            for(int i=0;i<160 && pending.TryDequeue(out var data);i++)
            {
                if(data.evt==0)Opened?.Invoke(data.peer);
                else if(data.evt==2)Closed?.Invoke(data.peer);
                else {Interlocked.Decrement(ref queued);data.peer.Arrived=data.received;Packet?.Invoke(data.peer,data.bytes);}
            }
        }
        public override void Dispose()
        {
            if(stop.IsCancellationRequested)return;
            stop.Cancel();
            listener?.Stop();
            foreach(var p in peers.Keys)p.Close();
            cert?.Dispose();
            key?.Dispose();
        }
    }
}
