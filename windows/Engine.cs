using System.Diagnostics;
using System.Runtime;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Wave;

namespace Tahimik;

public record Device(string Id, string Name);

public static class Devices
{
    // Playback side of a virtual cable, and what its microphone side is called.
    static readonly (string Match, string Mic)[] cables =
        [("CABLE Input", VbCable), ("CABLE In ", VbCable), ("VB-Audio Cable", ""), ("VB-Audio Virtual Cable", ""), ("Steam Streaming Microphone", "Microphone (Steam Streaming Microphone)"), ("Virtual Audio Cable", "")];
    // The driver name stays the same when its microphone is renamed.
    internal const string VbCable = "VB-Audio Virtual Cable";
    static readonly string[] virtualMics = ["CABLE Output", "VB-Audio", "Voicemeeter", "Steam Streaming Microphone", "Virtual Audio Cable"];

    static List<Device> List(DataFlow flow)
    {
        using var e = new MMDeviceEnumerator(); var list = new List<Device>();
        foreach (var d in e.EnumerateAudioEndPoints(flow, DeviceState.Active)) using (d)
            try { list.Add(new(d.ID, d.FriendlyName)); } catch (COMException) { }
        return list;
    }
    public static List<Device> Microphones() => List(DataFlow.Capture).Where(d => !virtualMics.Any(v => d.Name.Contains(v, StringComparison.OrdinalIgnoreCase))).ToList();
    public static List<Device> Cables() => List(DataFlow.Render).Where(d => Rank(d) < cables.Length).OrderBy(Rank).ToList();
    public static List<Device> Speakers() => List(DataFlow.Render).Where(d => Rank(d) == cables.Length).ToList();
    /// <summary>Everything the clean voice can be sent to, with virtual microphones first.</summary>
    public static List<Device> Outputs() => List(DataFlow.Render).OrderBy(Rank).ToList();
    public static bool IsCable(Device d) => Rank(d) < cables.Length;
    /// <summary>The device the user chose, or the first virtual microphone. Never speakers by default.</summary>
    public static Device? PickOutput(string? id) => Outputs().Find(d => d.Id == id) ?? Cables().FirstOrDefault();
    static int Rank(Device d) { int i = Array.FindIndex(cables, c => d.Name.Contains(c.Match, StringComparison.OrdinalIgnoreCase)); return i < 0 ? cables.Length : i; }
    /// <summary>Steam's device works, but Remote Play may use it at the same time.</summary>
    public static bool Borrowed(Device cable) => cable.Name.Contains("Steam", StringComparison.OrdinalIgnoreCase);
    public static string MicrophoneSide(Device cable)
    {
        var name = cables.FirstOrDefault(c => cable.Name.Contains(c.Match, StringComparison.OrdinalIgnoreCase)).Mic;
        if (string.IsNullOrEmpty(name)) return cable.Name.Replace("Input", "Output");
        return List(DataFlow.Capture).FirstOrDefault(d => d.Name.Contains(name, StringComparison.OrdinalIgnoreCase))?.Name ?? name;
    }
    public const string OwnName = "Tahimik Microphone", FirstName = "CABLE Output";
    public static Device? CableMicrophone() => List(DataFlow.Capture).Find(d => d.Name.Contains(VbCable, StringComparison.OrdinalIgnoreCase));
    /// <summary>Changes the name other apps show for the VB-CABLE microphone. Windows may require an administrator.</summary>
    public static void Rename(string name)
    {
        var found = CableMicrophone() ?? throw new InvalidOperationException("VB-CABLE is not installed.");
        using var e = new MMDeviceEnumerator(); using var device = e.GetDevice(found.Id);
        device.GetPropertyInformation(NAudio.CoreAudioApi.Interfaces.StorageAccessMode.ReadWrite);
        var text = Marshal.StringToCoTaskMemUni(name);
        try
        {
            var key = new PropertyKey(new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), 2);
            device.Properties.SetValue(key, new PropVariant { vt = (short)VarEnum.VT_LPWSTR, pointerValue = text }); device.Properties.Commit();
        }
        finally { Marshal.FreeCoTaskMem(text); }
        if (CableMicrophone()?.Name.StartsWith(name) != true) throw new UnauthorizedAccessException("Windows did not keep the new name.");
    }
    static (string Cable, string? Mic) side;
    /// <summary>Whether an app is recording from the virtual microphone. True when that is unknown.</summary>
    public static bool InUse(Device cable)
    {
        if (!IsCable(cable)) return true;
        try
        {
            // Reading device names is slow, so the matching microphone is looked up once.
            if (side.Cable != cable.Id) { var name = MicrophoneSide(cable); side = (cable.Id, List(DataFlow.Capture).Find(d => d.Name == name)?.Id); }
            if (side.Mic == null) return true;
            using var e = new MMDeviceEnumerator(); using var device = e.GetDevice(side.Mic); var sessions = device.AudioSessionManager.Sessions;
            for (int i = 0; i < sessions.Count; i++) using (var s = sessions[i]) if (s.State == NAudio.CoreAudioApi.Interfaces.AudioSessionState.AudioSessionStateActive) return true;
            return false;
        }
        catch (Exception) { side = default; return true; }
    }
    /// <summary>Changes when a device is added, removed or made the default. Cheap enough to poll.</summary>
    public static string Signature()
    {
        using var e = new MMDeviceEnumerator(); var ids = new List<string?> { DefaultId(DataFlow.Capture), DefaultId(DataFlow.Render) };
        foreach (var d in e.EnumerateAudioEndPoints(DataFlow.All, DeviceState.Active)) using (d) ids.Add(d.ID);
        return string.Join("|", ids);
    }
    public static string? DefaultId(DataFlow flow)
    {
        try { using var e = new MMDeviceEnumerator(); using var d = e.GetDefaultAudioEndpoint(flow, flow == DataFlow.Capture ? Role.Communications : Role.Multimedia); return d.ID; }
        catch (COMException) { return null; }
    }
    /// <summary>The saved device if present, then the Windows default, then the first one.</summary>
    public static Device? Pick(List<Device> list, string? id, DataFlow? flow = null)
    {
        var fallback = flow is { } f ? DefaultId(f) : null;
        return list.Find(d => d.Id == id) ?? list.Find(d => d.Id == fallback) ?? list.FirstOrDefault();
    }
}

public record struct Stats(double InputDb, double OutputDb, double DelayMs, double CaptureMs, double AlgorithmMs, double BufferMs, double Load, long Dropouts);

/// <summary>Microphone → denoiser → virtual cable, and optionally your headphones.</summary>
public sealed class Engine : IDisposable
{
    const int Rate = Denoisers.Rate, Frame = Denoisers.Frame;
    readonly Lock gate = new();
    Session? session;
    IDenoiser? pendingDenoiser; string? pendingId;
    int generation;
    volatile bool muted, resting, autoVolume = true; volatile float listenVolume = 1;
    List<float>? recording; volatile Voice voice = new(0, 0, 0);

    /// <summary>Raised from worker threads.</summary>
    public event Action? Changed;
    public string? Error { get; private set; }
    public bool Running { get { lock (gate) return session is { Failed: false }; } }
    public bool Loading { get; private set; }
    public string ActiveProfile { get; private set; } = "off";
    public bool Muted { get => muted; set => muted = value; }
    /// <summary>Sends silence without running the models, because nothing is using the result.</summary>
    public bool Resting { get => resting; set => resting = value; }
    public Voice Voice { get => voice; set => voice = value; }
    public bool AutoVolume { get => autoVolume; set => autoVolume = value; }
    public float ListenVolume { get => listenVolume; set => listenVolume = value; }

    public void Start(string? microphone, string? cable, string? speaker)
    {
        lock (gate)
        {
            session?.Dispose(); session = null; Error = null;
            if (microphone == null) Error = "No microphone found. Connect one and it will start by itself.";
            else try { session = new Session(this, microphone, cable, speaker); }
                catch (Exception e) { Error = Explain(e); Log.Write("Start: " + e); }
        }
        Changed?.Invoke();
    }
    public void Stop() { lock (gate) { session?.Dispose(); session = null; } Changed?.Invoke(); }

    public bool Gpu { get; set; }
    public void SetProfile(string id)
    {
        int mine = Interlocked.Increment(ref generation); Loading = true;
        Task.Run(() =>
        {
            IDenoiser? made = null;
            try { made = Denoisers.Create(id, gpu: Gpu); }
            catch (Exception e) { Error = e.Message; Log.Write("Profile: " + e); }
            lock (gate)
            {
                if (mine != generation) { made?.Dispose(); return; }
                if (made != null) { pendingDenoiser?.Dispose(); pendingDenoiser = made; pendingId = id; }
                Loading = false;
            }
            Changed?.Invoke();
        });
    }
    static string Explain(Exception e) => (uint)e.HResult switch
    {
        0x80070005 => "Windows is blocking the microphone. Allow desktop apps in Settings → Privacy & security → Microphone.",
        0x8889000A => "Another app is using this device exclusively. Close it, or turn off exclusive mode in the device properties.",
        0x88890004 => "The device was disconnected.",
        _ => "Audio could not start: " + e.Message
    };
    public Stats Read() { lock (gate) return session?.Read() ?? new(-90, -90, 0, 0, 0, 0, 0, 0); }

    /// <summary>Collects the unprocessed microphone for a voice sample.</summary>
    public async Task<float[]> Record(TimeSpan time)
    {
        var list = new List<float>(); lock (gate) recording = list;
        await Task.Delay(time);
        lock (gate) { recording = null; return [.. list]; }
    }
    public void Dispose() { Interlocked.Increment(ref generation); Stop(); lock (gate) { pendingDenoiser?.Dispose(); pendingDenoiser = null; } }

    sealed class Session : IDisposable
    {
        readonly Engine engine;
        readonly CancellationTokenSource stop = new();
        readonly List<Thread> threads = [];
        readonly Fifo input = new(Rate / 2);
        readonly AutoResetEvent arrived = new(false);
        readonly Output? cable, speaker;
        readonly Leveler leveler = new(); readonly Tone tone = new();
        IDenoiser denoiser = new Bypass(); // owned by the processing thread
        long newestCapture; int algorithm; // samples
        double inDb = -90, outDb = -90, load, background, delay; long dropped;
        public volatile bool Failed;

        public Session(Engine engine, string microphone, string? cableId, string? speakerId)
        {
            this.engine = engine;
            // Keep the loaded model when only a device changes.
            if (engine.carried != null) { denoiser = engine.carried; engine.carried = null; }
            try
            {
                if (cableId != null) cable = new Output(cableId);
                if (speakerId != null) speaker = new Output(speakerId);
                var client = Open(microphone, 1, out var ready, out _);
                Run("Tahimik capture", () => Capture(client, ready));
                Run("Tahimik process", Process);
                if (cable != null) Run("Tahimik cable", () => cable.Play(stop.Token, () => 1));
                if (speaker != null) Run("Tahimik listen", () => speaker.Play(stop.Token, () => engine.listenVolume));
            }
            catch { Dispose(); throw; }
        }
        void Run(string name, Action body)
        {
            var t = new Thread(() =>
            {
                uint task = 0; var handle = AvSetMmThreadCharacteristics("Pro Audio", ref task);
                try { body(); }
                catch (Exception e)
                {
                    if (stop.IsCancellationRequested) return;
                    Log.Write($"{name}: {e}"); engine.Error = Explain(e); Failed = true;
                    ThreadPool.QueueUserWorkItem(_ => engine.Changed?.Invoke());
                }
                finally { if (handle != IntPtr.Zero) AvRevertMmThreadCharacteristics(handle); }
            }) { Name = name, IsBackground = true, Priority = ThreadPriority.Highest };
            threads.Add(t); t.Start();
        }
        void Capture(AudioClient client, AutoResetEvent ready)
        {
            using (client) using (ready)
            {
                var capture = client.AudioCaptureClient; client.Start();
                var buffer = new float[Rate];
                int silentWaits = 0;
                while (!stop.IsCancellationRequested)
                {
                    if (!ready.WaitOne(500))
                    {
                        // Some drivers go quiet instead of reporting that they were unplugged.
                        if (++silentWaits > 6) throw new COMException("The microphone stopped sending audio.", unchecked((int)0x88890004));
                        _ = client.CurrentPadding; continue;
                    }
                    silentWaits = 0;
                    while (capture.GetNextPacketSize() > 0)
                    {
                        var p = capture.GetBuffer(out int frames, out var flags, out _, out long qpc);
                        if (flags.HasFlag(AudioClientBufferFlags.Silent)) Array.Clear(buffer, 0, frames); else Marshal.Copy(p, buffer, 0, frames);
                        capture.ReleaseBuffer(frames);
                        int lost = input.Write(buffer.AsSpan(0, frames));
                        if (lost > 0) Interlocked.Increment(ref dropped);
                        Volatile.Write(ref newestCapture, qpc + frames * 10_000_000L / Rate);
                    }
                    arrived.Set();
                }
                client.Stop();
            }
        }
        void Process()
        {
            var clock = new Stopwatch();
            while (!stop.IsCancellationRequested)
            {
                if (input.Count < Frame) { arrived.WaitOne(100); continue; }
                Swap();
                var frame = new float[Frame]; input.Read(frame);
                lock (engine.gate) engine.recording?.AddRange(frame);
                inDb = Smooth(inDb, Db(frame));
                if (engine.muted || engine.resting)
                {
                    load *= .97; background = 0; outDb = -90; var silence = new float[Frame];
                    cable?.Queue.Write(silence); speaker?.Queue.Write(silence); continue;
                }
                clock.Restart();
                var clean = denoiser.Process(frame);
                load += (clock.Elapsed.TotalMilliseconds / 10 - load) * .03;
                algorithm = denoiser.Offset + denoiser.Pending; background = denoiser.Load;
                if (clean.Length == 0) continue;
                if (engine.autoVolume && denoiser is not Bypass) clean = leveler.Process(clean);
                else { clean = [.. clean]; Leveler.Limit(clean); }
                tone.Process(clean, engine.voice);
                outDb = Smooth(outDb, Db(clean));
                cable?.Queue.Write(clean); speaker?.Queue.Write(clean);
            }
        }
        void Swap()
        {
            if (engine.pendingDenoiser == null) return;
            lock (engine.gate)
            {
                if (engine.pendingDenoiser == null) return;
                denoiser.Dispose(); denoiser = engine.pendingDenoiser; engine.pendingDenoiser = null; engine.ActiveProfile = engine.pendingId!;
            }
            leveler.Reset(); ThreadPool.QueueUserWorkItem(_ => engine.Changed?.Invoke());
        }
        static double Db(float[] x) { double s = 0; foreach (var v in x) s += v * v; return Math.Max(-90, 10 * Math.Log10(s / x.Length + 1e-12)); }
        static double Smooth(double old, double now) => now > old ? now : old + (now - old) * .08;

        public Stats Read()
        {
            // Time since the newest captured sample, plus every sample still in the pipeline.
            var o = cable ?? speaker; long newest = Volatile.Read(ref newestCapture);
            if (newest == 0) return new(-90, -90, 0, 0, 0, 0, 0, 0);
            double now = Stopwatch.GetTimestamp() * (10_000_000.0 / Stopwatch.Frequency);
            double capture = Math.Clamp((now - newest) / 10_000, 0, 1000) + input.Count / 48.0;
            double algo = algorithm / 48.0, buffer = o?.Milliseconds ?? 0, total = capture + algo + buffer;
            delay = delay == 0 ? total : delay + (total - delay) * .2;
            return new(inDb, outDb, delay, capture, algo, buffer, Math.Max(load, background), Interlocked.Read(ref dropped) + (o?.Underruns ?? 0));
        }
        public void Dispose()
        {
            stop.Cancel(); arrived.Set();
            // The gate is held by the caller, so a thread that waits for it must be able to leave.
            foreach (var t in threads) if (t != Thread.CurrentThread) Join(t);
            cable?.Dispose(); speaker?.Dispose();
            if (threads.All(t => !t.IsAlive)) engine.carried = denoiser;
        }
        void Join(Thread t)
        {
            for (int i = 0; i < 100 && !t.Join(10); i++) if (engine.gate.IsHeldByCurrentThread) { engine.gate.Exit(); Thread.Sleep(1); engine.gate.Enter(); }
        }
    }
    IDenoiser? carried;

    static AudioClient Open(string id, int channels, out AutoResetEvent ready, out bool exclusive)
    {
        using var e = new MMDeviceEnumerator(); using var device = e.GetDevice(id);
        var client = device.AudioClient; ready = new(false);
        try
        {
            const AudioClientStreamFlags convert = (AudioClientStreamFlags)(0x80000000 | 0x08000000);
            // Shared playback can be included in a screen share even with the chat mic muted.
            exclusive = channels == 2 && device.FriendlyName.Contains(Devices.VbCable, StringComparison.OrdinalIgnoreCase);
            if (exclusive)
            {
                const long period = 100_000; // 10 ms, two alternating buffers
                try
                {
                    client.Initialize(AudioClientShareMode.Exclusive, AudioClientStreamFlags.EventCallback,
                        period, period, new WaveFormatExtensible(Rate, 16, 2), Guid.Empty);
                }
                catch (COMException ex)
                {
                    throw new InvalidOperationException("Cannot isolate VB-CABLE. Close other playback apps using the cable and allow exclusive mode in Windows.", ex);
                }
            }
            else client.Initialize(AudioClientShareMode.Shared, AudioClientStreamFlags.EventCallback | convert, 1_000_000, 0,
                WaveFormat.CreateIeeeFloatWaveFormat(Rate, channels), Guid.Empty);
            client.SetEventHandle(ready.SafeWaitHandle.DangerousGetHandle());
            return client;
        }
        catch { client.Dispose(); ready.Dispose(); throw; }
    }

    /// <summary>
    /// Plays a queue on one device. Two devices never run at exactly the same speed, so the
    /// playback rate is trimmed by up to 0.5 percent to keep the queue short without clicks.
    /// </summary>
    sealed class Output : IDisposable
    {
        const int Target = Rate * 6 / 1000;
        readonly AudioClient client; readonly AutoResetEvent ready; readonly double latency;
        public readonly Fifo Queue = new(Rate);
        volatile int padding; long underruns;
        public long Underruns => Interlocked.Read(ref underruns);
        public double Milliseconds => (Queue.Count + padding) / 48.0 + latency;
        readonly bool exclusive;
        public Output(string id) { client = Open(id, 2, out ready, out exclusive); latency = client.StreamLatency / 10_000.0; }

        public unsafe void Play(CancellationToken stop, Func<float> volume)
        {
            var render = client.AudioRenderClient; int size = client.BufferSize;
            // Keep the device buffer at two periods. A full one would add 100 ms of delay.
            int keep = exclusive ? size : Math.Min(size, (int)(client.DefaultDevicePeriod * 2 * Rate / 10_000_000));
            double position = 0, step = 1; float a = 0, b = 0; var one = new float[1];
            int lowest = int.MaxValue, seen = 0; bool playing = false;
            render.GetBuffer(keep); render.ReleaseBuffer(keep, AudioClientBufferFlags.Silent);
            client.Start();
            while (!stop.IsCancellationRequested)
            {
                if (!ready.WaitOne(500)) { _ = client.CurrentPadding; continue; }
                int pad = exclusive ? 0 : client.CurrentPadding, n = keep - pad;
                if (n <= 0) continue;
                float gain = volume(); var buffer = render.GetBuffer(n); bool dry = false;
                for (int i = 0; i < n; i++)
                {
                    position += step;
                    while (position >= 1)
                    {
                        position--; a = b;
                        if (Queue.Read(one) == 1) { b = one[0]; playing = true; } else { b *= .98f; dry = true; }
                    }
                    float v = (float)(a + (b - a) * position) * gain;
                    if (exclusive)
                    {
                        short sample = (short)Math.Clamp(v * 32768f, short.MinValue, short.MaxValue);
                        ((short*)buffer)[2 * i] = ((short*)buffer)[2 * i + 1] = sample;
                    }
                    else ((float*)buffer)[2 * i] = ((float*)buffer)[2 * i + 1] = v;
                }
                render.ReleaseBuffer(n, AudioClientBufferFlags.None);
                padding = pad + n;
                if (dry && playing) { Interlocked.Increment(ref underruns); playing = false; }
                lowest = Math.Min(lowest, Queue.Count); seen += n;
                if (seen < Rate / 2) continue;
                // The queue fills in bursts, so steer by its lowest point over half a second.
                if (lowest > Rate / 10) Queue.Skip(lowest - Target);
                step = 1 + Math.Clamp((lowest - Target) / (double)Rate, -.005, .005);
                lowest = int.MaxValue; seen = 0;
            }
            client.Stop();
        }
        public void Dispose() { client.Dispose(); ready.Dispose(); }
    }

    [DllImport("avrt.dll", CharSet = CharSet.Unicode)] static extern IntPtr AvSetMmThreadCharacteristics(string name, ref uint index);
    [DllImport("avrt.dll")] static extern bool AvRevertMmThreadCharacteristics(IntPtr handle);
}

/// <summary>Raises quiet speech to a steady level. Silence never raises the gain.</summary>
sealed class Leveler
{
    const double Target = -20, Gate = -48, Most = 18, Least = -3;
    double level = -24, gain;
    public void Reset() => (level, gain) = (-24, 0);
    public float[] Process(float[] x)
    {
        var y = new float[x.Length];
        for (int start = 0; start < x.Length; start += 480)
        {
            var part = x.AsSpan(start, Math.Min(480, x.Length - start)); double sum = 0;
            foreach (var v in part) sum += v * v;
            double db = 10 * Math.Log10(sum / part.Length + 1e-12), before = gain;
            if (db > Gate)
            {
                level += (db - level) * (db > level ? .02 : .008);
                double wanted = Math.Clamp(Target - level, Least, Most);
                gain += Math.Clamp(wanted - gain, -.15, .06);
            }
            for (int i = 0; i < part.Length; i++) y[start + i] = part[i] * (float)Math.Pow(10, (before + (gain - before) * i / part.Length) / 20);
        }
        Limit(y); return y;
    }
    public static void Limit(float[] x)
    {
        for (int i = 0; i < x.Length; i++) { float a = MathF.Abs(x[i]); if (a > .7f) x[i] = MathF.CopySign(.7f + .29f * MathF.Tanh((a - .7f) / .29f), x[i]); }
    }
}
