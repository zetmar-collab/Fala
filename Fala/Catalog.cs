using Microsoft.Data.Sqlite;
using System.IO;
namespace Fala;

public record Entry(string Path, string Title, string Artist, string Album, string Genre, bool Star, long Plays, long Last, double Seconds, string AlbumArtist = "", int Disc = 0, int Number = 0, bool Missing = false, Rating? Rating = null)
{
    public override string ToString() => $"{(Missing ? "⚠ " : "")}{(Star ? "♥  " : "")}{Artist}   •   {Title}    /    {Album}    {Genre}    ×{Plays}" +
        (Rating is { } rating ? (rating.Stars > 0 ? $"   ★{rating.Stars}" : "") + (rating.Labels.Length > 0 ? "   " + string.Join(", ", rating.Labels) : "") : "");
    // Every word must occur in the tags; counters and decorations are not searched.
    public bool Matches(string query)
    {
        var text = $"{Title}\n{Artist}\n{AlbumArtist}\n{Album}\n{Genre}";
        return query.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(x => text.Contains(x, StringComparison.CurrentCultureIgnoreCase));
    }
}
// Listening on one day, and totals shown in statistics.
public record Day(string Date, string Path, long Plays, double Seconds);
public record Top(string Name, long Plays, double Seconds);
public record Stats(long Plays, double Seconds, List<Top> Songs, List<Top> Artists, List<Top> Albums);
public static partial class Catalog
{
    static Catalog()
    {
        SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_winsqlite3());
    }
    static SqliteConnection Open()
    {
        Directory.CreateDirectory(Preferences.Home);
        var c = new SqliteConnection(new SqliteConnectionStringBuilder { DefaultTimeout = 4, Pooling = false, DataSource = Path.Combine(Preferences.Home, "library.db") }.ToString());
        c.Open();
        using var q = c.CreateCommand();
        q.CommandText = "CREATE TABLE IF NOT EXISTS songs(path TEXT PRIMARY KEY COLLATE NOCASE,title TEXT,artist TEXT,album TEXT,genre TEXT,star INTEGER DEFAULT 0,plays INTEGER DEFAULT 0,last INTEGER DEFAULT 0,seconds REAL DEFAULT 0,stamp INTEGER); CREATE TABLE IF NOT EXISTS detail(path TEXT PRIMARY KEY COLLATE NOCASE,bytes INTEGER,band TEXT,disc INTEGER,num INTEGER,missing INTEGER DEFAULT 0);" +
            "CREATE TABLE IF NOT EXISTS days(day TEXT,path TEXT COLLATE NOCASE,plays INTEGER DEFAULT 0,seconds REAL DEFAULT 0,PRIMARY KEY(day,path));" +
            "CREATE TABLE IF NOT EXISTS hidden(path TEXT PRIMARY KEY COLLATE NOCASE);" +
            "CREATE TABLE IF NOT EXISTS sessions(at INTEGER,path TEXT,title TEXT,kind TEXT,seconds REAL);" +
            "CREATE INDEX IF NOT EXISTS sessions_at ON sessions(at)";
        q.ExecuteNonQuery();
        return c;
    }
    public static void Store(IEnumerable<Track> songs, bool unhide = true)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        using var q = c.CreateCommand();
        q.Transaction = tx;
        foreach (var t in songs)
        {
            var file = new FileInfo(t.Location);
            if (!file.Exists)
                continue;
            bool cloud = Library.OnlineOnly(file);
            if (!t.Attempted && !cloud)
                t.Read();
            // Without tags only a new entry is added, so earlier metadata is never replaced by a file name.
            q.CommandText = "INSERT INTO songs(path,title,artist,album,genre,stamp) VALUES($p,$t,$a,$b,$g,$s) ON CONFLICT(path) DO UPDATE SET " +
                (t.Loaded ? "title=$t,artist=$a,album=$b,genre=$g,stamp=$s;" : "stamp=$s;") +
                "INSERT INTO detail(path,bytes,band,disc,num) VALUES($p,$len,$band,$disc,$num) ON CONFLICT(path) DO UPDATE SET missing=0,bytes=$len" +
                (t.Loaded ? ",band=$band,disc=$disc,num=$num" : "") + ";" + (unhide ? "DELETE FROM hidden WHERE path=$p" : "");
            q.Parameters.Clear();
            q.Parameters.AddWithValue("$len", file.Length);
            q.Parameters.AddWithValue("$band", t.AlbumArtist);
            q.Parameters.AddWithValue("$num", (long)t.Number);
            q.Parameters.AddWithValue("$disc", (long)t.Disc);
            q.Parameters.AddWithValue("$p", t.Location);
            q.Parameters.AddWithValue("$t", t.Title.StartsWith("⚠ ") ? t.Title[2..] : t.Title);
            q.Parameters.AddWithValue("$a", t.Artist);
            q.Parameters.AddWithValue("$b", t.Album);
            q.Parameters.AddWithValue("$g", t.Genre);
            q.Parameters.AddWithValue("$s", cloud && !t.Loaded ? 0 : file.LastWriteTimeUtc.Ticks);
            q.ExecuteNonQuery();
        }
        tx.Commit();
    }

    static Task tail = Task.CompletedTask;
    static readonly object gate = new();
    public static Task QueueWrite(Action work, bool reportFailure = false)
    {
        lock (gate)
        {
            var write = tail.ContinueWith(_ => work(), TaskScheduler.Default);
            tail = write.ContinueWith(t =>
            {
                if (t.Exception is { } error)
                    Preferences.Log(error.GetBaseException());
            }, TaskScheduler.Default);
            return reportFailure ? write : tail;
        }
    }
    public static Task Flush()
    {
        lock (gate)
            return tail;
    }
    public static void Relink(string old, string path)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        using var q = c.CreateCommand();
        q.Transaction = tx;
        // The scanner usually indexes the moved file first, so join both histories instead of renaming.
        q.CommandText = """
            DELETE FROM detail WHERE path=$new AND $old<>$new COLLATE NOCASE AND NOT EXISTS(SELECT 1 FROM songs WHERE path=$new);
            UPDATE songs SET
              star=max(star,(SELECT o.star FROM songs o WHERE o.path=$old)),
              plays=plays+(SELECT o.plays FROM songs o WHERE o.path=$old),
              last=max(last,(SELECT o.last FROM songs o WHERE o.path=$old)),
              seconds=seconds+(SELECT o.seconds FROM songs o WHERE o.path=$old)
              WHERE path=$new AND $old<>$new COLLATE NOCASE AND EXISTS(SELECT 1 FROM songs WHERE path=$old);
            DELETE FROM detail WHERE path=$old AND $old<>$new COLLATE NOCASE AND EXISTS(SELECT 1 FROM songs WHERE path=$new);
            DELETE FROM songs WHERE path=$old AND $old<>$new COLLATE NOCASE AND EXISTS(SELECT 1 FROM songs WHERE path=$new);
            UPDATE songs SET path=$new,stamp=0 WHERE path=$old;
            UPDATE detail SET path=$new WHERE path=$old;
            UPDATE detail SET missing=0 WHERE path=$new;
            INSERT INTO days SELECT day,$new,plays,seconds FROM days WHERE path=$old AND $old<>$new COLLATE NOCASE
              ON CONFLICT(day,path) DO UPDATE SET plays=plays+excluded.plays,seconds=seconds+excluded.seconds;
            DELETE FROM days WHERE path=$old AND $old<>$new COLLATE NOCASE;
            UPDATE sessions SET path=$new WHERE path=$old COLLATE NOCASE;
            """;
        q.Parameters.AddWithValue("$old", old);
        q.Parameters.AddWithValue("$new", path);
        q.ExecuteNonQuery();
        tx.Commit();
    }
    public static List<(string Old, string New)> Scan(string[] folders, CancellationToken cancel = default)
    {
        var relinked = new List<(string, string)>();
        using var c = Open();
        using var q = c.CreateCommand();
        q.CommandText = "SELECT path,stamp,coalesce(bytes,-1),coalesce(missing,0) FROM songs LEFT JOIN detail USING(path)";
        var known = new Dictionary<string, (long stamp, long bytes, bool missing)>(StringComparer.OrdinalIgnoreCase);
        using (var r = q.ExecuteReader())
            while (r.Read())
                known[r.GetString(0)] = (r.GetInt64(1), r.GetInt64(2), r.GetBoolean(3));
        q.CommandText = "SELECT path FROM hidden";
        var hidden = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var r = q.ExecuteReader())
            while (r.Read())
                hidden.Add(r.GetString(0));
        var changes = new List<FileInfo>();
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in folders.Where(Directory.Exists).SelectMany(d => Library.Expand(d, sorted: false)))
        {
            if (cancel.IsCancellationRequested)
                return relinked;
            if (!found.Add(path) || hidden.Contains(path))
                continue;
            var f = new FileInfo(path);
            if (!f.Exists)
                continue;
            if (!known.TryGetValue(path, out var v) || v.bytes != f.Length || v.stamp != f.LastWriteTimeUtc.Ticks && !Library.OnlineOnly(f))
                changes.Add(f);
        }
        var absent = known.Keys.Where(p => !found.Contains(p) && !File.Exists(p)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var moved = absent.ToLookup(p => (known[p].stamp, known[p].bytes));
        foreach (var group in changes.GroupBy(f => (f.LastWriteTimeUtc.Ticks, f.Length)))
        {
            var matches = moved[group.Key];
            if (group.Count() == 1 && matches.Count() == 1 && !known.ContainsKey(group.First().FullName))
            {
                Relink(matches.First(), group.First().FullName);
                absent.Remove(matches.First());
                relinked.Add((matches.First(), group.First().FullName));
            }
        }
        foreach (var batch in changes.Chunk(64))
        {
            if (cancel.IsCancellationRequested)
                return relinked;
            Store(batch.Select(f => new Track(f.FullName)), false);
        }
        using var tx = c.BeginTransaction();
        q.Transaction = tx;
        q.CommandText = "INSERT INTO detail(path,missing) VALUES($p,$m) ON CONFLICT(path) DO UPDATE SET missing=$m";
        foreach (var (path, v) in known)
        {
            bool missing = absent.Contains(path);
            if (v.missing == missing || !missing && !File.Exists(path))
                continue;
            q.Parameters.Clear();
            q.Parameters.AddWithValue("$p", path);
            q.Parameters.AddWithValue("$m", missing);
            q.ExecuteNonQuery();
        }
        tx.Commit();
        return relinked;
    }
    public static void Update(string path, bool favorite = false, bool played = false, double seconds = 0, DateTime? now = null)
    {
        using var c = Open();
        using var q = c.CreateCommand();
        q.CommandText = "UPDATE songs SET star=CASE WHEN $f THEN 1-star ELSE star END, plays=plays+$n,last=CASE WHEN $n THEN $d ELSE last END,seconds=seconds+$s WHERE path=$p;" +
            "INSERT INTO days SELECT $day,$p,$n,$s WHERE ($n OR $s>0) AND EXISTS(SELECT 1 FROM songs WHERE path=$p) ON CONFLICT(day,path) DO UPDATE SET plays=plays+$n,seconds=seconds+$s";
        q.Parameters.AddWithValue("$day", (now ?? DateTime.Now).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        q.Parameters.AddWithValue("$f", favorite);
        q.Parameters.AddWithValue("$n", played);
        q.Parameters.AddWithValue("$d", DateTime.UtcNow.Ticks);
        q.Parameters.AddWithValue("$s", seconds);
        q.Parameters.AddWithValue("$p", path);
        q.ExecuteNonQuery();
    }
    public static void Restore(List<Entry> rows, Preferences p, List<Day>? history = null, List<string>? hidden = null, List<ListenSession>? sessions = null)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        using var q = c.CreateCommand();
        q.Transaction = tx;
        q.CommandText = "DELETE FROM songs;DELETE FROM detail";
        q.ExecuteNonQuery();
        q.CommandText = "INSERT INTO songs(path,title,artist,album,genre,star,plays,last,seconds,stamp) VALUES($p,$t,$a,$b,$g,$s,$n,$l,$d,0);INSERT INTO detail(path,band,disc,num,missing) VALUES($p,$r,$i,$j,$m);DELETE FROM hidden WHERE path=$p";
        foreach (var row in rows)
        {
            q.Parameters.Clear();
            object[] values = [row.Path, row.Title, row.Artist, row.Album, row.Genre, row.Star, row.Plays, row.Last, row.Seconds, row.AlbumArtist, row.Disc, row.Number, row.Missing];
            int i = 0;
            foreach (var key in "ptabgsnldrijm")
                q.Parameters.AddWithValue("$" + key, values[i++]);
            q.ExecuteNonQuery();
        }
        // Copies made before 3.2 have no daily history; keep the present one then.
        if (history != null)
        {
            q.Parameters.Clear();
            q.CommandText = "DELETE FROM days";
            q.ExecuteNonQuery();
            q.CommandText = "INSERT OR REPLACE INTO days(day,path,plays,seconds) VALUES($d,$p,$n,$s)";
            foreach (var day in history)
            {
                q.Parameters.Clear();
                q.Parameters.AddWithValue("$d", day.Date);
                q.Parameters.AddWithValue("$p", day.Path);
                q.Parameters.AddWithValue("$n", day.Plays);
                q.Parameters.AddWithValue("$s", day.Seconds);
                q.ExecuteNonQuery();
            }
        }
        if (hidden != null)
        {
            q.CommandText = "DELETE FROM hidden";
            q.Parameters.Clear();
            q.ExecuteNonQuery();
            q.CommandText = "INSERT OR IGNORE INTO hidden VALUES($path)";
            var parameter = q.Parameters.Add("$path", SqliteType.Text);
            foreach (var path in hidden)
            {
                parameter.Value = path;
                q.ExecuteNonQuery();
            }
        }
        if (sessions != null)
        {
            q.CommandText = "DELETE FROM sessions";
            q.Parameters.Clear();
            q.ExecuteNonQuery();
            foreach (var session in sessions)
                InsertSession(q, session);
        }
        p.SaveWithCommit(tx.Commit);
    }
    internal static string Integrity()
    {
        using var c = Open();
        using var q = c.CreateCommand();
        q.CommandText = "PRAGMA quick_check";
        return q.ExecuteScalar()?.ToString() ?? "?";
    }
    public static List<Day> History()
    {
        using var c = Open();
        using var q = c.CreateCommand();
        q.CommandText = "SELECT day,path,plays,seconds FROM days ORDER BY day,path";
        using var r = q.ExecuteReader();
        var list = new List<Day>();
        while (r.Read())
            list.Add(new(r.GetString(0), r.GetString(1), r.GetInt64(2), r.GetDouble(3)));
        return list;
    }
    // Without a date the totals include listening from versions that kept no daily history.
    public static Stats Stats(DateTime? from)
    {
        using var c = Open();
        using var q = c.CreateCommand();
        q.CommandText = from == null ? "SELECT path,title,artist,album,plays,seconds FROM songs WHERE plays>0 OR seconds>0" :
            "SELECT d.path,s.title,s.artist,s.album,sum(d.plays),sum(d.seconds) FROM days d LEFT JOIN songs s ON s.path=d.path WHERE d.day>=$from GROUP BY d.path";
        if (from != null)
            q.Parameters.AddWithValue("$from", from.Value.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        var rows = new List<(string Title, string Artist, string Album, long Plays, double Seconds)>();
        using (var r = q.ExecuteReader())
            while (r.Read())
                rows.Add((r.IsDBNull(1) ? Path.GetFileNameWithoutExtension(r.GetString(0)) : r.GetString(1), r.IsDBNull(2) ? "" : r.GetString(2), r.IsDBNull(3) ? "" : r.GetString(3), r.GetInt64(4), r.GetDouble(5)));
        List<Top> Best(IEnumerable<IGrouping<string, (string Title, string Artist, string Album, long Plays, double Seconds)>> groups) =>
            groups.Select(g => new Top(g.Key, g.Sum(x => x.Plays), g.Sum(x => x.Seconds))).OrderByDescending(x => x.Plays).ThenByDescending(x => x.Seconds).Take(20).ToList();
        return new(rows.Sum(x => x.Plays), rows.Sum(x => x.Seconds),
            rows.Select(x => new Top(x.Title, x.Plays, x.Seconds)).OrderByDescending(x => x.Plays).ThenByDescending(x => x.Seconds).Take(20).ToList(),
            Best(rows.Where(x => x.Artist != "").GroupBy(x => x.Artist, StringComparer.CurrentCultureIgnoreCase)),
            Best(rows.Where(x => x.Album != "").GroupBy(x => x.Album, StringComparer.CurrentCultureIgnoreCase)));
    }
    // Removes entries from the library only; audio files are never touched.
    public static void Hide(IEnumerable<string> paths)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        using var q = c.CreateCommand();
        q.Transaction = tx;
        foreach (var path in paths)
        {
            q.CommandText = "INSERT OR IGNORE INTO hidden VALUES($p)";
            q.Parameters.Clear();
            q.Parameters.AddWithValue("$p", path);
            q.ExecuteNonQuery();
        }
        tx.Commit();
    }
    internal static void Unhide(string path)
    {
        using var c = Open();
        using var q = c.CreateCommand();
        q.CommandText = "DELETE FROM hidden WHERE path=$path";
        q.Parameters.AddWithValue("$path", path);
        q.ExecuteNonQuery();
    }
    public static void Unhide()
    {
        using var c = Open();
        using var q = c.CreateCommand();
        q.CommandText = "DELETE FROM hidden";
        q.ExecuteNonQuery();
    }
    // Files without tags have only a format as the artist, so their names prove nothing.
    public static IEnumerable<Entry> Duplicates(IEnumerable<Entry> rows) => rows
        .Where(x => !x.Missing && !string.IsNullOrWhiteSpace(x.Title) && !string.IsNullOrWhiteSpace(x.Artist) && !Library.Audio.Contains("." + x.Artist.Trim().ToLowerInvariant()))
        .GroupBy(x => (x.Artist.Trim().ToUpperInvariant(), x.Title.Trim().ToUpperInvariant())).Where(g => g.Count() > 1)
        .OrderBy(g => g.Key).SelectMany(g => g.OrderBy(x => x.Path));
    public static List<string> Hidden()
    {
        using var c = Open();
        using var q = c.CreateCommand();
        q.CommandText = "SELECT path FROM hidden";
        using var r = q.ExecuteReader();
        var paths = new List<string>();
        while (r.Read())
            paths.Add(r.GetString(0));
        return paths;
    }
    public static List<Entry> All() => ReadEntries(false);
    internal static List<Entry> AllIncludingHidden() => ReadEntries(true);
    internal static List<Entry> ReadEntries(bool includeHidden)
    {
        using var c = Open();
        using var q = c.CreateCommand();
        q.CommandText = "SELECT path,title,artist,album,genre,star,plays,last,seconds,coalesce(nullif(band,''),artist),coalesce(disc,0),coalesce(num,0),coalesce(missing,0) FROM songs LEFT JOIN detail USING(path)" +
            (includeHidden ? "" : " WHERE NOT EXISTS(SELECT 1 FROM hidden h WHERE h.path=songs.path)");
        using var r = q.ExecuteReader();
        var list = new List<Entry>();
        while (r.Read())
            list.Add(new(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetBoolean(5), r.GetInt64(6), r.GetInt64(7), r.GetDouble(8), r.GetString(9), r.GetInt32(10), r.GetInt32(11), r.GetBoolean(12)));
        return list;
    }
}
