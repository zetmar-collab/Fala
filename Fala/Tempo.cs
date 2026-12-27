using NAudio.Wave;
namespace Fala;

// Changes tempo without changing pitch (WSOLA): short stereo fragments are joined where the waves match best.
internal sealed class Tempo(ISampleProvider source, double speed) : ISampleProvider
{
    const int Sequence = 2205, Overlap = 441, Search = 661; // 50, 10 and 15 ms in frames
    public WaveFormat WaveFormat => source.WaveFormat;
    float[] input = new float[16384];
    int have, real;
    readonly float[] tail = new float[Overlap * 2];
    readonly float[] output = new float[(Sequence - Overlap) * 2];
    int ready, taken;
    double rest;
    bool started, ended;

    bool Fill(int frames)
    {
        if (input.Length < frames * 2)
            Array.Resize(ref input, frames * 2);
        while (have < frames * 2 && !ended)
        {
            int n = source.Read(input, have, frames * 2 - have);
            if (n == 0)
                ended = true;
            have += n;
            real += n;
        }
        if (real <= 0)
            return false;
        // Silence completes the last fragment.
        if (have < frames * 2)
        {
            Array.Clear(input, have, frames * 2 - have);
            have = frames * 2;
        }
        return true;
    }
    int Match()
    {
        double best = double.MinValue;
        int found = 0;
        for (int at = 0; at < Search; at++)
        {
            double product = 0, energy = 1e-9;
            for (int i = 0; i < Overlap; i += 3)
            {
                float a = tail[i * 2] + tail[i * 2 + 1], b = input[(at + i) * 2] + input[(at + i) * 2 + 1];
                product += a * b;
                energy += b * b;
            }
            var score = product / Math.Sqrt(energy);
            if (score > best)
            {
                best = score;
                found = at;
            }
        }
        return found;
    }
    bool Next()
    {
        double exact = speed * (Sequence - Overlap) + rest;
        int skip = (int)exact;
        if (!Fill(Math.Max(skip, Sequence + Search)))
            return false;
        rest = exact - skip;
        int at = started ? Match() : 0;
        for (int i = 0; i < Overlap; i++)
            for (int ch = 0; ch < 2; ch++)
            {
                float k = started ? i / (float)Overlap : 1, fresh = input[(at + i) * 2 + ch];
                output[i * 2 + ch] = tail[i * 2 + ch] * (1 - k) + fresh * k;
            }
        started = true;
        Array.Copy(input, (at + Overlap) * 2, output, Overlap * 2, (Sequence - 2 * Overlap) * 2);
        Array.Copy(input, (at + Sequence - Overlap) * 2, tail, 0, Overlap * 2);
        have -= skip * 2;
        real -= skip * 2;
        Array.Copy(input, skip * 2, input, 0, have);
        taken = 0;
        ready = output.Length;
        return true;
    }
    public int Read(float[] buffer, int offset, int count)
    {
        int total = 0;
        while (total < count)
        {
            if (taken == ready && !Next())
                break;
            int n = Math.Min(count - total, ready - taken);
            Array.Copy(output, taken, buffer, offset + total, n);
            taken += n;
            total += n;
        }
        return total;
    }
}
