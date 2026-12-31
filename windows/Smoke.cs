using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NAudio.Wave;

namespace Tahimik;

/// <summary>
/// Command-line checks. Results go to a text file because this is a windowed program.
/// --process PROFILE[+gpu|+gpufail][+auto][+voice:X,Y,GAIN] in.wav out.wav [voice.wav]    --enroll in.wav voice.wav
/// +auto adds automatic volume.    --latency MIC CABLE CABLEMIC PROFILE SECONDS result.txt
/// --verify setup.exe (is it signed by VB-Audio?)
/// --uninstall [yes|no] (run by the uninstaller)
/// --rename NAME (names the VB-CABLE microphone, exit code 5 means an administrator is needed)
/// --sessions result.txt (which apps use each virtual microphone)
/// --shot PAGE THEME out.png
/// </summary>
static class Smoke
{
    public static int Run(string[] a)
    {
        try
        {
            switch (a[0])
            {
                case "--process": if (a[1].Contains("+gpufail")) GpuVoice.FailAfter = 40; Process(a); return 0;
                case "--enroll": return VoiceSample.Save(ReadWave(a[1]), a[2]) ? 0 : 2;
                case "--verify": return Driver.Signed(a[1]) ? 0 : 3;
                case "--uninstall": return Driver.Uninstall(a.Length > 1 ? a[1] : "ask");
                case "--rename":
                    try { Devices.Rename(a[1]); return 0; }
                    catch (Exception e) { Log.Write("Rename: " + e.Message); return e is UnauthorizedAccessException || (uint)e.HResult == 0x80070005 ? 5 : 1; }
                case "--sessions":
                    using (var e = new NAudio.CoreAudioApi.MMDeviceEnumerator()) using (var w = new StreamWriter(a[1]))
                        foreach (var c in Devices.Cables())
                        {
                            w.WriteLine($"{c.Name} -> {Devices.MicrophoneSide(c)} in use: {Devices.InUse(c)}");
                            foreach (var d in e.EnumerateAudioEndPoints(NAudio.CoreAudioApi.DataFlow.Capture, NAudio.CoreAudioApi.DeviceState.Active)) using (d)
                                if (d.FriendlyName == Devices.MicrophoneSide(c)) { var s = d.AudioSessionManager.Sessions; for (int i = 0; i < s.Count; i++) w.WriteLine($"  {s[i].State} pid {s[i].GetProcessID}"); }
                        }
                    return 0;
                case "--latency": Live(a); return 0;
                default: Shot(a); return 0;
            }
        }
        catch (Exception e) { Log.Write("Check: " + e); File.WriteAllText(a[^1] + ".error.txt", e.ToString()); return 1; }
    }
    public static float[] ReadWave(string file)
    {
        using var r = new WaveFileReader(file); var p = r.ToSampleProvider();
        if (r.WaveFormat.SampleRate != Denoisers.Rate) throw new InvalidDataException("Use a 48 kHz WAV file.");
        int ch = r.WaveFormat.Channels; var b = new float[48000 * ch]; var list = new List<float>(); int n;
        while ((n = p.Read(b, 0, b.Length)) > 0) for (int i = 0; i + ch <= n; i += ch) { float s = 0; for (int c = 0; c < ch; c++) s += b[i + c]; list.Add(s / ch); }
        return [.. list];
    }
    static void Process(string[] a)
    {
        var x = ReadWave(a[2]); var leveler = a[1].Contains("+auto") ? new Leveler() : null; var tone = a[1].Split("+voice:") is [_, var v] ? new Tone() : null; var set = tone == null ? [] : a[1].Split("+voice:")[1].Split(',').Select(n => double.Parse(n, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        using var d = Denoisers.Create(a[1].Split('+')[0], a.Length > 4 ? Path.GetFullPath(a[4]) : null, false, a[1].Contains("+gpu"));
        var y = new List<float>(); var watch = System.Diagnostics.Stopwatch.StartNew(); var cpu = Environment.CpuUsage.TotalTime; double worst = 0;
        for (int i = 0; i + 480 <= x.Length; i += 480)
        {
            double t = watch.Elapsed.TotalMilliseconds; var part = d.Process(x[i..(i + 480)]); part = leveler?.Process(part) ?? part; tone?.Process(part, new(set[0], set[1], set[2])); y.AddRange(part); worst = Math.Max(worst, watch.Elapsed.TotalMilliseconds - t);
        }
        double load = watch.Elapsed.TotalSeconds / (x.Length / 48000.0);
        // Remove the engine delay so the result lines up with the input.
        var o = y.Skip(d.Offset).ToArray();
        using (var w = new WaveFileWriter(a[3], WaveFormat.CreateIeeeFloatWaveFormat(48000, 1))) w.WriteSamples(o, 0, o.Length);
        File.WriteAllText(a[3] + ".txt", $"{a[1]} load {load:P1} worst {worst:F1} ms {Denoisers.GpuProblem} cpu {(Environment.CpuUsage.TotalTime - cpu).TotalSeconds * 100 * Denoisers.Rate / x.Length:F0}% of a core, delay {(d.Offset + d.Pending) / 48.0:F0} ms");
    }
    /// <summary>Runs the live engine and records what other apps would hear.</summary>
    static void Live(string[] a)
    {
        static Device Find(List<Device> l, string n) => l.First(d => d.Name.Contains(n, StringComparison.OrdinalIgnoreCase));
        var mic = Find(Devices.Microphones(), a[1]); var cable = Find(Devices.Cables(), a[2]);
        using var engine = new Engine(); engine.SetProfile(a[4]); engine.Start(mic.Id, cable.Id, null);
        if (engine.Error != null) throw new InvalidOperationException(engine.Error);
        using var e = new NAudio.CoreAudioApi.MMDeviceEnumerator();
        using var virtualMic = e.EnumerateAudioEndPoints(NAudio.CoreAudioApi.DataFlow.Capture, NAudio.CoreAudioApi.DeviceState.Active).First(d => d.FriendlyName.Contains(a[3], StringComparison.OrdinalIgnoreCase));
        using var rec = new NAudio.CoreAudioApi.WasapiCapture(virtualMic); using var w = new WaveFileWriter(a[6] + ".wav", rec.WaveFormat);
        // Record the real microphone too. The shift between both files checks the displayed delay.
        using var realMic = e.GetDevice(mic.Id); using var direct = new NAudio.CoreAudioApi.WasapiCapture(realMic); using var w2 = new WaveFileWriter(a[6] + ".mic.wav", direct.WaveFormat);
        double at = 0, at2 = 0; var clock = System.Diagnostics.Stopwatch.StartNew();
        rec.DataAvailable += (_, d) => { if (at == 0) at = clock.Elapsed.TotalMilliseconds - 1000.0 * d.BytesRecorded / rec.WaveFormat.AverageBytesPerSecond; w.Write(d.Buffer, 0, d.BytesRecorded); };
        direct.DataAvailable += (_, d) => { if (at2 == 0) at2 = clock.Elapsed.TotalMilliseconds - 1000.0 * d.BytesRecorded / direct.WaveFormat.AverageBytesPerSecond; w2.Write(d.Buffer, 0, d.BytesRecorded); };
        rec.StartRecording(); direct.StartRecording();
        using var log = new StreamWriter(a[6]); log.WriteLine(cable.Name + " -> " + Devices.MicrophoneSide(cable));
        for (int i = 0; i < int.Parse(a[5]); i++) { for (int k = 0; k < 10; k++) { Thread.Sleep(100); engine.Read(); } log.WriteLine($"{engine.ActiveProfile} {engine.Read()} {engine.Error}"); }
        log.WriteLine($"start {at:F1} {at2:F1}"); rec.StopRecording(); direct.StopRecording(); Thread.Sleep(300);
    }
    static void Shot(string[] a)
    {
        var app = new App(); app.SetTheme(a[2]); app.Settings.ShowStats = true; var w = new MainWindow(app, true) { Left = -4000, ShowInTaskbar = false, ShowActivated = false };
        if (a[1].StartsWith("gpu")) { app.Settings.Gpu = true; app.Settings.Profile = "lock"; Denoisers.Report(false, "Your graphics card stopped responding."); }
        w.Show(); w.Demo(); if (a[1] == "apps") w.ShowApps(); else if (a[1].StartsWith("gpu")) w.ShowPage(a[1] == "gpu" ? 0 : 2); else if (a[1] == "stats") w.ShowStats(); else w.ShowPage(int.Parse(a[1])); w.UpdateLayout();
        app.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        var root = (FrameworkElement)w.Content; const double s = 1.5; var m = root.Margin; double width = root.ActualWidth + m.Left + m.Right, height = root.ActualHeight + m.Top;
        var v = new DrawingVisual(); using (var c = v.RenderOpen())
        {
            c.DrawRectangle(new SolidColorBrush(a[2] == "Light" ? Color.FromRgb(243, 243, 243) : Color.FromRgb(32, 32, 32)), null, new(0, 0, width, height));
            c.DrawRectangle(new VisualBrush(root) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, new(m.Left, m.Top, root.ActualWidth, root.ActualHeight));
        }
        var b = new RenderTargetBitmap((int)(width * s), (int)(height * s), 96 * s, 96 * s, PixelFormats.Pbgra32); b.Render(v);
        var p = new PngBitmapEncoder(); p.Frames.Add(BitmapFrame.Create(b)); using var f = File.Create(a[3]); p.Save(f);
    }
}
