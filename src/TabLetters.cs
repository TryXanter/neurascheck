using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace NeurasSS
{
    internal sealed partial class MainForm
    {
        private readonly Stopwatch letterClock=Stopwatch.StartNew();
        private long lastLetterFrame;
        internal static Font TabFont()
        {
            var font=new Font("Bahnschrift",15f,FontStyle.Bold,GraphicsUnit.Pixel);
            if(font.Name.StartsWith("Bahnschrift")) return font;
            font.Dispose();
            return new Font("Segoe UI",14f,FontStyle.Bold,GraphicsUnit.Pixel);
        }
        private void StepLetters()
        {
            var grid=_navTabs[0].Parent;
            if(grid==null || !grid.Visible) return;
            long now=letterClock.ElapsedMilliseconds;
            float dt=Math.Min(100,now-lastLetterFrame);
            lastLetterFrame=now;
            Point p=grid.PointToClient(MousePosition);
            bool inside=grid.ClientRectangle.Contains(p) && (ContainsFocus || Form.ActiveForm==this);
            float sweep=(now%11000)/11000f*(grid.Width+180)-90;
            foreach(var tab in _navTabs) {
                bool over=inside && tab.Bounds.Contains(p);
                tab.AdvanceLetters(over ? p.X-tab.Left : -1000,p.Y-tab.Top,sweep-tab.Left,dt);
            }
        }
    }

    internal sealed partial class PillButton
    {
        private string layoutText;
        private Font layoutFont;
        private int layoutWidth;
        private string[] glyph;
        private float[] left,center,lift;
        private float beam=-1000, glowX, glow, hopX, hopMs=500;
        private static readonly StringFormat LetterFormat=MakeFormat();
        private static StringFormat MakeFormat()
        {
            var fmt=StringFormat.GenericTypographic;
            fmt.FormatFlags|=StringFormatFlags.MeasureTrailingSpaces | StringFormatFlags.NoWrap;
            return fmt;
        }
        private void ArrangeLetters(Graphics g)
        {
            if(layoutText==Text && layoutWidth==Width && layoutFont==Font) return;
            layoutText=Text; layoutWidth=Width; layoutFont=Font;
            int n=Text.Length;
            glyph=new string[n]; left=new float[n]; center=new float[n]; lift=new float[n];
            float x=0;
            for(int i=0;i<n;i++) {
                glyph[i]=Text[i].ToString();
                float w=g.MeasureString(glyph[i],Font,PointF.Empty,LetterFormat).Width;
                left[i]=x; center[i]=x+w*.5f;
                x+=w+.65f;
            }
            float offset=(Width-x+.65f)/2;
            for(int i=0;i<n;i++) { left[i]+=offset; center[i]+=offset; }
        }
        private void Hop(float x) { hopX=x; hopMs=0; }
        internal void AdvanceLetters(float x,float y,float sweep,float ms)
        {
            if(center==null || center.Length==0) return;
            bool hot=x>=left[0]-6 && x<=Width-left[0]+6 && Math.Abs(y-Height*.5f)<=13;
            bool moving=hot ? glow<.999f || Math.Abs(x-glowX)>.05f : glow>0;
            bool redraw=moving || hopMs<380 || (Enabled && (Math.Abs(beam-Width*.5f)<80 || Math.Abs(sweep-Width*.5f)<80));
            beam=sweep;
            if(!redraw) return;
            float ease=1f-(float)Math.Exp(-ms/58);
            if(hot) glowX=glow<.02f ? x : glowX+(x-glowX)*ease;
            glow+=((hot ? 1f : 0f)-glow)*ease;
            if(!hot && glow<.004f) glow=0;
            hopMs+=ms;
            for(int i=0;i<lift.Length;i++) {
                float d=(center[i]-glowX)/13f;
                float goal=hot ? (float)Math.Exp(-d*d) : 0;
                lift[i]+=(goal-lift[i])*ease;
                if(glow==0) lift[i]=0;
            }
            Invalidate();
        }
        private void PaintLetters(Graphics g)
        {
            g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            ArrangeLetters(g);
            var p=Palette.Current;
            Color highlight=p.Light;
            float baseline=(Height-Font.GetHeight(g))/2f+1;
            if(glow>0) {
                using(var halo=new GraphicsPath()) {
                    halo.AddEllipse(glowX-30,Height*.5f-17,60,31);
                    using(var light=new PathGradientBrush(halo)) {
                        light.CenterColor=Color.FromArgb((int)(glow*(Enabled?67:30)),highlight);
                        light.SurroundColors=new[]{Color.FromArgb(0,highlight)};
                        g.FillPath(light,halo);
                    }
                }
            }
            using(var paint=new SolidBrush(ForeColor)) {
                for(int i=0;i<glyph.Length;i++) {
                    if(glyph[i]==" ") continue;
                    float t=(hopMs-Math.Abs(center[i]-hopX)*1.4f)/245f;
                    float jump=t>0 && t<1 ? (float)Math.Sin(t*Math.PI)*4 : 0;
                    float up=Math.Min(6.5f,(Enabled ? 4.3f : 2f)*lift[i]+jump);
                    float ray=Enabled ? .42f*Math.Max(0,1-Math.Abs(beam-center[i])/35f) : 0;
                    float intensity=Math.Min(1,ray+lift[i]+glow*.21f+jump*.2f);
                    paint.Color=ThemeMotion.Mix(Enabled ? ForeColor : p.Disabled,highlight,Enabled ? intensity : intensity*.4f);
                    g.DrawString(glyph[i],Font,paint,left[i],baseline-up,LetterFormat);
                }
            }
        }
    }
}
