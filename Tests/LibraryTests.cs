using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Fala;
using Xunit;

namespace Tests;

public class LibraryTests
{
    [Fact]
    public void Statistics_count_only_the_chosen_period()
    {
        using var home = new TestHome();
        string a = home.Sample("a.mp3"), b = home.Sample("b.mp3");
        Catalog.Store([new Track(a), new Track(b)]);
        var today = new DateTime(2026, 12, 27, 23, 0, 0);
        Catalog.Update(a, played: true, seconds: 60, now: today);
        Catalog.Update(a, played: true, seconds: 40, now: today.AddDays(-1));
        Catalog.Update(b, played: true, seconds: 10, now: today.AddMonths(-3));
        var month = Catalog.Stats(new DateTime(2026, 12, 1));
        Assert.Equal((2L, 100d, 1), (month.Plays, month.Seconds, month.Songs.Count));
        Assert.Equal(("Próba", 2L), (month.Songs[0].Name, month.Songs[0].Plays));
        Assert.Equal(3, Catalog.Stats(new DateTime(2026, 1, 1)).Plays);
        Assert.Equal((3L, 110d), (Catalog.Stats(null).Plays, Catalog.Stats(null).Seconds));
        Assert.Equal("Fala", Assert.Single(Catalog.Stats(null).Artists).Name);
    }

    [Fact]
    public void Daily_history_follows_a_moved_file_and_a_backup()
    {
        using var home = new TestHome();
        string a = home.Sample("a.mp3"), b = home.Sample("b.mp3");
        Catalog.Store([new Track(a), new Track(b)]);
        var day = new DateTime(2026, 12, 27);
        Catalog.Update(a, played: true, seconds: 5, now: day);
        Catalog.Update(b, played: true, seconds: 7, now: day);
        Catalog.Relink(a, b);
        var row = Assert.Single(Catalog.History());
        Assert.Equal((b, 2L, 12d), (row.Path, row.Plays, row.Seconds));

        var archive = home.File("copy.fala");
        new Archive(1, "{}", Catalog.All(), Catalog.History()).Export(archive, "test-password");
        Catalog.Update(b, played: true, now: day);
        var saved = Archive.Read(archive, "test-password");
        Catalog.Restore(saved.Songs, new Preferences(), saved.History);
        Assert.Equal(2, Assert.Single(Catalog.History()).Plays);
        // A copy made by an older version has no history, so the present one stays.
        Catalog.Restore(saved.Songs, new Preferences());
        Assert.Equal(2, Assert.Single(Catalog.History()).Plays);
    }

    [Fact]
    public void Removed_song_stays_out_of_the_library_and_on_the_disk()
    {
        using var home = new TestHome();
        string a = home.Sample(@"music\a.mp3"), b = home.Sample(@"music\b.mp3");
        Catalog.Scan([home.File("music")]);
        Catalog.Hide([a]);
        Catalog.Scan([home.File("music")]);
        Assert.Equal(b, Assert.Single(Catalog.All()).Path);
        Assert.True(File.Exists(a));
        Catalog.Unhide();
        Catalog.Scan([home.File("music")]);
        Assert.Equal(2, Catalog.All().Count);
    }

    [Fact]
    public void Opening_a_removed_song_brings_it_back()
    {
        using var home = new TestHome();
        var a = home.Sample(@"music\a.mp3");
        Catalog.Scan([home.File("music")]);
        Catalog.Hide([a]);
        Catalog.Store([new Track(a)]);
        Catalog.Scan([home.File("music")]);
        Assert.Single(Catalog.All());
    }

    [Fact]
    public void Duplicates_need_the_same_artist_and_title()
    {
        static Entry Song(string path, string title, string artist, bool missing = false) => new(path, title, artist, "", "", false, 0, 0, 0, Missing: missing);
        var found = Catalog.Duplicates([Song("1", "Waterloo", "ABBA"), Song("2", " waterloo", "Abba "), Song("3", "Waterloo", "Other"),
            Song("4", "track 01", "MP3"), Song("5.mp3", "track 01", "MP3"), Song("6", "Waterloo", "ABBA", true)]);
        Assert.Equal(["1", "2"], found.Select(x => x.Path).Order());
    }

    [Fact]
    public void Book_removed_from_the_shelf_does_not_return()
    {
        var p = new Preferences { Shelf = [new() { Folder = @"C:\A" }, new() { Folder = @"C:\B" }], LastBookFolder = @"C:\A", BookFiles = { [@"C:\A"] = @"C:\A\2.mp3" }, Positions = { [@"C:\A\2.mp3"] = 5, [@"C:\B\1.mp3"] = 6 } };
        p.RemoveBook(p.Shelf[0]);
        var loaded = Preferences.Parse(System.Text.Json.JsonSerializer.Serialize(p));
        Assert.Equal(@"C:\B", Assert.Single(loaded.Shelf).Folder);
        Assert.Equal(6, Assert.Single(loaded.Positions).Value);
    }

    [Fact]
    public void Episode_is_new_then_started_then_finished()
    {
        using var home = new TestHome();
        var p = new Preferences();
        var episode = new Episode("One", "https://example.org/1.mp3");
        var path = EpisodeInfo.PathFor(episode.Url);
        Assert.Equal(EpisodeState.New, p.StateOf(episode.Url));
        p.Remember(episode, "Feed");
        p.Positions[path] = 12;
        Assert.Equal(EpisodeState.Started, p.StateOf(episode.Url));
        p.FinishEpisode(path);
        Assert.Equal(EpisodeState.Finished, p.StateOf(episode.Url));
        p.MarkEpisode(episode, "Feed", false);
        Assert.Equal(EpisodeState.New, p.StateOf(episode.Url));
    }

    [Fact]
    public void Feed_title_comes_from_the_channel()
    {
        var item = "<item><title>E</title><enclosure url=\"https://example.org/1.mp3\"/></item>";
        Assert.Equal("Kanał", Assert.Single(Episode.Parse($"<rss><channel><title>Kanał</title>{item}</channel></rss>")).Feed);
        Assert.Equal("", Assert.Single(Episode.Parse($"<rss><channel>{item}</channel></rss>")).Feed);
    }

    static string[] Names(string folder) => Directory.GetFiles(folder).Select(Path.GetFileName).Order(StringComparer.Ordinal).ToArray();

    [Fact]
    public void Recording_is_split_by_song_title()
    {
        using var home = new TestHome();
        using var recorder = new RadioRecorder(home.File("rec"), "Radio: A/B", _ => { });
        recorder.Write(".mp3", [1, 2]);
        recorder.Title("First");
        recorder.Write(".mp3", [3]);
        recorder.Title("First");
        recorder.Write(".mp3", [4]);
        recorder.Title("Second?");
        recorder.Write(".mp3", [5]);
        recorder.Title("First");
        recorder.Write(".mp3", [6]);
        recorder.Dispose();
        recorder.Write(".mp3", [7]);
        Assert.Equal(home.File(@"rec\Radio_ A_B"), recorder.Folder);
        Assert.Equal(["First (2).mp3", "First.mp3", "Second_.mp3"], Names(recorder.Folder));
        Assert.Equal([1, 2, 3, 4], File.ReadAllBytes(Path.Combine(recorder.Folder, "First.mp3")));
        Assert.Equal([6], File.ReadAllBytes(Path.Combine(recorder.Folder, "First (2).mp3")));
    }

    [Fact]
    public void Container_recording_is_never_split()
    {
        using var home = new TestHome();
        using var recorder = new RadioRecorder(home.File("rec"), "R", _ => { });
        recorder.Write(".ogg", [1]);
        recorder.Title("A");
        recorder.Write(".ogg", [2]);
        recorder.Title("B");
        recorder.Write(".ogg", [3]);
        recorder.Dispose();
        Assert.Equal([1, 2, 3], File.ReadAllBytes(Assert.Single(Directory.GetFiles(recorder.Folder))));
    }

    [Fact]
    public void Recording_stops_at_its_size_limit()
    {
        using var home = new TestHome();
        Exception error = null;
        using var recorder = new RadioRecorder(home.File("rec"), "R", e => error = e, limit: 3);
        recorder.Write(".mp3", [1, 2]);
        recorder.Write(".mp3", [3, 4]);
        recorder.Write(".mp3", [5]);
        Assert.IsType<IOException>(error);
        Assert.Equal([1, 2], File.ReadAllBytes(Assert.Single(Directory.GetFiles(recorder.Folder))));
    }

    [Fact]
    public async Task Recording_contains_the_station_data_without_titles()
    {
        using var home = new TestHome();
        var music = File.ReadAllBytes("Sample/test.mp3");
        var body = new List<byte>();
        const int step = 8192;
        for (int i = 0; i < music.Length; i += step)
        {
            body.AddRange(music.Skip(i).Take(step));
            if (i + step < music.Length)
            {
                var meta = Encoding.UTF8.GetBytes("StreamTitle='Song';".PadRight(32, '\0'));
                body.Add(2);
                body.AddRange(meta);
            }
        }
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var serve = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            using var stream = client.GetStream();
            _ = await stream.ReadAsync(new byte[4096]);
            await stream.WriteAsync(Encoding.ASCII.GetBytes($"ICY 200 OK\r\nicy-metaint:{step}\r\nContent-Type: audio/mpeg\r\n\r\n"));
            await stream.WriteAsync(body.ToArray());
        });
        using var recorder = new RadioRecorder(home.File("rec"), "R", _ => { });
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        bool Recorded() => Directory.Exists(recorder.Folder) && Directory.GetFiles(recorder.Folder).Sum(x => new FileInfo(x).Length) >= Math.Min(music.Length, step * 3);
        var receive = RadioReceiver.Receive(new Station("R", "http://" + listener.LocalEndpoint + "/", false), (queue, ct) => Task.Run(async () =>
        {
            var drain = new byte[65536];
            while (!stop.IsCancellationRequested)
            {
                queue.Read(drain, 0, drain.Length);
                await Task.Delay(5);
            }
        }), (_, _) => { }, stop.Token, () => recorder);
        while (!Recorded() && !receive.IsCompleted)
            await Task.Delay(30);
        stop.Cancel();
        try { await receive; } catch (Exception) { }
        await serve.ContinueWith(_ => { });
        listener.Stop();
        recorder.Dispose();
        var file = Assert.Single(Directory.GetFiles(recorder.Folder));
        Assert.Equal("Song.mp3", Path.GetFileName(file));
        var data = File.ReadAllBytes(file);
        Assert.True(data.Length >= step * 2);
        Assert.Equal(music.Take(data.Length), data);
    }
}
