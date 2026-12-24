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
    Station? selectedRadio;
    string? station => selectedRadio?.Name;
    string? nowOnAir;
    static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(20) };
    static bool ValidRadio(string url) => Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" && uri.UserInfo == "";

    // A live source cannot be paused like a file. Keep the station and media keys,
    // but discard the HTTP connection, decoder and queued samples together.
    void SuspendRadio(bool stopped = false)
    {
        if (selectedRadio is not Station saved) return;
        Release();
        selectedRadio = saved;
        nowOnAir = stopped ? L("Zatrzymano", "Stopped") : L("Pauza", "Paused");
        Total.Text = "LIVE";
        UpdateInfo();
    }

    void StopFromKeyboard()
    {
        if (selectedRadio != null) SuspendRadio(true);
        else Stop();
    }

    async void Tune(Station s)
    {
        if (!ValidRadio(s.Url)) { Error("HTTP / HTTPS • MP3"); return; }
        if (selectedRadio == null) Stop();
        else Release();
        using var session = new CancellationTokenSource();
        radioCancel = session;
        selectedRadio = s;
        nowOnAir = L("Łączenie…", "Connecting…");
        if (!IsTest) unbind ??= Integration.Bind(new WindowInteropHelper(this).Handle, Media);
        UpdateInfo();
        int retries = 0;
        try
        {
            while (session == radioCancel)
            {
                var since = System.Diagnostics.Stopwatch.StartNew();
                try
                {
                    await ReceiveRadio(s, session.Token);
                }
                catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException or InvalidDataException)
                {
                    if (session != radioCancel) return;
                }
                // A late completion from a previous connection must never stop its successor.
                if (session != radioCancel) return;
                if (output != null && since.Elapsed >= TimeSpan.FromSeconds(30)) retries = 0;
                var device = output;
                output = null;
                mixer = null;
                device?.Dispose();
                if (retries >= 3)
                {
                    SuspendRadio();
                    nowOnAir = L("Utracono połączenie. Naciśnij Play, aby ponowić.", "Disconnected. Press Play to retry.");
                    UpdateInfo();
                    return;
                }
                nowOnAir = L("Ponowne łączenie…", "Reconnecting…") + $" {retries + 1}/3";
                UpdateInfo();
                await Task.Delay(TimeSpan.FromSeconds(1 << retries++), session.Token);
            }
        }
        catch (Exception e)
        {
            if (session != radioCancel) return;
            SuspendRadio();
            Error(L("Nie udało się odtworzyć radia. ", "Radio playback failed. ") + e.Message);
        }
    }

    async Task ReceiveRadio(Station s, CancellationToken session)
    {
        using var attempt = CancellationTokenSource.CreateLinkedTokenSource(session);
        var ct = attempt.Token;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, s.Url);
            request.Headers.TryAddWithoutValidation("Icy-MetaData", "1");
            request.Headers.UserAgent.ParseAdd("Fala/2.1.1");
            using var reply = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            reply.EnsureSuccessStatusCode();
            int interval = 0;
            if (reply.Headers.TryGetValues("icy-metaint", out var values)) int.TryParse(values.FirstOrDefault(), out interval);
            using var streamIn = await reply.Content.ReadAsStreamAsync(ct);
            using var registration = ct.Register(streamIn.Dispose);
            using var icy = new RadioStream(streamIn, interval, text => Dispatcher.InvokeAsync(() =>
            {
                if (!ct.IsCancellationRequested) { nowOnAir = text; UpdateInfo(); }
            }));
            await Task.Run(() => icy.Decode(queue => Dispatcher.Invoke(() =>
            {
                if (ct.IsCancellationRequested) return;
                mixer = new Mixer(queue.ToSampleProvider()); ApplyEq(); UpdateVolume();
                var device = output = new WaveOutEvent();
                device.Init(mixer); device.Play();
                nowOnAir = "Radio • MP3"; Total.Text = "LIVE"; UpdateInfo();
            }), ct), ct);
        }
        finally { attempt.Cancel(); }
    }
}
