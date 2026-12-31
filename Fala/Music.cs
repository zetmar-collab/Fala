using System.IO;
using System.Text;
using System.Windows.Media.Imaging;


namespace Fala;

public sealed class Track(string path) : System.ComponentModel.INotifyPropertyChanged
{
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    public void Notify() => PropertyChanged?.Invoke(this, new(null));
    public void MarkFailed()
    {
        if (!Title.StartsWith("⚠ "))
            Title = "⚠ " + Title;
        PropertyChanged?.Invoke(this, new(nameof(Title)));
    }
    public string Location => path;
    internal void Relocate(string location)
    {
        path = location;
        Notify();
    }
    // Titles from podcast feeds, used when a downloaded file has no tags of its own.
    public static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (string Title, string Artist)> Names = new(StringComparer.OrdinalIgnoreCase);
    public bool Attempted
    {
        get; private set;
    }
    public bool Loaded
    {
        get; private set;
    }
    public string Title { get; private set; } = Path.GetFileNameWithoutExtension(path);
    public string Artist { get; private set; } = Path.GetExtension(path).TrimStart('.').ToUpperInvariant();
    public string Album { get; private set; } = "";
    public string Genre { get; private set; } = "";
    public string AlbumArtist { get; private set; } = ""; public uint Disc
    {
        get; private set;
    }
    public uint Number
    {
        get; private set;
    }
    public double? ReplayGain
    {
        get; private set;
    }
    public string Length { get; private set; } = "—";
    public static string Time(double s) => (s >= 3600 ? ((long)s / 3600) + ":" : "") + TimeSpan.FromSeconds(Math.Max(0, s)).ToString(s >= 3600 ? @"mm\:ss" : @"m\:ss");
    public Track Read()
    {
        Attempted = true;
        try
        {
            using var f = TagLib.File.Create(path);
            ReplayGain = double.IsFinite(f.Tag.ReplayGainTrackGain) ? f.Tag.ReplayGainTrackGain : null;
            Title = Path.GetFileNameWithoutExtension(path);
            Artist = Path.GetExtension(path).TrimStart('.').ToUpperInvariant();
            if (Names.TryGetValue(path, out var name))
                (Title, Artist) = name;
            if (!string.IsNullOrWhiteSpace(f.Tag.Title))
                Title = f.Tag.Title;
            if (!string.IsNullOrWhiteSpace(f.Tag.JoinedPerformers))
                Artist = f.Tag.JoinedPerformers;
            AlbumArtist = f.Tag.FirstAlbumArtist ?? Artist;
            Disc = f.Tag.Disc;
            Number = f.Tag.Track;
            Album = f.Tag.Album ?? "";
            Genre = f.Tag.JoinedGenres ?? "";
            Length = Time(f.Properties.Duration.TotalSeconds);
            Loaded = true;
        }
        catch (Exception ex) { if (!File.Exists(path)) MarkFailed(); else Preferences.Log(ex); }
        return this;
    }
    public static bool ValidSize(int w, int h) => w > 0 && h > 0 && w <= 12000 && h <= 12000 && (long)w * h <= 40000000;
    public BitmapImage? Cover()
    {
        try
        {
            using var f = TagLib.File.Create(path);
            var p = f.Tag.Pictures.OrderByDescending(x => x.Type == TagLib.PictureType.FrontCover).FirstOrDefault();
            if (p != null && Decode(p.Data.Data) is { } image)
                return image;
        }
        catch (Exception ex) { Preferences.Log(ex); }
        try
        {
            return FolderCover();
        }
        catch (Exception ex) { Preferences.Log(ex); return null; }
    }
    BitmapImage? FolderCover()
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(path));
        foreach (var name in new[] { "cover", "folder", "front", "album" })
            foreach (var ext in new[] { ".jpg", ".jpeg", ".png" })
                if (new FileInfo(Path.Combine(folder!, name + ext)) is { Exists: true, Length: < 24000000 } file && !Library.OnlineOnly(file))
                    return Decode(File.ReadAllBytes(file.FullName));
        return null;
    }
    internal static BitmapImage? Decode(byte[] data)
    {
        if (data.Length > 24000000)
            return null;
        using var stream = new MemoryStream(data);
        var frame = BitmapFrame.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
        if (!ValidSize(frame.PixelWidth, frame.PixelHeight))
            return null;
        stream.Position = 0;
        var img = new BitmapImage();
        img.BeginInit();
        img.CacheOption = BitmapCacheOption.OnLoad;
        img.StreamSource = stream;
        if (frame.PixelWidth >= frame.PixelHeight)
            img.DecodePixelWidth = 600;
        else
            img.DecodePixelHeight = 600;
        img.EndInit();
        img.Freeze();
        return img;
    }
}

static class PlainText
{
    static readonly Encoding strict = new UTF8Encoding(false, true);
    // Older Polish stations and lyric files use Windows-1250.
    public static string Decode(byte[] data)
    {
        try
        {
            using var reader = new StreamReader(new MemoryStream(data), strict, true);
            return reader.ReadToEnd();
        }
        catch (DecoderFallbackException) { return CodePagesEncodingProvider.Instance.GetEncoding(1250)!.GetString(data); }
    }
}

public static class Library
{
    public static readonly string[] Audio = [".mp3", ".wav", ".flac", ".m4a", ".aac", ".wma", ".aif", ".aiff", ".ogg", ".opus", ".ape", ".alac", ".m4b", ".oga"];
    public static readonly string[] Lists = [".m3u", ".m3u8", ".pls"];
    static bool IsAudio(ReadOnlySpan<char> p)
    {
        var ext = Path.GetExtension(p);
        foreach (var known in Audio)
            if (ext.Equals(known, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }
    public static readonly IComparer<string> Natural = Comparer<string>.Create((a, b) => System.Globalization.CultureInfo.CurrentCulture.CompareInfo.Compare(
        a, b, System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.NumericOrdering));
    // Reading such a file would make OneDrive download it.
    internal static bool OnlineOnly(FileInfo f) => ((int)f.Attributes & (0x400000 | (int)FileAttributes.Offline)) != 0;
    // OneDrive marks its files as reparse points too, so skip only real links.
    static bool Link(ref System.IO.Enumeration.FileSystemEntry e) => e.Attributes.HasFlag(FileAttributes.ReparsePoint) && e.ToFileSystemInfo().LinkTarget != null;
    static IEnumerable<string> Files(string folder) => new System.IO.Enumeration.FileSystemEnumerable<string>(folder, (ref System.IO.Enumeration.FileSystemEntry e) => e.ToFullPath(),
        new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.System | FileAttributes.Hidden })
    {
        ShouldIncludePredicate = (ref System.IO.Enumeration.FileSystemEntry e) => !e.IsDirectory && IsAudio(e.FileName) && !Link(ref e),
        ShouldRecursePredicate = (ref System.IO.Enumeration.FileSystemEntry e) => !Link(ref e)
    };
    static string? Server(string path) => path.StartsWith(@"\\") ? path[2..].Split('\\')[0] : null;
    public static IEnumerable<string> ExpandDeferred(string input, Action? missed = null, Func<string, bool>? trusted = null)
    {
        foreach (var path in Expand(input, missed, trusted: trusted))
            yield return path;
    }
    public static IEnumerable<string> Expand(string input, Action? missed = null, bool sorted = true, Func<string, bool>? trusted = null)
    {
        var path = Path.GetFullPath(input);
        if (Directory.Exists(path))
        {
            var files = Files(path);
            return sorted ? files.Order(StringComparer.CurrentCultureIgnoreCase) : files;
        }
        if (IsAudio(path))
            return File.Exists(path) ? [path] : [];
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (!Lists.Contains(ext))
            return [];
        if (new FileInfo(path).Length > 16 * 1024 * 1024)
            throw new InvalidDataException("Playlist > 16 MiB");
        // Opening a network path sends Windows credentials, so a playlist needs consent for each foreign server.
        var home = Server(path);
        // Accept only X:\ and \\server\ forms; device paths such as \??\UNC\ could reach a server without asking.
        bool Allowed(string file) => file.Length > 2 && char.IsAsciiLetter(file[0]) && file[1] == ':' && file[2] == '\\' ||
            Server(file) is string host && host is not ("" or "?" or ".") &&
            (host.Equals(home, StringComparison.OrdinalIgnoreCase) || trusted?.Invoke(host) == true);
        List<string> Parse(Encoding encoding)
        {
            var rawLines = File.ReadLines(path, encoding);
            if (ext == ".pls")
            {
                var entries = new SortedDictionary<int, string>();
                foreach (var l in rawLines)
                {
                    var kv = l.Trim().Split('=', 2);
                    if (kv.Length == 2 && kv[0].StartsWith("File", StringComparison.OrdinalIgnoreCase) && int.TryParse(kv[0].AsSpan(4), out int num) && num > 0)
                        entries[num] = kv[1];
                }
                rawLines = entries.Values;
            }
            var result = new List<string>();
            foreach (var raw in rawLines)
            {
                var line = raw.Trim();
                if (line.StartsWith('#') || line == "")
                    continue;

                line = line.Trim('"');
                if (Uri.TryCreate(line, UriKind.Absolute, out var uri))
                {
                    if (!uri.IsFile)
                    {
                        missed?.Invoke();
                        continue;
                    }
                    line = uri.LocalPath;
                }
                try
                {
                    var file = Path.GetFullPath(line, Path.GetDirectoryName(path)!);
                    if (IsAudio(file) && Allowed(file) && File.Exists(file))
                        result.Add(file);
                    else
                        missed?.Invoke();
                }
                catch (ArgumentException) { missed?.Invoke(); }
            }
            return result;
        }
        try
        {
            return Parse(new UTF8Encoding(false, true));
        }
        catch (DecoderFallbackException) { Encoding.RegisterProvider(CodePagesEncodingProvider.Instance); return Parse(Encoding.GetEncoding(1250)); }
    }
    public static void Save(string file, IEnumerable<Track> tracks)
    {
        var full = Path.GetFullPath(file);
        if (Path.GetExtension(full).ToLowerInvariant() is not (".m3u8" or ".m3u") || full.AsSpan(2).Contains(':'))
            throw new InvalidDataException("M3U / M3U8");
        var paths = tracks.Select(t => Path.GetFullPath(t.Location)).ToArray();
        if (paths.Contains(full, StringComparer.OrdinalIgnoreCase))
            throw new InvalidDataException("Audio");
        var tmp = full + "." + Guid.NewGuid() + ".tmp";
        try
        {
            File.WriteAllLines(tmp, new[] { "#EXTM3U" }.Concat(paths), new UTF8Encoding(false));
            File.Move(tmp, full, true);
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }
}
