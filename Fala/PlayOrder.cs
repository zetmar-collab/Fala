namespace Fala;

public sealed class PlayOrder
{
    readonly HashSet<Track> played = [];
    readonly Stack<Track> back = [];
    readonly List<Track> pool = []; IList<Track>? source; int size; public void Clear()
    {
        source = null;
        pool.Clear();
        played.Clear();
        back.Clear();
    }
    public Track? Next(IList<Track> items, Track? now, int delta, bool random, bool repeat, bool auto)
    {
        if (items.Count == 0)
            return null;
        if (now == null)
            return delta < 0 ? items[^1] : items[0];
        if (random && items.Count > 1)
        {
            if (source != items || size != items.Count)
            {
                Clear();
                source = items;
                size = items.Count;
                pool.AddRange(items);
                Random.Shared.Shuffle(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(pool));
            }
            if (delta < 0 && back.TryPop(out var previous))
            {
                if (played.Remove(previous))
                    pool.Add(previous);
                return previous;
            }
            if (delta > 0)
            {
                played.Add(now);
                while (pool.Count > 0 && played.Contains(pool[^1]))
                    pool.RemoveAt(pool.Count - 1);
                if (pool.Count == 0)
                {
                    if (auto && !repeat)
                    {
                        Clear();
                        return null;
                    }
                    Clear();
                    return Next(items, now, delta, random, repeat, auto);
                }
                if (back.Count >= items.Count * 2)
                    back.Clear();
                back.Push(now);
                return pool[^1];
            }
        }
        int i = items.IndexOf(now) + delta;
        return auto && !repeat && i >= items.Count ? null : items[(i + items.Count) % items.Count];
    }
}
