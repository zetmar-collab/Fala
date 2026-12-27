using System.IO;
using System.Net.Http;
using Fala;
using Xunit;

namespace Tests;

public class SafetyTests
{
    [Fact]
    public void Log_explains_the_error_without_private_tokens()
    {
        var text = Preferences.Describe(new HttpRequestException("https://user:pw@example.org/feed?token=secret failed", new IOException("inner")));
        Assert.Contains("https://example.org/feed failed", text);
        Assert.Contains("IOException: inner", text);
        Assert.DoesNotContain("secret", text);
        Assert.DoesNotContain("pw", text);
    }

    [Fact]
    public void Radio_history_is_encrypted()
    {
        using var home = new TestHome();
        new Preferences { Air = ["Station • Song"] }.Save();
        Assert.DoesNotContain("Song", File.ReadAllText(home.File("settings.json")));
        Assert.Equal(["Station • Song"], Preferences.Load().Air);
    }

    [Fact]
    public void Update_must_come_from_the_same_publisher()
    {
        var microsoft = Path.Combine(Path.GetDirectoryName(Environment.ProcessPath)!, "dotnet.exe");
        microsoft = File.Exists(microsoft) ? microsoft : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet", "dotnet.exe");
        Assert.True(Signature.Trusted(microsoft, microsoft));
        Assert.Contains("Microsoft", Signature.Publisher(microsoft));
        // Correctly signed, but by somebody else.
        var other = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        Assert.True(Signature.Valid(other));
        Assert.False(Signature.Trusted(other, microsoft));
        Assert.True(Signature.Trusted(other, "Sample/test.mp3"));
        Assert.Null(Signature.Publisher("Sample/test.mp3"));
        Assert.False(Signature.Trusted("Sample/test.mp3", microsoft));
    }

    [Fact]
    public async Task Folder_change_requests_a_scan()
    {
        using var home = new TestHome();
        Directory.CreateDirectory(home.File("music"));
        using var watch = new FolderWatch();
        watch.Set([home.File("music"), home.File("missing")]);
        Assert.False(watch.Complete);
        Assert.False(watch.Take());
        home.Sample(@"music\new\a.mp3");
        for (int i = 0; i < 100; i++)
        {
            await Task.Delay(20);
            if (watch.Take())
                return;
        }
        Assert.Fail("no notification");
    }

    [Fact]
    public void Cancelled_scan_leaves_the_library_untouched()
    {
        using var home = new TestHome();
        var path = home.Sample(@"music\a.mp3");
        Catalog.Scan([home.File("music")]);
        File.Delete(path);
        home.Sample(@"music\b.mp3");
        Catalog.Scan([home.File("music")], new CancellationToken(true));
        Assert.False(Assert.Single(Catalog.All()).Missing);
    }
}
