using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("桃源同游开关")]
[assembly: AssemblyProduct("桃源同游 · 直接解压版")]
[assembly: AssemblyDescription("退出游戏后在同游档和原单机档之间切换")]
[assembly: AssemblyVersion("0.7.3.2")]
[assembly: AssemblyFileVersion("0.7.3.2")]

namespace TaoyuanDrop {
 internal static class Mode {
    const string Owner="TaoyuanTogether.SteamDrop/0.7.3.2";
    const string Loader="0F39399EBA05DEA9419781187AE2A6B0555AFCDF1859F1319B6213BE7729013B";
    const string Mod="408F2756DA061DD471802D8B0D326FCFB938488F4936E0314F862938AF570FBF";
    internal static string Root;
    internal static string Info=>Path.Combine(Root,"桃源同游");
    internal static string Saves=>Path.Combine(Root,"TaoyuanTogether_Data");
    static string On=>Path.Combine(Root,"winhttp.dll");
    static string Off=>Path.Combine(Info,"加载器已停用.off");
    static string Marker(string folder)=>Path.Combine(folder,"桃源同游","版本.txt");
    static bool Matching(string p){
        if(string.IsNullOrEmpty(p))return false;
        try{
            return File.Exists(Marker(p)) && new FileInfo(Marker(p)).Length<256 &&
              File.ReadAllText(Marker(p),Encoding.UTF8).Trim()==Owner &&
              File.Exists(Path.Combine(p,"-X-.exe")) && File.Exists(Path.Combine(p,"GameAssembly.dll"));
        }catch{return false;}
    }
    static IEnumerable<string> Libraries(){
        var paths=new List<string>();
        foreach(var kv in new[]{new[]{@"HKEY_CURRENT_USER\Software\Valve\Steam","SteamPath"},new[]{@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam","InstallPath"}}){
            try{
                var steam=Registry.GetValue(kv[0],kv[1],null) as string;
                if(!string.IsNullOrWhiteSpace(steam))paths.Add(steam.Replace('/','\\'));
            }catch{}
        }
        paths.Add(@"D:\STEAM");paths.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),"Steam"));
        foreach(var steam in paths.Distinct(StringComparer.OrdinalIgnoreCase)){
            if(!Path.IsPathRooted(steam)||steam.StartsWith(@"\\"))continue;
            yield return steam;
            var vdf=Path.Combine(steam,@"steamapps\libraryfolders.vdf");
            string[] lines;
            try{if(!File.Exists(vdf)||new FileInfo(vdf).Length>2000000)continue;lines=File.ReadAllLines(vdf);}catch{continue;}
            foreach(var s in lines){
                var m=Regex.Match(s,"^\\s*\"path\"\\s+\"([^\"]+)\"",RegexOptions.IgnoreCase);
                if(m.Success){
                    string path=m.Groups[1].Value.Replace(@"\\",@"\");
                    if(Path.IsPathRooted(path)&&!path.StartsWith(@"\\"))yield return path;
                }
            }
        }
    }
    internal static void Locate(){
        var here=new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
        if(Matching(here.FullName))Root=here.FullName;
        else if(here.Parent!=null && Matching(here.Parent.FullName))Root=here.Parent.FullName;
        else if(File.Exists(Path.Combine(here.FullName,"版本.txt")))throw new IOException("开关没有放在游戏里。请把压缩包中的所有文件解压到能看到 -X-.exe 的目录。");
        else{
            var candidates=Libraries().Select(s=>Path.Combine(s,@"steamapps\common\Halcyon Days at Taoyuan"))
             .Where(Matching).Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if(candidates.Count!=1)throw new IOException("没有找到唯一的直接解压版。请到游戏目录里的「桃源同游」文件夹双击开关。");
            Root=candidates[0];
        }
    }
    static void Regular(string path){
        if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)
            throw new IOException("开关不处理重定向目录。现有文件保持不变。");
    }
    static string Digest(string path){
        Regular(path);
        using(var sha=SHA256.Create())using(var fs=File.OpenRead(path))
            return BitConverter.ToString(sha.ComputeHash(fs)).Replace("-","");
    }
    static void Need(string relative,string expected){
        var path=Path.Combine(Root,relative);
        if(!File.Exists(path)||Digest(path)!=expected)throw new IOException("文件与这套同游包不一致，已停止操作。请检查 "+relative);
    }
    internal static bool Enabled(){
        if(string.IsNullOrEmpty(Root)||Root.StartsWith(@"\\")||!Matching(Root))
            throw new IOException("找不到已安装的桃源同游。请检查是否把文件放在 -X-.exe 旁边。");
        Regular(Root);Regular(Info);Regular(Marker(Root));
        bool on=File.Exists(On),off=File.Exists(Off);
        if(!on&&!off)throw new IOException("缺少加载器。请核对完整的解压包。");
        if(on&&Digest(On)!=Loader||off&&Digest(Off)!=Loader)
            throw new IOException("检测到其他版本的加载器，已停止操作。");
        return on;
    }
    internal static void Set(bool desired){
        using(var mutex=new Mutex(true,@"Local\TaoyuanTogetherMode_2678830",out bool acquired)){
            if(!acquired)throw new IOException("已有开关在操作，请稍后再试。");
            bool current=Enabled();if(current==desired)return;
            var procs=Process.GetProcessesByName("-X-");foreach(var p in procs)p.Dispose();
            if(procs.Length>0)throw new IOException("请先保存进度并完全退出《桃源村日志》，再点一次。");
            // Do not change the loader under another plugin or patcher.
            foreach(var dir in new[]{@"BepInEx\plugins",@"BepInEx\patchers"}){
                string path=Path.Combine(Root,dir);
                if(!Directory.Exists(path))continue;
                Regular(Path.Combine(Root,"BepInEx"));Regular(path);
                foreach(var file in Directory.EnumerateFileSystemEntries(path))
                    if(Directory.Exists(file)||file.EndsWith(".dll",StringComparison.OrdinalIgnoreCase) && !file.Equals(Path.Combine(Root,@"BepInEx\plugins\TaoyuanTogether.dll"),StringComparison.OrdinalIgnoreCase))
                        throw new IOException("发现额外的模组或补丁。为免影响它们，开关没有改动加载器。");
            }
            if(desired){
                foreach(var d in new[]{"BepInEx",@"BepInEx\plugins",@"BepInEx\core",@"BepInEx\unity-libs","dotnet"})Regular(Path.Combine(Root,d));
                Need(@"BepInEx\plugins\TaoyuanTogether.dll",Mod);
                Need(@"BepInEx\core\BepInEx.Unity.IL2CPP.dll","E46B8D51D34F09317897AD0797302055E193C5FDAD7DD2CAC8710C41C28A76B7");
                Need(@"BepInEx\unity-libs\2021.3.45.zip","3CFDE1613715C966CB8084087C37081ED5896871B39194D45A907A69DD7DA9E5");
                Need(@"dotnet\coreclr.dll","04377968C540F704AAE92ECB0EC9BBFD5FDDFE226DFCA30AA3EEB52006A44FD8");
                Need("doorstop_config.ini","7DAEBB02054747FAEE66C875A778E0E8D54DAD24DD460E1FB69AA31378D9EA8F");
                Need("GameAssembly.dll","690F13538891A1752B17A6DC5A456FBEC1DBE1773280D48908883649C3F41A6F");
                Need(@"-X-_Data\il2cpp_data\Metadata\global-metadata.dat","4A084862CF84E0B234B44F9F44CB0861DC722D550D1A57F58791FB3FB261FF8B");
                File.Move(Off,On);
            }else if(File.Exists(Off)){
                // Re-extraction may have left a second, byte-identical loader.
                // Both paths already passed the same fixed digest check.
                File.Replace(On,Off,null);
            }else File.Move(On,Off);
            if(Enabled()!=desired)throw new IOException("切换未完成，请先退出游戏再重试。");
        }
    }
 }

 internal sealed class Window:Form {
    static readonly Color Jade=Color.FromArgb(26,77,66), Paper=Color.FromArgb(252,248,235),
      Mint=Color.FromArgb(222,236,218), Gold=Color.FromArgb(247,206,125), Ink=Color.FromArgb(41,60,51), Clay=Color.FromArgb(154,64,42);
    static Font F(float size,bool bold=false)=>new Font("Microsoft YaHei UI",size,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel);
    readonly Label state,tip;
    readonly Button toggle,folder;
    bool on;
    Label L(Control parent,int x,int y,int w,int h,string text,float size,Color colour,bool bold=false){
        var v=new Label{Text=text,Font=F(size,bold),ForeColor=colour,BackColor=Color.Transparent,
            TextAlign=ContentAlignment.MiddleLeft,UseMnemonic=false,Bounds=new Rectangle(x,y,w,h)};
        parent.Controls.Add(v);return v;
    }
    Button B(int x,int width,string label,bool main,EventHandler run){
        var btn=new Button{Bounds=new Rectangle(x,256,width,47),Text=label,FlatStyle=FlatStyle.Flat,BackColor=main?Jade:Mint,
            ForeColor=main?Paper:Jade,Font=F(16,true),Cursor=Cursors.Hand};
        btn.FlatAppearance.BorderSize=0;btn.Click+=run;Controls.Add(btn);return btn;
    }
    void Status(bool changed=false){
        on=Mode.Enabled();
        state.Text=on?"当前模式    联机同游":"当前模式    原版单机";
        toggle.Text=on?"切回原版":"开启联机";toggle.BackColor=on?Clay:Jade;
        tip.ForeColor=Jade;tip.Text=changed?(on?"已开启同游。请在 Steam 点「开始游戏」，进游戏后按 F2。":"已切回原版。请在 Steam 点「开始游戏」，继续原单机档。"):
          (on?"要联机，直接从 Steam 启动游戏即可，无需再点开关。":"要玩原版，直接从 Steam 启动即可。要联机请点「开启联机」。");
        folder.Enabled=Directory.Exists(Mode.Saves);
    }
    void Error(Exception ex){tip.ForeColor=Clay;tip.Text=ex.Message;}
    internal Window(){
        Text="桃源同游开关";Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        AutoScaleMode=AutoScaleMode.None;MaximizeBox=false;StartPosition=FormStartPosition.CenterScreen;FormBorderStyle=FormBorderStyle.FixedSingle;
        ClientSize=new Size(576,327);Font=F(14);BackColor=Paper;
        var bar=new Panel{Bounds=new Rectangle(0,0,576,80),BackColor=Jade};Controls.Add(bar);
        L(bar,26,6,352,42,"桃源同游   /   模式切换",23,Paper,true);
        L(bar,27,42,394,28,"《桃源村日志》    Steam 直接解压版   0.7.3.2",14,Gold);
        state=L(this,26,94,530,38,"",21,Jade,true);
        L(this,27,134,528,26,"原版和同游各自保存。切换不会覆盖或合并两份进度。",15,Ink);
        var where=L(this,27,165,529,24,Mode.Root,13,Color.FromArgb(82,105,94));where.AutoEllipsis=true;
        tip=L(this,27,194,525,55,"",15,Jade);
        toggle=B(27,201,"",true,(s,e)=>{try{Mode.Set(!on);Status(true);}catch(Exception ex){Error(ex);}});
        folder=B(240,189,"打开同游存档",false,(s,e)=>{
            try{if(Directory.Exists(Mode.Saves))Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),"\""+Mode.Saves+"\""){UseShellExecute=true});}
            catch(Exception ex){Error(ex);}
        });
        var close=B(441,108,"关闭",false,(s,e)=>Close());CancelButton=close;AcceptButton=close;
        Status();Shown+=(s,e)=>close.Focus();
    }
 }
 internal static class Program {
    [STAThread]static int Main(string[] args){
        bool cli=args.Length==1 && (args[0]=="--status"||args[0]=="--off"||args[0]=="--on");
        try{
            Mode.Locate();
            if(cli){
                if(args[0]!="--status")Mode.Set(args[0]=="--on");
                using(var o=new StreamWriter(Console.OpenStandardOutput(),new UTF8Encoding(false)))o.WriteLine(Mode.Enabled()?"ON":"OFF");
                return 0;
            }
            Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
            using(var f=new Window()){
#if PREVIEW
                if(args.Length==1&&args[0]=="--preview"){
                    f.Opacity=0;f.ShowInTaskbar=false;f.StartPosition=FormStartPosition.Manual;f.Location=new Point(-20000,-20000);f.Show();Application.DoEvents();
                    using(var m=new Bitmap(f.Width,f.Height)){
                        f.DrawToBitmap(m,new Rectangle(0,0,m.Width,m.Height));
                        m.Save(Path.Combine(Mode.Info,Mode.Enabled()?"on.png":"off.png"),System.Drawing.Imaging.ImageFormat.Png);
                    }
                    return 0;
                }
#endif
                Application.Run(f);
            }
            return 0;
        }catch(Exception ex){
            if(cli){try{using(var o=new StreamWriter(Console.OpenStandardError(),new UTF8Encoding(false)))o.WriteLine(ex.Message);}catch{}}
            else MessageBox.Show(ex.Message,"桃源同游开关",MessageBoxButtons.OK,MessageBoxIcon.Information);
            return 1;
        }
    }
 }
}
