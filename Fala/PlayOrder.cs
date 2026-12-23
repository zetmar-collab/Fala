namespace Fala;

public sealed class PlayOrder
{
    readonly HashSet<Track> played = [];
    readonly Stack<Track> back = [];
    public void Clear() { played.Clear(); back.Clear(); }
    public Track? Next(IList<Track> items, Track? now, int delta, bool random, bool repeat, bool auto)
    {
        if (items.Count == 0) return null;
        if (now == null) return delta < 0 ? items[^1] : items[0];
        if (random && items.Count > 1)
        {
            if (delta < 0 && back.TryPop(out var previous)) { played.Remove(previous); return previous; }
            if (delta > 0)
            {
                played.Add(now);
                var pool = items.Where(t => !played.Contains(t)).ToArray();
                if (pool.Length == 0)
                {
                    if (auto && !repeat) { Clear(); return null; }
                    Clear(); played.Add(now); pool = items.Where(t => t != now).ToArray();
                }
                if (back.Count >= items.Count * 2) back.Clear();
                back.Push(now);
                return pool[Random.Shared.Next(pool.Length)];
            }
        }
        int i = items.IndexOf(now) + delta;
        return auto && !repeat && i >= items.Count ? null : items[(i + items.Count) % items.Count];
    }
}
