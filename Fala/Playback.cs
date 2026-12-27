using System.Windows;
using System.Windows.Interop;
using NAudio.Wave;
namespace Fala;

public partial class MainWindow
{
    async void PrepareNext()
    {

        var engine = stream;
        if (engine == null || current == null)
            return;
        int i = tracks.IndexOf(current);
        var target = !prefs.Books && !shuffle && prefs.Continuous && i >= 0 && tracks.Count > 0 && (i + 1 < tracks.Count || repeat) ? tracks[(i + 1) % tracks.Count] : null;
        if (target == scheduled && target != null)
            return;
        int rev = ++plan;
        scheduled = target;
        engine.Prepare(null, 0);
        if (target == null)
            return;
        try
        {
            var next = await Task.Run(() => new Deck(target));
            if (rev != plan || stream != engine || engine.Active != reader)
            {
                next.Dispose();
                return;
            }
            engine.Prepare(next, prefs.Crossfade);
        }
        catch (Exception e) { Preferences.Log(e); }
    }
    async void Advanced(Transition engine, Deck active)
    {
        if (stream != engine)
            return;
        CountTime();
        counted = false;
        reader = active;
        current = active.Song;
        scheduled = null;
        PrepareNext();
        Queue.SelectedItem = current;
        Queue.ScrollIntoView(current);
        syncing = true;
        Seek.Maximum = reader.TotalTime.TotalSeconds;
        Seek.Value = reader.CurrentTime.TotalSeconds;
        syncing = false;
        Total.Text = Track.Time(Seek.Maximum);
        UpdateInfo();
        Photo.Source = null;
        Art.Visibility = Visibility.Visible;
        var art = await Task.Run(current.Cover);
        if (reader == active && art != null)
        {
            Photo.Source = art;
            Art.Visibility = Visibility.Collapsed;
        }
    }
    void Release()
    {
        RememberBook();
        if (prefs.Books && reader != null && current != null)
            prefs.Positions[current.Location] = Seek.Maximum - Seek.Value < 1 ? 0 : Seek.Value;
        radioBuffer = null;
        var cancel = radioCancel;
        radioCancel = null;
        cancel?.Cancel();
        selectedRadio = null;
        CountTime();
        counted = false;
        var old = output;
        output = null;
        var audio = stream;
        stream = null;
        scheduled = null;
        plan++;
        old?.Dispose();
        audio?.Dispose();
        reader = null;
        mixer = null;
    }
    void Stop()
    {
        Release();
        unbind?.Invoke();
        unbind = null;
        current = null;
        Photo.Source = null;
        Art.Visibility = Visibility.Visible;
        Seek.Value = 0;
        Elapsed.Text = Total.Text = "0:00";
        UpdateInfo();
    }
    bool pendingPlay;
    double pendingSeek;
    void Start(Track t, bool playNow = true, double position = -1) => _ = LoadSong(t, playNow, position);
    async Task LoadSong(Track t, bool playNow, double position)
    {
        Release();
        var gen = plan;
        pendingPlay = playNow;
        pendingSeek = position < 0 && prefs.Books ? prefs.Positions.GetValueOrDefault(t.Location) : Math.Max(0, position);
        try
        {
            current = t;
            Queue.SelectedItem = t;
            Queue.ScrollIntoView(t);
            UpdateInfo();
            var speed = prefs.Books ? prefs.Speed : 1;
            var deck = await Task.Run(() => new Deck(t, speed));
            if (gen != plan || closed)
            {
                deck.Dispose();
                return;
            }
            reader = deck;
            position = pendingSeek;
            playNow = pendingPlay;
            var engine = stream = new Transition(reader);
            engine.Changed += active => Dispatcher.InvokeAsync(() => Advanced(engine, active));
            mixer = new Mixer(engine);
            ApplyEq();
            UpdateVolume();
            var device = output = OpenDevice(mixer);
            device.PlaybackStopped += (_, e) => Dispatcher.InvokeAsync(() =>
            {
                if (device != output)
                    return;
                if (e.Exception != null)
                {
                    RecoverDevice(e.Exception);
                }
                else
                {
                    failed.Clear();
                    Step(1, true);
                }
            });
            Seek.Maximum = reader.TotalTime.TotalSeconds;
            Seek.Value = 0;
            Elapsed.Text = "0:00";
            Total.Text = Track.Time(Seek.Maximum);
            if (position > 0)
                Seek.Value = Math.Min(position, Math.Max(0, Seek.Maximum - .2));
            PrepareNext();
            if (playNow)
                device.Play();
            if (!IsTest)
                unbind ??= Integration.Bind(new WindowInteropHelper(this).Handle, Media);
            Photo.Source = null;
            Art.Visibility = Visibility.Visible;
            UpdateInfo();
            var cover = await Task.Run(t.Cover);
            if (device == output && cover != null)
            {
                Photo.Source = cover;
                Art.Visibility = Visibility.Collapsed;
            }
        }
        catch (Exception ex) { if (current != t || gen != plan && reader == null) return; if (reader == null) SkipBroken(t, ex, pendingPlay); else RecoverDevice(ex, playNow); }
    }
    void SkipBroken(Track t, Exception ex, bool playNow = true)
    {
        Preferences.Log(ex);
        skipped++;
        failed.Add(t);
        t.MarkFailed();
        int i = tracks.IndexOf(t);
        Stop();
        var generation = plan;
        if (i < 0 || failed.Count >= tracks.Count)
            return;
        Track? next = null;
        for (int n = 1; n < tracks.Count && (repeat || i + n < tracks.Count); n++)
        {
            var item = tracks[(i + n) % tracks.Count];
            if (!failed.Contains(item))
            {
                next = item;
                break;
            }
        }
        if (next != null)
            Dispatcher.InvokeAsync(() => { if (generation == plan && !closed && current == null && station == null && tracks.Contains(next)) Start(next, playNow); });
    }
    void Toggle()
    {
        if (selectedRadio is Station saved)
        {
            if (radioCancel == null)
                Tune(saved);
            else
                SuspendRadio();
            return;
        }
        if (output == null && current != null)
        {
            pendingPlay = !pendingPlay;
            UpdateInfo();
            return;
        }
        if (output == null)
        {
            if (tracks.Count == 0)
                Open();
            else
                Start(Queue.SelectedItem as Track ?? tracks[0]);
        }
        else
        {
            try
            {
                if (Playing)
                    output.Pause();
                else
                    output.Play();
                UpdateInfo();
            }
            catch (Exception e) { RecoverDevice(e); }
        }
    }
    void Step(int delta, bool auto = false)
    {
        if (selectedRadio is Station st)
        {
            var fav = prefs.Stations.Where(x => x.Star).ToList();
            if (fav.Count == 0)
                return;
            int idx = fav.FindIndex(st.Matches);
            Tune(fav[idx < 0 ? (delta > 0 ? 0 : fav.Count - 1) : (idx + delta + fav.Count) % fav.Count]);
            return;
        }
        if (tracks.Count == 0)
            return;
        var next = history.Next(tracks, current, delta, shuffle, repeat, auto);
        if (next == null)
        {
            var finished = current?.Location;
            Stop();
            if (auto && finished != null && prefs.BookFiles.GetValueOrDefault(prefs.LastBookFolder) == finished)
            {
                prefs.BookFiles.Remove(prefs.LastBookFolder);
                prefs.Positions[finished] = 0;
            }
            Queue.SelectedIndex = 0;
            return;
        }
        Start(next);
    }

}
