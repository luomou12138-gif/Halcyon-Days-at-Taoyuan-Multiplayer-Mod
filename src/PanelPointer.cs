using Loc=TogetherNotice.LocalText;
using System;
using UnityEngine;
using UnityEngine.Sprites;
using Obj=UnityEngine.Object;

namespace TaoyuanTogether
{
    internal sealed partial class Panel
    {
        GlobalPointerController pointer;
        double nextPointerSearch;
        bool pointerWarning;

        // The game's Image is below IMGUI. Only paint the covered portion again,
        // after the panel. Never change the game's cursor, focus or click handling.
        void DrawPanelPointer(Event evt,float width=Width,float height=Height,bool menuBadge=false)
        {
            if((!Open && !menuBadge) || evt.type!=EventType.Repaint || !Application.isFocused)return;
            var mouse=evt.mousePosition;
            var panel=menuBadge?R(Screen.width/scale-226,20,204,64):R(-3,-3,width+6,height+6);
            if(!panel.Contains(mouse)&&(mouse.x<panel.xMin-256 || mouse.x>panel.xMax+256 || mouse.y<panel.yMin-256 || mouse.y>panel.yMax+256))return;
            if(mouse.x<0 || mouse.y<0 || mouse.x>=Screen.width || mouse.y>=Screen.height)return;
            try{
                if(pointer && (pointer.isInMenuCanvas!=room.InMenu || !pointer.isActiveAndEnabled)){
                    pointer=null;nextPointerSearch=0;
                }
                if(!pointer){
                    pointer=null;
                    if(Session.Now>=nextPointerSearch){
                        nextPointerSearch=Session.Now+.5;
                        foreach(var candidate in Obj.FindObjectsOfType<GlobalPointerController>()){
                            if(candidate && candidate.isActiveAndEnabled && candidate.isInMenuCanvas==room.InMenu && candidate.mousePointer){
                                pointer=candidate;break;
                            }
                        }
                    }
                }
                if(pointer && PaintGamePointer(pointer.mousePointer,mouse,panel))return;
            }catch(Exception e){
                pointer=null;nextPointerSearch=Session.Now+5;
                if(!pointerWarning){pointerWarning=true;Entry.Warn(Loc.T("同游面板改用备用指针","Using fallback pointer"),e);}
            }
            if(panel.Contains(mouse))PaintArrow(mouse);
        }

        static bool PaintGamePointer(UnityEngine.UI.Image image,Vector2 mouse,Rect panel)
        {
            if(!image || !image.isActiveAndEnabled)return false;
            var sprite=image.overrideSprite;
            if(!sprite)sprite=image.sprite;
            if(!sprite)return false;
            var texture=sprite.texture;
            if(!texture)return false;
            var canvas=image.canvas;
            if(!canvas)return false;
            var camera=canvas.renderMode==RenderMode.ScreenSpaceOverlay?null:canvas.worldCamera;
            var t=image.rectTransform;
            var r=image.GetPixelAdjustedRect();
            var lo=RectTransformUtility.WorldToScreenPoint(camera,t.TransformPoint(new Vector3(r.xMin,r.yMin,0)));
            var hi=RectTransformUtility.WorldToScreenPoint(camera,t.TransformPoint(new Vector3(r.xMax,r.yMax,0)));
            float w=hi.x-lo.x,h=hi.y-lo.y;
            // A hidden, stale or unrelated pointer must not displace the click hotspot.
            if(!(w>=8 && w<=256 && h>=8 && h<=256))return false;
            float x=lo.x,y=Screen.height-hi.y;
            if(mouse.x<x-3 || mouse.x>x+w+3 || mouse.y<y-3 || mouse.y>y+h+3)return false;

            // Match Image's trimmed sprite and clip the atlas as in HandOver.ItemIcon.
            var uv=DataUtility.GetOuterUV(sprite);
            var pad=DataUtility.GetPadding(sprite);
            var src=sprite.rect;
            if(!(uv.z>uv.x && uv.w>uv.y && src.width>0 && src.height>0))return false;
            x+=w*pad.x/src.width;y+=h*pad.w/src.height;
            w*=1-(pad.x+pad.z)/src.width;h*=1-(pad.y+pad.w)/src.height;
            if(!(w>0 && h>0))return false;
            float left=Mathf.Max(panel.xMin,x),top=Mathf.Max(panel.yMin,y);
            float right=Mathf.Min(panel.xMax,x+w),bottom=Mathf.Min(panel.yMax,y+h);
            if(right<=left || bottom<=top)return !panel.Contains(mouse);
            float tw=w/(uv.z-uv.x),th=h/(uv.w-uv.y);
            var tint=image.color;
            if(tint.a<.1f)return false;
            GUI.BeginGroup(new Rect(left,top,right-left,bottom-top));
            try{
                GUI.color=tint;
                GUI.DrawTexture(new Rect(x-left-uv.x*tw,y-top-(1-uv.w)*th,tw,th),texture);
            }finally{GUI.EndGroup();}
            return true;
        }

        // The fallback only needs the same solid rectangles used by the panel itself.
        static readonly string[] ArrowRows={
            "#","##","#.#","#..#","#...#","#....#","#.....#","#......#","#.......#",
            "#........#","#.....#####","#..#..#","#.# #..#","##  #..#","#    #..#","     #..#","      ##"
        };
        static void PaintArrow(Vector2 mouse)
        {
            float s=Mathf.Clamp(Screen.height/720f,1,3);
            for(int row=0;row<ArrowRows.Length;row++){
                string line=ArrowRows[row];
                for(int i=0;i<line.Length;){
                    int start=i;char c=line[i++];
                    while(i<line.Length && line[i]==c)i++;
                    if(c!=' ')Fill(new Rect(mouse.x+start*s,mouse.y+row*s,(i-start)*s,s),c=='#'?Pine:Cream);
                }
            }
        }
    }
}
