using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using NAudio.Dsp;
namespace Fala;

public sealed class Deck : ISampleProvider, IDisposable
{
    public readonly Track Song;
    readonly AudioFileReader file;
    ISampleProvider provider;
    public WaveFormat WaveFormat => provider.WaveFormat;
    public TimeSpan TotalTime => file.TotalTime;
    public TimeSpan CurrentTime { get { try { return file.CurrentTime; } catch (ObjectDisposedException) { return TimeSpan.Zero; } } }
    ISampleProvider ConvertSource()
    {
        ISampleProvider s = file;
        if (s.WaveFormat.Channels == 1) s = new MonoToStereoSampleProvider(s);
        if (s.WaveFormat.Channels > 2) s = new MultiplexingSampleProvider([s], 2);
        return s.WaveFormat.SampleRate == 44100 ? s : new WdlResamplingSampleProvider(s, 44100);
    }
    public Deck(Track song)
    {
        Song = song; file = new AudioFileReader(song.Location);
        try { if (file.TotalTime <= TimeSpan.Zero) throw new System.IO.InvalidDataException("Empty audio"); provider = ConvertSource(); } catch { file.Dispose(); throw; }
    }
    public void Seek(TimeSpan time) { file.CurrentTime = time; provider = ConvertSource(); }
    public int Read(float[] b, int offset, int count) => provider.Read(b, offset, count);
    public void Dispose() => file.Dispose();
}
public sealed class Transition(Deck first) : ISampleProvider, IDisposable
{
    readonly object gate = new();
    public Deck Active { get; private set; } = first;
    public WaveFormat WaveFormat => Active.WaveFormat;
    Deck? prepared;
    float[] temp = [];
    bool disposed;
    int mixed;
    int fade;
    public event Action<Deck>? Changed;
    public void Prepare(Deck? next, int seconds)
    {
        lock (gate)
        {
            if (disposed) { next?.Dispose(); return; }
            prepared?.Dispose(); prepared = next; mixed = 0;
            fade = next == null ? 0 : (int)(Math.Min(seconds, Math.Min(Active.TotalTime.TotalSeconds, next.TotalTime.TotalSeconds) * .5) * 44100) * 2;
        }
    }
    public void Seek(TimeSpan position)
    {
        lock (gate) { Active.Seek(position); if (mixed > 0) prepared?.Seek(TimeSpan.Zero); mixed = 0; }
    }
    public int Read(float[] b, int offset, int count)
    {
        lock (gate)
        {
            if (disposed) return 0;
            int remaining = (int)Math.Min(int.MaxValue / 2, Math.Max(0, (Active.TotalTime - Active.CurrentTime).TotalSeconds * 44100)) * 2;
            int n = Active.Read(b, offset, count);
            if (prepared == null) return n;
            int start = mixed > 0 ? 0 : Math.Clamp(remaining - fade, 0, n);
            int overlap = Math.Min(fade - mixed, n - start);
            if (overlap > 0)
            {
                if (temp.Length < overlap) temp = new float[overlap];
                int got = prepared.Read(temp, 0, overlap);
                for (int j = 0; j < got; j++)
                {
                    float k = (mixed + j) / (float)fade;
                    b[offset + start + j] = b[offset + start + j] * (1 - k) + temp[j] * k;
                }
                mixed += got;
            }
            if (n < count)
            {
                var old = Active; Active = prepared; prepared = null; mixed = 0;
                Changed?.Invoke(Active); old.Dispose();
                n += Active.Read(b, offset + n, count - n);
            }
            return n;
        }
    }
    public void Dispose() { lock (gate) { if (disposed) return; disposed = true; Active.Dispose(); prepared?.Dispose(); } }
}
public sealed class Mixer(ISampleProvider source) : ISampleProvider
{
    public static readonly int[] Hz = [31, 62, 125, 250, 500, 1000, 2000, 4000, 8000, 16000];
    public WaveFormat WaveFormat => source.WaveFormat;
    public volatile float Volume = .7f, Balance, Preamp = 1;
    public volatile bool Limit = true;
    public readonly float[] Scope = new float[2048];
    int cursor;
    BiQuadFilter[][] filters = [];
    BiQuadFilter[][]? pending;
    float gain = 1;
    public void Set(float[] gains)
    {
        int rate = WaveFormat.SampleRate;
        var active = Enumerable.Range(0, Hz.Length).Where(i => gains[i] != 0 && Hz[i] < rate / 2).ToArray();
        var next = Enumerable.Range(0, WaveFormat.Channels).Select(c => active.Select(i => BiQuadFilter.PeakingEQ(rate, Hz[i], 1.4f, gains[i])).ToArray()).ToArray();
        Interlocked.Exchange(ref pending, next);
    }
    static float Filter(BiQuadFilter[][] bank, int ch, float sample)
    {
        if (bank.Length > 0) foreach (var b in bank[ch]) sample = b.Transform(sample);
        return sample;
    }
    public int Read(float[] buffer, int offset, int count)
    {
        int n = source.Read(buffer, offset, count), channels = WaveFormat.Channels;
        var update = Interlocked.Exchange(ref pending, null);
        float vol = Volume * Preamp, bal = Balance;
        for (int i = 0; i < n; i++)
        {
            int ch = i % channels;
            float raw = buffer[offset + i], v = Filter(filters, ch, raw);
            if (update != null) v += (Filter(update, ch, raw) - v) * Math.Min(1f, (float)i / Math.Min(n, 1024));
            v *= vol * (channels == 2 ? 1 - Math.Max(0, ch == 0 ? bal : -bal) : 1);
            if (Limit) { gain = Math.Min(Math.Min(1, gain + .00003f), .99f / Math.Max(.0001f, Math.Abs(v))); v *= gain; }
            buffer[offset + i] = Math.Clamp(v, -1, 1);
            if (ch == 0) Scope[cursor++ & 2047] = v;
        }
        if (update != null) filters = update;
        return n;
    }
}


