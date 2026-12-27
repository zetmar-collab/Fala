using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Fala;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using Xunit;

namespace Tests;

public class FeatureTests
{
    [Theory, InlineData(.5), InlineData(1.25), InlineData(1.5), InlineData(3)]
    public void Tempo_keeps_pitch_and_level(double speed)
    {
        var tone = new SignalGenerator(44100, 2) { Frequency = 440, Gain = .5, Type = SignalGeneratorType.Sin }.Take(TimeSpan.FromSeconds(6));
        var tempo = new Tempo(tone, speed);
        var all = new List<float>();
        var buffer = new float[5000];
        for (int n; (n = tempo.Read(buffer, 0, buffer.Length)) > 0;)
            all.AddRange(buffer.Take(n));
        double seconds = all.Count / 88200d;
        Assert.InRange(seconds, 6 / speed - .06, 6 / speed + .06);
        var left = all.Where((_, i) => i % 2 == 0).Take((int)((seconds - .1) * 44100)).ToArray();
        int crossings = left.Zip(left.Skip(1)).Count(x => x.First < 0 && x.Second >= 0);
        Assert.InRange(crossings / (left.Length / 44100d), 435, 445);
        Assert.All(left.Chunk(441).SkipLast(1), x => Assert.InRange(x.Max(), .4f, .55f));
    }

    static void Picture(string path)
    {
        var encoder = new JpegBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(new WriteableBitmap(40, 30, 96, 96, PixelFormats.Bgr24, null)));
        using var file = File.Create(path);
        encoder.Save(file);
    }

    [Fact]
    public void Cover_comes_from_the_folder_when_tags_have_none()
    {
        using var home = new TestHome();
        var path = RegressionTests.Tone(home.File("a.wav"), 44100, .2);
        Assert.Null(new Track(path).Cover());
        Picture(home.File("Folder.jpg"));
        Assert.NotNull(new Track(path).Cover());
    }

    [Fact, Trait("Category", "Desktop")]
    public Task Repeated_track_loops_without_leaving_the_queue() => Desktop.Run(async () =>
    {
        using var home = new TestHome();
        new Preferences { Volume = 0, RepeatOne = true }.Save();
        var w = InterfaceTests.Open();
        string a = RegressionTests.Tone(home.File("a.wav"), 44100, .7), b = home.Sample("b.mp3");
        await w.Import([a, b]);
        var decks = new HashSet<Deck>();
        await InterfaceTests.Until(() =>
        {
            if (InterfaceTests.Get<Deck>(w, "reader") is { } deck)
                decks.Add(deck);
            return decks.Count >= 3;
        }, "three loops");
        Assert.All(decks, x => Assert.Equal(a, x.Song.Location));
        w.Close();
        Assert.True(Preferences.Load().RepeatOne);
    });

    [Fact, Trait("Category", "Desktop")]
    public Task Windows_media_panel_shows_the_track() => Desktop.Run(async () =>
    {
        using var home = new TestHome();
        var w = InterfaceTests.Open();
        var name = "Fala test " + Guid.NewGuid();
        using (var panel = new MediaPanel(new System.Windows.Interop.WindowInteropHelper(w).Handle, _ => { }, _ => { }))
        {
            panel.Show(name, "Artist", "Album", new Track("Sample/test.mp3").Cover());
            panel.State(MediaState.Playing);
            panel.Timeline(5, 60);
            var manager = await Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            for (int i = 0; i < 80; i++)
            {
                foreach (var session in manager.GetSessions())
                    try
                    {
                        var shown = await session.TryGetMediaPropertiesAsync();
                        if (shown.Title == name && shown.Artist == "Artist" && shown.Thumbnail != null)
                        {
                            w.Close();
                            return;
                        }
                    }
                    catch (System.Runtime.InteropServices.COMException) { }
                await Task.Delay(50);
            }
        }
        w.Close();
        Assert.Fail("not visible in Windows");
    });
}
