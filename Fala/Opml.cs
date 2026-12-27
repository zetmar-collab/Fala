using System.IO;
using System.Xml;
using System.Xml.Linq;

namespace Fala;

internal record Subscription(string Url, string Title);

internal static class Opml
{
    internal static string? Key(string? address)
    {
        if (!Uri.TryCreate(address?.Trim(), UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("http" or "https") || uri.UserInfo.Length != 0)
            return null;
        return uri.GetLeftPart(UriPartial.Query);
    }

    internal static List<Subscription> Read(string path)
    {
        var feeds = new List<Subscription>();
        using var file = File.OpenRead(path);
        using var reader = XmlReader.Create(file, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = 8_000_000
        });
        reader.MoveToContent();
        if (reader.LocalName != "opml")
            throw new InvalidDataException("OPML");
        bool body = false, found = false;
        while (reader.Read())
        {
            if (reader.Depth == 1 && reader.LocalName == "body")
            {
                found = true;
                body = reader.NodeType == XmlNodeType.Element && !reader.IsEmptyElement;
            }
            if (!body || reader.NodeType != XmlNodeType.Element || reader.LocalName != "outline")
                continue;
            var url = (reader.GetAttribute("xmlUrl") ?? reader.GetAttribute("xmlurl"))?.Trim();
            if (Key(url) == null)
                continue;
            var title = reader.GetAttribute("title")?.Trim();
            if (string.IsNullOrWhiteSpace(title))
                title = reader.GetAttribute("text")?.Trim();
            feeds.Add(new(url!, string.IsNullOrWhiteSpace(title) ? url! : title));
        }
        if (!found)
            throw new InvalidDataException("OPML");
        return feeds;
    }

    internal static int Merge(Preferences prefs, IEnumerable<Subscription> feeds)
    {
        var known = prefs.Feeds.Select(Key).ToHashSet(StringComparer.Ordinal);
        int before = prefs.Feeds.Count;
        foreach (var feed in feeds)
        {
            if (Key(feed.Url) is not string key || !known.Add(key))
                continue;
            prefs.Feeds.Add(feed.Url);
            prefs.FeedTitles[feed.Url] = feed.Title;
        }
        return prefs.Feeds.Count - before;
    }

    internal static void Write(string path, IEnumerable<Subscription> feeds)
    {
        var known = new HashSet<string>(StringComparer.Ordinal);
        var body = new XElement("body");
        foreach (var feed in feeds)
        {
            if (Key(feed.Url) is not string key || !known.Add(key))
                continue;
            body.Add(new XElement("outline", new XAttribute("type", "rss"), new XAttribute("text", feed.Title),
                new XAttribute("title", feed.Title), new XAttribute("xmlUrl", feed.Url)));
        }
        var document = new XDocument(new XElement("opml", new XAttribute("version", "2.0"),
            new XElement("head", new XElement("title", "Fala")), body));
        string temp = path + Guid.NewGuid() + ".tmp";
        try
        {
            document.Save(temp);
            File.Move(temp, path, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
