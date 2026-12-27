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
            return Parse(File.ReadAllText(path));
        using var tag = TagLib.File.Create(file);
        return string.IsNullOrWhiteSpace(tag.Tag.Lyrics) ? [] : Parse(tag.Tag.Lyrics);
    }
}
public record Episode(string Title, string Url)
{
    public override string ToString() => Title;
    public static List<Episode> Parse(string xml)
    {
        using var reader = XmlReader.Create(new StringReader(xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 3000000 });
        return XDocument.Load(reader).Descendants().Where(x => x.Name.LocalName == "item").Select(x => new Episode(x.Element("title")?.Value ?? "RSS", x.Element("enclosure")?.Attribute("url")?.Value ?? "")).Where(x => Uri.TryCreate(x.Url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" && uri.UserInfo == "").Take(500).ToList();
    }
}
public partial class MainWindow
{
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
        var w = Dialog(L("Audiobooki", "Audiobooks"), 710, 550, root);
        var top = new StackPanel { Orientation = Orientation.Horizontal, Margin = new(0, 5, 0, 9) };
        var active = new CheckBox { Content = L("Zapamiętuj pozycję i zmień tempo", "Resume each file and adjust speed"), IsChecked = prefs.Books, Foreground = Foreground, VerticalAlignment = VerticalAlignment.Center };
        top.Children.Add(active);
        var rate = new ComboBox { ItemsSource = new[] { .5, .75, 1, 1.1, 1.25, 1.5, 1.75, 2, 2.5, 3 }, SelectedItem = prefs.Speed, Width = 85, Padding = new(6), Margin = new(10, 0, 4, 0) };
        BookPicker(root, w, rate);
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);
        top.Children.Add(rate);
        Btn(top, "", L("Zastosuj", "Apply"), "×", () =>
        {
            prefs.Books = active.IsChecked == true;
            prefs.Speed = rate.SelectedItem is double r ? r : 1;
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
        var w = Dialog(L("Podcasty", "Podcasts"), 780, 565, root);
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
        var episodes = Rows();
        root.Children.Add(episodes);
        var stop = new CancellationTokenSource();
        var ct = stop.Token;
        w.Closed += (_, _) => stop.Cancel();
        bool busy = false;
        void Busy(bool value)
        {
            busy = value;
            bar.IsEnabled = opml.IsEnabled = bottom.IsEnabled = !value;
        }
        feed.SelectionChanged += (_, _) => episodes.ItemsSource = null;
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
            if (busy || !ValidRadio(feed.Text))
                return;
            Busy(true);
            status.Text = "…";
            var url = feed.Text.Trim();
            try
            {
                var xml = await Network.Client.GetStringAsync(url, ct);
                var data = Episode.Parse(xml);
                if (ct.IsCancellationRequested)
                    return;
                if (Opml.Merge(prefs, [new Subscription(url, url)]) > 0)
                    Reload(url);
                episodes.ItemsSource = data;
                status.Text = data.Count + " • RSS";
            }
            catch (Exception e) { status.Text = e.GetType().Name; }
            finally { Busy(false); }
        });
        Btn(bar, "", L("Usuń", "Remove"), "−", () => { prefs.Feeds.Remove(feed.Text); prefs.FeedTitles.Remove(feed.Text); Reload(); episodes.ItemsSource = null; });
        Btn(bottom, "", L("Pobierz i odtwórz", "Download and play"), "▶", async () =>
        {
            if (busy || episodes.SelectedItem is not Episode ep)
                return;
            Busy(true);
            status.Text = "…";
            string? tmp = null;
            try
            {
                var ext = Path.GetExtension(new Uri(ep.Url).AbsolutePath).ToLowerInvariant();
                if (!Library.Audio.Contains(ext))
                    ext = ".mp3";
                var dir = Directory.CreateDirectory(Path.Combine(Preferences.Home, "Podcasts"));
                var path = Path.Combine(dir.FullName, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(ep.Url))) + ext);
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
                prefs.Books = true;
                RefreshUI();
                w.Close();
                await Import([path], true);
            }
            catch (Exception e) { status.Text = e.GetType().Name; }
            finally { Busy(false); try { if (tmp != null && File.Exists(tmp)) File.Delete(tmp); } catch (Exception e) { Preferences.Log(e); } }
        }, true);
        bottom.Children.Add(status);
        w.ShowDialog();
    }
}
