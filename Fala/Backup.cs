using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
namespace Fala;

internal record Archive(int Version, string Settings, List<Entry> Songs, List<Day>? History = null, List<string>? Hidden = null, List<ListenSession>? Sessions = null)
{
    static AesGcm Cipher(string password, ReadOnlySpan<byte> salt) => new(Rfc2898DeriveBytes.Pbkdf2(password, salt, 600000, HashAlgorithmName.SHA256, 32), 16);
    public void Export(string path, string password)
    {
        var plain = JsonSerializer.SerializeToUtf8Bytes(this);
        if (plain.Length > 200_000_000)
            throw new InvalidDataException("200 MB");
        byte[] data = new byte[44 + plain.Length];
        RandomNumberGenerator.Fill(data.AsSpan(0, 28));
        using var aes = Cipher(password, data.AsSpan(0, 16));
        aes.Encrypt(data.AsSpan(16, 12), plain, data.AsSpan(44), data.AsSpan(28, 16));
        var tmp = path + Guid.NewGuid();
        try
        {
            File.WriteAllBytes(tmp, data);
            File.Move(tmp, path, true);
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }
    public static Archive Read(string path, string password)
    {
        if (new FileInfo(path).Length is < 45 or > 200000044)
            throw new InvalidDataException();
        var data = File.ReadAllBytes(path);
        byte[] plain = new byte[data.Length - 44];
        using var aes = Cipher(password, data.AsSpan(0, 16));
        aes.Decrypt(data.AsSpan(16, 12), data.AsSpan(44), data.AsSpan(28, 16), plain);
        var a = JsonSerializer.Deserialize<Archive>(plain);
        return a is { Version: 1, Songs: not null, Settings: not null } ? a : throw new InvalidDataException();
    }
}
public partial class MainWindow
{
    bool restoredData;
    void Backup(bool restore)
    {
        FileDialog dialog = restore ? new OpenFileDialog() : new SaveFileDialog { FileName = "Fala-" + DateTime.Now.ToString("yyyyMMdd") };
        dialog.Filter = "Fala |*.fala";
        if (dialog.ShowDialog(this) != true)
            return;
        var path = dialog.FileName;
        var root = new DockPanel { Margin = new(22) };
        var w = Dialog(L("Kopia danych", "Backup"), 550, 315, root);
        Row(root).Children.Add(new TextBlock { Text = L("Hasło kopii (minimum 10 znaków)", "Backup password (10 characters minimum)") });
        var box = new PasswordBox { Width = 350, Padding = new(8) };
        Row(root).Children.Add(box);
        var confirm = new PasswordBox { Width = 350, Padding = new(8), ToolTip = L("Powtórz hasło", "Repeat password") };
        if (!restore)
            Row(root).Children.Add(confirm);
        bool busy = false;
        w.Closing += (_, e) => e.Cancel = busy;
        Btn(Row(root), "", restore ? L("Przywróć i zamknij Falę", "Restore and exit Fala") : L("Eksportuj", "Export"), "AES-GCM", async () =>
        {
            if (busy)
                return;
            var password = box.Password;
            if (password.Length < 10 || !restore && password != confirm.Password)
            {
                Error(L("Sprawdź długość i zgodność haseł.", "Check password length and confirmation."));
                return;
            }
            busy = true;
            w.IsEnabled = false;
            try
            {
                var a = restore ? await Task.Run(() => Archive.Read(path, password)) : null;
                var loaded = a == null ? null : Preferences.Parse(a.Settings);
                if (restore && MessageBox.Show(w, L("Zastąpić bibliotekę i ustawienia? Kopia obecnych danych zostanie zapisana z tym samym hasłem.", "Replace library and settings? Current data will be backed up with the same password."), "Fala", MessageBoxButton.YesNo) != MessageBoxResult.Yes)
                    return;
                if (restore)
                {
                    importVersion++;
                    timer.Stop();
                    await importing.WaitAsync();
                    importing.Release();
                }
                RememberBook();
                CountTime();
                CountRadioTime(true);
                CaptureSession();
                var settings = BackupSettings();
                if (restore)
                    Stop();
                await Catalog.Flush();
                var target = restore ? Path.Combine(Preferences.Home, "undo-" + Guid.NewGuid() + ".fala") : path;
                await Catalog.QueueWrite(() => WriteBackup(target, password, settings), true);
                if (a != null)
                {
                    await Task.Run(() => Catalog.Restore(a.Songs, loaded!, a.History, a.Hidden, a.Sessions));
                    restoredData = true;
                }
                busy = false;
                w.Close();
                if (restore)
                {
                    Error(L("Uruchom ponownie Falę. Kopia poprzednich danych w ", "Restart Fala. Previous data saved in ") + target);
                    Close();
                }
                else
                    Error(L("Zapisano kopię w ", "Backup saved to ") + path);
            }
            catch (CryptographicException) { Error(L("Błędne hasło lub uszkodzona kopia.", "Incorrect password or damaged backup.")); }
            catch (Exception e) { Error(e.Message); }
            finally { busy = false; if (!closed) { w.IsEnabled = true; timer.Start(); } }
        }, true);
        w.ShowDialog();
    }
}
