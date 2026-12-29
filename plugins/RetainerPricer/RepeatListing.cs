namespace RetainerPricer;

// A listing of an item already checked in this run. When the reused result would leave its price alone, there is
// nothing to do in its sale window, so it is not opened.
internal static class RepeatListing
{
    // The row's final status, or null when the sale window is needed (a new price, a review, or no usable price).
    internal static string? UnchangedStatus(PriceProposal proposal, uint currentPrice, bool? allowIncrease, bool needsReview)
    {
        if (!proposal.CanApply) return null;
        // Same rule and order as PricingController.ScanReceived.
        if (proposal.SuggestedPrice > currentPrice && allowIncrease is false && proposal.CheaperHqPrice is null)
            return "Price increase disabled in Settings";
        return !needsReview && proposal.SuggestedPrice == currentPrice ? "Already priced" : null;
    }
}
