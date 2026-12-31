using Loc=TogetherNotice.LocalText;
using System;
using TogetherNotice;
using System.IO;
using System.Text;
using System.Windows.Forms;
using System.Drawing;
using System.Linq;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Globalization;
[assembly:AssemblyTitle("Taoyuan Together")]
[assembly:AssemblyDescription("Multiplayer beta launcher for Halcyon Days at Taoyuan")]
[assembly:AssemblyProduct("Taoyuan Together")]
[assembly:AssemblyVersion("0.7.3.2")]
[assembly:AssemblyFileVersion("0.7.3.2")]

namespace TaoyuanLauncher
{
    internal static class Program
    {
        [STAThread]
        static int Main(string[] args){
            bool cli=args.Length>0&&(args[0]=="--prepare-only"||args[0]=="--verify");
            try{
                using(var gate=new Mutex(true,@"Local\TaoyuanTogetherLaunch_2678830",out bool found)){
                    if(!found)throw new IOException(Loc.T("已有同游启动器打开。","The launcher is already open."));
                    if(cli){
                        Installer.Prepare(args.Length>1?args[1]:Installer.Detect(),(n,s)=>{},args[0]=="--verify");
                        return 0;
                    }
                    Application.EnableVisualStyles();
                    Application.SetCompatibleTextRenderingDefault(false);
                    using(var win=new Launcher()){
#if PREVIEW
                        if(args.Length==1&&args[0]=="--preview"){
                            win.ShowInTaskbar=false;win.Opacity=0;
                            win.StartPosition=FormStartPosition.Manual;win.Location=new Point(-20000,-20000);
                            win.Show();Application.DoEvents();
                            using(var bmp=new Bitmap(win.Width,win.Height)){
                                win.DrawToBitmap(bmp,new Rectangle(0,0,win.Width,win.Height));
                                bmp.Save(Path.Combine(Installer.Base,"preview.png"),System.Drawing.Imaging.ImageFormat.Png);
                            }
                            return 0;
                        }
#endif
                        Application.Run(win);
                    }
                    return 0;
                }
            }catch(Exception e){
                if(!cli)MessageBox.Show(e.Message,Loc.T("桃源同游","Taoyuan Together"),MessageBoxButtons.OK,MessageBoxIcon.Warning);
                else {
                    try{using(var log=new StreamWriter(Console.OpenStandardError(),new UTF8Encoding(false)))log.WriteLine(e.Message);}catch{}
                }
                return 1;
            }
        }
    }

    internal sealed class Launcher:Form
    {
        static readonly Color Paper=Color.FromArgb(251,247,233),Jade=Color.FromArgb(26,79,69),Ink=Color.FromArgb(36,61,54),
            Light=Color.FromArgb(247,244,222),Mint=Color.FromArgb(223,235,217),Muted=Color.FromArgb(89,107,92),Clay=Color.FromArgb(151,64,44),
            Straw=Color.FromArgb(238,228,202),Gold=Color.FromArgb(255,208,135);
        readonly TextBox path;
        readonly Button start,browse,archives,guide,guard;
        readonly Label status;
        readonly Panel progress,track;
        bool busy;
        Font F(float size,bool bold=false)=>new Font("Microsoft YaHei UI",size,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel);
        Label Line(Control parent,int x,int y,int w,int h,string text,int size,Color c,bool bold=false){
            var l=new Label{Location=new Point(x,y),Size=new Size(w,h),Text=text,Font=F(size,bold),ForeColor=c,UseMnemonic=false,TextAlign=ContentAlignment.MiddleLeft,BackColor=Color.Transparent};
            parent.Controls.Add(l);return l;
        }
        Button Btn(int x,int y,int w,int h,string caption,bool primary,EventHandler callback){
            var bt=new Button{Bounds=new Rectangle(x,y,w,h),Text=caption,BackColor=primary?Jade:Mint,ForeColor=primary?Light:Jade,Font=F(primary?17:14,true),
                FlatStyle=FlatStyle.Flat,Cursor=Cursors.Hand,UseVisualStyleBackColor=false};
            bt.FlatAppearance.BorderSize=0;bt.FlatAppearance.MouseOverBackColor=primary?Color.FromArgb(36,97,82):Color.FromArgb(208,226,203);
            bt.Click+=callback;Controls.Add(bt);return bt;
        }
        static void MenuArt(object target,PaintEventArgs ev){
            var g=ev.Graphics;
            void Rect(Color c,int x,int y,int w,int h){using(var b=new SolidBrush(c))g.FillRectangle(b,x,y,w,h);}
            var pale=Color.FromArgb(77,132,110);
            var green=Color.FromArgb(57,109,90);
            var far=Color.FromArgb(41,94,80);
            var water=Color.FromArgb(126,168,140);
            var pink=Color.FromArgb(235,143,128);
            var petal=Color.FromArgb(255,199,167);
            Rect(Gold,507,21,28,36);Rect(Gold,503,25,36,28);Rect(Gold,499,31,44,16);
            Rect(Jade,488,42,35,3);Rect(Jade,510,49,44,3);
            Rect(pale,411,25,40,3);Rect(pale,425,22,15,3);Rect(pale,436,31,27,2);
            for(int x=310;x<640;x+=5){
                int ridge=(int)(89-Math.Max(0,43-Math.Abs(x-423)*.67)-Math.Max(0,56-Math.Abs(x-573)*.6));
                ridge=ridge/4*4;
                Rect(far,x,ridge,5,106-ridge);
                int hill=(int)(103-Math.Max(0,35-Math.Abs(x-488)*.57)-Math.Max(0,39-Math.Abs(x-639)*.56))/4*4;
                Rect(green,x,hill,5,107-hill);
            }
            Rect(pale,340,95,300,13);Rect(water,390,99,74,2);Rect(water,462,102,33,2);Rect(water,528,97,36,2);
            Rect(Jade,306,88,68,22);Rect(Jade,370,94,42,18);Rect(Jade,410,103,21,9);
            Rect(Jade,550,87,94,22);Rect(Jade,523,91,53,9);
            Rect(Straw,459,77,33,15);Rect(Jade,476,82,7,10);Rect(Clay,462,81,7,6);Rect(Jade,452,75,47,4);Rect(Jade,458,71,35,4);Rect(Jade,463,67,25,4);
            Rect(Jade,578,55,6,34);Rect(Jade,572,66,12,4);Rect(Jade,567,60,7,8);Rect(Jade,584,59,10,4);Rect(Jade,589,54,6,7);
            void Petals(int x,int y,int w){Rect(pink,x,y,w,14);Rect(pink,x+4,y-4,w-8,22);Rect(petal,x+4,y-4,w-9,5);Rect(petal,x,y,8,6);Rect(Gold,x+w-9,y+5,4,3);}
            Petals(552,43,25);Petals(572,31,26);Petals(580,43,32);Petals(565,42,26);Rect(petal,549,67,4,3);Rect(pink,603,74,4,3);Rect(petal,536,60,4,3);
        }
        public Launcher(){
            Text=Loc.T("桃源同游   ·   《桃源村日志》联机模组","Taoyuan Together   ·   Multiplayer for Halcyon Days at Taoyuan");
            Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            ClientSize=new Size(640,508);FormBorderStyle=FormBorderStyle.FixedSingle;BackColor=Paper;
            AutoScaleMode=AutoScaleMode.None;MaximizeBox=false;StartPosition=FormStartPosition.CenterScreen;
            DoubleBuffered=true;Font=F(14);
            var header=new Panel{Bounds=new Rectangle(0,0,648,108),BackColor=Jade};
            header.Paint+=MenuArt;Controls.Add(header);
            Line(header,29,16,311,47,Loc.T("桃 源 同 游","Taoyuan Together"),30,Light,true);
            Line(header,33,63,300,26,Loc.T("2 – 4 人  ·  Steam / 直连     测试版  ","2–4 players  ·  Steam / Direct  ·  Beta ")+Installer.Version,14,Gold);
            Line(this,29,120,416,30,Loc.T("游戏安装目录","Game folder"),15,Ink,true);
            Line(this,424,122,197,26,Loc.T("Steam 构建 25930170","Steam build 25930170"),14,Muted).TextAlign=ContentAlignment.MiddleRight;
            var input=new Panel{Bounds=new Rectangle(31,156,483,38),BackColor=Color.White};
            Controls.Add(input);
            path=new TextBox{Location=new Point(9,9),Width=466,Font=F(14),ForeColor=Ink,BorderStyle=BorderStyle.None,Text=Installer.Detect()};
            input.Controls.Add(path);path.Select(path.Text.Length,0);
            browse=Btn(524,156,88,38,Loc.T("浏览…","Browse…"),false,(o,e)=>Choose());
            Line(this,29,206,585,27,Loc.T("房主   读入存档，在农场按 F2 开房，复制房间码给朋友。","Host    Load a save. Press F2 on your farm and share the room code."),15,Jade,true);
            Line(this,29,235,585,27,Loc.T("访客   标题页按 F2，粘贴房间码。可新建角色或导入单机档。","Guest   F2 at the title. Paste a code and create or import a character."),15,Jade,true);
            Line(this,29,270,588,26,Loc.T("访客退房后可用 Steam 读取独立角色档。导入的源档不会被覆盖。","Play the new guest save in Steam. Your original import stays intact."),14,Muted);
            Line(this,29,294,422,25,Loc.T("请先登录 Steam，初次启动约需 2.5 GB 空间。","Sign in to Steam. Allow 2.5 GB for setup."),14,Muted);
            guard=Btn(462,291,149,32,Loc.T("箱子保护","Chest guard"),false,(o,e)=>ManageChest());
            track=new Panel{Bounds=new Rectangle(31,333,580,4),BackColor=Straw};Controls.Add(track);
            progress=new Panel{Bounds=new Rectangle(0,0,0,4),BackColor=Jade};track.Controls.Add(progress);
            status=Line(this,28,341,590,48,path.Text.Length==0?Loc.T("请选择包含 -X-.exe 的目录。","Choose the folder containing -X-.exe."):Loc.T("已找到游戏。可直接启动同游。","Game found. Ready to play."),14,Muted);
            start=Btn(31,395,302,45,Loc.T("启动同游","Play Together"),true,(o,e)=>Go());
            archives=Btn(344,395,141,45,Loc.T("打开同游目录","Open data"),false,(o,e)=>Folder());
            guide=Btn(496,395,115,45,Loc.T("联机说明","Guide"),false,(o,e)=>Manual());
            Controls.Add(new Panel{Bounds=new Rectangle(31,455,580,1),BackColor=Straw});
            Line(this,29,464,67,30,Loc.T("联系作者","Contact"),13,Muted,true);
            var mail=Line(this,97,463,218,32,Loc.Contact,14,Jade,true);
            mail.AccessibleName=Loc.T("反馈邮箱 ","Support email ")+Loc.Contact;
            var copy=Btn(317,463,85,32,Loc.T("复制邮箱","Copy"),false,(o,e)=>{
                var b=(Button)o;
                try{Clipboard.SetText(Loc.Contact);b.Text=Loc.T("已复制","Copied");}
                catch(System.Runtime.InteropServices.ExternalException){b.Text=Loc.T("请重试","Retry");}
            });
            copy.AccessibleName=Loc.T("复制反馈邮箱","Copy support email");
            copy.Leave+=(o,e)=>copy.Text=Loc.T("复制邮箱","Copy");
            Btn(414,463,197,32,Loc.T("存档风险与免责声明","Risks & disclaimer"),false,(o,e)=>Manual(true));
            AcceptButton=start;
            FormClosing+=(s,e)=>{if(busy&&e.CloseReason==CloseReason.UserClosing)e.Cancel=true;};
            Shown+=(o,e)=>start.Focus();
        }
        void Choose(){
            using(var d=new OpenFileDialog{Title=Loc.T("选择 Steam 游戏目录中的 -X-.exe","Select -X-.exe in your Steam game folder"),FileName="-X-.exe",Filter=Loc.T("桃源村日志|-X-.exe","Halcyon Days at Taoyuan|-X-.exe"),CheckFileExists=true,RestoreDirectory=true}){
                if(Directory.Exists(path.Text))d.InitialDirectory=path.Text;
                if(d.ShowDialog(this)==DialogResult.OK)path.Text=Path.GetDirectoryName(d.FileName);
            }
        }
        void Folder(){
            try{
                var root=Installer.Target;
                string files=Path.Combine(root,Installer.Data);
                var p=Directory.Exists(files)?files:Directory.Exists(root)?root:Installer.Base;
                Process.Start(new ProcessStartInfo("explorer.exe","\""+p+"\""){UseShellExecute=true});
            }catch(Exception ex){Notice(ex.Message,true);}
        }
        static string ReadNotice(){
            using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("notice"))
            using(var reader=new StreamReader(stream,Encoding.UTF8,true))return reader.ReadToEnd();
        }
        void Manual(bool disclaimer=false){
            using(var f=new Form{Text=disclaimer?Loc.T("存档风险与免责声明","Risks & disclaimer"):Loc.T("同游说明","Multiplayer guide"),Icon=Icon,ClientSize=new Size(700,565),StartPosition=FormStartPosition.CenterParent,BackColor=Paper,Padding=new Padding(24),MinimizeBox=false}){
                var m=new TextBox{BorderStyle=BorderStyle.None,Dock=DockStyle.Fill,Multiline=true,ReadOnly=true,WordWrap=true,ScrollBars=ScrollBars.Vertical,BackColor=Paper,ForeColor=Ink,Font=F(16),
                    Text=(disclaimer?ReadNotice():Installer.Help).Replace("\r","").Replace("\n","\r\n")};
                f.Controls.Add(m);f.Shown+=(s,e)=>m.Select(0,0);f.ShowDialog(this);
            }
        }
        void Notice(string msg,bool error=false){status.ForeColor=error?Clay:Muted;status.Text=msg;}
        void Report(int n,string msg){progress.Width=track.Width*n/100;Notice(msg);}
        LicenseSurface notice;
        void Explain(Cause kind){
            if(notice!=null)return;
            notice=new LicenseSurface(kind,()=>{
                var previous=notice;notice=null;Controls.Remove(previous);previous.Dispose();
                Notice(SupportPage.Reason(kind),true);browse.Focus();
            });
            notice.Dock=DockStyle.None;notice.Bounds=new Rectangle(0,0,SupportPage.Width,SupportPage.Height);Controls.Add(notice);notice.BringToFront();notice.Focus();
        }
        string GuardTitle=>Loc.T("Steam 访客箱保护","Steam guest chest guard");
        bool AgreeGuard()=>MessageBox.Show(this,Installer.ChestDesc,GuardTitle,MessageBoxButtons.YesNo,MessageBoxIcon.Information,MessageBoxDefaultButton.Button1)==DialogResult.Yes;
        async Task GuardOnStart(string dir){
            try{
                if(Installer.Declined)return;
                bool installed=Installer.HasGuard(dir);
                if(!installed&&!AgreeGuard()){Installer.Declined=true;return;}
                Report(97,Loc.T("核对 Steam 访客箱保护","Checking the Steam chest guard"));
                await Task.Run(()=>Installer.InstallGuard(dir));
            }catch(Exception ex){
                MessageBox.Show(this,Loc.T("未启用新的箱子保护。仍可进入同游。请勿在 Steam 里收回访客箱。\n\n","Could not install chest protection. You can still play together. Please leave the guest chest in place in Steam.\n\n")+ex.Message,
                                GuardTitle,MessageBoxButtons.OK,MessageBoxIcon.Warning);
            }
        }
        async void ManageChest(){
            if(busy||notice!=null)return;
            string dir=path.Text.Trim().Trim('"');
            busy=true;start.Enabled=browse.Enabled=path.Enabled=guard.Enabled=false;
            try{
                bool active=Installer.HasGuard(dir);
                if(active){
                    if(MessageBox.Show(this,Loc.T("保护已安装，随 Steam 游戏自动加载。只锁已绑定的访客箱，仍可正常存取。\n\n要卸载保护吗？卸载后不再随游戏加载，箱子和存档会保留。",
                        "The guard loads with your Steam game. It keeps only your linked chest in place. Its contents remain accessible.\n\nUninstall the guard? This keeps your chest and saves."),
                        GuardTitle,MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
                    bool archived=await Task.Run(()=>Installer.RemoveGuard(dir));
                    Installer.Declined=true;
                    Notice(archived?Loc.T("已卸载保护。加载组件已移到同游目录。","Guard removed. Loader archived in the co-op folder."):
                        Loc.T("已卸载加载入口。游戏目录内的 TaoyuanChestGuard 已停用。","Loader removed. TaoyuanChestGuard is now inactive."));
                    return;
                }
                if(!AgreeGuard()){Installer.Declined=true;return;}
                if(!Installer.Running("steam"))throw new LicenseFailure(Cause.Steam);
                await Task.Run(()=>Installer.Prepare(dir,(n,s)=>BeginInvoke((Action)(()=>Report(n,s)))));
                await Task.Run(()=>Installer.InstallGuard(dir));
                Installer.Declined=false;
                Notice(Loc.T("保护已安装。以后直接从 Steam 启动即可。","Guard installed. You can now start the game directly from Steam."));
            }catch(LicenseFailure ex){Explain(ex.Kind);}
            catch(Exception ex){Notice(ex.Message,true);}
            finally{busy=false;start.Enabled=browse.Enabled=path.Enabled=guard.Enabled=true;}
        }
        async void Go(){
            if(busy||notice!=null)return;
            bool done=false;
            busy=true;
            try{
                browse.Enabled=start.Enabled=path.Enabled=guard.Enabled=false;start.Text=Loc.T("正在准备…","Preparing…");
                string dir=path.Text.Trim().Trim('"');
                if(!Installer.Running("steam")){
                    Installer.CheckSteamSource(dir);throw new LicenseFailure(Cause.Steam);
                }
                await Task.Run(()=>Installer.Prepare(dir,(n,s)=>BeginInvoke((Action)(()=>Report(n,s)))));
                await GuardOnStart(dir);
                var log=Path.Combine(Installer.Target,@"BepInEx\LogOutput.log");
                var last=File.Exists(log)?File.GetLastWriteTimeUtc(log):DateTime.MinValue;
                using(var proc=Installer.Play()){
                    Notice(Loc.T("首次启动需要生成游戏接口，可能需要几分钟。请等到标题界面显示 F2 提示。","Initial setup takes a few minutes. Wait for F2 on the title screen."));
                    start.Text=Loc.T("正在进入游戏…","Starting the game…");
                    for(int i=0;i<360;i++){
                        await Task.Delay(500);
                        if(proc.HasExited)throw new IOException(Loc.T("游戏已退出。请检查 Steam 登录和 BepInEx 目录中的 LogOutput.log。","Game closed. Check Steam and BepInEx\\LogOutput.log."));
                        string line="";
                        try{
                            if(!File.Exists(log)||File.GetLastWriteTimeUtc(log)<=last)continue;
                            using(var f=new FileStream(log,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
                                if(f.Length>32768)f.Seek(-32768,SeekOrigin.End);
                                using(var r=new StreamReader(f,Encoding.UTF8,true))line=r.ReadToEnd();
                            }
                        }catch(IOException){continue;}
                        if(line.Contains(Loc.T("已就绪。F2","Ready. F2"))){done=true;break;}
                        if(line.Contains(Loc.T("此版模组与游戏版本不匹配","This mod does not match the game build")))throw new LicenseFailure(Cause.Version);
                        if(line.Contains(Loc.T("未启用联机","Multiplayer disabled")))throw new IOException(Loc.T("联机插件未能加载。请在标题画面退出游戏，检查版本与日志。","Mod did not load. Exit at the title and check the version and log."));
                    }
                    if(!done)Notice(Loc.T("启动时间较长。请检查标题画面是否有同游 F2 提示。若没有，请先退出游戏。","Still loading. Look for F2 at the title. Exit the game if it is missing."),true);
                }
            }catch(LicenseFailure err){Explain(err.Kind);}
            catch(Exception ex){Notice(ex.Message,true);}
            finally{busy=false;start.Text=Loc.T("启动同游","Play Together");browse.Enabled=start.Enabled=path.Enabled=guard.Enabled=true;}
            if(done)Close();
        }
    }
}
