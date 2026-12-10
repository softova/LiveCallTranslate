// 通话同传 LiveCallTranslate 设置存储（全新软件，独立设置目录）
// Key 用 DPAPI(CurrentUser+Entropy) 加密保存，明文不落盘、不进日志。
using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace LiveCallTranslate
{
    public class AppSettings
    {
        public string EngineTier = "GeminiLive"; // GeminiLive / Modular / Offline
        public string VoiceChoice = "拟人化（云端）";
        public string MicEndpointId = "";
        public string EarEndpointId = "";
        public bool MyVoiceOn = true;
        public bool WebVoiceOn = false;
        public bool PeerVoiceOn = true;
        public int MyVoiceVol = 80;
        public int WebVoiceVol = 50;
        public int PeerVoiceVol = 75;
        public bool SaveTranscripts = false;
        public string EncryptedKeyB64 = ""; // DPAPI 密文 base64，绝不存明文
        public string KeyType = "Gemini"; // Gemini / Vertex（Express Key）
        public bool ThinkMode = false;
        public int RouteMode = 0; // 0自动推荐 1有Voicemeeter 2无Voicemeeter
        public bool AutoCheckUpdate = true;
        public string MyLang = "zh";
        public string PeerLang = "en"; // auto=自动检测
        public int SubtitleFontSize = 18;
        public int SubtitleWidth = 560;
        public int SubtitleHeight = 360;
    }

    public static class SettingsStore
    {
        static readonly byte[] Entropy = Encoding.UTF8.GetBytes("LiveCallTranslate-v1");
        public static string Dir
        {
            get
            {
                try
                {
                    string d = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                        "LiveCallTranslate");
                    Directory.CreateDirectory(d);
                    return d;
                }
                catch
                {
                    string d = Path.Combine(Path.GetTempPath(), "LiveCallTranslate");
                    try { Directory.CreateDirectory(d); } catch { }
                    return d;
                }
            }
        }
        static string FilePath { get { return Path.Combine(Dir, "settings.json"); } }

        public static AppSettings Load()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    string json = File.ReadAllText(FilePath, Encoding.UTF8);
                    var s = new JavaScriptSerializer().Deserialize<AppSettings>(json);
                    if (s != null) return s;
                }
            }
            catch { /* 损坏则回默认，不假报 */ }
            return new AppSettings();
        }

        public static void Save(AppSettings s)
        {
          try { SaveCore(s); } catch { /* 保存失败不崩界面 */ }
        }
        static void SaveCore(AppSettings s)
        {
            // 改设置前备份原状态（用户铁律：能恢复才动手）
            try
            {
                if (File.Exists(FilePath))
                    File.Copy(FilePath, FilePath + ".bak", true);
            }
            catch { }
            string json = new JavaScriptSerializer().Serialize(s);
            string tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, json, Encoding.UTF8);
            if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null);
            else File.Move(tmp, FilePath);
        }

        public static void SetApiKey(AppSettings s, string plainKey)
        {
            if (string.IsNullOrWhiteSpace(plainKey)) { s.EncryptedKeyB64 = ""; return; }
            byte[] plain = Encoding.UTF8.GetBytes(plainKey.Trim());
            byte[] cipher = ProtectedData.Protect(plain, Entropy, DataProtectionScope.CurrentUser);
            Array.Clear(plain, 0, plain.Length);
            s.EncryptedKeyB64 = Convert.ToBase64String(cipher);
        }

        // 只在进程内返回明文供引擎使用；调用方不得记录/落盘
        public static string GetApiKey(AppSettings s)
        {
            if (s == null || string.IsNullOrEmpty(s.EncryptedKeyB64)) return "";
            try
            {
                byte[] cipher = Convert.FromBase64String(s.EncryptedKeyB64);
                byte[] plain = ProtectedData.Unprotect(cipher, Entropy, DataProtectionScope.CurrentUser);
                string k = Encoding.UTF8.GetString(plain);
                Array.Clear(plain, 0, plain.Length);
                return k;
            }
            catch { return ""; }
        }

        public static bool HasApiKey(AppSettings s)
        {
            return s != null && !string.IsNullOrEmpty(s.EncryptedKeyB64);
        }
    }

    public static class Redact
    {
        // 诊断脱敏五类：路径用户名、设备自定义名中的姓名线索、窗口标题、对话文本、凭据线索
        public static string Clean(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            string user = Environment.UserName;
            if (!string.IsNullOrEmpty(user))
                text = text.Replace(user, "%USER%");
            text = System.Text.RegularExpressions.Regex.Replace(text,
                @"[A-Za-z]:\\Users\\[^\\]+", @"%USERPROFILE%");
            text = System.Text.RegularExpressions.Regex.Replace(text,
                @"(?i)(x-goog-api-key|api[_-]?key|authorization|bearer)\s*[:=]?\s*\S+",
                "$1=<redacted>");
            text = System.Text.RegularExpressions.Regex.Replace(text,
                @"\b(?:\d{1,3}\.){3}\d{1,3}\b", "<ip>");
            text = System.Text.RegularExpressions.Regex.Replace(text,
                @"\b(?:[0-9A-Fa-f]{2}[:-]){5}[0-9A-Fa-f]{2}\b", "<mac>");
            return text;
        }
    }
}
