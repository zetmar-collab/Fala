using NAudio.Wave;
using System.IO;
using System.Net.Http;
namespace Fala;

public sealed class RadioStream(Stream source, int metaInterval, Action<string> title, CancellationTokenSource? timeout = null, Action<ReadOnlyMemory<byte>>? copy = null) : Stream
{
    int left = metaInterval, interval = metaInterval;
    long pos;
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => long.MaxValue;
    public override long Position
    {
        get => pos; set => throw new NotSupportedException();
    }
    public override void Flush()
    {
    }
    public override long Seek(long p, SeekOrigin o) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] b, int i, int n) => throw new NotSupportedException();
    public override int Read(byte[] b, int offset, int count)
    {
        int total = 0;
        while (total < count)
        {
            if (interval > 0 && left == 0)
            {
                timeout?.CancelAfter(8000);
                int size = source.ReadByte();
                if (size < 0)
                    break;
                var meta = new byte[size * 16];
                source.ReadExactly(meta);
                var text = PlainText.Decode(meta);
                var start = text.IndexOf("StreamTitle='", StringComparison.OrdinalIgnoreCase);
                if (start >= 0)
                {
                    var end = text.IndexOf("';", start + 13, StringComparison.Ordinal);
                    if (end > start + 13)
                        title(text[(start + 13)..end]);
                }
                left = interval;
            }
            timeout?.CancelAfter(8000);
            int got = source.Read(b, offset + total, interval > 0 ? Math.Min(left, count - total) : count - total);
            timeout?.CancelAfter(Timeout.Infinite);
            if (got == 0)
                break;
            copy?.Invoke(b.AsMemory(offset + total, got));
            if (interval > 0)
                left -= got;
            total += got;
            pos += got;
        }
        return total;
    }
    public void Decode(Action<BufferedWaveProvider> ready, CancellationToken cancel)
    {
        using var decoder = new NLayer.MpegFile(this);
        var queue = new BufferedWaveProvider(WaveFormat.CreateIeeeFloatWaveFormat(decoder.SampleRate, decoder.Channels)) { BufferDuration = TimeSpan.FromSeconds(6) };
        float[] samples = new float[4096];
        byte[] bytes = new byte[samples.Length * 4];
        bool sent = false;
        while (!cancel.IsCancellationRequested)
        {
            while (queue.BufferedDuration.TotalSeconds > 4)
            {
                cancel.ThrowIfCancellationRequested();
                Thread.Sleep(60);
            }
            int n = decoder.ReadSamples(samples, 0, samples.Length);
            if (n == 0)
                break;
            Buffer.BlockCopy(samples, 0, bytes, 0, n * 4);
            queue.AddSamples(bytes, 0, n * 4);
            if (!sent && queue.BufferedDuration.TotalSeconds > .5)
            {
                ready(queue);
                sent = true;
            }
        }
        if (!sent)
            throw new InvalidDataException("MP3");
        while (queue.BufferedBytes > 0 && !cancel.IsCancellationRequested)
            Thread.Sleep(80);
    }
}
// One connection to a station, independent of the window.
internal static class RadioReceiver
{
    public static async Task Receive(Station s, Action<BufferedWaveProvider, CancellationToken> ready, Action<string, CancellationToken> title, CancellationToken session, Func<RadioRecorder?>? recorder = null)
    {
        using var attempt = CancellationTokenSource.CreateLinkedTokenSource(session);
        var ct = attempt.Token;
        void Ready(BufferedWaveProvider queue) => ready(queue, ct);
        try
        {
            if (s.Hls)
            {
                await External.Decode((sink, token) => Network.Hls(new Uri(s.Url), new Tee(sink, x => recorder?.Invoke()?.Write(".ts", x.Span)), token), Ready, ct);
                return;
            }
            using var request = new HttpRequestMessage(HttpMethod.Get, s.Url);
            request.Headers.TryAddWithoutValidation("Icy-MetaData", "1");
            request.Headers.UserAgent.ParseAdd(Network.Agent);
            using var reply = await (s.BrowserId == null ? Network.Direct : Network.Client).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            reply.EnsureSuccessStatusCode();
            int interval = 0;
            if (reply.Headers.TryGetValues("icy-metaint", out var values))
                int.TryParse(values.FirstOrDefault(), out interval);
            using var streamIn = await reply.Content.ReadAsStreamAsync(ct);
            using var registration = ct.Register(streamIn.Dispose);
            var type = reply.Content.Headers.ContentType?.MediaType;
            var ext = type == "audio/ogg" || type == "application/ogg" || s.Codec is "OGG" or "OPUS" ? ".ogg" : type is "audio/aac" or "audio/aacp" || type != "audio/mpeg" && s.Codec.StartsWith("AAC") ? ".aac" : ".mp3";
            using var icy = new RadioStream(streamIn, interval, text => { recorder?.Invoke()?.Title(text); title(text, ct); }, attempt, x => recorder?.Invoke()?.Write(ext, x.Span));
            if (s.Codec != "MP3" || reply.Content.Headers.ContentType?.MediaType is "audio/aac" or "audio/aacp" or "audio/ogg")
                await External.Decode((sink, token) => Task.Run(() => icy.CopyTo(sink, 4096), token), Ready, ct);
            else
                await Task.Run(() => icy.Decode(Ready, ct), ct);
        }
        catch (Exception ex) when (ct.IsCancellationRequested && !session.IsCancellationRequested) { throw new IOException("Timeout", ex); }
        finally { attempt.Cancel(); }
    }
}
