using System.IO;
using System.Runtime.InteropServices;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace Tahimik;

/// <summary>
/// VoxLock on the graphics card through DirectML. The normal runtime has no GPU support, so a second
/// one is loaded from the gpu folder. If the card fails, processing continues on the processor.
/// </summary>
sealed class GpuVoice : IDenoiser
{
    // Ten 8 ms frames per run. Each frame sees 32 ms, so 24 ms carry over between runs.
    const int Hop = 128, Window = 512, Frames = 10, Fresh = Hop * Frames, Carry = Window - Hop;
    static readonly Lock gate = new(); static bool loaded;
    readonly Func<IDenoiser> backup; IDenoiser? cpu;
    readonly InferenceSession session; readonly DenseTensor<float> magnitude, context;
    DenseTensor<float> h = new([6, 32, 256]), c = new([6, 32, 256]);
    readonly float[] wave = new float[Carry + Fresh], sum = new float[Carry + Fresh], block = new float[Fresh * 3], filter;
    readonly float[] past; readonly Upsampler up = new(3);
    int filled, quiet;

    public int Offset => cpu?.Offset ?? Carry * 3 + 35 + filter.Length / 2;
    public int Pending => cpu?.Pending ?? filled;

    public GpuVoice(string enrollModel, string chunkModel, float[] voice, Func<IDenoiser> backup)
    {
        this.backup = backup; Load();
        filter = Lowpass(145); past = new float[filter.Length - 1];
        using (var enroll = new InferenceSession(enrollModel, new SessionOptions { IntraOpNumThreads = 1 }))
        {
            var sample = Loudest(Down(voice, new float[filter.Length - 1]));
            using var r = enroll.Run([NamedOnnxValue.CreateFromTensor("enroll", new DenseTensor<float>(sample, [1, sample.Length]))]);
            magnitude = r.First(v => v.Name == "enroll_mag").AsTensor<float>().ToDenseTensor(); context = r.First(v => v.Name == "context").AsTensor<float>().ToDenseTensor();
        }
        using var options = new SessionOptions { EnableMemoryPattern = false, ExecutionMode = ExecutionMode.ORT_SEQUENTIAL, IntraOpNumThreads = 1, LogSeverityLevel = OrtLoggingLevel.ORT_LOGGING_LEVEL_ERROR };
        options.AppendExecutionProvider_DML(0);
        session = new(chunkModel, options);
        try { Infer(); Infer(); } catch { session.Dispose(); throw; } // the first runs compile shaders
        h = new([6, 32, 256]); c = new([6, 32, 256]); Array.Clear(sum);
    }
    static void Load()
    {
        lock (gate)
        {
            if (loaded) return;
            var folder = Path.Combine(AppContext.BaseDirectory, "gpu");
            NativeLibrary.Load(Path.Combine(folder, "DirectML.dll")); var runtime = NativeLibrary.Load(Path.Combine(folder, "onnxruntime-directml.dll"));
            OrtEnv.DisableDllImportResolver = true;
            NativeLibrary.SetDllImportResolver(typeof(InferenceSession).Assembly, (name, _, _) => name.StartsWith("onnxruntime") ? runtime : IntPtr.Zero);
            loaded = true;
        }
    }
    public float[] Process(float[] frame)
    {
        if (cpu != null) return cpu.Process(frame);
        frame.CopyTo(block, filled); filled += frame.Length;
        if (filled < block.Length) return [];
        filled = 0;
        Down(block, past).CopyTo(wave, Carry);
        float peak = 0; foreach (var v in block) peak = Math.Max(peak, Math.Abs(v));
        quiet = peak < .001f ? quiet + 1 : 0;
        var y = new float[Fresh];
        if (quiet > 6) Array.Clear(sum);
        else
        {
            try { Infer(); }
            catch (Exception e)
            {
                Log.Write("GPU: " + e.Message); cpu = backup(); Denoisers.Report(false, "Your graphics card stopped responding."); return new float[block.Length];
            }
            for (int i = 0; i < Fresh; i++) y[i] = sum[i] * (-.5f / 1.5f); // the model's gain over the summed window
            Array.Copy(sum, Fresh, sum, 0, Carry); Array.Clear(sum, Carry, Fresh);
        }
        Array.Copy(wave, Fresh, wave, 0, Carry);
        return up.Process(y);
    }
    /// <summary>For tests: fail after this many runs.</summary>
    public static int FailAfter = -1;
    void Infer()
    {
        if (FailAfter >= 0 && FailAfter-- == 0) throw new InvalidOperationException("Test failure");
        using var r = session.Run([NamedOnnxValue.CreateFromTensor("wav", new DenseTensor<float>(wave, [1, wave.Length])), NamedOnnxValue.CreateFromTensor("enroll_mag", magnitude),
            NamedOnnxValue.CreateFromTensor("context", context), NamedOnnxValue.CreateFromTensor("h", h), NamedOnnxValue.CreateFromTensor("c", c)]);
        foreach (var v in r)
            if (v.Name == "h_out") h = v.AsTensor<float>().ToDenseTensor().Reshape([6, 32, 256]).ToDenseTensor();
            else if (v.Name == "c_out") c = v.AsTensor<float>().ToDenseTensor().Reshape([6, 32, 256]).ToDenseTensor();
            else
            {
                var f = v.AsTensor<float>().ToDenseTensor().Buffer.Span;
                for (int k = 0; k < Frames; k++) for (int i = 0; i < Window; i++) sum[k * Hop + i] += f[k * Window + i];
            }
    }
    static float[] Lowpass(int taps)
    {
        var k = new float[taps]; double total = 0;
        for (int i = 0; i < taps; i++)
        {
            double t = i - taps / 2, x = 2 * 7600.0 / Denoisers.Rate, w = .42 - .5 * Math.Cos(2 * Math.PI * i / (taps - 1)) + .08 * Math.Cos(4 * Math.PI * i / (taps - 1));
            k[i] = (float)(w * (t == 0 ? x : Math.Sin(Math.PI * x * t) / (Math.PI * t))); total += k[i];
        }
        for (int i = 0; i < taps; i++) k[i] /= (float)total;
        return k;
    }
    /// <summary>48 kHz to 16 kHz. The tail of the input is kept in history.</summary>
    float[] Down(float[] x, float[] history)
    {
        float[] all = [.. history, .. x]; var y = new float[x.Length / 3];
        for (int n = 0; n < y.Length; n++) { float s = 0; for (int k = 0; k < filter.Length; k++) s += all[n * 3 + k] * filter[k]; y[n] = s; }
        Array.Copy(all, all.Length - history.Length, history, 0, history.Length); return y;
    }
    static float[] Loudest(float[] x)
    {
        const int length = 48000; if (x.Length < length) throw new InvalidDataException("The voice sample is too short.");
        double now = 0, best; int at = 0;
        for (int i = 0; i < length; i++) now += x[i] * x[i];
        best = now;
        for (int i = length; i < x.Length; i++) { now += x[i] * x[i] - x[i - length] * x[i - length]; if (now > best) { best = now; at = i - length + 1; } }
        return x[at..(at + length)];
    }
    public void Dispose() { session.Dispose(); cpu?.Dispose(); }
}
