using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using Fala;
using Xunit;

namespace Tests;

public class InputTests
{
    static readonly Encoding polish = CodePagesEncodingProvider.Instance.GetEncoding(1250);

    // Answers one connection with raw bytes.
    static string Serve(byte[] reply)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        _ = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            using var stream = client.GetStream();
            _ = await stream.ReadAsync(new byte[4096]);
            await stream.WriteAsync(reply);
            client.Client.Shutdown(SocketShutdown.Send);
            _ = await stream.ReadAsync(new byte[1]);
            listener.Stop();
        });
        return "http://" + listener.LocalEndpoint + "/";
    }

    [Theory, InlineData("ICY 200 OK"), InlineData("HTTP/1.1 200 OK")]
    public async Task Old_and_new_radio_servers_answer(string status)
    {
        using var reply = await Network.Direct.GetAsync(Serve(Encoding.ASCII.GetBytes(status + "\r\nicy-metaint:16\r\nContent-Type: audio/mpeg\r\n\r\nmusic")), HttpCompletionOption.ResponseHeadersRead);
        Assert.Equal(HttpStatusCode.OK, reply.StatusCode);
        Assert.Equal("16", reply.Headers.GetValues("icy-metaint").Single());
        Assert.Equal("music", await reply.Content.ReadAsStringAsync());
    }

    [Fact]
    public void Radio_title_in_windows_1250()
    {
        var meta = polish.GetBytes("StreamTitle='Żółć';".PadRight(32, '\0'));
        string title = null;
        using var radio = new RadioStream(new MemoryStream([1, 2, 2, .. meta, 3, 4]), 2, x => title = x);
        radio.ReadExactly(new byte[4]);
        Assert.Equal("Żółć", title);
    }

    [Fact]
    public void Lyrics_in_windows_1250()
    {
        using var home = new TestHome();
        File.WriteAllBytes(home.File("a.lrc"), polish.GetBytes("[00:01.00]Źdźbło"));
        Assert.Equal("Źdźbło", Cue.Load(home.File("a.mp3")).Single().Text);
    }

    [Fact]
    public async Task Large_feed_is_read()
    {
        var body = "<rss><channel><item><title>A</title><description>" + new string('x', 5_000_000) + "</description><pubDate>Mon, 14 Dec 2026 10:00:00 EST</pubDate><enclosure url=\"https://example.org/a.mp3\"/></item></channel></rss>";
        var episode = Assert.Single(await Episode.Fetch(Network.Direct, Serve(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Length: {body.Length}\r\n\r\n{body}")), default));
        Assert.Equal(("A", new DateTime(2026, 12, 14, 15, 0, 0)), (episode.Title, episode.Published));
    }

    [Fact]
    public void Untagged_episode_shows_its_feed_title()
    {
        using var home = new TestHome();
        var prefs = new Preferences();
        prefs.Remember(new("Odcinek 1", "https://example.org/1.mp3"), "Kanał");
        var path = EpisodeInfo.PathFor("https://example.org/1.mp3");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var bytes = File.ReadAllBytes("Sample/test.mp3");
        File.WriteAllBytes(path, bytes);
        using (var file = TagLib.File.Create(path))
        {
            file.RemoveTags(TagLib.TagTypes.AllTags);
            file.Save();
        }
        var track = new Track(path).Read();
        Assert.Equal(("Odcinek 1", "Kanał"), (track.Title, track.Artist));
        Assert.True(prefs.IsBook(path));
    }

    [Fact]
    public void Network_playlist_needs_consent()
    {
        using var home = new TestHome();
        var remote = @"\\localhost\" + home.Sample("a.mp3").Replace(':', '$');
        if (!File.Exists(remote))
            return; // Administrative shares are switched off on this computer.
        var list = home.File("net.m3u8");
        Library.Save(list, [new Track(remote)]);
        int missed = 0;
        Assert.Empty(Library.Expand(list, () => missed++));
        Assert.Equal(1, missed);
        Assert.Equal([remote], Library.Expand(list, trusted: host => host == "localhost"));
        Assert.Equal([remote], Library.Expand(@"\\localhost\" + list.Replace(':', '$')));
    }

    [Theory, InlineData(@"\\?\"), InlineData(@"\\.\"), InlineData(@"\??\")]
    public void Playlist_cannot_use_device_paths(string prefix)
    {
        using var home = new TestHome();
        var file = home.Sample("a.mp3");
        var list = home.File("device.m3u8");
        File.WriteAllLines(list, [prefix + file, prefix + @"UNC\localhost\" + file.Replace(':', '$')]);
        var asked = new List<string>();
        Assert.Empty(Library.Expand(list, trusted: host => { asked.Add(host); return true; }));
        Assert.Empty(asked);
    }

    [Fact]
    public void Unread_track_never_replaces_known_tags()
    {
        using var home = new TestHome();
        var path = home.Sample("a.mp3");
        Catalog.Store([new Track(path)]);
        Assert.Equal(("Próba", "Fala"), (Catalog.All()[0].Title, Catalog.All()[0].Artist));
        using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Catalog.Store([new Track(path)]);
        Assert.Equal("Próba", Catalog.All()[0].Title);
    }

    [Fact]
    public void Online_only_file_is_listed_without_reading_it()
    {
        using var home = new TestHome();
        var path = home.Sample(@"cloud\song.mp3");
        File.SetAttributes(path, FileAttributes.Offline);
        Catalog.Scan([home.File("cloud")]);
        Assert.Equal("song", Catalog.All().Single().Title);
        File.SetAttributes(path, FileAttributes.Normal);
        Catalog.Scan([home.File("cloud")]);
        Assert.Equal("Próba", Catalog.All().Single().Title);
    }

    [Fact]
    public void Folder_links_are_not_followed()
    {
        using var home = new TestHome();
        home.Sample(@"music\a.mp3");
        var link = home.File(@"music\loop");
        using (var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{home.File("music")}\"") { CreateNoWindow = true }))
            p!.WaitForExit();
        Assert.True(Directory.Exists(link));
        Assert.Single(Library.Expand(home.File("music")));
        Directory.Delete(link);
    }

    [Theory, InlineData("1", false), InlineData("abba", true), InlineData("queen rock", false), InlineData("ABBA pop", true), InlineData("", true)]
    public void Library_search_uses_tags_only(string query, bool expected) =>
        Assert.Equal(expected, new Entry("p", "Waterloo", "ABBA", "Album", "Pop", true, 1, 0, 0).Matches(query));

    [Fact]
    public void Song_counts_after_thirty_seconds_of_listening()
    {
        var clock = new Listening();
        var now = new DateTime(2026, 1, 1);
        void Play(double seconds)
        {
            for (double i = 0; i < seconds; i += .5)
                clock.Tick(true, now = now.AddSeconds(.5));
        }
        clock.Tick(true, now);
        Play(29);
        Assert.False(clock.Reached(200));
        clock.Tick(true, now = now.AddHours(8)); // sleep
        Assert.False(clock.Reached(200));
        Play(1);
        Assert.True(clock.Reached(200));
        Assert.False(clock.Reached(200));
        Assert.Equal(30, clock.Take(), 1);
    }
}
