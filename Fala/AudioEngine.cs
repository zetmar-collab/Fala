using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using NAudio.Dsp;
namespace Fala;

// Raised instead of the decoder's own error, so a damaged file is not mistaken for a failed sound card.
public sealed class DecodeException(Exception inner) : Exception(inner.Message, inner);

public sealed class Deck : ISampleProvider, IDisposable
{
    public readonly Track Song;
    readonly WaveStream file; readonly double speed;
    ISampleProvider provider;
    volatile bool disposed;
    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(44100, 2);
    public TimeSpan TotalTime
    {
        get;
    }
    public bool Slow => file is PipeAudio;
    public TimeSpan CurrentTime
    {
        get
        {
            // The audio thread may close the finished deck while the window still reads its position.
            try
            {
                return disposed ? TimeSpan.Zero : file.CurrentTime;
            }
            catch (Exception) when (disposed) { return TimeSpan.Zero; }
        }
    }
    ISampleProvider ConvertSource()
    {
        ISampleProvider s = file is AudioFileReader a ? a : file.ToSampleProvider();
        if (s.WaveFormat.Channels == 1)
            s = new MonoToStereoSampleProvider(s);
        if (s.WaveFormat.Channels > 2)
            s = new MultiplexingSampleProvider([s], 2);
        if (s.WaveFormat.SampleRate != 44100)
            s = new WdlResamplingSampleProvider(s, 44100);
        return speed == 1 ? s : new Tempo(s, speed);
    }
    public Deck(Track song, double rate = 1)
    {
        Song = song;
        speed = Math.Clamp(rate, .5, 3);
        if (!System.IO.File.Exists(song.Location))
            throw new System.IO.FileNotFoundException();
        if (External.Available && System.IO.Path.GetExtension(song.Location).ToLowerInvariant() is ".ape" or ".opus" or ".ogg" or ".oga" or ".alac" or ".m4b")
            file = new PipeAudio(song.Location);
        else
            try
            {
                file = new AudioFileReader(song.Location);
            }
            catch when (External.Available && System.IO.Path.GetExtension(song.Location).ToLowerInvariant() is ".aac" or ".m4a" or ".flac") { file = new PipeAudio(song.Location); }
        try
        {
            TotalTime = file.TotalTime;
            if (TotalTime <= TimeSpan.Zero)
                throw new System.IO.InvalidDataException("Empty audio");
            provider = ConvertSource();
        }
        catch { file.Dispose(); throw; }
    }
    public void Seek(TimeSpan time)
    {
        file.CurrentTime = time;
        provider = ConvertSource();
    }
    public int Read(float[] b, int offset, int count)
    {
        try
        {
            return provider.Read(b, offset, count);
        }
        catch (Exception e) { throw new DecodeException(e); }
    }
    public void Dispose()
    {
        disposed = true;
        file.Dispose();
    }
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
            if (disposed)
            {
                next?.Dispose();
                return;
            }
            prepared?.Dispose();
            prepared = next;
            mixed = 0;
            fade = next == null ? 0 : (int)(Math.Min(seconds, Math.Min(Active.TotalTime.TotalSeconds, next.TotalTime.TotalSeconds) * .5) * 44100) * 2;
        }
    }
    public void Seek(TimeSpan position)
    {
        lock (gate)
        {
            Active.Seek(position);
            if (mixed > 0)
                prepared?.Seek(TimeSpan.Zero);
            mixed = 0;
        }
    }
    public int Read(float[] b, int offset, int count)
    {
        lock (gate)
        {
            if (disposed)
                return 0;
            int remaining = (int)Math.Min(int.MaxValue / 2, Math.Max(0, (Active.TotalTime - Active.CurrentTime).TotalSeconds * 44100)) * 2;
            int n = Active.Read(b, offset, count);
            if (prepared == null)
                return n;
            int start = mixed > 0 ? 0 : Math.Clamp(remaining - fade, 0, n);
            int overlap = Math.Min(fade - mixed, n - start);
            if (overlap > 0 && MixNext(b, offset + start, overlap))
            {
                mixed += overlap;
                // The rest of the old track is already silent, so do not wait for its end.
                if (mixed >= fade)
                    n = start + overlap;
            }
            if (prepared != null && (n < count || fade > 0 && mixed >= fade))
            {
                var old = Active;
                Active = prepared;
                prepared = null;
                mixed = 0;
                Changed?.Invoke(Active);
                old.Dispose();
                if (n < count)
                    n += Active.Read(b, offset + n, count - n);
            }
            return n;
        }
    }
    bool MixNext(float[] b, int at, int overlap)
    {
        try
        {
            if (temp.Length < overlap)
                temp = new float[overlap];
            int got = prepared!.Read(temp, 0, overlap);
            Array.Clear(temp, got, overlap - got);
            for (int j = 0; j < overlap; j++)
            {
                float k = (mixed + j) / (float)fade;
                b[at + j] = b[at + j] * (1 - k) + temp[j] * k;
            }
            return true;
        }
        catch (DecodeException)
        {
            // Finish the current track; the damaged one is reported when it is opened on its own.
            prepared!.Dispose();
            prepared = null;
            mixed = 0;
            return false;
        }
    }
    public void Dispose()
    {
        lock (gate)
        {
            if (disposed)
                return;
            disposed = true;
            Active.Dispose();
            prepared?.Dispose();
        }
    }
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
    public volatile int Target;
    readonly Loudness loudness = new(source.WaveFormat);

    public void Set(float[] gains)
    {
        int rate = WaveFormat.SampleRate;
        var active = Enumerable.Range(0, Hz.Length).Where(i => gains[i] != 0 && Hz[i] < rate / 2).ToArray();
        var next = Enumerable.Range(0, WaveFormat.Channels).Select(c => active.Select(i => BiQuadFilter.PeakingEQ(rate, Hz[i], 1.4f, gains[i])).ToArray()).ToArray();
        Interlocked.Exchange(ref pending, next);
    }
    static float Filter(BiQuadFilter[][] bank, int ch, float sample)
    {
        if (bank.Length > 0)
            foreach (var b in bank[ch])
                sample = b.Transform(sample);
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
            float raw = buffer[offset + i];
            if (Target != 0)
                raw *= loudness.Scale(raw, ch, Target, (source as Transition)?.Active.Song.ReplayGain);
            float v = Filter(filters, ch, raw);
            if (update != null)
                v += (Filter(update, ch, raw) - v) * Math.Min(1f, (float)i / Math.Min(n, 1024));
            v *= vol * (channels == 2 ? 1 - Math.Max(0, ch == 0 ? bal : -bal) : 1);
            if (Limit)
            {
                gain = Math.Min(Math.Min(1, gain + .00003f), .99f / Math.Max(.0001f, Math.Abs(v)));
                v *= gain;
            }
            buffer[offset + i] = Math.Clamp(v, -1, 1);
            if (ch == 0)
                Scope[cursor++ & 2047] = v;
        }
        if (update != null)
            filters = update;
        return n;
    }
}
