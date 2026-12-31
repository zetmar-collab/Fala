using System.Windows.Controls.Primitives;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using Microsoft.Win32;
using NAudio.Wave;

namespace Fala;

public partial class MainWindow : Window
{
    readonly Preferences prefs = Preferences.Load();
    readonly ObservableCollection<Track> tracks = [];
    readonly Slider[] eq = new Slider[10];
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    Track? current;
    IWavePlayer? output;
    Deck? reader;
    Transition? stream;
    Track? scheduled;
    int plan;
    Mixer? mixer;
    Action? unbind;
    Button play = null!, mute = null!, booksButton = null!;
    bool syncing, shuffle, repeat, repeatOne, bypass, closed;
    int beforeMute = 70;
    readonly PlayOrder history = new();
    readonly HashSet<Track> failed = [];
    int skipped, importVersion;
    readonly SemaphoreSlim importing = new(1);
    string L(string pl, string en) => prefs.English ? en : pl;
    bool Playing => output?.PlaybackState == PlaybackState.Playing;
    public MainWindow()
    {
        InitializeComponent();
        SetupShell();
        bypass = !prefs.EqualizerEnabled;
        ApplyEq();
        Queue.ItemsSource = tracks;
        SetupQueue();
        for (int i = 0; i < 10; i++)
        {
            int index = i, hz = Mixer.Hz[i];
            var panel = new DockPanel();
            var label = new TextBlock { Text = hz < 1000 ? hz.ToString() : hz / 1000 + "k", HorizontalAlignment = HorizontalAlignment.Center, Margin = new(0, 6, 0, 0), FontSize = 12 };
            label.SetResourceReference(ForegroundProperty, "Muted");
            DockPanel.SetDock(label, Dock.Bottom);
            panel.Children.Add(label);
            var slider = eq[i] = new Slider { Minimum = -12, Maximum = 12, Value = prefs.Gains[i], Orientation = Orientation.Vertical, IsSnapToTickEnabled = true, TickFrequency = 1, Width = 40, AutoToolTipPlacement = AutoToolTipPlacement.TopLeft, ToolTip = hz + " Hz" };
            System.Windows.Automation.AutomationProperties.SetName(slider, hz + " Hz");
            slider.ValueChanged += (_, _) => { prefs.Gains[index] = (float)slider.Value; ApplyEq(); };
            slider.MouseDoubleClick += (_, _) => slider.Value = 0;
            panel.Children.Add(slider);
            Bands.Children.Add(panel);
        }
        Volume.Value = prefs.Volume;
        Volume.ValueChanged += (_, _) => UpdateVolume();
        Seek.ValueChanged += (_, _) =>
        {
            if (!syncing && reader == null && current != null)
                pendingSeek = Seek.Value;
            if (!syncing && reader is { Slow: true })
            {
                seekTarget = Seek.Value;
                seekAt = DateTime.UtcNow.AddMilliseconds(200);
                Elapsed.Text = Track.Time(Seek.Value);
            }
            else if (!syncing && reader != null)
            {
                try
                {
                    stream?.Seek(TimeSpan.FromSeconds(Seek.Value));
                }
                catch (Exception ex) { Preferences.Log(ex); Stop(); }
                Elapsed.Text = Track.Time(Seek.Value);
            }
        };
        timer.Tick += (_, _) =>
        {
            if (radioBuffer != null)
            {
                Elapsed.Text = $"{radioBuffer.BufferedDuration.TotalSeconds:F1} s";
                Elapsed.ToolTip = L("Bufor", "Buffer") + " • " + selectedRadio?.Quality;
                if (radioBuffer.BufferedBytes == 0)
                    Artist.Text = L("Buforowanie…", "Buffering…");
                else
                    Artist.Text = nowOnAir;
            }
            else
                Elapsed.ToolTip = null;
            TickShell();
            TickLibrary();
            CountRadioTime();
            PollDevice();
            if (!IsTest && DateTime.UtcNow >= nextSave)
                AutoSave();
            if (reader != null)
            {
                if (Playing && reader.CurrentTime.TotalSeconds > .15)
                    failed.Clear();
                if (seekTarget is double target)
                    ApplySeek(target);
                else
                {
                    syncing = true;
                    Seek.Value = reader.CurrentTime.TotalSeconds;
                    syncing = false;
                    Elapsed.Text = Track.Time(Seek.Value);
                }
            }
        };
        timer.Start();
        Queue.MouseDoubleClick += (_, e) => { if (ItemsControl.ContainerFromElement(Queue, (DependencyObject)e.OriginalSource) is ListBoxItem row) Start((Track)row.Content); };
        Drop += async (_, e) => { if (e.Data.GetData(DataFormats.FileDrop) is string[] files) await Import(files); };
        PreviewKeyDown += Keys;
        Loaded += async (_, _) => { var args = Environment.GetCommandLineArgs().Skip(1).ToArray(); if (!IsTest) { if (prefs.Updates) CheckUpdates(true); if (args.Length > 0) OpenFiles(args); else await ResumeSession(); } };
        Closing += FinishClosing;
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        SizeChanged += (_, _) => Compact(ActualHeight < 745);
        RefreshUI();
    }
    // On low screens the player and the queue matter more than the equalizer.
    void Compact(bool on)
    {
        EqRow.Height = new(on ? 0 : 210);
        EqGap.Height = new(on ? 0 : 16);
    }
    double? seekTarget;
    DateTime seekAt;
    bool closeReady;
    async void FinishClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (closeReady)
            return;
        e.Cancel = true;
        if (closed)
            return;
        closed = true;
        IsEnabled = false;
        timer.Stop();
        extrasStop.Cancel();
        StopPhoneRemote();
        try
        {
            CloseShell();
            Release();
            scanStop.Cancel();
            watch.Dispose();
            unbind?.Invoke();
            if (!restoredData)
            {
                try
                {
                    prefs.Save();
                }
                catch (Exception ex) { Error(ex.Message); }
            }
            await importing.WaitAsync();
            importing.Release();
            await Catalog.Flush();
            if (!restoredData)
                prefs.SaveIfChanged();
        }
        catch (Exception ex) { Error(ex.Message); }
        finally
        {
            closeReady = true;
            _ = Dispatcher.InvokeAsync(Close);
        }
    }

    bool seeking;
    // FFmpeg starts again after every jump, so wait until the slider stops moving.
    async void ApplySeek(double target)
    {
        var engine = stream;
        if (seeking || engine == null || DateTime.UtcNow < seekAt)
            return;
        seeking = true;
        try
        {
            await Task.Run(() => engine.Seek(TimeSpan.FromSeconds(target)));
        }
        catch (Exception e) { Preferences.Log(e); }
        finally
        {
            seeking = false;
            if (seekTarget == target)
                seekTarget = null;
        }
    }
    void Error(string msg) => MessageBox.Show(this, msg, "Fala", MessageBoxButton.OK, MessageBoxImage.Information);
    Button Btn(Panel panel, string icon, string text, string tip, Action click, bool primary = false, bool clear = false, int size = 16)
    {
        var b = new Button { ToolTip = tip, Margin = new(3, 0, 3, 0), VerticalAlignment = VerticalAlignment.Center, Padding = new(text == "" ? 9 : 13, 9, text == "" ? 9 : 13, 9) };
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        if (icon != "")
            content.Children.Add(new TextBlock { Text = icon, FontFamily = new("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = size, VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, text == "" ? 0 : 8, 0) });
        if (text != "")
            content.Children.Add(new TextBlock { Text = text, FontWeight = FontWeights.SemiBold });
        System.Windows.Automation.AutomationProperties.SetName(b, text == "" ? tip : text);
        b.Content = content;
        if (primary || clear)
            Highlight(b, primary);
        b.Click += (_, _) => { click(); Changed(); };
        panel.Children.Add(b);
        return b;
    }
    static void Highlight(Button b, bool on)
    {
        if (on)
            b.SetResourceReference(BackgroundProperty, "Mint");
        else
            b.Background = Brushes.Transparent;
        b.SetResourceReference(ForegroundProperty, on ? "OnMint" : "Ink");
    }
    static void Glyph(Button b, string icon) => ((TextBlock)((StackPanel)b.Content).Children[0]).Text = icon;
    void RefreshUI()
    {
        string[] names = ["BG", "Card", "Soft", "Rail", "Ink", "Muted", "Mint", "OnMint"];
        string[] colors = prefs.Light ? ["EFF2F6", "FFFFFF", "EBF0F5", "CBD4DD", "15212E", "526375", "007962", "FFFFFF"] : ["101217", "1B1E26", "292E39", "414857", "F4F6FC", "A6B0C1", "70E6C1", "102922"];
        for (int i = 0; i < names.Length; i++)
            Resources[names[i]] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#" + colors[i]));
        foreach (var p in new[] { Features, Actions, Prefs, Transport, QueueTools, Add, Sound, Presets })
            p.Children.Clear();
        Btn(Actions, "\uE8E5", L("Pliki", "Files"), "Ctrl+O", Open, true);
        Btn(Actions, "\uE8B7", L("Folder", "Folder"), "Ctrl+Shift+O", Folder);
        Btn(Actions, "\uE142", L("Lista", "Playlist"), "Ctrl+L", () => Choose(true));
        Btn(Actions, "\uE8F1", L("Biblioteka", "Library"), "Ctrl+B", Browse);
        Btn(Actions, "\uE93E", "Radio", "Radio Browser", Radio);
        Btn(Prefs, "", prefs.English ? "PL" : "EN", L("English", "Polski"), () => { prefs.English = !prefs.English; RefreshUI(); });
        Btn(Prefs, prefs.Light ? "\uE708" : "\uE706", "", L("Zmień motyw", "Switch theme"), () => { prefs.Light = !prefs.Light; RefreshUI(); });
        Btn(Prefs, "\uE74B", "", L("Miniodtwarzacz", "Mini player"), Mini);
        Btn(Prefs, "\uE713", "", L("Ustawienia systemowe i skróty", "System settings and shortcuts"), Settings);
        Btn(Transport, "\uE8B1", "", L("Losowo", "Shuffle"), () => { history.Clear(); shuffle = !shuffle; PrepareNext(); RefreshUI(); }, shuffle, true);
        Btn(Transport, "\uE892", "", L("Poprzedni", "Previous"), () => Step(-1), false, true, 21);
        play = Btn(Transport, "\uE768", "", "", Toggle, true, false, 24);
        play.Width = 60;
        play.Height = 52;
        play.Margin = new(12, 0, 12, 0);
        Btn(Transport, "\uE893", "", L("Następny", "Next"), () => Step(1), false, true, 21);
        Btn(Transport, repeatOne ? "\uE8ED" : "\uE8EE", "", repeatOne ? L("Powtarzanie utworu", "Repeating one track") : repeat ? L("Powtarzanie listy", "Repeating the playlist") : L("Powtarzanie wyłączone", "Repeat is off"), CycleRepeat, repeat || repeatOne, true);
        recordButton = Btn(Transport, "\uE7C8", "", L("Nagrywaj radio (na własny użytek)", "Record radio (for personal use)"), ToggleRecording, false, true);
        mute = Btn(Sound, "\uE767", "", L("Wycisz", "Mute") + " (M)", Mute, false, true);
        QueueLabel.Text = L("Kolejka", "Queue");
        Btn(QueueTools, "\uE710", "", L("Dodaj pliki", "Add files"), Open, false, true);
        Btn(QueueTools, "\uE74E", "", L("Zapisz listę", "Save playlist") + " (Ctrl+S)", Save, false, true);
        Btn(QueueTools, "\uE74D", "", L("Usuń zaznaczony utwór", "Remove selected track") + " (Del)", Remove, false, true);
        Btn(QueueTools, "\uE894", "", L("Wyczyść kolejkę", "Clear queue"), Clear, false, true);
        Btn(QueueTools, "\uE70F", "", L("Edytuj tagi", "Edit tags"), EditTags, false, true);
        DropTitle.Text = L("Przeciągnij tu muzykę", "Drop your music here");
        DropHint.Text = L("Pliki, foldery lub listy odtwarzania", "Files, folders or playlists");
        Btn(Add, "\uE710", L("Dodaj muzykę", "Add music"), "Ctrl+O", Open, true);
        EqTitle.Text = L("Korektor graficzny", "Graphic equalizer");
        Btn(Presets, "\uE9D9", "", L("Wizualizator", "Visualizer"), Visualize);
        Btn(Presets, "\uE9E9", L("Dźwięk", "Audio"), "EQ • Crossfade", Studio);
        Btn(Presets, "", L("Bas", "Bass"), L("Bas", "Bass"), () => Preset([6, 5, 4, 2, 0, 0, 0, 0, 0, 0]));
        Btn(Presets, "", L("Wokal", "Vocals"), L("Wokal", "Vocals"), () => Preset([-3, -2, -1, 0, 2, 4, 4, 2, 0, -1]));
        Btn(Presets, "", "Rock", "Rock", () => Preset([4, 3, 2, 0, -2, -1, 1, 3, 4, 4]));
        Btn(Presets, "\uE777", "Reset", "0 dB", () => Preset(new float[10]));
        Btn(Presets, "\uE7E8", bypass ? L("Wył.", "Off") : L("Wł.", "On"), L("Włącz lub wyłącz korektor", "Toggle EQ"), () => { bypass = !bypass; ApplyEq(); RefreshUI(); }, !bypass);
        Btn(Features, "\uE90B", L("Moje listy", "My playlists"), "Ctrl+F", Lists, false, true);
        Btn(Features, "\uE740", L("Teraz gram", "Now playing"), "F11", () => Display(true), false, true);
        Btn(Features, "\uE8D2", L("Tekst", "Lyrics"), "LRC", Lyrics, false, true);
        booksButton = Btn(Features, "\uE736", L("Audiobooki", "Audiobooks"), "0.5× – 3×", Books, BookMode, true);
        Btn(Features, "\uE787", L("Podcasty", "Podcasts"), "RSS", Podcasts, false, true);
        Btn(Features, "\uE9D2", L("Statystyki", "Statistics"), L("Czas słuchania", "Listening time"), Statistics, false, true);
        Btn(Features, "\uE767", L("Wyjście", "Output"), "WASAPI", () => { var menu = new ContextMenu(); DeviceMenu(menu); menu.IsOpen = true; }, false, true);
        System.Windows.Automation.AutomationProperties.SetName(Seek, L("Pozycja", "Position"));
        System.Windows.Automation.AutomationProperties.SetName(Volume, L("Głośność", "Volume"));
        UpdateTray();
        UpdateVolume();
        UpdateInfo();
    }
    // Off, the whole list, one track.
    void CycleRepeat()
    {
        (repeat, repeatOne) = repeatOne ? (false, false) : repeat ? (false, true) : (true, false);
        PrepareNext();
        RefreshUI();
    }
    void UpdateInfo()
    {
        Empty.Visibility = tracks.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        CountLabel.Text = L("Liczba utworów", "Tracks") + "  ·  " + tracks.Count + (skipped > 0 ? L("   ·   Pominięto ", "   ·   Skipped ") + skipped : "");
        Song.Text = station ?? current?.Title ?? L("Wybierz utwór", "Choose a track");
        Artist.Text = station != null ? (recorder != null ? "● REC   " : "") + nowOnAir : current?.Artist ?? L("Otwórz plik, folder lub listę", "Open a file, folder or playlist");
        Highlight(booksButton, BookMode);
        recordButton.Visibility = radioCancel != null ? Visibility.Visible : Visibility.Collapsed;
        Highlight(recordButton, recorder != null);
        var active = Active;
        PushMedia();
        Glyph(play, active ? "\uE769" : "\uE768");
        System.Windows.Automation.AutomationProperties.SetName(play, active ? L("Pauza", "Pause") : L("Odtwórz", "Play"));
        play.ToolTip = (active ? L("Pauza", "Pause") : L("Odtwórz", "Play")) + L(" (Spacja)", " (Space)");
    }
    void UpdateVolume()
    {
        prefs.Volume = (int)Math.Round(Volume.Value);
        if (mixer != null)
            mixer.Volume = (float)(prefs.Volume / 100d * sleepGain * alarmGain);
        Percent.Text = prefs.Volume + "%";
        Glyph(mute, prefs.Volume == 0 ? "\uE74F" : "\uE767");
    }
    void Mute()
    {
        if (prefs.Volume == 0)
            Volume.Value = beforeMute;
        else
        {
            beforeMute = prefs.Volume;
            Volume.Value = 0;
        }
    }
    void Preset(float[] values)
    {
        for (int i = 0; i < 10; i++)
            eq[i].Value = values[i];
        bypass = false;
        ApplyEq();
        RefreshUI();
    }
    void ApplyEq()
    {
        Bands.Opacity = bypass ? .45 : 1;
        if (mixer != null)
        {
            mixer.Target = prefs.Target;
            mixer.Set(bypass ? new float[10] : prefs.Gains);
            mixer.Balance = prefs.Balance / 100f;
            mixer.Limit = prefs.Limiter;
            mixer.Preamp = bypass ? 1 : (float)Math.Pow(10, (prefs.Preamp - (prefs.Compensate ? Math.Max(0, prefs.Gains.Max()) : 0)) / 20d);
        }
    }
    void Open() => Choose(false);
    async void Choose(bool lists)
    {
        string pattern = string.Join(';', (lists ? Library.Lists : Library.Audio.Concat(Library.Lists)).Select(e => "*" + e));
        var dlg = new OpenFileDialog { Multiselect = true, Filter = (lists ? L("Listy", "Playlists") : "Audio") + "|" + pattern };
        if (dlg.ShowDialog(this) == true)
            await Import(dlg.FileNames);
    }
    async void Folder()
    {
        var dlg = new OpenFolderDialog();
        if (dlg.ShowDialog(this) == true)
            await Import([dlg.FolderName]);
    }
    bool Trust(string server)
    {
        if (prefs.Servers.Contains(server, StringComparer.OrdinalIgnoreCase))
            return true;
        if (IsTest || closed || MessageBox.Show(this, L("Lista zawiera pliki z serwera sieciowego ", "The playlist uses files on the network server ") + server +
            L(". Zezwolić na połączenie? Windows może wysłać temu serwerowi dane logowania.", ". Allow it? Windows may send your sign-in data to that server."),
            "Fala", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            return false;
        prefs.Servers.Add(server);
        Changed();
        return true;
    }
    readonly List<string> opening = [];
    DispatcherTimer? openTimer;
    // Explorer starts one process per selected file, so collect them into a single import.
    internal void OpenFiles(string[] files)
    {
        opening.AddRange(files);
        if (openTimer == null)
        {
            openTimer = new()
            {
                Interval = TimeSpan.FromMilliseconds(350)
            };
            openTimer.Tick += (_, _) =>
            {
                openTimer.Stop();
                var batch = opening.Order(Library.Natural).ToArray();
                opening.Clear();
                _ = Import(batch, true);
            };
        }
        openTimer.Stop();
        openTimer.Start();
    }
    public async Task Import(string[] files, bool force = false)
    {
        int version = importVersion;
        await importing.WaitAsync();
        try
        {
            skipped = 0;
            var trust = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            bool first = force || (output == null && current == null && station == null);
            if (first)
                failed.Clear();
            foreach (var input in files)
            {
                if (closed || version != importVersion)
                    return;
                try
                {
                    int missing = 0;
                    using var it = Library.ExpandDeferred(input, () => missing++, host => trust.TryGetValue(host, out var ok) ? ok : trust[host] = Dispatcher.Invoke(() => Trust(host))).GetEnumerator();
                    bool any = false;
                    while (!closed && version == importVersion)
                    {
                        int take = first ? 1 : 64;
                        var batch = await Task.Run(() =>
                        {
                            var result = new List<Track>();
                            while (result.Count < take && it.MoveNext())
                                result.Add(new Track(it.Current).Read());
                            try
                            {
                                if (result.Count > 0)
                                    Catalog.Store(result);
                            }
                            catch (Exception e) { Preferences.Log(e); }
                            return result;
                        });
                        if (closed || version != importVersion)
                            return;
                        if (batch.Count == 0)
                            break;
                        any = true;
                        foreach (var t in batch)
                            tracks.Add(t);
                        if (first)
                        {
                            first = false;
                            Start(batch[0]);
                        }
                        else if (output == null && current == null && station == null && failed.Count > 0)
                            Start(batch[0]);
                        else
                            PrepareNext();
                        UpdateInfo();
                        await Dispatcher.Yield(DispatcherPriority.Background);
                    }
                    skipped += Math.Max(missing, any ? 0 : 1);
                }
                catch (Exception ex) { Preferences.Log(ex); skipped++; }
            }
            UpdateInfo();
        }
        finally { importing.Release(); }
    }
    void Save()
    {
        if (tracks.Count == 0)
            return;
        var dlg = new SaveFileDialog { Filter = "M3U8|*.m3u8|M3U|*.m3u", FileName = "Fala" };
        if (dlg.ShowDialog(this) == true)
            try
            {
                Library.Save(dlg.FileName, tracks);
            }
            catch (Exception ex) { Error(ex.Message); }
    }
    void Remove()
    {
        var items = Queue.SelectedItems.Cast<Track>().ToHashSet();
        if (items.Count == 0)
            return;
        int i = tracks.TakeWhile(t => t != current).Count(t => !items.Contains(t));
        bool playAgain = current != null && items.Contains(current);
        bool resume = Playing;
        foreach (var item in items)
        {
            tracks.Remove(item);
            failed.Remove(item);
        }
        history.Clear();
        if (playAgain)
        {
            Stop();
            if (resume && i < tracks.Count)
                Start(tracks[i]);
        }
        else
            PrepareNext();
        UpdateInfo();
    }
    void Clear()
    {
        if (tracks.Count > 0 && MessageBox.Show(this, L("Wyczyścić kolejkę?", "Clear queue?"), "Fala", MessageBoxButton.YesNo) == MessageBoxResult.Yes)
        {
            importVersion++;
            skipped = 0;
            failed.Clear();
            tracks.Clear();
            history.Clear();
            Stop();
        }
    }
    void Media(int key)
    {
        switch (key)
        {
            case 176:
                Step(1);
                break;
            case 177:
                Step(-1);
                break;
            case 178:
                StopFromKeyboard();
                break;
            case 179:
                if (tracks.Count > 0 || station != null)
                    Toggle();
                break;
        }
    }
    void Keys(object sender, KeyEventArgs e)
    {
        if (Keyboard.FocusedElement is TextBox || Keyboard.FocusedElement is Button && e.Key is Key.Enter or Key.Space || (Queue.IsKeyboardFocusWithin || Keyboard.FocusedElement is Slider) && Keyboard.Modifiers != ModifierKeys.Control && e.Key is Key.Left or Key.Up or Key.Down or Key.Right or Key.Home or Key.End)
            return;
        e.Handled = true;
        switch (e.Key)
        {
            case Key.Space:
            case Key.MediaPlayPause:
                if (!e.IsRepeat)
                    Toggle();
                break;
            case Key.MediaNextTrack:
            case Key.Right when Keyboard.Modifiers.HasFlag(ModifierKeys.Control):
                Step(1);
                break;
            case Key.MediaPreviousTrack:
            case Key.Left when Keyboard.Modifiers.HasFlag(ModifierKeys.Control):
                Step(-1);
                break;
            case Key.MediaStop:
                StopFromKeyboard();
                break;
            case Key.Escape:
                Stop();
                break;
            case Key.Left:
                Seek.Value -= 5;
                break;
            case Key.Right:
                Seek.Value += 5;
                break;
            case Key.Up:
                Volume.Value += 5;
                break;
            case Key.Down:
                Volume.Value -= 5;
                break;
            case Key.M:
                Mute();
                break;
            case Key.F11:
                Display(true);
                break;
            case Key.F when Keyboard.Modifiers == ModifierKeys.Control:
                Lists();
                break;
            case Key.Delete:
                Remove();
                break;
            case Key.Enter:
                if (Queue.SelectedItem is Track t)
                    Start(t);
                break;
            case Key.B when Keyboard.Modifiers == ModifierKeys.Control:
                Browse();
                break;
            case Key.O when Keyboard.Modifiers == ModifierKeys.Control:
                Open();
                break;
            case Key.O when Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift):
                Folder();
                break;
            case Key.L when Keyboard.Modifiers == ModifierKeys.Control:
                Choose(true);
                break;
            case Key.S when Keyboard.Modifiers == ModifierKeys.Control:
                Save();
                break;
            default:
                e.Handled = false;
                break;
        }
    }
    void Settings()
    {
        var menu = new ContextMenu();
        ShellMenu(menu);
        Option(menu, L("Dźwięk i przejścia", "Sound and transitions"), Studio);
        Option(menu, L("Edytuj tagi", "Edit tags"), EditTags);
        Option(menu, "Radio", Radio);
        bool registered = Integration.Registered();
        var reg = new MenuItem { Header = registered ? L("Wyrejestruj Falę", "Unregister Fala") : L("Zarejestruj Falę w Windows", "Register Fala in Windows") };
        void Defaults() => Process.Start(new ProcessStartInfo("ms-settings:defaultapps") { UseShellExecute = true });
        reg.Click += (_, _) => { try { Integration.Register(!registered); if (!registered) Defaults(); } catch (Exception ex) { Error(ex.Message); } };
        var apps = new MenuItem { Header = L("Aplikacje domyślne Windows", "Windows default apps") };
        apps.Click += (_, _) => { try { Defaults(); } catch (Exception ex) { Error(ex.Message); } };
        var help = new MenuItem { Header = L("Skróty klawiaturowe", "Keyboard shortcuts") };
        help.Click += (_, _) => Error(L("Esc   Stop\nCtrl + B   Biblioteka\nSpacja   Odtwarzanie / pauza\n← →   Przewijanie o 5 s\nCtrl + ← →   Poprzedni / następny\n↑ ↓   Głośność\nM   Wyciszenie\nEnter   Odtwórz zaznaczony\nDel   Usuń z kolejki\nCtrl + O   Pliki\nCtrl + Shift + O   Folder\nCtrl + L   Lista\nCtrl + S   Zapisz listę", "Esc   Stop\nCtrl + B   Library\nSpace   Play / pause\n← →   Seek 5 s\nCtrl + ← →   Previous / next\n↑ ↓   Volume\nM   Mute\nEnter   Play selection\nDel   Remove from queue\nCtrl + O   Files\nCtrl + Shift + O   Folder\nCtrl + L   Playlist\nCtrl + S   Save playlist"));
        var hot = new MenuItem { Header = unbind == null ? L("Klawisze multimedialne • bezczynne", "Media keys • idle") : Integration.Missing.Length == 0 ? L("Klawisze multimedialne • aktywne", "Media keys • active") : L("Ponów • zajęte ", "Retry • busy ") + string.Join(", ", Integration.Missing.Select(x => ((Key)KeyInterop.KeyFromVirtualKey(x)).ToString())) };
        hot.Click += (_, _) => { if (unbind != null) { unbind.Invoke(); unbind = null; BindMedia(); Settings(); } };
        menu.Items.Add(hot);
        menu.Items.Add(reg);
        menu.Items.Add(apps);
        menu.Items.Add(help);
        menu.IsOpen = true;
    }
}
