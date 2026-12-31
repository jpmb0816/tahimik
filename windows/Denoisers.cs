using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using SherpaOnnx;

namespace Tahimik;

/// <summary>A noise reduction choice shown in the window and in the tray.</summary>
public record Profile(string Id, string Name, string Icon, string Summary, string Engine)
{
    // Icons are Segoe Fluent Icons code points (Segoe MDL2 Assets on Windows 10).
    public static readonly Profile[] All =
    [
        new("lite", "Lite", "\uE945", "Fans, hum and light noise. Lowest delay, almost no CPU.", "RNNoise"),
        new("natural", "Natural", "\uE8BD", "Turns the room down but keeps a little of it, so you sound less processed.", "DPDFNet-2, 15 dB limit"),
        new("balanced", "Balanced", "\uE9E9", "Strong removal for calls and games on slower PCs.", "DPDFNet-2"),
        new("music", "Loud music", "\uE8D6", "Strongest removal. Best for loud music, traffic and parties.", "DPDFNet-8"),
        new("lock", "Voice Lock", "\uE72E", "Keeps only your voice. For singing, TV or people talking near you. More delay.", "DPDFNet-8 + VoxLock"),
    ];
    public static Profile Get(string? id) => All.FirstOrDefault(p => p.Id == id) ?? All[3];
}

/// <summary>Mono 48 kHz stream in, mono 48 kHz stream out. Output may arrive later and in bursts.</summary>
public interface IDenoiser : IDisposable
{
    /// <summary>How far the output content trails the input at the same stream position, in samples.</summary>
    int Offset { get; }
    /// <summary>Input samples accepted but not returned yet.</summary>
    int Pending { get; }
    /// <summary>Share of real time used by background work, where 1 is too slow to keep up.</summary>
    double Load => 0;
    float[] Process(float[] frame);
}

public static class Denoisers
{
    public const int Rate = 48000, Frame = 480;
    /// <summary>Why the graphics card failed, or null.</summary>
    public static string? GpuProblem { get; private set; }
    public static bool GpuActive { get; private set; }
    public static event Action? GpuChanged;
    public static void Report(bool active, string? problem) { GpuActive = active; GpuProblem = problem; GpuChanged?.Invoke(); }
    static string Model(string name)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "models", name);
        if (!File.Exists(path)) throw new FileNotFoundException($"{name} is missing. Repair or reinstall Tahimik.");
        return Native(path);
    }
    // The sherpa-onnx bindings pass paths in the ANSI code page. Paths relative to the
    // data folder avoid the user name, which may contain other characters.
    static string Native(string path)
    {
        if (path.All(char.IsAscii)) return path;
        var relative = Path.GetRelativePath(Settings.Folder, path);
        if (relative.All(char.IsAscii)) { Environment.CurrentDirectory = Settings.Folder; return relative; }
        throw new IOException("Move Tahimik to a folder whose name uses only English letters.");
    }
    /// <param name="live">Runs the second Voice Lock stage on its own thread. Files are processed in step instead.</param>
    public static IDenoiser Create(string profile, string? voice = null, bool live = true, bool gpu = false)
    {
        switch (profile)
        {
            case "off": return new Bypass();
            case "lite": return new Rnnoise();
            case "natural": return new Floor(Dpdf("dpdfnet2_48khz_hr.onnx"), -15);
            case "balanced": return Dpdf("dpdfnet2_48khz_hr.onnx");
            case "lock" when File.Exists(voice ?? Settings.VoiceFile):
                var model = new OfflineSpeechDenoiserModelConfig { NumThreads = 1 }; // more threads wait by spinning, which only adds heat
                model.Voxlock.EnrollModel = Model("voxlock_enroll.onnx");
                model.Voxlock.ChunkModel = Model("voxlock_chunk_int8.onnx");
                model.Voxlock.VoiceSample = Native(voice ?? Settings.VoiceFile);
                // Longer blocks cost less per second and leave headroom on a busy or hot processor.
                IDenoiser Cpu() => new Sherpa(model, 35, 10, true);
                IDenoiser vox;
                if (!gpu) { vox = Cpu(); Report(false, null); }
                else try { vox = new GpuVoice(model.Voxlock.EnrollModel, Model("voxlock_chunk_fp16.onnx"), Smoke.ReadWave(voice ?? Settings.VoiceFile), Cpu); Report(true, null); }
                    catch (Exception e) { Log.Write("GPU: " + e); vox = Cpu(); Report(false, "Your graphics card could not be started. It may need a newer driver."); }
                return new Chain(Dpdf("dpdfnet8_48khz_hr.onnx"), live ? new Background(vox) : vox);
            default: return Dpdf("dpdfnet8_48khz_hr.onnx");
        }
    }
    static Sherpa Dpdf(string file)
    {
        var model = new OfflineSpeechDenoiserModelConfig { NumThreads = 1 };
        model.Dpdfnet.Model = Model(file);
        return new Sherpa(model, 1920, 1);
    }
}

sealed class Bypass : IDenoiser
{
    public int Offset => 0; public int Pending => 0;
    public float[] Process(float[] frame) => frame;
    public void Dispose() { }
}

sealed unsafe class Rnnoise : IDenoiser
{
    [DllImport("rnnoise", CallingConvention = CallingConvention.Cdecl)] static extern IntPtr rnnoise_create(IntPtr model);
    [DllImport("rnnoise", CallingConvention = CallingConvention.Cdecl)] static extern void rnnoise_destroy(IntPtr state);
    [DllImport("rnnoise", CallingConvention = CallingConvention.Cdecl)] static extern float rnnoise_process_frame(IntPtr state, float* output, float* input);
    readonly IntPtr state = rnnoise_create(IntPtr.Zero);
    public int Offset => 480; public int Pending => 0;
    public float[] Process(float[] frame)
    {
        var x = new float[480]; var y = new float[480];
        for (int i = 0; i < 480; i++) x[i] = frame[i] * 32768;
        fixed (float* px = x, py = y) rnnoise_process_frame(state, py, px);
        for (int i = 0; i < 480; i++) y[i] /= 32768;
        return y;
    }
    public void Dispose() => rnnoise_destroy(state);
}

/// <summary>Streams through a sherpa-onnx denoiser in blocks of 10 ms frames.</summary>
sealed class Sherpa : IDenoiser
{
    readonly OnlineSpeechDenoiser denoiser;
    readonly float[] block; readonly int factor;
    readonly Upsampler? up;
    readonly bool rest; int filled, quiet; long given, returned;
    public int Offset { get; }
    public int Pending => (int)(given + filled - returned);
    public Sherpa(OfflineSpeechDenoiserModelConfig model, int offset, int frames, bool rest = false)
    {
        this.rest = rest; Offset = offset; block = new float[480 * frames];
        denoiser = new(new OnlineSpeechDenoiserConfig { Model = model });
        factor = Denoisers.Rate / denoiser.SampleRate;
        if (factor > 1) up = new(factor);
    }
    public float[] Process(float[] frame)
    {
        frame.CopyTo(block, filled); filled += frame.Length;
        if (filled < block.Length) return [];
        given += filled; filled = 0;
        // Behind another denoiser, silence means nobody is talking, so the model can rest.
        // It keeps running for half a second after speech to finish the last word.
        if (rest)
        {
            float peak = 0; foreach (var v in block) peak = Math.Max(peak, Math.Abs(v));
            quiet = peak < .001f ? quiet + 1 : 0;
            if (quiet > 5) { returned += block.Length; return new float[block.Length]; }
        }
        var audio = denoiser.Run(block, Denoisers.Rate);
        var y = audio.Samples ?? [];
        if (up != null) y = up.Process(y);
        audio.Dispose();
        returned += y.Length;
        return y;
    }
    public void Dispose() => denoiser.Dispose();
}

/// <summary>Windowed-sinc interpolation from the 16 kHz model rate.</summary>
sealed class Upsampler
{
    readonly int factor, taps = 24; readonly float[] kernel, history;
    public Upsampler(int factor)
    {
        this.factor = factor; history = new float[taps]; kernel = new float[taps * factor];
        double middle = (kernel.Length - 1) / 2.0;
        for (int i = 0; i < kernel.Length; i++)
        {
            double t = (i - middle) / factor, w = .5 - .5 * Math.Cos(2 * Math.PI * (i + .5) / kernel.Length);
            kernel[i] = (float)(w * (Math.Abs(t) < 1e-9 ? 1 : Math.Sin(Math.PI * t) / (Math.PI * t)));
        }
    }
    public float[] Process(float[] x)
    {
        var y = new float[x.Length * factor];
        for (int n = 0; n < x.Length; n++)
        {
            Array.Copy(history, 1, history, 0, taps - 1); history[^1] = x[n];
            for (int p = 0; p < factor; p++)
            {
                float sum = 0;
                for (int k = 0; k < taps; k++) sum += history[taps - 1 - k] * kernel[k * factor + p];
                y[n * factor + p] = sum;
            }
        }
        return y;
    }
}

/// <summary>Mixes a little of the time-aligned original back in.</summary>
sealed class Floor(IDenoiser inner, float limitDb) : IDenoiser
{
    readonly Fifo dry = new(Denoisers.Rate, inner.Offset);
    readonly float keep = MathF.Pow(10, limitDb / 20);
    public int Offset => inner.Offset; public int Pending => inner.Pending;
    public float[] Process(float[] frame)
    {
        dry.Write(frame);
        var y = inner.Process(frame); var d = new float[y.Length]; dry.Read(d);
        for (int i = 0; i < y.Length; i++) y[i] = y[i] * (1 - keep) + d[i] * keep;
        return y;
    }
    public void Dispose() => inner.Dispose();
}

sealed class Chain(IDenoiser first, IDenoiser second) : IDenoiser
{
    readonly Fifo middle = new(Denoisers.Rate);
    public int Offset => first.Offset + second.Offset;
    public int Pending => first.Pending + middle.Count + second.Pending;
    public double Load => second.Load;
    public float[] Process(float[] frame)
    {
        middle.Write(first.Process(frame));
        float[] result = [];
        while (middle.Count >= 480) { var f = new float[480]; middle.Read(f); result = [.. result, .. second.Process(f)]; }
        return result;
    }
    public void Dispose() { first.Dispose(); second.Dispose(); }
}

/// <summary>Runs a denoiser on another thread, so two heavy models each get a processor core.</summary>
sealed class Background : IDenoiser
{
    // A short queue makes a PC that is too slow show dropouts instead of a growing delay.
    readonly BlockingCollection<float[]> work = new(24);
    readonly Fifo done = new(Denoisers.Rate);
    readonly IDenoiser inner; readonly Thread thread;
    long given, returned; double load; volatile Exception? failure;
    public int Offset => inner.Offset;
    public int Pending => (int)(given - returned);
    public double Load => Volatile.Read(ref load);
    public Background(IDenoiser inner)
    {
        this.inner = inner;
        thread = new(() =>
        {
            var clock = new Stopwatch();
            try
            {
                foreach (var frame in work.GetConsumingEnumerable())
                {
                    clock.Restart(); var y = inner.Process(frame); if (y.Length > 0) done.Write(y);
                    load += (clock.Elapsed.TotalMilliseconds / 10 - load) * .02;
                }
            }
            catch (Exception e) { failure = e; }
        }) { IsBackground = true, Name = "Tahimik voice lock", Priority = ThreadPriority.AboveNormal };
        thread.Start();
    }
    public float[] Process(float[] frame)
    {
        if (failure != null) throw new InvalidOperationException("Voice Lock stopped.", failure);
        if (work.TryAdd(frame, 100)) given += frame.Length;
        var y = new float[done.Count]; done.Read(y); returned += y.Length; return y;
    }
    public void Dispose() { work.CompleteAdding(); thread.Join(); inner.Dispose(); work.Dispose(); }
}

/// <summary>Thread-safe sample queue. The oldest audio is dropped when it is full.</summary>
public sealed class Fifo
{
    readonly float[] data; int head, count;
    public Fifo(int capacity, int silence = 0) { data = new float[capacity]; count = silence; }
    public int Count { get { lock (data) return count; } }
    /// <summary>Returns how many old samples had to be dropped.</summary>
    public int Write(ReadOnlySpan<float> x)
    {
        lock (data)
        {
            int drop = Math.Max(0, count + x.Length - data.Length);
            head = (head + drop) % data.Length; count -= drop;
            int at = (head + count) % data.Length, n = Math.Min(x.Length, data.Length - at);
            x[..n].CopyTo(data.AsSpan(at)); x[n..].CopyTo(data);
            count += x.Length; return drop;
        }
    }
    public int Read(Span<float> y)
    {
        lock (data)
        {
            int total = Math.Min(y.Length, count), n = Math.Min(total, data.Length - head);
            data.AsSpan(head, n).CopyTo(y); data.AsSpan(0, total - n).CopyTo(y[n..]);
            head = (head + total) % data.Length; count -= total; return total;
        }
    }
    public void Skip(int n) { lock (data) { n = Math.Min(n, count); head = (head + n) % data.Length; count -= n; } }
}
