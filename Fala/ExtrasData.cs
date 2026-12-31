using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Fala;

public record Rating(int Stars, string[] Labels);
public record ListenSession(DateTime At, string Path, string Title, string Kind, double Seconds);
public record ResumeSync(Dictionary<string, double> Positions, Dictionary<string, DateTime> Dates,
    Dictionary<string, string> BookFiles, Dictionary<string, List<double>> Marks, Dictionary<string, string[]> Lists);

public partial class Preferences
{
    public Dictionary<string, Rating> Ratings { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public string AutoBackupFolder { get; set; } = "";
    public string AutoBackupPassword { get; set; } = "";
    public int AutoBackupKeep { get; set; } = 7;
}

public static partial class Catalog
{
    public static void AddSession(ListenSession session)
    {
        using var c = Open();
        using var q = c.CreateCommand();
        InsertSession(q, session);
    }

    static void InsertSession(Microsoft.Data.Sqlite.SqliteCommand q, ListenSession session)
    {
        q.Parameters.Clear();
        q.CommandText = "INSERT INTO sessions VALUES($at,$path,$title,$kind,$seconds)";
        q.Parameters.AddWithValue("$at", session.At.Ticks);
        q.Parameters.AddWithValue("$path", session.Path);
        q.Parameters.AddWithValue("$title", session.Title);
        q.Parameters.AddWithValue("$kind", session.Kind);
        q.Parameters.AddWithValue("$seconds", session.Seconds);
        q.ExecuteNonQuery();
    }

    public static List<ListenSession> Sessions(DateTime from, DateTime until)
    {
        using var c = Open();
        using var q = c.CreateCommand();
        q.CommandText = "SELECT at,path,title,kind,seconds FROM sessions WHERE at >= $from AND at < $until ORDER BY at";
        q.Parameters.AddWithValue("$from", from.Ticks);
        q.Parameters.AddWithValue("$until", until.Ticks);
        using var rows = q.ExecuteReader();
        var result = new List<ListenSession>();
        while (rows.Read())
            result.Add(new(new DateTime(rows.GetInt64(0)), rows.GetString(1), rows.GetString(2), rows.GetString(3), rows.GetDouble(4)));
        return result;
    }
}

public partial class MainWindow
{
    DateTime nextBackup, nextSync;
    bool backupRunning;
    void AutoBackupOptions()
    {
        var root = new DockPanel { Margin = new(18) };
        var w = Dialog(L("Automatyczna kopia codzienna", "Daily automatic backup"), 550, 380, root);
        var folder = Input(prefs.AutoBackupFolder);
        folder.Width = 320;
        var row = Row(root);
        row.Children.Add(folder);
        Btn(row, "", L("Folder", "Folder"), "", () =>
        {
            var pick = new OpenFolderDialog();
            if (pick.ShowDialog(w) == true)
                folder.Text = pick.FolderName;
        });
        var password = new PasswordBox { Width = 260 };
        Row(root).Children.Add(new TextBlock { Text = L("Hasło kopii (minimum 10 znaków)", "Backup password (minimum 10 characters)") });
        Row(root).Children.Add(password);
        var keep = Input(prefs.AutoBackupKeep.ToString());
        var retention = Row(root);
        retention.Children.Add(new TextBlock { Text = L("Liczba kopii", "Backups to keep") });
        retention.Children.Add(keep);
        Btn(Row(root), "", L("Włącz i zapisz kopię", "Enable and back up"), "", () =>
        {
            string secret = password.Password.Length == 0 ? prefs.AutoBackupPassword : password.Password;
            if (secret.Length < 10 || !Directory.Exists(folder.Text) || !int.TryParse(keep.Text, out int limit) || limit is < 1 or > 100)
            {
                Error(L("Sprawdź folder, hasło i liczbę kopii (1–100).", "Check the folder, password and number of backups (1–100)."));
                return;
            }
            prefs.AutoBackupFolder = folder.Text;
            prefs.AutoBackupPassword = secret;
            prefs.AutoBackupKeep = limit;
            nextBackup = DateTime.MinValue;
            Changed();
            w.Close();
        });
        Btn(Row(root), "", L("Wyłącz", "Disable"), "", () =>
        {
            prefs.AutoBackupFolder = prefs.AutoBackupPassword = "";
            Changed();
            w.Close();
        });
        w.ShowDialog();
    }

    async void TickAutoBackup(DateTime now)
    {
        if (now < nextBackup || backupRunning || prefs.AutoBackupFolder.Length == 0 || prefs.AutoBackupPassword.Length < 10)
            return;
        var folder = prefs.AutoBackupFolder;
        var password = prefs.AutoBackupPassword;
        var keep = prefs.AutoBackupKeep;
        backupRunning = true;
        try
        {
            CaptureSession();
            RememberBook();
            CountTime();
            var settings = BackupSettings();
            await Catalog.Flush();
            await Catalog.QueueWrite(() =>
            {
                string prefix = $"Fala-auto-{Environment.MachineName}-";
                Directory.CreateDirectory(folder);
                var path = Path.Combine(folder, prefix + DateTime.Now.ToString("yyyy-MM-dd") + ".fala");
                if (!File.Exists(path))
                    WriteBackup(path, password, settings, true);
                foreach (var old in Directory.EnumerateFiles(folder, prefix + "????-??-??.fala").OrderDescending().Skip(keep))
                {
                    if (DateOnly.TryParseExact(Path.GetFileNameWithoutExtension(old)[prefix.Length..], "yyyy-MM-dd", out _))
                        File.Delete(old);
                }
            }, true);
            nextBackup = DateTime.Today.AddDays(1).ToUniversalTime();
        }
        catch (Exception ex)
        {
            nextBackup = now.AddMinutes(15);
            Preferences.Log(ex);
        }
        finally { backupRunning = false; }
    }

    string BackupSettings()
    {
        var node = JsonSerializer.SerializeToNode(prefs)!.AsObject();
        node.Remove(nameof(Preferences.AutoBackupPassword));
        node.Remove(nameof(Preferences.AutoBackupFolder));
        return node.ToJsonString();
    }

    static void WriteBackup(string path, string password, string settings, bool verify = false)
    {
        new Archive(1, settings, Catalog.AllIncludingHidden(), Catalog.History(), Catalog.Hidden(), Catalog.Sessions(DateTime.MinValue, DateTime.MaxValue)).Export(path, password);
        if (verify)
        {
            try
            {
                Archive.Read(path, password);
            }
            catch { File.Delete(path); throw; }
        }
    }

    void SaveDeviceProfile()
    {
        if (activeDevice.Length == 0)
        {
            Error(L("Najpierw włącz dźwięk przez WASAPI.", "Start WASAPI playback first."));
            return;
        }
        prefs.DeviceProfiles[activeDevice] = new(prefs.Gains.ToArray(), prefs.Volume, prefs.Balance);
        Changed();
    }

    void ApplyDeviceProfile(string device)
    {
        if (!prefs.DeviceProfiles.TryGetValue(device, out var profile) || !ValidPreset(profile.Gains))
            return;
        prefs.Balance = (int)Math.Clamp(profile.Balance, -100, 100);
        Volume.Value = Math.Clamp(profile.Volume, 0, 100);
        Preset(profile.Gains);
    }

    static bool ValidPreset(float[]? gains) => gains is { Length: 10 } && gains.All(x => Math.Abs(x) <= 12);

    void ExportPreset()
    {
        var pick = new SaveFileDialog { Filter = "JSON|*.json", FileName = "Fala-EQ.json" };
        if (pick.ShowDialog() != true)
            return;
        try
        {
            WriteJson(pick.FileName, prefs.Gains);
        }
        catch (Exception ex) { Error(ex.Message); }
    }

    string? ImportPreset()
    {
        var pick = new OpenFileDialog { Filter = "JSON|*.json" };
        if (pick.ShowDialog() != true)
            return null;
        try
        {
            if (new FileInfo(pick.FileName).Length > 4096 ||
                JsonSerializer.Deserialize<float[]>(File.ReadAllText(pick.FileName)) is not { } gains || !ValidPreset(gains))
                throw new InvalidDataException(L("Profil musi zawierać 10 wartości od −12 do +12.", "A preset must contain ten values between −12 and +12."));
            var key = Path.GetFileNameWithoutExtension(pick.FileName);
            if (prefs.Profiles.ContainsKey(key) && MessageBox.Show(this, L("Zastąpić profil?", "Replace preset?"), "Fala", MessageBoxButton.YesNo) != MessageBoxResult.Yes)
                return null;
            prefs.Profiles[key] = gains;
            Changed();
            return key;
        }
        catch (Exception ex) { Error(ex.Message); return null; }
    }

    static void WriteJson<T>(string path, T data)
    {
        var temporary = path + "." + Guid.NewGuid() + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(data));
            File.Move(temporary, path, true);
        }
        finally { File.Delete(temporary); }
    }

    void SyncOptions()
    {
        var pick = new OpenFolderDialog { Title = L("Zaufany folder synchronizacji Fali", "Trusted Fala sync folder"), InitialDirectory = prefs.SyncFolder };
        if (pick.ShowDialog(this) == true)
        {
            prefs.SyncFolder = pick.FolderName;
            nextSync = DateTime.MinValue;
            Changed();
        }
        else if (prefs.SyncFolder.Length != 0 && MessageBox.Show(this, L("Wyłączyć synchronizację?", "Disable sync?"), "Fala", MessageBoxButton.YesNo) == MessageBoxResult.Yes)
        {
            prefs.SyncFolder = "";
            Changed();
        }
    }

    static string SyncPath(string path, bool encode)
    {
        string music = Environment.GetFolderPath(Environment.SpecialFolder.MyMusic);
        (string Prefix, string Folder)[] roots = [("podcast:", Preferences.PodcastFolder), ("music:", music)];
        foreach (var (prefix, folder) in roots)
        {
            if (encode && Preferences.Under(path, folder))
                return prefix + Path.GetRelativePath(folder, path);
            if (!encode && path.StartsWith(prefix, StringComparison.Ordinal))
            {
                if (string.IsNullOrEmpty(folder))
                    return path;
                string result = Path.GetFullPath(path[prefix.Length..], folder);
                if (!Preferences.Under(result, folder))
                    throw new InvalidDataException(path);
                return result;
            }
        }
        return path;
    }

    void TickSync(DateTime now)
    {
        if (now < nextSync || !Directory.Exists(prefs.SyncFolder))
            return;
        nextSync = now.AddMinutes(2);
        try
        {
            RememberBook();
            var local = Path.Combine(prefs.SyncFolder, "fala-sync-" + Environment.MachineName + ".json");
            foreach (var path in Directory.EnumerateFiles(prefs.SyncFolder, "fala-sync-*.json"))
            {
                if (string.Equals(path, local, StringComparison.OrdinalIgnoreCase) || new FileInfo(path).Length > 10_000_000)
                    continue;
                try
                {
                    if (JsonSerializer.Deserialize<ResumeSync>(File.ReadAllText(path)) is not { } remote)
                        continue;
                    foreach (var (key, date) in remote.Dates)
                    {
                        var file = SyncPath(key, false);
                        if (!string.Equals(file, current?.Location, StringComparison.OrdinalIgnoreCase) && date > prefs.PositionDates.GetValueOrDefault(file) &&
                            remote.Positions.TryGetValue(key, out double seconds) && seconds is >= 0 and <= 1e8)
                        {
                            prefs.Positions[file] = seconds;
                            prefs.PositionDates[file] = date;
                            foreach (var (folder, chapter) in remote.BookFiles.Where(x => x.Value == key))
                                prefs.BookFiles[SyncPath(folder, false)] = SyncPath(chapter, false);
                        }
                    }
                    foreach (var (key, marks) in remote.Marks)
                    {
                        var file = SyncPath(key, false);
                        prefs.Marks[file] = prefs.Marks.GetValueOrDefault(file, []).Union(marks).Where(x => x is >= 0 and <= 1e8).Order().ToList();
                    }
                    foreach (var (name, paths) in remote.Lists)
                        prefs.Lists.TryAdd(name, paths.Select(x => SyncPath(x, false)).ToArray());
                }
                catch (Exception ex) { Preferences.Log(ex); }
            }
            WriteJson(local, new ResumeSync(
                prefs.Positions.ToDictionary(x => SyncPath(x.Key, true), x => x.Value),
                prefs.PositionDates.ToDictionary(x => SyncPath(x.Key, true), x => x.Value),
                prefs.BookFiles.ToDictionary(x => SyncPath(x.Key, true), x => SyncPath(x.Value, true)),
                prefs.Marks.ToDictionary(x => SyncPath(x.Key, true), x => x.Value),
                prefs.Lists.ToDictionary(x => x.Key, x => x.Value.Select(path => SyncPath(path, true)).ToArray())));
            Changed();
        }
        catch (Exception ex) { Preferences.Log(ex); }
    }

    void RateTrack(Entry entry)
    {
        var root = new DockPanel { Margin = new(18) };
        var w = Dialog(entry.Title, 490, 310, root);
        var old = prefs.Ratings.GetValueOrDefault(entry.Path);
        var stars = new ComboBox { ItemsSource = Enumerable.Range(0, 6), SelectedItem = old?.Stars ?? 0, Width = 95 };
        var labels = Input(string.Join(", ", old?.Labels ?? []));
        labels.Width = 300;
        Row(root).Children.Add(new TextBlock { Text = L("Ocena (0 usuwa ocenę)", "Rating (0 clears rating)") });
        Row(root).Children.Add(stars);
        Row(root).Children.Add(new TextBlock { Text = L("Etykiety oddzielone przecinkiem", "Comma-separated labels") });
        Row(root).Children.Add(labels);
        Btn(Row(root), "", L("Zapisz", "Save"), "", () =>
        {
            prefs.Ratings[entry.Path] = new(stars.SelectedItem is int n ? n : 0, labels.Text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct().ToArray());
            Changed();
            w.Close();
        });
        w.ShowDialog();
    }

    static Tags SuggestTags(string path)
    {
        var folder = Path.GetDirectoryName(path)!;
        var name = Path.GetFileNameWithoutExtension(path);
        var parts = name.Split(" - ", 2, StringSplitOptions.TrimEntries);
        string title = parts[^1], artist = parts.Length == 2 ? parts[0] : "";
        string album = new DirectoryInfo(folder).Name;
        uint year = 0;
        var cover = new[] { "cover.jpg", "folder.jpg", "cover.png", "folder.png" }.Select(x => Path.Combine(folder, x)).FirstOrDefault(File.Exists);
        foreach (var sibling in Directory.EnumerateFiles(folder).Where(x => x != path && Library.Audio.Contains(Path.GetExtension(x).ToLowerInvariant())).Take(10))
        {
            try
            {
                using var media = TagLib.File.Create(sibling);
                artist = artist.Length == 0 ? media.Tag.JoinedPerformers ?? "" : artist;
                album = media.Tag.Album ?? album;
                year = media.Tag.Year;
                if (year > 0 && artist.Length > 0)
                    break;
            }
            catch (Exception ex) { Preferences.Log(ex); }
        }
        return new(title, artist, album, "", year, cover);
    }

    void Diagnostics()
    {
        var root = new DockPanel { Margin = new(18) };
        var w = Dialog(L("Diagnostyka", "Diagnostics"), 620, 480, root);
        var lines = Rows();
        lines.ItemsSource = new[]
        {
            "WASAPI: " + (activeDevice.Length > 0 ? activeDevice : L("brak aktywnego wyjścia", "no active endpoint")),
            "FFmpeg / FFprobe: " + External.Available + " / " + External.ProbeAvailable,
            "SQLite: " + Catalog.Integrity(),
            L("Brakujące pliki", "Missing files") + $" • {Catalog.All().Count(x => x.Missing)}",
            L("Pominięte w sesji", "Skipped in this session") + $" • {skipped}"
        };
        Btn(Row(root), "", L("Otwórz dziennik", "Open log"), "", () =>
        {
            var path = Path.Combine(Preferences.Home, "errors.log");
            if (File.Exists(path))
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
        });
        root.Children.Add(lines);
        w.ShowDialog();
    }

    void CarMode()
    {
        var panel = new StackPanel { Margin = new(24) };
        var w = new Window { Owner = this, Title = L("Tryb samochodowy", "Car mode"), Content = panel, FontSize = 26, WindowState = WindowState.Maximized, Background = Background, Foreground = Foreground };
        var title = new TextBlock { Foreground = Foreground, TextWrapping = TextWrapping.Wrap, Margin = new(10) };
        panel.Children.Add(title);
        var buttons = new WrapPanel();
        panel.Children.Add(buttons);
        Btn(buttons, "", "⏮", "", () => Step(-1), size: 32);
        Btn(buttons, "", "▶ / Ⅱ", "", Toggle, true, size: 32);
        Btn(buttons, "", "⏭", "", () => Step(1), size: 32);
        Btn(buttons, "", L("Zamknij", "Close"), "", w.Close);
        var stations = new ComboBox { ItemsSource = prefs.Stations.Where(x => x.Star).ToList(), DisplayMemberPath = nameof(Station.Name), Margin = new(8) };
        panel.Children.Add(stations);
        stations.SelectionChanged += (_, _) => { if (stations.SelectedItem is Station st) Tune(st); };
        var lists = new ComboBox { ItemsSource = prefs.Lists.Keys.Union(prefs.Rules.Keys).Order().ToArray(), Margin = new(8) };
        panel.Children.Add(lists);
        lists.SelectionChanged += async (_, _) =>
        {
            if (lists.SelectedItem is not string key)
                return;
            try
            {
                var files = prefs.Lists.GetValueOrDefault(key) ??
                    (prefs.Rules.TryGetValue(key, out var rule) ? await Task.Run(() => Catalog.All().Where(rule.Includes).Select(x => x.Path).ToArray()) : []);
                if (w.IsVisible)
                    await PlayCollection(files);
            }
            catch (Exception ex) { Error(ex.Message); }
        };
        var refresh = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        refresh.Tick += (_, _) => title.Text = Song.Text + "\n" + Artist.Text;
        w.Closed += (_, _) => refresh.Stop();
        refresh.Start();
        w.ShowDialog();
    }
}
