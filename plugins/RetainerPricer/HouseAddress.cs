using System.Text;
using System.Text.RegularExpressions;

namespace RetainerPricer;

/// <summary>Finds a house address in chat text and writes it the way Lifestream's /li reads it.</summary>
internal static partial class HouseAddress
{
    private const string LinkStart = "[Go: ";

    private const string Gap = @"[^\p{L}\p{N}]";
    // Also "Lav'Beds", "LavBeds" and the usual short names.
    private const string AreaName = @"(?<area>mist|goblet|gob|lav(?:ender)?" + Gap + @"{0,3}beds?|lavender|lav|lb|shirogane|shiro|empyreum|empy|emp)";
    private const string WardNumber = @"(?:ward|w)" + Gap + @"{0,3}(?<ward>\d{1,2})(?!\d)";
    private const string PlaceNumber = @"(?:" + Gap + @"{0,10}(?:plot|p)" + Gap + @"{0,3}(?<plot>\d{1,2})(?![\p{L}\p{N}])" +
        @"|" + Gap + @"{0,10}(?<sub>subdivision|sub|s)?" + Gap + @"{0,10}(?:apartment|apt|a)" + Gap + @"{0,3}(?<apartment>\d{1,2})(?![\p{L}\p{N}])(?:" + Gap + @"{0,5}(?<sub>subdivision|sub)(?!\p{L}))?)";

    [GeneratedRegex(@"(?<![\p{L}\p{N}])" + AreaName + Gap + @"{1,10}" + WardNumber + PlaceNumber + "?(?!" + Gap + @"{0,10}(?:plot|p)" + Gap + @"{0,3}\d)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Address();

    // The area written last: "W7 P33 Lavender Beds". Needs the plot or apartment as well.
    [GeneratedRegex(@"(?<![\p{L}\p{N}])" + WardNumber + PlaceNumber + Gap + @"{1,10}(?:the" + Gap + @"{1,3})?" + AreaName + @"(?![\p{L}\p{N}])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AreaLast();

    [GeneratedRegex(@"\p{L}+")]
    private static partial Regex Word();

    /// <summary>Returns for example "Kraken Mist W10 P2", or null when there is no complete address.</summary>
    /// <param name="worlds">Public world names, case-insensitive; the value is the proper spelling.</param>
    /// <param name="currentWorld">Used when the text names no world.</param>
    internal static string? Find(string text, IReadOnlyDictionary<string, string> worlds, string currentWorld)
    {
        text = text.Normalize(NormalizationForm.FormKC);
        var match = Address().Match(text);
        if (!match.Success) match = AreaLast().Match(text);
        if (!match.Success) return null;
        if (!InRange(match.Groups["ward"], 30, out var ward)) return null;
        var place = "";
        if (match.Groups["plot"].Success)
        {
            if (!InRange(match.Groups["plot"], 60, out var plot)) return null;
            place = $" P{plot}";
        }
        else if (match.Groups["apartment"].Success)
        {
            if (!InRange(match.Groups["apartment"], 90, out var apartment)) return null;
            place = $"{(match.Groups["sub"].Success ? " Sub" : "")} A{apartment}";
        }
        // The world is normally right before the area, sometimes after the address.
        var named = Word().Matches(text).Where(word => worlds.ContainsKey(word.Value)).ToList();
        var world = (named.LastOrDefault(word => word.Index < match.Index) ?? named.FirstOrDefault()) is { } found ? worlds[found.Value] : currentWorld;
        return world.Length == 0 ? null : $"{world} {Area(match.Groups["area"].Value)} W{ward}{place}";
    }

    internal static string Link(string address) => $"{LinkStart}{address}]";

    /// <summary>Reads the address back from a clicked link; the last one counts, as the link is always added at the end.</summary>
    internal static string? FromLink(string text, IReadOnlyDictionary<string, string> worlds)
    {
        var start = text.LastIndexOf(LinkStart, StringComparison.Ordinal);
        return start < 0 ? null : Find(text[(start + LinkStart.Length)..], worlds, "");
    }

    private static bool InRange(Group group, int highest, out int number) => int.TryParse(group.ValueSpan, out number) && number >= 1 && number <= highest;

    private static string Area(string text) => char.ToLowerInvariant(text[0]) switch
    {
        'm' => "Mist",
        'g' => "Goblet",
        's' => "Shirogane",
        'e' => "Empyreum",
        _ => "Lavender Beds"
    };
}
