using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace NeurasSS {
    internal sealed partial class MainForm {
        private ScrollIntro _intro;
        private void ShowIntro() {
            if(_intro!=null) return;
            _intro=new ScrollIntro(_english,FinishIntro,PrepareHome);
            _intro.Bounds=ClientRectangle;
            Controls.Add(_intro);
            _intro.BringToFront();
            ClientSizeChanged+=SizeIntro;
            Shown+=FocusIntro;
            if(Visible) _intro.Focus();
        }
        private void FocusIntro(object sender,EventArgs e) {
            if(_intro!=null) _intro.Focus();
        }
        private void SizeIntro(object sender,EventArgs e) {
            if(_intro!=null && WindowState!=FormWindowState.Minimized)
                _intro.Size=ClientSize;
        }
        private Bitmap PrepareHome() {
            _welcome.PausePaths(true);
            var frame=new Bitmap(ClientSize.Width,ClientSize.Height,PixelFormat.Format32bppPArgb);
            try {
                using(var g=Graphics.FromImage(frame)) g.Clear(BackColor);
                foreach(var c in new Control[]{_header,_navPanel,_tablePage})
                    if(c.Visible && c.Width>0 && c.Height>0) c.DrawToBitmap(frame,c.Bounds);
                return frame;
            } catch {
                frame.Dispose();
                throw;
            }
        }
        private void FinishIntro() {
            var old=_intro;
            _intro=null;
            Shown-=FocusIntro;
            ClientSizeChanged-=SizeIntro;
            _welcome.PausePaths(false);
            old.Dispose();
            _welcome.BeginCheck.Focus();
        }
        protected override void OnMouseWheel(MouseEventArgs e) {
            if(_intro!=null) { if(e.Delta<0) _intro.Reveal(); return; }
            base.OnMouseWheel(e);
        }
    }

    internal sealed class ScrollIntro : Control {
        readonly Stopwatch time=Stopwatch.StartNew();
        readonly Stopwatch slide=new Stopwatch();
        readonly Action done;
        readonly bool english;
        readonly Font ribbonFont=new Font("Segoe UI",12,FontStyle.Bold,GraphicsUnit.Pixel);
        Bitmap scene,home;
        readonly Func<Bitmap> capture;
        internal const int Duration=890;
        internal int Travel { get; private set; }
        bool precise;
        internal void SetPaused(bool paused) {
            if(home==null) return;
            if(paused) {
                slide.Stop();
                if(precise) Win32Native.EndHighResTimer();
                precise=false;
            } else {
                if(!precise) precise=Win32Native.BeginHighResTimer();
                slide.Start();
            }
        }
        int downY=-1;
        internal bool Sliding { get { return slide.IsRunning; } }
        public ScrollIntro(bool en,Action finish,Func<Bitmap> snapshot) {
            capture=snapshot;
            english=en;
            done=finish;
            SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|
                ControlStyles.ResizeRedraw|ControlStyles.Opaque|ControlStyles.Selectable,true);
            BackColor=Palette.Current.Main;
            AccessibleName=en ? "Scroll down" : "Прокрутите вниз";
            AccessibleRole=AccessibleRole.PushButton;
            TabStop=true;
        }
        Rectangle Hint { get { return new Rectangle(Width/2-160,(int)(Height*.57),320,(int)(Height*.20)); } }
        protected override void OnMouseWheel(MouseEventArgs e) {
            if(e.Delta<0) Reveal();
        }
        protected override void OnMouseDown(MouseEventArgs e) {
            if(e.Button==MouseButtons.Left) { downY=e.Y; Focus(); }
        }
        protected override void OnMouseMove(MouseEventArgs e) {
            Cursor=Hint.Contains(e.Location) ? Cursors.Hand : Cursors.Default;
            if(downY>=0 && e.Button==MouseButtons.Left && downY-e.Y>38) Reveal();
        }
        protected override void OnMouseUp(MouseEventArgs e) {
            if(e.Button==MouseButtons.Left && downY>=0 && Hint.Contains(e.Location)) Reveal();
            downY=-1;
        }
        internal void Reveal() {
            if(home!=null || IsDisposed) return;
            downY=-1;
            Capture=false;
            try { home=capture(); }
            catch(ArgumentException) { done(); return; }
            catch(OutOfMemoryException) { done(); return; }
            SetPaused(false);
        }
        internal static double Ease(double t) {
            return .5-.5*Math.Cos(Math.PI*Math.Max(0,Math.Min(1,t)));
        }
        internal void Step() {
            if(Sliding) {
                double t=slide.Elapsed.TotalMilliseconds/Duration;
                if(t>=1 || home.Size!=ClientSize) { done(); return; }
                int next=(int)Math.Round(Height*Ease(t));
                if(next!=Travel) {
                    Travel=next;
                    Invalidate();
                }
                return;
            }
            Invalidate(new Rectangle(0,(int)(Height*.57),Width,Height-(int)(Height*.57)));
        }
        void BuildScene() {
            if(scene!=null) scene.Dispose();
            scene=new Bitmap(Width,Height,PixelFormat.Format32bppPArgb);
            var p=Palette.Current;
            int x=Width/2,y=(int)(Height*.42);
            using(var g=Graphics.FromImage(scene)) {
                g.Clear(p.Main);
                g.SmoothingMode=SmoothingMode.AntiAlias;
                using(var halo=new GraphicsPath()) {
                    halo.AddEllipse(x-Height,y-Height*.76f,Height*2,Height*1.52f);
                    using(var light=new PathGradientBrush(halo)) {
                        light.CenterColor=Color.FromArgb(p.Paths?32:48,p.Light);
                        light.SurroundColors=new[]{Color.FromArgb(0,p.Light)};
                        g.FillPath(light,halo);
                    }
                }
                using(var line=new Pen(Color.FromArgb(12,p.Text))) {
                    for(int i=x%60;i<Width;i+=60) g.DrawLine(line,i,0,i,Height);
                    for(int i=y%60;i<Height;i+=60) g.DrawLine(line,0,i,Width,i);
                }
                int radius=Math.Min(64,Height/12);
                int cy=(int)(Height*.255);
                using(var logo=Brand.Avatar(2*radius)) g.DrawImageUnscaled(logo,x-radius,cy-radius);
                using(var edge=new Pen(Color.FromArgb(95,p.Light),1.4f)) {
                    g.DrawEllipse(edge,x-radius-5,cy-radius-5,2*radius+10,2*radius+10);
                    edge.Color=Color.FromArgb(22,p.Light);
                    g.DrawEllipse(edge,x-radius-12,cy-radius-12,2*radius+24,2*radius+24);
                }
                using(var family=new FontFamily("Segoe UI"))
                using(var title=new GraphicsPath())
                using(var fmt=StringFormat.GenericTypographic)
                using(var shift=new Matrix()) {
                    title.AddString("NeurasCheck",family,(int)FontStyle.Bold,Math.Min(Width*.107f,Height*.17f),PointF.Empty,fmt);
                    var b=title.GetBounds();
                    shift.Translate(x-b.Width/2-b.X,Height*.46f-b.Height/2-b.Y);
                    title.Transform(shift);
                    using(var paint=new LinearGradientBrush(title.GetBounds(),p.Text,ThemeMotion.Mix(p.Text,p.Light,p.Paths?.4f:.74f),75f))
                        g.FillPath(paint,title);
                }
                using(var f=new Font("Segoe UI",14,FontStyle.Regular,GraphicsUnit.Pixel)) {
                    var r=Hint;
                    r.Height=38;
                    TextRenderer.DrawText(g,english ? "S C R O L L    D O W N" : "П Р О К Р У Т И Т Е    В Н И З",f,r,p.Body,
                        TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
                }
            }
        }
        protected override void OnPaint(PaintEventArgs e) {
            if(Width<2 || Height<2) return;
            if(scene==null || scene.Size!=ClientSize) BuildScene();
            var g=e.Graphics;
            var p=Palette.Current;
            // The overlay stays fixed. Composite the two surfaces without triggering child layout.
            var cover=g.Save();
            if(home!=null && Travel>0) {
                int seam=Math.Max(0,Height-Travel);
                int depth=(int)Math.Round(seam*.16);
                g.CompositingMode=CompositingMode.SourceCopy;
                g.SetClip(new Rectangle(0,seam,Width,Height-seam),CombineMode.Intersect);
                g.DrawImageUnscaled(home,0,depth);
                g.Restore(cover);
                cover=g.Save();
                if(seam==0) { g.Restore(cover); return; }
                g.SetClip(new Rectangle(0,0,Width,seam),CombineMode.Intersect);
                g.TranslateTransform(0,-Travel);
            }
            g.DrawImageUnscaled(scene,0,0);
            if(Travel>=Height*.97f) { g.Restore(cover); return; }
            g.SmoothingMode=SmoothingMode.AntiAlias;
            double seconds=time.Elapsed.TotalSeconds;
            int x=Width/2,y=Hint.Top+58+(int)(5*Math.Sin(seconds*3));
            using(var arrow=new Pen(p.Light,2)) {
                arrow.StartCap=arrow.EndCap=LineCap.Round;
                g.DrawLine(arrow,x,y-10,x,y+11);
                g.DrawLine(arrow,x-8,y+3,x,y+11);
                g.DrawLine(arrow,x+8,y+3,x,y+11);
            }
            var state=g.Save();
            g.TranslateTransform(x,Height*.87f);
            g.RotateTransform(-3f);
            using(var bg=new SolidBrush(ThemeMotion.Mix(p.Main,p.Light,.09f)))
            using(var edge=new Pen(Color.FromArgb(56,p.Light)))
            using(var letters=new SolidBrush(p.Body))
            using(var star=new SolidBrush(p.Light))
            using(var format=new StringFormat { Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center }) {
                g.FillRectangle(bg,-Width,-24,Width*2,48);
                g.DrawLine(edge,-Width,-24,Width,-24);
                g.DrawLine(edge,-Width,24,Width,24);
                var items=english ? EnglishItems : RussianItems;
                int pitch=212;
                float phase=(float)(seconds*36%(pitch*items.Length));
                for(int i=-Width/pitch-1;i<=Width/pitch+items.Length+1;i++) {
                    float at=i*pitch-phase;
                    g.DrawString(items[(i%items.Length+items.Length)%items.Length],ribbonFont,letters,at,0,format);
                    g.DrawString("✦",ribbonFont,star,at+pitch/2,0,format);
                }
            }
            g.Restore(state);
            g.Restore(cover);
        }
        static readonly string[] RussianItems={"N E U R A S C H E C K","М О Д Ы","S H A - 2 5 6","Д Р А Й В Е Р Ы","M I N E C R A F T"};
        static readonly string[] EnglishItems={"N E U R A S C H E C K","M O D S","S H A - 2 5 6","D R I V E R S","M I N E C R A F T"};
        protected override void Dispose(bool disposing) {
            if(disposing) {
                SetPaused(true);
                if(home!=null) home.Dispose();
                home=null;
                if(scene!=null) scene.Dispose();
                ribbonFont.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
