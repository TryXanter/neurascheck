using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace NeurasSS {
    internal sealed partial class MainForm {
        private PageSlide _pageSlide;
        private void EndPageSlide() {
            var old=_pageSlide;
            _pageSlide=null;
            if(old!=null) old.Dispose();
        }
        private static Bitmap Snapshot(Control page) {
            if(page==null || !page.Visible || page.Width<2 || page.Height<2 ||
               (long)page.Width*page.Height>9000000) return null;
            Bitmap frame=null;
            try {
                frame=new Bitmap(page.Width,page.Height,PixelFormat.Format32bppRgb);
                page.DrawToBitmap(frame,page.ClientRectangle);
                return frame;
            } catch(Exception ex) {
                if(frame!=null) frame.Dispose();
                if(!(ex is ArgumentException || ex is OutOfMemoryException ||
                    ex is System.Runtime.InteropServices.ExternalException || ex is InvalidOperationException)) throw;
                return null;
            }
        }
        private void AnimateTab(int index) {
            if(_intro!=null || index==_activeTab || !_navTabs[index].Enabled) return;
            int previous=_activeTab;
            if(_pageSlide!=null && _pageSlide.FromIndex==index) {
                var reverse=_pageSlide;
                _pageSlide=null;
                try {
                    SwitchTab(index);
                    if(!_lampTimer.Enabled) return;
                    reverse.Reverse(previous);
                    _pageSlide=reverse;
                    _lampTime.Restart();
                } finally { if(_pageSlide==null) reverse.Dispose(); }
                return;
            }
            Control current=_pageSlide!=null ? (Control)_pageSlide :
                previous<=4 ? _tablePage : _auxPage;
            Bitmap from=Snapshot(current),to=null;
            try {
                SwitchTab(index);
                if(from==null || !_lampTimer.Enabled) return;
                Control next=index<=4 ? _tablePage : _auxPage;
                if(next.ClientSize!=from.Size) return;
                to=Snapshot(next);
                if(to==null) return;
                _pageSlide=new PageSlide(from,to,index>previous ? 1 : -1) {
                    Bounds=next.Bounds, BackColor=BackColor, FromIndex=previous
                };
                from=to=null;
                Controls.Add(_pageSlide);
                _pageSlide.BringToFront();
                _lampTime.Restart();
            } finally {
                if(from!=null) from.Dispose();
                if(to!=null) to.Dispose();
            }
        }
    }

    // Only the content changes. The navigation and header remain live during the slide.
    internal sealed class PageSlide : Control {
        Bitmap outgoing,incoming;
        int direction;
        internal int FromIndex;
        float start;
        internal void Reverse(int previous) {
            var temp=incoming;
            incoming=outgoing;
            outgoing=temp;
            FromIndex=previous;
            direction=-direction;
            start=fraction=1f-fraction;
            Invalidate();
        }
        readonly LinearGradientBrush shadow;
        float fraction;
        public PageSlide(Bitmap from,Bitmap to,int sign) {
            outgoing=from; incoming=to; direction=sign;
            shadow=new LinearGradientBrush(new Rectangle(0,0,44,1),Color.Transparent,Color.Black,0f);
            shadow.InterpolationColors=new ColorBlend {
                Positions=new[]{0f,.65f,.97f,1f},
                Colors=new[]{Color.FromArgb(0,Color.Black),Color.FromArgb(14,Color.Black),Color.FromArgb(44,Color.Black),Color.FromArgb(56,Color.Black)}
            };
            TabStop=false;
            SetStyle(ControlStyles.Selectable,false);
            SetStyle(ControlStyles.Opaque|ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|
                ControlStyles.OptimizedDoubleBuffer,true);
        }
        internal void Advance(float time) {
            fraction=start+(1f-start)*(float)ScrollIntro.Ease(time);
            Invalidate();
        }
        protected override void OnPaint(PaintEventArgs e) {
            var g=e.Graphics;
            if(fraction<=0) { g.DrawImageUnscaled(outgoing,0,0); return; }
            if(fraction>=1) { g.DrawImageUnscaled(incoming,0,0); return; }
            // Slide the new page over the old one; both crops meet at a single edge.
            int shown=(int)Math.Round(Width*fraction);
            int edge=direction>0 ? Width-shown : shown;
            int drift=Math.Min(Width/16,72);
            int leave=(int)Math.Round(drift*fraction);
            int enter=drift-leave;
            g.CompositingMode=CompositingMode.SourceCopy;
            if(direction>0) {
                CopyStrip(g,outgoing,0,leave,Width-shown);
                CopyStrip(g,incoming,edge,edge-enter,shown);
            } else {
                CopyStrip(g,incoming,0,enter,shown);
                CopyStrip(g,outgoing,edge,edge-leave,Width-shown);
            }
            if(shown>0 && shown<Width) {
                g.CompositingMode=CompositingMode.SourceOver;
                var state=g.Save();
                g.TranslateTransform(edge,0);
                g.ScaleTransform(direction,1);
                g.TranslateTransform(-44,0);
                g.FillRectangle(shadow,0,0,44,Height);
                g.Restore(state);
            }
        }
        void CopyStrip(Graphics g,Bitmap frame,int x,int src,int width) {
            if(width>0) g.DrawImage(frame,new Rectangle(x,0,width,Height),src,0,width,Height,GraphicsUnit.Pixel);
        }
        protected override void Dispose(bool disposing) {
            if(disposing) {
                outgoing.Dispose(); incoming.Dispose(); shadow.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
