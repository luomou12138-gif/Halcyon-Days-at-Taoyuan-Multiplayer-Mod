using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace TaoyuanTogether
{
    // A private room rendezvous. It pairs two authenticated-to-server connections,
    // then forwards opaque bytes. It cannot open connections to arbitrary destinations.
    internal sealed class Relay
    {
        sealed class QueueEntry {
            internal readonly TaskCompletionSource<SslStream> Found=new(TaskCreationOptions.RunContinuationsAsynchronously);
            internal readonly TaskCompletionSource<bool> Done=new(TaskCreationOptions.RunContinuationsAsynchronously);
            internal readonly SemaphoreSlim Control=new(1,1);
            internal bool Closed;
        }
        readonly ConcurrentDictionary<string,QueueEntry> ready=new();
        readonly SemaphoreSlim limit=new(32,32);
        readonly CancellationTokenSource stop=new();
        readonly byte[] serviceKey=RandomNumberGenerator.GetBytes(16);
        X509Certificate2 cert;
        int pairs;
        static void Log(string line)=>Console.WriteLine(DateTimeOffset.Now.ToString("HH:mm:ss")+"  "+line);
        static async Task<int> Main(string[] args){
            Console.OutputEncoding=new UTF8Encoding(false);
            try{return await new Relay().Run(args);}
            catch(SocketException e){Console.Error.WriteLine("未能监听端口 "+e.SocketErrorCode);return 2;}
            catch(Exception e){Console.Error.WriteLine("无法启动 "+e.Message);return 2;}
        }
        async Task<int> Run(string[] args){
            IPAddress bind=IPAddress.Loopback,external=IPAddress.Loopback;
            int port=27632,outPort=0;bool declared=false;
            const string usage="用法  dotnet TaoyuanRelay.dll --bind 0.0.0.0 --public <可达 IPv4> --port 27632 [--external-port 27632]";
            for(int i=0;i<args.Length;i+=2){
                if(i+1>=args.Length)throw new ArgumentException(usage);
                var value=args[i+1];
                switch(args[i]){
                    case "--bind":bind=IPAddress.Parse(value);break;
                    case "--public":external=IPAddress.Parse(value);declared=true;break;
                    case "--port":port=int.Parse(value);break;
                    case "--external-port":outPort=int.Parse(value);break;
                    default:throw new ArgumentException(usage);
                }
            }
            if(outPort==0)outPort=port;
            if(bind.AddressFamily!=AddressFamily.InterNetwork||!RelayAccess.Valid(external)||port<1024||port>65535||outPort<1024||outPort>65535||
               !IPAddress.IsLoopback(bind)&&(!declared||IPAddress.IsLoopback(external))||IPAddress.IsLoopback(bind)&&!IPAddress.IsLoopback(external))throw new ArgumentException(usage);
            using var key=RSA.Create(2048);
            using var certificate=RelayAccess.Certificate(key,"TaoyuanRelay");cert=certificate;
            var endpoint=new RelayAccess(new IPEndPoint(external,outPort),cert.GetCertHash(HashAlgorithmName.SHA256),serviceKey);
            var tcp=new TcpListener(bind,port);tcp.Server.ExclusiveAddressUse=true;tcp.Start(30);
            Console.CancelKeyPress+=(s,e)=>{e.Cancel=true;stop.Cancel();};
            try{
                Log("桃源同游 · 私人中继    "+bind+" / TCP "+port);
                if(IPAddress.IsLoopback(bind))Log("当前仅限本机调试。跨设备部署请参阅说明。");
                Log("以下接入码只发给房主。每次重启服务都会自动换码。按 Ctrl+C 结束。");
                Console.WriteLine(endpoint.Code);
                while(!stop.IsCancellationRequested){
                    var conn=await tcp.AcceptTcpClientAsync(stop.Token);
                    if(!limit.Wait(0)){conn.Dispose();continue;}
                    _=Serve(conn);
                }
            }catch(OperationCanceledException) when(stop.IsCancellationRequested){}
            finally{stop.Cancel();tcp.Stop();}
            return 0;
        }
        static async Task Code(SslStream s,byte value,CancellationToken token){
            using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(5000);
            await s.WriteAsync(new byte[]{value},deadline.Token);
        }
        async Task Serve(TcpClient tcp){
            try{
                using(tcp){
                    tcp.NoDelay=true;
                    using var ssl=new SslStream(tcp.GetStream(),false);
                    using var init=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);init.CancelAfter(9000);
                    await ssl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions{
                        ServerCertificate=cert,ClientCertificateRequired=false,EnabledSslProtocols=SslProtocols.Tls12|SslProtocols.Tls13
                    },init.Token);
                    var h=await RelayAccess.Read(ssl,37,init.Token);
                    if(h[0]!=84||h[1]!=89||h[2]!=82||h[3]!=1||h[4]>1)return;
                    var route=Convert.ToHexString(h,5,16);
                    if(h[4]==1){
                        if(!CryptographicOperations.FixedTimeEquals(h.AsSpan(21,16),serviceKey)){
                            await Code(ssl,RelayAccess.Refused,init.Token);return;
                        }
                        await Standby(ssl,route);
                    }else await FindHost(ssl,route);
                }
            }catch(Exception e)when(e is IOException||e is SocketException||e is OperationCanceledException||e is AuthenticationException||e is ObjectDisposedException){}
            catch(Exception e){Log("一条连接已结束  "+e.GetType().Name);}
            finally{limit.Release();}
        }
        async Task FindHost(SslStream guest,string id){
            // A short queue covers two guests clicking Join at almost the same time.
            for(int i=0;i<60;i++){
                if(ready.TryGetValue(id,out var q)){
                    bool sent;
                    await q.Control.WaitAsync(stop.Token);
                    try{sent=!q.Closed&&q.Found.TrySetResult(guest);}
                    finally{q.Control.Release();}
                    if(sent){await q.Done.Task.WaitAsync(stop.Token);return;}
                }
                await Task.Delay(100,stop.Token);
            }
            await Code(guest,RelayAccess.Absent,stop.Token);
        }
        void Forget(string id,QueueEntry q){
            ((System.Collections.Generic.ICollection<System.Collections.Generic.KeyValuePair<string,QueueEntry>>)ready)
                .Remove(new System.Collections.Generic.KeyValuePair<string,QueueEntry>(id,q));
        }
        async Task Standby(SslStream host,string id){
            var q=new QueueEntry();
            if(!ready.TryAdd(id,q)){await Code(host,RelayAccess.Busy,stop.Token);return;}
            try{
                await Code(host,RelayAccess.Hosted,stop.Token);
                while(!q.Found.Task.IsCompleted){
                    var pause=Task.Delay(6500,stop.Token);
                    if(await Task.WhenAny(q.Found.Task,pause)==pause)await Code(host,RelayAccess.Keep,stop.Token);
                }
                var guest=await q.Found.Task;
                Forget(id,q);
                await Code(host,RelayAccess.Matched,stop.Token);await Code(guest,RelayAccess.Matched,stop.Token);
                using var link=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                try{
                    Log("已配对，正在转发的连接数为 "+Interlocked.Increment(ref pairs));
                    var uplink=Forward(host,guest,link.Token);var downlink=Forward(guest,host,link.Token);
                    await Task.WhenAny(uplink,downlink);link.Cancel();
                    try{await Task.WhenAll(uplink,downlink);}catch(OperationCanceledException){}
                }finally{Log("转发结束，剩余 "+Interlocked.Decrement(ref pairs));}
            }finally{
                await q.Control.WaitAsync();
                try{q.Closed=true;Forget(id,q);q.Done.TrySetResult(true);}
                finally{q.Control.Release();}
            }
        }
        static async Task Forward(Stream a,Stream b,CancellationToken stop){
            using var idle=CancellationTokenSource.CreateLinkedTokenSource(stop);
            var data=new byte[32768];
            long mark=Environment.TickCount64;int budget=0;
            for(;;){
                idle.CancelAfter(55000);
                int n=await a.ReadAsync(data.AsMemory(),idle.Token);if(n==0)return;
                await b.WriteAsync(data.AsMemory(0,n),idle.Token);
                // Anticipated co-op traffic is a few KB/s, plus bursts for farm changes.
                budget+=n;long elapsed=Environment.TickCount64-mark;
                if(budget>2_100_000&&elapsed<1000)await Task.Delay(1000-(int)elapsed,stop);
                if(budget>2_100_000||elapsed>=1000){mark=Environment.TickCount64;budget=0;}
            }
        }
    }
}
