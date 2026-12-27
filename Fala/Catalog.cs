using Microsoft.Data.Sqlite;
using System.IO;
namespace Fala;

public record Entry(string Path, string Title, string Artist, string Album, string Genre, bool Star, long Plays, long Last, double Seconds, string AlbumArtist = "", int Disc = 0, int Number = 0, bool Missing = false)
{
    public override string ToString() => $"{(Missing ? "⚠ " : "")}{(Star ? "♥  " : "")}{Artist}   •   {Title}    /    {Album}    {Genre}    ×{Plays}";
}
public static class Catalog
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
        q.CommandText = "CREATE TABLE IF NOT EXISTS songs(path TEXT PRIMARY KEY COLLATE NOCASE,title TEXT,artist TEXT,album TEXT,genre TEXT,star INTEGER DEFAULT 0,plays INTEGER DEFAULT 0,last INTEGER DEFAULT 0,seconds REAL DEFAULT 0,stamp INTEGER); CREATE TABLE IF NOT EXISTS detail(path TEXT PRIMARY KEY COLLATE NOCASE,bytes INTEGER,band TEXT,disc INTEGER,num INTEGER,missing INTEGER DEFAULT 0)";
        q.ExecuteNonQuery();
        return c;
    }
    public static void Store(IEnumerable<Track> songs)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        using var q = c.CreateCommand();
        q.Transaction = tx;
        q.CommandText = "INSERT INTO songs(path,title,artist,album,genre,stamp) VALUES($p,$t,$a,$b,$g,$s) ON CONFLICT(path) DO UPDATE SET title=$t,artist=$a,album=$b,genre=$g,stamp=$s;INSERT OR REPLACE INTO detail(path,bytes,band,disc,num) VALUES($p,$len,$band,$disc,$num)";
        foreach (var t in songs)
        {
            var file = new FileInfo(t.Location);
            if (!file.Exists)
                continue;
            q.Parameters.Clear();
            q.Parameters.AddWithValue("$len", file.Length);
            q.Parameters.AddWithValue("$band", t.AlbumArtist);
            q.Parameters.AddWithValue("$num", (long)t.Number);
            q.Parameters.AddWithValue("$disc", (long)t.Disc);
            q.Parameters.AddWithValue("$p", t.Location);
            q.Parameters.AddWithValue("$t", t.Title);
            q.Parameters.AddWithValue("$a", t.Artist);
            q.Parameters.AddWithValue("$b", t.Album);
            q.Parameters.AddWithValue("$g", t.Genre);
            q.Parameters.AddWithValue("$s", File.GetLastWriteTimeUtc(t.Location).Ticks);
            q.ExecuteNonQuery();
        }
        tx.Commit();
    }

    static Task tail = Task.CompletedTask;
    static readonly object gate = new();
    public static Task QueueWrite(Action work)
    {
        lock (gate)
            return tail = tail.ContinueWith(_ => { try { work(); } catch (Exception e) { Preferences.Log(e); } }, TaskScheduler.Default);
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
        q.CommandText = "UPDATE songs SET path=$new,stamp=0 WHERE path=$old;UPDATE detail SET path=$new,missing=0 WHERE path=$old";
        q.Parameters.AddWithValue("$old", old);
        q.Parameters.AddWithValue("$new", path);
        q.ExecuteNonQuery();
        tx.Commit();
    }
    public static void Scan(string[] folders)
    {
        using var c = Open();
        using var q = c.CreateCommand();
        q.CommandText = "SELECT path,stamp,coalesce(bytes,-1),coalesce(missing,0) FROM songs LEFT JOIN detail USING(path)";
        var known = new Dictionary<string, (long stamp, long bytes, bool missing)>(StringComparer.OrdinalIgnoreCase);
        using (var r = q.ExecuteReader())
            while (r.Read())
                known[r.GetString(0)] = (r.GetInt64(1), r.GetInt64(2), r.GetBoolean(3));
        var absent = known.Keys.Where(p => !File.Exists(p)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var moved = absent.ToLookup(p => (known[p].stamp, known[p].bytes));
        var changes = new List<FileInfo>();
        foreach (var path in folders.Where(Directory.Exists).SelectMany(d => Library.Expand(d, sorted: false)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var f = new FileInfo(path);
            if (f.Exists && (!known.TryGetValue(path, out var v) || v.bytes != f.Length || v.stamp != f.LastWriteTimeUtc.Ticks))
                changes.Add(f);
        }
        foreach (var group in changes.GroupBy(f => (f.LastWriteTimeUtc.Ticks, f.Length)))
        {
            var matches = moved[group.Key];
            if (group.Count() == 1 && matches.Count() == 1 && !known.ContainsKey(group.First().FullName))
            {
                Relink(matches.First(), group.First().FullName);
                absent.Remove(matches.First());
            }
        }
        foreach (var batch in changes.Chunk(64))
            Store(batch.Select(f => new Track(f.FullName).Read()).ToArray());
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
    }
    public static void Update(string path, bool favorite = false, bool played = false, double seconds = 0)
    {
        using var c = Open();
        using var q = c.CreateCommand();
        q.CommandText = "UPDATE songs SET star=CASE WHEN $f THEN 1-star ELSE star END, plays=plays+$n,last=CASE WHEN $n THEN $d ELSE last END,seconds=seconds+$s WHERE path=$p";
        q.Parameters.AddWithValue("$f", favorite);
        q.Parameters.AddWithValue("$n", played);
        q.Parameters.AddWithValue("$d", DateTime.UtcNow.Ticks);
        q.Parameters.AddWithValue("$s", seconds);
        q.Parameters.AddWithValue("$p", path);
        q.ExecuteNonQuery();
    }
    public static void Restore(List<Entry> rows, Preferences p)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        using var q = c.CreateCommand();
        q.Transaction = tx;
        q.CommandText = "DELETE FROM songs;DELETE FROM detail";
        q.ExecuteNonQuery();
        q.CommandText = "INSERT INTO songs(path,title,artist,album,genre,star,plays,last,seconds,stamp) VALUES($p,$t,$a,$b,$g,$s,$n,$l,$d,0);INSERT INTO detail(path,band,disc,num,missing) VALUES($p,$r,$i,$j,$m)";
        foreach (var row in rows)
        {
            q.Parameters.Clear();
            object[] values = [row.Path, row.Title, row.Artist, row.Album, row.Genre, row.Star, row.Plays, row.Last, row.Seconds, row.AlbumArtist, row.Disc, row.Number, row.Missing];
            int i = 0;
            foreach (var key in "ptabgsnldrijm")
                q.Parameters.AddWithValue("$" + key, values[i++]);
            q.ExecuteNonQuery();
        }
        p.Save();
        tx.Commit();
    }
    public static List<Entry> All()
    {
        using var c = Open();
        using var q = c.CreateCommand();
        q.CommandText = "SELECT path,title,artist,album,genre,star,plays,last,seconds,coalesce(nullif(band,''),artist),coalesce(disc,0),coalesce(num,0),coalesce(missing,0) FROM songs LEFT JOIN detail USING(path)";
        using var r = q.ExecuteReader();
        var list = new List<Entry>();
        while (r.Read())
            list.Add(new(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetBoolean(5), r.GetInt64(6), r.GetInt64(7), r.GetDouble(8), r.GetString(9), r.GetInt32(10), r.GetInt32(11), r.GetBoolean(12)));
        return list;
    }
}
