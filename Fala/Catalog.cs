using Microsoft.Data.Sqlite;
using System.IO;
namespace Fala;

public record Entry(string Path, string Title, string Artist, string Album, string Genre, bool Star, long Plays, long Last, double Seconds)
{
    public override string ToString() => $"{(Star ? "♥  " : "")}{Artist}   •   {Title}    /    {Album}    {Genre}    ×{Plays}";
}
public static class Catalog
{
    static Catalog() { SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_winsqlite3()); }
    static SqliteConnection Open()
    {
        Directory.CreateDirectory(Preferences.Home);
        var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Path.Combine(Preferences.Home, "library.db") }.ToString());
        c.Open();
        using var q = c.CreateCommand();
        q.CommandText = "CREATE TABLE IF NOT EXISTS songs(path TEXT PRIMARY KEY COLLATE NOCASE,title TEXT,artist TEXT,album TEXT,genre TEXT,star INTEGER DEFAULT 0,plays INTEGER DEFAULT 0,last INTEGER DEFAULT 0,seconds REAL DEFAULT 0,stamp INTEGER)";
        q.ExecuteNonQuery(); return c;
    }
    public static void Store(IEnumerable<Track> songs)
    {
        using var c = Open(); using var tx = c.BeginTransaction();
        using var q = c.CreateCommand(); q.Transaction = tx;
        q.CommandText = "INSERT INTO songs(path,title,artist,album,genre,stamp) VALUES($p,$t,$a,$b,$g,$s) ON CONFLICT(path) DO UPDATE SET title=$t,artist=$a,album=$b,genre=$g,stamp=$s";
        foreach (var t in songs)
        {
            q.Parameters.Clear(); q.Parameters.AddWithValue("$p", t.Location); q.Parameters.AddWithValue("$t", t.Title); q.Parameters.AddWithValue("$a", t.Artist); q.Parameters.AddWithValue("$b", t.Album); q.Parameters.AddWithValue("$g", t.Genre); q.Parameters.AddWithValue("$s", File.GetLastWriteTimeUtc(t.Location).Ticks); q.ExecuteNonQuery();
        }
        tx.Commit();
    }
    public static void Scan(string[] folders)
    {
        using var c = Open(); using var q = c.CreateCommand(); q.CommandText = "SELECT path,stamp FROM songs";
        var known = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        using (var r = q.ExecuteReader()) while (r.Read()) known[r.GetString(0)] = r.GetInt64(1);
        foreach (var dir in folders.Where(Directory.Exists))
        {
            foreach (var batch in Library.Expand(dir).Where(p => !known.TryGetValue(p, out long stamp) || stamp != File.GetLastWriteTimeUtc(p).Ticks).Chunk(64)) Store(batch.Select(p => new Track(p).Read()).ToArray());
        }
    }
    public static void Update(string path, bool favorite = false, bool played = false, double seconds = 0)
    {
        using var c = Open(); using var q = c.CreateCommand();
        q.CommandText = "UPDATE songs SET star=CASE WHEN $f THEN 1-star ELSE star END, plays=plays+$n,last=CASE WHEN $n THEN $d ELSE last END,seconds=seconds+$s WHERE path=$p";
        q.Parameters.AddWithValue("$f", favorite); q.Parameters.AddWithValue("$n", played); q.Parameters.AddWithValue("$d", DateTime.UtcNow.Ticks); q.Parameters.AddWithValue("$s", seconds); q.Parameters.AddWithValue("$p", path); q.ExecuteNonQuery();
    }
    public static List<Entry> All()
    {
        using var c = Open(); using var q = c.CreateCommand(); q.CommandText = "SELECT path,title,artist,album,genre,star,plays,last,seconds FROM songs";
        using var r = q.ExecuteReader(); var list = new List<Entry>();
        while (r.Read()) list.Add(new(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetBoolean(5), r.GetInt64(6), r.GetInt64(7), r.GetDouble(8)));
        return list;
    }
}
