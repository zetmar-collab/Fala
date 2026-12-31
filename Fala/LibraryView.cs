using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using System.IO;
namespace Fala;

public partial class MainWindow
{
    bool scanning;
    readonly FolderWatch watch = new();
    readonly CancellationTokenSource scanStop = new();
    DateTime nextScan;
    readonly Listening listening = new();
    void CountTime()
    {
        double sec = listening.Take();
        if (current == null || sec <= 0)
            return;
        var path = current.Location;
        var title = current.Title;
        var kind = Preferences.Under(path, Preferences.PodcastFolder) ? "Podcast" : BookMode ? "Book" : "Music";
        var at = DateTime.Now;
        _ = Catalog.QueueWrite(() => { Catalog.Update(path, seconds: sec, now: at); Catalog.AddSession(new(at, path, title, kind, sec)); });
    }
    void TickLibrary()
    {
        bool playing = Playing && current != null && reader != null;
        listening.Tick(playing, DateTime.UtcNow);
        if (playing && listening.Reached(reader!.TotalTime.TotalSeconds))
        {
            var song = current!;
            _ = Catalog.QueueWrite(() => { Catalog.Store([song], false); Catalog.Update(song.Location, played: true); });
        }
        if (!playing)
            CountTime();
        if (IsTest)
            return;
        if (watch.Take())
            nextScan = DateTime.UtcNow.AddSeconds(5);
        if (DateTime.UtcNow > nextScan)
            _ = Scan();
    }
    void MovePath(string old, string path)
    {
        prefs.MovePath(old, path);
        foreach (var track in tracks.Where(x => string.Equals(x.Location, old, StringComparison.OrdinalIgnoreCase)))
            track.Relocate(path);
        Changed();
    }
    async Task Scan(bool reportFailure = false)
    {
        if (scanning)
            return;
        scanning = true;
        var folders = prefs.Folders.ToArray();
        try
        {
            if (!IsTest)
                watch.Set(folders);
            // Changes are watched; the full scan is only a safety net.
            nextScan = DateTime.UtcNow.AddMinutes(watch.Complete ? 30 : 5);
            List<(string Old, string New)> moved = [];
            await Catalog.QueueWrite(() => moved = Catalog.Scan(folders, scanStop.Token), true);
            foreach (var (old, path) in moved)
                MovePath(old, path);
        }
        catch (Exception ex)
        {
            if (reportFailure)
                throw;
            Preferences.Log(ex);
        }
        finally { scanning = false; }
    }
    Window Dialog(string name, double width, double height, UIElement content)
    {
        var w = new Window { Title = "Fala   /   " + name, Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner, Width = width, Height = height, MinWidth = Math.Min(420, width), MinHeight = 300, Background = Background, Foreground = Foreground, FontSize = 14, Resources = Resources, Content = content };
        return w;
    }
    static StackPanel Row(DockPanel parent, Dock edge = Dock.Top)
    {
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new(0, 5, 0, 9) };
        DockPanel.SetDock(bar, edge);
        parent.Children.Add(bar);
        return bar;
    }
    static TextBox Input(string value = "") => new() { Text = value, Padding = new(8), VerticalContentAlignment = VerticalAlignment.Center, Margin = new(3), MinWidth = 120 };
    void Browse()
    {
        var root = new DockPanel { Margin = new(18) };
        var w = Dialog(L("Biblioteka", "Library"), 880, 600, root);
        w.MinWidth = 795;
        var bar = Row(root);
        bar.Children.Add(new TextBlock { Text = L("Szukaj", "Search"), VerticalAlignment = VerticalAlignment.Center });
        var query = Input();
        query.Width = 165;
        query.ToolTip = L("Tytuł, wykonawca, album, gatunek", "Title, artist, album, genre");
        bar.Children.Add(query);
        var filter = new ComboBox { ItemsSource = new[] { L("Utwory", "Songs"), L("Ulubione", "Favorites"), L("Ostatnio grane", "Recently played"), L("Najczęściej grane", "Top songs"), L("Wykonawcy", "Artists"), L("Albumy", "Albums"), L("Gatunki", "Genres"), L("Brakujące", "Missing"), L("Możliwe duplikaty", "Possible duplicates") }, SelectedIndex = 0, Width = 155, Padding = new(8), Margin = new(3) };
        bar.Children.Add(filter);
        var bottom = Row(root, Dock.Bottom);
        var folders = Row(root, Dock.Bottom);
        var dirs = new ComboBox { Width = 415, Padding = new(6), ItemsSource = prefs.Folders, SelectedIndex = 0 };
        folders.Children.Add(dirs);
        Btn(folders, "", L("Przestań skanować", "Stop scanning"), L("Zachowaj utwory w bibliotece", "Keep songs in library"), () => { if (dirs.SelectedItem is string d) { prefs.Folders.Remove(d); watch.Set(prefs.Folders); dirs.Items.Refresh(); Changed(); } });
        var tools = Row(root, Dock.Bottom);
        var info = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new(8, 0, 0, 0) };
        var list = new ListBox { Background = Background, Foreground = Foreground, BorderThickness = new(0), SelectionMode = SelectionMode.Extended };

        var cards = new WrapPanel();
        var scroll = new ScrollViewer { Content = cards, Visibility = Visibility.Collapsed };
        var views = new Grid();
        views.Children.Add(list);
        views.Children.Add(scroll);
        root.Children.Add(views);
        List<Entry> all = [], result = [];
        int page = 0, version = 0;
        bool updating = false;
        string pages = "";
        void Describe() => info.Text = $"{result.Count}  •  {result.Sum(x => x.Seconds) / 3600:F2} h" + pages + (updating ? "  •  " + L("Aktualizowanie…", "Updating…") : "");
        void Render()
        {
            int rev = ++version;
            var rows = all.Where(x => x.Matches(query.Text) || prefs.Ratings.TryGetValue(x.Path, out var rating) &&
                rating.Labels.Any(label => label.Contains(query.Text, StringComparison.CurrentCultureIgnoreCase)));
            result = (filter.SelectedIndex switch
            {
                1 => rows.Where(x => x.Star).OrderBy(x => x.Title),
                2 => rows.Where(x => x.Plays > 0).OrderByDescending(x => x.Last),
                3 => rows.Where(x => x.Plays > 0).OrderByDescending(x => x.Plays),
                4 => rows.OrderBy(x => x.Artist),
                5 => rows.OrderBy(x => x.Album).ThenBy(x => x.AlbumArtist).ThenBy(x => x.Disc).ThenBy(x => x.Number),
                7 => rows.Where(x => x.Missing).OrderBy(x => x.Path),
                6 => rows.OrderBy(x => x.Genre),
                8 => Catalog.Duplicates(rows),
                _ => rows.OrderBy(x => x.Title)
            }).ToList();
            list.ItemsSource = result;
            bool albums = filter.SelectedIndex == 5;
            list.Visibility = albums ? Visibility.Collapsed : Visibility.Visible;
            scroll.Visibility = albums ? Visibility.Visible : Visibility.Collapsed;
            pages = "";
            Describe();
            cards.Children.Clear();
            if (!albums)
                return;
            var groups = result.GroupBy(x => (x.Album, Artist: x.AlbumArtist)).ToArray();
            page = Math.Clamp(page, 0, Math.Max(0, (groups.Length - 1) / 12));
            pages = $"   {page + 1}/{Math.Max(1, (groups.Length + 11) / 12)}";
            Describe();
            foreach (var group in groups.Skip(page * 12).Take(12))
            {
                var image = new Image { Height = 115 };
                var box = new StackPanel { Width = 140 };
                box.Children.Add(image);
                box.Children.Add(new TextBlock { Text = string.IsNullOrEmpty(group.Key.Album) ? "—" : group.Key.Album, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
                box.Children.Add(new TextBlock { Text = group.Key.Artist, TextTrimming = TextTrimming.CharacterEllipsis });
                var button = new Button { Content = box, Margin = new(5), ToolTip = group.Key.Album };
                button.Click += async (_, _) => { w.Close(); await Import(group.Select(x => x.Path).ToArray(), true); };
                cards.Children.Add(button);
                _ = Thumbnail(group.First().Path, image, rev);
            }
        }
        var thumbs = new Dictionary<string, ImageSource?>();
        async Task Thumbnail(string p, Image image, int rev)
        {
            if (!thumbs.TryGetValue(p, out var photo))
            {
                photo = await Task.Run(() => new Track(p).Cover());
                if (thumbs.Count >= 32)
                    thumbs.Clear();
                thumbs[p] = photo;
            }
            if (version == rev)
                image.Source = photo;
        }
        // Saved entries appear at once; the scan only updates them.
        async Task Load()
        {
            var rows = await Task.Run(Catalog.All);
            if (!rows.SequenceEqual(all))
            {
                var keep = (list.SelectedItem as Entry)?.Path;
                all = rows.Select(x => x with { Rating = prefs.Ratings.GetValueOrDefault(x.Path) }).ToList();
                Render();
                if (keep != null)
                    list.SelectedItem = result.Find(x => x.Path == keep);
            }
            Describe();
        }
        async Task Refresh()
        {
            try
            {
                updating = true;
                await Load();
                await Scan(true);
                while (scanning)
                    await Task.Delay(150);
                await Catalog.Flush();
                thumbs.Clear();
                updating = false;
                await Load();
            }
            catch (Exception ex) { Error(ex.Message); }
            finally { updating = false; Describe(); }
        }
        async void PlaySelected()
        {
            if (list.SelectedItem is Entry x)
            {
                w.Close();
                await Import([x.Path], true);
            }
        }
        list.MouseDoubleClick += (_, _) => PlaySelected();
        int search = 0;
        query.TextChanged += async (_, _) => { var n = ++search; await Task.Delay(220); if (n != search || !w.IsVisible) return; page = 0; Render(); };
        Btn(folders, "", L("Wskaż plik", "Relink file"), "⚠", async () => { if (list.SelectedItem is not Entry { Missing: true } x) return; var pick = new OpenFileDialog { Filter = "Audio|" + string.Join(";", Library.Audio.Select(a => "*" + a)) }; if (pick.ShowDialog(w) != true) return; try { var path = pick.FileName; await Task.Run(() => { Catalog.Relink(x.Path, path); Catalog.Store([new Track(path).Read()]); }); MovePath(x.Path, path); await Refresh(); } catch (Exception e) { Error(e.Message); } });
        Btn(tools, "\uE74D", L("Usuń z biblioteki", "Remove from library"), L("Pliki zostają na dysku", "Files stay on the disk"), async () =>
        {
            var chosen = list.IsVisible ? list.SelectedItems.Cast<Entry>().Select(x => x.Path).ToArray() : [];
            if (chosen.Length == 0 || MessageBox.Show(w, L("Usunąć z biblioteki zaznaczone wpisy: ", "Remove selected library entries: ") + chosen.Length +
                L("? Pliki i historia zostaną zachowane.", "? Files and listening history will be kept."), "Fala", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;
            try
            {
                await Catalog.QueueWrite(() => Catalog.Hide(chosen), true);
                await Load();
            }
            catch (Exception ex) { Error(ex.Message); }
        });
        Btn(tools, "", L("Ocena i etykiety", "Rating and labels"), "", () =>
        {
            if (list.SelectedItem is Entry entry)
            {
                RateTrack(entry);
                _ = Load();
            }
        });
        Btn(tools, "", L("Kosz", "Trash"), L("Przywróć wybrane wpisy", "Restore selected entries"), () => Trash(Refresh));
        Btn(tools, "", L("Przywróć usunięte", "Restore removed"), L("Przywróć wszystkie wpisy z kosza", "Restore all entries from trash"), async () => { try { await Catalog.QueueWrite(Catalog.Unhide, true); await Refresh(); } catch (Exception ex) { Error(ex.Message); } });
        Btn(tools, "\uE838", L("Pokaż w Eksploratorze", "Show in Explorer"), "Explorer", () => { if (list.IsVisible && list.SelectedItem is Entry x && System.IO.File.Exists(x.Path)) System.Diagnostics.Process.Start(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), $"/select,\"{x.Path}\"").Dispose(); });
        filter.SelectionChanged += (_, _) => { page = 0; Render(); };
        Btn(bar, "\uE8B7", L("Dodaj folder", "Add folder"), "+", async () => { var pick = new OpenFolderDialog(); if (pick.ShowDialog(w) == true) { if (!prefs.Folders.Contains(pick.FolderName)) prefs.Folders.Add(pick.FolderName); dirs.Items.Refresh(); dirs.SelectedItem = pick.FolderName; await Refresh(); } }, true);
        Btn(bar, "", L("Duplikaty i jakość", "Duplicates and quality"), "", () => ExactDuplicates(all));
        Btn(bar, "\uE72C", "", L("Odśwież", "Refresh"), async () => await Refresh());
        Btn(bar, "\uE734", "", L("Zmień status ulubionego utworu", "Toggle favorite"), async () =>
        {
            if (list.SelectedItem is not Entry entry || !list.IsVisible)
                return;
            try
            {
                await Catalog.QueueWrite(() => Catalog.Update(entry.Path, true), true);
                await Load();
            }
            catch (Exception ex) { Error(ex.Message); }
        });
        Btn(bottom, "\uE768", L("Odtwórz wyniki", "Play results"), "▶", async () => { if (result.Count > 0) { w.Close(); await Import(result.Select(x => x.Path).ToArray(), true); } }, true);
        Btn(bottom, "\uE74E", L("Zapisz listę", "Save list"), "M3U8", () => { var d = new SaveFileDialog { Filter = "M3U8|*.m3u8" }; if (result.Count > 0 && d.ShowDialog(w) == true) try { Library.Save(d.FileName, result.Select(x => new Track(x.Path))); } catch (Exception ex) { Error(ex.Message); } });
        Btn(bottom, "", "‹", "←", () => { page--; Render(); });
        Btn(bottom, "", "›", "→", () => { page++; Render(); });
        bottom.Children.Add(info);
        w.Loaded += async (_, _) => { query.Focus(); await Refresh(); };
        w.ShowDialog();
    }
}
