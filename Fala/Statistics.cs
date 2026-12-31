using System.Windows;
using System.Windows.Controls;
namespace Fala;

public partial class MainWindow
{
    void Statistics()
    {
        var root = new DockPanel { Margin = new(20) };
        var w = Dialog(L("Statystyki", "Statistics"), 760, 620, root);
        var bar = Row(root);
        var period = new ComboBox { ItemsSource = new[] { L("Ten miesiąc", "This month"), L("Ten rok", "This year"), L("Od początku", "All time") }, SelectedIndex = 0, Width = 170, Padding = new(8) };
        bar.Children.Add(period);
        var total = new TextBlock { FontSize = 18, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new(16, 0, 0, 0) };
        bar.Children.Add(total);
        Btn(Row(root), "", L("Wykresy i porównania", "Charts and comparison"), "", ListeningCharts);
        var note = new TextBlock { Text = L("Miesiąc i rok liczą się od wersji 3.2. Radio nie jest wliczane.", "Month and year are counted since version 3.2. Radio is not included.") };
        Row(root, Dock.Bottom).Children.Add(note);
        var tabs = new TabControl { Background = Background, BorderThickness = new(0) };
        root.Children.Add(tabs);
        static string Hours(double seconds) => $"{(int)(seconds / 3600)} h {(int)(seconds / 60) % 60} min";
        async void Show()
        {
            int chosen = period.SelectedIndex;
            var now = DateTime.Now;
            DateTime? from = chosen switch
            {
                0 => new(now.Year, now.Month, 1),
                1 => new(now.Year, 1, 1),
                _ => null
            };
            try
            {
                CountTime();
                await Catalog.Flush();
                var data = await Task.Run(() => Catalog.Stats(from));
                if (period.SelectedIndex != chosen)
                    return;
                total.Text = Hours(data.Seconds) + "   •   " + L("Odtworzenia: ", "Plays: ") + data.Plays;
                int tab = Math.Max(0, tabs.SelectedIndex);
                tabs.Items.Clear();
                foreach (var (name, rows) in new[] { (L("Utwory", "Songs"), data.Songs), (L("Wykonawcy", "Artists"), data.Artists), (L("Albumy", "Albums"), data.Albums) })
                {
                    var list = Rows();
                    list.ItemsSource = rows.Count == 0 ? [L("Brak danych z tego okresu.", "Nothing in this period yet.")] :
                        rows.Select((x, i) => $"{i + 1}.  {x.Name}   •   ×{x.Plays}   •   {Hours(x.Seconds)}").ToArray();
                    tabs.Items.Add(new TabItem { Header = new TextBlock { Text = name, Foreground = System.Windows.Media.Brushes.Black }, Content = list, Padding = new(12, 6, 12, 6) });
                }
                tabs.SelectedIndex = tab;
            }
            catch (Exception e) { Error(e.Message); }
        }
        period.SelectionChanged += (_, _) => Show();
        w.Loaded += (_, _) => Show();
        w.ShowDialog();
    }
}
