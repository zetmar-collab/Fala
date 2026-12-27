using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Fala;

public partial class RadioPanel : UserControl
{
    public RadioPanel() => InitializeComponent();
}

public partial class MainWindow
{
    RadioQuery lastSearch = new("", "PL", "");
    RadioPage? lastPage;
    DateTime fetchedAt;

    void Radio()
    {
        var ui = new RadioPanel();
        var w = Dialog("Radio", 850, 635, ui);
        w.MinWidth = 745;
        w.MinHeight = 440;
        ui.Foreground = Foreground;
        ui.StationLabel.Text = ui.NameLabel.Text = L("Nazwa stacji", "Station name");
        ui.TagLabel.Text = L("Gatunek lub tag", "Genre or tag");
        ui.CountryLabel.Text = L("Kraj", "Country");
        ui.Country.ItemsSource = RadioBrowser.Countries(prefs.English).ToList();
        ui.Country.SelectedValue = lastSearch.Country;
        ui.SearchName.Text = lastSearch.Name;
        ui.TagInput.Text = lastSearch.Tag;

        int view = 0;
        CancellationTokenSource? active = null;
        var list = ui.Stations;
        Station? Selected() => list.SelectedItem as Station;
        Station? Saved(Station s) => prefs.Stations.Find(s.Matches);
        Button prev = null!, next = null!;
        prev = Btn(ui.Pages, "\uE76B", "", L("Poprzednia strona", "Previous page"), () => _ = Fetch(lastSearch with { Page = lastSearch.Page - 1 }));
        next = Btn(ui.Pages, "\uE76C", "", L("Następna strona", "Next page"), () => _ = Fetch(lastSearch with { Page = lastSearch.Page + 1 }));
        void Enable(Button button, bool enabled)
        {
            button.IsEnabled = enabled;
            button.Opacity = enabled ? 1 : .35;
        }
        void Render(Station? keep = null)
        {
            List<Station> rows;
            if (view == 0)
            {
                rows = lastPage?.Stations.Select(x => x with { Star = Saved(x)?.Star == true }).ToList() ?? [];
                ui.Status.Text = rows.Count == 0 ? L("Brak wyników. Zmień filtry.", "No results. Try different filters.") :
                    L("Stacje", "Stations") + $"  ·  {rows.Count}      /      " + L("Strona ", "Page ") + (lastSearch.Page + 1);
                if (lastPage?.Cached == true)
                    ui.Status.Text += " • offline";
                Enable(prev, lastSearch.Page > 0);
                Enable(next, lastPage?.HasNext == true);
            }
            else
            {
                rows = view == 3 ? prefs.Recent : prefs.Stations.Where(x => view != 2 || x.Star).OrderByDescending(x => x.Star).ThenBy(x => x.Name).ToList();
                ui.Status.Text = rows.Count == 0 ? L("Wybierz stację w katalogu i zapisz ją lub wpisz adres w zakładce Moje stacje.", "Save a result or enter a URL in My stations.") :
                    L("Stacje", "Stations") + $"  ·  {rows.Count}";
            }
            list.ItemsSource = rows;
            if (keep != null)
                list.SelectedItem = rows.Find(keep.Matches);
            else if (view == 0 && rows.Count > 0)
                list.SelectedIndex = 0;
            if (Selected() is Station selected)
                list.ScrollIntoView(selected);
        }
        async Task Fetch(RadioQuery query)
        {
            if (query.Page < 0 || view != 0)
                return;
            active?.Cancel();
            using var request = new CancellationTokenSource();
            active = request;
            Enable(prev, false);
            Enable(next, false);
            list.ItemsSource = null;
            ui.Status.Text = L("Pobieranie stacji…", "Loading stations…");
            try
            {
                var results = await RadioBrowser.Search(query, request.Token);
                if (request.IsCancellationRequested)
                    return;
                lastSearch = query;
                lastPage = results;
                fetchedAt = DateTime.UtcNow;
                Render();
            }
            catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
            {
                if (request.IsCancellationRequested)
                    return;
                ui.Status.Text = L("Katalog jest niedostępny. Spróbuj ponownie lub otwórz Moje stacje.", "Directory unavailable. Retry or open My stations.");
                if (lastSearch.Page > 0)
                    Enable(prev, true);
            }
            finally { if (active == request) active = null; }
        }
        void Search() => _ = Fetch(new(ui.SearchName.Text.Trim(), ui.Country.SelectedValue as string ?? "", ui.TagInput.Text.Trim()));
        Btn(ui.SearchBar, "\uE721", L("Szukaj", "Search"), "Enter", Search, true);
        Station? Pick()
        {
            if (view != 1)
                return Selected();
            var url = ui.Url.Text.Trim();
            if (!ValidRadio(url))
            {
                ui.Status.Text = L("Wpisz adres HTTP lub HTTPS strumienia.", "Enter an HTTP or HTTPS stream URL.");
                return null;
            }
            var name = ui.ManualName.Text.Trim();
            if (name == "")
                name = new Uri(url).Host;
            var old = prefs.Stations.Find(x => x.Url == url);
            return old == null ? new Station(name, url, false, Codec: External.Codec(url), Hls: External.Codec(url) == "HLS") : old with
            {
                Name = name
            };
        }
        void Play()
        {
            if (Pick() is not Station s)
                return;
            w.Close();
            Tune(s);
        }
        void Store(bool star)
        {
            if (Pick() is not Station s)
                return;
            var old = Saved(s);
            var entry = s with
            {
                Star = star ? old?.Star != true : old?.Star == true
            };
            if (old != null)
                prefs.Stations.Remove(old);
            prefs.Stations.Add(entry);
            Render(entry);
            ui.Status.Text = entry.Name + "   ·   " + (entry.Star ? L("W ulubionych", "Favorite") : L("Zapisano", "Saved"));
        }
        void Delete()
        {
            if (Selected() is not Station s)
                return;
            prefs.Stations.Remove(s);
            ui.ManualName.Clear();
            ui.Url.Clear();
            Render();
        }
        void Show(int tab)
        {
            active?.Cancel();
            view = tab;
            ui.Filters.Visibility = ui.Pages.Visibility = tab == 0 ? Visibility.Visible : Visibility.Collapsed;
            ui.Manual.Visibility = tab == 1 ? Visibility.Visible : Visibility.Collapsed;
            ui.Tabs.Children.Clear();
            ui.Controls.Children.Clear();
            Btn(ui.Tabs, "\uE774", "Radio Browser", L("Katalog stacji", "Station directory"), () => Show(0), tab == 0);
            Btn(ui.Tabs, "\uE8F1", L("Moje stacje", "My stations"), "MP3", () => Show(1), tab == 1);
            Btn(ui.Tabs, "\uE735", L("Ulubione", "Favorites"), "★", () => Show(2), tab == 2);
            Btn(ui.Controls, "\uE768", L("Słuchaj", "Play"), "Enter", Play, true);
            Btn(ui.Controls, "\uE71A", "Stop", "Stop", Stop);
            Btn(ui.Tabs, "", L("Ostatnie", "Recent"), "◷", () => Show(3), tab == 3);
            Btn(ui.Tabs, "", "ICY", L("Ostatnie tytuły", "Recent titles"), () => Dialog("ICY", 640, 480, new ListBox { ItemsSource = prefs.Air, Background = Background, Foreground = Foreground }).ShowDialog());
            if (tab != 2)
                Btn(ui.Controls, "\uE74E", L("Zapisz", "Save"), L("Zapisz w Moich stacjach", "Save to My stations"), () => Store(false));
            Btn(ui.Controls, "\uE734", L("Ulubione", "Favorite"), L("Dodaj lub usuń z ulubionych", "Toggle favorite"), () => Store(true));
            if (tab == 1)
                Btn(ui.Controls, "\uE74D", L("Usuń", "Remove"), L("Usuń z Moich stacji", "Remove from My stations"), Delete);
            if (tab == 0 && (lastPage == null || DateTime.UtcNow - fetchedAt > TimeSpan.FromMinutes(5)))
                _ = Fetch(lastSearch);
            else
                Render();
            if (tab == 0)
                ui.SearchName.Focus();
        }
        list.SelectionChanged += (_, _) =>
        {
            if (view == 1 && Selected() is Station s)
            {
                ui.ManualName.Text = s.Name;
                ui.Url.Text = s.Url;
            }
        };
        list.MouseDoubleClick += (_, e) => { if (ItemsControl.ContainerFromElement(list, (DependencyObject)e.OriginalSource) is ListBoxItem) Play(); };
        w.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                if (view == 0 && !list.IsKeyboardFocusWithin)
                    Search();
                else
                    Play();
            }
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                w.Close();
            }
        };
        w.Closed += (_, _) => active?.Cancel();
        w.Loaded += (_, _) => Show(0);
        w.ShowDialog();
    }
}
