using Loc=TogetherNotice.LocalText;
using System;

namespace TogetherNotice
{
    internal enum Cause { None, Files, License, Steam, Offline, Version }
    internal sealed class LicenseFailure : InvalidOperationException
    {
        internal Cause Kind {get;}
        internal LicenseFailure(Cause kind):base(SupportPage.Reason(kind)){Kind=kind;}
    }
    // One layout for the launcher, game overlay and offline UI fixture. External
    // destinations are compiled in. The detected reason is local, never peer text.
    internal abstract class SupportPage
    {
        internal const int Width=640,Height=463;
        internal const string Story="https://www.huxiu.com/article/4837581.html";
        internal const string Store="https://store.steampowered.com/app/2678830/";
        internal enum Choice { None, Article, Back, Buy }
        internal static string Reason(Cause c){
            switch(c){
                case Cause.Files:return Loc.T("未找到匹配的 Steam 组件，无法确认游戏来源。","No matching Steam files were found.");
                case Cause.License:return Loc.T("当前 Steam 账号没有《桃源村日志》的有效许可。","This Steam account has no valid license for this game.");
                case Cause.Steam:return Loc.T("未能读取当前 Steam 账号，暂时无法验证游戏许可。","We couldn't read your Steam account to verify the game.");
                case Cause.Offline:return Loc.T("Steam 处于离线状态，联机前需要在线验证游戏许可。","Steam is offline. Go online to verify multiplayer access.");
                default:return Loc.T("当前游戏文件与联机模组支持的 Steam 版本不一致。","Your game files do not match the supported Steam build.");
            }
        }
        internal static string Advice(Cause c){
            switch(c){
                case Cause.Files:return Loc.T("若已购买，请在 Steam 库中验证游戏文件的完整性，再试一次。","If you own the game, verify the files in your Steam Library and retry.");
                case Cause.License:return Loc.T("若已购买，请切换到拥有本作的 Steam 账号，再启动游戏。","Switch to the Steam account that owns this game and relaunch.");
                case Cause.Steam:return Loc.T("请先启动 Steam 并登录购买本作的账号，然后重新启动游戏。","Open Steam, sign in to the account that owns this game and relaunch.");
                case Cause.Offline:return Loc.T("请在 Steam 中切换到在线模式。已验证的本机镜像仍可离线游玩。","Go online in Steam. Verified local mirrors still work offline.");
                default:return Loc.T("请检查游戏版本和文件完整性。当前支持 Steam 构建 25930170。","Check your files and game version. Supported Steam build 25930170.");
            }
        }
        internal static Choice Hit(float x,float y){
            if(x>=56&&x<171&&y>=321&&y<364)return Choice.Article;
            if(y<385||y>=432)return Choice.None;
            if(x>=32&&x<215)return Choice.Back;
            if(x>=362&&x<608)return Choice.Buy;
            return Choice.None;
        }
        internal static string Url(Choice a)=>a==Choice.Buy?Store:a==Choice.Article?Story:null;
        protected abstract void Rect(int x,int y,int w,int h,int rgb);
        protected abstract void Type(int x,int y,int w,int h,string text,int px,int rgb,bool bold=false,bool center=false);
        const int Pine=0x183F39,Jade=0x205C4D,Paper=0xFCF8ED,Ink=0x2A4038,Dim=0x51695F,Clay=0xA0473F,Gold=0xF9D18D;
        void LinkArrow(int x,int y,int rgb){
            Rect(x+3,y,9,2,rgb);Rect(x+10,y+1,2,10,rgb);
            for(int i=0;i<5;i++)Rect(x+i*2,y+9-i*2,3,3,rgb);
        }
        static readonly string[] Bud={
            "  ggg       ggg ","   gggg  rrggg  ","     ggrrrrrg   ","   rrrrppprrrr  ","  rrpppppppprrr ",
            "  rppyyppprrppr ","  rpppppprrpppr ","  trppppprppprt ","   trrrrppprrt  ","    tttrrrrtt   ",
            "      ttttt     ","                "
        };
        void Flower(int at,int top,int size){
            for(int y=0;y<Bud.Length;y++){
                string s=Bud[y];int x=0;
                while(x<s.Length){
                    char c=s[x];int end=x+1;while(end<s.Length&&s[end]==c)end++;
                    if(c!=' ')Rect(at+x*size,top+y*size,(end-x)*size,size,c=='g'?0x94C085:c=='y'?0xFFEDCF:c=='p'?0xFFD3B6:c=='r'?0xEE9583:0xCE7368);
                    x=end;
                }
            }
        }
        void Banner(){
            Rect(0,0,640,111,Pine);
            const int far=0x2E6256,ridge=0x47846B,near=0x245448,fog=0xA3B999,roof=0x153A36;
            // Sun, two layers of ridges and flecks of reflected light.
            Rect(468,15,28,50,Gold);Rect(463,20,38,40,Gold);Rect(458,25,48,30,Gold);
            Rect(455,32,54,16,Gold);Rect(460,44,48,15,0xF6B77B);
            Rect(439,33,44,3,Pine);Rect(492,40,52,3,Pine);Rect(429,31,23,2,Pine);
            Rect(357,27,47,3,far);Rect(373,24,21,3,far);Rect(337,32,34,2,far);Rect(518,21,26,2,far);
            for(int i=0;i<70;i++){
                int x=290+5*i;
                int a=85-Math.Max(0,47-Math.Abs(i-22)*3)-Math.Max(0,30-Math.Abs(i-44)*2)-Math.Max(0,52-Math.Abs(i-64)*4);
                int b=98-Math.Max(0,40-Math.Abs(i-11)*3)-Math.Max(0,39-Math.Abs(i-34)*3)-Math.Max(0,53-Math.Abs(i-56)*3);
                a-=a%4;b-=b%4;
                if(a<87)Rect(x,a,5,87-a,far);
                if(b<87)Rect(x,b,5,87-b,ridge);
            }
            Rect(330,86,310,24,0x588F79);Rect(343,86,286,3,fog);
            Rect(441,91,49,2,0xC0CBA1);Rect(470,96,39,2,Gold);Rect(434,102,55,2,0x84AF90);
            Rect(398,95,33,2,0x8CB29A);Rect(461,106,25,2,0xDFCB93);
            Rect(303,84,68,27,Pine);Rect(343,91,49,20,Pine);Rect(378,104,41,7,Pine);
            Rect(502,84,138,12,near);Rect(488,86,98,6,near);
            Rect(539,91,101,20,roof);Rect(520,98,58,13,roof);Rect(496,106,64,5,roof);
            for(int i=0;i<4;i++){int x=345+i*11,y=71+i%2*5;Rect(x,y,4,16,near);Rect(x-4,y+5,12,10,near);Rect(x-8,y+10,20,9,near);}
            // A farmhouse with a lit window.
            Rect(508,74,37,14,0xEAD8A7);Rect(514,78,6,6,0xF09B67);Rect(529,78,8,10,roof);
            Rect(501,72,51,4,roof);Rect(508,68,37,4,roof);Rect(514,64,25,4,roof);
            Rect(498,69,5,4,roof);Rect(551,69,5,4,roof);Rect(528,58,5,7,roof);Rect(531,54,8,2,fog);
            // Peach tree and drifting blossoms on the riverbank.
            Rect(593,53,7,41,roof);Rect(587,62,8,14,roof);Rect(579,56,11,10,roof);
            Rect(600,65,10,5,roof);Rect(606,56,5,12,roof);Rect(609,50,9,9,roof);Rect(590,85,15,10,roof);
            for(int j=0;j<10;j++){
                int x=557+(j*17)%57,y=46-Math.Max(0,18-Math.Abs(x-590)/2)+(j%3)*6;
                int color=j%2==0?0xC96D68:0xD57B6C;
                Rect(x,y,24,14,color);Rect(x+4,y-4,16,22,color);Rect(x,y-1,20,8,0xF5AB92);
                Rect(x+5,y-6,11,6,0xFFCCAB);Rect(x+14,y+3,5,4,0xFFD4AD);
            }
            Rect(558,68,4,3,0xF6A18E);Rect(546,49,4,3,0xFFCCAB);Rect(624,72,4,3,0xF5AB92);
            Rect(577,79,3,3,0xFFCCAB);Rect(538,38,4,3,0xDE8071);
            for(int j=0;j<3;j++){int x=397+j*14,y=21+(j%2)*10;Rect(x,y,4,2,fog);Rect(x+3,y+2,4,2,fog);Rect(x+6,y,4,2,fog);}
            Rect(0,111,640,3,0xD6AC6E);
        }
        internal void PaintPage(Cause cause,bool launcher,Choice over,Choice focus,bool linkError=false){
            Rect(0,0,640,463,Paper);Banner();
            Flower(30,20,2);
            Type(72,16,Loc.English?166:106,32,Loc.T("桃 源 同 游","Taoyuan Together"),16,0xFFF0C9,true);
            Rect(Loc.English?244:171,24,1,16,0x5E8878);
            Type(Loc.English?258:187,16,139,32,Loc.T("联机错误","Co-op error"),14,Gold);
            string title=cause==Cause.Files?Loc.T("未能验证 Steam 版本","Steam files unverified"):cause==Cause.Version?Loc.T("游戏版本不匹配","Version mismatch"):cause==Cause.Offline?Loc.T("联机需要 Steam 在线","Steam is offline"):Loc.T("未能验证 Steam 许可","License not verified");
            Type(31,48,370,48,title,26,0xFFFAE9,true);
            Type(32,129,582,31,Reason(cause),17,Ink,true);
            Type(32,161,582,26,Advice(cause),15,Dim);
            Rect(32,197,576,171,0xE7DBC0);Rect(33,198,574,169,0xF5EDDB);
            Rect(32,197,4,171,0xC99865);
            bool support=cause==Cause.Files||cause==Cause.License;
            Type(54,202,430,32,Loc.T("早在 2026 年 2 月，就有约 4 万名玩家选择支持正版。","By Feb 2026, about 40,000 backed the game."),17,Jade,true);
            Type(482,204,106,30,Loc.T("按当时销量估算","Sales estimate"),12,Dim,false,true);
            Type(55,232,535,22,Loc.T("在世界各地，越来越多的玩家为喜欢的游戏付费，支持创作者。","More players worldwide are paying for games they love."),14,Ink);
            Type(55,255,535,22,Loc.T("为了做出《桃源村日志》，制作人波波抵押了杭州的房子。","Producer Bobo mortgaged a home in Hangzhou to make this game."),14,Ink);
            Type(55,278,535,22,Loc.T("最难的时候，搭档竹炭申请了 50 万元创业贷款，团队才撑了下来。","Zhutan applied for a ¥500,000 business loan to keep the team going."),14,Ink);
            Type(55,301,535,22,Loc.T("2024 年，玩家们众筹了 13.9 万元。今天你能走进桃源村，也有他们的一份功劳。","Players raised ¥139,000 in 2024 to help bring Taoyuan to life."),14,Ink);
            if(!linkError){
                Type(181,325,169,32,Loc.T("团队的努力值得被看见。","Support the team."),14,Dim,false,true);
                Type(349,325,245,32,support?Loc.T("如果你正在使用盗版，请支持正版。","Pirated copy? Support the game."):Loc.T("感谢你支持《桃源村日志》。","Thanks for your support."),15,support?Clay:Jade,true,true);
            }
            bool active=over==Choice.Article||focus==Choice.Article;
            Type(56,324,85,32,Loc.T("读团队故事","Team story"),15,active?Clay:Jade,true);
            Rect(57,354,75,1,active?Clay:0x6F9980);
            LinkArrow(143,334,active?Clay:Jade);
            if(linkError)Type(273,325,313,30,Loc.T("未能打开浏览器，链接已显示在手册中。","See the guide for links."),13,Clay);
            Rect(32,385,183,47,over==Choice.Back?0xD0E0D2:0xE2EBDD);Rect(32,430,183,2,0xB7CBB7);
            Type(32,385,183,45,launcher?Loc.T("返回启动器","Launcher"):Loc.T("返回联机面板","Back to menu"),16,Jade,true,true);
            Rect(362,385,246,47,over==Choice.Buy?0x33755F:Jade);Rect(362,430,246,2,Pine);
            Type(390,385,168,45,Loc.T("前往 Steam 商店","Steam store"),16,Paper,true,true);LinkArrow(554,402,Paper);
            if(focus==Choice.Back||focus==Choice.Buy){
                int x=focus==Choice.Back?32:362,w=focus==Choice.Back?183:246;
                Rect(x,434,w,2,0xB38653);
            }
        }
    }
}
