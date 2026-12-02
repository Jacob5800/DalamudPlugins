namespace RetainerPricer;

internal sealed record UndercutRow(ulong RetainerId, string Retainer, RetainerListingCacheEntry Listing,
    uint LowestPrice, string CompetitorServer, DateTimeOffset SnapshotAt, DateTimeOffset MarketAt, MarketSale? LastRecordedSale);

internal sealed class UndercutNotifier : IDisposable
{
    private readonly UniversalisClient client;
    private readonly PluginConfig config;
    private bool disposed;
    private readonly CancellationTokenSource lifetime = new();
    private Task<(List<UndercutRow> Rows, string Status)>? pending;
    private HashSet<(ulong, uint, bool, uint)> alerted = [];
    private DateTimeOffset nextCheck;
    private uint currentWorld;
    private uint pendingWorld;
    private int currentScope = -1;
    private CancellationTokenSource? scanCancellation;
    public IReadOnlyList<UndercutRow> Rows { get; private set; } = [];
    public string Status { get; private set; } = "Refresh all retainer listings, then start watching.";
    public bool ManualWatching { get; private set; }
    public bool WatchingWithSniper { get; private set; }
    public bool Running => ManualWatching || WatchingWithSniper;
    public bool Checking => pending is not null;

    private readonly bool usePricingSettings;
    private readonly LiveMarketObservations liveObservations;
    public UndercutNotifier(UniversalisClient client, PluginConfig config, bool usePricingSettings = false,
        LiveMarketObservations? liveObservations = null)
    {
        (this.client, this.config, this.usePricingSettings) = (client, config, usePricingSettings);
        this.liveObservations = liveObservations ?? new LiveMarketObservations();
    }
    public bool ReviewRequested { get; private set; }
    public void RequestDashboardRefreshIfDue()
    {
        if (!Checking && !ReviewRequested && DateTimeOffset.UtcNow >= nextCheck)
            RequestReview();
    }
    public void RescheduleDashboardRefresh() =>
        nextCheck = DateTimeOffset.UtcNow.AddMinutes(config.DashboardRefreshMinutes);
    public void RequestReview() { ReviewRequested = true; nextCheck = DateTimeOffset.MinValue; }
    public void Start() { ManualWatching = true; nextCheck = DateTimeOffset.MinValue; }
    public void Stop()
    {
        ManualWatching = false;
        if (!WatchingWithSniper) { scanCancellation?.Cancel(); Status = "Watching stopped."; }
    }
    public void CheckNow() { ManualWatching = true; nextCheck = DateTimeOffset.MinValue; }
    public void SetSniperWatching(bool watching)
    {
        var wasRunning = Running;
        WatchingWithSniper = watching;
        if (!wasRunning && Running) nextCheck = DateTimeOffset.MinValue;
        if (wasRunning && !Running) { scanCancellation?.Cancel(); Status = "Watching stopped with Sniper."; }
    }

    // Called on the framework thread; only copied data is read by the async request worker.
    public void Update(MarketWorld? world, bool paused, Action<UndercutRow> notify, bool automationBusy = false)
    {
        if (disposed) return;
        if (world is null || paused || automationBusy)
        {
            scanCancellation?.Cancel();
            nextCheck = DateTimeOffset.MinValue;
            if (automationBusy && (Running || ReviewRequested))
                Status = "Paused while automation is running. Checks resume afterwards.";
            return;
        }
        var scope = usePricingSettings ? (config.UseRegionPrices ? 2 : config.UseDataCenterPrices ? 1 : 0) : config.UndercutMarketScope;
        if (currentWorld != world.WorldId || currentScope != scope)
        {
            scanCancellation?.Cancel();
            currentScope = scope;
            currentWorld = world.WorldId;
            Rows = [];
            alerted.Clear();
            nextCheck = DateTimeOffset.MinValue;
        }
        if (pending is { IsCompleted: true })
        {
            var result = pending.GetAwaiter().GetResult();
            pending = null;
            var canceled = scanCancellation?.IsCancellationRequested == true;
            scanCancellation?.Dispose();
            scanCancellation = null;
            if ((Running || ReviewRequested) && pendingWorld == currentWorld && !canceled)
            {
                ReviewRequested = false;
                Rows = result.Rows;
                Status = result.Status;
                var active = Rows.Select(Key).ToHashSet();
                foreach (var row in Rows)
                    if (!alerted.Contains(Key(row)) && config.UndercutEchoMessages) notify(row);
                alerted.UnionWith(active);
            }
        }
        if ((!Running && !ReviewRequested) || pending is not null || DateTimeOffset.UtcNow < nextCheck) return;
        var snapshots = config.UniversalisRetainerListings.Values
            .Where(value => value.Listings.Count > 0 && value.WorldId == world.WorldId)
            .Select(value => new RetainerListingCache
            {
                RetainerId = value.RetainerId, RetainerName = value.RetainerName, WorldId = value.WorldId,
                RefreshedAt = value.RefreshedAt, Listings = value.Listings.ToList()
            }).ToArray();
        if (snapshots.Length == 0) { ReviewRequested = false; Rows = []; Status = "No saved listings. Refresh all retainer listings first."; nextCheck = DateTimeOffset.UtcNow.AddMinutes(usePricingSettings ? config.DashboardRefreshMinutes : 1); return; }
        nextCheck = DateTimeOffset.UtcNow.AddMinutes(usePricingSettings ? config.DashboardRefreshMinutes : 1);
        Status = "Checking selected market scope with Universalis…";
        pendingWorld = world.WorldId;
        scanCancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        pending = Scan(world, scope, snapshots, config.UniversalisRetainerListings.Keys.ToHashSet(), scanCancellation.Token);
    }

    private static (ulong, uint, bool, uint) Key(UndercutRow row) =>
        (row.RetainerId, row.Listing.ItemId, row.Listing.IsHq, row.Listing.Price);

    private async Task<(List<UndercutRow>, string)> Scan(MarketWorld world, int marketScope, RetainerListingCache[] snapshots, HashSet<ulong> own, CancellationToken token)
    {
        var rows = new List<UndercutRow>();
        var failed = 0;
        string? firstFailure = null;
        var globalScope = marketScope;
        foreach (var id in snapshots.SelectMany(value => value.Listings).Select(value => value.ItemId).Distinct())
        {
            if (token.IsCancellationRequested) break;
            // Items with their own price scope (Price lookup tab) override the shared scope when following Pricing settings.
            marketScope = usePricingSettings ? config.PriceScopeFor(id) : globalScope;
            try
            {
                var prices = usePricingSettings
                    ? await client.FetchAsync(world.WorldId, id, token, config.UniversalisCacheMinutes,
                        marketScope == 0 ? null : world.DataCenterName, marketScope == 2).ConfigureAwait(false)
                    : await client.FetchUndercutAsync(world, id, marketScope, token).ConfigureAwait(false);
                if (!prices.IsComplete) { failed++; continue; }
                foreach (var retainer in snapshots)
                    foreach (var listing in retainer.Listings.Where(value => value.ItemId == id && value.Price > 0))
                    {
                        var lowest = prices.Listings.Where(value => value.IsHq == listing.IsHq &&
                            value.PricePerUnit > 0 && value.RetainerId != 0 && !value.OnMannequin && !own.Contains(value.RetainerId))
                            .OrderBy(value => value.PricePerUnit).ThenBy(value => value.WorldId).FirstOrDefault();
                        var lowestPrice = lowest?.PricePerUnit ?? 0u;
                        var competitorServer = lowest is null ? world.Name
                            : lowest.WorldName ?? (lowest.WorldId == world.WorldId || marketScope == 0 ? world.Name : $"World {lowest.WorldId}");
                        var marketAt = prices.ObservedAt;
                        // On world scope, a recent live marketboard check made by automation beats a possibly wrong Universalis quote.
                        if (marketScope == 0 && liveObservations.TryGet(world.WorldId, id, listing.IsHq, DateTimeOffset.UtcNow, out var liveLowest, out var liveAt))
                        {
                            lowestPrice = liveLowest;
                            competitorServer = world.Name;
                            marketAt = liveAt;
                        }
                        if (lowestPrice > 0 && lowestPrice < listing.Price)
                        {
                            var row = new UndercutRow(retainer.RetainerId, retainer.RetainerName, listing, lowestPrice,
                                competitorServer,
                                retainer.RefreshedAt, marketAt, (prices.Sales ?? [])
                                    .Where(sale => sale.IsHq == listing.IsHq && sale.PricePerUnit > 0 &&
                                        sale.SoldAt <= DateTimeOffset.UtcNow && DateTimeOffset.UtcNow - sale.SoldAt <= PriceCalculator.RequiredSaleHistoryWindow)
                                    .OrderByDescending(sale => sale.SoldAt).FirstOrDefault());
                            if (!rows.Any(existing => Key(existing) == Key(row))) rows.Add(row);
                        }
                    }
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex) { failed++; firstFailure ??= ex.Message; }
        }
        if (firstFailure is not null)
            client.DiagnosticLog?.Invoke($"Undercut check: {failed} item check(s) unavailable. First error: {firstFailure}");
        return (rows, $"Last check {DateTimeOffset.Now:HH:mm:ss} · {rows.Count} undercut listing(s) · {failed} item check(s) unavailable. Checks repeat every 60 seconds.");
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true; ManualWatching = WatchingWithSniper = false; pending = null;
        var failures = new ShutdownSequence().Run(("Scan cancellation", () => scanCancellation?.Cancel()),
            ("Lifetime cancellation", lifetime.Cancel), ("Scan disposal", () => scanCancellation?.Dispose()),
            ("Lifetime disposal", lifetime.Dispose));
        if (failures.Count > 0) throw new AggregateException(failures.Select(x => x.Error));
    }
}
