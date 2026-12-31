using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.IO;
using System.Windows.Controls.Primitives;
using Forms = System.Windows.Forms;
namespace Fala;

public partial class MainWindow
{
    Forms.NotifyIcon? tray;
    Window? mini;
    TextBlock? miniText;
    Slider? miniSeek;
    Button? miniButton;
    Image? miniPhoto;
    DateTime? sleepAt;
    int fadeMinutes;
    double sleepGain = 1;
    bool IsTest => Application.Current is not App;
    void SetupShell()
    {
        shuffle = prefs.Shuffle;
        repeatOne = prefs.RepeatOne;
        repeat = prefs.Repeat && !repeatOne;
        if (IsTest)
            return;
        tray = new Forms.NotifyIcon { Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? System.Drawing.SystemIcons.Application, Text = "Fala", Visible = true };
        tray.DoubleClick += (_, _) => RestoreWindow();
        StateChanged += (_, _) => { if (WindowState == WindowState.Minimized && prefs.Tray) Hide(); };
    }
    void UpdateTray()
    {
        if (tray == null)
            return;
        var menu = new Forms.ContextMenuStrip();
        void Item(string label, Action click) => menu.Items.Add(label, null, (_, _) => Dispatcher.InvokeAsync(click));
        Item("Fala", RestoreWindow);
        Item("Mini", Mini);
        Item(L("Odtwórz / Pauza", "Play / Pause"), Toggle);
        Item(L("Następny", "Next"), () => Step(1));
        Item(L("Poprzedni", "Previous"), () => Step(-1));
        Item(L("Zakończ", "Exit"), Close);
        var old = tray.ContextMenuStrip;
        tray.ContextMenuStrip = menu;
        old?.Dispose();
    }
    public void RestoreWindow()
    {
        mini?.Close();
        Show();
        WindowState = WindowState.Normal;
        Activate();
    }
    void CloseShell()
    {
        mini?.Close();
        tray?.Dispose();
        CaptureSession();
    }
    DateTime nextSave = DateTime.UtcNow.AddSeconds(30);
    void Changed()
    {
        var soon = DateTime.UtcNow.AddSeconds(2);
        if (soon < nextSave)
            nextSave = soon;
    }
    // Keeps settings safe when the program or the computer stops without closing the window.
    internal void AutoSave()
    {
        nextSave = DateTime.UtcNow.AddSeconds(30);
        if (closed || restoredData)
            return;
        try
        {
            CaptureSession();
            RememberBook();
            prefs.SaveIfChanged();
        }
        catch (Exception e) { Preferences.Log(e); }
    }
    void CaptureSession()
    {
        prefs.EqualizerEnabled = !bypass;
        prefs.Shuffle = shuffle;
        prefs.Repeat = repeat;
        prefs.RepeatOne = repeatOne;
        // Until the saved queue is loaded, keep what was stored.
        if (resuming)
            return;
        prefs.Books = BookMode;
        prefs.Paths = tracks.Select(t => t.Location).ToArray();
        prefs.Index = current == null ? -1 : tracks.IndexOf(current);
        prefs.Position = reader?.CurrentTime.TotalSeconds ?? (current == null ? 0 : pendingSeek);
        prefs.WasPlaying = Playing;
    }
    bool resuming;
    async Task ResumeSession()
    {
        resuming = true;
        try
        {
            await RestoreQueue();
        }
        finally { resuming = false; }
        await ReadQueue();
    }
    async Task RestoreQueue()
    {
        if (!prefs.Restore || prefs.Paths is not { Length: > 0 } paths)
            return;
        var list = await Task.Run(() => paths.Select((p, i) => (p, i)).Where(x => !string.IsNullOrEmpty(x.p) && Library.Audio.Contains(Path.GetExtension(x.p).ToLowerInvariant())).ToArray());
        if (closed || tracks.Count != 0)
            return;
        var restored = list.Select(x => new Track(x.p)).ToArray();
        foreach (var t in restored)
            tracks.Add(t);
        int index = Array.FindIndex(list, x => x.i == prefs.Index);
        if (index >= 0)
        {
            await Task.Run(restored[index].Read);
            if (closed || current != null || station != null || !tracks.Contains(restored[index]))
                return;
            await LoadSong(restored[index], prefs.AutoResume && prefs.WasPlaying, prefs.Position);
        }
        UpdateInfo();
    }
    async Task ReadQueue()
    {
        foreach (var batch in tracks.ToArray().Chunk(60))
        {
            if (closed)
                return;
            await Task.Run(() => { foreach (var t in batch) t.Read(); });
            foreach (var t in batch)
                t.Notify();
            UpdateInfo();
        }
    }
    void UpdateMini()
    {
        if (mini == null)
            return;
        miniText!.Text = Song.Text + "  ·  " + Artist.Text;
        miniPhoto!.Source = Photo.Source;
        ((Grid)miniPhoto.Parent).Children[0].Visibility = Photo.Source == null ? Visibility.Visible : Visibility.Hidden;
        Glyph(miniButton!, Playing ? "\uE769" : "\uE768");
        syncing = true;
        miniSeek!.Maximum = Seek.Maximum;
        miniSeek.Value = Seek.Value;
        syncing = false;
    }
    void Mini()
    {
        if (mini != null)
        {
            mini.Activate();
            return;
        }
        var w = mini = new Window { Title = "Fala • Mini", Width = 406, Height = 164, ResizeMode = ResizeMode.CanMinimize, Background = Background, Foreground = Foreground, Topmost = prefs.Pin, WindowStartupLocation = WindowStartupLocation.CenterScreen };
        w.Resources = Resources;
        var dock = new DockPanel { Margin = new(12) };
        miniPhoto = new Image { Width = 72, Height = 72, Margin = new(0, 0, 10, 0) };
        var art = new Grid { Width = 80 };
        art.Children.Add(new Sleeve());
        art.Children.Add(miniPhoto);
        dock.Children.Add(art);
        var stack = new StackPanel();
        dock.Children.Add(stack);
        miniText = new TextBlock { FontSize = 15, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        stack.Children.Add(miniText);
        miniSeek = new Slider { Margin = new(0, 6, 0, 6) };
        miniSeek.ValueChanged += (_, _) => { if (!syncing) Seek.Value = miniSeek.Value; };
        stack.Children.Add(miniSeek);
        var bar = new StackPanel { Orientation = Orientation.Horizontal };
        stack.Children.Add(bar);
        Btn(bar, "\uE892", "", "←", () => Step(-1));
        miniButton = Btn(bar, "\uE768", "", "▶", Toggle, true);
        Btn(bar, "\uE893", "", "→", () => Step(1));
        Btn(bar, "\uE718", "", L("Zawsze na wierzchu", "Always on top"), () => { prefs.Pin = w.Topmost = !w.Topmost; });
        Btn(bar, "\uE740", "", "Fala", RestoreWindow);
        w.Content = dock;
        w.PreviewKeyDown += Keys;
        w.Closed += (_, _) => { mini = null; if (!closed) { Show(); WindowState = WindowState.Normal; } };
        UpdateMini();
        w.Show();
        Hide();
    }
    void SetTimer(int minutes, bool fade)
    {
        sleepItems = 0;
        PrepareNext();
        sleepAt = minutes == 0 ? null : DateTime.Now.AddMinutes(minutes);
        fadeMinutes = fade ? 1 : 0;
        sleepGain = 1;
        UpdateVolume();
    }
    void TickShell()
    {
        UpdateMini();
        PushMedia();
        TickExtras();
        if (sleepAt is not DateTime end)
            return;
        var left = (end - DateTime.Now).TotalSeconds;
        Title = "Fala  •  " + Track.Time(left);
        if (left <= 0)
        {
            Stop();
            SetTimer(0, false);
            Title = "Fala";
        }
        else if (fadeMinutes > 0 && left <= 60)
        {
            sleepGain = left / 60;
            UpdateVolume();
        }
    }
    MenuItem Option(ItemsControl parent, string label, Action action, bool? check = null)
    {
        var item = new MenuItem { Header = label, IsCheckable = check.HasValue, IsChecked = check ?? false };
        item.Click += (_, e) => { e.Handled = true; try { action(); Changed(); } catch (Exception ex) { Error(ex.Message); } };
        parent.Items.Add(item);
        return item;
    }
    void ShellMenu(ContextMenu menu)
    {
        Option(menu, L("Eksportuj kopię", "Export backup"), () => Backup(false));
        Option(menu, L("Przywróć kopię", "Restore backup"), () => Backup(true));
        Option(menu, L("Sprawdź aktualizacje", "Check for updates"), () => CheckUpdates(false));
        Option(menu, L("Sprawdzaj przy starcie", "Check at startup"), () => prefs.Updates = !prefs.Updates, prefs.Updates);
        DeviceMenu(menu);
        Option(menu, L("Miniodtwarzacz", "Mini player"), Mini);
        Option(menu, L("Minimalizuj do zasobnika", "Minimize to tray"), () => prefs.Tray = !prefs.Tray, prefs.Tray);
        Option(menu, L("Przywracaj kolejkę", "Restore queue"), () => prefs.Restore = !prefs.Restore, prefs.Restore);
        Option(menu, L("Automatycznie wznawiaj muzykę", "Auto-resume playback"), () => prefs.AutoResume = !prefs.AutoResume, prefs.AutoResume);
        ExtrasMenu(menu);
        var timerMenu = new MenuItem { Header = L("Wyłącznik czasowy", "Sleep timer") };
        menu.Items.Add(timerMenu);
        Option(timerMenu, L("Wyłącz", "Off"), () => { SetTimer(0, false); Title = "Fala"; });
        Option(timerMenu, L("Wyciszaj przez ostatnią minutę", "Fade out in last minute"), () => prefs.Fade = !prefs.Fade, prefs.Fade);
        foreach (int count in new[] { 1, 3, 5 })
            Option(timerMenu, L("Zatrzymaj po nagraniach: ", "Stop after items: ") + count, () =>
            {
                SetTimer(0, false);
                sleepItems = count;
                PrepareNext();
            });
        foreach (int minutes in new[] { 15, 30, 45, 60 })
            Option(timerMenu, minutes + " min", () => SetTimer(minutes, prefs.Fade));
    }
}
