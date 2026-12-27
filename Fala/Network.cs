using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
namespace Fala;

// SHOUTcast 1 servers answer "ICY 200 OK", which HttpClient rejects. Present it as HTTP/1.0.
internal sealed class IcyReply(Stream inner) : Stream
{
    byte[]? head;
    int at;
    bool started;
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => throw new NotSupportedException();
    public override long Position
    {
        get => throw new NotSupportedException(); set => throw new NotSupportedException();
    }
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
    {
        // An empty read only waits for data.
        if (buffer.Length == 0 && head == null)
            return await inner.ReadAsync(buffer, ct);
        if (!started)
        {
            started = true;
            var first = new byte[4];
            int n = await inner.ReadAtLeastAsync(first, 4, false, ct);
            head = first.AsSpan(0, n).SequenceEqual("ICY "u8) ? "HTTP/1.0 "u8.ToArray() : first[..n];
        }
        if (head == null)
            return await inner.ReadAsync(buffer, ct);
        int count = Math.Min(buffer.Length, head.Length - at);
        head.AsMemory(at, count).CopyTo(buffer);
        at += count;
        if (at == head.Length)
            head = null;
        return count;
    }
    public override Task<int> ReadAsync(byte[] b, int offset, int count, CancellationToken ct) => ReadAsync(b.AsMemory(offset, count), ct).AsTask();
    public override int Read(byte[] b, int offset, int count) => started && head == null ? inner.Read(b, offset, count) : ReadAsync(b.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();
    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default) => inner.WriteAsync(buffer, ct);
    public override Task WriteAsync(byte[] b, int offset, int count, CancellationToken ct) => inner.WriteAsync(b, offset, count, ct);
    public override void Write(byte[] b, int offset, int count) => inner.Write(b, offset, count);
    public override void Flush() => inner.Flush();
    public override Task FlushAsync(CancellationToken ct) => inner.FlushAsync(ct);
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    protected override void Dispose(bool disposing)
    {
        if (disposing)
            inner.Dispose();
        base.Dispose(disposing);
    }
}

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
    // One place for the version sent to servers.
    public static readonly string Agent = "Fala/" + typeof(Network).Assembly.GetName().Version!.ToString(3);
    public static readonly HttpClient Client = Create();
    // Addresses typed by the user may also point to the local network.
    public static readonly HttpClient Direct = new(new SocketsHttpHandler { PlaintextStreamFilter = Icy }) { Timeout = TimeSpan.FromSeconds(20) };
    static ValueTask<Stream> Icy(SocketsHttpPlaintextStreamFilterContext context, CancellationToken ct) => new(new IcyReply(context.PlaintextStream));
    internal static async Task<MemoryStream> Download(HttpClient client, string url, int limit, CancellationToken ct)
    {
        using var reply = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        reply.EnsureSuccessStatusCode();
        using var idle = CancellationTokenSource.CreateLinkedTokenSource(ct);
        await using var source = await reply.Content.ReadAsStreamAsync(ct);
        var result = new MemoryStream();
        var block = new byte[65536];
        while (true)
        {
            idle.CancelAfter(20000);
            int n = await source.ReadAsync(block, idle.Token);
            if (n == 0)
                break;
            if (result.Length + n > limit)
                throw new InvalidDataException(limit / 1_000_000 + " MB");
            result.Write(block, 0, n);
        }
        result.Position = 0;
        return result;
    }
    static HttpClient Create()
    {
        var handler = new SocketsHttpHandler
        {
            PlaintextStreamFilter = Icy,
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
        c.DefaultRequestHeaders.UserAgent.ParseAdd(Agent);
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
