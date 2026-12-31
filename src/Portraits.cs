using Loc=TogetherNotice.LocalText;
using System;
using System.IO;
using UnityEngine;
using UnityEngine.UI;
using X.PlayerInfo;

namespace TaoyuanTogether
{
    // Parameters for the front-facing paper doll. No pixels, file paths or save data.
    internal readonly record struct Appearance(int Body,int Outfit,int Eyebrow,int Eye,int Hair,int Headwear,uint BrowInk,uint PupilInk,uint HairInk)
    {
        static uint Rgb(Color c){
            uint Part(float x)=>(uint)Math.Clamp(Mathf.RoundToInt(x*255),0,255);
            return Part(c.r)<<16|Part(c.g)<<8|Part(c.b);
        }
        static Color Tint(uint value)=>new Color((value>>16&255)/255f,(value>>8&255)/255f,(value&255)/255f,1f);
        internal static Appearance Of(CharacterCustomizationData d)=>new Appearance(
            d.bodyID,d.lastClothAnimID,d.eyebrowID,d.eyeID,d.GetHairID(),d.lastHeadwearID,Rgb(d.EyebrowColor),Rgb(d.PupilColor),Rgb(d.HairColor));
        internal Color ColorFor(int layer)=>layer switch{4=>Tint(BrowInk),6=>Tint(PupilInk),7=>Tint(HairInk),_=>Color.white};
        internal int IdFor(int layer)=>layer switch{0 or 1=>Body,2 or 3=>Outfit,4=>Eyebrow,5 or 6=>Eye,7 or 8=>Hair,_=>Headwear};
        internal bool Valid=>Body>0&&Body<=1000000&&Outfit>=-1&&Outfit<=1000000&&Eyebrow>=-1&&Eyebrow<=1000000&&
            Eye>=-1&&Eye<=1000000&&Hair>=-1&&Hair<=1000000&&Headwear>=-1&&Headwear<=1000000;
        internal void Write(BinaryWriter w){
            w.Write(Body);w.Write(Outfit);w.Write(Eyebrow);w.Write(Eye);w.Write(Hair);w.Write(Headwear);
            w.Write(BrowInk);w.Write(PupilInk);w.Write(HairInk);
        }
        internal static Appearance Read(BinaryReader r){
            var look=new Appearance(r.ReadInt32(),r.ReadInt32(),r.ReadInt32(),r.ReadInt32(),r.ReadInt32(),r.ReadInt32(),
                r.ReadUInt32()&0xffffff,r.ReadUInt32()&0xffffff,r.ReadUInt32()&0xffffff);
            r.End();return look;
        }
    }

    internal sealed partial class Session
    {
        double nextAppearance;
        bool appearanceWarning;
        void PublishFace(Member m,Member only=null){
            if(!m.Face.Valid)return;
            void Write(BinaryWriter w){w.Write(m.Id);m.Face.Write(w);}
            if(only!=null)SendTo(only,Op.Portrait,Write);
            else if(Host)Cast(Op.Portrait,Write,m);
            else Send(Op.Portrait,m.Face.Write);
        }
        void ShareAppearance(){
            if(Now<nextAppearance||!Online||!Player)return;
            nextAppearance=Now+1.25;
            try{
                var data=PlayerAttributes.Instance?.characterData;if(data==null)return;
                var face=Appearance.Of(data);
                if(!face.Valid||face==Self.Face)return;
                Self.Face=face;PublishFace(Self);
            }catch(Exception e){
                if(!appearanceWarning){appearanceWarning=true;Entry.Warn(Loc.T("暂时使用队友姓名标记","Using player name tags"),e);}
            }
        }
        void ReadAppearance(Member sender,BinaryReader r){
            if(Host){
                if(!sender.AppearanceRate.Allow(Now,4,3))return;
            }else{
                byte id=r.ReadByte();
                if(!People.TryGetValue(id,out sender)||sender==Self||!sender.Ready)return;
            }
            var face=Appearance.Read(r);
            if(!face.Valid||face==sender.Face)return;
            sender.Face=face;
            if(Host)PublishFace(sender);
        }
    }

    internal sealed class Portrait
    {
        // Same 60 x 60 and 30 x 50 parts and origins as PlayerImageManagement.
        // Crop to the top of the character with a little room above the hair.
        internal const float Side=29f,CenterY=11.5f;
        internal static readonly string[] Names={"Body","Arm","Clothes2","Sleeves","Eyebrow","Eye","Pupil","Hair","HairAccessories","Headwear"};
        internal readonly Sprite[] Layers=new Sprite[Names.Length];
        internal Appearance Look;
        internal bool Loaded=>Look.Valid&&Layers[0]&&Layers[5]&&Layers[7];
        internal static float Width(int i)=>i<4?60:30;
        internal static float Height(int i)=>i<4?60:50;
        internal static float Offset(int i)=>(i<4?-10:5)-CenterY;
        internal int Revision;
        double retry;
        internal void Resolve(Appearance look,Looks db){
            if(!look.Valid||!db.Loaded)return;
            if(look==Look&&(Loaded||Session.Now<retry))return;
            Look=look;retry=Session.Now+3;Revision++;
            for(int i=0;i<Layers.Length;i++){
                int id=look.IdFor(i);Layers[i]=null;
                if(id<=0)continue;
                var name=id+"_"+Names[i]+(i<4?"_Idle_Down_0":"_Down");
                var sprite=db.Resolve(Looks.NameIndex(name),Frame.Count);
                if(sprite&&sprite.name==name)Layers[i]=sprite;
            }
        }
    }
    internal sealed class MapBadge
    {
        internal readonly RectTransform Frame;
        readonly Image[] layers=new Image[Portrait.Names.Length];
        internal Portrait Bound;
        int revision;
        static Image Part(Transform parent,string name,Vector2 size,float offset,Color tint){
            var go=new GameObject(name);
            go.transform.SetParent(parent,false);
            var image=go.AddComponent<Image>();image.raycastTarget=false;image.color=tint;
            var rect=image.rectTransform;
            rect.anchorMin=rect.anchorMax=rect.pivot=new Vector2(.5f,.5f);
            rect.sizeDelta=size;rect.anchoredPosition=new Vector2(0,offset);
            return image;
        }
        internal MapBadge(RectTransform pin,Color edge,Color paper){
            Frame=Part(pin,Loc.T("同伴头像","Party portrait"),new Vector2(19,19),5,edge).rectTransform;
            Frame.gameObject.SetActive(false);
            var clip=Part(Frame,Loc.T("头像裁剪","Portrait crop"),new Vector2(16.8f,16.8f),0,paper);
            clip.gameObject.AddComponent<RectMask2D>();
            const float k=16.8f/Portrait.Side;
            for(int i=0;i<layers.Length;i++){
                var size=new Vector2(Portrait.Width(i)*k,Portrait.Height(i)*k);
                layers[i]=Part(clip.rectTransform,Portrait.Names[i],size,Portrait.Offset(i)*k,Color.white);
            }
        }
        internal void Bind(Portrait portrait){
            if(Bound==portrait&&revision==portrait.Revision&&Frame.gameObject.activeSelf==portrait.Loaded)return;
            Bound=portrait;revision=portrait.Revision;
            if(portrait.Loaded)for(int i=0;i<layers.Length;i++){
                var img=layers[i];img.sprite=portrait.Layers[i];img.color=portrait.Look.ColorFor(i);img.enabled=img.sprite!=null;
            }
            Frame.gameObject.SetActive(portrait.Loaded);
        }
    }
}
