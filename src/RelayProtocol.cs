using Loc=TogetherNotice.LocalText;
using System;
using System.Net;
using System.IO;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;

namespace TaoyuanTogether
{
    // Shared by the client and the optional relay. A service access code is distinct
    // from a room invitation. No service key is serialized into a player's invite.
    internal sealed class RelayAccess
    {
        internal readonly IPEndPoint Endpoint;
        internal readonly byte[] Pin,Key;
        internal RelayAccess(IPEndPoint endpoint,byte[] pin,byte[] key=null){Endpoint=endpoint;Pin=pin;Key=key;}
        internal const byte Hosted=1,Keep=2,Matched=3,Refused=4,Absent=5,Busy=6;
        internal static bool Valid(IPAddress address){
            var b=address.GetAddressBytes();
            return b.Length==4 && b[0]!=0 && b[0]<224 && !(b[0]==169&&b[1]==254) && b[3]!=255;
        }
        internal string Code{
            get{
                using var ms=new MemoryStream();
                using var w=new BinaryWriter(ms);
                w.Write(Endpoint.Address.GetAddressBytes());w.Write((ushort)Endpoint.Port);w.Write(Pin);w.Write(Key);
                return "TYG1-"+Convert.ToBase64String(ms.ToArray()).Replace('/','_').Replace('+','-');
            }
        }
        internal static RelayAccess Parse(string s){
            s=(s??"").Trim();
            FormatException Invalid()=>new FormatException(Loc.T("请粘贴中继服务窗口给房主的 TYG1 接入码。","Paste the host's TYG1 code from the relay console."));
            if(s.Length!=77||!s.StartsWith("TYG1-",StringComparison.Ordinal))throw Invalid();
            byte[] data;
            try{data=Convert.FromBase64String(s.Substring(5).Replace('-','+').Replace('_','/'));}catch{throw Invalid();}
            if(data.Length!=54)throw Invalid();
            using var r=new BinaryReader(new MemoryStream(data));
            var ip=new IPAddress(r.ReadBytes(4));int port=r.ReadUInt16();
            if(!Valid(ip)||port<1024)throw Invalid();
            return new RelayAccess(new IPEndPoint(ip,port),r.ReadBytes(32),r.ReadBytes(16));
        }
        internal byte[] Hello(bool host,byte[] room){
            if(room.Length!=16||host&&Key?.Length!=16)throw new InvalidDataException();
            var data=new byte[37];data[0]=84;data[1]=89;data[2]=82;data[3]=1;data[4]=(byte)(host?1:0);
            Buffer.BlockCopy(room,0,data,5,16);if(host)Buffer.BlockCopy(Key,0,data,21,16);return data;
        }
        internal static async Task<byte[]> Read(Stream s,int n,CancellationToken cancel){
            var b=new byte[n];
            for(int pos=0;pos<n;){
                int read=await s.ReadAsync(b.AsMemory(pos),cancel).ConfigureAwait(false);
                if(read==0)throw new EndOfStreamException();
                pos+=read;
            }
            return b;
        }
        internal static async Task<byte> Reply(Stream s,CancellationToken cancel)=>(await Read(s,1,cancel).ConfigureAwait(false))[0];
        internal static X509Certificate2 Certificate(RSA key,string subject){
            var req=new CertificateRequest("CN="+subject,key,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
            req.CertificateExtensions.Add(new X509BasicConstraintsExtension(false,false,0,true));
            req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature|X509KeyUsageFlags.KeyEncipherment,true));
            using var ephemeral=req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1),DateTimeOffset.UtcNow.AddDays(30));
            byte[] pfx=ephemeral.Export(X509ContentType.Pfx);
            try{return new X509Certificate2(pfx,(string)null,X509KeyStorageFlags.DefaultKeySet);}
            finally{CryptographicOperations.ZeroMemory(pfx);}
        }
    }
}
