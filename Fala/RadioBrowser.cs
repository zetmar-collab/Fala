using System.IO;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Fala;

public sealed record Station(string Name, string Url, bool Star, Guid? BrowserId = null,
    string Country = "", string Tags = "", int Bitrate = 0, string Codec = "MP3", string? Logo = null, bool Hls = false)
{
    [JsonIgnore] public string Detail => BrowserId == null ? Url.Split('?', '#')[0] : string.Join("   ·   ", new[] { Country, Tags }.Where(x => !string.IsNullOrEmpty(x)));
    [JsonIgnore] public string Quality => Codec + (Bitrate > 0 ? $" {Bitrate} kb/s" : "");
    [JsonIgnore] public string Marker => Star ? "★" : "♪";
    public bool Matches(Station other) => (BrowserId.HasValue && BrowserId == other.BrowserId) || Url == other.Url;
}

public sealed record RadioQuery(string Name, string Country, string Tag, int Page = 0)
{
    public const int Size = 50;
    public string Path
    {
        get
        {
            string path = $"/json/stations/search?codec=MP3&hidebroken=true&order=clickcount&reverse=true&limit={Size + 1}&offset={Page * Size}";
            foreach (var (key, value) in new[] { ("countrycode", Country), ("name", Name), ("tag", Tag) })
                if (!string.IsNullOrWhiteSpace(value))
                    path += "&" + key + "=" + Uri.EscapeDataString(value.Trim());
            return External.Available ? path.Replace("codec=MP3&", "") : path;
        }
    }
}

public record RadioPage(List<Station> Stations, bool HasNext, bool Cached = false);

public static class RadioBrowser
{
    static readonly HttpClient client = new(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All, UseCookies = false })
    {
        BaseAddress = new Uri("https://de1.api.radio-browser.info/"),
        Timeout = TimeSpan.FromSeconds(8),
        MaxResponseContentBufferSize = 2_000_000
    };
    static RadioBrowser()
    {
        client.DefaultRequestHeaders.UserAgent.ParseAdd(Network.Agent);
    }
    sealed record Row(Guid stationuuid, string? name, string? url, string? url_resolved, string? codec, int hls,
        int lastcheckok, string? countrycode, string? tags, int bitrate, string? favicon);
    static string Clean(string? value, int n) => new string((value ?? "").Where(c => !char.IsControl(c)).Take(n).ToArray()).Trim();
    static bool Direct(string? address, bool hls = false)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") ||
            uri.IsLoopback || uri.UserInfo != "" || uri.HostNameType == UriHostNameType.Unknown)
            return false;
        if (IPAddress.TryParse(uri.Host.Trim('[', ']'), out var ip))
        {
            if (ip.IsIPv4MappedToIPv6)
                ip = ip.MapToIPv4();
            var b = ip.GetAddressBytes();
            if (b.Length == 4 && (b[0] is 0 or 10 or 127 or >= 224 || b[0] == 192 && b[1] == 168 ||
                b[0] == 172 && b[1] is >= 16 and <= 31 || b[0] == 169 && b[1] == 254))
                return false;
            if (b.Length == 16 && (ip.IsIPv6LinkLocal || ip.IsIPv6UniqueLocal || ip.IsIPv6Multicast || ip.Equals(IPAddress.IPv6Any)))
                return false;
        }
        return !new[] { hls ? ".invalid" : ".m3u8", ".pls", ".m3u", ".asx" }.Any(s => uri.AbsolutePath.EndsWith(s, StringComparison.OrdinalIgnoreCase));
    }
    public static RadioPage Parse(string json, bool extended = false)
    {
        var rows = JsonSerializer.Deserialize<Row[]>(json) ?? throw new JsonException();
        var result = new List<Station>();
        foreach (var x in rows.Take(RadioQuery.Size))
        {
            if (x == null || x.lastcheckok != 1 || !(x.hls == 0 && x.codec?.ToUpperInvariant() == "MP3" || extended && (x.hls == 1 || x.codec?.ToUpperInvariant() is "AAC" or "AAC+" or "OGG" or "OPUS" or "VORBIS" or "FLAC")))
                continue;
            var url = Direct(x.url_resolved, x.hls == 1) ? x.url_resolved : x.url;
            if (!Direct(url, x.hls == 1) || string.IsNullOrWhiteSpace(x.name) || x.stationuuid == Guid.Empty)
                continue;
            var tags = string.Join(", ", Clean(x.tags, 100).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(4));
            var station = new Station(Clean(x.name, 110), url!, false, x.stationuuid, Clean(x.countrycode, 2), tags, x.bitrate, x.hls == 1 ? "HLS" : Clean(x.codec, 12).ToUpperInvariant(), Direct(x.favicon) ? x.favicon : null, x.hls == 1);
            if (!result.Any(s => s.Matches(station)))
                result.Add(station);
        }
        return new(result, rows.Length > RadioQuery.Size);
    }
    public static async Task<RadioPage> Search(RadioQuery query, CancellationToken cancel)
    {
        var path = query.Path;
        var cache = Path.Combine(Preferences.Home, "directory.json");
        var hosts = new List<string> { "de1.api.radio-browser.info" };
        for (int i = 0; i < 4; i++)
        {
            if (i == 1)
                hosts.AddRange((await Discover(cancel)).Except(hosts).ToArray());
            if (i >= hosts.Count)
                break;
            var host = hosts[i];
            try
            {
                var json = await client.GetStringAsync("https://" + host + path, cancel).ConfigureAwait(false);
                var result = Parse(json, External.Available);
                try
                {
                    Directory.CreateDirectory(Preferences.Home);
                    await File.WriteAllTextAsync(cache, path + "\n" + json, cancel);
                }
                catch (Exception e) { Preferences.Log(e); }
                return result;
            }
            catch (Exception e) { cancel.ThrowIfCancellationRequested(); Preferences.Log(e); }
        }
        try
        {
            var data = await File.ReadAllTextAsync(cache, cancel);
            if (data.StartsWith(path + "\n", StringComparison.Ordinal))
                return Parse(data[(path.Length + 1)..], External.Available) with
                {
                    Cached = true
                };
        }
        catch (Exception e) { Preferences.Log(e); }
        throw new HttpRequestException();
    }
    // DNS lists the working mirrors, so discovery does not depend on the server that has just failed.
    internal static async Task<IEnumerable<string>> Discover(CancellationToken ct)
    {
        var names = new List<string>();
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(4000);
            var found = await Task.WhenAll((await Dns.GetHostAddressesAsync("all.api.radio-browser.info", limit.Token)).Select(async ip =>
            {
                try
                {
                    return (await Dns.GetHostEntryAsync(ip.ToString(), limit.Token)).HostName;
                }
                catch (System.Net.Sockets.SocketException) { return ""; }
            }));
            names.AddRange(found.Where(x => x.EndsWith(".api.radio-browser.info", StringComparison.OrdinalIgnoreCase)));
        }
        catch (Exception e) { ct.ThrowIfCancellationRequested(); Preferences.Log(e); }
        return names.Concat(["de2.api.radio-browser.info", "fi1.api.radio-browser.info"]).Distinct(StringComparer.OrdinalIgnoreCase);
    }
    public static IEnumerable<KeyValuePair<string, string>> Countries(bool english)
    {
        yield return new("", english ? "All countries" : "Wszystkie kraje");
        yield return new("PL", english ? "Poland" : "Polska");
        var names = new Dictionary<string, string>();
        foreach (var culture in CultureInfo.GetCultures(CultureTypes.SpecificCultures))
        {
            try
            {
                var region = new RegionInfo(culture.Name);
                string code = region.TwoLetterISORegionName;
                if (code.Length == 2 && code != "PL")
                    names[code] = english ? region.EnglishName : region.DisplayName;
            }
            catch (ArgumentException) { }
        }
        foreach (var entry in names.OrderBy(p => p.Value))
            yield return entry;
    }
}
