using Loc=TogetherNotice.LocalText;
using System;
using System.Text;
using System.Text.RegularExpressions;
using System.IO;
using System.Collections.Generic;
using System.Linq;

namespace TaoyuanTogether
{
    internal enum Op:byte
    {
        Hello=1,Admit,Ready,Roster,Pose,Clock,Chat,Notice,Leave,Ping,Pong,Rest,Flag,Goal,Travel,Night,
        Market=17,Village,WorldDrops,WorldRequest,WorldReply,BoxView,WorldReceipt,WorldConfirm,WorldSettle,WorldAck,DropsAgain,HomeReady,Portrait,
        Field=30,Delta,Work,Settled,RequestMap,MapReady,Arrange,SleepPlan,SleepReady,
        Location=39,MineSeeds,Chamber,MineUse,MineGrant,MineResult,MineState,Fight=46,FightMotion,FightHit,FightReady,
        Reserve=50,Permit,Expedition=52,Status=57,
        GiftOffer=70,GiftAsk,GiftReply,GiftCredit,GiftClose,GiftPay,GiftPaid,GiftDone,
        Challenge=78,Ticket,Verified,Progress,TradeSpace,TalkToNpc,Cinematic
    }
    internal static class Packet
    {
        internal const ushort Protocol=18;
        internal static readonly UTF8Encoding Utf8=new(false,true);
        internal static byte[] Make(Op op,Action<BinaryWriter> body=null)
        {
            using var s=new MemoryStream();
            using var w=new BinaryWriter(s,Utf8,true);
            w.Write((byte)op);
            body?.Invoke(w);
            if(s.Length>Wire.MaxPacket)throw new InvalidDataException(Loc.T("消息过长","Message too long"));
            return s.ToArray();
        }
        internal static string Clean(string value,int max=48)
        {
            if(string.IsNullOrEmpty(value))return "";
            var b=new StringBuilder();
            foreach(char c in value){
                if(char.IsControl(c)||char.IsSurrogate(c)||c=='<'||c=='>'||char.GetUnicodeCategory(c)==System.Globalization.UnicodeCategory.Format)continue;
                b.Append(c);if(b.Length>=max)break;
            }
            return b.ToString().Trim();
        }
        internal static void Text(this BinaryWriter w,string text,int max=48)
        {
            var data=Utf8.GetBytes(Clean(text,max));
            w.Write((ushort)data.Length);w.Write(data);
        }
        internal static string Text(this BinaryReader r,int max=48)
        {
            var n=r.ReadUInt16();
            if(n>max*3)throw new InvalidDataException();
            return Clean(Utf8.GetString(r.Exact(n)),max);
        }
        internal static byte[] Exact(this BinaryReader r,int count)
        {
            if(count<0 || count>r.BaseStream.Length-r.BaseStream.Position)throw new EndOfStreamException();
            return r.ReadBytes(count);
        }
        internal static void End(this BinaryReader r)
        {
            if(r.BaseStream.Position!=r.BaseStream.Length)throw new InvalidDataException();
        }
        internal static float Real(this BinaryReader r,float limit=2048)
        {
            float f=r.ReadSingle();
            if(!float.IsFinite(f)||Math.Abs(f)>limit)throw new InvalidDataException();
            return f;
        }
        internal static int Int(this BinaryReader r,int lo,int hi)
        {
            int n=r.ReadInt32();if(n<lo||n>hi)throw new InvalidDataException();return n;
        }
        internal static int Count(this BinaryReader r,int max)
        {
            int n=r.ReadUInt16();if(n>max)throw new InvalidDataException();return n;
        }
        internal static void Require(bool condition){if(!condition)throw new InvalidDataException();}
    }

    internal static class Scenes
    {
        // Build indices of the supported Steam build. Cutscene, summary, UI and persistent scenes never project avatars.
        internal static readonly string[] Keys={"-02.Menu_WithLOGO","-01.Menu_WithoutLogo","PersistantScene","UI","TemporaryScene","01.Farm","02.Pool","03.Village","04.Forest","05.BambooForest","06.Lake","07.Space","08.Crossroads","09.Seaside","10.Mountain","11.Home_LV1","12.Home_LV2","13.Home_LV3","14.CropShop","16.AnimalShop","17.FishShop","18.ClothingShop","19.PublicShop","20.FurnitureShop","21.MedicineShop","22.ToolShop","23.VillageHead","24.Neighbor","25.Staff","26.ThreeDaughters","27.FishingBoat_Lake","28.FishingBoat_Sea","31.Hall","32.Mine_Level1","33.Mine_Level2","34.Mine_Level3","35.Mine_Level4","36.Mine_Level5","37.Mine_Entrance","98.TimelineScene","99.CountContributeScene"};
        internal static readonly string[] Labels={Loc.T("标题","Title"),Loc.T("标题","Title"),Loc.T("加载中","Loading"),Loc.T("界面","Menu"),Loc.T("转场","Loading"),Loc.T("农场","Farm"),Loc.T("桃花潭","Peach Pool"),Loc.T("桃源村","Taoyuan"),Loc.T("森林","Forest"),Loc.T("竹林","Bamboo"),Loc.T("大湖","Lake"),Loc.T("祠堂空地","Shrine Yard"),Loc.T("岔路口","Crossroads"),Loc.T("海边","Beach"),Loc.T("矿山","Mountain"),Loc.T("家中","Home"),Loc.T("家中","Home"),Loc.T("家中","Home"),Loc.T("种子铺","Seeds"),Loc.T("牧场","Ranch"),Loc.T("鱼铺","Fish Shop"),Loc.T("布庄","Cloth Shop"),Loc.T("酒肆","Tavern"),Loc.T("家具铺","Furniture"),Loc.T("医馆","Clinic"),Loc.T("铁匠铺","Smithy"),Loc.T("村长家","Elder's"),Loc.T("邻居家","Neighbor"),Loc.T("伙计住处","Staff Home"),Loc.T("三姐妹家","Sisters"),Loc.T("湖上","On the lake"),Loc.T("海上","At sea"),Loc.T("祠堂","Shrine"),Loc.T("矿区一","Mine 1"),Loc.T("矿区二","Mine 2"),Loc.T("矿区三","Mine 3"),Loc.T("矿区四","Mine 4"),Loc.T("矿区五","Mine 5"),Loc.T("矿口","Mine gate"),Loc.T("过场","Cutscene"),Loc.T("结算","Summary")};
        internal const byte Farm=5;
        internal static bool Visible(int id)=>id>=5 && id<=38;
        internal static string Name(int id)=>id>=0 && id<Labels.Length?Labels[id]:Loc.T("转场中","Moving");
        internal static byte Id(string sn){int i=Array.IndexOf(Keys,sn);return i<0?(byte)255:(byte)i;}
    }
    internal sealed class Limit
    {
        double start;
        int used;
        public bool Allow(double now,int count,double interval=1)
        {
            if(now-start>=interval){start=now;used=0;}
            return ++used<=count;
        }
    }
}
