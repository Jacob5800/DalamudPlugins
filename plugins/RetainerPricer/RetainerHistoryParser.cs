using System.Globalization;
using System.Text.RegularExpressions;

namespace RetainerPricer;

/// <summary>One visible text of a Sale History row, with its horizontal position so columns can be told apart.</summary>
public readonly record struct HistoryText(string Text, float X);

/// <summary>One sale read from the game's retainer Sale History window. <paramref name="Price"/> is the gil received.</summary>
public sealed record HistoryRow(string Item, bool IsHq, uint Quantity, uint Price, string Buyer, DateTimeOffset SoldAt);

/// <summary>Turns the texts of Sale History rows into sales. Pure code, so it needs no game and can be checked on its own.</summary>
public static class RetainerHistoryParser
{
    private static readonly Regex Time12 = new(@"^(?<a>\d{1,2})/(?<b>\d{1,2})(?:/(?<y>\d{2,4}))?\s+(?<h>\d{1,2}):(?<m>\d{2})\s*(?<ap>[ap])\.?\s?m\.?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Time24 = new(@"^(?<a>\d{1,2})/(?<b>\d{1,2})(?:/(?<y>\d{2,4}))?\s+(?<h>\d{1,2}):(?<m>\d{2})$",
        RegexOptions.CultureInvariant);
    private const char HqGlyph = '';

    /// <summary>Removes the game's private-use icon glyphs (gil, HQ) and surrounding whitespace.</summary>
    public static string Clean(string text) => new string(text.Where(c => c is < '' or > '').ToArray()).Trim();

    /// <summary>Reads a date such as "3/12 6:22 p.m." (day/month; month/day only when that is the only valid reading).</summary>
    public static DateTimeOffset? ParseTime(string text, DateTimeOffset now)
    {
        var clean = Clean(text).Replace(' ', ' ');
        var match = Time12.Match(clean);
        var twelveHour = match.Success;
        if (!match.Success) match = Time24.Match(clean);
        if (!match.Success) return null;
        int a = int.Parse(match.Groups["a"].Value, CultureInfo.InvariantCulture), b = int.Parse(match.Groups["b"].Value, CultureInfo.InvariantCulture);
        int hour = int.Parse(match.Groups["h"].Value, CultureInfo.InvariantCulture), minute = int.Parse(match.Groups["m"].Value, CultureInfo.InvariantCulture);
        if (twelveHour)
        {
            if (hour is < 1 or > 12) return null;
            var pm = char.ToLowerInvariant(match.Groups["ap"].Value[0]) == 'p';
            hour = hour % 12 + (pm ? 12 : 0);
        }
        else if (hour > 23) return null;
        if (minute > 59) return null;
        int day = a, month = b;
        if (a > 12 && b <= 12) { day = a; month = b; }
        else if (b > 12 && a <= 12) { day = b; month = a; }
        if (month is < 1 or > 12 || day is < 1 or > 31) return null;
        var local = now.ToLocalTime();
        int year = local.Year;
        if (match.Groups["y"].Success)
        {
            year = int.Parse(match.Groups["y"].Value, CultureInfo.InvariantCulture);
            if (year < 100) year += 2000;
        }
        try
        {
            var stamp = new DateTime(year, month, day, hour, minute, 0, DateTimeKind.Unspecified);
            var offset = TimeZoneInfo.Local.GetUtcOffset(stamp);
            var result = new DateTimeOffset(stamp, offset);
            // The window gives no year: a date that would lie ahead belongs to last year.
            if (!match.Groups["y"].Success && result > now.AddDays(1)) result = result.AddYears(-1);
            return result;
        }
        catch (ArgumentException) { return null; }
    }

    private static bool IsNumber(string clean) => clean.Length > 0 && clean.All(c => char.IsDigit(c) || c is ',' or '.' or ' ' or ' ');
    private static uint Number(string clean) => uint.TryParse(new string(clean.Where(char.IsDigit).ToArray()), out var value) ? value : 0;

    /// <summary>Reads one row: its item, quantity (the number on the icon), gil received, buyer and date.</summary>
    public static HistoryRow? ParseRow(IReadOnlyList<HistoryText> texts, DateTimeOffset now)
    {
        var shown = texts.Select(text => (Raw: text.Text, Clean: Clean(text.Text), text.X)).Where(text => text.Clean.Length > 0)
            .OrderBy(text => text.X).ToList();
        DateTimeOffset? soldAt = null;
        foreach (var text in shown)
            if (ParseTime(text.Raw, now) is { } parsed) { soldAt = parsed; shown.Remove(text); break; }
        if (soldAt is null) return null;
        var words = shown.Where(text => !IsNumber(text.Clean)).ToList();
        if (words.Count == 0) return null;
        var item = words[0];
        var buyer = words.Count > 1 ? words[^1].Clean : string.Empty;
        var numbers = shown.Where(text => IsNumber(text.Clean)).ToList();
        var priceText = numbers.Where(text => text.X > item.X).Select(text => ((string Clean, float X)?)(text.Clean, text.X))
            .OrderByDescending(text => text!.Value.X).FirstOrDefault();
        if (priceText is null) return null;
        var price = Number(priceText.Value.Clean);
        if (price == 0) return null;
        var quantityText = numbers.Where(text => text.X < item.X).OrderBy(text => text.X).FirstOrDefault();
        var quantity = quantityText.Clean is null ? 1u : Math.Max(1u, Number(quantityText.Clean));
        return new HistoryRow(item.Clean, item.Raw.Contains(HqGlyph), quantity, price, buyer, soldAt.Value);
    }
}
