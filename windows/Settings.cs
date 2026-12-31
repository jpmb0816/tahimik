using System.IO;
using System.Text.Json;
using Microsoft.Win32;

namespace Tahimik;

public class Settings
{
    public string? Microphone { get; set; }
    public string? Output { get; set; }
    public string? Speaker { get; set; }
    public string Profile { get; set; } = "music";
    public bool Enabled { get; set; } = true;
    public bool Muted { get; set; }
    public bool Listen { get; set; }
    public double ListenVolume { get; set; } = .8;
    public bool Gpu { get; set; }
    public bool AutoVolume { get; set; } = true;
    public double ColorX { get; set; }
    public double ColorY { get; set; }
    public double Gain { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public Voice Voice => new(Math.Clamp(ColorX, -1, 1), Math.Clamp(ColorY, -1, 1), Math.Clamp(Gain, Voice.Least, Voice.Most));
    public bool ShowStats { get; set; } = true;
    public string Theme { get; set; } = "System";
    public bool TrayHintShown { get; set; }

    public static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Tahimik");
    public static readonly string VoiceFile = Path.Combine(Folder, "voice.wav");
    static readonly string file = Path.Combine(Folder, "settings.json");
    static readonly JsonSerializerOptions json = new() { WriteIndented = true };

    public static Settings Load()
    {
        Directory.CreateDirectory(Folder);
        try { return JsonSerializer.Deserialize<Settings>(File.ReadAllText(file)) ?? new(); }
        catch { return new(); }
    }
    public void Save()
    {
        try { File.WriteAllText(file + ".tmp", JsonSerializer.Serialize(this, json)); File.Move(file + ".tmp", file, true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("Settings not saved: " + e.Message); }
    }
}

public static class Log
{
    static readonly string file = Path.Combine(Settings.Folder, "log.txt");
    static readonly Lock gate = new();
    public static void Write(string message)
    {
        lock (gate) try
        {
            if (File.Exists(file) && new FileInfo(file).Length > 256 * 1024) File.Delete(file);
            File.AppendAllText(file, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}{Environment.NewLine}");
        }
        catch (Exception) { }
    }
}

/// <summary>Sign-in startup. Uses the same Run value as the installer.</summary>
public static class SignIn
{
    const string run = @"Software\Microsoft\Windows\CurrentVersion\Run", approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run", name = "Tahimik";
    /// <summary>Setup registered startup for every account, which only an administrator can change.</summary>
    public static bool Everyone { get { using var k = Registry.LocalMachine.OpenSubKey(run); return k?.GetValue(name) != null; } }
    public static bool Enabled
    {
        get
        {
            if (Everyone) return true;
            using var k = Registry.CurrentUser.OpenSubKey(run); using var a = Registry.CurrentUser.OpenSubKey(approved);
            // An odd first byte means the user turned it off in Windows Settings.
            return k?.GetValue(name) != null && !(a?.GetValue(name) is byte[] { Length: > 0 } b && b[0] % 2 == 1);
        }
        set
        {
            using var k = Registry.CurrentUser.CreateSubKey(run);
            if (value)
            {
                k.SetValue(name, $"\"{Environment.ProcessPath}\" --tray");
                using var a = Registry.CurrentUser.OpenSubKey(approved, true); a?.DeleteValue(name, false);
            }
            else k.DeleteValue(name, false);
        }
    }
}
