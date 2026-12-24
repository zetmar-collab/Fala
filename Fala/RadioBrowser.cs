using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Fala;

public sealed record Station(string Name, string Url, bool Star, Guid? BrowserId = null,
    string Country = "", string Tags = "", int Bitrate = 0)
{
    [JsonIgnore] public string Detail => BrowserId == null ? Url : string.Join("   ·   ", new[] { Country, Tags }.Where(x => !string.IsNullOrEmpty(x)));
    [JsonIgnore] public string Quality => Bitrate > 0 ? $"{Bitrate} kb/s" : "MP3";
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
                if (!string.IsNullOrWhiteSpace(value)) path += "&" + key + "=" + Uri.EscapeDataString(value.Trim());
            return path;
        }
    }
}

public record RadioPage(List<Station> Stations, bool HasNext);

public static class RadioBrowser
{
    static readonly HttpClient client = new(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All, UseCookies = false })
    {
        BaseAddress = new Uri("https://de1.api.radio-browser.info/"),
        Timeout = TimeSpan.FromSeconds(12),
        MaxResponseContentBufferSize = 2_000_000
    };
    static RadioBrowser() { client.DefaultRequestHeaders.UserAgent.ParseAdd("Fala/2.1.1"); }
    sealed record Row(Guid stationuuid, string? name, string? url, string? url_resolved, string? codec, int hls,
        int lastcheckok, string? countrycode, string? tags, int bitrate);
    static string Clean(string? value, int n) => new string((value ?? "").Where(c => !char.IsControl(c)).Take(n).ToArray()).Trim();
    static bool Direct(string? address)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") ||
            uri.IsLoopback || uri.UserInfo != "" || uri.HostNameType == UriHostNameType.Unknown) return false;
        if (IPAddress.TryParse(uri.Host.Trim('[', ']'), out var ip))
        {
            if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
            var b = ip.GetAddressBytes();
            if (b.Length == 4 && (b[0] is 0 or 10 or 127 or >= 224 || b[0] == 192 && b[1] == 168 ||
                b[0] == 172 && b[1] is >= 16 and <= 31 || b[0] == 169 && b[1] == 254)) return false;
            if (b.Length == 16 && (ip.IsIPv6LinkLocal || ip.IsIPv6UniqueLocal || ip.IsIPv6Multicast || ip.Equals(IPAddress.IPv6Any))) return false;
        }
        return !new[] { ".m3u8", ".pls", ".m3u", ".asx" }.Any(s => uri.AbsolutePath.EndsWith(s, StringComparison.OrdinalIgnoreCase));
    }
    public static RadioPage Parse(string json)
    {
        var rows = JsonSerializer.Deserialize<Row[]>(json) ?? throw new JsonException();
        var result = new List<Station>();
        foreach (var x in rows.Take(RadioQuery.Size))
        {
            if (x == null || x.lastcheckok != 1 || x.hls != 0 || !string.Equals(x.codec, "MP3", StringComparison.OrdinalIgnoreCase)) continue;
            var url = Direct(x.url_resolved) ? x.url_resolved : x.url;
            if (!Direct(url) || string.IsNullOrWhiteSpace(x.name) || x.stationuuid == Guid.Empty) continue;
            var tags = string.Join(", ", Clean(x.tags, 100).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(4));
            var station = new Station(Clean(x.name, 110), url!, false, x.stationuuid, Clean(x.countrycode, 2), tags, x.bitrate);
            if (!result.Any(s => s.Matches(station))) result.Add(station);
        }
        return new(result, rows.Length > RadioQuery.Size);
    }
    public static async Task<RadioPage> Search(RadioQuery query, CancellationToken cancel)
    {
        string json = await client.GetStringAsync(query.Path, cancel).ConfigureAwait(false);
        return Parse(json);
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
                if (code.Length == 2 && code != "PL") names[code] = english ? region.EnglishName : region.DisplayName;
            }
            catch (ArgumentException) { }
        }
        foreach (var entry in names.OrderBy(p => p.Value)) yield return entry;
    }
}
