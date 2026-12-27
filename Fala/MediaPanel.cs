using System.IO;
using System.Windows.Media.Imaging;
using Windows.Media;
using Windows.Storage.Streams;
namespace Fala;

internal enum MediaState
{
    Stopped, Playing, Paused, Changing
}

// The Windows media panel: lock screen, volume flyout, headset buttons and media keys.
internal sealed class MediaPanel : IDisposable
{
    readonly SystemMediaTransportControls controls;
    InMemoryRandomAccessStream? picture;
    (string, string, string, BitmapSource?)? shown;
    public MediaPanel(nint window, Action<SystemMediaTransportControlsButton> pressed, Action<double> seek)
    {
        controls = SystemMediaTransportControlsInterop.GetForWindow(window);
        controls.IsEnabled = controls.IsPlayEnabled = controls.IsPauseEnabled = controls.IsStopEnabled = controls.IsNextEnabled = controls.IsPreviousEnabled = true;
        controls.ButtonPressed += (_, e) => pressed(e.Button);
        controls.PlaybackPositionChangeRequested += (_, e) => seek(e.RequestedPlaybackPosition.TotalSeconds);
    }
    public void State(MediaState state)
    {
        var status = state switch
        {
            MediaState.Playing => MediaPlaybackStatus.Playing,
            MediaState.Paused => MediaPlaybackStatus.Paused,
            MediaState.Changing => MediaPlaybackStatus.Changing,
            _ => MediaPlaybackStatus.Stopped
        };
        if (controls.PlaybackStatus != status)
            controls.PlaybackStatus = status;
    }
    public void Show(string title, string artist, string album, BitmapSource? cover)
    {
        if (shown == (title, artist, album, cover))
            return;
        shown = (title, artist, album, cover);
        var display = controls.DisplayUpdater;
        display.ClearAll();
        display.Type = MediaPlaybackType.Music;
        display.MusicProperties.Title = title;
        display.MusicProperties.Artist = artist;
        display.MusicProperties.AlbumTitle = album;
        picture?.Dispose();
        picture = null;
        if (cover != null)
        {
            var encoder = new JpegBitmapEncoder { QualityLevel = 85 };
            encoder.Frames.Add(BitmapFrame.Create(cover));
            picture = new InMemoryRandomAccessStream();
            using var memory = new MemoryStream();
            encoder.Save(memory);
            // Closing this wrapper would close the picture as well.
            var stream = picture.AsStreamForWrite();
            stream.Write(memory.GetBuffer(), 0, (int)memory.Length);
            stream.Flush();
            picture.Seek(0);
            display.Thumbnail = RandomAccessStreamReference.CreateFromStream(picture);
        }
        display.Update();
    }
    public void Timeline(double position, double length) => controls.UpdateTimelineProperties(new()
    {
        StartTime = TimeSpan.Zero,
        MinSeekTime = TimeSpan.Zero,
        Position = TimeSpan.FromSeconds(Math.Clamp(position, 0, length)),
        EndTime = TimeSpan.FromSeconds(length),
        MaxSeekTime = TimeSpan.FromSeconds(length)
    });
    public void Dispose()
    {
        controls.DisplayUpdater.ClearAll();
        controls.DisplayUpdater.Update();
        controls.IsEnabled = false;
        picture?.Dispose();
    }
}

public partial class MainWindow
{
    MediaPanel? media;
    DateTime nextTimeline;
    void BindMedia()
    {
        if (IsTest || unbind != null)
            return;
        var window = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        try
        {
            var panel = media = new MediaPanel(window, x => Dispatcher.InvokeAsync(() => MediaButton(x)), x => Dispatcher.InvokeAsync(() => { if (reader != null) Seek.Value = x; }));
            unbind = () => { media = null; panel.Dispose(); };
        }
        catch (Exception e)
        {
            // Without the panel fall back to global hot keys.
            Preferences.Log(e);
            media = null;
            unbind = Integration.Bind(window, Media);
        }
        PushMedia();
    }
    void MediaButton(SystemMediaTransportControlsButton button)
    {
        switch (button)
        {
            case SystemMediaTransportControlsButton.Next:
                Media(176);
                break;
            case SystemMediaTransportControlsButton.Previous:
                Media(177);
                break;
            case SystemMediaTransportControlsButton.Stop:
                Media(178);
                break;
            case SystemMediaTransportControlsButton.Play when !Active:
            case SystemMediaTransportControlsButton.Pause when Active:
                Media(179);
                break;
        }
    }
    bool Active => Playing || radioCancel != null || current != null && output == null && pendingPlay;
    void PushMedia()
    {
        if (media == null)
            return;
        try
        {
            media.State(Playing ? MediaState.Playing : Active ? MediaState.Changing : MediaState.Paused);
            media.Show(Song.Text, station == null ? Artist.Text : nowOnAir ?? "", current?.Album ?? "", Photo.Source as BitmapSource);
            if (reader != null && DateTime.UtcNow >= nextTimeline)
            {
                nextTimeline = DateTime.UtcNow.AddSeconds(4);
                media.Timeline(Seek.Value, reader.TotalTime.TotalSeconds);
            }
        }
        catch (Exception e) { Preferences.Log(e); unbind?.Invoke(); unbind = null; }
    }
}
