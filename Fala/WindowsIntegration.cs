using Microsoft.Win32;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.IO;
using System.Text.Json;

namespace Fala;

// One audiobook on the shelf: a folder with its own tempo and progress.
public class BookInfo
{
    public string Folder { get; set; } = "";
    public double Speed { get; set; } = 1;
    public int Chapter
    {
        get; set;
    }
    public int Chapters
    {
        get; set;
    }
    public bool Finished
    {
        get; set;
    }
    public DateTime Opened
    {
        get; set;
    }
}

public partial class Preferences
{
    public static string Home { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Fala");
    static string FileName => Path.Combine(Home, "settings.json");
    public bool EqualizerEnabled { get; set; } = true;
    // Addresses can carry private tokens, so only the part before the query is kept.
    internal static string Describe(Exception e)
    {
        var text = new StringBuilder($"{DateTime.Now:s}");
        for (var x = e; x != null; x = x.InnerException)
            text.Append($" {x.GetType().Name}: {x.Message.ReplaceLineEndings(" ")}");
        foreach (var line in (e.StackTrace ?? "").Split('\n').Where(x => x.Contains("Fala.")).Take(4))
            text.Append("\n    ").Append(line.Trim());
        return System.Text.RegularExpressions.Regex.Replace(text.ToString(), @"(https?://)(?:[^\s/@]*@)?([^\s?#'""]+)[^\s'""]*", "$1$2") + "\n";
    }
    public static void Log(Exception e)
    {
        try
        {
            Directory.CreateDirectory(Home);
            var path = Path.Combine(Home, "errors.log");
            if (new FileInfo(path) is { Exists: true, Length: > 1000000 })
                File.Move(path, path + ".old", true);
            File.AppendAllText(path, Describe(e));
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
    public List<Station> Recent { get; set; } = []; public List<string> Air { get; set; } = []; public List<Station> Stations { get; set; } = [];
    public List<string> Folders { get; set; } = [];
    public string[] Paths { get; set; } = [];
    public int Index { get; set; } = -1;
    public double Position
    {
        get; set;
    }
    public bool Shuffle
    {
        get; set;
    }
    public bool Repeat
    {
        get; set;
    }
    public bool RepeatOne
    {
        get; set;
    }
    public bool Restore { get; set; } = true;
    public bool WasPlaying
    {
        get; set;
    }
    public bool AutoResume
    {
        get; set;
    }
    public bool Tray
    {
        get; set;
    }
    public bool Pin { get; set; } = true;
    public bool Fade { get; set; } = true;
    public int Crossfade
    {
        get; set;
    }
    public bool Continuous { get; set; } = true;
    public bool Compensate { get; set; } = true;
    public bool Limiter { get; set; } = true;
    public int Balance
    {
        get; set;
    }
    public int Preamp
    {
        get; set;
    }
    public Dictionary<string, float[]> Profiles { get; set; } = new();
    public bool Updates
    {
        get; set;
    }
    public bool English
    {
        get; set;
    }
    public bool Light
    {
        get; set;
    }
    public Dictionary<string, string[]> Lists { get; set; } = [];
    public Dictionary<string, Rule> Rules { get; set; } = [];
    public Dictionary<string, List<double>> Marks { get; set; } = [];
    public string LastBookFolder { get; set; } = "";
    public Dictionary<string, string> BookFiles { get; set; } = [];
    public List<BookInfo> Shelf { get; set; } = [];
    public HashSet<string> BookItems { get; set; } = [];
    public static string PodcastFolder => Path.Combine(Home, "Podcasts");
    public static bool Under(string path, string folder) => folder.Length > 0 &&
        path.StartsWith(Path.EndsInDirectorySeparator(folder) ? folder : folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    // Audiobook mode belongs to a file, so music keeps its normal tempo after a book or a podcast.
    public BookInfo? BookOf(string path) => Shelf.Where(x => Under(path, x.Folder)).MaxBy(x => x.Folder.Length);
    public bool IsBook(string path) => BookItems.Contains(path) || BookOf(path) != null || Under(path, PodcastFolder);
    public double SpeedFor(string path) => BookOf(path)?.Speed ?? (IsBook(path) ? Speed : 1);
    public EpisodeInfo Remember(Episode episode, string feed)
    {
        if (!Episodes.TryGetValue(episode.Url, out var info))
            Episodes[episode.Url] = info = new();
        (info.Title, info.Feed, info.Published) = (episode.Title, feed, episode.Published);
        Track.Names[EpisodeInfo.PathFor(episode.Url)] = (episode.Title, feed);
        return info;
    }
    static bool SamePath(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    public EpisodeState StateOf(string url) => Episodes.GetValueOrDefault(url)?.Finished == true ? EpisodeState.Finished :
        Positions.GetValueOrDefault(EpisodeInfo.PathFor(url)) > 0 ? EpisodeState.Started : EpisodeState.New;
    public void MarkEpisode(Episode episode, string feed, bool finished)
    {
        var info = Remember(episode, feed);
        info.Finished = finished;
        info.FinishedAt = finished ? DateTime.UtcNow : null;
        Positions.Remove(EpisodeInfo.PathFor(episode.Url));
        PositionDates.Remove(EpisodeInfo.PathFor(episode.Url));
    }
    public void FinishEpisode(string path)
    {
        foreach (var (url, info) in Episodes)
            if (SamePath(EpisodeInfo.PathFor(url), path))
            {
                info.Finished = true;
                info.FinishedAt = DateTime.UtcNow;
            }
    }
    public void RemoveBook(BookInfo book)
    {
        var owned = Positions.Keys.Where(path => BookOf(path) == book).ToArray();
        Shelf.Remove(book);
        BookFiles.Remove(book.Folder);
        if (SamePath(LastBookFolder ?? "", book.Folder))
            LastBookFolder = "";
        foreach (var path in owned)
        {
            Positions.Remove(path);
            PositionDates.Remove(path);
        }
    }
    public static string Recordings { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), "Fala");
    public void MovePath(string old, string path)
    {
        bool Same(string? x) => string.Equals(x, old, StringComparison.OrdinalIgnoreCase);
        Paths = Paths.Select(x => Same(x) ? path : x).ToArray();
        foreach (var key in Lists.Keys.ToArray())
            Lists[key] = Lists[key].Select(x => Same(x) ? path : x).ToArray();
        foreach (var key in BookFiles.Where(x => Same(x.Value)).Select(x => x.Key).ToArray())
            BookFiles[key] = path;
        void Rename<T>(Dictionary<string, T> map)
        {
            if (map.Keys.FirstOrDefault(Same) is string key && map.Remove(key, out var value))
                map.TryAdd(path, value);
        }
        Rename(Marks);
        Rename(Positions);
        Rename(PositionDates);
        Rename(Ratings);
        if (BookItems.Remove(old))
            BookItems.Add(path);
    }
    // Network servers that playlists may open.
    public HashSet<string> Servers { get; set; } = [];
    public Dictionary<string, EpisodeInfo> Episodes { get; set; } = [];
    public Dictionary<string, string> FeedTitles { get; set; } = [];
    public List<string> Feeds { get; set; } = [];
    public Dictionary<string, double> Positions { get; set; } = []; public string Device { get; set; } = ""; public int Target
    {
        get; set;
    }
    public bool Books
    {
        get; set;
    }
    public double Speed { get; set; } = 1; public int Volume { get; set; } = 70;
    public float[] Gains { get; set; } = new float[10];

    static bool Valid(float[]? g) => g is { Length: 10 } && g.All(x => Math.Abs(x) <= 12);
    static bool recovered;
    public static Preferences Parse(string json) => Parse(json, null);
    static Preferences Parse(string json, Preferences? fallback)
    {
        var node = JsonNode.Parse(json) as JsonObject ?? throw new JsonException();
        foreach (var name in PrivateFields)
            if (node[name] is JsonValue value && value.TryGetValue<string>(out var encrypted) && encrypted.StartsWith("dpapi:"))
            {
                try
                {
                    node[name] = JsonNode.Parse(ProtectedData.Unprotect(Convert.FromBase64String(encrypted[6..]), null, DataProtectionScope.CurrentUser));
                }
                catch (Exception e)
                {
                    Log(e);
                    recovered = true;
                    if (fallback == null)
                        node.Remove(name);
                    else
                        node[name] = JsonSerializer.SerializeToNode(typeof(Preferences).GetProperty(name)!.GetValue(fallback));
                }
            }
        using var doc = JsonDocument.Parse(node.ToJsonString());
        if (doc.RootElement.ValueKind != JsonValueKind.Object)
            throw new JsonException();
        var p = new Preferences();
        foreach (var prop in typeof(Preferences).GetProperties(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public))
        {
            if (!doc.RootElement.TryGetProperty(prop.Name, out var v))
                continue;
            try
            {
                if (v.Deserialize(prop.PropertyType) is object item)
                    prop.SetValue(p, item);
            }
            catch (JsonException ex) { Log(ex); }
        }
        if (!Valid(p.Gains))
            p.Gains = new float[10];
        p.Profiles = p.Profiles.Where(x => Valid(x.Value)).ToDictionary();
        p.Recent.RemoveAll(x => x?.Name == null || string.IsNullOrEmpty(x.Url));
        p.Stations.RemoveAll(x => x?.Name == null || string.IsNullOrEmpty(x.Url));
        p.Feeds.RemoveAll(string.IsNullOrWhiteSpace);
        p.Folders.RemoveAll(string.IsNullOrWhiteSpace);
        p.Lists = p.Lists.Where(x => x.Value != null).ToDictionary(x => x.Key, x => x.Value.Where(v => !string.IsNullOrWhiteSpace(v)).ToArray());
        p.Rules = p.Rules.Where(x => x.Value != null).ToDictionary();
        p.Marks = p.Marks.Where(x => x.Value != null).ToDictionary();
        p.Speed = Math.Clamp(p.Speed, .5, 3);
        p.BookItems = p.BookItems.Where(x => !string.IsNullOrWhiteSpace(x)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var (url, item) in p.Episodes.ToArray())
            if (item == null)
                p.Episodes.Remove(url);
            else
                Track.Names[EpisodeInfo.PathFor(url)] = (item.Title, item.Feed);
        p.Shelf.RemoveAll(x => string.IsNullOrWhiteSpace(x?.Folder));
        foreach (var book in p.Shelf)
            book.Speed = Math.Clamp(book.Speed, .5, 3);
        // Settings from 3.1 kept one tempo and no shelf.
        foreach (var folder in p.BookFiles.Keys.Append(p.LastBookFolder ?? "").Where(x => x.Length > 0).ToArray())
            if (!p.Shelf.Any(x => x.Folder.Equals(folder, StringComparison.OrdinalIgnoreCase)))
                p.Shelf.Add(new()
                {
                    Folder = folder,
                    Speed = p.Speed
                });
        if (p.Target is < -30 or > -10)
            p.Target = 0;
        p.Position = Math.Clamp(p.Position, 0, 1e8);
        p.Crossfade = Math.Clamp(p.Crossfade, 0, 15);
        p.Volume = Math.Clamp(p.Volume, 0, 100);
        p.Preamp = Math.Clamp(p.Preamp, -12, 12);
        p.Balance = Math.Clamp(p.Balance, -100, 100);
        return p;
    }
    public static Preferences Load()
    {
        recovered = false;
        Preferences? fallback = null;
        try
        {
            if (File.Exists(FileName + ".bak"))
                fallback = Parse(File.ReadAllText(FileName + ".bak"));
        }
        catch (Exception e) { Log(e); }
        recovered = false;
        try
        {
            if (File.Exists(FileName))
                return Parse(File.ReadAllText(FileName), fallback);
        }
        catch (Exception e) { Log(e); recovered = true; }
        return fallback ?? new();
    }
    static readonly string[] PrivateFields = ["Stations", "Recent", "Feeds", "FeedTitles", "Episodes", "Air", "AutoBackupPassword"];
    string saved = "";
    public bool SaveIfChanged()
    {
        if (JsonSerializer.Serialize(this) == saved)
            return false;
        Save();
        return true;
    }
    internal void SaveWithCommit(Action commit)
    {
        var previous = File.Exists(FileName) ? File.ReadAllBytes(FileName) : null;
        Save();
        try
        {
            commit();
        }
        catch
        {
            if (previous == null)
                File.Delete(FileName);
            else
            {
                var rollback = FileName + ".rollback-" + Guid.NewGuid();
                File.WriteAllBytes(rollback, previous);
                File.Move(rollback, FileName, true);
            }
            throw;
        }
    }

    public void Save()
    {
        Directory.CreateDirectory(Home);
        var tmp = FileName + Guid.NewGuid();
        try
        {
            var data = JsonSerializer.SerializeToNode(this)!.AsObject();
            foreach (var name in PrivateFields)
                data[name] = "dpapi:" + Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(data[name]!.ToJsonString()), null, DataProtectionScope.CurrentUser));
            File.WriteAllText(tmp, data.ToJsonString());
            if (File.Exists(FileName))
                File.Replace(tmp, FileName, recovered ? FileName + ".damaged" : FileName + ".bak");
            else
                File.Move(tmp, FileName);
            recovered = false;
            saved = JsonSerializer.Serialize(this);
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }
}

public static class Integration
{
    const string ProgId = "Fala.Audio.1", Caps = @"Software\Fala\Capabilities";
    [DllImport("shell32.dll")] static extern void SHChangeNotify(int id, uint flags, nint a, nint b);
    public static bool Registered()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\RegisteredApplications");
        return key?.GetValue("Fala") as string == Caps;
    }
    public static void Register(bool enable)
    {
        using var apps = Registry.CurrentUser.CreateSubKey(@"Software\RegisteredApplications");
        var root = Registry.CurrentUser;
        string prog = @"Software\Classes\" + ProgId;
        if (!enable)
        {
            apps.DeleteValue("Fala", false);
            root.DeleteSubKeyTree(Caps, false);
            root.DeleteSubKeyTree(prog, false);
        }
        else
        {
            string exe = "\"" + Environment.ProcessPath + "\"";
            using var k = root.CreateSubKey(prog);
            k.SetValue("", "Fala");
            using (var icon = k.CreateSubKey("DefaultIcon"))
                icon.SetValue("", exe + ",0");
            using (var cmd = k.CreateSubKey(@"shell\open\command"))
                cmd.SetValue("", exe + " \"%1\"");
            using var cap = root.CreateSubKey(Caps);
            cap.SetValue("ApplicationName", "Fala");
            cap.SetValue("ApplicationDescription", "Fala • Odtwarzacz muzyczny / Music player");
            using var assoc = cap.CreateSubKey("FileAssociations");
            foreach (string ext in Library.Audio.Concat(Library.Lists))
                assoc.SetValue(ext, ProgId);
            apps.SetValue("Fala", Caps);
        }
        SHChangeNotify(0x08000000, 0, 0, 0);
    }
    [DllImport("user32.dll")] static extern bool RegisterHotKey(nint handle, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(nint handle, int id);
    public static int[] Missing { get; private set; } = [];
    public static Action Bind(nint handle, Action<int> onKey)
    {
        var source = HwndSource.FromHwnd(handle);
        nint Hook(nint h, int msg, nint id, nint param, ref bool handled)
        {
            if (msg == 0x312 && id >= 176 && id <= 179)
            {
                handled = true;
                onKey((int)id);
            }
            return 0;
        }
        source.AddHook(Hook);
        var bound = Enumerable.Range(176, 4).Where(i => RegisterHotKey(handle, i, 0x4000, (uint)i)).ToArray();
        Missing = Enumerable.Range(176, 4).Except(bound).ToArray();
        return () => { foreach (var key in bound) UnregisterHotKey(handle, key); source.RemoveHook(Hook); };
    }
}
