using Loc=TogetherNotice.LocalText;
using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Text;
using System.Windows.Forms;
using TogetherNotice;

namespace TaoyuanLauncher
{
    internal sealed class SupportPainter : SupportPage
    {
        readonly Graphics g;
        internal SupportPainter(Graphics graphics){g=graphics;g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;}
        static Color Swatch(int rgb)=>Color.FromArgb(255,(rgb>>16)&255,(rgb>>8)&255,rgb&255);
        int previous=-1;
        SolidBrush brush;
        SolidBrush Ink(int rgb){
            if(previous!=rgb){if(brush!=null)brush.Dispose();brush=new SolidBrush(Swatch(rgb));previous=rgb;}
            return brush;
        }
        protected override void Rect(int x,int y,int w,int h,int rgb)=>g.FillRectangle(Ink(rgb),x,y,w,h);
        protected override void Type(int x,int y,int w,int h,string text,int px,int rgb,bool bold=false,bool center=false){
            using(var f=new Font("Microsoft YaHei UI",px,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel))
            using(var format=(StringFormat)StringFormat.GenericTypographic.Clone()){
                format.Alignment=center?StringAlignment.Center:StringAlignment.Near;
                format.LineAlignment=StringAlignment.Center;
                format.FormatFlags=StringFormatFlags.NoWrap;
                float measured=g.MeasureString(text,f,2048,format).Width;
#if METRICS
                if(measured>w)Console.WriteLine("over "+measured+" for "+w+" : "+text);
#endif
                if(measured>w&&px>12){Type(x,y,w,h,text,px-1,rgb,bold,center);return;}
                g.DrawString(text,f,Ink(rgb),new RectangleF(x,y,w,h),format);
            }
        }
        internal static void Draw(Graphics g,Cause kind,Choice hover,Choice selected,bool error){
            var art=new SupportPainter(g);
            try{art.PaintPage(kind,true,hover,selected,error);}
            finally{if(art.brush!=null)art.brush.Dispose();}
        }
    }

    internal sealed class LicenseSurface:Control
    {
        readonly Cause kind;
        readonly Action close;
        SupportPage.Choice hover,down,keyboard;
        bool error;
        internal LicenseSurface(Cause issue,Action dismiss){
            kind=issue;close=dismiss;Dock=DockStyle.Fill;
            AccessibleName=Loc.T("联机错误。","Multiplayer error.")+SupportPage.Reason(kind)+SupportPage.Advice(kind);
            SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.Selectable,true);
            TabStop=true;
        }
        protected override void OnPaint(PaintEventArgs e){
            SupportPainter.Draw(e.Graphics,kind,hover,keyboard,error);
        }
        void Pick(SupportPage.Choice action){
            if(action==SupportPage.Choice.Back){close();return;}
            string url=SupportPage.Url(action);
            if(url==null)return;
            try{Process.Start(new ProcessStartInfo(url){UseShellExecute=true});}
            catch(Exception){error=true;Invalidate();}
        }
        protected override void OnMouseMove(MouseEventArgs e){
            var current=SupportPage.Hit(e.X,e.Y);
            if(current!=hover){
                hover=current;
                Cursor=hover==SupportPage.Choice.None?Cursors.Default:Cursors.Hand;
                Invalidate();
            }
            base.OnMouseMove(e);
        }
        protected override void OnMouseLeave(EventArgs e){hover=SupportPage.Choice.None;Invalidate();base.OnMouseLeave(e);}
        protected override void OnMouseDown(MouseEventArgs e){
            base.OnMouseDown(e);
            if(e.Button==MouseButtons.Left){down=SupportPage.Hit(e.X,e.Y);Capture=true;Focus();}
        }
        protected override void OnMouseUp(MouseEventArgs e){
            base.OnMouseUp(e);
            if(e.Button!=MouseButtons.Left)return;
            Capture=false;var action=down;down=SupportPage.Choice.None;
            if(action==SupportPage.Hit(e.X,e.Y))Pick(action);
        }
        protected override bool ProcessCmdKey(ref Message msg,Keys key){
            if(key==Keys.Escape){close();return true;}
            if(key==Keys.Tab||key==(Keys.Tab|Keys.Shift)||key==Keys.Left||key==Keys.Right){
                int d=key==Keys.Tab||key==Keys.Right?1:-1;
                keyboard=keyboard==SupportPage.Choice.None?SupportPage.Choice.Back:(SupportPage.Choice)(1+((int)keyboard-1+d+3)%3);
                Invalidate();return true;
            }
            if(key==Keys.Enter||key==Keys.Space){Pick(keyboard==SupportPage.Choice.None?SupportPage.Choice.Back:keyboard);return true;}
            return base.ProcessCmdKey(ref msg,key);
        }
    }
}
