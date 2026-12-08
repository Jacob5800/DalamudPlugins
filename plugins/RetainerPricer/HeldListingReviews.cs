using System.Collections.Generic;

namespace RetainerPricer;

/// <summary>New items held for review but not decided yet: later retainers queue them again without another price check.</summary>
internal sealed class HeldListingReviews
{
    private readonly Dictionary<(uint ItemId, bool IsHq), PriceReviewEntry> held = [];
    internal void Hold(PriceReviewEntry entry) => held[(entry.Item.ItemId, entry.Item.IsHq)] = entry;
    internal void Release(uint itemId, bool isHq) => held.Remove((itemId, isHq));
    internal PriceReviewEntry? Find(uint itemId, bool isHq) => held.GetValueOrDefault((itemId, isHq));
    internal void Clear() => held.Clear();
}