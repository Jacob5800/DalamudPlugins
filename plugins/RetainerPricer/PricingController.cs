namespace RetainerPricer;

internal sealed class PriceRow(SellItem item, string retainerName = "")
{
    public SellItem Item { get; set; } = item;
    public string RetainerName { get; } = retainerName;
    public PriceSnapshot? Snapshot { get; set; }
    public MarketSale? LastRecordedSale => (Snapshot?.Sales ?? [])
        .Where(sale => sale.IsHq == Item.IsHq && sale.SoldAt <= DateTimeOffset.UtcNow &&
            DateTimeOffset.UtcNow - sale.SoldAt <= PriceCalculator.RequiredSaleHistoryWindow)
        .OrderByDescending(sale => sale.SoldAt).FirstOrDefault();
    public PriceProposal? Proposal { get; set; }
    public string Status { get; set; } = "Waiting";
    public PriceReviewEntry? Review { get; set; }
    public bool ReviewSkipped { get; set; }
    public bool SummaryRecorded { get; set; }
    public PriceCacheKey? FailedLookup { get; set; }
}

internal sealed class PriceReviewEntry(SellItem item, PriceProposal proposal, string reason,
    CarriedItemCandidate? candidate = null)
{
    public SellItem Item { get; } = item;
    public CarriedItemCandidate? Candidate { get; } = candidate;
    public PriceProposal Proposal { get; } = proposal;
    public string Reason { get; } = reason;
    public bool Selected { get; set; }
    public bool VendorInstead { get; set; }
    // Lowest price that keeps the wanted profit on a submarine part; 0 when that rule does not apply.
    public uint ProfitPrice { get; init; }
    // Another listing of the same part that is already being asked about; its answer counts for this one too.
    public PriceReviewEntry? Lead { get; init; }
    public void FollowLead()
    {
        if (Lead is null) return;
        Price = Lead.Price;
        Selected = Lead.Selected && !Lead.VendorInstead;
        VendorInstead = false;
    }
    public bool CanVendor { get; set; }
    public bool Decided { get; set; }
    public bool Finished { get; set; }
    public int Price { get; set; } = (int)(proposal.Rejection == PriceRejection.FarAboveSales && proposal.SaleHistoryMedian is { } typical ? typical
        : proposal.SuggestedPrice > 0 ? proposal.SuggestedPrice : proposal.SaleHistoryMedian ?? item.CurrentPrice);
}

internal sealed class PricingController : IDisposable
{
    private enum Work { Idle, Single, Manual, Scan, AutoUpdateAllRetainers, SnapshotAllRetainers, MarketboardLookup, BatchListing }
    private enum Step
    {
        Start, Opening, WaitingToCompare, Quote, Closing,
        ExistingWaitingToCompare, ExistingRetryClosingCompare, ExistingClosingCompare, ExistingClosingSell,
        ClosingListingCompare, ListingRetryClosingCompare, ClosingSkippedCompare,
        ClosingSkippedSell, Confirming, VendorSweeping, AutoStartRetainer, AutoCloseSellList, AutoWaitRetainerMenu,
        AutoWaitPicker, AutoSelectRetainer, AutoWaitTargetMenu, AutoSelectSellMenu, AutoReadHistory, AutoWaitSellList
    }
    private readonly NativeMarketBridge bridge;
    private readonly UniversalisClient universalis;
    private readonly PluginConfig config;
    private readonly IReadOnlySet<uint> marketableItemIds;
    private readonly Action saveConfiguration;
    private CancellationTokenSource cancellation = new();
    private Task<PriceSnapshot>? quoteTask;
    private bool disposed;
    private Work work;
    private Step step;
    private int index;
    private long seenDialog = -1;
    private DateTimeOffset nextTick;
    private DateTimeOffset deadline;
    private DateTimeOffset listingOpenRetryAt;
    private bool listingOpenRetried;
    private string? pendingSkipMessage;
    private PriceCacheKey? pendingSkipLookup;
    private bool suppressAutoPriceUntilSellWindowCloses;
    private SellItem? workingItem;
    private ManualQuoteTarget? manualTarget;
    private MarketSession? session;
    private bool autoApply;
    private bool localRequested;
    private readonly MarketComparisonRetry localRetry = new();
    private PriceSnapshot? pendingHistoryListings;
    private Task<PriceSnapshot>? historyTask;
    internal GameSaleHistory GameHistory { get; } = new();
    private (PriceSnapshot Live, DateTimeOffset Until)? awaitingGameHistory;
    private DateTimeOffset localRequestedAt;
    private readonly List<PriceReviewEntry> priceReviews = [];
    public IReadOnlyList<PriceReviewEntry> PendingPriceReviews => priceReviews;
    public bool WaitingForPriceReviews { get; private set; }
    private bool applyingPriceReviews;
    private bool deferringListingReview;

    private void ResetPriceReviews()
    {
        priceReviews.Clear();
        WaitingForPriceReviews = false;
        applyingPriceReviews = false;
        deferringListingReview = false;
    }


    internal int PartCost(uint itemId, string name) => PartProfitPolicy.CostFor(config.ItemCostPrices, itemId, name);

    /// <summary>Lowest asking price for a submarine part that keeps the minimum profit; 0 when the rule does not apply.</summary>
    internal uint PartProfitPrice(uint itemId, string name) => config.PartProfitWarning && IsStrifePart(itemId)
        ? PartProfitPolicy.LowestPrice(PartCost(itemId, name), config.PartMinimumProfit) : 0;

    private readonly Dictionary<(uint WorldId, uint ItemId, int Scope), (Task<PriceSnapshot> Task, DateTimeOffset At)> weekSales = [];

    private int PartScope(SellItem item) => string.IsNullOrWhiteSpace(item.Session.DataCenterName) ? 0 : ScopeFor(item.ItemId);

    private string PartPlace(SellItem item) => PartScope(item) switch
    {
        2 => "your region",
        1 => item.Session.DataCenterName!,
        _ => item.Session.WorldName
    };

    /// <summary>The cheapest listing from other sellers in the item's price scope, for the low-profit warning.</summary>
    internal string LowestListingText(SellItem item, PriceProposal proposal) => proposal.MatchingListings <= 0
        ? $"Nobody else is selling this in {PartPlace(item)} right now."
        : $"Lowest price from other sellers in {PartPlace(item)}: {proposal.LowestPrice:N0} gil ({proposal.MatchingListings:N0} {(proposal.MatchingListings == 1 ? "listing" : "listings")})";

    /// <summary>One line with the last seven days' average in the item's price scope, for the low-profit warning.</summary>
    internal string WeekAverageText(SellItem item, out bool enough)
    {
        enough = false;
        var scope = PartScope(item);
        var place = PartPlace(item);
        var key = (item.Session.WorldId, item.ItemId, scope);
        var now = DateTimeOffset.UtcNow;
        // Shared by every listing of the same part; a failed lookup is tried again after a minute.
        if (!weekSales.TryGetValue(key, out var lookup) ||
            (lookup.Task.IsCompleted && now - lookup.At > TimeSpan.FromMinutes(lookup.Task.IsCompletedSuccessfully ? 30 : 1)))
            weekSales[key] = lookup = (universalis.FetchAsync(item.Session.WorldId, item.ItemId, default, 30,
                scope == 0 ? null : item.Session.DataCenterName, scope == 2), now);
        if (!lookup.Task.IsCompleted) return $"7-day average in {place}: loading...";
        if (lookup.Task.Exception is not null || !lookup.Task.IsCompletedSuccessfully) return $"7-day average in {place}: not available right now.";
        if (PartProfitPolicy.Average(lookup.Task.Result.Sales, item.IsHq, now, UniversalisClient.HistoryEntryLimit) is not { } average) return $"No sales in {place} in the last 7 days.";
        var wanted = PartProfitPrice(item.ItemId, item.Name);
        enough = average.Price >= wanted;
        return $"{(average.WholeWeek ? "7-day average" : "Average of the latest sales")} in {place}: {average.Price:N0} gil ({average.Sales:N0} {(average.Sales == 1 ? "sale" : "sales")}), " +
            (enough ? "enough for your minimum profit" : $"{wanted - average.Price:N0} short of your minimum profit");
    }

    private string? LowProfitReason(SellItem item, uint price)
    {
        var wanted = PartProfitPrice(item.ItemId, item.Name);
        if (price >= wanted) return null;
        var cost = PartCost(item.ItemId, item.Name);
        var profit = PartProfitPolicy.Profit(price, cost);
        return $"Low profit: {price:N0} gil makes {(profit < 0 ? "a loss of " : "")}{Math.Abs(profit):N0} gil after tax (cost {cost:N0}). " +
            $"For {config.PartMinimumProfit:N0} profit, list at {wanted:N0} or more";
    }

    // A low-profit part is asked about once per run: the price chosen then replaces the market price for its other listings.
    private bool TryUseChosenPartPrice(SellItem item, PriceProposal proposal, out PriceProposal chosen)
    {
        chosen = proposal;
        if (!proposal.CanApply || LowProfitReason(item, proposal.SuggestedPrice) is null ||
            listingPriceRejections.ApprovedPrice(item.ItemId, item.IsHq) is not { } price) return false;
        chosen = new PriceProposal(proposal.LowestPrice, price, proposal.MatchingListings, null);
        bridge.LogAutomationDiagnostic($"Low-profit choice reused item={item.ItemId}, HQ={item.IsHq}, retainer={item.Session.RetainerId}, market={proposal.SuggestedPrice}, price={price}");
        return true;
    }

    private string PriceReviewReason(SellItem item, PriceProposal proposal)
    {
        List<string> reasons = [];
        // Also asks when the listing already has this price: an unprofitable listing should not pass unnoticed.
        if (proposal.CanApply && LowProfitReason(item, proposal.SuggestedPrice) is { } lowProfit) reasons.Add(lowProfit);
        var vendorValue = bridge.VendorUnitPrice(item.ItemId, item.IsHq);
        if (!config.Active(RuleList.DontVendor).Items.Contains(item.ItemId) && BelowVendorPolicy.OfferAtOneGilFloor(proposal.Rejection, vendorValue))
            reasons.Add($"Lowest market offer is 1 gil. Selling to an NPC pays {vendorValue:N0} gil each");
        if (proposal.Rejection is PriceRejection.InsufficientHistory or PriceRejection.UnusualHistoryPrice or PriceRejection.FarAboveSales)
            reasons.Add(proposal.Error ?? "Sale-history approval required");
        if (proposal.CanApply && proposal.SuggestedPrice != item.CurrentPrice)
        {
            if (BelowVendorPolicy.RequiresReview(item.IsExisting, item.CurrentPrice, proposal.SuggestedPrice, vendorValue))
                reasons.Add($"Below NPC value after tax (NPC {vendorValue:N0} gil, market nets {BelowVendorPolicy.NetAfterTax(proposal.SuggestedPrice):N0})");
            if (item.IsExisting && proposal.SuggestedPrice > item.CurrentPrice && config.AllowListingPriceIncreases is null)
                reasons.Add("Price increase");
            if (item.IsExisting && (decimal)proposal.SuggestedPrice * 100 <
                (decimal)item.CurrentPrice * (100 - config.PriceDropReviewPercentFor(item.CurrentPrice)))
                reasons.Add("Large price drop");
        }
        if (!item.IsHq && proposal.CheaperHqPrice is { } cheaperHq)
            reasons.Add($"A cheaper high-quality listing is available. HQ-based price: {cheaperHq:N0} gil");
        return string.Join(" · ", reasons);
    }

    private PriceReviewEntry AddPriceReview(SellItem item, PriceProposal proposal, string reason,
        CarriedItemCandidate? candidate = null)
    {
        var profitPrice = proposal.CanApply && LowProfitReason(item, proposal.SuggestedPrice) is not null
            ? PartProfitPrice(item.ItemId, item.Name) : 0;
        var entry = new PriceReviewEntry(item, proposal, reason, candidate)
        {
            ProfitPrice = profitPrice,
            Lead = profitPrice == 0 ? null : priceReviews.FirstOrDefault(other => !other.Decided && other.Lead is null && other.ProfitPrice > 0 &&
                other.Item.ItemId == item.ItemId && other.Item.IsHq == item.IsHq)
        };
        var vendorValue = bridge.VendorUnitPrice(item.ItemId, item.IsHq);
        entry.CanVendor = !config.Active(RuleList.DontVendor).Items.Contains(item.ItemId) &&
            (BelowVendorPolicy.OfferAtOneGilFloor(proposal.Rejection, vendorValue) || (proposal.CanApply &&
                BelowVendorPolicy.RequiresReview(item.IsExisting, item.CurrentPrice, proposal.SuggestedPrice, vendorValue)));
        priceReviews.Add(entry);
        if (candidate is not null) heldReviews.Hold(entry);
        return entry;
    }

    public void ApplyPriceReviewDecisions(bool skipAll)
    {
        if (!WaitingForPriceReviews) return;
        foreach (var entry in priceReviews.Where(entry => !entry.Decided)) entry.FollowLead();
        if (!skipAll && priceReviews.Any(entry => !entry.Decided && entry.Selected && !entry.VendorInstead &&
            (entry.Price < Math.Max(1, config.MinimumPrice) || entry.Price > PriceCalculator.MaximumPrice)))
        { Status = "Enter a valid price for every selected item before continuing."; return; }
        foreach (var entry in priceReviews.Where(entry => !entry.Decided))
        {
            entry.Decided = true;
            entry.Selected &= !skipAll;
            heldReviews.Release(entry.Item.ItemId, entry.Item.IsHq);
            if (entry is { Selected: true, VendorInstead: false, ProfitPrice: > 0 })
                listingPriceRejections.ApprovePrice(entry.Item.ItemId, entry.Item.IsHq, (uint)entry.Price);
            if (!entry.Selected)
            {
                // Another entry for the same item may have been approved; that one still goes ahead.
                if (!priceReviews.Any(other => other != entry && (other.Selected && !skipAll) &&
                        other.Item.ItemId == entry.Item.ItemId && other.Item.IsHq == entry.Item.IsHq))
                    listingPriceRejections.Decline(entry.Item.ItemId, entry.Item.IsHq);
                entry.Finished = true;
                if (entry.Candidate is not null)
                {
                    listingSkipped++;
                    RunSummary?.Skip("Price review declined", entry.Item.Name);
                }
                var row = Rows.FirstOrDefault(row => ReferenceEquals(row.Review, entry));
                if (row is not null)
                {
                    row.Status = "Skipped by user at price review";
                    row.ReviewSkipped = true;
                    RecordRowOutcome(row);
                }
            }
            bridge.LogAutomationDiagnostic($"Batch price review item={entry.Item.ItemId}, HQ={entry.Item.IsHq}, retainer={entry.Item.Session.RetainerId}, selected={entry.Selected}, vendor={entry.VendorInstead}, price={entry.Price}");
        }
        WaitingForPriceReviews = false;
        applyingPriceReviews = true;
        if (work == Work.BatchListing)
            batchCandidates.AddRange(priceReviews.Where(entry => entry.Selected && entry.Candidate is not null).Select(entry => entry.Candidate!));
        else
        {
            index = Rows.FindIndex(row => row.Review is { Selected: true, Finished: false });
            if (index < 0) index = Rows.Count;
        }
        workingItem = null;
        ResetRequest();
        step = Step.Start;
        nextTick = DateTimeOffset.UtcNow;
    }

    private readonly RunPriceCache runPrices = new();
    private bool automationPriceSession;
    public AutomationRunSummary? RunSummary { get; private set; }
    private bool historyLookupFailed;
    private bool CanReuseRunPrices => automationPriceSession || work is Work.Scan or Work.AutoUpdateAllRetainers or Work.BatchListing;

    public void BeginAutomationPriceSession(AutomationRunSummary summary)
    {
        RunSummary = summary;
        runPrices.Clear();
        listingPriceRejections.ForgetDeclined();
        heldReviews.Clear();
        historyReadAt.Clear();
        automationPriceSession = true;
    }

    public void EndAutomationPriceSession()
    {
        runPrices.Clear();
        automationPriceSession = false;
        RunSummary = null;
    }

    private void StartStandalonePriceSession()
    {
        if (automationPriceSession) return;
        runPrices.Clear();
        listingPriceRejections.ForgetDeclined();
        heldReviews.Clear();
    }

    private PriceCacheKey RunPriceKey(SellItem item)
    {
        var itemScope = ScopeFor(item.ItemId);
        var scope = SourceFor(item.ItemId) == PriceSource.Local ? "world" : itemScope == 2
            ? $"region:{item.Session.DataCenterName}" : itemScope == 1
            ? $"dc:{item.Session.DataCenterName}" : "world";
        return new(item.Session.ContentId, item.Session.WorldId, item.ItemId, item.IsHq, SourceFor(item.ItemId), scope);
    }

    private void RememberRunQuote(SellItem item, PriceSnapshot snapshot)
    {
        if (!CanReuseRunPrices || historyLookupFailed || !bridge.TryGetOwnRetainerIds(out var ownIds) ||
            !ownIds.Contains(item.Session.RetainerId)) return;
        liveObservations.Record(snapshot, item.ItemId, item.IsHq, ownIds);
        var scope = snapshot.Source == PriceSource.Universalis && ScopeFor(item.ItemId) != 0
            ? item.Session.DataCenterName : null;
        var result = PriceCalculator.Calculate(snapshot, item.ItemId, item.Session.WorldId, item.IsHq,
            ownIds, 1, DateTimeOffset.UtcNow, null, scope, requireRecentSale: false, allowSalesFallback: true);
        if (result.CanApply || result.Rejection is PriceRejection.InsufficientHistory or PriceRejection.UnusualHistoryPrice
            or PriceRejection.BelowMinimum or PriceRejection.CannotUndercutOneGil)
            runPrices.Remember(RunPriceKey(item), snapshot);
    }

    // Source chosen for the whole run. An item whose own price scope is Data Center or Region always uses Universalis,
    // because live marketboard listings only cover the home world.
    private PriceSource batchSource;
    private PriceSource workSource => SourceFor(workingItem?.ItemId ?? 0);
    private PriceSource SourceFor(uint itemId) =>
        batchSource == PriceSource.Local && itemId != 0 && config.PriceScopeFor(itemId) != 0 ? PriceSource.Universalis : batchSource;
    private bool IsStrifePart(uint itemId) => config.StrifeMatchPricing && itemId != 0 && bridge.IsSubmarinePartItem(itemId);
    private int ScopeFor(uint itemId) => config.PriceScopeFor(itemId);
    private uint submittedPrice;
    private List<CarriedItemCandidate> batchCandidates = [];
    private HashSet<int> preListingSlots = [];
    private CarriedItemCandidate? listingCandidate;
    private uint listingSubmittedPrice;
    private uint requestedListingQuantity;
    public CarriedItemCandidate? LargeStackReviewItem { get; private set; }
    // Strife stock warning: an item already listed this many times asks before listing more.
    public const int StrifeStockWarningCount = 5;
    public CarriedItemCandidate? StrifeStockReviewItem { get; private set; }
    public int StrifeStockReviewCount { get; private set; }
    private readonly HashSet<uint> strifeStockApproved = [], strifeStockSkipped = [];
    public void ResolveStrifeStock(bool continueListing)
    {
        if (StrifeStockReviewItem is not { } item) return;
        (continueListing ? strifeStockApproved : strifeStockSkipped).Add(item.ItemId);
        StrifeStockReviewItem = null;
        nextTick = DateTimeOffset.UtcNow;
        Status = continueListing ? $"Continuing to list {item.Name}." : $"Skipping {item.Name}: already listed {StrifeStockReviewCount}.";
    }
    // Listings made earlier in this run, per retainer, so retainers whose saved snapshot is stale still count.
    private readonly Dictionary<(ulong RetainerId, uint ItemId), int> strifeRunListed = [];
    private int StrifeListedCount(uint itemId, ulong currentRetainerId, IReadOnlyList<SellItem> liveListings)
    {
        long count = liveListings.Where(row => row.ItemId == itemId).Sum(row => (long)Math.Max(1u, row.Quantity));
        var seen = new HashSet<ulong>();
        // Count only this character's own retainers. Saved snapshots can include retainers of other
        // characters; Strife-list retainers are only used to match prices and never count here.
        HashSet<ulong>? own = bridge.TryGetOwnRetainers(out var ownRetainers) && ownRetainers.Count > 0
            ? ownRetainers.Select(retainer => retainer.RetainerId).ToHashSet() : null;
        foreach (var cache in config.UniversalisRetainerListings.Values)
        {
            if (cache.RetainerId == currentRetainerId || (own is not null && !own.Contains(cache.RetainerId))) continue;
            seen.Add(cache.RetainerId);
            var cached = cache.Listings.Where(row => row.ItemId == itemId).Sum(row => (long)Math.Max(1u, row.Quantity));
            count += Math.Max(cached, strifeRunListed.GetValueOrDefault((cache.RetainerId, itemId)));
        }
        foreach (var ((retainerId, listedItemId), listed) in strifeRunListed)
            if (listedItemId == itemId && retainerId != currentRetainerId && !seen.Contains(retainerId)) count += listed;
        return (int)Math.Min(count, int.MaxValue);
    }
    // True when no retainer may list more of this item: the Strife maximum or the per-item listing cap is reached
    // across all your retainers. Used at the picker so a traversal does not open retainers only to skip every item.
    private bool ListingLimitReached(uint itemId)
    {
        if (listingCapReachedItemIds.Contains(itemId)) return true;
        var strife = config.StrifeMatchPricing && bridge.IsSubmarinePartItem(itemId);
        var cap = config.ListingCapFor(itemId);
        if (!strife && cap <= 0) return false;
        var listed = StrifeListedCount(itemId, 0, []);
        return (strife && listed >= StrifeStockWarningCount) || (cap > 0 && listed >= cap);
    }

    // Your retainers by name: the live roster when the game has it, otherwise the saved snapshots.
    public IReadOnlyList<string> KnownRetainerNames()
    {
        var names = bridge.TryGetOwnRetainers(out var live) && live.Count > 0
            ? live.Select(retainer => retainer.Name)
            : config.UniversalisRetainerListings.Values.Select(cache => cache.RetainerName);
        return names.Where(name => !string.IsNullOrWhiteSpace(name)).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }
    public DateTimeOffset? OldestListingSnapshotAt =>
        config.UniversalisRetainerListings.Count == 0 ? null : config.UniversalisRetainerListings.Values.Min(cache => cache.RefreshedAt);
    private readonly Dictionary<(uint ItemId, bool Hq), LargeStackListingPlan> largeStackPlans = [];
    public void ResolveLargeStack(bool split, int perListing = 50, int total = 0, bool dontAskAgain = false)
    {
        if (LargeStackReviewItem is not { } item) return;
        largeStackPlans[(item.ItemId, item.IsHq)] = split
            ? new LargeStackListingPlan((uint)Math.Clamp(perListing, 1, 999), (uint)Math.Clamp(total, 1, (int)item.Quantity))
            : new LargeStackListingPlan(999, uint.MaxValue);
        if (dontAskAgain) { config.AskBeforeSplittingLargeStacks = false; saveConfiguration(); }
        LargeStackReviewItem = null;
        nextTick = DateTimeOffset.UtcNow;
        Status = split ? $"Approved {item.Name}: up to {perListing} per listing, {total} total this run." : "Continuing without splitting this item.";
    }
    private void RecordListedQuantity(CarriedItemCandidate item, uint quantity)
    {
        if (largeStackPlans.TryGetValue((item.ItemId, item.IsHq), out var plan)) plan.Confirm(quantity);
        if (session is { } listedSession)
            strifeRunListed[(listedSession.RetainerId, item.ItemId)] = strifeRunListed.GetValueOrDefault((listedSession.RetainerId, item.ItemId)) + (int)Math.Clamp(quantity, 1u, 999_999u);
        if (batchSellingOnly && config.Active(RuleList.Batch).Maximums.GetValueOrDefault(item.ItemId) > 0)
            batchSoldQuantitiesByItemId[item.ItemId] = batchSoldQuantitiesByItemId.GetValueOrDefault(item.ItemId) + quantity;
    }
    private int listingSucceeded;
    private int listingSkipped;
    private int fullSlotRetries;
    private readonly ListingRunRejections listingPriceRejections = new();
    private readonly HeldListingReviews heldReviews = new();
    private bool batchSellingOnly;
    private readonly Dictionary<uint, uint> batchSoldQuantitiesByItemId = [];
    private readonly HashSet<uint> batchMaximumReachedItemIds = [];
    private readonly HashSet<uint> listingCapReachedItemIds = [];
    private readonly List<RetainerIdentity> autoRetainers = [];
    private int autoRetainerIndex;
    private int autoRetainersCompleted;
    // ETA inputs: retainers whose work actually ran (instant skips excluded), their listing counts, the retainers'
    // listing counts read from the picker at the start, and the time spent waiting for the user's decisions.
    private int autoProcessedRetainers;
    private int autoProcessedUnits;
    private readonly Dictionary<ulong, int> autoPickerCounts = [];
    private TimeSpan autoPausedTime;
    private DateTimeOffset? autoPauseStartedAt;
    private DateTimeOffset autoUpdateStartedAt;
    private int autoUnavailableRetainers;
    private int autoEmptyRetainers;
    private int autoUpdated;
    private int autoAlreadyPriced;
    private int autoSkipped;
    private ulong autoContentId;
    private uint autoWorldId;
    private ulong autoLastSelectedRetainerId;
    private int autoRetainerDialogueClicks;
    private bool buybackRecallSubmitted;
    private readonly Dictionary<ulong, MarketSession> vendorSalesAwaitingDeparture = [];
    private DateTimeOffset autoRetainerNextDialogueClick;
    private readonly List<uint> marketboardLookupQueue = [];
    private int marketboardLookupIndex;
    private int marketboardLookupCompleted;
    private uint marketboardLookupCurrentItemId;
    private ulong marketboardLookupContentId;
    private uint marketboardLookupWorldId;
    private DateTimeOffset marketboardLookupDeadline;
    private DateTimeOffset marketboardNextRequestAt;
    private bool marketboardPromptPending;
    private bool marketboardWaitingForBoard;
    private readonly HashSet<uint> snapshotChangedItemIds = [];

    private sealed record ManualQuoteTarget(ItemChoice Item, bool IsHq, MarketWorld World);
    private ManualQuoteTarget? manualResultTarget;

    public PricingController(NativeMarketBridge bridge, UniversalisClient universalis, PluginConfig config,
        IReadOnlySet<uint> marketableItemIds, Action saveConfiguration, LiveMarketObservations? liveObservations = null)
    {
        (this.bridge, this.universalis, this.config, this.marketableItemIds, this.saveConfiguration) =
            (bridge, universalis, config, marketableItemIds, saveConfiguration);
        this.liveObservations = liveObservations ?? new LiveMarketObservations();
    }

    private readonly LiveMarketObservations liveObservations;


    public SellItem? CurrentItem { get; private set; }
    public PriceSnapshot? CurrentSnapshot { get; private set; }
    public PriceProposal? CurrentProposal { get; private set; }
    public PriceSnapshot? ManualSnapshot { get; private set; }
    public PriceProposal? ManualProposal { get; private set; }
    public string? ManualQuoteWarning { get; private set; }
    public string? ManualResultStatus { get; private set; }
    public ItemChoice? ManualResultItem => manualResultTarget?.Item;
    public bool ManualResultIsHq => manualResultTarget?.IsHq ?? false;
    public bool IsManualLookupInProgress => work == Work.Manual;
    public List<CarriedItemCandidate> InventoryCandidates { get; } = [];
    public List<CarriedItemCandidate> ExceptionInventoryCandidates { get; } = [];
    public List<CarriedItemCandidate> ExceptionSaddlebagCandidates { get; } = [];
    public List<SellItem> ListedCandidates { get; } = [];
    public DateTimeOffset? InventorySnapshotAt { get; private set; }
    public DateTimeOffset? ExceptionInventorySnapshotAt { get; private set; }
    public DateTimeOffset? ExceptionSaddlebagSnapshotAt { get; private set; }
    public DateTimeOffset? ListedSnapshotAt { get; private set; }
    public int InventoryExceptionSkipped { get; private set; }
    public int InventoryUnmarketableSkipped { get; private set; }
    public int ExceptionInventoryUnmarketableSkipped { get; private set; }
    public int ExceptionSaddlebagUntradeableSkipped { get; private set; }
    public int ListedExceptionSkipped { get; private set; }
    public int ListedUnmarketableSkipped { get; private set; }
    public string? InventorySnapshotError { get; private set; }
    public string? ExceptionInventorySnapshotError { get; private set; }
    public string? ExceptionSaddlebagSnapshotError { get; private set; }
    public string? ListedSnapshotError { get; private set; }
    public List<PriceRow> Rows { get; } = [];
    private readonly List<PriceRow> completedRetainerRows = [];
    public IReadOnlyList<PriceRow> ExistingListingResults => work == Work.AutoUpdateAllRetainers
        ? completedRetainerRows.Concat(Rows).Distinct().ToArray() : Rows;
    public bool Busy => work != Work.Idle || PriceIncreaseItem is not null || BelowVendorItem is not null || vendorListing is not null || historyBeforeAction is not null;

    // Strife: each retainer's Sale History is read before its items are listed or repriced, so sales are counted from the game's own list.
    private RetainerHistoryVisit? traversalHistory;
    private RetainerHistoryVisit? historyBeforeAction;
    private Action? actionAfterHistory;
    private readonly Dictionary<ulong, DateTimeOffset> historyReadAt = [];

    // Once per retainer in an automation run, however many passes it makes; otherwise not again within two minutes.
    private bool HistoryDue(ulong retainerId) => config.StrifeMatchPricing &&
        (!historyReadAt.TryGetValue(retainerId, out var at) || !automationPriceSession && DateTimeOffset.UtcNow - at > TimeSpan.FromMinutes(2));

    // For the buttons used on an open selling list: read the history first, then run the action.
    private void ReadHistoryThen(Action action)
    {
        if (Busy) return;
        if (!bridge.TryGetSession(out var active, out _) || !bridge.IsRetainerSellListVisible || bridge.IsSellWindowVisible || !HistoryDue(active.RetainerId))
        { action(); return; }
        historyReadAt[active.RetainerId] = DateTimeOffset.UtcNow;
        historyBeforeAction = new RetainerHistoryVisit(bridge, true, active);
        actionAfterHistory = action;
        Status = "Reading this retainer's sale history first...";
    }

    private void TickHistoryBeforeAction(DateTimeOffset now)
    {
        if (bridge.IsClientStateUnavailable) { Cancel("Stopped while reading the sale history."); return; }
        if (!historyBeforeAction!.Tick(now)) return;
        var failure = historyBeforeAction.Failure;
        var action = actionAfterHistory;
        historyBeforeAction = null;
        actionAfterHistory = null;
        if (failure is not null) { Status = failure; return; }
        action?.Invoke();
    }
    public bool IsListingItemsRunning => work == Work.BatchListing;
    public bool IsBatchSellingOnlyRunning => work == Work.BatchListing && batchSellingOnly;
    public bool IsUpdatingListings => work is Work.Scan or Work.AutoUpdateAllRetainers;
    public bool IsAutoUpdatingAllRetainers => work == Work.AutoUpdateAllRetainers;
    public bool IsSnapshottingRetainers => work == Work.SnapshotAllRetainers;
    public bool IsSearchingUniversalisItems => work == Work.MarketboardLookup;
    public bool MarketboardPromptPending => marketboardPromptPending;
    public int UniversalisPendingCount => config.UniversalisPendingItemIds.Count;
    public IReadOnlyList<uint> UniversalisPendingItemIds => config.UniversalisPendingItemIds;
    public DateTimeOffset? UniversalisLastBoardSearchAt(uint itemId)
        => config.UniversalisLastBoardSearchAt.TryGetValue(itemId, out var searchedAt) ? searchedAt : null;
    public IReadOnlyList<RetainerListingCache> UniversalisRetainerSnapshots => config.UniversalisRetainerListings.Values
        .OrderBy(cache => cache.RetainerName, StringComparer.CurrentCultureIgnoreCase).ToArray();
    public int MarketboardLookupCompleted => marketboardLookupCompleted;
    public int MarketboardLookupTotal => marketboardLookupQueue.Count;
    public uint MarketboardLookupCurrentItemId => marketboardLookupCurrentItemId;
    public bool CanUpdateExisting => bridge.RetainerAvailabilityError is null;
    public bool CanApplyExisting => CanUpdateExisting && bridge.ItemSelectorAvailabilityError is null;
    public bool CanStartListingItems => CanApplyExisting;
    public string? ExistingUpdateError => bridge.RetainerAvailabilityError;
    public string? ExistingApplyError => bridge.ItemSelectorAvailabilityError;
    public string? StartListingAvailabilityError => ExistingUpdateError ?? ExistingApplyError;
    public bool HasRetainer => bridge.TryGetSession(out _, out _);
    public string Status { get; private set; } = "Open a retainer's selling list to begin.";
    public string Progress
    {
        get
        {
            if (work == Work.Scan) return $"Checking {Math.Min(index + 1, Rows.Count)} of {Rows.Count}";
            if (work is Work.AutoUpdateAllRetainers or Work.SnapshotAllRetainers)
            {
                var retainerName = autoRetainers.Count > autoRetainerIndex
                    ? autoRetainers[autoRetainerIndex].Name : "Retainers";
                var retainerProgress = step is Step.AutoStartRetainer or Step.AutoCloseSellList or Step.AutoWaitRetainerMenu or
                    Step.AutoWaitPicker or Step.AutoSelectRetainer or Step.AutoWaitTargetMenu or
                    Step.AutoSelectSellMenu or Step.AutoWaitSellList
                    ? $"Retainer {Math.Min(autoRetainerIndex + 1, autoRetainers.Count)} of {autoRetainers.Count}: {retainerName}"
                    : $"Retainer {Math.Min(autoRetainerIndex + 1, autoRetainers.Count)} of {autoRetainers.Count}: {retainerName} · listing {Math.Min(index + 1, Rows.Count)} of {Rows.Count}";
                if (step == Step.AutoReadHistory)
                    retainerProgress = $"Retainer {Math.Min(autoRetainerIndex + 1, autoRetainers.Count)} of {autoRetainers.Count}: {retainerName} · checking sale history";
                var prefix = work == Work.SnapshotAllRetainers ? "Snapshot" : "Auto update";
                return $"{prefix} · {retainerProgress} · {AutoUpdateEta()}";
            }
            if (work == Work.MarketboardLookup)
                return $"Marketboard search {Math.Min(marketboardLookupIndex + 1, marketboardLookupQueue.Count)} of {marketboardLookupQueue.Count}";
            if (work == Work.BatchListing) return $"Listing {Math.Min(index + 1, batchCandidates.Count)} of {batchCandidates.Count}";
            return "";
        }
    }

    private string AutoUpdateEta()
    {
        var remainingRetainers = autoRetainers.Count - autoRetainersCompleted;
        if (remainingRetainers <= 0) return "finishing";
        if (autoProcessedRetainers == 0) return "ETA calculating after the first retainer";

        var now = DateTimeOffset.UtcNow;
        // Time spent waiting for price decisions or confirmations is the user's, not the run's pace.
        var paused = autoPausedTime + (autoPauseStartedAt is { } pausedSince ? now - pausedSince : TimeSpan.Zero);
        var activeSeconds = Math.Max(1, (now - autoUpdateStartedAt - paused).TotalSeconds);
        var upcoming = autoRetainers.Skip(Math.Min(autoRetainersCompleted, autoRetainers.Count)).ToList();
        double etaSeconds;
        if (!listingTraversal && autoProcessedUnits > 0 && autoPickerCounts.Count == autoRetainers.Count)
        {
            // Time scales with how many listings each retainer has; retainers with none are skipped instantly.
            var upcomingUnits = upcoming.Sum(retainer => autoPickerCounts.GetValueOrDefault(retainer.RetainerId));
            etaSeconds = activeSeconds / autoProcessedUnits * upcomingUnits;
        }
        else
        {
            var secondsPerRetainer = activeSeconds / autoProcessedRetainers;
            var needed = upcoming.Count(retainer => !PredictedPickerSkip(retainer));
            if (listingTraversal) needed = Math.Min(needed, RetainersNeededForCarriedStacks(upcoming));
            etaSeconds = secondsPerRetainer * needed;
        }
        var eta = TimeSpan.FromSeconds(Math.Max(1, Math.Ceiling(etaSeconds)));
        return eta.TotalHours >= 1
            ? $"ETA ~{(int)eta.TotalHours}h {eta.Minutes:D2}m"
            : eta.TotalMinutes >= 1
                ? $"ETA ~{(int)Math.Ceiling(eta.TotalMinutes)}m"
                : $"ETA ~{(int)Math.Ceiling(eta.TotalSeconds)}s";
    }

    private void ResetAutoEtaInputs()
    {
        autoProcessedRetainers = autoProcessedUnits = 0;
        autoPickerCounts.Clear();
        autoPausedTime = TimeSpan.Zero;
        autoPauseStartedAt = null;
    }

    // The picker's listing count tells us ahead of time which retainers the pass skips (no listings to reprice,
    // all 20 slots full for a new-listing pass).
    private bool PredictedPickerSkip(RetainerIdentity retainer) =>
        autoPickerCounts.TryGetValue(retainer.RetainerId, out var count) &&
        (listingTraversal ? count >= NativeMarketBridge.RetainerMarketSlotLimit : count == 0);

    // A new-listing pass ends as soon as the carried inventory is empty, so it rarely visits every retainer.
    private int RetainersNeededForCarriedStacks(IReadOnlyList<RetainerIdentity> upcoming)
    {
        var stacks = InventoryCandidates.Count;
        if (stacks == 0) return 0;
        var needed = 0;
        var capacity = 0;
        foreach (var retainer in upcoming)
        {
            if (PredictedPickerSkip(retainer)) continue;
            capacity += NativeMarketBridge.RetainerMarketSlotLimit - autoPickerCounts.GetValueOrDefault(retainer.RetainerId);
            needed++;
            if (capacity >= stacks) break;
        }
        return needed;
    }

    public void Update()
    {
        var now = DateTimeOffset.UtcNow;
        if (historyBeforeAction is not null)
        {
            if (now >= nextTick) { nextTick = now.AddMilliseconds(250); TickHistoryBeforeAction(now); }
            return;
        }
        if (vendorListing is not null)
        {
            if (now >= nextTick) { nextTick = now.AddMilliseconds(250); TickReviewedVendor(now); }
            return;
        }
        if (WaitingForPriceReviews || HistoryReviewItem is not null || MateriaWarningItem is not null || PriceIncreaseItem is not null || BelowVendorItem is not null || LargeStackReviewItem is not null || StrifeStockReviewItem is not null)
        {
            if (work is Work.AutoUpdateAllRetainers or Work.SnapshotAllRetainers) autoPauseStartedAt ??= now;
            return;
        }
        if (autoPauseStartedAt is { } pauseStarted)
        {
            autoPausedTime += now - pauseStarted;
            autoPauseStartedAt = null;
        }
        if (work != Work.Idle)
        {
            if (bridge.IsClientStateUnavailable)
            {
                Cancel("Stopped because the character disconnected, began loading, or started logging out.");
                return;
            }
            if ((work is Work.AutoUpdateAllRetainers or Work.SnapshotAllRetainers) &&
                bridge.IsCharacterOrWorldChanged(autoContentId, autoWorldId))
            {
                Cancel("Stopped because the character or home world changed while moving between retainers.");
                return;
            }
            var autoNavigation = (work is Work.AutoUpdateAllRetainers or Work.SnapshotAllRetainers) &&
                (step is Step.AutoCloseSellList or Step.AutoWaitRetainerMenu or Step.AutoWaitPicker or Step.AutoSelectRetainer or
                    Step.AutoWaitTargetMenu or Step.AutoSelectSellMenu or Step.AutoReadHistory or Step.AutoWaitSellList);
            if (work == Work.MarketboardLookup && bridge.IsCharacterOrWorldChanged(marketboardLookupContentId, marketboardLookupWorldId))
            {
                Cancel("Marketboard lookup stopped because the character or world changed. Unsearched items remain queued.");
                return;
            }
            if (work == Work.MarketboardLookup && !bridge.IsMarketBoardOpen)
            {
                Cancel("Marketboard lookup stopped because the marketboard was closed. Unsearched items remain queued.");
                return;
            }
            if (work != Work.Manual && work != Work.MarketboardLookup && !autoNavigation && session is not null && bridge.IsSessionIdentityChanged(session))
            {
                Cancel("Stopped because the character, world, or active retainer changed.");
                return;
            }
            // RetainerSell can briefly become hidden while the game transitions from its selling list
            // to the item form. Step-specific reads and submit methods revalidate the exact item dialog
            // before changing a price, so don't abort the whole operation on visibility alone.
        }
        if (now < nextTick) return;
        // 100 ms for automated runs: window steps no longer wait up to a quarter second each, and market
        // requests are paced separately (MarketRequestSpacingMs) so the faster steps do not cause rejections.
        nextTick = now.AddMilliseconds(listingTraversal || work is Work.Scan or Work.AutoUpdateAllRetainers or Work.BatchListing or Work.SnapshotAllRetainers ? 100 : 250);
        CurrentItem = bridge.TryReadSellItem(out var selected, out _) ? selected : null;
        if (work == Work.Manual) { TickManual(now); return; }
        if (work == Work.MarketboardLookup) { TickMarketboardLookup(now); return; }
        if (work == Work.Idle)
        {
            if (marketboardWaitingForBoard)
            {
                if (GetCachedRetainerItemIds().Count == 0 || config.UniversalisPendingItemIds.Count == 0)
                {
                    marketboardWaitingForBoard = false;
                    Status = "No new or changed retainer listings are queued for a marketboard search.";
                }
                else if (bridge.IsMarketBoardOpen)
                {
                    marketboardWaitingForBoard = false;
                    BeginMarketboardLookup();
                    return;
                }
            }
            if (CurrentItem is not { } item)
            {
                if (!bridge.IsSellWindowVisible) suppressAutoPriceUntilSellWindowCloses = false;
                return;
            }
            if (suppressAutoPriceUntilSellWindowCloses) return;
            if (item.DialogGeneration != seenDialog)
            {
                seenDialog = item.DialogGeneration;
                CurrentSnapshot = null;
                CurrentProposal = null;
                if (config.AutoPriceNewListings && !item.IsExisting && marketableItemIds.Contains(item.ItemId))
                    CheckCurrent(true);
            }
            return;
        }
        if (work == Work.Single) TickSingle(now);
        else if (work == Work.Scan) TickScan(now);
        else if (work is Work.AutoUpdateAllRetainers or Work.SnapshotAllRetainers) TickAutoUpdateAllRetainers(now);
        else if (work == Work.BatchListing) TickBatchListing(now);
    }

    public void CheckManualItem(ItemChoice item, bool isHq, MarketWorld world)
    {
        if (Busy) return;
        if (item.ItemId == 0 || world.WorldId == 0) { Status = "Choose a valid item and wait for your home-world data."; return; }
        if (config.PriceScopeFor(item.ItemId) != 0 && string.IsNullOrWhiteSpace(world.DataCenterName))
        { Status = "Could not identify your home world's Data Center. No price lookup was started."; return; }
        ResetRequest();
        manualTarget = new ManualQuoteTarget(item, isHq, world);
        manualResultTarget = manualTarget;
        ManualSnapshot = null;
        ManualProposal = null;
        ManualQuoteWarning = null;
        ManualResultStatus = $"Retrieving {item.Name}{(isHq ? " (HQ)" : " (NQ)")} from Universalis...";
        step = Step.Start;
        work = Work.Manual;
        session = null;
        Status = $"Retrieving {item.Name}{(isHq ? " (HQ)" : " (NQ)")} on {world.Name} from Universalis...";
    }

    public void SnapshotInventory()
    {
        InventoryCandidates.Clear();
        InventorySnapshotAt = null;
        if (!ItemProtection.TryGetExcludedItemIds(bridge, config, out var excludedItemIds, out _, out var protectionError))
        {
            InventorySnapshotError = protectionError;
            Status = protectionError;
            return;
        }
        excludedItemIds.UnionWith(config.Active(RuleList.DontMarket).Items);
        var items = bridge.ReadCarriedInventory(marketableItemIds, excludedItemIds,
            out var exceptionSkipped, out var unmarketableSkipped, out var error, includeCrystals: config.ListCrystals);
        InventoryCandidates.AddRange(ApplyCrystalRules(items));
        InventoryExceptionSkipped = exceptionSkipped;
        InventoryUnmarketableSkipped = unmarketableSkipped;
        InventorySnapshotError = error.Length == 0 ? null : error;
        InventorySnapshotAt = error.Length == 0 ? DateTimeOffset.Now : null;
        Status = error.Length != 0 ? error :
            $"Inventory snapshot ready: {items.Count} marketable stack(s), {exceptionSkipped} excluded, {unmarketableSkipped} not marketable.";
    }

    // Crystals are listed only above the kept amount, in listings of CrystalPerListing, at most
    // CrystalMaxListingsPerType listings per crystal per run. The limit reuses the large-stack plan,
    // so the run splits the crystal stack without asking and stops at the planned total.
    private IEnumerable<CarriedItemCandidate> ApplyCrystalRules(IReadOnlyList<CarriedItemCandidate> items)
    {
        foreach (var item in items)
        {
            if (!NativeMarketBridge.IsCrystalContainer(item.InventoryType)) { yield return item; continue; }
            var sellable = (long)item.Quantity - config.CrystalKeepFor(item.ItemId);
            if (sellable <= 0) continue;
            var key = (item.ItemId, item.IsHq);
            if (!largeStackPlans.ContainsKey(key))
            {
                var perListing = (uint)config.CrystalPerListing;
                var total = (uint)Math.Min(sellable, (long)perListing * config.CrystalMaxListingsPerType);
                largeStackPlans[key] = new LargeStackListingPlan(perListing, total);
            }
            yield return item;
        }
    }

    public void SnapshotListedItems()
    {
        if (!bridge.TryGetSession(out _, out var sessionError))
        {
            ListedCandidates.Clear();
            ListedSnapshotAt = null;
            ListedSnapshotError = sessionError;
            Status = sessionError;
            return;
        }
        if (!ItemProtection.TryGetExcludedItemIds(bridge, config, out var excludedItemIds, out _, out var protectionError))
        {
            ListedCandidates.Clear();
            ListedSnapshotAt = null;
            ListedSnapshotError = protectionError;
            Status = protectionError;
            return;
        }
        var items = bridge.ReadExistingListings(out var error);
        ListedCandidates.Clear();
        ListedExceptionSkipped = items.Count(item => excludedItemIds.Contains(item.ItemId));
        ListedUnmarketableSkipped = items.Count(item => !marketableItemIds.Contains(item.ItemId));
        if (error.Length == 0)
            ListedCandidates.AddRange(items.Where(item => marketableItemIds.Contains(item.ItemId) && !excludedItemIds.Contains(item.ItemId)));
        ListedSnapshotError = error.Length == 0 ? null : error;
        ListedSnapshotAt = error.Length == 0 ? DateTimeOffset.Now : null;
        Status = error.Length != 0 ? error :
            $"Retainer listing snapshot ready: {ListedCandidates.Count} marketable item(s), {ListedExceptionSkipped} excluded, {ListedUnmarketableSkipped} not marketable.";
    }

    public void StartListingItems() => StartListingItems(batchOnly: false);

    public void StartBatchSellingOnly() => StartListingItems(batchOnly: true);

    public void StartListingSubmarineParts()
    {
        if (config.StrifeMatchPricing) ReadHistoryThen(() => StartListingItems(batchOnly: false, submarinePartsOnly: true));
    }

    private void StartListingItems(bool batchOnly, bool submarinePartsOnly = false)
    {
        if (Busy) return;
        if (!listingTraversal)
        {
            StartStandalonePriceSession();
            listingPriceRejections.Clear();
            largeStackPlans.Clear();
            skipMateriaWarningsThisRun = false;
            DontAskMateriaAgainThisRun = false;
        }
        if (!CanStartListingItems)
        {
            Status = StartListingAvailabilityError
                ?? "Automatic listing is unavailable on this client build.";
            return;
        }
        if (!bridge.TryGetSession(out var active, out var sessionError)) { Status = sessionError; return; }
        if (!bridge.TryGetOwnRetainerIds(out _))
        { Status = "Retainer ownership data is not ready. Reopen the retainer selling list and try again; prices will not be submitted until your own listings can be excluded."; return; }
        if (bridge.TryReadSellItem(out _, out _))
        { Status = "Close the individual selling window first, leaving the retainer's selling list open."; return; }
        SnapshotInventory();
        if (InventorySnapshotError is { } snapshotError) { Status = snapshotError; return; }
        if (!submarinePartsOnly && InventoryCandidates.Count == 0) { Status = "No eligible items in carried inventory. Excluded and unmarketable items are skipped."; return; }
        var candidates = batchOnly
            ? InventoryCandidates.Where(item => config.Active(RuleList.Batch).Amounts.ContainsKey(item.ItemId)).ToList()
            : InventoryCandidates.ToList();
        if (submarinePartsOnly)
        {
            candidates.RemoveAll(item => !bridge.IsSubmarinePartItem(item.ItemId));
            if (candidates.Count == 0)
            {
                if (!ItemProtection.TryGetExcludedItemIds(bridge, config, out var excluded, out _, out var error))
                { Status = error; return; }
                excluded.UnionWith(config.Active(RuleList.DontMarket).Items);
                candidates = bridge.ReadCarriedInventory(marketableItemIds, excluded, out _, out _, out error,
                    retainerPartsOnly: true).ToList();
                if (error.Length != 0) { Status = error; return; }
                if (candidates.Count == 0)
                { Status = "No eligible submarine parts in your bags or this retainer’s inventory."; return; }
            }
        }
        if (batchOnly && candidates.Count == 0)
        {
            Status = "No configured Batch selling items were found in carried inventory. Add items in the Batch selling tab, and make sure they are not excluded.";
            return;
        }
        ResetPriceReviews();
        session = active;
        saleRecovery = null;
        batchCandidates = candidates;
        batchSellingOnly = batchOnly;
        index = 0;
        listingSucceeded = 0;
        listingSkipped = 0;
        listingCandidate = null;
        requestedListingQuantity = 0;
        batchSoldQuantitiesByItemId.Clear();
        batchMaximumReachedItemIds.Clear();
        listingCapReachedItemIds.Clear();
        step = Step.Start;
        batchSource = config.UseDataCenterPrices || config.UseRegionPrices ? PriceSource.Universalis : PriceSource.Local;
        approvedMateriaItem = null;
        work = Work.BatchListing;
        suppressAutoPriceUntilSellWindowCloses = false;
        var scope = batchOnly ? "configured Batch selling item stack(s) only" : "eligible stack(s)";
        Status = $"Automatically listing {batchCandidates.Count} {scope} using {(workSource == PriceSource.Local ? "live marketboard listings" : "Universalis")}. Current competing listings take priority; new listings can use matching-quality sales from the last 45 days when no competitors exist.";
    }

    public void SnapshotExceptionInventory()
    {
        if (Busy) return;
        // Include already-excluded items so the user can find, inspect, and remove them in this tab.
        var items = bridge.ReadCarriedInventory(marketableItemIds, new HashSet<uint>(),
            out _, out var unmarketableSkipped, out var error);
        ExceptionInventoryCandidates.Clear();
        ExceptionInventoryCandidates.AddRange(items);
        ExceptionInventoryUnmarketableSkipped = unmarketableSkipped;
        ExceptionInventorySnapshotError = error.Length == 0 ? null : error;
        ExceptionInventorySnapshotAt = error.Length == 0 ? DateTimeOffset.Now : null;
        Status = error.Length != 0 ? error :
            $"Exception inventory ready: {items.Count} marketable stack(s), {unmarketableSkipped} untradeable or nonmarketable stack(s) omitted.";
    }

    public void SnapshotExceptionSaddlebag()
    {
        if (Busy) return;
        var items = bridge.ReadSaddlebagInventory(out var untradeableSkipped, out var error);
        ExceptionSaddlebagCandidates.Clear();
        ExceptionSaddlebagCandidates.AddRange(items);
        ExceptionSaddlebagUntradeableSkipped = untradeableSkipped;
        ExceptionSaddlebagSnapshotError = error.Length == 0 ? null : error;
        ExceptionSaddlebagSnapshotAt = error.Length == 0 ? DateTimeOffset.Now : null;
        Status = error.Length != 0 ? error :
            $"Chocobo saddlebag ready: {items.Count} item stack(s), {untradeableSkipped} bound or unnamed stack(s) omitted.";
    }

    public bool OpenInventoryItem(CarriedItemCandidate item)
    {
        if (Busy) return false;
        if (!bridge.TryOpenInventoryItem(item, out var error)) { Status = error; return false; }
        Status = config.AutoPriceNewListings
            ? $"Opened {item.Name}{(item.IsHq ? " (HQ)" : " (NQ)")} for automatic pricing and listing."
            : $"Opened {item.Name}{(item.IsHq ? " (HQ)" : " (NQ)")} for listing. Confirm the sale in game.";
        return true;
    }

    public void ExcludeItem(uint itemId)
    {
        InventoryCandidates.RemoveAll(item => item.ItemId == itemId);
        ListedCandidates.RemoveAll(item => item.ItemId == itemId);
        foreach (var row in Rows.Where(row => row.Item.ItemId == itemId))
            row.Status = "Excluded";
    }

    public SellItem? MateriaWarningItem { get; private set; }
    private Action? materiaProceed;
    private Action? materiaSkip;
    private SellItem? approvedMateriaItem;
    private bool skipMateriaWarningsThisRun;
    public bool DontAskMateriaAgainThisRun { get; set; }
    public bool IsMateriaListingBatch => work == Work.BatchListing;

    private bool AwaitMateriaDecision(SellItem item, Action proceed, Action skip)
    {
        if (item.IsExisting || item.MateriaCount == 0 || approvedMateriaItem == item ||
            (work == Work.BatchListing && skipMateriaWarningsThisRun)) return false;
        DontAskMateriaAgainThisRun = false;
        MateriaWarningItem = item;
        materiaProceed = proceed;
        materiaSkip = skip;
        Status = $"Review materia warning for {item.Name}: choose Proceed or Skip.";
        return true;
    }

    public void ResolveMateriaWarning(bool proceed)
    {
        var item = MateriaWarningItem;
        if (item is null) return;
        var action = proceed ? materiaProceed : materiaSkip;
        MateriaWarningItem = null;
        materiaProceed = materiaSkip = null;
        if (proceed) {
            approvedMateriaItem = item;
            if (work == Work.BatchListing && DontAskMateriaAgainThisRun) skipMateriaWarningsThisRun = true;
        }
        DontAskMateriaAgainThisRun = false;
        action?.Invoke();
    }

    public void CheckCurrent(bool fillAutomatically = false)
    {
        if (Busy) return;
        if (!bridge.TryReadSellItem(out var target, out var error)) { Status = error; return; }
        if (AwaitMateriaDecision(target, () => CheckCurrent(fillAutomatically), () => Status = $"Skipped {target.Name}; no price was filled or sale submitted.")) return;
        if (!marketableItemIds.Contains(target.ItemId))
        { Status = "This item is not marketable and will be skipped."; return; }
        if (!ItemProtection.TryGetExcludedItemIds(bridge, config, out var excludedItemIds, out var savedGearsetItemIds, out var protectionError))
        { Status = protectionError; return; }
        if (excludedItemIds.Contains(target.ItemId))
        { Status = $"{target.Name}: {ItemProtection.Reason(target.ItemId, config, savedGearsetItemIds)}"; return; }
        if (!target.IsExisting && config.Active(RuleList.DontMarket).Items.Contains(target.ItemId))
        { CurrentSnapshot = null; CurrentProposal = null; Status = $"{target.Name} is on Don't market; no new market listing will be created."; return; }
        if (target.IsExisting && IsNoReprice(target.ItemId))
        { CurrentSnapshot = null; CurrentProposal = null; Status = $"{target.Name} is protected by Don't reprice. The plugin will not change its existing price."; return; }
        if (fillAutomatically)
        {
            if (!bridge.TryGetOwnRetainerIds(out _))
            { Status = "Automatic listing stopped because your retainer IDs are not ready. Open the retainer selling list and try again; no sale was submitted."; return; }
            var currentListings = bridge.ReadExistingListings(out var listingsError);
            if (listingsError.Length > 0)
            { Status = $"Automatic listing stopped because the current retainer stock could not be verified: {listingsError}"; return; }
            preListingSlots = currentListings.Select(item => item.Slot).ToHashSet();
            CaptureSalesBaseline(currentListings);
        }
        workingItem = target;
        session = target.Session;
        CurrentItem = target;
        CurrentSnapshot = null;
        CurrentProposal = null;
        autoApply = fillAutomatically;
        batchSource = fillAutomatically
            ? (config.UseDataCenterPrices || config.UseRegionPrices ? PriceSource.Universalis : PriceSource.Local)
            : config.Source;
        ResetRequest();
        work = Work.Single;
        step = Step.Start;
        Status = $"Checking {target.Name} on {target.Session.WorldName}...";
    }

    private SellItem? vendorListing;
    private CarriedItemCandidate? vendorCarriedCandidate;
    private int vendorStage;
    private bool vendorRetried;
    private DateTimeOffset vendorDeadline;
    private uint vendorBeforeTotal;
    private IReadOnlyList<CarriedItemCandidate> vendorBeforeInventory = [];
    // Stale listings the user chose to withdraw; each is taken back during the next update run that reaches it.
    private readonly HashSet<string> withdrawRequests = [];
    private bool withdrawOnly;
    private static string WithdrawKey(ulong retainerId, uint itemId, bool isHq, uint quantity) => $"{retainerId}|{itemId}|{(isHq ? 1 : 0)}|{quantity}";
    public void QueueWithdraw(StaleListing listing)
    {
        withdrawRequests.Add(WithdrawKey(listing.RetainerId, listing.ItemId, listing.IsHq, listing.Quantity));
        DismissStaleListingsThisSession([listing]);
    }
    public int QueuedWithdrawCount => withdrawRequests.Count;

    // Takes an existing listing back to the inventory (no NPC sale) so the next listing run lists it again at the current price.
    private void StartQueuedWithdraw(SellItem item)
    {
        if (!ItemProtection.TryGetExcludedItemIds(bridge, config, out var excluded, out _, out var error)) { Status = error; return; }
        if (excluded.Contains(item.ItemId)) { Status = "Item is protected; no withdrawal submitted."; return; }
        vendorBeforeInventory = bridge.ReadCarriedInventory(marketableItemIds, new HashSet<uint>(), out _, out _, out error);
        if (error.Length != 0) { Status = error; return; }
        if (!bridge.TryGetCarriedItemTotal(item.ItemId, item.IsHq, out vendorBeforeTotal, out error)) { Status = error; return; }
        vendorCarriedCandidate = null;
        if (!bridge.TryClosePriceWindows(item, out error)) { Status = error; return; }
        withdrawRequests.Remove(WithdrawKey(item.Session.RetainerId, item.ItemId, item.IsHq, item.Quantity));
        withdrawOnly = true; vendorRetried = false;
        vendorListing = item; vendorStage = 1; vendorDeadline = DateTimeOffset.UtcNow.AddSeconds(15);
        Status = $"Withdrawing {item.Name} so it can be listed again...";
        bridge.LogAutomationDiagnostic($"Stale listing withdrawal started: item={item.ItemId}, HQ={item.IsHq}, qty={item.Quantity}, retainer={item.Session.RetainerId}.");
    }

    public void VendorReviewedListing()
    {
        if (BelowVendorItem is not { } item) return;
        if (config.Active(RuleList.DontVendor).Items.Contains(item.ItemId)) { Status = "Item is protected by Don't vendor; choose Approve or Skip."; return; }
        if (!bridge.TryReadSellItem(out var current, out _) || !SameDialog(item, current))
        { Cancel("Listing changed before vendor approval."); return; }
        if (!ItemProtection.TryGetExcludedItemIds(bridge, config, out var excluded, out _, out var error)) { Status = error; return; }
        if (excluded.Contains(item.ItemId)) { Status = "Item is protected; no withdrawal or sale submitted."; return; }
        vendorBeforeInventory = bridge.ReadCarriedInventory(marketableItemIds, new HashSet<uint>(), out _, out _, out error);
        if (error.Length != 0) { Status = error; return; }
        if (!bridge.TryGetCarriedItemTotal(item.ItemId, item.IsHq, out vendorBeforeTotal, out error)) { Status = error; return; }
        vendorCarriedCandidate = null;
        if (!item.IsExisting)
        {
            vendorCarriedCandidate = vendorBeforeInventory.SingleOrDefault(stock => stock.InventoryType == item.InventoryType &&
                stock.Slot == item.Slot && stock.ItemId == item.ItemId && stock.IsHq == item.IsHq && stock.Quantity == item.Quantity);
            if (vendorCarriedCandidate is null)
            { Status = "The approved quantity is not an isolated carried stack. No NPC sale submitted; choose Approve or Skip."; return; }
        }
        if (!bridge.TryClosePriceWindows(item, out error)) { Status = error; return; }
        BelowVendorItem = null; belowVendorProceed = belowVendorSkip = null;
        vendorRetried = false;
        vendorListing = item; vendorStage = item.IsExisting ? 1 : 5; vendorDeadline = DateTimeOffset.UtcNow.AddSeconds(15);
        Status = item.IsExisting ? $"Withdrawing {item.Name} for the approved NPC sale..." : $"Closing the listing window before selling {item.Name} to the NPC...";
    }
    private void TickReviewedVendor(DateTimeOffset now)
    {
        if (vendorListing is not { } item) return;
        if (bridge.IsSessionIdentityChanged(item.Session)) { Cancel("Retainer changed; approved vendor operation stopped."); return; }
        if (now > vendorDeadline)
        {
            // One automatic retry (for example after a stray mouse click closed a window): step back to the stage that
            // sends the action again. Each stage re-verifies the live inventory/listing, so nothing is sold twice.
            if (!vendorRetried)
            {
                vendorRetried = true;
                vendorStage = vendorStage switch { 6 => 5, 4 => 3, 3 => 1, 2 => 1, _ => vendorStage };
                vendorDeadline = now.AddSeconds(15);
                Status = $"Approved vendor operation for {item.Name} timed out; retrying once...";
                bridge.LogAutomationDiagnostic($"Approved vendor operation timed out for item={item.ItemId}; retrying once at stage {vendorStage}.");
                return;
            }
            Cancel("Approved vendor operation timed out again after one retry. Check inventory and listing before retrying.");
            return;
        }
        if (!ItemProtection.TryGetExcludedItemIds(bridge, config, out var excluded, out _, out var error)) { Cancel(error); return; }
        if (excluded.Contains(item.ItemId) || (!withdrawOnly && config.Active(RuleList.DontVendor).Items.Contains(item.ItemId))) { Cancel("Item protection changed; vendor operation stopped."); return; }
        if (vendorStage == 5)
        {
            if (bridge.IsSellWindowVisible || bridge.IsComparisonVisible) return;
            if (vendorCarriedCandidate is null || !bridge.TrySellInventoryItemThroughRetainer(vendorCarriedCandidate, item.Session, false, out error))
            { Cancel(error.Length > 0 ? error : "Approved carried stack is unavailable; no sale submitted."); return; }
            vendorStage = 6; vendorDeadline = now.AddSeconds(15); return;
        }
        if (vendorStage == 6)
        {
            if (bridge.TryGetCarriedItemTotal(item.ItemId, item.IsHq, out var remaining, out _) &&
                (ulong)remaining + item.Quantity == vendorBeforeTotal)
                CompleteReviewedVendor(item, now);
            return;
        }
        if (vendorStage == 1)
        {
            if (bridge.IsSellWindowVisible || bridge.IsComparisonVisible) return;
            if (!bridge.TryOpenListingReturnMenu(item, out error)) { Cancel(error); return; }
            vendorStage = 2; return;
        }
        if (vendorStage == 2)
        {
            if (!bridge.TrySelectListingReturn(item, out var pending, out error))
            { if (!pending) Cancel(error); else if (error.Length > 0) Status = error; return; }
            vendorStage = 3; vendorDeadline = now.AddSeconds(15); return;
        }
        if (!bridge.TryGetCarriedItemTotal(item.ItemId, item.IsHq, out var total, out error)) return;
        if (vendorStage == 3)
        {
            if (total != (ulong)vendorBeforeTotal + item.Quantity) return;
            var listings = bridge.ReadExistingListings(out error);
            if (error.Length != 0 || listings.Any(x => SameListingIdentity(x, item))) return;
            if (withdrawOnly) { CompleteReviewedVendor(item, now); return; }
            var inventory = bridge.ReadCarriedInventory(marketableItemIds, new HashSet<uint>(), out _, out _, out error);
            if (error.Length != 0) return;
            var returned = inventory.Where(x => x.ItemId == item.ItemId && x.IsHq == item.IsHq && x.Quantity == item.Quantity &&
                !vendorBeforeInventory.Any(b => b.InventoryType == x.InventoryType && b.Slot == x.Slot && b.ItemId == x.ItemId && b.IsHq == x.IsHq)).ToArray();
            if (returned.Length != 1) { Cancel("Listing returned, but its stack merged or could not be isolated safely. No NPC sale submitted; check inventory."); return; }
            if (!bridge.TrySellInventoryItemThroughRetainer(returned[0], item.Session, false, out error)) { Cancel(error); return; }
            vendorStage = 4; vendorDeadline = now.AddSeconds(15); return;
        }
        if (vendorStage == 4 && total == vendorBeforeTotal)
        {
            CompleteReviewedVendor(item, now);
        }
    }

    private void CompleteReviewedVendor(SellItem sold, DateTimeOffset now)
    {
        if (!withdrawOnly)
        {
            if (RunSummary is { } summary) { summary.Vendored++; summary.AddItem("Vendored", sold, null, null); }
            vendorSalesAwaitingDeparture[sold.Session.RetainerId] = sold.Session;
            bridge.MarkApprovedVendorSale(sold.Session);
        }
        else bridge.LogAutomationDiagnostic($"Stale listing withdrawn: item={sold.ItemId}, HQ={sold.IsHq}, qty={sold.Quantity}, retainer={sold.Session.RetainerId}.");
        // Keep the parent traversal alive, but never continue with slots captured before withdrawal.
        if (work is Work.Scan or Work.AutoUpdateAllRetainers)
        {
            var fresh = bridge.ReadExistingListings(out var error).ToList();
            if (error.Length != 0) { Cancel($"NPC sale completed, but listings could not be refreshed: {error}"); return; }
            var soldRow = Rows[index];
            // Review approvals can revisit any earlier row. Refresh every unsold row,
            // including held reviews before the current cursor, after slots compact.
            var pending = Rows.Where(row => !ReferenceEquals(row, soldRow) && row.Status is not ("Sold to NPC" or "Withdrawn")).ToArray();
            static (ulong, ulong, uint, uint, bool, uint, uint) Key(SellItem x) =>
                (x.Session.ContentId, x.Session.RetainerId, x.Session.WorldId, x.ItemId, x.IsHq, x.Quantity, x.CurrentPrice);
            if (!ListingRefresh.TryRemap(pending.Select(row => row.Item).ToArray(), fresh, Key, out var replacements))
            {
                var available = fresh.ToList();
                var missing = new List<string>();
                foreach (var row in pending)
                {
                    var found = available.FindIndex(item => Key(item) == Key(row.Item));
                    if (found >= 0) { available.RemoveAt(found); continue; }
                    var related = fresh.Where(item => item.ItemId == row.Item.ItemId && item.IsHq == row.Item.IsHq)
                        .Select(item => $"slot={item.Slot},qty={item.Quantity},price={item.CurrentPrice}");
                    missing.Add($"{row.Item.Name} id={row.Item.ItemId} HQ={row.Item.IsHq} oldSlot={row.Item.Slot} qty={row.Item.Quantity} expectedPrice={row.Item.CurrentPrice} status={row.Status}; observed=[{string.Join("; ", related)}]");
                }
                bridge.LogAutomationDiagnostic($"Vendor refresh mismatch: retainer={sold.Session.RetainerId}, soldItem={sold.ItemId}, cursor={index}, expectedRows={pending.Length}, liveRows={fresh.Count}; {string.Join(" | ", missing)}");
                Cancel("NPC sale completed, but remaining listings changed unexpectedly. No further prices submitted. Mismatches: " + string.Join(" | ", missing));
                return;
            }
            for (var i = 0; i < pending.Length; i++) pending[i].Item = replacements[i];
            bridge.LogAutomationDiagnostic($"Vendor refresh matched {pending.Length} unsold rows after selling item={sold.ItemId}; retainer={sold.Session.RetainerId}, cursor={index}.");
            soldRow.Status = withdrawOnly ? "Withdrawn" : "Sold to NPC";
            AdvanceScanIndex(soldRow);
        }
        else if (work == Work.BatchListing)
        {
            listingSkipped++;
            index++;
            listingCandidate = null;
        }
        else
        {
            var wasWithdraw = withdrawOnly;
            vendorListing = null; vendorCarriedCandidate = null; vendorStage = 0; vendorBeforeInventory = []; withdrawOnly = false;
            Finish(wasWithdraw ? $"Withdrew {sold.Name} x {sold.Quantity} to your inventory." : $"Sold the approved {sold.Name} x {sold.Quantity} to the NPC.");
            return;
        }
        vendorListing = null; vendorCarriedCandidate = null; vendorStage = 0; vendorBeforeInventory = []; withdrawOnly = false;
        approvedBelowVendor = null;
        workingItem = null;
        step = Step.Start;
        ResetRequest();
        deadline = now.AddSeconds(10);
        nextTick = now.AddMilliseconds(250);
        Status = $"Sold the approved {sold.Name} x {sold.Quantity} to the NPC. Continuing automation with refreshed listings.";
    }

    public SellItem? BelowVendorItem { get; private set; }
    public uint BelowVendorTarget { get; private set; }
    public uint BelowVendorValue { get; private set; }
    private (SellItem Item, uint Price)? approvedBelowVendor;
    private Action? belowVendorProceed, belowVendorSkip;
    private bool AwaitBelowVendor(SellItem item, uint price, Action proceed, Action skip)
    {
        uint vendor = bridge.VendorUnitPrice(item.ItemId, item.IsHq);
        if (!BelowVendorPolicy.RequiresReview(item.IsExisting, item.CurrentPrice, price, vendor) || approvedBelowVendor == (item, price)) return false;
        BelowVendorItem = item; BelowVendorTarget = price; BelowVendorValue = vendor;
        belowVendorProceed = proceed; belowVendorSkip = skip;
        Status = $"Review {item.Name}: proposed price is below its NPC sale value.";
        return true;
    }
    public void ResolveBelowVendor(bool approve)
    {
        if (BelowVendorItem is not { } item) return;
        var price = BelowVendorTarget;
        var action = approve ? belowVendorProceed : belowVendorSkip;
        BelowVendorItem = null; belowVendorProceed = belowVendorSkip = null;
        if (!bridge.TryReadSellItem(out var current, out _) || !SameDialog(item, current))
        { Cancel("Listing changed while awaiting below-vendor review; no price applied."); return; }
        if (approve) approvedBelowVendor = (item, price);
        action?.Invoke();
    }

    public SellItem? HistoryReviewItem { get; private set; }
    public PriceProposal? HistoryReviewProposal { get; private set; }
    // Set when the review is about profit instead of sale history.
    public string? ProfitReviewReason { get; private set; }
    private Action? historyProceed, historySkip;
    private (SellItem Item, uint Price)? approvedHistoryPrice;

    private bool AwaitHistoryReview(SellItem item, PriceProposal proposal, Action proceed, Action skip)
    {
        if (proposal.Rejection is not (PriceRejection.InsufficientHistory or PriceRejection.UnusualHistoryPrice or PriceRejection.FarAboveSales)) return false;
        ProfitReviewReason = null;
        HistoryReviewItem = item;
        HistoryReviewProposal = proposal;
        historyProceed = proceed;
        historySkip = skip;
        Status = $"{item.Name}: {proposal.Error}";
        return true;
    }

    private bool AwaitProfitReview(SellItem item, PriceProposal proposal, Action proceed, Action skip)
    {
        if (!proposal.CanApply || LowProfitReason(item, proposal.SuggestedPrice) is not { } reason ||
            (approvedHistoryPrice is { } approved && approved.Price == proposal.SuggestedPrice && SameDialog(item, approved.Item))) return false;
        ProfitReviewReason = reason;
        HistoryReviewItem = item;
        HistoryReviewProposal = proposal;
        historyProceed = proceed;
        historySkip = skip;
        Status = $"{item.Name}: {reason}.";
        return true;
    }

    public void ResolveHistoryReview(uint? price)
    {
        if (HistoryReviewItem is not { } item) return;
        if (price is { } chosen && (chosen < Math.Max(1, config.MinimumPrice) || chosen > PriceCalculator.MaximumPrice)) return;
        var continuation = price.HasValue ? historyProceed : historySkip;
        HistoryReviewItem = null;
        HistoryReviewProposal = null;
        historyProceed = historySkip = null;
        if (!bridge.TryReadSellItem(out var current, out _) || !SameDialog(item, current))
        { Cancel("The item changed during history review. No price was submitted."); return; }
        if (price is { } approved) approvedHistoryPrice = (item, approved);
        bridge.LogAutomationDiagnostic($"{(ProfitReviewReason is null ? "History" : "Profit")} price review item={item.ItemId}, HQ={item.IsHq}, retainer={item.Session.RetainerId}, decision={(price.HasValue ? "price approved" : "skip")}, price={price}");
        deadline = DateTimeOffset.UtcNow.AddSeconds(25);
        nextTick = DateTimeOffset.UtcNow;
        continuation?.Invoke();
    }

    public SellItem? PriceIncreaseItem { get; private set; }
    public uint PriceIncreaseTarget { get; private set; }
    private Action? increaseProceed, increaseSkip;
    private (SellItem Item, uint Price)? approvedIncrease;

    private bool AwaitPriceIncrease(SellItem item, uint price, Action proceed, Action skip)
    {
        if (!item.IsExisting || price <= item.CurrentPrice || approvedIncrease == (item, price)) return false;
        if (config.AllowListingPriceIncreases is true) return false;
        if (config.AllowListingPriceIncreases is false) { skip(); return true; }
        PriceIncreaseItem = item;
        PriceIncreaseTarget = price;
        increaseProceed = proceed;
        increaseSkip = skip;
        Status = $"Confirm raising {item.Name} from {item.CurrentPrice:N0} to {price:N0} gil each.";
        return true;
    }

    public void ResolvePriceIncrease(bool allow, bool remember)
    {
        if (PriceIncreaseItem is not { } item) return;
        var price = PriceIncreaseTarget;
        var continuation = allow ? increaseProceed : increaseSkip;
        PriceIncreaseItem = null;
        increaseProceed = increaseSkip = null;
        if (remember) { config.AllowListingPriceIncreases = allow; saveConfiguration(); }
        if (!bridge.TryReadSellItem(out var current, out _) || !SameDialog(item, current))
        { Cancel("The listing changed while awaiting confirmation. No price increase was applied."); return; }
        if (allow) approvedIncrease = (item, price);
        continuation?.Invoke();
    }

    public void FillCurrent()
    {
        if (Busy || workingItem is null || CurrentSnapshot is null) return;
        if (!workingItem.IsExisting && config.Active(RuleList.DontMarket).Items.Contains(workingItem.ItemId))
        { Status = $"{workingItem.Name} is on Don't market; no price was filled."; return; }
        if (workingItem.IsExisting && IsNoReprice(workingItem.ItemId))
        { Status = $"{workingItem.Name} is protected by Don't reprice. The plugin will not change its existing price."; return; }
        CurrentProposal = Calculate(CurrentSnapshot, workingItem);
        if (!CurrentProposal.CanApply) { Status = CurrentProposal.Error!; return; }
        if (AwaitProfitReview(workingItem, CurrentProposal, FillCurrent,
            () => Status = "Skipped low-profit price; listing unchanged.")) return;
        if (AwaitBelowVendor(workingItem, CurrentProposal.SuggestedPrice, FillCurrent,
            () => Status = "Skipped below-vendor price; listing unchanged.")) return;
        if (AwaitPriceIncrease(workingItem, CurrentProposal.SuggestedPrice, FillCurrent,
            () => Status = "Price increase declined; listing left unchanged.")) return;
        Status = bridge.TryFillPrice(workingItem, CurrentProposal.SuggestedPrice, out var error)
            ? $"Filled {CurrentProposal.SuggestedPrice:N0} gil each. Use the game's Confirm button to list the item."
            : error;
    }

    public void UpdateExistingListings() => StartRetainerPriceUpdate(runVenturesAfter: false);

    public void UpdateListingsCurrentRetainerOnly() => UpdateListingsCurrentRetainerOnly(false);

    public void UpdateSubmarinePartListings()
    {
        if (config.StrifeMatchPricing) ReadHistoryThen(() => UpdateListingsCurrentRetainerOnly(true));
    }

    private void UpdateListingsCurrentRetainerOnly(bool submarinePartsOnly)
    {
        if (Busy) return;
        StartStandalonePriceSession();
        if (!CanStartListingItems) { Status = StartListingAvailabilityError!; return; }
        Rows.Clear();
        if (bridge.TryReadSellItem(out _, out _)) { Status = "Close the individual selling window first, leaving the retainer's selling list open."; return; }
        if (!bridge.TryGetSession(out var active, out var error)) { Status = error; return; }
        if (!bridge.TryGetOwnRetainerIds(out _))
        { Status = "Retainer ownership data is not ready. Reopen the retainer selling list and try again; no listing will be repriced until your own stock can be excluded."; return; }
        if (!TryBeginExistingListingScan(active, out var total, out var excluded, out var protectedCount, out var unmarketable, out error, submarinePartsOnly))
        { Status = error; return; }
        if (total == 0) { Status = "This retainer has no listings."; return; }
        if (Rows.Count == 0) { Status = submarinePartsOnly ? "This retainer has no eligible submarine-part listings to update." : "All current listings are excluded, protected from repricing, or not marketable."; return; }
        work = Work.Scan;
        Status = $"Automatically checking and updating {Rows.Count} eligible listing(s) with {(workSource == PriceSource.Local ? "live home-world marketboard listings" : "Universalis")} ({excluded} excluded, {protectedCount} protected from repricing, {unmarketable} not marketable). World comparisons without competitors use Universalis home-world sales history; insufficient or unusual history requires approval.";
    }

    private bool runVenturesAfterPriceUpdate;
    private bool listingTraversal;
    public bool LastTraversalSucceeded { get; private set; }

    // Strife: refresh every retainer's listing snapshot first so the "already listed" counts are accurate, then list.
    private bool strifeListAfterSnapshot;

    public void ListNewItemsAllRetainers() => ListNewItemsAllRetainers(skipStrifeSnapshot: false);

    private void ListNewItemsAllRetainers(bool skipStrifeSnapshot)
    {
        if (Busy) return;
        // Refresh all retainers' listings first when counts matter: Strife stock warnings or per-item listing caps.
        // Only when carried inventory actually holds a Strife submarine part or a capped item; otherwise the
        // snapshot pass would open every retainer for nothing.
        if ((config.StrifeMatchPricing || config.Active(RuleList.Caps).Amounts.Count > 0) && !skipStrifeSnapshot && CarriesLimitedItem())
        {
            SnapshotAllRetainerListings();
            if (work == Work.SnapshotAllRetainers) { strifeListAfterSnapshot = true; return; }
        }
        StartRetainerPriceUpdate(runVenturesAfter: false);
        if (work == Work.AutoUpdateAllRetainers) listingTraversal = true;
    }

    private bool CarriesLimitedItem()
    {
        SnapshotInventory();
        if (InventorySnapshotError is not null) return true; // let the normal path report or retry
        return InventoryCandidates.Any(item =>
            (config.StrifeMatchPricing && bridge.IsSubmarinePartItem(item.ItemId)) || config.ListingCapFor(item.ItemId) > 0);
    }

    /// <param name="whitelistVendor">When set, sells the carried whitelisted items during the last retainer visit.</param>
    public void AutoUpdateAllRetainers(AutoVendorController? whitelistVendor = null)
    {
        if (Busy) return;
        StartRetainerPriceUpdate(runVenturesAfter: false);
        if (work == Work.AutoUpdateAllRetainers) lastVisitVendor = whitelistVendor;
    }

    private AutoVendorController? lastVisitVendor;

    // Runs once, after the last retainer's prices are done and before its selling list is closed. If it cannot start,
    // the sequence still sells through a separate visit afterwards.
    private bool TrySellWhitelistOnLastVisit()
    {
        if (lastVisitVendor is not { } vendor || work != Work.AutoUpdateAllRetainers || listingTraversal || sweepVendor is not null ||
            !LastRetainerVisit.IsLast(autoRetainers.Select(retainer => retainer.RetainerId).ToArray(), autoRetainerIndex, autoPickerCounts)) return false;
        lastVisitVendor = null;
        if (!vendor.HasWhitelistedItems()) return false;
        vendor.StartWhitelistOnly();
        if (!vendor.IsRunning)
        {
            bridge.LogAutomationDiagnostic($"Whitelist selling did not start on the last retainer visit: {vendor.Status}");
            return false;
        }
        sellingVendor = vendor;
        Status = vendor.Status;
        step = Step.VendorSweeping;
        return true;
    }

    // The whitelist sale in progress, from either a separate visit or the last update visit.
    private AutoVendorController? sellingVendor;

    private AutoVendorController? sweepVendor;

    /// <summary>Opens one retainer's selling list, sells the carried whitelisted items there, then returns to the picker.</summary>
    public void SellWhitelistThroughRetainer(AutoVendorController vendor)
    {
        if (Busy) return;
        StartRetainerPriceUpdate(runVenturesAfter: false);
        if (work == Work.AutoUpdateAllRetainers) sweepVendor = vendor;
    }

    private void StartRetainerPriceUpdate(bool runVenturesAfter)
    {
        if (Busy) return;
        LastTraversalSucceeded = false;
        StartStandalonePriceSession();
        listingTraversal = false;
        sweepVendor = lastVisitVendor = sellingVendor = null;
        listingPriceRejections.Clear();
        largeStackPlans.Clear();
        skipMateriaWarningsThisRun = false;
        DontAskMateriaAgainThisRun = false;
        approvedMateriaItem = null;
        if (!CanStartListingItems) { Status = StartListingAvailabilityError!; return; }
        if (bridge.TryReadSellItem(out _, out _))
        { Status = "Close the individual selling window first, leaving the retainer's selling list open."; return; }
        if (bridge.IsSellWindowVisible || bridge.IsComparisonVisible || bridge.IsRetainerMenuVisible)
        { Status = "Close the item, market comparison, or retainer option window before starting Auto update."; return; }
        if (!bridge.TryGetCharacterContext(out var contentId, out var worldId, out var error))
        { Status = error; return; }
        if (!bridge.TryGetOwnRetainerIds(out _))
        { Status = "Retainer ownership data is not ready. Reopen the retainer menu and try again; no prices will be changed until every retainer can be identified."; return; }

        autoRetainers.Clear();
        var startedAtPicker = bridge.IsRetainerPickerVisible;
        if (startedAtPicker)
        {
            if (!bridge.TryGetRetainerPickerOrder(out var pickerOrder, out error))
            { Status = $"Could not read the retainer picker safely: {error}"; return; }
            autoRetainers.AddRange(pickerOrder);
            if (autoRetainers.Count == 0)
            { Status = "The retainer picker did not contain any retainers."; return; }
            autoContentId = contentId;
            autoWorldId = worldId;
            autoLastSelectedRetainerId = bridge.TryGetSelectedRetainerId(out var selectedId) ? selectedId : 0;
            session = null;
            step = Step.AutoSelectRetainer;
        }
        else
        {
            if (!bridge.IsRetainerSellListVisible)
            { Status = "Open the retainer picker or a retainer's selling list before starting Auto update."; return; }
            if (!bridge.TryGetSession(out var active, out error)) { Status = error; return; }
            if (!bridge.TryGetOwnRetainers(out var retainers))
            { Status = "Retainer ownership data is not ready. Reopen the retainer selling list and try again; no prices will be changed until every retainer can be identified."; return; }

            var activeIndex = -1;
            for (var i = 0; i < retainers.Count; i++)
                if (retainers[i].RetainerId == active.RetainerId) { activeIndex = i; break; }
            if (activeIndex < 0)
            { Status = "The open retainer could not be matched to your retainer roster."; return; }

            autoRetainers.Add(retainers[activeIndex]);
            autoRetainers.AddRange(retainers.Where((_, i) => i != activeIndex));
            autoContentId = active.ContentId;
            autoWorldId = active.WorldId;
            autoLastSelectedRetainerId = active.RetainerId;
            session = active;
            step = Step.AutoStartRetainer;
        }

        autoRetainerIndex = 0;
        completedRetainerRows.Clear();
        ResetAutoEtaInputs();
        if (startedAtPicker)
            foreach (var retainer in autoRetainers)
                if (bridge.TryGetPickerMarketItemCount(retainer, out var pickerCount)) autoPickerCounts[retainer.RetainerId] = pickerCount;
        autoRetainerDialogueClicks = 0;
        autoRetainerNextDialogueClick = DateTimeOffset.MinValue;
        autoRetainersCompleted = autoUnavailableRetainers = autoEmptyRetainers = 0;
        autoUpdated = autoAlreadyPriced = autoSkipped = 0;
        batchSource = PriceSource.Universalis;
        autoUpdateStartedAt = DateTimeOffset.UtcNow;
        runVenturesAfterPriceUpdate = runVenturesAfter;
        work = Work.AutoUpdateAllRetainers;
        nextTick = autoUpdateStartedAt;
        var startDescription = startedAtPicker ? "top-to-bottom from the retainer picker" : $"with {autoRetainers[0].Name}";
        Status = $"Auto update queued for {autoRetainers.Count} retainer(s), starting {startDescription}.";
    }

    public void SnapshotAllRetainerListings()
    {
        if (Busy) return;
        if (!CanUpdateExisting) { Status = ExistingUpdateError ?? "Retainer listing snapshots are unavailable on this client build."; return; }
        if (bridge.TryReadSellItem(out _, out _))
        { Status = "Close the individual selling window first."; return; }
        if (bridge.IsSellWindowVisible || bridge.IsComparisonVisible || bridge.IsRetainerMenuVisible)
        { Status = "Close the item, comparison, or retainer option window before scanning retainers."; return; }
        if (!bridge.TryGetCharacterContext(out var contentId, out var worldId, out var error))
        { Status = error; return; }
        if (!bridge.TryGetOwnRetainerIds(out _))
        { Status = "Retainer ownership data is not ready. Reopen the retainer picker and try again."; return; }

        autoRetainers.Clear();
        var startedAtPicker = bridge.IsRetainerPickerVisible;
        if (startedAtPicker)
        {
            if (!bridge.TryGetRetainerPickerOrder(out var pickerOrder, out error))
            { Status = $"Could not read the retainer picker safely: {error}"; return; }
            autoRetainers.AddRange(pickerOrder);
            if (autoRetainers.Count == 0)
            { Status = "The retainer picker did not contain any retainers."; return; }
            autoContentId = contentId;
            autoWorldId = worldId;
            autoLastSelectedRetainerId = bridge.TryGetSelectedRetainerId(out var selectedId) ? selectedId : 0;
            session = null;
            step = Step.AutoSelectRetainer;
        }
        else
        {
            if (!bridge.IsRetainerSellListVisible)
            { Status = "Open the retainer picker or a retainer's selling list before refreshing all retainer snapshots."; return; }
            if (!bridge.TryGetSession(out var active, out error)) { Status = error; return; }
            if (!bridge.TryGetOwnRetainers(out var retainers))
            { Status = "Retainer ownership data is not ready. Reopen the selling list and try again."; return; }
            var activeIndex = -1;
            for (var i = 0; i < retainers.Count; i++)
                if (retainers[i].RetainerId == active.RetainerId) { activeIndex = i; break; }
            if (activeIndex < 0)
            { Status = "The open retainer could not be matched to your retainer roster."; return; }
            autoRetainers.Add(retainers[activeIndex]);
            autoRetainers.AddRange(retainers.Where((_, i) => i != activeIndex));
            autoContentId = active.ContentId;
            autoWorldId = active.WorldId;
            autoLastSelectedRetainerId = active.RetainerId;
            session = active;
            step = Step.AutoStartRetainer;
        }

        autoRetainerIndex = 0;
        autoRetainerDialogueClicks = 0;
        autoRetainerNextDialogueClick = DateTimeOffset.MinValue;
        autoRetainersCompleted = autoUnavailableRetainers = autoEmptyRetainers = 0;
        autoUpdated = autoAlreadyPriced = autoSkipped = 0;
        snapshotChangedItemIds.Clear();
        ResetAutoEtaInputs();
        autoUpdateStartedAt = DateTimeOffset.UtcNow;
        work = Work.SnapshotAllRetainers;
        nextTick = autoUpdateStartedAt;
        var startDescription = startedAtPicker ? "top-to-bottom from the retainer picker" : $"with {autoRetainers[0].Name}";
        Status = $"Retainer snapshot queued for {autoRetainers.Count} retainer(s), starting {startDescription}.";
    }

    public bool CanSearchBuyListItem => !Busy && bridge.IsMarketBoardOpen;
    public void SearchBuyListItem(uint itemId)
    {
        if (!CanSearchBuyListItem) { Status = "Open a marketboard and finish active pricing operations before searching a buy-list item."; return; }
        if (bridge.TryStartMarketBoardSearch(itemId, out var error))
            Status = $"Searching buy-list item #{itemId} on the current world's marketboard. Purchases are manual.";
        else Status = error;
    }

    public void SearchPendingUniversalisItems()
    {
        if (Busy) return;
        marketboardPromptPending = false;
        var available = GetCachedRetainerItemIds();
        var queued = config.UniversalisPendingItemIds.Where(available.Contains).Distinct().ToArray();
        config.UniversalisPendingItemIds = queued.ToList();
        saveConfiguration();
        if (queued.Length == 0)
        {
            Status = "No new or changed retainer listings are queued for a marketboard search.";
            return;
        }
        if (!bridge.IsMarketBoardOpen)
        {
            marketboardPromptPending = true;
            marketboardWaitingForBoard = true;
            Status = "Waiting for a marketboard. Open one and queued searches will start automatically.";
            return;
        }
        BeginMarketboardLookup(queued);
    }

    private void BeginMarketboardLookup(IReadOnlyList<uint>? queuedItems = null)
    {
        var cachedItemIds = GetCachedRetainerItemIds();
        var queued = queuedItems ?? config.UniversalisPendingItemIds
            .Where(cachedItemIds.Contains).Distinct().ToArray();
        if (queued.Count == 0)
        {
            marketboardWaitingForBoard = false;
            Status = "No new or changed retainer listings are queued for a marketboard search.";
            return;
        }
        if (!bridge.TryGetCharacterContext(out marketboardLookupContentId, out marketboardLookupWorldId, out var error))
        { Status = error; return; }

        marketboardLookupQueue.Clear();
        marketboardLookupQueue.AddRange(queued);
        marketboardLookupIndex = 0;
        marketboardLookupCompleted = 0;
        marketboardLookupCurrentItemId = 0;
        var now = DateTimeOffset.UtcNow;
        marketboardNextRequestAt = now;
        marketboardLookupDeadline = now.AddSeconds(30);
        work = Work.MarketboardLookup;
        nextTick = now;
        Status = $"Marketboard lookup queued for {marketboardLookupQueue.Count} item(s).";
    }

    public void DismissMarketboardPrompt() => marketboardPromptPending = false;

    private HashSet<uint> GetCachedRetainerItemIds()
        => config.UniversalisRetainerListings.Values.SelectMany(cache => cache.Listings)
            .Select(listing => listing.ItemId).Where(marketableItemIds.Contains).ToHashSet();

    private static string StaleKey(RetainerListingCacheEntry entry) => $"{entry.ItemId}|{(entry.IsHq ? 1 : 0)}|{entry.Quantity}";

    private static Dictionary<string, DateTimeOffset> BuildListedSince(RetainerListingCache? previous, IReadOnlyList<RetainerListingCacheEntry> current)
    {
        var now = DateTimeOffset.UtcNow;
        var since = new Dictionary<string, DateTimeOffset>();
        foreach (var entry in current)
        {
            var key = StaleKey(entry);
            since[key] = previous?.ListedSince is { } old && old.TryGetValue(key, out var seen) ? seen : now;
        }
        return since;
    }

    private readonly HashSet<string> staleDismissedThisSession = [];

    /// <summary>Listings still unsold after the configured number of days, minus ignored items and ones dismissed this session.</summary>
    public IReadOnlyList<StaleListing> FindStaleListings()
    {
        if (!config.StaleListingAlerts) return [];
        var limit = TimeSpan.FromDays(Math.Max(1, config.StaleListingDays));
        var now = DateTimeOffset.UtcNow;
        var result = new List<StaleListing>();
        foreach (var cache in config.UniversalisRetainerListings.Values)
            foreach (var entry in cache.Listings)
            {
                var key = StaleKey(entry);
                if (config.StaleIgnoredItemIds.Contains(entry.ItemId) || staleDismissedThisSession.Contains($"{cache.RetainerId}|{key}")) continue;
                if (!cache.ListedSince.TryGetValue(key, out var since) || now - since < limit) continue;
                if (result.Any(item => item.RetainerId == cache.RetainerId && item.Key == key)) continue;
                result.Add(new StaleListing(cache.RetainerId, cache.RetainerName, entry.ItemId, entry.IsHq, entry.Quantity, entry.Price, key, since));
            }
        return result.OrderBy(item => item.Since).ToList();
    }

    public void KeepStaleListing(StaleListing listing)
    {
        if (config.UniversalisRetainerListings.TryGetValue(listing.RetainerId, out var cache)) cache.ListedSince[listing.Key] = DateTimeOffset.UtcNow;
        saveConfiguration();
    }

    public void IgnoreStaleItem(uint itemId)
    {
        if (!config.StaleIgnoredItemIds.Contains(itemId)) config.StaleIgnoredItemIds.Add(itemId);
        saveConfiguration();
    }

    public void DismissStaleListingsThisSession(IEnumerable<StaleListing> listings)
    {
        foreach (var listing in listings) staleDismissedThisSession.Add($"{listing.RetainerId}|{listing.Key}");
    }

    private Dictionary<uint, long>? ReadPartCounts(bool storage)
    {
        var items = bridge.ReadCarriedInventory(marketableItemIds, new HashSet<uint>(), out _, out _, out var error,
            includeUnmarketable: true, includeBound: true, retainerPartsOnly: storage);
        if (error.Length != 0) return null;
        return items.Where(item => storage || bridge.IsSubmarinePartItem(item.ItemId))
            .GroupBy(item => item.ItemId).ToDictionary(group => group.Key, group => group.Sum(item => (long)item.Quantity));
    }

    internal bool IsPart(uint id) => bridge.IsSubmarinePartItem(id);

    private CharacterPartStock StockFor(ulong owner)
    {
        if (!config.StrifeStock.TryGetValue(owner, out var stock))
            config.StrifeStock[owner] = stock = new();
        return stock;
    }

    internal void CaptureStock(ulong owner, string name)
    {
        var stock = StockFor(owner);
        var changed = stock.Name != name;
        stock.Name = name;
        if (bridge.TryGetOwnRetainerIds(out var ids) && ids.Count > 0)
        {
            changed |= stock.RosterSize != ids.Count;
            stock.RosterSize = ids.Count;
            foreach (var id in stock.Retainers.Keys.Where(id => !ids.Contains(id)).ToArray())
                changed |= stock.Retainers.Remove(id);
            foreach (var id in ids)
                if (!stock.Retainers.ContainsKey(id) && config.UniversalisRetainerListings.TryGetValue(id, out var cached))
                {
                    stock.Record(cached, IsPart);
                    changed = true;
                }
        }
        var now = DateTimeOffset.UtcNow;
        if (ReadPartCounts(false) is { } bags)
        {
            changed |= stock.Bags == null || stock.Bags.Count != bags.Count ||
                bags.Any(p => stock.Bags.GetValueOrDefault(p.Key) != p.Value) ||
                now - stock.BagsAt >= TimeSpan.FromMinutes(5);
            if (changed) { stock.Bags = bags; stock.BagsAt = now; }
        }
        if (changed) saveConfiguration();
    }

    internal Dictionary<uint, long>? LiveBags() => ReadPartCounts(false);

    private void RefreshRetainerListingCache(RetainerIdentity retainer, MarketSession session,
        IReadOnlyList<SellItem> listings)
    {
        var current = listings.Where(item => item.Session.RetainerId == retainer.RetainerId &&
                item.Session.ContentId == session.ContentId && marketableItemIds.Contains(item.ItemId))
            .Select(item => new RetainerListingCacheEntry(item.ItemId, item.IsHq, item.Quantity, item.CurrentPrice))
            .OrderBy(item => item.ItemId).ThenBy(item => item.IsHq).ThenBy(item => item.Quantity)
            .ThenBy(item => item.Price).ToList();
        var old = config.UniversalisRetainerListings.TryGetValue(retainer.RetainerId, out var previous)
            ? previous.Listings : [];
        var oldByItem = old.GroupBy(item => item.ItemId).ToDictionary(group => group.Key,
            group => group.OrderBy(item => item.IsHq).ThenBy(item => item.Quantity).ThenBy(item => item.Price).ToArray());
        var currentByItem = current.GroupBy(item => item.ItemId).ToDictionary(group => group.Key,
            group => group.OrderBy(item => item.IsHq).ThenBy(item => item.Quantity).ThenBy(item => item.Price).ToArray());
        var changedIds = oldByItem.Keys.Union(currentByItem.Keys).Where(itemId =>
            !oldByItem.GetValueOrDefault(itemId, []).SequenceEqual(currentByItem.GetValueOrDefault(itemId, []))).ToArray();
        snapshotChangedItemIds.UnionWith(changedIds);
        var pending = config.UniversalisPendingItemIds.ToHashSet();
        pending.UnionWith(changedIds);
        bridge.TryGetActiveRetainerVentureSnapshot(retainer, out var ventureId, out var ventureCompletesAt);
        uint? gil = bridge.TryGetActiveRetainerGil(retainer.RetainerId, out var liveGil, out var taxRate) ? liveGil : null;
        var pendingSold = previous is null ? [] : RecordSales(retainer, session.WorldId, previous, current, gil, taxRate);
        var pendingSince = pendingSold.Count == 0 ? (DateTimeOffset?)null : previous?.PendingSoldSince ?? previous?.RefreshedAt;
        config.UniversalisRetainerListings[retainer.RetainerId] = new RetainerListingCache
        {
            WorldId = session.WorldId,
            RetainerId = retainer.RetainerId,
            RetainerName = retainer.Name,
            RefreshedAt = DateTimeOffset.UtcNow,
            VentureId = ventureId,
            VentureCompletesAt = ventureCompletesAt,
            StoredParts = config.StrifeMatchPricing && bridge.TryGetSession(out var open, out _) &&
                open.RetainerId == retainer.RetainerId && open.ContentId == session.ContentId
                ? ReadPartCounts(true) : null,
            Listings = current,
            ListedSince = BuildListedSince(previous, current),
            // Keep the old baseline while gone listings wait for their gil, so the later rise is measured from it.
            Gil = pendingSold.Count > 0 ? previous?.Gil : gil ?? previous?.Gil,
            PendingSold = pendingSold,
            PendingSoldSince = pendingSince
        };
        if (config.StrifeMatchPricing && session.ContentId != 0)
            StockFor(session.ContentId).Record(config.UniversalisRetainerListings[retainer.RetainerId], IsPart);
        var stillListed = GetCachedRetainerItemIds();
        config.UniversalisPendingItemIds = pending.Where(stillListed.Contains).Order().ToList();
        foreach (var searchedItemId in config.UniversalisLastBoardSearchAt.Keys.Where(id => !stillListed.Contains(id)).ToArray())
            config.UniversalisLastBoardSearchAt.Remove(searchedItemId);
        saveConfiguration();
    }

    // Sales are inferred like Allagan Market does: a listing that is gone since the last visit counts as sold when the
    // retainer's gil rose by at least its after-tax value. A listing still up with the same item, quality and quantity
    // but a new price is a reprice, not a sale. The game can show the gil rise only on a later read, so gone listings not
    // yet covered by gil stay pending for an hour (returned to the caller); after that they count as taken down.
    private static readonly TimeSpan PendingSoldLifetime = TimeSpan.FromHours(1);

    private List<RetainerListingCacheEntry> RecordSales(RetainerIdentity retainer, uint worldId, RetainerListingCache previous,
        IReadOnlyList<RetainerListingCacheEntry> current, uint? newGil, double taxRate)
    {
        var now = DateTimeOffset.UtcNow;
        var since = previous.PendingSoldSince ?? previous.RefreshedAt;
        var gone = now - since <= PendingSoldLifetime ? (previous.PendingSold ?? []).ToList() : [];
        var remaining = current.ToList();
        foreach (var old in previous.Listings)
        {
            var same = remaining.FindIndex(item => item == old);
            if (same < 0) same = remaining.FindIndex(item => item.ItemId == old.ItemId && item.IsHq == old.IsHq && item.Quantity == old.Quantity);
            if (same >= 0) remaining.RemoveAt(same); else gone.Add(old);
        }
        if (gone.Count == 0) return [];
        // Name the retainer on chat-announced sales now, before any gil check can end this visit early: each gone
        // listing explains one sale that had no retainer yet.
        var unexplained = gone.ToList();
        // A gone listing already tied to one of this retainer's announced sales cannot also explain an unnamed one.
        foreach (var named in config.SalesHistory.Where(sale => sale.FromGameMessage && sale.RetainerId == retainer.RetainerId &&
                     sale.DetectedAt >= since))
        {
            var used = unexplained.FindIndex(item => item.ItemId == named.ItemId && item.IsHq == named.IsHq &&
                item.Quantity == named.Quantity);
            if (used >= 0) unexplained.RemoveAt(used);
        }
        // An unnamed sale may predate this retainer's last read, so it is not limited to the window since that read.
        foreach (var unknown in config.SalesHistory.Where(sale => sale.FromGameMessage && sale.RetainerId == 0 &&
                     sale.DetectedAt >= now - TimeSpan.FromDays(1)).ToList())
        {
            var match = unexplained.FindIndex(item => item.ItemId == unknown.ItemId && item.IsHq == unknown.IsHq &&
                item.Quantity == unknown.Quantity);
            if (match < 0 || config.SalesHistory.IndexOf(unknown) is not (var at and >= 0)) continue;
            config.SalesHistory[at] = unknown with { RetainerId = retainer.RetainerId, RetainerName = retainer.Name,
                WorldId = worldId, UnitPrice = unexplained[match].Price, ListedSeenAt = previous.RefreshedAt };
            unexplained.RemoveAt(match);
        }
        if (previous.Gil is not { } oldGil) return [];
        if (newGil is not { } readGil) return gone;
        long budget = (long)readGil - oldGil;
        // Sales the game already announced in chat in this window are recorded; only use up their gil here.
        var announced = config.SalesHistory.Where(sale => sale.FromGameMessage &&
            (sale.RetainerId == retainer.RetainerId ? sale.DetectedAt >= since
                : sale.RetainerId == 0 && sale.DetectedAt >= now - TimeSpan.FromDays(1))).ToList();
        var unpaid = new List<RetainerListingCacheEntry>();
        foreach (var sold in gone.OrderByDescending(item => (long)item.Price * item.Quantity))
        {
            var known = announced.FindIndex(sale => sale.ItemId == sold.ItemId && sale.IsHq == sold.IsHq && sale.Quantity == sold.Quantity);
            if (known >= 0)
            {
                // The visit shows which retainer's listing is gone: attribute an announced sale that had no retainer yet.
                var sale = announced[known];
                if (sale.RetainerId == 0 && config.SalesHistory.IndexOf(sale) is var at and >= 0)
                    config.SalesHistory[at] = sale with { RetainerId = retainer.RetainerId, RetainerName = retainer.Name,
                        WorldId = worldId, UnitPrice = sold.Price, ListedSeenAt = previous.RefreshedAt };
                budget -= sale.NetGil;
                announced.RemoveAt(known);
                continue;
            }
            var total = (long)sold.Price * sold.Quantity;
            var net = total - (long)Math.Floor(total * taxRate);
            if (net <= 0) continue;
            // Already read from the Sale History window: mark that record as detected instead of adding a second one.
            var read = SalesDuplicates.FindImported(config.SalesHistory, sold.ItemId, sold.IsHq, sold.Quantity,
                retainer.RetainerId, net, previous.RefreshedAt, now);
            if (read >= 0)
            {
                budget -= config.SalesHistory[read].NetGil;
                config.SalesHistory[read] = config.SalesHistory[read] with { UnitPrice = sold.Price, DetectedAt = now,
                    ListedSeenAt = previous.RefreshedAt };
                continue;
            }
            if (net > budget) { unpaid.Add(sold); continue; }
            budget -= net;
            config.SalesHistory.Add(new RetainerSaleRecord(retainer.RetainerId, retainer.Name, worldId, sold.ItemId, sold.IsHq,
                sold.Quantity, sold.Price, (uint)Math.Min(net, uint.MaxValue), now, previous.RefreshedAt));
        }
        return unpaid;
    }

    // "The 3 <item> you put up for sale in the Tuliyollal markets have sold for 11,635 gil (after fees)."
    private static readonly System.Text.RegularExpressions.Regex SaleMessage = new(
        @"^The (?:(?<qty>[\d,.]+) )?.+? you put up for sale in the .+? markets? ha(?:s|ve) sold for (?<gil>[\d,.]+) gil",
        System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>Records a sale from the game's own sale notice; it is sent while you are logged in.</summary>
    public bool NoteSaleMessage(Dalamud.Game.Text.SeStringHandling.SeString message)
    {
        var match = SaleMessage.Match(message.TextValue.Trim());
        if (!match.Success) return false;
        var item = message.Payloads.OfType<Dalamud.Game.Text.SeStringHandling.Payloads.ItemPayload>().FirstOrDefault();
        if (item is null || item.ItemId == 0) return false;
        static uint Number(string text) => uint.TryParse(new string(text.Where(char.IsDigit).ToArray()), out var value) ? value : 0;
        var quantity = match.Groups["qty"].Success ? Number(match.Groups["qty"].Value) : 1;
        var net = Number(match.Groups["gil"].Value);
        if (quantity == 0 || net == 0) return false;
        // Attribute to the retainer whose cached listing matches; several matches stay unattributed.
        var owners = config.UniversalisRetainerListings.Values.Where(cache => cache.Listings.Any(listing =>
            listing.ItemId == item.ItemId && listing.IsHq == item.IsHQ && listing.Quantity == quantity)).ToList();
        var owner = owners.Count == 1 ? owners[0] : null;
        var listing = owner?.Listings.First(entry => entry.ItemId == item.ItemId && entry.IsHq == item.IsHQ && entry.Quantity == quantity);
        var now = DateTimeOffset.UtcNow;
        var read = SalesDuplicates.FindImported(config.SalesHistory, item.ItemId, item.IsHQ, quantity,
            owner?.RetainerId ?? 0, net, now.AddMinutes(-3), now);
        if (read >= 0)
        {
            config.SalesHistory[read] = config.SalesHistory[read] with { FromGameMessage = true, DetectedAt = now };
            saveConfiguration();
            return true;
        }
        config.SalesHistory.Add(new RetainerSaleRecord(owner?.RetainerId ?? 0, owner?.RetainerName ?? "Unknown retainer",
            owner?.WorldId ?? 0, item.ItemId, item.IsHQ, quantity, listing?.Price ?? (uint)Math.Round((double)net / quantity),
            net, now, owner?.RefreshedAt ?? now, FromGameMessage: true));
        saveConfiguration();
        return true;
    }

    public IReadOnlyList<RetainerSaleRecord> SalesHistory => config.SalesHistory;

    /// <summary>Removes every recorded sale of one item and quality, and any unsettled sale guesses for it, so it starts from nothing.</summary>
    public void ResetItemSales(uint itemId, bool isHq)
    {
        config.SalesHistory.RemoveAll(sale => sale.ItemId == itemId && sale.IsHq == isHq);
        foreach (var cache in config.UniversalisRetainerListings.Values)
            cache.PendingSold.RemoveAll(entry => entry.ItemId == itemId && entry.IsHq == isHq);
        saveConfiguration();
    }

    /// <summary>Retainers whose listings were read at least once, for naming the retainer of an opened Sale History window.</summary>
    public IReadOnlyList<(ulong Id, string Name, uint WorldId)> KnownRetainers() =>
        config.UniversalisRetainerListings.Values.Select(cache => (cache.RetainerId, cache.RetainerName, cache.WorldId)).ToList();

    /// <summary>
    /// Merges the rows of the game's own Sale History window for one retainer. A sale the plugin already inferred gets
    /// the real time, buyer and gil received; a row the plugin has not seen is added when it is newer than the
    /// oldest sale it tracked (older rows would duplicate sales it never saw). Rows already imported are skipped.
    /// </summary>
    public int ImportRetainerHistory(ulong retainerId, string retainerName, uint worldId, IReadOnlyList<HistoryRow> rows,
        Func<string, uint?> itemIdByName)
    {
        if (retainerId == 0 || rows.Count == 0) return 0;
        var changed = 0;
        var trackedSince = config.SalesHistory.Count == 0 ? DateTimeOffset.UtcNow : config.SalesHistory.Min(sale => sale.DetectedAt);
        var imported = config.SalesHistory.Where(sale => sale.SoldAt is not null && sale.RetainerId == retainerId).ToList();
        foreach (var row in rows.OrderBy(row => row.SoldAt))
        {
            if (itemIdByName(row.Item) is not { } itemId) continue;
            var already = imported.FindIndex(sale => sale.ItemId == itemId && sale.Quantity == row.Quantity &&
                sale.SoldAt is { } soldAt && (soldAt - row.SoldAt).Duration() < TimeSpan.FromMinutes(1) &&
                string.Equals(sale.Buyer, row.Buyer, StringComparison.Ordinal));
            if (already >= 0) { imported.RemoveAt(already); continue; }
            var candidate = config.SalesHistory.Where(sale => sale.SoldAt is null && sale.ItemId == itemId &&
                    sale.Quantity == row.Quantity && sale.IsHq == row.IsHq && (sale.RetainerId == retainerId || sale.RetainerId == 0) &&
                    sale.DetectedAt >= row.SoldAt.AddMinutes(-2))
                .OrderBy(sale => sale.DetectedAt).FirstOrDefault();
            if (candidate is not null && config.SalesHistory.IndexOf(candidate) is var at and >= 0)
            {
                config.SalesHistory[at] = candidate with { RetainerId = retainerId, RetainerName = retainerName,
                    WorldId = candidate.WorldId == 0 ? worldId : candidate.WorldId, NetGil = row.Price,
                    SoldAt = row.SoldAt, Buyer = row.Buyer };
                changed++;
            }
            else if (row.SoldAt >= trackedSince)
            {
                config.SalesHistory.Add(new RetainerSaleRecord(retainerId, retainerName, worldId, itemId, row.IsHq, row.Quantity,
                    (uint)Math.Min((long)row.Price / row.Quantity, uint.MaxValue), row.Price, row.SoldAt, row.SoldAt,
                    SoldAt: row.SoldAt, Buyer: row.Buyer));
                changed++;
            }
        }
        if (changed > 0) saveConfiguration();
        return changed;
    }

    /// <summary>Merges the sales the server sent for one retainer's Sale History. Item, quantity, gil, buyer and time identify each one.</summary>
    public int ImportExactSales(ulong retainerId, string retainerName, uint worldId, IReadOnlyList<ExactSale> sales)
    {
        bridge.SaleHistoryReceivedAt = DateTimeOffset.UtcNow;
        if (retainerId == 0 || sales.Count == 0) return 0;
        var changed = 0;
        var known = 0;
        var trackedSince = config.SalesHistory.Count == 0 ? DateTimeOffset.UtcNow : config.SalesHistory.Min(sale => sale.DetectedAt);
        var hadRead = config.SalesHistory.Any(sale => sale.RetainerId == retainerId && sale.SoldAt is not null);
        var unmatched = config.SalesHistory.Where(sale => sale.SoldAt is not null && sale.RetainerId == retainerId).ToList();
        foreach (var exact in sales.OrderBy(sale => sale.SoldAt))
        {
            var same = unmatched.FindIndex(sale => sale.ItemId == exact.ItemId && sale.Quantity == exact.Quantity &&
                sale.NetGil == exact.NetGil && string.Equals(sale.Buyer, exact.Buyer, StringComparison.Ordinal) &&
                (sale.SoldAt!.Value - exact.SoldAt).Duration() < TimeSpan.FromMinutes(1));
            if (same >= 0)
            {
                var record = unmatched[same];
                unmatched.RemoveAt(same);
                known++;
                if (record.SoldAt != exact.SoldAt && config.SalesHistory.IndexOf(record) is var found and >= 0)
                {
                    // Keep the shape that marks a record as read from history only.
                    config.SalesHistory[found] = SalesDuplicates.IsImportOnly(record)
                        ? record with { SoldAt = exact.SoldAt, DetectedAt = exact.SoldAt, ListedSeenAt = exact.SoldAt }
                        : record with { SoldAt = exact.SoldAt };
                    changed++;
                }
                continue;
            }
            var pending = config.SalesHistory.Where(sale => sale.SoldAt is null && sale.ItemId == exact.ItemId && sale.IsHq == exact.IsHq &&
                    sale.Quantity == exact.Quantity && (sale.RetainerId == retainerId || sale.RetainerId == 0) &&
                    sale.DetectedAt >= exact.SoldAt.AddMinutes(-2) && sale.ListedSeenAt <= exact.SoldAt.AddMinutes(2))
                .OrderBy(sale => sale.DetectedAt).FirstOrDefault();
            if (pending is not null && config.SalesHistory.IndexOf(pending) is var at and >= 0)
            {
                config.SalesHistory[at] = pending with { RetainerId = retainerId, RetainerName = retainerName,
                    WorldId = pending.WorldId == 0 ? worldId : pending.WorldId, NetGil = exact.NetGil,
                    SoldAt = exact.SoldAt, Buyer = exact.Buyer };
                changed++;
            }
            else if (exact.SoldAt >= trackedSince)
            {
                config.SalesHistory.Add(new RetainerSaleRecord(retainerId, retainerName, worldId, exact.ItemId, exact.IsHq,
                    exact.Quantity, exact.NetGil / exact.Quantity, exact.NetGil, exact.SoldAt, exact.SoldAt,
                    SoldAt: exact.SoldAt, Buyer: exact.Buyer));
                changed++;
            }
        }
        // The game's list is complete between its oldest and newest sale, so a record there that matched no entry is a repeat.
        var oldest = sales.Min(sale => sale.SoldAt).AddMinutes(1);
        var newest = sales.Max(sale => sale.SoldAt).AddMinutes(1);
        foreach (var repeat in unmatched.Where(sale => sale.SoldAt > oldest && sale.SoldAt <= newest))
        {
            var at = config.SalesHistory.FindIndex(sale => ReferenceEquals(sale, repeat));
            if (at < 0) continue;
            config.SalesHistory.RemoveAt(at);
            changed++;
            bridge.LogAutomationDiagnostic($"Removed a repeated sale not in {retainerName}'s history: item={repeat.ItemId} qty={repeat.Quantity} gil={repeat.NetGil} sold={repeat.SoldAt:O}.");
        }
        // The game keeps only the last 20: if none of a full list was known, older sales may have been missed.
        if (hadRead && known == 0 && sales.Count >= RetainerHistoryPacket.Entries)
            Status = $"{retainerName}'s sale history holds only new sales, so some may have been missed. Check it more often.";
        if (changed > 0) saveConfiguration();
        return changed;
    }

    public void DeleteSale(RetainerSaleRecord sale)
    {
        if (config.SalesHistory.Remove(sale)) saveConfiguration();
    }

    private void TickMarketboardLookup(DateTimeOffset now)
    {
        if (marketboardLookupIndex >= marketboardLookupQueue.Count)
        {
            var total = marketboardLookupCompleted;
            marketboardLookupQueue.Clear();
            marketboardLookupIndex = 0;
            marketboardLookupCurrentItemId = 0;
            Finish($"Marketboard searches complete for {total} item(s). Universalis contribution depends on XIVLauncher marketboard data reporting being enabled.");
            return;
        }

        if (marketboardLookupCurrentItemId == 0)
        {
            if (now < marketboardNextRequestAt) return;
            var itemId = marketboardLookupQueue[marketboardLookupIndex];
            if (!GetCachedRetainerItemIds().Contains(itemId))
            {
                config.UniversalisPendingItemIds.Remove(itemId);
                saveConfiguration();
                marketboardLookupIndex++;
                marketboardLookupDeadline = now.AddSeconds(30);
                return;
            }
            if (!bridge.TryStartMarketBoardSearch(itemId, out var startError))
            {
                if (startError.Contains("still finishing", StringComparison.OrdinalIgnoreCase))
                {
                    Status = startError;
                    if (now > marketboardLookupDeadline)
                        Cancel("Marketboard lookup timed out waiting for the current request. Queued items were kept.");
                    return;
                }
                Cancel($"Marketboard lookup stopped before item #{itemId}: {startError} The item remains queued.");
                return;
            }
            marketboardLookupCurrentItemId = itemId;
            marketboardLookupDeadline = now.AddSeconds(30);
            Status = $"Searching item #{itemId} on the open marketboard ({marketboardLookupIndex + 1} of {marketboardLookupQueue.Count})...";
            return;
        }

        if (!bridge.TryGetMarketBoardSearchResult(marketboardLookupCurrentItemId,
                out var complete, out var snapshot, out var resultError))
        {
            Cancel($"Marketboard lookup stopped: {resultError} The item remains queued.");
            return;
        }
        if (!complete)
        {
            Status = bridge.MarketboardSearchProgress;
            if (now > marketboardLookupDeadline)
                Cancel($"Marketboard lookup timed out on item #{marketboardLookupCurrentItemId}: {bridge.MarketboardSearchProgress} It and the remaining items stay queued.");
            return;
        }
        if (resultError.Length != 0 || snapshot is null)
        {
            Cancel($"Marketboard lookup stopped on item #{marketboardLookupCurrentItemId}: {resultError} The item remains queued.");
            return;
        }
        var searchedItemId = marketboardLookupCurrentItemId;
        if (!bridge.TryCloseMarketBoardSearchResult(searchedItemId, out var closeError))
        {
            Cancel($"Marketboard lookup stopped after item #{searchedItemId}: {closeError} The item remains queued.");
            return;
        }
        config.UniversalisPendingItemIds.Remove(searchedItemId);
        config.UniversalisLastBoardSearchAt[searchedItemId] = DateTimeOffset.UtcNow;
        saveConfiguration();
        marketboardLookupCompleted++;
        marketboardLookupIndex++;
        marketboardLookupCurrentItemId = 0;
        marketboardNextRequestAt = now.AddMilliseconds(1_500);
        marketboardLookupDeadline = now.AddSeconds(30);
        Status = $"Searched item #{searchedItemId}; the game returned {snapshot.Listings.Count:N0} listing(s).";
    }

    private bool TryBeginExistingListingScan(MarketSession active, out int total, out int excluded,
        out int protectedCount, out int unmarketable, out string error, bool submarinePartsOnly = false)
    {
        ResetPriceReviews();
        Rows.Clear();
        index = 0;
        workingItem = null;
        total = excluded = protectedCount = unmarketable = 0;
        if (!ItemProtection.TryGetExcludedItemIds(bridge, config, out var excludedItemIds, out _, out error)) return false;
        var listings = bridge.ReadExistingListings(out error);
        if (error.Length != 0) return false;
        if (listings.Any(item => item.Session.RetainerId != active.RetainerId || item.Session.ContentId != active.ContentId))
        { error = "The retainer changed while its listings were being read."; return false; }

        var candidates = submarinePartsOnly
            ? listings.Where(item => bridge.IsSubmarinePartItem(item.ItemId)).ToList()
            : listings;
        total = listings.Count;
        excluded = candidates.Count(item => excludedItemIds.Contains(item.ItemId));
        protectedCount = candidates.Count(item => !excludedItemIds.Contains(item.ItemId) && IsNoReprice(item.ItemId));
        unmarketable = candidates.Count(item => !excludedItemIds.Contains(item.ItemId) && !IsNoReprice(item.ItemId) && !marketableItemIds.Contains(item.ItemId));
        Rows.AddRange(candidates.Where(item => marketableItemIds.Contains(item.ItemId) && !excludedItemIds.Contains(item.ItemId) && !IsNoReprice(item.ItemId))
            .Select(item => new PriceRow(item, autoRetainers.FirstOrDefault(retainer => retainer.RetainerId == active.RetainerId)?.Name
                ?? config.UniversalisRetainerListings.GetValueOrDefault(active.RetainerId)?.RetainerName ?? $"#{active.RetainerId}")));
        // Snapshot before any reprice so sales since the last visit are detected against untouched listings.
        SavePricingListingSnapshot(active, listings);
        session = active;
        step = Step.Start;
        batchSource = config.UseDataCenterPrices || config.UseRegionPrices ? PriceSource.Universalis : PriceSource.Local;
        if (batchSource == PriceSource.Local && bridge.LocalAvailabilityError is { } localError)
        { error = localError; return false; }
        error = string.Empty;
        return true;
    }

    private void TickAutoUpdateAllRetainers(DateTimeOffset now)
    {
        var error = string.Empty;
        if (work == Work.AutoUpdateAllRetainers &&
            (step is Step.Start or Step.Opening or Step.WaitingToCompare or Step.Quote or Step.Closing or
                Step.ExistingWaitingToCompare or Step.ExistingRetryClosingCompare or Step.ExistingClosingCompare or Step.ExistingClosingSell or
                Step.ClosingListingCompare or Step.ClosingSkippedCompare or Step.ClosingSkippedSell or Step.Confirming))
        {
            TickScan(now);
            return;
        }

        switch (step)
        {
            case Step.AutoStartRetainer:
            {
                if (autoRetainerIndex >= autoRetainers.Count) { FinishRetainerTraversal(); return; }
                var target = autoRetainers[autoRetainerIndex];
                if (!bridge.TryGetSession(out var active, out error) || active.RetainerId != target.RetainerId || active.ContentId != autoContentId)
                {
                    var operation = IsSnapshotTraversal ? "Retainer snapshot" : "Auto update";
                    Cancel(error.Length != 0 ? $"{operation} stopped: {error}" :
                        $"{operation} stopped because the open selling list did not match the queued retainer. No other retainer was changed.");
                    return;
                }
                if (sweepVendor is { } selling)
                {
                    selling.StartWhitelistOnly();
                    if (!selling.IsRunning) { Cancel($"Whitelist selling did not start: {selling.Status}"); return; }
                    sellingVendor = selling;
                    step = Step.VendorSweeping;
                    return;
                }
                if (listingTraversal)
                {
                    work = Work.Idle;
                    StartListingItems();
                    if (work == Work.Idle)
                    {
                        if (InventorySnapshotError is not null || InventoryCandidates.Count > 0)
                        { Cancel($"Listing traversal stopped: {Status}"); return; }
                        // Visited, but nothing was listed here; the pass counts it as done without treating it as work.
                        autoRetainersCompleted++;
                        work = Work.AutoUpdateAllRetainers;
                        step = Step.AutoCloseSellList;
                        deadline = now.AddSeconds(10);
                    }
                    return;
                }
                if (IsSnapshotTraversal)
                {
                    var listings = bridge.ReadExistingListings(out error);
                    if (error.Length != 0)
                    { Cancel($"Retainer snapshot stopped while reading {target.Name}'s listings: {error}"); return; }
                    if (listings.Any(item => item.Session.RetainerId != target.RetainerId || item.Session.ContentId != autoContentId))
                    { Cancel($"Retainer snapshot stopped because {target.Name}'s listing list changed while being read."); return; }
                    RefreshRetainerListingCache(target, active, listings);
                    autoRetainersCompleted++;
                    autoProcessedRetainers++;
                    autoProcessedUnits += listings.Count;
                    Status = $"Retainer snapshot · {target.Name}: saved {listings.Count} listing(s); {snapshotChangedItemIds.Count} changed item ID(s) detected so far.";
                    step = Step.AutoCloseSellList;
                    deadline = now.AddSeconds(10);
                    return;
                }
                if (!TryBeginExistingListingScan(active, out var total, out var excluded, out var protectedCount, out var unmarketable, out error))
                { Cancel($"Auto update stopped while reading {target.Name}'s listings: {error}"); return; }
                RunSummary?.Skip("Excluded or protected item", count: excluded);
                RunSummary?.Skip("Don't reprice", count: protectedCount);
                RunSummary?.Skip("Not marketable", count: unmarketable);
                autoSkipped += excluded + protectedCount + unmarketable;
                Status = $"Auto update · {target.Name}: {Rows.Count} eligible listing(s), {excluded} excluded, {protectedCount} protected from repricing, {unmarketable} not marketable.";
                if (total == 0 || Rows.Count == 0)
                {
                    autoRetainersCompleted++;
                    autoEmptyRetainers++;
                    step = Step.AutoCloseSellList;
                    deadline = now.AddSeconds(10);
                    return;
                }
                return;
            }
            case Step.VendorSweeping:
                if (sellingVendor is not { } vendorRun) { Cancel("Whitelist selling was lost."); return; }
                if (vendorRun.IsRunning) { Status = vendorRun.Status; return; }
                if (!vendorRun.LastRunSucceeded) { Cancel($"Whitelist selling stopped: {vendorRun.Status}"); return; }
                // One retainer is enough: carried inventory is shared.
                if (vendorRun.StacksSold > 0 && session is { } soldThrough)
                    vendorSalesAwaitingDeparture[soldThrough.RetainerId] = soldThrough;
                sellingVendor = null;
                step = Step.AutoCloseSellList;
                deadline = now.AddSeconds(10);
                return;
            case Step.AutoCloseSellList:
                if (TrySellWhitelistOnLastVisit()) return;
                if (session is null || session.RetainerId != autoRetainers[autoRetainerIndex].RetainerId ||
                    !bridge.TryCloseRetainerSellList(session, out error))
                { Cancel($"{TraversalOperation} stopped before leaving {autoRetainers[autoRetainerIndex].Name}'s selling list: {error}"); return; }
                autoRetainerDialogueClicks = 0;
                autoRetainerNextDialogueClick = now;
                step = Step.AutoWaitRetainerMenu;
                deadline = now.AddSeconds(10);
                Status = $"{TraversalOperation} · returning from {autoRetainers[autoRetainerIndex].Name}'s selling list...";
                return;
            case Step.AutoWaitRetainerMenu:
                if (bridge.IsRetainerDialogueVisible)
                {
                    var currentRetainer = autoRetainers[autoRetainerIndex];
                    if (autoRetainerDialogueClicks < 4 && now >= autoRetainerNextDialogueClick)
                    {
                        if (!bridge.TryAdvanceRetainerDialogue(currentRetainer, autoLastSelectedRetainerId, out error))
                        { Cancel($"{TraversalOperation} stopped while closing {currentRetainer.Name}'s dialogue: {error}"); return; }
                        autoRetainerDialogueClicks++;
                        autoRetainerNextDialogueClick = now.AddMilliseconds(250);
                        Status = $"{TraversalOperation} · closing {currentRetainer.Name}'s dialogue ({autoRetainerDialogueClicks}/4)...";
                    }
                    else if (autoRetainerDialogueClicks >= 4 && now > deadline)
                        Cancel($"{TraversalOperation} stopped because {currentRetainer.Name}'s departure dialogue did not close.");
                    return;
                }
                if (bridge.IsRetainerMenuVisible)
                {
                    if (!bridge.TryGetSelectedRetainerId(out var menuRetainerId) || menuRetainerId != autoRetainers[autoRetainerIndex].RetainerId)
                    { Cancel($"{TraversalOperation} stopped because the retainer menu did not belong to the retainer just processed."); return; }
                    if (!bridge.TrySelectRetainerMenuEntry(text => text.Trim().TrimEnd('.', '…').Equals("Quit", StringComparison.OrdinalIgnoreCase), out _, out error))
                    { Cancel($"{TraversalOperation} stopped at the retainer menu: {error}"); return; }
                    // Item processing may have finished long after the NPC sale. Restore
                    // departure ownership from the retainer visit, not the last item action.
                    if (vendorSalesAwaitingDeparture.TryGetValue(autoRetainers[autoRetainerIndex].RetainerId, out var vendorSession))
                        bridge.MarkApprovedVendorSale(vendorSession);
                    session = null;
                    autoRetainerDialogueClicks = 0;
                    autoRetainerNextDialogueClick = now;
                    buybackRecallSubmitted = false;
                    step = Step.AutoWaitPicker;
                    deadline = now.AddSeconds(10);
                    return;
                }
                if (bridge.IsRetainerPickerVisible)
                {
                    session = null;
                    autoRetainerDialogueClicks = 0;
                    autoRetainerNextDialogueClick = now;
                    buybackRecallSubmitted = false;
                    step = Step.AutoWaitPicker;
                    deadline = now.AddSeconds(10);
                    return;
                }
                if (now > deadline) Cancel($"{TraversalOperation} stopped because the retainer option menu did not appear after closing the sale list.");
                return;
            case Step.AutoWaitPicker:
                if (now <= deadline && bridge.HandleBuybackRecallPrompt(autoRetainers[autoRetainerIndex].RetainerId, ref buybackRecallSubmitted))
                {
                    Status = $"{TraversalOperation} · confirming departure after NPC sales: {bridge.BuybackRecallStatus}";
                    return;
                }
                if (bridge.IsRetainerDialogueVisible && !bridge.IsRetainerPickerVisible)
                {
                    var departing = autoRetainers[autoRetainerIndex];
                    if (now > deadline)
                    { Cancel($"{TraversalOperation} stopped because {departing.Name}'s farewell dialogue did not close."); return; }
                    if (autoRetainerDialogueClicks < 4 && now >= autoRetainerNextDialogueClick)
                    {
                        if (!bridge.TryAdvanceRetainerDialogue(departing, autoLastSelectedRetainerId, out error))
                        { Cancel($"{TraversalOperation} stopped while closing {departing.Name}'s farewell dialogue: {error}"); return; }
                        autoRetainerDialogueClicks++;
                        autoRetainerNextDialogueClick = now.AddMilliseconds(250);
                        Status = $"{TraversalOperation} · closing {departing.Name}'s farewell dialogue ({autoRetainerDialogueClicks}/4)...";
                    }
                    return;
                }
                if (bridge.IsRetainerPickerVisible && !bridge.IsRetainerMenuVisible)
                {
                    vendorSalesAwaitingDeparture.Remove(autoRetainers[autoRetainerIndex].RetainerId);
                    bridge.ClearApprovedVendorDeparture();
                    autoRetainerIndex++;
                    // The sweep ends after the first retainer it actually opened.
                    if (sweepVendor is not null) autoRetainerIndex = autoRetainers.Count;
                    if (autoRetainerIndex >= autoRetainers.Count) { FinishRetainerTraversal(); return; }
                    step = Step.AutoSelectRetainer;
                    return;
                }
                if (now > deadline) Cancel($"{TraversalOperation} stopped because the retainer picker did not appear after choosing Quit. {bridge.BuybackRecallStatus}");
                return;
            case Step.AutoSelectRetainer:
            {
                if (listingTraversal)
                {
                    // Carried inventory is shared by every retainer. Recheck it at the picker,
                    // before opening another retainer, rather than completing an empty traversal.
                    SnapshotInventory();
                    if (InventorySnapshotError is { } snapshotError)
                    { Cancel($"Listing traversal stopped while checking remaining inventory: {snapshotError}"); return; }
                    var remaining = InventoryCandidates.Count(item =>
                        !listingPriceRejections.Contains(item.ItemId, item.IsHq) &&
                        !listingPriceRejections.Declined(item.ItemId, item.IsHq) &&
                        (!largeStackPlans.TryGetValue((item.ItemId, item.IsHq), out var plan) || plan.Remaining > 0) &&
                        !ListingLimitReached(item.ItemId));
                    if (remaining == 0)
                    {
                        bridge.LogAutomationDiagnostic($"Listing pass finished at retainer picker: no eligible carried items remain; visited={autoRetainersCompleted}, nextRetainerIndex={autoRetainerIndex}, queuedRetainers={autoRetainers.Count}.");
                        FinishRetainerTraversal();
                        return;
                    }
                }
                var target = autoRetainers[autoRetainerIndex];
                if (!IsSnapshotTraversal && bridge.TryGetPickerMarketItemCount(target, out var marketItemCount))
                {
                    var skipFull = listingTraversal && marketItemCount == NativeMarketBridge.RetainerMarketSlotLimit;
                    var skipEmpty = !listingTraversal && sweepVendor is null && marketItemCount == 0;
                    if (skipFull || skipEmpty)
                    {
                        RunSummary?.Skip(skipFull ? "Retainer has 20 listings" : "Retainer has no listings", target.Name);
                        if (skipEmpty) autoEmptyRetainers++;
                        autoRetainersCompleted++;
                        autoRetainerIndex++;
                        var reason = skipFull ? "all 20 market slots are filled" : "no items for sale";
                        Status = $"{TraversalOperation} · skipped {target.Name}: {reason}.";
                        bridge.LogAutomationDiagnostic(Status);
                        if (autoRetainerIndex >= autoRetainers.Count) FinishRetainerTraversal();
                        return;
                    }
                }
                if (!bridge.TrySelectRetainerById(target, out var unavailable, out error))
                {
                    if (!unavailable) { Cancel($"{TraversalOperation} stopped before selecting {target.Name}: {error}"); return; }
                    RunSummary?.Skip("Retainer unavailable", target.Name);
                    autoUnavailableRetainers++;
                    autoRetainersCompleted++;
                    autoRetainerIndex++;
                    Status = $"{TraversalOperation} · skipped {target.Name}: retainer is not currently available.";
                    if (autoRetainerIndex >= autoRetainers.Count) FinishRetainerTraversal();
                    return;
                }
                autoRetainerDialogueClicks = 0;
                autoRetainerNextDialogueClick = DateTimeOffset.MinValue;
                step = Step.AutoWaitTargetMenu;
                deadline = now.AddSeconds(10);
                Status = $"{TraversalOperation} · opening {target.Name}...";
                return;
            }
            case Step.AutoWaitTargetMenu:
            {
                var expected = autoRetainers[autoRetainerIndex];
                if (bridge.TryGetSelectedRetainerId(out var selectedId) && selectedId != 0 && selectedId != expected.RetainerId &&
                    autoLastSelectedRetainerId != 0 &&
                    selectedId != autoLastSelectedRetainerId)
                { Cancel($"{TraversalOperation} stopped because the game selected a different retainer than the queued one."); return; }
                if (selectedId == expected.RetainerId && bridge.IsRetainerMenuVisible && !bridge.IsRetainerPickerVisible)
                {
                    autoLastSelectedRetainerId = expected.RetainerId;
                    step = Step.AutoSelectSellMenu;
                    return;
                }
                if (bridge.IsRetainerDialogueVisible && !bridge.IsRetainerPickerVisible)
                {
                    if (autoRetainerDialogueClicks < 4 && now >= autoRetainerNextDialogueClick)
                    {
                        if (!bridge.TryAdvanceRetainerDialogue(expected, autoLastSelectedRetainerId, out error))
                        { Cancel($"{TraversalOperation} stopped while advancing {expected.Name}'s retainer dialogue: {error}"); return; }
                        autoRetainerDialogueClicks++;
                        autoRetainerNextDialogueClick = now.AddMilliseconds(250);
                        Status = $"{TraversalOperation} · confirming {expected.Name}'s greeting ({autoRetainerDialogueClicks}/4)...";
                    }
                    else if (autoRetainerDialogueClicks >= 4 && now > deadline)
                        Cancel($"{TraversalOperation} stopped because {expected.Name}'s greeting did not advance to the retainer menu.");
                    return;
                }
                if (now > deadline) Cancel($"{TraversalOperation} stopped because {expected.Name}'s retainer menu did not appear.");
                return;
            }
            case Step.AutoSelectSellMenu:
            {
                var expected = autoRetainers[autoRetainerIndex];
                if (!bridge.TryGetSelectedRetainerId(out var selectedId) || selectedId != expected.RetainerId)
                { Cancel($"{TraversalOperation} stopped because the retainer changed before opening its listing menu."); return; }
                if (HistoryDue(expected.RetainerId))
                {
                    historyReadAt[expected.RetainerId] = now;
                    traversalHistory = new RetainerHistoryVisit(bridge, false, null);
                    step = Step.AutoReadHistory;
                    Status = $"{TraversalOperation} · reading {expected.Name}'s sale history...";
                    return;
                }
                if (!bridge.TrySelectRetainerMenuEntry(text =>
                        text.Contains("sell", StringComparison.OrdinalIgnoreCase) &&
                        text.Contains("retainer", StringComparison.OrdinalIgnoreCase) &&
                        text.Contains("market", StringComparison.OrdinalIgnoreCase), out _, out error))
                { Cancel($"{TraversalOperation} stopped at {expected.Name}'s option menu: {error}"); return; }
                step = Step.AutoWaitSellList;
                deadline = now.AddSeconds(12);
                return;
            }
            case Step.AutoReadHistory:
            {
                if (traversalHistory is null) { step = Step.AutoSelectSellMenu; return; }
                if (!traversalHistory.Tick(now)) return;
                var failure = traversalHistory.Failure;
                traversalHistory = null;
                if (failure is not null) { Cancel($"{TraversalOperation} stopped: {failure}"); return; }
                step = Step.AutoSelectSellMenu;
                return;
            }
            case Step.AutoWaitSellList:
            {
                var expected = autoRetainers[autoRetainerIndex];
                if (bridge.TryGetSession(out var opened, out _) && opened.RetainerId == expected.RetainerId && opened.ContentId == autoContentId)
                {
                    if (opened.WorldId != autoWorldId)
                    { Cancel($"{TraversalOperation} stopped because the active world changed while opening the next retainer."); return; }
                    session = opened;
                    step = Step.AutoStartRetainer;
                    return;
                }
                if (bridge.TryGetSelectedRetainerId(out var selected) && selected != expected.RetainerId && selected != autoLastSelectedRetainerId)
                { Cancel($"{TraversalOperation} stopped because the opened sale list belongs to an unexpected retainer."); return; }
                if (now > deadline) Cancel($"{TraversalOperation} stopped because {expected.Name}'s selling list did not open.");
                return;
            }
        }
    }

    public event Action? AutoUpdateCompleted;

    private void FinishAutoUpdate()
    {
        var wasListingTraversal = listingTraversal;
        HistoryReviewItem = null; HistoryReviewProposal = null; historyProceed = historySkip = null; approvedHistoryPrice = null;
        PriceIncreaseItem = null;
        increaseProceed = increaseSkip = null;
        approvedIncrease = null;
        listingTraversal = false;
        LastTraversalSucceeded = true;
        sweepVendor = lastVisitVendor = sellingVendor = null;
        Rows.Clear();
        Rows.AddRange(completedRetainerRows);
        completedRetainerRows.Clear();
        var message = $"Auto update complete: {autoRetainersCompleted} retainer(s), {autoUpdated} listing(s) repriced, " +
            $"{autoAlreadyPriced} already at target, {autoSkipped} left unchanged, {autoUnavailableRetainers} unavailable, {autoEmptyRetainers} with no eligible listings.";
        autoRetainers.Clear();
        autoRetainerIndex = 0;
        Finish(message);
        var startVentures = runVenturesAfterPriceUpdate;
        runVenturesAfterPriceUpdate = false;
        if (wasListingTraversal) Status = "New-item listing pass complete across available retainers.";
        if (startVentures) AutoUpdateCompleted?.Invoke();
    }

    private bool IsSnapshotTraversal => work == Work.SnapshotAllRetainers;
    private string TraversalOperation => IsSnapshotTraversal ? "Retainer snapshot" : "Auto update";

    // After every retainer was read, name chat-announced sales that still have no retainer: the owner is the one
    // retainer whose listing for that item, quality and quantity is gone but not yet paid out.
    private void ResolveUnknownSaleRetainers()
    {
        var changed = false;
        foreach (var unknown in config.SalesHistory.Where(sale => sale.FromGameMessage && sale.RetainerId == 0).ToList())
        {
            var owners = config.UniversalisRetainerListings.Values.Where(cache => cache.PendingSold.Any(item =>
                item.ItemId == unknown.ItemId && item.IsHq == unknown.IsHq && item.Quantity == unknown.Quantity)).ToList();
            if (owners.Count != 1 || config.SalesHistory.IndexOf(unknown) is not (var at and >= 0)) continue;
            var owner = owners[0];
            var listing = owner.PendingSold.First(item => item.ItemId == unknown.ItemId && item.IsHq == unknown.IsHq &&
                item.Quantity == unknown.Quantity);
            config.SalesHistory[at] = unknown with { RetainerId = owner.RetainerId, RetainerName = owner.RetainerName,
                WorldId = owner.WorldId, UnitPrice = listing.Price };
            changed = true;
        }
        if (changed) saveConfiguration();
    }

    private void FinishRetainerTraversal()
    {
        ResolveUnknownSaleRetainers();
        if (!IsSnapshotTraversal) { FinishAutoUpdate(); return; }

        var currentRetainerIds = autoRetainers.Select(retainer => retainer.RetainerId).ToHashSet();
        foreach (var removedRetainerId in config.UniversalisRetainerListings.Keys
                     .Where(retainerId => !currentRetainerIds.Contains(retainerId)).ToArray())
            config.UniversalisRetainerListings.Remove(removedRetainerId);

        var stillListed = GetCachedRetainerItemIds();
        config.UniversalisPendingItemIds = config.UniversalisPendingItemIds
            .Where(stillListed.Contains).Distinct().Order().ToList();
        foreach (var searchedItemId in config.UniversalisLastBoardSearchAt.Keys
                     .Where(itemId => !stillListed.Contains(itemId)).ToArray())
            config.UniversalisLastBoardSearchAt.Remove(searchedItemId);
        saveConfiguration();

        var changedItems = config.UniversalisPendingItemIds.Count;
        var retainerReads = autoRetainersCompleted - autoUnavailableRetainers;
        var message = $"Retainer snapshots refreshed: {retainerReads} retainer(s) read, " +
            $"{snapshotChangedItemIds.Count} distinct changed item ID(s) detected, {changedItems} queued for marketboard lookup" +
            (autoUnavailableRetainers > 0 ? $", {autoUnavailableRetainers} unavailable" : "") + ".";
        autoRetainers.Clear();
        autoRetainerIndex = 0;
        Finish(message);
        if (strifeListAfterSnapshot)
        {
            strifeListAfterSnapshot = false;
            ListNewItemsAllRetainers(skipStrifeSnapshot: true);
        }
    }

    private void TickManual(DateTimeOffset now)
    {
        if (manualTarget is null) { FinishManual("Item lookup stopped."); return; }
        if (bridge.GetHomeWorld()?.WorldId != manualTarget.World.WorldId)
        { FinishManual("Item lookup stopped because the home-world data changed. Search again."); return; }
        if (step == Step.Start)
        {
            deadline = now.AddSeconds(25);
            quoteTask = universalis.FetchAsync(manualTarget.World.WorldId, manualTarget.Item.ItemId,
                cancellation.Token, config.UniversalisCacheMinutes,
                config.PriceScopeFor(manualTarget.Item.ItemId) != 0 ? manualTarget.World.DataCenterName : null,
                config.PriceScopeFor(manualTarget.Item.ItemId) == 2);
            step = Step.Quote;
        }
        if (quoteTask is { IsCompleted: true } task)
        {
            quoteTask = null;
            try { ManualSnapshot = task.GetAwaiter().GetResult(); }
            catch (Exception ex)
            {
                FinishManual(ex is OperationCanceledException ? "Price lookup cancelled." : ex.Message);
                return;
            }
            if (ManualSnapshot is null) { FinishManual("Universalis returned no price data."); return; }
            var hasOwnRetainerIds = bridge.TryGetOwnRetainerIds(out var ownRetainerIds);
            ManualProposal = Calculate(ManualSnapshot, manualTarget.Item.ItemId, manualTarget.World.WorldId,
                manualTarget.IsHq, ownRetainerIds,
                config.PriceScopeFor(manualTarget.Item.ItemId) != 0 ? manualTarget.World.DataCenterName : null);
            if (!hasOwnRetainerIds)
                ManualQuoteWarning = "Your retainer IDs have not loaded, so this read-only quote may include your own listing. Open any retainer list before relying on the suggested price.";
            else if (!ManualProposal.CanApply && ManualProposal.Error?.Contains("did not include its retainer ID", StringComparison.OrdinalIgnoreCase) == true)
                ManualQuoteWarning = "One or more matching listings omit seller identity. Their prices are shown above, but they cannot be excluded safely when calculating a price target.";
            FinishManual(ManualProposal.CanApply ? "Price retrieved." : ManualProposal.Error!);
            return;
        }
        if (now > deadline)
        {
            cancellation.Cancel();
            FinishManual("Universalis did not respond in time. Try again later.");
        }
    }

    private void FinishManual(string message)
    {
        work = Work.Idle;
        manualTarget = null;
        ManualResultStatus = message;
        Status = message;
        ResetRequest();
    }

    private void TickSingle(DateTimeOffset now)
    {
        if (step == Step.Confirming)
        {
            TickSingleConfirmation(now);
            return;
        }
        if (workingItem is null || CurrentItem is null || !SameDialog(workingItem, CurrentItem))
        { Cancel("The selling item changed; the old price lookup was discarded."); return; }
        if (step == Step.Start)
        {
            if (!StartRequest(workingItem, now, out var error)) { Cancel(error); return; }
            step = Step.Quote;
        }
        if (!ReadRequest(workingItem, now, out var snapshot, out var failure)) return;
        if (snapshot is null)
        {
            work = Work.Idle;
            autoApply = false;
            Status = failure;
            return;
        }
        CurrentSnapshot = snapshot;
        CurrentProposal = Calculate(snapshot, workingItem);
        if (AwaitHistoryReview(workingItem, CurrentProposal,
            () => quoteTask = Task.FromResult(snapshot), () => Cancel("Skipped item at sale-history price review."))) return;
        if (autoApply && AwaitProfitReview(workingItem, CurrentProposal,
            () => quoteTask = Task.FromResult(snapshot), () => Cancel("Skipped low-profit new listing; no market sale submitted."))) return;
        if (workSource == PriceSource.Local && !bridge.TryCloseCompare(workingItem, out var closeError))
        { Cancel(closeError); return; }
        if (!CurrentProposal.CanApply)
        {
            work = Work.Idle;
            autoApply = false;
            Status = CurrentProposal.Error!;
            return;
        }
        if (!autoApply)
        {
            work = Work.Idle;
            Status = $"Suggested price: {CurrentProposal.SuggestedPrice:N0} gil each.";
            return;
        }

        // Automatic single listings must not undercut-list a normal-quality item above the cheapest high-quality copy unattended.
        if (!workingItem.IsHq && CurrentProposal.CheaperHqPrice is { } cheaperHq)
        {
            work = Work.Idle;
            autoApply = false;
            Status = $"Held {workingItem.Name}: normal quality would be priced above high quality ({CurrentProposal.SuggestedPrice:N0} gil here, {cheaperHq:N0} gil by the same rule on the cheapest HQ listing). Nothing was listed automatically; set the price yourself or use the batch price review.";
            return;
        }

        if (AwaitBelowVendor(workingItem, CurrentProposal.SuggestedPrice, () => deadline = DateTimeOffset.UtcNow.AddSeconds(12),
            () => Cancel("Skipped below-vendor new listing; no market sale submitted."))) return;

        listingSubmittedPrice = CurrentProposal.SuggestedPrice;
        if (config.Active(RuleList.DontMarket).Items.Contains(workingItem.ItemId))
        { Cancel("Item added to Don't market; no new listing confirmed."); return; }
        if (!bridge.TryConfirmNewListing(workingItem, listingSubmittedPrice, out var confirmError))
        { Cancel($"Automatic listing stopped before confirming {workingItem.Name}: {confirmError}"); return; }
        deadline = now.AddSeconds(12);
        step = Step.Confirming;
        Status = $"Submitted {workingItem.Name} at {listingSubmittedPrice:N0} gil each. Waiting for the retainer list to confirm it.";
    }

    private void TickSingleConfirmation(DateTimeOffset now)
    {
        if (workingItem is not { } submitted)
        { Cancel("Automatic listing stopped because its confirmation target was lost."); return; }

        var sellWindowOpen = bridge.IsSellWindowVisible;
        if (sellWindowOpen && bridge.TryReadSellItem(out var open, out _) && !SameDialog(submitted, open))
        {
            Cancel($"The sale window changed after submitting {submitted.Name}. Check the retainer list before trying again.");
            return;
        }

        var listed = bridge.ReadExistingListings(out var readError);
        if (readError.Length == 0 && !sellWindowOpen && listed.Any(row => !preListingSlots.Contains(row.Slot)
                && row.ItemId == submitted.ItemId && row.IsHq == submitted.IsHq
                && row.Quantity == submitted.Quantity && row.CurrentPrice == listingSubmittedPrice))
        {
            work = Work.Idle;
            workingItem = null;
            autoApply = false;
            preListingSlots.Clear();
            ResetRequest();
            Status = $"Listed {submitted.Name} at {listingSubmittedPrice:N0} gil each.";
            return;
        }

        if (now > deadline)
        {
            var detail = sellWindowOpen
                ? "The sale window is still open; the plugin did not submit a second confirmation. Check the dialog before continuing."
                : "The retainer list did not show the new listing. Check the retainer before trying again to avoid a duplicate.";
            Cancel($"Could not verify the listing for {submitted.Name}. {detail}");
        }
    }

    // Read before a new listing is placed: a sold stack relisted with the same item and quantity would otherwise look
    // like a reprice once the new listing is in the snapshot.
    private void CaptureSalesBaseline(IReadOnlyList<SellItem> listings)
    {
        if (!bridge.TryGetSession(out var active, out _)) return;
        if (listings.Any(item => item.Session.RetainerId != active.RetainerId || item.Session.ContentId != active.ContentId)) return;
        SavePricingListingSnapshot(active, listings);
    }

    private void SavePricingListingSnapshot(MarketSession active, IReadOnlyList<SellItem> listings)
    {
        if (!bridge.TryGetOwnRetainers(out var retainers)) return;
        var retainer = retainers.FirstOrDefault(candidate => candidate.RetainerId == active.RetainerId);
        if (retainer is not null) RefreshRetainerListingCache(retainer, active, listings);
    }

    private void TickScan(DateTimeOffset now)
    {
        if (index >= Rows.Count)
        {
            if (priceReviews.Any(entry => !entry.Decided))
            {
                WaitingForPriceReviews = true;
                Status = $"Review {priceReviews.Count(entry => !entry.Decided)} pending price decision(s) for this retainer.";
                return;
            }
            if (session is { } scanned && bridge.TryGetSession(out var active, out _) &&
                active.RetainerId == scanned.RetainerId && active.ContentId == scanned.ContentId &&
                active.WorldId == scanned.WorldId)
            {
                var listings = bridge.ReadExistingListings(out var snapshotError);
                if (snapshotError.Length == 0 && listings.All(item => item.Session.RetainerId == scanned.RetainerId &&
                    item.Session.ContentId == scanned.ContentId && item.Session.WorldId == scanned.WorldId))
                    SavePricingListingSnapshot(active, listings);
            }
            var updated = Rows.Count(row => row.Status == "Updated");
            var unchanged = Rows.Count(row => row.Status == "Already priced");
            var skipped = Rows.Count - updated - unchanged;
            foreach (var completedRow in Rows) RecordRowOutcome(completedRow);
            if (work == Work.AutoUpdateAllRetainers)
            {
                completedRetainerRows.AddRange(Rows);
                autoUpdated += updated;
                autoAlreadyPriced += unchanged;
                autoSkipped += skipped;
                autoRetainersCompleted++;
                autoProcessedRetainers++;
                autoProcessedUnits += Rows.Count;
                var name = autoRetainers[autoRetainerIndex].Name;
                Status = $"Auto update · {name} complete: {updated} repriced, {unchanged} already at target, {skipped} left unchanged.";
                step = Step.AutoCloseSellList;
                deadline = now.AddSeconds(10);
                return;
            }
            Finish($"Existing listing update complete: {updated} updated, {unchanged} already at target, {skipped} left unchanged because a safe price was unavailable.");
            return;
        }
        var row = Rows[index];
        if (step == Step.Start && !applyingPriceReviews && listingPriceRejections.Declined(row.Item.ItemId, row.Item.IsHq))
        {
            row.Status = "Skipped by you earlier in this run";
            AdvanceScanIndex(row);
            ResetRequest();
            return;
        }
        if (step == Step.Start)
        {
            if (!ItemProtection.TryGetExcludedItemIds(bridge, config, out var currentExcludedItemIds, out var currentSavedGearsetItemIds, out var protectionError))
            { Cancel(protectionError); return; }
            if (currentExcludedItemIds.Contains(row.Item.ItemId))
            {
                row.Status = ItemProtection.Reason(row.Item.ItemId, config, currentSavedGearsetItemIds);
                AdvanceScanIndex(row);
                ResetRequest();
                return;
            }
            ResetRequest();
            localRetry.Reset();
            pendingHistoryListings = null;
            if (TryKeepRepeatListing(row, now)) { AdvanceScanIndex(row); return; }
            if (!bridge.TryOpenExisting(row.Item, out var openError)) { ScanFailed(row, openError); return; }
            deadline = now.AddSeconds(8);
            step = Step.Opening;
            return;
        }
        if (step == Step.Opening)
        {
            if (!bridge.TryReadSellItem(out var opened, out _))
            { if (now > deadline) Cancel("Stopped because the next sell window did not open in time. Check the retainer UI before resuming."); return; }
            if (!SameListing(row.Item, opened)) { Cancel("The opened item differs from the item being checked."); return; }
            workingItem = opened;
            // A previous request can finish after its UI closes. Keep the same item open
            // and wait, rather than skipping it or issuing overlapping native searches.
            deadline = now.AddSeconds(25);
            step = Step.ExistingWaitingToCompare;
        }
        if (step == Step.ExistingWaitingToCompare)
        {
            if (workingItem is not { } waiting || !bridge.TryReadSellItem(out var current, out _) || !SameDialog(waiting, current))
            { Cancel("The listing changed while waiting to compare prices; no price was submitted."); return; }
            if (workSource == PriceSource.Local && bridge.IsLocalSearchBusy)
            {
                if (now > deadline) { ScanFailed(row, "The previous marketboard request did not finish in time."); return; }
                Status = $"Waiting for the previous marketboard response before checking {waiting.Name}...";
                return;
            }
            if (!localRetry.IsReady(now)) return;
            if (MarketRequestPaced(waiting, now)) return;
            if (!StartRequest(waiting, now, out var error)) { ScanFailed(row, error, RunPriceKey(waiting)); return; }
            Status = $"Checking {waiting.Name} using {(workSource == PriceSource.Local ? "live home-world marketboard listings" : "Universalis")}.";
            step = Step.Quote;
        }
        if (step == Step.Quote && workingItem is not null && ReadRequest(workingItem, now, out var snapshot, out var failure))
        {
            if (snapshot is null && workSource == PriceSource.Local &&
                localRetry.TrySchedule(bridge.LastLocalRequestError, now))
            {
                ForgetRejectedMarketRequest();
                if (!bridge.TryCloseCompare(workingItem, out var closeError))
                { Cancel($"Could not close the rejected comparison for {row.Item.Name}: {closeError}"); return; }
                row.Status = $"Market request rejected; retry {localRetry.Attempts}/{MarketComparisonRetry.MaxAttempts} after {localRetry.DelayMilliseconds} ms.";
                Status = $"{row.Item.Name}: {row.Status}";
                deadline = now.AddSeconds(10);
                step = Step.ExistingRetryClosingCompare;
            }
            else if (snapshot is null) ScanFailed(row, failure, RunPriceKey(workingItem));
            else ScanReceived(row, snapshot);
        }
        if (step == Step.ExistingRetryClosingCompare)
        {
            if (!RejectedComparisonClosed(now)) return;
            step = Step.ExistingWaitingToCompare;
            deadline = now.AddSeconds(25);
            return;
        }
        if (step == Step.ExistingClosingCompare)
        {
            if (bridge.IsComparisonVisible || bridge.IsLocalSearchBusy)
            {
                if (now > deadline) Cancel("The market comparison did not finish closing; no further prices were submitted.");
                return;
            }
            step = Step.Closing;
        }
        if (step == Step.ExistingClosingSell)
        {
            if (bridge.IsSellWindowVisible || bridge.IsComparisonVisible ||
                (workSource == PriceSource.Local && bridge.IsLocalSearchBusy))
            {
                if (now > deadline) Cancel("The previous listing window did not close; no further prices were submitted.");
                return;
            }
            AdvanceScanIndex(row);
            step = Step.Start;
            workingItem = null;
            ResetRequest();
            return;
        }
        if (step == Step.Closing)
        {
            if (workingItem is not null && workSource == PriceSource.Local &&
                (bridge.IsComparisonVisible || bridge.IsLocalSearchBusy))
            {
                if (!bridge.TryCloseCompare(workingItem, out var compareError))
                { Cancel($"Could not close the market comparison for {row.Item.Name}: {compareError}"); return; }
                step = Step.ExistingClosingCompare;
                deadline = now.AddSeconds(10);
                return;
            }
            if (workingItem is not null)
            {
                if (!ItemProtection.TryGetExcludedItemIds(bridge, config, out var currentExcludedItemIds, out var currentSavedGearsetItemIds, out var protectionError))
                { Cancel(protectionError); return; }
                if (currentExcludedItemIds.Contains(workingItem.ItemId))
                {
                    if (!bridge.TryClosePriceWindows(workingItem, out var excludedCloseError))
                    { Cancel($"Could not close the price window for {row.Item.Name}: {excludedCloseError}"); return; }
                    row.Status = ItemProtection.Reason(workingItem.ItemId, config, currentSavedGearsetItemIds);
                    step = Step.ExistingClosingSell;
                    deadline = now.AddSeconds(10);
                    return;
                }
            }
            if (workingItem is not null && withdrawRequests.Contains(WithdrawKey(workingItem.Session.RetainerId, workingItem.ItemId, workingItem.IsHq, workingItem.Quantity)))
            {
                if (workSource == PriceSource.Local && !bridge.TryCloseCompare(workingItem, out var withdrawCloseError))
                { Cancel($"Could not close the price comparison before withdrawing {row.Item.Name}: {withdrawCloseError}"); return; }
                StartQueuedWithdraw(workingItem);
                if (vendorListing is null) Cancel($"Withdrawal could not start: {Status}");
                return;
            }
            if (workingItem is not null && row.Review is not { Decided: false } && !row.ReviewSkipped
                && row.Proposal is { CanApply: true } proposal
                && (row.Review is { VendorInstead: true } || proposal.SuggestedPrice != workingItem.CurrentPrice))
            {
                if (workSource == PriceSource.Local && !bridge.TryCloseCompare(workingItem, out var closeError))
                { Cancel($"Could not close the price comparison before updating {row.Item.Name}: {closeError}"); return; }
                if (row.Review is { Selected: true, VendorInstead: true })
                {
                    BelowVendorItem = workingItem;
                    BelowVendorTarget = proposal.SuggestedPrice;
                    BelowVendorValue = bridge.VendorUnitPrice(workingItem.ItemId, workingItem.IsHq);
                    VendorReviewedListing();
                    if (vendorListing is null) Cancel($"Reviewed vendor operation could not start: {Status}");
                    return;
                }
                submittedPrice = proposal.SuggestedPrice;
                if (!bridge.TrySetExistingPrice(workingItem, submittedPrice, out var updateError))
                { Cancel($"Stopped while updating {row.Item.Name}: {updateError}"); return; }
                row.Status = "Submitted; verifying update";
                Status = $"Submitted {row.Item.Name} at {submittedPrice:N0} gil each. Verifying the retainer update.";
                deadline = now.AddSeconds(10);
                step = Step.Confirming;
                return;
            }
            if (workingItem is not null && !bridge.TryClosePriceWindows(workingItem, out var error))
            { Cancel($"Could not close the price window for {row.Item.Name}: {error}"); return; }
            if (row.Proposal is { CanApply: true } unchangedProposal && unchangedProposal.SuggestedPrice == row.Item.CurrentPrice)
                row.Status = "Already priced";
            step = Step.ExistingClosingSell;
            deadline = now.AddSeconds(10);
            return;
        }

        if (step == Step.Confirming)
        {
            var listed = bridge.ReadExistingListings(out var readError);
            var sellWindowOpen = bridge.TryReadSellItem(out _, out _);
            var current = readError.Length == 0 ? listed.FirstOrDefault(item => item.Slot == row.Item.Slot) : null;
            if (!sellWindowOpen && current is not null && SameListingIdentity(row.Item, current)
                && current.CurrentPrice == submittedPrice)
            {
                row.Item = current; // Retain the verified live price for later withdrawal/remapping.
                row.Status = "Updated";
                AdvanceScanIndex(row);
                step = Step.Start;
                workingItem = null;
                ResetRequest();
                nextTick = now;
                return;
            }
            if (now > deadline)
            {
                row.Status = "Submitted; confirmation not observed";
                Cancel("Stopped because the last existing-listing update could not be confirmed. Check the retainer before running this again.");
            }
        }
    }

    private SaleListRecovery? saleRecovery;

    private void RecoverSaleList(DateTimeOffset now, string reason)
    {
        if (session == null || bridge.IsSessionIdentityChanged(session))
        { Cancel("Stopped because the retainer session changed."); return; }
        if (saleRecovery == null)
        {
            saleRecovery = new(now);
            Status = $"Waiting up to three seconds for the sale list. {reason}";
            bridge.LogAutomationDiagnostic($"Sale list unavailable at candidate {index + 1}: {reason}");
        }
        if (!listingTraversal)
        {
            if (now >= saleRecovery.Started.AddSeconds(3)) Cancel($"Automatic listing stopped: {reason}");
            return;
        }
        if (autoRetainerIndex >= autoRetainers.Count || session.ContentId != autoContentId ||
            session.WorldId != autoWorldId || session.RetainerId != autoRetainers[autoRetainerIndex].RetainerId)
        { Cancel("Sale list recovery stopped because the queued retainer changed."); return; }
        var target = autoRetainers[autoRetainerIndex];
        var picker = bridge.IsRetainerPickerVisible;
        var menu = bridge.IsRetainerMenuVisible;
        var list = bridge.IsRetainerSellListVisible;
        var selected = bridge.TryGetSelectedRetainerId(out var id) && id == target.RetainerId;
        var verified = list && bridge.TryGetSession(out var current, out _) &&
            current.ContentId == autoContentId && current.WorldId == autoWorldId && current.RetainerId == target.RetainerId;
        var action = saleRecovery.Next(now, bridge.IsSellWindowVisible || bridge.IsComparisonVisible || bridge.IsLocalSearchBusy,
            picker, menu, bridge.IsRetainerDialogueVisible, list, selected, verified);
        if (action == SaleListRecovery.Decision.Wait) return;
        var error = string.Empty;
        if (action != SaleListRecovery.Decision.Greet)
            bridge.LogAutomationDiagnostic($"Sale list recovery {target.Name}: {action}, picker={picker}, menu={menu}, list={list}, selected={selected}, verified={verified}, reason={reason}");
        switch (action)
        {
            case SaleListRecovery.Decision.Close:
                if (!bridge.TryCloseRetainerSellList(session, out error)) break;
                Status = $"Reopening sale list for {target.Name}...";
                return;
            case SaleListRecovery.Decision.Select:
                if (!bridge.TrySelectRetainerById(target, out var unavailable, out error))
                {
                    if (unavailable) goto case SaleListRecovery.Decision.Skip;
                    break;
                }
                autoRetainerDialogueClicks = 0;
                autoRetainerNextDialogueClick = now;
                Status = $"Returning to {target.Name}...";
                return;
            case SaleListRecovery.Decision.Greet:
                if (autoRetainerDialogueClicks >= 4 || now < autoRetainerNextDialogueClick) return;
                if (!bridge.TryAdvanceRetainerDialogue(target, autoLastSelectedRetainerId, out error)) break;
                autoRetainerDialogueClicks++;
                autoRetainerNextDialogueClick = now.AddMilliseconds(250);
                return;
            case SaleListRecovery.Decision.Reopen:
                if (!bridge.TrySelectRetainerMenuEntry(text =>
                    text.Contains("sell", StringComparison.OrdinalIgnoreCase) &&
                    text.Contains("retainer", StringComparison.OrdinalIgnoreCase) &&
                    text.Contains("market", StringComparison.OrdinalIgnoreCase), out _, out error)) break;
                Status = $"Waiting for the sale list for {target.Name} to reopen...";
                return;
            case SaleListRecovery.Decision.Stop:
                Cancel($"Cannot safely leave {target.Name}. {reason}");
                return;
            case SaleListRecovery.Decision.Skip:
                break;
        }
        if (!picker && !(menu && selected) && !verified)
        { Cancel($"Could not verify a safe exit for {target.Name}. {error}"); return; }
        bridge.LogAutomationDiagnostic($"Skipping {target.Name} after sale list recovery: {reason} {error}");
        RunSummary?.Skip("Sale list recovery failed", target.Name);
        ResetPriceReviews();
        saleRecovery = null;
        FinishBatchListing($"Skipping {target.Name}. {reason}");
        if (!list)
        {
            autoRetainerDialogueClicks = 0;
            autoRetainerNextDialogueClick = now;
            step = Step.AutoWaitRetainerMenu;
        }
    }

    private void TickBatchListing(DateTimeOffset now)
    {
        if (step == Step.Start)
        {
            // Items the player already declined in this run are not offered again on the next retainer.
            while (!applyingPriceReviews && index < batchCandidates.Count && listingPriceRejections.Declined(batchCandidates[index].ItemId, batchCandidates[index].IsHq))
            {
                RunSummary?.Skip("Skipped by you earlier in this run", batchCandidates[index].Name);
                listingSkipped++;
                index++;
            }
            // Skip all remembered item/quality copies before opening any listing UI.
            while (index < batchCandidates.Count && listingPriceRejections.Contains(batchCandidates[index].ItemId, batchCandidates[index].IsHq))
            {
                RunSummary?.Skip("Earlier price check rejected this item and quality", batchCandidates[index].Name);
                listingSkipped++;
                index++;
            }

            if (index >= batchCandidates.Count)
            {
                if (priceReviews.Any(entry => !entry.Decided))
                {
                    var currentListings = bridge.ReadExistingListings(out var reviewListingError);
                    if (reviewListingError.Length != 0) { Cancel(reviewListingError); return; }
                    if (currentListings.Count >= NativeMarketBridge.RetainerMarketSlotLimit)
                    {
                        RunSummary?.Skip("Retainer has 20 listings", session?.RetainerId.ToString());
                        FinishBatchListing($"Retainer market slots are full. {listingSucceeded} listed, {listingSkipped} skipped.");
                        return;
                    }
                    WaitingForPriceReviews = true;
                    Status = $"Review {priceReviews.Count(entry => !entry.Decided)} pending new-listing prices for this retainer.";
                    return;
                }
                FinishBatchListing($"Automatic listing complete: {listingSucceeded} listed, {listingSkipped} skipped.");
                return;
            }

            var candidate = batchCandidates[index];
            var candidateReview = priceReviews.FirstOrDefault(entry => entry.Item.ItemId == candidate.ItemId && entry.Item.IsHq == candidate.IsHq);
            if (!applyingPriceReviews && candidateReview is not null)
            { index++; return; }
            if (!applyingPriceReviews && session is not null && heldReviews.Find(candidate.ItemId, candidate.IsHq) is { } earlier)
            {
                AddPriceReview(earlier.Item with { Session = session, Quantity = candidate.Quantity, InventoryType = candidate.InventoryType,
                    Slot = candidate.Slot }, earlier.Proposal, earlier.Reason, candidate);
                bridge.LogAutomationDiagnostic($"Held item={candidate.ItemId}, HQ={candidate.IsHq} queued for review from an earlier retainer without another price check.");
                index++;
                return;
            }
            var listedBefore = bridge.ReadExistingListings(out var listingError);
            if (listingError.Length != 0 || saleRecovery != null && (bridge.IsLocalSearchBusy || !bridge.IsRetainerSellListVisible ||
                bridge.IsSellWindowVisible || bridge.IsComparisonVisible || bridge.IsRetainerPickerVisible ||
                bridge.IsRetainerMenuVisible || bridge.IsRetainerDialogueVisible))
            {
                RecoverSaleList(now, listingError.Length == 0 ? "Waiting for a clear sale list." : listingError);
                return;
            }
            if (saleRecovery != null)
            {
                if (session == null || !bridge.TryGetSession(out var verified, out _) ||
                    verified.ContentId != session.ContentId || verified.WorldId != session.WorldId ||
                    verified.RetainerId != session.RetainerId)
                { Cancel("Sale list recovery stopped because the retainer session changed."); return; }
                bridge.LogAutomationDiagnostic($"Recovered sale list at candidate {index + 1}, reopened={saleRecovery.Reopened}");
                saleRecovery = null;
            }
            CaptureSalesBaseline(listedBefore);
            if (listedBefore.Count >= NativeMarketBridge.RetainerMarketSlotLimit)
            {
                // The sale list can briefly disagree with the inventory (held items, a window still closing), so confirm before stopping.
                var occupied = bridge.CountOccupiedMarketSlots(out var slotDetail);
                bridge.LogAutomationDiagnostic($"Full-slot check retainer={session?.RetainerId} saleList={listedBefore.Count} inventorySlots={occupied} retry={fullSlotRetries} slots=[{slotDetail}] listed={listingSucceeded}");
                if (occupied < NativeMarketBridge.RetainerMarketSlotLimit && fullSlotRetries < 5)
                {
                    fullSlotRetries++;
                    return;
                }
                fullSlotRetries = 0;
                RunSummary?.Skip("Retainer has 20 listings", session?.RetainerId.ToString());
                FinishBatchListing($"Stopped because the retainer has all 20 listing slots filled. {listingSucceeded} listed, {listingSkipped} skipped.");
                return;
            }

            if (!ItemProtection.TryGetExcludedItemIds(bridge, config, out var currentExcludedItemIds, out var currentSavedGearsetItemIds, out var protectionError))
            { Cancel(protectionError); return; }
            currentExcludedItemIds.UnionWith(config.Active(RuleList.DontMarket).Items);
            if (!marketableItemIds.Contains(candidate.ItemId) || currentExcludedItemIds.Contains(candidate.ItemId))
            {
                var reason = config.Active(RuleList.DontMarket).Items.Contains(candidate.ItemId) ? "Skipped because this item is on Don't market."
                    : currentExcludedItemIds.Contains(candidate.ItemId)
                    ? ItemProtection.Reason(candidate.ItemId, config, currentSavedGearsetItemIds)
                    : "The item is not marketable.";
                SkipBatchItem($"Skipped {candidate.Name}: {reason}");
                return;
            }

            // Listing one stack can leave inventory slots compacted or otherwise shifted by the game.
            // Resolve the next planned item against current inventory before opening it, while still
            // validating the exact item/quality/quantity again in the sale window below.
            var currentInventory = bridge.ReadCarriedInventory(marketableItemIds, currentExcludedItemIds,
                out _, out _, out var inventoryRefreshError, includeCrystals: config.ListCrystals,
                retainerPartsOnly: NativeMarketBridge.IsRetainerStorage(candidate.InventoryType));
            if (inventoryRefreshError.Length != 0)
            { Cancel($"Automatic listing stopped because carried inventory could not be refreshed: {inventoryRefreshError}"); return; }
            var currentCandidate = currentInventory.FirstOrDefault(item =>
                item.ItemId == candidate.ItemId && item.IsHq == candidate.IsHq);
            if (currentCandidate is null)
            { SkipBatchItem($"Skipped {candidate.Name}: no matching stack remains in carried inventory."); return; }
            candidate = currentCandidate;
            batchCandidates[index] = candidate;

            var maxTotal = batchSellingOnly ? config.Active(RuleList.Batch).Maximums.GetValueOrDefault(candidate.ItemId) : 0;
            var alreadySold = batchSoldQuantitiesByItemId.GetValueOrDefault(candidate.ItemId);
            if (maxTotal > 0 && alreadySold >= maxTotal)
            {
                if (batchMaximumReachedItemIds.Add(candidate.ItemId))
                    Status = $"Reached the {maxTotal:N0}-item total for {candidate.Name}; leaving remaining inventory untouched.";
                RunSummary?.Skip("Configured batch quantity reached", candidate.Name);
                index++;
                return;
            }

            // Per-item listing cap (Price lookup): total units listed across all retainers, counting what is already up.
            var listingCap = config.ListingCapFor(candidate.ItemId);
            var capRemaining = uint.MaxValue;
            if (listingCap > 0)
            {
                var listedTotal = (uint)Math.Max(0, StrifeListedCount(candidate.ItemId, session?.RetainerId ?? 0, listedBefore));
                if (listedTotal >= listingCap)
                {
                    if (listingCapReachedItemIds.Add(candidate.ItemId))
                        Status = $"Reached the listing cap of {listingCap:N0} for {candidate.Name} ({listedTotal:N0} already listed); leaving the rest unlisted.";
                    RunSummary?.Skip("Item listing cap reached", candidate.Name);
                    index++;
                    return;
                }
                capRemaining = listingCap - listedTotal;
            }

            // Strife: at most StrifeStockWarningCount of a submarine part across your own retainers, without asking.
            if (config.StrifeMatchPricing && bridge.IsSubmarinePartItem(candidate.ItemId))
            {
                var strifeCount = StrifeListedCount(candidate.ItemId, session?.RetainerId ?? 0, listedBefore);
                if (strifeCount >= StrifeStockWarningCount)
                {
                    RunSummary?.Skip($"Strife maximum of {StrifeStockWarningCount} reached", candidate.Name);
                    index++;
                    Status = $"Skipped {candidate.Name}: {strifeCount} already listed on your retainers (maximum {StrifeStockWarningCount}).";
                    return;
                }
                capRemaining = Math.Min(capRemaining, (uint)(StrifeStockWarningCount - strifeCount));
            }
            if (!batchSellingOnly && !largeStackPlans.ContainsKey((candidate.ItemId, candidate.IsHq)) &&
                config.AskBeforeSplittingLargeStacks && candidate.Quantity > 50)
            {
                LargeStackReviewItem = candidate;
                Status = $"Review {candidate.Name} x {candidate.Quantity}: split into smaller listings or keep the stack.";
                return;
            }
            if (!batchSellingOnly && largeStackPlans.TryGetValue((candidate.ItemId, candidate.IsHq), out var approvedPlan) && approvedPlan.Remaining == 0)
            { RunSummary?.Skip("Approved quantity reached", candidate.Name); index++; Status = $"Approved quantity reached for {candidate.Name}; remaining inventory is unchanged."; return; }
            listingCandidate = candidate;
            localRetry.Reset();
            var perListing = config.Active(RuleList.Batch).Amounts.TryGetValue(candidate.ItemId, out var batchSize)
                ? Math.Min(batchSize, candidate.Quantity)
                : candidate.Quantity;
            var remainingTotal = maxTotal > 0 ? maxTotal - alreadySold : candidate.Quantity;
            requestedListingQuantity = !batchSellingOnly && largeStackPlans.TryGetValue((candidate.ItemId, candidate.IsHq), out var stackPlan)
                ? stackPlan.Next(candidate.Quantity) : !batchSellingOnly && !config.AskBeforeSplittingLargeStacks
                    ? candidate.Quantity : Math.Min(Math.Min(perListing, remainingTotal), 99);
            requestedListingQuantity = Math.Min(requestedListingQuantity, capRemaining);
            preListingSlots = listedBefore.Select(row => row.Slot).ToHashSet();
            if (!bridge.TryOpenInventoryItem(candidate, out var openError, config.DebugListingSelector))
            { Cancel($"Automatic listing stopped before opening {candidate.Name}: {openError}"); return; }
            listingOpenRetryAt = now.AddMilliseconds(listingTraversal ? 950 : 3_000);
            listingOpenRetried = false;
            Status = $"Opening {candidate.Name} (item {candidate.ItemId}, inventory {candidate.InventoryType}, slot {candidate.Slot}) for market listing...";
            workingItem = null;
            deadline = now.AddSeconds(8);
            step = Step.Opening;
            return;
        }

        if (step == Step.Opening)
        {
            if (!bridge.TryReadSellItem(out var opened, out _))
            {
                if (!listingOpenRetried && now >= listingOpenRetryAt && !bridge.IsSellWindowVisible && !bridge.IsComparisonVisible
                    && listingCandidate is { } retryItem)
                {
                    // No price has been submitted in Opening. Retry only while the original sale-list
                    // slots are unchanged, and let the bridge revalidate the exact inventory stack/session.
                    var retryListings = bridge.ReadExistingListings(out var retryReadError);
                    if (retryReadError.Length == 0 && preListingSlots.SetEquals(retryListings.Select(row => row.Slot)))
                    {
                        listingOpenRetried = true;
                        if (!bridge.TryOpenInventoryItem(retryItem, out var retryError, config.DebugListingSelector))
                        { Cancel($"Automatic listing stopped retrying {retryItem.Name}: {retryError}"); return; }
                        Status = $"Retrying the sale window for {retryItem.Name} after waiting for the previous item to settle...";
                    }
                }
                if (now > deadline)
                {
                    var pending = listingCandidate is { } item
                        ? $" for {item.Name} (item {item.ItemId}, inventory {item.InventoryType}, slot {item.Slot})" : "";
                    Cancel($"Automatic listing stopped because the sale window{pending} did not open in time. No price was submitted; check the game error and retainer UI before retrying.");
                }
                return;
            }
            // The game pre-fills its sale dialog at the per-listing cap for stacks larger than 99.
            // Compare against that expected dialog quantity while retaining the full snapshot stack
            // quantity for the remaining-inventory calculation after the listing is confirmed.
            if (listingCandidate is not { } expected || opened.IsExisting || opened.ItemId != expected.ItemId ||
                opened.IsHq != expected.IsHq ||
                (NativeMarketBridge.IsCrystalContainer(expected.InventoryType)
                    // The crystal dialog's prefilled quantity cap is not confirmed; accept any quantity within the stack.
                    ? opened.Quantity == 0 || opened.Quantity > expected.Quantity
                    : opened.Quantity != Math.Min(expected.Quantity, 99)) ||
                opened.InventoryType != expected.InventoryType || opened.Slot != expected.Slot)
            { Cancel("Automatic listing stopped because the opened item differs from the inventory snapshot. No price was submitted."); return; }

            if (requestedListingQuantity < opened.Quantity &&
                !bridge.TrySetNewListingQuantity(opened, requestedListingQuantity, out opened, out var quantityError))
            { Cancel($"Automatic listing stopped before pricing {opened.Name}: {quantityError}"); return; }

            if (AwaitMateriaDecision(opened, () => deadline = DateTimeOffset.UtcNow.AddSeconds(8), () => { listingPriceRejections.Decline(opened.ItemId, opened.IsHq); SkipBatchItem($"Skipped {opened.Name}: materia warning declined."); })) return;
            workingItem = opened;
            if (MarketRequestPaced(opened, now))
            {
                // Wait in WaitingToCompare so the quantity and materia steps above are not repeated.
                deadline = now.AddSeconds(20);
                step = Step.WaitingToCompare;
                return;
            }
            if (!StartRequest(opened, now, out var requestError))
            {
                if (requestError.Contains("previous marketboard search is still finishing", StringComparison.OrdinalIgnoreCase))
                {
                    deadline = now.AddSeconds(20);
                    step = Step.WaitingToCompare;
                    Status = $"Waiting for the previous marketboard response before checking {opened.Name}...";
                    return;
                }
                SkipBatchItem($"Skipped {opened.Name}: {requestError}", RunPriceKey(opened));
                return;
            }
            step = Step.Quote;
            Status = $"Checking the {(workSource == PriceSource.Local ? "live marketboard" : "Universalis")} price for {opened.Name}{(opened.IsHq ? " (HQ)" : " (NQ)")}...";
            return;
        }

        if (step == Step.ListingRetryClosingCompare)
        {
            if (!RejectedComparisonClosed(now)) return;
            if (!localRetry.IsReady(now)) return;
            step = Step.WaitingToCompare;
            deadline = now.AddSeconds(20);
            return;
        }

        if (step == Step.WaitingToCompare)
        {
            if (workingItem is not { } waitingItem || listingCandidate is null)
            { Cancel("Automatic listing stopped because the item waiting for a price check was lost."); return; }
            if (!bridge.TryReadSellItem(out var current, out _) || !SameDialog(waitingItem, current))
            { Cancel("Automatic listing stopped because the item sale window changed while the marketboard response was finishing."); return; }
            if (bridge.IsComparisonVisible)
            { Cancel("Automatic listing paused because a market comparison is still open. Close it before starting the batch again."); return; }
            if (bridge.IsLocalSearchBusy)
            {
                if (now > deadline) Cancel("Automatic listing stopped because the previous marketboard response did not finish. Close any market comparison and retry.");
                return;
            }
            if (MarketRequestPaced(current, now)) return;
            if (!StartRequest(current, now, out var retryError))
            {
                if (retryError.Contains("previous marketboard search is still finishing", StringComparison.OrdinalIgnoreCase))
                {
                    if (now > deadline) Cancel("Automatic listing stopped because the previous marketboard response did not finish. Close any market comparison and retry.");
                    return;
                }
                SkipBatchItem($"Skipped {current.Name}: {retryError}", RunPriceKey(current));
                return;
            }
            step = Step.Quote;
            return;
        }

        if (step == Step.Quote)
        {
            if (workingItem is not { } current || listingCandidate is null)
            { Cancel("Automatic listing stopped because the active item was lost."); return; }
            if (!ReadRequest(current, now, out var snapshot, out var requestError))
            {
                Status = $"Waiting for the {(workSource == PriceSource.Local ? "live marketboard" : "Universalis")} price for {current.Name}{(current.IsHq ? " (HQ)" : " (NQ)")}...";
                return;
            }
            if (snapshot is null && workSource == PriceSource.Local &&
                localRetry.TrySchedule(bridge.LastLocalRequestError, now))
            {
                ForgetRejectedMarketRequest();
                if (bridge.IsComparisonVisible && !bridge.TryCloseCompare(current, out var rejectedError))
                { Cancel($"Automatic listing stopped while closing the rejected comparison for {current.Name}: {rejectedError}"); return; }
                Status = $"{current.Name}: market request rejected; retry {localRetry.Attempts}/{MarketComparisonRetry.MaxAttempts} after {localRetry.DelayMilliseconds} ms.";
                deadline = now.AddSeconds(10);
                step = Step.ListingRetryClosingCompare;
                return;
            }
            if (snapshot is null)
            { SkipBatchItem($"Skipped {current.Name}: {requestError}", RunPriceKey(current)); return; }

            RunSummary?.ResolveLookup(RunPriceKey(current));
            var proposal = Calculate(snapshot, current);
            var review = applyingPriceReviews ? priceReviews.FirstOrDefault(entry => entry.Selected &&
                entry.Item.ItemId == current.ItemId && entry.Item.IsHq == current.IsHq) : null;
            if (review is not null)
            {
                if (!review.VendorInstead && (review.Price < Math.Max(1, config.MinimumPrice) || review.Price > PriceCalculator.MaximumPrice))
                { SkipBatchItem($"Skipped {current.Name}: reviewed price is outside current limits."); return; }
                proposal = new PriceProposal(0, (uint)Math.Clamp(review.Price, 1, (int)PriceCalculator.MaximumPrice), 0, null);
                if (review.VendorInstead)
                {
                    BelowVendorItem = current; BelowVendorTarget = proposal.SuggestedPrice;
                    BelowVendorValue = bridge.VendorUnitPrice(current.ItemId, current.IsHq);
                    VendorReviewedListing();
                    if (vendorListing is null) Cancel($"Reviewed vendor operation could not start: {Status}");
                    return;
                }
            }
            else if (TryUseChosenPartPrice(current, proposal, out var chosenPrice)) proposal = chosenPrice;
            else
            {
                var reason = PriceReviewReason(current, proposal);
                if (reason.Length > 0)
                {
                    AddPriceReview(current, proposal, reason, listingCandidate);
                    deferringListingReview = true;
                    SkipBatchItem($"Held {current.Name} for price review.");
                    return;
                }
            }
            if (!proposal.CanApply)
            {
                listingPriceRejections.Record(current.ItemId, current.IsHq, proposal);
                SkipBatchItem($"Skipped {current.Name}: {proposal.Error}"); return;
            }
            if (workSource == PriceSource.Local && !bridge.TryCloseCompare(current, out var closeError))
            { Cancel($"Automatic listing stopped before confirming {current.Name}: {closeError}"); return; }

            listingSubmittedPrice = proposal.SuggestedPrice;
            deadline = now.AddSeconds(8);
            step = Step.ClosingListingCompare;
            Status = workSource == PriceSource.Local
                ? $"Got a price for {current.Name}. Closing the comparison before confirming the sale."
                : $"Got a Universalis price for {current.Name}. Confirming the sale.";
            return;
        }

        if (step == Step.ClosingListingCompare)
        {
            if (workSource == PriceSource.Local && (bridge.IsComparisonVisible || bridge.IsLocalSearchBusy))
            {
                if (now > deadline) Cancel("Automatic listing stopped because the market comparison did not close safely. No sale was confirmed.");
                return;
            }
            if (workingItem is not { } current || !bridge.TryReadSellItem(out var open, out _) || !SameDialog(current, open))
            { Cancel("Automatic listing stopped because the sale window changed before confirmation. No sale was submitted."); return; }
            if (config.Active(RuleList.DontMarket).Items.Contains(open.ItemId))
            { SkipBatchItem($"Skipped {open.Name}: added to Don't market."); return; }
            if (!bridge.TryConfirmNewListing(open, listingSubmittedPrice, out var confirmError))
            { Cancel($"Automatic listing stopped before confirming {open.Name}: {confirmError}"); return; }
            Status = $"Submitted {open.Name} at {listingSubmittedPrice:N0} gil each. Waiting for the retainer list to confirm it.";
            deadline = now.AddSeconds(12);
            step = Step.Confirming;
            return;
        }

        if (step == Step.ClosingSkippedCompare)
        {
            if (bridge.IsComparisonVisible || (workSource == PriceSource.Local && bridge.IsLocalSearchBusy))
            {
                if (now > deadline) Cancel("Automatic listing stopped because the skipped item's market comparison did not close. Close it manually before retrying.");
                return;
            }
            if (workingItem is { } skipped && bridge.IsSellWindowVisible)
            {
                if (!bridge.TryClosePriceWindows(skipped, out var closeError))
                { Cancel($"Automatic listing stopped while closing the skipped item: {closeError}"); return; }
                step = Step.ClosingSkippedSell;
                deadline = now.AddSeconds(8);
                return;
            }
            CompleteSkippedBatchItem();
            return;
        }

        if (step == Step.ClosingSkippedSell)
        {
            if (bridge.IsSellWindowVisible)
            {
                if (now > deadline) Cancel("Automatic listing stopped because the skipped item's sale window did not close. Close it manually before retrying.");
                return;
            }
            CompleteSkippedBatchItem();
            return;
        }

        if (step == Step.Confirming)
        {
            if (listingCandidate is not { } expected || workingItem is not { } submitted)
            { Cancel("Automatic listing stopped because its confirmation target was lost."); return; }
            var listed = bridge.ReadExistingListings(out var readError);
            var sellWindowOpen = bridge.TryReadSellItem(out _, out _);
            if (readError.Length == 0 && !sellWindowOpen && listed.Any(row => !preListingSlots.Contains(row.Slot)
                    && row.ItemId == expected.ItemId && row.IsHq == expected.IsHq
                    && row.Quantity == submitted.Quantity && row.CurrentPrice == listingSubmittedPrice))
            {
                if (bridge.TryGetOwnRetainers(out var ownRetainers))
                {
                    var owner = ownRetainers.FirstOrDefault(retainer => retainer.RetainerId == submitted.Session.RetainerId);
                    if (owner is not null) RefreshRetainerListingCache(owner, submitted.Session, listed);
                }
                var remaining = expected.Quantity - submitted.Quantity;
                if (remaining > 0)
                {
                    if (!ItemProtection.TryGetExcludedItemIds(bridge, config, out var currentExcludedItemIds, out _, out var protectionError))
                    { Cancel($"The listing was confirmed, but {protectionError}"); return; }
                    currentExcludedItemIds.UnionWith(config.Active(RuleList.DontMarket).Items);
                    var currentInventory = bridge.ReadCarriedInventory(marketableItemIds, currentExcludedItemIds,
                        out _, out _, out var inventoryError, includeCrystals: config.ListCrystals,
                        retainerPartsOnly: NativeMarketBridge.IsRetainerStorage(expected.InventoryType));
                    var remainingStack = inventoryError.Length == 0
                        ? currentInventory.FirstOrDefault(item => item.ItemId == expected.ItemId && item.IsHq == expected.IsHq)
                        : null;
                    if (remainingStack is null)
                    {
                        if (now > deadline)
                        { Cancel($"The listing was confirmed, but the remaining {submitted.Name} quantity could not be verified. Check the retainer and inventory before restarting."); return; }
                        Status = $"{submitted.Name} was listed. Waiting for its remaining inventory stack to update before splitting it again...";
                        return;
                    }
                    RecordListedQuantity(expected, submitted.Quantity);
                    batchCandidates[index] = remainingStack;
                    listingSucceeded++;
                    if (RunSummary is { } splitListingSummary)
                    {
                        splitListingSummary.Listed++;
                        splitListingSummary.AddItem("Listed", expected.Name, expected.IsHq, submitted.Quantity, null, listingSubmittedPrice);
                    }
                    listingCandidate = null;
                    workingItem = null;
                    step = Step.Start;
                    ResetRequest();
                    nextTick = now.AddMilliseconds(250);
                    Status = $"Listed {submitted.Name} × {submitted.Quantity:N0}. Continuing with the {remainingStack.Quantity:N0} item(s) remaining in carried inventory.";
                    return;
                }

                RecordListedQuantity(expected, submitted.Quantity);
                listingSucceeded++;
                if (RunSummary is { } listingSummary)
                {
                    listingSummary.Listed++;
                    listingSummary.AddItem("Listed", expected.Name, expected.IsHq, submitted.Quantity, null, listingSubmittedPrice);
                }
                index++;
                listingCandidate = null;
                workingItem = null;
                step = Step.Start;
                // The sale window is closed and the new listing is verified. Automation
                // can continue on its next poll and resolve the next stack against live inventory.
                if (!listingTraversal) nextTick = now.AddMilliseconds(250);
                Status = $"Listed {submitted.Name} at {listingSubmittedPrice:N0} gil each. Continuing with the next eligible item.";
                return;
            }
            if (now > deadline)
            {
                Cancel("Stopped because the new listing was not confirmed in the retainer list. Check the game before retrying to avoid duplicate listings.");
                return;
            }
        }
    }

    private void SkipBatchItem(string message, PriceCacheKey? failedLookup = null)
    {
        pendingSkipMessage = message;
        pendingSkipLookup = failedLookup;
        ResetRequest();
        if (workingItem is { } openItem && bridge.IsSellWindowVisible)
        {
            if (bridge.IsComparisonVisible && !bridge.TryCloseCompare(openItem, out var closeError))
            { Cancel($"Automatic listing stopped while closing the skipped item's comparison: {closeError}"); return; }
            deadline = DateTimeOffset.UtcNow.AddSeconds(8);
            step = Step.ClosingSkippedCompare;
            Status = $"{message} Closing its price windows before continuing.";
            return;
        }
        CompleteSkippedBatchItem();
    }

    private void CompleteSkippedBatchItem()
    {
        var message = pendingSkipMessage ?? "Skipped item; continuing.";
        if (!deferringListingReview)
        {
            var prefix = $"Skipped {listingCandidate?.Name}: ";
            var reason = message.StartsWith(prefix, StringComparison.Ordinal) ? message[prefix.Length..] : message;
            if (pendingSkipLookup is { } key && listingCandidate is { } candidate)
                RunSummary?.SkipLookup(key, reason, candidate.Name);
            else RunSummary?.Skip(reason, listingCandidate?.Name);
            listingSkipped++;
        }
        deferringListingReview = false;
        index++;
        listingCandidate = null;
        workingItem = null;
        pendingSkipMessage = null;
        pendingSkipLookup = null;
        step = Step.Start;
        ResetRequest();
        Status = message;
    }

    private void FinishBatchListing(string message)
    {
        var continueTraversal = listingTraversal;
        if (!continueTraversal && !automationPriceSession) runPrices.Clear();
        work = Work.Idle;
        batchSellingOnly = false;
        workingItem = null;
        listingCandidate = null;
        batchCandidates.Clear();
        batchSoldQuantitiesByItemId.Clear();
        batchMaximumReachedItemIds.Clear();
        listingCapReachedItemIds.Clear();
        Status = message;
        ResetRequest();
        if (continueTraversal)
        {
            // This retainer's new listings are finished; previously only skipped retainers were counted, so the
            // ETA stayed on "calculating" for the whole new-listing pass and the final tally was short.
            autoRetainersCompleted++;
            autoProcessedRetainers++;
            work = Work.AutoUpdateAllRetainers;
            step = Step.AutoCloseSellList;
            deadline = DateTimeOffset.UtcNow.AddSeconds(10);
        }
    }

    // Finishes a repeated item without opening its sale window when this run's earlier check leaves its price alone.
    private bool TryKeepRepeatListing(PriceRow row, DateTimeOffset now)
    {
        var item = row.Item;
        if (applyingPriceReviews || row.Review is not null ||
            withdrawRequests.Contains(WithdrawKey(item.Session.RetainerId, item.ItemId, item.IsHq, item.Quantity)) ||
            !TryGetRunPrice(item, now, out var cached)) return false;
        var proposal = Calculate(cached, item);
        if (RepeatListing.UnchangedStatus(proposal, item.CurrentPrice, config.AllowListingPriceIncreases,
                PriceReviewReason(item, proposal).Length > 0) is not { } status) return false;
        row.Snapshot = cached;
        row.Proposal = proposal;
        row.Status = status;
        if (RunSummary is { } summary)
        {
            summary.CacheHits++;
            summary.ResolveLookup(RunPriceKey(item));
        }
        Status = $"{item.Name}: {status}.";
        bridge.LogAutomationDiagnostic($"Repeat listing kept without opening item={item.ItemId}, HQ={item.IsHq}, retainer={item.Session.RetainerId}, slot={item.Slot}, price={item.CurrentPrice}, target={proposal.SuggestedPrice}, source={cached.Source}, observed={cached.ObservedAt:O}: {status}.");
        return true;
    }

    private void ScanReceived(PriceRow row, PriceSnapshot snapshot)
    {
        RunSummary?.ResolveLookup(RunPriceKey(row.Item));
        row.Snapshot = snapshot;
        row.Proposal = Calculate(snapshot, row.Item);
        if (row.Review is { Decided: true, Selected: true } review)
        {
            if (!review.VendorInstead && (review.Price < Math.Max(1, config.MinimumPrice) || review.Price > PriceCalculator.MaximumPrice))
            { row.Proposal = null; row.Status = "Skipped because reviewed price is outside current limits"; }
            else
            {
                row.Proposal = new PriceProposal(0, (uint)Math.Clamp(review.Price, 1, (int)PriceCalculator.MaximumPrice), 0, null);
                row.Status = "Reviewed price approved";
            }
            step = Step.Closing;
            return;
        }
        if (TryUseChosenPartPrice(row.Item, row.Proposal, out var chosen))
        {
            row.Proposal = chosen;
            row.Status = chosen.SuggestedPrice == row.Item.CurrentPrice ? "Already priced" : "Your earlier choice for this part";
        }
        else if (row.Proposal.CanApply && row.Proposal.SuggestedPrice > row.Item.CurrentPrice &&
            config.AllowListingPriceIncreases is false && row.Proposal.CheaperHqPrice is null)
        {
            row.Proposal = null;
            row.Status = "Price increase disabled in Settings";
        }
        else
        {
            var reason = PriceReviewReason(row.Item, row.Proposal);
            if (reason.Length > 0)
            {
                row.Review = AddPriceReview(row.Item, row.Proposal, reason);
                row.Status = "Awaiting price review";
            }
            else if (!row.Proposal.CanApply) row.Status = row.Proposal.Error!;
            else row.Status = row.Proposal.SuggestedPrice == row.Item.CurrentPrice ? "Already priced" : "Ready";
        }
        step = Step.Closing;
    }

    private void RecordRowOutcome(PriceRow row)
    {
        if (RunSummary is not { } summary || row.SummaryRecorded || row.Review is { Decided: false }) return;
        row.SummaryRecorded = true;
        if (row.Status == "Updated")
        {
            summary.Repriced++;
            summary.AddItem("Repriced", row.Item, row.Item.CurrentPrice, row.Proposal?.SuggestedPrice);
        }
        else if (row.Status == "Already priced") summary.AlreadyPriced++;
        else if (row.FailedLookup is { } key) summary.SkipLookup(key, row.Status, row.Item.Name);
        else if (row.Status != "Sold to NPC") summary.Skip(row.Status, row.Item.Name);
    }

    private void AdvanceScanIndex(PriceRow row)
    {
        RecordRowOutcome(row);
        if (applyingPriceReviews)
        {
            if (row.Review is { } review) review.Finished = true;
            var next = Rows.FindIndex(index + 1, candidate => candidate.Review is { Selected: true, Finished: false });
            index = next < 0 ? Rows.Count : next;
            return;
        }
        index++;
    }

    private void ScanFailed(PriceRow row, string error, PriceCacheKey? failedLookup = null)
    {
        row.Status = error;
        row.FailedLookup = failedLookup;
        if (workingItem is { DialogGeneration: > 0 }) step = Step.Closing;
        else { AdvanceScanIndex(row); step = Step.Start; }
    }

    // The server accepts about one market comparison per ~1.8 s; earlier ones come back rejected (0x70000003)
    // and cost a 0.5 s+ retry. Logs from 14-12-2026: every rejection came at most 1800 ms after the previous
    // accepted request, and nothing at 1850 ms or more was rejected. Rejected requests do not reset the timer.
    internal const int MarketRequestSpacingMs = 1850;
    private DateTimeOffset lastMarketRequestAt, previousMarketRequestAt;

    private bool TryGetRunPrice(SellItem item, DateTimeOffset now, out PriceSnapshot cached)
    {
        var maximumAge = config.UseMaximumPriceAge ? TimeSpan.FromMinutes(config.MaximumAgeMinutes) : (TimeSpan?)null;
        cached = null!;
        return CanReuseRunPrices && runPrices.TryGet(RunPriceKey(item), now, maximumAge, out cached);
    }

    // True while a new live market request would arrive too soon after the last accepted one.
    private bool MarketRequestPaced(SellItem item, DateTimeOffset now) =>
        workSource == PriceSource.Local && now < lastMarketRequestAt.AddMilliseconds(MarketRequestSpacingMs) &&
        !TryGetRunPrice(item, now, out _);

    private void ForgetRejectedMarketRequest() => lastMarketRequestAt = previousMarketRequestAt;

    private bool StartRequest(SellItem item, DateTimeOffset now, out string error)
    {
        error = "";
        deadline = now.AddSeconds(25);
        if (TryGetRunPrice(item, now, out var cached))
        {
            quoteTask = Task.FromResult(cached);
            if (RunSummary is { } summary) summary.CacheHits++;
            bridge.LogAutomationDiagnostic($"Reusing run price check item={item.ItemId}, HQ={item.IsHq}, world={item.Session.WorldId}, retainer={item.Session.RetainerId}, source={cached.Source}, observed={cached.ObservedAt:O}.");
            return true;
        }
        if (RunSummary is { } activeSummary) activeSummary.PriceChecks++;
        if (workSource == PriceSource.Universalis)
        {
            var itemScope = ScopeFor(item.ItemId);
            if (itemScope != 0 && string.IsNullOrWhiteSpace(item.Session.DataCenterName))
            { error = "Could not identify your home world's Data Center. No price lookup was started."; return false; }
            quoteTask = universalis.FetchAsync(item.Session.WorldId, item.ItemId,
                cancellation.Token, config.UniversalisCacheMinutes,
                itemScope != 0 ? item.Session.DataCenterName : null,
                itemScope == 2);
        }
        else
        {
            if (!bridge.RequestCompare(item, out error)) return false;
            previousMarketRequestAt = lastMarketRequestAt;
            lastMarketRequestAt = now;
            localRequested = true;
            localRequestedAt = DateTimeOffset.UtcNow.AddSeconds(-1);
        }
        return true;
    }

    // Returns true once a request finishes, including failures; false means still waiting.
    private bool RejectedComparisonClosed(DateTimeOffset now)
    {
        if (workingItem is not { } item)
        {
            Cancel("Stopped because the item being checked was lost.");
            return false;
        }
        var visible = bridge.IsComparisonVisible;
        var busy = bridge.IsLocalSearchBusy;
        if (localRetry.StateChanged(visible, busy))
            bridge.LogAutomationDiagnostic($"Rejected comparison step={step} item={item.ItemId} retry={localRetry.Attempts} visible={visible} searchBusy={busy}");
        if (!visible && !busy) return true;
        if (now >= deadline)
        {
            var reason = visible && busy ? "the comparison stayed open and the search stayed busy"
                : visible ? "the comparison stayed open" : "the market search stayed busy";
            Cancel($"Stopped checking {item.Name} because {reason} for too long. No price was submitted for this item.");
            return false;
        }
        if (!localRetry.TakeCloseRetry(now, visible, busy)) return false;
        if (!bridge.TryReadSellItem(out var current, out _) || !SameDialog(item, current))
        {
            Cancel($"Stopped checking {item.Name} because the sale window changed or was unavailable. The comparison was left open.");
            return false;
        }
        bridge.LogAutomationDiagnostic($"Retrying rejected comparison close once step={step} item={item.ItemId} retry={localRetry.Attempts}");
        if (!bridge.TryCloseCompare(item, out var error))
            Cancel($"Could not close the rejected comparison for {item.Name}: {error}");
        return false;
    }

    private bool ReadRequest(SellItem item, DateTimeOffset now, out PriceSnapshot? snapshot, out string error)
    {
        snapshot = null;
        error = "";
        if (awaitingGameHistory is { } waiting)
        {
            if (!bridge.TryReadSellItem(out var selling, out _) || !SameDialog(item, selling))
            { awaitingGameHistory = null; error = "The selling item changed during history lookup. No price applied."; return true; }
            if (GameHistory.TryGet(item.ItemId, localRequestedAt, out var seen))
            {
                awaitingGameHistory = null;
                snapshot = GameSaleHistory.Attach(waiting.Live, seen);
                RememberRunQuote(item, snapshot);
                bridge.LogAutomationDiagnostic($"Game sale history item={item.ItemId}, HQ={item.IsHq}, sales={seen.Count}");
                return true;
            }
            if (now < waiting.Until) return false;
            // The game sent no history for this comparison; ask Universalis for the home world instead.
            awaitingGameHistory = null;
            pendingHistoryListings = waiting.Live;
            historyTask = universalis.FetchAsync(item.Session.WorldId, item.ItemId, cancellation.Token, config.UniversalisCacheMinutes);
            deadline = now.AddSeconds(25);
            Status = $"{item.Name}: the game sent no sale history. Checking Universalis home-world sales...";
            return false;
        }
        if (historyTask is { } pending)
        {
            if (!pending.IsCompleted && now <= deadline) return false;
            var original = pendingHistoryListings;
            historyTask = null;
            pendingHistoryListings = null;
            if (original is null) { error = "History lookup lost its live comparison."; return true; }
            if (!bridge.TryReadSellItem(out var current, out _) || !SameDialog(item, current))
            { error = "The selling item changed during history lookup. No price applied."; return true; }
            try
            {
                if (!pending.IsCompleted) throw new TimeoutException("Universalis history timed out.");
                snapshot = PriceHistoryFallback.Attach(original, pending.GetAwaiter().GetResult());
                RememberRunQuote(item, snapshot);
                bridge.LogAutomationDiagnostic($"Universalis home-world history item={item.ItemId}, world={item.Session.WorldId}, HQ={item.IsHq}, sales={snapshot.Sales?.Count ?? 0}, cached={snapshot.WasCached}");
            }
            catch (Exception ex)
            {
                bridge.LogAutomationDiagnostic($"Universalis home-world history unavailable item={item.ItemId}, world={item.Session.WorldId}: {ex.Message}. User price review required.");
                historyLookupFailed = true;
                snapshot = original with { Sales = [], MostRecentSaleAt = null };
            }
            return true;
        }
        if (quoteTask is { IsCompleted: true } task)
        {
            quoteTask = null;
            try
            {
                snapshot = task.GetAwaiter().GetResult();
                RememberRunQuote(item, snapshot);
            }
            catch (Exception ex) { error = ex is OperationCanceledException ? "Price lookup cancelled." : ex.Message; }
            return true;
        }
        if (localRequested && bridge.TryGetLocalSnapshot(item, out snapshot, out error))
        {
            localRequested = false;
            if (snapshot is not null && bridge.TryGetOwnRetainerIds(out var ownIds) && ownIds.Contains(item.Session.RetainerId) &&
                PriceHistoryFallback.ShouldFetch(snapshot, item.ItemId, item.Session.WorldId, item.IsHq, ownIds, now, checkThinMarket: true))
            {
                awaitingGameHistory = (snapshot, now.AddSeconds(2));
                snapshot = null;
                deadline = now.AddSeconds(25);
                Status = $"{item.Name}: few or no same-quality competitors. Checking the marketboard sale history...";
                return false;
            }
            if (snapshot is not null) RememberRunQuote(item, snapshot);
            return true;
        }
        if (!string.IsNullOrEmpty(error)) return true;
        if (now <= deadline) return false;
        error = workSource == PriceSource.Universalis
            ? "Universalis price check timed out. Try again later."
            : "Local price check timed out. Try again.";
        cancellation.Cancel();
        return true;
    }

    private PriceSnapshot? lastDiagnosticSnapshot;
    private long lastDiagnosticDialog;

    private PriceProposal Calculate(PriceSnapshot snapshot, SellItem item)
    {
        if (!bridge.TryGetOwnRetainerIds(out var ownIds) || !ownIds.Contains(item.Session.RetainerId))
            return new PriceProposal(0, 0, 0, "Your retainer ownership list is not ready. No price was applied; reopen the retainer list and retry.");
        var strategy = StrifeStrategy(snapshot, item, ownIds);
        var proposal = Calculate(snapshot,item.ItemId, item.Session.WorldId, item.IsHq, ownIds,
            snapshot.Source == PriceSource.Universalis && ScopeFor(item.ItemId) != 0
                ? item.Session.DataCenterName : null,
            allowSalesFallback: !item.IsExisting || (snapshot.Source == PriceSource.Local && snapshot.Sales is not null),
            checkThinMarket: true, currentPrice: item.IsExisting ? item.CurrentPrice : null,
            allowIncrease: config.AllowListingPriceIncreases is not false,
            strategy: strategy);
        if (config.DebugListingSelector &&
            (!ReferenceEquals(lastDiagnosticSnapshot, snapshot) || lastDiagnosticDialog != item.DialogGeneration))
        {
            lastDiagnosticSnapshot = snapshot;
            lastDiagnosticDialog = item.DialogGeneration;
            bridge.LogAutomationDiagnostic($"Price decision item={item.ItemId} name={item.Name} requestedHQ={item.IsHq} stack={item.Quantity} world={item.Session.WorldId} retainer={item.Session.RetainerId} dialog={item.DialogGeneration} source={snapshot.Source} cached={snapshot.WasCached} observed={snapshot.ObservedAt:O} complete={snapshot.IsComplete} rows={snapshot.Listings.Count} strategy={config.PriceStrategy} ownRetainers={string.Join(",", ownIds.Order())}");
            for (var rowIndex = 0; rowIndex < snapshot.Listings.Count; rowIndex++)
            {
                var listing = snapshot.Listings[rowIndex];
                var reason = listing is null ? "invalid-null" :
                    listing.ItemId != item.ItemId || listing.PricePerUnit is 0 or > PriceCalculator.MaximumPrice || listing.Quantity == 0 ? "invalid-row" :
                    listing.IsHq != item.IsHq ? "different-quality" :
                    listing.OnMannequin ? "mannequin" :
                    listing.RetainerId == 0 ? "missing-retainer-id" :
                    ownIds.Contains(listing.RetainerId) ? "own-retainer" : "eligible";
                bridge.LogAutomationDiagnostic($"Price row item={item.ItemId} row={rowIndex} rowItem={listing?.ItemId} unitPrice={listing?.PricePerUnit} quantity={listing?.Quantity} HQ={listing?.IsHq} mannequin={listing?.OnMannequin} retainer={listing?.RetainerId} own={(listing is not null && ownIds.Contains(listing.RetainerId))} reason={reason}");
            }
            bridge.LogAutomationDiagnostic($"Price result item={item.ItemId} lowest={proposal.LowestPrice} suggested={proposal.SuggestedPrice} eligible={proposal.MatchingListings} historyFallback={proposal.UsedSalesFallback} matchingSales={proposal.MatchingSales} median={proposal.SaleHistoryMedian} sales=[{(proposal.SalesUsed is null ? "" : string.Join(", ", proposal.SalesUsed.Take(25).Select(sale => $"{sale.PricePerUnit}@{sale.SoldAt.ToLocalTime():MM-dd HH:mm}")))}] rejection={proposal.Rejection} error={proposal.Error ?? "none"}");
        }
        if (proposal.Rejection is (PriceRejection.InsufficientHistory or PriceRejection.UnusualHistoryPrice or PriceRejection.FarAboveSales) && approvedHistoryPrice is { } review &&
            SameListing(item, review.Item) && workingItem is { } active && SameDialog(active, review.Item))
            return proposal with { SuggestedPrice = review.Price, Error = null, Rejection = PriceRejection.None };
        if (proposal.CanApply && approvedHistoryPrice is { } chosen && LowProfitReason(item, proposal.SuggestedPrice) is not null &&
            SameListing(item, chosen.Item) && workingItem is { } open && SameDialog(open, chosen.Item))
            return proposal with { SuggestedPrice = chosen.Price };
        // Only a raise needs checking on an existing listing; lowering towards a high lone competitor is harmless.
        if (item.IsExisting && proposal.Rejection == PriceRejection.FarAboveSales && proposal.SuggestedPrice <= item.CurrentPrice)
            return proposal with { Error = null, Rejection = PriceRejection.None };
        if (item.IsExisting && proposal.Rejection == PriceRejection.FarAboveSales && config.AllowListingPriceIncreases is false)
            return proposal with { Error = "Price increase disabled in Settings. Current price kept.", Rejection = PriceRejection.None };
        if (item.IsExisting && proposal.Rejection is (PriceRejection.InsufficientHistory or PriceRejection.UnusualHistoryPrice))
        {
            if (proposal.SaleHistoryMedian is not { } median)
                return proposal with { Error = "No recent sale-history reference. Current price kept.", Rejection = PriceRejection.None };
            if (median >= item.CurrentPrice)
                return proposal with { Error = "The sale-history reference is at or above the current asking price. Current price kept.", Rejection = PriceRejection.None };
        }
        return proposal;
    }

    private PriceProposal Calculate(PriceSnapshot snapshot, uint itemId, uint worldId, bool isHq,
        IReadOnlySet<ulong> ownRetainerIds, string? dataCenterName = null, bool allowSalesFallback = false, bool checkThinMarket = false,
        uint? currentPrice = null, bool allowIncrease = true, PriceStrategy? strategy = null)
        => PriceCalculator.Calculate(snapshot, itemId, worldId, isHq, ownRetainerIds, (uint)config.MinimumPrice,
            DateTimeOffset.UtcNow, config.UseMaximumPriceAge ? TimeSpan.FromMinutes(config.MaximumAgeMinutes) : null,
            dataCenterName, strategy ?? config.PriceStrategy, config.UndercutGilAmount, config.UndercutPercentage,
            requireRecentSale: false, allowSalesFallback: allowSalesFallback, checkThinMarket: checkThinMarket,
            currentPrice: currentPrice, allowIncrease: allowIncrease);

    // Strife pricing: listed retainers match the lowest competing price instead of undercutting, whatever the pricing rule is.
    // Strife retainers match each other, but undercut anyone else. The listing rows only carry retainer IDs,
    // so Strife names are resolved through the saved retainer snapshots; an unknown ID counts as someone else.
    private bool CheapestIsStrifeRetainer(PriceSnapshot snapshot, SellItem item, IReadOnlySet<ulong> ownIds)
    {
        bool IsStrifeName(string? name) => !string.IsNullOrWhiteSpace(name) && config.Active(RuleList.Strife).Names.Contains(name.Trim(), StringComparer.OrdinalIgnoreCase);
        var learned = false;
        foreach (var listing in snapshot.Listings)
            if (listing is { RetainerId: not 0 } && IsStrifeName(listing.RetainerName) &&
                !(config.StrifeRetainerIds.TryGetValue(listing.RetainerId, out var known) && known == listing.RetainerName!.Trim()))
            { config.StrifeRetainerIds[listing.RetainerId] = listing.RetainerName!.Trim(); learned = true; }
        if (learned) saveConfiguration();
        var strifeIds = config.UniversalisRetainerListings.Values
            .Where(cache => IsStrifeName(cache.RetainerName))
            .Select(cache => cache.RetainerId)
            .Concat(config.StrifeRetainerIds.Where(pair => IsStrifeName(pair.Value)).Select(pair => pair.Key))
            .ToHashSet();
        uint strifeLowest = uint.MaxValue, otherLowest = uint.MaxValue;
        foreach (var listing in snapshot.Listings)
        {
            if (listing is null || listing.ItemId != item.ItemId || listing.IsHq != item.IsHq || listing.OnMannequin ||
                listing.PricePerUnit == 0 || listing.RetainerId == 0 || ownIds.Contains(listing.RetainerId)) continue;
            if (strifeIds.Contains(listing.RetainerId)) strifeLowest = Math.Min(strifeLowest, listing.PricePerUnit);
            else otherLowest = Math.Min(otherLowest, listing.PricePerUnit);
        }
        // No competing rows at all keeps the old behaviour (match); otherwise match only when a Strife retainer is cheapest.
        return otherLowest == uint.MaxValue || strifeLowest <= otherLowest;
    }

    // Submarine parts with Strife pricing on, in the item's own price scope (world, Data Center or Region):
    // match a Strife retainer that is cheapest there, otherwise follow the normal pricing rule.
    private PriceStrategy? StrifeStrategy(PriceSnapshot snapshot, SellItem item, IReadOnlySet<ulong> ownIds)
    {
        if (IsStrifePart(item.ItemId))
            return CheapestIsStrifeRetainer(snapshot, item, ownIds) ? PriceStrategy.MatchLowest : null;
        return IsStrifeRetainer(item.Session.RetainerId) && CheapestIsStrifeRetainer(snapshot, item, ownIds) ? PriceStrategy.MatchLowest : null;
    }

    private bool IsStrifeRetainer(ulong retainerId)
        => config.StrifeMatchPricing && bridge.RetainerNameById(retainerId) is { } name &&
           config.Active(RuleList.Strife).Names.Contains(name, StringComparer.OrdinalIgnoreCase);

    private bool IsNoReprice(uint itemId) => config.Active(RuleList.NoReprice).Items.Contains(itemId);

    private void ResetRequest()
    {
        cancellation.Cancel();
        cancellation.Dispose();
        cancellation = new CancellationTokenSource();
        quoteTask = null;
        awaitingGameHistory = null;
        historyTask = null; pendingHistoryListings = null;
        historyLookupFailed = false;
        approvedHistoryPrice = null;
        localRequested = false;
    }

    private void Finish(string message)
    {
        if (!automationPriceSession) runPrices.Clear();
        bridge.ClearApprovedVendorDeparture();
        vendorSalesAwaitingDeparture.Clear();
        work = Work.Idle;
        workingItem = null;
        Status = message;
        ResetRequest();
    }

    public void Cancel(string message = "Stopped. Already submitted price changes remain applied.")
    {
        traversalHistory = null;
        historyBeforeAction = null;
        actionAfterHistory = null;
        EndAutomationPriceSession();
        ResetPriceReviews();
        bridge.ClearApprovedVendorDeparture();
        vendorSalesAwaitingDeparture.Clear();
        LargeStackReviewItem = null; largeStackPlans.Clear();
        if (disposed) return;
        vendorListing = null; vendorCarriedCandidate = null; vendorStage = 0; vendorBeforeInventory = [];
        BelowVendorItem = null; belowVendorProceed = belowVendorSkip = null; approvedBelowVendor = null; withdrawOnly = false;
        HistoryReviewItem = null; HistoryReviewProposal = null; historyProceed = historySkip = null; approvedHistoryPrice = null;
        PriceIncreaseItem = null;
        increaseProceed = increaseSkip = null;
        approvedIncrease = null;
        StrifeStockReviewItem = null; strifeStockApproved.Clear(); strifeStockSkipped.Clear(); strifeRunListed.Clear(); strifeListAfterSnapshot = false;
        listingTraversal = false;
        LastTraversalSucceeded = false;
        // A stop must also end a sale in progress; NPC sales cannot be undone.
        if (sellingVendor is { IsRunning: true } selling) selling.Cancel(message);
        sweepVendor = lastVisitVendor = sellingVendor = null;
        MateriaWarningItem = null;
        materiaProceed = materiaSkip = null;
        approvedMateriaItem = null;
        skipMateriaWarningsThisRun = false;
        DontAskMateriaAgainThisRun = false;
        if (work == Work.AutoUpdateAllRetainers)
        {
            Rows.InsertRange(0, completedRetainerRows.Where(row => !Rows.Contains(row)).ToArray());
            completedRetainerRows.Clear();
        }
        runVenturesAfterPriceUpdate = false;
        var wasBatchListing = work == Work.BatchListing;
        var wasSingleListing = work == Work.Single && autoApply;
        var wasAutoUpdating = work is Work.AutoUpdateAllRetainers or Work.SnapshotAllRetainers;
        if (work == Work.MarketboardLookup)
        {
            marketboardLookupQueue.Clear();
            marketboardLookupIndex = 0;
            marketboardLookupCurrentItemId = 0;
        }
        ResetRequest();
        work = Work.Idle;
        manualTarget = null;
        if (wasAutoUpdating)
        {
            autoRetainers.Clear();
            autoRetainerIndex = 0;
            session = null;
        }
        if (wasBatchListing)
        {
            // A batch can stop while its item dialog is still on screen. Don't let the
            // idle one-item auto-pricer take that same dialog over and hide the stop reason.
            suppressAutoPriceUntilSellWindowCloses = bridge.IsSellWindowVisible;
            batchCandidates.Clear();
            batchSellingOnly = false;
            listingCandidate = null;
            workingItem = null;
        }
        else if (wasSingleListing)
        {
            workingItem = null;
            autoApply = false;
            preListingSlots.Clear();
        }
        Status = message;
    }

    private static bool SameListingIdentity(SellItem a, SellItem b) => a.Session == b.Session && a.ItemId == b.ItemId
        && a.IsHq == b.IsHq && a.Quantity == b.Quantity && a.InventoryType == b.InventoryType && a.Slot == b.Slot;
    private static bool SameListing(SellItem a, SellItem b) => SameListingIdentity(a, b) && a.CurrentPrice == b.CurrentPrice;
    private static bool SameDialog(SellItem a, SellItem b) => SameListing(a, b) && a.DialogGeneration == b.DialogGeneration;

    public void Dispose()
    {
        if (disposed) return;
        Cancel();
        disposed = true;
        cancellation.Dispose();
    }
}
