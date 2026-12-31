using Loc=TogetherNotice.LocalText;
using System;
using UnityEngine;
using TogetherNotice;
using Choice=TogetherNotice.SupportPage.Choice;

namespace TaoyuanTogether
{
    internal sealed partial class Panel
    {
        sealed class InGamePage:SupportPage
        {
            readonly Panel owner;
            internal InGamePage(Panel view){owner=view;}
            static Color Tone(int rgb)=>C((rgb>>16)&255,(rgb>>8)&255,rgb&255);
            protected override void Rect(int x,int y,int w,int h,int rgb)=>owner.Box(x,y,w,h,Tone(rgb));
            protected override void Type(int x,int y,int w,int h,string value,int px,int rgb,bool bold=false,bool center=false){
                if(!bold&&!center)owner.ChatRun(x,y,w,h,value,px,Tone(rgb),false);
                else owner.Text(x,y,w,h,value,px,Tone(rgb),center,bold);
            }
        }
        Cause failedCheck,waiting;
        Choice pressed;
        InGamePage notice;
        bool linkError;
        internal void LicenseNotice(Exception error,bool afterReturn=false){
            if(error is not LicenseFailure failure)return;
            if(afterReturn){waiting=failure.Kind;return;}
            Present(failure.Kind);
        }
        void Present(Cause issue){
            if(!Open||quickChat)Show();
            failedCheck=issue;waiting=Cause.None;linkError=false;
            hot=0;pressed=Choice.None;deferredKey=KeyCode.None;
            Focus(WriteTo.None);
        }
        void BackFromNotice(){
            failedCheck=Cause.None;pressed=Choice.None;hot=0;PickFocus();
        }
        bool LicenseInput(){
            if(waiting!=Cause.None&&room.InMenu&&!Profiles.InVisit)Present(waiting);
            if(!Open||failedCheck==Cause.None)return false;
            if(Input.GetKeyDown(KeyCode.Escape)||Input.GetKeyDown(KeyCode.Return)||Input.GetKeyDown(KeyCode.KeypadEnter))BackFromNotice();
            else if(HotKey(KeyCode.F2,KeyCode.F8))Hide();
            return true;
        }
        void DrawLicense(Event evt){
            const int w=SupportPage.Width,h=SupportPage.Height;
            scale=Mathf.Min(1.75f,Mathf.Min((Screen.width-40f)/w,(Screen.height-42f)/h));
            x0=Mathf.Round((Screen.width-w*scale)/2);
            y0=Mathf.Round((Screen.height-h*scale)/2);
            var pos=evt.mousePosition;
            var action=SupportPage.Hit((pos.x-x0)/scale,(pos.y-y0)/scale);
            if(evt.type==EventType.MouseDown&&evt.button==0){
                pressed=action;evt.Use();return;
            }
            if(evt.type==EventType.MouseUp&&evt.button==0){
                var saved=pressed;pressed=Choice.None;evt.Use();
                if(!Application.isFocused||action!=saved)return;
                if(action==Choice.Back){BackFromNotice();return;}
                string destination=SupportPage.Url(action);
                if(destination!=null){
                    // No browser action on error, hover, remote text or keyboard focus.
                    try{Application.OpenURL(destination);}catch(Exception e){Entry.Warn(Loc.T("打开说明链接","Open help link"),e);linkError=true;}
                }
                return;
            }
            if(evt.type!=EventType.Repaint)return;
            Fill(new Rect(0,0,Screen.width,Screen.height),Veil);
            Box(6,8,w,h,Tag);Box(-3,-3,w+6,h+6,Pine);
            notice??=new InGamePage(this);
            notice.PaintPage(failedCheck,false,action,Choice.None,linkError);
            DrawPanelPointer(evt,w,h);
        }
    }
}