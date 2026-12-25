using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Diagnostics;
using System.Windows.Forms;
namespace NeurasSS {
    internal sealed class Launch : Form {
        readonly Bitmap logo=Brand.Avatar(126);
        readonly Timer frames=new Timer { Interval=15 };
        readonly Stopwatch time=new Stopwatch();
        public Launch() {
            FormBorderStyle=FormBorderStyle.None;
            StartPosition=FormStartPosition.CenterScreen;
            ClientSize=new Size(490,300);
            BackColor=Color.Black;
            DoubleBuffered=true;
            ShowInTaskbar=false;
            frames.Tick+=(s,e)=>{
                if(time.ElapsedMilliseconds>=1350) Close();
                else Invalidate(new Rectangle(165,24,160,160));
            };
            Shown+=(s,e)=>{ time.Start(); frames.Start(); };
            MouseDown+=(s,e)=>Close();
            KeyDown+=(s,e)=>{ if(e.KeyCode==Keys.Escape) Close(); };
        }
        protected override void OnPaint(PaintEventArgs e) {
            var g=e.Graphics;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            using(var line=new Pen(Color.FromArgb(48,50,54))) {
                g.DrawRectangle(line,0,0,489,299);
                g.DrawEllipse(line,174,33,142,142);
                float t=time.ElapsedMilliseconds*.27f;
                line.Color=Color.White; line.Width=2;
                g.DrawArc(line,174,33,142,142,t-90,75);
                line.Color=Color.Gray;
                g.DrawArc(line,174,33,142,142,t+90,36);
            }
            g.DrawImageUnscaled(logo,182,41);
            if(e.ClipRectangle.Bottom<185) return;
            using(var title=new Font("Segoe UI",25,FontStyle.Bold))
            using(var sub=new Font("Segoe UI",10))
            using(var center=new StringFormat { Alignment=StringAlignment.Center }) {
                g.DrawString("NeurasCheck",title,Brushes.White,245,190,center);
                g.DrawString("V E R S I O N    /    2.6.3",sub,Brushes.Silver,245,248,center);
            }
        }
        protected override void Dispose(bool disposing) {
            if(disposing) { frames.Dispose(); logo.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
