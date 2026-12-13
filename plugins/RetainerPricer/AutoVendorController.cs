namespace RetainerPricer;

internal sealed class AutoVendorController : IDisposable
{
    private bool disposed;
    private enum Step { Idle, Begin, Price, Sell, Verify }

    private readonly NativeMarketBridge bridge;
    private readonly UniversalisClient universalis;
    private readonly PluginConfig config;
    private readonly IReadOnlySet<uint> marketableItemIds;
    private HashSet<uint> excludedItemIds = [];
    private HashSet<uint> retainerSaleWhitelist = [];
    private CancellationTokenSource cancellation = new();
    private Task<PriceSnapshot>? priceTask;
    private IReadOnlyList<CarriedItemCandidate> candidates = [];
    public List<CarriedItemCandidate> RetainerSaleInventoryCandidates { get; } = [];
    public DateTimeOffset? RetainerSaleInventorySnapshotAt { get; private set; }
    public int RetainerSaleInventoryOmitted { get; private set; }
    public string? RetainerSaleInventorySnapshotError { get; private set; }
    private IReadOnlySet<ulong> ownRetainerIds = new HashSet<ulong>();
    private MarketWorld? world;
    private MarketSession? retainerSession;
    private CarriedItemCandidate? candidate;
    private Step step;
    private int index;
    private uint quantityBefore;
    private uint targetReduction;
    private int priceThreshold;
    private int cacheMinutes;
    private string? dataCenterName;
    private bool useRegionPrices;
    private DateTimeOffset deadline;

    public AutoVendorController(NativeMarketBridge bridge, UniversalisClient universalis,
        PluginConfig config, IReadOnlySet<uint> marketableItemIds)
    {
        this.bridge = bridge;
        this.universalis = universalis;
        this.config = config;
        this.marketableItemIds = marketableItemIds;
    }

    public bool IsRunning => step != Step.Idle;
    private bool whitelistOnly;
    public bool LastRunSucceeded { get; private set; }
    /// <summary>NPC gil from the verified sales of the current or latest run.</summary>
    public long GilEarned { get; private set; }
    public int StacksSold { get; private set; }
    /// <summary>Counts finished runs, so their totals are reported once.</summary>
    public int CompletedRuns { get; private set; }

    /// <summary>True when something carried is on the retainer sale whitelist and not protected.</summary>
    public bool HasWhitelistedItems()
    {
        if (config.Active(RuleList.Sell).Items.Count == 0 ||
            !ItemProtection.TryGetExcludedItemIds(bridge, config, out var excluded, out _, out _)) return false;
        excluded.UnionWith(config.Active(RuleList.DontVendor).Items);
        var whitelist = config.Active(RuleList.Sell).Items.ToHashSet();
        return bridge.ReadCarriedInventory(marketableItemIds, excluded, out _, out _, out var error, whitelist, allowedBoundItemIds: whitelist)
            .Any(item => whitelist.Contains(item.ItemId) && bridge.CanVendorItem(item.ItemId)) && error.Length == 0;
    }

    /// <summary>Sells only whitelisted stacks; nothing is price-checked.</summary>
    public void StartWhitelistOnly()
    {
        if (IsRunning) return;
        whitelistOnly = true;
        Start();
        whitelistOnly = false;
    }
    public string Status { get; private set; } = "Retainer sell is stopped.";
    public int Progress => candidates.Count == 0 ? 0 : Math.Min(index + 1, candidates.Count);
    public int CandidateCount => candidates.Count;

    public void SnapshotSaleWhitelistInventory()
    {
        if (IsRunning) return;
        var items = bridge.ReadCarriedInventory(marketableItemIds, new HashSet<uint>(),
            out _, out var omitted, out var error, includeUnmarketable: true, includeBound: true);
        RetainerSaleInventoryCandidates.Clear();
        RetainerSaleInventoryCandidates.AddRange(items);
        RetainerSaleInventoryOmitted = omitted;
        RetainerSaleInventorySnapshotError = error.Length == 0 ? null : error;
        RetainerSaleInventorySnapshotAt = error.Length == 0 ? DateTimeOffset.Now : null;
        Status = error.Length != 0
            ? error
            : $"Retainer sale picker ready: {items.Count} carried stack(s), including bound and nonmarketable items; {omitted} unnamed stack(s) omitted.";
    }

    public void Start()
    {
        if (IsRunning) return;
        LastRunSucceeded = false;
        GilEarned = 0;
        StacksSold = 0;
        world = bridge.GetHomeWorld();
        if (world is null)
        { Status = "Log in to start retainer selling."; return; }
        if (bridge.RetainerSaleAvailabilityError is { Length: > 0 } retainerSaleError)
        { Status = retainerSaleError; return; }
        if (!bridge.TryGetSession(out var selectedRetainer, out var sessionError))
        {
            Status = $"Open a retainer's \"Sell items in your inventory\" screen before starting. {sessionError}";
            return;
        }
        retainerSession = selectedRetainer;
        if (!bridge.TryGetOwnRetainerIds(out ownRetainerIds))
        { Status = "Your retainer ownership data is not ready. Reopen the retainer selling screen and retry; your own listings must be excluded."; return; }

        if (!ItemProtection.TryGetExcludedItemIds(bridge, config, out excludedItemIds, out _, out var protectionError))
        { Status = protectionError; return; }

        excludedItemIds.UnionWith(config.Active(RuleList.DontVendor).Items);
        retainerSaleWhitelist = config.Active(RuleList.Sell).Items.ToHashSet();
        candidates = bridge.ReadCarriedInventory(marketableItemIds, excludedItemIds,
            out var excluded, out var unmarketable, out var inventoryError, retainerSaleWhitelist, allowedBoundItemIds: retainerSaleWhitelist);
        if (inventoryError.Length != 0)
        { Status = inventoryError; candidates = []; return; }
        if (whitelistOnly) candidates = candidates.Where(item => retainerSaleWhitelist.Contains(item.ItemId)).ToList();
        if (candidates.Count == 0)
        { Status = $"No eligible carried items to check. {excluded} excluded and {unmarketable} unmarketable stack(s) were skipped."; return; }

        priceThreshold = config.AutoVendorPriceThreshold;
        cacheMinutes = config.UniversalisCacheMinutes;
        dataCenterName = config.UseDataCenterPrices || config.UseRegionPrices ? world.DataCenterName : null;
        useRegionPrices = config.UseRegionPrices;
        index = 0;
        cancellation.Dispose();
        cancellation = new CancellationTokenSource();
        step = Step.Begin;
        var whitelistedStacks = candidates.Count(item => retainerSaleWhitelist.Contains(item.ItemId));
        Status = $"Checking {candidates.Count} carried stack(s). Items at or below {priceThreshold:N0} gil will be sold at NPC base price; {whitelistedStacks} whitelisted stack(s) bypass price checks. Exceptions and saved gear-set items remain protected.";
    }

    public void Update()
    {
        if (!IsRunning) return;
        try
        {
            switch (step)
            {
                case Step.Begin:
                    BeginCandidate();
                    break;
                case Step.Price:
                    CheckPrice();
                    break;
                case Step.Sell:
                    SellCurrentItem();
                    break;
                case Step.Verify:
                    VerifySale();
                    break;
            }
        }
        catch (Exception ex)
        {
            Cancel($"Retainer selling stopped after an unexpected error: {ex.Message}");
        }
    }

    private void BeginCandidate()
    {
        if (index >= candidates.Count)
        {
            LastRunSucceeded = true;
            CompletedRuns++;
            Finish($"Retainer sell complete: {StacksSold} stack(s) for {GilEarned:N0} gil. Checked {candidates.Count} carried stack(s). {priceThreshold:N0}-gil threshold; all qualifying items were sold or skipped safely.");
            return;
        }
        if (world is null || bridge.GetHomeWorld()?.WorldId != world.WorldId)
        { Cancel("Retainer sell stopped because your home world changed."); return; }
        if (!TryValidateRetainerSession(out var sessionError))
        { Cancel($"Retainer sell stopped: {sessionError}"); return; }

        if (!ItemProtection.TryGetExcludedItemIds(bridge, config, out excludedItemIds, out var savedGearsetItemIds, out var protectionError))
        { Cancel(protectionError); return; }

        excludedItemIds.UnionWith(config.Active(RuleList.DontVendor).Items);
        var planned = candidates[index];
        if (!bridge.CanVendorItem(planned.ItemId))
        { Skip($"Skipped {planned.Name}: unsellable to NPCs (no shop selling price)."); return; }
        var isWhitelisted = retainerSaleWhitelist.Contains(planned.ItemId);
        if ((!marketableItemIds.Contains(planned.ItemId) && !isWhitelisted) || excludedItemIds.Contains(planned.ItemId))
        {
            var reason = excludedItemIds.Contains(planned.ItemId)
                ? ItemProtection.Reason(planned.ItemId, config, savedGearsetItemIds)
                : "the item is no longer eligible for a market-price check";
            Skip($"Skipped {planned.Name}: {reason}");
            return;
        }

        var inventory = bridge.ReadCarriedInventory(marketableItemIds, excludedItemIds,
            out _, out _, out var inventoryError, retainerSaleWhitelist, allowedBoundItemIds: retainerSaleWhitelist);
        if (inventoryError.Length != 0)
        { Cancel($"Retainer sell stopped because inventory could not be refreshed: {inventoryError}"); return; }
        candidate = inventory.FirstOrDefault(item => item.ItemId == planned.ItemId && item.IsHq == planned.IsHq);
        if (candidate is null)
        { Skip($"Skipped {planned.Name}: no matching carried stack remains."); return; }
        if (retainerSaleWhitelist.Contains(candidate.ItemId))
        {
            if (!TryPrepareSale(candidate)) return;
            step = Step.Sell;
            Status = $"{candidate.Name} is on the retainer sale whitelist; bypassing the market price check…";
            return;
        }

        priceTask = universalis.FetchAsync(world.WorldId, candidate.ItemId, cancellation.Token,
            cacheMinutes, dataCenterName, useRegionPrices);
        deadline = DateTimeOffset.UtcNow.AddSeconds(20);
        step = Step.Price;
        Status = $"Checking the Universalis price for {candidate.Name}{(candidate.IsHq ? " (HQ)" : " (NQ)")} · {index + 1} of {candidates.Count}…";
    }

    private void CheckPrice()
    {
        if (candidate is not { } item || world is null || priceTask is null)
        { Cancel("Retainer sell stopped because the active item price check was lost."); return; }
        if (!priceTask.IsCompleted)
        {
            if (DateTimeOffset.UtcNow > deadline) Skip($"Skipped {item.Name}: Universalis did not return a price in time.");
            return;
        }

        PriceSnapshot snapshot;
        try { snapshot = priceTask.GetAwaiter().GetResult(); }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { return; }
        catch (Exception ex) { Skip($"Skipped {item.Name}: price lookup failed ({ex.Message})."); return; }
        finally { priceTask = null; }

        if (!snapshot.IsComplete)
        { Skip($"Skipped {item.Name}: Universalis did not return a complete market listing set."); return; }
        var lowest = snapshot.Listings
            .Where(listing => listing.IsHq == item.IsHq && listing.PricePerUnit > 0 &&
                              !ownRetainerIds.Contains(listing.RetainerId))
            .Select(listing => (uint?)listing.PricePerUnit)
            .Min();
        if (lowest is null)
        { Skip($"Skipped {item.Name}: no competing {(item.IsHq ? "HQ" : "NQ")} market listing was found."); return; }
        if (lowest.Value > priceThreshold)
        { Skip($"Kept {item.Name}: lowest matching market listing is {lowest.Value:N0} gil, above the {priceThreshold:N0}-gil threshold."); return; }
        if (!TryPrepareSale(item)) return;
        step = Step.Sell;
        Status = $"{item.Name} is listed at {lowest.Value:N0} gil · preparing the retainer sale…";
    }

    private bool TryPrepareSale(CarriedItemCandidate item)
    {
        if (!bridge.TryGetCarriedItemTotal(item.ItemId, item.IsHq, out quantityBefore, out var countError))
        {
            Cancel($"Retainer sell stopped before selling {item.Name}: {countError}");
            return false;
        }
        targetReduction = item.Quantity;
        if (quantityBefore < targetReduction)
        {
            Cancel($"Retainer sell stopped because the carried quantity for {item.Name} changed unexpectedly.");
            return false;
        }
        return true;
    }

    private void SellCurrentItem()
    {
        if (candidate is not { } item)
        { Cancel("Retainer sell stopped because the active item was lost."); return; }
        if (!TryValidateRetainerSession(out var sessionError))
        { Cancel($"Retainer sell stopped: {sessionError}"); return; }
        var activeRetainer = retainerSession!;
        if (!ItemProtection.TryGetExcludedItemIds(bridge, config, out excludedItemIds, out var savedGearsetItemIds, out var protectionError))
        { Cancel(protectionError); return; }
        if (!bridge.CanVendorItem(item.ItemId)) { Skip($"Kept {item.Name}: unsellable to NPCs."); return; }
        if (config.Active(RuleList.DontVendor).Items.Contains(item.ItemId))
        { Skip($"Kept {item.Name}: on the Don't vendor list."); return; }
        if (excludedItemIds.Contains(item.ItemId))
        {
            Skip($"Kept {item.Name}: {ItemProtection.Reason(item.ItemId, config, savedGearsetItemIds)}");
            return;
        }
        if (!bridge.TrySellInventoryItemThroughRetainer(item, activeRetainer, retainerSaleWhitelist.Contains(item.ItemId), out var sellError))
        { Cancel($"Retainer sell stopped before selling {item.Name}: {sellError}"); return; }
        deadline = DateTimeOffset.UtcNow.AddSeconds(10);
        step = Step.Verify;
        Status = $"Sent the retainer sale action for {item.Name} × {item.Quantity:N0}; verifying inventory before continuing…";
    }

    private void VerifySale()
    {
        if (candidate is not { } item) { Cancel("Retainer sell stopped because the active item was lost."); return; }
        if (!TryValidateRetainerSession(out var sessionError))
        { Cancel($"Retainer sell stopped: {sessionError}"); return; }
        if (!bridge.TryGetCarriedItemTotal(item.ItemId, item.IsHq, out var current, out var error))
        {
            if (DateTimeOffset.UtcNow > deadline) Cancel($"The retainer sale for {item.Name} could not be verified: {error}");
            return;
        }
        var expectedRemaining = quantityBefore - targetReduction;
        if (current == expectedRemaining)
        {
            StacksSold++;
            GilEarned += (long)bridge.VendorUnitPrice(item.ItemId, item.IsHq) * targetReduction;
            index++;
            candidate = null;
            step = Step.Begin;
            Status = $"Sold {item.Name} × {targetReduction:N0} through the retainer. Continuing to the next eligible stack…";
            return;
        }
        if (current < expectedRemaining)
        { Cancel($"Inventory changed by more than the expected {targetReduction:N0} {item.Name}; retainer sell stopped to avoid another sale."); return; }
        if (DateTimeOffset.UtcNow > deadline)
            Cancel($"The retainer sale for {item.Name} could not be verified. Check the inventory before starting another run.");
    }

    private bool TryValidateRetainerSession(out string error)
    {
        error = string.Empty;
        if (retainerSession is null)
        {
            error = "No retainer sale session is active.";
            return false;
        }
        if (bridge.IsSessionIdentityChanged(retainerSession))
        {
            error = "The selected retainer or character changed.";
            return false;
        }
        if (!bridge.TryGetSession(out var current, out error)) return false;
        if (current.ContentId != retainerSession.ContentId || current.RetainerId != retainerSession.RetainerId ||
            current.WorldId != retainerSession.WorldId)
        {
            error = "The selected retainer changed.";
            return false;
        }
        return true;
    }

    private void Skip(string message)
    {
        index++;
        candidate = null;
        priceTask = null;
        step = Step.Begin;
        Status = message;
    }

    private void Finish(string message)
    {
        step = Step.Idle;
        Status = message;
        candidates = [];
        candidate = null;
        priceTask = null;
        retainerSession = null;
        cancellation.Dispose();
        cancellation = new CancellationTokenSource();
    }

    public void Cancel(string message = "Retainer sell stopped. Check the retainer selling screen before continuing.")
    {
        if (disposed) return;
        try { cancellation.Cancel(); }
        catch (ObjectDisposedException) { }
        step = Step.Idle;
        Status = message;
        candidates = [];
        candidate = null;
        priceTask = null;
        retainerSession = null;
        cancellation.Dispose();
        cancellation = new CancellationTokenSource();
    }

    public void Dispose()
    {
        if (disposed) return;
        Cancel();
        disposed = true;
        cancellation.Dispose();
    }
}
