// 通话同传 LiveCallTranslate v1.1.1 界面层
// 设计：深青→蓝渐变 + 橙色点缀，与 Logo 统一；字大按钮大，高缩放不截断。
using System;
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
            Height = 140;
            Dock = DockStyle.Fill;
            Margin = new Padding(6);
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
            using (var f = new Font(Theme.FontName, 17f, FontStyle.Bold))
            using (var b = new SolidBrush(tc))
                g.DrawString(Title, f, b, 24, 16);
            using (var f = new Font(Theme.FontName, 10.5f))
            using (var b = new SolidBrush(sc))
                g.DrawString(Sub, f, b, 24, 56);
            // 状态徽标：选中=橙色「✓ 当前模式 · 运行中」，未选=灰色提示，肉眼一眼可辨
            string badge = _selected ? "✓ 当前模式 · 运行中" : StateHint;
            using (var f = new Font(Theme.FontName, 10f, FontStyle.Bold))
            {
                var sz = g.MeasureString(badge, f);
                int bw = (int)sz.Width + 24, bh = 28;
                var br = new Rectangle(24, Height - bh - 12, bw, bh);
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
            Height = 16;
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
            MinimumSize = new Size(560, 640);
            Size = new Size(640, 880);
            StartPosition = FormStartPosition.CenterScreen;
            AutoScroll = true;

            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6,
                Padding = new Padding(0), AutoScroll = true, BackColor = Theme.Bg
            };
            for (int i = 0; i < 5; i++) root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            Controls.Add(root);

            // 头部渐变横幅
            var head = new GradientHeader { Dock = DockStyle.Fill, Height = 118 };
            var logo = new PictureBox
            {
                Image = Theme.LoadLogo(), SizeMode = PictureBoxSizeMode.Zoom,
                Size = new Size(78, 78), Location = new Point(22, 20),
                BackColor = Color.Transparent
            };
            var title = new Label
            {
                Text = "通话同传", ForeColor = Color.White, AutoSize = true,
                Font = new Font(Theme.FontName, 24f, FontStyle.Bold),
                Location = new Point(118, 20), BackColor = Color.Transparent
            };
            var sub = new Label
            {
                Text = "LiveCallTranslate · 同声传译通话", AutoSize = true,
                ForeColor = Color.FromArgb(205, 230, 245),
                Font = new Font(Theme.FontName, 11f),
                Location = new Point(122, 72), BackColor = Color.Transparent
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
            head.Resize += (o, e) => { ver.Location = new Point(head.Width - ver.Width - 22, 24); };
            root.Controls.Add(head, 0, 0);

            var body = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5,
                Padding = new Padding(20, 14, 20, 16), BackColor = Theme.Bg
            };
            for (int i = 0; i < 4; i++) body.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            body.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.Controls.Add(body, 0, 1);
            root.SetRowSpan(body, 5);

            var modes = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, AutoSize = true, BackColor = Theme.Bg };
            modes.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            modes.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            _btnNormal = new ModeCard { Name = "btnNormal", Title = "正常模式", Sub = "原声直通\r\n我说话对方听见" };
            _btnTranslate = new ModeCard { Name = "btnTranslate", Title = "翻译模式", Sub = "中文 → 英文发过去\r\n对方 → 中文字幕+语音" };
            _btnNormal.Click += (o, e) => SwitchMode(Mode.Normal);
            _btnTranslate.Click += (o, e) => SwitchMode(Mode.Translate);
            modes.Controls.Add(_btnNormal, 0, 0);
            modes.Controls.Add(_btnTranslate, 1, 0);
            body.Controls.Add(modes, 0, 0);

            var statusCard = new RoundedPanel
            {
                Dock = DockStyle.Fill, AutoSize = true,
                FillColor = Theme.YellowBg,
                BorderColor = Theme.YellowBorder,
                Margin = new Padding(6, 12, 6, 6), Padding = new Padding(16, 12, 16, 12)
            };
            _statusCard = statusCard;
            var statusFlow = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill, AutoSize = true,
                FlowDirection = FlowDirection.TopDown, BackColor = Color.Transparent
            };
            _status = new Label
            {
                Text = "正在自检…", AutoSize = true,
                ForeColor = Theme.YellowText,
                Font = new Font(Theme.FontName, 11.5f, FontStyle.Bold),
                BackColor = Color.Transparent
            };
            _engine = new Label
            {
                Text = "引擎：—　抓声：—", AutoSize = true, ForeColor = Theme.Muted,
                Font = new Font(Theme.FontName, 10f), BackColor = Color.Transparent,
                Margin = new Padding(0, 4, 0, 0)
            };
            _micWarn = new Label
            {
                Text = "", AutoSize = true, Visible = false,
                MaximumSize = new Size(560, 0),
                ForeColor = Theme.RedText,
                Font = new Font(Theme.FontName, 10.5f, FontStyle.Bold),
                BackColor = Color.Transparent, Margin = new Padding(0, 6, 0, 0)
            };
            _btnRepair = new Button
            {
                Name = "btnRepair",
                Text = "一键修复（自动检查并修复）", Height = 50, Width = 340,
                Font = new Font(Theme.FontName, 12.5f, FontStyle.Bold),
                FlatStyle = FlatStyle.Flat, BackColor = Theme.Orange,
                ForeColor = Color.White, Cursor = Cursors.Hand,
                Margin = new Padding(0, 10, 0, 2), Visible = false
            };
            _btnRepair.FlatAppearance.BorderSize = 0;
            _btnRepair.Click += (o, e) => OpenRepair();
            statusFlow.Controls.Add(_status);
            statusFlow.Controls.Add(_engine);
            statusFlow.Controls.Add(_micWarn);
            statusFlow.Controls.Add(_btnRepair);
            statusCard.Controls.Add(statusFlow);
            body.Controls.Add(statusCard, 0, 1);

            var ctrlCard = new RoundedPanel
            {
                Dock = DockStyle.Fill, AutoSize = true,
                Margin = new Padding(6, 8, 6, 6), Padding = new Padding(16, 10, 16, 10)
            };
            var ctrls = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, AutoSize = true, BackColor = Color.Transparent };
            ctrls.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 190));
            ctrls.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 76));
            ctrls.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            _chkMy = AddControlRow(ctrls, 0, "我的声音", _s.MyVoiceOn, _s.MyVoiceVol, out _volMy);
            _chkWeb = AddControlRow(ctrls, 1, "网页声音给对方", _s.WebVoiceOn, _s.WebVoiceVol, out _volWeb);
            _chkPeer = AddControlRow(ctrls, 2, "对方声音（中文）", _s.PeerVoiceOn, _s.PeerVoiceVol, out _volPeer);
            _chkMy.Name = "chkMy"; _chkWeb.Name = "chkWeb"; _chkPeer.Name = "chkPeer";
            _volMy.Name = "volMy"; _volWeb.Name = "volWeb"; _volPeer.Name = "volPeer";
            _chkMy.CheckedChanged += (o, e) => { _s.MyVoiceOn = _chkMy.Checked; SaveAndApply(); };
            _chkWeb.CheckedChanged += (o, e) => { _s.WebVoiceOn = _chkWeb.Checked; SaveAndApply(); };
            _chkPeer.CheckedChanged += (o, e) => { _s.PeerVoiceOn = _chkPeer.Checked; SaveAndApply(); };
            _volMy.Scroll += (o, e) => { _s.MyVoiceVol = _volMy.Value; SaveAndApply(); };
            _volWeb.Scroll += (o, e) => { _s.WebVoiceVol = _volWeb.Value; SaveAndApply(); };
            _volPeer.Scroll += (o, e) => { _s.PeerVoiceVol = _volPeer.Value; SaveAndApply(); };

            var bars = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, AutoSize = true, BackColor = Color.Transparent, Margin = new Padding(0, 8, 0, 0) };
            bars.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 190));
            bars.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            bars.Controls.Add(BarLabel("我的电平"), 0, 0);
            _micBar = new LevelBar(); bars.Controls.Add(_micBar, 1, 0);
            bars.Controls.Add(BarLabel("对方电平"), 0, 1);
            _peerBar = new LevelBar(); bars.Controls.Add(_peerBar, 1, 1);

            var ctrlFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, FlowDirection = FlowDirection.TopDown, BackColor = Color.Transparent };
            ctrlFlow.Controls.Add(ctrls);
            ctrlFlow.Controls.Add(bars);
            ctrlCard.Controls.Add(ctrlFlow);
            body.Controls.Add(ctrlCard, 0, 2);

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
            body.Controls.Add(btns, 0, 3);

            var foot = new Label
            {
                Text = "戴耳机防回音 · 通话时关其他出声的浏览器标签页防混音 · Teams 噪声抑制建议调低/关",
                ForeColor = Theme.Muted, AutoSize = true, Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.TopCenter,
                Font = new Font(Theme.FontName, 9.5f), Margin = new Padding(6, 10, 6, 0)
            };
            body.Controls.Add(foot, 0, 4);

            _ctl.StatusChanged += t =>
            {
                if (IsDisposed) return;
                try { BeginInvoke((Action)(() => RefreshStatus())); } catch { }
            };
            _ctl.Subtitle += (orig, trans) =>
            {
                if (_subtitle == null || _subtitle.IsDisposed) return;
                try { _subtitle.BeginInvoke((Action)(() => _subtitle.SetText(orig, trans))); } catch { }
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
                Text = text, Height = 52, Dock = DockStyle.Fill,
                Font = new Font(Theme.FontName, 11f), Margin = new Padding(6),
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
                ForeColor = Theme.Ink, Font = new Font(Theme.FontName, 11.5f),
                BackColor = Color.Transparent, Margin = new Padding(0, 10, 0, 10)
            }, 0, row);
            var chk = new ToggleSwitch { Checked = on, Anchor = AnchorStyles.Left };
            p.Controls.Add(chk, 1, row);
            bar = new TrackBar
            {
                Minimum = 0, Maximum = 100,
                Value = Math.Max(0, Math.Min(100, vol)),
                Dock = DockStyle.Fill, TickStyle = TickStyle.None,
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
            _status.Text = _ctl.StatusText;
            _engine.Text = "引擎：" + _ctl.EngineState + "　抓声：" + _ctl.CaptureMethod;
            // 虚拟麦占用：运行中常驻显示，占用绿/未占用红/检测中黄
            bool micShow = _ctl.CurrentMode != Mode.Off &&
                           !string.IsNullOrEmpty(_ctl.VirtualMicText);
            _micWarn.Visible = micShow;
            if (micShow)
            {
                _micWarn.Text = _ctl.VirtualMicText;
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
                _subtitle = new SubtitleForm();
                try { _subtitle.Show(this); } catch { _subtitle.Show(); }
            }
            else { _subtitle.Close(); _subtitle = null; }
        }
    }

    // ---------------- 悬浮字幕窗 ----------------
    class SubtitleForm : Form
    {
        Label _orig, _trans, _foot;
        Point _drag;
        public SubtitleForm()
        {
            Text = "通话同传字幕";
            Icon = Theme.LoadIcon();
            TopMost = true;
            FormBorderStyle = FormBorderStyle.None;
            BackColor = Color.FromArgb(13, 26, 38);
            Size = new Size(760, 200);
            MinimumSize = new Size(400, 130);
            StartPosition = FormStartPosition.Manual;
            var wa = Screen.PrimaryScreen != null
                ? Screen.PrimaryScreen.WorkingArea : new Rectangle(0, 0, 1280, 800);
            Location = new Point((wa.Width - Width) / 2, wa.Height - Height - 60);

            var accent = new Panel
            {
                Dock = DockStyle.Left, Width = 8, BackColor = Theme.Orange
            };
            var stack = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3,
                Padding = new Padding(20, 14, 20, 10), BackColor = Color.Transparent
            };
            stack.RowStyles.Add(new RowStyle(SizeType.Percent, 38));
            stack.RowStyles.Add(new RowStyle(SizeType.Percent, 44));
            stack.RowStyles.Add(new RowStyle(SizeType.Percent, 18));
            _orig = new Label
            {
                Dock = DockStyle.Fill, ForeColor = Color.FromArgb(159, 180, 204),
                Font = new Font(Theme.FontName, 13f), Text = "（原文）",
                BackColor = Color.Transparent
            };
            _trans = new Label
            {
                Dock = DockStyle.Fill, ForeColor = Color.White,
                Font = new Font(Theme.FontName, 21f, FontStyle.Bold),
                Text = "（译文）", BackColor = Color.Transparent
            };
            _foot = new Label
            {
                Dock = DockStyle.Fill, ForeColor = Color.FromArgb(126, 142, 163),
                Font = new Font(Theme.FontName, 9.5f),
                Text = "● 通话同传 · 可拖动 · 双击关闭", BackColor = Color.Transparent
            };
            stack.Controls.Add(_orig, 0, 0);
            stack.Controls.Add(_trans, 0, 1);
            stack.Controls.Add(_foot, 0, 2);
            Controls.Add(stack);
            Controls.Add(accent);

            foreach (Control c in new Control[] { this, stack, _orig, _trans, _foot })
            {
                c.MouseDown += (o, e) => { _drag = e.Location; };
                c.MouseMove += (o, e) =>
                {
                    if (e.Button == MouseButtons.Left)
                        Location = new Point(Location.X + e.X - _drag.X,
                                             Location.Y + e.Y - _drag.Y);
                };
                c.DoubleClick += (o, e) => Close();
            }
        }
        public void SetText(string orig, string trans)
        {
            if (!string.IsNullOrEmpty(orig)) _orig.Text = orig;
            if (!string.IsNullOrEmpty(trans)) _trans.Text = trans;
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
            Size = new Size(620, 780);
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

            var head = new GradientHeader { Dock = DockStyle.Fill, Height = 84 };
            var logo = new PictureBox
            {
                Image = Theme.LoadLogo(), SizeMode = PictureBoxSizeMode.Zoom,
                Size = new Size(56, 56), Location = new Point(20, 14),
                BackColor = Color.Transparent
            };
            var ht = new Label
            {
                Text = "设置", ForeColor = Color.White, AutoSize = true,
                Font = new Font(Theme.FontName, 19f, FontStyle.Bold),
                Location = new Point(92, 14), BackColor = Color.Transparent
            };
            var hs = new Label
            {
                Text = "首次选一次，日常不用打开", AutoSize = true,
                ForeColor = Color.FromArgb(205, 230, 245),
                Font = new Font(Theme.FontName, 10.5f),
                Location = new Point(95, 52), BackColor = Color.Transparent
            };
            head.Controls.Add(logo); head.Controls.Add(ht); head.Controls.Add(hs);
            root.Controls.Add(head, 0, 0);

            var card = new RoundedPanel
            {
                Dock = DockStyle.Fill, AutoSize = true,
                Margin = new Padding(20, 16, 20, 20), Padding = new Padding(20, 14, 20, 16)
            };
            root.Controls.Add(card, 0, 1);

            var p = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 2, AutoSize = true,
                BackColor = Color.Transparent
            };
            p.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 170));
            p.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            card.Controls.Add(p);
            int r = 0;
            Func<string, Control, Control> row = (label, ctrl) =>
            {
                p.Controls.Add(new Label
                {
                    Text = label, AutoSize = true, Anchor = AnchorStyles.Left,
                    ForeColor = Theme.Ink, BackColor = Color.Transparent,
                    Margin = new Padding(0, 10, 0, 10)
                }, 0, r);
                ctrl.Dock = DockStyle.Fill;
                ctrl.Margin = new Padding(0, 6, 0, 6);
                p.Controls.Add(ctrl, 1, r);
                r++;
                return ctrl;
            };
            Func<string, Label> hint = text =>
            {
                var l = new Label
                {
                    Text = text, ForeColor = Theme.Muted, AutoSize = true,
                    Font = new Font(Theme.FontName, 9.5f), BackColor = Color.Transparent,
                    Margin = new Padding(0, 0, 0, 8)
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

            var keyBox = new TextBox { Name = "txtKey", UseSystemPasswordChar = true };
            keyBox.Text = SettingsStore.HasApiKey(s) ? "********" : "";
            row("谷歌 API Key", keyBox);
            hint(SettingsStore.HasApiKey(s)
                ? "已保存（本机加密）。不改就别动这一格；清空保存 = 删除。"
                : "填入后本机加密保存，不上传、不进日志。");

            var keyResult = new Label
            {
                Name = "lblKeyResult", Text = "", AutoSize = true,
                ForeColor = Theme.Muted, BackColor = Color.Transparent,
                Font = new Font(Theme.FontName, 9.5f)
            };
            var btnTest = new Button
            {
                Name = "btnTestKey",
                Text = "测试 Key 连接", Height = 42, FlatStyle = FlatStyle.Flat,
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
                    string result = LiveProbe.TestKey(k, 15000);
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
                Text = "导出诊断（已脱敏）", Height = 42, FlatStyle = FlatStyle.Flat,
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
                Text = "检查更新（当前 v" + Program.Version + "）", Height = 42,
                FlatStyle = FlatStyle.Flat, BackColor = Theme.Soft,
                ForeColor = Theme.Ink, Cursor = Cursors.Hand
            };
            btnUpdate.FlatAppearance.BorderColor = Theme.Border;
            btnUpdate.Click += (o, e) =>
            {
                try { Process.Start(Program.UpdateUrl); }
                catch { try { MessageBox.Show(Program.UpdateUrl); } catch { } }
            };
            row("", btnUpdate);

            var btns = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, BackColor = Color.Transparent };
            var ok = new Button
            {
                Name = "btnSaveSettings",
                Text = "保存", Width = 140, Height = 48, DialogResult = DialogResult.OK,
                FlatStyle = FlatStyle.Flat, BackColor = Theme.Teal,
                ForeColor = Color.White, Font = new Font(Theme.FontName, 12f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            ok.FlatAppearance.BorderSize = 0;
            var cancel = new Button
            {
                Name = "btnCancelSettings",
                Text = "取消", Width = 120, Height = 48, DialogResult = DialogResult.Cancel,
                FlatStyle = FlatStyle.Flat, BackColor = Theme.Card,
                ForeColor = Theme.Ink, Cursor = Cursors.Hand
            };
            cancel.FlatAppearance.BorderColor = Theme.Border;
            ok.Click += (o, e) =>
            {
                if (tier.SelectedItem != null) s.EngineTier = tier.SelectedItem.ToString();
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
            Size = new Size(640, 560);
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
                Name = "btnRepairClose", Text = "修复中…", Width = 170, Height = 50,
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
            Size = new Size(620, 560);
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
