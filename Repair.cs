// 通话同传 LiveCallTranslate v1.2.0 一键自检 + 一键修复
// 铁律：只从 VB-Audio 官方域名下载驱动包，签名发布者不符立即中止；
// 安装前记录系统默认设备，装后恢复（绝不抢占用户默认声音）；
// 每步进度可见，失败说清断在哪步，不假报成功。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

namespace LiveCallTranslate
{
    enum HealthLevel { Ok, Warn, Fail }

    class HealthItem
    {
        public string Name;
        public HealthLevel Level;
        public string Detail;
        public string FixHint; // 缺项时给用户的确切修复说明
    }

    class HealthReport
    {
        public List<HealthItem> Items = new List<HealthItem>();
        public bool CableMissing;    // 端点完全不存在（需安装驱动）
        public bool CableDisabled;   // 端点存在但被禁用
        public bool KeyMissing;
        public bool EngineTierBad;
        public bool MicMissing;
        public bool EarMissing;

        public HealthLevel Overall
        {
            get
            {
                var o = HealthLevel.Ok;
                foreach (var i in Items)
                {
                    if (i.Level == HealthLevel.Fail) return HealthLevel.Fail;
                    if (i.Level == HealthLevel.Warn) o = HealthLevel.Warn;
                }
                return o;
            }
        }
        public bool NeedsRepair
        {
            get { return CableMissing || CableDisabled || KeyMissing || EngineTierBad || MicMissing || EarMissing; }
        }
        public string Summary
        {
            get
            {
                var bad = new List<string>();
                foreach (var i in Items)
                    if (i.Level == HealthLevel.Fail) bad.Add(i.Name);
                if (bad.Count == 0)
                    return Overall == HealthLevel.Warn
                        ? "基本就绪（有提醒项，点一键自检看详情）"
                        : "全部就绪，可以开始通话";
                return "缺 " + string.Join("、", bad.ToArray()) + "，点「一键修复」自动处理";
            }
        }
        public string ToText()
        {
            var sb = new StringBuilder();
            sb.AppendLine("通话同传 自检 " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " v" + Program.Version);
            foreach (var i in Items)
            {
                string mark = i.Level == HealthLevel.Ok ? "✓" : (i.Level == HealthLevel.Warn ? "!" : "✗");
                sb.AppendLine(mark + " " + i.Name + "：" + i.Detail);
                if (i.Level != HealthLevel.Ok && !string.IsNullOrEmpty(i.FixHint))
                    sb.AppendLine("    修复：" + i.FixHint);
            }
            sb.AppendLine("结论：" + Summary);
            return sb.ToString();
        }
    }

    static class HealthCheck
    {
        static HealthItem Item(string name, HealthLevel lv, string detail, string fix)
        {
            return new HealthItem { Name = name, Level = lv, Detail = detail, FixHint = fix };
        }

        public static HealthReport Run(AppSettings s)
        {
            var r = new HealthReport();
            int build = Environment.OSVersion.Version.Build;
            r.Items.Add(build >= 20348
                ? Item("系统版本", HealthLevel.Ok, "Windows Build " + build + "，支持按进程抓声", null)
                : Item("系统版本", HealthLevel.Warn, "Windows Build " + build + " 偏低，按进程抓声不可用，将降级抓取",
                    "建议升级到 Windows 11；不升级也能用降级抓声"));

            // 虚拟麦（两个端点，含被禁用检测）
            var cableIn = AudioDevices.FindCableInput();
            var cableOut = AudioDevices.FindCableOutput();
            var cableInAny = AudioDevices.FindCableAny(true);
            var cableOutAny = AudioDevices.FindCableAny(false);
            if (cableIn != null && cableOut != null)
            {
                r.Items.Add(Item("虚拟麦 VB-CABLE", HealthLevel.Ok,
                    "CABLE Input / CABLE Output 均在位", null));
            }
            else if (cableInAny != null || cableOutAny != null)
            {
                r.CableDisabled = true;
                string st = DescribeState(cableInAny) + " / " + DescribeState(cableOutAny);
                r.Items.Add(Item("虚拟麦 VB-CABLE", HealthLevel.Fail,
                    "端点存在但未启用（" + st + "）",
                    "点「一键修复」自动启用；或到 Windows 声音设置里启用 CABLE Input/Output"));
            }
            else
            {
                r.CableMissing = true;
                r.Items.Add(Item("虚拟麦 VB-CABLE", HealthLevel.Fail,
                    "未找到 CABLE Input / CABLE Output（驱动未安装）",
                    "点「一键修复」：自动从 VB-Audio 官方下载并安装，装完自动复查"));
            }

            // 麦克风（非虚拟线）
            string micName = null;
            foreach (var e in AudioDevices.ListEndpoints(false))
                if (e.Name.IndexOf("CABLE", StringComparison.OrdinalIgnoreCase) < 0)
                { micName = e.Name; break; }
            if (micName != null)
                r.Items.Add(Item("麦克风", HealthLevel.Ok, micName, null));
            else
            {
                r.MicMissing = true;
                r.Items.Add(Item("麦克风", HealthLevel.Fail, "未找到可用麦克风（虚拟线除外）",
                    "插好耳麦/麦克风，或在 Windows 声音设置里启用录音设备，再点一键修复复查"));
            }

            // 耳机/扬声器（非虚拟线）
            string earName = null;
            foreach (var e in AudioDevices.ListEndpoints(true))
                if (e.Name.IndexOf("CABLE", StringComparison.OrdinalIgnoreCase) < 0)
                { earName = e.Name; break; }
            if (earName != null)
                r.Items.Add(Item("耳机/扬声器", HealthLevel.Ok, earName, null));
            else
            {
                r.EarMissing = true;
                r.Items.Add(Item("耳机/扬声器", HealthLevel.Fail, "未找到可用播放设备（虚拟线除外）",
                    "插好耳机，或在 Windows 声音设置里启用播放设备，再点一键修复复查"));
            }

            // Key
            if (SettingsStore.HasApiKey(s))
                r.Items.Add(Item("谷歌 API Key", HealthLevel.Ok, "已保存（本机加密）", null));
            else
            {
                r.KeyMissing = true;
                r.Items.Add(Item("谷歌 API Key", HealthLevel.Fail,
                    "未填（翻译模式不可用，正常模式可用）",
                    "点「一键修复」会带你去设置填 Key；或直接点右下「设置」"));
            }

            // 引擎档位
            if (s.EngineTier == "GeminiLive")
                r.Items.Add(Item("翻译引擎", HealthLevel.Ok, "Gemini Live 双会话", null));
            else
            {
                r.EngineTierBad = true;
                r.Items.Add(Item("翻译引擎", HealthLevel.Fail,
                    "当前档位「" + s.EngineTier + "」尚未实现",
                    "点「一键修复」自动切回 Gemini Live"));
            }

            // 通话软件（提醒级）
            int pid; string label;
            if (CallApps.Detect(out pid, out label))
                r.Items.Add(Item("通话软件", HealthLevel.Ok, label + " 运行中", null));
            else
                r.Items.Add(Item("通话软件", HealthLevel.Warn,
                    "未检测到 Teams/WhatsApp/Telegram/浏览器",
                    "打电话前先打开通话软件；软件会降级抓声兜底"));

            var defR = AudioDevices.DefaultEndpoint(true);
            var defC = AudioDevices.DefaultEndpoint(false);
            r.Items.Add(Item("系统默认声音", HealthLevel.Ok,
                "播放=" + (defR != null ? defR.Name : "未知") +
                "，录音=" + (defC != null ? defC.Name : "未知") + "（本软件不修改）", null));
            return r;
        }

        static string DescribeState(EndpointInfo e)
        {
            if (e == null) return "不存在";
            switch (e.State)
            {
                case 1: return "已启用";
                case 2: return "已禁用";
                case 4: return "未呈现";
                case 8: return "未插入";
                default: return "状态" + e.State;
            }
        }
    }

    // ---------------- 默认设备快照/恢复 + 端点启用（IPolicyConfig） ----------------
    static class PolicyConfig
    {
        [ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"),
         InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPolicyConfig
        {
            [PreserveSig] int GetMixFormat([MarshalAs(UnmanagedType.LPWStr)] string id, out IntPtr fmt);
            [PreserveSig] int GetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string id, int def, out IntPtr fmt);
            [PreserveSig] int ResetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string id);
            [PreserveSig] int SetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr a, IntPtr b);
            [PreserveSig] int GetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string id, int def, out long a, out long b);
            [PreserveSig] int SetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string id, ref long p);
            [PreserveSig] int GetShareMode([MarshalAs(UnmanagedType.LPWStr)] string id, out IntPtr mode);
            [PreserveSig] int SetShareMode([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr mode);
            [PreserveSig] int GetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string id, ref Guid key, out IntPtr v);
            [PreserveSig] int SetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string id, ref Guid key, IntPtr v);
            [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
            [PreserveSig] int SetEndpointVisibility([MarshalAs(UnmanagedType.LPWStr)] string id, [MarshalAs(UnmanagedType.Bool)] bool visible);
        }

        static IPolicyConfig Create()
        {
            var t = Type.GetTypeFromCLSID(new Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9"));
            return (IPolicyConfig)Activator.CreateInstance(t);
        }

        public static bool SetDefault(string endpointId, int role)
        {
            if (string.IsNullOrEmpty(endpointId)) return false;
            object o = null;
            try
            {
                var pc = Create(); o = pc;
                return pc.SetDefaultEndpoint(endpointId, role) == 0;
            }
            catch { return false; }
            finally { if (o != null) try { Marshal.ReleaseComObject(o); } catch { } }
        }

        public static bool SetVisible(string endpointId, bool visible)
        {
            if (string.IsNullOrEmpty(endpointId)) return false;
            object o = null;
            try
            {
                var pc = Create(); o = pc;
                return pc.SetEndpointVisibility(endpointId, visible) == 0;
            }
            catch { return false; }
            finally { if (o != null) try { Marshal.ReleaseComObject(o); } catch { } }
        }
    }

    class DefaultSnapshot
    {
        public string Render0, Render1, Render2, Capture0, Capture1, Capture2;
        public static DefaultSnapshot Take()
        {
            var s = new DefaultSnapshot();
            s.Render0 = Id(AudioDevices.DefaultEndpointRole(true, 0));
            s.Render1 = Id(AudioDevices.DefaultEndpointRole(true, 1));
            s.Render2 = Id(AudioDevices.DefaultEndpointRole(true, 2));
            s.Capture0 = Id(AudioDevices.DefaultEndpointRole(false, 0));
            s.Capture1 = Id(AudioDevices.DefaultEndpointRole(false, 1));
            s.Capture2 = Id(AudioDevices.DefaultEndpointRole(false, 2));
            return s;
        }
        static string Id(EndpointInfo e) { return e != null ? e.Id : ""; }

        // 只恢复「被安装抢占而变了」的角色；原设备不存在则不动。返回恢复了几项。
        public int RestoreChanged(Action<string> log)
        {
            int n = 0;
            n += RestoreOne(true, 0, Render0, "默认播放", log);
            n += RestoreOne(true, 1, Render1, "默认多媒体播放", log);
            n += RestoreOne(true, 2, Render2, "默认通信播放", log);
            n += RestoreOne(false, 0, Capture0, "默认录音", log);
            n += RestoreOne(false, 1, Capture1, "默认多媒体录音", log);
            n += RestoreOne(false, 2, Capture2, "默认通信录音", log);
            return n;
        }
        static int RestoreOne(bool render, int role, string origId, string label, Action<string> log)
        {
            if (string.IsNullOrEmpty(origId)) return 0;
            var now = AudioDevices.DefaultEndpointRole(render, role);
            if (now != null && string.Equals(now.Id, origId, StringComparison.OrdinalIgnoreCase))
                return 0; // 没被抢占，不动
            if (AudioDevices.FindById(origId) == null)
            {
                log("! " + label + "原设备已不存在，无法恢复（保持现状）");
                return 0;
            }
            bool ok = PolicyConfig.SetDefault(origId, role);
            var after = AudioDevices.DefaultEndpointRole(render, role);
            bool verified = after != null &&
                string.Equals(after.Id, origId, StringComparison.OrdinalIgnoreCase);
            log((verified ? "✓ " : "! ") + label + "已恢复为安装前的设备" +
                (verified ? "" : "（恢复未确认，请到 Windows 声音设置检查）"));
            return verified ? 1 : 0;
        }

        public void SaveTo(string path)
        {
            var lines = new[]
            {
                "Render0=" + Render0, "Render1=" + Render1, "Render2=" + Render2,
                "Capture0=" + Capture0, "Capture1=" + Capture1, "Capture2=" + Capture2
            };
            File.WriteAllLines(path, lines, Encoding.UTF8);
        }
        public static DefaultSnapshot LoadFrom(string path)
        {
            try
            {
                if (!File.Exists(path)) return null;
                var s = new DefaultSnapshot();
                foreach (var line in File.ReadAllLines(path, Encoding.UTF8))
                {
                    int eq = line.IndexOf('=');
                    if (eq < 0) continue;
                    string k = line.Substring(0, eq), v = line.Substring(eq + 1);
                    if (k == "Render0") s.Render0 = v;
                    else if (k == "Render1") s.Render1 = v;
                    else if (k == "Render2") s.Render2 = v;
                    else if (k == "Capture0") s.Capture0 = v;
                    else if (k == "Capture1") s.Capture1 = v;
                    else if (k == "Capture2") s.Capture2 = v;
                }
                return s;
            }
            catch { return null; }
        }
    }

    // ---------------- 一键修复引擎 ----------------
    class RepairResult
    {
        public bool Success;          // 全部修好/本来就好
        public bool NeedsReboot;      // 装完端点未出现，需重启续跑
        public bool NeedsKeyInput;    // 需用户去设置填 Key
        public HealthReport FinalReport;
        public string Headline = "";
    }

    static class RepairEngine
    {
        public static string StatePath
        {
            get { return Path.Combine(SettingsStore.Dir, "repair-state.txt"); }
        }

        // 官方下载候选：先抓官方页最新包，失败退回已知官方链接。只认官方域名。
        static readonly string[] KnownOfficialUrls =
        {
            "https://download.vb-audio.com/Download_CABLE/VBCABLE_Driver_Pack45.zip",
            "https://download.vb-audio.com/Download_CABLE/VBCABLE_Driver_Pack43.zip"
        };

        public static List<string> ResolveOfficialUrls(Action<string> log)
        {
            var urls = new List<string>();
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                using (var wc = new WebClient())
                {
                    wc.Headers[HttpRequestHeader.UserAgent] = "LiveCallTranslate/" + Program.Version;
                    string html = wc.DownloadString("https://vb-audio.com/Cable/");
                    int best = -1; string bestUrl = null;
                    foreach (Match m in Regex.Matches(html,
                        @"https://download\.vb-audio\.com/Download_CABLE/VBCABLE_Driver_Pack(\d+)\.zip"))
                    {
                        int v = int.Parse(m.Groups[1].Value);
                        if (v > best) { best = v; bestUrl = m.Value; }
                    }
                    if (bestUrl != null)
                    {
                        urls.Add(bestUrl);
                        if (log != null) log("官方最新驱动包：Pack" + best);
                    }
                }
            }
            catch (Exception ex)
            {
                if (log != null) log("! 抓官方页失败（" + ex.Message + "），改用已知官方链接");
            }
            foreach (var u in KnownOfficialUrls)
                if (!urls.Contains(u)) urls.Add(u);
            return urls;
        }

        static bool IsOfficialUrl(string url)
        {
            Uri u;
            return Uri.TryCreate(url, UriKind.Absolute, out u) &&
                   u.Scheme == "https" &&
                   (u.Host == "download.vb-audio.com" || u.Host == "vb-audio.com");
        }

        // 下载官方包 -> 解压 -> 校验安装程序签名发布者。返回 setup exe 路径，失败抛带步骤的异常。
        public static string DownloadAndVerify(Action<string> log, out string workDir)
        {
            workDir = Path.Combine(Path.GetTempPath(),
                "LiveCallTranslate-VBCABLE-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(workDir);
            Exception last = null;
            foreach (var url in ResolveOfficialUrls(log))
            {
                if (!IsOfficialUrl(url)) { log("✗ 跳过非官方链接：" + url); continue; }
                try
                {
                    log("正在从官方下载驱动包…");
                    log("  " + url);
                    ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                    string zip = Path.Combine(workDir, "VBCABLE.zip");
                    using (var wc = new WebClient())
                    {
                        wc.Headers[HttpRequestHeader.UserAgent] = "LiveCallTranslate/" + Program.Version;
                        wc.DownloadFile(url, zip);
                    }
                    long size = new FileInfo(zip).Length;
                    log("✓ 下载完成（" + (size / 1024) + " KB）");
                    if (size < 100 * 1024) throw new Exception("下载文件异常小，疑似下载失败");
                    string extract = Path.Combine(workDir,
                        "pack-" + Guid.NewGuid().ToString("N").Substring(0, 6));
                    ZipFile.ExtractToDirectory(zip, extract);
                    string setup = FindSetup(extract);
                    if (setup == null)
                        throw new Exception("官方包里没找到 VBCABLE_Setup_x64.exe");
                    log("✓ 解压完成：" + Path.GetFileName(setup));
                    string publisher = VerifyPublisher(setup);
                    log("✓ 签名校验通过，发布者：" + publisher);
                    return setup;
                }
                catch (Exception ex)
                {
                    last = ex;
                    log("! 这个链接失败：" + ex.Message + "，换下一个官方链接");
                }
            }
            throw new Exception("官方驱动包下载/校验失败（断在下载步）：" +
                (last != null ? last.Message : "无可用链接") +
                "。请检查网络，或手动到 vb-audio.com/Cable 下载安装后点一键修复复查。");
        }

        static string FindSetup(string dir)
        {
            string want = Environment.Is64BitOperatingSystem
                ? "VBCABLE_Setup_x64.exe" : "VBCABLE_Setup.exe";
            foreach (var f in Directory.GetFiles(dir, "*.exe", SearchOption.AllDirectories))
                if (string.Equals(Path.GetFileName(f), want, StringComparison.OrdinalIgnoreCase))
                    return f;
            foreach (var f in Directory.GetFiles(dir, "VBCABLE_Setup*.exe", SearchOption.AllDirectories))
                return f;
            return null;
        }

        // 签名发布者必须是 Vincent Burel / VB-Audio，否则中止（防仿冒包）
        public static string VerifyPublisher(string exePath)
        {
            X509Certificate cert;
            try { cert = X509Certificate.CreateFromSignedFile(exePath); }
            catch { throw new Exception("安装程序没有有效数字签名，已中止（不装来历不明的驱动）"); }
            string subject = cert.Subject ?? "";
            // 官方签名实测：CN=BUREL VINCENT Entrepreneur individuel（Pack46）
            bool ok = subject.IndexOf("Vincent Burel", StringComparison.OrdinalIgnoreCase) >= 0 ||
                      subject.IndexOf("BUREL VINCENT", StringComparison.OrdinalIgnoreCase) >= 0 ||
                      subject.IndexOf("VB-Audio", StringComparison.OrdinalIgnoreCase) >= 0;
            if (!ok)
                throw new Exception("签名发布者不是 VB-Audio（" + ShortSubject(subject) + "），已中止安装");
            return ShortSubject(subject);
        }

        static string ShortSubject(string subject)
        {
            var m = Regex.Match(subject ?? "", @"CN=([^,]+)");
            return m.Success ? m.Groups[1].Value.Trim() : subject;
        }

        public static RepairResult Run(AppSettings s, Action<string> log, bool allowInstall)
        {
            var result = new RepairResult();
            log("第 1 步：全面自检");
            var report = HealthCheck.Run(s);
            foreach (var i in report.Items)
                log((i.Level == HealthLevel.Ok ? "✓ " : (i.Level == HealthLevel.Warn ? "! " : "✗ ")) +
                    i.Name + "：" + i.Detail);

            // 引擎档位：自动切回
            if (report.EngineTierBad)
            {
                s.EngineTier = "GeminiLive";
                SettingsStore.Save(s);
                log("✓ 已把翻译引擎切回 Gemini Live");
            }

            // 虚拟麦被禁用：先尝试启用
            if (report.CableDisabled)
            {
                log("第 2 步：启用被禁用的虚拟麦端点");
                bool any = false;
                foreach (bool render in new[] { true, false })
                {
                    var e = AudioDevices.FindCableAny(render);
                    if (e != null && e.State != 1)
                    {
                        bool ok = PolicyConfig.SetVisible(e.Id, true);
                        log((ok ? "✓ " : "! ") + "启用 " + e.Name + (ok ? "" : " 未成功"));
                        any = any || ok;
                    }
                }
                Thread.Sleep(1500);
                report = HealthCheck.Run(s);
                if (!report.CableDisabled && !report.CableMissing)
                    log("✓ 虚拟麦已启用");
                else
                    log("! 自动启用没生效。请到 Windows「设置→系统→声音→所有声音设备」里启用 CABLE Input/Output，然后再点一键修复复查。");
            }

            // 虚拟麦缺失：官方下载 + 管理员静默安装
            if (report.CableMissing)
            {
                if (!allowInstall)
                {
                    log("! 虚拟麦缺失（本次为只检查模式，未安装）");
                }
                else
                {
                    log("第 2 步：记录当前系统默认声音（装完恢复，绝不抢占）");
                    var snap = DefaultSnapshot.Take();
                    try { snap.SaveTo(StatePath); } catch { }
                    log("✓ 已记录默认播放/录音设备");

                    log("第 3 步：下载并校验官方驱动包");
                    string workDir;
                    string setup = DownloadAndVerify(log, out workDir);

                    log("第 4 步：安装驱动（会弹 Windows 管理员确认，请点「是」）");
                    int exit;
                    try
                    {
                        var psi = new ProcessStartInfo(setup, "-i -h")
                        {
                            UseShellExecute = true,
                            Verb = "runas",
                            WorkingDirectory = Path.GetDirectoryName(setup)
                        };
                        var p = Process.Start(psi);
                        if (!p.WaitForExit(180000))
                            throw new Exception("安装程序超时未结束");
                        exit = p.ExitCode;
                    }
                    catch (System.ComponentModel.Win32Exception ex)
                    {
                        throw new Exception("管理员确认被取消或安装无法启动（断在安装步）：" + ex.Message +
                            "。请再点一键修复，并在弹窗时点「是」。");
                    }
                    log("安装程序结束（代码 " + exit + "），正在复查端点…");

                    bool appeared = false;
                    for (int i = 0; i < 30; i++)
                    {
                        Thread.Sleep(1000);
                        if (AudioDevices.FindCableInput() != null &&
                            AudioDevices.FindCableOutput() != null)
                        { appeared = true; break; }
                    }

                    log("第 5 步：恢复安装前的系统默认声音");
                    snap.RestoreChanged(log);

                    if (appeared)
                    {
                        log("✓ 虚拟麦 CABLE Input/Output 已出现，驱动安装成功");
                        try { File.Delete(StatePath); } catch { }
                    }
                    else
                    {
                        result.NeedsReboot = true;
                        RegisterRunOnce(log);
                        log("! 驱动已装但端点还没出现，需要重启电脑。重启后软件会自动续跑自检并恢复默认声音。");
                    }
                    try { Directory.Delete(workDir, true); } catch { }
                }
            }

            // 最终复查
            log("最后一步：复查全部项目");
            var final = HealthCheck.Run(s);
            foreach (var i in final.Items)
                log((i.Level == HealthLevel.Ok ? "✓ " : (i.Level == HealthLevel.Warn ? "! " : "✗ ")) +
                    i.Name + "：" + i.Detail);
            result.FinalReport = final;
            result.NeedsKeyInput = final.KeyMissing;
            if (final.KeyMissing)
                log("→ 还差谷歌 API Key：关闭本窗口后去「设置」填入，再点翻译模式。");
            if (final.MicMissing)
                log("→ 还差麦克风：插好耳麦后点一键修复复查。");
            if (final.EarMissing)
                log("→ 还差耳机/扬声器：插好耳机后点一键修复复查。");

            result.Success = !final.NeedsRepair && !result.NeedsReboot;
            result.Headline = result.NeedsReboot
                ? "驱动已安装，请重启电脑，重启后自动续跑自检"
                : (result.Success
                    ? "修复完成：全部就绪，可以开始通话"
                    : "还差：" + final.Summary);
            log(result.Success ? "✓ " + result.Headline : "→ " + result.Headline);
            return result;
        }

        static void RegisterRunOnce(Action<string> log)
        {
            try
            {
                string exe = Process.GetCurrentProcess().MainModule.FileName;
                using (var k = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\RunOnce", true))
                {
                    if (k != null)
                        k.SetValue("LiveCallTranslateRepair", "\"" + exe + "\" --after-repair");
                }
                log("✓ 已注册重启后自动续跑自检");
            }
            catch (Exception ex)
            {
                log("! 注册重启续跑失败（" + ex.Message + "），重启后请手动打开软件点一键修复");
            }
        }

        // 重启后自动续跑：恢复默认声音 + 自检，返回报告文本
        public static string AfterRebootCheck(AppSettings s)
        {
            var sb = new StringBuilder();
            sb.AppendLine("重启后自动自检");
            var snap = DefaultSnapshot.LoadFrom(StatePath);
            if (snap != null)
            {
                snap.RestoreChanged(t => sb.AppendLine(t));
                try { File.Delete(StatePath); } catch { }
            }
            var report = HealthCheck.Run(s);
            sb.Append(report.ToText());
            sb.AppendLine(report.CableMissing
                ? "虚拟麦仍未出现：请点主界面「一键修复」重试安装。"
                : "虚拟麦已就位，可以开始通话。");
            return sb.ToString();
        }
    }
}
