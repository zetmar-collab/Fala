using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
namespace Fala;

internal static class Network
{
    internal static bool Public(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6)
            ip = ip.MapToIPv4();
        var b = ip.GetAddressBytes();
        if (b.Length == 16)
            return b[0] is >= 32 and <= 63 && !(b[0] == 32 && (b[1] == 2 || b[1] == 1 && (b[2] == 0 || b[2] == 13 && b[3] == 184)));
        return !(b[0] is 0 or 10 or 127 or >= 224 || b[0] == 100 && b[1] is >= 64 and <= 127 ||
            b[0] == 192 && b[1] is 168 or 0 || b[0] == 198 && b[1] is 18 or 19 ||
            b[0] == 172 && b[1] is >= 16 and <= 31 || b[0] == 169 && b[1] == 254);
    }
    public static readonly HttpClient Client = Create();
    static HttpClient Create()
    {
        var handler = new SocketsHttpHandler
        {
            UseProxy = false,
            UseCookies = false,
            MaxAutomaticRedirections = 5,
            ConnectCallback = async (ctx, ct) =>
            {
                var ep = ctx.DnsEndPoint;
                foreach (var ip in await Dns.GetHostAddressesAsync(ep.Host, ct))
                {
                    if (!Public(ip))
                        continue;
                    var socket = new Socket(ip.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
                    try
                    {
                        await socket.ConnectAsync(ip, ep.Port, ct);
                        return new NetworkStream(socket, true);
                    }
                    catch (SocketException) { socket.Dispose(); }
                    catch { socket.Dispose(); throw; }
                }
                throw new HttpRequestException("No public endpoint");
            }
        };
        var c = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = 3_000_000 };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("Fala/3.1.0");
        return c;
    }
    // Follow live MPEG-TS media playlists without handing remote URLs to a decoder.
    internal static async Task Hls(Uri url, Stream sink, CancellationToken ct)
    {
        long next = -1;
        int depth = 0;
        while (true)
        {
            using var response = await Client.GetAsync(url, ct);
            response.EnsureSuccessStatusCode();
            url = response.RequestMessage!.RequestUri!;
            var lines = (await response.Content.ReadAsStringAsync(ct)).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var urls = lines.Where(x => !x.StartsWith('#')).ToArray();
            if (urls.Length == 0 || lines.Any(x => x.StartsWith("#EXT-X-KEY") || x.StartsWith("#EXT-X-MAP")))
                throw new InvalidDataException("HLS");
            if (lines.Any(x => x.StartsWith("#EXT-X-STREAM-INF")))
            {
                if (++depth > 3)
                    throw new IOException("HLS");
                url = new Uri(url, urls[0]);
                continue;
            }
            long.TryParse(lines.FirstOrDefault(x => x.StartsWith("#EXT-X-MEDIA-SEQUENCE:"))?.Split(':').Last(), out long first);
            bool end = lines.Contains("#EXT-X-ENDLIST");
            if (next < 0)
                next = first + (end ? 0 : Math.Max(0, urls.Length - 3));
            for (int i = 0; i < urls.Length; i++)
            {
                if (i + first < next)
                    continue;
                using var seg = await Client.GetAsync(new Uri(url, urls[i]), HttpCompletionOption.ResponseHeadersRead, ct);
                seg.EnsureSuccessStatusCode();
                await seg.Content.CopyToAsync(sink, ct);
                next = i + first + 1;
            }
            if (end)
                return;
            await Task.Delay(1800, ct);
        }
    }
}
