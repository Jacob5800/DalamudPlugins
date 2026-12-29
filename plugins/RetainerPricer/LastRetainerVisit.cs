namespace RetainerPricer;

internal static class LastRetainerVisit
{
    // True when every retainer after this one is known to have no listings, so an update pass will not open it.
    // A retainer whose count is unknown may still be opened.
    internal static bool IsLast(IReadOnlyList<ulong> retainerIds, int index, IReadOnlyDictionary<ulong, int> listingCounts) =>
        index >= 0 && index < retainerIds.Count &&
        retainerIds.Skip(index + 1).All(id => listingCounts.TryGetValue(id, out var count) && count == 0);
}
