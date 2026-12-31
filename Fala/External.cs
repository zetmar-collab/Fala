using System.Diagnostics;
using System.IO;
using System.Globalization;
using NAudio.Wave;
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Tests")]
namespace Fala;

internal static class External
{
    static string? Locate(string name) => new[] { AppContext.BaseDirectory }.Concat((Environment.GetEnvironmentVariable("PATH") ?? "").Split(';')).Where(Path.IsPathFullyQualified).Select(x => Path.Combine(x, name + ".exe")).FirstOrDefault(File.Exists);
    static readonly string? ff = Locate("ffmpeg"), probe = Locate("ffprobe");
    public static bool Available => ff != null;
    internal static bool ProbeAvailable => probe != null;
    public static string Codec(string url) => Path.GetExtension(new Uri(url).AbsolutePath).ToLowerInvariant() switch { ".m3u8" => "HLS", ".aac" or ".aacp" => "AAC", ".opus" => "OPUS", ".ogg" => "OGG", _ => "MP3" };
    static Process Run(string? exe, bool pipe, params string[] args)
    {
        var info = new ProcessStartInfo(exe ?? throw new IOException("FFmpeg / FFprobe")) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = pipe, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var arg in args)
            info.ArgumentList.Add(arg);
        var proc = Process.Start(info) ?? throw new IOException("FFmpeg");
        proc.BeginErrorReadLine();
        return proc;
    }
    public static void End(Process p)
    {
        try
        {
            if (!p.HasExited)
                p.Kill();
        }
        catch (InvalidOperationException) { }
        catch (System.ComponentModel.Win32Exception e) { Preferences.Log(e); }
    }
    public static string Probe(string path, bool chapters = false)
    {
        using var p = Run(probe, false, "-v", "error", "-protocol_whitelist", "file", "-show_entries", chapters ? "chapter=start_time:chapter_tags=title" : "format=duration", "-of", chapters ? "json" : "default=nw=1:nk=1", path);
        var text = p.StandardOutput.ReadToEndAsync();
        if (!p.WaitForExit(6000))
        {
            End(p);
            throw new IOException("FFprobe");
        }
        return text.GetAwaiter().GetResult();
    }
    public static Process Start(string? path, double pos = 0) => Run(ff, path == null, "-v", "error", "-nostdin", "-protocol_whitelist", path == null ? "pipe" : "file", "-analyzeduration", "1000000", "-probesize", "65536", "-ss", pos.ToString(CultureInfo.InvariantCulture), "-i", path ?? "pipe:0", "-map", "0:a:0", "-ac", "2", "-ar", "44100", "-f", "f32le", "pipe:1");
    public static async Task Decode(Func<Stream, CancellationToken, Task> feed, Action<BufferedWaveProvider> ready, CancellationToken ct)
    {
        using var p = Start(null);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        using var reg = stop.Token.Register(() => End(p));
        async Task Pump()
        {
            try
            {
                await feed(p.StandardInput.BaseStream, stop.Token);
            }
            catch (Exception e) { if (!stop.IsCancellationRequested) Preferences.Log(e); }
            finally { try { p.StandardInput.Close(); } catch { } }
        }
        var pump = Pump();
        var queue = new BufferedWaveProvider(WaveFormat.CreateIeeeFloatWaveFormat(44100, 2)) { BufferDuration = TimeSpan.FromSeconds(6) };
        byte[] block = new byte[16384];
        bool started = false;
        try
        {
            while (true)
            {
                while (queue.BufferedDuration.TotalSeconds > 4)
                    await Task.Delay(60, ct);
                stop.CancelAfter(15000);
                int n = await p.StandardOutput.BaseStream.ReadAtLeastAsync(block, block.Length, false, stop.Token);
                stop.CancelAfter(-1);
                if (n == 0)
                    break;
                queue.AddSamples(block, 0, n);
                if (!started && queue.BufferedDuration.TotalSeconds > .4)
                {
                    ready(queue);
                    started = true;
                }
            }
            if (!started)
                throw new IOException("FFmpeg");
            while (queue.BufferedBytes > 0)
                await Task.Delay(60, ct);
        }
        catch (OperationCanceledException e) { throw new IOException("FFmpeg", e); }
        finally { stop.Cancel(); await Task.WhenAny(pump, Task.Delay(300)); }
    }
}
internal sealed class PipeAudio : WaveStream
{
    readonly string path; Process? process; long position;
    public override WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(44100, 2);
    public override long Length
    {
        get;
    }
    public PipeAudio(string file)
    {
        path = Path.GetFullPath(file);
        if (!double.TryParse(External.Probe(path), CultureInfo.InvariantCulture, out double seconds) || !(seconds > 0 && seconds < 1e8))
            throw new InvalidDataException();
        Length = (long)(seconds * 44100) * 8;
    }
    public override long Position
    {
        get => position; set
        {
            ClosePipe();
            position = Math.Clamp(value, 0, Length) / 8 * 8;
        }
    }
    void ClosePipe()
    {
        if (process != null)
        {
            External.End(process);
            process.Dispose();
            process = null;
        }
    }
    public override int Read(byte[] b, int offset, int count)
    {
        process ??= External.Start(path, position / 352800d);
        int n = process.StandardOutput.BaseStream.ReadAtLeast(b.AsSpan(offset, count), count, false);
        if (n == 0 && position == 0)
            throw new InvalidDataException();
        position += n;
        return n;
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing)
            ClosePipe();
        base.Dispose(disposing);
    }
}
