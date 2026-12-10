using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

// 应用内自动更新：查 GitHub Release -> 下载 exe + sha256.txt 校验 ->
// 替换自身并重启；校验失败绝不替换，替换失败回滚旧版。
namespace LiveCallTranslate
{
    static class Updater
    {
        public class ReleaseInfo
        {
            public string Version = "";
            public string ExeUrl = "";
            public string ShaUrl = "";
            public string Error = "";
        }

        public static int CompareVersion(string a, string b)
        {
            Version va, vb;
            if (!Version.TryParse((a ?? "").Trim().TrimStart('v', 'V'), out va)) va = new Version(0, 0);
            if (!Version.TryParse((b ?? "").Trim().TrimStart('v', 'V'), out vb)) vb = new Version(0, 0);
            return va.CompareTo(vb);
        }

        public static string Sha256Hex(byte[] data)
        {
            using (var sha = SHA256.Create())
            {
                byte[] h = sha.ComputeHash(data);
                var sb = new StringBuilder();
                foreach (byte x in h) sb.Append(x.ToString("x2"));
                return sb.ToString();
            }
        }

        public static bool VerifySha256(byte[] data, string expectedHex)
        {
            if (data == null || string.IsNullOrEmpty(expectedHex)) return false;
            string exp = expectedHex.Trim().ToLowerInvariant();
            // sha256.txt 可能含文件名，只取第一个 64 位十六进制串
            foreach (string tok in exp.Split(new[] { ' ', '\t', '\r', '\n' },
                                             StringSplitOptions.RemoveEmptyEntries))
                if (tok.Length == 64) { exp = tok; break; }
            return string.Equals(Sha256Hex(data), exp, StringComparison.OrdinalIgnoreCase);
        }

        static byte[] Download(string url)
        {
            ServicePointManager.SecurityProtocol =
                SecurityProtocolType.Tls12 | SecurityProtocolType.Tls11;
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = "LiveCallTranslate-Updater";
            req.Timeout = 120000;
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var st = resp.GetResponseStream())
            using (var ms = new MemoryStream())
            {
                st.CopyTo(ms);
                return ms.ToArray();
            }
        }

        public static ReleaseInfo CheckLatest()
        {
            var info = new ReleaseInfo();
            try
            {
                byte[] raw = Download(
                    "https://api.github.com/repos/softova/LiveCallTranslate/releases/latest");
                var ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                var root = ser.Deserialize<Dictionary<string, object>>(
                    Encoding.UTF8.GetString(raw));
                object tag;
                if (root.TryGetValue("tag_name", out tag) && tag != null)
                    info.Version = tag.ToString().TrimStart('v', 'V');
                object assets;
                if (root.TryGetValue("assets", out assets))
                {
                    foreach (object a in (IEnumerable)assets)
                    {
                        var ad = a as Dictionary<string, object>;
                        if (ad == null) continue;
                        object name, url;
                        if (!ad.TryGetValue("name", out name) ||
                            !ad.TryGetValue("browser_download_url", out url)) continue;
                        string n = name.ToString();
                        if (n.Equals("LiveCallTranslate.exe", StringComparison.OrdinalIgnoreCase))
                            info.ExeUrl = url.ToString();
                        else if (n.Equals("sha256.txt", StringComparison.OrdinalIgnoreCase))
                            info.ShaUrl = url.ToString();
                    }
                }
                // Release 无附件时回退仓库 main 分支文件（同样 SHA256 校验）
                if (string.IsNullOrEmpty(info.ExeUrl))
                    info.ExeUrl = "https://raw.githubusercontent.com/softova/" +
                                  "LiveCallTranslate/main/LiveCallTranslate.exe";
                if (string.IsNullOrEmpty(info.ShaUrl))
                    info.ShaUrl = "https://raw.githubusercontent.com/softova/" +
                                  "LiveCallTranslate/main/sha256.txt";
            }
            catch (Exception ex) { info.Error = Redact.Clean(ex.Message); }
            return info;
        }

        // 下载+校验+替换+重启。成功返回 ""（进程随后退出重启），失败返回原因且旧版完好。
        public static string DownloadAndApply(ReleaseInfo info)
        {
            try
            {
                if (string.IsNullOrEmpty(info.ExeUrl) || string.IsNullOrEmpty(info.ShaUrl))
                    return "Release 缺少 exe 或 sha256.txt，未更新";
                byte[] exe = Download(info.ExeUrl);
                string shaText = Encoding.UTF8.GetString(Download(info.ShaUrl));
                if (!VerifySha256(exe, shaText))
                    return "SHA256 校验失败，已放弃更新（旧版未动）";
                string self = Process.GetCurrentProcess().MainModule.FileName;
                string dir = Path.GetDirectoryName(self);
                string tmpNew = Path.Combine(dir, "LiveCallTranslate.new.exe");
                string oldBak = Path.Combine(dir, "LiveCallTranslate.old.exe");
                File.WriteAllBytes(tmpNew, exe);
                try { if (File.Exists(oldBak)) File.Delete(oldBak); } catch { }
                File.Move(self, oldBak);          // 运行中 exe 可改名
                try
                {
                    File.Move(tmpNew, self);
                }
                catch
                {
                    File.Move(oldBak, self);      // 回滚
                    throw;
                }
                Process.Start(self);
                return "";
            }
            catch (Exception ex)
            {
                return "更新失败（旧版保留）：" + Redact.Clean(ex.Message);
            }
        }

        public static void CleanupOld()
        {
            try
            {
                string self = Process.GetCurrentProcess().MainModule.FileName;
                string oldBak = Path.Combine(Path.GetDirectoryName(self),
                                             "LiveCallTranslate.old.exe");
                if (File.Exists(oldBak)) File.Delete(oldBak);
            }
            catch { }
        }
    }
}
