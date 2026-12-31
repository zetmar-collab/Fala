using System.Windows;
using System.Windows.Controls;

namespace Fala;

public partial class MainWindow
{
    DateTime lastRadioTick, lastRadioSave;
    double pendingRadioSeconds;

    void CountRadioTime(bool flush = false)
    {
        var now = DateTime.Now;
        if (selectedRadio != null && Playing && radioBuffer?.BufferedBytes > 0)
        {
            double elapsed = (now - lastRadioTick).TotalSeconds;
            if (elapsed is > 0 and < 2)
                pendingRadioSeconds += elapsed;
            lastRadioTick = now;
        }
        else
            lastRadioTick = DateTime.MinValue;
        if (selectedRadio == null || pendingRadioSeconds <= 0 || !flush && (now - lastRadioSave).TotalSeconds < 30)
            return;
        var item = new ListenSession(now, selectedRadio.Url, selectedRadio.Name, "Radio", pendingRadioSeconds);
        pendingRadioSeconds = 0;
        lastRadioSave = now;
        _ = Catalog.QueueWrite(() => Catalog.AddSession(item));
    }

    string KindName(string kind) => kind switch
    {
        "Book" => L("Audiobooki", "Audiobooks"),
        "Music" => L("Muzyka", "Music"),
        "Podcast" => L("Podcasty", "Podcasts"),
        _ => "Radio"
    };

    void ListeningHistory()
    {
        var root = new DockPanel { Margin = new(18) };
        var w = Dialog(L("Historia odsłuchu", "Listening history"), 650, 540, root);
        var row = Row(root);
        var calendar = new DatePicker { SelectedDate = DateTime.Today };
        var list = Rows();
        row.Children.Add(calendar);
        var rows = new List<ListenSession>();
        async void Refresh()
        {
            if (calendar.SelectedDate is not DateTime day)
                return;
            try
            {
                CountTime();
                CountRadioTime(true);
                await Catalog.Flush();
                var result = await Task.Run(() => Catalog.Sessions(day, day.AddDays(1)));
                if (calendar.SelectedDate != day)
                    return;
                rows = result;
                list.ItemsSource = rows.Select(x => $"{x.At:t}  •  {KindName(x.Kind)}  •  {x.Title}  •  {Track.Time(x.Seconds)}").ToArray();
            }
            catch (Exception ex) { Error(ex.Message); }
        }
        Btn(row, "", L("Odtwórz sesję dnia", "Replay the day"), "", async () =>
        {
            var files = rows.Where(x => x.Kind != "Radio").Select(x => x.Path).Distinct().Where(System.IO.File.Exists).ToArray();
            if (files.Length > 0)
            {
                w.Close();
                await PlayCollection(files);
            }
            else if (list.SelectedIndex >= 0 && prefs.Stations.FirstOrDefault(x => x.Url == rows[list.SelectedIndex].Path) is Station station)
                Tune(station);
        });
        calendar.SelectedDateChanged += (_, _) => Refresh();
        w.Loaded += (_, _) => Refresh();
        root.Children.Add(list);
        w.ShowDialog();
    }

    void ListeningCharts()
    {
        var root = new DockPanel { Margin = new(18) };
        var w = Dialog(L("Wykresy słuchania", "Listening charts"), 720, 550, root);
        var row = Row(root);
        var periods = new ComboBox { ItemsSource = new[] { L("7 dni", "7 days"), L("8 tygodni", "8 weeks"), L("Rok", "Year") }, SelectedIndex = 0, Width = 150 };
        string[] kinds = ["Music", "Radio", "Podcast", "Book"];
        var categories = new ComboBox { ItemsSource = new[] { L("Wszystkie", "All") }.Concat(kinds.Select(KindName)), SelectedIndex = 0, Width = 150 };
        row.Children.Add(periods);
        row.Children.Add(categories);
        var content = new StackPanel();
        root.Children.Add(new ScrollViewer { Content = content });
        int revision = 0;
        async void Render()
        {
            int version = ++revision, period = periods.SelectedIndex, choice = categories.SelectedIndex;
            var today = DateTime.Today;
            var start = period switch
            {
                0 => today.AddDays(-6),
                1 => today.AddDays(-55),
                _ => new DateTime(today.Year, 1, 1)
            };
            var previous = period switch
            {
                0 => start.AddDays(-7),
                1 => start.AddDays(-56),
                _ => start.AddYears(-1)
            };
            try
            {
                CountTime();
                CountRadioTime(true);
                await Catalog.Flush();
                var data = await Task.Run(() => Catalog.Sessions(previous, today.AddDays(1)));
                if (revision != version)
                    return;
                if (choice > 0)
                    data = data.Where(x => x.Kind == kinds[choice - 1]).ToList();
                var buckets = data.Where(x => x.At >= start).GroupBy(x => period switch
                {
                    0 => x.At.Date,
                    1 => start.AddDays(((x.At.Date - start).Days / 7) * 7),
                    _ => new DateTime(x.At.Year, x.At.Month, 1)
                }).ToDictionary(x => x.Key, x => x.Sum(y => y.Seconds));
                content.Children.Clear();
                content.Children.Add(new TextBlock
                {
                    Text = L("Czas / poprzedni okres", "Time / previous period") + "   " +
                        Track.Time(buckets.Values.Sum()) + " / " + Track.Time(data.Where(x => x.At < start).Sum(x => x.Seconds))
                });
                double max = Math.Max(1, buckets.Values.DefaultIfEmpty().Max());
                for (var date = start; date <= today; date = period switch
                {
                    0 => date.AddDays(1),
                    1 => date.AddDays(7),
                    _ => date.AddMonths(1)
                })
                {
                    var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new(0, 5, 0, 0) };
                    double seconds = buckets.GetValueOrDefault(date);
                    line.Children.Add(new TextBlock { Text = date.ToString(period == 2 ? "yyyy-MM" : "dd.MM"), Width = 90 });
                    line.Children.Add(new Border { Background = System.Windows.Media.Brushes.SeaGreen, Width = seconds / max * 440, Height = 14 });
                    line.Children.Add(new TextBlock { Text = Track.Time(seconds), Margin = new(8, 0, 0, 0) });
                    content.Children.Add(line);
                }
            }
            catch (Exception ex) { Error(ex.Message); }
        }
        periods.SelectionChanged += (_, _) => Render();
        categories.SelectionChanged += (_, _) => Render();
        w.Loaded += (_, _) => Render();
        w.ShowDialog();
    }
}
