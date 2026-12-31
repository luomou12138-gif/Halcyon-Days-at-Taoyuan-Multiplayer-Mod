using Loc=TogetherNotice.LocalText;
using System;
using UnityEngine;
using UnityEngine.UI;
using Obj=UnityEngine.Object;
namespace TaoyuanTogether
{
    internal sealed partial class Panel
    {
        readonly RectTransform[] smallCavePins=new RectTransform[Session.Capacity],largeCavePins=new RectTransform[Session.Capacity];
        readonly MapBadge[] cavePortraits=new MapBadge[Session.Capacity];
        double nextCaveFrame;
        bool wroteCavePins,cavePinWarning;
        void ClearCavePins(){
            for(int i=0;i<Session.Capacity;i++){
                if(smallCavePins[i])Obj.Destroy(smallCavePins[i].gameObject);
                if(largeCavePins[i])Obj.Destroy(largeCavePins[i].gameObject);
                smallCavePins[i]=largeCavePins[i]=null;cavePortraits[i]=null;
            }
            nextCaveFrame=0;wroteCavePins=cavePinWarning=false;
        }
        // The mine UI has its own pair of maps. Anchor to the game's actual room
        // rectangles so zoom, origin shifts and level-dependent spacing stay intact.
        RectTransform CavePin(RectTransform[] pool,int id,RectTransform tile,float x,float y,float size){
            var pin=pool[id];
            if(!tile){if(pin&&pin.gameObject.activeSelf)pin.gameObject.SetActive(false);return null;}
            if(!pin){
                var obj=new GameObject(Loc.T("同行矿室 ","Party in mine ")+id);
                obj.transform.SetParent(tile,false);
                var image=obj.AddComponent<Image>();image.raycastTarget=false;image.color=Accents[id];
                pin=pool[id]=image.rectTransform;
                pin.anchorMin=pin.anchorMax=pin.pivot=new Vector2(.5f,.5f);
                pin.sizeDelta=new Vector2(size,size);
            }
            if(pin.parent!=tile)pin.SetParent(tile,false);
            var pos=new Vector2(x,y);
            if(pin.anchoredPosition!=pos)pin.anchoredPosition=pos;
            if(!pin.gameObject.activeSelf)pin.gameObject.SetActive(true);
            return pin;
        }
        void CavePins(){
            if(!MineParty.IsLevel(room.Scene)){
                if(wroteCavePins)ClearCavePins();
                return;
            }
            if(Session.Now<nextCaveFrame||cavePinWarning)return;
            nextCaveFrame=Session.Now+.15;
            var map=room.Mine.Map;
            try{
                var mini=map&&map.miniMap&&map.miniMap.activeInHierarchy&&radar?map.miniMapRoomRect:null;
                var full=map&&map.fullMap&&map.fullMap.activeInHierarchy?map.fullMapRoomRect:null;
                if(mini==null&&full==null&&!wroteCavePins)return;
                wroteCavePins=true;
                for(int i=0;i<Session.Capacity;i++){
                    room.People.TryGetValue((byte)i,out var p);
                    bool show=p!=null&&p!=room.Self&&p.Ready&&p.Map==room.Scene&&p.Cave.Map==p.Map&&
                        p.Cave.SameFloor(room.Self.Cave)&&Session.Now-p.LastPose<=3.5;
                    int n=show?p.Cave.Index:0;
                    var small=show&&mini!=null&&n<mini.Length?mini[n]:null;
                    var large=show&&full!=null&&n<full.Length?full[n]:null;
                    int rank=0,total=0;
                    if(show)foreach(var v in room.People.Values){
                        if(!v.Ready||v==room.Self||v.Cave!=p.Cave||Session.Now-v.LastPose>3.5)continue;
                        total++;if(v.Id<p.Id)rank++;
                    }
                    bool withMe=show&&p.Cave==room.Self.Cave;
                    float span=total<=1?0:total==2?10:7;
                    float x=(rank-(total-1)*.5f)*span;
                    CavePin(smallCavePins,i,small,x,withMe?8:0,5);
                    var pin=CavePin(largeCavePins,i,large,x,withMe?7:0,5);
                    if(!pin)continue;
                    if(!ShowFaces||skipBadges){
                        if(cavePortraits[i]?.Frame)cavePortraits[i].Frame.gameObject.SetActive(false);
                        continue;
                    }
                    p.Portrait.Resolve(p.Face,room.Looks);
                    if(cavePortraits[i]==null||!cavePortraits[i].Frame)cavePortraits[i]=new MapBadge(pin,Accents[i],Paper);
                    var badge=cavePortraits[i];badge.Bind(p.Portrait);
                    float factor=total>=3?.34f:total==2||withMe?.48f:.78f;
                    badge.Frame.localScale=new Vector3(factor,factor,1);
                    badge.Frame.anchoredPosition=Vector2.zero;
                }
            }catch(Exception e){ClearCavePins();cavePinWarning=true;Entry.Warn(Loc.T("矿区地图改用队友姓名和房间","Using names and rooms on the mine map"),e);}
        }
    }
}
