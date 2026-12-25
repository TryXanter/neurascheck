using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace NeurasSS
{
    internal sealed class BufferedPanel : Panel
    {
        public BufferedPanel()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }
    }

    internal sealed class BufferedTableLayoutPanel : TableLayoutPanel
    {
        public BufferedTableLayoutPanel()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }
    }

    internal sealed class BufferedFlowLayoutPanel : FlowLayoutPanel
    {
        public BufferedFlowLayoutPanel()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }
    }

    /// <summary>
    /// Fully rounded capsule / pill button (zero sharp corners) with solid outer BackColor.
    /// </summary>
    internal static class ChromeRing
    {
        private static readonly ColorBlend Ramp=new ColorBlend {
            Positions=new[]{0f,.075f,.135f,.19f,.265f,.39f,.48f,.54f,.61f,.72f,.81f,.89f,.94f,1f},
            Colors=new[]{Color.FromArgb(52,56,70),Color.White,Color.FromArgb(141,150,166),Color.FromArgb(41,45,57),
                Color.FromArgb(212,222,238),Color.White,Color.FromArgb(109,120,139),Color.FromArgb(39,44,55),
                Color.FromArgb(206,216,231),Color.White,Color.FromArgb(76,84,98),Color.FromArgb(161,170,186),Color.White,Color.FromArgb(67,74,89)}
        };
        public static void Paint(Graphics g,Rectangle bounds,Color fill,float phase,bool down)
        {
            using(var gradient=new LinearGradientBrush(bounds,Color.White,Color.Black,phase,true))
            using(var shadow=new Pen(Color.FromArgb(140,67,71,86)))
            using(var glint=new Pen(Color.FromArgb(190,Color.White)))
            using(var surface=new SolidBrush(fill))
            using(var collar=PillButton.CreatePillPath(bounds)) {
                gradient.InterpolationColors=Ramp;
                g.FillPath(gradient,collar);
                g.DrawPath(shadow,collar);
                bounds.Inflate(-1,-1);
                using(var rim=PillButton.CreatePillPath(bounds)) g.DrawPath(glint,rim);
                bounds.Inflate(down ? -4 : -3,down ? -4 : -3);
                using(var inside=PillButton.CreatePillPath(bounds)) {
                    g.FillPath(surface,inside);
                    g.DrawPath(shadow,inside);
                }
            }
        }
    }

    internal sealed partial class PillButton : Control
    {
        public bool Navigation;
        public bool Chrome;
        private float _rotation=24;
        private float _pointer;
        public void Roll(float elapsed=32f)
        {
            _rotation=(_rotation+(_hover ? 2.8f : 1.25f)*elapsed/32f)%360;
            Invalidate();
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if(Chrome) _pointer=36f*(e.X/(float)Width-.5f);
            base.OnMouseMove(e);
        }
        public float Lamp=-1000;
        private bool _hover;
        private bool _pressed;
        private float _hoverAmount;
        private Timer _transition;
        private void Tween()
        {
            if (_transition==null) {
                _transition=new Timer { Interval=16 };
                _transition.Tick+=(s,e)=>{
                    float target=_hover ? 1f : 0f;
                    _hoverAmount+=(target-_hoverAmount)*.32f;
                    if(Math.Abs(_hoverAmount-target)<.015f) { _hoverAmount=target; _transition.Stop(); }
                    Invalidate();
                };
            }
            _transition.Start();
        }
        protected override void Dispose(bool disposing)
        {
            if(disposing && _transition!=null) _transition.Dispose();
            base.Dispose(disposing);
        }
        protected override bool ProcessDialogKey(Keys key)
        {
            if(key==Keys.Enter || key==Keys.Space){ OnClick(EventArgs.Empty); return true; }
            return base.ProcessDialogKey(key);
        }


        public Color FillColor { get; set; }
        public Color HoverColor { get; set; }
        public Color DisabledFillColor { get; set; }
        public Color BorderColor { get; set; }
        public bool DrawBorder { get; set; }

        private static Bitmap _lampSprite;
        private static int _lampSpriteTheme = -1;
        private const int LampHalfW = 42;
        private const int LampHeight = 26;

        private static Bitmap GetLampSprite()
        {
            if (_lampSprite != null && _lampSpriteTheme == Palette.Index)
                return _lampSprite;
            if (_lampSprite != null) _lampSprite.Dispose();
            _lampSpriteTheme = Palette.Index;
            Color color = Palette.Current.IsLight ? Palette.Current.Accent : Palette.Current.Light;
            var bmp = new Bitmap(LampHalfW * 2, LampHeight, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var halo = new GraphicsPath())
                {
                    halo.AddEllipse(LampHalfW - 40, -17, 80, 40);
                    using (var glow = new PathGradientBrush(halo))
                    {
                        glow.CenterColor = Color.FromArgb(95, color);
                        glow.SurroundColors = new[] { Color.FromArgb(0, color) };
                        g.FillPath(glow, halo);
                    }
                }
                using (var tube = new Pen(color, 3.8f))
                {
                    tube.StartCap = tube.EndCap = LineCap.Round;
                    g.DrawLine(tube, LampHalfW - 15, 2.4f, LampHalfW + 15, 2.4f);
                }
            }
            _lampSprite = bmp;
            return bmp;
        }

        public PillButton()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Opaque, true);
            BackColor = Palette.Current.Main;
            FillColor = Palette.Current.Accent;
            HoverColor = Palette.Current.Hover;
            DisabledFillColor = Palette.Current.Raised;
            BorderColor = Palette.Current.Line;
            ForeColor = Color.White;
            Font = new Font("Segoe UI", 9.0f, FontStyle.Bold);
            Cursor = Cursors.Hand;
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Tween(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; _pressed = false; Tween(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { if(Navigation) Hop(e.X); _pressed = true; Invalidate(); } base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { _pressed = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
        protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            Rectangle r = new Rectangle(1, 1, Width - 3, Height - 3);
            if (r.Width <= 4 || r.Height <= 4) return;

            Color bg = !Enabled ? DisabledFillColor : (_pressed ? ControlPaint.Dark(FillColor, 0.14f) : ThemeMotion.Mix(FillColor,HoverColor,_hoverAmount));

            if(Chrome && Enabled)
                ChromeRing.Paint(g,r,bg,_rotation+_pointer*_hoverAmount,_pressed);
            else if (DrawBorder || bg.ToArgb() != BackColor.ToArgb())
            {
                using (var gp = CreatePillPath(r))
                {
                    using (var br = new SolidBrush(bg))
                        g.FillPath(br, gp);

                    if (DrawBorder)
                    {
                        using (var pen = new Pen(_hover && Enabled ? Color.FromArgb(120, 130, 168) : BorderColor, 1f))
                            g.DrawPath(pen, gp);
                    }
                }
            }

            if(Navigation && Lamp>-LampHalfW && Lamp<Width+LampHalfW) {
                g.DrawImageUnscaled(GetLampSprite(), (int)Math.Round(Lamp) - LampHalfW, 0);
            }
            if(!Chrome && !Navigation && Enabled && FillColor==Palette.Current.Accent) {
                using(var shine=new Pen(Color.FromArgb(105,Color.White),1.6f))
                    g.DrawLine(shine,Width/2-16,3,Width/2+16,3);
            }
            if(Navigation) { PaintLetters(g); return; }
            Color fg = Enabled ? (Navigation ? ThemeMotion.Mix(ForeColor,Palette.Current.Light,_hoverAmount) : ForeColor) : Palette.Current.Disabled;
            TextRenderer.DrawText(g, Text, Font, r, fg,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        internal static GraphicsPath CreatePillPath(Rectangle r)
        {
            var gp = new GraphicsPath();
            int d = Math.Min(r.Width, r.Height);
            gp.AddArc(r.X, r.Y, d, d, 180, 90);
            gp.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            gp.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            gp.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            gp.CloseFigure();
            return gp;
        }
    }

    internal sealed class DialogPill : Button
    {
        public bool Primary;
        private bool hot;
        public DialogPill() { DoubleBuffered=true; }
        protected override void OnMouseEnter(EventArgs e) { hot=true; base.OnMouseEnter(e); Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { hot=false; base.OnMouseLeave(e); Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var p=Palette.Current;
            var g=e.Graphics;
            g.Clear(Parent.BackColor);
            g.SmoothingMode=SmoothingMode.AntiAlias;
            var r=new Rectangle(1,1,Width-3,Height-3);
            Color fill=!Enabled ? p.Raised : hot ? (Primary ? p.Hover : p.Over) : BackColor;
            if(Primary && Enabled) ChromeRing.Paint(g,r,fill,hot ? 66 : 27,false);
            else using(var path=PillButton.CreatePillPath(r))
            using(var brush=new SolidBrush(fill))
            using(var edge=new Pen(Focused && ShowFocusCues ? p.Light : (Primary && Enabled ? fill : p.Line))) {
                g.FillPath(brush,path);
                g.DrawPath(edge,path);
            }
            if(Enabled && !Primary && hot) {
                using(var tube=new Pen(Primary ? Color.FromArgb(140,Color.White) : p.Light,2))
                    g.DrawLine(tube,Width/2-14,3,Width/2+14,3);
            }
            TextRenderer.DrawText(g,Text,Font,r,Enabled ? ForeColor : p.Disabled,
                TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix);
        }
    }

    internal sealed class SmoothProgressBar : Control
    {
        private int _value;
        private float _shown;
        public void Step(float elapsed=32f)
        {
            if (_shown==_value) return;
            _shown+=(_value-_shown)*(1f-(float)Math.Pow(.84,elapsed/32f));
            if (Math.Abs(_value-_shown)<.25f) _shown=_value;
            Invalidate();
        }
        public int Value
        {
            get { return _value; }
            set { if (_value != value) { _value = Math.Max(0, Math.Min(100, value)); if(_value<_shown) _shown=_value; Invalidate(); } }
        }

        public Color TrackColor { get; set; }

        public SmoothProgressBar()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Opaque, true);
            BackColor = Palette.Current.Main;
            TrackColor = Palette.Current.Field;
            Height = 10;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(BackColor);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle full = new Rectangle(1, 1, Width - 2, Height - 2);
            if (full.Width <= 4 || full.Height <= 2) return;

            using (var bg = new SolidBrush(TrackColor))
                FillPill(e.Graphics, bg, full);

            int fillW = (int)Math.Round(full.Width * (_shown / 100.0));
            if (fillW > full.Height / 2)
            {
                using (var br = new LinearGradientBrush(
                    new Rectangle(full.X, full.Y, Math.Max(4, fillW), full.Height),
                    Palette.Current.Light,
                    Palette.Current.Accent,
                    LinearGradientMode.Horizontal))
                {
                    FillPill(e.Graphics, br, new Rectangle(full.X, full.Y, fillW, full.Height));
                }
            }
        }

        private static void FillPill(Graphics g, Brush b, Rectangle r)
        {
            if (r.Width <= 1 || r.Height <= 1) return;
            int d = Math.Min(r.Width, r.Height);
            using (var gp = new GraphicsPath())
            {
                gp.AddArc(r.X, r.Y, d, d, 180, 90);
                gp.AddArc(r.Right - d, r.Y, d, d, 270, 90);
                gp.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
                gp.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
                gp.CloseFigure();
                g.FillPath(b, gp);
            }
        }
    }

    internal sealed class RoundedCard : Panel
    {
        public Color OuterColor { get; set; }
        public Color FillColor { get; set; }
        public Color BorderColor { get; set; }
        public Color TopAccentColor { get; set; }
        public int Radius { get; set; }
        private GraphicsPath _cachedPath;
        private int _cachedW, _cachedH, _cachedRad;

        public RoundedCard()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Opaque, true);
            OuterColor = Palette.Current.Main;
            BackColor = OuterColor;
            FillColor = Palette.Current.Panel;
            BorderColor = Palette.Current.Line;
            TopAccentColor = Color.Transparent;
            Radius = 16;
        }

        private GraphicsPath GetPath(Rectangle r, int rad)
        {
            if (_cachedPath != null && _cachedW == r.Width && _cachedH == r.Height && _cachedRad == rad)
                return _cachedPath;
            if (_cachedPath != null) _cachedPath.Dispose();
            _cachedPath = CreatePath(r, rad);
            _cachedW = r.Width;
            _cachedH = r.Height;
            _cachedRad = rad;
            return _cachedPath;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _cachedPath != null) { _cachedPath.Dispose(); _cachedPath = null; }
            base.Dispose(disposing);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(OuterColor);
            Rectangle r = new Rectangle(1, 1, Width - 3, Height - 3);
            if (r.Width <= 6 || r.Height <= 6) return;

            int rad = Math.Min(Radius, Math.Min(r.Width, r.Height) / 2);
            int d = Math.Max(2, rad * 2);
            var gp = GetPath(r, rad);

            using (var fill = new SolidBrush(FillColor))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.FillEllipse(fill, r.X, r.Y, d, d);
                g.FillEllipse(fill, r.Right - d, r.Y, d, d);
                g.FillEllipse(fill, r.Right - d, r.Bottom - d, d, d);
                g.FillEllipse(fill, r.X, r.Bottom - d, d, d);
                g.SmoothingMode = SmoothingMode.None;
                if (r.Width > d)
                    g.FillRectangle(fill, r.X + rad, r.Y, r.Width - d, r.Height);
                if (r.Height > d)
                    g.FillRectangle(fill, r.X, r.Y + rad, r.Width, r.Height - d);
            }

            if (TopAccentColor != Color.Transparent)
            {
                var oldClip = g.Save();
                g.SetClip(gp, CombineMode.Intersect);
                using (var accent = new SolidBrush(TopAccentColor))
                    g.FillRectangle(accent, r.X, r.Y, r.Width, 3);
                g.Restore(oldClip);
            }

            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var pen = new Pen(BorderColor, 1f))
                g.DrawPath(pen, gp);
        }

        private static GraphicsPath CreatePath(Rectangle r, int rad)
        {
            var gp = new GraphicsPath();
            int d = Math.Max(2, rad * 2);
            gp.AddArc(r.X, r.Y, d, d, 180, 90);
            gp.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            gp.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            gp.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            gp.CloseFigure();
            return gp;
        }
    }

    internal sealed class DarkMenuColors : ProfessionalColorTable
    {
        private static Color Bg { get { return Palette.Current.Panel; } }
        private static Color Sel { get { return Palette.Current.Selected; } }
        private static Color Bdr { get { return Palette.Current.Line; } }

        public override Color ToolStripDropDownBackground { get { return Bg; } }
        public override Color ImageMarginGradientBegin { get { return Bg; } }
        public override Color ImageMarginGradientMiddle { get { return Bg; } }
        public override Color ImageMarginGradientEnd { get { return Bg; } }
        public override Color MenuBorder { get { return Bdr; } }
        public override Color MenuItemBorder { get { return Palette.Current.Accent; } }
        public override Color MenuItemSelected { get { return Sel; } }
        public override Color MenuItemSelectedGradientBegin { get { return Sel; } }
        public override Color MenuItemSelectedGradientEnd { get { return Sel; } }
        public override Color SeparatorDark { get { return Bdr; } }
        public override Color SeparatorLight { get { return Bg; } }
    }

    internal sealed partial class MainForm : Form
    {

        // Shared surfaces and theme-aware review statuses.
        private static Color BgMain { get { return Palette.Current.Main; } }
        private static Color BgHeader { get { return Palette.Current.Header; } }
        private static Color BgCard { get { return Palette.Current.Panel; } }
        private static Color BgStrip { get { return Palette.Current.Strip; } }
        private static Color BgList { get { return Palette.Current.List; } }
        private static Color BgRowAlt { get { return Palette.Current.Alt; } }
        private static Color BgRowSel { get { return Palette.Current.Selected; } }
        private static Color BorderSubtle { get { return Palette.Current.Line; } }
        private static Color PrimaryFill { get { return Palette.Current.Accent; } }
        private static Color PrimaryHover { get { return Palette.Current.Hover; } }
        private static Color AlertText { get { return Palette.Current.Alert; } }
        private static Color AccentGreen { get { return Palette.Current.Good; } }
        private static Color AccentAmber { get { return Palette.Current.Warn; } }
        private static Color AccentViolet { get { return Palette.Current.Violet; } }
        private static Color AccentCyan { get { return Palette.Current.Info; } }
        private static Color TextPrimary { get { return Palette.Current.Text; } }
        private static Color TextSecondary { get { return Palette.Current.Muted; } }

        // Cached GDI resources (zero allocations during ListView OwnerDraw)
        private readonly Font _fntColHeader = new Font("Segoe UI", 8.6f, FontStyle.Bold);
        private readonly Font _fntListRow = new Font("Segoe UI", 9.1f, FontStyle.Regular);
        private readonly Font _fntListRowBold = new Font("Segoe UI", 8.9f, FontStyle.Bold);
        private readonly SolidBrush _brColBg = new SolidBrush(Palette.Current.Panel);
        private readonly SolidBrush _brRowEven = new SolidBrush(Palette.Current.List);
        private readonly SolidBrush _brRowOdd = new SolidBrush(Palette.Current.Alt);
        private readonly SolidBrush _brRowSel = new SolidBrush(Palette.Current.Selected);
        private readonly Pen _penBorder = new Pen(Palette.Current.Line, 1f);

        // Header panel & timer
        private BufferedPanel _header;
        private Timer _animationTimer;

        // Top controls
        private PillButton _btnScan;
        private Label _lblStatus;
        private SmoothProgressBar _progress;

        private Label _lblTimeBoot;
        private Label _lblTimeMc;
        private Label _lblTimeExp;
        private Label _lblTimeScan;

        // Pill navigation tabs
        private Panel _navPanel;
        private PillButton[] _navTabs;
        private Panel _contentHost, _tablePage, _auxPage;
        private bool _tablePageLayoutDirty = true, _auxPageLayoutDirty = true;
        private int _lastTableTab = -1, _lastAuxTab = -1;

        // Table filter bar (search + "Только подозрительные")
        private BufferedPanel _filterBar;
        private TextBox _txtTableSearch;
        private PillButton _btnOnlySusp;
        private Label _lblFilterCount;
        private bool _onlySuspicious;

        // Data views
        private ListView _lvFindings;
        private ListView _lvDiskHits;
        private ListView _lvBrowser;
        private ListView _lvDlls;
        private ListView _lvMods;
        private Panel _summaryPanel;
        private TextBox _rtbReport;
        private Label _summaryHint;

        // Built-in Utilities Tab (JournalTrace / ShellBags / Everything / USB & Anti-Bypass)
        private Panel _toolsPanel;
        private PillButton _btnToolJournal;
        private PillButton _btnToolShellBags;
        private PillButton _btnToolEverything;
        private PillButton _btnToolUsbAnti;
        private ComboBox _cbDrive;
        private TextBox _txtToolQuery;
        private PillButton _btnToolRun;
        private PillButton _btnOpenExternalEverything;
        private BufferedFlowLayoutPanel _quickChipsPanel;
        private Label _lblToolStatus;
        private ListView _lvTools;
        private int _activeToolIndex = 1; // 0=JournalTrace, 1=ShellBags, 2=Everything, 3=USB/Anti-Bypass
        private bool _driveListReady;

        private ScanReport _lastReport;
        private bool _scanning;
        private int _activeTab;

        public MainForm() : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"NeurasCheck","theme.txt")) { if(!_skipIntro) ShowIntro(); }

        internal MainForm(string themeFile)
        {
            _themeFile=themeFile;
            Palette.Choose(Palette.Read(themeFile));
            _brColBg.Color=BgCard; _brRowEven.Color=BgList; _brRowOdd.Color=BgRowAlt;
            _brRowSel.Color=BgRowSel; _penBorder.Color=BorderSubtle;
            Text = "NeurasCheck";
            try
            {
                Icon appIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (appIcon != null) Icon = appIcon;
            }
            catch { }
            AutoScaleMode=AutoScaleMode.None;
            var work=Screen.FromPoint(Cursor.Position).WorkingArea;
            MinimumSize=new Size(960,620);
            Size=new Size(Math.Min(1260,work.Width-24),Math.Min(830,work.Height-24));
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = BgMain;
            ForeColor = TextPrimary;
            Font = new Font("Segoe UI", 9.5f, FontStyle.Regular);
            DoubleBuffered = true;

            SuspendLayout();
            BuildUi();
            InitLanguage();
            ResumeLayout(true);


            StartUiAnimation();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Win32Native.ApplyWindowTheme(Handle, BgHeader,!Palette.Current.IsLight);
        }

        private void StartUiAnimation()
        {
            _lampTimer.Tick += (s, e) => StepLamp(false);
            ClientSizeChanged+=(s,e)=>EndPageSlide();
            VisibleChanged+=(s,e)=>{ if(!Visible) EndPageSlide(); };
            _animationTimer = new Timer();
            _animationTimer.Interval=15;
            var clock=Stopwatch.StartNew();
            long previousFrame=0;
            _animationTimer.Tick+=(s,e)=>{
                if(!Visible || WindowState==FormWindowState.Minimized) return;
                long now=clock.ElapsedMilliseconds;
                bool active=Enabled && Form.ActiveForm==this;
                int interval=_intro!=null && _intro.Sliding ? 10 : active ? 15 : 50;
                if(_animationTimer.Interval!=interval) _animationTimer.Interval=interval;
                float dt=Math.Min(100,now-previousFrame);
                previousFrame=now;
                if(_intro!=null) { _intro.Step(); return; }
                if(Enabled && _navTabs!=null) StepLetters();
                if(_progress.Visible) _progress.Step(dt);
                _avatar.Step(dt);
                if(!_scanning) {
                    if(_btnScan.Visible) _btnScan.Roll(dt);
                    else if(_welcome.BeginCheck.Visible) _welcome.BeginCheck.Roll(dt);
                }
                if(_welcome.Visible && _pageSlide==null) _welcome.Step();
            };
            Action syncAnimation=()=>{
                bool active = Visible && WindowState != FormWindowState.Minimized;
                if(active) previousFrame=clock.ElapsedMilliseconds;
                if(_intro!=null) _intro.SetPaused(!active);
                _animationTimer.Enabled = active;
                if (!active && _lampTimer.Enabled) StepLamp(true);
            };
            VisibleChanged+=(s,e)=>syncAnimation();
            Resize+=(s,e)=>syncAnimation();
            _animationTimer.Start();
            Disposed+=(s,e)=>{ StopLamp(); _lampTimer.Dispose(); _animationTimer.Dispose(); };
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if (_stop != null) _stop.Cancel();
            StopLamp();
            if (_animationTimer != null) { _animationTimer.Stop(); }
            _fntColHeader.Dispose();
            _fntListRow.Dispose();
            _fntListRowBold.Dispose();
            _brColBg.Dispose();
            _brRowEven.Dispose();
            _brRowOdd.Dispose();
            _brRowSel.Dispose();
            _penBorder.Dispose();
            base.OnFormClosed(e);
        }

        private void BuildUi()
        {
            // =========================================================================
            // 1. HEADER BAR
            // =========================================================================
            _header = new BufferedPanel()
            {
                Dock = DockStyle.Top,
                Height = 76,
                BackColor = BgHeader,
                Padding = new Padding(22, 0, 22, 0)
            };
            _header.Paint += (s, e) =>
            {
                e.Graphics.DrawLine(_penBorder, 0, _header.Height - 1, _header.Width, _header.Height - 1);
            };

            _avatar=new AvatarRing { Location=new Point(20,10), BackColor=BgHeader };
            _settings=new PillButton { Text=T("Настройки"),Size=new Size(128,40),BackColor=BgHeader,
                ForeColor=TextPrimary,FillColor=BgCard,HoverColor=Palette.Current.Field,BorderColor=BorderSubtle,DrawBorder=true };
            _settings.Click+=(s,e)=>{ using(var window=SettingsDialog()) window.ShowDialog(this); };
            var lblBrand = new Label
            {
                Text = "NeurasCheck",
                Font = new Font("Segoe UI", 17.5f, FontStyle.Bold),
                ForeColor = TextPrimary,
                AutoSize = true,
                Location = new Point(84, 21),
                BackColor = BgHeader
            };

            bool isAdmin = CheatScanner.IsAdministrator();
            PillButton lblBadge = null;
            if (!isAdmin)
            {
                var badgeFont = new Font("Segoe UI", 8.0f, FontStyle.Bold);
                string badgeText = T("Запустите от админа");
                int badgeW = Math.Max(148, TextRenderer.MeasureText(badgeText, badgeFont).Width + 22);
                lblBadge = new PillButton
                {
                    Text = badgeText,
                    Font = badgeFont,
                    BackColor = BgHeader,
                    ForeColor = AccentAmber,
                    FillColor = Palette.Current.BadgeWarn,
                    HoverColor = Palette.Current.BadgeWarn,
                    BorderColor = Palette.Current.BorderWarn,
                    DrawBorder = true,
                    Size = new Size(badgeW, 24),
                    TabStop = false,
                    Location = new Point(246, 26),
                    Cursor = Cursors.Default
                };
            }

            _btnScan = new PillButton
            {
                Text = StartLabel, Chrome=true,
                Size = new Size(140, 44),
                BackColor = BgHeader,
                FillColor = PrimaryFill,
                HoverColor = PrimaryHover,
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 10.0f, FontStyle.Bold)
            };
            _btnScan.Click += (s, e) => StartScan();

            _header.Controls.AddRange(new Control[]
            {
                _avatar, lblBrand, _settings, _btnScan
            });
            if (lblBadge != null) _header.Controls.Add(lblBadge);
            Action layoutHeaderBtns = () =>
            {
                int right = _header.ClientSize.Width - 22;
                _btnScan.Location=new Point(right-_btnScan.Width,16);
                _settings.Location=new Point((_centerStart ? right : _btnScan.Left-12)-_settings.Width,18);
                if (lblBadge != null) lblBadge.Visible=_settings.Left>=lblBadge.Right+12;
            };
            _header.Resize += (s, e) => layoutHeaderBtns();
            _btnScan.VisibleChanged+=(s,e)=>layoutHeaderBtns();
            layoutHeaderBtns();

            // =========================================================================
            // 2. LAUNCH TIMESTAMPS + PROGRESS
            // =========================================================================
            var dashPanel = new BufferedPanel
            {
                Dock = DockStyle.Top,
                Height = 72,
                BackColor = BgMain,
                Padding = new Padding(18, 5, 18, 4)
            };

            _dashboard=dashPanel;
            var timesCard = new RoundedCard
            {
                Dock = DockStyle.Top,
                Height = 34,
                Margin = new Padding(4, 8, 4, 0),
                OuterColor = BgMain,
                FillColor = BgStrip,
                BorderColor = Palette.Current.Line,
                Radius = 12,
                Padding = new Padding(14, 4, 14, 4)
            };
            var timesGrid = new BufferedTableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 4,
                RowCount = 1,
                BackColor = BgStrip
            };
            for (int i = 0; i < 4; i++)
                timesGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25f));

            _lblTimeBoot = MakeTimeLabel("Запуск ПК  —");
            _lblTimeMc = MakeTimeLabel("Запуск MC  —");
            _lblTimeExp = MakeTimeLabel("Explorer  —");
            _lblTimeScan = MakeTimeLabel("Проверка  —");

            timesGrid.Controls.Add(_lblTimeBoot, 0, 0);
            timesGrid.Controls.Add(_lblTimeMc, 1, 0);
            timesGrid.Controls.Add(_lblTimeExp, 2, 0);
            timesGrid.Controls.Add(_lblTimeScan, 3, 0);
            timesCard.Controls.Add(timesGrid);

            var progRow = new BufferedTableLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = 29,
                ColumnCount = 2,
                RowCount = 1,
                BackColor = BgMain,
                Padding = new Padding(4, 8, 4, 0)
            };
            progRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            progRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));

            _progress = new SmoothProgressBar
            {
                Dock = DockStyle.Fill,
                BackColor = BgMain,
                Margin = new Padding(0, 5, 12, 4),
                Value = 0
            };
            _lblStatus = new Label
            {
                Text = T("Проверка не запущена"),
                Font = new Font("Segoe UI", 8.6f),
                ForeColor = TextSecondary,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                BackColor = BgMain
            };
            progRow.Controls.Add(_progress, 0, 0);
            progRow.Controls.Add(_lblStatus, 1, 0);

            dashPanel.Controls.Add(progRow);
            dashPanel.Controls.Add(timesCard);

            // =========================================================================
            // 3. PILL NAVIGATION BAR (7 TABS)
            // =========================================================================
            var navPanel = new BufferedPanel
            {
                Dock = DockStyle.Top,
                Height = 64,
                BackColor = BgMain,
                Padding = new Padding(22, 9, 22, 5)
            };
            _navPanel = navPanel;

            var navGrid = new BufferedTableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 7,
                RowCount = 1,
                BackColor = BgCard
            };
            for (int i = 0; i < 7; i++)
                navGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / 7f));

            string[] tabLabels =
            {
                T("Находки"),
                T("EXE и ПК"),
                T("Браузер"),
                "DLL",
                T("Моды"),
                T("Утилиты"),
                T("Сводка")
            };
            _navTabs = new PillButton[tabLabels.Length];
            for (int i = 0; i < tabLabels.Length; i++)
            {
                int idx = i;
                var btn = new PillButton
                {
                    Text = tabLabels[i],
                    Dock = DockStyle.Fill,
                    BackColor = BgCard, Navigation=true, DisabledFillColor=BgCard,
                    Margin = new Padding(0),
                    Font = TabFont(),
                    DrawBorder = false
                };
                btn.Click += (s, e) => { if (idx != _activeTab) AnimateTab(idx); };
                _navTabs[i] = btn;
                navGrid.Controls.Add(btn, i, 0);
            }
            var rail=new RoundedCard {Dock=DockStyle.Fill,Radius=24,OuterColor=BgMain,FillColor=BgCard,
                BorderColor=BorderSubtle,Padding=new Padding(12,5,12,6)};
            rail.Controls.Add(navGrid);
            navPanel.Controls.Add(rail);
            navGrid.SizeChanged+=(s,e)=>StepLamp(true);
            navGrid.Layout+=(s,e)=>{ if(!_lampTimer.Enabled) StepLamp(true); };

            // =========================================================================
            // 4. ROUNDED CONTENT FRAME (FILTER BAR + TABLES + UTILITIES + REPORT)
            // =========================================================================
            var contentOuter = new BufferedPanel
            {
                Dock = DockStyle.Fill,
                BackColor = BgMain,
                Padding = new Padding(22, 4, 22, 18)
            };

            var contentFrame = new RoundedCard
            {
                Dock = DockStyle.Fill,
                OuterColor = BgMain,
                FillColor = BgCard,
                BorderColor = BorderSubtle,
                Radius = 16,
                Padding = new Padding(10)
            };

            // Filter bar for tables (Search + "Только подозрительные")
            _filterBar = new BufferedPanel
            {
                Dock = DockStyle.Top,
                Height = 40,
                BackColor = BgCard,
                Padding = new Padding(2, 0, 2, 8)
            };

            var searchWrap = new RoundedCard
            {
                Dock = DockStyle.Left,
                Width = 252,
                OuterColor = BgCard,
                FillColor = BgList,
                BorderColor = BorderSubtle,
                Radius = 14,
                Padding = new Padding(12, 6, 12, 4)
            };
            _txtTableSearch = new TextBox
            {
                Dock = DockStyle.Fill,
                BorderStyle = BorderStyle.None,
                BackColor = BgList,
                ForeColor = TextPrimary,
                Font = new Font("Segoe UI", 9.0f)
            };
            _txtTableSearch.TextChanged += (s,e)=>{
                _searchDelay.Stop();
                if(_lastReport==null) return;
                if(_txtTableSearch.Text.Length==0) RefreshActiveTableFilter();
                else _searchDelay.Start();
            };
            _txtTableSearch.KeyDown+=(s,e)=>{
                if(e.KeyCode==Keys.Enter) { e.SuppressKeyPress=true; RefreshActiveTableFilter(); }
            };
            searchWrap.Controls.Add(_txtTableSearch);

            var lblSearchHint = new Label
            {
                Text = T("Поиск:"),
                Dock = DockStyle.Left,
                Width = 52,
                TextAlign = ContentAlignment.MiddleLeft,
                ForeColor = TextSecondary,
                Font = new Font("Segoe UI", 8.6f, FontStyle.Bold),
                BackColor = BgCard
            };

            var btnSpacer = new Panel { Dock = DockStyle.Left, Width = 10, BackColor = BgCard };

            _btnOnlySusp = new PillButton
            {
                Text = T("Подозрительные • выкл."),
                Dock = DockStyle.Left,
                Width = 204,
                BackColor = BgCard,
                FillColor = Palette.Current.Field,
                HoverColor = Palette.Current.Over,
                BorderColor = BorderSubtle,
                DrawBorder = true,
                ForeColor = TextSecondary,
                Font = new Font("Segoe UI", 8.2f, FontStyle.Bold)
            };
            _btnOnlySusp.Click += (s,e) => SetReviewFilter(!_onlySuspicious);

            _lblFilterCount = new Label
            {
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleRight,
                ForeColor = TextSecondary,
                Font = new Font("Segoe UI", 8.5f),
                BackColor = BgCard,
                Text = T("ПКМ по строке -> Проводник / SHA-256 / VirusTotal")
            };

            _filterBar.Controls.Add(_lblFilterCount);
            _filterBar.Controls.Add(_btnOnlySusp);
            _filterBar.Controls.Add(btnSpacer);
            _filterBar.Controls.Add(searchWrap);
            _filterBar.Controls.Add(lblSearchHint);

            _contentHost = new BufferedPanel
            {
                Dock = DockStyle.Fill,
                BackColor = BgCard
            };

            _lvFindings = CreateDarkListView(new[]
            {
                new Tuple<string, int>(T("Уровень"), 148),
                new Tuple<string, int>(T("Категория"), 175),
                new Tuple<string, int>(T("Запись"), 335),
                new Tuple<string, int>(T("Подробности"), 535)
            });

            _lvDiskHits = CreateDarkListView(new[]
            {
                new Tuple<string, int>(T("Тип"), 115),
                new Tuple<string, int>(T("Имя файла / папки"), 190),
                new Tuple<string, int>(T("Сигнатура"), 130),
                new Tuple<string, int>(T("Время запуска / изм."), 172),
                new Tuple<string, int>(T("Полный путь"), 455)
            });

            _lvBrowser = CreateDarkListView(new[]
            {
                new Tuple<string, int>(T("Браузер"), 155),
                new Tuple<string, int>(T("Совпадение"), 215),
                new Tuple<string, int>(T("URL из истории"), 785)
            });

            _lvDlls = CreateDarkListView(new[]
            {
                new Tuple<string, int>(T("Статус"), 185),
                new Tuple<string, int>("PID", 60),
                new Tuple<string, int>(T("Подпись"), 90),
                new Tuple<string, int>(T("Модуль (DLL)"), 230),
                new Tuple<string, int>(T("Путь на диске"), 590)
            });

            _lvMods = CreateDarkListView(new[]
            {
                new Tuple<string, int>(T("Статус"), 146),
                new Tuple<string, int>(T("Файл (.jar)"), 207),
                new Tuple<string, int>(T("Совпадение"), 160),
                new Tuple<string, int>("Mod ID", 145),
                new Tuple<string, int>(T("Путь (сборка / папка mods)"), 575)
            });

            InitializeTables();
            _toolsPanel = BuildUtilitiesPanel();

            _rtbReport = new TextBox
            {
                Dock = DockStyle.Fill,
                BackColor = BgList,
                ForeColor = TextPrimary,
                BorderStyle = BorderStyle.None,
                Font = new Font("Segoe UI", 10.5f),
                ReadOnly = true,
                Multiline=true, ScrollBars=ScrollBars.Vertical, WordWrap=true,
                Text = "Нажмите Start для запуска проверки.\r\n\r\nЗдесь появится сводка. Её можно скопировать и передать модератору."
            };
            var actions=new ContextMenuStrip();
            actions.Opening+=(sender,args)=>{
                args.Cancel=_lastReport==null;
                if(args.Cancel) return;
                actions.Items[0].Text=T("Копировать сводку");
                actions.Items[1].Text=T("Сохранить TXT");
            };
            actions.Items.Add("Copy",null,(sender,args)=>CopyDiscordSummary());
            actions.Items.Add("TXT",null,(sender,args)=>ExportReport());
            _rtbReport.ContextMenuStrip=actions;
            _rtbReport.Disposed+=(sender,args)=>actions.Dispose();
            _rtbReport.HandleCreated += (s, e) => Win32Native.ApplyScrollbars(_rtbReport.Handle, false,!Palette.Current.IsLight);

            _contentHost.Controls.Add(_lvFindings);
            _contentHost.Controls.Add(_lvDiskHits);
            _contentHost.Controls.Add(_lvBrowser);
            _contentHost.Controls.Add(_lvDlls);
            _contentHost.Controls.Add(_lvMods);

            _summaryPanel=new BufferedPanel { Dock=DockStyle.Fill,BackColor=BgList,Padding=new Padding(20,16,20,16) };
            var title=Caption(T("Сводка для модератора"),0,0,500,38,true);
            var head=new Panel { Dock=DockStyle.Top, Height=42 };
            var stamp=ButtonAt(T("Подтвердить TXT"),0,0,172,true);
            stamp.Dock=DockStyle.Right;
            stamp.Click+=(sender,e)=>RegisterSummary();
            title.Dock=DockStyle.Fill;
            head.Controls.Add(title);
            head.Controls.Add(stamp);
            _summaryHint=Caption(T("Результаты остаются на вашем компьютере."),0,0,500,40);
            _summaryHint.Dock=DockStyle.Top;
            _summaryHint.ForeColor=Palette.Current.Light;
            _summaryPanel.Controls.Add(_rtbReport);
            _summaryPanel.Controls.Add(_summaryHint);
            _summaryPanel.Controls.Add(head);

            _welcome=new WelcomeView();
            _welcome.BeginCheck.Click+=(s,e)=>StartScan();
            _contentHost.Controls.Add(_welcome);
            _lvFindings.ItemActivate+=(s,e)=>ViewSelectedFinding();

            contentFrame.Controls.Add(_contentHost);
            contentFrame.Controls.Add(_filterBar);
            contentOuter.Controls.Add(contentFrame);

            // Pin navigation directly below the header so statistics never shift the tab rail.
            _tablePage = new BufferedPanel { Dock = DockStyle.Fill, BackColor = BgMain };
            _tablePage.Controls.Add(contentOuter);
            _tablePage.Controls.Add(dashPanel);

            _auxPage = new BufferedPanel { Dock = DockStyle.Fill, BackColor = BgMain, Padding = new Padding(22, 5, 22, 18), Visible = false };
            var auxFrame = new RoundedCard
            {
                Dock = DockStyle.Fill,
                OuterColor = BgMain,
                FillColor = BgCard,
                BorderColor = BorderSubtle,
                Radius = 16,
                Padding = new Padding(10)
            };
            auxFrame.Controls.Add(_toolsPanel);
            auxFrame.Controls.Add(_summaryPanel);
            _auxPage.Controls.Add(auxFrame);

            Controls.Add(_tablePage);
            Controls.Add(_auxPage);
            Controls.Add(navPanel);
            Controls.Add(_header);

            SwitchTab(0);
        }

        private Panel BuildUtilitiesPanel()
        {
            var panel = new BufferedPanel { Dock = DockStyle.Fill, BackColor = BgCard };
            var bar = new BufferedPanel { Dock = DockStyle.Top, Height = 124, BackColor = BgCard, Padding = new Padding(2, 2, 2, 6) };

            var row1 = new BufferedFlowLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = 78,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = true,
                BackColor = BgCard
            };

            _btnToolJournal = MakeToolModePill("JournalTrace", 114);
            _btnToolJournal.Click += (s, e) => SelectToolMode(0);

            _btnToolShellBags = MakeToolModePill("ShellBags", 98);
            _btnToolShellBags.Click += (s, e) => SelectToolMode(1);

            _btnToolEverything = MakeToolModePill("Everything", 102);
            _btnToolEverything.Click += (s, e) => SelectToolMode(2);

            _btnToolUsbAnti = MakeToolModePill(T("USB / Анти-обход"), 138);
            _btnToolUsbAnti.Click += (s, e) => SelectToolMode(3);

            _cbDrive = new ComboBox
            {
                Width = 56,
                DropDownStyle = ComboBoxStyle.DropDownList,
                BackColor = Palette.Current.Field,
                ForeColor = TextPrimary,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 9.0f, FontStyle.Bold),
                Margin = new Padding(8, 5, 4, 0)
            };
            _cbDrive.HandleCreated += (s, e) => Win32Native.ApplyScrollbars(_cbDrive.Handle, false,!Palette.Current.IsLight);
            _cbDrive.Items.Add("C:");
            _cbDrive.DropDown += (s,e) => {
                if (_driveListReady) return;
                _driveListReady=true;
                try {
                    foreach (var d in DriveInfo.GetDrives())
                    {
                        string name=d.Name.TrimEnd((char)92);
                        if ((d.DriveType==DriveType.Fixed || d.DriveType==DriveType.Removable) && !_cbDrive.Items.Contains(name))
                            _cbDrive.Items.Add(name);
                    }
                } catch (IOException) { }
            };
            _cbDrive.SelectedIndex = 0;

            var txtBoxWrap = new RoundedCard
            {
                Size = new Size(310, 32),
                Margin = new Padding(6, 2, 6, 0),
                OuterColor = BgCard,
                FillColor = BgList,
                BorderColor = BorderSubtle,
                Radius = 15,
                Padding = new Padding(12, 6, 12, 4)
            };
            _txtToolQuery = new TextBox
            {
                Dock = DockStyle.Fill,
                BorderStyle = BorderStyle.None,
                BackColor = BgList,
                ForeColor = TextPrimary,
                Font = new Font("Segoe UI", 9.3f)
            };
            _txtToolQuery.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter)
                {
                    e.SuppressKeyPress = true;
                    RunActiveUtility();
                }
            };
            txtBoxWrap.Controls.Add(_txtToolQuery);

            _btnToolRun = new PillButton
            {
                Text = T("Запустить"),
                Size = new Size(88, 32),
                Margin = new Padding(2, 2, 6, 0),
                BackColor = BgCard,
                FillColor = PrimaryFill,
                HoverColor = PrimaryHover,
                Font = new Font("Segoe UI", 8.8f, FontStyle.Bold)
            };
            _btnToolRun.Click += (s, e) => RunActiveUtility();

            _btnOpenExternalEverything = new PillButton
            {
                Text = "Everything.exe ↗",
                Size = new Size(126, 32),
                Margin = new Padding(2, 2, 0, 0),
                BackColor = BgCard,
                FillColor = Palette.Current.Field,
                HoverColor = Palette.Current.Over,
                BorderColor = BorderSubtle,
                DrawBorder = true,
                ForeColor = TextSecondary,
                Font = new Font("Segoe UI", 8.2f, FontStyle.Bold),
                Visible = false
            };
            _btnOpenExternalEverything.Click += (s, e) => LaunchExternalEverything();

            row1.Controls.AddRange(new Control[]
            {
                _btnToolJournal, _btnToolShellBags, _btnToolEverything, _btnToolUsbAnti,
                _cbDrive, txtBoxWrap, _btnToolRun, _btnOpenExternalEverything
            });

            row1.SetFlowBreak(_btnToolUsbAnti,true);
            var row2 = new BufferedPanel { Dock = DockStyle.Bottom, Height = 34, BackColor = BgCard };

            _quickChipsPanel = new BufferedFlowLayoutPanel
            {
                Dock = DockStyle.Left,
                Width = 490,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                BackColor = BgCard,
                Padding = new Padding(0, 4, 0, 0)
            };

            string[] chips = { "*.exe", "*.dll", "*.jar", "zenith", "nursultan", "delta", "vape" };
            foreach (string chip in chips)
            {
                string qVal = chip;
                var b = new PillButton
                {
                    Text = chip,
                    Size = new Size(chip.Length > 6 ? 78 : 62, 24),
                    Margin = new Padding(0, 0, 5, 0),
                    BackColor = BgCard,
                    FillColor = Palette.Current.Field,
                    HoverColor = Palette.Current.Over,
                    BorderColor = BorderSubtle,
                    DrawBorder = true,
                    ForeColor = TextSecondary,
                    Font = new Font("Segoe UI", 8.0f, FontStyle.Bold)
                };
                b.Click += (s, e) =>
                {
                    _txtToolQuery.Text = qVal;
                    RunActiveUtility();
                };
                _quickChipsPanel.Controls.Add(b);
            }

            _lblToolStatus = new Label
            {
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleRight,
                ForeColor = TextSecondary,
                Font = new Font("Segoe UI", 8.5f),
                BackColor = BgCard,
                Text = "Выберите утилиту и нажмите RUN"
            };

            row2.Controls.Add(_lblToolStatus);
            row2.Controls.Add(_quickChipsPanel);

            bar.Controls.Add(row2);
            bar.Controls.Add(row1);

            _lvTools = CreateDarkListView(new[]
            {
                new Tuple<string, int>("Время", 160),
                new Tuple<string, int>("Имя / Папка", 250),
                new Tuple<string, int>("Событие / Статус", 180),
                new Tuple<string, int>("Полный путь / Детали", 565)
            });

            panel.Controls.Add(_lvTools);
            panel.Controls.Add(bar);

            SelectToolMode(1);
            return panel;
        }

        private PillButton MakeToolModePill(string text, int width)
        {
            return new PillButton
            {
                Text = text,
                Size = new Size(width, 32),
                Margin = new Padding(0, 2, 5, 0),
                BackColor = BgCard,
                DrawBorder = true,
                Font = new Font("Segoe UI", 8.5f, FontStyle.Bold)
            };
        }

        private void SelectToolMode(int mode)
        {
            if(_toolRunning) return;
            _activeToolIndex = mode;
            PillButton[] btns = { _btnToolJournal, _btnToolShellBags, _btnToolEverything, _btnToolUsbAnti };
            for (int i = 0; i < btns.Length; i++)
            {
                bool active = (i == mode);
                btns[i].FillColor = active ? Palette.Current.Selected : Palette.Current.Field;
                btns[i].HoverColor = Palette.Current.Over;
                btns[i].BorderColor = active ? PrimaryFill : BorderSubtle;
                btns[i].ForeColor = active ? TextPrimary : TextSecondary;
                btns[i].Invalidate();
            }

            _cbDrive.Visible = (mode == 0);
            _btnOpenExternalEverything.Visible = (mode == 2);
            _quickChipsPanel.Visible = (mode == 2 || mode == 0);

            _lvTools.BeginUpdate();
            _lvTools.Items.Clear();
            _lvTools.Columns.Clear();
            if (mode == 0)
            {
                _lvTools.Columns.Add(T("Время (USN)"), 165);
                _lvTools.Columns.Add(T("Файл"), 290);
                _lvTools.Columns.Add(T("Событие"), 250);
                _lvTools.Columns.Add(T("Том"), 120);
                _btnToolRun.Text = T("Журнал");
                _lblToolStatus.Text = T("JournalTrace (NTFS USN): удалённые/созданные .exe/.dll/.jar (нужен Admin)");
            }
            else if (mode == 1)
            {
                _lvTools.Columns.Add(T("Последний визит"), 165);
                _lvTools.Columns.Add(T("Папка"), 250);
                _lvTools.Columns.Add(T("Статус"), 146);
                _lvTools.Columns.Add(T("Путь из ShellBags (BagMRU)"), 590);
                _btnToolRun.Text = T("Открыть");
                _lblToolStatus.Text = T("ShellBags: история открытых папок из реестра (работает и без Admin)");
            }
            else if (mode == 2)
            {
                _lvTools.Columns.Add(T("Изменён"), 155);
                _lvTools.Columns.Add(T("Файл"), 260);
                _lvTools.Columns.Add(T("Размер"), 105);
                _lvTools.Columns.Add(T("Полный путь"), 300);
                _btnToolRun.Text = T("Найти");
                _lblToolStatus.Text = T("Введите имя или маску файла");
            }
            else
            {
                _lvTools.Columns.Add(T("Раздел"), 145);
                _lvTools.Columns.Add(T("Объект / Служба / USB"), 295);
                _lvTools.Columns.Add(T("Статус / Время"), 190);
                _lvTools.Columns.Add(T("Подробности / Путь"), 505);
                _btnToolRun.Text = T("Проверить");
                _lblToolStatus.Text = T("USB-флешки, службы (SysMain/DPS/BAM/EventLog), очистка логов и макросы");

            }
            _lvTools.EndUpdate();
            FitLastColumn(_lvTools);
        }

        private async void RunActiveUtility()
        {
            if (_scanning || _toolRunning) return;
            if (MessageBox.Show(this, _lblToolStatus.Text + Environment.NewLine + Environment.NewLine +
                    "Запустить эту утилиту с согласия владельца ПК?", "Локальные данные", MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question,MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            _toolRunning=true;
            try { await RunUtilityCore(); }
            catch(Exception ex) { if (!IsDisposed) _lblToolStatus.Text="Проверка прервана. "+ex.Message; }
            finally { _toolRunning=false; if (!IsDisposed) _btnToolRun.Enabled=true; }
        }

        private async Task RunUtilityCore()
        {
            int mode = _activeToolIndex;
            string query = (_txtToolQuery.Text ?? "").Trim();
            string drive = _cbDrive.SelectedItem != null ? _cbDrive.SelectedItem.ToString() : "C:";

            _btnToolRun.Enabled = false;
            _lvTools.BeginUpdate();
            _lvTools.Items.Clear();
            _lvTools.EndUpdate();

            if (mode == 0)
            {
                _lblToolStatus.Text = "Читаю NTFS USN Journal диска " + drive + "...";
                string err = null;
                List<UsnEntry> entries = await Task.Run(() => ForensicTools.ReadJournalTrace(drive, query, 500, out err));

                var batch = new List<ListViewItem>(entries.Count + 1);
                if (!string.IsNullOrEmpty(err))
                {
                    var warn = new ListViewItem(DateTime.Now.ToString("HH:mm:ss"));
                    warn.SubItems.Add("Нет доступа");
                    warn.SubItems.Add("ТРЕБУЕТСЯ ADMIN");
                    warn.SubItems.Add(err);
                    warn.ForeColor = AccentAmber;
                    batch.Add(warn);
                    _lblToolStatus.Text = err;
                }
                else
                {
                    int cheatHits = 0;
                    foreach (var u in entries)
                    {
                        var it = new ListViewItem(u.Timestamp == DateTime.MinValue ? "—" : u.Timestamp.ToString("yyyy-MM-dd HH:mm:ss"));
                        it.SubItems.Add(u.FileName);
                        it.SubItems.Add(u.Reason);
                        it.SubItems.Add(u.Drive);
                        if (u.Highlight) { it.ForeColor = AlertText; cheatHits++; }
                        else if (u.Reason.Contains("УДАЛЁН")) it.ForeColor = AccentAmber;
                        else it.ForeColor = TextPrimary;
                        batch.Add(it);
                    }
                    _lblToolStatus.Text = string.Format("JournalTrace ({0}): {1} записей | подозрительных: {2}", drive, entries.Count, cheatHits);
                }
                _lvTools.BeginUpdate();
                _lvTools.Items.AddRange(batch.ToArray());
                _lvTools.EndUpdate();
            }
            else if (mode == 1)
            {
                _lblToolStatus.Text = "Декодирую ShellBags (BagMRU)...";
                List<ShellBagEntry> bags = await Task.Run(() => ForensicTools.ReadShellBags(query));

                var batch = new List<ListViewItem>(bags.Count);
                int cheatHits = 0;
                foreach (var b in bags)
                {
                    var it = new ListViewItem(b.LastOpened == DateTime.MinValue ? "—" : b.LastOpened.ToString("yyyy-MM-dd HH:mm:ss"));
                    it.SubItems.Add(b.FolderName);
                    it.SubItems.Add(b.Highlight ? "ЧИТ-ПАПКА" : T("Папка"));
                    it.SubItems.Add(b.FullPath);
                    it.Tag = b.FullPath;
                    if (b.Highlight) { it.ForeColor = AlertText; cheatHits++; }
                    else it.ForeColor = TextPrimary;
                    batch.Add(it);
                }
                _lvTools.BeginUpdate();
                _lvTools.Items.AddRange(batch.ToArray());
                _lvTools.EndUpdate();
                _lblToolStatus.Text = string.Format("ShellBags: {0} папок | совпадений с читами: {1}", bags.Count, cheatHits);
            }
            else if (mode == 2)
            {
                if (string.IsNullOrEmpty(query))
                {
                    query = "*.exe";
                    _txtToolQuery.Text = query;
                }
                _lblToolStatus.Text = "Ищу «" + query + "» по дискам и профилю...";
                var sw = Stopwatch.StartNew();
                List<SearchHit> hits = await Task.Run(() => ForensicTools.FastFileSearch(query, 400));
                sw.Stop();

                var batch = new List<ListViewItem>(hits.Count);
                int cheatHits = 0;
                foreach (var h in hits)
                {
                    var it = new ListViewItem(h.Modified == DateTime.MinValue ? "—" : h.Modified.ToString("yyyy-MM-dd HH:mm:ss"));
                    it.SubItems.Add(h.Name);
                    it.SubItems.Add(h.SizeText);
                    it.SubItems.Add(h.FullPath);
                    it.Tag = h.FullPath;
                    if (h.Highlight) { it.ForeColor = AlertText; cheatHits++; }
                    else it.ForeColor = TextPrimary;
                    batch.Add(it);
                }
                _lvTools.BeginUpdate();
                _lvTools.Items.AddRange(batch.ToArray());
                _lvTools.EndUpdate();
                _lblToolStatus.Text = string.Format("Найдено: {0} файлов за {1:0.00}с | подозрительных: {2}", hits.Count, sw.Elapsed.TotalSeconds, cheatHits);
            }
            else
            {
                _lblToolStatus.Text = "Проверяю USB-флешки, службы, EventLog и макросы мышек...";
                var data = await Task.Run(() => Tuple.Create(
                    ForensicTools.CheckAntiBypassAndServices(),
                    ForensicTools.ReadUsbHistory(),
                    ForensicTools.ScanMacrosAndMouseSoftware()));

                string qLow = query.ToLowerInvariant();
                var batch = new List<ListViewItem>();

                foreach (var ab in data.Item1)
                {
                    if (!string.IsNullOrEmpty(qLow) && (ab.Name + ab.Details).ToLowerInvariant().IndexOf(qLow) < 0) continue;
                    var it = new ListViewItem("АНТИ-ОБХОД");
                    it.SubItems.Add(ab.Name);
                    it.SubItems.Add(ab.Status);
                    it.SubItems.Add(ab.Details);
                    it.ForeColor = ab.Critical ? AlertText : (ab.Suspicious ? AccentAmber : AccentGreen);
                    batch.Add(it);
                }

                foreach (var m in data.Item3)
                {
                    if (!string.IsNullOrEmpty(qLow) && (m.Name + m.Path).ToLowerInvariant().IndexOf(qLow) < 0) continue;
                    var it = new ListViewItem("МАКРОСЫ / МЫШЬ");
                    it.SubItems.Add(m.Name);
                    it.SubItems.Add(m.LastModified == DateTime.MinValue ? "—" : m.LastModified.ToString("yyyy-MM-dd HH:mm"));
                    it.SubItems.Add(m.Path);
                    it.Tag = m.Path;
                    it.ForeColor = m.Recent ? AlertText : AccentAmber;
                    batch.Add(it);
                }

                foreach (var u in data.Item2)
                {
                    if (!string.IsNullOrEmpty(qLow) && (u.DeviceName + u.Serial).ToLowerInvariant().IndexOf(qLow) < 0) continue;
                    var it = new ListViewItem(u.Recent ? "USB (НЕДАВНО!)" : "USB ФЛЕШКА");
                    it.SubItems.Add(u.DeviceName);
                    it.SubItems.Add(u.LastSeen == DateTime.MinValue ? "—" : u.LastSeen.ToString("yyyy-MM-dd HH:mm:ss"));
                    it.SubItems.Add(u.Source + " | " + u.Serial);
                    it.ForeColor = u.Recent ? AlertText : AccentCyan;
                    batch.Add(it);
                }

                _lvTools.BeginUpdate();
                _lvTools.Items.AddRange(batch.ToArray());
                _lvTools.EndUpdate();
                _lblToolStatus.Text = string.Format("Служб/проверок: {0} | USB: {1} | Макросы/мышь: {2}",
                    data.Item1.Count, data.Item2.Count, data.Item3.Count);
            }

            _btnToolRun.Enabled = true;
        }

        private void LaunchExternalEverything()
        {
            string[] candidates =
            {
                @"C:\Program Files\Everything\Everything.exe",
                @"C:\Program Files (x86)\Everything\Everything.exe",
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Everything\Everything.exe")
            };
            foreach (string c in candidates)
            {
                if (File.Exists(c))
                {
                    try
                    {
                        string q = (_txtToolQuery.Text ?? "").Trim();
                        Process.Start(c, string.IsNullOrEmpty(q) ? "" : ("-s \"" + q.Replace("\"", "") + "\""));
                        return;
                    }
                    catch { }
                }
            }
            MessageBox.Show(this,
                "Внешний Voidtools Everything не установлен — используйте встроенный поиск прямо здесь (кнопка SEARCH).",
                "NeurasCheck", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private Label MakeTimeLabel(string text)
        {
            return new Label
            {
                Text = text,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                Font = new Font("Segoe UI", 8.6f, FontStyle.Bold),
                ForeColor = Palette.Current.Body,
                BackColor = BgStrip,
                AutoEllipsis = true
            };
        }

        private bool _navReady;
        private float _lampX = -1, _lampFrom, _lampProgress;
        
        private bool _lampHighRes;
        private readonly Timer _lampTimer = new Timer { Interval = 10 };
        private readonly Stopwatch _lampTime = new Stopwatch();
        private const double SlideMs = 285.0;

        private void StartLampTimer()
        {
            if (!_lampHighRes)
                _lampHighRes = Win32Native.BeginHighResTimer();
            _lampTimer.Start();
        }

        private void StopLamp()
        {
            _lampTimer.Stop();
            if (_lampHighRes)
            {
                Win32Native.EndHighResTimer();
                _lampHighRes = false;
            }
        }

        private void BeginSlide()
        {
            if (!Visible || _lampX < 0 || WindowState == FormWindowState.Minimized) { StepLamp(true); return; }
            _lampFrom = _lampX;
            _lampProgress = 0f;
            
            _lampTime.Restart();
            StartLampTimer();
        }

        private void StepLamp(bool snap)
        {
            if (_navTabs == null || _activeTab < 0) return;
            var target = _navTabs[_activeTab];
            if (target == null || target.Width < 5) return;
            float x = target.Left + target.Width / 2f;
            if (snap || _lampX < 0 || !Visible || WindowState == FormWindowState.Minimized)
            {
                StopLamp();
                _lampProgress = 1f;
                _lampX = x;
            }
            else
            {
                _lampProgress = (float)(_lampTime.Elapsed.TotalMilliseconds / (_pace==0 ? 175.0 : _pace==2 ? 440.0 : SlideMs));
                if (_lampProgress >= 1f)
                {
                    StopLamp();
                    _lampProgress = 1f;
                    _lampX = x;
                }
                else
                {
                    float u = _lampProgress;
                    float eased = (float)ScrollIntro.Ease(u);
                    _lampX = _lampFrom + (x - _lampFrom) * eased;
                }
            }
            if(_pageSlide!=null) {
                if(_lampProgress>=1f) EndPageSlide();
                else _pageSlide.Advance(_lampProgress);
            }
            foreach (var button in _navTabs)
            {
                float last = button.Lamp;
                float next = _lampX - button.Left;
                button.Lamp = next;
                bool had = last > -44 && last < button.Width + 44;
                bool has = next > -44 && next < button.Width + 44;
                if (!had && !has) continue;
                int x1, x2;
                if (had && has)
                {
                    x1 = (int)Math.Floor(Math.Min(last, next)) - 44;
                    x2 = (int)Math.Ceiling(Math.Max(last, next)) + 44;
                }
                else if (had)
                {
                    x1 = (int)Math.Floor(last) - 44;
                    x2 = (int)Math.Ceiling(last) + 44;
                }
                else
                {
                    x1 = (int)Math.Floor(next) - 44;
                    x2 = (int)Math.Ceiling(next) + 44;
                }
                if (x1 < 0) x1 = 0;
                if (x2 > button.Width) x2 = button.Width;
                if (x2 > x1)
                    button.Invalidate(new Rectangle(x1, 0, x2 - x1, Math.Min(26, button.Height)));
            }
        }

        private void SwitchTab(int index)
        {
            EndPageSlide();
            _searchDelay.Stop();
            int previous = _activeTab;
            _activeTab = index;
            for (int i = 0; i < _navTabs.Length; i++)
            {
                if (_navReady && i != previous && i != index) continue;
                bool active = (i == index);
                _navTabs[i].FillColor = active ? Palette.Current.Selected : BgCard;
                _navTabs[i].HoverColor = active ? Palette.Current.Selected : Palette.Current.Field;
                _navTabs[i].BorderColor = active ? PrimaryFill : BorderSubtle;
                _navTabs[i].ForeColor = active ? Palette.Current.Light : TextSecondary;
                _navTabs[i].Invalidate();
            }

            bool wasReady = _navReady;
            bool slide = wasReady && previous != index;
            _navReady = true;

            bool toTable = index <= 4;
            bool pageChanged = !wasReady || (previous <= 4) != toTable;
            int pageTop = _header.Height + _navPanel.Height;
            Rectangle expectedPage = new Rectangle(0, pageTop, ClientSize.Width, Math.Max(0, ClientSize.Height - pageTop));
            bool targetBoundsStale = toTable ? (_tablePage.Bounds != expectedPage) : (_auxPage.Bounds != expectedPage);
            bool needFormLayout = pageChanged && targetBoundsStale;
            bool tableViewChanged = toTable && (_lastTableTab != index || _lastTableTab < 0);
            bool auxViewChanged = !toTable && (_lastAuxTab != index || _lastAuxTab < 0);

            if (needFormLayout) SuspendLayout();
            _tablePage.SuspendLayout();
            _auxPage.SuspendLayout();
            if (toTable) _contentHost.SuspendLayout();
            try
            {
                if (toTable)
                {
                    // Show incoming view before hiding outgoing view to avoid blank-frame flashes.
                    if (tableViewChanged)
                    {
                        SetVisible(_lvDiskHits, index == 1);
                        SetVisible(_lvBrowser, index == 2);
                        SetVisible(_lvDlls, index == 3);
                        SetVisible(_lvMods, index == 4);
                        SetVisible(_btnOnlySusp, index != 2);
                        _lastTableTab = index;
                    }
                    SetVisible(_tablePage, true);
                    UpdateWelcome();
                    SetVisible(_auxPage, false);
                }
                else
                {
                    if (auxViewChanged)
                    {
                        SetVisible(_toolsPanel, index == 5);
                        SetVisible(_summaryPanel, index == 6);
                        _lastAuxTab = index;
                    }
                    SetVisible(_auxPage, true);
                    SetVisible(_tablePage, false);
                    UpdateWelcome();
                }
            }
            finally
            {
                if (needFormLayout) ResumeLayout(true);
                bool runTableLayout = toTable && (_tablePageLayoutDirty || targetBoundsStale);
                bool runAuxLayout = !toTable && (_auxPageLayoutDirty || targetBoundsStale || auxViewChanged);
                _tablePage.ResumeLayout(runTableLayout);
                _auxPage.ResumeLayout(runAuxLayout);
                if (toTable) _contentHost.ResumeLayout(tableViewChanged || _tablePageLayoutDirty || targetBoundsStale);
                if (toTable) _tablePageLayoutDirty = false;
                else _auxPageLayoutDirty = false;
            }

            if (index == 0) FitLastColumn(_lvFindings);
            else if (index == 1) FitLastColumn(_lvDiskHits);
            else if (index == 2) FitLastColumn(_lvBrowser);
            else if (index == 3) FitLastColumn(_lvDlls);
            else if (index == 4) FitLastColumn(_lvMods);
            else if (index == 5) FitLastColumn(_lvTools);

            if (index <= 4 && _lastReport != null)
                RefreshActiveTableFilter();

            if (slide) BeginSlide();
            else if (!_lampTimer.Enabled) StepLamp(true);
        }

        private ListView CreateDarkListView(Tuple<string, int>[] cols, bool fileActions=true)
        {
            var lv = new ListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                GridLines = false,
                BackColor = BgList,
                ForeColor = TextPrimary,
                BorderStyle = BorderStyle.None,
                Font = _fntListRow,
                HeaderStyle = ColumnHeaderStyle.Nonclickable,
                OwnerDraw = true
            };

            lv.GetType()
                .GetProperty("DoubleBuffered", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .SetValue(lv, true, null);

            foreach (var c in cols)
                lv.Columns.Add(c.Item1, c.Item2);

            // Apply Windows native dark scrollbars + dark column header + auto-fit last column (zero white gaps!)
            lv.HandleCreated += (s, e) =>
            {
                Win32Native.ApplyScrollbars(lv.Handle, true,!Palette.Current.IsLight);
                FitLastColumn(lv);
            };
            lv.SizeChanged += (s, e) => FitLastColumn(lv);

            lv.DrawColumnHeader += (s, e) =>
            {
                e.Graphics.FillRectangle(_brColBg, e.Bounds);
                e.Graphics.DrawLine(_penBorder, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);

                TextRenderer.DrawText(e.Graphics, e.Header.Text,
                    _fntColHeader,
                    new Rectangle(e.Bounds.X + 8, e.Bounds.Y, Math.Max(1, e.Bounds.Width - 10), e.Bounds.Height),
                    TextSecondary,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            };

            lv.DrawItem += (s, e) => { };
            lv.DrawSubItem += (s, e) =>
            {
                bool selected = e.Item.Selected;
                SolidBrush bg = selected ? _brRowSel : (e.ItemIndex % 2 == 0 ? _brRowEven : _brRowOdd);
                e.Graphics.FillRectangle(bg, e.Bounds);

                string txt = e.SubItem.Text;
                if (!string.IsNullOrEmpty(txt))
                {
                    Color fg = e.ColumnIndex == 0 ? Palette.Current.RowColor(e.Item.ForeColor) : TextPrimary;
                    Font fnt = e.ColumnIndex == 0 ? _fntListRowBold : _fntListRow;
                    TextRenderer.DrawText(e.Graphics, txt, fnt,
                        new Rectangle(e.Bounds.X + 8, e.Bounds.Y, Math.Max(1, e.Bounds.Width - 12), e.Bounds.Height),
                        fg,
                        TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                }
            };

            if (!fileActions) return lv;
            var menu = new ContextMenuStrip
            {
                Renderer = new ToolStripProfessionalRenderer(new DarkMenuColors()),
                BackColor = BgCard,
                ForeColor = TextPrimary,
                ShowImageMargin = false
            };
            Action<string, EventHandler> addItem = (txt, handler) =>
            {
                var mi = new ToolStripMenuItem(txt, null, handler) { ForeColor = TextPrimary };
                menu.Items.Add(mi);
            };
            addItem(T("Открыть в Проводнике"), (s, e) => OpenSelectedInExplorer(lv));
            addItem(T("Скопировать строку"), (s, e) => CopySelectedRow(lv));
            menu.Items.Add(new ToolStripSeparator());
            addItem(T("Скопировать SHA-256 файла"), (s, e) => HashSelectedFile(lv, false));
            addItem(T("Проверить на VirusTotal ↗"), (s, e) => HashSelectedFile(lv, true));
            menu.Opening+=(s,e)=>{ if(lv==_lvFindings && _lastReport!=null && _lastReport.Options.PythonOnly) e.Cancel=true; };
            lv.ContextMenuStrip = menu;

            return lv;
        }

        private static void FitLastColumn(ListView lv)
        {
            if (lv == null || lv.Columns.Count == 0 || lv.ClientSize.Width <= 40) return;
            int sum = 0;
            for (int i = 0; i < lv.Columns.Count - 1; i++)
                sum += lv.Columns[i].Width;
            int target = lv.ClientSize.Width - sum - 2;
            if (target > 75 && Math.Abs(lv.Columns[lv.Columns.Count - 1].Width - target) > 2)
                lv.Columns[lv.Columns.Count - 1].Width = target;
        }

        private async void HashSelectedFile(ListView lv, bool openVirusTotal)
        {
            if (lv.SelectedIndices.Count == 0) return;
            string path = lv.Items[lv.SelectedIndices[0]].Tag as string;
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                MessageBox.Show(this,
                    "Файл не найден на диске (возможно, уже удалён или это запись реестра/URL).",
                    "NeurasCheck — SHA-256", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            _lblStatus.Text = "Считаю SHA-256 для " + Path.GetFileName(path) + "...";
            string sha = await Task.Run(() => ForensicTools.ComputeSha256(path));
            if (string.IsNullOrEmpty(sha))
            {
                _lblStatus.Text = "Не удалось прочитать файл для SHA-256.";
                return;
            }

            try { Clipboard.SetText(sha); } catch { }
            _lblStatus.Text = "SHA-256 скопирован: " + sha;

            if (openVirusTotal)
            {
                try
                {
                    Process.Start("https://www.virustotal.com/gui/file/" + sha);
                }
                catch { }
            }
        }

        private void OpenSelectedInExplorer(ListView lv)
        {
            if (lv.SelectedIndices.Count == 0) return;
            string path = lv.Items[lv.SelectedIndices[0]].Tag as string;
            if (string.IsNullOrEmpty(path)) return;
            try
            {
                if (File.Exists(path))
                    Process.Start("explorer.exe", "/select,\"" + path + "\"");
                else if (Directory.Exists(path))
                    Process.Start("explorer.exe", "\"" + path + "\"");
                else
                    MessageBox.Show(this, "Файл или папка уже удалены с диска:\r\n" + path, "NeurasCheck", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch { }
        }

        private void CopySelectedRow(ListView lv)
        {
            if (lv.SelectedIndices.Count == 0) return;
            var parts = lv.Items[lv.SelectedIndices[0]].SubItems.Cast<ListViewItem.ListViewSubItem>().Select(x => x.Text);
            try { Clipboard.SetText(string.Join(" | ", parts)); } catch { }
        }

        private void UpdateTimes(ScanReport r)
        {
            bool python=r.Options.PythonOnly;
            bool folder=r.Options.FolderOnly || python;
            _lblTimeBoot.Text=python ? r.Scope : folder ? T("Режим • папка модов") : T("Запуск ПК • ")+r.SystemBootTime.ToString("dd.MM HH:mm:ss");
            _lblTimeMc.Text=folder ? T("Игрок • ")+r.PlayerLabel : T("Запуск MC • ")+(r.MinecraftStartTime.HasValue ? r.MinecraftStartTime.Value.ToString("HH:mm:ss") : "—");
            _lblTimeExp.Text=python ? "Прочитано • "+r.PythonRead+" из "+r.PythonTotal : folder ? T("Прочитано JAR • ")+(r.ModsScanned-r.Unreadable) : "Explorer • "+(r.ExplorerStartTime.HasValue ? r.ExplorerStartTime.Value.ToString("HH:mm:ss") : "—");
            _lblTimeScan.Text="#"+r.CaseId+"   •   "+r.Timestamp.ToString("HH:mm");
            _lblStatus.Text=string.Format(T("Готово за {0:0.0} с   •   Подозрительные {1}   •   Контекст {2}"),r.ScanDurationSec,r.ReviewCount,r.ContextCount);
        }
        private void PopulateResults(ScanReport r)
        {
            bool python=r.Options.PythonOnly;
            bool folder=r.Options.FolderOnly || python;
            UpdateTimes(r);
            _navTabs[0].Text = T("Находки");
            _navTabs[1].Text=T("EXE и ПК");
            _navTabs[2].Text=T("Браузер");
            _navTabs[3].Text="DLL";
            for(int i=1;i<=3;i++) _navTabs[i].Enabled=!folder;
            _navTabs[4].Text=T("Моды");

            _summaryHint.Text="";
            _rtbReport.Text=r.BuildTextReport();
            _rtbReport.SelectionStart=0;
            // Show the shareable summary first, keeping local paths and player names off this page.
            SwitchTab(6);
        }

        private void SetReviewFilter(bool enabled)
        {
            _onlySuspicious=enabled;
            _btnOnlySusp.Text = _onlySuspicious ? T("Подозрительные • вкл.") : T("Подозрительные • выкл.");
            _btnOnlySusp.FillColor = _onlySuspicious ? Palette.Current.Selected : Palette.Current.Field;
            _btnOnlySusp.HoverColor = Palette.Current.Over;
            _btnOnlySusp.BorderColor = _onlySuspicious ? PrimaryFill : BorderSubtle;
            _btnOnlySusp.ForeColor = _onlySuspicious ? TextPrimary : TextSecondary;
            _btnOnlySusp.Invalidate();
            RefreshActiveTableFilter();
        }

        private void RefreshActiveTableFilter()
        {
            _searchDelay.Stop();
            if (_lastReport == null || _activeTab>4) return;
            string q = _txtTableSearch.Text.Trim();
            bool onlySusp = _onlySuspicious;
            int shown = 0, total = 0;

            if (_activeTab == 0) { total = _lastReport.Findings.Count; shown = _findings.Show(_lastReport, q, onlySusp); }
            else if (_activeTab == 1) { total = _lastReport.DiskHits.Count; shown = _diskHits.Show(_lastReport, q, onlySusp); }
            else if (_activeTab == 2) { total = _lastReport.BrowserHits.Count; shown = _browser.Show(_lastReport, q, false); }
            else if (_activeTab == 3) { total = _lastReport.LoadedDlls.Count; shown = _dlls.Show(_lastReport, q, onlySusp); }
            else if (_activeTab == 4) { total = _lastReport.Mods.Count; shown = _mods.Show(_lastReport, q, onlySusp); }

            string filterText = string.Format(T("Показано {0} из {1}  •  "), shown, total)
                + (_lastReport.Options.PythonOnly ? T("Двойной щелчок для пояснения") : T("ПКМ для действий"));
            if (_lblFilterCount.Text != filterText)
                _lblFilterCount.Text = filterText;
        }

        protected override bool ProcessCmdKey(ref Message msg,Keys keyData)
        {
            if(_intro!=null) {
                if(keyData==Keys.Down || keyData==Keys.PageDown || keyData==Keys.Enter || keyData==Keys.Space) {
                    _intro.Reveal(); return true;
                }
                if(keyData==Keys.Tab || keyData==(Keys.Shift|Keys.Tab)) return true;
            }
            if(keyData==(Keys.Control|Keys.S) && _lastReport!=null) { ExportReport(); return true; }
            return base.ProcessCmdKey(ref msg,keyData);
        }

        private void CopyDiscordSummary()
        {
            if (_lastReport == null) return;
            try
            {
                Clipboard.SetText(_lastReport.BuildDiscordSummary());
                _summaryHint.Text=_lblStatus.Text = T("Сводка скопирована. Вставьте её в чат модератора.");
            }
            catch { MessageBox.Show(this,"Буфер обмена занят. Повторите копирование.","NeurasCheck"); }
        }

        private void ExportReport()
        {
            if (_lastReport == null) return;
            using (var dlg = new SaveFileDialog())
            {
                dlg.Title = T("Сохранить отчёт проверки NeurasCheck");
                dlg.Filter = "Текстовый отчёт (*.txt)|*.txt";
                dlg.FileName = "NeurasCheck_" + _lastReport.CaseId + ".txt";
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    try {
                        File.WriteAllBytes(dlg.FileName,Receipt.Bytes(_lastReport));
                        _summaryHint.Text=_lblStatus.Text=T("Сводка сохранена без личных данных.");
                    }
                    catch (Exception) { _summaryHint.Text=_lblStatus.Text=T("Сохранить сводку не удалось. Выберите другую папку."); }
                }
            }
        }
    }
}
