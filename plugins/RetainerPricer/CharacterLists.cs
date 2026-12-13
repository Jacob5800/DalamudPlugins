namespace RetainerPricer;

public enum RuleList { Exceptions, DontMarket, NoReprice, Desynthesis, Sell, DontVendor, Strife, Prices, Caps, Batch }

// Each local entry replaces one shared entry. A null value hides it for this character.
public sealed record ListValue(int Value = 1, uint Maximum = 0);
public sealed class ListChanges
{
    public Dictionary<string, ListValue?> Entries { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public bool Independent { get; set; }

    internal Dictionary<string, ListValue> Resolve(Dictionary<string, ListValue> shared)
    {
        var result = new Dictionary<string, ListValue>(StringComparer.OrdinalIgnoreCase);
        if (!Independent) foreach (var pair in shared) result[pair.Key] = pair.Value;
        foreach (var (key, value) in Entries)
            if (value == null) result.Remove(key); else result[key] = value;
        return result;
    }

    internal void Update(Dictionary<string, ListValue> shared, Dictionary<string, ListValue> before,
        Dictionary<string, ListValue> after)
    {
        foreach (var key in before.Keys.Union(after.Keys, StringComparer.OrdinalIgnoreCase))
        {
            var next = after.GetValueOrDefault(key);
            if (next == before.GetValueOrDefault(key)) continue;
            if (next == (Independent ? null : shared.GetValueOrDefault(key))) Entries.Remove(key);
            else Entries[key] = next;
        }
    }

    internal void CopyMissing(Dictionary<string, ListValue> shared, Dictionary<string, ListValue> source)
    {
        var existing = Resolve(shared);
        foreach (var (key, value) in source)
            if (!existing.ContainsKey(key) && !Entries.ContainsKey(key)) Entries[key] = value;
    }
}

internal sealed class ListView(RuleList kind)
{
    internal List<uint> Items = [];
    internal List<string> Names = [];
    internal Dictionary<uint, int> Prices = [];
    internal Dictionary<uint, uint> Amounts = [], Maximums = [];

    internal Dictionary<string, ListValue> Read()
    {
        var result = new Dictionary<string, ListValue>(StringComparer.OrdinalIgnoreCase);
        if (kind == RuleList.Strife)
        {
            foreach (var name in Names) if (!string.IsNullOrWhiteSpace(name)) result[name.Trim()] = new();
        }
        else if (kind == RuleList.Prices)
        {
            foreach (var (id, price) in Prices) result[id.ToString()] = new(price);
        }
        else if (kind is RuleList.Batch or RuleList.Caps)
        {
            foreach (var (id, amount) in Amounts) result[id.ToString()] = new((int)amount, Maximums.GetValueOrDefault(id));
        }
        else foreach (var id in Items) result[id.ToString()] = new();
        return result;
    }

    internal void Set(string key, ListValue value)
    {
        if (kind == RuleList.Strife)
        {
            if (!Names.Contains(key, StringComparer.OrdinalIgnoreCase)) Names.Add(key);
            return;
        }
        if (!uint.TryParse(key, out var id) || id == 0) return;
        switch (kind)
        {
            case RuleList.Prices: if (value.Value is >= 0 and <= 2) Prices[id] = value.Value; break;
            case RuleList.Batch:
                Amounts[id] = (uint)Math.Clamp(value.Value, 1, 9999);
                Maximums[id] = Math.Min(value.Maximum, 999999999u);
                break;
            case RuleList.Caps: Amounts[id] = (uint)Math.Clamp(value.Value, 1, 999999); break;
            default: if (!Items.Contains(id)) Items.Add(id); break;
        }
    }
}
