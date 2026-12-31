using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using NAudio.Dsp;
namespace Fala;

public partial class MainWindow
{
    void Studio()
    {
        var root = new DockPanel { Margin = new(22) };
        var w = Dialog(L("Dźwięk", "Audio"), 660, 570, root);
        w.MinWidth = 645;
        w.MinHeight = 550;
        var bank = new Dictionary<string, float[]>{
 {"Jazz",[3,2,1,2,-1,-1,0,1,2,3]},{"Pop",[-1,1,3,4,2,0,-1,-1,1,2]},{"Dance",[5,4,2,0,1,2,2,1,3,4]},{"Classical",[3,2,1,0,0,0,-1,-1,2,3]},{"Metal",[5,4,1,-1,-3,-2,2,4,4,3]},{"Acoustic",[2,2,1,0,2,3,3,2,1,1]}};
        foreach (var pair in prefs.Profiles)
            if (pair.Value is { Length: 10 } && pair.Value.All(x => Math.Abs(x) <= 12))
                bank[pair.Key] = pair.Value;
        var bar = Row(root);
        bar.Children.Add(new TextBlock { Text = L("Profil", "Preset"), VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 8, 0) });
        var presets = new ComboBox { Width = 150, Padding = new(8), ItemsSource = bank.Keys.ToList() };
        bar.Children.Add(presets);
        bar.Children.Add(new TextBlock { Text = L("Nazwa", "Name"), VerticalAlignment = VerticalAlignment.Center, Margin = new(8, 0, 3, 0) });
        var name = Input();
        name.Width = 125;
        name.MaxLength = 40;
        name.ToolTip = L("Nazwa profilu", "Profile name");
        bar.Children.Add(name);
        Btn(bar, "\uE74E", L("Zapisz profil", "Save preset"), "EQ", () => { var key = name.Text.Trim(); if (key == "") return; bank[key] = prefs.Profiles[key] = prefs.Gains.ToArray(); presets.ItemsSource = bank.Keys.ToList(); presets.SelectedItem = key; }, true);
        var exchange = Row(root);
        Btn(exchange, "", L("Eksportuj profil", "Export preset"), "JSON", ExportPreset);
        Btn(exchange, "", L("Importuj profil", "Import preset"), "JSON", () =>
        {
            if (ImportPreset() is not string key)
                return;
            bank[key] = prefs.Profiles[key];
            presets.ItemsSource = bank.Keys.ToList();
            presets.SelectedItem = key;
        });
        var chart = new Canvas { Height = 128, Background = (Brush)Resources["Card"], Margin = new(0, 8, 0, 10) };
        DockPanel.SetDock(chart, Dock.Top);
        root.Children.Add(chart);
        void Draw()
        {
            chart.Children.Clear();
            var line = new Polyline { Stroke = (Brush)Resources["Mint"], StrokeThickness = 2.5 };
            for (int i = 0; i < 10; i++)
            {
                double x = 18 + (chart.ActualWidth - 36) * i / 9, y = 52 - prefs.Gains[i] * 3.6;
                line.Points.Add(new Point(x, y));
                var label = new TextBlock { Text = Mixer.Hz[i].ToString(), FontSize = 11 };
                Canvas.SetLeft(label, x - 13);
                Canvas.SetTop(label, 101);
                chart.Children.Add(label);
                var dot = new Ellipse { Width = 8, Height = 8, Fill = line.Stroke };
                Canvas.SetLeft(dot, x - 4);
                Canvas.SetTop(dot, y - 4);
                chart.Children.Add(dot);
            }
            chart.Children.Add(line);
        }
        chart.SizeChanged += (_, _) => Draw();
        presets.SelectionChanged += (_, _) => { if (presets.SelectedItem is string key) { Preset(bank[key]); Draw(); } };
        void Scale(string label, int min, int max, int value, Action<int> change)
        {
            var row = Row(root);
            var txt = new TextBlock { Width = 215, VerticalAlignment = VerticalAlignment.Center, Text = label + "   " + value };
            row.Children.Add(txt);
            var slider = new Slider { Minimum = min, Maximum = max, Value = value, Width = 340, IsSnapToTickEnabled = true, TickFrequency = 1 };
            row.Children.Add(slider);
            slider.ValueChanged += (_, _) => { int v = (int)slider.Value; txt.Text = label + "   " + v; change(v); ApplyEq(); };
        }
        Scale(L("Przedwzmacniacz (dB)", "Preamp (dB)"), -12, 12, prefs.Preamp, v => prefs.Preamp = v);
        Scale(L("Balans L / P", "Balance L / R"), -100, 100, prefs.Balance, v => prefs.Balance = v);
        Scale("Crossfade (s)", 0, 15, prefs.Crossfade, v => { prefs.Crossfade = v; scheduled = null; PrepareNext(); });
        void Switch(string label, bool value, Action<bool> apply)
        {
            var row = Row(root);
            var check = new CheckBox { Content = label, IsChecked = value, Foreground = Foreground };
            row.Children.Add(check);
            check.Click += (_, _) => { apply(check.IsChecked == true); ApplyEq(); };
        }
        Switch(L("Kompensuj podbicie pasm", "Compensate boosted bands"), prefs.Compensate, v => prefs.Compensate = v);
        Switch("Limiter", prefs.Limiter, v => prefs.Limiter = v);
        Switch(L("Odtwarzaj bez przerw w kolejności listy", "Continuous playback in queue order"), prefs.Continuous, v => { prefs.Continuous = v; PrepareNext(); });
        var last = Row(root);
        Btn(last, "\uE9D9", L("Wizualizator", "Visualizer"), "FFT", () => { w.Close(); Visualize(); });
        w.ShowDialog();
    }
    void Visualize() => Display(false); void Display(bool tv)
    {
        var root = new DockPanel { Margin = new(18) };
        var w = Dialog(L("Wizualizator", "Visualizer"), 850, 500, root);
        var row = Row(root);
        int mode = 0;
        var title = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new(12, 0, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 320 };
        Btn(row, "", L("Widmo", "Spectrum"), "FFT", () => mode = 0);
        Btn(row, "", L("Oscyloskop", "Scope"), "~", () => mode = 1);
        void Full()
        {
            if (w.WindowStyle == WindowStyle.None)
            {
                w.WindowState = WindowState.Normal;
                w.WindowStyle = WindowStyle.SingleBorderWindow;
            }
            else
            {
                w.WindowStyle = WindowStyle.None;
                w.WindowState = WindowState.Maximized;
            }
        }
        Btn(row, "\uE740", "", "F11", Full);
        row.Children.Add(title);
        w.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.F11) Full(); if (e.Key == System.Windows.Input.Key.Escape) w.Close(); };
        var cover = new Image { Margin = new(10), MaxHeight = 480 };
        var caption = new TextBlock { FontSize = 30, FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        var details = new TextBlock { FontSize = 18, TextAlignment = TextAlignment.Center, Margin = new(0, 6, 0, 12) };
        var lastAction = DateTime.UtcNow;
        if (tv)
        {
            title.Visibility = Visibility.Collapsed;
            Btn(row, "", "⏮", "Previous", () => Step(-1));
            Btn(row, "", "▶ / Ⅱ", "Play", Toggle);
            Btn(row, "", "⏭", "Next", () => Step(1));
            foreach (var item in new FrameworkElement[] { cover, caption, details })
            {
                DockPanel.SetDock(item, Dock.Top);
                root.Children.Add(item);
            }
            w.MouseMove += (_, _) => { lastAction = DateTime.UtcNow; row.Opacity = 1; w.Cursor = null; };
            w.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Space && e.OriginalSource is not Button) Toggle(); };
            Full();
        }
        var canvas = new Canvas { ClipToBounds = true };
        root.Children.Add(canvas);
        var clock = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
        var bars = Enumerable.Range(0, 48).Select(_ => new Rectangle { RadiusX = 3, RadiusY = 3 }).ToArray();
        var wave = new Polyline { StrokeThickness = 2 };
        int shown = -1;
        var fft = new Complex[2048];
        var levels = new double[48];
        ImageSource? last = null;
        Brush color = (Brush)Resources["Mint"];
        clock.Tick += (_, _) =>
        {
            title.Text = Song.Text;
            if (tv)
            {
                if ((DateTime.UtcNow - lastAction).TotalSeconds > 3)
                {
                    row.Opacity = 0;
                    w.Cursor = System.Windows.Input.Cursors.None;
                }
                cover.Height = Math.Max(0, w.ActualHeight * .49);
                cover.Source = Photo.Source;
                caption.Text = Song.Text;
                details.Text = Artist.Text + "   •   " + (selectedRadio?.Quality ?? System.IO.Path.GetExtension(current?.Location)?.TrimStart('.').ToUpperInvariant()) + "   •   " + mixer?.WaveFormat.SampleRate + " Hz   •   " + Elapsed.Text + " / " + Total.Text;
                caption.Foreground = color;
            }
            if (Photo.Source != last)
            {
                last = Photo.Source;
                color = (Brush)Resources["Mint"];
                if (last is System.Windows.Media.Imaging.BitmapSource src)
                {
                    var small = new System.Windows.Media.Imaging.TransformedBitmap(src, new ScaleTransform(1d / src.PixelWidth, 1d / src.PixelHeight));
                    var pixel = new byte[4];
                    new System.Windows.Media.Imaging.FormatConvertedBitmap(small, PixelFormats.Bgra32, null, 0).CopyPixels(new Int32Rect(0, 0, 1, 1), pixel, 4, 0);
                    byte Tint(byte x) => (byte)(prefs.Light ? x * .65 : 95 + x * .62);
                    color = new SolidColorBrush(Color.FromRgb(Tint(pixel[2]), Tint(pixel[1]), Tint(pixel[0])));
                }
            }
            if (shown != mode)
            {
                shown = mode;
                canvas.Children.Clear();
                if (mode == 1)
                    canvas.Children.Add(wave);
                else
                    foreach (var rect in bars)
                        canvas.Children.Add(rect);
            }
            double width = canvas.ActualWidth, height = canvas.ActualHeight;
            var samples = mixer?.Scope;
            if (width < 100 || samples == null)
                return;
            var line = wave;
            line.Stroke = color;
            line.Points.Clear();
            for (int i = 0; i < fft.Length; i++)
            {
                float v = Playing ? samples[i] : 0;
                fft[i].X = v * (float)FastFourierTransform.HammingWindow(i, 2048);
                fft[i].Y = 0;
                if (mode == 1 && i % 3 == 0)
                    line.Points.Add(new Point(i * width / 2048, height * (.5 - .48 * v)));
            }
            if (mode == 1)
            {
                return;
            }
            FastFourierTransform.FFT(true, 11, fft);
            int from = 1;
            for (int i = 0; i < 48; i++)
            {
                int to = Math.Max(from + 1, (int)Math.Pow(900, (i + 1) / 48d));
                double peak = 0;
                for (; from < to; from++)
                    peak = Math.Max(peak, Math.Sqrt(fft[from].X * fft[from].X + fft[from].Y * fft[from].Y));
                levels[i] = Math.Max(levels[i] * .86, Math.Clamp((Math.Log10(peak + 1e-6) + 4) / 4, 0, 1));
                var bar = bars[i];
                bar.Width = Math.Max(1, width / 48 - 4);
                bar.Height = 2 + levels[i] * Math.Max(0, height - 2);
                bar.Fill = color;
                Canvas.SetLeft(bar, i * width / 48);
                Canvas.SetBottom(bar, 0);
            }
        };
        w.Closed += (_, _) => clock.Stop();
        w.Show();
        clock.Start();
    }
}
