using NAudio.Wave;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
namespace Fala;

public sealed class RadioStream(Stream source, int metaInterval, Action<string> title, CancellationTokenSource? timeout = null) : Stream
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
                var text = Encoding.UTF8.GetString(meta);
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
public partial class MainWindow
{
    CancellationTokenSource? radioCancel;
    BufferedWaveProvider? radioBuffer;
    async Task Logo(Station s, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(s.Logo))
            return;
        try
        {
            var data = await Network.Client.GetByteArrayAsync(s.Logo, ct);
            using var ms = new MemoryStream(data);
            var frame = System.Windows.Media.Imaging.BitmapFrame.Create(ms, System.Windows.Media.Imaging.BitmapCreateOptions.DelayCreation, System.Windows.Media.Imaging.BitmapCacheOption.None);
            if (!Track.ValidSize(frame.PixelWidth, frame.PixelHeight))
                return;
            ms.Position = 0;
            var logo = new System.Windows.Media.Imaging.BitmapImage();
            logo.BeginInit();
            logo.StreamSource = ms;
            logo.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            logo.DecodePixelWidth = 400;
            logo.EndInit();
            logo.Freeze();
            if (!ct.IsCancellationRequested)
            {
                Photo.Source = logo;
                Art.Visibility = Visibility.Collapsed;
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException) { if (!ct.IsCancellationRequested) Preferences.Log(e); }
    }
    Station? selectedRadio;
    string? station => selectedRadio?.Name;
    string? nowOnAir;
    static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(20) };
    static bool ValidRadio(string url) => Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" && uri.UserInfo == "";

    // A live source cannot be paused like a file. Keep the station and media keys,
    // but discard the HTTP connection, decoder and queued samples together.
    void SuspendRadio(bool stopped = false)
    {
        if (selectedRadio is not Station saved)
            return;
        Release();
        selectedRadio = saved;
        Elapsed.Text = "0:00";
        nowOnAir = stopped ? L("Zatrzymano", "Stopped") : L("Pauza", "Paused");
        Total.Text = "LIVE";
        UpdateInfo();
    }

    async Task<Station?> Alternative(Station s, CancellationToken ct)
    {
        bool Matches(Station x) => x.Name.Equals(s.Name, StringComparison.CurrentCultureIgnoreCase) && x.Country == s.Country && x.Url != s.Url;
        var candidate = lastPage?.Stations.FirstOrDefault(Matches);
        if (candidate != null)
            return candidate;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(4500);
        try
        {
            return (await RadioBrowser.Search(new(s.Name, s.Country, ""), limit.Token)).Stations.FirstOrDefault(Matches);
        }
        catch (Exception e) { if (!ct.IsCancellationRequested) Preferences.Log(e); return null; }
    }
    void StopFromKeyboard()
    {
        if (selectedRadio != null)
            SuspendRadio(true);
        else
            Stop();
    }

    async void Tune(Station s)
    {
        if (!External.Available && (s.Hls || s.Codec != "MP3"))
        {
            Error(L("Ta stacja wymaga FFmpeg.", "This station requires FFmpeg."));
            return;
        }
        if (!ValidRadio(s.Url))
        {
            Error("HTTP / HTTPS • MP3");
            return;
        }
        if (selectedRadio == null)
            Stop();
        else
            Release();
        using var session = new CancellationTokenSource();
        radioCancel = session;
        selectedRadio = s;
        Photo.Source = null;
        Art.Visibility = Visibility.Visible;
        _ = Logo(s, session.Token);
        prefs.Recent.RemoveAll(s.Matches);
        prefs.Recent.Insert(0, s);
        prefs.Recent = prefs.Recent.Take(40).ToList();
        nowOnAir = L("Łączenie…", "Connecting…");
        if (!IsTest)
            unbind ??= Integration.Bind(new WindowInteropHelper(this).Handle, Media);
        UpdateInfo();
        int retries = 0;
        try
        {
            while (session == radioCancel)
            {
                var since = System.Diagnostics.Stopwatch.StartNew();
                try
                {
                    var alt = retries == 2 && s.BrowserId != null ? await Alternative(s, session.Token) : null;
                    await ReceiveRadio(alt ?? s, session.Token);
                }
                catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException or InvalidDataException)
                {
                    if (session != radioCancel)
                        return;
                }
                // A late completion from a previous connection must never stop its successor.
                if (session != radioCancel)
                    return;
                if (output != null && since.Elapsed >= TimeSpan.FromSeconds(30))
                    retries = 0;
                var device = output;
                radioBuffer = null;
                Elapsed.Text = "0:00";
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
            if (session != radioCancel)
                return;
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
            void Ready(BufferedWaveProvider queue) => Dispatcher.Invoke(() =>
            {
                if (ct.IsCancellationRequested)
                    return;
                radioBuffer = queue;
                mixer = new Mixer(queue.ToSampleProvider());
                ApplyEq();
                UpdateVolume();
                var device = output = OpenDevice(mixer);
                device.PlaybackStopped += (_, e) => Dispatcher.InvokeAsync(() => { if (output == device && e.Exception != null) RecoverDevice(e.Exception); });
                device.Play();
                nowOnAir = "Radio • " + s.Quality;
                Total.Text = "LIVE";
                UpdateInfo();
            });
            if (s.Hls)
            {
                await External.Decode((sink, token) => Network.Hls(new Uri(s.Url), sink, token), Ready, ct);
                return;
            }
            using var request = new HttpRequestMessage(HttpMethod.Get, s.Url);
            request.Headers.TryAddWithoutValidation("Icy-MetaData", "1");
            request.Headers.UserAgent.ParseAdd("Fala/3.0.0");
            using var reply = await (s.BrowserId == null ? http : Network.Client).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            reply.EnsureSuccessStatusCode();
            int interval = 0;
            if (reply.Headers.TryGetValues("icy-metaint", out var values))
                int.TryParse(values.FirstOrDefault(), out interval);
            using var streamIn = await reply.Content.ReadAsStreamAsync(ct);
            using var registration = ct.Register(streamIn.Dispose);
            using var icy = new RadioStream(streamIn, interval, text => Dispatcher.InvokeAsync(() =>
            {
                if (!ct.IsCancellationRequested)
                {
                    nowOnAir = text;
                    var line = s.Name + "  •  " + text;
                    if (prefs.Air.FirstOrDefault() != line)
                        prefs.Air.Insert(0, line);
                    if (prefs.Air.Count > 200)
                        prefs.Air.RemoveAt(200);
                    UpdateInfo();
                }
            }), attempt);
            if (s.Codec != "MP3" || reply.Content.Headers.ContentType?.MediaType is "audio/aac" or "audio/aacp" or "audio/ogg")
                await External.Decode((sink, token) => Task.Run(() => icy.CopyTo(sink, 4096), token), Ready, ct);
            else
                await Task.Run(() => icy.Decode(Ready, ct), ct);
        }
        catch (Exception ex) when (ct.IsCancellationRequested && !session.IsCancellationRequested) { throw new IOException("Timeout", ex); }
        finally { attempt.Cancel(); }
    }
}
