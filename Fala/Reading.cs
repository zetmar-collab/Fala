using Microsoft.Win32;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Xml;
using System.Xml.Linq;
using System.Globalization;
namespace Fala;

public record Cue(double Time, string Text)
{
    public override string ToString() => Text;
    public static List<Cue> Parse(string lyrics)
    {
        List<Cue> lines = [], plain = [];
        var pattern = new Regex(@"\[(\d{1,5}):(\d\d(?:\.\d{1,3})?)\]");
        foreach (var row in lyrics.Split('\n', StringSplitOptions.TrimEntries))
        {
            var text = pattern.Replace(row, "");
            plain.Add(new(-1, row));
            foreach (Match m in pattern.Matches(row))
                lines.Add(new(int.Parse(m.Groups[1].Value) * 60 + double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture), text));
        }
        return lines.Count == 0 ? plain : lines.OrderBy(x => x.Time).ToList();
    }
    public static List<Cue> Load(string file)
    {
        var path = Path.ChangeExtension(file, ".lrc");
        if (new FileInfo(path) is { Exists: true, Length: < 2000000 })
            return Parse(PlainText.Decode(File.ReadAllBytes(path)));
        using var tag = TagLib.File.Create(file);
        return string.IsNullOrWhiteSpace(tag.Tag.Lyrics) ? [] : Parse(tag.Tag.Lyrics);
    }
}
// What Fala remembers about a podcast episode, stored under its address.
public class EpisodeInfo
{
    public string Title { get; set; } = "";
    public string Feed { get; set; } = "";
    public DateTime? Published
    {
        get; set;
    }
    public bool Finished
    {
        get; set;
    }
    public static string PathFor(string url)
    {
        var ext = Uri.TryCreate(url, UriKind.Absolute, out var uri) ? Path.GetExtension(uri.AbsolutePath).ToLowerInvariant() : "";
        return Path.Combine(Preferences.PodcastFolder, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(url))) +
            (Library.Audio.Contains(ext) ? ext : ".mp3"));
    }
}
public enum EpisodeState
{
    New, Started, Finished
}
public record Episode(string Title, string Url, DateTime? Published = null, string Feed = "")
{
    public override string ToString() => Title;
    const int Limit = 40_000_000;
    static readonly XmlReaderSettings settings = new() { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = Limit };
    public static List<Episode> Parse(string xml) => Parse(XmlReader.Create(new StringReader(xml), settings));
    internal static async Task<List<Episode>> Fetch(HttpClient client, string url, CancellationToken ct)
    {
        var data = await Network.Download(client, url, Limit, ct);
        return await Task.Run(() => Parse(XmlReader.Create(data, settings)), ct);
    }
    static DateTime? Date(string? text)
    {
        // RFC 822 dates may end with a zone name instead of an offset.
        text = Regex.Replace(text?.Trim() ?? "", @"\s(?:GMT|UTC|UT|Z)$", " +0000");
        text = Regex.Replace(text, @"\s([ECMP])([SD])T$", m => " -0" + ("ECMP".IndexOf(m.Groups[1].Value) + 5 - (m.Groups[2].Value == "D" ? 1 : 0)) + "00");
        return DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date) ? date.UtcDateTime : null;
    }
    static List<Episode> Parse(XmlReader source)
    {
        using var reader = source;
        var document = XDocument.Load(reader);
        var feed = document.Descendants("channel").FirstOrDefault()?.Element("title")?.Value.Trim() ?? "";
        return document.Descendants().Where(x => x.Name.LocalName == "item").Select(x => new Episode(x.Element("title")?.Value ?? "RSS", x.Element("enclosure")?.Attribute("url")?.Value ?? "", Date(x.Element("pubDate")?.Value), feed)).Where(x => Uri.TryCreate(x.Url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" && uri.UserInfo == "").Take(500).ToList();
    }
}
public partial class MainWindow
{
    string Explain(Exception e) => e switch
    {
        HttpRequestException { StatusCode: { } code } => L("Serwer odpowiedział kodem ", "The server answered with code ") + (int)code + ".",
        XmlException => L("Pod tym adresem nie ma poprawnego kanału RSS.", "This address is not a valid RSS feed."),
        OperationCanceledException => L("Serwer nie odpowiedział na czas.", "The server did not respond in time."),
        InvalidDataException => L("Plik jest za duży lub uszkodzony.", "The file is too large or damaged."),
        HttpRequestException => L("Nie można połączyć się z serwerem. Sprawdź adres i internet.", "Cannot reach the server. Check the address and your connection."),
        IOException => L("Nie można zapisać lub pobrać pliku: ", "Cannot save or download the file: ") + e.Message,
        _ => e.Message
    };
    ListBox Rows() => new() { Foreground = Foreground, Background = Background, BorderThickness = new(0) };
    void Lyrics()
    {
        var root = new DockPanel { Margin = new(22) };
        var w = Dialog(L("Tekst", "Lyrics"), 740, 560, root);
        var bar = Row(root);
        var list = Rows();
        list.FontSize = 22;
        Btn(bar, "", "A−", "−", () => list.FontSize = Math.Max(12, list.FontSize - 2));
        Btn(bar, "", "A+", "+", () => list.FontSize = Math.Min(60, list.FontSize + 2));
        var title = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new(14, 0, 0, 0) };
        bar.Children.Add(title);
        root.Children.Add(list);
        var clock = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        List<Cue> cues = [];
        Track? shown = null;
        bool first = true;
        clock.Tick += async (_, _) =>
        {
            if (first || shown != current)
            {
                first = false;
                var item = shown = current;
                title.Text = Song.Text;
                cues = [];
                list.ItemsSource = null;
                try
                {
                    var data = item == null ? new List<Cue>() : await Task.Run(() => Cue.Load(item.Location));
                    if (shown != item)
                        return;
                    cues = data;
                }
                catch (Exception e) { Preferences.Log(e); }
                list.ItemsSource = cues.Count > 0 ? cues : new List<Cue> { new(-1, L("Brak tekstu. Dodaj plik .lrc obok utworu.", "No lyrics. Add a matching .lrc file.")) };
            }
            if (cues.Count == 0 || cues[0].Time < 0)
                return;
            int index = cues.FindLastIndex(c => c.Time <= Seek.Value);
            if (list.SelectedIndex != index)
            {
                list.SelectedIndex = index;
                if (index >= 0)
                    list.ScrollIntoView(cues[index]);
            }
        };
        list.MouseDoubleClick += (_, _) => { if (list.SelectedItem is Cue c && c.Time >= 0) Seek.Value = c.Time; };
        w.Closed += (_, _) => clock.Stop();
        w.Show();
        clock.Start();
    }
    void Books()
    {
        var root = new DockPanel { Margin = new(20) };
        var w = Dialog(L("Audiobooki", "Audiobooks"), 760, 660, root);
        var top = new StackPanel { Orientation = Orientation.Horizontal, Margin = new(0, 5, 0, 9) };
        var active = new CheckBox { Content = L("Kolejka to audiobook: pozycja i tempo", "Queue is an audiobook: position and tempo"), IsChecked = BookMode, IsEnabled = !BookMode || prefs.BookItems.Contains(current!.Location), Foreground = Foreground, VerticalAlignment = VerticalAlignment.Center };
        top.Children.Add(active);
        var rate = new ComboBox { ItemsSource = new[] { .5, .75, 1, 1.1, 1.25, 1.5, 1.75, 2, 2.5, 3 }, SelectedItem = current == null ? prefs.Speed : prefs.BookOf(current.Location)?.Speed ?? prefs.Speed, Width = 85, Padding = new(6), Margin = new(10, 0, 4, 0) };
        BookPicker(root, w, rate);
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);
        top.Children.Add(rate);
        Btn(top, "", L("Zastosuj", "Apply"), "×", () =>
        {
            var speed = rate.SelectedItem is double r ? r : 1;
            if (current != null && prefs.BookOf(current.Location) is BookInfo book)
                book.Speed = speed;
            else
                prefs.Speed = speed;
            if (active.IsEnabled && active.IsChecked == true)
                prefs.BookItems.UnionWith(tracks.Select(x => x.Location));
            else if (active.IsEnabled)
                prefs.BookItems.ExceptWith(tracks.Select(x => x.Location));
            if (current != null)
                SwitchOutput();
            RefreshUI();
            w.Close();
        }, true);
        var bar = Row(root);
        Btn(bar, "", "−15 s", "−15", () => Seek.Value -= 15);
        Btn(bar, "", "+30 s", "+30", () => Seek.Value += 30);
        Btn(bar, "", "▶ / Ⅱ", "Play", Toggle);
        var list = Rows();
        root.Children.Add(list);
        var chapters = new List<Cue>();
        var song = current;
        List<double> marks = song != null && prefs.Marks.TryGetValue(song.Location, out var saved) ? saved : [];
        void Render() => list.ItemsSource = chapters.Concat(marks.Select(x => new Cue(x, "★  " + Track.Time(x)))).OrderBy(x => x.Time).ToList();
        Btn(bar, "", L("Zakładka", "Bookmark"), "+", () => { if (current != null && current == song) { marks.Add(Seek.Value); prefs.Marks[current.Location] = marks; Render(); } });
        Btn(bar, "", L("Usuń", "Remove"), "−", () => { if (list.SelectedItem is Cue c && !chapters.Contains(c)) { marks.Remove(c.Time); Render(); } });
        list.MouseDoubleClick += (_, _) => { if (song != null && list.SelectedItem is Cue c) { if (song == current) Seek.Value = c.Time; else if (tracks.Contains(song)) Start(song, true, c.Time); } };
        Render();
        w.Loaded += async (_, _) =>
        {
            if (song == null || !External.Available)
                return;
            try
            {
                using var doc = JsonDocument.Parse(await Task.Run(() => External.Probe(song.Location, true)));
                foreach (var ch in doc.RootElement.GetProperty("chapters").EnumerateArray())
                {
                    double pos = double.Parse(ch.GetProperty("start_time").GetString()!, CultureInfo.InvariantCulture);
                    chapters.Add(new(pos, Track.Time(pos) + "   " + (ch.TryGetProperty("tags", out var tags) && tags.TryGetProperty("title", out var name) ? name.GetString() : "")));
                }
                Render();
            }
            catch (Exception ex) { Preferences.Log(ex); }
        };
        w.ShowDialog();
    }
    void Podcasts()
    {
        var root = new DockPanel { Margin = new(20) };
        var w = Dialog(L("Podcasty", "Podcasts"), 860, 640, root);
        var bar = Row(root);
        var feed = new ComboBox { IsEditable = true, Width = 390, Padding = new(7), DisplayMemberPath = nameof(Subscription.Title), ToolTip = "RSS • https://" };
        bar.Children.Add(feed);
        TextSearch.SetTextPath(feed, nameof(Subscription.Url));
        var opml = Row(root);
        var count = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new(12, 0, 0, 0) };
        Subscription[] Subscriptions() => prefs.Feeds.Select(url => new Subscription(url, prefs.FeedTitles.GetValueOrDefault(url) ?? url)).ToArray();
        void Reload(string? select = null)
        {
            var items = Subscriptions();
            feed.ItemsSource = items;
            feed.SelectedItem = items.FirstOrDefault(x => x.Url == select) ?? items.FirstOrDefault();
            feed.Text = (feed.SelectedItem as Subscription)?.Url ?? "";
            count.Text = L("Subskrypcje", "Subscriptions") + " • " + items.Length;
        }
        Reload();
        var bottom = Row(root, Dock.Bottom);
        var status = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new(8, 0, 0, 0), Text = "RSS" };
        var tools = Row(root);
        var show = new ComboBox { ItemsSource = new[] { L("Wszystkie", "All"), L("Nowe", "New"), L("Rozpoczęte", "In progress"), L("Przesłuchane", "Finished"), L("Pobrane", "Downloaded") }, SelectedIndex = 0, Width = 150, Padding = new(7) };
        tools.Children.Add(show);
        var episodes = Rows();
        root.Children.Add(episodes);
        List<Episode> loaded = [];
        Episode? Chosen() => (episodes.SelectedItem as ListBoxItem)?.Tag as Episode;
        void Show()
        {
            var keep = Chosen()?.Url;
            // Downloaded episodes stay available without a connection.
            var source = show.SelectedIndex == 4 ? prefs.Episodes.Select(x => new Episode(x.Value.Title, x.Key, x.Value.Published, x.Value.Feed)).OrderByDescending(x => x.Published) : loaded.AsEnumerable();
            episodes.ItemsSource = source.Select(x => (Item: x, State: prefs.StateOf(x.Url), Path: EpisodeInfo.PathFor(x.Url))).Select(x => (x.Item, x.State, x.Path, Saved: File.Exists(x.Path)))
                .Where(x => show.SelectedIndex switch { 1 => x.State == EpisodeState.New, 2 => x.State == EpisodeState.Started, 3 => x.State == EpisodeState.Finished, 4 => x.Saved, _ => true })
                .Select(x => new ListBoxItem
                {
                    Tag = x.Item,
                    Content = (x.State switch
                    {
                        EpisodeState.Finished => "✓  ",
                        EpisodeState.Started => "◐  ",
                        _ => "●  "
                    }) + (x.Saved ? "↓  " : "") + (x.Item.Published is DateTime date ? date.ToLocalTime().ToString("yyyy-MM-dd") + "   " : "") + x.Item.Title +
                        (x.State == EpisodeState.Started ? "   •   " + Track.Time(prefs.Positions.GetValueOrDefault(x.Path)) : ""),
                    ToolTip = x.Item.Feed
                }).ToList();
            if (keep != null)
                episodes.SelectedItem = episodes.Items.Cast<ListBoxItem>().FirstOrDefault(x => ((Episode)x.Tag).Url == keep);
        }
        string FeedOf(Episode ep) => ep.Feed.Length > 0 ? ep.Feed : (feed.SelectedItem as Subscription)?.Title ?? "Podcast";
        void Name(string url, List<Episode> data)
        {
            if (data.FirstOrDefault()?.Feed is { Length: > 0 } title && prefs.FeedTitles.GetValueOrDefault(url, url) == url)
                prefs.FeedTitles[url] = title;
        }
        show.SelectionChanged += (_, _) => Show();
        var stop = new CancellationTokenSource();
        var ct = stop.Token;
        w.Closed += (_, _) => stop.Cancel();
        bool busy = false;
        void Busy(bool value)
        {
            busy = value;
            bar.IsEnabled = opml.IsEnabled = tools.IsEnabled = bottom.IsEnabled = !value;
        }
        void Forget()
        {
            loaded = [];
            Show();
        }
        feed.SelectionChanged += (_, _) => Forget();
        Btn(opml, "\uE8E5", L("Importuj OPML", "Import OPML"), L("Dodaj kanały bez duplikatów", "Merge subscriptions without duplicates"), async () =>
        {
            var pick = new OpenFileDialog { Filter = "OPML / XML|*.opml;*.xml", Title = L("Importuj subskrypcje", "Import subscriptions") };
            if (pick.ShowDialog(w) != true)
                return;
            Busy(true);
            try
            {
                var path = pick.FileName;
                var incoming = await Task.Run(() => Opml.Read(path));
                if (ct.IsCancellationRequested)
                    return;
                int added = Opml.Merge(prefs, incoming);
                if (added > 0)
                    Reload(prefs.Feeds[^added]);
                status.Text = incoming.Count == 0 ? L("Brak kanałów HTTP/HTTPS.", "No HTTP/HTTPS feeds.") :
                    L("Dodano ", "Added ") + added + L(" • Duplikaty ", " • Duplicates ") + (incoming.Count - added);
            }
            catch (Exception ex)
            {
                Preferences.Log(ex);
                status.Text = L("Nie można odczytać pliku OPML.", "Cannot read OPML file.");
            }
            finally { Busy(false); }
        });
        Btn(opml, "\uE74E", L("Eksportuj OPML", "Export OPML"), "OPML 2.0", async () =>
        {
            if (prefs.Feeds.Count == 0)
            {
                status.Text = L("Brak subskrypcji do eksportu.", "No subscriptions to export.");
                return;
            }
            var save = new SaveFileDialog { FileName = "Fala.opml", Filter = "OPML|*.opml", DefaultExt = ".opml" };
            if (save.ShowDialog(w) != true)
                return;
            var items = Subscriptions();
            if (items.Any(x => x.Url.Contains('?')) && MessageBox.Show(w,
                L("Adresy w OPML są jawne i mogą zawierać prywatne tokeny. Zapisać?", "OPML contains plain URLs that may include private tokens. Save?"),
                "Fala", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return;
            Busy(true);
            try
            {
                var path = save.FileName;
                await Task.Run(() => Opml.Write(path, items));
                status.Text = L("Zapisano plik OPML.", "OPML saved.");
            }
            catch (Exception ex) { Preferences.Log(ex); status.Text = L("Nie można zapisać OPML.", "Cannot save OPML."); }
            finally { Busy(false); }
        });
        opml.Children.Add(count);
        Btn(bar, "", L("Subskrybuj / odśwież", "Subscribe / refresh"), "RSS", async () =>
        {
            if (busy)
                return;
            if (!ValidRadio(feed.Text.Trim()))
            {
                status.Text = L("Wpisz adres kanału zaczynający się od http:// lub https://.", "Enter a feed address starting with http:// or https://.");
                return;
            }
            Busy(true);
            status.Text = "…";
            var url = feed.Text.Trim();
            try
            {
                var data = await Episode.Fetch(Network.Client, url, ct);
                if (ct.IsCancellationRequested)
                    return;
                Opml.Merge(prefs, [new Subscription(url, url)]);
                Name(url, data);
                Reload(url);
                loaded = data;
                Show();
                status.Text = data.Count + " • RSS";
            }
            catch (Exception e) { Preferences.Log(e); status.Text = Explain(e); }
            finally { Busy(false); }
        });
        Btn(bar, "", L("Usuń", "Remove"), "−", () => { prefs.Feeds.Remove(feed.Text); prefs.FeedTitles.Remove(feed.Text); Reload(); Forget(); });
        Btn(tools, "\uE72C", L("Odśwież wszystkie", "Refresh all"), L("Najnowsze odcinki ze wszystkich kanałów", "Latest episodes from every feed"), async () =>
        {
            if (busy || prefs.Feeds.Count == 0)
                return;
            Busy(true);
            status.Text = "…";
            var urls = prefs.Feeds.ToArray();
            var all = new List<Episode>();
            int failures = 0, done = 0;
            using var slots = new SemaphoreSlim(4);
            await Task.WhenAll(urls.Select(async url =>
            {
                try
                {
                    await slots.WaitAsync(ct);
                    try
                    {
                        var data = await Episode.Fetch(Network.Client, url, ct);
                        Name(url, data);
                        all.AddRange(data.OrderByDescending(x => x.Published).Take(50));
                    }
                    finally { slots.Release(); }
                }
                catch (Exception e) { failures++; if (!ct.IsCancellationRequested) Preferences.Log(e); }
                status.Text = $"{++done}/{urls.Length}";
            }));
            if (ct.IsCancellationRequested)
                return;
            Reload((feed.SelectedItem as Subscription)?.Url);
            loaded = all.OrderByDescending(x => x.Published).Take(500).ToList();
            Show();
            status.Text = L("Odcinki: ", "Episodes: ") + loaded.Count + (failures > 0 ? L("  •  Kanały z błędem: ", "  •  Failed feeds: ") + failures : "");
            Busy(false);
        });
        Btn(tools, "\uE73E", L("Przesłuchany / nowy", "Finished / new"), L("Zmień stan odcinka", "Change episode state"), () =>
        {
            if (Chosen() is not Episode ep)
                return;
            prefs.MarkEpisode(ep, FeedOf(ep), prefs.StateOf(ep.Url) != EpisodeState.Finished);
            Show();
        });
        Btn(tools, "\uE74D", L("Usuń pobrany plik", "Delete download"), L("Postęp zostaje", "Progress is kept"), () =>
        {
            if (Chosen() is not Episode ep || EpisodeInfo.PathFor(ep.Url) is var path && !File.Exists(path))
                return;
            if (current?.Location == path)
            {
                status.Text = L("Najpierw zatrzymaj ten odcinek.", "Stop this episode first.");
                return;
            }
            if (MessageBox.Show(w, L("Usunąć z dysku pobrany odcinek „", "Delete the downloaded episode “") + ep.Title + L("”?", "”?"), "Fala", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;
            try
            {
                File.Delete(EpisodeInfo.PathFor(ep.Url));
                Show();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { status.Text = Explain(e); }
        });
        async Task Download(bool play)
        {
            if (busy || Chosen() is not Episode ep)
                return;
            Busy(true);
            status.Text = "…";
            string? tmp = null;
            try
            {
                Directory.CreateDirectory(Preferences.PodcastFolder);
                var path = EpisodeInfo.PathFor(ep.Url);
                var info = prefs.Remember(ep, FeedOf(ep));
                if (!File.Exists(path))
                {
                    tmp = path + Guid.NewGuid() + ".part";
                    using var response = await Network.Client.GetAsync(ep.Url, HttpCompletionOption.ResponseHeadersRead, ct);
                    response.EnsureSuccessStatusCode();
                    using (var file = File.Create(tmp))
                    {
                        using var data = await response.Content.ReadAsStreamAsync(ct);
                        var b = new byte[65536];
                        using var idle = CancellationTokenSource.CreateLinkedTokenSource(ct);
                        while (true)
                        {
                            idle.CancelAfter(30000);
                            int n = await data.ReadAsync(b, idle.Token);
                            if (n == 0)
                                break;
                            if (file.Length + n > 536870912)
                                throw new IOException("512 MiB");
                            await file.WriteAsync(b.AsMemory(0, n), ct);
                            status.Text = $"{file.Length / 1048576d:F1} MiB";
                        }
                    }
                    File.Move(tmp, path);
                }
                ct.ThrowIfCancellationRequested();
                Changed();
                if (!play)
                {
                    status.Text = L("Pobrano.", "Downloaded.");
                    Show();
                    return;
                }
                info.Finished = false;
                w.Close();
                await Import([path], true);
            }
            catch (Exception e) { Preferences.Log(e); status.Text = Explain(e); }
            finally { Busy(false); try { if (tmp != null && File.Exists(tmp)) File.Delete(tmp); } catch (Exception e) { Preferences.Log(e); } }
        }
        Btn(bottom, "", L("Odtwórz", "Play"), L("Pobierz w razie potrzeby i odtwórz", "Download if needed and play"), async () => await Download(true), true);
        Btn(bottom, "", L("Tylko pobierz", "Download only"), "↓", async () => await Download(false));
        episodes.MouseDoubleClick += async (_, _) => await Download(true);
        bottom.Children.Add(status);
        w.ShowDialog();
    }
}
