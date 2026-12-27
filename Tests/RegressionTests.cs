using System.IO;
using Fala;
using NAudio.Wave;
using Xunit;

namespace Tests;

public class RegressionTests
{
    internal static string Tone(string path, int rate, double seconds, float level = .4f)
    {
        using var writer = new WaveFileWriter(path, new WaveFormat(rate, 16, 2));
        for (int i = 0; i < rate * seconds; i++)
            for (int ch = 0; ch < 2; ch++)
                writer.WriteSample(level * (float)Math.Sin(i * 2 * Math.PI * 1000 / rate));
        return path;
    }

    [Theory, InlineData(44100), InlineData(48000), InlineData(96000)]
    public void Old_track_never_returns_after_crossfade(int rate)
    {
        using var home = new TestHome();
        var a = new Deck(new Track(Tone(home.File("a.wav"), rate, 5)));
        var b = new Deck(new Track(Tone(home.File("b.wav"), 44100, 5, 0)));
        using var engine = new Transition(a);
        engine.Prepare(b, 2);
        var output = new List<float>();
        var buffer = new float[10584];
        for (int n; (n = engine.Read(buffer, 0, buffer.Length)) > 0;)
            output.AddRange(buffer.Take(n));
        var peaks = output.Chunk(176).Select(x => x.Max(Math.Abs)).ToArray();
        float lowest = 1;
        foreach (var peak in peaks.Skip(peaks.Length / 4))
        {
            lowest = Math.Min(lowest, peak);
            Assert.True(peak - lowest < .02, $"tone returned at {peak}");
        }
        Assert.InRange(output.Count / 88200d, 7.8, 8.2);
    }

    [Fact]
    public void Relink_merges_history_with_an_indexed_file()
    {
        using var home = new TestHome();
        string old = home.Sample("old.mp3"), moved = home.File("moved.mp3");
        Catalog.Store([new Track(old).Read()]);
        Catalog.Update(old, favorite: true, played: true, seconds: 10);
        File.Move(old, moved);
        Catalog.Store([new Track(moved).Read()]);
        Catalog.Update(moved, played: true, seconds: 5);
        Catalog.Relink(old, moved);
        var entry = Assert.Single(Catalog.All());
        Assert.Equal((moved, true, 2L, 15d, false), (entry.Path, entry.Star, entry.Plays, entry.Seconds, entry.Missing));
    }

    [Theory]
    [InlineData(@"E:\", @"E:\1.mp3", true)]
    [InlineData(@"C:\Books\A", @"c:\books\a\1.mp3", true)]
    [InlineData(@"C:\Books\A", @"C:\Books\AB\1.mp3", false)]
    public void Book_folder_contains_its_files(string folder, string file, bool expected) =>
        Assert.Equal(expected, Preferences.Under(file, folder));

    [Fact]
    public void Settings_from_3_1_move_to_the_shelf()
    {
        var p = Preferences.Parse("""{"Books":true,"Speed":1.5,"LastBookFolder":"C:\\B","BookFiles":{"C:\\A":"C:\\A\\2.mp3"}}""");
        Assert.Equal(1.5, p.SpeedFor(@"C:\A\2.mp3"));
        Assert.True(p.IsBook(@"C:\B\1.mp3"));
        Assert.False(p.IsBook(@"C:\Music\1.mp3"));
    }

    [Fact]
    public void Moved_file_keeps_lists_bookmarks_and_position()
    {
        var p = new Preferences { Lists = { ["x"] = ["a", "old"] }, Marks = { ["OLD"] = [3] }, Positions = { ["old"] = 7 }, BookFiles = { ["f"] = "old" } };
        p.MovePath("old", "new");
        Assert.Equal(["a", "new"], p.Lists["x"]);
        Assert.Equal((3d, 7d, "new"), (p.Marks["new"][0], p.Positions["new"], p.BookFiles["f"]));
    }
}
