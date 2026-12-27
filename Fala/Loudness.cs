using NAudio.Dsp;
using NAudio.Wave;
namespace Fala;
// Approximate short-window K weighting for streams without ReplayGain.
sealed class Loudness(WaveFormat format)
{
    readonly BiQuadFilter[] high = Enumerable.Range(0, format.Channels).Select(_ => BiQuadFilter.HighShelf(format.SampleRate, 1682, 1, 4)).ToArray();
    readonly BiQuadFilter[] low = Enumerable.Range(0, format.Channels).Select(_ => BiQuadFilter.HighPassFilter(format.SampleRate, 38, .5f)).ToArray();
    double energy; int frames; float gain = 1, wanted = 1;
    public float Scale(float sample, int channel, int target, double? replay)
    {
        var k = low[channel].Transform(high[channel].Transform(sample));
        energy += k * k;
        if (channel == format.Channels - 1)
        {
            if (++frames >= format.SampleRate * .4)
            {
                var level = -.691 + 10 * Math.Log10(energy / frames + 1e-12);
                if (replay.HasValue || level > -55)
                    wanted = (float)Math.Pow(10, Math.Clamp(replay.HasValue ? replay.Value + target + 18 : target - level, -18, 10) / 20);
                energy = 0;
                frames = 0;
            }
            gain += (wanted - gain) * (wanted < gain ? 8f : 1f) / format.SampleRate;
        }
        return gain;
    }
}
