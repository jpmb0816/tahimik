using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;

namespace Tahimik;

/// <summary>
/// Gets VB-CABLE from its author. Its licence does not allow bundling it in another
/// installer, so nothing is shipped with Tahimik and the user completes VB-Audio's own setup.
/// </summary>
public static class Driver
{
    public const string Page = "https://vb-audio.com/Cable/";
    const string package = "https://download.vb-audio.com/Download_CABLE/VBCABLE_Driver_Pack46.zip";

    public static async Task Install(Action<string> status)
    {
        var folder = Directory.CreateTempSubdirectory("Tahimik-driver-").FullName;
        try
        {
            status("Downloading from vb-audio.com…");
            var zip = Path.Combine(folder, "pack.zip");
            using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(2) })
                await File.WriteAllBytesAsync(zip, await http.GetByteArrayAsync(package));
            var files = Path.Combine(folder, "files"); ZipFile.ExtractToDirectory(zip, files);
            var setup = Path.Combine(files, "VBCABLE_Setup_x64.exe");
            status("Checking the signature…");
            // Hold the file open so it cannot be replaced between the check and the launch.
            using (File.Open(setup, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (!Signed(setup)) throw new InvalidDataException("The download is not signed by VB-Audio, so it was not opened.");
                status("In the VB-CABLE window, click “Install Driver”.");
                using var process = Process.Start(new ProcessStartInfo(setup) { UseShellExecute = true, Verb = "runas", WorkingDirectory = files })!;
                await process.WaitForExitAsync();
            }
        }
        finally { try { Directory.Delete(folder, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
    }

    /// <summary>Asks during uninstall, then opens the remover that VB-CABLE installed.</summary>
    public static int Remove()
    {
        var setup = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "VB", "CABLE", "VBCABLE_Setup_x64.exe");
        if (!File.Exists(setup) || !Signed(setup)) return 0;
        const System.Windows.Forms.MessageBoxOptions front = System.Windows.Forms.MessageBoxOptions.DefaultDesktopOnly;
        var answer = System.Windows.Forms.MessageBox.Show("Also remove the VB-CABLE virtual microphone driver?\n\nChoose Yes unless another app uses it. Voicemeeter has its own driver and is not affected.\n\nAfter Yes, allow the Windows prompt, click “Remove Driver” in the VB-CABLE window, then restart your PC.",
            "Uninstall Tahimik", System.Windows.Forms.MessageBoxButtons.YesNo, System.Windows.Forms.MessageBoxIcon.Question, System.Windows.Forms.MessageBoxDefaultButton.Button1, front);
        try
        {
            if (answer == System.Windows.Forms.DialogResult.Yes)
            {
                using var p = Process.Start(new ProcessStartInfo(setup) { UseShellExecute = true, Verb = "runas", WorkingDirectory = Path.GetDirectoryName(setup)! }); p?.WaitForExit();
            }
            else if (Devices.CableMicrophone()?.Name.StartsWith(Devices.OwnName) == true) Devices.Rename(Devices.FirstName);
        }
        catch (Exception e) { Log.Write("Driver removal: " + e.Message); }
        return 0;
    }

    public static bool Signed(string file)
    {
        var info = new FileInfoW { size = (uint)Marshal.SizeOf<FileInfoW>(), path = file };
        var p = Marshal.AllocHGlobal(Marshal.SizeOf<FileInfoW>());
        try
        {
            Marshal.StructureToPtr(info, p, false);
            var data = new TrustData { size = (uint)Marshal.SizeOf<TrustData>(), ui = 2, choice = 1, file = p, flags = 0x1000 };
            var action = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
            if (WinVerifyTrust(new IntPtr(-1), ref action, ref data) != 0) return false;
#pragma warning disable SYSLIB0057
            using var c = new X509Certificate2(X509Certificate.CreateFromSignedFile(file));
#pragma warning restore SYSLIB0057
            return c.GetNameInfo(X509NameType.SimpleName, false).StartsWith("BUREL VINCENT", StringComparison.OrdinalIgnoreCase);
        }
        finally { Marshal.DestroyStructure<FileInfoW>(p); Marshal.FreeHGlobal(p); }
    }
    [StructLayout(LayoutKind.Sequential)] struct FileInfoW { public uint size; [MarshalAs(UnmanagedType.LPWStr)] public string path; public IntPtr handle, subject; }
    [StructLayout(LayoutKind.Sequential)] struct TrustData { public uint size; public IntPtr policy, sip; public uint ui, revocation, choice; public IntPtr file; public uint state; public IntPtr stateData, url; public uint flags, context; public IntPtr signature; }
    [DllImport("wintrust.dll")] static extern int WinVerifyTrust(IntPtr window, ref Guid action, ref TrustData data);
}
