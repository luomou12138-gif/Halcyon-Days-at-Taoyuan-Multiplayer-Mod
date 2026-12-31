using Loc=TogetherNotice.LocalText;
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Collections.Generic;

namespace TaoyuanTogether
{
    internal static partial class Profiles
    {
        // Bind a pre-0.7 local identity to the first authorized Steam user. A different
        // account gets a different player ID, even on a shared Windows installation.
        static string Digest(ulong account,string scope)=>Hash("TY.2678830|"+scope+"|"+account.ToString("X16"));
        static string AccountRoot=>Path.Combine(Root,"Accounts");
        internal static void SelectIdentity(ulong account,bool establish){
            if(!SteamLicense.Individual(account))throw new InvalidDataException(Loc.T("未能确认 Steam 账号。","Unable to confirm your Steam account."));
            string first=Path.Combine(AccountRoot,"first.id"),accountKey=Digest(account,"local");
            if(establish&&!File.Exists(first))SafeWrite(first,accountKey);
            string player=File.Exists(first)&&File.ReadAllText(first).Trim()==accountKey
                ?Path.Combine(Root,"player.id"):Path.Combine(AccountRoot,accountKey+".id");
            if(!establish&&!File.Exists(player))throw new InvalidOperationException(Loc.T("请用这个 Steam 账号先联网做客一次。","Visit online once with this Steam account first."));
            localCode=ReadId(player).ToString("N");
        }

        // Do not let a different verified account inherit another guest's rights,
        // pending deliveries, relationship reservations or active market orders.
        internal static string BindGuest(ulong peer,string key){
            if(!SteamLicense.Individual(peer)||!Guid.TryParseExact(key,"N",out var g)||g==Guid.Empty||World==Guid.Empty)
                throw new InvalidDataException(Loc.T("访客标识无效。","Invalid guest ID."));
            string name=World.ToString("N");
            string path=Path.Combine(HostFolder,name+".guests.json");
            string stamp=Digest(peer,name);
            var list=File.Exists(path)?JsonSerializer.Deserialize<Dictionary<string,string>>(File.ReadAllText(path)):new();
            if(list==null||list.Count>50000)throw new InvalidDataException(Loc.T("无法核对访客记录。","Could not verify this guest record."));
            if(list.TryGetValue(stamp,out string known)){
                if(!Guid.TryParseExact(known,"N",out var parsed)||parsed==Guid.Empty)throw new InvalidDataException(Loc.T("访客标识损坏。","Damaged guest ID."));
                if(known!=key)throw new InvalidOperationException(Loc.T("该账号已有其他访客档，请迁移原来的同游数据后再加入。","This account has another guest save. Move your original mod data here first."));
                return known;
            }
            if(list.ContainsValue(key))throw new InvalidOperationException(Loc.T("原访客档属于其他 Steam 账号，请切回原账号。","This guest belongs to another Steam account. Switch back to it."));
            list.Add(stamp,key);SafeWrite(path,JsonSerializer.Serialize(list));return key;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct Blob {public int Size;public IntPtr Data;}
        [DllImport("crypt32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern bool CryptProtectData(ref Blob input,string description,IntPtr entropy,IntPtr reserved,IntPtr prompt,int flags,out Blob output);
        [DllImport("crypt32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern bool CryptUnprotectData(ref Blob input,IntPtr description,IntPtr entropy,IntPtr reserved,IntPtr prompt,int flags,out Blob output);
        [DllImport("kernel32.dll")]
        static extern IntPtr LocalFree(IntPtr ptr);
        // No ticket or raw ID goes into the receipt. DPAPI uses the current Windows
        // user, with CRYPTPROTECT_UI_FORBIDDEN. A moved profile can reverify online.
        static byte[] ProtectReceipt(byte[] source,bool protect){
            if(source.Length==0||source.Length>4096)throw new InvalidDataException();
            var input=new Blob{Size=source.Length,Data=Marshal.AllocHGlobal(source.Length)};
            Blob output=default;
            try{
                Marshal.Copy(source,0,input.Data,source.Length);
                bool ok=protect?CryptProtectData(ref input,"TY2678830",IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,1,out output)
                    :CryptUnprotectData(ref input,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,1,out output);
                if(!ok||output.Size<=0||output.Size>4096)throw new InvalidDataException(Loc.T("当前系统无法验证离线凭据。","This system cannot verify offline access."));
                var data=new byte[output.Size];Marshal.Copy(output.Data,data,0,data.Length);return data;
            }finally{Marshal.FreeHGlobal(input.Data);if(output.Data!=IntPtr.Zero)LocalFree(output.Data);}
        }
        static string Receipt(ulong account,Guid farm)=>Digest(account,farm.ToString("N")+"|"+LocalKey());
        internal static void RememberVisit(ulong account){
            if(!Entered||!InVisit||Traveler.Mirroring||World==Guid.Empty||!SteamLicense.Individual(account))return;
            try{
                var receipt=ProtectReceipt(Encoding.UTF8.GetBytes(Receipt(account,World)),true);
                SafeWrite(Path.Combine(VisitorFolder,"verified.bin"),Convert.ToBase64String(receipt));
            }catch(Exception e){Entry.Warn(Loc.T("未能保存离线凭据","Could not save offline access"),e);Session.I.Note(Loc.T("本次可在线游玩，但离线凭据未能保存。","Online play is available, but offline access could not be saved."),7);}
        }
        internal static bool HasReceipt(string folder,Guid world,ulong user){
            try{
                var file=Path.Combine(folder,"verified.bin");
                if(!File.Exists(file)||new FileInfo(file).Length>8192)return false;
                byte[] stored=Convert.FromBase64String(File.ReadAllText(file));
                return Encoding.UTF8.GetString(ProtectReceipt(stored,false))==Receipt(user,world);
            }catch{return false;}
        }
    }
}
