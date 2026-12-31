using Loc=TogetherNotice.LocalText;
using System;
using System.IO;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using BepInEx;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.Injection;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Steamworks;
using TogetherNotice;

namespace TaoyuanTogether
{
    internal readonly record struct TicketResult(bool Issued, ulong Id, int Result);
    internal interface ILicense : IDisposable
    {
        ulong Account(bool online);
        void Listen();
        uint Issue(ulong peer,out byte[] ticket);
        bool Begin(ulong peer,byte[] ticket);
        bool Poll(out TicketResult result);
        void End(ulong peer);
        void Cancel(uint handle);
    }

    // Use the game's Steamworks.NET dispatch queue. Do not call SteamAPI_Init,
    // RunCallbacks or take messages away from the game's other listeners.
    public sealed class RoomTicketSink : Callback
    {
        public RoomTicketSink(IntPtr ptr):base(ptr){}
        public RoomTicketSink():base(ClassInjector.DerivedConstructorPointer<RoomTicketSink>()){
            ClassInjector.DerivedConstructorBody(this);
        }
        internal bool Issued;
        internal ConcurrentQueue<TicketResult> Events;
        public override bool IsGameServer=>false;
        public override Il2CppSystem.Type GetCallbackType()=>Issued
            ?Il2CppType.Of<GetAuthSessionTicketResponse_t>():Il2CppType.Of<ValidateAuthTicketResponse_t>();
        public override void SetUnregistered(){Events=null;}
        public override void OnRunCallback(IntPtr data){
            var events=Events;
            if(data==IntPtr.Zero||events==null)return;
            // The SteamID and EAuthSessionResponse fields precede the platform-dependent
            // owner field. We need only these two fields, and no ticket bytes are logged.
            try{
                if(Issued)events.Enqueue(new TicketResult(true,unchecked((uint)Marshal.ReadInt32(data)),Marshal.ReadInt32(data,4)));
                else events.Enqueue(new TicketResult(false,unchecked((ulong)Marshal.ReadInt64(data)),Marshal.ReadInt32(data,8)));
            }catch(Exception e){Entry.Warn(Loc.T("授权回执无效","Invalid license receipt"),e);}
        }
    }

    internal sealed class SteamLicense : ILicense
    {
        internal const uint App=2678830;
        const string Library="670D654AA3255C5061CF0236A1CDBB2F5076CBD5AE44F613B6F4921558E83E2D";
        internal const int MaxTicket=4096;
        readonly ConcurrentQueue<TicketResult> events=new();
        RoomTicketSink issued,checkedPeer;
        static bool injected;
        double inspect;
        internal static bool Individual(ulong id)=>(id>>52)==0x11 && (uint)id!=0;
        internal static void CheckLibrary(){
            string path=Path.Combine(Paths.GameRootPath,"-X-_Data","Plugins","x86_64","steam_api64.dll");
            if(!File.Exists(path))throw new LicenseFailure(Cause.Files);
            using var file=File.OpenRead(path);
            using var digest=SHA256.Create();
            if(Convert.ToHexString(digest.ComputeHash(file))!=Library)
                throw new LicenseFailure(Cause.Files);
        }
        public ulong Account(bool online){
            if(Session.Now>=inspect){
                CheckLibrary();inspect=Session.Now+60;
            }
            if(!SteamManager.IsInitialized)throw new LicenseFailure(Cause.Steam);
            if(SteamUtils.GetAppID().m_AppId!=App)throw new LicenseFailure(Cause.Files);
            var id=SteamUser.GetSteamID();
            if(!Individual(id.m_SteamID)||!id.IsValid())throw new LicenseFailure(Cause.Steam);
            bool connected=SteamUser.BLoggedOn();
            if(online&&!connected)throw new LicenseFailure(Cause.Offline);
            if(connected&&!SteamApps.BIsSubscribedApp(new AppId_t{m_AppId=App}))
                throw new LicenseFailure(Cause.License);
            if(online&&issued!=null&&(issued.Events==null||checkedPeer?.Events==null||!CallbackDispatcher.IsInitialized))
                throw new InvalidOperationException(Loc.T("Steam 验证已结束，请重新登录。","Steam session ended. Sign in again."));
            return id.m_SteamID;
        }
        internal static RoomTicketSink MakeSink(bool issuing,ConcurrentQueue<TicketResult> queue){
            if(!injected){
                ClassInjector.RegisterTypeInIl2Cpp<RoomTicketSink>();injected=true;
            }
            return new RoomTicketSink{Issued=issuing,Events=queue};
        }
        public void Listen(){
            if(issued!=null)return;
            try{
                if(!CallbackDispatcher.IsInitialized)throw new InvalidOperationException();
                events.Clear();
                issued=MakeSink(true,events);
                checkedPeer=MakeSink(false,events);
                CallbackDispatcher.Register(issued);
                CallbackDispatcher.Register(checkedPeer);
                var all=CallbackDispatcher.m_registeredCallbacks;
                if(all==null||!all.ContainsKey(163)||!all[163].Contains(issued)||!all.ContainsKey(143)||!all[143].Contains(checkedPeer))
                    throw new InvalidOperationException();
            }catch(Exception e){
                Dispose();Entry.Warn(Loc.T("未能注册 Steam 授权回调","Could not register Steam callback"),e);
                throw new InvalidOperationException(Loc.T("无法接收 Steam 验证结果，暂不能联机。","Cannot receive Steam verification. Multiplayer unavailable."));
            }
        }
        public uint Issue(ulong peer,out byte[] ticket){
            ticket=null;
            var identity=new SteamNetworkingIdentity();identity.SetSteamID64(peer);
            var data=new Il2CppStructArray<byte>(MaxTicket);
            var handle=SteamUser.GetAuthSessionTicket(data,MaxTicket,out uint used,ref identity).m_HAuthTicket;
            if(handle==0)return 0;
            if(used==0||used>MaxTicket){Cancel(handle);return 0;}
            ticket=new byte[used];
            for(int i=0;i<ticket.Length;i++)ticket[i]=data[i];
            return handle;
        }
        public bool Begin(ulong peer,byte[] ticket)
            =>(int)SteamUser.BeginAuthSession(new Il2CppStructArray<byte>(ticket),ticket.Length,new CSteamID{m_SteamID=peer})==0;
        public bool Poll(out TicketResult result)=>events.TryDequeue(out result);
        public void End(ulong peer)=>SteamUser.EndAuthSession(new CSteamID{m_SteamID=peer});
        public void Cancel(uint handle)=>SteamUser.CancelAuthTicket(new HAuthTicket{m_HAuthTicket=handle});
        public void Dispose(){
            void Release(RoomTicketSink sink){
                if(sink==null)return;
                sink.Events=null;
                try{if(CallbackDispatcher.IsInitialized)CallbackDispatcher.Unregister(sink);}catch(Exception e){Entry.Warn(Loc.T("释放 Steam 回调","Release Steam callback"),e);}
            }
            Release(issued);Release(checkedPeer);issued=checkedPeer=null;events.Clear();inspect=0;
        }
    }
}
