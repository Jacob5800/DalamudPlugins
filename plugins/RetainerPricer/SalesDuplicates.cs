using System;
using System.Collections.Generic;
using System.Linq;

namespace RetainerPricer;

/// <summary>
/// A sale can reach the plugin twice: read from the game's Sale History window, and detected from a retainer visit or
/// sale notice. These rules pair the two so each sale is counted once.
/// </summary>
internal static class SalesDuplicates
{
    private static readonly TimeSpan Slack = TimeSpan.FromMinutes(2);

    // Added by the history window import and not yet matched to anything the plugin detected itself.
    public static bool IsImportOnly(RetainerSaleRecord sale) =>
        !sale.FromGameMessage && sale.SoldAt is { } sold && sale.DetectedAt == sold && sale.ListedSeenAt == sold;

    private static bool SameSale(RetainerSaleRecord imported, uint itemId, bool isHq, uint quantity, ulong retainerId, long netGil) =>
        imported.ItemId == itemId && imported.IsHq == isHq && imported.Quantity == quantity &&
        (retainerId == 0 || imported.RetainerId == retainerId) &&
        Math.Abs(imported.NetGil - netGil) <= Math.Max(2, netGil / 40);

    /// <summary>Index of an import-only record for a sale detected now, sold after <paramref name="listedSeenAt"/>; -1 if none.</summary>
    public static int FindImported(IReadOnlyList<RetainerSaleRecord> history, uint itemId, bool isHq, uint quantity,
        ulong retainerId, long netGil, DateTimeOffset listedSeenAt, DateTimeOffset now)
    {
        for (var index = 0; index < history.Count; index++)
        {
            var sale = history[index];
            if (IsImportOnly(sale) && SameSale(sale, itemId, isHq, quantity, retainerId, netGil) &&
                sale.SoldAt >= listedSeenAt - Slack && sale.SoldAt <= now + Slack)
                return index;
        }
        return -1;
    }

    /// <summary>Removes import-only records that repeat a detected sale, one for one. Returns how many were removed.</summary>
    public static int Clean(List<RetainerSaleRecord> history)
    {
        var imports = history.Where(IsImportOnly).ToList();
        var detected = history.Where(sale => !IsImportOnly(sale)).ToList();
        var used = new bool[detected.Count];
        var removed = 0;

        int Find(Func<RetainerSaleRecord, bool> match)
        {
            for (var index = 0; index < detected.Count; index++)
                if (!used[index] && match(detected[index])) return index;
            return -1;
        }

        void Remove(RetainerSaleRecord imported)
        {
            var at = history.FindIndex(sale => ReferenceEquals(sale, imported));
            if (at >= 0) { history.RemoveAt(at); removed++; }
        }

        var remaining = new List<RetainerSaleRecord>();
        // First the pairs that already agree on the sale time.
        foreach (var imported in imports)
        {
            var found = Find(sale => sale.SoldAt == imported.SoldAt && sale.ItemId == imported.ItemId && sale.IsHq == imported.IsHq &&
                sale.Quantity == imported.Quantity && (sale.RetainerId == 0 || sale.RetainerId == imported.RetainerId));
            if (found >= 0) { used[found] = true; Remove(imported); }
            else remaining.Add(imported);
        }
        // Then detected sales that never received a time: the import falls inside their listed-to-detected window.
        foreach (var imported in remaining)
        {
            var found = Find(sale => sale.SoldAt is null &&
                SameSale(imported, sale.ItemId, sale.IsHq, sale.Quantity, sale.RetainerId, sale.NetGil) &&
                imported.SoldAt >= sale.ListedSeenAt - Slack && imported.SoldAt <= sale.DetectedAt + Slack);
            if (found < 0) continue;
            used[found] = true;
            var target = detected[found];
            var at = history.FindIndex(sale => ReferenceEquals(sale, target));
            if (at >= 0)
                history[at] = target with { RetainerId = imported.RetainerId, RetainerName = imported.RetainerName,
                    NetGil = imported.NetGil, SoldAt = imported.SoldAt, Buyer = imported.Buyer };
            Remove(imported);
        }
        return removed;
    }
}
