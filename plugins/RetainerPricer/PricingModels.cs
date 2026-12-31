using System;
using System.Collections.Generic;

namespace RetainerPricer;

public enum PriceSource { Universalis, Local }
public enum PriceStrategy { MatchLowest, UndercutByOne, UndercutByAmount, UndercutByPercentage }
public enum RetainerVentureJob { Auto = 0, Combat = 1, Miner = 2, Botanist = 3, Fisher = 4 }
internal static class RetainerVentureIds
{
    public const uint QuickExploration = 395;
}

public static class RetainerVentureJobExtensions
{
    public static uint ClassJobCategoryRowId(this RetainerVentureJob job) => job switch
    {
        RetainerVentureJob.Miner => 17,
        RetainerVentureJob.Botanist => 18,
        RetainerVentureJob.Fisher => 19,
        RetainerVentureJob.Combat => 34,
        _ => 0
    };

    public static RetainerVentureJob DetectFromClassJobId(byte classJobId) => classJobId switch
    {
        16 => RetainerVentureJob.Miner,
        17 => RetainerVentureJob.Botanist,
        18 => RetainerVentureJob.Fisher,
        >= 1 and <= 7 => RetainerVentureJob.Combat,
        >= 19 => RetainerVentureJob.Combat,
        _ => RetainerVentureJob.Auto
    };

    public static string DisplayName(this RetainerVentureJob job) => job switch
    {
        RetainerVentureJob.Combat => "Combat",
        RetainerVentureJob.Miner => "Miner",
        RetainerVentureJob.Botanist => "Botanist",
        RetainerVentureJob.Fisher => "Fisher",
        _ => "Auto-detect"
    };
}

public sealed record ItemChoice(uint ItemId, string Name);
public sealed record RetainerVentureOption(uint TaskId, string Name, uint RetainerLevel, uint DurationMinutes,
    uint ClassJobCategoryRowId);
public sealed record CarriedItemCandidate(uint ItemId, string Name, bool IsHq, uint Quantity, int InventoryType, int Slot);
public sealed record MarketWorld(uint WorldId, string Name, string? DataCenterName = null);

public sealed record MarketListing(
    uint ItemId,
    bool IsHq,
    uint PricePerUnit,
    uint Quantity,
    ulong RetainerId,
    bool OnMannequin = false,
    uint WorldId = 0,
    string? WorldName = null,
    DateTimeOffset? ReviewedAt = null,
    string? RetainerName = null);

public sealed record MarketSale(bool IsHq, uint PricePerUnit, uint WorldId, string? WorldName, DateTimeOffset SoldAt);

internal sealed record PartStock(long Bags, long Storage, long Listed)
{
    internal long Total => Bags + Storage + Listed;

    internal static PartStock Count(uint itemId, Dictionary<uint, long>? bags, IReadOnlyList<RetainerListingCache> retainers)
    {
        long stored = 0, listed = 0;
        foreach (var retainer in retainers)
        {
            if (retainer.StoredParts?.TryGetValue(itemId, out var units) == true) stored += units;
            foreach (var listing in retainer.Listings)
                if (listing.ItemId == itemId) listed += listing.Quantity;
        }
        return new(bags != null && bags.TryGetValue(itemId, out var carried) ? carried : 0, stored, listed);
    }
}

public sealed class CharacterPartStock
{
    public string Name { get; set; } = "";
    public Dictionary<uint, long>? Bags { get; set; }
    public DateTimeOffset BagsAt { get; set; }
    public int? RosterSize { get; set; }
    public Dictionary<ulong, RetainerListingCache> Retainers { get; set; } = [];

    internal void Record(RetainerListingCache source, Func<uint, bool> isPart)
    {
        var previous = Retainers.GetValueOrDefault(source.RetainerId);
        Retainers[source.RetainerId] = new()
        {
            RetainerId = source.RetainerId,
            RefreshedAt = source.RefreshedAt,
            StoredParts = source.StoredParts ?? previous?.StoredParts,
            StorageAt = source.StoredParts == null ? previous?.StorageAt : source.RefreshedAt,
            Listings = source.Listings.Where(x => isPart(x.ItemId)).ToList()
        };
    }

    internal static Dictionary<uint, long>? SumBags(IEnumerable<CharacterPartStock> characters)
    {
        var bags = characters.Select(c => c.Bags).OfType<Dictionary<uint, long>>().ToList();
        return bags.Count == 0 ? null : bags.SelectMany(b => b).GroupBy(x => x.Key)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Value));
    }
}

public sealed class RetainerListingCache
{
    public uint WorldId { get; set; }
    public ulong RetainerId { get; set; }
    public string RetainerName { get; set; } = string.Empty;
    public DateTimeOffset RefreshedAt { get; set; }
    public ushort? VentureId { get; set; }
    public DateTimeOffset? VentureCompletesAt { get; set; }
    // Null means the storage pages were unavailable at the listing snapshot.
    public DateTimeOffset? StorageAt { get; set; }
    public Dictionary<uint, long>? StoredParts { get; set; }
    public List<RetainerListingCacheEntry> Listings { get; set; } = [];
    // Retainer gil when the listings were read; used to tell sales apart from listings you took down.
    public uint? Gil { get; set; }
    // Listings that disappeared before the retainer's gil showed the matching rise (the game can report it later).
    public List<RetainerListingCacheEntry> PendingSold { get; set; } = [];
    public DateTimeOffset? PendingSoldSince { get; set; }
    // When each listing (item|hq|quantity) was first seen unsold; a reprice keeps it, Keep restarts it.
    public Dictionary<string, DateTimeOffset> ListedSince { get; set; } = [];
}

public sealed record StaleListing(ulong RetainerId, string RetainerName, uint ItemId, bool IsHq, uint Quantity, uint Price, string Key, DateTimeOffset Since);

public sealed record RetainerListingCacheEntry(uint ItemId, bool IsHq, uint Quantity, uint Price);

// A listing that disappeared between two visits while the retainer's gil rose by at least its after-tax value.
public sealed class SalesPeriodPreference
{
    public int Period { get; set; } = 1;
    public string From { get; set; } = "";
    public string To { get; set; } = "";
    // The account-wide choice from before 0.5.5.17; only used for characters without a choice of their own.
    public string Character { get; set; } = "";
    public string Retainer { get; set; } = "";
    public ulong StockCharacter { get; set; }
    // Per logged-in character; 0 is the choice made while logged out.
    public Dictionary<ulong, SalesOwnerFilter> OwnerFilters { get; set; } = [];

    internal int Selected(int optionCount) => Period >= 0 && Period < optionCount ? Period : 1;

    // A character without its own choice takes over the old one only when that pointed at itself, not at an alt.
    internal SalesOwnerFilter FilterFor(ulong loggedIn, string? name)
    {
        if (OwnerFilters?.GetValueOrDefault(loggedIn) is { } own) return own;
        var keep = loggedIn == 0 || (!string.IsNullOrEmpty(Character) && Character == name);
        return new()
        {
            Character = keep ? Character : "",
            Retainer = keep ? Retainer : "",
            StockCharacter = loggedIn == 0 || StockCharacter == loggedIn || StockCharacter == ulong.MaxValue ? StockCharacter : 0
        };
    }

    internal void Remember(ulong loggedIn, SalesOwnerFilter filter) => (OwnerFilters ??= [])[loggedIn] = filter;
}

public sealed class SalesOwnerFilter
{
    // Empty means all characters or all retainers.
    public string Character { get; set; } = "";
    public string Retainer { get; set; } = "";
    // Items left: 0 follows login, ulong.MaxValue combines saved characters.
    public ulong StockCharacter { get; set; }
}

internal static class SalesFilters
{
    internal static void ValidateOwner(List<string> owners, ref string character, ref string retainer)
    {
        if (character.Length != 0 && (owners.Count < 2 || !owners.Contains(character)))
            character = retainer = string.Empty;
    }
}

public sealed record RetainerSaleRecord(ulong RetainerId, string RetainerName, uint WorldId, uint ItemId, bool IsHq,
    uint Quantity, uint UnitPrice, uint NetGil, DateTimeOffset DetectedAt, DateTimeOffset ListedSeenAt,
    bool FromGameMessage = false, DateTimeOffset? SoldAt = null, string? Buyer = null);

public sealed record PriceSnapshot(
    uint ItemId,
    uint WorldId,
    PriceSource Source,
    DateTimeOffset ObservedAt,
    IReadOnlyList<MarketListing> Listings,
    bool IsComplete = true,
    DateTimeOffset? MostRecentSaleAt = null,
    DateTimeOffset? RetrievedAt = null,
    bool WasCached = false,
    string? DataCenterName = null,
    string? RegionName = null,
    IReadOnlyList<MarketSale>? Sales = null);

public enum PriceRejection { None, CannotUndercutOneGil, BelowMinimum, InsufficientHistory, UnusualHistoryPrice, FarAboveSales }

public sealed record PriceProposal(uint LowestPrice, uint SuggestedPrice, int MatchingListings, string? Error,
    uint? SaleHistoryMedian = null, bool UsedSalesFallback = false, PriceRejection Rejection = PriceRejection.None, int MatchingSales = 0, uint? CheaperHqPrice = null,
    IReadOnlyList<MarketSale>? SalesUsed = null)
{
    public bool CanApply => Error is null;
}

internal sealed record TooltipQuality(decimal? Price, DateTimeOffset? Uploaded, decimal? LastPrice, DateTimeOffset? Sold, decimal? SalesPerDay);
internal sealed record TooltipMarketData(TooltipQuality Nq, TooltipQuality Hq);
