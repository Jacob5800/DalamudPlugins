namespace RetainerPricer;

/// <summary>Minimum profit for the submarine parts on the Strife sheet.</summary>
internal static class PartProfitPolicy
{
    // What each submarine part costs to buy or make, per unit. Editable per item; these are the Strife sheet prices.
    internal static readonly Dictionary<string, int> DefaultCosts = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Coelacanth-class Bridge"] = 775000,
        ["Shark-class Bridge"] = 400000,
        ["Shark-class Stern"] = 400000,
        ["Shark-class Pressure Hull"] = 400000,
        ["Shark-class Bow"] = 400000,
        ["Whale-class Pressure Hull"] = 675000,
        ["Unkiu-class Bow"] = 650000,
    };

    internal static int CostFor(IReadOnlyDictionary<uint, int>? edited, uint itemId, string name) =>
        edited is not null && edited.TryGetValue(itemId, out var set) ? set : DefaultCosts.GetValueOrDefault(name);

    /// <summary>Lowest asking price that leaves the wanted profit after market tax; 0 when the cost is unknown.</summary>
    internal static uint LowestPrice(int cost, int minimumProfit)
    {
        if (cost <= 0) return 0;
        var wanted = (long)cost + Math.Max(0, minimumProfit);
        var price = Math.Clamp(wanted * 100 / 95, 1, PriceCalculator.MaximumPrice);
        while (price < PriceCalculator.MaximumPrice && BelowVendorPolicy.NetAfterTax((uint)price) < wanted) price++;
        return (uint)price;
    }

    /// <summary>Average price of same-quality sales in the last seven days; null without sales.</summary>
    internal static RecentSalesAverage? Average(IReadOnlyList<MarketSale>? sales, bool isHq, DateTimeOffset now, int pageLimit)
    {
        if (sales is null) return null;
        var recent = sales.Where(sale => sale.SoldAt <= now && now - sale.SoldAt <= TimeSpan.FromDays(7)).ToArray();
        var matching = recent.Where(sale => sale.IsHq == isHq).ToArray();
        if (matching.Length == 0) return null;
        // Universalis returns a limited number of sales per page; a full page of recent ones may miss older sales this week.
        var cutOff = recent.Length >= pageLimit;
        return new((uint)matching.Average(sale => (double)sale.PricePerUnit), matching.Length, !cutOff);
    }

    internal static long Profit(uint price, int cost) => (long)BelowVendorPolicy.NetAfterTax(price) - cost;
}

/// <summary>WholeWeek is false when only the latest sales were available.</summary>
internal sealed record RecentSalesAverage(uint Price, int Sales, bool WholeWeek);
