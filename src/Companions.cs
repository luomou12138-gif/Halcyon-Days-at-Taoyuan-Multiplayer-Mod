using Loc=TogetherNotice.LocalText;
using System;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using Obj=UnityEngine.Object;

namespace TaoyuanTogether
{
    internal sealed partial class Panel
    {
        readonly RectTransform[] marks=new RectTransform[Session.Capacity];
        readonly MapBadge[] badges=new MapBadge[Session.Capacity];
        readonly Rect[] labels=new Rect[Session.Capacity];
        readonly Vector2[] offsets=new Vector2[Session.Capacity];
        MapUI map;
        double findMapAfter;
        // Observe the loaded panel without wrapping any IL2CPP pause delegates.
        // In a stable scene this is one cached Unity reference and no scene scans.
        void DiscoverMap()
        {
            if(map||Session.Now<findMapAfter)return;
            findMapAfter=Session.Now+2.0;
            var owner=Obj.FindObjectOfType<MapUI>(true);
            if(!owner)return;
            ClearMap();
            map=owner;
        }
        bool radar=true,skipBadges;
        internal bool ShowFaces=true;
        double nextMapFrame;
        internal void SetFaces(bool value){
            ShowFaces=value;nextMapFrame=0;
            if(!value)foreach(var b in badges)if(b?.Frame!=null)b.Frame.gameObject.SetActive(false);
        }
        internal bool MapShown=>map&&map.mapPanel&&map.mapPanel.activeInHierarchy;
        internal int MarkCount=>marks.Count(m=>m&&m.gameObject.activeInHierarchy);
        internal static string LocationTag(Member p){
            if(p.MapTag==""||p.Name!=p.MapTagName||p.MapTagScene!=p.Map){
                p.MapTag=Fit(p.Name??Loc.T("村友","Friend"),132)+"  ·  "+p.Place;
                p.MapTagName=p.Name;p.MapTagScene=p.Map;
            }
            return p.MapTag;
        }
        void ClearMap()
        {
            ClearCavePins();
            for(int i=0;i<marks.Length;i++){
                if(marks[i])Obj.Destroy(marks[i].gameObject);
                marks[i]=null;badges[i]=null;
            }
            map=null;nextMapFrame=0;skipBadges=false;
        }
        // Always keep the actual pin on the native map coordinate. Only the portrait
        // and its caption move aside when several players share a doorway or a tile.
        internal void MapTick()
        {
            DiscoverMap();
            CavePins();
            if(!MapShown){nextMapFrame=0;return;}
            if(Session.Now<nextMapFrame)return;
            nextMapFrame=Session.Now+.08;
            var cv=map.coordinateConversion;var player=cv?.playerIconRect;
            if(!player||!player.parent)return;
            for(byte i=0;i<marks.Length;i++){
                var mark=marks[i];
                if(!room.People.TryGetValue(i,out var p)||p==room.Self||!p.Ready||!Scenes.Visible(p.Map)||Session.Now-p.LastPose>3.5){
                    if(mark&&mark.gameObject.activeSelf)mark.gameObject.SetActive(false);
                    continue;
                }
                if(!mark||mark.parent!=player.parent){
                    if(mark)Obj.Destroy(mark.gameObject);
                    badges[i]=null;
                    var obj=new GameObject(Loc.T("同行位置 ","Party marker ")+i);
                    obj.transform.SetParent(player.parent,false);
                    var img=obj.AddComponent<Image>();img.raycastTarget=false;
                    img.sprite=player.GetComponent<Image>()?.sprite;img.color=Accents[i];
                    mark=marks[i]=img.rectTransform;
                    mark.anchorMin=player.anchorMin;mark.anchorMax=player.anchorMax;mark.pivot=player.pivot;
                    mark.sizeDelta=player.sizeDelta;
                }
                var scene=Scenes.Keys[MineParty.IsLevel(p.Map)?38:p.Map];Vector2 at;
                try{at=cv.IsRealTimeMapScene(scene)?cv.GetRealTimeMapPos(scene,p.Pos,false):cv.GetSceneIconPos(scene,false);}
                catch(Exception){mark.gameObject.SetActive(false);continue;}
                if(!float.IsFinite(at.x)||!float.IsFinite(at.y)){mark.gameObject.SetActive(false);continue;}
                mark.localScale=player.localScale;mark.anchoredPosition=at;
                if(!mark.gameObject.activeSelf)mark.gameObject.SetActive(true);
                if(ShowFaces&&!skipBadges)try{
                    p.Portrait.Resolve(p.Face,room.Looks);
                    if(badges[i]==null||!badges[i].Frame)badges[i]=new MapBadge(mark,Accents[i],Paper);
                    badges[i].Bind(p.Portrait);
                }catch(Exception e){
                    skipBadges=true;Entry.Warn(Loc.T("地图改用队友姓名和地点","Using names and locations on the map"),e);
                    foreach(var pin in marks)if(pin){
                        var badge=pin.Find(Loc.T("同伴头像","Party portrait"));if(badge)badge.gameObject.SetActive(false);
                    }
                }
            }
            if(!ShowFaces||skipBadges)return;
            for(int i=0;i<marks.Length;i++){
                var pin=marks[i];var frame=badges[i]?.Frame;
                if(!pin||!frame||!frame.gameObject.activeInHierarchy)continue;
                var size=pin.localScale.x;
                var target=pin.anchoredPosition;
                for(int k=0;k<9;k++){
                    float shift=k==0?0:((k+1)/2)*20.5f*((k&1)==0?1:-1);
                    var center=target+new Vector2(shift*size,0);
                    bool overlap=false;
                    for(int j=0;j<i;j++){
                        var prev=marks[j];
                        if(!prev||!prev.gameObject.activeInHierarchy)continue;
                        var v=center-offsets[j];
                        if(Mathf.Abs(v.x)<size*20&&Mathf.Abs(v.y)<size*19){overlap=true;break;}
                    }
                    if(overlap)continue;
                    offsets[i]=center;frame.anchoredPosition=new Vector2(shift,5);break;
                }
            }
        }
        void FullMapTags(float w,float h)
        {
            int n=0,fallback=0;
            for(byte i=0;i<marks.Length;i++){
                if(!room.People.TryGetValue(i,out var p)||p==room.Self||!p.Ready)continue;
                var pin=marks[i];var face=badges[i]?.Frame;
                string tag=LocationTag(p);
                float width=Mathf.Clamp(25+tag.Length*14,101,300),x=16,y=112+fallback*28;
                if(pin&&pin.gameObject.activeInHierarchy){
                    RectTransform top=face&&face.gameObject.activeInHierarchy?face:pin;
                    var v=top.TransformPoint(new Vector3(0,top.rect.yMax,0));
                    var at=RectTransformUtility.WorldToScreenPoint(null,v);
                    x=at.x/scale-width*.5f;y=h-at.y/scale-29;
                    if(y<5)y=h-pin.position.y/scale+4;
                }else fallback++;
                x=Mathf.Clamp(x,6,w-width-6);y=Mathf.Clamp(y,5,h-31);
                var rect=new Rect(x,y,width,24);
                for(int k=0;k<13;k++){
                    float candidate=y+(k==0?0:((k+1)/2)*28*((k&1)==0?1:-1));
                    if(candidate<5||candidate>h-31)continue;
                    rect.y=candidate;bool clear=true;
                    for(int j=0;j<n;j++){
                        var other=labels[j];
                        if(rect.xMax+4<=other.xMin||rect.xMin>=other.xMax+4||rect.yMax+3<=other.yMin||rect.yMin>=other.yMax+3)continue;
                        clear=false;break;
                    }
                    if(clear)break;
                }
                labels[n++]=rect;
                Box(rect.x,rect.y,width,24,Tag);Box(rect.x,rect.y,3,24,Accents[i]);
                Text(rect.x+5,rect.y,width-8,24,tag,13,Cream,true);
            }
        }
        void CompanionLabels(float w,float h)
        {
            if(MapShown){FullMapTags(w,h);return;}
            if(!radar||!room.Free||!Scenes.Visible(room.Scene)||room.People.Count<2)return;
            const float x0=17,y0=104,r=45;
            bool local=false;
            foreach(var p in room.People.Values){
                if(p==room.Self||!p.Ready||!MineParty.Together(p,room.Self)||Session.Now-p.LastPose>3.5)continue;
                if(!local){
                    local=true;
                    Box(x0,y0,2*r+10,2*r+10,new Color(.04f,.14f,.11f,.64f));
                    var line=new Color(.95f,1,.9f,.2f);
                    Box(x0+5,y0+r+5,2*r,1,line);Box(x0+5+r,y0+5,1,2*r,line);
                    Box(x0+r+2,y0+r+2,7,7,Cream);
                    Text(x0,y0,100,17,Loc.T("北","N"),11,Mint,true);
                }
                Vector2 diff=p.Pos-room.Self.Pos;
                Vector2 offset=Vector2.ClampMagnitude(diff*2.5f,r-2);
                float px=x0+r+5+offset.x,py=y0+r+5-offset.y;
                Box(px-5,py-5,10,10,Tag);Box(px-3,py-3,7,7,Accents[p.Id]);
                if(diff.magnitude>17)Box(px-1,py-1,3,3,Pine);
            }
            float y=y0+(local?103:0);
            for(byte i=0;i<marks.Length;i++){
                if(!room.People.TryGetValue(i,out var p)||p==room.Self||!p.Ready)continue;
                string tag=LocationTag(p);
                float width=Mathf.Clamp(25+tag.Length*12,104,268);
                Box(x0,y,width,22,Tag);Box(x0+6,y+7,8,8,Accents[i]);
                Text(x0+19,y,width-21,22,tag,12,Cream);
                y+=24;
            }
        }
    }
}
