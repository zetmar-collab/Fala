using Fala;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using Xunit;
using static Tests.Desktop;

namespace Tests;
[Trait("Category", "Desktop")]
public class InterfaceTests
{
    [Fact]
    public void Audio_output()
    {
        var p = Library.Expand("Sample/test.m3u8").Single();
        using var file = new AudioFileReader(p);
        using var device = new WaveOutEvent();
        var audio = new Mixer(file) { Volume = 0 };
        device.Init(audio);
        device.Play();
        Thread.Sleep(400);
        Check(file.CurrentTime.TotalSeconds > 0, "audio output");
        device.Stop();
    }

    [Fact]
    public Task Interface() => Run(async () =>
    {
        using var home = new TestHome();
        var app = Application.Current;
        bool directory = Environment.GetEnvironmentVariable("FALA_DIRECTORY") == "1";
        var p = Library.Expand("Sample/test.m3u8").Single();
        var win = new MainWindow { ShowInTaskbar = false, Left = -8000, Top = -8000 };
        win.Show();
        win.UpdateLayout();
        void Snap(string name, Window other = null)
        {
            win.UpdateLayout();
            var grid = other ?? win;
            var bmp = new RenderTargetBitmap((int)grid.ActualWidth, (int)grid.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(grid);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using var stream = File.Create(name + ".png");
            enc.Save(stream);
        }
        Snap("preview");
        void Click(int i) => ((Button)((Panel)win.FindName("Prefs")).Children[i]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Click(0);
        Click(1);
        Snap("light");
        Click(1);
        Click(0);
        var volume = (Slider)win.FindName("Volume");
        volume.Value = 0;
        var bookDir = Directory.CreateDirectory(Path.Combine(Preferences.Home, "Book")).FullName;
        Check(MainWindow.BookTracks(bookDir).Length == 0, "empty book folder");
        var disc = Directory.CreateDirectory(Path.Combine(bookDir, "Disc 1")).FullName;
        foreach (var number in new[] { 10, 1, 2 })
            File.Copy(p, Path.Combine(disc, $"{number}.mp3"));
        File.WriteAllText(Path.Combine(disc, "notes.txt"), "");
        var chapters = MainWindow.BookTracks(bookDir);
        Check(chapters.Select(x => Path.GetFileName(x.Location)).SequenceEqual(new[] { "1.mp3", "2.mp3", "10.mp3" }), "recursive natural chapter order");
        var prior = Preferences.Load();
        var book = new MainWindow { ShowInTaskbar = false, Left = -8000, Top = -8000 };
        book.Show();
        ((Slider)book.FindName("Volume")).Value = 0;
        await book.PlayBook(bookDir, chapters, 1);
        var transport = (Panel)book.FindName("Transport");
        ((Button)transport.Children[3]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Task.Delay(400);
        ((Slider)book.FindName("Seek")).Value = 1.6;
        book.Close();
        var savedBook = Preferences.Load();
        Check(savedBook.Books && savedBook.BookFiles[bookDir] == chapters[1].Location && savedBook.Positions[chapters[1].Location] > 1.4, "remember book chapter and time");
        var again = new MainWindow { ShowInTaskbar = false, Left = -8000, Top = -8000 };
        again.Show();
        await again.PlayBook(bookDir, MainWindow.BookTracks(bookDir), 1);
        Check(((ListBox)again.FindName("Queue")).SelectedIndex == 1 && ((Slider)again.FindName("Seek")).Value >= 1.4, "resume book folder");
        again.Close();
        prior.Save();
        var bad = Path.Combine(Preferences.Home, "bad.wav");
        File.WriteAllText(bad, "bad");
        await win.Import(["absent.m3u", bad, p]);
        await Task.Delay(250);
        var list = (ListBox)win.FindName("Queue");
        Check(list.SelectedIndex == 1, "failed imports and damaged track");
        list.SelectedIndex = 0;
        ((Button)((Panel)win.FindName("QueueTools")).Children[2]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        list.SelectedIndex = 0;
        await win.Import([p]);
        await Task.Delay(350);
        var queue = (ListBox)win.FindName("Queue");
        Console.WriteLine($"{queue.Items.Count} : {queue.SelectedIndex} : {((Image)win.FindName("Photo")).Source != null} : {((TextBlock)win.FindName("Total")).Text}");
        Snap("playing");
        Check(queue.Items.Count == 2 && queue.SelectedIndex == 0 && ((Image)win.FindName("Photo")).Source != null, "queue + artwork");
        var panel = (Panel)win.FindName("Transport");
        void Press(int i) => ((Button)panel.Children[i]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Press(3);
        Check(queue.SelectedIndex == 1, "next");
        Press(1);
        Check(queue.SelectedIndex == 0, "previous");
        Press(2);
        var seek = (Slider)win.FindName("Seek");
        seek.Value = 2;
        await Task.Delay(400);
        Check(Math.Abs(seek.Value - 2) < .1, "pause + seek");
        Press(2);
        await Task.Delay(450);
        Check(seek.Value > 2, "resume");
        seek.Value = 4.8;
        await Task.Delay(900);
        Check(queue.SelectedIndex == 1, "auto advance");
        Press(2);
        void Invoke(string method) => typeof(MainWindow).GetMethod(method, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(win, null);
        foreach (var method in new[] { "Studio", "Browse", "EditTags", "Radio", "Visualize", "Mini", "Lists", "Books", "Podcasts", "Lyrics", "Statistics" })
        {
            bool seen = false;
            var close = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(380) };
            close.Tick += (_, _) =>
            {

                var dialog = app.Windows.OfType<Window>().FirstOrDefault(x => x != win);
                if (dialog != null)
                {
                    if (directory && dialog.Content is RadioPanel panel)
                    {
                        var stations = (ListBox)panel.FindName("Stations");
                        var status = (TextBlock)panel.FindName("Status");
                        if (stations.Items.Count == 0 && status.Text.Contains("Pobieranie"))
                            return;
                        Snap("Radio", dialog);
                        void ClickRadio(string group, int index) => ((Button)((Panel)panel.FindName(group)).Children[index]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        if (stations.Items.Count > 0)
                        {
                            ClickRadio("Controls", 3);
                            ClickRadio("Tabs", 2);
                            seen = stations.Items.Count == 1 && ((Station)stations.Items[0]).Star;
                        }
                    }
                    else
                    {
                        seen = true;
                        Snap(method, dialog);
                    }
                    close.Stop();
                    dialog.Close();
                }
            };
            close.Start();
            Invoke(method);
            await Task.Delay(480);
            Check(seen, method);
        }
        seek.Value = 1.5;
        win.Close();
        var originalSettings = Preferences.Load();
        new Preferences { Volume = 0, AutoResume = false, WasPlaying = true, Paths = [bad, p, Path.Combine(Preferences.Home, "offline.wav")], Index = 0 }.Save();
        var paused = new MainWindow { ShowInTaskbar = false, Left = -8000, Top = -8000 };
        paused.Show();
        const System.Reflection.BindingFlags f = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        await (Task)typeof(MainWindow).GetMethod("ResumeSession", f).Invoke(paused, null);
        await Task.Delay(600);
        Check(((ListBox)paused.FindName("Queue")).Items.Count == 3 && ((ListBox)paused.FindName("Queue")).SelectedIndex == 1 && !(bool)typeof(MainWindow).GetProperty("Playing", f).GetValue(paused), "broken paused session and offline tracks");
        paused.Close();
        originalSettings.Save();
        var restored = new MainWindow { ShowInTaskbar = false, Left = -8000, Top = -8000 };
        restored.Show();
        await (Task)typeof(MainWindow).GetMethod("ResumeSession", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(restored, null);
        Check(((ListBox)restored.FindName("Queue")).SelectedIndex == 1 && Math.Abs(((Slider)restored.FindName("Seek")).Value - 1.5) < .2, "resume session position");
        restored.Close();
        Check(Preferences.Load().Paths.Length == 2, "session");
    });

    static readonly System.Reflection.BindingFlags hidden = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    internal static T Get<T>(MainWindow w, string field) => (T)typeof(MainWindow).GetField(field, hidden)!.GetValue(w);
    internal static MainWindow Open()
    {
        var w = new MainWindow { ShowInTaskbar = false, Left = -8000, Top = -8000 };
        w.Show();
        return w;
    }
    internal static async Task Until(Func<bool> done, string what)
    {
        for (int i = 0; i < 160 && !done(); i++)
            await Task.Delay(25);
        Check(done(), what);
    }

    [Fact]
    public Task Damaged_audio_is_skipped_and_keeps_the_output_device() => Run(async () =>
    {
        using var home = new TestHome();
        new Preferences { Volume = 0, Device = "headset" }.Save();
        // Closing the file under a playing deck makes the decoder throw in the audio thread.
        var damaged = home.File("damaged.wav");
        RegressionTests.Tone(damaged, 44100, 3);
        var w = Open();
        var good = home.Sample("good.mp3");
        await w.Import([damaged, good]);
        await Until(() => Get<Deck>(w, "reader") != null, "started");
        Get<Deck>(w, "reader").Dispose();
        await Until(() => Get<Track>(w, "current")?.Location == good && Get<Deck>(w, "reader") != null, "next track");
        Assert.Equal("headset", Get<Preferences>(w, "prefs").Device);
        w.Close();
    });

    [Fact]
    public Task Settings_survive_without_closing_the_window() => Run(async () =>
    {
        using var home = new TestHome();
        new Preferences { Volume = 0 }.Save();
        var w = Open();
        await w.Import([home.Sample("a.mp3")]);
        await Until(() => Get<Deck>(w, "reader") != null, "started");
        Get<Preferences>(w, "prefs").Feeds.Add("https://example.org/feed");
        w.AutoSave();
        var saved = Preferences.Load();
        Assert.Equal(["https://example.org/feed"], saved.Feeds);
        Assert.Equal([home.File("a.mp3")], saved.Paths);
        Assert.Equal(0, saved.Index);
        w.Close();
    });

    [Fact]
    public Task Music_after_an_audiobook_plays_at_normal_speed() => Run(async () =>
    {
        using var home = new TestHome();
        new Preferences { Volume = 0 }.Save();
        home.Sample(@"Book\1.mp3");
        var song = home.Sample(@"Music\song.mp3");
        var w = Open();
        await w.PlayBook(home.File("Book"), MainWindow.BookTracks(home.File("Book")), 2);
        var prefs = Get<Preferences>(w, "prefs");
        Assert.Equal(2, prefs.SpeedFor(home.File(@"Book\1.mp3")));
        prefs.Positions[song] = 3;
        await w.Import([song], true);
        await Until(() => Get<Deck>(w, "reader")?.Song.Location == song, "music started");
        Assert.True(((System.Windows.Controls.Slider)w.FindName("Seek")).Value < 2);
        Assert.False(prefs.IsBook(song));
        Assert.Equal(1, prefs.SpeedFor(song));
        w.Close();
    });

    [Fact]
    public Task Files_opened_together_become_one_queue() => Run(async () =>
    {
        using var home = new TestHome();
        new Preferences { Volume = 0 }.Save();
        var w = Open();
        foreach (var name in new[] { "10.mp3", "2.mp3", "1.mp3" })
            w.OpenFiles([home.Sample(name)]);
        var queue = (System.Windows.Controls.ListBox)w.FindName("Queue");
        await Until(() => queue.Items.Count == 3 && Get<Deck>(w, "reader") != null, "imported");
        Assert.Equal(["1.mp3", "2.mp3", "10.mp3"], queue.Items.Cast<Track>().Select(x => Path.GetFileName(x.Location)));
        Assert.Equal(0, queue.SelectedIndex);
        w.Close();
    });

    [Fact]
    public Task Low_screen_hides_the_equalizer() => Run(async () =>
    {
        using var home = new TestHome();
        var w = Open();
        w.Height = 600;
        await Task.Delay(100);
        Assert.Equal(0, ((RowDefinition)w.FindName("EqRow")).ActualHeight);
        Assert.True(((FrameworkElement)w.FindName("Transport")).ActualHeight > 40);
        w.Close();
    });

    [Fact]
    public Task Saved_position_is_used_from_the_first_sample() => Run(async () =>
    {
        using var home = new TestHome();
        new Preferences { Volume = 0, Paths = [home.Sample("a.mp3")], Index = 0, Position = 3 }.Save();
        var w = Open();
        await (Task)typeof(MainWindow).GetMethod("ResumeSession", hidden)!.Invoke(w, null)!;
        Assert.InRange(Get<Deck>(w, "reader").CurrentTime.TotalSeconds, 2.9, 3.3);
        w.Close();
        Assert.InRange(Preferences.Load().Position, 2.9, 3.3);
    });
}
