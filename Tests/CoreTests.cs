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
public class CoreTests
{
    [Fact]
    public void Core()
    {
        using var home = new TestHome();
        Check(Track.Time(90061) == "25:01:01", "long time");
        var bad = Preferences.Parse("""{"Volume":12,"Gains":[2],"Profiles":{"bad":[1]},"English":true}""");
        Check(bad.Volume == 12 && bad.English && bad.Gains.Length == 10 && bad.Profiles.Count == 0, "independent settings");
        Check(Fala.Cue.Parse("[00:02.30][00:01.00]Test").First().Time == 1, "LRC");
        Check(Episode.Parse("""<rss><channel><item><title>A</title><enclosure url="https://example.org/a.mp3"/></item></channel></rss>""").Single().Title == "A", "RSS");
        var opml = Path.Combine(Preferences.Home, "podcasts.opml");
        File.WriteAllText(opml, """<opml version="2.0"><body><outline text="Kultura"><outline xmlUrl="https://EXAMPLE.org/one"/><outline text="Żółć &amp; jazz" xmlUrl="https://example.org/two?a=1&amp;b=2"/><outline xmlUrl="https://example.org/two?a=1&amp;b=2"/><outline xmlUrl="file:///C:/test.xml"/></outline></body></opml>""");
        var subs = new Preferences { Feeds = ["https://example.org/one"] };
        Check(Opml.Merge(subs, Opml.Read(opml)) == 1 && subs.Feeds.Count == 2, "nested OPML, duplicates, URL schemes");
        Check(Opml.Merge(subs, Opml.Read(opml)) == 0, "repeat import");
        Opml.Write(opml, subs.Feeds.Select(url => new Subscription(url, subs.FeedTitles.GetValueOrDefault(url) ?? url)));
        var exported = Opml.Read(opml);
        Check(exported.Count == 2 && exported[1] == new Subscription("https://example.org/two?a=1&b=2", "Żółć & jazz"), "OPML roundtrip");
        File.WriteAllText(opml, "<!DOCTYPE opml><opml><body/></opml>");
        try
        {
            Opml.Read(opml);
            Check(false, "unsafe OPML");
        }
        catch (System.Xml.XmlException) { Check(true, "OPML DTD rejected"); }
        File.WriteAllText(opml, "<opml><body><outline xmlUrl='https://example.org/new'/>");
        try
        {
            Opml.Merge(subs, Opml.Read(opml));
            Check(false, "incomplete OPML");
        }
        catch (System.Xml.XmlException) { Check(subs.Feeds.Count == 2, "invalid OPML leaves feeds intact"); }
        var oldStation = System.Text.Json.JsonSerializer.Deserialize<Station>("""{"Name":"Mine","Url":"https://radio.example/live","Star":true}""");
        Check(oldStation.Star && oldStation.BrowserId == null, "legacy favorites");
        var sample = """{"name":"Muzyka","stationuuid":"97b1aec1-dad3-4551-8cc5-07965bbcb93f","url":"https://radio.example/a.pls","url_resolved":"https://radio.example/live","countrycode":"PL","codec":"MP3","lastcheckok":1,"hls":0,"bitrate":128}""";
        var parsed = RadioBrowser.Parse("[" + sample + "," + sample + "]");
        Check(parsed.Stations.Single().Matches(oldStation) && parsed.Stations.Single().Bitrate == 128, "resolved URL + remove duplicates");
        foreach (var broken in new[] { sample.Replace("MP3", "AAC"), sample.Replace(":0", ":1"), sample.Replace("radio.example", "127.0.0.1"), sample.Replace("ok\":1", "ok\":0") })
            Check(RadioBrowser.Parse("[" + broken + "]").Stations.Count == 0, "skip incompatible");
        Check(RadioBrowser.Parse("[" + sample.Replace("MP3", "AAC") + "]", true).Stations.Count == 1, "AAC directory");
        var query = new RadioQuery("a & b", "PL", "rock/pop", 2);
        Check(query.Path.Contains("a%20%26%20b") && query.Path.Contains("offset=100") && query.Path.Contains("rock%2Fpop"), "encoded search");
        var p = Library.Expand("Sample/test.m3u8").Single();
        Check(Library.Expand("Sample").Single() == p, "folder");
        Check(!Network.Public(System.Net.IPAddress.Loopback) && !Network.Public(System.Net.IPAddress.Parse("192.168.3.2")), "public connections only");
        var t = new Track(p).Read();
        using (var fast = new Deck(t, 2))
        {
            var samples = new float[88200];
            fast.Read(samples, 0, samples.Length);
            Check(fast.CurrentTime.TotalSeconds is > 1.8 and < 2.3, "speed 2x");
        }
        Check(t.Title == "Próba" && t.Artist == "Fala" && t.Cover() != null, "tags");
        var temp = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".m3u8");
        Library.Save(temp, [t, t]);
        Check(Library.Expand(temp).Count() == 2, "save");
        File.Delete(temp);
        var fake = Path.Combine(Preferences.Home, "test.mp3");
        File.Copy(p, fake);
        try
        {
            Library.Save(fake, [t]);
            throw new Exception("overwrite");
        }
        catch (InvalidDataException) { }
        Check(File.ReadAllBytes(fake).SequenceEqual(File.ReadAllBytes(p)), "protected audio");
        var pls = Path.Combine(Preferences.Home, "test.pls");
        File.WriteAllLines(pls, [$"File2={p}", $"File1={fake}", $"FileExtra={fake}"]);
        Check(Library.Expand(pls).SequenceEqual(new[] { fake, p }), "PLS");
        Catalog.Store([t]);
        Catalog.Update(p, true, true, 6);
        Catalog.Store([t]);
        Check(Catalog.All().Single() is { Star: true, Plays: 1, Seconds: 6 }, "library + history");
        new Tags("Edited", "Test", "Disc", "Jazz", 2025, null).Write(fake, true);
        Check(new Track(fake).Read().Title == "Edited" && Directory.GetFiles(Preferences.Home, "*.bak").Length == 1, "tags + backup");
        using (var input = File.OpenRead(p))
        {
            using var cts = new CancellationTokenSource(3000);
            bool ready = false;
            using var icy = new RadioStream(input, 0, _ => { });
            icy.Decode(q => { ready = q.BufferedBytes > 0; cts.Cancel(); }, cts.Token);
            Check(ready, "radio decoder");
        }
        var meta = System.Text.Encoding.UTF8.GetBytes("StreamTitle='Próba';".PadRight(31, '\0'));
        string label = null;
        using (var stream = new RadioStream(new MemoryStream([1, 2, 2, .. meta, 3, 4]), 2, value => label = value))
        {
            var bytes = new byte[4];
            stream.ReadExactly(bytes);
            Check(label == "Próba" && bytes.SequenceEqual(new byte[] { 1, 2, 3, 4 }), "ICY title");
        }
        Check(!Signature.Valid(p), "reject unsigned file");
        var encrypted = new Preferences { Stations = [new Station("Private", "https://example.org/?secret", true)] };
        encrypted.Save();
        Check(!File.ReadAllText(Path.Combine(Preferences.Home, "settings.json")).Contains("secret") && Preferences.Load().Stations.Single().Star, "DPAPI radio");
        var archivePath = Path.Combine(Preferences.Home, "backup.fala");
        new Archive(1, System.Text.Json.JsonSerializer.Serialize(encrypted), Catalog.All()).Export(archivePath, "test-password");
        var archive = Archive.Read(archivePath, "test-password");
        Catalog.Restore(archive.Songs, Preferences.Parse(archive.Settings));
        Check(Catalog.All().Single().Star && Preferences.Load().Stations.Count == 1, "restore backup");
        try
        {
            Archive.Read(archivePath, "wrong");
            Check(false, "password");
        }
        catch (System.Security.Cryptography.CryptographicException) { Check(true, "bad password rejected"); }
        var cp = Path.Combine(Preferences.Home, "legacy.m3u");
        var named = Path.Combine(Preferences.Home, "Łąka.mp3");
        File.Copy(p, named);
        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
        File.WriteAllText(cp, "Łąka.mp3", System.Text.Encoding.GetEncoding(1250));
        Check(Library.Expand(cp).Single() == named, "Windows-1250");
        var many = Enumerable.Range(0, 10000).Select(_ => new Track(p)).ToArray();
        Library.Save(cp, many);
        Check(Library.Expand(cp).Count() == many.Length, "10000 playlist entries");
        new Preferences { Volume = 250, EqualizerEnabled = false, Crossfade = 25 }.Save();
        Check(Preferences.Load() is { Volume: 100, EqualizerEnabled: false, Crossfade: 15 }, "preference limits");
        new Preferences().Save();
        File.WriteAllText(Path.Combine(Preferences.Home, "settings.json"), "{");
        Check(Preferences.Load().Volume == 100, "recover settings backup");
        new Preferences().Save();
        var dir = Directory.CreateDirectory(Path.Combine(Preferences.Home, "scan")).FullName;
        var a1 = Path.Combine(dir, "1.mp3");
        var a2 = Path.Combine(dir, "2.mp3");
        File.Copy(p, a1);
        Catalog.Scan([dir]);
        Catalog.Update(a1, true, true);
        File.Move(a1, a2);
        Catalog.Scan([dir]);
        Check(Catalog.All().Single(x => x.Path == a2) is { Star: true, Plays: 1 }, "rename preserves history");
        var oldTime = File.GetLastWriteTimeUtc(a2);
        File.SetLastWriteTimeUtc(a2, oldTime.AddSeconds(3));
        bool conflict = false;
        try
        {
            new Tags("X", "", "", "", 0, null).Write(a2, false, oldTime);
        }
        catch (IOException) { conflict = true; }
        Check(conflict, "stale tag edit");
        var order = new PlayOrder();
        Track[] trio = [t, new(p), new(p)];
        Check(order.Next(trio, null, -1, false, false, false) == trio[2], "previous after stop");
        Check(order.Next(trio, trio[2], 1, false, true, true) == t, "repeat");
        Check(order.Next(many, many[0], 1, true, false, true) != many[0], "large shuffle");
        order.Clear();
        var second = order.Next(trio, t, 1, true, false, true);
        var third = order.Next(trio, second, 1, true, false, true);
        Check(order.Next(trio, t, 1, true, false, true) == third && third != null, "shuffle revisit");
        var source = new SignalGenerator(44100, 2) { Frequency = 1000, Gain = .1, Type = SignalGeneratorType.Sin };
        var mix = new Mixer(source) { Volume = 1 };
        var buf = new float[44100];
        mix.Set([0, 0, 0, 0, 0, 6, 0, 0, 0, 0]);
        mix.Read(buf, 0, buf.Length);
        Check(buf.Skip(5000).Max() is > .19f and < .21f, "EQ +6 dB");
        mix.Balance = 1;
        mix.Preamp = 40;
        mix.Read(buf, 0, buf.Length);
        Check(buf.Where((_, i) => i % 2 == 0).All(x => x == 0) && buf.Max() is <= .991f and > .95f, "limiter + balance");
        using (var engine = new Transition(new Deck(t)))
        {
            bool changed = false;
            engine.Changed += _ => changed = true;
            engine.Prepare(new Deck(new Track(p)), 2);
            int total = 0, n;
            while ((n = engine.Read(buf, 0, buf.Length)) > 0)
                total += n;
            Check(changed && total / 88200d is > 7.5 and < 8.5, "crossfade");
        }
    }

    [Fact, Trait("Category", "Live")]
    public void Live_radio()
    {
        using var home = new TestHome();
        bool live = Environment.GetEnvironmentVariable("FALA_LIVE") == "1";
        bool directory = live || Environment.GetEnvironmentVariable("FALA_DIRECTORY") == "1";
        if (directory)
        {
            var hits = RadioBrowser.Search(new("RMF", "PL", "", 0), default).GetAwaiter().GetResult();
            Check(hits.Stations.Any(x => x.Name.Contains("RMF", StringComparison.OrdinalIgnoreCase)), "Radio Browser PL live search");
        }
        if (live)
        {
            var results = RadioBrowser.Search(new("", "PL", "", 0), default).GetAwaiter().GetResult();
            using var client = new System.Net.Http.HttpClient();
            client.DefaultRequestHeaders.UserAgent.ParseAdd("Fala/2.1.1");
            client.DefaultRequestHeaders.TryAddWithoutValidation("Icy-MetaData", "1");
            bool played = false;
            foreach (var st in results.Stations.Take(5))
            {
                using var cancel = new CancellationTokenSource(6500);
                try
                {
                    using var response = client.GetAsync(st.Url, System.Net.Http.HttpCompletionOption.ResponseHeadersRead, cancel.Token).GetAwaiter().GetResult();
                    response.EnsureSuccessStatusCode();
                    int step = 0;
                    if (response.Headers.TryGetValues("icy-metaint", out var values))
                        int.TryParse(values.FirstOrDefault(), out step);
                    using var input = response.Content.ReadAsStream();
                    using var stop = cancel.Token.Register(input.Dispose);
                    using var radioStream = new RadioStream(input, step, _ => { });
                    radioStream.Decode(queue => { played = queue.BufferedBytes > 0; cancel.Cancel(); }, cancel.Token);
                }
                catch (Exception e) { Console.WriteLine(st.Name + " " + e.ToString()); }
                if (played)
                {
                    Console.WriteLine("Decoded " + st.Name);
                    break;
                }
            }
            Check(played, "live stream");
        }
    }

    [Fact, Trait("Category", "Formats")]
    public void Formats()
    {
        if (Environment.GetEnvironmentVariable("FALA_FORMATS") is string dirAudio)
        {
            foreach (var ext in new[] { "ogg", "opus", "aac", "m4a" })
            {
                using var deck = new Deck(new Track(Path.Combine(dirAudio, "test." + ext)).Read());
                deck.Seek(TimeSpan.FromSeconds(.4));
                var signal = new float[4096];
                Check(deck.Read(signal, 0, 4096) > 0 && signal.Any(x => Math.Abs(x) > .01), "decode " + ext);
            }
            foreach (var ext in new[] { "ts", "aac", "ogg", "opus" })
            {
                using var cancel = new CancellationTokenSource(7000);
                bool ok = false;
                try
                {
                    Fala.External.Decode(async (sink, ct) => { using var f = File.OpenRead(Path.Combine(dirAudio, "test." + ext)); await f.CopyToAsync(sink, ct); }, queue => { ok = queue.BufferedBytes > 0; cancel.Cancel(); }, cancel.Token).GetAwaiter().GetResult();
                }
                catch (IOException) when (ok) { }
                Check(ok, "radio decode " + ext);
            }
        }
    }
}
