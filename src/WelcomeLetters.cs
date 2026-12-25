using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace NeurasSS
{
    internal sealed partial class WelcomeView
    {
        const string Word="NeurasCheck";
        readonly GraphicsPath[] shapes=new GraphicsPath[Word.Length];
        readonly float[] centres=new float[Word.Length];
        readonly float[] offsets=new float[Word.Length];
        internal Rectangle wordBounds;
        Point pointer=new Point(-1,-1);
        float lightX, strength, clickX, unit;
        long lastFrame, clickAt=-1000;
        PathGradientBrush aura;
        LinearGradientBrush idleBeam;
        ColorBlend beamColors;
        GraphicsPath outline;

        void ReleaseWord()
        {
            for(int i=0;i<shapes.Length;i++) {
                if(shapes[i]!=null) shapes[i].Dispose();
                shapes[i]=null;
            }
            if(outline!=null) outline.Dispose();
            if(idleBeam!=null) idleBeam.Dispose();
            outline=null;
            idleBeam=null;
            if(aura!=null) aura.Dispose();
            aura=null;
            wordBounds=Rectangle.Empty;
            strength=0;
            clickAt=-1000;
        }

        void BuildWord(float em,int mid)
        {
            float x=0,top=float.MaxValue,bottom=float.MinValue;
            using(var font=MainForm.TabFont())
            using(var family=font.FontFamily)
            using(var fmt=StringFormat.GenericTypographic) {
                for(int i=0;i<Word.Length;i++) {
                    var path=shapes[i]=new GraphicsPath(FillMode.Winding);
                    path.AddString(Word[i].ToString(),family,(int)FontStyle.Bold,em,PointF.Empty,fmt);
                    var box=path.GetBounds();
                    using(var m=new Matrix()) {
                        m.Translate(x-box.Left,0);
                        path.Transform(m);
                    }
                    x+=box.Width;
                    if(i+1<Word.Length) x+=em*.079f;
                    top=Math.Min(top,box.Top);
                    bottom=Math.Max(bottom,box.Bottom);
                }
            }
            unit=em;
            wordBounds=Rectangle.Round(new RectangleF((Width-x)*.5f,mid-(bottom-top)*.5f,x,bottom-top));
            using(var m=new Matrix()) {
                m.Translate((Width-x)*.5f,mid-(top+bottom)*.5f);
                for(int i=0;i<shapes.Length;i++) {
                    shapes[i].Transform(m);
                    var box=shapes[i].GetBounds();
                    centres[i]=box.Left+box.Width*.5f;
                }
            }
            using(var ellipse=new GraphicsPath()) {
                ellipse.AddEllipse(-em,-em*.72f,2*em,em*1.44f);
                aura=new PathGradientBrush(ellipse);
                aura.SurroundColors=new[]{Color.FromArgb(0,ink)};
            }
            outline=new GraphicsPath(FillMode.Winding);
            foreach(var shape in shapes) outline.AddPath(shape,false);
            var text=Palette.Current.Text;
            var shade=ThemeMotion.Mix(text,Palette.Current.Muted,.48f);
            var edge=ThemeMotion.Mix(text,shade,.68f);
            beamColors=new ColorBlend {
                Positions=new[]{0f,.425f,.5f,.575f,1f},
                Colors=new[]{shade,edge,ThemeMotion.Mix(edge,ink,.55f),edge,shade}
            };
            idleBeam=new LinearGradientBrush(new PointF(-10*unit,mid+3.2f*unit),
                new PointF(10*unit,mid-3.2f*unit),shade,shade);
            idleBeam.WrapMode=WrapMode.TileFlipX;
            idleBeam.InterpolationColors=beamColors;
            lastFrame=pathTime.ElapsedMilliseconds;
            AdvanceWord();
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            pointer=e.Location;
            base.OnMouseMove(e);
        }
        protected override void OnMouseLeave(EventArgs e)
        {
            pointer=new Point(-1,-1);
            base.OnMouseLeave(e);
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if(!Busy && e.Button==MouseButtons.Left && wordBounds.Contains(e.Location)) {
                clickX=e.X;
                clickAt=pathTime.ElapsedMilliseconds;
            }
            base.OnMouseDown(e);
        }
        void AdvanceWord()
        {
            if(Busy || wordBounds.IsEmpty) return;
            long now=pathTime.ElapsedMilliseconds;
            UpdateWord(pointer,now,Math.Min(100,now-lastFrame));
            lastFrame=now;
        }
        internal void UpdateWord(Point at,long now,long dt)
        {
            var hit=wordBounds;
            hit.Inflate(5,(int)(unit*.2f));
            bool hot=hit.Contains(at);
            float ease=1f-(float)Math.Exp(-dt/60f);
            if(hot) lightX=strength<.01f ? at.X : lightX+(at.X-lightX)*ease;
            strength+=((hot ? 1f : 0f)-strength)*ease;
            if(!hot && strength<.005f) strength=0;
            for(int i=0;i<centres.Length;i++) {
                float d=(centres[i]-lightX)/(.68f*unit);
                float t=(now-clickAt-Math.Abs(centres[i]-clickX)*.53f)/295f;
                float jump=t>0 && t<1 ? (float)Math.Sin(t*Math.PI) : 0;
                offsets[i]=unit*(.14f*strength*(float)Math.Exp(-d*d)+.105f*jump);
            }
        }
        void PaintWord(Graphics g)
        {
            var p=Palette.Current;
            float mid=wordBounds.Top+wordBounds.Height*.5f;
            if(strength>0) {
                aura.ResetTransform();
                aura.TranslateTransform(lightX,mid);
                aura.CenterColor=Color.FromArgb((int)(strength*90),ink);
                g.FillRectangle(aura,lightX-unit,mid-unit*.72f,2*unit,unit*1.44f);
            }
            float sweep=wordBounds.Left-unit+(wordBounds.Width+2*unit)*(pathTime.ElapsedMilliseconds%7200)/7200f;
            float beam=sweep+(lightX-sweep)*strength;
            idleBeam.ResetTransform();
            idleBeam.TranslateTransform(beam,0);
            if(strength==0 && pathTime.ElapsedMilliseconds-clickAt>800) {
                g.FillPath(idleBeam,outline);
                return;
            }
            using(var brush=(LinearGradientBrush)idleBeam.Clone()) {
                beamColors.Colors[2]=ThemeMotion.Mix(beamColors.Colors[1],ink,.55f+.45f*strength);
                brush.InterpolationColors=beamColors;
                for(int i=0;i<shapes.Length;i++) {
                    float lift=offsets[i];
                    if(lift!=0) g.TranslateTransform(0,-lift);
                    g.FillPath(brush,shapes[i]);
                    if(lift!=0) g.TranslateTransform(0,lift);
                }
            }
        }
    }
}
