using System;
using System.Collections.Generic;

namespace RetainerPricer;

public static class PriceCalculator
{
    public const uint MaximumPrice = 999_999_999;
    public const int SaleHistoryDays = 45;
    public static readonly TimeSpan RequiredSaleHistoryWindow = TimeSpan.FromDays(SaleHistoryDays);

    // A thinly listed item takes its price from whoever listed it, so it is compared with what actually sold.
    public const int ThinMarketListings = 3;
    public const uint UnverifiedHighPrice = 100_000;

    /// <summary>The same result as the pricing rule, plus the sales its median was taken from (newest first), so they can be shown.</summary>
    public static PriceProposal Calculate(
        PriceSnapshot snapshot,
        uint itemId,
        uint worldId,
        bool isHq,
        IReadOnlySet<ulong> ownRetainerIds,
        uint minimumPrice,
        DateTimeOffset now,
        TimeSpan? maxAge,
        string? dataCenterName = null,
        PriceStrategy strategy = PriceStrategy.UndercutByOne,
        int undercutGilAmount = 1, double undercutPercentage = 1,
        bool requireRecentSale = true, bool allowSalesFallback = false, bool checkThinMarket = false,
        uint? currentPrice = null, bool allowIncrease = true)
    {
        var proposal = CalculateCore(snapshot, itemId, worldId, isHq, ownRetainerIds, minimumPrice, now, maxAge, dataCenterName,
            strategy, undercutGilAmount, undercutPercentage, requireRecentSale, allowSalesFallback, checkThinMarket, currentPrice, allowIncrease);
        if (snapshot?.Sales is not { } all || proposal.MatchingSales == 0) return proposal;
        var used = all.Where(sale => sale.IsHq == isHq && sale.PricePerUnit is > 0 and <= MaximumPrice && sale.SoldAt <= now &&
            now - sale.SoldAt <= RequiredSaleHistoryWindow).OrderByDescending(sale => sale.SoldAt).ToList();
        return proposal with { SalesUsed = used };
    }

    private static PriceProposal CalculateCore(
        PriceSnapshot snapshot,
        uint itemId,
        uint worldId,
        bool isHq,
        IReadOnlySet<ulong> ownRetainerIds,
        uint minimumPrice,
        DateTimeOffset now,
        TimeSpan? maxAge,
        string? dataCenterName,
        PriceStrategy strategy,
        int undercutGilAmount, double undercutPercentage,
        bool requireRecentSale, bool allowSalesFallback, bool checkThinMarket,
        uint? currentPrice, bool allowIncrease)
    {
        static PriceProposal Fail(string message, uint lowest = 0, int count = 0, uint? salesMedian = null, PriceRejection rejection = PriceRejection.None)
            => new(lowest, 0, count, message, salesMedian, Rejection: rejection);

        if (snapshot is null || itemId == 0 || worldId == 0)
            return Fail("Select an item and selling world, then fetch prices.");
        if (snapshot.ItemId != itemId || snapshot.WorldId != worldId ||
            !StringComparer.OrdinalIgnoreCase.Equals(snapshot.DataCenterName, dataCenterName))
            return Fail("These prices belong to another item or market scope. Fetch prices again.");
        if (snapshot.Source is not (PriceSource.Local or PriceSource.Universalis))
            return Fail("The price source is not recognized. Fetch prices again.");
        if (!Enum.IsDefined(strategy))
            return Fail("The pricing strategy is not recognized. Choose a pricing strategy and fetch prices again.");
        if (!snapshot.IsComplete)
            return Fail("The market results are incomplete. Refresh price data before applying.");
        if (snapshot.Listings is null || ownRetainerIds is null)
            return Fail("Market or retainer data is missing. Fetch prices again.");
        if (maxAge is { } maximumAge && maximumAge <= TimeSpan.Zero)
            return Fail("The maximum price age must be greater than zero.");
        if (snapshot.ObservedAt == default || snapshot.ObservedAt > now)
            return Fail("The market timestamp is missing or in the future. Fetch prices again.");
        if (maxAge is { } ageLimit && now - snapshot.ObservedAt > ageLimit)
            return Fail("These market prices are too old. Refresh prices before applying.");
        var hasRecentSale = snapshot.MostRecentSaleAt is { } mostRecentSaleAt
            && mostRecentSaleAt <= now
            && now - mostRecentSaleAt <= RequiredSaleHistoryWindow;
        if (minimumPrice > MaximumPrice)
            return Fail("The minimum price exceeds the game's maximum asking price.");

        uint lowest = uint.MaxValue, lowestHq = uint.MaxValue;
        var matches = 0;
        foreach (var listing in snapshot.Listings)
        {
            // Reject corrupt data instead of silently hiding a possibly cheaper listing.
            if (listing is null || listing.ItemId != itemId || listing.PricePerUnit is 0 or > MaximumPrice ||
                listing.Quantity == 0)
                return Fail("A market listing is invalid. Refresh prices before applying.");
            // A normal-quality item should not cost more than the cheapest high-quality copy, so that is tracked too.
            if (!isHq && listing.IsHq && !listing.OnMannequin && listing.RetainerId != 0 && !ownRetainerIds.Contains(listing.RetainerId))
                lowestHq = Math.Min(lowestHq, listing.PricePerUnit);
            if (listing.IsHq != isHq || listing.OnMannequin)
                continue;
            if (listing.RetainerId == 0)
                return Fail("A matching listing did not include its retainer ID, so your own stock cannot be excluded safely. No price will be applied.");
            if (ownRetainerIds.Contains(listing.RetainerId)) continue;

            lowest = Math.Min(lowest, listing.PricePerUnit);
            matches++;
        }

        uint Price(uint from) => strategy switch
        {
            PriceStrategy.MatchLowest => from,
            PriceStrategy.UndercutByAmount => (uint)Math.Max(1L, (long)from - Math.Clamp(undercutGilAmount, 1, 10_000)),
            PriceStrategy.UndercutByPercentage => (uint)Math.Max(1m, decimal.Floor((decimal)from *
                (100m - (decimal)(double.IsFinite(undercutPercentage) ? Math.Clamp(undercutPercentage, 1, 100) : 1)) / 100m)),
            _ => from - 1
        };
        var floor = Math.Max(1u, minimumPrice);
        PriceProposal CompareHq(PriceProposal proposal)
        {
            var nqPrice = proposal.CanApply && (allowIncrease || currentPrice is null || proposal.SuggestedPrice <= currentPrice)
                ? proposal.SuggestedPrice : currentPrice ?? proposal.SuggestedPrice;
            if (lowestHq == uint.MaxValue || nqPrice <= lowestHq || floor > lowestHq) return proposal;
            var alternative = lowestHq == 1 ? 1u : Math.Max(floor, Price(lowestHq));
            return proposal with { CheaperHqPrice = alternative };
        }
        uint? salesMedian = null;
        var matchingSales = 0;
        var unusualHistory = false;
        if (snapshot.Sales is not null)
        {
            var sales = (snapshot.Sales ?? []).Where(sale => sale.IsHq == isHq &&
                sale.PricePerUnit is > 0 and <= MaximumPrice && sale.SoldAt <= now &&
                now - sale.SoldAt <= RequiredSaleHistoryWindow).Select(sale => sale.PricePerUnit).Order().ToArray();
            matchingSales = sales.Length;
            if (sales.Length > 0)
            {
                salesMedian = sales.Length % 2 == 1 ? sales[sales.Length / 2]
                    : (uint)(((ulong)sales[sales.Length / 2 - 1] + sales[sales.Length / 2]) / 2);
                unusualHistory = sales.Any(price => (ulong)price * 4 < salesMedian.Value || (ulong)price > (ulong)salesMedian.Value * 5);
            }
        }
        if (matches == 0 && allowSalesFallback && matchingSales < 3)
            return CompareHq(new PriceProposal(0, 0, 0, $"Only {matchingSales} matching-quality sales in the last 45 days. Choose a price or skip this item.",
                salesMedian, Rejection: PriceRejection.InsufficientHistory, MatchingSales: matchingSales));
        var usedSalesFallback = matches == 0 && allowSalesFallback && salesMedian.HasValue;
        if (usedSalesFallback) lowest = salesMedian!.Value;
        if (matches == 0 && !usedSalesFallback)
        {
            if (snapshot.Source == PriceSource.Universalis)
                return CompareHq(Fail(salesMedian is { } median
                    ? $"No competing listings of the same quality. Price unchanged; 45-day sales median {median:N0} gil is reference only."
                    : "No competing listings of the same quality or matching sales in the last 45 days. No price will be applied.", salesMedian: salesMedian));
            return CompareHq(Fail("No competing listings of the same quality were found. No automatic price was applied."));
        }
        if (requireRecentSale && snapshot.Source == PriceSource.Universalis && !hasRecentSale)
            return CompareHq(Fail("Universalis has no sale history for this item in the last 45 days. No price will be applied.", lowest, matches));
        if (strategy != PriceStrategy.MatchLowest && lowest == 1)
            return CompareHq(Fail("The lowest competing price is already 1 gil and cannot be undercut.", lowest, matches, rejection: PriceRejection.CannotUndercutOneGil));

        var suggested = Price(lowest);

        if (suggested < floor)
            return CompareHq(Fail($"The selected pricing rule would go below your minimum of {floor:N0} gil. No price will be applied.", lowest, matches, rejection: PriceRejection.BelowMinimum));

        if (usedSalesFallback && salesMedian is { } medianPrice &&
            (unusualHistory || (ulong)suggested * 4 < medianPrice || (ulong)suggested > (ulong)medianPrice * 5))
            return CompareHq(new PriceProposal(lowest, suggested, matches,
                unusualHistory
                    ? "Recent sale history contains prices below 25% or above 5x its median. Approve a price or skip this item."
                    : "The proposed price is below 25% or above 5x the recent sales median. Approve a price or skip this item.",
                salesMedian, usedSalesFallback, PriceRejection.UnusualHistoryPrice, matchingSales));
        if (checkThinMarket && !usedSalesFallback && matches <= ThinMarketListings)
        {
            string? doubt = null;
            if (matchingSales >= 3 && salesMedian is { } typical)
            {
                if ((ulong)suggested > (ulong)typical * 2)
                    doubt = $"Only {matches} competing listing(s), and {suggested:N0} gil is over 200% of the {typical:N0} gil sales median. Approve a price or skip this item.";
            }
            else if (suggested >= UnverifiedHighPrice)
                doubt = $"Only {matches} competing listing(s) and too few recent sales to confirm {suggested:N0} gil. Approve a price or skip this item.";
            if (doubt is not null)
                return CompareHq(new PriceProposal(lowest, suggested, matches, doubt, salesMedian, false, PriceRejection.FarAboveSales, matchingSales));
        }
        return CompareHq(new PriceProposal(lowest, suggested, matches, null, salesMedian, usedSalesFallback, MatchingSales: matchingSales));
    }
}
