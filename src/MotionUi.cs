using System.Diagnostics;
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace NeurasSS
{
    internal static class ThemeMotion
    {
        public static Color Mix(Color a,Color b,float t)
        {
            return Color.FromArgb((int)(a.R+(b.R-a.R)*t),(int)(a.G+(b.G-a.G)*t),(int)(a.B+(b.B-a.B)*t));
        }
    }

    // The original PNG is embedded in the EXE. The same circular viewport is used by the app icon.
    internal static class Brand
    {
        public static void Paint(Graphics g, Image photo, int size)
        {
            g.InterpolationMode=InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode=PixelOffsetMode.HighQuality;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            using(var texture=new TextureBrush(photo))
            {
                float scale=size/(photo.Width*.82f);
                using(var transform=new Matrix(scale,0,0,scale,(size-photo.Width*scale)/2,(size-photo.Height*scale)/2))
                    texture.Transform=transform;
                g.FillEllipse(texture,.5f,.5f,size-1f,size-1f);
            }
        }
        public static Bitmap Avatar(int size)
        {
            var result=new Bitmap(size,size);
            using(var stream=typeof(Brand).Assembly.GetManifestResourceStream("NeurasCheck.avatar.png"))
            using(var image=Image.FromStream(stream))
            using(var g=Graphics.FromImage(result)) Paint(g,image,size);
            return result;
        }
    }

    internal sealed partial class WelcomeView : Control
    {
        private readonly Font body=new Font("Segoe UI",10f);
        public bool Busy,English;
        public WelcomeView()
        {
            DoubleBuffered=true;
            SetStyle(ControlStyles.Opaque,true);
            ResizeRedraw=true;
            Dock=DockStyle.Fill;
            BackColor=Palette.Current.Panel;
            Controls.Add(BeginCheck);
            SizeChanged+=(s,e)=>PlaceButton();
            PlaceButton();
        }
        internal void PausePaths(bool pause) {
            if(pause) pathTime.Stop(); else pathTime.Start();
        }
        public void Step() { AdvancePaths(); }
        protected override void OnPaint(PaintEventArgs e) { PaintPaths(e.Graphics); }
        protected override void Dispose(bool disposing)
        {
            if(disposing) { ReleasePaths(); body.Dispose(); }
            base.Dispose(disposing);
        }
        public readonly PillButton BeginCheck=new PillButton {
            Text="Start   →",Width=184,Height=48,Chrome=true,Visible=false,
            FillColor=Palette.Current.Accent,HoverColor=Palette.Current.Hover,
            BackColor=Palette.Current.Panel,ForeColor=Color.White,
            Font=new Font("Segoe UI",11f,FontStyle.Bold),AccessibleName="Start"
        };
        internal long BackgroundBytes { get { return pathBase==null ? 0L : 4L*pathBase.Width*pathBase.Height; } }
        private Size pathSize;
        private Bitmap pathBase, titleImage;
        private Point titleOrigin;
        private Color ink;
        private int cachedTheme=-1;
        private bool wasBusy;
        private readonly Stopwatch pathTime=Stopwatch.StartNew();
        private readonly PointF[][] routes=new PointF[45][];
        private readonly PointF[] trail=new PointF[8];
        private void PlaceButton()
        {
            BeginCheck.Location=new Point((Width-BeginCheck.Width)/2,Height/2+20);
        }
        internal void ReleasePaths()
        {
            ReleaseWord();
            if(pathBase!=null) pathBase.Dispose();
            if(titleImage!=null) titleImage.Dispose();
            pathBase=titleImage=null;
        }
        private void AdvancePaths()
        {
            AdvanceWord();
            int start=Busy ? Height/4 : Math.Max(0,Math.Min(Height/4,wordBounds.Top-50));
            Invalidate(new Rectangle(0,start,Width,Height-start));
        }
        private void BuildPaths()
        {
            ReleasePaths();
            wasBusy=Busy;
            cachedTheme=Palette.Index;
            var palette=Palette.Current;
            ink=palette.IsLight ? palette.Accent : palette.Light;
            var format=System.Drawing.Imaging.PixelFormat.Format32bppPArgb;
            pathSize=ClientSize;
            pathBase=new Bitmap(Width,Height-Height/4,format);
            using(var g=Graphics.FromImage(pathBase)) {
                g.Clear(BackColor);
                g.TranslateTransform(0,-(Height/4));
                g.SmoothingMode=SmoothingMode.AntiAlias;
                for(int i=0;i<routes.Length;i++) {
                    int group=i<16 ? 0 : i<34 ? 1 : 2;
                    float k=group==0 ? i/15f : group==1 ? (i-16)/17f : (i-34)/10f;
                    float y=group==0 ? .29f+.34f*k : group==1 ? .45f+.21f*k : .63f+.20f*k;
                    float end=group==0 ? 1.07f-.31f*k : group==1 ? .56f+.06f*k : .63f-.27f*k;
                    float bend=group==0 ? .53f+.26f*k : group==1 ? .55f+.15f*k : .91f+.1f*k;
                    float mid=group==0 ? .42f+.20f*k : group==1 ? .52f+.42f*k : .66f+.18f*k;
                    var route=routes[i]=new PointF[121];
                    for(int j=0;j<=120;j++) {
                        float t=j/120f,u=1-t;
                        float x=-.02f*u*u*u+3*u*u*t*end*.4f+3*u*t*t*end*.69f+t*t*t*end;
                        float v=y*u*u*u+3*u*u*t*mid+3*u*t*t*bend+t*t*t*1.12f;
                        route[j]=new PointF(x*Width,v*Height);
                    }
                    int alpha=group==0 ? 60-i*2 : group==1 ? 36 : 20;
                    using(var pen=new Pen(Color.FromArgb(alpha,ink),group==0 ? 1.6f : 1f))
                        g.DrawLines(pen,route);
                }
            }
            int labelH=Math.Min(118,Height/3);
            using(var g=Graphics.FromImage(pathBase))
            using(var letters=new GraphicsPath())
            using(var family=new FontFamily("Segoe UI"))
            using(var brush=new LinearGradientBrush(new Rectangle(0,0,Width,labelH),palette.Text,ThemeMotion.Mix(palette.Text,ink,.38f),90f)) {
                g.SmoothingMode=SmoothingMode.AntiAlias;
                g.TranslateTransform(0,-(Height/4));
                int y=Height/2-labelH-20;
                var soft=new Rectangle(Width/10,y,Width*8/10,labelH+124);
                using(var ellipse=new GraphicsPath()) {
                    ellipse.AddEllipse(soft);
                    using(var shade=new PathGradientBrush(ellipse)) {
                        shade.CenterColor=Color.FromArgb(235,BackColor);
                        shade.SurroundColors=new[]{Color.FromArgb(0,BackColor)};
                        g.FillPath(shade,ellipse);
                    }
                }
                float em=Math.Min(Width*.092f,labelH*.89f);
                if(!Busy) {
                    BuildWord(em,y+24+labelH/2);
                    return;
                }
                letters.AddString(English ? "Scanning" : "Идёт проверка",family,(int)FontStyle.Bold,em,PointF.Empty,StringFormat.GenericTypographic);
                var b=letters.GetBounds();
                titleOrigin=new Point((int)((Width-b.Width)/2)-2,(int)(y+24+(labelH-b.Height)/2)-2);
                titleImage=new Bitmap((int)b.Width+6,(int)b.Height+6,format);
                using(var tg=Graphics.FromImage(titleImage)) {
                    tg.SmoothingMode=SmoothingMode.AntiAlias;
                    tg.TranslateTransform(2-b.Left,2-b.Top);
                    tg.FillPath(brush,letters);
                }
                if(Busy) TextRenderer.DrawText(g,English ? "Results will appear in Summary" : "Результаты появятся в сводке",body,
                    new Rectangle(0,Height/2+14,Width,36),palette.Body,TextFormatFlags.HorizontalCenter|TextFormatFlags.PreserveGraphicsTranslateTransform);

            }
        }
        private void PaintPaths(Graphics g)
        {
            if(Width<60 || Height<60) return;
            if(pathBase==null || pathSize!=ClientSize || Busy!=wasBusy || cachedTheme!=Palette.Index) BuildPaths();
            g.CompositingMode=CompositingMode.SourceCopy;
            using(var blank=new SolidBrush(BackColor)) g.FillRectangle(blank,0,0,Width,Height/4);
            g.DrawImageUnscaled(pathBase,0,Height/4);
            g.CompositingMode=CompositingMode.SourceOver;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            double seconds=pathTime.Elapsed.TotalSeconds;
            using(var pen=new Pen(Color.White,1.3f)) {
                for(int i=0;i<routes.Length;i++) {
                    var route=routes[i];
                    double pos=((seconds/(6.0+i%9*.6)+i*.381966)%1)*150-29;
                    int first=Math.Max(0,(int)Math.Ceiling(pos));
                    int last=Math.Min(119,(int)(pos+28));
                    if(last<=first) continue;
                    for(int j=0;j<trail.Length;j++) {
                        double index=Math.Min(119.999,Math.Max(0,pos+4*j));
                        int k=(int)index;
                        float a=(float)(index-k);
                        trail[j]=new PointF(route[k].X+(route[k+1].X-route[k].X)*a,
                            route[k].Y+(route[k+1].Y-route[k].Y)*a);
                    }
                    pen.Width=i<12 ? 2f : 1.35f;
                    pen.Color=Color.FromArgb(i<16 ? 84 : i<34 ? 65 : 40,ink);
                    g.DrawLines(pen,trail);
                }
            }
            if(Busy) g.DrawImageUnscaled(titleImage,titleOrigin);
            else PaintWord(g);
        }
    }

    internal sealed partial class MainForm
    {
        private Panel _dashboard;
        private WelcomeView _welcome;
        private bool _centerStart;
        private bool _dashWanted=true;
        private bool _filterWanted=true;
        private bool _welcomeWanted=true;
        private bool _findingsWanted=true;
        private static void SetVisible(Control control, bool visible)
        {
            if (control == null) return;
            if (control.Parent != null && control.Parent.Visible && control.Visible == visible) return;
            control.Visible = visible;
        }
        private static void SetEnabled(Control control, bool enabled)
        {
            if (control != null && control.Enabled != enabled) control.Enabled = enabled;
        }
        private void UpdateWelcome()
        {
            bool show=_activeTab==0 && _lastReport==null;
            bool initial=_lastReport==null && !_scanning && !_stopped;
            if(_lastReport==null) for(int i=1;i<=4;i++) SetEnabled(_navTabs[i],false);
            else SetEnabled(_navTabs[4],!_lastReport.Options.PythonOnly);
            if(_welcome.Busy!=_scanning) { _welcome.Busy=_scanning; _welcome.Invalidate(); }
            _centerStart=show && !_scanning;
            SetVisible(_welcome.BeginCheck,_centerStart);
            SetVisible(_btnScan,!_centerStart);
            if(_activeTab<=4)
            {
                bool dash=!initial;
                if(_dashWanted!=dash) { _dashWanted=dash; _dashboard.Visible=dash; _tablePageLayoutDirty=true; }
                if(_welcomeWanted!=show) { _welcomeWanted=show; _welcome.Visible=show; if(!show) _welcome.ReleasePaths(); _tablePageLayoutDirty=true; }
                bool findings=_activeTab==0 && !show;
                if(_findingsWanted!=findings) { _findingsWanted=findings; _lvFindings.Visible=findings; _tablePageLayoutDirty=true; }
                bool filter=!show;
                if(_filterWanted!=filter) { _filterWanted=filter; _filterBar.Visible=filter; _tablePageLayoutDirty=true; }
            }
        }
    }
}
