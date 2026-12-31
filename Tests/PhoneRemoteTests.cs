using Fala;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using Xunit;
using ZXing;
using ZXing.Common;

namespace Tests;

public class PhoneRemoteTests
{
    [Fact, Trait("Category", "Desktop")]
    public Task Panel_answers_while_the_browser_has_an_idle_connection() => Desktop.Run(async () =>
    {
        using var home = new TestHome();
        var window = new MainWindow();
        using var stop = new CancellationTokenSource();
        IPAddress address = IPAddress.TryParse(Environment.GetEnvironmentVariable("FALA_PHONE_TEST_IP"), out var local) ? local : IPAddress.Loopback;
        using var listener = new TcpListener(address, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        const string code = "1234567890ABCDEF";
        var server = window.ServePhone(listener, code, stop.Token);
        try
        {
            using var idle = new TcpClient();
            await idle.ConnectAsync(address, port);
            using var client = new HttpClient(new HttpClientHandler { UseProxy = false })
            {
                BaseAddress = new Uri($"http://{address}:{port}/"),
                Timeout = TimeSpan.FromSeconds(2)
            };
            string html = await client.GetStringAsync("/?from=qr");
            Assert.Contains("<title>Fala</title>", html);
            Assert.Contains("Pokaż kod", html);
            Assert.DoesNotContain(code, html);
            client.DefaultRequestHeaders.Add("X-Fala-Code", "0000000000000000");
            using var rejected = await client.PostAsync("api/pair", null);
            Assert.Equal(HttpStatusCode.Forbidden, rejected.StatusCode);
            Assert.Contains("invalid_code", await rejected.Content.ReadAsStringAsync());
            client.DefaultRequestHeaders.Remove("X-Fala-Code");
            client.DefaultRequestHeaders.Add("X-Fala-Code", code);
            // Pairing can succeed even while the WPF dispatcher is temporarily busy.
            using var paired = client.PostAsync("api/pair", null).GetAwaiter().GetResult();
            Assert.Equal(HttpStatusCode.OK, paired.StatusCode);
            Assert.Contains("\"connected\":true", await paired.Content.ReadAsStringAsync());
            using var allowed = await client.PostAsync("api/state", null);
            Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
            Assert.Contains("\"queue\"", await allowed.Content.ReadAsStringAsync());
        }
        finally
        {
            stop.Cancel();
            listener.Stop();
            await server;
            window.Close();
        }
    });

    [Theory]
    [InlineData("http://10.0.0.2:5012/")]
    [InlineData("http://192.168.100.200:65535/")]
    public void Phone_qr_decodes_to_the_panel_url(string url)
    {
        var bitmap = MainWindow.CreatePhoneQr(url);
        var pixels = new byte[bitmap.PixelWidth * bitmap.PixelHeight];
        bitmap.CopyPixels(pixels, bitmap.PixelWidth, 0);
        var source = new RGBLuminanceSource(pixels, bitmap.PixelWidth, bitmap.PixelHeight, RGBLuminanceSource.BitmapFormat.Gray8);
        var reader = new BarcodeReaderGeneric
        {
            Options = new DecodingOptions { PossibleFormats = [BarcodeFormat.QR_CODE] }
        };
        Assert.Equal(url, reader.Decode(source)?.Text);
    }
}
