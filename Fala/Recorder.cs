using System.IO;
using System.Text.RegularExpressions;
namespace Fala;

// Saves the station's own data without decoding it again. Songs are split only where the format allows it.
internal sealed class RadioRecorder(string root, string station, Action<Exception> failed, long limit = 4_000_000_000, long reserve = 1_000_000_000) : IDisposable
{
    public string Folder { get; } = Path.Combine(root, Safe(station));
    readonly object gate = new();
    FileStream? file;
    string ext = "";
    string? title;
    long total, checkedAt = -1;
    bool done;
    public bool HasData
    {
        get
        {
            lock (gate)
                return total > 0;
        }
    }
    bool Splits => ext is ".mp3" or ".aac";

    static string Safe(string name)
    {
        name = Regex.Replace(name, @"[\x00-\x1f<>:""/\\|?*]", "_").Trim();
        name = name[..Math.Min(name.Length, 100)].TrimEnd('.', ' ');
        return name.Length == 0 ? "Radio" : Regex.IsMatch(name, @"^(CON|PRN|AUX|NUL|COM\d|LPT\d)(\.|$)", RegexOptions.IgnoreCase) ? "_" + name : name;
    }
    string Free(string name)
    {
        var path = Path.Combine(Folder, name + ext);
        for (int i = 2; File.Exists(path); i++)
            path = Path.Combine(Folder, $"{name} ({i}){ext}");
        return path;
    }
    public void Title(string text)
    {
        lock (gate)
        {
            if (done || text == title)
                return;
            // The first title names the file already being written.
            if (title != null && Splits)
                Finish();
            title = text;
        }
    }
    public void Write(string kind, ReadOnlySpan<byte> data)
    {
        lock (gate)
        {
            if (done || data.Length == 0)
                return;
            try
            {
                if (file != null && kind != ext)
                    Finish();
                if (total + data.Length > limit)
                    throw new IOException($"{limit / 1e9:0.#} GB");
                if (checkedAt < 0 || total - checkedAt > 8_000_000)
                {
                    checkedAt = total;
                    if (!Folder.StartsWith(@"\\") && new DriveInfo(Path.GetPathRoot(Path.GetFullPath(Folder))!).AvailableFreeSpace < reserve)
                        throw new IOException($"< {reserve / 1e9:0.#} GB");
                }
                if (file == null)
                {
                    ext = kind;
                    Directory.CreateDirectory(Folder);
                    file = new FileStream(Free(Safe(station) + DateTime.Now.ToString(" yyyy-MM-dd HH-mm-ss")), FileMode.CreateNew, FileAccess.Write, FileShare.Read);
                }
                file.Write(data);
                total += data.Length;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                done = true;
                Finish();
                failed(e);
            }
        }
    }
    void Finish()
    {
        if (file == null)
            return;
        var path = file.Name;
        try
        {
            file.Dispose();
            if (title != null && Splits)
                File.Move(path, Free(Safe(title)));
        }
        // The recording stays under its first name.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Preferences.Log(e); }
        file = null;
    }
    public void Dispose()
    {
        lock (gate)
        {
            done = true;
            Finish();
        }
    }
}

// Passes data on and shows a copy to the recorder.
internal sealed class Tee(Stream target, Action<ReadOnlyMemory<byte>> copy) : Stream
{
    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => throw new NotSupportedException();
    public override long Position
    {
        get => throw new NotSupportedException(); set => throw new NotSupportedException();
    }
    public override void Flush() => target.Flush();
    public override Task FlushAsync(CancellationToken ct) => target.FlushAsync(ct);
    public override int Read(byte[] b, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] b, int offset, int count)
    {
        copy(b.AsMemory(offset, count));
        target.Write(b, offset, count);
    }
    public override ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken ct = default)
    {
        copy(data);
        return target.WriteAsync(data, ct);
    }
    public override Task WriteAsync(byte[] b, int offset, int count, CancellationToken ct) => WriteAsync(b.AsMemory(offset, count), ct).AsTask();
}

public partial class MainWindow
{
    RadioRecorder? recorder;
    System.Windows.Controls.Button recordButton = null!;
    string? airTitle;
    void ToggleRecording()
    {
        if (recorder is { } running)
        {
            StopRecording();
            if (!IsTest)
                Error(running.HasData ? L("Nagranie zapisano w ", "Recording saved in ") + running.Folder :
                    L("Stacja nie przesłała jeszcze dźwięku.", "The station has not sent any audio yet."));
            return;
        }
        StartRecording();
    }
    void StartRecording()
    {
        if (recorder != null || radioCancel == null || selectedRadio is not Station s)
            return;
        var next = new RadioRecorder(Preferences.Recordings, s.Name, e => Dispatcher.InvokeAsync(() =>
        {
            Preferences.Log(e);
            StopRecording();
            Error(L("Zatrzymano nagrywanie: ", "Recording stopped: ") + e.Message);
        }));
        if (airTitle != null)
            next.Title(airTitle);
        recorder = next;
        UpdateInfo();
    }
    void StopRecording()
    {
        recorder?.Dispose();
        recorder = null;
        UpdateInfo();
    }
}
