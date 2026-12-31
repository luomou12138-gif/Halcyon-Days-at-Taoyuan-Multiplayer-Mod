using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Diagnostics;
using Loc=TogetherNotice.LocalText;

namespace TaoyuanLauncher
{
    internal static partial class Installer
    {
        internal const string ChestFolder="TaoyuanChestGuard";
        const string ChestId="TaoyuanTogether.ChestOnly/1";
        const string DoorHash="0F39399EBA05DEA9419781187AE2A6B0555AFCDF1859F1319B6213BE7729013B";
        const string Ini="doorstop_config.ini",Door="winhttp.dll";
        const string Plug=@"BepInEx\plugins\TaoyuanChestGuard.dll";
        const string Pointer=@"BepInEx\plugins\TaoyuanChestGuard.data";
        const string Tag=".ty-chest";
        const string KeyPref=".ty-chest-opt-out";
        internal static string ChestDesc=>Loc.T(
            "访客箱有自己的编号。保护组件只阻止收回或移动已绑定的访客箱，普通木箱照常使用。读取旧版同游角色时，组件会在内存中补齐缺少的农具架资料，正常保存后生效。\n\n安装会在 Steam 游戏目录新增加载器和保护组件。以后从 Steam 正常启动即可，首次加载可能稍慢。它不会开房，也不会改写存档。\n\n要安装吗？选「否」可跳过，以后可在「箱子保护」中更改。",
            "This protects only a linked guest chest with its own serial number. Other chests can still be moved or removed. For older linked characters, the guard restores missing rack data in memory until your next normal save.\n\nSetup adds a loader and the guard to the Steam game folder. Play normally from Steam after setup. The first launch may take longer. The guard never opens a room or writes a save.\n\nInstall now? Choose No to skip. You can change this under Chest guard.");
        internal static bool Declined {
            get{return File.Exists(Inside(Full(Base),KeyPref));}
            set{
                string name=Inside(Full(Base),KeyPref);
                if(value){
                    if(!File.Exists(name))Text(Full(Base),KeyPref,ChestId);
                }else if(File.Exists(name)&&File.ReadAllText(name)==ChestId)File.Delete(name);
            }
        }
        static IOException Occupied()=>new IOException(Loc.T("检测到已有模组、同名文件或文件被改动。未覆盖现有文件。","An existing mod or a changed file was found. No files were overwritten."));
        static byte[] BootFile(){
            using(var source=Resource("bep"))using(var zip=new ZipArchive(source,ZipArchiveMode.Read))
            using(var reader=new StreamReader(zip.GetEntry(Ini).Open())){
                var txt=reader.ReadToEnd().Replace(@"target_assembly = BepInEx\",@"target_assembly = TaoyuanChestGuard\BepInEx\")
                      .Replace(@"coreclr_path = dotnet\",@"coreclr_path = TaoyuanChestGuard\dotnet\")
                      .Replace("corlib_dir = dotnet",@"corlib_dir = TaoyuanChestGuard\dotnet");
                if(!txt.Contains(@"target_assembly = TaoyuanChestGuard\BepInEx\")||
                   !txt.Contains(@"coreclr_path = TaoyuanChestGuard\dotnet\")||
                   !txt.Contains(@"corlib_dir = TaoyuanChestGuard\dotnet"))throw Occupied();
                return Plain.GetBytes(txt);
            }
        }
        static void CheckIdle(string game){
            foreach(var p in Process.GetProcessesByName("-X-"))using(p){
                try{if(p.HasExited||!Full(p.MainModule.FileName).Equals(Inside(game,"-X-.exe"),CI))continue;}
                catch(Exception){}
                throw new IOException(Loc.T("请先退出游戏。","Please close the game first."));
            }
        }
        static string SteamRoot(string path){
            if(string.IsNullOrWhiteSpace(path)||!IsGame(path))throw new IOException(Loc.T("请先选择 Steam 游戏目录。","Select the Steam game folder first."));
            string source=Full(path);
            if(source.StartsWith(@"\\",CI)||File.Exists(Join(source,".ty-owned"))||source.Equals(Target,CI)||
               (Full(Base)+"\\").StartsWith(source+"\\",CI))throw Occupied();
            Regular(source);
            return source;
        }
        internal static bool HasGuard(string path){
            string src=SteamRoot(path);
            string root=Inside(src,ChestFolder);
            string dll=Inside(src,Door),ini=Inside(src,Ini);
            if(!Directory.Exists(root)){
                if(File.Exists(root)||File.Exists(dll)||File.Exists(ini)||Directory.Exists(dll)||Directory.Exists(ini)||
                    Directory.Exists(Join(src,"BepInEx"))||File.Exists(Join(src,"doorstop_config_mono.ini")))throw Occupied();
                return false;
            }
            string sig=Inside(root,Tag);
            if(!File.Exists(sig)||File.ReadAllText(sig)!=ChestId)throw Occupied();
            if(!File.Exists(dll)&&!File.Exists(ini))return false;
            if(!File.Exists(dll)||!File.Exists(ini)||Fingerprint(dll)!=DoorHash||Fingerprint(ini)!=Fingerprint(BootFile()))throw Occupied();
            return true;
        }
        // The original executable, Unity libraries, Steam launch options and all
        // saves are outside the write set. Publish the loader only as the last step.
        internal static void InstallGuard(string path){
            string src=SteamRoot(path);CheckIdle(src);CheckSteamSource(src);
            if(!File.Exists(Inside(Target,".ty-owned"))||File.ReadAllText(Inside(Target,".ty-owned"))!=Signature)throw Occupied();
            foreach(string n in new[]{"-X-.exe","GameAssembly.dll",@"-X-_Data\il2cpp_data\Metadata\global-metadata.dat"}){
                string row=Array.Find(Manifest,v=>v.StartsWith(n+"|",CI));
                if(row==null||Fingerprint(Inside(src,n))!=row.Split('|')[2])throw Occupied();
            }
            bool active=HasGuard(src);
            string root=Inside(src,ChestFolder);
            if(!active){
                if(!Directory.Exists(root)){
                    Directory.CreateDirectory(root);
                    Text(root,Tag,ChestId);
                }
                using(var raw=Resource("bep"))using(var zip=new ZipArchive(raw,ZipArchiveMode.Read)){
                    foreach(var e in zip.Entries){
                        if(e.Name.Length==0||!(e.FullName.StartsWith("dotnet/",CI)||e.FullName.StartsWith("BepInEx/",CI)))continue;
                        string f=Inside(root,e.FullName.Replace('/','\\'),true);
                        using(var part=e.Open())Output(f,t=>part.CopyTo(t));
                    }
                    using(var part=zip.GetEntry(Door).Open())Output(Inside(root,"loader.stage"),t=>part.CopyTo(t),DoorHash);
                }
                FromResource(root,@"BepInEx\unity-libs\2021.3.45.zip","unity-base");
                Text(root,@"BepInEx\config\BepInEx.cfg","[IL2CPP]\r\nUnityBaseLibrariesSource = 2021.3.45.zip\r\n[Logging.Console]\r\nEnabled = false\r\n[Logging.Disk]\r\nWriteUnityLog = false\r\nAppendLog = false\r\n");
                Bytes(root,"config.stage",BootFile());
            }
            FromResource(root,Plug,"guard");
            Text(root,Pointer,Inside(Target,Data));
            if(active)return;
            string ini=Inside(src,Ini);
            CheckIdle(src);
            File.Move(Inside(root,"config.stage"),ini);
            try{File.Move(Inside(root,"loader.stage"),Inside(src,Door));}
            catch{
                if(File.Exists(ini)&&Fingerprint(ini)==Fingerprint(BootFile()))File.Move(ini,Inside(root,"config.stage"));
                throw;
            }
        }
        internal static bool RemoveGuard(string path){
            string src=SteamRoot(path);CheckIdle(src);
            if(!HasGuard(src))return false;
            string root=Inside(src,ChestFolder),loader=Inside(src,Door);
            string ini=Inside(src,Ini),stopped=Inside(root,"loader.stage");
            File.Move(loader,stopped);
            try{File.Move(ini,Inside(root,"config.stage"));}
            catch{File.Move(stopped,loader);throw;}
            // Archive only our own directory. Leave it inert if the two roots use
            // different volumes. Never recursively erase files from a game folder.
            var dest=Inside(Target,"GuardArchive-"+Guid.NewGuid().ToString("N").Substring(0,10));
            try{
                if(Directory.Exists(Target)&&SameDisk(root,dest)&&File.Exists(Inside(Target,".ty-owned"))){
                    Directory.Move(root,dest);return true;
                }
            }catch(IOException){}catch(UnauthorizedAccessException){}
            return false;
        }
        static bool SameDisk(string a,string b)=>Path.GetPathRoot(a).Equals(Path.GetPathRoot(b),CI);
    }
}
