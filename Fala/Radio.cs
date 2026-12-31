using NAudio.Wave;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
namespace Fala;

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
            if (Track.Decode(data) is not { } logo)
                return;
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
        airTitle = null;
        nowOnAir = L("Łączenie…", "Connecting…");
        BindMedia();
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
                timeShift = null;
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

    Task ReceiveRadio(Station s, CancellationToken session) => RadioReceiver.Receive(s, (queue, ct) => Dispatcher.Invoke(() =>
    {
        if (ct.IsCancellationRequested)
            return;
        radioBuffer = queue;
        timeShift = new RadioTimeShift(queue.ToSampleProvider());
        mixer = new Mixer(timeShift);
        ApplyEq();
        UpdateVolume();
        var device = output = OpenDevice(mixer);
        device.PlaybackStopped += (_, e) => Dispatcher.InvokeAsync(() => { if (output == device && e.Exception != null) RecoverDevice(e.Exception); });
        device.Play();
        nowOnAir = "Radio • " + s.Quality;
        Total.Text = "LIVE";
        UpdateInfo();
    }), (text, ct) => Dispatcher.InvokeAsync(() =>
    {
        if (ct.IsCancellationRequested)
            return;
        nowOnAir = airTitle = text;
        var line = s.Name + "  •  " + text;
        if (prefs.Air.FirstOrDefault() != line)
            prefs.Air.Insert(0, line);
        if (prefs.Air.Count > 200)
            prefs.Air.RemoveAt(200);
        UpdateInfo();
    }), session, () => recorder);
}
