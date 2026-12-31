using Loc=TogetherNotice.LocalText;
using System;
using System.Runtime.InteropServices;
using System.IO;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Linq;
using BepInEx;

namespace TaoyuanTogether
{
    // Steamworks SDK 1.61, flat C interface shipped by the game. No second SteamAPI_Init or Shutdown.
    internal sealed class SteamWire:Wire
    {
        const int VirtualPort=427;
        const string Lib="TY_SteamAPI64";
        const CallingConvention CC=CallingConvention.Cdecl;
        [StructLayout(LayoutKind.Sequential, Size=136)]
        struct Identity { public int Type,Length; public ulong SteamID; }
        [StructLayout(LayoutKind.Sequential)]
        struct Option { public int Value,DataType;public IntPtr Pointer; }
        // Only the fixed-size prefix is read. Space for the full SteamNetConnectionInfo_t including reserved data.
        [StructLayout(LayoutKind.Explicit, Size=2048)]
        struct Info
        {
            [FieldOffset(0)] public Identity Remote;
            [FieldOffset(144)] public uint Listen;
            [FieldOffset(176)] public int State;
            [FieldOffset(180)] public int Reason;
        }
        [UnmanagedFunctionPointer(CC)]delegate void StateCallback(IntPtr change);
        [DllImport(Lib, CallingConvention=CC)]static extern IntPtr SteamAPI_SteamNetworkingSockets_SteamAPI_v012();
        [DllImport(Lib, CallingConvention=CC)]static extern IntPtr SteamAPI_SteamNetworkingUtils_SteamAPI_v004();
        [DllImport(Lib, CallingConvention=CC)]static extern void SteamAPI_ISteamNetworkingUtils_InitRelayNetworkAccess(IntPtr util);
        [DllImport(Lib, CallingConvention=CC)]static extern void SteamAPI_SteamNetworkingIdentity_SetSteamID64(ref Identity identity,ulong id);
        [DllImport(Lib, CallingConvention=CC)]static extern uint SteamAPI_ISteamNetworkingSockets_CreateListenSocketP2P(IntPtr s,int port,int n,ref Option options);
        [DllImport(Lib, CallingConvention=CC)]static extern uint SteamAPI_ISteamNetworkingSockets_ConnectP2P(IntPtr s,ref Identity identity,int port,int n,ref Option options);
        [DllImport(Lib, CallingConvention=CC)]static extern int SteamAPI_ISteamNetworkingSockets_AcceptConnection(IntPtr s,uint conn);
        [DllImport(Lib, CallingConvention=CC)]static extern byte SteamAPI_ISteamNetworkingSockets_CloseConnection(IntPtr s,uint conn,int reason,IntPtr debug,byte linger);
        [DllImport(Lib, CallingConvention=CC)]static extern byte SteamAPI_ISteamNetworkingSockets_CloseListenSocket(IntPtr s,uint socket);
        [DllImport(Lib, CallingConvention=CC)]static extern int SteamAPI_ISteamNetworkingSockets_SendMessageToConnection(IntPtr s,uint conn,byte[] data,uint size,int flags,IntPtr messageNumber);
        [DllImport(Lib, CallingConvention=CC)]static extern int SteamAPI_ISteamNetworkingSockets_ReceiveMessagesOnConnection(IntPtr s,uint conn,[Out]IntPtr[] messages,int count);
        [DllImport(Lib, CallingConvention=CC)]static extern byte SteamAPI_ISteamNetworkingSockets_GetConnectionInfo(IntPtr s,uint conn,out Info info);
        [DllImport(Lib, CallingConvention=CC)]static extern void SteamAPI_ISteamNetworkingSockets_RunCallbacks(IntPtr s);
        [DllImport(Lib, CallingConvention=CC)]static extern void SteamAPI_SteamNetworkingMessage_t_Release(IntPtr msg);

        static readonly ConcurrentQueue<uint> notifications=new();
        static readonly StateCallback callback=ptr=>{
            if(ptr!=IntPtr.Zero && notifications.Count<256)notifications.Enqueue(unchecked((uint)Marshal.ReadInt32(ptr)));
        };
        static readonly Dictionary<uint,SteamWire> listeners=new();
        static readonly Dictionary<uint,SteamWire> connections=new();
        readonly Dictionary<uint,Peer> peers=new();
        readonly IntPtr[] buffer=new IntPtr[32];
        readonly Peer[] dispatching=new Peer[MaxLinks];
        IntPtr socket;
        uint listener;
        bool disposed;
        double nextCheck;
        internal int Accepted,Events;
        static SteamWire()
        {
            NativeLibrary.SetDllImportResolver(typeof(SteamWire).Assembly,(name,asm,path)=>{
                if(name!=Lib)return IntPtr.Zero;
                return NativeLibrary.Load(Path.Combine(Paths.GameRootPath,"-X-_Data","Plugins","x86_64","steam_api64.dll"));
            });
        }
        public static ulong User
        {
            get {
                if(!SteamManager.IsInitialized || !Steamworks.SteamUser.BLoggedOn())return 0;
                return Steamworks.SteamUser.GetSteamID().m_SteamID;
            }
        }
        public SteamWire(Invitation dest=null)
        {
            ulong me=User;
            if(me==0)throw new InvalidOperationException(Loc.T("请用已联网的 Steam 账号启动游戏。","Launch the game with Steam online."));
            socket=SteamAPI_SteamNetworkingSockets_SteamAPI_v012();
            var utils=SteamAPI_SteamNetworkingUtils_SteamAPI_v004();
            if(socket==IntPtr.Zero || utils==IntPtr.Zero)throw new InvalidOperationException(Loc.T("此 Steam 客户端的网络接口不可用。","Steam networking is unavailable."));
            SteamAPI_ISteamNetworkingUtils_InitRelayNetworkAccess(utils);
            // Per-listener / per-connection callback. Leave global Steamworks callbacks alone.
            var opt=new Option{Value=201,DataType=5,Pointer=Marshal.GetFunctionPointerForDelegate(callback)};
            Host=dest==null;
            if(Host){
                Invite=new Invitation(me,null,null);
                listener=SteamAPI_ISteamNetworkingSockets_CreateListenSocketP2P(socket,VirtualPort,1,ref opt);
                if(listener==0)throw new InvalidOperationException(Loc.T("Steam 建房失败，请重启 Steam 或用直连。","Steam hosting failed. Restart Steam or use Direct."));
                listeners[listener]=this;
            }else{
                Invite=dest;
                Identity id=default;
                SteamAPI_SteamNetworkingIdentity_SetSteamID64(ref id,dest.Steam);
                var conn=SteamAPI_ISteamNetworkingSockets_ConnectP2P(socket,ref id,VirtualPort,1,ref opt);
                if(conn==0)throw new InvalidOperationException(Loc.T("Steam 连接失败，请确认房间仍然开放。","Steam connection failed. Check the room is open."));
                Connect(conn);
            }
        }
        sealed class Peer:Link
        {
            public readonly SteamWire Owner;
            public readonly uint Id;
            public bool Ready,Ended;
            public Peer(SteamWire owner,uint conn){ Owner=owner;Id=conn; }
            public override bool Active=>!Ended && !Owner.disposed;
            public override bool Send(byte[] data,bool reliable)
            {
                if(!Active || data.Length==0 || data.Length>MaxPacket)return false;
                int result=SteamAPI_ISteamNetworkingSockets_SendMessageToConnection(Owner.socket,Id,data,(uint)data.Length,reliable?8:1,IntPtr.Zero);
                if(result!=1 && reliable){ Fault=Loc.T("Steam 发送失败 (","Steam send failed (")+result+")";Close();return false;}
                return result==1;
            }
            public override void Close()
            {
                if(Ended)return;
                Ended=true;
                SteamAPI_ISteamNetworkingSockets_CloseConnection(Owner.socket,Id,1000,IntPtr.Zero,1);
            }
        }
        void Connect(uint conn)
        {
            connections[conn]=this;
            peers[conn]=new Peer(this,conn);
        }
        static void Dispatch(IntPtr api,uint conn)
        {
            connections.TryGetValue(conn,out var owner);
            if(SteamAPI_ISteamNetworkingSockets_GetConnectionInfo(api,conn,out var info)==0){
                if(owner!=null && owner.peers.TryGetValue(conn,out var gone))gone.Ended=true;
                return;
            }
            if(owner==null)
            {
                if(!listeners.TryGetValue(info.Listen,out owner) || owner.disposed)return;
                if(info.State!=1 || owner.peers.Count>=MaxLinks || info.Remote.Type!=16 ||
                    SteamAPI_ISteamNetworkingSockets_AcceptConnection(api,conn)!=1)
                {
                    SteamAPI_ISteamNetworkingSockets_CloseConnection(api,conn,1001,IntPtr.Zero,0);
                    return;
                }
                owner.Accepted++;
                owner.Connect(conn);
            }
            owner.Events++;
            if(!owner.peers.TryGetValue(conn,out var p)||p.Ended)return;
            if(info.State==3 && !p.Ready)
            {
                if(info.Remote.Type!=16 || (!owner.Host && info.Remote.SteamID!=owner.Invite.Steam)){p.Close();return;}
                p.PeerId=info.Remote.SteamID;p.Ready=true;
                owner.Opened?.Invoke(p);
            }
            else if(info.State<=0 || info.State>=4)
            {
                p.Fault=Loc.T("Steam 连接已结束 (","Steam connection ended (")+info.Reason+")";
                p.Close();
            }
        }
        public override void Poll()
        {
            if(disposed)return;
            if(!SteamManager.IsInitialized){Error=Loc.T("Steam 已断开。","Steam disconnected.");return;}
            SteamAPI_ISteamNetworkingSockets_RunCallbacks(socket);
            for(int i=0;i<128 && notifications.TryDequeue(out var id);i++)Dispatch(socket,id);
            double t=Session.Now;
            bool inspect=t>nextCheck;
            if(inspect)nextCheck=t+0.75;
            int total=peers.Count;
            if(total==0)return;
            peers.Values.CopyTo(dispatching,0);
            for(int j=0;j<total;j++){
                var p=dispatching[j];dispatching[j]=null;
                if(disposed)break;
                if(inspect && !p.Ended)Dispatch(socket,p.Id);
                if(p.Ready && p.Active)Read(p);
                if(p.Ended && peers.Remove(p.Id)){
                    connections.Remove(p.Id);
                    if(!p.Ready && !Host)Error=p.Fault??Loc.T("Steam 未能连接到房主。","Steam could not reach the host.");
                    Closed?.Invoke(p);
                }
            }
        }
        void Read(Peer p)
        {
            int count=SteamAPI_ISteamNetworkingSockets_ReceiveMessagesOnConnection(socket,p.Id,buffer,buffer.Length);
            if(count<0){p.Close();return;}
            try{
                for(int i=0;i<count && p.Active;i++){
                    var msg=buffer[i];
                    var ptr=Marshal.ReadIntPtr(msg);
                    int len=Marshal.ReadInt32(msg,IntPtr.Size);
                    if(len<=0 || len>MaxPacket || ptr==IntPtr.Zero){p.Close();break;}
                    byte[] bytes=new byte[len];
                    Marshal.Copy(ptr,bytes,0,len);
                    Packet?.Invoke(p,bytes);
                }
            }finally{
                for(int i=0;i<count;i++)SteamAPI_SteamNetworkingMessage_t_Release(buffer[i]);
            }
        }
        public override void Dispose()
        {
            if(disposed)return;
            disposed=true;
            bool online=SteamManager.IsInitialized;
            foreach(var p in peers.Values){if(online)p.Close();connections.Remove(p.Id);}
            peers.Clear();
            if(listener!=0){
                listeners.Remove(listener);
                if(online)SteamAPI_ISteamNetworkingSockets_CloseListenSocket(socket,listener);
            }
        }
    }
}
