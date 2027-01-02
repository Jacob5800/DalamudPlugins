using System.Text;
using System.Text.RegularExpressions;

namespace RetainerPricer;

/// <summary>Finds a house address in chat text and writes it the way Lifestream's /li reads it.</summary>
internal static partial class HouseAddress
{
    private const string LinkStart = "[Go: ";

    [GeneratedRegex(@"(?<![\p{L}\p{N}])(?<area>mist|goblet|lavender\s*beds|lav\s*beds|lavender|lb|shirogane|shiro|empyreum|empy)[^\p{L}\p{N}]{1,10}" +
        @"(?:ward|w)[^\p{L}\p{N}]{0,3}(?<ward>\d{1,2})(?!\d)" +
        @"(?:[^\p{L}\p{N}]{0,10}(?:plot|p)[^\p{L}\p{N}]{0,3}(?<plot>\d{1,2})(?![\p{L}\p{N}])" +
        @"|[^\p{L}\p{N}]{0,10}(?<sub>subdivision|sub|s)?[^\p{L}\p{N}]{0,10}(?:apartment|apt|a)[^\p{L}\p{N}]{0,3}(?<apartment>\d{1,2})(?![\p{L}\p{N}])(?:[^\p{L}\p{N}]{0,5}(?<sub>subdivision|sub)(?!\p{L}))?)?",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Address();

    [GeneratedRegex(@"\p{L}+")]
    private static partial Regex Word();

    /// <summary>Returns for example "Kraken Mist W10 P2", or null when there is no complete address.</summary>
    /// <param name="worlds">Public world names, case-insensitive; the value is the proper spelling.</param>
    /// <param name="currentWorld">Used when the text names no world.</param>
    internal static string? Find(string text, IReadOnlyDictionary<string, string> worlds, string currentWorld)
    {
        text = text.Normalize(NormalizationForm.FormKC);
        if (Address().Match(text) is not { Success: true } match) return null;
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
