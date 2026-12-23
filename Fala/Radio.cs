using NAudio.Wave;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
namespace Fala;

public sealed class RadioStream(Stream source, int metaInterval, Action<string> title) : Stream
{
    int left = metaInterval, interval = metaInterval;
    long pos;
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => long.MaxValue;
    public override long Position { get => pos; set => throw new NotSupportedException(); }
    public override void Flush() { }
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
                int size = source.ReadByte(); if (size < 0) break;
                var meta = new byte[size * 16]; source.ReadExactly(meta);
                var text = Encoding.UTF8.GetString(meta);
                var start = text.IndexOf("StreamTitle='", StringComparison.OrdinalIgnoreCase);
                if (start >= 0) { var end = text.IndexOf("';", start + 13, StringComparison.Ordinal); if (end > start + 13) title(text[(start + 13)..end]); }
                left = interval;
            }
            int got = source.Read(b, offset + total, interval > 0 ? Math.Min(left, count - total) : count - total);
            if (got == 0) break;
            if (interval > 0) left -= got; total += got; pos += got;
        }
        return total;
    }
    public void Decode(Action<BufferedWaveProvider> ready, CancellationToken cancel)
    {
        using var decoder = new NLayer.MpegFile(this);
        var queue = new BufferedWaveProvider(WaveFormat.CreateIeeeFloatWaveFormat(decoder.SampleRate, decoder.Channels)) { BufferDuration = TimeSpan.FromSeconds(6) };
        float[] samples = new float[4096]; byte[] bytes = new byte[samples.Length * 4]; bool sent = false;
        while (!cancel.IsCancellationRequested)
        {
            while (queue.BufferedDuration.TotalSeconds > 4) { cancel.ThrowIfCancellationRequested(); Thread.Sleep(60); }
            int n = decoder.ReadSamples(samples, 0, samples.Length); if (n == 0) break;
            Buffer.BlockCopy(samples, 0, bytes, 0, n * 4); queue.AddSamples(bytes, 0, n * 4);
            if (!sent && queue.BufferedDuration.TotalSeconds > .5) { ready(queue); sent = true; }
        }
        if (!sent) throw new InvalidDataException("MP3");
        while (queue.BufferedBytes > 0 && !cancel.IsCancellationRequested) Thread.Sleep(80);
    }
}
public partial class MainWindow
{
    CancellationTokenSource? radioCancel;
    string? station, nowOnAir;
    static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(20) };
    static bool ValidRadio(string url) => Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" && uri.UserInfo == "";
    async void Tune(Station s)
    {
        if (!ValidRadio(s.Url)) { Error("HTTP / HTTPS • MP3"); return; }
        Stop(); var token = radioCancel = new CancellationTokenSource(); var ct = token.Token;
        station = s.Name; nowOnAir = L("Łączenie…", "Connecting…"); UpdateInfo();
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, s.Url); request.Headers.TryAddWithoutValidation("Icy-MetaData", "1"); request.Headers.UserAgent.ParseAdd("Fala/2.1.0");
            using var reply = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            reply.EnsureSuccessStatusCode(); int interval = 0;
            if (reply.Headers.TryGetValues("icy-metaint", out var values)) int.TryParse(values.FirstOrDefault(), out interval);
            using var streamIn = await reply.Content.ReadAsStreamAsync(ct);
            using var registration = ct.Register(streamIn.Dispose);
            using var icy = new RadioStream(streamIn, interval, text => Dispatcher.InvokeAsync(() => { if (token == radioCancel) { nowOnAir = text; UpdateInfo(); } }));
            await Task.Run(() => icy.Decode(queue => Dispatcher.Invoke(() =>
            {
                if (ct.IsCancellationRequested) return;
                mixer = new Mixer(queue.ToSampleProvider()); ApplyEq(); UpdateVolume();
                var device = output = new WaveOutEvent(); device.Init(mixer); device.Play();
                if (!IsTest) unbind ??= Integration.Bind(new WindowInteropHelper(this).Handle, Media);
                nowOnAir = "Radio • MP3"; Total.Text = "LIVE"; UpdateInfo();
            }), ct), ct);
            if (token == radioCancel) Stop();
        }
        catch (Exception e) { if (token == radioCancel) { Stop(); Error(L("Nie udało się odtworzyć radia. ", "Radio playback failed. ") + e.Message); } }
        finally { token.Dispose(); }
    }
}

