using System.Globalization;
using System.Text.RegularExpressions;

namespace Fala;

internal static class SmartRule
{
    static readonly Regex condition = new(@"^(artist|year|last|duration|bitrate)\s*(>=|<=|=|>|<)\s*(\S.*)$", RegexOptions.IgnoreCase);

    static bool Parse(string text, out Match match)
    {
        match = condition.Match(text.Trim());
        return match.Success && (match.Groups[1].Value.Equals("artist", StringComparison.OrdinalIgnoreCase)
            ? match.Groups[2].Value == "="
            : int.TryParse(match.Groups[3].Value, CultureInfo.InvariantCulture, out _));
    }

    public static bool Valid(string? text) => string.IsNullOrWhiteSpace(text) || text.Split('|').All(group => group.Split('&').All(term => Parse(term, out _)));

    public static bool Matches(Entry entry, string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return true;
        TagLib.File? media = null;
        bool attempted = false;
        bool MatchTerm(string term)
        {
            if (!Parse(term, out var match))
                return false;
            var key = match.Groups[1].Value.ToLowerInvariant();
            var value = match.Groups[3].Value;
            if (key == "artist")
                return entry.Artist.Contains(value, StringComparison.CurrentCultureIgnoreCase);
            if (key != "last" && !attempted)
            {
                attempted = true;
                try
                {
                    media = TagLib.File.Create(entry.Path);
                }
                catch (Exception ex) { Preferences.Log(ex); }
            }
            double actual = key switch
            {
                "last" => entry.Last > 0 ? (DateTime.UtcNow - new DateTime(entry.Last, DateTimeKind.Utc)).TotalDays : double.PositiveInfinity,
                "year" => media?.Tag.Year ?? 0,
                "duration" => media?.Properties.Duration.TotalSeconds ?? double.NaN,
                _ => media?.Properties.AudioBitrate ?? double.NaN
            };
            int wanted = int.Parse(value, CultureInfo.InvariantCulture);
            return match.Groups[2].Value switch
            {
                ">=" => actual >= wanted,
                "<=" => actual <= wanted,
                ">" => actual > wanted,
                "<" => actual < wanted,
                _ => actual == wanted
            };
        }
        try
        {
            return text.Split('|').Any(group => group.Split('&').All(MatchTerm));
        }
        finally { media?.Dispose(); }
    }
}
