// 通话同传 LiveCallTranslate v1.2.2
// 同声传译通话软件：Teams / WhatsApp / Telegram（软件版与网页版）。
// 正常模式：软件内直通（麦→虚拟麦，对方进程抓声→耳机）
// 翻译模式：Gemini Live 双会话（A 中→英→虚拟麦，B 对方→中文字幕+语音→耳机）
// 不改系统默认设备、不禁用设备；Key 只经设置填入、DPAPI 加密保存。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using System.Reflection;

[assembly: AssemblyTitle("通话同传 LiveCallTranslate")]
[assembly: AssemblyProduct("LiveCallTranslate")]
[assembly: AssemblyDescription("Simultaneous interpretation for Teams/WhatsApp/Telegram calls")]
[assembly: AssemblyVersion("1.2.2.0")]
[assembly: AssemblyFileVersion("1.2.2.0")]

namespace LiveCallTranslate
{
    static class Program
    {
        public const string Version = "1.2.2";
        public const string AppName = "通话同传";
        public const string UpdateUrl = "https://github.com/softova/LiveCallTranslate/releases";

        [DllImport("user32.dll")]
        static extern bool SetProcessDpiAwarenessContext(IntPtr value);
        [DllImport("kernel32.dll")]
        static extern bool FreeConsole();

        // 布局审计：可见控件超出客户区（需滚动/被截断）逐项打印
        static void PaintAudit(Control c, Form f, string page) { PaintAudit(c, f, page, 0); }
        static void PaintAudit(Control c, Form f, string page, int depth)
        {
            foreach (Control child in c.Controls)
            {
                if (!child.Visible) continue;
                var p = f.PointToClient(child.Parent.PointToScreen(child.Location));
                if (depth <= 6 && !string.IsNullOrEmpty(child.Name))
                    Console.WriteLine("SECTION " + page + " d" + depth + " " +
                        child.GetType().Name +
                        (string.IsNullOrEmpty(child.Name) ? "" : "/" + child.Name) +
                        " at " + p.X + "," + p.Y + " " + child.Width + "x" + child.Height);
                int right = p.X + child.Width, bottom = p.Y + child.Height;
                if (p.X < 0 || p.Y < 0 || right > f.ClientSize.Width + 2 ||
                    bottom > f.ClientSize.Height + 2)
                    Console.WriteLine("OVERFLOW " + page + " " + child.GetType().Name +
                        (string.IsNullOrEmpty(child.Name) ? "" : "/" + child.Name) +
                        " at " + p.X + "," + p.Y + " " + child.Width + "x" + child.Height +
                        " right=" + right + " bottom=" + bottom +
                        " client=" + f.ClientSize.Width + "x" + f.ClientSize.Height +
                        " text=" + (child.Text ?? "").Replace("\r", " ").Replace("\n", " "));
                PaintAudit(child, f, page, depth + 1);
            }
        }

        [STAThread]
        static int Main(string[] args)
        {
            // 全局异常兜底：任何未捕获异常都写 crash.log 并弹友好提示，
            // 绝不再无声闪退（v1.0.0 主电脑闪退无日志可查的教训）。
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (o, e) => CrashLog.Show("界面线程", e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (o, e) =>
                CrashLog.Write("未捕获异常", e.ExceptionObject as Exception);
            try { SetProcessDpiAwarenessContext((IntPtr)(-4)); } catch { } // PerMonitorV2
            try { Application.EnableVisualStyles(); } catch { }
            try { Application.SetCompatibleTextRenderingDefault(false); } catch { }

            // 控制台子系统编译（命令行验收 stdin/stdout 直通）；界面模式隐藏控制台
            if (args.Length == 0) { try { FreeConsole(); } catch { } }
            if (args.Length > 0 && args[0] == "--test-updater-logic")
                return Acceptance.TestUpdaterLogic();
            if (args.Length > 0 && args[0] == "--test-assistant")
                return Acceptance.TestAssistant(args);
            if (args.Length > 0 && args[0] == "--test-mute-logic")
                return Acceptance.TestMuteLogic();
            if (args.Length > 0 && args[0] == "--selftest")
                return SelfTest.RunConsole();
            if (args.Length > 0 && args[0] == "--paint-test")
            {
                // 全页面布局审计：六窗逐页离屏实绘存图（主/设置/字幕/修复/自检/失败弹窗）
                try
                {
                    string shotDir = Path.Combine(Path.GetTempPath(), "LiveCallTranslate-uitest");
                    Directory.CreateDirectory(shotDir);
                    var settings = SettingsStore.Load();
                    var repair = new RepairForm(settings, null);
                    // 填入代表性长日志再绘（不真跑修复）
                    try
                    {
                        var logF = typeof(RepairForm).GetField("_log",
                            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                        var headF = typeof(RepairForm).GetField("_headline",
                            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                        var btnF = typeof(RepairForm).GetField("_btnClose",
                            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                        ((TextBox)logF.GetValue(repair)).Text =
                            "✓ 虚拟声卡 VB-CABLE 已安装，端点正常\r\n" +
                            "✓ 系统默认声音未被改动\r\n" +
                            "⚠ 还差：缺 麦克风、耳机/扬声器、谷歌 API Key\r\n" +
                            "→ 插上耳麦、在设置里填 Key 后点翻译模式即可\r\n";
                        ((Label)headF.GetValue(repair)).Text = "→ 还差：缺 麦克风、耳机/扬声器、谷歌 API Key";
                        var rb = (Button)btnF.GetValue(repair);
                        rb.Enabled = true; rb.Text = "关闭（去设置填 Key）";
                    }
                    catch { }
                    string sampleReport =
                        "通话同传 自检 v" + Program.Version + "\r\n" +
                        "✓ 虚拟声卡 VB-CABLE：CABLE Input / CABLE Output 正常\r\n" +
                        "⚠ 麦克风：未检测到可用麦克风\r\n" +
                        "⚠ 耳机/扬声器：未检测到可用输出\r\n" +
                        "⚠ 谷歌 API Key：未填写（设置里填入，本机加密保存）\r\n" +
                        "→ 通话软件麦克风选 CABLE Output，扬声器按路线模式选\r\n";
                    Form[] forms = new Form[]
                    {
                        new MainForm(),
                        new SettingsForm(settings),
                        new SubtitleForm(),
                        repair,
                        new SelfTestForm(sampleReport),
                        new FailurePromptForm("翻译模式启动失败",
                            "未填谷歌 API Key，请在设置里填入（本机加密保存）。填好后回到主界面点「翻译模式」即可开始同传。",
                            true),
                    };
                    string[] names = new string[]
                        { "main", "settings", "subtitle", "repair", "selftest", "failure" };
                    for (int i = 0; i < forms.Length; i++)
                    {
                        var f = forms[i];
                        f.Show();
                        Application.DoEvents();
                        f.Refresh(); f.Update();
                        Application.DoEvents();
                        string path = Path.Combine(shotDir, "paint-" + names[i] + ".png");
                        using (var bmp = new Bitmap(Math.Max(1, f.Width), Math.Max(1, f.Height)))
                        {
                            f.DrawToBitmap(bmp, new Rectangle(0, 0, f.Width, f.Height));
                            bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
                        }
                        Console.WriteLine("PAINT " + names[i] + " " + f.Width + "x" + f.Height +
                            " client=" + f.ClientSize.Width + "x" + f.ClientSize.Height +
                            " -> " + path);
                        PaintAudit(f, f, names[i]);
                        f.Close();
                        f.Dispose();
                    }
                    Console.WriteLine("PAINT-TEST PASS pages=" + forms.Length);
                    return 0;
                }
                catch (Exception ex)
                {
                    Console.WriteLine("PAINT-TEST FAIL " + ex.GetType().Name + ": " + ex.Message);
                    CrashLog.Write("paint-test", ex);
                    return 1;
                }
            }
            if (args.Length > 0 && args[0] == "--test-normal")
                return Acceptance.TestNormal();
            if (args.Length > 0 && (args[0] == "--test-key-stdin" || args[0] == "--test-session-stdin"))
            {
                var stdin = Console.OpenStandardInput();
                var bytes = new List<byte>(); int b;
                while ((b = stdin.ReadByte()) >= 0 && b != '\n')
                    if (b != '\r') bytes.Add((byte)b);
                string k = Encoding.UTF8.GetString(bytes.ToArray()).Trim();
                if (args[0] == "--test-key-stdin")
                    Console.WriteLine(LiveProbe.TestKey(k, 30000));
                var live = new LiveSession(k, args.Length > 1 && args[1] == "zh" ? "zh-CN" : "en");
                live.Status += st => Console.WriteLine("session status " + st);
                live.Error += (stage, msg) => Console.WriteLine("session error " + stage + ": " + msg);
                live.Start();
                for (int i = 0; i < 300 && !live.IsReady; i++) Thread.Sleep(100);
                bool ready = live.IsReady;
                Console.WriteLine("session ready=" + ready);
                live.Dispose();
                return ready ? 0 : 1;
            }
            if (args.Length > 0 && args[0] == "--test-translate")
                return Acceptance.TestTranslate(args);
            if (args.Length > 0 && args[0] == "--health")
            {
                var report = HealthCheck.Run(SettingsStore.Load());
                Console.WriteLine(Redact.Clean(report.ToText()));
                return report.Overall == HealthLevel.Fail ? 2 : 0;
            }
            if (args.Length > 0 && args[0] == "--test-mode-logic")
                return ModeLogic.RunSelfTest();
            if (args.Length > 0 && args[0] == "--test-echo-logic")
                return EchoLogic.RunSelfTest();
            if (args.Length > 0 && args[0] == "--test-vmic-logic")
                return VirtualMicLogic.RunSelfTest();
            if (args.Length > 0 && args[0] == "--test-repair")
            {
                // 一键修复全流程（已装机走复查通过路径；缺失才真安装）
                try
                {
                    var r = RepairEngine.Run(SettingsStore.Load(),
                        t => { Console.WriteLine(Redact.Clean(t)); Console.Out.Flush(); }, true);
                    Console.WriteLine("TEST-REPAIR headline=" + r.Headline +
                        " success=" + r.Success + " needsReboot=" + r.NeedsReboot);
                    bool cableOk = r.FinalReport != null &&
                        !r.FinalReport.CableMissing && !r.FinalReport.CableDisabled;
                    Console.WriteLine(cableOk ? "TEST-REPAIR PASS" : "TEST-REPAIR FAIL");
                    return cableOk ? 0 : 1;
                }
                catch (Exception ex)
                {
                    Console.WriteLine("TEST-REPAIR FAIL " + Redact.Clean(ex.Message));
                    return 1;
                }
            }
            if (args.Length > 0 && args[0] == "--test-repair-download")
            {
                // 只验证官方下载+签名校验，不安装，验完删除
                string workDir = null;
                try
                {
                    string setup = RepairEngine.DownloadAndVerify(
                        t => { Console.WriteLine(Redact.Clean(t)); Console.Out.Flush(); },
                        out workDir);
                    Console.WriteLine("TEST-REPAIR-DOWNLOAD setup=" + Path.GetFileName(setup));
                    Console.WriteLine("TEST-REPAIR-DOWNLOAD PASS");
                    return 0;
                }
                catch (Exception ex)
                {
                    Console.WriteLine("TEST-REPAIR-DOWNLOAD FAIL " + Redact.Clean(ex.Message));
                    return 1;
                }
                finally
                {
                    try { if (workDir != null) Directory.Delete(workDir, true); } catch { }
                }
            }
            if (args.Length > 0 && args[0] == "--ui-test")
                return UiClickTest.Run();
            if (args.Length > 0 && args[0] == "--after-repair")
            {
                try { FreeConsole(); } catch { }
                string text = RepairEngine.AfterRebootCheck(SettingsStore.Load());
                MessageBox.Show(Redact.Clean(text), "通话同传 · 重启后自检",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                // 续跑完直接打开主界面
                try { Application.Run(new MainForm()); } catch (Exception ex) { CrashLog.Show("启动界面", ex); return 1; }
                return 0;
            }

            // 分阶段启动：界面构建失败也留日志+提示，不闪退
            MainForm form;
            try { form = new MainForm(); }
            catch (Exception ex)
            {
                CrashLog.Show("启动界面", ex);
                return 1;
            }
            Application.Run(form);
            return 0;
        }
    }


    // ---------------- 崩溃日志（脱敏，只记异常类型/堆栈/版本） ----------------
    static class CrashLog
    {
        public static string LogPath
        {
            get
            {
                try { return Path.Combine(SettingsStore.Dir, "crash.log"); }
                catch { return Path.Combine(Path.GetTempPath(), "LiveCallTranslate-crash.log"); }
            }
        }
        public static void Write(string stage, Exception ex)
        {
            try
            {
                string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") +
                    " v" + Program.Version + " [" + stage + "] " +
                    (ex != null ? ex.ToString() : "(null)") + "\r\n";
                File.AppendAllText(LogPath, Redact.Clean(line), Encoding.UTF8);
            }
            catch { }
        }
        public static void Show(string stage, Exception ex)
        {
            Write(stage, ex);
            try
            {
                MessageBox.Show(
                    "通话同传遇到一个问题（" + stage + "），已记录日志，不会损坏你的设置。\r\n\r\n" +
                    (ex != null ? ex.Message : "") + "\r\n\r\n日志位置：" + LogPath +
                    "\r\n把这个日志文件发回来就能定位修复。",
                    "通话同传", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            catch { }
        }
    }

    enum Mode { Off, Normal, Translate }

    enum FailureKind { None, CableMissing, CableDisabled, KeyMissing, EngineTier, NoMic, Other }

    // 模式切换纯逻辑（可单测）：点未选模式=切换到它，点当前模式=停止
    static class ModeLogic
    {
        public static Mode Next(Mode current, Mode clicked)
        {
            return current == clicked ? Mode.Off : clicked;
        }
        public static string ModeName(Mode m)
        {
            return m == Mode.Normal ? "正常模式" : (m == Mode.Translate ? "翻译模式" : "未启动");
        }
        public static string CurrentLine(Mode current, bool failed, string failReason)
        {
            if (failed) return "✗ 启动失败：" + failReason;
            if (current == Mode.Off) return "当前：未启动（点上面任一模式卡片开始）";
            return "当前：" + ModeName(current) + " · 运行中（再点一次该卡片停止）";
        }
        public static int RunSelfTest()
        {
            var cases = new[]
            {
                Tuple.Create(Mode.Off, Mode.Normal, Mode.Normal),
                Tuple.Create(Mode.Off, Mode.Translate, Mode.Translate),
                Tuple.Create(Mode.Normal, Mode.Normal, Mode.Off),
                Tuple.Create(Mode.Translate, Mode.Translate, Mode.Off),
                Tuple.Create(Mode.Normal, Mode.Translate, Mode.Translate),
                Tuple.Create(Mode.Translate, Mode.Normal, Mode.Normal),
            };
            bool ok = true;
            foreach (var c in cases)
            {
                var got = Next(c.Item1, c.Item2);
                bool pass = got == c.Item3;
                ok = ok && pass;
                Console.WriteLine("MODE-LOGIC " + c.Item1 + " click " + c.Item2 +
                    " -> " + got + " expect " + c.Item3 + (pass ? " PASS" : " FAIL"));
            }
            Console.WriteLine("MODE-LOGIC line-off: " + CurrentLine(Mode.Off, false, null));
            Console.WriteLine("MODE-LOGIC line-run: " + CurrentLine(Mode.Translate, false, null));
            Console.WriteLine("MODE-LOGIC line-fail: " + CurrentLine(Mode.Off, true, "未找到虚拟麦"));
            Console.WriteLine(ok ? "TEST-MODE-LOGIC PASS" : "TEST-MODE-LOGIC FAIL");
            return ok ? 0 : 1;
        }
    }

    // ---------------- 通话进程识别 ----------------
    static class CallApps
    {
        // 进程名 -> 显示名（客户端优先，其次浏览器网页版）
        static readonly string[][] Known =
        {
            new[] { "ms-teams", "Teams" },
            new[] { "Teams", "Teams" },
            new[] { "WhatsApp.Root", "WhatsApp" },
            new[] { "WhatsApp", "WhatsApp" },
            new[] { "Telegram", "Telegram" },
            new[] { "chrome", "Chrome 网页通话" },
            new[] { "msedge", "Edge 网页通话" },
        };

        public static bool Detect(out int pid, out string label)
        {
            pid = 0; label = "";
            foreach (var k in Known)
            {
                try
                {
                    var ps = Process.GetProcessesByName(k[0]);
                    if (ps.Length > 0)
                    {
                        // 主进程取工作集最大者（浏览器主进程树根近似）
                        Process best = ps[0];
                        foreach (var p in ps)
                        {
                            try { if (p.WorkingSet64 > best.WorkingSet64) best = p; } catch { }
                        }
                        pid = best.Id; label = k[1];
                        return true;
                    }
                }
                catch { }
            }
            return false;
        }
    }


    // ---------------- 虚拟麦占用判定（纯逻辑，可单测） ----------------
    enum VirtualMicState { Checking, Occupied, NotOccupied, SelectedInactive, Unknown }

    static class VirtualMicLogic
    {
        // 通话进程名（小写） -> 显示名
        static readonly Dictionary<string, string> CallProcs =
            new Dictionary<string, string>
            {
                { "chrome", "Chrome" }, { "msedge", "Edge" },
                { "ms-teams", "Teams" }, { "teams", "Teams" },
                { "whatsapp", "WhatsApp" }, { "whatsapp.root", "WhatsApp" },
                { "telegram", "Telegram" },
                { "msedgewebview2", "Teams" }, { "zoom", "Zoom" },
                { "skype", "Skype" }, { "discord", "Discord" },
                { "slack", "Slack" }, { "firefox", "Firefox" },
                { "brave", "Brave" }, { "opera", "Opera" },
                { "webex", "Webex" }, { "meet", "Meet" },
            };
        // 系统进程的会话不算占用（音频服务本身）
        static readonly HashSet<string> SystemProcs = new HashSet<string>
            { "audiodg", "svchost", "system", "registry" };

        // sessions=null 表示检测失败 -> Unknown，绝不猜。
        // 只有通话进程的 active 会话才算占用（英文真能送达）；
        // 通话进程只有 inactive 会话 = 已选但未采集（静音/未接通）。
        // 本软件自身与非通话进程的会话不算占用。
        public static VirtualMicState Evaluate(List<CaptureSessionInfo> sessions,
            int ownPid, out string occupantLabel)
        {
            occupantLabel = "";
            if (sessions == null) return VirtualMicState.Unknown;
            string inactiveLabel = null;
            foreach (var s in sessions)
            {
                if (s == null || s.Pid == ownPid) continue;
                // 实测核心：录音会话 GetProcessId 常返回 0（Idle/active），
                // 旧代码跳过 pid=0 导致通话软件已占用仍误报红。本软件自身
                // 不采集 CABLE Output，故其上任一 active 会话即真占用。
                string pname = (s.ProcessName ?? "").ToLowerInvariant();
                if (SystemProcs.Contains(pname)) continue;
                string label;
                bool isCall = CallProcs.TryGetValue(pname, out label);
                if (!isCall) label = (string.IsNullOrEmpty(s.ProcessName) ||
                    pname == "idle") ? "通话软件" : s.ProcessName;
                // 任一非自身进程正在 active 采集 CABLE Output = 虚拟麦真被占用，
                // 不再因进程名不在名单（浏览器子进程/新客户端）误报未占用。
                if (s.State == 1) { occupantLabel = label; return VirtualMicState.Occupied; }
                if (isCall && s.State == 0 && inactiveLabel == null) inactiveLabel = label;
            }
            if (inactiveLabel != null)
            {
                occupantLabel = inactiveLabel;
                return VirtualMicState.SelectedInactive;
            }
            return VirtualMicState.NotOccupied;
        }

        // 扬声器路线：优先无 Voicemeeter 路线（闲置虚拟端点如 CABLE In 16ch，
        // 原声只进抓声不漏出、不用多装软件）；有 Voicemeeter 也可选 AUX 路线。
        public static string RecommendedSpeaker(out bool noVoicemeeter)
        {
            noVoicemeeter = true;
            try
            {
                string aux = null;
                foreach (var e in AudioDevices.ListEndpoints(true))
                {
                    string n = e.Name ?? "";
                    if (n.IndexOf("CABLE In 16ch", StringComparison.OrdinalIgnoreCase) >= 0)
                        return n;
                    if (n.IndexOf("Voicemeeter AUX", StringComparison.OrdinalIgnoreCase) >= 0)
                        aux = n;
                }
                if (aux != null) { noVoicemeeter = false; return aux; }
            }
            catch { }
            return "CABLE In 16ch（无此端点时选 Voicemeeter AUX Input）";
        }

        public static bool HasVoicemeeter()
        {
            try
            {
                foreach (var e in AudioDevices.ListEndpoints(true))
                    if ((e.Name ?? "").IndexOf("Voicemeeter",
                        StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            catch { }
            return false;
        }
        public static int RecommendedRoute() { return HasVoicemeeter() ? 1 : 2; }
        public static int EffectiveRoute(AppSettings s)
        {
            return (s != null && (s.RouteMode == 1 || s.RouteMode == 2))
                ? s.RouteMode : RecommendedRoute();
        }
        public static string SpeakerForRoute(int route)
        {
            try
            {
                foreach (var e in AudioDevices.ListEndpoints(true))
                {
                    string n = e.Name ?? "";
                    if (route == 1 && n.IndexOf("Voicemeeter AUX",
                        StringComparison.OrdinalIgnoreCase) >= 0) return n;
                    if (route == 2 && n.IndexOf("CABLE In 16ch",
                        StringComparison.OrdinalIgnoreCase) >= 0) return n;
                }
            }
            catch { }
            return route == 1 ? "Voicemeeter AUX Input" : "CABLE In 16ch";
        }

        public static string StepsText()
        {
            int route = EffectiveRoute(SettingsStore.Load());
            bool noVm = route == 2; string spk = SpeakerForRoute(route);
            return "【模式" + (route == 1 ? "一" : "二") + "】网页版 WhatsApp：通话中点 ⋯/设置 → 麦克风选 CABLE Output、扬声器选 " + spk + "；" +
                   "Teams/WhatsApp/Telegram 客户端：设置 → 设备/音频 → 麦克风选 CABLE Output、扬声器选 " + spk + "。" +
                   "扬声器不要选耳机/外放（如 Realtek），否则原声直出叠声。" +
                   (noVm
                       ? "本机推荐无 Voicemeeter 路线：扬声器选闲置虚拟端点，原声只进翻译不漏出，不用装 Voicemeeter。"
                       : "选 AUX 后还须在 Voicemeeter 把 AUX/对方声音那路的 A1 关掉，否则原声经 Voicemeeter 直达扬声器漏出。") +
                   "选好后这里会自动变绿。";
        }

        public static string DescribeSessions(List<CaptureSessionInfo> sessions)
        {
            if (sessions == null) return "会话枚举失败";
            if (sessions.Count == 0) return "CABLE Output 上无任何录音会话";
            var parts = new List<string>();
            foreach (var s in sessions)
                parts.Add((s.ProcessName ?? "?") + "(pid " + s.Pid + ", " +
                    (s.State == 1 ? "active" : s.State == 0 ? "inactive" : "expired") + ")");
            return string.Join(", ", parts.ToArray());
        }

        public static string StateText(VirtualMicState st, string label, Mode mode)
        {
            switch (st)
            {
                case VirtualMicState.Occupied:
                    return "✓ 虚拟麦已被 " + label + " 占用，" +
                        (mode == Mode.Translate ? "英文可送达" : "你的声音可送达");
                case VirtualMicState.SelectedInactive:
                    return "⚠ " + label + " 已选 CABLE Output 但未在采集（可能已静音或未接通），取消静音/接通后应变绿";
                case VirtualMicState.NotOccupied:
                    return "⚠ " + (mode == Mode.Translate
                        ? "对方收不到英文：虚拟麦还没被通话软件占用，麦克风还没选 CABLE Output。"
                        : "对方听不到你：虚拟麦还没被通话软件占用，麦克风还没选 CABLE Output。") + StepsText();
                case VirtualMicState.Unknown:
                    return "⚠ 虚拟麦占用检测失败，无法确认对方能否收到；请确认通话软件麦克风已选 CABLE Output";
                default:
                    return "虚拟麦占用检测中…（确认通话软件麦克风是否已选 CABLE Output）";
            }
        }

        public static int RunSelfTest()
        {
            int own = 4242;
            var cases = new List<Tuple<string, List<CaptureSessionInfo>, VirtualMicState, string>>();
            cases.Add(Tuple.Create("chrome-active",
                new List<CaptureSessionInfo> { new CaptureSessionInfo { Pid = 100, ProcessName = "chrome", State = 1 } },
                VirtualMicState.Occupied, "Chrome"));
            cases.Add(Tuple.Create("empty",
                new List<CaptureSessionInfo>(),
                VirtualMicState.NotOccupied, ""));
            cases.Add(Tuple.Create("only-own",
                new List<CaptureSessionInfo> { new CaptureSessionInfo { Pid = own, ProcessName = "LiveCallTranslate", State = 1 } },
                VirtualMicState.NotOccupied, ""));
            cases.Add(Tuple.Create("non-call-active",
                new List<CaptureSessionInfo> { new CaptureSessionInfo { Pid = 200, ProcessName = "obs64", State = 1 } },
                VirtualMicState.Occupied, "obs64"));
            cases.Add(Tuple.Create("unknown-pid-active",
                new List<CaptureSessionInfo> { new CaptureSessionInfo { Pid = 201, ProcessName = null, State = 1 } },
                VirtualMicState.Occupied, "通话软件"));
            cases.Add(Tuple.Create("idle-pid0-active",
                new List<CaptureSessionInfo> { new CaptureSessionInfo { Pid = 0, ProcessName = "Idle", State = 1 } },
                VirtualMicState.Occupied, "通话软件"));
            cases.Add(Tuple.Create("idle-pid0-inactive",
                new List<CaptureSessionInfo> { new CaptureSessionInfo { Pid = 0, ProcessName = "Idle", State = 0 } },
                VirtualMicState.NotOccupied, ""));
            cases.Add(Tuple.Create("audiodg-only",
                new List<CaptureSessionInfo> { new CaptureSessionInfo { Pid = 202, ProcessName = "audiodg", State = 1 } },
                VirtualMicState.NotOccupied, ""));
            cases.Add(Tuple.Create("whatsapp-inactive",
                new List<CaptureSessionInfo> { new CaptureSessionInfo { Pid = 300, ProcessName = "WhatsApp.Root", State = 0 } },
                VirtualMicState.SelectedInactive, "WhatsApp"));
            cases.Add(Tuple.Create("teams-expired-only",
                new List<CaptureSessionInfo> { new CaptureSessionInfo { Pid = 400, ProcessName = "ms-teams", State = 2 } },
                VirtualMicState.NotOccupied, ""));
            cases.Add(Tuple.Create("null-failed", (List<CaptureSessionInfo>)null,
                VirtualMicState.Unknown, ""));
            cases.Add(Tuple.Create("inactive-plus-active",
                new List<CaptureSessionInfo> {
                    new CaptureSessionInfo { Pid = 500, ProcessName = "chrome", State = 0 },
                    new CaptureSessionInfo { Pid = 501, ProcessName = "Telegram", State = 1 } },
                VirtualMicState.Occupied, "Telegram"));
            bool ok = true;
            foreach (var c in cases)
            {
                string label;
                var got = Evaluate(c.Item2, own, out label);
                bool pass = got == c.Item3 && label == c.Item4;
                ok = ok && pass;
                Console.WriteLine("VMIC-LOGIC " + c.Item1 + " -> " + got + "/" + label +
                    " expect " + c.Item3 + "/" + c.Item4 + (pass ? " PASS" : " FAIL"));
            }
            // 字幕方向 + 自声门控逻辑一并自测
            ok = SubtitleLogic.RunSelfTest() && ok;
            ok = ZhConv.RunSelfTest() && ok;
            Console.WriteLine(ok ? "TEST-VMIC-LOGIC PASS" : "TEST-VMIC-LOGIC FAIL");
            return ok ? 0 : 1;
        }
    }

    // ---------------- 字幕方向（纯逻辑，可单测） ----------------
    // 字幕窗只显示一路：优先对方 B 路（上原文下中文）；B 路还没有内容时
    // 显示我方 A 路并带「我：」标记。A/B 绝不写同一行互相覆盖（v1.1.0
    // 截图字幕上下行语言对不上就是两路混写）。
    static class SubtitleLogic
    {
        public static void Display(string myOrig, string myTrans,
            string peerOrig, string peerTrans, out string orig, out string trans)
        {
            if (!string.IsNullOrEmpty(peerOrig) || !string.IsNullOrEmpty(peerTrans))
            { orig = peerOrig; trans = peerTrans; }
            else if (!string.IsNullOrEmpty(myOrig) || !string.IsNullOrEmpty(myTrans))
            { orig = "我：" + myOrig; trans = "→ " + myTrans; }
            else { orig = ""; trans = ""; }
        }

        // 排除自身抓声时，我方原声可能经 Voicemeeter 监听/外放回路混进
        // 系统抓声被 B 路当对方话翻译。我方麦克风刚活跃且抓声电平不高于
        // 麦克风电平量级时丢弃该帧；对方真说话（抓声明显高于麦克风）不丢。
        public static bool ShouldFeedPeer(bool excludeFallback, double peerRms,
            double micRms, bool micRecentlyActive)
        {
            if (!excludeFallback) return true;
            if (!micRecentlyActive) return true;
            if (micRms < 0.02) return true;
            return peerRms > micRms * 0.35;
        }

        public static bool RunSelfTest()
        {
            string o, tr; bool ok = true;
            Display("你好", "Hello", "", "", out o, out tr);
            ok = ok && o == "我：你好" && tr == "→ Hello";
            Display("你好", "Hello", "Yes", "是的", out o, out tr);
            ok = ok && o == "Yes" && tr == "是的";
            Display("", "", "", "", out o, out tr);
            ok = ok && o == "" && tr == "";
            ok = ok && ShouldFeedPeer(false, 0.01, 0.10, true);
            ok = ok && ShouldFeedPeer(true, 0.01, 0.10, false);
            ok = ok && !ShouldFeedPeer(true, 0.02, 0.10, true);
            ok = ok && ShouldFeedPeer(true, 0.05, 0.10, true); // 对方电平低于麦克风也须喂入(v1.2.2)
            ok = ok && ShouldFeedPeer(true, 0.20, 0.10, true);
            Console.WriteLine("SUBTITLE-LOGIC " + (ok ? "PASS" : "FAIL"));
            return ok;
        }
    }

    static class Langs
    {
        public static readonly string[][] All = {
            new[]{"zh","中文"}, new[]{"en","英语"}, new[]{"fr","法语"},
            new[]{"it","意大利语"}, new[]{"es","西班牙语"}, new[]{"de","德语"},
            new[]{"ja","日语"}, new[]{"ko","韩语"}, new[]{"ru","俄语"},
            new[]{"pt","葡萄牙语"}, new[]{"ar","阿拉伯语"}, new[]{"hi","印地语"},
            new[]{"vi","越南语"}, new[]{"th","泰语"},
        };
        // Live 目标语言码：中文必须 zh-CN（简体），裸 zh 会出繁体/混排
        public static string CodeForLive(string code)
        {
            return code == "zh" ? "zh-CN" : (code ?? "en");
        }
        public static string Name(string code)
        {
            if (code == "auto") return "自动检测";
            foreach (var l in All) if (l[0] == code) return l[1];
            return code ?? "";
        }
    }

    // 繁转简兜底：字幕进窗前统一转简体（系统 StrConv 全表转换）
    static class ZhConv
    {
        public static string ToSimplified(string s)
        {
            if (string.IsNullOrEmpty(s)) return s ?? "";
            bool cjk = false;
            foreach (char c in s) if (c >= 0x4E00 && c <= 0x9FFF) { cjk = true; break; }
            if (!cjk) return s;
            try
            {
                return Microsoft.VisualBasic.Strings.StrConv(s,
                    Microsoft.VisualBasic.VbStrConv.SimplifiedChinese, 0x0804);
            }
            catch { return s; }
        }
        public static bool RunSelfTest()
        {
            string got = ToSimplified("繁體中文學習這裡說話");
            bool ok = got == "繁体中文学习这里说话";
            Console.WriteLine("ZHCONV " + got + (ok ? " PASS" : " FAIL"));
            return ok;
        }
    }

    // 回声抑制（纯逻辑，可单测）：B 路中文播报经外放被麦拾回 A 路会形成
    // 中英反复循环。播报期间+300ms尾巴门控 A 路麦克风（真人高电平可打断）；
    // 文本与对方侧近期内容高度相似视为回声，不重复入字幕历史。
    static class EchoLogic
    {
        public const double BargeRms = 0.12;   // 明显高于外放回声的真人电平
        public const int TailMs = 300;
        public static bool ShouldGateMic(DateTime nowUtc, DateTime earPlayingUntilUtc,
            double micRms)
        {
            if (nowUtc >= earPlayingUntilUtc.AddMilliseconds(TailMs)) return false;
            return micRms < BargeRms;
        }
        public static string Normalize(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder();
            foreach (char c in s.ToLowerInvariant())
                if (char.IsLetterOrDigit(c)) sb.Append(c);
            return sb.ToString();
        }
        // frag 与近期对方侧文本互为子串（长度足够）= 回声碎片
        public static bool IsEchoFragment(string frag, string recentOpposite)
        {
            string f = Normalize(frag), r = Normalize(recentOpposite);
            if (f.Length < 6 || r.Length < 6) return false;
            return r.Contains(f) || f.Contains(r);
        }
        public static int RunSelfTest()
        {
            var now = DateTime.UtcNow;
            bool ok = true;
            ok &= ShouldGateMic(now, now.AddSeconds(2), 0.03);          // 播报中低电平门控
            ok &= !ShouldGateMic(now, now.AddSeconds(2), 0.20);         // 真人高电平打断
            ok &= ShouldGateMic(now, now.AddMilliseconds(-100), 0.03);  // 300ms尾巴内
            ok &= !ShouldGateMic(now, now.AddMilliseconds(-500), 0.03); // 尾巴外放行
            ok &= IsEchoFragment("设备下周二可以送到", "好的，设备下周二可以送到。");
            ok &= !IsEchoFragment("我想改到下周三", "好的，设备下周二可以送到。");
            // 合成回声循环：同一句中英交替喂入，门控+去重后不循环
            int admitted = 0;
            string recentB = "设备下周二可以送到";
            for (int i = 0; i < 10; i++)
            {
                bool gated = ShouldGateMic(now, now.AddSeconds(2), 0.03);
                bool echo = IsEchoFragment("设备下周二可以送到", recentB);
                if (!gated && !echo) admitted++;
            }
            ok &= admitted == 0;
            Console.WriteLine("ECHO-LOGIC admitted=" + admitted + (ok ? " PASS" : " FAIL"));
            return ok ? 0 : 1;
        }
    }

    // ---------------- 控制器：模式管线 ----------------
    class Controller : IDisposable
    {
        public Mode CurrentMode = Mode.Off;
        public FailureKind LastFailure = FailureKind.None;
        public string LastFailureReason = "";
        public string StatusText = "未启动";
        public string CaptureMethod = "—";
        public string EngineState = "—";
        public string StateA = "—", StateB = "—";
        public VirtualMicState VirtualMic = VirtualMicState.Checking;
        public string VirtualMicText = "";
        public string VirtualMicDiag = ""; // 最近一次会话枚举快照（自检定位用）
        public double MicLevel, PeerLevel;
        public long PeerFedFrames, PeerDroppedFrames;
        public int PeerTranscriptChars;
        public event Action<bool, string, string> Subtitle; // (isMine, origFrag, transFrag) 双向聊天式字幕
        public event Action<string> StatusChanged;

        AppSettings _s;
        CaptureStream _mic, _peer;
        RenderStream _cable, _ear;
        LiveSession _liveA, _liveB;
        System.Threading.Timer _watchdog;
        DateTime _peerStartedUtc;
        bool _peerFellBack;
        bool _forceExcludePeer; // v1.2.2: 降级后重启必须真走 EXCLUDE,不得再试全零 INCLUDE
        DateTime _lastAudioToCableUtc = DateTime.MinValue;
        string _myOrig = "", _myTrans = "", _peerOrig = "", _peerTrans = "";
        string _thinkBuf = "";
        DateTime _thinkLastUtc = DateTime.MinValue;
        bool _thinkBusy;
        public string ThinkState = "";
        VirtualMicState _vmicPending = VirtualMicState.Checking;
        int _vmicPendingCount;
        DateTime _micActiveUntilUtc = DateTime.MinValue;
        DateTime _earPlayingUntilUtc = DateTime.MinValue; // B路中文播报预计结束
        public long EchoGatedFrames;
        readonly object _lock = new object();

        public Controller(AppSettings s) { _s = s; }

        void SetStatus(string t)
        {
            StatusText = t;
            var h = StatusChanged; if (h != null) h(t);
        }

        string MicId()
        {
            if (!string.IsNullOrEmpty(_s.MicEndpointId) &&
                AudioDevices.FindById(_s.MicEndpointId) != null)
                return _s.MicEndpointId;
            // 自动推荐：非 CABLE 的录音端点优先（有线耳麦），其次默认
            foreach (var e in AudioDevices.ListEndpoints(false))
                if (e.Name.IndexOf("CABLE", StringComparison.OrdinalIgnoreCase) < 0)
                    return e.Id;
            var d = AudioDevices.DefaultEndpoint(false);
            return d != null ? d.Id : null;
        }

        string EarId()
        {
            if (!string.IsNullOrEmpty(_s.EarEndpointId) &&
                AudioDevices.FindById(_s.EarEndpointId) != null)
                return _s.EarEndpointId;
            foreach (var e in AudioDevices.ListEndpoints(true))
                if (e.Name.IndexOf("CABLE", StringComparison.OrdinalIgnoreCase) < 0)
                    return e.Id;
            var d = AudioDevices.DefaultEndpoint(true);
            return d != null ? d.Id : null;
        }

        // 返回 true=已进入目标状态；false=启动失败（LastFailure 说明断在哪）
        public bool SetMode(Mode mode)
        {
            lock (_lock)
            {
                StopAllLocked();
                _forceExcludePeer = false;
                LastFailure = FailureKind.None;
                LastFailureReason = "";
                CurrentMode = mode;
                if (mode == Mode.Off)
                {
                    SetStatus(ModeLogic.CurrentLine(Mode.Off, false, null));
                    EngineState = "—"; CaptureMethod = "—";
                    StateA = StateB = "—";
                    VirtualMic = VirtualMicState.Checking; VirtualMicText = "";
                    return true;
                }
                try
                {
                    StartLocked(mode);
                    return true;
                }
                catch (Exception ex)
                {
                    StopAllLocked();
                    LastFailureReason = Redact.Clean(ex.Message);
                    SetStatus(ModeLogic.CurrentLine(Mode.Off, true, LastFailureReason));
                    CurrentMode = Mode.Off;
                    return false;
                }
            }
        }

        Exception Fail(FailureKind kind, string msg)
        {
            LastFailure = kind;
            return new Exception(msg);
        }

        void StartLocked(Mode mode)
        {
            var cable = AudioDevices.FindCableInput();
            if (cable == null)
            {
                if (AudioDevices.FindCableAny(true) != null)
                    throw Fail(FailureKind.CableDisabled,
                        "虚拟麦 CABLE Input 存在但被禁用，点「一键修复」自动启用");
                throw Fail(FailureKind.CableMissing,
                    "未找到虚拟麦 CABLE Input（VB-CABLE 驱动未安装），点「一键修复」自动从官方下载安装");
            }
            _cable = RenderStream.ForEndpoint(cable.Id);
            _cable.Gain = CableGain(_s); // 静音不掐已排队英文
            _cable.Start();

            string earId = EarId();
            if (earId != null)
            {
                _ear = RenderStream.ForEndpoint(earId);
                _ear.Gain = EarGain(_s); // 关对方声音不掐已排队中文
                _ear.Start();
            }

            // 对方声音：按进程抓取 INCLUDE，失败/全零降级 EXCLUDE
            StartPeerCaptureLocked();

            string micId = MicId();
            if (micId == null) throw Fail(FailureKind.NoMic, "未找到可用麦克风，请插好耳麦后点「一键修复」复查");
            _mic = CaptureStream.ForEndpoint(micId);

            VirtualMic = VirtualMicState.Checking;
            VirtualMicText = VirtualMicLogic.StateText(VirtualMic, "", mode);
            _vmicPending = VirtualMicState.Checking; _vmicPendingCount = 0;
            if (mode == Mode.Normal)
            {
                EngineState = "直通（无引擎）";
                StateA = StateB = "直通";
                _mic.Frames += frames =>
                {
                    MicLevel = Rms(frames);
                    if (MicLevel > 0.02) _micActiveUntilUtc = DateTime.UtcNow.AddMilliseconds(400);
                    if (_s.MyVoiceOn && _cable != null) _cable.Write(frames);
                };
                if (_peer != null)
                    _peer.Frames += frames =>
                    {
                        PeerLevel = Rms(frames);
                        if (_s.PeerVoiceOn && _ear != null) _ear.Write(frames);
                    };
                _mic.Start();
                SetStatus(ModeLogic.CurrentLine(Mode.Normal, false, null) + "｜原声直通中");
            }
            else
            {
                if (_s.EngineTier != "GeminiLive")
                    throw Fail(FailureKind.EngineTier, "当前档位「" + _s.EngineTier + "」尚未实现，点「一键修复」自动切回 Gemini Live");
                string key = SettingsStore.GetApiKey(_s);
                if (string.IsNullOrEmpty(key))
                    throw Fail(FailureKind.KeyMissing, "未填谷歌 API Key，请在设置里填入（本机加密保存）");
                StateA = "连接中"; StateB = "连接中";
                ComposeEngineState();
                bool vertex = _s.KeyType == "Vertex";
                string peerTarget = _s.PeerLang == "auto" ? "en" : _s.PeerLang;
                _liveA = new LiveSession(key, Langs.CodeForLive(peerTarget), vertex);
                _liveB = new LiveSession(key, Langs.CodeForLive(_s.MyLang), vertex);
                WireLive(_liveA, true);
                WireLive(_liveB, false);
                _liveA.Start(); _liveB.Start();

                _mic.Frames += frames =>
                {
                    MicLevel = Rms(frames);
                    if (MicLevel > 0.02) _micActiveUntilUtc = DateTime.UtcNow.AddMilliseconds(400);
                    if (_s.MyVoiceOn && _liveA != null)
                    {
                        if (EchoLogic.ShouldGateMic(DateTime.UtcNow,
                                _earPlayingUntilUtc, MicLevel))
                        {
                            EchoGatedFrames += frames.Length;
                            _liveA.SendAudio48k(new float[frames.Length]); // 静音保活
                        }
                        else _liveA.SendAudio48k(frames);
                    }
                };
                if (_peer != null)
                    _peer.Frames += frames =>
                    {
                        PeerLevel = Rms(frames);
                        bool feed = SubtitleLogic.ShouldFeedPeer(_peerFellBack,
                            PeerLevel, MicLevel, DateTime.UtcNow < _micActiveUntilUtc);
                        if (feed) { PeerFedFrames += frames.Length; if (_liveB != null) _liveB.SendAudio48k(frames); }
                        else PeerDroppedFrames += frames.Length;
                    };
                _mic.Start();
                SetStatus(ModeLogic.CurrentLine(Mode.Translate, false, null) + "｜" + Langs.Name(_s.MyLang) + "→" + Langs.Name(_s.PeerLang) + "发过去，对方→" + Langs.Name(_s.MyLang) + "字幕+语音");
            }

            // 看门狗：直通与AI解耦，流死了自动重建，AI挂了正常模式不断声
            _watchdog = new System.Threading.Timer(_ => WatchdogTick(), null, 1000, 2000);
        }

        void WireLive(LiveSession s, bool isA)
        {
            s.Status += st =>
            {
                string zh = st == "ready" ? "ready" :
                    st == "connecting" ? "连接中" :
                    st == "reconnecting" ? "重连中" :
                    st == "closed" ? "已关闭" : st;
                if (isA) StateA = zh; else StateB = zh;
                ComposeEngineState();
                var h = StatusChanged; if (h != null) h(StatusText);
            };
            s.Error += (stage, msg) =>
            {
                string err = "失败[" + stage + "] " + Redact.Clean(msg);
                if (isA) StateA = err; else StateB = err;
                if (stage == "quota" && !isA)
                {
                    // 降级状态机雏形：限流先保A路，B路停并明示
                    try { _liveB.Stop(); } catch { }
                    StateB = "限流暂停（保A路，字幕不可用）";
                }
                ComposeEngineState();
                var h = StatusChanged; if (h != null) h(StatusText);
            };
            s.InputTranscript += t =>
            {
                if (isA && _s.ThinkMode)
                {
                    _thinkBuf += t;
                    _thinkLastUtc = DateTime.UtcNow;
                }
                if (isA) _myOrig = TrimLine(_myOrig + t);
                else { _peerOrig = TrimLine(_peerOrig + t); PeerTranscriptChars += t.Length; }
                // 自身 TTS 文本不回译入字幕：与对方侧近期译文相似=回声碎片
                if (EchoLogic.IsEchoFragment(t, isA ? _peerTrans : _myTrans)) return;
                var h = Subtitle; if (h != null) h(isA, ZhConv.ToSimplified(t), "");
            };
            s.OutputTranscript += t =>
            {
                if (isA && _s.ThinkMode) return; // 思考路不显示直译
                if (isA) _myTrans = TrimLine(_myTrans + t);
                else _peerTrans = TrimLine(_peerTrans + t);
                var h = Subtitle; if (h != null) h(isA, "", ZhConv.ToSimplified(t));
            };
            s.Audio24k += audio =>
            {
                float[] a48 = AudioUtil.Resample(audio, 24000, 48000);
                a48 = AudioUtil.NormalizeLoudness(a48, 0.89); // -1dBFS限幅
                if (isA)
                {
                    if (_s.ThinkMode) return; // 思考路抑制直译音频，只播助手回答
                    // 句首舒适噪声防通话软件降噪吞首字
                    if ((DateTime.UtcNow - _lastAudioToCableUtc).TotalSeconds > 1.0)
                    {
                        var noise = AudioUtil.ComfortNoise(60, 48000);
                        var merged = new float[noise.Length + a48.Length];
                        Array.Copy(noise, merged, noise.Length);
                        Array.Copy(a48, 0, merged, noise.Length, a48.Length);
                        a48 = merged;
                    }
                    _lastAudioToCableUtc = DateTime.UtcNow;
                    if (_cable != null) _cable.Write(a48);
                }
                else
                {
                    if (_s.PeerVoiceOn && _ear != null)
                    {
                        _ear.Write(a48);
                        var startAt = _earPlayingUntilUtc > DateTime.UtcNow
                            ? _earPlayingUntilUtc : DateTime.UtcNow;
                        _earPlayingUntilUtc = startAt.AddSeconds(a48.Length / 48000.0);
                    }
                }
            };
        }

        static string TrimLine(string s)
        {
            if (s.Length > 500) s = s.Substring(s.Length - 500);
            return s;
        }
        void ComposeEngineState()
        {
            string lat = "";
            if (_liveA != null && _liveA.LastFirstAudioMs > 0)
                lat += " · A首音" + _liveA.LastFirstAudioMs.ToString("F0") + "ms";
            if (_liveB != null && _liveB.LastFirstAudioMs > 0)
                lat += " · B首音" + _liveB.LastFirstAudioMs.ToString("F0") + "ms";
            EngineState = (_s.ThinkMode ? "【思考模式开】" : "") +
                (_s.KeyType == "Vertex" ? "Vertex Live" : "Gemini Live") +
                " A(我→" + Langs.Name(_s.PeerLang) + ") " + StateA +
                " · B(对方→" + Langs.Name(_s.MyLang) + ") " + StateB + lat;
        }

        void StartPeerCaptureLocked()
        {
            int pid; string label;
            _peerFellBack = false;
            if (!_forceExcludePeer && CallApps.Detect(out pid, out label))
            {
                try
                {
                    _peer = CaptureStream.ForProcess(pid, false);
                    _peer.Start();
                    CaptureMethod = label + " 按进程抓取";
                    _peerStartedUtc = DateTime.UtcNow;
                    return;
                }
                catch { _peer = null; }
            }
            // 降级：排除自身进程树（天然排掉自己播的中文）
            _peer = CaptureStream.ForProcess(Process.GetCurrentProcess().Id, true);
            _peer.Start();
            CaptureMethod = _forceExcludePeer ? "降级抓取（排除自身，原抓法全零）" : "降级抓取（排除自身）";
            _peerFellBack = true;
            _peerFellBack = true;
            _peerStartedUtc = DateTime.UtcNow;
        }

        // 虚拟麦占用检测：每 2 秒查 CABLE Output 的录音会话，
        // 连续两次同结论才翻转状态（防抖，不误报）。
        void CheckVirtualMicLocked()
        {
            var cableOut = AudioDevices.FindCableOutput();
            List<CaptureSessionInfo> sessions = cableOut == null
                ? null : AudioDevices.ListCaptureSessions(cableOut.Id);
            VirtualMicDiag = VirtualMicLogic.DescribeSessions(sessions);
            string label;
            var now = VirtualMicLogic.Evaluate(sessions,
                Process.GetCurrentProcess().Id, out label);
            if (now == _vmicPending) _vmicPendingCount++;
            else { _vmicPending = now; _vmicPendingCount = 1; }
            // 非对称防抖：占用 1 次即变绿（不误报红），未占用连续 3 次才报红
            int need = now == VirtualMicState.Occupied ? 1 : 3;
            if (_vmicPendingCount >= need && now != VirtualMic)
            {
                VirtualMic = now;
                VirtualMicText = VirtualMicLogic.StateText(now, label, CurrentMode);
                var h = StatusChanged; if (h != null) h(StatusText);
            }
            else if (VirtualMic != VirtualMicState.Checking &&
                     _vmicPendingCount >= need)
            {
                // 占用者变化（如 Chrome->Teams）时刷新文案
                string text = VirtualMicLogic.StateText(VirtualMic, label, CurrentMode);
                if (text != VirtualMicText)
                {
                    VirtualMicText = text;
                    var h = StatusChanged; if (h != null) h(StatusText);
                }
            }
        }

        void ThinkTickLocked()
        {
            if (!_s.ThinkMode || CurrentMode != Mode.Translate || _thinkBusy) return;
            string q = _thinkBuf.Trim();
            if (q.Length < 2) return;
            bool ended = q.EndsWith("。") || q.EndsWith("？") || q.EndsWith("！") ||
                         q.EndsWith("?") || q.EndsWith("!");
            if (!ended && (DateTime.UtcNow - _thinkLastUtc).TotalSeconds < 1.2) return;
            _thinkBuf = "";
            _thinkBusy = true;
            ThinkState = "思考中…";
            var h0 = StatusChanged; if (h0 != null) h0(StatusText);
            string key = SettingsStore.GetApiKey(_s);
            bool vertex = _s.KeyType == "Vertex";
            string peerName = Langs.Name(_s.PeerLang == "auto" ? "en" : _s.PeerLang);
            string myName = Langs.Name(_s.MyLang);
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                var r = AssistantClient.Ask(key, vertex, q, peerName, myName);
                lock (_lock)
                {
                    _thinkBusy = false;
                    if (!string.IsNullOrEmpty(r.Error) || r.Audio48k == null)
                    {
                        ThinkState = "思考失败：" + r.Error;
                        var hs = Subtitle;
                        if (hs != null) hs(true, "【助手】" + q, "思考失败：" + r.Error);
                    }
                    else
                    {
                        ThinkState = "助手已回答";
                        var hs = Subtitle;
                        if (hs != null) hs(true, "【助手】" + q, ZhConv.ToSimplified(r.Text));
                        if (_cable != null)
                            _cable.Write(AudioUtil.NormalizeLoudness(r.Audio48k, 0.89));
                    }
                    var h = StatusChanged; if (h != null) h(StatusText);
                }
            });
        }

        void WatchdogTick()
        {
            lock (_lock)
            {
                if (CurrentMode == Mode.Off) return;
                try { CheckVirtualMicLocked(); } catch { }
                try { if (CurrentMode == Mode.Translate) ComposeEngineState(); } catch { }
                try { ThinkTickLocked(); } catch { }
                try
                {
                    // INCLUDE 全零检测：8秒样本全零则降级 EXCLUDE 并明示
                    if (!_peerFellBack && _peer != null &&
                        (DateTime.UtcNow - _peerStartedUtc).TotalSeconds > 8 &&
                        _peer.TotalFrames > 48000 * 4 && _peer.NonZeroRatio < 0.0001)
                    {
                        // v1.2.2 根因修复: 旧代码重启模式时 StartPeerCaptureLocked
                        // 又重新走 INCLUDE(全零)却标注降级,B路永远无声。
                        // 必须置 _forceExcludePeer 后重启,真走 EXCLUDE。
                        var m = CurrentMode;
                        StopAllLocked();
                        _forceExcludePeer = true;
                        CurrentMode = m;
                        StartLocked(m);
                        SetStatus(StatusText + "｜抓声已降级");
                        return;
                    }
                    if (_mic != null && !_mic.IsRunning)
                        SetStatus("麦克风流中断，正在恢复…");
                }
                catch { }
            }
        }

        static double Rms(float[] f)
        {
            if (f == null || f.Length == 0) return 0;
            double s = 0; foreach (var v in f) s += v * v;
            return Math.Sqrt(s / f.Length);
        }

        void StopAllLocked()
        {
            if (_watchdog != null) { _watchdog.Dispose(); _watchdog = null; }
            foreach (var d in new IDisposable[] { _mic, _peer, _cable, _ear, _liveA, _liveB })
            {
                try { if (d != null) d.Dispose(); } catch { }
            }
            _mic = _peer = null; _cable = _ear = null; _liveA = _liveB = null;
            MicLevel = PeerLevel = 0;
        }

        // 静音语义：开关只停采集/新喂入，增益永不归零，
        // 已排队/正在播放的合成音必须播完送达（用户真测：关麦掐断翻译）。
        public static double CableGain(AppSettings s) { return s.MyVoiceVol / 100.0; }
        public static double EarGain(AppSettings s) { return s.PeerVoiceVol / 100.0; }
        public string MuteHint
        {
            get
            {
                if (CurrentMode == Mode.Translate && !_s.MyVoiceOn)
                    return "已静音，正在播完上一句（不采集新语音，已排队英文会送达）。不要在 WhatsApp 里静音，会掐断虚拟麦发送；静音用本软件开关。";
                if (CurrentMode != Mode.Off && !_s.MyVoiceOn)
                    return "已静音（不采集新语音，已排队声音会播完）。不要在通话软件里静音，静音用本软件开关。";
                return "";
            }
        }
        public void ApplyVolumes()
        {
            if (_cable != null) _cable.Gain = CableGain(_s);
            if (_ear != null) _ear.Gain = EarGain(_s);
            var h = StatusChanged; if (h != null) h(StatusText);
        }

        public void Dispose() { lock (_lock) StopAllLocked(); }
    }

    // ---------------- 自检（读回验证，不假报） ----------------
    static class SelfTest
    {
        public static string Run(AppSettings s, Controller ctl)
        {
            var sb = new StringBuilder();
            sb.Append(HealthCheck.Run(s).ToText());
            sb.AppendLine("播放端点: " + Names(AudioDevices.ListEndpoints(true)));
            sb.AppendLine("录音端点: " + Names(AudioDevices.ListEndpoints(false)));
            if (ctl != null)
            {
                sb.AppendLine("当前模式: " + ModeLogic.ModeName(ctl.CurrentMode));
                sb.AppendLine("状态: " + ctl.StatusText);
                sb.AppendLine("抓声方式: " + ctl.CaptureMethod);
                sb.AppendLine("引擎状态: " + ctl.EngineState);
                sb.AppendLine("回声门控帧: " + ctl.EchoGatedFrames);
                sb.AppendLine("B路喂入帧: " + ctl.PeerFedFrames + " 门控丢弃帧: " + ctl.PeerDroppedFrames + " B路原文字符: " + ctl.PeerTranscriptChars);
                sb.AppendLine("虚拟麦占用: " + (ctl.CurrentMode == Mode.Off
                    ? "未启动模式，不检测" : ctl.VirtualMicText));
                sb.AppendLine("虚拟麦会话明细: " + ctl.VirtualMicDiag);
            }
            try
            {
                var co = AudioDevices.FindCableOutput();
                sb.AppendLine("虚拟麦会话明细(即时): " + VirtualMicLogic.DescribeSessions(
                    co == null ? null : AudioDevices.ListCaptureSessions(co.Id)));
            } catch { }
            sb.AppendLine("提示: Teams 噪声抑制建议调低/关；通话时关其他出声标签页防混音；戴耳机防回音。");
            int route = VirtualMicLogic.EffectiveRoute(s);
            bool noVm = route == 2; string spk = VirtualMicLogic.SpeakerForRoute(route);
            sb.AppendLine("路线模式" + (route == 1 ? "一（有 Voicemeeter）" : "二（无 Voicemeeter）") +
                (s.RouteMode == 0 ? "，自动推荐" : "，手动选择") + "。");
            sb.AppendLine("通话软件设置（只选一次）：麦克风 = CABLE Output；扬声器 = " + spk + "。");
            sb.AppendLine("扬声器不要选耳机/外放（如 Realtek Speaker），否则对方英文原声直出、与中文播报叠声。");
            sb.AppendLine(noVm
                ? "推荐无 Voicemeeter 路线：扬声器选闲置虚拟端点（如 CABLE In 16ch），原声只进抓声/翻译不漏出，不用装 Voicemeeter。"
                : "本机走 Voicemeeter AUX 路线：须在 Voicemeeter 把 AUX/对方声音那路的 A1 关掉，否则原声直达扬声器漏出；也可改选 CABLE In 16ch 走无 Voicemeeter 路线。");
            return sb.ToString();
        }
        static string Names(List<EndpointInfo> list)
        {
            if (list.Count == 0) return "无";
            var names = new List<string>();
            foreach (var e in list) names.Add(e.Name);
            return string.Join(" / ", names.ToArray());
        }
        public static int RunConsole()
        {
            var s = SettingsStore.Load();
            Console.WriteLine(Redact.Clean(Run(s, null)));
            return AudioDevices.FindCableInput() != null ? 0 : 2;
        }
    }

    // ---------------- 合成信号验收（命令行，不进日常界面） ----------------
    static class Acceptance
    {
        // 正常模式直通：合成脉冲 -> RenderStream(CABLE Input) -> CaptureStream(CABLE Output)
        // 测端到端延迟；同时验证 Controller 正常模式可启动（无麦时如实报错）。
        public static int TestNormal()
        {
            var cableIn = AudioDevices.FindCableInput();
            var cableOut = AudioDevices.FindCableOutput();
            if (cableIn == null || cableOut == null)
            {
                Console.WriteLine("TEST-NORMAL FAIL: CABLE 端点缺失");
                return 2;
            }
            var render = RenderStream.ForEndpoint(cableIn.Id);
            var capture = CaptureStream.ForEndpoint(cableOut.Id);
            var sw = Stopwatch.StartNew();
            double firstLoudMs = -1; double peak = 0; long frames = 0;
            bool armed = false;
            capture.Frames += f =>
            {
                if (!armed) return;
                frames += f.Length;
                // 突发在流内 1000ms 处；此前的大声是 VB-CABLE 残留旧音频，不计
                if (sw.Elapsed.TotalMilliseconds < 900) return;
                foreach (var v in f)
                {
                    if (Math.Abs(v) > peak) peak = Math.Abs(v);
                    if (firstLoudMs < 0 && Math.Abs(v) > 0.05)
                        firstLoudMs = sw.Elapsed.TotalMilliseconds;
                }
            };
            render.Start(); capture.Start();
            // 排空 VB-CABLE 内部旧音频回放（原型已知现象），再开始计时
            render.Write(new float[48000 * 2]);
            Thread.Sleep(2500);
            firstLoudMs = -1; peak = 0; frames = 0;
            sw.Restart();
            armed = true;
            // 1 秒静音后 440Hz/0.3 突发 0.5 秒
            var silence = new float[48000];
            render.Write(silence);
            var burst = new float[24000];
            for (int i = 0; i < burst.Length; i++)
                burst[i] = (float)(0.3 * Math.Sin(2 * Math.PI * 440 * i / 48000.0));
            double burstStartMs = 1000.0;
            render.Write(burst);
            Thread.Sleep(2500);
            render.Dispose(); capture.Dispose();
            double latency = firstLoudMs < 0 ? -1 : firstLoudMs - burstStartMs;
            Console.WriteLine("TEST-NORMAL frames=" + frames + " peak=" + peak.ToString("F4") +
                " firstLoudMs=" + firstLoudMs.ToString("F1") +
                " latencyMs=" + latency.ToString("F1"));
            bool ok = peak > 0.1 && latency >= 0 && latency < 500;
            Console.WriteLine(ok ? "TEST-NORMAL PASS" : "TEST-NORMAL FAIL");
            return ok ? 0 : 1;
        }

        public static int TestUpdaterLogic()
        {
            bool cmp = Updater.CompareVersion("1.2.0", "1.1.0") > 0 &&
                       Updater.CompareVersion("v1.2.2", "1.2.0") > 0 &&
                       Updater.CompareVersion("v1.2.2", "1.2.2") == 0 &&
                       Updater.CompareVersion("1.2.0", "1.10.0") < 0;
            byte[] data = System.Text.Encoding.UTF8.GetBytes("hello-update");
            string good = Updater.Sha256Hex(data);
            bool verify = Updater.VerifySha256(data, good + "  LiveCallTranslate.exe") &&
                          !Updater.VerifySha256(data, new string('0', 64)) &&
                          !Updater.VerifySha256(data, "");
            Console.WriteLine("UPDATER-LOGIC compare=" + cmp + " verify=" + verify +
                " (校验失败不替换由 DownloadAndApply 先校验后替换保证)");
            bool ok = cmp && verify;
            Console.WriteLine(ok ? "TEST-UPDATER-LOGIC PASS" : "TEST-UPDATER-LOGIC FAIL");
            return ok ? 0 : 1;
        }

        // 思考路验收：--test-assistant --key-file key.tmp [--vertex] "问题"
        public static int TestAssistant(string[] args)
        {
            string keyFile = null; bool vertex = false; string q = "查一下今天天气，告诉对方";
            for (int i = 1; i < args.Length; i++)
            {
                if (args[i] == "--key-file" && i + 1 < args.Length) keyFile = args[++i];
                else if (args[i] == "--vertex") vertex = true;
                else q = args[i];
            }
            string key = File.ReadAllText(keyFile).Trim();
            try { File.Delete(keyFile); } catch { }
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var r = AssistantClient.Ask(key, vertex, q, "英语", "中文");
            sw.Stop();
            Console.WriteLine("ASSISTANT q=" + q);
            Console.WriteLine("ASSISTANT answer=" + r.Text);
            Console.WriteLine("ASSISTANT audioSec=" +
                (r.Audio48k != null ? (r.Audio48k.Length / 48000.0).ToString("F2") : "0") +
                " elapsedMs=" + sw.ElapsedMilliseconds + " err=" + r.Error);
            bool ok = r.Text.Length > 0 && r.Audio48k != null && r.Audio48k.Length > 24000;
            Console.WriteLine(ok ? "TEST-ASSISTANT PASS" : "TEST-ASSISTANT FAIL");
            return ok ? 0 : 1;
        }

        // 静音不掐断验收：播放中关开关，队列必须播完（增益不归零）
        public static int TestMuteLogic()
        {
            var s = new AppSettings { MyVoiceOn = false, PeerVoiceOn = false,
                MyVoiceVol = 80, PeerVoiceVol = 75 };
            bool gainOk = Controller.CableGain(s) == 0.8 &&
                          Controller.EarGain(s) == 0.75;
            Console.WriteLine("MUTE-LOGIC gain cable=" + Controller.CableGain(s) +
                " ear=" + Controller.EarGain(s) + (gainOk ? " PASS" : " FAIL"));
            var cableIn = AudioDevices.FindCableInput();
            if (cableIn == null) { Console.WriteLine("TEST-MUTE-LOGIC FAIL: 无 CABLE"); return 2; }
            var render = RenderStream.ForEndpoint(cableIn.Id);
            render.Gain = Controller.CableGain(s); // 已静音状态下增益仍为音量值
            render.Start();
            var tone = new float[48000]; // 1 秒
            for (int i = 0; i < tone.Length; i++)
                tone[i] = (float)(0.3 * Math.Sin(2 * Math.PI * 440 * i / 48000.0));
            render.Write(tone);
            int queued0 = render.QueuedMs;
            // 模拟播放中关开关：ApplyVolumes 等效动作（增益不变）
            render.Gain = Controller.CableGain(s);
            for (int i = 0; i < 30 && render.QueuedMs > 50; i++) Thread.Sleep(100);
            int queued1 = render.QueuedMs;
            render.Dispose();
            bool drainOk = queued0 > 500 && queued1 <= 50;
            Console.WriteLine("MUTE-LOGIC queue " + queued0 + "ms -> " + queued1 +
                "ms" + (drainOk ? " PASS" : " FAIL"));
            bool ok = gainOk && drainOk;
            Console.WriteLine(ok ? "TEST-MUTE-LOGIC PASS" : "TEST-MUTE-LOGIC FAIL");
            return ok ? 0 : 1;
        }

        // 翻译验收：--test-translate <zh.wav> <en.wav> --key-stdin
        // Key 经 stdin 第一行传入（不进命令行/日志/文件）；wav 为 PCM16 单声道任意采样率。
        // A路: zh.wav -> Live(en) -> 字幕事件 + 英文音频渲染到 CABLE 并从 CABLE Output 验收到
        // B路: en.wav -> Live(zh) -> 字幕事件 + 中文音频统计
        public static int TestTranslate(string[] args)
        {
            if (args.Length < 3)
            {
                Console.WriteLine("usage: --test-translate <zh.wav> <en.wav> --key-stdin");
                return 2;
            }
            // 验收看门狗：超时强制退出并报断点，绝不无限挂起
            var watchdog = new Thread(() =>
            {
                Thread.Sleep(150000);
                Console.WriteLine("TEST-TRANSLATE TIMEOUT watchdog");
                Console.Out.Flush();
                Environment.Exit(3);
            }) { IsBackground = true };
            watchdog.Start();
            Console.WriteLine("stage: reading key"); Console.Out.Flush();
            string key = null;
            for (int i = 0; i + 1 < args.Length; i++)
                if (args[i] == "--key-file")
                {
                    // 验收用：读后立即删除，Key 不落日志
                    try { key = File.ReadAllText(args[i + 1]).Trim(); } catch { }
                    try { File.Delete(args[i + 1]); } catch { }
                }
            foreach (var a in args)
                if (a == "--key-stdin")
                {
                    // 标准输入流逐字节读第一行（StreamReader 缓冲在管道下会挂起）
                    var stdin = Console.OpenStandardInput();
                    var bytes = new List<byte>();
                    int b;
                    while ((b = stdin.ReadByte()) >= 0 && b != '\n')
                        if (b != '\r') bytes.Add((byte)b);
                    key = Encoding.UTF8.GetString(bytes.ToArray()).Trim();
                }
            Console.WriteLine("stage: key " + (string.IsNullOrWhiteSpace(key) ? "missing" : "received")); Console.Out.Flush();
            if (string.IsNullOrWhiteSpace(key))
            {
                // 退回设置里已保存的 Key
                key = SettingsStore.GetApiKey(SettingsStore.Load());
            }
            if (string.IsNullOrWhiteSpace(key))
            {
                Console.WriteLine("TEST-TRANSLATE FAIL: 无可用 Key（断在引擎鉴权段）");
                return 2;
            }
            key = key.Trim();
            float[] zh = ReadWavMono48k(args[1]);
            float[] en = ReadWavMono48k(args[2]);
            if (zh == null || en == null)
            {
                Console.WriteLine("TEST-TRANSLATE FAIL: wav 读取失败");
                return 2;
            }
            bool vertex = Array.IndexOf(args, "--vertex") >= 0;
            bool okA = RunLivePath("A zh->en", key, "en", zh, true, vertex);
            bool okB = RunLivePath("B en->zh", key, "zh", en, false, vertex);
            Console.WriteLine(okA && okB ? "TEST-TRANSLATE PASS" : "TEST-TRANSLATE FAIL");
            return okA && okB ? 0 : 1;
        }

        static bool RunLivePath(string label, string key, string target, float[] input48k, bool renderToCable, bool vertex = false)
        {
            var live = new LiveSession(key, target, vertex);
            var inTx = new StringBuilder(); var outTx = new StringBuilder();
            long audioSamples = 0; double audioPeak = 0;
            string error = null;
            var sw = Stopwatch.StartNew();
            double firstAudioMs = -1, firstTxMs = -1;
            RenderStream cable = null; CaptureStream cableCap = null;
            double cablePeak = 0;
            if (renderToCable)
            {
                var ci = AudioDevices.FindCableInput();
                var co = AudioDevices.FindCableOutput();
                if (ci != null) { cable = RenderStream.ForEndpoint(ci.Id); cable.Start(); }
                if (co != null)
                {
                    cableCap = CaptureStream.ForEndpoint(co.Id);
                    cableCap.Frames += f =>
                    {
                        foreach (var v in f)
                            if (Math.Abs(v) > cablePeak) cablePeak = Math.Abs(v);
                    };
                    cableCap.Start();
                }
            }
            live.InputTranscript += t =>
            {
                if (firstTxMs < 0) firstTxMs = sw.Elapsed.TotalMilliseconds;
                lock (inTx) inTx.Append(t);
            };
            live.OutputTranscript += t => { lock (outTx) outTx.Append(t); };
            live.Audio24k += a =>
            {
                if (firstAudioMs < 0) firstAudioMs = sw.Elapsed.TotalMilliseconds;
                audioSamples += a.Length;
                foreach (var v in a) if (Math.Abs(v) > audioPeak) audioPeak = Math.Abs(v);
                if (cable != null)
                    cable.Write(AudioUtil.NormalizeLoudness(
                        AudioUtil.Resample(a, 24000, 48000), 0.89));
            };
            live.Error += (stage, msg) => { error = stage + ": " + Redact.Clean(msg); Console.WriteLine(label + " error " + error); Console.Out.Flush(); };
            live.Status += st => { Console.WriteLine(label + " status " + st); Console.Out.Flush(); };
            Console.WriteLine(label + " stage: live start"); Console.Out.Flush();
            live.Start();
            // 等就绪（最多40秒，含重连）
            for (int i = 0; i < 400 && !live.IsReady && error == null; i++) Thread.Sleep(100);
            if (!live.IsReady)
            {
                Console.WriteLine(label + " FAIL: Live 未就绪 error=" + error);
                live.Dispose();
                if (cable != null) cable.Dispose();
                if (cableCap != null) cableCap.Dispose();
                return false;
            }
            Console.WriteLine(label + " stage: ready, feeding audio"); Console.Out.Flush();
            sw.Restart();
            // 实时节奏喂入（100ms 包）
            for (int off = 0; off < input48k.Length; off += 960)
            {
                int n = Math.Min(960, input48k.Length - off);
                var chunk = new float[n];
                Array.Copy(input48k, off, chunk, 0, n);
                live.SendAudio48k(chunk);
                // 按墙钟节拍喂入（Sleep 粒度粗会把延迟测虚高）
                double dueMs = (off + n) * 1000.0 / 48000.0;
                int wait = (int)(dueMs - sw.Elapsed.TotalMilliseconds);
                if (wait > 1) Thread.Sleep(wait);
            }
            double speechEndMs = sw.Elapsed.TotalMilliseconds;
            // 等译音收尾（最多15秒，静音流由会话内部保活）
            for (int i = 0; i < 150; i++)
            {
                Thread.Sleep(100);
                if (audioSamples > 24000 && sw.Elapsed.TotalMilliseconds - speechEndMs > 4000)
                    break;
            }
            Thread.Sleep(800); // 让虚拟线尾音被采到
            Console.WriteLine(label + " firstTxMs=" + firstTxMs.ToString("F0") +
                " firstAudioMs=" + firstAudioMs.ToString("F0") +
                " audioSec=" + (audioSamples / 24000.0).ToString("F2") +
                " audioBytesRaw=" + live.AudioBytesReceived +
                " audioPeak=" + audioPeak.ToString("F3") +
                " cablePeak=" + cablePeak.ToString("F3") +
                " error=" + (error ?? "none"));
            Console.WriteLine(label + " inputTranscript=" + inTx.ToString());
            Console.WriteLine(label + " outputTranscript=" + outTx.ToString());
            live.Dispose();
            if (cable != null) cable.Dispose();
            if (cableCap != null) cableCap.Dispose();
            bool ok = audioSamples > 12000 && audioPeak > 0.02 && outTx.Length > 0;
            if (renderToCable) ok = ok && cablePeak > 0.02;
            Console.WriteLine(label + (ok ? " PASS" : " FAIL"));
            return ok;
        }

        static float[] ReadWavMono48k(string path)
        {
            try
            {
                byte[] b = File.ReadAllBytes(path);
                // 简易 RIFF 解析：找 fmt 与 data
                int rate = 16000, channels = 1, bits = 16, fmtTag = 1;
                int dataOff = -1, dataLen = 0;
                for (int i = 12; i + 8 <= b.Length;)
                {
                    string id = Encoding.ASCII.GetString(b, i, 4);
                    int size = BitConverter.ToInt32(b, i + 4);
                    if (id == "fmt ")
                    {
                        fmtTag = BitConverter.ToInt16(b, i + 8);
                        channels = BitConverter.ToInt16(b, i + 10);
                        rate = BitConverter.ToInt32(b, i + 12);
                        bits = BitConverter.ToInt16(b, i + 22);
                    }
                    else if (id == "data") { dataOff = i + 8; dataLen = size; break; }
                    i += 8 + size + (size % 2);
                }
                if (dataOff < 0) return null;
                int bytesPer = bits / 8;
                int frames = dataLen / (bytesPer * channels);
                var mono = new float[frames];
                for (int f = 0; f < frames; f++)
                {
                    double sum = 0;
                    for (int ch = 0; ch < channels; ch++)
                    {
                        int at = dataOff + (f * channels + ch) * bytesPer;
                        if (fmtTag == 3 && bits == 32) sum += BitConverter.ToSingle(b, at);
                        else if (bits == 16) sum += BitConverter.ToInt16(b, at) / 32768.0;
                        else if (bits == 24)
                        {
                            int v = b[at] | (b[at + 1] << 8) | (b[at + 2] << 16);
                            if ((v & 0x800000) != 0) v |= unchecked((int)0xFF000000);
                            sum += v / 8388608.0;
                        }
                    }
                    mono[f] = (float)(sum / channels);
                }
                return AudioUtil.Resample(mono, rate, 48000);
            }
            catch { return null; }
        }
    }
}
