using Fala;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using Xunit;
using static Tests.Desktop;

namespace Tests;
[Trait("Category", "Radio")]
public class RadioTests
{
    [Fact]
    public Task Radio_recovery() => Radio(false);

    [Fact]
    public Task Radio_stall() => Radio(true);

    static Task Radio(bool stalled) => Run(async () =>
    {
        using var home = new TestHome();
        var p = Library.Expand("Sample/test.m3u8").Single();
        new Preferences { Volume = 0 }.Save();
        var restored = new MainWindow { ShowInTaskbar = false, Left = -8000, Top = -8000 };
        restored.Show();
        using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        using var lifetime = new CancellationTokenSource();
        int stall = 0;
        int connections = 0;
        var serve = Task.Run(async () =>
        {
            var bytes = File.ReadAllBytes(p);
            while (!lifetime.IsCancellationRequested)
            {
                try
                {
                    using var client = await listener.AcceptTcpClientAsync(lifetime.Token);
                    using var net = client.GetStream();
                    using var req = new StreamReader(net);
                    while (!string.IsNullOrEmpty(await req.ReadLineAsync(lifetime.Token)))
                    {
                    }
                    Interlocked.Increment(ref connections);
                    await net.WriteAsync(System.Text.Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: audio/mpeg\r\nConnection: close\r\n\r\n"));
                    // Each response expires after five seconds of decoded audio.
                    await net.WriteAsync(bytes);
                    if (Interlocked.Exchange(ref stall, 0) == 1)
                        await Task.Delay(10000, lifetime.Token);
                }
                catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { break; }
                catch (IOException) { }
            }
        });
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        void KeyPress(int key) => typeof(MainWindow).GetMethod("Media", flags).Invoke(restored, new object[] { key });
        bool Live() => ((TextBlock)restored.FindName("Total")).Text == "LIVE" &&
            (bool)typeof(MainWindow).GetProperty("Playing", flags).GetValue(restored);
        async Task<bool> WaitLive(int expected)
        {
            for (int i = 0; i < 80; i++)
            {
                if (Volatile.Read(ref connections) >= expected && Live())
                    return true;
                await Task.Delay(50);
            }
            return false;
        }
        try
        {
            typeof(MainWindow).GetMethod("Tune", flags).Invoke(restored, new object[] { new Station("Local", "http://" + listener.LocalEndpoint + "/test.mp3", false) });
            Check(await WaitLive(1), "HTTP radio");
            int before;
            if (stalled)
            {
                KeyPress(178);
                before = connections;
                stall = 1;
                KeyPress(179);
                await Task.Delay(13000);
                Check(await WaitLive(before + 2), "stalled HTTP reconnect");
                return;
            }
            KeyPress(179);
            await Task.Delay(5500);
            Check(!Live() && connections == 1, "radio stays paused");
            KeyPress(179);
            await Task.Delay(6500);
            Console.WriteLine($"After resume: playing={Live()}, connections={connections}");
            Check(await WaitLive(3), "live restart and recovery after EOF");
            KeyPress(178);
            before = connections;
            await Task.Delay(1200);
            Check(!Live() && connections == before, "media stop cancels radio");
            KeyPress(179);
            Check(await WaitLive(before + 1), "media play after stop");
            KeyPress(179);
            KeyPress(179);
            KeyPress(179);
            await Task.Delay(1500);
            Check(!Live(), "cancel while reconnecting");
            KeyPress(179);
            Check(await WaitLive(before + 2), "repeated Play/Pause");
        }
        finally
        {
            lifetime.Cancel();
            await serve.WaitAsync(TimeSpan.FromSeconds(5));
            restored.Close();
        }
    });
}
