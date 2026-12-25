using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using System.IO;

namespace NeurasSS
{
    internal sealed class Palette
    {
        public readonly string Name;
        public readonly Color Accent, Hover, Light, Main, Header, Panel, Strip, List, Alt, Selected, Line, Field, Raised, Over;
        public readonly bool IsLight, Paths;
        public readonly Color Text, Muted, Disabled, Body, Alert, Good, Warn, Violet, Info;
        public readonly Color BadgeGood, BadgeWarn, BorderGood, BorderWarn;
        private readonly Color[] tones;
        private static Color Rgb(int hex) { return Color.FromArgb(unchecked((int)0xff000000) | hex); }
        private Color Shade(int offset)
        {
            return Color.FromArgb(Main.R+offset,Main.G+offset,Main.B+offset);
        }
        private Palette(string name,int accent,int hover,int light,int background,int selected,int line,bool isLight=false,bool paths=false)
        {
            Name=name;
            Accent=Rgb(accent); Hover=Rgb(hover); Light=Rgb(light);
            Main=Rgb(background); Selected=Rgb(selected); Line=Rgb(line);
            IsLight=isLight; Paths=paths;
            if(IsLight) {
                Header=Rgb(0xfffcfd); Panel=Rgb(0xffffff); Strip=Rgb(0xf7f8fc);
                List=Rgb(0xfefeff); Alt=Rgb(0xf6f7fb); Field=Rgb(0xeff1f7);
                Raised=Rgb(0xe9ebf2); Over=Rgb(0xdee2ed);
                Text=Rgb(0x202235); Muted=Rgb(0x545e73); Disabled=Rgb(0x687188); Body=Rgb(0x41495e);
                Alert=Rgb(0xaf2145); Good=Rgb(0x0b6445); Warn=Rgb(0x824400);
                Violet=Rgb(0x663bb4); Info=Rgb(0x075c88);
                BadgeGood=Rgb(0xe4f8ef); BadgeWarn=Rgb(0xfff3d9);
                BorderGood=Rgb(0x92d8b8); BorderWarn=Rgb(0xecc57e);
            } else {
                Header=Shade(6); Panel=Shade(12); Strip=Shade(4); List=Shade(2); Alt=Shade(8);
                Field=Shade(20); Raised=Shade(27); Over=Shade(36);
                Text=Rgb(0xf2f4f8); Muted=Rgb(0x949cb2); Disabled=Rgb(0x8d92a6); Body=Rgb(0xc3c2d6);
                Alert=Rgb(0xff8496); Good=Rgb(0x2ecc71); Warn=Rgb(0xf5b041);
                Violet=Rgb(0x9b87f5); Info=Rgb(0x38bdf8);
                BadgeGood=Rgb(0x143024); BadgeWarn=Rgb(0x342812);
                BorderGood=Rgb(0x236e46); BorderWarn=Rgb(0x825f23);
            }
            if(Paths) {
                Panel=Rgb(0x0b0b0c); Header=Rgb(0x09090a); Strip=Rgb(0x101011);
                List=Rgb(0x0d0d0e); Alt=Rgb(0x131314); Field=Rgb(0x171719);
                Raised=Rgb(0x1b1b1c); Over=Rgb(0x313134);
                Text=Rgb(0xf6f6f7); Muted=Rgb(0xbcbcc0); Disabled=Rgb(0x85858a); Body=Rgb(0xcdcdd1);
                BadgeGood=Rgb(0x14241e); BadgeWarn=Rgb(0x251e14);
            }
            tones=new[]{Accent,Hover,Light,Main,Header,Panel,Strip,List,Alt,Selected,Line,Field,Raised,Over,
                Text,Muted,Disabled,Body,Alert,Good,Warn,Violet,Info,BadgeGood,BadgeWarn,BorderGood,BorderWarn};
        }
        public static readonly Palette[] All={
            new Palette("Малина",0xbb285b,0xce3268,0xff89ac,0x0d0d16,0x452236,0x373449),
            new Palette("Океан",0x2062bf,0x2872d5,0x74baff,0x07121f,0x173b60,0x294763),
            new Palette("Мята",0x087564,0x0c8370,0x55dfbf,0x081714,0x124b41,0x265048),
            new Palette("Сирень",0x7140cb,0x8353d7,0xbe9aff,0x130d22,0x3c285f,0x44375e),
            new Palette("Янтарь",0xa94c12,0xc05817,0xffb76b,0x1a110e,0x51311d,0x594033),
            new Palette("Белая",0xb92357,0xcb3166,0xab2351,0xf3f4f9,0xfce6ef,0xd7dbe7,true),
            new Palette("Чёрная · Линии",0x202022,0x353538,0xfafafa,0x050506,0x262628,0x303032,false,true)
        };
        // Preserve the saved theme IDs used by earlier releases.
        private const int DefaultIndex=6; // Чёрная · Линии
        static Palette() { Index=DefaultIndex; }
        public static int Index { get; private set; }
        public static Palette Current { get { return All[Index]; } }
        public static void Choose(int index) { Index=index>=0 && index<All.Length ? index : DefaultIndex; }

        public static int Read(string file)
        {
            try {
                var info=new FileInfo(file);
                int number;
                if(info.Exists && info.Length<16 && int.TryParse(File.ReadAllText(file),out number)
                    && number>=0 && number<All.Length) return number;
            }
            catch(IOException) {} catch(UnauthorizedAccessException) {}
            return DefaultIndex;
        }
        public static bool Save(string file)
        {
            try {
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                File.WriteAllText(file,Index.ToString());
                return true;
            }
            catch(IOException) {} catch(UnauthorizedAccessException) {}
            return false;
        }
        private static readonly System.Collections.Generic.Dictionary<int,int> RowTokens=BuildRowTokens();
        private static System.Collections.Generic.Dictionary<int,int> BuildRowTokens()
        {
            var keys=new System.Collections.Generic.Dictionary<int,int>();
            foreach(var p in All)
                foreach(var color in new[]{p.Text,p.Muted,p.Alert,p.Good,p.Warn,p.Violet,p.Info})
                    keys[color.ToArgb()]=Array.IndexOf(p.tones,color);
            return keys;
        }
        // Rows may outlive the palette they were cached under. Resolve their ink at paint time.
        public Color RowColor(Color value)
        {
            int token;
            return RowTokens.TryGetValue(value.ToArgb(),out token) ? tones[token] : value;
        }
        private Color Map(Color value)
        {
            int key=Array.IndexOf(tones,value);
            return key<0 ? value : Current.tones[key];
        }
        public void Recolor(Control c)
        {
            c.BackColor=Map(c.BackColor);
            c.ForeColor=Map(c.ForeColor);
            var pill=c as PillButton;
            if(pill!=null) {
                pill.FillColor=Map(pill.FillColor); pill.HoverColor=Map(pill.HoverColor);
                pill.BorderColor=Map(pill.BorderColor); pill.DisabledFillColor=Map(pill.DisabledFillColor);
            }
            var card=c as RoundedCard;
            if(card!=null) {
                card.OuterColor=Map(card.OuterColor); card.FillColor=Map(card.FillColor);
                card.TopAccentColor=Map(card.TopAccentColor); card.BorderColor=Map(card.BorderColor);
            }
            var progress=c as SmoothProgressBar;
            if(progress!=null) progress.TrackColor=Map(progress.TrackColor);
            if(c.ContextMenuStrip!=null) {
                c.ContextMenuStrip.BackColor=Current.Panel;
                c.ContextMenuStrip.ForeColor=Current.Text;
                foreach(ToolStripItem item in c.ContextMenuStrip.Items) item.ForeColor=Current.Text;
            }
            if(IsLight!=Current.IsLight && c.IsHandleCreated && (c is ListView || c is ComboBox || c is TextBoxBase))
                Win32Native.ApplyScrollbars(c.Handle,c is ListView,!Current.IsLight);
            if(c.HasChildren) foreach(Control child in c.Controls) Recolor(child);
        }
    }

    internal sealed class ThemeStrip : Control
    {
        private readonly ToolTip hint=new ToolTip { InitialDelay=230,ReshowDelay=50 };
        private int hot=-1;
        private const int Start=0, Pitch=48;
        internal int Selected=Palette.Index;
        internal bool English;
        internal string ThemeName(int i) { return English ? new[]{"Raspberry","Ocean","Mint","Lilac","Amber","White","Black · Lines"}[i] : Palette.All[i].Name; }
        public Action<int> Pick;
        public ThemeStrip()
        {
            Size=new Size(Start+Pitch*Palette.All.Length,40);
            DoubleBuffered=true;
            TabStop=true;
            AccessibleRole=AccessibleRole.List;
            Font=new Font("Segoe UI",9f);
            UpdateName();
        }
        public void UpdateName() { AccessibleName="Тема оформления. "+Palette.Current.Name; }
        private int Hit(int x)
        {
            return x<Start || x>=Width ? -1 : (x-Start)/Pitch;
        }
        private void Hover(int i)
        {
            if(hot==i) return;
            hot=i;
            Cursor=i<0 ? Cursors.Default : Cursors.Hand;
            hint.SetToolTip(this,i<0 ? "" : ThemeName(i));
            Invalidate();
        }
        protected override void OnMouseMove(MouseEventArgs e) { Hover(Hit(e.X)); base.OnMouseMove(e); }
        protected override void OnMouseLeave(EventArgs e) { Hover(-1); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            int i=Hit(e.X);
            if(e.Button==MouseButtons.Left && i>=0) { Focus(); Pick(i); }
            base.OnMouseDown(e);
        }
        protected override bool ProcessDialogKey(Keys key)
        {
            int n=Palette.All.Length;
            if(key==Keys.Left || key==Keys.Right || key==Keys.Space) {
                Pick((Selected+n+(key==Keys.Left ? -1 : 1))%n); return true;
            }
            return base.ProcessDialogKey(key);
        }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g=e.Graphics;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            for(int i=0;i<Palette.All.Length;i++) {
                int x=Start+i*Pitch+24, y=Height/2, r=i==hot ? 14 : 11;
                Color tone=Palette.All[i].Paths ? Color.Black : Palette.All[i].IsLight ? Color.White : Palette.All[i].Light;
                if(Selected==i)
                    using(var p=new Pen(Focused && ShowFocusCues ? Palette.Current.Text : Palette.Current.Light,1.5f))
                        g.DrawEllipse(p,x-17,y-17,34,34);
                using(var b=new SolidBrush(tone)) g.FillEllipse(b,x-r,y-r,2*r,2*r);
                if(Palette.All[i].IsLight || Palette.All[i].Paths)
                    using(var outline=new Pen(Color.FromArgb(154,161,182))) g.DrawEllipse(outline,x-r,y-r,2*r,2*r);
            }
        }
        protected override void Dispose(bool disposing) { if(disposing) hint.Dispose(); base.Dispose(disposing); }
    }

    internal sealed class AvatarRing : Control
    {
        private readonly Bitmap avatar=Brand.Avatar(44);
        private float angle;
        public AvatarRing() { Size=new Size(56,56); DoubleBuffered=true; }
        public void Step(float elapsed) { angle=(angle+.05f*elapsed)%360; Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g=e.Graphics;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            using(var basePen=new Pen(Palette.Current.Line,1.5f)) g.DrawEllipse(basePen,2,2,51,51);
            using(var pen=new Pen(Palette.Current.Light,2f)) {
                pen.StartCap=pen.EndCap=LineCap.Round;
                g.DrawArc(pen,2,2,51,51,angle,88);
                g.DrawArc(pen,2,2,51,51,angle+180,24);
            }
            g.DrawImageUnscaled(avatar,6,6);
        }
        protected override void Dispose(bool disposing) { if(disposing) avatar.Dispose(); base.Dispose(disposing); }
    }

    internal sealed partial class MainForm
    {
        private readonly string _themeFile;
        private PillButton _settings;
        private AvatarRing _avatar;
        private void ChangeTheme(int index)
        {
            EndPageSlide();
            if(index==Palette.Index) return;
            Palette old=Palette.Current;
            Palette.Choose(index);
            SuspendLayout();
            try {
                old.Recolor(this);
                _brRowEven.Color=BgList; _brRowOdd.Color=BgRowAlt; _brRowSel.Color=BgRowSel;
                _brColBg.Color=BgCard; _penBorder.Color=BorderSubtle;
                _welcome.ReleasePaths();
                UpdateWelcome();
                if(IsHandleCreated) Win32Native.ApplyWindowTheme(Handle,BgHeader,!Palette.Current.IsLight);
            }
            finally { ResumeLayout(false); }
            Invalidate(true);
            if(!Palette.Save(_themeFile))
                MessageBox.Show(this,"Тема применена только до закрытия окна. Не удалось сохранить настройку.","NeurasCheck");
        }
    }
}
