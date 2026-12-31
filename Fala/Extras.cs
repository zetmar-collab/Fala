using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Fala;

public record PlaybackSchedule(string Source, TimeOnly Time, bool Daily, int Minutes, bool Radio, bool Record)
{
    public DateOnly? LastRun
    {
        get; set;
    }
}

public record DeviceProfile(float[] Gains, double Volume, double Balance);
public partial class Preferences
{
    public bool SmartResume { get; set; } = true;
    public Dictionary<string, DateTime> PositionDates { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public bool AutoPodcasts
    {
        get; set;
    }
    public int PodcastRetentionDays
    {
        get; set;
    }
    public List<PlaybackSchedule> Schedules { get; set; } = [];
    public Dictionary<string, DeviceProfile> DeviceProfiles { get; set; } = [];
    public string SyncFolder { get; set; } = "";
}

public partial class MainWindow
{
    int sleepItems;
    RadioTimeShift? timeShift;
    DateTime nextExtras, nextPodcasts;
    CancellationTokenSource extrasStop = new();
    DateTime? recordingEnds;
    DateTime? alarmFadeStarted;
    RadioRecorder? scheduledRecording;

    void TickExtras()
    {
        if (closed)
            return;
        var utc = DateTime.UtcNow;
        if (alarmFadeStarted is DateTime started && Playing)
        {
            alarmGain = Math.Clamp((utc - started).TotalSeconds / 30, 0, 1);
            if (alarmGain == 1)
                alarmFadeStarted = null;
            UpdateVolume();
        }
        if (utc < nextExtras)
            return;
        nextExtras = utc.AddSeconds(5);
        var now = DateTime.Now;
        if (recordingEnds is DateTime end && now >= end)
        {
            if (scheduledRecording != null && scheduledRecording == recorder)
                StopRecording();
            scheduledRecording = null;
            recordingEnds = null;
        }
        RunSchedules(now);
        if (prefs.AutoPodcasts && utc >= nextPodcasts)
        {
            nextPodcasts = utc.AddHours(1);
            _ = UpdatePodcasts(extrasStop.Token);
        }
        TickAutoBackup(utc);
        TickSync(utc);
    }

    async void RunSchedules(DateTime now)
    {
        var day = DateOnly.FromDateTime(now);
        foreach (var item in prefs.Schedules.ToArray())
        {
            var elapsed = now - day.ToDateTime(item.Time);
            if (elapsed < TimeSpan.Zero || elapsed >= TimeSpan.FromMinutes(1) ||
                item.LastRun == day || !item.Daily && item.LastRun != null)
                continue;
            item.LastRun = day;
            Changed();
            try
            {
                if (item.Radio)
                {
                    if (prefs.Stations.FirstOrDefault(x => x.Url == item.Source) is not Station target)
                        throw new IOException(L("Nie znaleziono zapisanej stacji.", "Saved station is unavailable."));
                    if (!item.Record)
                        FadeAlarm();
                    Tune(target);
                    if (item.Record && radioCancel != null && selectedRadio == target)
                    {
                        StartRecording();
                        scheduledRecording = recorder;
                        recordingEnds = now.AddMinutes(item.Minutes);
                    }
                }
                else
                {
                    var paths = prefs.Lists.GetValueOrDefault(item.Source) ??
                        (prefs.Rules.TryGetValue(item.Source, out var rule) ? await Task.Run(() => Catalog.All().Where(rule.Includes).Select(x => x.Path).ToArray()) : []);
                    if (closed || paths.Length == 0)
                        continue;
                    FadeAlarm();
                    await PlayCollection(paths);
                }
            }
            catch (Exception ex) { Preferences.Log(ex); }
        }
    }

    double alarmGain = 1;
    async Task PlayCollection(string[] paths)
    {
        if (!paths.Any(File.Exists))
            return;
        importVersion++;
        Stop();
        tracks.Clear();
        history.Clear();
        failed.Clear();
        await Import(paths, true);
    }

    void FadeAlarm()
    {
        alarmGain = 0;
        alarmFadeStarted = DateTime.UtcNow;
        UpdateVolume();
    }

    void Schedules(bool recording)
    {
        var root = new DockPanel { Margin = new(18) };
        var w = Dialog(recording ? L("Nagrania zaplanowane", "Scheduled recordings") : L("Budzik", "Alarm"), 670, 430, root);
        var row = Row(root);
        var stations = prefs.Stations.ToArray();
        var sources = stations.Select(x => x.Name).Concat(recording ? [] : prefs.Lists.Keys.Concat(prefs.Rules.Keys)).ToArray();
        var source = new ComboBox { ItemsSource = sources, SelectedIndex = 0, Width = 180 };
        var time = Input("07:00");
        var duration = Input("30");
        var daily = new CheckBox { Content = L("Codziennie", "Daily"), Foreground = Foreground, Margin = new(8) };
        row.Children.Add(source);
        row.Children.Add(time);
        if (recording)
        {
            duration.ToolTip = L("Czas nagrania w minutach", "Recording duration in minutes");
            row.Children.Add(duration);
        }
        row.Children.Add(daily);
        var list = Rows();
        PlaybackSchedule[] shown = [];
        void Refresh()
        {
            shown = prefs.Schedules.Where(x => x.Record == recording).ToArray();
            list.ItemsSource = shown.Select(x => $"{x.Time:HH\\:mm}   {stations.FirstOrDefault(s => s.Url == x.Source)?.Name ?? x.Source}" +
                (x.Daily ? "   ↻" : x.LastRun.HasValue ? "   ✓" : "") + (x.Record ? $"   {x.Minutes} min" : "")).ToArray();
        }
        Btn(Row(root), "", L("Dodaj", "Add"), "", () =>
        {
            if (source.SelectedIndex < 0 || !TimeOnly.TryParseExact(time.Text.Trim(), "HH:mm", out var at) ||
                !int.TryParse(duration.Text, out int mins) || mins is < 1 or > 720)
            {
                Error(L("Wybierz źródło, wpisz godzinę HH:mm i czas od 1 do 720 minut.", "Choose a source, enter HH:mm and a duration from 1 to 720 minutes."));
                return;
            }
            bool radio = source.SelectedIndex < stations.Length;
            string key = radio ? stations[source.SelectedIndex].Url : sources[source.SelectedIndex];
            prefs.Schedules.Add(new(key, at, daily.IsChecked == true, mins, radio, recording));
            Changed();
            Refresh();
        });
        Btn(Row(root), "", L("Usuń", "Remove"), "", () =>
        {
            if (list.SelectedIndex < 0)
                return;
            prefs.Schedules.Remove(shown[list.SelectedIndex]);
            Changed();
            Refresh();
        });
        Refresh();
        root.Children.Add(list);
        w.ShowDialog();
    }

    void ExtrasMenu(ContextMenu menu)
    {
        Option(menu, L("Inteligentne wznawianie", "Smart resume"), () => prefs.SmartResume = !prefs.SmartResume, prefs.SmartResume);
        Option(menu, L("Pobieranie podcastów", "Podcast downloads"), PodcastAutomation);
        Option(menu, L("Harmonogram nagrań radia", "Radio recording schedule"), () => Schedules(true));
        var live = new MenuItem { Header = L("Bufor radia", "Radio buffer"), IsEnabled = timeShift != null };
        menu.Items.Add(live);
        Option(live, L("Wstrzymaj / wznów bufor", "Pause / resume buffer"), () => timeShift?.Pause());
        Option(live, L("Cofnij 15 sekund", "Go back 15 seconds"), () => timeShift?.Jump(-15));
        Option(live, L("Przejdź do transmisji na żywo", "Jump to live"), () => timeShift?.Live());
        Option(menu, L("Automatyczna kopia", "Automatic backup"), AutoBackupOptions);
        Option(menu, L("Historia odsłuchu", "Listening history"), ListeningHistory);
        Option(menu, L("Sterowanie z telefonu", "Phone remote"), PhoneRemote);
        Option(menu, L("Budzik", "Alarm"), () => Schedules(false));
        Option(menu, L("Diagnostyka", "Diagnostics"), Diagnostics);
        Option(menu, L("Synchronizacja folderu", "Folder sync"), SyncOptions);
        Option(menu, L("Tryb samochodowy", "Car mode"), CarMode);
    }

    static async Task FetchEpisodeFile(Episode episode, string path, string tmp, CancellationToken ct, Action<long>? progress = null)
    {
        using var response = await Network.Client.GetAsync(episode.Url, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        const int maxSize = 512 * 1024 * 1024;
        if (response.Content.Headers.ContentLength > maxSize)
            throw new IOException("512 MiB");
        await using (var file = File.Create(tmp))
        await using (var data = await response.Content.ReadAsStreamAsync(ct))
        using (var idle = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            var bytes = new byte[65536];
            int n;
            do
            {
                idle.CancelAfter(30000);
                n = await data.ReadAsync(bytes, idle.Token);
                if (file.Length + n > maxSize)
                    throw new IOException("512 MiB");
                await file.WriteAsync(bytes.AsMemory(0, n), ct);
                progress?.Invoke(file.Length);
            } while (n > 0);
            if (file.Length == 0)
                throw new InvalidDataException("RSS enclosure");
        }
        if (!File.Exists(path))
        {
            try
            {
                File.Move(tmp, path);
            }
            catch (IOException) when (File.Exists(path)) { }
        }
    }

    void PodcastAutomation()
    {
        var root = new DockPanel { Margin = new(18) };
        var w = Dialog(L("Pobieranie podcastów", "Podcast downloads"), 520, 300, root);
        var on = new CheckBox { Content = L("Pobieraj nowe odcinki co godzinę", "Download new episodes every hour"), IsChecked = prefs.AutoPodcasts, Foreground = Foreground };
        Row(root).Children.Add(on);
        var days = Input(prefs.PodcastRetentionDays.ToString());
        var row = Row(root);
        row.Children.Add(new TextBlock { Text = L("Usuń przesłuchane po tylu dniach (0 = wyłączone)", "Delete finished downloads after days (0 = off)") });
        row.Children.Add(days);
        Btn(Row(root), "", L("Zapisz", "Save"), "", () =>
        {
            if (!int.TryParse(days.Text, out int age) || age < 0)
                return;
            prefs.AutoPodcasts = on.IsChecked == true;
            prefs.PodcastRetentionDays = age;
            nextPodcasts = DateTime.MinValue;
            Changed();
            w.Close();
        });
        w.ShowDialog();
    }

    async Task UpdatePodcasts(CancellationToken ct)
    {
        foreach (var url in prefs.Feeds.ToArray())
        {
            try
            {
                var episodes = await Episode.Fetch(Network.Client, url, ct);
                foreach (var ep in episodes.Take(3))
                {
                    ct.ThrowIfCancellationRequested();
                    if (!prefs.AutoPodcasts || !prefs.Feeds.Contains(url))
                        break;
                    if (prefs.StateOf(ep.Url) == EpisodeState.Finished)
                        continue;
                    var path = EpisodeInfo.PathFor(ep.Url);
                    if (File.Exists(path))
                        continue;
                    Directory.CreateDirectory(Preferences.PodcastFolder);
                    var tmp = path + Guid.NewGuid() + ".part";
                    try
                    {
                        await FetchEpisodeFile(ep, path, tmp, ct);
                        prefs.Remember(ep, ep.Feed);
                        Changed();
                    }
                    finally { File.Delete(tmp); }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception ex) { Preferences.Log(ex); }
        }
        if (prefs.PodcastRetentionDays > 0)
            foreach (var (url, info) in prefs.Episodes.Where(x => x.Value.Finished))
            {
                var path = EpisodeInfo.PathFor(url);
                if (current?.Location == path || !File.Exists(path) || (info.FinishedAt ?? File.GetLastWriteTimeUtc(path)) >= DateTime.UtcNow.AddDays(-prefs.PodcastRetentionDays))
                    continue;
                try
                {
                    File.Delete(path);
                }
                catch (Exception ex) { Preferences.Log(ex); }
            }
    }

    void Trash(Func<Task> refresh)
    {
        var root = new DockPanel { Margin = new(18) };
        var w = Dialog(L("Kosz biblioteki", "Library trash"), 640, 450, root);
        var list = Rows();
        void Fill() => list.ItemsSource = Catalog.Hidden();
        Btn(Row(root), "", L("Przywróć plik", "Restore entry"), "", async () =>
        {
            if (list.SelectedItem is not string path)
                return;
            try
            {
                await Catalog.QueueWrite(() => Catalog.Unhide(path), true);
                Fill();
                await refresh();
            }
            catch (Exception ex) { Error(ex.Message); }
        });
        Fill();
        root.Children.Add(list);
        w.ShowDialog();
    }

    async void ExactDuplicates(IEnumerable<Entry> entries)
    {
        try
        {
            var rows = entries.Where(x => !x.Missing).ToArray();
            var matches = await Task.Run(() =>
            {
                var files = rows.Select(x => new FileInfo(x.Path)).Where(x => x.Exists).GroupBy(x => x.Length).Where(x => x.Count() > 1);
                var result = new List<string>();
                foreach (var group in files)
                {
                    var hashes = new List<(string Hash, string Path)>();
                    foreach (var file in group)
                    {
                        try
                        {
                            using var stream = file.OpenRead();
                            hashes.Add((Convert.ToHexString(SHA256.HashData(stream)), file.FullName));
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Preferences.Log(ex); }
                    }
                    result.AddRange(hashes.GroupBy(x => x.Hash).Where(x => x.Count() > 1).Select(x => string.Join("\n", x.Select(y => y.Path))));
                }
                foreach (var variants in Catalog.Duplicates(rows).GroupBy(x => (x.Artist.Trim().ToUpperInvariant(), x.Title.Trim().ToUpperInvariant())))
                {
                    var rated = new List<(string Path, int Bitrate, int Rate, int Bits)>();
                    foreach (var item in variants)
                    {
                        try
                        {
                            using var media = TagLib.File.Create(item.Path);
                            rated.Add((item.Path, media.Properties.AudioBitrate, media.Properties.AudioSampleRate, media.Properties.BitsPerSample));
                        }
                        catch (Exception ex) { Preferences.Log(ex); }
                    }
                    if (rated.Count > 1)
                        result.Add(string.Join("\n", rated.OrderByDescending(x => x.Bits > 0).ThenByDescending(x => x.Rate).ThenByDescending(x => x.Bitrate)
                            .Select(x => $"{x.Path} • {x.Bitrate} kb/s • {x.Rate} Hz • {x.Bits} bit")));
                }
                return result;
            });
            if (closed)
                return;
            var list = Rows();
            list.ItemsSource = matches;
            Dialog(L("Duplikaty i jakość", "Duplicates and quality"), 750, 520, list).ShowDialog();
        }
        catch (Exception ex) { Error(ex.Message); }
    }
}
