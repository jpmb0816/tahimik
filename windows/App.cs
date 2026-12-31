using System.Diagnostics;
using System.Runtime;
using System.Windows;
using System.Windows.Threading;
using NAudio.CoreAudioApi;
using Forms = System.Windows.Forms;

namespace Tahimik;

public class App : Application
{
    public readonly Settings Settings = Settings.Load();
    public readonly Engine Engine = new();
    public Device? Microphone, Cable, Speaker;
    /// <summary>Raised on the UI thread when anything the window or tray shows has changed.</summary>
    public event Action? Refreshed;
    Forms.NotifyIcon tray = null!; MainWindow window = null!; string? running;
    readonly DispatcherTimer watch = new() { Interval = TimeSpan.FromSeconds(4) };
    readonly DispatcherTimer rest = new() { Interval = TimeSpan.FromSeconds(1) }; bool checking;
    /// <summary>Lets the processor cool down while no app uses the microphone and the window is closed.</summary>
    async void Rest()
    {
        if (checking) return;
        checking = true; var cable = Cable; bool watching = window.IsVisible && window.WindowState != WindowState.Minimized;
        bool idle = !watching && !Settings.Listen && cable != null && !await Task.Run(() => Devices.InUse(cable));
        checking = false;
        if (Quitting || idle == Engine.Resting) return;
        Engine.Resting = idle; Refresh();
    }
    System.Drawing.Icon live = null!, idle = null!;

    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length > 0 && args[0] is "--process" or "--enroll" or "--verify" or "--sessions" or "--rename" or "--remove-driver" or "--shot" or "--latency") return Smoke.Run(args);
        using var mutex = new Mutex(true, @"Local\Tahimik.App", out bool first);
        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Tahimik.Show");
        if (!first) { show.Set(); return 0; }
        var app = new App();
        ThreadPool.RegisterWaitForSingleObject(show, (_, _) => app.Dispatcher.BeginInvoke(app.ShowWindow), null, -1, false);
        app.Begin(args.Contains("--tray"));
        return app.Run();
    }

    void Begin(bool quiet)
    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        GCSettings.LatencyMode = GCLatencyMode.SustainedLowLatency;
        DispatcherUnhandledException += (_, e) => { Log.Write("Window: " + e.Exception); e.Handled = true; };
        SetTheme(Settings.Theme);
        Engine.Changed += () => Dispatcher.BeginInvoke(Refresh);
        live = MakeIcon(false); idle = MakeIcon(true);
        tray = new() { Icon = live, Visible = true, Text = "Tahimik", ContextMenuStrip = new() };
        tray.ContextMenuStrip.Opening += (_, e) => { BuildMenu(tray.ContextMenuStrip); e.Cancel = false; };
        tray.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) ShowWindow(); };
        window = new(this); MainWindow = window;
        Apply(); Connect(true);
        watch.Tick += (_, _) =>
        {
            string now; try { now = Devices.Signature(); } catch (Exception) { return; }
            if (now == devices && Engine.Running) return;
            devices = now; Connect(false);
        }; watch.Start(); rest.Tick += (_, _) => Rest(); rest.Start();
        Denoisers.GpuChanged += () => Dispatcher.BeginInvoke(() =>
        {
            if (Quitting) return;
            if (Settings.Gpu && Denoisers.GpuProblem is string p) tray.ShowBalloonTip(8000, "Hardware acceleration failed", p + " Your microphone still works, using the processor (CPU).", Forms.ToolTipIcon.Warning);
            Refresh();
        });
        SessionEnding += (_, _) => Quit();
        if (!quiet) ShowWindow();
    }
    public void SetTheme(string theme) { Settings.Theme = theme; ThemeMode = theme switch { "Light" => ThemeMode.Light, "Dark" => ThemeMode.Dark, _ => ThemeMode.System }; }

    /// <summary>Chooses devices and restarts audio if they changed or stopped.</summary>
    public void Connect(bool force)
    {
        try
        {
            Microphone = Devices.Pick(Devices.Microphones(), Settings.Microphone, DataFlow.Capture);
            Cable = Devices.PickOutput(Settings.Output);
            Speaker = Devices.Pick(Devices.Speakers(), Settings.Speaker, DataFlow.Render);
        }
        catch (Exception e) { Log.Write("Devices: " + e.Message); return; }
        var speaker = Settings.Listen && Speaker?.Id != Cable?.Id ? Speaker?.Id : null;
        var wanted = $"{Microphone?.Id}|{Cable?.Id}|{speaker}";
        if (!force && wanted == running && (Engine.Running || Microphone == null)) return;
        running = wanted; Engine.Start(Microphone?.Id, Cable?.Id, speaker);
    }
    /// <summary>Applies switches and the profile, then saves.</summary>
    public void Apply()
    {
        Engine.Muted = Settings.Muted; Engine.AutoVolume = Settings.AutoVolume; Engine.ListenVolume = (float)Settings.ListenVolume; Engine.Voice = Settings.Voice;
        Engine.Gpu = Settings.Gpu; var wanted = Settings.Enabled ? Settings.Profile : "off";
        if (wanted != loaded) { loaded = wanted; Engine.SetProfile(wanted); }
        Settings.Save(); Refresh();
    }
    string? loaded, devices;
    public void ReloadProfile() { loaded = null; Apply(); }

    public string Status => Engine.Error != null && !Engine.Running ? Engine.Error
        : Settings.Muted ? "Microphone muted"
        : !Settings.Enabled ? "Noise cancelling is off. Your mic passes through."
        : Engine.Resting ? "Ready. Waiting for an app to use the mic."
        : Engine.Loading ? "Loading…"
        : Settings.Profile == "lock" && !System.IO.File.Exists(Settings.VoiceFile) ? "Voice Lock needs a voice sample"
        : Cable == null ? "Virtual microphone not installed" : $"{Profile.Get(Settings.Profile).Name} is on";
    void Refresh()
    {
        if (Quitting) return;
        tray.Icon = Settings.Muted || !Settings.Enabled || !Engine.Running ? idle : live;
        var text = "Tahimik – " + Status; tray.Text = text.Length > 63 ? text[..63] : text;
        Refreshed?.Invoke();
    }
    public void ShowWindow() { window.Show(); if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal; window.Activate(); }
    public void Hidden()
    {
        if (Settings.TrayHintShown) return;
        Settings.TrayHintShown = true; Settings.Save();
        tray.ShowBalloonTip(5000, "Tahimik is still running", "Right-click its icon near the clock for quick options or to exit.", Forms.ToolTipIcon.Info);
    }
    public bool Quitting { get; private set; }
    public void Quit()
    {
        if (Quitting) return;
        Quitting = true; watch.Stop(); rest.Stop(); tray.Visible = false; tray.Dispose(); Engine.Dispose(); Shutdown();
    }

    void BuildMenu(Forms.ContextMenuStrip menu)
    {
        menu.Items.Clear();
        Forms.ToolStripMenuItem Item(string text, Action click, bool on = false, bool enabled = true)
        {
            var i = new Forms.ToolStripMenuItem(text) { Checked = on, Enabled = enabled };
            i.Click += (_, _) => Dispatcher.BeginInvoke(click); return i;
        }
        var open = Item("Open Tahimik", ShowWindow); open.Font = new(open.Font, System.Drawing.FontStyle.Bold); menu.Items.Add(open);
        menu.Items.Add(new Forms.ToolStripMenuItem(Status) { Enabled = false });
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(Item("Noise cancelling", () => { Settings.Enabled = !Settings.Enabled; Apply(); }, Settings.Enabled));
        menu.Items.Add(Item("Mute microphone", () => { Settings.Muted = !Settings.Muted; Apply(); }, Settings.Muted));
        menu.Items.Add(Item("Listen to myself", () => { Settings.Listen = !Settings.Listen; Apply(); Connect(false); }, Settings.Listen));
        menu.Items.Add(new Forms.ToolStripSeparator());
        var profiles = new Forms.ToolStripMenuItem("Profile");
        foreach (var p in Profile.All) profiles.DropDownItems.Add(Item(p.Name, () => { Settings.Profile = p.Id; Settings.Enabled = true; Apply(); if (p.Id == "lock" && !System.IO.File.Exists(Settings.VoiceFile)) ShowWindow(); }, Settings.Profile == p.Id));
        menu.Items.Add(profiles);
        var gain = new Forms.ToolStripMenuItem($"Fader gain ({Settings.Gain:+0.#;-0.#;0} dB)");
        foreach (int g in new[] { 12, 9, 6, 3, 0, -6, -12 }) gain.DropDownItems.Add(Item($"{g:+0;-0;0} dB", () => { Settings.Gain = g; Apply(); }, Math.Abs(Settings.Gain - g) < .05));
        menu.Items.Add(gain);
        menu.Items.Add(Item("Reset voice color", () => { Settings.ColorX = Settings.ColorY = 0; Apply(); }, false, Settings.ColorX != 0 || Settings.ColorY != 0));
        var mics = new Forms.ToolStripMenuItem("Microphone");
        mics.DropDownItems.Add(Item("Windows default", () => { Settings.Microphone = null; Apply(); Connect(false); }, Settings.Microphone == null));
        foreach (var d in Devices.Microphones()) mics.DropDownItems.Add(Item(d.Name.Replace("&", "&&"), () => { Settings.Microphone = d.Id; Apply(); Connect(false); }, Settings.Microphone == d.Id));
        var outs = new Forms.ToolStripMenuItem("Send clean voice to"); menu.Items.Add(outs);
        foreach (var d in Devices.Outputs()) outs.DropDownItems.Add(Item(d.Name.Replace("&", "&&"), () => { Settings.Output = d.Id; Apply(); Connect(false); }, Cable?.Id == d.Id));
        menu.Items.Add(mics);
        menu.Items.Add(Item(Settings.Gpu && Denoisers.GpuProblem != null ? "Hardware acceleration (GPU): failed, using CPU" : "Hardware acceleration (GPU)", () => { Settings.Gpu = !Settings.Gpu; ReloadProfile(); }, Settings.Gpu));
        menu.Items.Add(Item("Live stats", () => { Settings.ShowStats = !Settings.ShowStats; Apply(); if (Settings.ShowStats) { ShowWindow(); window.ShowStats(); } }, Settings.ShowStats));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(Item("Start with Windows", () => { SignIn.Enabled = !SignIn.Enabled; Refresh(); }, SignIn.Enabled, !SignIn.Everyone));
        menu.Items.Add(Item("Setup guide", () => { ShowWindow(); window.ShowPage(1); }));
        menu.Items.Add(Item("About Tahimik", () => { ShowWindow(); window.ShowPage(3); }));
        menu.Items.Add(Item("Windows sound settings", () => Open("ms-settings:sound")));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(Item("Exit", Quit));
    }
    public static void Open(string address) { try { Process.Start(new ProcessStartInfo(address) { UseShellExecute = true }); } catch (Exception e) { Log.Write(e.Message); } }

    static System.Drawing.Icon MakeIcon(bool gray)
    {
        using var stream = GetResourceStream(new Uri("pack://application:,,,/Tahimik;component/Tahimik.ico")).Stream;
        using var icon = new System.Drawing.Icon(stream, Forms.SystemInformation.SmallIconSize);
        using var b = icon.ToBitmap();
        if (gray)
            for (int y = 0; y < b.Height; y++) for (int x = 0; x < b.Width; x++)
                { var c = b.GetPixel(x, y); int v = (c.R * 3 + c.G * 6 + c.B) / 10; b.SetPixel(x, y, System.Drawing.Color.FromArgb(c.A, v, v, v)); }
        return System.Drawing.Icon.FromHandle(b.GetHicon());
    }
}
