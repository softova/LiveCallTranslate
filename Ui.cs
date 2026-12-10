// 通话同传 LiveCallTranslate v1.2.2 界面层
// 设计：深青→蓝渐变 + 橙色点缀，与 Logo 统一；字大按钮大，高缩放不截断。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace LiveCallTranslate
{
    static class Theme
    {
        public static readonly Color DeepTeal = Color.FromArgb(7, 89, 105);
        public static readonly Color Teal = Color.FromArgb(13, 148, 136);
        public static readonly Color Blue = Color.FromArgb(37, 99, 235);
        public static readonly Color Orange = Color.FromArgb(249, 115, 22);
        public static readonly Color Ink = Color.FromArgb(18, 38, 54);
        public static readonly Color Muted = Color.FromArgb(100, 118, 135);
        public static readonly Color Bg = Color.FromArgb(238, 243, 248);
        public static readonly Color Card = Color.White;
        public static readonly Color Border = Color.FromArgb(205, 218, 230);
        public static readonly Color Soft = Color.FromArgb(244, 248, 251);
        public const string FontName = "Microsoft YaHei UI";
        public static readonly Color GreenBg = Color.FromArgb(236, 248, 243);
        public static readonly Color GreenBorder = Color.FromArgb(120, 205, 165);
        public static readonly Color GreenText = Color.FromArgb(18, 95, 62);
        public static readonly Color YellowBg = Color.FromArgb(255, 248, 224);
        public static readonly Color YellowBorder = Color.FromArgb(240, 200, 90);
        public static readonly Color YellowText = Color.FromArgb(133, 95, 0);
        public static readonly Color RedBg = Color.FromArgb(253, 236, 234);
        public static readonly Color RedBorder = Color.FromArgb(240, 150, 140);
        public static readonly Color RedText = Color.FromArgb(165, 35, 25);

        public static GraphicsPath Rounded(Rectangle r, int radius)
        {
            var p = new GraphicsPath();
            if (r.Width <= 0 || r.Height <= 0) return p;
            radius = Math.Max(0, Math.Min(radius, Math.Min(r.Width, r.Height) / 2));
            if (radius == 0) { p.AddRectangle(r); return p; }
            int d = radius * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
        public static void FillGradient(Graphics g, Rectangle r, Color c1, Color c2)
        {
            if (r.Width <= 0 || r.Height <= 0) return;
            try
            {
                using (var b = new LinearGradientBrush(r, c1, c2, 45f))
                    g.FillRectangle(b, r);
            }
            catch { try { using (var b = new SolidBrush(c1)) g.FillRectangle(b, r); } catch { } }
        }
        public static Font SafeFont(float size, FontStyle style)
        {
            try { return new Font(FontName, size, style); }
            catch { return new Font(FontFamily.GenericSansSerif, size, style); }
        }
        public static Image LoadLogo()
        {
            try
            {
                var asm = Assembly.GetExecutingAssembly();
                using (var st = asm.GetManifestResourceStream("LiveCallTranslate.logo.png"))
                {
                    // 必须复制成独立 Bitmap：Image.FromStream 要求流在图片整个
                    // 生命周期内保持打开，流一释放真机绘制就抛 GDI+ 异常闪退
                    // （无显示器的测试环境不触发绘制，所以测不出来）。
                    if (st != null)
                        using (var img = Image.FromStream(st))
                            return new Bitmap(img);
                }
            }
            catch { }
            return null;
        }
        public static Icon LoadIcon()
        {
            try { return Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch { return null; }
        }
    }

    // 模式大卡片按钮（选中=渐变填充，未选=浅色描边）
    class ModeCard : Button
    {
        public string Title = "";
        public string Sub = "";
        public string StateHint = "点此启动";
        bool _selected;
        public bool Selected
        {
            get { return _selected; }
            set { _selected = value; Invalidate(); }
        }
        public ModeCard()
        {
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            BackColor = Theme.Bg;
            Cursor = Cursors.Hand;
            Height = 74;
            Dock = DockStyle.Fill;
            Margin = new Padding(4, 2, 4, 2);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            try { PaintCore(e); }
            catch (Exception ex) { CrashLog.Write("paint", ex); try { base.OnPaint(e); } catch { } }
        }
        void PaintCore(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Bg);
            var r = new Rectangle(2, 2, Width - 5, Height - 5);
            using (var path = Theme.Rounded(r, 18))
            {
                if (_selected)
                {
                    using (var b = new LinearGradientBrush(r, Theme.Teal, Theme.Blue, 45f))
                        g.FillPath(b, path);
                    using (var pen = new Pen(Theme.Orange, 4)) g.DrawPath(pen, path);
                }
                else
                {
                    using (var b = new SolidBrush(Color.FromArgb(233, 238, 244))) g.FillPath(b, path);
                    using (var pen = new Pen(Theme.Border, 2)) g.DrawPath(pen, path);
                }
            }
            Color tc = _selected ? Color.White : Color.FromArgb(90, 105, 120);
            Color sc = _selected ? Color.FromArgb(225, 245, 250) : Color.FromArgb(130, 145, 160);
            using (var f = new Font(Theme.FontName, 14.5f, FontStyle.Bold))
            using (var b = new SolidBrush(tc))
                g.DrawString(Title, f, b, 16, 3);
            using (var f = new Font(Theme.FontName, 9.5f))
            using (var b = new SolidBrush(sc))
                g.DrawString(Sub, f, b, 16, 27);
            // 状态徽标：选中=橙色「✓ 当前模式 · 运行中」，未选=灰色提示，肉眼一眼可辨
            string badge = _selected ? "✓ 当前模式 · 运行中" : StateHint;
            using (var f = new Font(Theme.FontName, 10f, FontStyle.Bold))
            {
                var sz = g.MeasureString(badge, f);
                int bw = (int)sz.Width + 24, bh = 21;
                var br = new Rectangle(16, Height - bh - 5, bw, bh);
                using (var path = Theme.Rounded(br, 14))
                using (var b = new SolidBrush(_selected ? Theme.Orange : Color.FromArgb(215, 224, 233)))
                    g.FillPath(b, path);
                using (var b = new SolidBrush(_selected ? Color.White : Color.FromArgb(95, 110, 125)))
                    g.DrawString(badge, f, b, br.X + 12, br.Y + 4);
            }
        }
    }

    // 拨动开关
    class ToggleSwitch : CheckBox
    {
        public ToggleSwitch()
        {
            AutoSize = false;
            Size = new Size(58, 32);
            Cursor = Cursors.Hand;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            try { PaintCore(e); }
            catch (Exception ex) { CrashLog.Write("paint", ex); try { base.OnPaint(e); } catch { } }
        }
        void PaintCore(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Card);
            var r = new Rectangle(1, 3, 56, 27);
            using (var path = Theme.Rounded(r, 13))
            using (var b = new SolidBrush(Checked ? Theme.Teal : Color.FromArgb(195, 205, 215)))
                g.FillPath(b, path);
            int kx = Checked ? 31 : 5;
            using (var b = new SolidBrush(Color.White))
                g.FillEllipse(b, kx, 7, 20, 20);
        }
    }

    // 电平条
    class LevelBar : Panel
    {
        double _level;
        public double Level
        {
            set
            {
                double v = Math.Max(0, Math.Min(1, value * 3));
                if (Math.Abs(v - _level) > 0.01) { _level = v; Invalidate(); }
            }
        }
        public LevelBar()
        {
            Height = 13;
            Dock = DockStyle.Fill;
            DoubleBuffered = true;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            try { PaintCore(e); }
            catch (Exception ex) { CrashLog.Write("paint", ex); try { base.OnPaint(e); } catch { } }
        }
        void PaintCore(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Card);
            var r = new Rectangle(0, 2, Width - 1, Height - 5);
            using (var path = Theme.Rounded(r, 7))
            using (var b = new SolidBrush(Color.FromArgb(226, 233, 240)))
                g.FillPath(b, path);
            int w = (int)(r.Width * _level);
            if (w > 14)
            {
                var fr = new Rectangle(r.X, r.Y, w, r.Height);
                using (var path = Theme.Rounded(fr, 7))
                using (var b = new LinearGradientBrush(fr, Theme.Teal,
                    _level > 0.85 ? Theme.Orange : Theme.Blue, 0f))
                    g.FillPath(b, path);
            }
        }
    }

    class GradientHeader : Panel
    {
        public GradientHeader() { DoubleBuffered = true; }
        protected override void OnPaint(PaintEventArgs e)
        {
            try { PaintCore(e); }
            catch (Exception ex) { CrashLog.Write("paint", ex); try { base.OnPaint(e); } catch { } }
        }
        void PaintCore(PaintEventArgs e)
        {
            Theme.FillGradient(e.Graphics, ClientRectangle, Theme.DeepTeal, Theme.Blue);
            base.OnPaint(e);
        }
    }

    class RoundedPanel : Panel
    {
        public Color FillColor = Theme.Card;
        public Color BorderColor = Theme.Border;
        public RoundedPanel() { DoubleBuffered = true; }
        protected override void OnPaint(PaintEventArgs e)
        {
            try { PaintCore(e); }
            catch (Exception ex) { CrashLog.Write("paint", ex); try { base.OnPaint(e); } catch { } }
        }
        void PaintCore(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Bg);
            var r = new Rectangle(1, 1, Width - 3, Height - 3);
            using (var path = Theme.Rounded(r, 16))
            {
                using (var b = new SolidBrush(FillColor)) g.FillPath(b, path);
                using (var pen = new Pen(BorderColor)) g.DrawPath(pen, path);
            }
            base.OnPaint(e);
        }
    }

    // ---------------- 主界面 ----------------
    class MainForm : Form
    {
        AppSettings _s;
        Controller _ctl;
        ModeCard _btnNormal, _btnTranslate;
        Label _status, _engine, _micWarn;
        RoundedPanel _statusCard;
        Button _btnRepair;
        HealthReport _health;
        RepairForm _repairForm;
        bool _startupChecked;

        // 验收访问器（--ui-test 真实点击后断言状态）
        internal Controller CtlForTest { get { return _ctl; } }
        internal string StatusForTest { get { return _status.Text; } }
        internal string MicWarnForTest { get { return _micWarn.Text; } }
        internal bool MicWarnVisibleForTest { get { return _micWarn.Visible; } }
        internal string EngineForTest { get { return _engine.Text; } }
        internal bool RepairVisibleForTest { get { return _btnRepair.Visible; } }
        internal bool SubtitleOpenForTest { get { return _subtitle != null && !_subtitle.IsDisposed; } }
        LevelBar _micBar, _peerBar;
        ToggleSwitch _chkMy, _chkWeb, _chkPeer;
        ComboBox _cmbMyLang, _cmbPeerLang;
        ToggleSwitch _chkThink;
        Button _btnRoute1, _btnRoute2;
        Label _routeHint;
        Label _thinkState;
        TrackBar _volMy, _volWeb, _volPeer;
        SubtitleForm _subtitle;
        System.Windows.Forms.Timer _uiTimer;

        public MainForm()
        {
            _s = SettingsStore.Load();
            _ctl = new Controller(_s);
            Text = "通话同传 LiveCallTranslate";
            Icon = Theme.LoadIcon();
            Font = new Font(Theme.FontName, 11f);
            BackColor = Theme.Bg;
            MinimumSize = new Size(540, 600);
            Size = new Size(600, 720);
            StartPosition = FormStartPosition.CenterScreen;
            AutoScroll = true;

            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2,
                Padding = new Padding(0), AutoScroll = true, BackColor = Theme.Bg
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            Controls.Add(root);

            // 头部渐变横幅
            var head = new GradientHeader { Dock = DockStyle.Fill, Height = 58 };
            var logo = new PictureBox
            {
                Image = Theme.LoadLogo(), SizeMode = PictureBoxSizeMode.Zoom,
                Size = new Size(42, 42), Location = new Point(14, 8),
                BackColor = Color.Transparent
            };
            var title = new Label
            {
                Text = "通话同传", ForeColor = Color.White, AutoSize = true,
                Font = new Font(Theme.FontName, 17f, FontStyle.Bold),
                Location = new Point(66, 5), BackColor = Color.Transparent
            };
            var sub = new Label
            {
                Text = "LiveCallTranslate · 同声传译通话", AutoSize = true,
                ForeColor = Color.FromArgb(205, 230, 245),
                Font = new Font(Theme.FontName, 10f),
                Location = new Point(68, 34), BackColor = Color.Transparent
            };
            var ver = new Label
            {
                Text = "v" + Program.Version, AutoSize = true,
                ForeColor = Theme.Blue, BackColor = Color.White,
                Font = new Font(Theme.FontName, 10f, FontStyle.Bold),
                Padding = new Padding(10, 4, 10, 4),
                Anchor = AnchorStyles.Top | AnchorStyles.Right
            };
            head.Controls.Add(logo); head.Controls.Add(title);
            head.Controls.Add(sub); head.Controls.Add(ver);
            head.Resize += (o, e) => { ver.Location = new Point(head.Width - ver.Width - 22, 16); };
            root.Controls.Add(head, 0, 0);

            var body = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 8,
                Padding = new Padding(10, 4, 10, 4), BackColor = Theme.Bg
            };
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            for (int i = 0; i < 8; i++) body.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.Controls.Add(body, 0, 1);

            var modes = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, AutoSize = true, BackColor = Theme.Bg };
            modes.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            modes.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            _btnNormal = new ModeCard { Name = "btnNormal", Title = "正常模式", Sub = "原声直通" };
            _btnTranslate = new ModeCard { Name = "btnTranslate", Title = "翻译模式", Sub = Langs.Name(_s.MyLang) + " → " + Langs.Name(_s.PeerLang) + " · 对方→" + Langs.Name(_s.MyLang) };
            _btnNormal.Click += (o, e) => SwitchMode(Mode.Normal);
            _btnTranslate.Click += (o, e) => SwitchMode(Mode.Translate);
            modes.Controls.Add(_btnNormal, 0, 0);
            modes.Controls.Add(_btnTranslate, 1, 0);
            body.Controls.Add(modes, 0, 0);

            // 语言选择：我的语言 / 对方语言
            var langPanel = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 4, AutoSize = true,
                BackColor = Theme.Bg, Margin = new Padding(6, 2, 6, 0)
            };
            langPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 17));
            langPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33));
            langPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 17));
            langPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33));
            _cmbMyLang = LangCombo("cmbMyLang", false, _s.MyLang);
            _cmbPeerLang = LangCombo("cmbPeerLang", true, _s.PeerLang);
            langPanel.Controls.Add(LangLabel("我的语言"), 0, 0);
            langPanel.Controls.Add(_cmbMyLang, 1, 0);
            langPanel.Controls.Add(LangLabel("对方语言"), 2, 0);
            langPanel.Controls.Add(_cmbPeerLang, 3, 0);
            _cmbMyLang.SelectedIndexChanged += (o, e) => OnLangChanged();
            _cmbPeerLang.SelectedIndexChanged += (o, e) => OnLangChanged();
            body.Controls.Add(langPanel, 0, 1);

            // 思考模式开关（醒目）：开=我说话走思考路，关=正常同传
            var thinkPanel = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 3, AutoSize = true,
                BackColor = Theme.Bg, Margin = new Padding(6, 4, 6, 0)
            };
            thinkPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 62));
            thinkPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 76));
            thinkPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38));
            var thinkLabel = new Label
            {
                Text = "思考模式（开=思考后说，关=同传）",
                AutoSize = true, ForeColor = Theme.Ink, BackColor = Color.Transparent,
                Font = new Font(Theme.FontName, 11f, FontStyle.Bold),
                Anchor = AnchorStyles.Left, MaximumSize = new Size(340, 0)
            };
            _chkThink = new ToggleSwitch { Name = "chkThink", Checked = _s.ThinkMode };
            _thinkState = new Label
            {
                Name = "thinkState", AutoSize = true, BackColor = Color.Transparent,
                Font = new Font(Theme.FontName, 12f, FontStyle.Bold),
                Anchor = AnchorStyles.Left
            };
            _chkThink.CheckedChanged += (o, e) =>
            {
                _s.ThinkMode = _chkThink.Checked;
                SettingsStore.Save(_s);
                SyncThinkState();
                RefreshStatus();
            };
            thinkPanel.Controls.Add(thinkLabel, 0, 0);
            thinkPanel.Controls.Add(_chkThink, 1, 0);
            thinkPanel.Controls.Add(_thinkState, 2, 0);
            body.Controls.Add(thinkPanel, 0, 2);

            // 路线模式一/二标签：自检自动推荐，可手动切换落盘
            var routePanel = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 2, AutoSize = true,
                BackColor = Theme.Bg, Margin = new Padding(6, 4, 6, 0)
            };
            routePanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            routePanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            _btnRoute1 = RouteButton("btnRoute1", "模式一 · 有 Voicemeeter");
            _btnRoute2 = RouteButton("btnRoute2", "模式二 · 无 Voicemeeter");
            _btnRoute1.Click += (o, e) => SetRoute(1);
            _btnRoute2.Click += (o, e) => SetRoute(2);
            routePanel.Controls.Add(_btnRoute1, 0, 0);
            routePanel.Controls.Add(_btnRoute2, 1, 0);
            _routeHint = new Label
            {
                Name = "routeHint", AutoSize = false, Dock = DockStyle.Fill,
                Height = 22, BackColor = Color.Transparent,
                ForeColor = Theme.Muted, Font = new Font(Theme.FontName, 9.5f),
                Margin = new Padding(6, 2, 6, 0)
            };
            routePanel.Controls.Add(_routeHint, 0, 1);
            routePanel.SetColumnSpan(_routeHint, 2);
            body.Controls.Add(routePanel, 0, 3);

            var statusCard = new RoundedPanel
            {
                Dock = DockStyle.Fill, AutoSize = true,
                FillColor = Theme.YellowBg,
                BorderColor = Theme.YellowBorder,
                Margin = new Padding(6, 4, 6, 2), Padding = new Padding(12, 6, 12, 6)
            };
            _statusCard = statusCard;
            var statusFlow = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill, AutoSize = true, WrapContents = false,
                FlowDirection = FlowDirection.TopDown, BackColor = Color.Transparent
            };
            _status = new Label
            {
                Text = "正在自检…", AutoSize = true, MaximumSize = new Size(520, 0),
                ForeColor = Theme.YellowText,
                Font = new Font(Theme.FontName, 11f, FontStyle.Bold),
                BackColor = Color.Transparent
            };
            _engine = new Label
            {
                Text = "引擎：—　抓声：—", AutoSize = true, ForeColor = Theme.Muted,
                MaximumSize = new Size(520, 0),
                Font = new Font(Theme.FontName, 9.5f), BackColor = Color.Transparent,
                Margin = new Padding(0, 2, 0, 0)
            };
            _micWarn = new Label
            {
                Text = "", AutoSize = true, Visible = false,
                MaximumSize = new Size(520, 0),
                ForeColor = Theme.RedText,
                Font = new Font(Theme.FontName, 9.5f, FontStyle.Bold),
                BackColor = Color.Transparent, Margin = new Padding(0, 4, 0, 0)
            };
            _btnRepair = new Button
            {
                Name = "btnRepair",
                Text = "一键修复（自动检查并修复）", Height = 38, Width = 320,
                Font = new Font(Theme.FontName, 12.5f, FontStyle.Bold),
                FlatStyle = FlatStyle.Flat, BackColor = Theme.Orange,
                ForeColor = Color.White, Cursor = Cursors.Hand,
                Margin = new Padding(0, 6, 0, 0), Visible = false
            };
            _btnRepair.FlatAppearance.BorderSize = 0;
            _btnRepair.Click += (o, e) => OpenRepair();
            statusFlow.Controls.Add(_status);
            statusFlow.Controls.Add(_engine);
            statusFlow.Controls.Add(_micWarn);
            statusFlow.Controls.Add(_btnRepair);
            statusCard.Controls.Add(statusFlow);
            body.Controls.Add(statusCard, 0, 4);

            var ctrlCard = new RoundedPanel
            {
                Dock = DockStyle.Fill, AutoSize = true,
                Margin = new Padding(6, 2, 6, 2), Padding = new Padding(12, 4, 12, 4)
            };
            var ctrls = new TableLayoutPanel { Width = 518, ColumnCount = 3, AutoSize = true, BackColor = Color.Transparent };
            ctrls.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 196));
            ctrls.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 76));
            ctrls.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            _chkMy = AddControlRow(ctrls, 0, "我的声音·英文发给对方", _s.MyVoiceOn, _s.MyVoiceVol, out _volMy);
            _chkWeb = AddControlRow(ctrls, 1, "网页声音·共享给对方", _s.WebVoiceOn, _s.WebVoiceVol, out _volWeb);
            _chkPeer = AddControlRow(ctrls, 2, "对方中文·播报进耳机", _s.PeerVoiceOn, _s.PeerVoiceVol, out _volPeer);
            var tips = new ToolTip();
            tips.SetToolTip(_chkMy, "我的声音：我说的中文译成英文发给对方。关掉对方听不到我的英文。");
            tips.SetToolTip(_chkWeb, "网页声音给对方：把网页/共享的声音也发给对方。");
            tips.SetToolTip(_chkPeer, "对方声音（中文）：对方的话译成中文语音进耳机。关掉只看字幕、不播报。");
            _chkMy.Name = "chkMy"; _chkWeb.Name = "chkWeb"; _chkPeer.Name = "chkPeer";
            _volMy.Name = "volMy"; _volWeb.Name = "volWeb"; _volPeer.Name = "volPeer";
            _chkMy.CheckedChanged += (o, e) => { _s.MyVoiceOn = _chkMy.Checked; SaveAndApply(); };
            _chkWeb.CheckedChanged += (o, e) => { _s.WebVoiceOn = _chkWeb.Checked; SaveAndApply(); };
            _chkPeer.CheckedChanged += (o, e) => { _s.PeerVoiceOn = _chkPeer.Checked; SaveAndApply(); };
            _volMy.Scroll += (o, e) => { _s.MyVoiceVol = _volMy.Value; SaveAndApply(); };
            _volWeb.Scroll += (o, e) => { _s.WebVoiceVol = _volWeb.Value; SaveAndApply(); };
            _volPeer.Scroll += (o, e) => { _s.PeerVoiceVol = _volPeer.Value; SaveAndApply(); };

            var bars = new TableLayoutPanel { Width = 518, ColumnCount = 2, AutoSize = true, BackColor = Color.Transparent, Margin = new Padding(0, 2, 0, 0) };
            bars.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 196));
            bars.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            bars.Controls.Add(BarLabel("我的电平"), 0, 0);
            _micBar = new LevelBar(); bars.Controls.Add(_micBar, 1, 0);
            bars.Controls.Add(BarLabel("对方电平"), 0, 1);
            _peerBar = new LevelBar(); bars.Controls.Add(_peerBar, 1, 1);

            var ctrlFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false, FlowDirection = FlowDirection.TopDown, BackColor = Color.Transparent };
            ctrlFlow.Controls.Add(ctrls);
            ctrlFlow.Controls.Add(bars);
            ctrlCard.Controls.Add(ctrlFlow);
            body.Controls.Add(ctrlCard, 0, 5);

            var btns = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, AutoSize = true, BackColor = Theme.Bg };
            for (int i = 0; i < 4; i++) btns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25f));
            var bFix = BigButton("一键修复");
            bFix.Name = "btnFix";
            bFix.BackColor = Theme.Teal; bFix.ForeColor = Color.White;
            bFix.Font = new Font(Theme.FontName, 11.5f, FontStyle.Bold);
            bFix.FlatAppearance.BorderSize = 0;
            bFix.Click += (o, e) => OpenRepair();
            var bSelf = BigButton("一键自检");
            bSelf.Name = "btnSelfTest";
            var bSub = BigButton("字幕窗");
            bSub.Name = "btnSubtitle";
            var bSet = BigButton("设置");
            bSet.Name = "btnSettings";
            bSelf.Click += (o, e) =>
            {
              try
              {
                var f = new SelfTestForm(SelfTest.Run(_s, _ctl));
                try { f.Show(this); } catch { f.Show(); }
              }
              catch (Exception ex) { CrashLog.Show("自检", ex); }
            };
            bSub.Click += (o, e) => ToggleSubtitle();
            bSet.Click += (o, e) => OpenSettings();
            btns.Controls.Add(bFix, 0, 0); btns.Controls.Add(bSelf, 1, 0); btns.Controls.Add(bSub, 2, 0); btns.Controls.Add(bSet, 3, 0);
            body.Controls.Add(btns, 0, 6);

            var foot = new Label
            {
                Text = FooterText(),
                ForeColor = Theme.Muted, AutoSize = true, Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.TopCenter, MaximumSize = new Size(540, 0),
                Font = new Font(Theme.FontName, 9f), Margin = new Padding(6, 4, 6, 0)
            };
            body.Controls.Add(foot, 0, 7);

            _ctl.StatusChanged += t =>
            {
                if (IsDisposed) return;
                try { BeginInvoke((Action)(() => RefreshStatus())); } catch { }
            };
            _ctl.Subtitle += (isMine, orig, trans) =>
            {
                if (_subtitle == null || _subtitle.IsDisposed) return;
                try { _subtitle.BeginInvoke((Action)(() => _subtitle.AddFragment(isMine, orig, trans))); } catch { }
            };

            _uiTimer = new System.Windows.Forms.Timer { Interval = 150 };
            _uiTimer.Tick += (o, e) =>
            {
                try
                {
                    _micBar.Level = _ctl.MicLevel;
                    _peerBar.Level = _ctl.PeerLevel;
                    RefreshStatus();
                }
                catch (Exception ex) { CrashLog.Write("界面定时器", ex); }
            };
            _uiTimer.Start();

            Shown += (o, e) =>
            {
                if (_startupChecked) return;
                _startupChecked = true;
                try { RunStartupHealth(); }
                catch (Exception ex) { CrashLog.Write("启动自检", ex); }
                try { Updater.CleanupOld(); CheckUpdateAsync(false); }
                catch (Exception ex) { CrashLog.Write("自动更新", ex); }
                if (false) try { RunStartupHealth(); }
                catch (Exception ex) { CrashLog.Write("启动自检", ex); }
            };

            FormClosing += (o, e) =>
            {
                _uiTimer.Stop();
                _ctl.Dispose();
                SettingsStore.Save(_s);
            };
        }

        static Label BarLabel(string t)
        {
            return new Label
            {
                Text = t, AutoSize = true, ForeColor = Theme.Muted,
                Font = new Font(Theme.FontName, 10f), BackColor = Color.Transparent,
                Anchor = AnchorStyles.Left
            };
        }
        static Button BigButton(string text)
        {
            var b = new Button
            {
                Text = text, Height = 38, Dock = DockStyle.Fill,
                Font = new Font(Theme.FontName, 11f), Margin = new Padding(4),
                FlatStyle = FlatStyle.Flat, BackColor = Theme.Card,
                ForeColor = Theme.Ink, Cursor = Cursors.Hand
            };
            b.FlatAppearance.BorderColor = Theme.Border;
            b.FlatAppearance.MouseOverBackColor = Theme.Soft;
            return b;
        }
        ToggleSwitch AddControlRow(TableLayoutPanel p, int row, string label, bool on, int vol, out TrackBar bar)
        {
            p.Controls.Add(new Label
            {
                Text = label, AutoSize = true, Anchor = AnchorStyles.Left,
                ForeColor = Theme.Ink, Font = new Font(Theme.FontName, 11f),
                BackColor = Color.Transparent, Margin = new Padding(0, 4, 0, 4)
            }, 0, row);
            var chk = new ToggleSwitch { Checked = on, Anchor = AnchorStyles.Left };
            p.Controls.Add(chk, 1, row);
            bar = new TrackBar
            {
                Width = 196, Height = 28, AutoSize = false, MaximumSize = new Size(220, 32),
                Minimum = 0, Maximum = 100,
                Value = Math.Max(0, Math.Min(100, vol)),
                Anchor = AnchorStyles.Left | AnchorStyles.Right,
                Margin = new Padding(0, 2, 0, 2), TickStyle = TickStyle.None,
                BackColor = Theme.Card // TrackBar 不支持透明背景，设 Transparent 直接抛异常闪退
            };
            p.Controls.Add(bar, 2, row);
            return chk;
        }
        void SaveAndApply()
        {
            SettingsStore.Save(_s);
            _ctl.ApplyVolumes();
        }
        class LangItem
        {
            public string Code; string _n;
            public LangItem(string c, string n) { Code = c; _n = n; }
            public override string ToString() { return _n; }
        }
        static Label LangLabel(string t)
        {
            return new Label
            {
                Text = t, AutoSize = true, Anchor = AnchorStyles.Left,
                ForeColor = Theme.Ink, Font = new Font(Theme.FontName, 11.5f, FontStyle.Bold),
                BackColor = Color.Transparent, Margin = new Padding(0, 5, 0, 5)
            };
        }
        static ComboBox LangCombo(string name, bool withAuto, string selected)
        {
            var cb = new ComboBox
            {
                Name = name, DropDownStyle = ComboBoxStyle.DropDownList,
                Dock = DockStyle.Fill, Font = new Font(Theme.FontName, 11.5f),
                Margin = new Padding(0, 2, 8, 2)
            };
            if (withAuto) cb.Items.Add(new LangItem("auto", "自动检测"));
            foreach (var l in Langs.All) cb.Items.Add(new LangItem(l[0], l[1]));
            cb.SelectedIndex = 0;
            for (int i = 0; i < cb.Items.Count; i++)
                if (((LangItem)cb.Items[i]).Code == selected) { cb.SelectedIndex = i; break; }
            return cb;
        }
        static string FooterText()
        {
            int route = VirtualMicLogic.EffectiveRoute(SettingsStore.Load());
            bool noVm = route == 2; string spk = VirtualMicLogic.SpeakerForRoute(route);
            return "麦克风=CABLE Output · 扬声器=" + spk +
                   (noVm ? "（不用装 Voicemeeter）" : " 且关 AUX 路 A1") +
                   " · 静音用本软件开关 · 戴耳机可根除回声";
        }
        static Button RouteButton(string name, string text)
        {
            var b = new Button
            {
                Name = name, Text = text, Height = 38, Dock = DockStyle.Fill,
                Margin = new Padding(3), FlatStyle = FlatStyle.Flat,
                Font = new Font(Theme.FontName, 10.5f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            b.FlatAppearance.BorderSize = 2;
            return b;
        }
        void SetRoute(int route)
        {
            _s.RouteMode = route;
            SettingsStore.Save(_s);
            SyncRoute();
            RefreshStatus();
        }
        void SyncRoute()
        {
            if (_btnRoute1 == null) return;
            int eff = VirtualMicLogic.EffectiveRoute(_s);
            int rec = VirtualMicLogic.RecommendedRoute();
            foreach (var pair in new[] { new { B = _btnRoute1, R = 1 },
                                         new { B = _btnRoute2, R = 2 } })
            {
                bool sel = eff == pair.R;
                pair.B.BackColor = sel ? Theme.Teal : Theme.Card;
                pair.B.ForeColor = sel ? Color.White : Theme.Ink;
                pair.B.FlatAppearance.BorderColor = sel
                    ? Color.FromArgb(230, 110, 0) : Theme.Border;
            }
            _routeHint.Text = "推荐模式" + (rec == 1 ? "一" : "二") +
                " · 当前模式" + (eff == 1 ? "一" : "二") +
                (_s.RouteMode == 0 ? "（自动）" : "（手动）") +
                " · 扬声器选 " + VirtualMicLogic.SpeakerForRoute(eff);
        }
        internal void CheckUpdateAsync(bool manual)
        {
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                var info = Updater.CheckLatest();
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        if (!string.IsNullOrEmpty(info.Error))
                        {
                            if (manual) MessageBox.Show("检查更新失败：" + info.Error);
                            return;
                        }
                        if (Updater.CompareVersion(info.Version, Program.Version) <= 0)
                        {
                            if (manual) MessageBox.Show("已是最新版 v" + Program.Version);
                            return;
                        }
                        if (!manual && !_s.AutoCheckUpdate) return;
                        var ans = MessageBox.Show(
                            "发现新版 v" + info.Version + "（当前 v" + Program.Version +
                            "）。现在一键更新并重启？", "自动更新",
                            MessageBoxButtons.YesNo, MessageBoxIcon.Information);
                        if (ans != DialogResult.Yes) return;
                        System.Threading.ThreadPool.QueueUserWorkItem(__ =>
                        {
                            string err = Updater.DownloadAndApply(info);
                            try
                            {
                                BeginInvoke((Action)(() =>
                                {
                                    if (err == "") { Close(); Application.Exit(); }
                                    else MessageBox.Show(err);
                                }));
                            }
                            catch { }
                        });
                    }));
                }
                catch { }
            });
        }
        void SyncThinkState()
        {
            if (_thinkState == null) return;
            _thinkState.Text = _s.ThinkMode ? "思考模式：开" : "思考模式：关";
            _thinkState.ForeColor = _s.ThinkMode
                ? Color.FromArgb(230, 110, 0) : Theme.Muted;
        }
        void OnLangChanged()
        {
            try
            {
                if (_cmbMyLang.SelectedItem is LangItem)
                    _s.MyLang = ((LangItem)_cmbMyLang.SelectedItem).Code;
                if (_cmbPeerLang.SelectedItem is LangItem)
                    _s.PeerLang = ((LangItem)_cmbPeerLang.SelectedItem).Code;
                _btnTranslate.Sub = Langs.Name(_s.MyLang) + " → " + Langs.Name(_s.PeerLang) + " · 对方→" + Langs.Name(_s.MyLang);
                _btnTranslate.Invalidate();
                SettingsStore.Save(_s);
                if (_ctl.CurrentMode == Mode.Translate)
                {
                    // 运行中换语言：重启翻译会话使新方向生效
                    _ctl.SetMode(Mode.Off);
                    _ctl.SetMode(Mode.Translate);
                    SyncModeCards(); RefreshStatus();
                }
            }
            catch (Exception ex) { CrashLog.Write("语言切换", ex); }
        }
        void SwitchMode(Mode m)
        {
          try { SwitchModeCore(m); }
          catch (Exception ex) { CrashLog.Show("切换模式", ex); }
        }
        void SwitchModeCore(Mode clicked)
        {
            Mode target = ModeLogic.Next(_ctl.CurrentMode, clicked);
            bool ok = _ctl.SetMode(target);
            SyncModeCards();
            RefreshStatus();
            if (!ok)
            {
                // 切换失败绝不无反应：红状态 + 弹窗说清原因 + 修复入口
                ShowFailurePrompt(clicked);
            }
            else if (_ctl.CurrentMode == Mode.Translate &&
                     (_subtitle == null || _subtitle.IsDisposed))
            {
                ToggleSubtitle();
            }
        }
        void SyncModeCards()
        {
            _btnNormal.Selected = _ctl.CurrentMode == Mode.Normal;
            _btnTranslate.Selected = _ctl.CurrentMode == Mode.Translate;
            string hint = _ctl.CurrentMode == Mode.Off ? "点此启动" : "点此切换";
            _btnNormal.StateHint = hint;
            _btnTranslate.StateHint = hint;
            _btnNormal.Invalidate();
            _btnTranslate.Invalidate();
        }
        void RunStartupHealth()
        {
            _health = HealthCheck.Run(_s);
            if (_ctl.CurrentMode == Mode.Off && _ctl.LastFailure == FailureKind.None)
            {
                if (_health.Overall == HealthLevel.Fail)
                    _ctl.StatusText = "⚠ " + _health.Summary;
                else
                    _ctl.StatusText = ModeLogic.CurrentLine(Mode.Off, false, null) +
                        "｜自检：" + _health.Summary;
            }
            SyncModeCards();
            RefreshStatus();
        }
        void RefreshStatus()
        {
            SyncThinkState();
            SyncRoute();
            _status.Text = _ctl.StatusText;
            _engine.Text = "引擎：" + _ctl.EngineState + "　抓声：" + _ctl.CaptureMethod;
            // 虚拟麦占用：运行中常驻显示，占用绿/未占用红/检测中黄
            bool micShow = _ctl.CurrentMode != Mode.Off &&
                           (!string.IsNullOrEmpty(_ctl.VirtualMicText) ||
                            !string.IsNullOrEmpty(_ctl.MuteHint));
            _micWarn.Visible = micShow;
            if (micShow)
            {
                _micWarn.Text = _ctl.VirtualMicText +
                    (!string.IsNullOrEmpty(_ctl.MuteHint)
                        ? "\r\n" + _ctl.MuteHint : "");
                _micWarn.ForeColor =
                    _ctl.VirtualMic == VirtualMicState.Occupied ? Theme.GreenText :
                    _ctl.VirtualMic == VirtualMicState.NotOccupied ? Theme.RedText :
                    Theme.YellowText;
            }
            // 状态卡语义色：失败红 / 虚拟麦未占用红 / 检测中黄 / 运行中绿
            Color bg, border, text;
            bool failed = _ctl.LastFailure != FailureKind.None;
            bool needsFix = failed || (_health != null && _health.NeedsRepair &&
                                       _ctl.CurrentMode == Mode.Off);
            if (failed || (_ctl.CurrentMode != Mode.Off &&
                           _ctl.VirtualMic == VirtualMicState.NotOccupied))
            { bg = Theme.RedBg; border = Theme.RedBorder; text = Theme.RedText; }
            else if (_ctl.CurrentMode != Mode.Off &&
                     _ctl.VirtualMic != VirtualMicState.Occupied)
            { bg = Theme.YellowBg; border = Theme.YellowBorder; text = Theme.YellowText; }
            else if (_ctl.CurrentMode != Mode.Off)
            { bg = Theme.GreenBg; border = Theme.GreenBorder; text = Theme.GreenText; }
            else if (_health != null && _health.Overall == HealthLevel.Fail)
            { bg = Theme.YellowBg; border = Theme.YellowBorder; text = Theme.YellowText; }
            else if (_health != null && _health.Overall == HealthLevel.Warn)
            { bg = Theme.YellowBg; border = Theme.YellowBorder; text = Theme.YellowText; }
            else
            { bg = Theme.GreenBg; border = Theme.GreenBorder; text = Theme.GreenText; }
            _statusCard.FillColor = bg;
            _statusCard.BorderColor = border;
            _status.ForeColor = text;
            _statusCard.Invalidate();
            _btnRepair.Visible = needsFix;
        }
        void OpenSettings()
        {
            var f = new SettingsForm(_s);
            Action apply = () =>
            {
                SettingsStore.Save(_s);
                _health = HealthCheck.Run(_s);
                if (_ctl.CurrentMode != Mode.Off)
                {
                    var m = _ctl.CurrentMode;
                    _ctl.SetMode(Mode.Off);
                    _ctl.SetMode(m);
                }
                else if (_ctl.LastFailure == FailureKind.None)
                    RunStartupHealth();
                SyncModeCards();
                RefreshStatus();
            };
            try
            {
                if (f.ShowDialog(this) == DialogResult.OK) apply();
                f.Dispose();
            }
            catch (InvalidOperationException)
            {
                // 非交互会话（远程验收）下模态窗不可用，降级非模态
                f.FormClosed += (o, e) =>
                {
                    if (f.DialogResult == DialogResult.OK) apply();
                    f.Dispose();
                };
                f.Show();
            }
        }
        void ShowFailurePrompt(Mode clicked)
        {
            var dlg = new FailurePromptForm(
                ModeLogic.ModeName(clicked) + "启动失败",
                _ctl.LastFailureReason,
                _ctl.LastFailure == FailureKind.KeyMissing);
            Action<DialogResult> act = r =>
            {
                if (r == DialogResult.Yes) OpenRepair();
                else if (r == DialogResult.Retry) OpenSettings();
            };
            try
            {
                var r = dlg.ShowDialog(this);
                dlg.Dispose();
                act(r);
            }
            catch (InvalidOperationException)
            {
                dlg.FormClosed += (o, e) => { var r = dlg.DialogResult; dlg.Dispose(); act(r); };
                dlg.Show();
            }
        }
        void OpenRepair()
        {
            if (_repairForm != null && !_repairForm.IsDisposed)
            {
                _repairForm.Activate();
                return;
            }
            _repairForm = new RepairForm(_s, () =>
            {
                // 修复完成回主界面刷新（UI 线程）
                _health = HealthCheck.Run(_s);
                if (_ctl.CurrentMode == Mode.Off)
                {
                    _ctl.LastFailure = FailureKind.None;
                    RunStartupHealth();
                }
                SyncModeCards();
                RefreshStatus();
            });
            try { _repairForm.Show(this); } catch { _repairForm.Show(); }
            _repairForm.StartRepair();
        }
        internal RepairForm RepairFormForTest { get { return _repairForm; } }
        void ToggleSubtitle()
        {
            if (_subtitle == null || _subtitle.IsDisposed)
            {
                _subtitle = new SubtitleForm(_s);
                try { _subtitle.Show(this); } catch { _subtitle.Show(); }
            }
            else { _subtitle.Close(); _subtitle = null; }
        }
    }

    // ---------------- 悬浮字幕窗（聊天记录式，双向，稳定渲染） ----------------
    // v1.2.2: 历史区只追加不重写（旧版每片段 Clear 全量重绘=闪烁）；
    // 进行中 partial 在底部固定区单独更新，不触发历史重排/滚动；
    // 原文合并锁定已确认前缀，定稿后才进历史，跳变不回写历史。
    class SubtitleForm : Form
    {
        class Entry { public bool Mine; public string Orig = ""; public string Trans = ""; public DateTime LastUtc; }
        readonly List<Entry> _committed = new List<Entry>();
        Entry _live;                       // 进行中条目（底部固定区）
        readonly RichTextBox _box;         // 历史区：append-only
        readonly Panel _livePanel;
        readonly Label _liveLabel;
        readonly AppSettings _s;
        readonly System.Windows.Forms.Timer _timer;             // 合并刷新 + 静默定稿
        int _fontSize;
        bool _stickBottom = true;
        bool _liveDirty;
        int _historyRewrites;              // 全量重写次数（测试断言应为0，改字号除外）
        public int FontSizeForTest { get { return _fontSize; } }
        public int EntryCountForTest { get { return _committed.Count + (_live != null ? 1 : 0); } }
        public int HistoryRewriteCountForTest { get { return _historyRewrites; } }
        public string HistoryTextForTest { get { return _box.Text; } }
        public string TextForTest
        {
            get { return _box.Text + (_live != null ? LiveText() : ""); }
        }

        public SubtitleForm() : this(SettingsStore.Load()) { }
        public SubtitleForm(AppSettings s)
        {
            _s = s ?? new AppSettings();
            _fontSize = Math.Max(12, Math.Min(32, _s.SubtitleFontSize));
            Text = "通话同传字幕";
            Icon = Theme.LoadIcon();
            TopMost = true;
            DoubleBuffered = true;
            FormBorderStyle = FormBorderStyle.Sizable;
            BackColor = Color.FromArgb(13, 26, 38);
            Size = new Size(Math.Max(420, Math.Min(560, _s.SubtitleWidth)), Math.Max(260, Math.Min(360, _s.SubtitleHeight)));
            MinimumSize = new Size(420, 240);
            StartPosition = FormStartPosition.Manual;
            var wa = Screen.PrimaryScreen != null
                ? Screen.PrimaryScreen.WorkingArea : new Rectangle(0, 0, 1280, 800);
            Location = new Point(Math.Max(0, (wa.Width - Width) / 2),
                                 Math.Max(0, wa.Height - Height - 40));

            var head = new Panel { Dock = DockStyle.Top, Height = 36, BackColor = Color.FromArgb(18, 36, 52) };
            var title = new Label
            {
                Text = "● 字幕（我=蓝 / 对方=橙）· 可拖边框缩放 · 双击关闭",
                ForeColor = Color.FromArgb(190, 210, 230), AutoSize = true,
                Font = new Font(Theme.FontName, 10.5f), Location = new Point(14, 12),
                BackColor = Color.Transparent
            };
            var btnMinus = FontButton("A-", "btnFontMinus");
            var btnPlus = FontButton("A+", "btnFontPlus");
            btnMinus.Click += (o, e) => ChangeFont(-2);
            btnPlus.Click += (o, e) => ChangeFont(2);
            head.Controls.Add(title); head.Controls.Add(btnMinus); head.Controls.Add(btnPlus);
            head.Resize += (o, e) =>
            {
                btnPlus.Location = new Point(head.Width - 58, 6);
                btnMinus.Location = new Point(head.Width - 112, 6);
            };

            _livePanel = new Panel
            {
                Dock = DockStyle.Bottom, Height = 92,
                BackColor = Color.FromArgb(18, 36, 52), Padding = new Padding(12, 6, 12, 6)
            };
            _liveLabel = new Label
            {
                Name = "subtitleLive", Dock = DockStyle.Fill, AutoEllipsis = true,
                ForeColor = Color.White, BackColor = Color.Transparent,
                Font = new Font(Theme.FontName, _fontSize, FontStyle.Bold),
                Text = "（开始通话后，我和对方的话都会显示在这里，可上翻看历史）"
            };
            _livePanel.Controls.Add(_liveLabel);
            _livePanel.DoubleClick += (o, e) => Close();

            _box = new RichTextBox
            {
                Name = "subtitleBox", Dock = DockStyle.Fill, ReadOnly = true,
                BackColor = Color.FromArgb(13, 26, 38), ForeColor = Color.White,
                BorderStyle = BorderStyle.None, ScrollBars = RichTextBoxScrollBars.Vertical,
                Font = new Font(Theme.FontName, _fontSize), HideSelection = true
            };
            // 用户上翻=不抢滚动；滚回向下=恢复跟随
            _box.MouseWheel += (o, e) => { _stickBottom = e.Delta < 0; };
            _box.DoubleClick += (o, e) => Close();
            Controls.Add(_box);
            Controls.Add(_livePanel);
            Controls.Add(head);

            _timer = new System.Windows.Forms.Timer { Interval = 150 };
            _timer.Tick += (o, e) =>
            {
                try
                {
                    if (_liveDirty) { _liveDirty = false; RefreshLive(); }
                    // 静默 2.5 秒定稿进历史（只追加一次）
                    if (_live != null &&
                        (DateTime.UtcNow - _live.LastUtc).TotalSeconds > 2.5)
                        CommitLive();
                }
                catch { }
            };
            _timer.Start();
            FormClosing += (o, e) =>
            {
                _timer.Stop();
                try
                {
                    _s.SubtitleWidth = Width; _s.SubtitleHeight = Height;
                    _s.SubtitleFontSize = _fontSize;
                    SettingsStore.Save(_s);
                } catch { }
            };
        }
        Button FontButton(string text, string name)
        {
            return new Button
            {
                Name = name, Text = text, Size = new Size(48, 32),
                FlatStyle = FlatStyle.Flat, BackColor = Theme.Teal,
                ForeColor = Color.White, Cursor = Cursors.Hand,
                Font = new Font(Theme.FontName, 11f, FontStyle.Bold)
            };
        }
        void ChangeFont(int delta)
        {
            _fontSize = Math.Max(12, Math.Min(32, _fontSize + delta));
            _liveLabel.Font = new Font(Theme.FontName, _fontSize, FontStyle.Bold);
            // 改字号是用户动作，允许一次性重排历史
            _historyRewrites++;
            _box.Clear();
            foreach (var en in _committed) AppendEntry(en);
            RefreshLive();
            if (_stickBottom) ScrollBottom();
        }
        // 片段合并：锁定已确认前缀。增量直接接；累计式片段取更长者；
        // 重叠片段只补尾巴。已显示文字永不被改写（防中文跳变）。
        internal static string MergeFragment(string existing, string frag)
        {
            if (string.IsNullOrEmpty(frag)) return existing ?? "";
            if (string.IsNullOrEmpty(existing)) return frag;
            if (frag.StartsWith(existing, StringComparison.Ordinal)) return frag;
            if (existing.StartsWith(frag, StringComparison.Ordinal)) return existing;
            int max = Math.Min(existing.Length, frag.Length);
            for (int k = max; k > 0; k--)
                if (existing.EndsWith(frag.Substring(0, k), StringComparison.Ordinal))
                    return existing + frag.Substring(k);
            return existing + frag;
        }
        public void AddFragment(bool mine, string origFrag, string transFrag)
        {
            origFrag = ZhConv.ToSimplified(origFrag ?? "");
            transFrag = ZhConv.ToSimplified(transFrag ?? "");
            if (origFrag.Length == 0 && transFrag.Length == 0) return;
            if (_live != null && _live.Mine != mine) CommitLive();
            if (_live == null) _live = new Entry { Mine = mine };
            _live.Orig = MergeFragment(_live.Orig, origFrag);
            _live.Trans = MergeFragment(_live.Trans, transFrag);
            _live.LastUtc = DateTime.UtcNow;
            _liveDirty = true;   // 由定时器合并刷新，不逐片段重绘
        }
        public void SetText(string orig, string trans) { AddFragment(false, orig, trans); }
        public void CommitLiveForTest() { CommitLive(); RefreshLive(); }
        string LiveText()
        {
            if (_live == null) return "";
            string who = _live.Mine ? "我（" + Langs.Name(_s.MyLang) + "） "
                                    : "对方（" + Langs.Name(_s.PeerLang) + "） ";
            return who + _live.Orig + "\n" + _live.Trans;
        }
        void RefreshLive()
        {
            if (_live == null)
            {
                _liveLabel.ForeColor = Color.FromArgb(140, 160, 185);
                _liveLabel.Text = "…";
                return;
            }
            _liveLabel.ForeColor = _live.Mine
                ? Color.FromArgb(160, 215, 255) : Color.FromArgb(255, 200, 160);
            string txt = LiveText();
            if (_liveLabel.Text != txt) _liveLabel.Text = txt;
        }
        void CommitLive()
        {
            if (_live == null) return;
            var en = _live; _live = null;
            _committed.Add(en);
            if (_committed.Count > 200) _committed.RemoveAt(0);
            AppendEntry(en);                    // 历史只追加，永不 Clear
            if (_stickBottom) ScrollBottom();   // 仅新条目滚底，上翻不抢
            _liveDirty = true;
        }
        void ScrollBottom()
        {
            try
            {
                _box.SelectionStart = _box.TextLength;
                _box.SelectionLength = 0;
                _box.ScrollToCaret();
            }
            catch { }
        }
        void AppendEntry(Entry en)
        {
            Append(en.Mine ? "我（" + Langs.Name(_s.MyLang) + "） " : "对方（" + Langs.Name(_s.PeerLang) + "） ",
                en.Mine ? Color.FromArgb(96, 190, 255) : Theme.Orange,
                _fontSize - 2, true);
            if (en.Orig.Length > 0)
                Append(en.Orig + "\n", Color.FromArgb(159, 180, 204),
                    Math.Max(10, _fontSize - 5), false);
            else Append("\n", Color.White, _fontSize, false);
            if (en.Trans.Length > 0)
                Append(en.Trans + "\n", Color.White, _fontSize, true);
            Append("\n", Color.White, 6, false);
        }
        void Append(string text, Color color, int size, bool bold)
        {
            _box.SelectionStart = _box.TextLength;
            _box.SelectionLength = 0;
            _box.SelectionColor = color;
            _box.SelectionFont = new Font(Theme.FontName, Math.Max(8, size),
                bold ? FontStyle.Bold : FontStyle.Regular);
            _box.AppendText(text);
        }
    }

    // ---------------- 设置 ----------------
    class SettingsForm : Form
    {
        public SettingsForm(AppSettings s)
        {
            Text = "设置 · 通话同传";
            Icon = Theme.LoadIcon();
            Font = new Font(Theme.FontName, 11f);
            BackColor = Theme.Bg;
            Size = new Size(600, 700);
            MinimumSize = new Size(520, 500);
            StartPosition = FormStartPosition.CenterParent;
            AutoScroll = true;

            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2,
                BackColor = Theme.Bg, AutoScroll = true
            };
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            Controls.Add(root);

            var head = new GradientHeader { Dock = DockStyle.Fill, Height = 64 };
            var logo = new PictureBox
            {
                Image = Theme.LoadLogo(), SizeMode = PictureBoxSizeMode.Zoom,
                Size = new Size(44, 44), Location = new Point(16, 10),
                BackColor = Color.Transparent
            };
            var ht = new Label
            {
                Text = "设置", ForeColor = Color.White, AutoSize = true,
                Font = new Font(Theme.FontName, 17f, FontStyle.Bold),
                Location = new Point(70, 6), BackColor = Color.Transparent
            };
            var hs = new Label
            {
                Text = "首次选一次，日常不用打开", AutoSize = true,
                ForeColor = Color.FromArgb(205, 230, 245),
                Font = new Font(Theme.FontName, 10f),
                Location = new Point(72, 38), BackColor = Color.Transparent
            };
            head.Controls.Add(logo); head.Controls.Add(ht); head.Controls.Add(hs);
            root.Controls.Add(head, 0, 0);

            var card = new RoundedPanel
            {
                Dock = DockStyle.Fill, AutoSize = true,
                Margin = new Padding(14, 8, 14, 6), Padding = new Padding(16, 6, 16, 6)
            };
            root.Controls.Add(card, 0, 1);

            var p = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 2, AutoSize = true,
                BackColor = Color.Transparent
            };
            p.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 118));
            p.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            card.Controls.Add(p);
            int r = 0;
            Func<string, Control, Control> row = (label, ctrl) =>
            {
                p.Controls.Add(new Label
                {
                    Text = label, AutoSize = true, Anchor = AnchorStyles.Left,
                    ForeColor = Theme.Ink, BackColor = Color.Transparent,
                    Margin = new Padding(0, 6, 0, 6)
                }, 0, r);
                ctrl.Dock = DockStyle.Fill;
                ctrl.Margin = new Padding(0, 3, 0, 3);
                p.Controls.Add(ctrl, 1, r);
                r++;
                return ctrl;
            };
            Func<string, Label> hint = text =>
            {
                var l = new Label
                {
                    Text = text, ForeColor = Theme.Muted, AutoSize = true,
                    MaximumSize = new Size(400, 0),
                    Font = new Font(Theme.FontName, 9.5f), BackColor = Color.Transparent,
                    Margin = new Padding(0, 0, 0, 4)
                };
                p.Controls.Add(l, 1, r++);
                return l;
            };

            var tier = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            tier.Items.AddRange(new object[] { "GeminiLive", "Modular", "Offline" });
            tier.SelectedItem = s.EngineTier;
            if (tier.SelectedIndex < 0) tier.SelectedIndex = 0;
            row("翻译引擎", tier);
            hint("GeminiLive = 一把谷歌 Key 全包；Modular / Offline 后续版本实现");

            var keyType = new ComboBox { Name = "cmbKeyType", DropDownStyle = ComboBoxStyle.DropDownList };
            keyType.Items.AddRange(new object[] {
                "Gemini API Key（推荐，模型最新）",
                "Vertex Express Key（API合集里的 Vertex 钥匙）" });
            keyType.SelectedIndex = s.KeyType == "Vertex" ? 1 : 0;
            row("Key 类型", keyType);
            hint("只能用谷歌的两种 Key。API合集里其他厂商（NVIDIA/Cohere/Cloudflare 等）不支持实时语音，不要填。Vertex 走 3.5 同传模型，Gemini 走 4 同传模型。");

            var keyBox = new TextBox { Name = "txtKey", UseSystemPasswordChar = true };
            keyBox.Text = SettingsStore.HasApiKey(s) ? "********" : "";
            row("API Key", keyBox);
            hint(SettingsStore.HasApiKey(s)
                ? "已保存（本机加密）。不改就别动这一格；清空保存 = 删除。"
                : "填入后本机加密保存，不上传、不进日志。");

            var keyResult = new Label
            {
                Name = "lblKeyResult", Text = "", AutoSize = true,
                MaximumSize = new Size(400, 0),
                ForeColor = Theme.Muted, BackColor = Color.Transparent,
                Font = new Font(Theme.FontName, 9.5f)
            };
            var btnTest = new Button
            {
                Name = "btnTestKey",
                Text = "测试 Key 连接", Height = 36, FlatStyle = FlatStyle.Flat,
                BackColor = Theme.Soft, ForeColor = Theme.Ink, Cursor = Cursors.Hand
            };
            btnTest.FlatAppearance.BorderColor = Theme.Border;
            btnTest.Click += (o, e) =>
            {
                string k = keyBox.Text.Trim();
                if (k == "********") k = SettingsStore.GetApiKey(s);
                if (string.IsNullOrEmpty(k))
                {
                    keyResult.Text = "先填 Key 再测试";
                    keyResult.ForeColor = Theme.RedText;
                    return;
                }
                btnTest.Enabled = false; btnTest.Text = "测试中…";
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    string result = LiveProbe.TestKey(k, 15000, keyType.SelectedIndex == 1);
                    try
                    {
                        BeginInvoke((Action)(() =>
                        {
                            btnTest.Enabled = true; btnTest.Text = "测试 Key 连接";
                            keyResult.Text = Redact.Clean(result);
                            keyResult.ForeColor = result.IndexOf("成功") >= 0 ||
                                result.IndexOf("OK") >= 0 ? Theme.GreenText : Theme.RedText;
                        }));
                    }
                    catch { }
                });
            };
            row("", btnTest);
            p.Controls.Add(keyResult, 1, r++);

            var voice = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            voice.Items.AddRange(new object[] { "拟人化（云端）", "本地合成（占位）" });
            voice.SelectedItem = s.VoiceChoice;
            if (voice.SelectedIndex < 0) voice.SelectedIndex = 0;
            row("合成声音", voice);

            var mic = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            mic.Items.Add(new EndpointItem("", "自动推荐（有线耳麦优先）"));
            foreach (var e in AudioDevices.ListEndpoints(false))
                mic.Items.Add(new EndpointItem(e.Id, e.Name));
            SelectEndpoint(mic, s.MicEndpointId);
            row("麦克风", mic);

            var ear = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            ear.Items.Add(new EndpointItem("", "自动推荐（耳机优先）"));
            foreach (var e in AudioDevices.ListEndpoints(true))
                ear.Items.Add(new EndpointItem(e.Id, e.Name));
            SelectEndpoint(ear, s.EarEndpointId);
            row("耳机/扬声器", ear);

            var saveTx = new CheckBox
            {
                Checked = s.SaveTranscripts,
                Text = "保存字幕记录（默认不保存）", BackColor = Theme.Card
            };
            row("隐私", saveTx);

            var btnDiag = new Button
            {
                Text = "导出诊断（已脱敏）", Height = 36, FlatStyle = FlatStyle.Flat,
                BackColor = Theme.Soft, ForeColor = Theme.Ink, Cursor = Cursors.Hand
            };
            btnDiag.FlatAppearance.BorderColor = Theme.Border;
            btnDiag.Click += (o, e) =>
            {
                using (var dlg = new SaveFileDialog { Filter = "文本|*.txt", FileName = "diagnostics.txt" })
                {
                    if (dlg.ShowDialog(this) == DialogResult.OK)
                    {
                        File.WriteAllText(dlg.FileName,
                            Redact.Clean(SelfTest.Run(s, null)), Encoding.UTF8);
                        try { MessageBox.Show("已导出（不含 Key、对话文本、用户名）"); } catch { }
                    }
                }
            };
            row("", btnDiag);

            var btnUpdate = new Button
            {
                Text = "检查更新（当前 v" + Program.Version + "）", Height = 36,
                FlatStyle = FlatStyle.Flat, BackColor = Theme.Soft,
                ForeColor = Theme.Ink, Cursor = Cursors.Hand
            };
            btnUpdate.FlatAppearance.BorderColor = Theme.Border;
            btnUpdate.Name = "btnCheckUpdate";
            btnUpdate.Click += (o, e) =>
            {
                btnUpdate.Text = "正在检查…";
                System.Threading.ThreadPool.QueueUserWorkItem(_ =>
                {
                    var info = Updater.CheckLatest();
                    try
                    {
                        BeginInvoke((Action)(() =>
                        {
                            btnUpdate.Text = "检查更新（当前 v" + Program.Version + "）";
                            if (!string.IsNullOrEmpty(info.Error))
                            { MessageBox.Show("检查更新失败：" + info.Error); return; }
                            if (Updater.CompareVersion(info.Version, Program.Version) <= 0)
                            { MessageBox.Show("已是最新版 v" + Program.Version); return; }
                            var ans = MessageBox.Show("发现新版 v" + info.Version +
                                "，现在一键更新并重启？", "自动更新",
                                MessageBoxButtons.YesNo);
                            if (ans != DialogResult.Yes) return;
                            System.Threading.ThreadPool.QueueUserWorkItem(__ =>
                            {
                                string err = Updater.DownloadAndApply(info);
                                try
                                {
                                    BeginInvoke((Action)(() =>
                                    {
                                        if (err == "") Application.Exit();
                                        else MessageBox.Show(err);
                                    }));
                                }
                                catch { }
                            });
                        }));
                    }
                    catch { }
                });
            };
            row("", btnUpdate);
            var chkAutoUpdate = new CheckBox
            {
                Name = "chkAutoUpdate", Text = "启动时自动检查更新",
                Checked = s.AutoCheckUpdate, AutoSize = true,
                BackColor = Theme.Bg, ForeColor = Theme.Ink,
                Font = new Font(Theme.FontName, 11f)
            };
            chkAutoUpdate.CheckedChanged += (o, e) => { s.AutoCheckUpdate = chkAutoUpdate.Checked; };
            row("", chkAutoUpdate);

            var btns = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, BackColor = Color.Transparent };
            var ok = new Button
            {
                Name = "btnSaveSettings",
                Text = "保存", Width = 140, Height = 40, Margin = new Padding(3, 0, 3, 0), DialogResult = DialogResult.OK,
                FlatStyle = FlatStyle.Flat, BackColor = Theme.Teal,
                ForeColor = Color.White, Font = new Font(Theme.FontName, 12f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            ok.FlatAppearance.BorderSize = 0;
            var cancel = new Button
            {
                Name = "btnCancelSettings",
                Text = "取消", Width = 120, Height = 40, Margin = new Padding(3, 0, 3, 0), DialogResult = DialogResult.Cancel,
                FlatStyle = FlatStyle.Flat, BackColor = Theme.Card,
                ForeColor = Theme.Ink, Cursor = Cursors.Hand
            };
            cancel.FlatAppearance.BorderColor = Theme.Border;
            ok.Click += (o, e) =>
            {
                if (tier.SelectedItem != null) s.EngineTier = tier.SelectedItem.ToString();
                s.KeyType = keyType.SelectedIndex == 1 ? "Vertex" : "Gemini";
                if (voice.SelectedItem != null) s.VoiceChoice = voice.SelectedItem.ToString();
                if (mic.SelectedItem is EndpointItem) s.MicEndpointId = ((EndpointItem)mic.SelectedItem).Id;
                if (ear.SelectedItem is EndpointItem) s.EarEndpointId = ((EndpointItem)ear.SelectedItem).Id;
                s.SaveTranscripts = saveTx.Checked;
                string k = keyBox.Text.Trim();
                if (k != "********") SettingsStore.SetApiKey(s, k);
                Close();
            };
            cancel.Click += (o, e) => Close();
            btns.Controls.Add(ok); btns.Controls.Add(cancel);
            p.Controls.Add(btns, 1, r);
            AcceptButton = ok; CancelButton = cancel;
        }

        class EndpointItem
        {
            public string Id; string _name;
            public EndpointItem(string id, string name) { Id = id; _name = name; }
            public override string ToString() { return _name; }
        }
        static void SelectEndpoint(ComboBox cb, string id)
        {
            cb.SelectedIndex = 0;
            for (int i = 0; i < cb.Items.Count; i++)
                if (((EndpointItem)cb.Items[i]).Id == id) { cb.SelectedIndex = i; return; }
        }
    }

    // ---------------- 启动失败弹窗（原因 + 修复入口，绝不无反应） ----------------
    class FailurePromptForm : Form
    {
        public FailurePromptForm(string title, string reason, bool keyProblem)
        {
            Text = title;
            Icon = Theme.LoadIcon();
            Font = new Font(Theme.FontName, 11.5f);
            BackColor = Theme.RedBg;
            Size = new Size(560, 300);
            MinimumSize = new Size(480, 260);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false;

            var msg = new Label
            {
                Text = "✗ " + reason,
                Dock = DockStyle.Fill, ForeColor = Theme.RedText,
                Font = new Font(Theme.FontName, 12.5f, FontStyle.Bold),
                Padding = new Padding(24, 22, 24, 8)
            };
            var hint = new Label
            {
                Text = keyProblem
                    ? "点「去设置填 Key」填入谷歌 API Key 后再点翻译模式。"
                    : "点「一键修复」，软件会自动检查并修复（下载官方驱动、启用端点、复查），不用你手动找原因。",
                Dock = DockStyle.Fill, ForeColor = Theme.Ink,
                Padding = new Padding(24, 0, 24, 8), AutoSize = false, Height = 64
            };
            var btns = new FlowLayoutPanel
            {
                Dock = DockStyle.Bottom, Height = 76,
                FlowDirection = FlowDirection.RightToLeft,
                Padding = new Padding(16, 10, 16, 10), BackColor = Color.Transparent
            };
            var bClose = new Button
            {
                Name = "btnFailClose", Text = "关闭", Width = 110, Height = 50,
                DialogResult = DialogResult.Cancel, FlatStyle = FlatStyle.Flat,
                BackColor = Theme.Card, ForeColor = Theme.Ink, Cursor = Cursors.Hand
            };
            bClose.FlatAppearance.BorderColor = Theme.Border;
            var bFix = new Button
            {
                Name = "btnFailRepair",
                Text = keyProblem ? "去设置填 Key" : "一键修复",
                Width = 190, Height = 50,
                DialogResult = keyProblem ? DialogResult.Retry : DialogResult.Yes,
                FlatStyle = FlatStyle.Flat, BackColor = Theme.Orange,
                ForeColor = Color.White, Cursor = Cursors.Hand,
                Font = new Font(Theme.FontName, 12f, FontStyle.Bold)
            };
            bFix.FlatAppearance.BorderSize = 0;
            btns.Controls.Add(bClose);
            btns.Controls.Add(bFix);
            Controls.Add(hint);
            Controls.Add(msg);
            Controls.Add(btns);
            AcceptButton = bFix;
            CancelButton = bClose;
        }
    }

    // ---------------- 一键修复进度窗 ----------------
    class RepairForm : Form
    {
        readonly AppSettings _s;
        readonly Action _onDone;
        readonly TextBox _log;
        readonly Label _headline;
        readonly Button _btnClose;
        public bool Finished;
        public RepairResult Result;
        public string LogText { get { return _log.Text; } }

        public RepairForm(AppSettings s, Action onDone)
        {
            _s = s; _onDone = onDone;
            Text = "一键修复 · 通话同传";
            Icon = Theme.LoadIcon();
            Font = new Font(Theme.FontName, 11f);
            BackColor = Theme.Bg;
            Size = new Size(600, 520);
            MinimumSize = new Size(520, 440);
            StartPosition = FormStartPosition.CenterParent;

            var head = new GradientHeader { Dock = DockStyle.Top, Height = 76 };
            var ht = new Label
            {
                Text = "一键修复", ForeColor = Color.White, AutoSize = true,
                Font = new Font(Theme.FontName, 19f, FontStyle.Bold),
                Location = new Point(24, 10), BackColor = Color.Transparent
            };
            var hs = new Label
            {
                Text = "自动检查 → 自动修复 → 复查结论，每步都看得见",
                AutoSize = true, ForeColor = Color.FromArgb(205, 230, 245),
                Font = new Font(Theme.FontName, 10.5f),
                Location = new Point(27, 47), BackColor = Color.Transparent
            };
            head.Controls.Add(ht); head.Controls.Add(hs);

            _headline = new Label
            {
                Name = "repairHeadline",
                Text = "正在修复…", Dock = DockStyle.Top, Height = 44,
                ForeColor = Theme.YellowText, BackColor = Theme.YellowBg,
                Font = new Font(Theme.FontName, 12.5f, FontStyle.Bold),
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(18, 0, 18, 0)
            };
            _log = new TextBox
            {
                Name = "repairLog",
                Dock = DockStyle.Fill, Multiline = true, ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                Font = new Font(Theme.FontName, 10.5f),
                BackColor = Color.White, ForeColor = Theme.Ink,
                BorderStyle = BorderStyle.FixedSingle
            };
            var bottom = new FlowLayoutPanel
            {
                Dock = DockStyle.Bottom, Height = 72,
                FlowDirection = FlowDirection.RightToLeft,
                Padding = new Padding(14, 10, 14, 10), BackColor = Theme.Bg
            };
            _btnClose = new Button
            {
                Name = "btnRepairClose", Text = "修复中…", Width = 220, Height = 46,
                Enabled = false, FlatStyle = FlatStyle.Flat,
                BackColor = Theme.Teal, ForeColor = Color.White,
                Font = new Font(Theme.FontName, 12f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            _btnClose.FlatAppearance.BorderSize = 0;
            _btnClose.Click += (o, e) => Close();
            bottom.Controls.Add(_btnClose);

            Controls.Add(_log);
            Controls.Add(_headline);
            Controls.Add(bottom);
            Controls.Add(head);
        }

        void AppendLog(string line)
        {
            if (IsDisposed) return;
            try
            {
                BeginInvoke((Action)(() =>
                {
                    _log.AppendText(line + "\r\n");
                }));
            }
            catch { }
        }

        public void StartRepair()
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                RepairResult r = null;
                string error = null;
                try
                {
                    r = RepairEngine.Run(_s, AppendLog, true);
                }
                catch (Exception ex)
                {
                    error = Redact.Clean(ex.Message);
                    AppendLog("✗ 修复中断：" + error);
                    CrashLog.Write("一键修复", ex);
                }
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        Result = r;
                        Finished = true;
                        if (error != null)
                        {
                            _headline.Text = "✗ 修复没完成：" + error;
                            _headline.ForeColor = Theme.RedText;
                            _headline.BackColor = Theme.RedBg;
                        }
                        else if (r.NeedsReboot)
                        {
                            _headline.Text = "⚠ " + r.Headline;
                            _headline.ForeColor = Theme.YellowText;
                            _headline.BackColor = Theme.YellowBg;
                        }
                        else if (r.Success)
                        {
                            _headline.Text = "✓ " + r.Headline;
                            _headline.ForeColor = Theme.GreenText;
                            _headline.BackColor = Theme.GreenBg;
                        }
                        else
                        {
                            _headline.Text = "→ " + r.Headline;
                            _headline.ForeColor = Theme.YellowText;
                            _headline.BackColor = Theme.YellowBg;
                        }
                        _btnClose.Enabled = true;
                        _btnClose.Text = r != null && r.NeedsKeyInput ? "关闭（去设置填 Key）" : "关闭";
                        if (_onDone != null) _onDone();
                        if (r != null && r.NeedsReboot)
                        {
                            DialogResult ans = DialogResult.No;
                            try { ans = MessageBox.Show(
                                "驱动已安装，需要重启电脑后虚拟麦才会出现。\r\n" +
                                "重启后软件会自动续跑自检并恢复默认声音。\r\n\r\n现在重启吗？",
                                "通话同传 · 需要重启",
                                MessageBoxButtons.YesNo, MessageBoxIcon.Question); } catch { }
                            if (ans == DialogResult.Yes)
                            {
                                try { Process.Start("shutdown", "/r /t 5"); } catch { }
                            }
                        }
                    }));
                }
                catch { }
            });
        }
    }


    // ---------------- 自检结果窗（可复制） ----------------
    class SelfTestForm : Form
    {
        public SelfTestForm(string report)
        {
            Text = "自检结果 · 通话同传";
            Icon = Theme.LoadIcon();
            Font = new Font(Theme.FontName, 11f);
            BackColor = Theme.Bg;
            Size = new Size(600, 520);
            MinimumSize = new Size(480, 400);
            StartPosition = FormStartPosition.CenterParent;
            var box = new TextBox
            {
                Name = "selfTestReport",
                Dock = DockStyle.Fill, Multiline = true, ReadOnly = true,
                ScrollBars = ScrollBars.Vertical, Text = report,
                Font = new Font(Theme.FontName, 10.5f),
                BackColor = Color.White, ForeColor = Theme.Ink
            };
            var bottom = new FlowLayoutPanel
            {
                Dock = DockStyle.Bottom, Height = 72,
                FlowDirection = FlowDirection.RightToLeft,
                Padding = new Padding(14, 10, 14, 10), BackColor = Theme.Bg
            };
            var close = new Button
            {
                Name = "btnSelfTestClose", Text = "关闭", Width = 150, Height = 50,
                FlatStyle = FlatStyle.Flat, BackColor = Theme.Teal,
                ForeColor = Color.White, Cursor = Cursors.Hand,
                Font = new Font(Theme.FontName, 12f, FontStyle.Bold)
            };
            close.FlatAppearance.BorderSize = 0;
            close.Click += (o, e) => Close();
            bottom.Controls.Add(close);
            Controls.Add(box);
            Controls.Add(bottom);
        }
    }

}
