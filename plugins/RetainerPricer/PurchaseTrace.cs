namespace RetainerPricer;

// The response contains no listing ID. Report possible matches without claiming a transaction ID.
internal sealed class PurchaseTrace
{
    private sealed record Attempt(int Number, uint Item, uint Qty, string Source, long At);
    private readonly List<Attempt> pending = [];
    private int sequence;

    internal static bool InErrorWindow(long? input, long now) => input is long at && now - at is >= 0 and < 5000;
    internal static string ErrorText(string text) => text[..Math.Min(text.Length, 180)].Replace('\r', ' ').Replace('\n', ' ');

    public string Request(uint item, uint qty, bool remote, long now)
    {
        var entry = new Attempt(++sequence, item, qty, remote ? "rpm" : "other", now);
        pending.Add(entry);
        return $"PurchaseRequested #{entry.Number} source={entry.Source} item={item} qty={qty}";
    }

    public string Response(uint item, uint qty, long now)
    {
        var result = $"ItemPurchased item={item} qty={qty}";
        var matches = pending.Where(a => (a.Item == item || (ulong)a.Item + 1_000_000 == item) && a.Qty == qty && now - a.At is >= 0 and < 15000).ToArray();
        if (matches.Length != 1) return result + (matches.Length == 0 ? " unmatched" : " ambiguous");
        var entry = matches[0];
        pending.Remove(entry);
        return $"{result} possibleMatch=#{entry.Number} source={entry.Source} elapsedMs={now - entry.At}";
    }

    public void Expire(long now, Action<string> write)
    {
        while (pending.Count > 0 && now - pending[0].At >= 15000)
        {
            var a = pending[0];
            pending.RemoveAt(0);
            write($"#{a.Number} source={a.Source} item={a.Item} qty={a.Qty} no unique confirmation within 15s, outcome unknown");
        }
    }
}
