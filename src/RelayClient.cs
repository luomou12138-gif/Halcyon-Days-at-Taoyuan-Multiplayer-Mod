using Loc=TogetherNotice.LocalText;
using System;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;

namespace TaoyuanTogether
{
    internal sealed partial class DirectWire
    {
        internal volatile bool Serving;
        internal static DirectWire Through(RelayAccess gate){
            var w=new DirectWire{Host=true};
            try{
                w.key=RSA.Create(2048);w.cert=RelayAccess.Certificate(w.key,"TaoyuanTogether");
                w.Invite=new Invitation(0,gate.Endpoint,w.cert.GetCertHash(HashAlgorithmName.SHA256),
                    null,gate,RandomNumberGenerator.GetBytes(16));
                _=Task.Run(w.StandbyLoop);
                return w;
            }catch{w.Dispose();throw;}
        }
        // The outer connection authenticates the relay itself. Inside each matched
        // pair the peers run the same pinned TLS session as in direct mode.
        async Task<SslStream> OpenGate(TcpClient tcp,bool host,CancellationToken token){
            var gate=Invite.Gate;
            tcp.NoDelay=true;
            await tcp.ConnectAsync(gate.Endpoint.Address,gate.Endpoint.Port,token).ConfigureAwait(false);
            var ssl=new SslStream(tcp.GetStream(),false);
            try{
                await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions{
                    TargetHost="TaoyuanRelay",EnabledSslProtocols=SslProtocols.Tls12|SslProtocols.Tls13,
                    RemoteCertificateValidationCallback=(sender,remote,chain,errors)=>remote!=null &&
                      CryptographicOperations.FixedTimeEquals(gate.Pin,remote.GetCertHash(HashAlgorithmName.SHA256))
                },token).ConfigureAwait(false);
                var hello=gate.Hello(host,Invite.Route);
                try{await ssl.WriteAsync(hello.AsMemory(),token).ConfigureAwait(false);}
                finally{CryptographicOperations.ZeroMemory(hello);}
                byte answer=await RelayAccess.Reply(ssl,token).ConfigureAwait(false);
                if(answer==RelayAccess.Refused)throw new AuthenticationException();
                if(answer!=(host?RelayAccess.Hosted:RelayAccess.Matched))throw new IOException(Loc.T("中继暂不可用","Relay unavailable"));
                return ssl;
            }catch{ssl.Dispose();throw;}
        }
        async Task StandbyLoop(){
            int errors=0;
            while(!stop.IsCancellationRequested){
                TcpClient tcp=null;
                try{
                    using var timeout=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                    timeout.CancelAfter(11500);
                    tcp=new TcpClient(AddressFamily.InterNetwork);
                    var channel=await OpenGate(tcp,true,timeout.Token).ConfigureAwait(false);
                    Serving=true;errors=0;
                    while(true){
                        timeout.CancelAfter(24000);
                        var status=await RelayAccess.Reply(channel,timeout.Token).ConfigureAwait(false);
                        if(status==RelayAccess.Keep)continue;
                        if(status!=RelayAccess.Matched)throw new IOException();
                        break;
                    }
                    if(peers.Count+Volatile.Read(ref handshakes)>=MaxLinks){channel.Dispose();tcp.Dispose();continue;}
                    _=Connect(tcp,channel);tcp=null;
                }
                catch(Exception e){
                    Serving=false;tcp?.Dispose();
                    if(stop.IsCancellationRequested)break;
                    if(e is AuthenticationException){
                        Error=Loc.T("中继接入码已失效，请向服务管理者获取新码。","Relay code expired. Ask the operator for a new one.");break;
                    }
                    if(++errors>=3){Error=Loc.T("中继没有响应，请检查接入码与网络。","Relay not responding. Check code and network.");break;}
                    try{await Task.Delay(1250*errors,stop.Token).ConfigureAwait(false);}catch(OperationCanceledException){break;}
                }
            }
            Serving=false;
        }
    }
}
