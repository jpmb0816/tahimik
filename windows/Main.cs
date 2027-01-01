using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using NAudio.Wave;

namespace Tahimik;

public partial class MainWindow : Window
{
    readonly App app; bool busy, installing, recording;
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    readonly Queue<(double In, double Out)> history = new();
    int ticks;
    static readonly Brush good = Frozen(0x22, 0xB0, 0x6A), warn = Frozen(0xD9, 0x97, 0x1E), off = Frozen(0x88, 0x88, 0x88);
    static Brush Frozen(byte r, byte g, byte b) { var x = new SolidColorBrush(Color.FromRgb(r, g, b)); x.Freeze(); return x; }
    Settings S => app.Settings;

    public MainWindow(App app, bool demo = false)
    {
        this.app = app; busy = true; InitializeComponent();
        Logo.Source = BitmapDecoder.Create(new Uri("pack://application:,,,/Tahimik;component/Tahimik.ico"), BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames.MaxBy(f => f.PixelWidth);
        foreach (var p in Profile.All)
        {
            var text = new StackPanel(); text.Children.Add(Text(p.Name, "Title")); text.Children.Add(Text(p.Summary, "Dim"));
            var row = new DockPanel(); var icon = Text(p.Icon, "Icon"); icon.Margin = new(0, 0, 14, 0); row.Children.Add(icon); row.Children.Add(text);
            var r = new RadioButton { Style = (Style)Resources["Pick"], Content = row, Tag = p.Id, GroupName = "Profile", ToolTip = p.Engine };
            System.Windows.Automation.AutomationProperties.SetName(r, p.Name);
            r.Click += (_, _) => { S.Profile = p.Id; app.Apply(); };
            Profiles.Children.Add(r);
        }
        AboutLogo.Source = Logo.Source; BuildGuide();
        AboutText.Text = $"Version {typeof(App).Assembly.GetName().Version!.ToString(3)}";
        MaxHeight = SystemParameters.WorkArea.Height; Height = Math.Min(Height, MaxHeight - 20);
        timer.Tick += (_, _) => Tick();
        IsVisibleChanged += (_, _) =>
        {
            // Tray startup and changes while hidden skip Refresh until the window opens.
            if (IsVisible && !demo) Refresh();
            else Clock();
            ShowLink();
        };
        StateChanged += (_, _) => { Clock(); ShowLink(); };
        busy = false;
        if (!demo) app.Refreshed += Refresh;
    }
    TextBlock Text(string text, string style) => new() { Text = text, Style = (Style)Resources[style] };

    void BuildGuide()
    {
        void Step(int n, string title, string body, string? button = null, Action? click = null)
        {
            var text = new StackPanel(); text.Children.Add(Text(title, "Title")); var b = Text(body, "Dim"); b.Margin = new(0, 3, 0, 0); text.Children.Add(b);
            if (button != null) { var x = new Button { Content = button, Margin = new(0, 10, 0, 0) }; x.Click += (_, _) => click!(); text.Children.Add(x); }
            var badge = new Border { Width = 28, Height = 28, CornerRadius = new(14), Background = (Brush)Resources["Brand"], Margin = new(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Top, Child = new TextBlock { Text = n.ToString(), Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
            var row = new DockPanel(); row.Children.Add(badge); row.Children.Add(text);
            Steps.Children.Add(new Border { Style = (Style)Resources["Card"], Child = row });
        }
        Step(1, "Install the virtual microphone", "Click the button, allow the Windows prompt, then click Install Driver in the VB-CABLE window. Restart the PC if it asks you to or if the device does not appear.", "Download and install VB-CABLE", () => InstallClick(this, new()));
        Step(2, "Choose your real microphone", "On the Microphone page, pick the mic you speak into. Speak and watch the orange line move in Live stats.");
        Step(3, "Pick a profile", "Start with Loud music. If you still hear someone singing or talking, use Voice Lock and record your voice once.");
        Step(4, "Shape your voice", "Voice color and gain works like the Color Panel and Fader Gain in Voicemeeter. Left is warmer, right is clearer, up is brighter, and near the top adds echo. If you also use Voicemeeter, set its color and gain to neutral so they do not add up.");
        Step(5, "Choose the clean microphone in your app", "Your app must listen to the virtual microphone, not your real one. “Set up your app” below has the steps for Discord, Zoom, OBS, games and more.", "Show the steps", ShowApps);
        Step(6, "Turn off the other app's noise suppression", "Two filters in a row can make your voice sound thin.");
        Apps.ItemsSource = AppGuide.All; Apps.SelectedIndex = 0; link.Tick += (_, _) => ShowLink();
        void Ask(string q, string a) { var e = new Expander { Header = q, Content = new TextBlock { Text = a, TextWrapping = TextWrapping.Wrap, Margin = new(4) }, Margin = new(0, 0, 0, 6), HorizontalAlignment = HorizontalAlignment.Stretch }; Help.Children.Add(e); }
        var title = Text("Common questions", "Title"); title.Margin = new(0, 0, 0, 10); Help.Children.Add(title);
        Ask("Nobody can hear me", "Follow “Set up your app” above and wait for the green check. Also check that Tahimik is running in the tray and that it is not muted. Listen to myself lets you check the result.");
        Ask("I still hear singing", "Singing is a voice, so general filters may keep parts of it. Use Voice Lock with your own voice sample. Moving closer to the mic also helps a lot.");
        Ask("My voice sounds cut or robotic", "Move closer to the mic, or try Balanced or Natural. If music is much louder than your voice, some of it is lost before any filter can help.");
        Ask("How do I keep my voice out of a screen share?", "Use VB-CABLE and turn off Listen to myself. Tahimik uses exclusive playback on VB-CABLE. Mute in Tahimik to silence its output even when another app is recording.");
        Ask("There is a delay when I listen to myself", "The total is shown in Live stats. Bluetooth headphones add more that Windows does not always report. Lite has the lowest delay and Voice Lock the highest.");
        Ask("I hear crackling or dropouts", "Choose Balanced or Lite and close heavy programs. A few dropouts right after changing a device are normal.");
        Ask("How do I remove the driver?", "Open Settings → Install or remove VB-CABLE, then click Remove Driver in its window and restart. Uninstalling Tahimik also offers to remove it.");
    }

    readonly DispatcherTimer link = new() { Interval = TimeSpan.FromSeconds(2) };
    string MicName => app.Cable != null && Devices.IsCable(app.Cable) ? Devices.MicrophoneSide(app.Cable) : "CABLE Output (VB-Audio Virtual Cable)";
    public void ShowApps() { ShowPage(1); Dispatcher.BeginInvoke(() => AppCard.BringIntoView(), DispatcherPriority.Loaded); }
    void AppGuideClick(object s, RoutedEventArgs e) => ShowApps();
    void AppPicked(object s, SelectionChangedEventArgs e) => ShowSteps();
    void ShowSteps()
    {
        if (Apps.SelectedItem is not AppGuide guide) return;
        AppSteps.Children.Clear(); int n = 0;
        foreach (var step in guide.Steps)
        {
            var row = new DockPanel { Margin = new(0, 0, 0, 8) }; var number = Text($"{++n}.", "Title"); number.Width = 26; row.Children.Add(number);
            var t = new TextBlock { TextWrapping = TextWrapping.Wrap }; var parts = step.Split("{mic}");
            for (int i = 0; i < parts.Length; i++) { if (i > 0) t.Inlines.Add(new System.Windows.Documents.Run(MicName) { FontWeight = FontWeights.SemiBold, Foreground = (Brush)Resources["Brand"] }); t.Inlines.Add(parts[i]); }
            row.Children.Add(t); AppSteps.Children.Add(row);
        }
        ShowLink();
    }
    /// <summary>Tells the user whether any app is listening to the virtual microphone right now.</summary>
    void ShowLink()
    {
        bool run = IsVisible && WindowState != WindowState.Minimized && Tab1.IsChecked == true; link.IsEnabled = run;
        bool used = false; try { used = run && app.Cable != null && Devices.IsCable(app.Cable) && Devices.InUse(app.Cable); } catch (Exception) { }
        LinkIcon.Text = used ? "\uE73E" : app.Cable == null ? "\uE7BA" : "\uE946"; LinkIcon.Foreground = used ? good : app.Cable == null ? warn : off;
        LinkText.Text = app.Cable != null && !Devices.IsCable(app.Cable) ? $"Your clean voice goes to “{app.Cable.Name}”. To use these steps, choose CABLE Input under “Send clean voice to” on the Microphone page." : app.Cable == null ? "Install the virtual microphone first (step 1)." : used ? "Connected. An app is using your clean microphone now." : "Waiting for an app. Join a call or start a mic test, and this turns green when it connects.";
    }

    public void ShowPage(int page) => ((RadioButton)(page switch { 1 => Tab1, 2 => Tab2, 3 => Tab3, _ => Tab0 })).IsChecked = true;
    void TabChecked(object sender, RoutedEventArgs e)
    {
        if (Page3 == null) return;
        Page0.Visibility = Show(Tab0.IsChecked == true); Page1.Visibility = Show(Tab1.IsChecked == true); Page2.Visibility = Show(Tab2.IsChecked == true); Page3.Visibility = Show(Tab3.IsChecked == true); ShowSteps();
        Scroll.ScrollToTop(); if (!busy) Clock();
    }
    static Visibility Show(bool on) => on ? Visibility.Visible : Visibility.Collapsed;

    public void Refresh()
    {
        if (!IsVisible) return;
        busy = true;
        Fill(Mics, Devices.Microphones(), app.Microphone); Fill(Speakers, Devices.Speakers(), app.Speaker); Fill(Cables, Devices.Outputs(), app.Cable);
        bool sample = File.Exists(Settings.VoiceFile), needsVoice = S.Profile == "lock" && !sample;
        StatusText.Text = app.Status;
        Dot.Fill = !app.Engine.Running || app.Cable == null || (S.Enabled && needsVoice) ? warn : S.Enabled && !S.Muted ? good : off;
        Power.IsChecked = S.Enabled; MuteIcon.Text = S.Muted ? "\uF781" : "\uE720"; Mute.ToolTip = S.Muted ? "Unmute microphone" : "Mute microphone";
        System.Windows.Automation.AutomationProperties.SetName(Mute, (string)Mute.ToolTip);
        if (S.Muted) Mute.SetResourceReference(StyleProperty, "AccentButtonStyle"); else Mute.ClearValue(StyleProperty);
        bool borrowed = app.Cable != null && Devices.Borrowed(app.Cable);
        CableCard.Visibility = Show(app.Cable == null || borrowed || installing); CableTitle.Text = borrowed ? "Recommended: install the virtual microphone" : "Install the virtual microphone";
        if (borrowed && !installing) CableText.Text = "Tahimik is using Steam’s virtual microphone for now. VB-CABLE is a free driver made for this and will not clash with Steam Remote Play."; UseRow.Visibility = Show(app.Cable != null);
        if (app.Cable != null) UseText.Text = Devices.IsCable(app.Cable) ? $"In Discord, Zoom or your game, choose “{Devices.MicrophoneSide(app.Cable)}” as the microphone." : "This is not a virtual microphone, so apps cannot pick it as one. With speakers, your voice can echo.";
        foreach (RadioButton r in Profiles.Children) r.IsChecked = (string)r.Tag == S.Profile;
        VoiceCard.Visibility = Show(S.Profile == "lock");
        if (!recording)
        {
            VoiceTitle.Text = sample ? "Your voice is saved" : "Teach it your voice";
            VoiceText.Text = sample ? "Record again if you change microphones or it cuts your voice." : "Read anything aloud for 10 seconds. Until then, this works like Loud music.";
            VoiceButton.Content = sample ? "Record again" : "Record";
        }
        Fader.Value = S.Gain; ShowVoice();
        Listen.IsChecked = S.Listen; ListenRow.Visibility = Show(S.Listen); Volume.Value = S.ListenVolume;
        StatsSwitch.IsChecked = S.ShowStats; StatsPanel.Visibility = Show(S.ShowStats);
        AutoStart.IsChecked = SignIn.Enabled; AutoStart.IsEnabled = !SignIn.Everyone;
        if (SignIn.Everyone) StartText.Text = "Set for every account by Setup. Change it in Windows Settings → Apps → Startup.";
        var mic = Devices.CableMicrophone(); RenameButton.IsEnabled = mic != null; RenameButton.Content = mic?.Name.StartsWith(Devices.OwnName) == true ? "Restore the name CABLE Output" : "Rename it to Tahimik Microphone";
        bool failed = S.Gpu && Denoisers.GpuProblem != null; Gpu.IsChecked = S.Gpu;
        GpuCard.Visibility = Show(failed && S.Profile == "lock"); GpuProblem.Text = GpuMessage;
        GpuText.Text = !S.Gpu ? "Off. Everything runs on the processor (CPU)." : failed ? GpuFailed
            : S.Profile == "lock" && Denoisers.GpuActive ? "On. Voice Lock is using your graphics card." : "On. Only Voice Lock uses the graphics card. The other profiles run just as well on the processor.";
        if (failed) GpuText.Foreground = warn; else GpuText.ClearValue(TextBlock.ForegroundProperty);
        Auto.IsChecked = S.AutoVolume; Forget.IsEnabled = sample; Themes.SelectedIndex = S.Theme switch { "Light" => 1, "Dark" => 2, _ => 0 };
        busy = false; Clock();
    }
    static string GpuMessage => Denoisers.GpuProblem + " Voice Lock still works, but it is using the processor (CPU) instead.";
    static string GpuFailed => "Failed, using the processor (CPU). " + Denoisers.GpuProblem;
    static void Fill(ComboBox box, List<Device> list, Device? pick)
    {
        if (box.IsDropDownOpen) return;
        if (box.ItemsSource is not List<Device> old || !old.SequenceEqual(list)) box.ItemsSource = list;
        box.SelectedItem = list.Find(d => d.Id == pick?.Id);
    }
    /// <summary>Stats cost nothing while hidden.</summary>
    void Clock()
    {
        bool run = IsVisible && WindowState != WindowState.Minimized && S.ShowStats && Tab0.IsChecked == true;
        if (run && !timer.IsEnabled) { history.Clear(); timer.Start(); } else if (!run) { timer.Stop(); if (!busy) StatusText.Text = app.Status; }
    }
    void Tick()
    {
        var s = app.Engine.Read(); history.Enqueue((s.InputDb, s.OutputDb)); while (history.Count > 120) history.Dequeue();
        Draw(); if (ticks++ % 3 != 0) return;
        if (app.Engine.Running) StatusText.Text = $"{app.Status} · {s.DelayMs:F0} ms delay";
        DelayText.Text = $"{s.DelayMs:F0} ms"; CutText.Text = $"{Math.Max(0, s.InputDb - s.OutputDb):F0} dB"; LoadText.Text = $"{s.Load:P0}"; DropText.Text = s.Dropouts.ToString();
        InText.Text = $"Microphone {s.InputDb:F0} dB"; OutText.Text = $"Cleaned {s.OutputDb:F0} dB";
        PartsText.Text = s.Load > .85 ? "This PC is struggling with this profile. Choose Balanced or Lite for smooth audio." : $"Delay: capture {s.CaptureMs:F0} ms + noise cancelling {s.AlgorithmMs:F0} ms + playback {s.BufferMs:F0} ms";
    }
    void Draw()
    {
        double w = Graph.ActualWidth, h = Graph.ActualHeight; if (w == 0) return;
        PointCollection a = [], b = []; int i = 120 - history.Count;
        foreach (var (x, y) in history) { double px = w * i++ / 119; a.Add(new(px, Y(x))); b.Add(new(px, Y(y))); }
        InLine.Points = a; OutLine.Points = b;
        double Y(double db) => h - 4 - (Math.Clamp(db, -90, 0) + 90) / 90 * (h - 8);
    }
    void ShowVoice()
    {
        GainText.Text = S.Gain <= Voice.Least ? "Off" : $"{S.Gain:+0.0;-0.0;0.0} dB";
        Canvas.SetLeft(PadDot, (Pad.ActualWidth - PadDot.Width) * (S.ColorX + 1) / 2); Canvas.SetTop(PadDot, (Pad.ActualHeight - PadDot.Height) * (1 - S.ColorY) / 2);
    }
    void SetVoice(double x, double y)
    {
        // Snap to the lines so that neutral is easy to find again.
        x = Math.Clamp(x, -1, 1); y = Math.Clamp(y, -1, 1); S.ColorX = Math.Abs(x) < .04 ? 0 : Math.Round(x, 3); S.ColorY = Math.Abs(y) < .04 ? 0 : Math.Round(y, 3);
        app.Engine.Voice = S.Voice; ShowVoice();
    }
    void PadSized(object s, SizeChangedEventArgs e) => ShowVoice();
    void PadDown(object s, System.Windows.Input.MouseButtonEventArgs e) { Pad.Focus(); if (e.ClickCount == 2) { SetVoice(0, 0); S.Save(); return; } Pad.CaptureMouse(); PadMove(s, e); }
    void PadMove(object s, System.Windows.Input.MouseEventArgs e)
    {
        if (!Pad.IsMouseCaptured) return;
        var p = e.GetPosition(Pad); SetVoice((p.X - 9) / (Pad.ActualWidth - 18) * 2 - 1, 1 - (p.Y - 9) / (Pad.ActualHeight - 18) * 2);
    }
    void PadUp(object s, System.Windows.Input.MouseButtonEventArgs e) => Pad.ReleaseMouseCapture();
    void PadDone(object s, System.Windows.Input.MouseEventArgs e) => S.Save();
    void PadKey(object s, System.Windows.Input.KeyEventArgs e)
    {
        var (x, y) = e.Key switch { System.Windows.Input.Key.Left => (-.05, 0.0), System.Windows.Input.Key.Right => (.05, 0), System.Windows.Input.Key.Up => (0, .05), System.Windows.Input.Key.Down => (0, -.05), _ => (0, 0) };
        if (x == 0 && y == 0) return;
        e.Handled = true; SetVoice(S.ColorX + x, S.ColorY + y); S.Save();
    }
    void FaderChanged(object s, RoutedPropertyChangedEventArgs<double> e) { if (busy) return; S.Gain = Math.Round(e.NewValue, 1); app.Engine.Voice = S.Voice; ShowVoice(); }
    void FaderUp(object s, System.Windows.Input.MouseButtonEventArgs e) => S.Save();
    void FaderReset(object s, System.Windows.Input.MouseButtonEventArgs e) { Fader.Value = 0; S.Save(); }
    void VoiceReset(object s, RoutedEventArgs e) { SetVoice(0, 0); Fader.Value = 0; S.Save(); }
    void GraphSized(object sender, SizeChangedEventArgs e) => Draw();

    public void ShowStats() { ShowPage(0); Dispatcher.BeginInvoke(() => StatsPanel.BringIntoView(), DispatcherPriority.Loaded); }
    void PowerClick(object s, RoutedEventArgs e) { S.Enabled = Power.IsChecked == true; app.Apply(); }
    void MuteClick(object s, RoutedEventArgs e) { S.Muted = !S.Muted; app.Apply(); }
    void ListenClick(object s, RoutedEventArgs e) { S.Listen = Listen.IsChecked == true; app.Apply(); app.Connect(false); }
    void StatsClick(object s, RoutedEventArgs e) { S.ShowStats = StatsSwitch.IsChecked == true; app.Apply(); if (S.ShowStats) ShowStats(); }
    void GpuClick(object s, RoutedEventArgs e) { S.Gpu = Gpu.IsChecked == true; app.ReloadProfile(); }
    void GpuRetry(object s, RoutedEventArgs e) => app.ReloadProfile();
    void GpuOff(object s, RoutedEventArgs e) { S.Gpu = false; app.ReloadProfile(); }
    void AutoClick(object s, RoutedEventArgs e) { S.AutoVolume = Auto.IsChecked == true; app.Apply(); }
    void StartClick(object s, RoutedEventArgs e) { SignIn.Enabled = AutoStart.IsChecked == true; Refresh(); }
    void VolumeChanged(object s, RoutedPropertyChangedEventArgs<double> e) { if (busy) return; S.ListenVolume = e.NewValue; app.Engine.ListenVolume = (float)e.NewValue; }
    void MicChanged(object s, SelectionChangedEventArgs e) { if (!busy && Mics.SelectedItem is Device d) { S.Microphone = d.Id; app.Apply(); app.Connect(false); } }
    void SpeakerChanged(object s, SelectionChangedEventArgs e) { if (!busy && Speakers.SelectedItem is Device d) { S.Speaker = d.Id; app.Apply(); app.Connect(false); } }
    void CableChanged(object s, SelectionChangedEventArgs e) { if (!busy && Cables.SelectedItem is Device d) { S.Output = d.Id; app.Apply(); app.Connect(false); Refresh(); } }
    void ListOpened(object? s, EventArgs e) => app.Connect(false);
    void ThemeChanged(object s, SelectionChangedEventArgs e) { if (busy) return; app.SetTheme((string)((ComboBoxItem)Themes.SelectedItem).Content); S.Save(); }
    void GuideClick(object s, RoutedEventArgs e) => ShowPage(1);
    void SoundClick(object s, RoutedEventArgs e) => App.Open("ms-settings:sound");
    const string repo = "https://github.com/jpmb0816/tahimik";
    void RepoClick(object s, RoutedEventArgs e) => App.Open(repo);
    void UpdatesClick(object s, RoutedEventArgs e) => App.Open(repo + "/releases");
    void IssueClick(object s, RoutedEventArgs e) => App.Open(repo + "/issues");
    void LicenseClick(object s, RoutedEventArgs e) => App.Open(Path.Combine(AppContext.BaseDirectory, "notices"));
    void FolderClick(object s, RoutedEventArgs e) => App.Open(Settings.Folder);
    void ExitClick(object s, RoutedEventArgs e) => app.Quit();
    void ForgetClick(object s, RoutedEventArgs e) { try { File.Delete(Settings.VoiceFile); } catch (IOException x) { Log.Write(x.Message); } app.ReloadProfile(); }

    async void RenameClick(object s, RoutedEventArgs e)
    {
        var name = Devices.CableMicrophone()?.Name.StartsWith(Devices.OwnName) == true ? Devices.FirstName : Devices.OwnName; RenameButton.IsEnabled = false;
        try
        {
            int code = await Start(false); if (code == 5) code = await Start(true);
            RenameText.Text = code == 0 ? $"Done. Other apps now show “{name}”. Restart them if they still show the old name." : "Windows did not allow the new name. You can rename it in Windows sound settings.";
        }
        catch (Win32Exception) { RenameText.Text = "The change was canceled."; }
        Refresh();
        async Task<int> Start(bool admin)
        {
            using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!, $"--rename \"{name}\"") { UseShellExecute = true, Verb = admin ? "runas" : "" })!;
            await p.WaitForExitAsync(); return p.ExitCode;
        }
    }

    async void InstallClick(object s, RoutedEventArgs e)
    {
        if (installing) return;
        installing = true; CableButton.IsEnabled = CableButton2.IsEnabled = false; ShowPage(0); Refresh();
        try
        {
            await Driver.Install(t => CableText.Text = t);
            for (int i = 0; i < 10 && app.Cable == null; i++) { await Task.Delay(1000); app.Connect(false); }
            CableText.Text = app.Cable != null ? "Ready. Restart the PC if other apps do not list it yet." : "If you installed the driver, restart your PC to finish. Tahimik will find it by itself.";
        }
        catch (Win32Exception) { CableText.Text = "The installation was canceled. You can try again at any time."; }
        catch (Exception x)
        {
            Log.Write("Driver: " + x); CableText.Text = "The download did not work. The official page was opened instead: download VB-CABLE, extract the ZIP and run VBCABLE_Setup_x64 as administrator."; App.Open(Driver.Page);
        }
        installing = false; CableButton.IsEnabled = CableButton2.IsEnabled = true; Refresh();
    }

    async void VoiceClick(object s, RoutedEventArgs e)
    {
        if (!app.Engine.Running) { VoiceText.Text = "The microphone is not running."; return; }
        recording = true; VoiceButton.IsEnabled = false;
        try
        {
            VoiceTitle.Text = "Get ready…"; VoiceText.Text = "Speak normally, at your usual distance."; await Task.Delay(1500);
            var take = app.Engine.Record(TimeSpan.FromSeconds(10));
            for (int i = 10; i > 0; i--) { VoiceTitle.Text = $"Talk now… {i}"; VoiceText.Text = "“Hello, this is my normal voice. I am recording it so the app can tell me apart from the music.” Then say anything."; await Task.Delay(1000); }
            var raw = await take; VoiceTitle.Text = "Saving…";
            if (!await Task.Run(() => VoiceSample.Save(raw))) { VoiceTitle.Text = "Your voice was too quiet"; VoiceText.Text = "Move closer to the mic and try again."; }
            else { recording = false; app.ReloadProfile(); }
        }
        catch (Exception x) { Log.Write("Voice: " + x); VoiceTitle.Text = "That did not work"; VoiceText.Text = x.Message; }
        VoiceButton.IsEnabled = true; recording = false;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        S.Save();
        if (!app.Quitting) { e.Cancel = true; Hide(); app.Hidden(); }
        base.OnClosing(e);
    }

    /// <summary>Fills the window with sample values for documentation screenshots.</summary>
    public void Demo()
    {
        busy = true; StatusText.Text = "Loud music is on · 88 ms delay"; Dot.Fill = good; Power.IsChecked = true; CableCard.Visibility = VoiceCard.Visibility = ListenRow.Visibility = Visibility.Collapsed;
        Mics.ItemsSource = new[] { new Device("", "Microphone (USB Audio)") }; Mics.SelectedIndex = 0; Cables.ItemsSource = new[] { new Device("", "CABLE Input (VB-Audio Virtual Cable)") }; Cables.SelectedIndex = 0; Themes.SelectedIndex = 0; Auto.IsChecked = StatsSwitch.IsChecked = true; S.ColorX = -.2; S.ColorY = .25; S.Gain = 6; Fader.Value = 6; ShowVoice();
        UseText.Text = "In Discord, Zoom or your game, choose “CABLE Output (VB-Audio Virtual Cable)” as the microphone.";
        foreach (RadioButton r in Profiles.Children) r.IsChecked = (string)r.Tag == "music";
        timer.Stop(); history.Clear(); var n = new Random(4);
        for (int i = 0; i < 120; i++) { bool talk = i is > 35 and < 62 or > 78 and < 110; history.Enqueue((-29 + n.NextDouble() * 6, talk ? -24 + n.NextDouble() * 7 : -84 + n.NextDouble() * 4)); }
        DelayText.Text = "88 ms"; CutText.Text = "56 dB"; LoadText.Text = "54%"; DropText.Text = "0"; InText.Text = "Microphone -28 dB"; OutText.Text = "Cleaned -84 dB"; PartsText.Text = "Example values";
        if (S.Gpu) { foreach (RadioButton r in Profiles.Children) r.IsChecked = (string)r.Tag == "lock"; GpuCard.Visibility = Visibility.Visible; GpuProblem.Text = GpuMessage; GpuText.Text = GpuFailed; GpuText.Foreground = warn; Gpu.IsChecked = true; }
        busy = false; Dispatcher.BeginInvoke(Draw, DispatcherPriority.Loaded);
    }
}

static class VoiceSample
{
    /// <summary>Cleans the recording first, so the sample holds the voice and not the music.</summary>
    public static bool Save(float[] raw, string? file = null)
    {
        using var d = Denoisers.Create("music"); var clean = new List<float>();
        for (int i = 0; i + 480 <= raw.Length; i += 480) clean.AddRange(d.Process(raw[i..(i + 480)]));
        // At least three seconds must contain speech.
        int spoken = 0; float peak = 0;
        for (int i = 0; i + 480 <= clean.Count; i += 480) { double e = 0; for (int k = 0; k < 480; k++) { e += clean[i + k] * clean[i + k]; peak = Math.Max(peak, Math.Abs(clean[i + k])); } if (e / 480 > 1e-5) spoken++; }
        if (spoken < 300) return false;
        var x = clean.Select(v => v * .7f / peak).ToArray(); file ??= Settings.VoiceFile; var temp = file + ".tmp";
        using (var w = new WaveFileWriter(temp, new WaveFormat(48000, 16, 1))) w.WriteSamples(x, 0, x.Length);
        File.Move(temp, file, true); return true;
    }
}
