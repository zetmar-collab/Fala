using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using System.IO;
namespace Fala;

public partial class MainWindow
{
    bool scanning;
    DateTime nextScan;
    DateTime? listening;
    bool counted;
    void CountTime()
    {
        if (current == null || listening == null) return;
        double sec = (DateTime.UtcNow - listening.Value).TotalSeconds; listening = null;
        try { Catalog.Update(current.Location, seconds: Math.Max(0, sec)); } catch (Exception e) { Preferences.Log(e); }
    }
    void TickLibrary()
    {
        if (Playing && current != null && listening == null)
        {
            listening = DateTime.UtcNow;
            if (!counted) { counted = true; try { Catalog.Store([current]); Catalog.Update(current.Location, played: true); } catch (Exception e) { Preferences.Log(e); } }
        }
        else if (!Playing) CountTime();
        if (!IsTest && DateTime.UtcNow > nextScan) { nextScan = DateTime.UtcNow.AddMinutes(3); _ = Scan(); }
    }
    async Task Scan()
    {
        if (scanning || prefs.Folders.Count == 0) return;
        scanning = true; var folders = prefs.Folders.ToArray();
        try { await Task.Run(() => Catalog.Scan(folders)); } catch (Exception ex) { Preferences.Log(ex); } finally { scanning = false; }
    }
    Window Dialog(string name, double width, double height, UIElement content)
    {
        var w = new Window { Title = "Fala   /   " + name, Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner, Width = width, Height = height, MinWidth = Math.Min(420, width), MinHeight = 300, Background = Background, Foreground = Foreground, FontSize = 14, Resources = Resources, Content = content };
        return w;
    }
    static StackPanel Row(DockPanel parent, Dock edge = Dock.Top)
    {
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new(0, 5, 0, 9) };
        DockPanel.SetDock(bar, edge); parent.Children.Add(bar); return bar;
    }
    static TextBox Input(string value = "") => new() { Text = value, Padding = new(8), VerticalContentAlignment = VerticalAlignment.Center, Margin = new(3), MinWidth = 120 };
    void Browse()
    {
        var root = new DockPanel { Margin = new(18) };
        var w = Dialog(L("Biblioteka", "Library"), 880, 600, root); w.MinWidth = 795;
        var bar = Row(root);
        bar.Children.Add(new TextBlock { Text = L("Szukaj", "Search"), VerticalAlignment = VerticalAlignment.Center }); var query = Input(); query.Width = 165; query.ToolTip = L("Tytuł, wykonawca, album, gatunek", "Title, artist, album, genre"); bar.Children.Add(query);
        var filter = new ComboBox { ItemsSource = new[] { L("Utwory", "Songs"), L("Ulubione", "Favorites"), L("Ostatnio grane", "Recently played"), L("Najczęściej grane", "Top songs"), L("Wykonawcy", "Artists"), L("Albumy", "Albums"), L("Gatunki", "Genres") }, SelectedIndex = 0, Width = 155, Padding = new(8), Margin = new(3) }; bar.Children.Add(filter);
        var bottom = Row(root, Dock.Bottom);
        var folders = Row(root, Dock.Bottom);
        var dirs = new ComboBox { Width = 415, Padding = new(6), ItemsSource = prefs.Folders, SelectedIndex = 0 }; folders.Children.Add(dirs);
        Btn(folders, "", L("Przestań skanować", "Stop scanning"), L("Zachowaj utwory w bibliotece", "Keep songs in library"), () => { if (dirs.SelectedItem is string d) { prefs.Folders.Remove(d); dirs.Items.Refresh(); } });
        var info = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new(8, 0, 0, 0) };
        var list = new ListBox { Background = Background, Foreground = Foreground, BorderThickness = new(0) };

        var cards = new WrapPanel();
        var scroll = new ScrollViewer { Content = cards, Visibility = Visibility.Collapsed };
        var views = new Grid(); views.Children.Add(list); views.Children.Add(scroll); root.Children.Add(views);
        List<Entry> all = [], result = []; int page = 0, version = 0;
        void Render()
        {
            int rev = ++version;
            var rows = all.Where(x => x.ToString().Contains(query.Text, StringComparison.CurrentCultureIgnoreCase));
            result = (filter.SelectedIndex switch
            {
                1 => rows.Where(x => x.Star).OrderBy(x => x.Title),
                2 => rows.Where(x => x.Plays > 0).OrderByDescending(x => x.Last),
                3 => rows.Where(x => x.Plays > 0).OrderByDescending(x => x.Plays),
                4 => rows.OrderBy(x => x.Artist),
                5 => rows.OrderBy(x => x.Album),
                6 => rows.OrderBy(x => x.Genre),
                _ => rows.OrderBy(x => x.Title)
            }).ToList();
            list.ItemsSource = result;
            bool albums = filter.SelectedIndex == 5;
            list.Visibility = albums ? Visibility.Collapsed : Visibility.Visible; scroll.Visibility = albums ? Visibility.Visible : Visibility.Collapsed;
            info.Text = $"{result.Count}  •  {result.Sum(x => x.Seconds) / 3600:F2} h";
            cards.Children.Clear();
            if (!albums) return;
            var groups = result.GroupBy(x => (x.Album, x.Artist)).ToArray();
            page = Math.Clamp(page, 0, Math.Max(0, (groups.Length - 1) / 12)); info.Text += $"   {page + 1}/{Math.Max(1, (groups.Length + 11) / 12)}";
            foreach (var group in groups.Skip(page * 12).Take(12))
            {
                var image = new Image { Height = 115 }; var box = new StackPanel { Width = 140 }; box.Children.Add(image);
                box.Children.Add(new TextBlock { Text = string.IsNullOrEmpty(group.Key.Album) ? "—" : group.Key.Album, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
                box.Children.Add(new TextBlock { Text = group.Key.Artist, TextTrimming = TextTrimming.CharacterEllipsis });
                var button = new Button { Content = box, Margin = new(5), ToolTip = group.Key.Album };
                button.Click += async (_, _) => { w.Close(); await Import(group.Select(x => x.Path).ToArray(), true); }; cards.Children.Add(button);
                _ = Thumbnail(group.First().Path, image, rev);
            }
        }
        async Task Thumbnail(string p, Image image, int rev) { var photo = await Task.Run(() => new Track(p).Cover()); if (version == rev) image.Source = photo; }
        async Task Refresh()
        {
            try { info.Text = L("Skanowanie…", "Scanning…"); await Scan(); while (scanning) await Task.Delay(150); all = await Task.Run(Catalog.All); Render(); }
            catch (Exception ex) { Error(ex.Message); }
        }
        async void PlaySelected() { if (list.SelectedItem is Entry x) { w.Close(); await Import([x.Path], true); } }
        list.MouseDoubleClick += (_, _) => PlaySelected();
        query.TextChanged += (_, _) => { page = 0; Render(); }; filter.SelectionChanged += (_, _) => { page = 0; Render(); };
        Btn(bar, "\uE8B7", L("Dodaj folder", "Add folder"), "+", async () => { var pick = new OpenFolderDialog(); if (pick.ShowDialog(w) == true) { if (!prefs.Folders.Contains(pick.FolderName)) prefs.Folders.Add(pick.FolderName); dirs.Items.Refresh(); dirs.SelectedItem = pick.FolderName; await Refresh(); } }, true);
        Btn(bar, "\uE72C", "", L("Odśwież", "Refresh"), async () => await Refresh());
        Btn(bar, "\uE734", "", L("Zmień status ulubionego utworu", "Toggle favorite"), () => { if (list.SelectedItem is Entry x && list.IsVisible) { try { Catalog.Update(x.Path, true); all[all.IndexOf(x)] = x with { Star = !x.Star }; Render(); } catch (Exception ex) { Error(ex.Message); } } });
        Btn(bottom, "\uE768", L("Odtwórz wyniki", "Play results"), "▶", async () => { if (result.Count > 0) { w.Close(); await Import(result.Select(x => x.Path).ToArray(), true); } }, true);
        Btn(bottom, "\uE74E", L("Zapisz listę", "Save list"), "M3U8", () => { var d = new SaveFileDialog { Filter = "M3U8|*.m3u8" }; if (result.Count > 0 && d.ShowDialog(w) == true) try { Library.Save(d.FileName, result.Select(x => new Track(x.Path))); } catch (Exception ex) { Error(ex.Message); } });
        Btn(bottom, "", "‹", "←", () => { page--; Render(); }); Btn(bottom, "", "›", "→", () => { page++; Render(); }); bottom.Children.Add(info);
        w.Loaded += async (_, _) => { query.Focus(); await Refresh(); }; w.ShowDialog();
    }
}


