namespace Fala;

// Measures real listening time. A song counts as played after 30 seconds or half of its length.
internal sealed class Listening
{
    DateTime? last;
    double heard, pending;
    bool counted;
    public void Tick(bool playing, DateTime now)
    {
        if (playing && last is DateTime before)
        {
            // A long gap means the computer was asleep.
            var step = (now - before).TotalSeconds;
            if (step is > 0 and < 5)
            {
                heard += step;
                pending += step;
            }
        }
        last = playing ? now : null;
    }
    public bool Reached(double duration)
    {
        if (counted || heard < Math.Min(30, duration / 2))
            return false;
        return counted = true;
    }
    public double Take()
    {
        var result = pending;
        pending = 0;
        return result;
    }
    public void Reset()
    {
        last = null;
        heard = 0;
        counted = false;
    }
}
