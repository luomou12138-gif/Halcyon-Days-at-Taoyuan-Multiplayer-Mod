using Loc=TogetherNotice.LocalText;
using System;
using TogetherNotice;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using Microsoft.Win32;

namespace TaoyuanLauncher
{
    // The resource files.txt contains only file names, lengths and SHA-256 digests.
    // No game files, generated game interfaces, account information or saves are embedded.
    internal static partial class Installer
    {
        const string FolderName="Halcyon Days at Taoyuan";
        const string Signature="TaoyuanTogether.PrivateRuntime/1";
        internal const string Version="0.7.3.2";
        internal const string Plugin="BepInEx\\plugins\\TaoyuanTogether.dll";
        internal const string Data="TaoyuanTogether_Data";
        internal static readonly string Base=AppDomain.CurrentDomain.BaseDirectory;
        static readonly Encoding Plain=new UTF8Encoding(false);
        static readonly StringComparison CI=StringComparison.OrdinalIgnoreCase;
        static string Join(string p,string f)=>Path.Combine(p,f);
        static string Full(string p)=>Path.GetFullPath(p).TrimEnd('\\','/');
        static string[] Manifest=>ReadText("game-files").Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries);
        internal static string Target {
            get {
                string root=Base;
                string overrideFile=Join(Base,"同游位置.txt");
                if(File.Exists(overrideFile)){
                    var entry=File.ReadAllText(overrideFile,Encoding.UTF8).Trim();
                    if(entry.Length>0) root=Full(Join(Base,entry));
                }
                string path=Full(Join(root,"TYCoopRuntime"));
                if(path.StartsWith(@"\\",CI)||path.Length>125)throw new IOException(Loc.T("请将启动器放到较短的本地路径，例如 D:\\桃源同游。","Use a short local folder such as D:\\Taoyuan."));
                return path;
            }
        }
        internal static bool IsGame(string dir)=>!string.IsNullOrWhiteSpace(dir)&&File.Exists(Join(dir,"-X-.exe"))&&File.Exists(Join(dir,"GameAssembly.dll"))&&Directory.Exists(Join(dir,"-X-_Data"));
        static IEnumerable<string> Libraries(){
            var roots=new List<string>();
            try{
                foreach(var key in new[]{@"HKEY_CURRENT_USER\Software\Valve\Steam",@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam"}){
                    var dir=Registry.GetValue(key,key.Contains("CURRENT_USER")?"SteamPath":"InstallPath",null) as string;
                    if(!string.IsNullOrWhiteSpace(dir))roots.Add(dir.Replace('/','\\'));
                }
            }catch{}
            roots.AddRange(new[]{@"D:\STEAM",Join(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),"Steam")});
            foreach(var root in roots.Distinct(StringComparer.OrdinalIgnoreCase)){
                yield return root;
                string path=Join(root,@"steamapps\libraryfolders.vdf");
                string[] rows;
                try{if(!File.Exists(path)||new FileInfo(path).Length>2_000_000)continue; rows=File.ReadAllLines(path);}
                catch{continue;}
                foreach(var row in rows){
                    var m=Regex.Match(row,"^\\s*\"path\"\\s*\"([^\"]+)\"",RegexOptions.IgnoreCase);
                    if(m.Success)yield return m.Groups[1].Value.Replace(@"\\",@"\");
                }
            }
        }
        internal static string Detect(){
            try{
                string record=Join(Target,".game-path");
                if(File.Exists(record)){
                    var p=File.ReadAllText(record,Encoding.UTF8).Trim();if(IsGame(p))return p;
                }
            }catch{}
            foreach(var root in Libraries()){
                try{
                    string p=Join(root,@"steamapps\common\"+FolderName);
                    if(IsGame(p))return Full(p);
                }catch{}
            }
            return "";
        }
        static void Regular(string p){
            if((File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0)
                throw new IOException(Loc.T("路径中包含重定向链接，请换用普通文件夹。位置为 ","Choose a folder without links. Check ")+p);
        }
        static string Inside(string root,string tail,bool create=false){
            if(string.IsNullOrWhiteSpace(tail)||tail.IndexOf(':')>=0||Path.IsPathRooted(tail))throw new IOException(Loc.T("无效文件路径。","Invalid path."));
            string file=Full(Join(root,tail));
            if(!file.StartsWith(root+"\\",CI))throw new IOException(Loc.T("文件超出运行目录。","File is outside the game copy."));
            string cur=root;
            foreach(var part in file.Substring(root.Length+1).Split('\\')){
                cur=Join(cur,part);
                if(Directory.Exists(cur)||File.Exists(cur))Regular(cur);
                else if(create&&!cur.Equals(file,CI))Directory.CreateDirectory(cur);
            }
            return file;
        }
        static Stream Resource(string key)=>Assembly.GetExecutingAssembly().GetManifestResourceStream(key)??throw new IOException(Loc.T("缺少启动资源 ","Missing launcher resource ")+key);
        static string ReadText(string key){using(var rd=new StreamReader(Resource(key),Encoding.UTF8,true))return rd.ReadToEnd();}
        internal static string Help=>ReadText("help");
        static string Hash(Stream input){
            using(var h=new SHA256CryptoServiceProvider())return BitConverter.ToString(h.ComputeHash(input)).Replace("-","");
        }
        static string Fingerprint(string path){using(var s=File.OpenRead(path))return Hash(s);}
        static string Fingerprint(byte[] data){using(var s=new MemoryStream(data,false))return Hash(s);}
        // Commit each new file only after the complete write succeeds. Existing save trees are never touched.
        static void Output(string path,Action<Stream> fill,string digest=null){
            string tmp=path+"."+Guid.NewGuid().ToString("N").Substring(0,8)+".tmp";
            try{
                using(var s=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536))fill(s);
                if(digest!=null&&Fingerprint(tmp)!=digest)throw new IOException(Loc.T("复制验证失败，请在 Steam 验证游戏文件。文件 ","Copy check failed. Verify game files in Steam. File ")+Path.GetFileName(path));
                if(File.Exists(path))File.Replace(tmp,path,null);else File.Move(tmp,path);
            }finally{if(File.Exists(tmp))File.Delete(tmp);}
        }
        static void Bytes(string root,string name,byte[] data){
            string path=Inside(root,name,true);
            if(File.Exists(path)&&new FileInfo(path).Length==data.Length&&Fingerprint(path)==Fingerprint(data))return;
            Output(path,s=>s.Write(data,0,data.Length));
        }
        static void Text(string root,string name,string value)=>Bytes(root,name,Plain.GetBytes(value));
        static void FromResource(string target,string file,string name){
            using(var s=Resource(name))using(var b=new MemoryStream()){s.CopyTo(b);Bytes(target,file,b.ToArray());}
        }
        internal static bool Running(string name){
            var all=Process.GetProcessesByName(name);
            foreach(var p in all)p.Dispose();
            return all.Length>0;
        }
        const string SteamModule=@"-X-_Data\Plugins\x86_64\steam_api64.dll";
        internal static void CheckSteamSource(string source){
            if(!IsGame(source))return;
            string root=Full(source);Regular(root);
            string module=Inside(root,SteamModule);
            var row=Array.Find(Manifest,s=>s.StartsWith(SteamModule+"|",CI));
            if(row==null)throw new IOException(Loc.T("安装清单不完整。","The installation manifest is incomplete."));
            string[] fields=row.Split('|');
            if(!File.Exists(module)||new FileInfo(module).Length!=long.Parse(fields[1])||Fingerprint(module)!=fields[2])
                throw new LicenseFailure(Cause.Files);
        }
        internal static void Prepare(string source,Action<int,string> progress,bool fullCheck=false){
            string dst=Target;
            if(!IsGame(source))throw new IOException(Loc.T("请选择 Steam 库中有 -X-.exe 的游戏根目录。","Choose the Steam game folder containing -X-.exe."));
            source=Full(source);
            if((source+"\\").StartsWith(dst+"\\",CI)||(dst+"\\").StartsWith(source+"\\",CI)||(Full(Base)+"\\").StartsWith(source+"\\",CI))
                throw new IOException(Loc.T("请把启动器放在游戏目录之外。","Keep this launcher outside the Steam game folder."));
            if(source.StartsWith(@"\\",CI))throw new IOException(Loc.T("请选择本地安装的游戏。","Select a locally installed copy of the game."));
            if(Running("-X-"))throw new IOException(Loc.T("请先保存并退出正在运行的《桃源村日志》。","Save and close Halcyon Days at Taoyuan first."));
            CheckSteamSource(source);
            progress(1,Loc.T("核对游戏版本和文件","Checking game version and files"));
            string[] rows=Manifest;
            long total=0,needed=0;
            string marker=Join(dst,".ty-owned");
            if(Directory.Exists(dst)){
                Regular(dst);
                if(Directory.EnumerateFileSystemEntries(dst).Any()&&(!File.Exists(marker)||File.ReadAllText(marker).Trim()!=Signature))
                    throw new IOException(Loc.T("已有同名文件夹，无法确认是否属于同游。请将启动器移到单独的文件夹。","This folder is already in use. Move the launcher to its own folder."));
            }
            var changes=new List<Tuple<string,long,string>>();
            int n=0;
            foreach(var row in rows){
                var a=row.Split('|');
                long length=long.Parse(a[1]);string name=a[0];
                string orig=Inside(source,name);
                bool sensitive=name.EndsWith(".exe",CI)||name.EndsWith(".dll",CI)||name.EndsWith(".dat",CI)||name.EndsWith("globalgamemanagers",CI)||name.EndsWith(".info",CI);
                if(!File.Exists(orig)||new FileInfo(orig).Length!=length||((fullCheck||sensitive)&&Fingerprint(orig)!=a[2]))
                    throw new LicenseFailure(name.Equals(SteamModule,CI)?Cause.Files:Cause.Version);
                string dest=Inside(dst,name);
                total+=length;
                if(!File.Exists(dest)||new FileInfo(dest).Length!=length||((sensitive||fullCheck)&&Fingerprint(dest)!=a[2])){
                    changes.Add(Tuple.Create(name,length,a[2]));needed+=length;
                }
                if(++n%16==0)progress(1+12*n/rows.Length,Loc.T("核对游戏版本和文件","Checking game version and files"));
            }
            if(rows.Length!=162||total<1_500_000_000)throw new IOException(Loc.T("版本清单损坏。","The version manifest is damaged."));
            if(new DriveInfo(Path.GetPathRoot(dst)).AvailableFreeSpace<needed+400_000_000L)
                throw new IOException(Loc.T("空间不足。首次安装建议预留 2.5 GB。","Not enough space. Allow 2.5 GB for the first launch."));
            Directory.CreateDirectory(dst);Regular(dst);
            Text(dst,".ty-owned",Signature);
            long copied=0;
            foreach(var t in changes){
                string from=Inside(source,t.Item1);
                string to=Inside(dst,t.Item1,true);
                Output(to,s=>{using(var original=File.OpenRead(from))original.CopyTo(s);},t.Item3);
                copied+=t.Item2;
                progress(14+(int)(55L*copied/Math.Max(1,needed)),Loc.T("正在准备联机专用副本","Preparing a separate game copy"));
            }
            progress(70,Loc.T("部署加载器与运行库","Setting up the loader and libraries"));
            using(var raw=Resource("bep"))using(var zip=new ZipArchive(raw,ZipArchiveMode.Read)){
                int i=0;
                foreach(var e in zip.Entries){
                    if(e.Name.Length==0)continue;
                    using(var buf=new MemoryStream()){
                        using(var data=e.Open())data.CopyTo(buf);
                        Bytes(dst,e.FullName,buf.ToArray());
                    }
                    if(++i%20==0)progress(70+22*i/zip.Entries.Count,Loc.T("检查联机运行库","Checking multiplayer files"));
                }
            }
            progress(94,Loc.T("安装桃源同游","Installing Taoyuan Together"));
            FromResource(dst,@"BepInEx\unity-libs\2021.3.45.zip","unity-base");
            Text(dst,@"BepInEx\config\BepInEx.cfg","[IL2CPP]\r\nUnityBaseLibrariesSource = 2021.3.45.zip\r\n[Logging.Console]\r\nEnabled = false\r\n[Logging.Disk]\r\nWriteUnityLog = false\r\nAppendLog = false\r\n");
            FromResource(dst,Plugin,"plugin");
            Text(dst,"steam_appid.txt","2678830");
            Text(dst,".game-path",source);
            Text(dst,".ty-version",Version);
            progress(100,Loc.T("已就绪。进入游戏后按 F2 打开同游。","Ready. Press F2 in the game to open multiplayer."));
        }
        internal static Process Play(){
            if(!Running("steam"))throw new LicenseFailure(Cause.Steam);
            if(Running("-X-"))throw new IOException(Loc.T("游戏已在运行，请退出后再启动。","The game is running. Close it first."));
            var spec=new ProcessStartInfo(Join(Target,"-X-.exe"),"-logFile \"TyPlayer.log\""){
                WorkingDirectory=Target,UseShellExecute=false
            };
            spec.EnvironmentVariables["TY_TOGETHER_UI"]=Loc.English?"en":"zh";
            return Process.Start(spec);
        }
    }
}
