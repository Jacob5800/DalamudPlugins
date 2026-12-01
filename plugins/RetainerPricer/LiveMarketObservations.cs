namespace RetainerPricer;

// The lowest competing price seen on the live in-game marketboard while automation checked an item.
// On world scope it is newer and more reliable than a cached Universalis quote, so the undercut views prefer it.
internal sealed class LiveMarketObservations
{
    // Observations older than this are ignored; a stale live check is no better than Universalis.
    public static readonly TimeSpan MaximumAge = TimeSpan.FromHours(6);

    private readonly Dictionary<(uint WorldId, uint ItemId, bool Hq), (uint Lowest, DateTimeOffset At)> seen = [];
    private readonly object gate = new();

    // lowest == 0 means a complete live check found no competing listing of that quality.
    public void Record(PriceSnapshot snapshot, uint itemId, bool isHq, IReadOnlySet<ulong> ownRetainerIds)
    {
        if (snapshot.Source != PriceSource.Local || !snapshot.IsComplete || snapshot.ItemId != itemId || snapshot.WorldId == 0 ||
            snapshot.Listings is null) return;
        uint lowest = 0;
        foreach (var listing in snapshot.Listings)
        {
            if (listing is null || listing.ItemId != itemId || listing.IsHq != isHq || listing.OnMannequin || listing.PricePerUnit == 0)
                continue;
            // Own stock cannot be excluded without the retainer ID, so the whole observation is unusable.
            if (listing.RetainerId == 0) return;
            if (ownRetainerIds.Contains(listing.RetainerId)) continue;
            if (lowest == 0 || listing.PricePerUnit < lowest) lowest = listing.PricePerUnit;
        }
        lock (gate) seen[(snapshot.WorldId, itemId, isHq)] = (lowest, snapshot.ObservedAt);
    }

    public bool TryGet(uint worldId, uint itemId, bool isHq, DateTimeOffset now, out uint lowest, out DateTimeOffset observedAt)
    {
        lock (gate)
        {
            if (seen.TryGetValue((worldId, itemId, isHq), out var value) && value.At <= now && now - value.At <= MaximumAge)
            {
                (lowest, observedAt) = value;
                return true;
            }
        }
        lowest = 0;
        observedAt = default;
        return false;
    }
}
