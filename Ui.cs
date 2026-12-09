// 通话同传 LiveCallTranslate v1.0.1 界面层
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
            Height = 118;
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
            var r = new Rectangle(1, 1, Width - 3, Height - 3);
            using (var path = Theme.Rounded(r, 18))
            {
                if (_selected)
                {
                    using (var b = new LinearGradientBrush(r, Theme.Teal, Theme.Blue, 45f))
                        g.FillPath(b, path);
                }
                else
                {
                    using (var b = new SolidBrush(Theme.Soft)) g.FillPath(b, path);
                    using (var pen = new Pen(Theme.Border, 2)) g.DrawPath(pen, path);
                }
            }
            Color tc = _selected ? Color.White : Theme.Ink;
            Color sc = _selected ? Color.FromArgb(215, 240, 245) : Theme.Muted;
            using (var f = new Font(Theme.FontName, 17f, FontStyle.Bold))
            using (var b = new SolidBrush(tc))
                g.DrawString(Title, f, b, 24, 18);
            using (var f = new Font(Theme.FontName, 10.5f))
            using (var b = new SolidBrush(sc))
                g.DrawString(Sub, f, b, 24, 58);
            if (_selected)
                using (var b = new SolidBrush(Theme.Orange))
                    g.FillEllipse(b, Width - 44, 20, 24, 24);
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
        Label _status, _engine;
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
            Size = new Size(620, 740);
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
            _btnNormal = new ModeCard { Title = "正常模式", Sub = "原声直通\r\n我说话对方听见" };
            _btnTranslate = new ModeCard { Title = "翻译模式", Sub = "中文 → 英文发过去\r\n对方 → 中文字幕+语音" };
            _btnNormal.Click += (o, e) => SwitchMode(Mode.Normal);
            _btnTranslate.Click += (o, e) => SwitchMode(Mode.Translate);
            modes.Controls.Add(_btnNormal, 0, 0);
            modes.Controls.Add(_btnTranslate, 1, 0);
            body.Controls.Add(modes, 0, 0);

            var statusCard = new RoundedPanel
            {
                Dock = DockStyle.Fill, AutoSize = true,
                FillColor = Color.FromArgb(236, 248, 243),
                BorderColor = Color.FromArgb(170, 220, 195),
                Margin = new Padding(6, 12, 6, 6), Padding = new Padding(16, 12, 16, 12)
            };
            var statusFlow = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill, AutoSize = true,
                FlowDirection = FlowDirection.TopDown, BackColor = Color.Transparent
            };
            _status = new Label
            {
                Text = "未启动：点上面任一模式开始", AutoSize = true,
                ForeColor = Color.FromArgb(22, 101, 70),
                Font = new Font(Theme.FontName, 11.5f, FontStyle.Bold),
                BackColor = Color.Transparent
            };
            _engine = new Label
            {
                Text = "引擎：—　抓声：—", AutoSize = true, ForeColor = Theme.Muted,
                Font = new Font(Theme.FontName, 10f), BackColor = Color.Transparent,
                Margin = new Padding(0, 4, 0, 0)
            };
            statusFlow.Controls.Add(_status);
            statusFlow.Controls.Add(_engine);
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

            var btns = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, AutoSize = true, BackColor = Theme.Bg };
            for (int i = 0; i < 3; i++) btns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.3f));
            var bSelf = BigButton("声音异常？一键自检");
            var bSub = BigButton("字幕窗");
            var bSet = BigButton("设置");
            bSelf.Click += (o, e) =>
            {
              try
              {
                string report = SelfTest.Run(_s, _ctl);
                MessageBox.Show(report, "自检结果", MessageBoxButtons.OK, MessageBoxIcon.Information);
              }
              catch (Exception ex) { CrashLog.Show("自检", ex); }
            };
            bSub.Click += (o, e) => ToggleSubtitle();
            bSet.Click += (o, e) =>
            {
                using (var f = new SettingsForm(_s))
                {
                    if (f.ShowDialog(this) == DialogResult.OK)
                    {
                        SettingsStore.Save(_s);
                        if (_ctl.CurrentMode != Mode.Off) SwitchMode(_ctl.CurrentMode);
                    }
                }
            };
            btns.Controls.Add(bSelf, 0, 0); btns.Controls.Add(bSub, 1, 0); btns.Controls.Add(bSet, 2, 0);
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
        void SwitchModeCore(Mode m)
        {
            if (_ctl.CurrentMode == m) m = Mode.Off;
            _ctl.SetMode(m);
            _btnNormal.Selected = _ctl.CurrentMode == Mode.Normal;
            _btnTranslate.Selected = _ctl.CurrentMode == Mode.Translate;
            if (_ctl.CurrentMode == Mode.Translate && (_subtitle == null || _subtitle.IsDisposed))
                ToggleSubtitle();
            RefreshStatus();
        }
        void RefreshStatus()
        {
            _status.Text = _ctl.StatusText;
            _engine.Text = "引擎：" + _ctl.EngineState + "　抓声：" + _ctl.CaptureMethod;
        }
        void ToggleSubtitle()
        {
            if (_subtitle == null || _subtitle.IsDisposed)
            {
                _subtitle = new SubtitleForm();
                _subtitle.Show(this);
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
            Size = new Size(600, 620);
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

            var keyBox = new TextBox { UseSystemPasswordChar = true };
            keyBox.Text = SettingsStore.HasApiKey(s) ? "********" : "";
            row("谷歌 API Key", keyBox);
            hint(SettingsStore.HasApiKey(s)
                ? "已保存（本机加密）。不改就别动这一格；清空保存 = 删除。"
                : "填入后本机加密保存，不上传、不进日志。");

            var btnTest = new Button
            {
                Text = "测试 Key 连接", Height = 42, FlatStyle = FlatStyle.Flat,
                BackColor = Theme.Soft, ForeColor = Theme.Ink, Cursor = Cursors.Hand
            };
            btnTest.FlatAppearance.BorderColor = Theme.Border;
            btnTest.Click += (o, e) =>
            {
                string k = keyBox.Text.Trim();
                if (k == "********") k = SettingsStore.GetApiKey(s);
                if (string.IsNullOrEmpty(k)) { MessageBox.Show("先填 Key"); return; }
                btnTest.Enabled = false; btnTest.Text = "测试中…";
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    string result = LiveProbe.TestKey(k, 15000);
                    try
                    {
                        BeginInvoke((Action)(() =>
                        {
                            btnTest.Enabled = true; btnTest.Text = "测试 Key 连接";
                            MessageBox.Show(Redact.Clean(result), "Key 测试");
                        }));
                    }
                    catch { }
                });
            };
            row("", btnTest);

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
                        MessageBox.Show("已导出（不含 Key、对话文本、用户名）");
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
                catch { MessageBox.Show(Program.UpdateUrl); }
            };
            row("", btnUpdate);

            var btns = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, BackColor = Color.Transparent };
            var ok = new Button
            {
                Text = "保存", Width = 140, Height = 48, DialogResult = DialogResult.OK,
                FlatStyle = FlatStyle.Flat, BackColor = Theme.Teal,
                ForeColor = Color.White, Font = new Font(Theme.FontName, 12f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            ok.FlatAppearance.BorderSize = 0;
            var cancel = new Button
            {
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
            };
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
}
