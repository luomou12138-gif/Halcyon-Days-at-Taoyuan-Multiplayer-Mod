using System;
using System.IO;
using UnityEngine;
using X.Transition;

namespace TaoyuanTogether
{
    internal sealed partial class ClockSync
    {
        // Day/night labels alone do not describe a sunrise in progress. Only sample the
        // global light when both players can see the same outdoor map; never copy a
        // scene fade, personal lamp, house fixture, mine or festival lighting.
        byte sunMap=255;
        float targetIntensity,startIntensity;
        Color targetSun,startSun;
        double sunReceived,blendAt;
        LightControl blending;
        static LightControl Sun(){
            var lights=LightManager.Instance?.sceneLights;if(lights==null)return null;
            for(int i=0;i<lights.Count;i++){
                var l=lights[i];
                if(l&&l.isActiveAndEnabled&&l.currentLight&&l.name.StartsWith("GlobalLight",StringComparison.Ordinal))return l;
            }
            return null;
        }
        bool CanSeeSun=>room.Scene>=5&&room.Scene<=14&&room.Player&&
            room.Player.currentGameState is not (MainGameState.Transition or MainGameState.Timeline or MainGameState.Festival)&&
            TransitionManager.Instance?.isFade==false;
        void WriteSun(BinaryWriter w){
            var light=CanSeeSun?Sun()?.currentLight:null;
            if(!light||!light.enabled||light.intensity<=0||light.intensity>8){w.Write((byte)255);return;}
            Color c=light.color;
            if(!float.IsFinite(c.r+c.g+c.b+light.intensity)||c.maxColorComponent>8||Mathf.Min(c.r,Mathf.Min(c.g,c.b))<0){w.Write((byte)255);return;}
            w.Write(room.Scene);w.Write(c.r);w.Write(c.g);w.Write(c.b);w.Write(light.intensity);
        }
        void ReadSun(BinaryReader r){
            sunMap=r.ReadByte();
            if(sunMap==255){blending=null;return;}
            Packet.Require(sunMap>=5&&sunMap<=14);
            targetSun=new Color(r.Real(8),r.Real(8),r.Real(8),1);targetIntensity=r.Real(8);
            Packet.Require(targetSun.r>=0&&targetSun.g>=0&&targetSun.b>=0&&targetIntensity>0);
            sunReceived=Session.Now;
        }
        void BeginSun(bool snap){
            if(!CanSeeSun||sunMap!=room.Scene||Session.Now-sunReceived>2){blending=null;return;}
            var sun=Sun();if(!sun)return;
            var actual=sun.currentLight;
            startSun=actual.color;startIntensity=actual.intensity;
            if(Mathf.Abs(startIntensity-targetIntensity)<.0008f&&Mathf.Abs(startSun.r-targetSun.r)+Mathf.Abs(startSun.g-targetSun.g)+Mathf.Abs(startSun.b-targetSun.b)<.0015f)return;
            sun.KillActiveTweens();blending=sun;blendAt=Session.Now-(snap?.5:0);BlendSun();
        }
        void BlendSun(){
            if(!blending)return;
            if(!CanSeeSun||sunMap!=room.Scene||!blending.currentLight){blending=null;return;}
            float k=Mathf.Clamp01((float)((Session.Now-blendAt)/.35));
            blending.currentLight.color=Color.Lerp(startSun,targetSun,k);
            blending.currentLight.intensity=Mathf.Lerp(startIntensity,targetIntensity,k);
            if(k>=1)blending=null;
        }
    }
}
