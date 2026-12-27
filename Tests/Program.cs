using Fala;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
class Program
{
    static void Check(bool ok, string name)
    {
        if (!ok)
            throw new Exception(name);
        Console.WriteLine(name + " OK");
    }
    [STAThread]
    static void Main()
    {
        Preferences.Home = Directory.CreateTempSubdirectory("FalaTest").FullName;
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
        var p = Library.Expand("Sample/test.m3u8").Single();
        Check(Library.Expand("Sample").Single() == p, "folder");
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
        using var file = new AudioFileReader(p);
        using var device = new WaveOutEvent();
        var audio = new Mixer(file) { Volume = 0 };
        device.Init(audio);
        device.Play();
        Thread.Sleep(400);
        Check(file.CurrentTime.TotalSeconds > 0, "audio output");
        device.Stop();
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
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
        var frame = new System.Windows.Threading.DispatcherFrame();
        win.Dispatcher.InvokeAsync(async () =>
        {
            try
            {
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
                foreach (var method in new[] { "Studio", "Browse", "EditTags", "Radio", "Visualize", "Mini", "Lists", "Books", "Podcasts", "Lyrics" })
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
                using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
                listener.Start();
                using var lifetime = new CancellationTokenSource();
                int stall = 0;
                int connections = 0;
                var serve = Task.Run(async () =>
                {
                    var bytes = File.ReadAllBytes(p);
                    while (!lifetime.IsCancellationRequested)
                    {
                        try
                        {
                            using var client = await listener.AcceptTcpClientAsync(lifetime.Token);
                            using var net = client.GetStream();
                            using var req = new StreamReader(net);
                            while (!string.IsNullOrEmpty(await req.ReadLineAsync(lifetime.Token)))
                            {
                            }
                            Interlocked.Increment(ref connections);
                            await net.WriteAsync(System.Text.Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: audio/mpeg\r\nConnection: close\r\n\r\n"));
                            // Each response expires after five seconds of decoded audio.
                            await net.WriteAsync(bytes);
                            if (Interlocked.Exchange(ref stall, 0) == 1)
                                await Task.Delay(10000, lifetime.Token);
                        }
                        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { break; }
                        catch (IOException) { }
                    }
                });
                const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                void KeyPress(int key) => typeof(MainWindow).GetMethod("Media", flags).Invoke(restored, new object[] { key });
                bool Live() => ((TextBlock)restored.FindName("Total")).Text == "LIVE" &&
                    (bool)typeof(MainWindow).GetProperty("Playing", flags).GetValue(restored);
                async Task<bool> WaitLive(int expected)
                {
                    for (int i = 0; i < 80; i++)
                    {
                        if (Volatile.Read(ref connections) >= expected && Live())
                            return true;
                        await Task.Delay(50);
                    }
                    return false;
                }
                try
                {
                    typeof(MainWindow).GetMethod("Tune", flags).Invoke(restored, new object[] { new Station("Local", "http://" + listener.LocalEndpoint + "/test.mp3", false) });
                    Check(await WaitLive(1), "HTTP radio");
                    KeyPress(179);
                    await Task.Delay(5500);
                    Check(!Live() && connections == 1, "radio stays paused");
                    KeyPress(179);
                    await Task.Delay(6500);
                    Console.WriteLine($"After resume: playing={Live()}, connections={connections}");
                    Check(await WaitLive(3), "live restart and recovery after EOF");
                    KeyPress(178);
                    var before = connections;
                    await Task.Delay(1200);
                    Check(!Live() && connections == before, "media stop cancels radio");
                    KeyPress(179);
                    Check(await WaitLive(before + 1), "media play after stop");
                    KeyPress(179);
                    KeyPress(179);
                    KeyPress(179);
                    await Task.Delay(1500);
                    Check(!Live(), "cancel while reconnecting");
                    KeyPress(179);
                    Check(await WaitLive(before + 2), "repeated Play/Pause");
                    KeyPress(178);
                    before = connections;
                    stall = 1;
                    KeyPress(179);
                    await Task.Delay(13000);
                    Check(await WaitLive(before + 2), "stalled HTTP reconnect");
                }
                finally
                {
                    lifetime.Cancel();
                    await serve.WaitAsync(TimeSpan.FromSeconds(5));
                    restored.Close();
                }
            }
            catch (Exception e) { Console.Error.WriteLine(e); Environment.ExitCode = 1; }
            finally { frame.Continue = false; }
        });
        System.Windows.Threading.Dispatcher.PushFrame(frame);
        if (win.IsVisible)
            win.Close();
        app.Shutdown();
        Check(Preferences.Load().Paths.Length == 2, "session");
    }
}
