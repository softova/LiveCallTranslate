// GeminiLive.cs - Gemini Live (BidiGenerateContent) streaming translation client.
//
// Target: .NET Framework 4.8, C# 7.3 (csc).
// References: System.dll, System.Core.dll, System.Net.WebSockets.dll,
//             System.Web.Extensions.dll
// Example:
//   csc /target:library /langversion:7.3 /r:System.dll /r:System.Core.dll
//       /r:System.Net.WebSockets.dll /r:System.Web.Extensions.dll GeminiLive.cs
//
// Protocol (verified on real hardware, see prototype/live_test.py):
//   wss://generativelanguage.googleapis.com/ws/google.ai.generativelanguage
//       .v1beta.GenerativeService.BidiGenerateContent
//   Header: x-goog-api-key: <key>   (key is never logged; see Sanitize)
//   Setup:  translationConfig + input/output transcription +
//           contextWindowCompression + sessionResumption
//   Input:  realtimeInput.audio, base64 PCM16 mono 16 kHz, 100 ms packets.
//           A silence stream is sent whenever no microphone audio arrives,
//           which keeps the session alive and lets the model flush its tail.
//   Output: serverContent transcriptions + modelTurn inlineData,
//           base64 PCM16 mono 24 kHz continuous stream (silence-padded;
//           pure-silence packets are gated out before the Audio24k event).
//
// Threading: Start/Stop/SendAudio48k may be called from any thread.
// Events are raised on background threads; subscribers must marshal to
// their UI thread themselves. A throwing subscriber cannot kill the session.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace LiveCallTranslate
{
    public class LiveSession : IDisposable
    {
        private const string WsUrl =
            "wss://generativelanguage.googleapis.com/ws/google.ai.generativelanguage" +
            ".v1beta.GenerativeService.BidiGenerateContent";

        private const int InputRate = 16000;
        private const int PacketSamples16k = 320;           // 20 ms @ 16 kHz（v1.2 延迟优化：原100ms）
        private const int MaxQueuedPackets = 250;           // 5 s of audio @20ms
        private const int MaxReconnects = 3;
        private const int ConnectTimeoutMs = 15000;
        private const int SetupTimeoutMs = 20000;

        // Output silence gate: a packet is silence when both peak and RMS are
        // below these. Hangover keeps passing packets briefly after speech so
        // word tails / reverb are not chopped.
        private const float SilencePeak = 0.008f;
        private const float SilenceRms = 0.0015f;
        private const int HangoverSamples24k = 3600;        // 150 ms @ 24 kHz

        // Input speech detection for first-audio latency measurement.
        private const float SpeechPeak = 0.02f;
        private const float SpeechRms = 0.005f;
        private const double UtteranceGapSeconds = 1.0;

        private static readonly byte[] SilencePacketPcm = new byte[PacketSamples16k * 2];
        private static readonly string SilencePacketJson = BuildAudioJson(SilencePacketPcm);

        private readonly string _apiKey;
        private readonly string _targetLangCode;
        public readonly bool IsVertex;
        string EndpointUrl { get { return IsVertex ? VertexWsUrl : WsUrl; } }
        private const string VertexWsUrl =
            "wss://us-central1-aiplatform.googleapis.com/ws/google.cloud.aiplatform" +
            ".v1beta1.LlmBidiService/BidiGenerateContent";

        /// <summary>Model id without the "models/" prefix. Read at each
        /// (re)connect, so changing it takes effect on the next reconnect.</summary>
        public string ModelName = "gemini-4-live-translate";

        /// <summary>Incremental input (source language) transcript fragment.</summary>
        public event Action<string> InputTranscript;
        /// <summary>Incremental output (translated) transcript fragment.</summary>
        public event Action<string> OutputTranscript;
        /// <summary>Mono float samples at 24000 Hz, silence-gated.</summary>
        public event Action<float[]> Audio24k;
        /// <summary>"connecting" / "ready" / "reconnecting" / "closed".</summary>
        public event Action<string> Status;
        /// <summary>(stage, message); stage: connect/setup/send/recv/quota.
        /// The message never contains the API key.</summary>
        public event Action<string, string> Error;

        private volatile bool _running;
        private volatile bool _ready;
        private volatile bool _disposed;
        private volatile string _resumeHandle;
        private int _generation;                            // Interlocked
        private long _audioBytesReceived;                   // Interlocked
        private double _lastFirstAudioMs = -1;              // Interlocked.Exchange

        private readonly object _stateLock = new object();
        private CancellationTokenSource _cts;
        private ClientWebSocket _ws;

        // Bounded send queue of PCM16 packets (drop-oldest when full).
        private readonly object _queueLock = new object();
        private readonly Queue<byte[]> _sendQueue = new Queue<byte[]>();

        // 48 kHz -> 16 kHz accumulator state (guarded by _accLock).
        private readonly object _accLock = new object();
        private readonly float[] _acc = new float[PacketSamples16k];
        private int _accCount;
        private float _phaseSum;
        private int _phase;

        // Latency measurement state (guarded by _latencyLock).
        private readonly object _latencyLock = new object();
        private long _lastSpeechInputTick;
        private long _utteranceStartTick;
        private bool _awaitingFirstAudio;

        private int _hangoverLeft;                          // receiver thread only

        public LiveSession(string apiKey, string targetLangCode)
            : this(apiKey, targetLangCode, false) { }
        public LiveSession(string apiKey, string targetLangCode, bool isVertex)
        {
            _apiKey = (apiKey ?? "").Trim();
            _targetLangCode = string.IsNullOrEmpty(targetLangCode) ? "en" : targetLangCode;
            IsVertex = isVertex;
            if (isVertex)
                ModelName = "publishers/google/models/gemini-3.5-live-translate-preview";
        }

        public bool IsReady { get { return _ready; } }

        /// <summary>Total output PCM bytes received, before silence gating.</summary>
        public long AudioBytesReceived { get { return Interlocked.Read(ref _audioBytesReceived); } }

        /// <summary>Milliseconds from the first non-silent input packet of the
        /// most recent utterance to its first non-silent output audio, or -1
        /// if not measured yet.</summary>
        public double LastFirstAudioMs
        {
            get { return Interlocked.CompareExchange(ref _lastFirstAudioMs, 0, 0); }
        }

        // ------------------------------------------------------------ public

        /// <summary>Start connecting in the background. No-op if already running.</summary>
        public void Start()
        {
            CancellationTokenSource cts;
            int gen;
            lock (_stateLock)
            {
                if (_disposed || _running) return;
                _running = true;
                _ready = false;
                _resumeHandle = null;
                gen = Interlocked.Increment(ref _generation);
                cts = new CancellationTokenSource();
                _cts = cts;
            }
            ClearQueue();
            lock (_accLock) { _accCount = 0; _phase = 0; _phaseSum = 0f; }
            lock (_latencyLock)
            {
                _lastSpeechInputTick = 0;
                _utteranceStartTick = 0;
                _awaitingFirstAudio = false;
            }
            EnsureTls12();
            Task.Run(() => RunAsync(gen, cts.Token));
        }

        /// <summary>Stop the session. Safe to call repeatedly, from any thread.
        /// Does not block waiting for the background worker to unwind.</summary>
        public void Stop()
        {
            CancellationTokenSource cts;
            ClientWebSocket ws;
            lock (_stateLock)
            {
                if (!_running && _cts == null) return;
                _running = false;
                _ready = false;
                Interlocked.Increment(ref _generation);   // invalidate worker
                cts = _cts; _cts = null;
                ws = _ws; _ws = null;
            }
            if (cts != null) { try { cts.Cancel(); } catch { } }
            if (ws != null) { try { ws.Abort(); } catch { } }
            ClearQueue();
            FireStatus("closed");
            // cts is deliberately not disposed here: the worker may still be
            // registering on its token. It is small and becomes garbage once
            // the worker exits.
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Stop();
        }

        /// <summary>Feed mono float samples at 48000 Hz (any chunk size).
        /// Downsampled to 16 kHz, packetised into 100 ms PCM16 packets and
        /// queued for sending. Never blocks the caller: if the bounded queue
        /// is full the oldest packet is dropped. Audio fed while stopped is
        /// discarded; audio fed while (re)connecting is queued (up to 5 s).</summary>
        public void SendAudio48k(float[] mono48k)
        {
            if (mono48k == null || mono48k.Length == 0 || !_running || _disposed) return;

            List<byte[]> packets = null;
            lock (_accLock)
            {
                for (int i = 0; i < mono48k.Length; i++)
                {
                    // Box-average groups of 3 samples (48k -> 16k). Simple,
                    // but adequate anti-aliasing for speech.
                    _phaseSum += mono48k[i];
                    if (++_phase < 3) continue;
                    _phase = 0;
                    _acc[_accCount++] = _phaseSum / 3f;
                    _phaseSum = 0f;
                    if (_accCount == PacketSamples16k)
                    {
                        if (packets == null) packets = new List<byte[]>();
                        packets.Add(ToPcm16(_acc, PacketSamples16k));
                        _accCount = 0;
                    }
                }
            }
            if (packets == null) return;
            for (int i = 0; i < packets.Count; i++)
            {
                NoteInputPacket(packets[i]);
                Enqueue(packets[i]);
            }
        }

        // ------------------------------------------------------------ worker

        private sealed class ConnResult
        {
            public bool ReachedReady;
            public bool GoAway;
            public bool Fatal;          // do not reconnect (quota / auth)
            public string Stage;        // error stage, null if clean close
            public string Message;
        }

        private async Task RunAsync(int gen, CancellationToken ct)
        {
            int failures = 0;
            try
            {
                while (IsCurrent(gen) && !ct.IsCancellationRequested)
                {
                    FireStatusIfCurrent(gen, failures == 0 ? "connecting" : "reconnecting");
                    ConnResult result = await RunOneConnectionAsync(gen, ct).ConfigureAwait(false);

                    if (!IsCurrent(gen) || ct.IsCancellationRequested) return;
                    if (result.ReachedReady) failures = 0;

                    if (result.Fatal)
                    {
                        FireErrorIfCurrent(gen, result.Stage ?? "recv", result.Message ?? "fatal error");
                        break;
                    }
                    if (result.GoAway && result.Stage == null && result.ReachedReady)
                    {
                        // Server asked us to move to a new connection; the
                        // resumption handle (if any) is already stored.
                        // Brief pause so a pathological goAway loop cannot
                        // hammer the endpoint.
                        await DelayQuiet(1000, ct).ConfigureAwait(false);
                        continue;
                    }
                    failures++;
                    if (result.Stage != null)
                        FireErrorIfCurrent(gen, result.Stage, result.Message ?? "connection lost");
                    if (failures > MaxReconnects)
                    {
                        FireErrorIfCurrent(gen, "connect",
                            "giving up after " + MaxReconnects + " reconnect attempts");
                        break;
                    }
                    // Exponential backoff: 1 s, 2 s, 4 s.
                    await DelayQuiet(1000 << (failures - 1), ct).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) { /* stopping */ }
            catch (Exception ex)
            {
                FireErrorIfCurrent(gen, "recv", Sanitize(ex.Message, _apiKey));
            }
            finally
            {
                if (IsCurrent(gen))
                {
                    lock (_stateLock) { _running = false; _ready = false; _cts = null; _ws = null; }
                    FireStatus("closed");
                }
            }
        }

        private async Task<ConnResult> RunOneConnectionAsync(int gen, CancellationToken ct)
        {
            var result = new ConnResult();
            var ws = new ClientWebSocket();
            // KeepAliveInterval 默认值即可（实测显式设置曾导致 setup 无响应）
            try { ws.Options.SetRequestHeader("x-goog-api-key", _apiKey); }
            catch (Exception ex)
            {
                result.Fatal = true; result.Stage = "connect";
                result.Message = Sanitize(ex.Message, _apiKey);
                try { ws.Dispose(); } catch { }
                return result;
            }
            lock (_stateLock) { if (IsCurrent(gen)) _ws = ws; }

            var connCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            Task sender = null;
            bool usedHandle = !string.IsNullOrEmpty(_resumeHandle);
            try
            {
                await ws.ConnectAsync(new Uri(EndpointUrl), ct).ConfigureAwait(false);

                string setup = BuildSetupJson(ModelName, _targetLangCode, _resumeHandle);
                await SendTextAsync(ws, setup, connCts.Token).ConfigureAwait(false);

                await ReceiveLoopAsync(ws, gen, connCts.Token, result, () =>
                {
                    if (sender == null)
                        sender = Task.Run(() => SendLoopAsync(ws, gen, connCts.Token, result));
                }).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                if (!ct.IsCancellationRequested && IsCurrent(gen) && result.Stage == null)
                {
                    // Connect/setup timeout (our own timers), not a Stop().
                    result.Stage = result.ReachedReady ? "recv" : "connect";
                    result.Message = result.ReachedReady
                        ? "receive cancelled"
                        : "connect timed out after " + ConnectTimeoutMs + " ms";
                }
            }
            catch (Exception ex)
            {
                // Do not overwrite a stage already recorded by the sender
                // (it aborts the socket, which surfaces here as an exception).
                if (IsCurrent(gen) && !ct.IsCancellationRequested && result.Stage == null)
                    ClassifyException(ex, result, result.ReachedReady ? "recv" : "connect");
            }
            finally
            {
                if (IsCurrent(gen)) _ready = false;
                try { connCts.Cancel(); } catch { }
                try { ws.Abort(); } catch { }
            }
            if (sender != null)
            {
                try { await sender.ConfigureAwait(false); } catch { }
            }
            try { ws.Dispose(); } catch { }
            try { connCts.Dispose(); } catch { }
            lock (_stateLock) { if (ReferenceEquals(_ws, ws)) _ws = null; }
            if (IsCurrent(gen))
            {
                ClearQueue();   // queued audio is stale by the time we reconnect
                // A rejected resumption handle must not poison every retry.
                if (usedHandle && !result.ReachedReady && !result.Fatal)
                    _resumeHandle = null;
            }
            return result;
        }

        private async Task ReceiveLoopAsync(ClientWebSocket ws, int gen,
                                            CancellationToken ct, ConnResult result,
                                            Action onReady = null)
        {
            var buffer = new byte[65536];
            var serializer = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            CancellationTokenSource setupCts =
                CancellationTokenSource.CreateLinkedTokenSource(ct);
            setupCts.CancelAfter(SetupTimeoutMs);
            try
            {
                while (IsCurrent(gen) && !ct.IsCancellationRequested)
                {
                    byte[] message;
                    WebSocketMessageType type;
                    using (var ms = new MemoryStream())
                    {
                        WebSocketReceiveResult r;
                        do
                        {
                            CancellationToken token = result.ReachedReady ? ct : setupCts.Token;
                            r = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), token)
                                        .ConfigureAwait(false);
                            if (r.MessageType == WebSocketMessageType.Close)
                            {
                                string reason = Sanitize(
                                    (r.CloseStatus.HasValue ? ((int)r.CloseStatus.Value) + " " : "") +
                                    (r.CloseStatusDescription ?? ""), _apiKey).Trim();
                                if (!result.GoAway && IsCurrent(gen) && !ct.IsCancellationRequested)
                                {
                                    result.Stage = IsQuotaText(reason) ? "quota"
                                        : (result.ReachedReady ? "recv" : "setup");
                                    result.Message = "closed by server" +
                                        (reason.Length > 0 ? ": " + reason : "");
                                    if (result.Stage == "quota") result.Fatal = true;
                                }
                                return;
                            }
                            ms.Write(buffer, 0, r.Count);
                        } while (!r.EndOfMessage);
                        message = ms.ToArray();
                        type = r.MessageType;
                    }
                    // 服务器消息可能是二进制帧（实测 setupComplete 为 Binary），
                    // 内容仍是 JSON 文本，两种帧都解析。
                    if (message.Length == 0) continue;

                    Dictionary<string, object> root;
                    try
                    {
                        root = serializer.DeserializeObject(
                            Encoding.UTF8.GetString(message)) as Dictionary<string, object>;
                    }
                    catch { continue; }   // ignore unparseable frames
                    if (root == null || !IsCurrent(gen)) continue;

                    if (HandleMessage(root, gen, result))
                    {
                        // setupComplete just arrived: stop the setup timer so
                        // it cannot cancel a later receive.
                        if (setupCts != null) { setupCts.Dispose(); setupCts = null; }
                        if (onReady != null) { var cb = onReady; onReady = null; cb(); }
                    }
                    if (result.GoAway || result.Fatal || result.Stage != null) return;
                }
            }
            catch (OperationCanceledException)
            {
                if (!ct.IsCancellationRequested && IsCurrent(gen) && !result.ReachedReady)
                {
                    result.Stage = "setup";
                    result.Message = "setup timed out after " + SetupTimeoutMs + " ms";
                }
                else if (!ct.IsCancellationRequested && IsCurrent(gen) && result.Stage == null)
                {
                    result.Stage = "recv";
                    result.Message = "receive cancelled";
                }
            }
            finally
            {
                if (setupCts != null) setupCts.Dispose();
            }
        }

        /// <summary>Returns true when this message was setupComplete.</summary>
        private bool HandleMessage(Dictionary<string, object> root, int gen, ConnResult result)
        {
            if (root.ContainsKey("setupComplete"))
            {
                result.ReachedReady = true;
                _ready = true;
                FireStatusIfCurrent(gen, "ready");
                return true;
            }

            object v;
            if (root.TryGetValue("sessionResumptionUpdate", out v))
            {
                var upd = v as Dictionary<string, object>;
                if (upd != null)
                {
                    object h, resumable;
                    bool ok = !upd.TryGetValue("resumable", out resumable) ||
                              !(resumable is bool) || (bool)resumable;
                    if (ok && upd.TryGetValue("newHandle", out h) && h is string &&
                        ((string)h).Length > 0)
                        _resumeHandle = (string)h;
                }
            }

            if (root.ContainsKey("goAway"))
            {
                result.GoAway = true;
                return false;
            }

            if (root.TryGetValue("error", out v))
            {
                var err = v as Dictionary<string, object>;
                string message = err != null ? GetString(err, "message") : null;
                string status = err != null ? GetString(err, "status") : null;
                object codeObj;
                int code = 0;
                if (err != null && err.TryGetValue("code", out codeObj) && codeObj != null)
                {
                    try { code = Convert.ToInt32(codeObj, CultureInfo.InvariantCulture); }
                    catch { }
                }
                string text = Sanitize(
                    ((code != 0 ? code + " " : "") + (status ?? "") + " " + (message ?? "")).Trim(),
                    _apiKey);
                if (code == 429 || IsQuotaText(text))
                {
                    result.Stage = "quota";
                    result.Fatal = true;    // retrying immediately cannot help
                }
                else
                {
                    result.Stage = result.ReachedReady ? "recv" : "setup";
                    // Auth / bad-request errors will not fix themselves.
                    if (code == 400 || code == 401 || code == 403) result.Fatal = true;
                }
                result.Message = text.Length > 0 ? text : "server error";
                return false;
            }

            if (root.TryGetValue("serverContent", out v))
            {
                var sc = v as Dictionary<string, object>;
                if (sc != null)
                {
                    HandleServerContent(sc);
                }
            }
            return false;
        }

        private void HandleServerContent(Dictionary<string, object> sc)
        {
            object v;
            if (sc.TryGetValue("inputTranscription", out v))
            {
                string t = GetString(v as Dictionary<string, object>, "text");
                if (!string.IsNullOrEmpty(t)) FireText(InputTranscript, t);
            }
            if (sc.TryGetValue("outputTranscription", out v))
            {
                string t = GetString(v as Dictionary<string, object>, "text");
                if (!string.IsNullOrEmpty(t)) FireText(OutputTranscript, t);
            }
            if (sc.TryGetValue("modelTurn", out v))
            {
                var turn = v as Dictionary<string, object>;
                object partsObj;
                if (turn != null && turn.TryGetValue("parts", out partsObj))
                {
                    // JavaScriptSerializer 数组可能是 ArrayList 或 object[]
                    var parts = partsObj as System.Collections.IList;
                    if (parts != null)
                    {
                        for (int i = 0; i < parts.Count; i++)
                        {
                            var part = parts[i] as Dictionary<string, object>;
                            if (part == null) continue;
                            object inlineObj;
                            if (part.TryGetValue("inlineData", out inlineObj))
                            {
                                string data = GetString(
                                    inlineObj as Dictionary<string, object>, "data");
                                if (!string.IsNullOrEmpty(data)) HandleAudioData(data);
                            }
                            string text = GetString(part, "text");
                            if (!string.IsNullOrEmpty(text)) FireText(OutputTranscript, text);
                        }
                    }
                }
            }
            object tc;
            if (sc.TryGetValue("turnComplete", out tc) && tc is bool && (bool)tc)
            {
                lock (_latencyLock) { _awaitingFirstAudio = false; }
            }
        }

        private void HandleAudioData(string base64)
        {
            byte[] pcm;
            try { pcm = Convert.FromBase64String(base64); }
            catch { return; }
            if (pcm.Length < 2) return;
            Interlocked.Add(ref _audioBytesReceived, pcm.Length);

            int samples = pcm.Length / 2;
            var floats = new float[samples];
            double sumSq = 0;
            float peak = 0f;
            for (int i = 0; i < samples; i++)
            {
                short s = (short)(pcm[i * 2] | (pcm[i * 2 + 1] << 8));
                float f = s / 32768f;
                floats[i] = f;
                sumSq += (double)f * f;
                float a = f < 0 ? -f : f;
                if (a > peak) peak = a;
            }
            double rms = Math.Sqrt(sumSq / samples);
            bool silent = peak < SilencePeak && rms < SilenceRms;

            if (!silent)
            {
                _hangoverLeft = HangoverSamples24k;
                NoteFirstOutputAudio();
                FireAudio(floats);
            }
            else if (_hangoverLeft > 0)
            {
                _hangoverLeft -= samples;
                FireAudio(floats);
            }
            // else: pure silence padding from the model - gated out.
        }

        private async Task SendLoopAsync(ClientWebSocket ws, int gen,
                                         CancellationToken ct, ConnResult result)
        {
            try
            {
                while (IsCurrent(gen) && !ct.IsCancellationRequested)
                {
                    if (!_ready || ws.State != WebSocketState.Open)
                    {
                        await Task.Delay(20, ct).ConfigureAwait(false);
                        continue;
                    }
                    byte[] packet = Dequeue(20);    // null => send silence (20ms pacing)
                    string json = packet == null ? SilencePacketJson : BuildAudioJson(packet);
                    await SendTextAsync(ws, json, ct).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) { /* connection ending */ }
            catch (Exception ex)
            {
                if (IsCurrent(gen) && !ct.IsCancellationRequested && result.Stage == null)
                {
                    result.Stage = IsQuotaText(ex.Message) ? "quota" : "send";
                    result.Message = Sanitize(ex.Message, _apiKey);
                    if (result.Stage == "quota") result.Fatal = true;
                }
                // Unblock the receiver so the reconnect logic takes over.
                try { ws.Abort(); } catch { }
            }
        }

        // ------------------------------------------------------------ helpers

        private bool IsCurrent(int gen)
        {
            return _running && Volatile.Read(ref _generation) == gen;
        }

        private static async Task DelayQuiet(int ms, CancellationToken ct)
        {
            try { await Task.Delay(ms, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { }
        }

        private static Task SendTextAsync(ClientWebSocket ws, string text, CancellationToken ct)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            return ws.SendAsync(new ArraySegment<byte>(bytes),
                                WebSocketMessageType.Text, true, ct);
        }

        private void ClassifyException(Exception ex, ConnResult result, string defaultStage)
        {
            string message = Sanitize(ex.Message, _apiKey);
            if (IsQuotaText(message) || IsQuotaText(ex.ToString()))
            {
                result.Stage = "quota";
                result.Fatal = true;
            }
            else
            {
                result.Stage = defaultStage;
            }
            result.Message = message;
        }

        private static bool IsQuotaText(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            return text.IndexOf("429", StringComparison.Ordinal) >= 0 ||
                   text.IndexOf("RESOURCE_EXHAUSTED", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   text.IndexOf("quota", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private void NoteInputPacket(byte[] pcm)
        {
            int samples = pcm.Length / 2;
            double sumSq = 0;
            float peak = 0f;
            for (int i = 0; i < samples; i++)
            {
                float f = ((short)(pcm[i * 2] | (pcm[i * 2 + 1] << 8))) / 32768f;
                sumSq += (double)f * f;
                float a = f < 0 ? -f : f;
                if (a > peak) peak = a;
            }
            double rms = Math.Sqrt(sumSq / samples);
            if (peak <= SpeechPeak && rms <= SpeechRms) return;

            long now = Stopwatch.GetTimestamp();
            lock (_latencyLock)
            {
                double gap = _lastSpeechInputTick == 0
                    ? double.MaxValue
                    : (now - _lastSpeechInputTick) / (double)Stopwatch.Frequency;
                if (gap > UtteranceGapSeconds)
                {
                    _utteranceStartTick = now;
                    _awaitingFirstAudio = true;
                }
                _lastSpeechInputTick = now;
            }
        }

        private void NoteFirstOutputAudio()
        {
            long now = Stopwatch.GetTimestamp();
            lock (_latencyLock)
            {
                if (!_awaitingFirstAudio || _utteranceStartTick == 0) return;
                _awaitingFirstAudio = false;
                double ms = (now - _utteranceStartTick) * 1000.0 / Stopwatch.Frequency;
                Interlocked.Exchange(ref _lastFirstAudioMs, ms);
            }
        }

        private void Enqueue(byte[] packet)
        {
            lock (_queueLock)
            {
                while (_sendQueue.Count >= MaxQueuedPackets) _sendQueue.Dequeue();
                _sendQueue.Enqueue(packet);
                Monitor.Pulse(_queueLock);
            }
        }

        private byte[] Dequeue(int timeoutMs)
        {
            lock (_queueLock)
            {
                if (_sendQueue.Count == 0) Monitor.Wait(_queueLock, timeoutMs);
                return _sendQueue.Count > 0 ? _sendQueue.Dequeue() : null;
            }
        }

        private void ClearQueue()
        {
            lock (_queueLock) { _sendQueue.Clear(); Monitor.PulseAll(_queueLock); }
        }

        private static byte[] ToPcm16(float[] samples, int count)
        {
            var pcm = new byte[count * 2];
            for (int i = 0; i < count; i++)
            {
                float f = samples[i];
                if (f > 1f) f = 1f;
                else if (f < -1f) f = -1f;
                short s = (short)Math.Round(f * 32767f);
                pcm[i * 2] = (byte)(s & 0xFF);
                pcm[i * 2 + 1] = (byte)((s >> 8) & 0xFF);
            }
            return pcm;
        }

        // Event firing: copy the delegate, isolate subscriber exceptions.
        private void FireStatus(string status)
        {
            Action<string> h = Status;
            if (h == null) return;
            try { h(status); } catch { }
        }

        private void FireStatusIfCurrent(int gen, string status)
        {
            if (IsCurrent(gen)) FireStatus(status);
        }

        private void FireErrorIfCurrent(int gen, string stage, string message)
        {
            if (!IsCurrent(gen)) return;
            Action<string, string> h = Error;
            if (h == null) return;
            try { h(stage, Sanitize(message, _apiKey)); } catch { }
        }

        private static void FireText(Action<string> handler, string text)
        {
            if (handler == null) return;
            try { handler(text); } catch { }
        }

        private void FireAudio(float[] samples)
        {
            Action<float[]> h = Audio24k;
            if (h == null) return;
            try { h(samples); } catch { }
        }

        // ------------------------------------------------------- wire format

        internal static string BuildSetupJson(string model, string targetLang, string handle)
        {
            string m = string.IsNullOrEmpty(model) ? "gemini-4-live-translate" : model.Trim();
            if (!m.StartsWith("models/", StringComparison.Ordinal) &&
                !m.StartsWith("projects/", StringComparison.Ordinal) &&
                !m.StartsWith("publishers/", StringComparison.Ordinal)) m = "models/" + m;
            string resumption = string.IsNullOrEmpty(handle)
                ? "{}"
                : "{\"handle\":\"" + EscapeJson(handle) + "\"}";
            // 简体中文靠 targetLanguageCode=zh-CN（调用方映射）+ 字幕繁转简兜底；
            // 不加未验通的 systemInstruction，避免 setup 被拒断 B 路。
            return "{\"setup\":{" +
                "\"model\":\"" + EscapeJson(m) + "\"," +
                "\"generationConfig\":{" +
                    "\"responseModalities\":[\"AUDIO\"]," +
                    "\"translationConfig\":{" +
                        "\"targetLanguageCode\":\"" + EscapeJson(targetLang ?? "en") + "\"," +
                        "\"echoTargetLanguage\":false}}," +
                "\"inputAudioTranscription\":{}," +
                "\"outputAudioTranscription\":{}," +
                "\"contextWindowCompression\":{" +
                    "\"triggerTokens\":50000,\"slidingWindow\":{\"targetTokens\":4000}}," +
                "\"sessionResumption\":" + resumption +
                "}}";
        }

        private static string BuildAudioJson(byte[] pcm)
        {
            return "{\"realtimeInput\":{\"audio\":{\"data\":\"" +
                   Convert.ToBase64String(pcm) +
                   "\",\"mimeType\":\"audio/pcm;rate=16000\"}}}";
        }

        internal static string EscapeJson(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder(s.Length + 8);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20)
                            sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else
                            sb.Append(c);
                        break;
                }
            }
            return sb.ToString();
        }

        internal static string GetString(Dictionary<string, object> dict, string key)
        {
            if (dict == null) return null;
            object v;
            return dict.TryGetValue(key, out v) ? v as string : null;
        }

        /// <summary>Remove the API key (and anything key-shaped) from text that
        /// may reach logs, events or return values; truncate for safety.</summary>
        internal static string Sanitize(string text, string apiKey)
        {
            if (string.IsNullOrEmpty(text)) return "";
            string s = text;
            if (!string.IsNullOrEmpty(apiKey)) s = s.Replace(apiKey, "[redacted]");
            s = Regex.Replace(s, @"AIza[0-9A-Za-z_\-]{10,}", "[redacted]");
            if (s.Length > 500) s = s.Substring(0, 500) + "...";
            return s;
        }

        internal static void EnsureTls12()
        {
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            }
            catch { }
        }
    }

    /// <summary>Synchronous handshake probe: connects, sends the real setup
    /// message and waits for setupComplete. Consumes one short-lived session.
    /// Safe to call from a UI thread (all awaits use ConfigureAwait(false)),
    /// but it blocks for up to timeoutMs, so prefer a background thread.</summary>
    public static class LiveProbe
    {
        private const string WsUrl =
            "wss://generativelanguage.googleapis.com/ws/google.ai.generativelanguage" +
            ".v1beta.GenerativeService.BidiGenerateContent";

        /// <returns>"ok model=... setup_ms=..." on success, otherwise an error
        /// description. Never contains the API key.</returns>
        public static string TestKey(string apiKey, int timeoutMs)
        { return TestKey(apiKey, timeoutMs, false); }
        public static string TestKey(string apiKey, int timeoutMs, bool isVertex)
        {
            if (string.IsNullOrEmpty(apiKey)) return "error: empty api key";
            if (timeoutMs <= 0) timeoutMs = 10000;
            LiveSession.EnsureTls12();
            try
            {
                Task<string> task = Task.Run(() => ProbeAsync(apiKey, timeoutMs, isVertex));
                // ProbeAsync enforces timeoutMs itself; the extra margin only
                // guards against a wedged socket stack.
                if (!task.Wait(timeoutMs + 5000))
                    return "error: timeout after " + timeoutMs + " ms";
                return task.Result;
            }
            catch (AggregateException ae)
            {
                Exception inner = ae.InnerException ?? ae;
                return "error: " + LiveSession.Sanitize(inner.Message, apiKey);
            }
            catch (Exception ex)
            {
                return "error: " + LiveSession.Sanitize(ex.Message, apiKey);
            }
        }

        private static async Task<string> ProbeAsync(string apiKey, int timeoutMs, bool isVertex)
        {
            var sw = Stopwatch.StartNew();
            using (var ws = new ClientWebSocket())
            using (var cts = new CancellationTokenSource(timeoutMs))
            {
                try
                {
                    ws.Options.SetRequestHeader("x-goog-api-key", apiKey);
                    await ws.ConnectAsync(new Uri(isVertex
                        ? "wss://us-central1-aiplatform.googleapis.com/ws/google.cloud.aiplatform.v1beta1.LlmBidiService/BidiGenerateContent"
                        : WsUrl), cts.Token).ConfigureAwait(false);

                    string setup = LiveSession.BuildSetupJson(
                        isVertex ? "publishers/google/models/gemini-3.5-live-translate-preview"
                                 : "gemini-4-live-translate", "en", null);
                    byte[] bytes = Encoding.UTF8.GetBytes(setup);
                    await ws.SendAsync(new ArraySegment<byte>(bytes),
                                       WebSocketMessageType.Text, true, cts.Token)
                            .ConfigureAwait(false);

                    var serializer = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                    var buffer = new byte[65536];
                    while (true)
                    {
                        string text;
                        using (var ms = new MemoryStream())
                        {
                            WebSocketReceiveResult r;
                            do
                            {
                                r = await ws.ReceiveAsync(
                                        new ArraySegment<byte>(buffer), cts.Token)
                                    .ConfigureAwait(false);
                                if (r.MessageType == WebSocketMessageType.Close)
                                {
                                    string reason = LiveSession.Sanitize(
                                        (r.CloseStatus.HasValue
                                            ? ((int)r.CloseStatus.Value) + " " : "") +
                                        (r.CloseStatusDescription ?? ""), apiKey).Trim();
                                    return "error: closed by server" +
                                           (reason.Length > 0 ? ": " + reason : "");
                                }
                                ms.Write(buffer, 0, r.Count);
                            } while (!r.EndOfMessage);
                            text = Encoding.UTF8.GetString(ms.ToArray());
                        }

                        Dictionary<string, object> root = null;
                        try { root = serializer.DeserializeObject(text) as Dictionary<string, object>; }
                        catch { }
                        if (root == null) continue;

                        if (root.ContainsKey("setupComplete"))
                        {
                            try
                            {
                                using (var closeCts = new CancellationTokenSource(2000))
                                {
                                    await ws.CloseAsync(WebSocketCloseStatus.NormalClosure,
                                                        "probe done", closeCts.Token)
                                            .ConfigureAwait(false);
                                }
                            }
                            catch { try { ws.Abort(); } catch { } }
                            return "ok model=" + (isVertex ? "gemini-3.5-live-translate-preview(Vertex)" : "gemini-4-live-translate") + " setup_ms=" +
                                   sw.ElapsedMilliseconds.ToString(CultureInfo.InvariantCulture);
                        }

                        object v;
                        if (root.TryGetValue("error", out v))
                        {
                            var err = v as Dictionary<string, object>;
                            string message = err != null
                                ? LiveSession.GetString(err, "message") : null;
                            string status = err != null
                                ? LiveSession.GetString(err, "status") : null;
                            object codeObj;
                            string code = "";
                            if (err != null && err.TryGetValue("code", out codeObj) &&
                                codeObj != null)
                                code = Convert.ToString(codeObj, CultureInfo.InvariantCulture);
                            string text2 = LiveSession.Sanitize(
                                (code + " " + (status ?? "") + " " + (message ?? "")).Trim(),
                                apiKey);
                            bool quota = code == "429" ||
                                text2.IndexOf("RESOURCE_EXHAUSTED",
                                              StringComparison.OrdinalIgnoreCase) >= 0;
                            return "error: " + (quota ? "quota " : "") +
                                   (text2.Length > 0 ? text2 : "server error");
                        }
                        // sessionResumptionUpdate etc.: keep waiting.
                    }
                }
                catch (OperationCanceledException)
                {
                    try { ws.Abort(); } catch { }
                    return "error: timeout after " + timeoutMs + " ms";
                }
                catch (Exception ex)
                {
                    try { ws.Abort(); } catch { }
                    string message = LiveSession.Sanitize(ex.Message, apiKey);
                    bool quota = message.IndexOf("429", StringComparison.Ordinal) >= 0 ||
                        message.IndexOf("RESOURCE_EXHAUSTED",
                                        StringComparison.OrdinalIgnoreCase) >= 0;
                    return "error: " + (quota ? "quota " : "connect ") + message;
                }
            }
        }
    }
}
