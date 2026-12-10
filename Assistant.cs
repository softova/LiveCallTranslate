using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Web.Script.Serialization;

// 思考模式：通用 Gemini 模型（带 Google 搜索工具）理解/查询后，
// 用对方语言合成语音。Live Translate 模型本身只翻译、无思考，
// 故思考路走 generateContent + TTS 模型两步。
namespace LiveCallTranslate
{
    static class AssistantClient
    {
        public class Result
        {
            public string Text = "";
            public float[] Audio48k;
            public string Error = "";
        }

        static string PostJson(string url, string key, string body, bool vertex)
        {
            ServicePointManager.SecurityProtocol =
                SecurityProtocolType.Tls12 | SecurityProtocolType.Tls11;
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "POST";
            req.ContentType = "application/json";
            req.Timeout = 30000;
            if (!vertex) req.Headers["x-goog-api-key"] = key;
            byte[] bytes = Encoding.UTF8.GetBytes(body);
            req.ContentLength = bytes.Length;
            using (var st = req.GetRequestStream()) st.Write(bytes, 0, bytes.Length);
            try
            {
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var rd = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    return rd.ReadToEnd();
            }
            catch (WebException ex)
            {
                string detail = "";
                try
                {
                    using (var rd = new StreamReader(ex.Response.GetResponseStream(), Encoding.UTF8))
                        detail = rd.ReadToEnd();
                }
                catch { }
                throw new Exception("HTTP " + (ex.Response != null
                    ? ((int)((HttpWebResponse)ex.Response).StatusCode).ToString() : "?") +
                    " " + (detail.Length > 300 ? detail.Substring(0, 300) : detail));
            }
        }

        static string Endpoint(string model, string key, bool vertex)
        {
            if (vertex)
                return "https://aiplatform.googleapis.com/v1/publishers/google/models/" +
                       model + ":generateContent?key=" + Uri.EscapeDataString(key);
            return "https://generativelanguage.googleapis.com/v1beta/models/" +
                   model + ":generateContent";
        }

        static List<object> Parts(string json)
        {
            var ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            var root = ser.Deserialize<Dictionary<string, object>>(json);
            var parts = new List<object>();
            object cands;
            if (root == null || !root.TryGetValue("candidates", out cands)) return parts;
            foreach (object c in (IEnumerable)cands)
            {
                var cd = c as Dictionary<string, object>;
                object content;
                if (cd == null || !cd.TryGetValue("content", out content)) continue;
                var ctd = content as Dictionary<string, object>;
                object ps;
                if (ctd == null || !ctd.TryGetValue("parts", out ps)) continue;
                foreach (object p in (IEnumerable)ps) parts.Add(p);
            }
            return parts;
        }

        // 提问 -> 对方语言回答文本 + 48k 合成音
        public static Result Ask(string key, bool vertex, string question,
                                 string peerLangName, string myLangName)
        {
            var r = new Result();
            try
            {
                string prompt =
                    "You are a helpful assistant in a live phone call. The user asked " +
                    "(in " + myLangName + "): \"" + question + "\". " +
                    "Answer briefly and naturally in " + peerLangName +
                    " only, 1-3 short sentences, suitable to be spoken aloud to the " +
                    "other party. Use search for current facts (weather, news, time) " +
                    "when needed. Do not mention that you are an AI or add explanations.";
                var ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                var body = new Dictionary<string, object>
                {
                    { "contents", new[] { new Dictionary<string, object> {
                        { "parts", new[] { new Dictionary<string, object> {
                            { "text", prompt } } } } } } },
                    { "tools", new[] { new Dictionary<string, object> {
                        { "google_search", new Dictionary<string, object>() } } } },
                };
                string json = null; Exception lastErr = null;
                foreach (string m in new[] { "gemini-flash-latest",
                                             "gemini-flash-lite-latest",
                                             "gemini-3.5-flash-lite" })
                {
                    try
                    {
                        json = PostJson(Endpoint(m, key, vertex), key,
                                        ser.Serialize(body), vertex);
                        break;
                    }
                    catch (Exception ex) { lastErr = ex; }
                }
                if (json == null) throw lastErr;
                var sb = new StringBuilder();
                foreach (object p in Parts(json))
                {
                    var pd = p as Dictionary<string, object>;
                    object t;
                    if (pd != null && pd.TryGetValue("text", out t) && t != null)
                        sb.Append(t.ToString());
                }
                r.Text = sb.ToString().Trim();
                if (r.Text.Length == 0) { r.Error = "模型无回答"; return r; }

                // TTS 合成（24k PCM -> 48k）
                string[] ttsModels = vertex
                    ? new[] { "gemini-2.5-flash-preview-tts" }
                    : new[] { "gemini-3.8-flash-lite-tts", "gemini-2.5-flash-preview-tts" };
                Exception last = null;
                foreach (string m in ttsModels)
                {
                    try
                    {
                        var tbody = new Dictionary<string, object>
                        {
                            { "contents", new[] { new Dictionary<string, object> {
                                { "parts", new[] { new Dictionary<string, object> {
                                    { "text", "Say naturally in " + peerLangName +
                                              ": " + r.Text } } } } } } },
                            { "generationConfig", new Dictionary<string, object> {
                                { "responseModalities", new[] { "AUDIO" } },
                                { "speechConfig", new Dictionary<string, object> {
                                    { "voiceConfig", new Dictionary<string, object> {
                                        { "prebuiltVoiceConfig",
                                          new Dictionary<string, object> {
                                              { "voiceName", "Kore" } } } } } } } } },
                        };
                        string tjson = PostJson(Endpoint(m, key, vertex), key,
                                                ser.Serialize(tbody), vertex);
                        foreach (object p in Parts(tjson))
                        {
                            var pd = p as Dictionary<string, object>;
                            object inline;
                            if (pd == null || !pd.TryGetValue("inlineData", out inline)) continue;
                            var id = inline as Dictionary<string, object>;
                            object data;
                            if (id == null || !id.TryGetValue("data", out data)) continue;
                            byte[] pcm = Convert.FromBase64String(data.ToString());
                            var f24 = new float[pcm.Length / 2];
                            for (int i = 0; i < f24.Length; i++)
                                f24[i] = BitConverter.ToInt16(pcm, i * 2) / 32768f;
                            r.Audio48k = AudioUtil.Resample(f24, 24000, 48000);
                            return r;
                        }
                        last = new Exception("TTS 无音频返回");
                    }
                    catch (Exception ex) { last = ex; }
                }
                r.Error = "TTS 失败: " + (last != null ? last.Message : "?");
                return r;
            }
            catch (Exception ex)
            {
                r.Error = Redact.Clean(ex.Message);
                return r;
            }
        }
    }
}
