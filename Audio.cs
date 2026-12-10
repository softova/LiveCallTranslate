// Audio.cs - LiveCallTranslate audio core (WASAPI, no external dependencies)
// .NET Framework 4.8, C# 7.3, csc-compilable as a single file.
//
// Design notes (from prototype Probe.cs / Probe2.cs, README stage 1+2):
//  - Event-driven shared mode, 10 ms buffer/periodicity first; on failure a
//    FRESH IAudioClient is activated for the next attempt (a failed Initialize
//    poisons the client), then periodicity=0, then mix format, then polling.
//  - Process loopback: ActivateAudioInterfaceAsync("VAD\Process_Loopback"),
//    completion handler implements IAgileObject and activation happens on an
//    MTA worker thread, otherwise it returns 0x8000000E.
//  - VB-CABLE may replay stale ring-buffer audio into a fresh capture stream,
//    so the first captured packet after every (re)start is discarded.
//  - Internal format everywhere on the public surface: mono float, 48000 Hz.
//    Endpoint format is requested as float32/48k/stereo with
//    AUTOCONVERTPCM|SRC_DEFAULT_QUALITY when it differs from the mix format;
//    any remaining rate difference is handled by a streaming linear resampler.
//  - Capture/render pipelines run on dedicated MTA background threads; the
//    Frames callback fires on the capture thread, never on a UI thread.
//  - Device invalidation (AUDCLNT_E_DEVICE_INVALIDATED and friends) triggers
//    an automatic pipeline rebuild, at most 3 consecutive times, with
//    interruptible backoff. LastError always carries the last failure.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace LiveCallTranslate
{
    // =====================================================================
    // Public surface
    // =====================================================================

    public class EndpointInfo
    {
        public string Id;
        public string Name;
        public bool IsRender;
        public int State; // DEVICE_STATE_*: 1=ACTIVE 2=DISABLED 4=NOTPRESENT 8=UNPLUGGED

        public override string ToString()
        {
            return string.Format("{0} [{1}] ({2}, state={3})",
                Name, Id, IsRender ? "render" : "capture", State);
        }
    }

    // One audio session on a capture endpoint (who is recording from it).
    public class CaptureSessionInfo
    {
        public int Pid;
        public string ProcessName; // e.g. "chrome", null when unknown
        public int State;          // AudioSessionState: 0=inactive 1=active 2=expired
    }

    public static class AudioDevices
    {
        // Enumerate sessions recording from a capture endpoint via
        // IAudioSessionManager2. Returns null on failure (caller must show
        // "detection failed", never guess occupied/not-occupied).
        public static List<CaptureSessionInfo> ListCaptureSessions(string endpointId)
        {
            IMMDeviceEnumerator en = null;
            IMMDevice dev = null;
            IAudioSessionManager2 mgr = null;
            IAudioSessionEnumerator sessions = null;
            try
            {
                en = Wasapi.CreateEnumerator();
                int hr = en.GetDevice(endpointId, out dev);
                if (hr != 0 || dev == null) return null;
                Guid iid = typeof(IAudioSessionManager2).GUID;
                object iface;
                hr = dev.Activate(ref iid, 23 /*CLSCTX_ALL*/, IntPtr.Zero, out iface);
                if (hr != 0 || iface == null) return null;
                mgr = (IAudioSessionManager2)iface;
                hr = mgr.GetSessionEnumerator(out sessions);
                if (hr != 0 || sessions == null) return null;
                int count;
                if (sessions.GetCount(out count) != 0) return null;
                var result = new List<CaptureSessionInfo>();
                for (int i = 0; i < count; i++)
                {
                    IAudioSessionControl ctl = null;
                    try
                    {
                        if (sessions.GetSession(i, out ctl) != 0 || ctl == null) continue;
                        var ctl2 = ctl as IAudioSessionControl2;
                        if (ctl2 == null) continue;
                        uint pid; int state;
                        if (ctl2.GetProcessId(out pid) != 0) continue;
                        if (ctl.GetState(out state) != 0) state = 0;
                        string name = null;
                        try
                        {
                            using (var proc = System.Diagnostics.Process.GetProcessById((int)pid))
                                name = proc.ProcessName;
                        }
                        catch { }
                        result.Add(new CaptureSessionInfo
                        { Pid = (int)pid, ProcessName = name, State = state });
                    }
                    catch { }
                    finally { Wasapi.Release(ctl); }
                }
                return result;
            }
            catch { return null; }
            finally
            {
                Wasapi.Release(sessions);
                Wasapi.Release(mgr);
                Wasapi.Release(dev);
                Wasapi.Release(en);
            }
        }

        // Active endpoints only. render=true: playback, render=false: recording.
        public static List<EndpointInfo> ListEndpoints(bool render)
        {
            return Wasapi.Enumerate(render, Wasapi.DEVICE_STATE_ACTIVE);
        }

        // Searches both flows and all device states, so a stale/unplugged id
        // still resolves (check State). Returns null when unknown.
        public static EndpointInfo FindById(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            foreach (bool render in new[] { true, false })
            {
                foreach (EndpointInfo info in Wasapi.Enumerate(render, Wasapi.DEVICE_STATE_ALL))
                {
                    if (string.Equals(info.Id, id, StringComparison.OrdinalIgnoreCase))
                        return info;
                }
            }
            return null;
        }

        // VB-CABLE playback endpoint ("CABLE Input ..."), null when absent.
        public static EndpointInfo FindCableInput()
        {
            return FindByName(true, "CABLE Input");
        }

        // VB-CABLE recording endpoint ("CABLE Output ..."), null when absent.
        public static EndpointInfo FindCableOutput()
        {
            return FindByName(false, "CABLE Output");
        }

        // All endpoints including disabled/unplugged (repair detection).
        public static List<EndpointInfo> ListAllEndpoints(bool render)
        {
            return Wasapi.Enumerate(render, Wasapi.DEVICE_STATE_ALL);
        }

        // VB-CABLE endpoint in ANY state (active/disabled/...), null when the
        // driver is not installed at all. Distinguishes "disabled" from "missing".
        public static EndpointInfo FindCableAny(bool render)
        {
            string contains = render ? "CABLE Input" : "CABLE Output";
            foreach (EndpointInfo info in ListAllEndpoints(render))
            {
                if (info.Name != null &&
                    info.Name.IndexOf(contains, StringComparison.OrdinalIgnoreCase) >= 0)
                    return info;
            }
            return null;
        }

        // Default endpoint for one exact role (0=console 1=multimedia 2=communications).
        public static EndpointInfo DefaultEndpointRole(bool render, int role)
        {
            IMMDeviceEnumerator en = null;
            IMMDevice dev = null;
            try
            {
                en = Wasapi.CreateEnumerator();
                int hr = en.GetDefaultAudioEndpoint(render ? 0 : 1, role, out dev);
                if (hr == 0 && dev != null)
                    return Wasapi.ToInfo(dev, render);
                return null;
            }
            catch { return null; }
            finally { Wasapi.Release(dev); Wasapi.Release(en); }
        }

        // Default endpoint for the console role, falling back to multimedia
        // then communications. Null when there is no default device.
        public static EndpointInfo DefaultEndpoint(bool render)
        {
            foreach (int role in new[] { 0, 1, 2 })
            {
                var e = DefaultEndpointRole(render, role);
                if (e != null) return e;
            }
            return null;
        }

        static EndpointInfo FindByName(bool render, string contains)
        {
            foreach (EndpointInfo info in ListEndpoints(render))
            {
                if (info.Name != null &&
                    info.Name.IndexOf(contains, StringComparison.OrdinalIgnoreCase) >= 0)
                    return info;
            }
            return null;
        }
    }

    // Capture from an endpoint (microphone / CABLE Output; a render endpoint
    // id is captured in WASAPI loopback mode) or from a process tree
    // (INCLUDE) / everything except a process tree (EXCLUDE, the degradation
    // path that keeps our own TTS out of the capture).
    //
    // Frames delivers mono float @48000 Hz, one callback per WASAPI packet
    // (typically ~10 ms = 480 frames; silent packets are delivered as zeros so
    // downstream timing stays continuous). The first packet after each
    // (re)start is dropped and not counted. LevelRms is a smoothed recent RMS
    // for meters; Peak is peak-hold since Start; TotalFrames/NonZeroRatio are
    // cumulative since Start (delivered 48k frames, |sample| > 1e-4).
    public class CaptureStream : IDisposable
    {
        public event Action<float[]> Frames;

        readonly string _endpointId;   // null for process capture
        readonly int _pid;             // 0 for endpoint capture
        readonly bool _excludeTree;

        readonly ManualResetEventSlim _stopEvent = new ManualResetEventSlim(false);
        readonly object _gate = new object();
        Thread _thread;
        volatile bool _stopRequested;
        volatile bool _disposed;

        string _lastError;
        double _levelRms;
        double _peak;
        long _totalFrames;
        long _nonZeroFrames;

        CaptureStream(string endpointId, int pid, bool excludeTree)
        {
            _endpointId = endpointId;
            _pid = pid;
            _excludeTree = excludeTree;
        }

        public static CaptureStream ForEndpoint(string endpointId)
        {
            if (string.IsNullOrEmpty(endpointId))
                throw new ArgumentException("endpointId is empty", "endpointId");
            return new CaptureStream(endpointId, 0, false);
        }

        public static CaptureStream ForProcess(int pid, bool excludeTree)
        {
            if (pid <= 0) throw new ArgumentOutOfRangeException("pid");
            return new CaptureStream(null, pid, excludeTree);
        }

        public double LevelRms { get { return Volatile.Read(ref _levelRms); } }
        public double Peak { get { return Volatile.Read(ref _peak); } }
        public long TotalFrames { get { return Interlocked.Read(ref _totalFrames); } }
        public double NonZeroRatio
        {
            get
            {
                long total = Interlocked.Read(ref _totalFrames);
                return total > 0 ? (double)Interlocked.Read(ref _nonZeroFrames) / total : 0.0;
            }
        }
        public bool IsRunning
        {
            get { Thread t = _thread; return t != null && t.IsAlive; }
        }
        public string LastError { get { return Volatile.Read(ref _lastError); } }

        // Non-blocking: the pipeline is built on the worker thread. If the
        // device is missing/invalidated the worker retries (max 3 rebuilds)
        // and then stops with LastError set; poll IsRunning/LastError.
        public void Start()
        {
            lock (_gate)
            {
                if (_disposed) throw new ObjectDisposedException("CaptureStream");
                if (IsRunning) return;
                _stopRequested = false;
                _stopEvent.Reset();
                Volatile.Write(ref _lastError, null);
                Volatile.Write(ref _levelRms, 0.0);
                Volatile.Write(ref _peak, 0.0);
                Interlocked.Exchange(ref _totalFrames, 0);
                Interlocked.Exchange(ref _nonZeroFrames, 0);
                _thread = new Thread(WorkerMain);
                _thread.IsBackground = true;
                _thread.Name = "LiveCallTranslate.Capture";
                _thread.SetApartmentState(ApartmentState.MTA);
                _thread.Start();
            }
        }

        // Signals the worker and waits up to 3 s. Safe to call from inside a
        // Frames handler (does not join itself) and safe to call repeatedly.
        public void Stop()
        {
            Thread t;
            lock (_gate)
            {
                _stopRequested = true;
                _stopEvent.Set();
                t = _thread;
            }
            if (t != null && t.IsAlive && t != Thread.CurrentThread)
            {
                if (!t.Join(3000))
                    SetError("capture stop timed out (worker still alive)");
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            Stop();
            _disposed = true;
            if (!IsRunning)
            {
                try { _stopEvent.Dispose(); } catch { }
            }
            // If the worker is somehow still alive its wait handles are left
            // undisposed on purpose; they are reclaimed with the process.
        }

        void SetError(string message)
        {
            Volatile.Write(ref _lastError, message);
        }

        void WorkerMain()
        {
            int consecutiveFailures = 0;
            while (!_stopRequested)
            {
                CapturePipeline pipe = null;
                long pipelineStartMs = Environment.TickCount;
                try
                {
                    pipe = BuildPipeline();
                    RunPipeline(pipe);
                    break; // clean stop requested
                }
                catch (Exception ex)
                {
                    if (_stopRequested) break;
                    // A pipeline that ran stably for a while earns a fresh
                    // rebuild budget; a flapping one does not.
                    if (unchecked(Environment.TickCount - (int)pipelineStartMs) > 5000)
                        consecutiveFailures = 0;
                    consecutiveFailures++;
                    SetError(string.Format("capture failure {0} (max 3 rebuilds): {1}",
                        consecutiveFailures, ex.Message));
                    if (consecutiveFailures > 3) break;
                    // Interruptible backoff: 300 / 600 / 1200 ms.
                    int backoffMs = 300 << (consecutiveFailures - 1);
                    if (_stopEvent.Wait(backoffMs)) break;
                }
                finally
                {
                    if (pipe != null) pipe.Dispose();
                }
            }
            Volatile.Write(ref _levelRms, 0.0);
        }

        CapturePipeline BuildPipeline()
        {
            bool loopback = false;
            if (_endpointId != null)
            {
                EndpointInfo info = AudioDevices.FindById(_endpointId);
                if (info == null)
                    throw new AudioHrException(Wasapi.AUDCLNT_E_DEVICE_INVALIDATED,
                        "capture endpoint not found: " + _endpointId);
                loopback = info.IsRender; // render endpoint -> loopback capture
            }

            // Attempt ladder: event 10 ms first, polling last. Every attempt
            // activates a fresh client (failed Initialize poisons the client).
            var attempts = new List<InitAttempt>();
            attempts.Add(new InitAttempt(true, false, 10, true));
            attempts.Add(new InitAttempt(true, false, 10, false));
            if (_endpointId != null)
            {
                attempts.Add(new InitAttempt(true, true, 10, true));
                attempts.Add(new InitAttempt(true, true, 10, false));
                attempts.Add(new InitAttempt(false, false, 100, false));
                attempts.Add(new InitAttempt(false, true, 100, false));
            }
            else
            {
                attempts.Add(new InitAttempt(false, false, 500, false));
            }

            Exception last = null;
            foreach (InitAttempt attempt in attempts)
            {
                if (_stopRequested) throw new OperationCanceledException("capture start cancelled");
                IAudioClient client = null;
                AutoResetEvent audioEvent = null;
                try
                {
                    client = _endpointId != null
                        ? Wasapi.ActivateEndpointById(_endpointId)
                        : Wasapi.ActivateProcessLoopback((uint)_pid, _excludeTree ? 1 : 0);

                    WasapiFmt fmt;
                    uint flags = loopback || _endpointId == null
                        ? Wasapi.AUDCLNT_STREAMFLAGS_LOOPBACK : 0;
                    Wasapi.InitializeClient(client, attempt, flags,
                        _endpointId == null, out fmt);

                    if (attempt.EventDriven)
                    {
                        audioEvent = new AutoResetEvent(false);
                        int hr = client.SetEventHandle(
                            audioEvent.SafeWaitHandle.DangerousGetHandle());
                        if (hr != 0)
                            throw new AudioHrException(hr, "capture SetEventHandle");
                    }

                    Guid iid = typeof(IAudioCaptureClient).GUID;
                    object service;
                    int hrService = client.GetService(ref iid, out service);
                    if (hrService != 0)
                        throw new AudioHrException(hrService, "capture GetService");

                    return new CapturePipeline(client, (IAudioCaptureClient)service,
                        fmt, audioEvent);
                }
                catch (Exception ex)
                {
                    last = ex;
                    if (audioEvent != null) audioEvent.Dispose();
                    Wasapi.Release(client);
                    // A vanished device will not come back within this ladder;
                    // go straight to the rebuild backoff instead.
                    AudioHrException hrEx = ex as AudioHrException;
                    if (hrEx != null && Wasapi.IsDeviceGone(hrEx.Hr)) throw;
                }
            }
            throw last ?? new Exception("capture pipeline build failed");
        }

        void RunPipeline(CapturePipeline pipe)
        {
            if (_stopRequested) return;
            int hr = pipe.Client.Start();
            if (hr != 0) throw new AudioHrException(hr, "capture Start");

            var resampler = new StreamingResampler(pipe.Format.SampleRate, 48000);
            bool dropFirstPacket = true; // stale VB-CABLE ring audio guard
            WaitHandle[] waitHandles = pipe.AudioEvent != null
                ? new WaitHandle[] { pipe.AudioEvent, _stopEvent.WaitHandle }
                : null;

            while (!_stopRequested)
            {
                if (waitHandles != null)
                {
                    // 10 ms timeout: if the event never fires (seen on some
                    // process-loopback paths) this degrades to 10 ms polling
                    // instead of adding up to 100 ms of latency.
                    WaitHandle.WaitAny(waitHandles, 10);
                }
                else if (_stopEvent.Wait(2))
                {
                    break;
                }
                if (_stopRequested) break;

                uint packetFrames;
                hr = pipe.Capture.GetNextPacketSize(out packetFrames);
                if (hr != 0)
                    throw new AudioHrException(hr, "capture GetNextPacketSize");

                while (packetFrames > 0 && !_stopRequested)
                {
                    IntPtr data;
                    uint frames, bufferFlags;
                    ulong devicePos, qpcPos;
                    hr = pipe.Capture.GetBuffer(out data, out frames, out bufferFlags,
                        out devicePos, out qpcPos);
                    if (hr == Wasapi.AUDCLNT_S_BUFFER_EMPTY) break;
                    if (hr != 0)
                        throw new AudioHrException(hr, "capture GetBuffer");
                    try
                    {
                        if (frames > 0)
                        {
                            if (dropFirstPacket)
                            {
                                dropFirstPacket = false;
                            }
                            else
                            {
                                float[] mono = pipe.Format.ReadMono(data, (int)frames,
                                    (bufferFlags & Wasapi.AUDCLNT_BUFFERFLAGS_SILENT) != 0);
                                float[] out48 = resampler.Process(mono);
                                if (out48.Length > 0)
                                {
                                    UpdateStats(out48);
                                    Deliver(out48);
                                }
                            }
                        }
                    }
                    finally
                    {
                        int hrRelease = pipe.Capture.ReleaseBuffer(frames);
                        if (hrRelease != 0 && !_stopRequested)
                            throw new AudioHrException(hrRelease, "capture ReleaseBuffer");
                    }
                    hr = pipe.Capture.GetNextPacketSize(out packetFrames);
                    if (hr != 0)
                        throw new AudioHrException(hr, "capture GetNextPacketSize");
                }
            }
        }

        void UpdateStats(float[] samples)
        {
            double sumSq = 0.0;
            double peak = 0.0;
            long nonZero = 0;
            for (int i = 0; i < samples.Length; i++)
            {
                double v = samples[i];
                sumSq += v * v;
                double a = Math.Abs(v);
                if (a > peak) peak = a;
                if (a > 0.0001) nonZero++;
            }
            double packetRms = Math.Sqrt(sumSq / samples.Length);
            double alpha = samples.Length / (samples.Length + 4800.0); // ~100 ms smoothing
            double prev = Volatile.Read(ref _levelRms);
            Volatile.Write(ref _levelRms, prev + alpha * (packetRms - prev));
            if (peak > Volatile.Read(ref _peak)) Volatile.Write(ref _peak, peak);
            Interlocked.Add(ref _totalFrames, samples.Length);
            Interlocked.Add(ref _nonZeroFrames, nonZero);
        }

        void Deliver(float[] samples)
        {
            if (_stopRequested) return;
            Action<float[]> handler = Frames;
            if (handler == null) return;
            try
            {
                handler(samples);
            }
            catch (Exception ex)
            {
                // A faulty consumer must not kill the capture pipeline.
                SetError("Frames handler exception: " + ex.Message);
            }
        }

        sealed class CapturePipeline : IDisposable
        {
            public readonly IAudioClient Client;
            public readonly IAudioCaptureClient Capture;
            public readonly WasapiFmt Format;
            public readonly AutoResetEvent AudioEvent;

            public CapturePipeline(IAudioClient client, IAudioCaptureClient capture,
                WasapiFmt format, AutoResetEvent audioEvent)
            {
                Client = client;
                Capture = capture;
                Format = format;
                AudioEvent = audioEvent;
            }

            public void Dispose()
            {
                try { Client.Stop(); } catch { }
                Wasapi.Release(Capture);
                Wasapi.Release(Client);
                if (AudioEvent != null) AudioEvent.Dispose();
            }
        }
    }

    // Render mono float @48000 Hz to a playback endpoint (typically CABLE
    // Input, i.e. the virtual microphone, or the real speakers for passthrough).
    //
    // Write() is thread-safe and may be called before Start() to prefill.
    // The ring holds ~2 s; on overflow the oldest samples are dropped. With
    // no data the device is fed silence. Gain (0..1.5, default 1) is applied
    // at render time and clamped. Underruns counts starvation episodes after
    // the first Write. DriftCorrections counts single frames dropped
    // (queue above ~400 ms) or repeated (queue below ~20 ms but non-empty
    // with a recently active producer), at most one frame per 480 rendered
    // frames (~0.1%), which covers crystal drift without audible artifacts.
    public class RenderStream : IDisposable
    {
        public double Gain = 1.0;

        const int RingCapacity = 48000 * 2; // ~2 s of mono 48k
        readonly string _endpointId;

        readonly float[] _ring = new float[RingCapacity];
        readonly object _ringGate = new object();
        int _ringHead;  // oldest sample
        int _ringCount;
        int _lastWriteTickMs; // Environment.TickCount of last Write
        bool _everWrote;

        readonly ManualResetEventSlim _stopEvent = new ManualResetEventSlim(false);
        readonly object _gate = new object();
        Thread _thread;
        volatile bool _stopRequested;
        volatile bool _disposed;

        string _lastError;
        double _levelRms;
        long _underruns;
        long _driftCorrections;

        // Pull-resampler / drift state, touched only by the worker thread
        // (except _phaseResetPending, set by ClearQueue).
        double _phase;          // fractional input position in [0,1)
        float _lastSample;
        int _repeatPending;
        int _framesSinceDrift;
        bool _inUnderrun;
        volatile bool _phaseResetPending;

        RenderStream(string endpointId)
        {
            _endpointId = endpointId;
        }

        public static RenderStream ForEndpoint(string endpointId)
        {
            if (string.IsNullOrEmpty(endpointId))
                throw new ArgumentException("endpointId is empty", "endpointId");
            return new RenderStream(endpointId);
        }

        public double LevelRms { get { return Volatile.Read(ref _levelRms); } }
        public int QueuedMs
        {
            get { lock (_ringGate) return _ringCount * 1000 / 48000; }
        }
        public long Underruns { get { return Interlocked.Read(ref _underruns); } }
        public long DriftCorrections { get { return Interlocked.Read(ref _driftCorrections); } }
        public bool IsRunning
        {
            get { Thread t = _thread; return t != null && t.IsAlive; }
        }
        public string LastError { get { return Volatile.Read(ref _lastError); } }

        public void Write(float[] mono48k)
        {
            if (mono48k == null || mono48k.Length == 0 || _disposed) return;
            lock (_ringGate)
            {
                int src = 0;
                int remaining = mono48k.Length;
                if (remaining >= RingCapacity)
                {
                    // Keep only the newest RingCapacity samples.
                    src = remaining - RingCapacity;
                    remaining = RingCapacity;
                    _ringHead = 0;
                    _ringCount = 0;
                }
                int overflow = _ringCount + remaining - RingCapacity;
                if (overflow > 0)
                {
                    _ringHead = (_ringHead + overflow) % RingCapacity;
                    _ringCount -= overflow;
                }
                int tail = (_ringHead + _ringCount) % RingCapacity;
                int first = Math.Min(remaining, RingCapacity - tail);
                Array.Copy(mono48k, src, _ring, tail, first);
                if (remaining > first)
                    Array.Copy(mono48k, src + first, _ring, 0, remaining - first);
                _ringCount += remaining;
                _everWrote = true;
                _lastWriteTickMs = Environment.TickCount;
            }
        }

        public void ClearQueue()
        {
            lock (_ringGate)
            {
                _ringHead = 0;
                _ringCount = 0;
            }
            _phaseResetPending = true;
        }

        // Non-blocking; pipeline build/rebuild happens on the worker thread
        // (max 3 consecutive rebuilds, then stops with LastError set).
        // Queued audio survives a rebuild.
        public void Start()
        {
            lock (_gate)
            {
                if (_disposed) throw new ObjectDisposedException("RenderStream");
                if (IsRunning) return;
                _stopRequested = false;
                _stopEvent.Reset();
                Volatile.Write(ref _lastError, null);
                Volatile.Write(ref _levelRms, 0.0);
                Interlocked.Exchange(ref _underruns, 0);
                Interlocked.Exchange(ref _driftCorrections, 0);
                _phase = 0.0;
                _lastSample = 0f;
                _repeatPending = 0;
                _framesSinceDrift = 0;
                _inUnderrun = false;
                _thread = new Thread(WorkerMain);
                _thread.IsBackground = true;
                _thread.Name = "LiveCallTranslate.Render";
                _thread.SetApartmentState(ApartmentState.MTA);
                _thread.Start();
            }
        }

        public void Stop()
        {
            Thread t;
            lock (_gate)
            {
                _stopRequested = true;
                _stopEvent.Set();
                t = _thread;
            }
            if (t != null && t.IsAlive && t != Thread.CurrentThread)
            {
                if (!t.Join(3000))
                    SetError("render stop timed out (worker still alive)");
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            Stop();
            _disposed = true;
            if (!IsRunning)
            {
                try { _stopEvent.Dispose(); } catch { }
            }
        }

        void SetError(string message)
        {
            Volatile.Write(ref _lastError, message);
        }

        void WorkerMain()
        {
            int consecutiveFailures = 0;
            while (!_stopRequested)
            {
                RenderPipeline pipe = null;
                long pipelineStartMs = Environment.TickCount;
                try
                {
                    pipe = BuildPipeline();
                    RunPipeline(pipe);
                    break;
                }
                catch (Exception ex)
                {
                    if (_stopRequested) break;
                    if (unchecked(Environment.TickCount - (int)pipelineStartMs) > 5000)
                        consecutiveFailures = 0;
                    consecutiveFailures++;
                    SetError(string.Format("render failure {0} (max 3 rebuilds): {1}",
                        consecutiveFailures, ex.Message));
                    if (consecutiveFailures > 3) break;
                    int backoffMs = 300 << (consecutiveFailures - 1);
                    if (_stopEvent.Wait(backoffMs)) break;
                }
                finally
                {
                    if (pipe != null) pipe.Dispose();
                }
            }
            Volatile.Write(ref _levelRms, 0.0);
        }

        RenderPipeline BuildPipeline()
        {
            EndpointInfo info = AudioDevices.FindById(_endpointId);
            if (info == null)
                throw new AudioHrException(Wasapi.AUDCLNT_E_DEVICE_INVALIDATED,
                    "render endpoint not found: " + _endpointId);
            if (!info.IsRender)
                throw new AudioHrException(Wasapi.AUDCLNT_E_WRONG_ENDPOINT_TYPE,
                    "endpoint is not a render endpoint: " + info.Name);

            var attempts = new List<InitAttempt>();
            attempts.Add(new InitAttempt(true, false, 10, true));
            attempts.Add(new InitAttempt(true, false, 10, false));
            attempts.Add(new InitAttempt(true, true, 10, true));
            attempts.Add(new InitAttempt(true, true, 10, false));
            attempts.Add(new InitAttempt(false, false, 20, false));
            attempts.Add(new InitAttempt(false, true, 20, false));

            Exception last = null;
            foreach (InitAttempt attempt in attempts)
            {
                if (_stopRequested) throw new OperationCanceledException("render start cancelled");
                IAudioClient client = null;
                AutoResetEvent audioEvent = null;
                try
                {
                    client = Wasapi.ActivateEndpointById(_endpointId);
                    WasapiFmt fmt;
                    Wasapi.InitializeClient(client, attempt, 0, false, out fmt);

                    if (attempt.EventDriven)
                    {
                        audioEvent = new AutoResetEvent(false);
                        int hr = client.SetEventHandle(
                            audioEvent.SafeWaitHandle.DangerousGetHandle());
                        if (hr != 0)
                            throw new AudioHrException(hr, "render SetEventHandle");
                    }

                    Guid iid = typeof(IAudioRenderClient).GUID;
                    object service;
                    int hrService = client.GetService(ref iid, out service);
                    if (hrService != 0)
                        throw new AudioHrException(hrService, "render GetService");

                    uint bufferFrames;
                    int hrBuffer = client.GetBufferSize(out bufferFrames);
                    if (hrBuffer != 0 || bufferFrames == 0)
                        throw new AudioHrException(hrBuffer, "render GetBufferSize");

                    return new RenderPipeline(client, (IAudioRenderClient)service,
                        fmt, audioEvent, (int)bufferFrames);
                }
                catch (Exception ex)
                {
                    last = ex;
                    if (audioEvent != null) audioEvent.Dispose();
                    Wasapi.Release(client);
                    AudioHrException hrEx = ex as AudioHrException;
                    if (hrEx != null && Wasapi.IsDeviceGone(hrEx.Hr)) throw;
                }
            }
            throw last ?? new Exception("render pipeline build failed");
        }

        void RunPipeline(RenderPipeline pipe)
        {
            if (_stopRequested) return;
            // Prefill the whole device buffer (queued audio or silence) before
            // Start, as in Probe2, so the first period is never a glitch.
            Fill(pipe, pipe.BufferFrames);
            int hr = pipe.Client.Start();
            if (hr != 0) throw new AudioHrException(hr, "render Start");

            WaitHandle[] waitHandles = pipe.AudioEvent != null
                ? new WaitHandle[] { pipe.AudioEvent, _stopEvent.WaitHandle }
                : null;

            while (!_stopRequested)
            {
                if (waitHandles != null)
                    WaitHandle.WaitAny(waitHandles, 10); // see capture: event-loss guard
                else if (_stopEvent.Wait(2))
                    break;
                if (_stopRequested) break;

                uint padding;
                hr = pipe.Client.GetCurrentPadding(out padding);
                if (hr != 0)
                    throw new AudioHrException(hr, "render GetCurrentPadding");
                int available = pipe.BufferFrames - (int)padding;
                if (available > 0)
                    Fill(pipe, available);
            }
        }

        // Pulls `frames` device-rate mono samples from the ring (silence when
        // starved), applies gain, writes them interleaved to the device.
        void Fill(RenderPipeline pipe, int frames)
        {
            if (_phaseResetPending)
            {
                _phase = 0.0;
                _repeatPending = 0;
                _phaseResetPending = false;
            }

            double gain = Volatile.Read(ref Gain);
            if (double.IsNaN(gain)) gain = 1.0;
            gain = Math.Max(0.0, Math.Min(1.5, gain));

            // GetBuffer first: if the device just died, queued samples are
            // not consumed and survive into the rebuilt pipeline.
            IntPtr data;
            int hr = pipe.Render.GetBuffer((uint)frames, out data);
            if (hr != 0)
                throw new AudioHrException(hr, "render GetBuffer");
            uint releaseFlags = Wasapi.AUDCLNT_BUFFERFLAGS_SILENT;
            try
            {
                float[] mono = new float[frames];
                double step = 48000.0 / pipe.Format.SampleRate;
                double sumSq = 0.0;
                int realSamples = 0;

                lock (_ringGate)
                {
                    for (int i = 0; i < frames; i++)
                    {
                        float sample;
                        bool isReal = false;
                        if (_repeatPending > 0)
                        {
                            sample = _lastSample;
                            _repeatPending--;
                            isReal = true;
                        }
                        else if (_ringCount == 0)
                        {
                            sample = 0f;
                            if (_everWrote && !_inUnderrun)
                            {
                                _inUnderrun = true;
                                Interlocked.Increment(ref _underruns);
                            }
                            _phase = 0.0;
                        }
                        else
                        {
                            _inUnderrun = false;
                            if (_ringCount >= 2)
                            {
                                float a = PeekLocked(0);
                                float b = PeekLocked(1);
                                sample = (float)(a + (b - a) * _phase);
                            }
                            else
                            {
                                sample = PeekLocked(0);
                            }
                            isReal = true;

                            _phase += step;
                            // Drift compensation, at most 1 frame per 480 output
                            // frames: drop when the queue is far above realtime
                            // water level, repeat when it is nearly empty while
                            // the producer is still active.
                            _framesSinceDrift++;
                            if (_framesSinceDrift >= 480)
                            {
                                _framesSinceDrift = 0;
                                int queuedMs = _ringCount * 1000 / 48000;
                                bool producerActive = _everWrote &&
                                    unchecked(Environment.TickCount - _lastWriteTickMs) < 500;
                                if (queuedMs > 400)
                                {
                                    _phase += 1.0; // drop one input frame
                                    Interlocked.Increment(ref _driftCorrections);
                                }
                                else if (queuedMs < 20 && producerActive)
                                {
                                    _repeatPending = 1; // repeat one frame
                                    Interlocked.Increment(ref _driftCorrections);
                                }
                            }
                            int consumed = (int)Math.Floor(_phase);
                            if (consumed > 0)
                            {
                                int drop = Math.Min(consumed, _ringCount);
                                _ringHead = (_ringHead + drop) % RingCapacity;
                                _ringCount -= drop;
                                _phase -= consumed;
                                if (_ringCount == 0) _phase = 0.0;
                            }
                        }
                        _lastSample = sample;
                        double v = sample * gain;
                        mono[i] = (float)v;
                        if (isReal)
                        {
                            realSamples++;
                            sumSq += v * v;
                        }
                    }
                }

                double packetRms = realSamples > 0 ? Math.Sqrt(sumSq / frames) : 0.0;
                double alpha = frames / (frames + pipe.Format.SampleRate / 10.0);
                double prev = Volatile.Read(ref _levelRms);
                Volatile.Write(ref _levelRms, prev + alpha * (packetRms - prev));

                if (realSamples > 0)
                {
                    pipe.Format.WriteMono(data, mono);
                    releaseFlags = 0;
                }
            }
            finally
            {
                int hrRelease = pipe.Render.ReleaseBuffer((uint)frames, releaseFlags);
                if (hrRelease != 0 && !_stopRequested)
                    throw new AudioHrException(hrRelease, "render ReleaseBuffer");
            }
        }

        float PeekLocked(int offset)
        {
            return _ring[(_ringHead + offset) % RingCapacity];
        }

        sealed class RenderPipeline : IDisposable
        {
            public readonly IAudioClient Client;
            public readonly IAudioRenderClient Render;
            public readonly WasapiFmt Format;
            public readonly AutoResetEvent AudioEvent;
            public readonly int BufferFrames;

            public RenderPipeline(IAudioClient client, IAudioRenderClient render,
                WasapiFmt format, AutoResetEvent audioEvent, int bufferFrames)
            {
                Client = client;
                Render = render;
                Format = format;
                AudioEvent = audioEvent;
                BufferFrames = bufferFrames;
            }

            public void Dispose()
            {
                try { Client.Stop(); } catch { }
                Wasapi.Release(Render);
                Wasapi.Release(Client);
                if (AudioEvent != null) AudioEvent.Dispose();
            }
        }
    }

    public static class AudioUtil
    {
        // -1 dBFS ceiling.
        public const double Ceiling = 0.8912509381337456;

        // Linear-interpolation resample of a mono buffer. Same rate returns a
        // copy. Output length is round(n * outRate / inRate), at least 1 for
        // non-empty input.
        public static float[] Resample(float[] input, int inRate, int outRate)
        {
            if (input == null) throw new ArgumentNullException("input");
            if (inRate <= 0) throw new ArgumentOutOfRangeException("inRate");
            if (outRate <= 0) throw new ArgumentOutOfRangeException("outRate");
            if (input.Length == 0) return new float[0];
            if (inRate == outRate)
            {
                float[] copy = new float[input.Length];
                Array.Copy(input, copy, input.Length);
                return copy;
            }
            int outLength = Math.Max(1,
                (int)Math.Round(input.Length * (double)outRate / inRate));
            float[] output = new float[outLength];
            double step = (double)inRate / outRate;
            for (int i = 0; i < outLength; i++)
            {
                double pos = i * step;
                int index = (int)Math.Floor(pos);
                if (index >= input.Length - 1)
                {
                    output[i] = input[input.Length - 1];
                }
                else
                {
                    double frac = pos - index;
                    output[i] = (float)(input[index] +
                        (input[index + 1] - input[index]) * frac);
                }
            }
            return output;
        }

        // Peak-normalizes to targetPeak, hard-limited at -1 dBFS. A
        // targetPeak <= 0 (or NaN) means the -1 dBFS ceiling itself; a
        // targetPeak above the ceiling is clamped to it. Silent input is
        // returned unchanged (as a copy). The input array is not modified.
        public static float[] NormalizeLoudness(float[] input, double targetPeak)
        {
            if (input == null) throw new ArgumentNullException("input");
            float[] output = new float[input.Length];
            Array.Copy(input, output, input.Length);
            if (input.Length == 0) return output;

            double peak = 0.0;
            for (int i = 0; i < input.Length; i++)
            {
                double a = Math.Abs(input[i]);
                if (a > peak) peak = a;
            }
            if (peak <= 0.0) return output;

            double target = targetPeak;
            if (double.IsNaN(target) || target <= 0.0 || target > Ceiling)
                target = Ceiling;
            double gain = target / peak;
            for (int i = 0; i < output.Length; i++)
            {
                double v = output[i] * gain;
                if (v > Ceiling) v = Ceiling;
                else if (v < -Ceiling) v = -Ceiling;
                output[i] = (float)v;
            }
            return output;
        }

        static readonly object NoiseGate = new object();
        static readonly Random NoiseRandom = new Random(
            unchecked((int)(DateTime.UtcNow.Ticks ^ (long)Guid.NewGuid().GetHashCode())));
        static double _pinkB0, _pinkB1, _pinkB2;
        static bool _pinkWarmedUp;

        // Pink-noise comfort noise at -60 dBFS RMS (0.001), peak-limited.
        // Filter state is continuous across calls so consecutive chunks join
        // without a click; thread-safe.
        public static float[] ComfortNoise(int ms, int rate)
        {
            if (ms <= 0) throw new ArgumentOutOfRangeException("ms");
            if (rate <= 0) throw new ArgumentOutOfRangeException("rate");
            int length = Math.Max(1, (int)Math.Round(ms * (double)rate / 1000.0));
            float[] output = new float[length];
            lock (NoiseGate)
            {
                if (!_pinkWarmedUp)
                {
                    for (int i = 0; i < 1000; i++) NextPinkLocked();
                    _pinkWarmedUp = true;
                }
                double sumSq = 0.0;
                for (int i = 0; i < length; i++)
                {
                    double v = NextPinkLocked();
                    output[i] = (float)v;
                    sumSq += v * v;
                }
                double rms = Math.Sqrt(sumSq / length);
                if (rms > 0.0)
                {
                    double scale = 0.001 / rms; // -60 dBFS RMS
                    for (int i = 0; i < length; i++)
                    {
                        double v = output[i] * scale;
                        if (v > 0.008) v = 0.008;
                        else if (v < -0.008) v = -0.008;
                        output[i] = (float)v;
                    }
                }
            }
            return output;
        }

        // Paul Kellet's pink-noise filter approximation.
        static double NextPinkLocked()
        {
            double white = NoiseRandom.NextDouble() * 2.0 - 1.0;
            _pinkB0 = 0.99765 * _pinkB0 + white * 0.0990460;
            _pinkB1 = 0.96300 * _pinkB1 + white * 0.2965164;
            _pinkB2 = 0.57000 * _pinkB2 + white * 1.0526913;
            return _pinkB0 + _pinkB1 + _pinkB2 + white * 0.1848;
        }
    }

    // =====================================================================
    // Internals: WASAPI COM interop
    // =====================================================================

    sealed class AudioHrException : Exception
    {
        public readonly int Hr;

        public AudioHrException(int hr, string what)
            : base(string.Format("{0} failed hr=0x{1:X8} ({2})", what, hr, Wasapi.HrName(hr)))
        {
            Hr = hr;
        }
    }

    struct InitAttempt
    {
        public readonly bool EventDriven;
        public readonly bool UseMixFormat;
        public readonly int BufferMs;
        public readonly bool PeriodEqualsBuffer;

        public InitAttempt(bool eventDriven, bool useMixFormat, int bufferMs,
            bool periodEqualsBuffer)
        {
            EventDriven = eventDriven;
            UseMixFormat = useMixFormat;
            BufferMs = bufferMs;
            PeriodEqualsBuffer = periodEqualsBuffer;
        }
    }

    // Streaming linear resampler with phase/sample carry across packets, so
    // packet boundaries do not click or drift.
    sealed class StreamingResampler
    {
        readonly int _inRate;
        readonly int _outRate;
        double _pos;      // next output position in the upcoming input block;
                          // negative means between _prev and input[0]
        float _prev;

        public StreamingResampler(int inRate, int outRate)
        {
            _inRate = inRate;
            _outRate = outRate;
            _pos = 0.0;
            _prev = 0f;
        }

        public float[] Process(float[] input)
        {
            if (input == null || input.Length == 0) return new float[0];
            if (_inRate == _outRate) return input;

            double step = (double)_inRate / _outRate;
            var output = new List<float>(
                (int)(input.Length * (double)_outRate / _inRate) + 2);
            double p = _pos;
            while (p < input.Length)
            {
                int index = (int)Math.Floor(p);
                double frac = p - index;
                if (index >= input.Length - 1 && frac > 0.0)
                    break; // need the first sample of the next block
                float a = index < 0 ? _prev : input[index];
                float b = index + 1 < input.Length ? input[index + 1] : input[input.Length - 1];
                output.Add((float)(a + (b - a) * frac));
                p += step;
            }
            _pos = p - input.Length;
            _prev = input[input.Length - 1];
            return output.ToArray();
        }
    }

    sealed class WasapiFmt
    {
        public int Tag;        // 1 = PCM integer, 3 = IEEE float (extensible resolved)
        public int Channels;
        public int SampleRate;
        public int Bits;
        public int BlockAlign;

        public static WasapiFmt FromPtr(IntPtr p)
        {
            var f = new WasapiFmt();
            f.Tag = Marshal.ReadInt16(p, 0) & 0xFFFF;
            f.Channels = Marshal.ReadInt16(p, 2);
            f.SampleRate = Marshal.ReadInt32(p, 4);
            f.BlockAlign = Marshal.ReadInt16(p, 12);
            f.Bits = Marshal.ReadInt16(p, 14);
            if (f.Tag == 65534) // WAVE_FORMAT_EXTENSIBLE: SubFormat GUID at offset 24
                f.Tag = Marshal.ReadInt16(p, 24) & 0xFFFF;
            if (f.Channels <= 0) f.Channels = 1;
            if (f.SampleRate <= 0) f.SampleRate = 48000;
            if (f.BlockAlign <= 0) f.BlockAlign = f.Channels * Math.Max(1, f.Bits / 8);
            return f;
        }

        // Caller frees with Marshal.FreeCoTaskMem after Initialize.
        public static IntPtr MakeFloatPtr(int rate, int channels)
        {
            IntPtr p = Marshal.AllocCoTaskMem(18);
            for (int i = 0; i < 18; i++) Marshal.WriteByte(p, i, 0);
            Marshal.WriteInt16(p, 0, 3); // WAVE_FORMAT_IEEE_FLOAT
            Marshal.WriteInt16(p, 2, (short)channels);
            Marshal.WriteInt32(p, 4, rate);
            Marshal.WriteInt32(p, 8, rate * channels * 4);
            Marshal.WriteInt16(p, 12, (short)(channels * 4));
            Marshal.WriteInt16(p, 14, 32);
            Marshal.WriteInt16(p, 16, 0); // cbSize
            return p;
        }

        public bool IsFloat48Stereo
        {
            get { return Tag == 3 && Bits == 32 && SampleRate == 48000 && Channels == 2; }
        }

        // Reads `frames` interleaved frames and downmixes to mono float.
        public float[] ReadMono(IntPtr data, int frames, bool silent)
        {
            float[] mono = new float[frames];
            if (silent || data == IntPtr.Zero) return mono;
            int channels = Channels;

            if (Tag == 3 && Bits == 32 && BlockAlign == channels * 4)
            {
                float[] interleaved = new float[frames * channels];
                Marshal.Copy(data, interleaved, 0, interleaved.Length);
                for (int f = 0; f < frames; f++)
                {
                    double sum = 0.0;
                    int baseIndex = f * channels;
                    for (int ch = 0; ch < channels; ch++) sum += interleaved[baseIndex + ch];
                    mono[f] = (float)(sum / channels);
                }
                return mono;
            }
            if (Tag == 1 && Bits == 16 && BlockAlign == channels * 2)
            {
                short[] interleaved = new short[frames * channels];
                Marshal.Copy(data, interleaved, 0, interleaved.Length);
                for (int f = 0; f < frames; f++)
                {
                    double sum = 0.0;
                    int baseIndex = f * channels;
                    for (int ch = 0; ch < channels; ch++) sum += interleaved[baseIndex + ch];
                    mono[f] = (float)(sum / channels / 32768.0);
                }
                return mono;
            }
            for (int f = 0; f < frames; f++)
            {
                double sum = 0.0;
                for (int ch = 0; ch < channels; ch++) sum += ReadSample(data, f, ch);
                mono[f] = (float)(sum / channels);
            }
            return mono;
        }

        // Writes mono samples duplicated to every channel, clamped to +-1.
        public void WriteMono(IntPtr data, float[] mono)
        {
            int frames = mono.Length;
            int channels = Channels;
            if (Tag == 3 && Bits == 32 && BlockAlign == channels * 4)
            {
                float[] interleaved = new float[frames * channels];
                for (int f = 0; f < frames; f++)
                {
                    float v = Clamp(mono[f]);
                    int baseIndex = f * channels;
                    for (int ch = 0; ch < channels; ch++) interleaved[baseIndex + ch] = v;
                }
                Marshal.Copy(interleaved, 0, data, interleaved.Length);
                return;
            }
            if (Tag == 1 && Bits == 16 && BlockAlign == channels * 2)
            {
                short[] interleaved = new short[frames * channels];
                for (int f = 0; f < frames; f++)
                {
                    short v = (short)(Clamp(mono[f]) * 32767f);
                    int baseIndex = f * channels;
                    for (int ch = 0; ch < channels; ch++) interleaved[baseIndex + ch] = v;
                }
                Marshal.Copy(interleaved, 0, data, interleaved.Length);
                return;
            }
            for (int f = 0; f < frames; f++)
                for (int ch = 0; ch < channels; ch++)
                    WriteSample(data, f, ch, Clamp(mono[f]));
        }

        static float Clamp(float v)
        {
            if (float.IsNaN(v)) return 0f;
            if (v > 1f) return 1f;
            if (v < -1f) return -1f;
            return v;
        }

        double ReadSample(IntPtr data, int frame, int ch)
        {
            int bytesPer = Math.Max(1, Bits / 8);
            IntPtr at = IntPtr.Add(data, frame * BlockAlign + ch * bytesPer);
            if (Tag == 3 && Bits == 32)
            {
                byte[] b = new byte[4];
                Marshal.Copy(at, b, 0, 4);
                return BitConverter.ToSingle(b, 0);
            }
            if (Tag == 1 && Bits == 16) return Marshal.ReadInt16(at) / 32768.0;
            if (Tag == 1 && Bits == 32) return Marshal.ReadInt32(at) / 2147483648.0;
            if (Tag == 1 && Bits == 24)
            {
                int v = Marshal.ReadByte(at) | (Marshal.ReadByte(at, 1) << 8) |
                        (Marshal.ReadByte(at, 2) << 16);
                if ((v & 0x800000) != 0) v |= unchecked((int)0xFF000000);
                return v / 8388608.0;
            }
            if (Tag == 1 && Bits == 8) return (Marshal.ReadByte(at) - 128) / 128.0;
            return 0.0;
        }

        void WriteSample(IntPtr data, int frame, int ch, double v)
        {
            int bytesPer = Math.Max(1, Bits / 8);
            IntPtr at = IntPtr.Add(data, frame * BlockAlign + ch * bytesPer);
            if (Tag == 3 && Bits == 32)
            {
                byte[] b = BitConverter.GetBytes((float)v);
                Marshal.Copy(b, 0, at, 4);
            }
            else if (Tag == 1 && Bits == 16)
            {
                Marshal.WriteInt16(at, (short)(v * 32767));
            }
            else if (Tag == 1 && Bits == 32)
            {
                Marshal.WriteInt32(at, (int)(v * 2147483647));
            }
            else if (Tag == 1 && Bits == 24)
            {
                int x = (int)(v * 8388607);
                Marshal.WriteByte(at, 0, (byte)(x & 0xFF));
                Marshal.WriteByte(at, 1, (byte)((x >> 8) & 0xFF));
                Marshal.WriteByte(at, 2, (byte)((x >> 16) & 0xFF));
            }
            else if (Tag == 1 && Bits == 8)
            {
                Marshal.WriteByte(at, (byte)(v * 127 + 128));
            }
        }

        public override string ToString()
        {
            return string.Format("tag={0} ch={1} rate={2} bits={3}",
                Tag, Channels, SampleRate, Bits);
        }
    }

    static class Wasapi
    {
        public const int DEVICE_STATE_ACTIVE = 0x1;
        public const int DEVICE_STATE_ALL = 0xF;

        public const uint AUDCLNT_STREAMFLAGS_LOOPBACK = 0x00020000;
        public const uint AUDCLNT_STREAMFLAGS_EVENTCALLBACK = 0x00040000;
        public const uint AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM = 0x80000000;
        public const uint AUDCLNT_STREAMFLAGS_SRC_DEFAULT_QUALITY = 0x08000000;

        public const uint AUDCLNT_BUFFERFLAGS_SILENT = 0x2;

        public const int AUDCLNT_S_BUFFER_EMPTY = unchecked((int)0x08890001);
        public const int AUDCLNT_E_WRONG_ENDPOINT_TYPE = unchecked((int)0x88890003);
        public const int AUDCLNT_E_DEVICE_INVALIDATED = unchecked((int)0x88890004);
        public const int AUDCLNT_E_DEVICE_IN_USE = unchecked((int)0x8889000A);
        public const int AUDCLNT_E_ENDPOINT_CREATE_FAILED = unchecked((int)0x8889000F);
        public const int AUDCLNT_E_SERVICE_NOT_RUNNING = unchecked((int)0x88890010);
        public const int AUDCLNT_E_BUFFER_ERROR = unchecked((int)0x88890018);
        public const int AUDCLNT_E_RESOURCES_INVALIDATED = unchecked((int)0x88890026);

        public static string HrName(int hr)
        {
            switch (hr)
            {
                case 0: return "S_OK";
                case AUDCLNT_S_BUFFER_EMPTY: return "AUDCLNT_S_BUFFER_EMPTY";
                case unchecked((int)0x88890001): return "AUDCLNT_E_NOT_INITIALIZED";
                case unchecked((int)0x88890002): return "AUDCLNT_E_ALREADY_INITIALIZED";
                case AUDCLNT_E_WRONG_ENDPOINT_TYPE: return "AUDCLNT_E_WRONG_ENDPOINT_TYPE";
                case AUDCLNT_E_DEVICE_INVALIDATED: return "AUDCLNT_E_DEVICE_INVALIDATED";
                case unchecked((int)0x88890005): return "AUDCLNT_E_NOT_STOPPED";
                case unchecked((int)0x88890006): return "AUDCLNT_E_BUFFER_TOO_LARGE";
                case unchecked((int)0x88890007): return "AUDCLNT_E_OUT_OF_ORDER";
                case unchecked((int)0x88890008): return "AUDCLNT_E_UNSUPPORTED_FORMAT";
                case unchecked((int)0x88890009): return "AUDCLNT_E_INVALID_SIZE";
                case AUDCLNT_E_DEVICE_IN_USE: return "AUDCLNT_E_DEVICE_IN_USE";
                case unchecked((int)0x8889000B): return "AUDCLNT_E_BUFFER_OPERATION_PENDING";
                case unchecked((int)0x8889000C): return "AUDCLNT_E_THREAD_NOT_REGISTERED";
                case unchecked((int)0x8889000E): return "AUDCLNT_E_EXCLUSIVE_MODE_NOT_ALLOWED";
                case AUDCLNT_E_ENDPOINT_CREATE_FAILED: return "AUDCLNT_E_ENDPOINT_CREATE_FAILED";
                case AUDCLNT_E_SERVICE_NOT_RUNNING: return "AUDCLNT_E_SERVICE_NOT_RUNNING";
                case unchecked((int)0x88890011): return "AUDCLNT_E_EVENTHANDLE_NOT_EXPECTED";
                case unchecked((int)0x88890013): return "AUDCLNT_E_BUFDURATION_PERIOD_NOT_EQUAL";
                case unchecked((int)0x88890014): return "AUDCLNT_E_EVENTHANDLE_NOT_SET";
                case unchecked((int)0x88890015): return "AUDCLNT_E_INCORRECT_BUFFER_SIZE";
                case unchecked((int)0x88890016): return "AUDCLNT_E_BUFFER_SIZE_ERROR";
                case unchecked((int)0x88890017): return "AUDCLNT_E_CPUUSAGE_EXCEEDED";
                case AUDCLNT_E_BUFFER_ERROR: return "AUDCLNT_E_BUFFER_ERROR";
                case unchecked((int)0x88890019): return "AUDCLNT_E_BUFFER_SIZE_NOT_ALIGNED";
                case unchecked((int)0x88890020): return "AUDCLNT_E_INVALID_DEVICE_PERIOD";
                case unchecked((int)0x88890021): return "AUDCLNT_E_INVALID_STREAM_FLAG";
                case AUDCLNT_E_RESOURCES_INVALIDATED: return "AUDCLNT_E_RESOURCES_INVALIDATED";
                case unchecked((int)0x8000000E): return "E_ILLEGAL_METHOD_CALL";
                case unchecked((int)0x80070005): return "E_ACCESSDENIED";
                case unchecked((int)0x80070490): return "ERROR_NOT_FOUND";
                default: return "unknown";
            }
        }

        // The device/service is gone; retrying other init attempts on it is
        // pointless, the caller should back off and rebuild from scratch.
        public static bool IsDeviceGone(int hr)
        {
            return hr == AUDCLNT_E_DEVICE_INVALIDATED ||
                   hr == AUDCLNT_E_SERVICE_NOT_RUNNING ||
                   hr == AUDCLNT_E_ENDPOINT_CREATE_FAILED ||
                   hr == AUDCLNT_E_RESOURCES_INVALIDATED ||
                   hr == unchecked((int)0x80070490); // ERROR_NOT_FOUND
        }

        public static void Release(object comObject)
        {
            if (comObject == null) return;
            try
            {
                if (Marshal.IsComObject(comObject))
                    Marshal.ReleaseComObject(comObject);
            }
            catch { }
        }

        public static IMMDeviceEnumerator CreateEnumerator()
        {
            return (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
        }

        public static List<EndpointInfo> Enumerate(bool render, int stateMask)
        {
            var result = new List<EndpointInfo>();
            IMMDeviceEnumerator en = null;
            IMMDeviceCollection collection = null;
            try
            {
                en = CreateEnumerator();
                int hr = en.EnumAudioEndpoints(render ? 0 : 1, stateMask, out collection);
                if (hr != 0 || collection == null) return result;
                uint count;
                if (collection.GetCount(out count) != 0) return result;
                for (uint i = 0; i < count; i++)
                {
                    IMMDevice dev = null;
                    try
                    {
                        if (collection.Item(i, out dev) == 0 && dev != null)
                            result.Add(ToInfo(dev, render));
                    }
                    finally { Release(dev); }
                }
                return result;
            }
            catch
            {
                return result;
            }
            finally
            {
                Release(collection);
                Release(en);
            }
        }

        public static EndpointInfo ToInfo(IMMDevice dev, bool render)
        {
            string id = null;
            try { dev.GetId(out id); } catch { }
            int state = 0;
            try { dev.GetState(out state); } catch { }
            return new EndpointInfo
            {
                Id = id,
                Name = FriendlyName(dev),
                IsRender = render,
                State = state
            };
        }

        static string FriendlyName(IMMDevice dev)
        {
            // PKEY_Device_FriendlyName, then PKEY_Device_DeviceDesc as fallback.
            foreach (uint pid in new uint[] { 14, 2 })
            {
                IPropertyStore store = null;
                try
                {
                    if (dev.OpenPropertyStore(0, out store) != 0 || store == null)
                        continue;
                    var key = new PropertyKey
                    {
                        fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"),
                        pid = pid
                    };
                    PropVariant value;
                    if (store.GetValue(ref key, out value) != 0) continue;
                    try
                    {
                        if (value.vt == 31 && value.pointerValue != IntPtr.Zero) // VT_LPWSTR
                        {
                            string name = Marshal.PtrToStringUni(value.pointerValue);
                            if (!string.IsNullOrEmpty(name)) return name;
                        }
                    }
                    finally
                    {
                        Native.PropVariantClear(ref value);
                    }
                }
                catch { }
                finally { Release(store); }
            }
            return "?";
        }

        public static IAudioClient ActivateEndpointById(string endpointId)
        {
            IMMDeviceEnumerator en = null;
            IMMDevice dev = null;
            try
            {
                en = CreateEnumerator();
                int hr = en.GetDevice(endpointId, out dev);
                if (hr != 0 || dev == null)
                    throw new AudioHrException(hr, "GetDevice(" + endpointId + ")");
                Guid iid = typeof(IAudioClient).GUID;
                object iface;
                hr = dev.Activate(ref iid, 23 /*CLSCTX_ALL*/, IntPtr.Zero, out iface);
                if (hr != 0)
                    throw new AudioHrException(hr, "IMMDevice.Activate");
                return (IAudioClient)iface;
            }
            finally
            {
                Release(dev);
                Release(en);
            }
        }

        // mode: 0 = INCLUDE_TARGET_PROCESS_TREE, 1 = EXCLUDE_TARGET_PROCESS_TREE.
        // Must be called from an MTA thread; the handler implements IAgileObject.
        public static IAudioClient ActivateProcessLoopback(uint pid, int mode)
        {
            IntPtr blob = Marshal.AllocCoTaskMem(12);
            IntPtr pv = Marshal.AllocCoTaskMem(24);
            bool completed = false;
            try
            {
                // AUDIOCLIENT_ACTIVATION_PARAMS { ActivationType=PROCESS_LOOPBACK(1),
                //   ProcessLoopbackParams { TargetProcessId, ProcessLoopbackMode } }
                Marshal.WriteInt32(blob, 0, 1);
                Marshal.WriteInt32(blob, 4, (int)pid);
                Marshal.WriteInt32(blob, 8, mode);
                for (int i = 0; i < 24; i++) Marshal.WriteByte(pv, i, 0);
                Marshal.WriteInt16(pv, 0, 65); // VT_BLOB
                Marshal.WriteInt32(pv, 8, 12); // blob size
                Marshal.WriteIntPtr(pv, 16, blob);

                var handler = new ActivationHandler();
                Guid iid = typeof(IAudioClient).GUID;
                IActivateAudioInterfaceAsyncOperation operation;
                int hr = Native.ActivateAudioInterfaceAsync(
                    "VAD\\Process_Loopback", ref iid, pv, handler, out operation);
                if (hr != 0)
                    throw new AudioHrException(hr, "ActivateAudioInterfaceAsync");
                try
                {
                    if (!handler.Done.WaitOne(10000))
                        throw new Exception("process loopback activation timeout");
                    completed = true;
                    if (handler.Result != 0)
                        throw new AudioHrException(handler.Result,
                            "process loopback activation result");
                    return (IAudioClient)handler.Interface;
                }
                finally
                {
                    Release(operation);
                    // On timeout the callback may still fire later and call
                    // Done.Set(); disposing it then could crash that thread.
                    if (completed) handler.Done.Dispose();
                }
            }
            finally
            {
                // On timeout the native side may still reference the params;
                // leaking 36 bytes beats a use-after-free.
                if (completed)
                {
                    Marshal.FreeCoTaskMem(blob);
                    Marshal.FreeCoTaskMem(pv);
                }
            }
        }

        // Shared-mode Initialize for one attempt. baseFlags carries LOOPBACK
        // when needed. Process loopback has no mix format: it always uses the
        // requested float32/48k/stereo format (proven in the prototype).
        public static void InitializeClient(IAudioClient client, InitAttempt attempt,
            uint baseFlags, bool processLoopback, out WasapiFmt format)
        {
            uint flags = baseFlags;
            if (attempt.EventDriven) flags |= AUDCLNT_STREAMFLAGS_EVENTCALLBACK;

            IntPtr formatPtr = IntPtr.Zero;
            IntPtr mixPtr = IntPtr.Zero;
            try
            {
                if (processLoopback || !attempt.UseMixFormat)
                {
                    formatPtr = WasapiFmt.MakeFloatPtr(48000, 2);
                    format = WasapiFmt.FromPtr(formatPtr);
                    if (!processLoopback)
                    {
                        int hrMix = client.GetMixFormat(out mixPtr);
                        if (hrMix == 0 && mixPtr != IntPtr.Zero)
                        {
                            WasapiFmt mix = WasapiFmt.FromPtr(mixPtr);
                            if (!mix.IsFloat48Stereo)
                            {
                                flags |= AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM;
                                flags |= AUDCLNT_STREAMFLAGS_SRC_DEFAULT_QUALITY;
                            }
                        }
                    }
                }
                else
                {
                    int hrMix = client.GetMixFormat(out mixPtr);
                    if (hrMix != 0 || mixPtr == IntPtr.Zero)
                        throw new AudioHrException(hrMix, "GetMixFormat");
                    formatPtr = mixPtr;
                    format = WasapiFmt.FromPtr(mixPtr);
                }

                long bufferDuration = (long)attempt.BufferMs * 10000; // 100 ns units
                long periodicity = attempt.PeriodEqualsBuffer ? bufferDuration : 0;
                Guid session = Guid.Empty;
                int hr = client.Initialize(0 /*AUDCLNT_SHAREMODE_SHARED*/, flags,
                    bufferDuration, periodicity, formatPtr, ref session);
                if (hr != 0)
                    throw new AudioHrException(hr, string.Format(
                        "IAudioClient.Initialize(event={0}, mix={1}, bufferMs={2}, periodEq={3}, fmt=[{4}])",
                        attempt.EventDriven, attempt.UseMixFormat, attempt.BufferMs,
                        attempt.PeriodEqualsBuffer, format));
            }
            finally
            {
                if (formatPtr != IntPtr.Zero && formatPtr != mixPtr)
                    Marshal.FreeCoTaskMem(formatPtr);
                if (mixPtr != IntPtr.Zero)
                    Marshal.FreeCoTaskMem(mixPtr);
            }
        }
    }

    // ---------- COM interop declarations ----------

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    class MMDeviceEnumeratorCom { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"),
     InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        int EnumAudioEndpoints(int dataFlow, int stateMask, out IMMDeviceCollection devices);
        int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
        int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
        int RegisterEndpointNotificationCallback(IntPtr client);
        int UnregisterEndpointNotificationCallback(IntPtr client);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"),
     InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceCollection
    {
        int GetCount(out uint count);
        int Item(uint index, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"),
     InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice
    {
        int Activate(ref Guid iid, int clsCtx, IntPtr activationParams,
            [MarshalAs(UnmanagedType.IUnknown)] out object iface);
        int OpenPropertyStore(int access, out IPropertyStore store);
        int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        int GetState(out int state);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct PropertyKey
    {
        public Guid fmtid;
        public uint pid;
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    struct PropVariant
    {
        [FieldOffset(0)] public ushort vt;
        [FieldOffset(8)] public IntPtr pointerValue;
        [FieldOffset(8)] public uint uintValue;
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"),
     InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPropertyStore
    {
        int GetCount(out uint count);
        int GetAt(uint index, out PropertyKey key);
        int GetValue(ref PropertyKey key, out PropVariant value);
        int SetValue(ref PropertyKey key, ref PropVariant value);
        int Commit();
    }

    [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"),
     InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioClient
    {
        int Initialize(int shareMode, uint streamFlags, long bufferDuration,
            long periodicity, IntPtr format, ref Guid sessionGuid);
        int GetBufferSize(out uint bufferFrames);
        int GetStreamLatency(out long latency);
        int GetCurrentPadding(out uint paddingFrames);
        int IsFormatSupported(int shareMode, IntPtr format, out IntPtr closestMatch);
        int GetMixFormat(out IntPtr format);
        int GetDevicePeriod(out long defaultPeriod, out long minimumPeriod);
        int Start();
        int Stop();
        int Reset();
        int SetEventHandle(IntPtr eventHandle);
        int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"),
     InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionManager2
    {
        int GetAudioSessionControl(ref Guid sessionGuid, uint streamFlags,
            out IAudioSessionControl sessionControl);
        int GetSimpleAudioVolume(ref Guid sessionGuid, uint streamFlags, out IntPtr audioVolume);
        int GetSessionEnumerator(out IAudioSessionEnumerator sessionEnum);
        int RegisterSessionNotification(IntPtr sessionNotification);
        int UnregisterSessionNotification(IntPtr sessionNotification);
        int RegisterDuckNotification([MarshalAs(UnmanagedType.LPWStr)] string sessionId,
            IntPtr duckNotification);
        int UnregisterDuckNotification(IntPtr duckNotification);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"),
     InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionEnumerator
    {
        int GetCount(out int sessionCount);
        int GetSession(int sessionCount, out IAudioSessionControl session);
    }

    [ComImport, Guid("F4B1A599-7266-4319-A8CA-E70ACB11E8CD"),
     InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionControl
    {
        int GetState(out int state);
        int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string displayName);
        int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string displayName, ref Guid eventContext);
        int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string iconPath);
        int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string iconPath, ref Guid eventContext);
        int GetGroupingParam(out Guid groupingId);
        int SetGroupingParam(ref Guid groupingId, ref Guid eventContext);
        int RegisterAudioSessionNotification(IntPtr newNotifications);
        int UnregisterAudioSessionNotification(IntPtr newNotifications);
    }

    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"),
     InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionControl2 : IAudioSessionControl
    {
        int GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string sessionId);
        int GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string sessionInstanceId);
        int GetProcessId(out uint processId);
        int IsSystemSoundsSession();
        int SetDuckingPreference(bool optOut);
    }

    [ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"),
     InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioCaptureClient
    {
        int GetBuffer(out IntPtr data, out uint numFrames, out uint flags,
            out ulong devicePosition, out ulong qpcPosition);
        int ReleaseBuffer(uint numFrames);
        int GetNextPacketSize(out uint numFrames);
    }

    [ComImport, Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"),
     InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioRenderClient
    {
        int GetBuffer(uint numFrames, out IntPtr data);
        int ReleaseBuffer(uint numFrames, uint flags);
    }

    [ComImport, Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D"),
     InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IActivateAudioInterfaceAsyncOperation
    {
        int GetActivateResult(out int activateResult,
            [MarshalAs(UnmanagedType.IUnknown)] out object activatedInterface);
    }

    [ComImport, Guid("41D949AB-9862-444A-80F6-C261334DA5EB"),
     InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IActivateAudioInterfaceCompletionHandler
    {
        int ActivateCompleted(IActivateAudioInterfaceAsyncOperation operation);
    }

    [ComImport, Guid("94EA2B94-E9CC-49E0-C0FF-EE64CA8F5B90"),
     InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAgileObject { }

    sealed class ActivationHandler : IActivateAudioInterfaceCompletionHandler, IAgileObject
    {
        public readonly ManualResetEvent Done = new ManualResetEvent(false);
        public int Result;
        public object Interface;

        public int ActivateCompleted(IActivateAudioInterfaceAsyncOperation operation)
        {
            int hr = operation.GetActivateResult(out Result, out Interface);
            Done.Set();
            return hr;
        }
    }

    static class Native
    {
        [DllImport("Mmdevapi.dll", CharSet = CharSet.Unicode)]
        public static extern int ActivateAudioInterfaceAsync(string deviceInterfacePath,
            ref Guid riid, IntPtr activationParams,
            IActivateAudioInterfaceCompletionHandler completionHandler,
            out IActivateAudioInterfaceAsyncOperation activationOperation);

        [DllImport("ole32.dll")]
        public static extern int PropVariantClear(ref PropVariant value);
    }
}
