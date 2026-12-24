using System.Windows;
using System.Windows.Interop;
using NAudio.Wave;
namespace Fala;

public partial class MainWindow
{
    async void PrepareNext()
    {

        var engine = stream;
        if (engine == null || current == null) return;
        int i = tracks.IndexOf(current);
        var target = !shuffle && prefs.Continuous && i >= 0 && tracks.Count > 0 && (i + 1 < tracks.Count || repeat) ? tracks[(i + 1) % tracks.Count] : null;
        if (target == scheduled && target != null) return;
        int rev = ++plan;
        scheduled = target; engine.Prepare(null, 0);
        if (target == null) return;
        try
        {
            var next = await Task.Run(() => new Deck(target));
            if (rev != plan || stream != engine || engine.Active != reader) { next.Dispose(); return; }
            engine.Prepare(next, prefs.Crossfade);
        }
        catch (Exception e) { Preferences.Log(e); }
    }
    async void Advanced(Transition engine, Deck active)
    {
        if (stream != engine) return;
        CountTime(); counted = false; reader = active; current = active.Song; scheduled = null; PrepareNext();
        Queue.SelectedItem = current; Queue.ScrollIntoView(current);
        syncing = true; Seek.Maximum = reader.TotalTime.TotalSeconds; Seek.Value = reader.CurrentTime.TotalSeconds; syncing = false;
        Total.Text = Track.Time(Seek.Maximum); UpdateInfo(); Photo.Source = null; Art.Visibility = Visibility.Visible;
        var art = await Task.Run(current.Cover);
        if (reader == active && art != null) { Photo.Source = art; Art.Visibility = Visibility.Collapsed; }
    }
    void Release()
    {
        var cancel = radioCancel; radioCancel = null; cancel?.Cancel(); selectedRadio = null; CountTime(); counted = false; var old = output; output = null;
        var audio = stream; stream = null; scheduled = null; plan++; old?.Dispose(); audio?.Dispose(); reader = null; mixer = null;
    }
    void Stop()
    {
        Release(); unbind?.Invoke(); unbind = null; current = null; Photo.Source = null; Art.Visibility = Visibility.Visible;
        Seek.Value = 0; Elapsed.Text = Total.Text = "0:00"; UpdateInfo();
    }
    async void Start(Track t, bool playNow = true, double position = 0)
    {
        Release();
        try
        {
            current = t; Queue.SelectedItem = t; Queue.ScrollIntoView(t);
            reader = new Deck(t);
            var engine = stream = new Transition(reader);
            engine.Changed += active => Dispatcher.InvokeAsync(() => Advanced(engine, active));
            mixer = new Mixer(engine); ApplyEq(); UpdateVolume();
            var device = output = new WaveOutEvent { DesiredLatency = 120 };
            device.Init(mixer);
            device.PlaybackStopped += (_, e) => Dispatcher.InvokeAsync(() =>
            {
                if (device != output) return;
                if (e.Exception != null) { SkipBroken(current ?? t, e.Exception); } else { failed.Clear(); Step(1, true); }
            });
            Seek.Maximum = reader.TotalTime.TotalSeconds; Seek.Value = 0; Elapsed.Text = "0:00"; Total.Text = Track.Time(Seek.Maximum);
            if (position > 0) Seek.Value = Math.Min(position, Math.Max(0, Seek.Maximum - .2));
            PrepareNext(); if (playNow) device.Play();
            if (!IsTest) unbind ??= Integration.Bind(new WindowInteropHelper(this).Handle, Media);
            Photo.Source = null; Art.Visibility = Visibility.Visible; UpdateInfo();
            var cover = await Task.Run(t.Cover);
            if (device == output && cover != null) { Photo.Source = cover; Art.Visibility = Visibility.Collapsed; }
        }
        catch (Exception ex) { SkipBroken(t, ex); }
    }
    void SkipBroken(Track t, Exception ex)
    {
        Preferences.Log(ex); skipped++; failed.Add(t); t.MarkFailed();
        int i = tracks.IndexOf(t);
        Stop();
        if (i < 0 || failed.Count >= tracks.Count) return;
        Track? next = null;
        for (int n = 1; n < tracks.Count && (repeat || i + n < tracks.Count); n++)
        {
            var item = tracks[(i + n) % tracks.Count]; if (!failed.Contains(item)) { next = item; break; }
        }
        if (next != null) Dispatcher.InvokeAsync(() => { if (!closed && current == null && station == null && tracks.Contains(next)) Start(next); });
    }
    void Toggle()
    {
        if (selectedRadio is Station saved)
        {
            if (radioCancel == null) Tune(saved);
            else SuspendRadio();
            return;
        }
        if (output == null) { if (tracks.Count == 0) Open(); else Start(Queue.SelectedItem as Track ?? tracks[0]); }
        else { if (Playing) output.Pause(); else output.Play(); UpdateInfo(); }
    }
    void Step(int delta, bool auto = false)
    {
        if (tracks.Count == 0) return;
        var next = history.Next(tracks, current, delta, shuffle, repeat, auto);
        if (next == null) { Stop(); Queue.SelectedIndex = 0; return; }
        Start(next);
    }

}
