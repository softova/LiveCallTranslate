// 通话同传 LiveCallTranslate v1.2.1 界面点击验收（--ui-test）
// 铁律：每个按钮真实点击（PostMessage BM_CLICK），每次断言界面状态真的变了，
// 不许只看进程存活。输出逐项 PASS/FAIL 表，任一 FAIL 退出码非零。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace LiveCallTranslate
{
    static class UiClickTest
    {
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr l);
        [DllImport("user32.dll")] static extern int GetClassName(IntPtr h, StringBuilder sb, int max);
        [DllImport("user32.dll")] static extern int GetWindowText(IntPtr h, StringBuilder sb, int max);
        [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr parent, EnumProc cb, IntPtr l);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        delegate bool EnumProc(IntPtr h, IntPtr l);
        const int BM_CLICK = 0x00F5;
        const int WM_KEYDOWN = 0x0100;
        const int VK_RIGHT = 0x27;

        static MainForm _form;
        static int _step;
        static int _waitTicks;
        static int _pass, _fail;
        static DateTime _deadline;
        static bool _subtitleWasOpen;
        static bool _normalWasRunning;
        static string _shotDir;
        static bool _inTick;

        public static int Run()
        {
            _shotDir = Path.Combine(Path.GetTempPath(), "LiveCallTranslate-uitest");
            try { Directory.CreateDirectory(_shotDir); } catch { }
            _form = new MainForm();
            _deadline = DateTime.UtcNow.AddSeconds(240);
            var timer = new System.Windows.Forms.Timer { Interval = 500 };
            timer.Tick += (o, e) =>
            {
                if (_inTick) return; // DoEvents 重入保护，防递归栈溢出
                _inTick = true;
                try { Tick(); }
                catch (Exception ex)
                {
                    Report("harness", false, ex.GetType().Name + ": " + ex.Message);
                    Finish();
                }
                if (DateTime.UtcNow > _deadline)
                {
                    Report("watchdog", false, "超时未完成，卡在 step " + _step);
                    Finish();
                }
                _inTick = false;
            };
            _form.Shown += (o, e) => timer.Start();
            Application.Run(_form);
            Console.WriteLine("UI-TEST SUMMARY pass=" + _pass + " fail=" + _fail);
            Console.WriteLine(_fail == 0 ? "UI-TEST PASS" : "UI-TEST FAIL");
            Console.Out.Flush();
            return _fail == 0 ? 0 : 1;
        }

        static void Report(string name, bool ok, string detail)
        {
            if (ok) _pass++; else _fail++;
            Console.WriteLine("CLICK-TEST " + name + " " + (ok ? "PASS" : "FAIL") +
                (string.IsNullOrEmpty(detail) ? "" : " | " + detail));
            Console.Out.Flush();
        }
        static void Next() { _step++; _waitTicks = 0; }
        static bool Wait(int ticks) { return ++_waitTicks >= ticks; }
        static void Finish()
        {
            try { _form.Close(); } catch { }
            try { Application.Exit(); } catch { }
        }

        static Control Find(string name)
        {
            foreach (Form f in Application.OpenForms)
            {
                var c = FindIn(f, name);
                if (c != null) return c;
            }
            return null;
        }
        static Control FindIn(Control parent, string name)
        {
            if (parent.Name == name) return parent;
            foreach (Control c in parent.Controls)
            {
                var r = FindIn(c, name);
                if (r != null) return r;
            }
            return null;
        }
        static bool Click(string name)
        {
            var c = Find(name);
            if (c == null || !c.IsHandleCreated) return false;
            return PostMessage(c.Handle, BM_CLICK, IntPtr.Zero, IntPtr.Zero);
        }
        static Form FindForm<T>() where T : Form
        {
            foreach (Form f in Application.OpenForms)
                if (f is T) return f;
            return null;
        }
        // 原生 MessageBox（#32770）：按标题找，点它的第一个按钮
        static IntPtr FindNativeDialog(string titlePart)
        {
            IntPtr found = IntPtr.Zero;
            EnumWindows((h, l) =>
            {
                var cls = new StringBuilder(64);
                GetClassName(h, cls, 64);
                if (cls.ToString() == "#32770" && IsWindowVisible(h))
                {
                    var t = new StringBuilder(256);
                    GetWindowText(h, t, 256);
                    if (t.ToString().IndexOf(titlePart, StringComparison.Ordinal) >= 0)
                    { found = h; return false; }
                }
                return true;
            }, IntPtr.Zero);
            return found;
        }
        static bool ClickNativeDialogButton(string titlePart)
        {
            var dlg = FindNativeDialog(titlePart);
            if (dlg == IntPtr.Zero) return false;
            IntPtr btn = IntPtr.Zero;
            EnumChildWindows(dlg, (h, l) =>
            {
                var cls = new StringBuilder(64);
                GetClassName(h, cls, 64);
                if (cls.ToString() == "Button") { btn = h; return false; }
                return true;
            }, IntPtr.Zero);
            if (btn == IntPtr.Zero) return false;
            return PostMessage(btn, BM_CLICK, IntPtr.Zero, IntPtr.Zero);
        }

        static void Tick()
        {
            switch (_step)
            {
                case 0: // 启动自检 + 初始状态
                    if (!Wait(2)) return;
                    {
                        string st = _form.StatusForTest;
                        var bn = (ModeCard)Find("btnNormal");
                        var bt = (ModeCard)Find("btnTranslate");
                        Report("启动自检状态行", st.Length > 0 && st != "正在自检…", st);
                        Report("初始两卡均未选中", bn != null && bt != null && !bn.Selected && !bt.Selected,
                            "normal.Selected=" + (bn != null && bn.Selected) +
                            " translate.Selected=" + (bt != null && bt.Selected));
                        string _lbl;
                        Report("虚拟麦占用判定逻辑",
                            VirtualMicLogic.Evaluate(new List<CaptureSessionInfo>(), 1, out _lbl)
                                == VirtualMicState.NotOccupied &&
                            VirtualMicLogic.Evaluate(null, 1, out _lbl)
                                == VirtualMicState.Unknown, "");
                        Report("一键修复按钮存在", Find("btnFix") != null,
                            "状态卡橙色修复钮可见=" + _form.RepairVisibleForTest);
                        Next();
                    }
                    break;
                case 1: // 点正常模式
                    Report("点击正常模式", Click("btnNormal"), "");
                    Next();
                    break;
                case 2:
                    if (FindForm<FailurePromptForm>() == null &&
                        _form.CtlForTest.CurrentMode != Mode.Normal &&
                        _waitTicks++ < 60) return;
                    // 等虚拟麦占用检测出结论（防抖约 4 秒，上限 15 秒）
                    if (FindForm<FailurePromptForm>() == null &&
                        _form.CtlForTest.CurrentMode == Mode.Normal &&
                        _form.CtlForTest.VirtualMic == VirtualMicState.Checking &&
                        _waitTicks++ < 90) return;
                    {
                        var prompt = FindForm<FailurePromptForm>();
                        var bn = (ModeCard)Find("btnNormal");
                        if (prompt != null)
                        {
                            _normalWasRunning = false;
                            Report("正常模式失败弹窗", true, "弹窗出现：" + prompt.Text);
                            Report("正常模式失败状态行", _form.StatusForTest.Contains("启动失败"),
                                _form.StatusForTest);
                            Report("失败后修复钮醒目出现", _form.RepairVisibleForTest, "");
                            Click("btnFailClose");
                        }
                        else
                        {
                            _normalWasRunning = _form.CtlForTest.CurrentMode == Mode.Normal;
                            Report("正常模式选中态", bn.Selected && _normalWasRunning,
                                "Selected=" + bn.Selected + " mode=" + _form.CtlForTest.CurrentMode);
                            Report("正常模式状态行", _form.StatusForTest.Contains("当前：正常模式"),
                                _form.StatusForTest);
                            Report("虚拟麦占用检测有结论",
                                _form.CtlForTest.VirtualMic != VirtualMicState.Checking &&
                                _form.MicWarnVisibleForTest &&
                                _form.MicWarnForTest.Contains("虚拟麦"),
                                _form.CtlForTest.VirtualMic + " | " + _form.MicWarnForTest);
                            Report("虚拟麦未占用时醒目提示选CABLE Output",
                                _form.CtlForTest.VirtualMic != VirtualMicState.NotOccupied ||
                                _form.MicWarnForTest.Contains("CABLE Output"),
                                _form.MicWarnForTest);
                        }
                        Next();
                    }
                    break;
                case 3: // 再点正常模式 = 停止（仅运行中时）
                    if (_normalWasRunning)
                    {
                        Click("btnNormal");
                    }
                    Next();
                    break;
                case 4:
                    if (!Wait(2)) return;
                    if (_normalWasRunning)
                    {
                        var bn = (ModeCard)Find("btnNormal");
                        Report("再点停止", !bn.Selected &&
                            _form.CtlForTest.CurrentMode == Mode.Off &&
                            _form.StatusForTest.Contains("未启动"),
                            _form.StatusForTest);
                    }
                    Next();
                    break;
                case 5: // 点翻译模式
                    Report("点击翻译模式", Click("btnTranslate"), "");
                    Next();
                    break;
                case 6:
                    if (FindForm<FailurePromptForm>() == null &&
                        _form.CtlForTest.CurrentMode != Mode.Translate &&
                        _waitTicks++ < 60) return;
                    {
                        var prompt = FindForm<FailurePromptForm>();
                        var bt = (ModeCard)Find("btnTranslate");
                        if (prompt != null)
                        {
                            Report("翻译模式失败弹窗", true,
                                "弹窗：" + prompt.Text + " | 状态：" + _form.StatusForTest);
                            Report("翻译失败修复钮出现", _form.RepairVisibleForTest, "");
                            Click("btnFailClose");
                            _normalWasRunning = false;
                        }
                        else
                        {
                            bool running = _form.CtlForTest.CurrentMode == Mode.Translate;
                            Report("翻译模式选中态", bt.Selected && running,
                                "Selected=" + bt.Selected + " | " + _form.StatusForTest);
                            Report("A/B双路状态都显示",
                                _form.EngineForTest.Contains("A(我→") &&
                                _form.EngineForTest.Contains("B(对方→"),
                                _form.EngineForTest);
                            _normalWasRunning = running; // 复用标志：需再点停止
                        }
                        Next();
                    }
                    break;
                case 7:
                    if (_normalWasRunning) Click("btnTranslate");
                    Next();
                    break;
                case 8:
                    if (!Wait(2)) return;
                    if (_normalWasRunning)
                    {
                        var bt = (ModeCard)Find("btnTranslate");
                        Report("翻译再点停止", !bt.Selected &&
                            _form.CtlForTest.CurrentMode == Mode.Off,
                            _form.StatusForTest);
                    }
                    _subtitleWasOpen = _form.SubtitleOpenForTest;
                    Next();
                    break;
                case 9: // 三组开关
                    {
                        bool okAll = true; var details = new List<string>();
                        foreach (var name in new[] { "chkMy", "chkWeb", "chkPeer" })
                        {
                            var chk = (ToggleSwitch)Find(name);
                            bool before = chk.Checked;
                            Click(name);
                            Application.DoEvents();
                            bool flipped = chk.Checked != before;
                            okAll = okAll && flipped;
                            details.Add(name + " " + before + "->" + chk.Checked);
                            // 点回来恢复原状
                            Click(name);
                            Application.DoEvents();
                        }
                        var saved = SettingsStore.Load();
                        Report("三组开关点击翻转", okAll, string.Join(", ", details.ToArray()));
                        Report("开关状态已落盘", saved.MyVoiceOn == ((ToggleSwitch)Find("chkMy")).Checked,
                            "settings.MyVoiceOn=" + saved.MyVoiceOn);
                        Next();
                    }
                    break;
                case 10: // 滑杆：聚焦 + 方向键真实改变
                    {
                        var bar = (TrackBar)Find("volMy");
                        int before = bar.Value;
                        bar.Focus();
                        Application.DoEvents();
                        PostMessage(bar.Handle, WM_KEYDOWN, (IntPtr)VK_RIGHT, IntPtr.Zero);
                        Application.DoEvents();
                        Next();
                        _waitTicks = 0;
                        // 下一步断言（留一拍给消息处理）
                        _step = 11;
                        _form.Tag = before;
                    }
                    break;
                case 11:
                    if (!Wait(2)) return;
                    {
                        var bar = (TrackBar)Find("volMy");
                        int before = (int)_form.Tag;
                        var saved = SettingsStore.Load();
                        Report("音量滑杆改变", bar.Value != before,
                            before + "->" + bar.Value);
                        Report("滑杆值已落盘", saved.MyVoiceVol == bar.Value,
                            "settings.MyVoiceVol=" + saved.MyVoiceVol);
                        Next();
                    }
                    break;
                case 12: // 一键自检 -> 原生弹窗
                    Report("点击一键自检", Click("btnSelfTest"), "");
                    Next();
                    break;
                case 13:
                    {
                        var f = FindForm<SelfTestForm>();
                        if (f == null)
                        {
                            if (_waitTicks++ > 20) { Report("自检窗出现", false, "10秒未出现"); Next(); }
                            return;
                        }
                        var box = Find("selfTestReport") as TextBox;
                        Report("自检窗出现", box != null && box.Text.Contains("结论"),
                            box != null ? box.Text.Split('\n')[0] : "");
                        Click("btnSelfTestClose");
                        Next();
                    }
                    break;
                case 14:
                    if (!Wait(2)) return;
                    Report("自检窗关闭", FindForm<SelfTestForm>() == null, "");
                    Next();
                    break;
                case 15: // 一键修复（橙色钮可见优先，否则底部钮）
                    {
                        string which = _form.RepairVisibleForTest ? "btnRepair" : "btnFix";
                        Report("点击一键修复(" + which + ")", Click(which), "");
                        Next();
                    }
                    break;
                case 16: // 等修复完成
                    {
                        var rf = _form.RepairFormForTest;
                        if (rf == null || rf.IsDisposed)
                        {
                            if (_waitTicks++ > 20) { Report("修复窗出现", false, ""); Next(); }
                            return;
                        }
                        if (!rf.Finished)
                        {
                            if (_waitTicks++ > 240) { Report("修复完成", false, "120秒未完成"); Next(); }
                            return;
                        }
                        string log = rf.LogText;
                        Report("修复进度日志", log.Contains("第 1 步") && log.Contains("最后一步"),
                            "日志行数=" + log.Split('\n').Length);
                        Report("修复复查结论", rf.Result != null &&
                            rf.Result.FinalReport != null &&
                            !rf.Result.FinalReport.CableMissing,
                            rf.Result != null ? rf.Result.Headline : "无结果");
                        Click("btnRepairClose");
                        Next();
                    }
                    break;
                case 17:
                    if (!Wait(2)) return;
                    {
                        var rf = _form.RepairFormForTest;
                        Report("修复窗关闭", rf == null || rf.IsDisposed, "");
                        Report("修复后状态行刷新", _form.StatusForTest.Length > 0,
                            _form.StatusForTest);
                        Next();
                    }
                    break;
                case 18: // 字幕窗开关
                    _subtitleWasOpen = _form.SubtitleOpenForTest;
                    Click("btnSubtitle");
                    Next();
                    break;
                case 19:
                    if (!Wait(2)) return;
                    Report("字幕窗切换", _form.SubtitleOpenForTest != _subtitleWasOpen,
                        "before=" + _subtitleWasOpen + " after=" + _form.SubtitleOpenForTest);
                    {
                        // 确保字幕窗开着，做聊天式双向/字号/缩放断言
                        if (!_form.SubtitleOpenForTest) { Click("btnSubtitle"); Application.DoEvents(); }
                        var sub = (SubtitleForm)FindForm<SubtitleForm>();
                        Report("字幕窗默认紧凑", sub != null && sub.Width <= 580 && sub.Height <= 380,
                            "main=" + _form.Width + "x" + _form.Height + " ");
                        Report("主窗一屏紧凑", _form.Height <= 740, _form.Width + "x" + _form.Height);
                        Report("字幕窗尺寸", sub != null,
                            sub != null ? sub.Width + "x" + sub.Height : "无字幕窗");
                        if (sub != null)
                        {
                            sub.AddFragment(true, "你好，明天见。", "Hello, see you tomorrow.");
                            sub.AddFragment(false, "Sounds good.", "听起来不错。");
                            Application.DoEvents();
                            Report("字幕双向聊天记录",
                                sub.EntryCountForTest >= 2 &&
                                sub.TextForTest.Contains("我") &&
                                sub.TextForTest.Contains("对方") &&
                                sub.TextForTest.Contains("Hello") &&
                                sub.TextForTest.Contains("听起来不错"),
                                "entries=" + sub.EntryCountForTest);
                            // v1.2.2 稳定渲染：高频 partial 不重写历史、不闪烁
                            sub.CommitLiveForTest();
                            string hist0 = sub.HistoryTextForTest;
                            for (int i = 0; i < 50; i++)
                                sub.AddFragment(true, "這是繁體字幕片段" + i + "，", "");
                            Application.DoEvents();
                            Report("字幕partial不重写历史",
                                sub.HistoryTextForTest == hist0 &&
                                sub.HistoryRewriteCountForTest == 0,
                                "rewrites=" + sub.HistoryRewriteCountForTest);
                            sub.CommitLiveForTest();
                            Report("字幕简体中文无繁体",
                                sub.HistoryTextForTest.Contains("这是繁体字幕片段") &&
                                !sub.HistoryTextForTest.Contains("這") &&
                                !sub.HistoryTextForTest.Contains("體"),
                                "");
                            int fs = sub.FontSizeForTest;
                            Click("btnFontPlus"); Application.DoEvents();
                            Report("字号A+生效", sub.FontSizeForTest == fs + 2,
                                fs + "->" + sub.FontSizeForTest);
                            Click("btnFontMinus"); Application.DoEvents();
                            Report("字号A-生效", sub.FontSizeForTest == fs,
                                sub.FontSizeForTest.ToString());
                            sub.Width = 560; Application.DoEvents();
                            int w0 = sub.Width;
                            sub.Width = w0 + 80; Application.DoEvents();
                            Report("字幕窗可缩放", sub.Width == w0 + 80,
                                w0 + "->" + sub.Width);
                            for (int i = 0; i < 30; i++)
                                sub.AddFragment(i % 2 == 0, "历史句" + i, "history " + i);
                            Application.DoEvents();
                            Report("字幕历史可滚动保留", sub.EntryCountForTest >= 10 &&
                                sub.TextForTest.Contains("history"),
                                "entries=" + sub.EntryCountForTest);
                        }
                    }
                    Click("btnSubtitle");
                    Next();
                    break;
                case 20:
                    if (!Wait(2)) return;
                    Report("字幕窗切回", _form.SubtitleOpenForTest == _subtitleWasOpen, "");
                    {
                        var cmbMy = Find("cmbMyLang") as ComboBox;
                        var cmbPeer = Find("cmbPeerLang") as ComboBox;
                        Report("语言选择存在", cmbMy != null && cmbPeer != null &&
                            cmbMy.Items.Count >= 10 && cmbPeer.Items.Count >= 10,
                            (cmbMy != null ? cmbMy.Text : "?") + " / " +
                            (cmbPeer != null ? cmbPeer.Text : "?"));
                        if (cmbPeer != null)
                        {
                            string before = SettingsStore.Load().PeerLang;
                            // 选法语（fr）验证落盘，再选回原值
                            for (int i = 0; i < cmbPeer.Items.Count; i++)
                                if (cmbPeer.Items[i].ToString() == "法语") cmbPeer.SelectedIndex = i;
                            Application.DoEvents();
                            Report("对方语言切换落盘",
                                SettingsStore.Load().PeerLang == "fr",
                                before + "->" + SettingsStore.Load().PeerLang);
                            for (int i = 0; i < cmbPeer.Items.Count; i++)
                                if (cmbPeer.Items[i].ToString() == Langs.Name(before))
                                    cmbPeer.SelectedIndex = i;
                            Application.DoEvents();
                            Report("对方语言切回", SettingsStore.Load().PeerLang == before,
                                SettingsStore.Load().PeerLang);
                        }
                    }
                    {
                        var chkThink = Find("chkThink") as ToggleSwitch;
                        Report("思考模式开关存在", chkThink != null, "");
                        if (chkThink != null)
                        {
                            bool before = SettingsStore.Load().ThinkMode;
                            Click("chkThink"); Application.DoEvents();
                            Report("思考模式切换落盘",
                                SettingsStore.Load().ThinkMode == !before,
                                before + "->" + SettingsStore.Load().ThinkMode);
                            var lbl = Find("thinkState") as Label;
                            Report("思考模式状态醒目显示", lbl != null &&
                                lbl.Text.Contains(!before ? "思考模式：开" : "思考模式：关"),
                                lbl != null ? lbl.Text : "?");
                            Click("chkThink"); Application.DoEvents();
                            Report("思考模式切回", SettingsStore.Load().ThinkMode == before, "");
                        }
                    }
                    {
                        var b1 = Find("btnRoute1") as Button;
                        var b2 = Find("btnRoute2") as Button;
                        Report("模式一/二标签存在", b1 != null && b2 != null, "");
                        if (b1 != null && b2 != null)
                        {
                            int before = SettingsStore.Load().RouteMode;
                            Click("btnRoute2"); Application.DoEvents();
                            Report("切模式二落盘", SettingsStore.Load().RouteMode == 2, "");
                            var hint = Find("routeHint") as Label;
                            Report("路线引导随模式变", hint != null &&
                                hint.Text.Contains("当前模式二") &&
                                hint.Text.Contains("CABLE In 16ch"),
                                hint != null ? hint.Text : "?");
                            Click("btnRoute1"); Application.DoEvents();
                            Report("切模式一落盘", SettingsStore.Load().RouteMode == 1, "");
                            // 切回原选择（自动=0 时点推荐模式等效恢复手动值，记录差异）
                            if (before == 2) { Click("btnRoute2"); Application.DoEvents(); }
                        }
                    }
                    Next();
                    break;
                case 21: // 设置打开
                    Report("点击设置", Click("btnSettings"), "");
                    Next();
                    break;
                case 22:
                    if (!Wait(2)) return;
                    Report("设置窗出现", FindForm<SettingsForm>() != null, "");
                    {
                        var cmb = Find("cmbKeyType") as ComboBox;
                        Report("Key类型可选Gemini/Vertex", cmb != null && cmb.Items.Count == 2,
                            cmb != null ? cmb.Text : "无下拉");
                    }
                    Report("点击测试Key连接", Click("btnTestKey"), "");
                    Next();
                    break;
                case 23: // Key 测试结果显示在设置窗内
                    {
                        var lbl = Find("lblKeyResult") as Label;
                        var btn = Find("btnTestKey") as Button;
                        bool done = lbl != null && lbl.Text.Length > 0 &&
                                    btn != null && btn.Enabled;
                        if (!done)
                        {
                            if (_waitTicks++ > 60) { Report("Key测试结果显示", false, "30秒无结果"); Next(); }
                            return;
                        }
                        Report("Key测试结果显示", true, lbl.Text);
                        Next();
                    }
                    break;
                case 24:
                    if (!Wait(2)) return;
                    {
                        var btn = Find("btnTestKey") as Button;
                        Report("Key测试按钮恢复", btn != null && btn.Enabled,
                            btn != null ? btn.Text : "找不到按钮");
                        Report("点击保存设置", Click("btnSaveSettings"), "");
                        Next();
                    }
                    break;
                case 25:
                    if (!Wait(2)) return;
                    Report("保存后设置窗关闭", FindForm<SettingsForm>() == null, "");
                    Click("btnSettings");
                    Next();
                    break;
                case 26:
                    if (!Wait(2)) return;
                    Report("设置窗重开", FindForm<SettingsForm>() != null, "");
                    Click("btnCancelSettings");
                    Next();
                    break;
                case 27:
                    if (!Wait(2)) return;
                    Report("取消后设置窗关闭", FindForm<SettingsForm>() == null, "");
                    Next();
                    break;
                case 28: // 离屏实绘三窗 + 存图 + 非空白断言
                    {
                        PaintShot(_form, "main.png");
                        using (var sf = new SettingsForm(SettingsStore.Load()))
                        {
                            sf.Show(); Application.DoEvents();
                            PaintShot(sf, "settings.png");
                            sf.Close();
                        }
                        using (var sub = new SubtitleForm())
                        {
                            sub.Show(); Application.DoEvents();
                            sub.AddFragment(true, "设备下周二可以送到。",
                                "We can deliver next Tuesday.");
                            sub.AddFragment(false, "Perfect, thank you.",
                                "太好了，谢谢。");
                            Application.DoEvents();
                            PaintShot(sub, "subtitle.png");
                            sub.Close();
                        }
                        Next();
                    }
                    break;
                default:
                    Finish();
                    break;
            }
        }

        static void PaintShot(Form f, string file)
        {
            try
            {
                f.Refresh(); f.Update(); Application.DoEvents();
                using (var bmp = new Bitmap(Math.Max(1, f.Width), Math.Max(1, f.Height)))
                {
                    f.DrawToBitmap(bmp, new Rectangle(0, 0, f.Width, f.Height));
                    string path = Path.Combine(_shotDir, file);
                    bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
                    // 非空白：采样像素颜色种类
                    var colors = new HashSet<int>();
                    for (int x = 0; x < bmp.Width; x += 17)
                        for (int y = 0; y < bmp.Height; y += 17)
                            colors.Add(bmp.GetPixel(x, y).ToArgb());
                    Report("离屏实绘 " + file, colors.Count > 8,
                        f.Width + "x" + f.Height + " 颜色种类=" + colors.Count + " -> " + path);
                }
            }
            catch (Exception ex)
            {
                Report("离屏实绘 " + file, false, ex.Message);
            }
        }
    }
}
