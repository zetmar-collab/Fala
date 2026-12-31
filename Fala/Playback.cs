using System.Windows;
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
        var target = sleepItems > 0 ? null : !BookMode && !shuffle && prefs.Continuous && i >= 0 && tracks.Count > 0 && (i + 1 < tracks.Count || repeat) ? tracks[(i + 1) % tracks.Count] : null;
        // One repeated track is prepared like any other, so it loops without a gap.
        if (sleepItems == 0 && repeatOne && i >= 0 && !BookMode && prefs.Continuous)
            target = current;
        if (target != null && prefs.IsBook(target.Location))
            target = null;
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
            engine.Prepare(next, target == engine.Active.Song ? 0 : prefs.Crossfade);
        }
        catch (Exception e) { Preferences.Log(e); }
    }
    async void Advanced(Transition engine, Deck active)
    {
        if (stream != engine)
            return;
        CountTime();
        listening.Reset();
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
        CountRadioTime(true);
        seekTarget = null;
        radioBuffer = null;
        timeShift = null;
        recorder?.Dispose();
        recorder = null;
        var cancel = radioCancel;
        radioCancel = null;
        cancel?.Cancel();
        selectedRadio = null;
        CountTime();
        listening.Reset();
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
        pendingSeek = position < 0 && prefs.IsBook(t.Location) ? ResumePosition(t.Location) : Math.Max(0, position);
        try
        {
            current = t;
            Queue.SelectedItem = t;
            Queue.ScrollIntoView(t);
            UpdateInfo();
            var speed = prefs.SpeedFor(t.Location);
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
                if (e.Exception is DecodeException && current != null)
                    SkipBroken(current, e.Exception);
                else if (e.Exception != null)
                    RecoverDevice(e.Exception);
                else
                {
                    failed.Clear();
                    Step(1, true);
                }
            });
            syncing = true;
            Seek.Maximum = reader.TotalTime.TotalSeconds;
            Seek.Value = 0;
            syncing = false;
            Elapsed.Text = "0:00";
            Total.Text = Track.Time(Seek.Maximum);
            if (position > 0)
            {
                position = Math.Min(position, Math.Max(0, Seek.Maximum - .2));
                engine.Seek(TimeSpan.FromSeconds(position));
                syncing = true;
                Seek.Value = position;
                syncing = false;
                Elapsed.Text = Track.Time(position);
            }
            PrepareNext();
            if (playNow)
                device.Play();
            BindMedia();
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
        catch (Exception ex) { if (current != t || gen != plan && reader == null) return; if (reader == null || ex is DecodeException) SkipBroken(t, ex, reader == null ? pendingPlay : playNow); else RecoverDevice(ex, playNow); }
    }
    void SkipBroken(Track t, Exception ex, bool playNow = true)
    {
        Preferences.Log(ex);
        skipped++;
        failed.Add(t);
        t.MarkFailed();
        Stop();
        var generation = plan;
        if (!tracks.Contains(t) || failed.Count >= tracks.Count)
            return;
        Track? next = t;
        for (int n = 0; n < tracks.Count && next != null && failed.Contains(next); n++)
            next = history.Next(tracks, next, 1, shuffle, repeat, true);
        if (next != null && failed.Contains(next))
            next = null;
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
    async void Step(int delta, bool auto = false)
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
        if (auto && current != null && Preferences.Under(current.Location, Preferences.PodcastFolder))
            prefs.FinishEpisode(current.Location);
        bool sleep = auto && sleepItems > 0 && --sleepItems == 0;
        if (auto && repeatOne && !sleep && current != null)
        {
            Start(current, true, 0);
            return;
        }
        var next = history.Next(tracks, current, delta, shuffle, repeat, auto);
        if (next == null || sleep)
        {
            var finished = current?.Location;
            Stop();
            if (auto && finished != null && prefs.BookOf(finished) is BookInfo book)
            {
                int stoppedAt = plan;
                try
                {
                    var last = await Task.Run(() => Library.Expand(book.Folder, sorted: false)
                        .OrderBy(path => path, Library.Natural).ThenBy(path => path, StringComparer.Ordinal).LastOrDefault());
                    if (stoppedAt == plan && !closed && prefs.Shelf.Contains(book) &&
                        string.Equals(last, finished, StringComparison.OrdinalIgnoreCase))
                    {
                        prefs.BookFiles.Remove(book.Folder);
                        prefs.Positions[finished] = 0;
                        book.Finished = true;
                        Changed();
                    }
                }
                catch (Exception ex) { Preferences.Log(ex); }
            }
            if (current == null && station == null)
                Queue.SelectedIndex = 0;
            return;
        }
        Start(next);
    }

}
