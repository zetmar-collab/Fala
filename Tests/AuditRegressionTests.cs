using System.IO;
using System.Text.Json.Nodes;
using Fala;
using NAudio.Wave;
using Xunit;

namespace Tests;

public class AuditRegressionTests
{
    [Fact]
    public void Trash_and_archive_preserve_metadata_and_listening()
    {
        using var home = new TestHome();
        string file = home.Sample("song.mp3");
        Catalog.Store([new Track(file)]);
        Catalog.Update(file, favorite: true, played: true, seconds: 64);
        Catalog.AddSession(new(DateTime.Now, file, "Test", "Music", 64));
        Catalog.Hide([file]);
        Assert.Empty(Catalog.All());
        Assert.Equal(64, Catalog.Stats(null).Seconds);
        Assert.Equal(64, Catalog.Stats(DateTime.Today).Seconds);
        var settings = new Preferences();
        var rows = Catalog.AllIncludingHidden();
        var hidden = Catalog.Hidden();
        var sessions = Catalog.Sessions(DateTime.Today, DateTime.Today.AddDays(1));
        Catalog.Unhide();
        Catalog.Restore(rows, settings, Catalog.History(), hidden, sessions);
        Assert.Empty(Catalog.All());
        Catalog.Unhide(file);
        Assert.True(Assert.Single(Catalog.All()).Star);
        Assert.Equal(64, Assert.Single(Catalog.Sessions(DateTime.Today, DateTime.Today.AddDays(1))).Seconds);
    }

    [Fact]
    public void A_nested_book_keeps_its_progress_when_the_parent_is_removed()
    {
        using var home = new TestHome();
        var prefs = new Preferences();
        var parent = new BookInfo { Folder = home.File("books") };
        var child = new BookInfo { Folder = Path.Combine(parent.Folder, "other") };
        var path = Path.Combine(child.Folder, "1.mp3");
        prefs.Shelf.AddRange([parent, child]);
        prefs.Positions[path] = 45;
        prefs.RemoveBook(parent);
        Assert.Same(child, prefs.BookOf(path));
        Assert.Equal(45, prefs.Positions[path]);
    }

    [Fact]
    public void Relink_updates_queue_and_annotations()
    {
        var prefs = new Preferences { Paths = ["a.mp3"] };
        prefs.Ratings["a.mp3"] = new(4, ["praca"]);
        prefs.MovePath("a.mp3", "b.mp3");
        Assert.Equal("b.mp3", Assert.Single(prefs.Paths));
        Assert.Equal(4, prefs.Ratings["b.mp3"].Stars);
    }

    [Fact]
    public void Damaged_private_field_recovers_from_backup()
    {
        using var home = new TestHome();
        var prefs = new Preferences { Feeds = ["https://example.org/rss"] };
        prefs.Save();
        prefs.Volume = 11;
        prefs.Save();
        string path = home.File("settings.json");
        var node = JsonNode.Parse(File.ReadAllText(path))!;
        node["Feeds"] = "dpapi:!";
        File.WriteAllText(path, node.ToJsonString());
        var recovered = Preferences.Load();
        Assert.Equal(11, recovered.Volume);
        Assert.Equal("https://example.org/rss", Assert.Single(recovered.Feeds));
    }

    [Fact]
    public void Rss_limits_after_sorting()
    {
        var episodes = Enumerable.Range(1, 501).Select(i =>
            $"<item><title>{i}</title><enclosure url='https://example.org/{i}.mp3'/><pubDate>{DateTime.UnixEpoch.AddDays(i):R}</pubDate></item>");
        var rss = Episode.Parse("<rss><channel>" + string.Concat(episodes) + "</channel></rss>");
        Assert.Equal(500, rss.Count);
        Assert.Equal("501", rss[0].Title);
    }

    [Fact]
    public void Advanced_rules_support_and_or_and_validate_input()
    {
        var item = new Entry("test.mp3", "Song", "Anna Nowak", "", "", false, 1, DateTime.UtcNow.Ticks, 10);
        Assert.True(SmartRule.Valid("artist=Anna & last<=30 | bitrate>=192"));
        Assert.True(SmartRule.Matches(item, "artist=Anna & last<=30 | artist=Kasia"));
        Assert.False(SmartRule.Matches(item, "artist=Kasia | last>30"));
        Assert.False(SmartRule.Valid("artist>Anna"));
    }

    [Fact, Trait("Category", "Desktop")]
    public Task Ffmpeg_resume_does_not_schedule_a_second_seek() => Desktop.Run(async () =>
    {
        if (!External.Available || !External.ProbeAvailable)
            return;
        using var home = new TestHome();
        string file = home.File("silence.ogg");
        var start = new System.Diagnostics.ProcessStartInfo("ffmpeg.exe") { UseShellExecute = false, CreateNoWindow = true };
        foreach (var arg in new[] { "-v", "error", "-f", "lavfi", "-i", "anullsrc", "-t", "20", file })
            start.ArgumentList.Add(arg);
        using var encoder = System.Diagnostics.Process.Start(start)!;
        await encoder.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(0, encoder.ExitCode);
        var win = new MainWindow { ShowInTaskbar = false, Left = -8000, Top = -8000 };
        win.Show();
        try
        {
            ((System.Windows.Controls.Slider)win.FindName("Volume")).Value = 0;
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var load = typeof(MainWindow).GetMethod("LoadSong", flags)!;
            var tracks = (IList<Track>)typeof(MainWindow).GetField("tracks", flags)!.GetValue(win)!;
            foreach (double seconds in new[] { 3d, 12d })
            {
                var track = new Track(file);
                tracks.Add(track);
                await (Task)load.Invoke(win, [track, false, seconds])!;
                await Task.Delay(750);
                var slider = (System.Windows.Controls.Slider)win.FindName("Seek");
                Assert.InRange(slider.Value, seconds - .1, seconds + .1);
            }
        }
        finally { win.Close(); }
    });

    sealed class Counter : ISampleProvider
    {
        int value;
        public WaveFormat WaveFormat => WaveFormat.CreateIeeeFloatWaveFormat(1000, 1);
        public int Read(float[] buffer, int offset, int count)
        {
            for (int i = 0; i < count; i++)
                buffer[offset + i] = ++value;
            return count;
        }
    }

    [Fact]
    public void Radio_buffer_remembers_audio_during_pause_and_returns_to_live()
    {
        var radio = new RadioTimeShift(new Counter());
        var buffer = new float[1000];
        radio.Read(buffer, 0, buffer.Length);
        Assert.Equal(1000, buffer[^1]);
        radio.Pause();
        radio.Read(buffer, 0, buffer.Length);
        Assert.All(buffer, x => Assert.Equal(0, x));
        radio.Pause();
        radio.Read(buffer, 0, buffer.Length);
        Assert.Equal(1001, buffer[0]);
        radio.Live();
        radio.Read(buffer, 0, buffer.Length);
        Assert.Equal(3001, buffer[0]);
    }
}
