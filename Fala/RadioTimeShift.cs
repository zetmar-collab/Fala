using NAudio.Wave;

namespace Fala;

internal sealed class RadioTimeShift(ISampleProvider source) : ISampleProvider
{
    readonly object gate = new();
    readonly float[] history = new float[source.WaveFormat.SampleRate * source.WaveFormat.Channels * 120];
    long write, read;
    bool paused;
    public WaveFormat WaveFormat => source.WaveFormat;

    public void Pause()
    {
        lock (gate)
            paused = !paused;
    }

    public void Jump(int seconds)
    {
        lock (gate)
            read = Math.Clamp(read + (long)seconds * WaveFormat.SampleRate * WaveFormat.Channels, Math.Max(0, write - history.Length), write);
    }

    public void Live()
    {
        lock (gate)
        {
            read = write;
            paused = false;
        }
    }

    public int Read(float[] buffer, int offset, int count)
    {
        int n = source.Read(buffer, offset, count);
        lock (gate)
        {
            for (int i = 0; i < n; i++)
                history[(int)(write++ % history.Length)] = buffer[offset + i];
            read = Math.Max(read, write - history.Length);
            if (paused)
                Array.Clear(buffer, offset, n);
            else
                for (int i = 0; i < n; i++)
                    buffer[offset + i] = history[(int)(read++ % history.Length)];
        }
        return n;
    }
}
