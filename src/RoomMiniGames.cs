using System;
using UnityEngine;

namespace TaoyuanTogether
{
    // The three original preferences belong to the local Steam player.
    // Carry only a room value and use it while native gameplay starts.
    // In particular, never copy it to the Options panel or to PlayerPrefs.
    internal sealed partial class Session
    {
        internal const byte MiniAll=7;
        internal byte MiniGames{get;private set;}
        internal static byte MiniFlag(string key)=>key switch{
            "SkipCookingGame"=>1,"SkipTangramGame"=>2,"SkipHerbGame"=>4,_=>0
        };
        static byte NativeMiniGames(){
            byte result=0;
            foreach(var key in new[]{"SkipCookingGame","SkipTangramGame","SkipHerbGame"})
                if(PlayerPrefs.GetInt(key,0)==1)result|=MiniFlag(key);
            return result;
        }
        internal void ShareMiniGames(){
            if(Host&&Online&&MiniGames!=NativeMiniGames())BroadcastRoster();
        }
    }
    internal static partial class Hooks
    {
        [ThreadStatic] static int readingMini,miniFrame;
        static void MiniStart(){
            if(S?.Client!=true||!S.Online)return;
            if(miniFrame!=Time.frameCount){miniFrame=Time.frameCount;readingMini=0;}
            readingMini++;
        }
        static void MiniEnd(){if(readingMini>0)readingMini--;}
        static void MiniOptions()=>S?.ShareMiniGames();
        static void MiniPref(string __0,ref int __result){
            if(readingMini<=0)return;
            var bit=Session.MiniFlag(__0);
            if(bit==0||S?.Client!=true||!S.Online||!Profiles.InVisit||Time.frameCount!=miniFrame)return;
            __result=(S.MiniGames&bit)!=0?1:0;
        }
    }
}
