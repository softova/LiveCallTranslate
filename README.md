# 通话同传 LiveCallTranslate

<p align="center"><img src="assets/logo-512.png" width="128" alt="通话同传 Logo"></p>

同声传译通话软件，适用于 Teams / WhatsApp / Telegram（软件版与网页版）通话。
当前版本 **v1.0.1**。

- **正常模式**：原声直通。我说话对方听见，对方说话我听见（软件内转发，不改系统设置）。
- **翻译模式**：我说的中文译成英文合成声音发过去；对方说的译成中文，
  悬浮字幕窗显示（上原文下中文），也可合成中文声音进耳机。

![界面设计图](assets/ui-design.png)

## 使用

1. 安装虚拟声卡 VB-CABLE（官方原包，只装一次，后台常驻不用打开）。
2. 打开本软件 → 设置 → 填谷歌 API Key（本机加密保存，不上传）→ 测试 Key 连接。
3. 通话软件里把麦克风选为 **CABLE Output**（只选这一次，以后不用改）。
4. 点「翻译模式」或「正常模式」开始；再点一次停止。戴耳机防回音；
   通话时关其他出声的浏览器标签页防混音；Teams 噪声抑制建议调低/关。

## 引擎

- 默认 Gemini Live 双会话（`gemini-4-live-translate`）：A 路中→英、B 路对方→中，
  上下文压缩 + 会话续传，限流时先保我方一路。
- 模块档 / 离线档：后续版本实现（界面已预留，选了会明确提示未实现）。

## 安全与隐私

- API Key 用 Windows DPAPI 加密保存在本机（`%APPDATA%\LiveCallTranslate`），
  明文不落盘、不进日志、不进诊断包。
- 诊断导出自动脱敏（用户名、路径、凭据线索、IP/MAC；不含对话文本与录音）。
- 不修改系统默认音频设备、不禁用任何设备；设置改动前自动备份。
- 字幕与录音默认不保存。

## 构建

Windows + .NET Framework 4.8：运行 `build.bat`，产出单文件 `LiveCallTranslate.exe`
（内嵌 Logo 图标与界面图）。源码：`Program.cs`（控制/自检/验收）、`Ui.cs`（界面）、
`Audio.cs`（WASAPI 抓声与播放）、`GeminiLive.cs`（Live 双会话客户端）、
`Settings.cs`（DPAPI 设置存储）。

## 更新

https://github.com/softova/LiveCallTranslate/releases

## v1.0.0 实测（Win11 Build 26100 真机合成信号验收）

- 正常模式合成信号直通：PASS，转发延迟约 59–97 ms。
- 翻译中→英：PASS，首字幕约 1.0 秒、首合成音约 1.2 秒，虚拟麦收到英文合成音。
- 翻译英→中：PASS，首字幕约 1.5 秒、首合成音约 2.1 秒，中文译文完整。
- 无效 Key：明确报错断在 setup 段，不假报成功。
- 长会话：单会话 17 分钟、双会话 11 分钟无断连/限流；续传接力空窗约 0.3 秒。

未实现 / 未验证：模块档、离线档、本地合成音为占位；浏览器插件为第二期；
真通话抓声与真人耳麦双向待真人配合验证；签名式应用内自动更新未做
（当前检查更新打开 releases 页）；VB-CABLE 需手动装官方原包。

## v1.0.1 修复（启动闪退）

- 修复主窗口构造时 TrackBar/CheckBox 透明背景抛异常导致的打开闪退
  （窗口出现前崩溃、无任何提示）。
- 全局异常捕获：出错写 `%APPDATA%\LiveCallTranslate\crash.log` 并弹窗提示，
  不再无声闪退；自绘控件、定时器、模式切换、设置保存全部加防御。
- 新增 `--paint-test` 强制绘制验收（主界面+设置+字幕窗）。
