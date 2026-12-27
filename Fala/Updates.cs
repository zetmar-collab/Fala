using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using Microsoft.Win32;
namespace Fala;

internal static class Signature
{
    [StructLayout(LayoutKind.Sequential)]
    struct FileInfo
    {
        public uint Size; public nint Path, Handle, Subject;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Trust
    {
        public uint Size; public nint Callback, Client; public uint UI, Revocation, Choice; public nint File; public uint Action; public nint State, Url; public uint Flags, Context; public nint Settings;
    }
    [DllImport("wintrust.dll", ExactSpelling = true)]
    static extern int WinVerifyTrust(nint window, ref Guid action, ref Trust data);
    internal static string? Publisher(string path)
    {
        try
        {
#pragma warning disable SYSLIB0057 // X509CertificateLoader cannot read the signer of a program file.
            using var signer = System.Security.Cryptography.X509Certificates.X509Certificate.CreateFromSignedFile(path);
#pragma warning restore SYSLIB0057
            return signer.Subject;
        }
        catch (CryptographicException) { return null; }
    }
    // A signed Fala accepts only an update from the same publisher, not any valid signature.
    internal static bool Trusted(string path, string? program) => Valid(path) &&
        (program == null || !Valid(program) || Publisher(program) == Publisher(path));
    internal static bool Valid(string path)
    {
        var action = new Guid("00AAC56B-CD44-11D0-8CC2-00C04FC295EE");
        var file = new FileInfo { Size = (uint)Marshal.SizeOf<FileInfo>(), Path = Marshal.StringToCoTaskMemUni(path) };
        var trust = new Trust { Size = (uint)Marshal.SizeOf<Trust>(), UI = 2, Choice = 1, File = Marshal.AllocHGlobal((int)file.Size), Action = 1 };
        try
        {
            Marshal.StructureToPtr(file, trust.File, false);
            return WinVerifyTrust(-1, ref action, ref trust) == 0;
        }
        finally
        {
            trust.Action = 2;
            WinVerifyTrust(-1, ref action, ref trust);
            Marshal.FreeHGlobal(trust.File);
            Marshal.FreeCoTaskMem(file.Path);
        }
    }
}
public partial class MainWindow
{
    bool checking;
    async void CheckUpdates(bool silent)
    {
        if (checking)
            return;
        checking = true;
        string? temp = null;
        try
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(30), MaxResponseContentBufferSize = 2_000_000 };
            client.DefaultRequestHeaders.UserAgent.ParseAdd(Network.Agent);
            using var doc = JsonDocument.Parse(await client.GetStringAsync("https://api.github.com/repos/zetmar-collab/Fala/releases/latest"));
            var release = doc.RootElement;
            var version = Version.Parse(release.GetProperty("tag_name").GetString()!.TrimStart('v'));
            if (closed)
                return;
            if (version <= typeof(MainWindow).Assembly.GetName().Version)
            {
                if (!silent)
                    Error(L("Masz aktualną wersję.", "Fala is up to date."));
                return;
            }
            var notes = release.GetProperty("body").GetString() ?? "";
            if (MessageBox.Show(this, notes[..Math.Min(notes.Length, 850)] + "\n\n" + L("Pobrać instalator MSI?", "Download MSI installer?"), "Fala " + version, MessageBoxButton.YesNo) != MessageBoxResult.Yes)
                return;
            var name = $"Fala-{version}-x64.msi";
            var asset = release.GetProperty("assets").EnumerateArray().Single(x => x.GetProperty("name").GetString() == name);
            var expected = asset.GetProperty("digest").GetString() ?? throw new InvalidDataException("SHA-256");
            var url = $"https://github.com/zetmar-collab/Fala/releases/download/v{version}/{name}";
            if (asset.GetProperty("browser_download_url").GetString() != url)
                throw new InvalidDataException();
            var dialog = new SaveFileDialog { FileName = name, Filter = "MSI|*.msi" };
            if (dialog.ShowDialog(this) != true)
                return;
            temp = Path.Combine(Path.GetDirectoryName(dialog.FileName)!, Guid.NewGuid() + ".msi");
            using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            using var res = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, limit.Token);
            res.EnsureSuccessStatusCode();
            await using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
            {
                await res.Content.CopyToAsync(file, limit.Token);
                file.Position = 0;
                var actual = "sha256:" + Convert.ToHexString(await SHA256.HashDataAsync(file, limit.Token));
                if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("SHA-256");
            }
            var valid = await Task.Run(() => Signature.Trusted(temp, Environment.ProcessPath));
            if (closed)
                return;
            if (!valid && Environment.ProcessPath is string own && Signature.Valid(own))
                throw new InvalidDataException(L("Aktualizacja nie ma podpisu wydawcy tej kopii Fali.", "The update is not signed by the publisher of this copy of Fala."));
            if (!valid && MessageBox.Show(this, L("Brak zaufanego podpisu. SHA-256 zgadza się z GitHubem. Zachować plik?", "No trusted signature. SHA-256 matches GitHub. Keep file?"), "Fala", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
                return;
            File.Move(temp, dialog.FileName, true);
            temp = null;
            Error(L("Zweryfikowano SHA-256. Zamknij Falę przed instalacją.", "SHA-256 verified. Close Fala before installing.") + "\n" + dialog.FileName);
        }
        catch (Exception e) { Preferences.Log(e); if (!silent && !closed) Error(e.Message); }
        finally { checking = false; try { if (temp != null) File.Delete(temp); } catch (Exception e) { Preferences.Log(e); } }
    }
}
