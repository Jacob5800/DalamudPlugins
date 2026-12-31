using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace RetainerPricer;

/// <summary>Fetches Universalis market data and sale histories. Never uploads data or opens a live feed.</summary>
public sealed class UniversalisClient : IDisposable
{
    public Action<string>? DiagnosticLog { get; set; }
    private enum ScopeKind { World, DataCenter, Region }
    private sealed record DataCenterInfo(string Name, string Region, IReadOnlyList<uint> Worlds);

    private const int MaximumResponseBytes = 1_048_576;
    private const int MaximumHistoryResponseBytes = 32 * 1_048_576;
    private readonly System.Collections.Concurrent.ConcurrentQueue<string> sniperRequestDebug = new();
    public IReadOnlyList<string> SniperRequestDebug => sniperRequestDebug.ToArray();
    private void RecordSniperRequest(string message)
    {
        sniperRequestDebug.Enqueue($"{DateTimeOffset.Now:HH:mm:ss} {message}");
        while (sniperRequestDebug.Count > 100) sniperRequestDebug.TryDequeue(out _);
        DiagnosticLog?.Invoke(message);
    }
    internal const int HistoryEntryLimit = 100;
    private const int HistoryWindowSeconds = PriceCalculator.SaleHistoryDays * 24 * 60 * 60;
    public const int SniperHistoryEntryLimit = 750;
    private const int MaximumSniperHistoryAttempts = 2;
    private const int UniversalisRequestsPerSecond = 25;
    private static readonly TimeSpan HistoryRequestTimeout = TimeSpan.FromSeconds(60);
    private static readonly SemaphoreSlim RequestRateGate = new(1, 1);
    private static readonly SemaphoreSlim RequestConcurrencyGate = new(8, 8);
    private static long nextRequestTimestamp;
    private static readonly SemaphoreSlim HistoryBatchRateGate = new(1, 1);
    private static long nextHistoryBatchTimestamp;
    public const int SniperHistoryBatchSize = 100;
    private const int MaximumCachedItems = 512;
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(15);
    // One identifier for every request, built from the running plugin version so Universalis can tell releases apart.
    private static readonly string UserAgent = BuildUserAgent();
    private static string BuildUserAgent()
    {
        var version = typeof(UniversalisClient).Assembly.GetName().Version;
        return version is null ? "RetainerPricer" : $"RetainerPricer/{version.Major}.{version.Minor}.{Math.Max(version.Build, 0)}.{Math.Max(version.Revision, 0)}";
    }
    private readonly HttpClient client;
    private readonly bool ownsClient;
    private readonly object cacheLock = new();
    private readonly Dictionary<(string Scope, uint Item), PriceSnapshot> cache = [];
    private readonly SemaphoreSlim dataCenterRegionLock = new(1, 1);
    private IReadOnlyDictionary<string, DataCenterInfo>? dataCenters;

    public UniversalisClient() : this(new HttpClient(new HttpClientHandler
    {
        AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
    }) { Timeout = Timeout.InfiniteTimeSpan }, true) { }

    // The caller owns an injected client; useful for deterministic HTTP checks.
    public UniversalisClient(HttpClient client) : this(client, false) { }

    private UniversalisClient(HttpClient client, bool ownsClient)
    {
        this.client = client ?? throw new ArgumentNullException(nameof(client));
        this.ownsClient = ownsClient;
    }

    public async Task<PriceSnapshot> FetchAsync(uint worldId, uint itemId, CancellationToken ct = default,
        int cacheMinutes = 5, string? dataCenterName = null, bool useRegionPrices = false)
    {
        if (worldId == 0 || itemId == 0)
            throw new ArgumentException("Select a valid item and selling world before fetching prices.");
        if (dataCenterName is { Length: 0 }) dataCenterName = null;
        if (dataCenterName is { Length: > 64 } || dataCenterName?.Contains('/') == true)
            throw new ArgumentException("The home world's data-center name is invalid.");
        if (useRegionPrices && dataCenterName is null)
            throw new ArgumentException("The home world's data center is required to identify its region.");
        ct.ThrowIfCancellationRequested();

        var cacheAgeLimit = TimeSpan.FromMinutes(Math.Clamp(cacheMinutes, 0, 60));
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(RequestTimeout);
        try
        {
            string? homeRegion = null;
            string? regionalScope = null;
            if (useRegionPrices)
            {
                homeRegion = await GetRegionForDataCenterAsync(dataCenterName!, deadline.Token).ConfigureAwait(false);
                regionalScope = StringComparer.OrdinalIgnoreCase.Equals(homeRegion, "Oceania")
                    ? "Oceania (Materia)"
                    : $"{homeRegion} + Oceania (Materia)";
            }

            var scopeKey = useRegionPrices
                ? $"region:{regionalScope!.ToUpperInvariant()}:{dataCenterName!.ToUpperInvariant()}"
                : dataCenterName is null ? $"world:{worldId}" : $"dc:{dataCenterName.ToUpperInvariant()}";
            var key = (scopeKey, itemId);
            if (cacheAgeLimit > TimeSpan.Zero)
            {
                lock (cacheLock)
                {
                    if (cache.TryGetValue(key, out var cached) && cached.RetrievedAt is { } retrievedAt)
                    {
                        var age = DateTimeOffset.UtcNow - retrievedAt;
                        if (age >= TimeSpan.Zero && age <= cacheAgeLimit)
                            return cached with { WasCached = true };
                        cache.Remove(key);
                    }
                }
            }

            PriceSnapshot result;
            if (useRegionPrices)
            {
                var scopes = StringComparer.OrdinalIgnoreCase.Equals(homeRegion, "Oceania")
                    ? new[] { "Oceania" }
                    : new[] { homeRegion!, "Oceania" };
                // Require complete data from both markets so an unavailable Materia/home-region
                // response can never silently produce a misleading "lowest in region" price.
                var parts = await Task.WhenAll(scopes.Select(region =>
                    FetchScopeAsync(worldId, itemId, ScopeKind.Region, region, deadline.Token))).ConfigureAwait(false);
                result = CombineRegions(worldId, itemId, dataCenterName!, regionalScope!, parts);
            }
            else
            {
                var kind = dataCenterName is null ? ScopeKind.World : ScopeKind.DataCenter;
                var scopeName = dataCenterName ?? worldId.ToString(CultureInfo.InvariantCulture);
                result = await FetchScopeAsync(worldId, itemId, kind, scopeName, deadline.Token).ConfigureAwait(false);
            }

            result = result with { RetrievedAt = DateTimeOffset.UtcNow, WasCached = false };
            lock (cacheLock)
            {
                if (!cache.ContainsKey(key) && cache.Count >= MaximumCachedItems)
                {
                    var oldestKey = cache.MinBy(entry => entry.Value.RetrievedAt ?? DateTimeOffset.MinValue).Key;
                    cache.Remove(oldestKey);
                }
                cache[key] = result;
            }
            return result;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new InvalidOperationException("Universalis did not respond in time. Try again later.");
        }
        catch (HttpRequestException ex)
        {
            throw new InvalidOperationException("Could not reach Universalis. Check your connection and try again.", ex);
        }
        catch (IOException ex)
        {
            throw new InvalidOperationException("The Universalis response was interrupted. Fetch prices again.", ex);
        }
    }

    internal async Task<SniperMarketScope> ResolveSniperMarketScopeAsync(MarketWorld world,
        bool useDataCenter, bool useRegion, CancellationToken ct = default)
    {
        if (world.WorldId == 0) throw new ArgumentException("Select a valid home world before watching listings.");
        if (!useRegion && !useDataCenter)
            return new SniperMarketScope(world.Name, [new SniperHistoryScope(
                world.WorldId.ToString(CultureInfo.InvariantCulture), SniperHistoryScopeKind.World)], [world.WorldId],
                new Dictionary<uint, string>());

        if (string.IsNullOrWhiteSpace(world.DataCenterName))
            throw new InvalidOperationException("Could not identify your home world's Data Center for the selected Sniper scope.");

        var centers = await GetDataCentersAsync(ct).ConfigureAwait(false);
        if (!centers.TryGetValue(world.DataCenterName, out var homeCenter))
            throw new InvalidOperationException($"Universalis could not map the home Data Center '{world.DataCenterName}'.");

        if (!useRegion)
        {
            return new SniperMarketScope($"{homeCenter.Name} Data Center",
                [new SniperHistoryScope(homeCenter.Name, SniperHistoryScopeKind.DataCenter)],
                homeCenter.Worlds.Distinct().ToArray(), new Dictionary<uint, string>());
        }

        var matchingCenters = centers.Values.Where(center =>
                StringComparer.OrdinalIgnoreCase.Equals(center.Region, homeCenter.Region))
            .ToArray();
        var historyRegions = new[] { homeCenter.Region };
        var worldIds = matchingCenters.SelectMany(center => center.Worlds).Distinct().ToArray();
        var worldDataCenterNames = matchingCenters
            .SelectMany(center => center.Worlds.Distinct().Select(worldId => (WorldId: worldId, center.Name)))
            .ToDictionary(entry => entry.WorldId, entry => entry.Name);
        if (worldIds.Length == 0)
            throw new InvalidOperationException($"Universalis returned no worlds for the {homeCenter.Region} region scope.");
        var label = $"{homeCenter.Region} region";
        return new SniperMarketScope(label,
            historyRegions.Select(region => new SniperHistoryScope(region, SniperHistoryScopeKind.Region)).ToArray(),
            worldIds, worldDataCenterNames);
    }

    internal async Task<IReadOnlyDictionary<uint, TooltipMarketData>> FetchTooltipBatchAsync(uint worldId, IReadOnlyList<uint> ids, CancellationToken ct)
    {
        if (ids.Count is < 1 or > 50) throw new ArgumentException("Tooltip batches require 1–50 items.");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(RequestTimeout);
        var json = await RequestJsonAsync($"aggregated/{worldId}/{string.Join(',', ids)}", worldId.ToString(), deadline.Token).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("results", out var rows) || rows.ValueKind != JsonValueKind.Array)
            throw new InvalidOperationException("Invalid tooltip aggregate response.");
        var result = new Dictionary<uint, TooltipMarketData>();
        foreach (var row in rows.EnumerateArray())
        {
            if (!row.TryGetProperty("itemId", out var id) || !id.TryGetUInt32(out var itemId) || !ids.Contains(itemId)) continue;
            DateTimeOffset? upload = null;
            if (row.TryGetProperty("worldUploadTimes", out var uploads) && uploads.ValueKind == JsonValueKind.Array)
                foreach (var entry in uploads.EnumerateArray())
                    if (entry.TryGetProperty("worldId", out var world) && world.GetUInt32() == worldId && entry.TryGetProperty("timestamp", out var stamp) && stamp.TryGetInt64(out var ms) && ms > 0)
                        upload = DateTimeOffset.FromUnixTimeMilliseconds(ms);
            TooltipQuality Read(string name)
            {
                if (!row.TryGetProperty(name, out var quality)) return new(null, null, null, null, null);
                JsonElement? Market(string field) => quality.TryGetProperty(field, out var data) && data.TryGetProperty("world", out var market) && market.ValueKind == JsonValueKind.Object ? market : null;
                decimal? Number(JsonElement? value, string field) => value is { } v && v.TryGetProperty(field, out var n) && n.TryGetDecimal(out var amount) ? amount : null;
                var last = Market("recentPurchase");
                DateTimeOffset? sold = last is { } sale && sale.TryGetProperty("timestamp", out var time) && time.TryGetInt64(out var stamp) && stamp > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(stamp) : null;
                return new(Number(Market("minListing"), "price"), upload, Number(last, "price"), sold, Number(Market("dailySaleVelocity"), "quantity"));
            }
            result[itemId] = new(Read("nq"), Read("hq"));
        }
        return result;
    }

    internal async Task<IReadOnlyDictionary<(uint ItemId, bool IsHq), decimal>> FetchSniperCachedPricesAsync(
        SniperHistoryScope scope, IReadOnlyList<uint> ids, CancellationToken ct, Action<uint>? oneGilCandidate = null)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(RequestTimeout);
        var started = Stopwatch.GetTimestamp();
        byte[] json;
        try { json = await RequestJsonAsync($"aggregated/{Uri.EscapeDataString(scope.Name)}/{string.Join(',', ids)}", scope.Name, deadline.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) { RecordSniperRequest($"Sniper cache failed: scope={scope.Name}; ids={string.Join(',', ids)}; elapsedSeconds={Stopwatch.GetElapsedTime(started).TotalSeconds:F2}; error={ex.Message}"); throw; }
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("results", out var rows) || rows.ValueKind != JsonValueKind.Array)
            throw new InvalidOperationException("Universalis returned malformed cached aggregates.");
        var result = new Dictionary<(uint, bool), decimal>();
        var scopeKey = scope.Kind == SniperHistoryScopeKind.World ? "world" : scope.Kind == SniperHistoryScopeKind.DataCenter ? "dc" : "region";
        foreach (var row in rows.EnumerateArray())
        {
            if (!row.TryGetProperty("itemId", out var id) || !id.TryGetUInt32(out var itemId) || !ids.Contains(itemId)) continue;
            foreach (var quality in new[] { (Name: "nq", Hq: false), (Name: "hq", Hq: true) })
            {
                if (!row.TryGetProperty(quality.Name, out var q)) continue;
                if (q.TryGetProperty("minListing", out var minimum) && minimum.TryGetProperty(scopeKey, out var lowest) &&
                    lowest.TryGetProperty("price", out var minimumPrice) && minimumPrice.TryGetDecimal(out var minValue) && minValue == 1)
                    oneGilCandidate?.Invoke(itemId);
                if (q.TryGetProperty("averageSalePrice", out var avg) && avg.TryGetProperty(scopeKey, out var market) &&
                    market.TryGetProperty("price", out var price) && price.TryGetDecimal(out var value) && value > 0)
                    result[(itemId, quality.Hq)] = value;
            }
        }
        RecordSniperRequest($"Sniper cache success: scope={scope.Name}; ids={string.Join(',', ids)}; returnedQualityReferences={result.Count}; elapsedSeconds={Stopwatch.GetElapsedTime(started).TotalSeconds:F2}");
        return result;
    }

    internal Task<IReadOnlyDictionary<uint, IReadOnlyList<MarketListing>>> FetchExistingOneGilAsync(SniperHistoryScope scope, IReadOnlyList<uint> itemIds, uint homeWorldId, CancellationToken ct)
        => FetchExistingListingsAsync(scope, itemIds, homeWorldId, ct, oneGilOnly: true);

    internal async Task<IReadOnlyDictionary<uint, IReadOnlyList<MarketListing>>> FetchExistingListingsAsync(SniperHistoryScope scope, IReadOnlyList<uint> itemIds, uint homeWorldId, CancellationToken ct, bool oneGilOnly = false)
    {
        if (itemIds.Count is 0 or > 100) throw new ArgumentException("Existing listing batches must contain 1 to 100 items.");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(RequestTimeout);
        var started = Stopwatch.GetTimestamp();
        var ids = string.Join(',', itemIds);
        try
        {
            var fields = itemIds.Count == 1 ? "itemID,worldID,dcName,regionName,listings.pricePerUnit,listings.quantity,listings.hq,listings.worldID" : "itemIDs,worldID,dcName,regionName,items.itemID,items.listings.pricePerUnit,items.listings.quantity,items.listings.hq,items.listings.worldID,unresolvedItems";
            var json = await RequestJsonAsync($"{Uri.EscapeDataString(scope.Name)}/{ids}?listings=100&entries=0&fields={fields}", scope.Name, deadline.Token, 8 * 1024 * 1024).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var scopeProperty = scope.Kind == SniperHistoryScopeKind.World ? "worldID" : scope.Kind == SniperHistoryScopeKind.DataCenter ? "dcName" : "regionName";
            if (!root.TryGetProperty(scopeProperty, out var returnedScope) ||
                (scope.Kind == SniperHistoryScopeKind.World
                    ? !returnedScope.TryGetUInt32(out var returnedWorld) || returnedWorld != homeWorldId
                    : returnedScope.ValueKind != JsonValueKind.String || !StringComparer.OrdinalIgnoreCase.Equals(returnedScope.GetString(), scope.Name)))
                throw new InvalidOperationException("Existing listings belong to a different market scope.");
            var results = new Dictionary<uint, IReadOnlyList<MarketListing>>();
            foreach (var itemId in itemIds)
            {
                var item = root;
                if (itemIds.Count > 1 && (!root.TryGetProperty("items", out var items) || !items.TryGetProperty(itemId.ToString(CultureInfo.InvariantCulture), out item))) continue;
                if (!item.TryGetProperty("itemID", out var id) || !id.TryGetUInt32(out var returnedId) || returnedId != itemId ||
                    !item.TryGetProperty("listings", out var listings) || listings.ValueKind != JsonValueKind.Array) continue;
                var offers = new List<MarketListing>();
                foreach (var listing in listings.EnumerateArray())
                    if (listing.TryGetProperty("pricePerUnit", out var price) && price.TryGetUInt32(out var gil) && gil > 0 && (!oneGilOnly || gil == 1) &&
                        listing.TryGetProperty("quantity", out var quantity) && quantity.TryGetUInt32(out var count) && count > 0 &&
                        listing.TryGetProperty("hq", out var hq) && hq.ValueKind is JsonValueKind.True or JsonValueKind.False)
                    {
                        var worldId = scope.Kind == SniperHistoryScopeKind.World ? homeWorldId :
                            listing.TryGetProperty("worldID", out var world) && world.TryGetUInt32(out var worldValue) ? worldValue : 0;
                        if (worldId != 0) offers.Add(new MarketListing(itemId, hq.GetBoolean(), gil, count, 0, WorldId: worldId));
                    }
                results[itemId] = offers;
            }
            if (root.TryGetProperty("unresolvedItems", out var unresolved) && unresolved.ValueKind == JsonValueKind.Array)
                foreach (var id in unresolved.EnumerateArray())
                    if (oneGilOnly && id.TryGetUInt32(out var itemId) && itemIds.Contains(itemId)) results.TryAdd(itemId, []);
            RecordSniperRequest($"Sniper existing {(oneGilOnly ? "1-gil" : "selected-item")} success: scope={scope.Name}; ids={ids}; requested={itemIds.Count}; returned={results.Count}; confirmedListings={results.Values.Sum(offers => offers.Count)}; elapsedSeconds={Stopwatch.GetElapsedTime(started).TotalSeconds:F2}");
            return results;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) { RecordSniperRequest($"Sniper existing {(oneGilOnly ? "1-gil" : "selected-item")} failed: scope={scope.Name}; ids={ids}; elapsedSeconds={Stopwatch.GetElapsedTime(started).TotalSeconds:F2}; error={ex.Message}"); throw; }
    }

    internal async Task<PriceSnapshot> FetchUndercutAsync(MarketWorld world, uint itemId, int marketScope, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(RequestTimeout);
        var scope = await ResolveSniperMarketScopeAsync(world, marketScope == 1, marketScope == 2, deadline.Token).ConfigureAwait(false);
        var query = scope.HistoryScopes.Single();
        var kind = marketScope == 2 ? ScopeKind.Region : marketScope == 1 ? ScopeKind.DataCenter : ScopeKind.World;
        return await FetchScopeAsync(world.WorldId, itemId, kind, query.Name, deadline.Token).ConfigureAwait(false);
    }
    internal async Task<IReadOnlyDictionary<uint, SniperSalesSnapshot>> FetchSniperSalesBatchAsync(
        SniperHistoryScope scope, IReadOnlyList<uint> itemIds, int historyDays, uint homeWorldId,
        CancellationToken ct = default, bool slowRescan = false)
    {
        return await FetchSniperSalesBatchCoreAsync(scope, itemIds, historyDays, homeWorldId, ct, slowRescan).ConfigureAwait(false);
    }
    private async Task<IReadOnlyDictionary<uint, SniperSalesSnapshot>> FetchSniperSalesBatchCoreAsync(
        SniperHistoryScope scope, IReadOnlyList<uint> itemIds, int historyDays, uint homeWorldId,
        CancellationToken ct = default, bool slowRescan = false)
    {
        if (string.IsNullOrWhiteSpace(scope.Name) || itemIds.Count is 0 or > SniperHistoryBatchSize ||
            itemIds.Any(itemId => itemId == 0) || homeWorldId == 0)
            throw new ArgumentException($"Select a valid market scope, 1 to {SniperHistoryBatchSize} items, and a home world before fetching sales history.");
        historyDays = Math.Clamp(historyDays, 0, 14);
        var itemIdsPath = string.Join(',', itemIds.Distinct());
        var historyWindowSeconds = historyDays == 0 ? DateTimeOffset.UtcNow.ToUnixTimeSeconds() : historyDays * 24L * 60 * 60;
        var escapedScope = Uri.EscapeDataString(scope.Name);
        var path = $"history/{escapedScope}/{itemIdsPath}?entriesToReturn={SniperHistoryEntryLimit}&entriesWithin={historyWindowSeconds}";
        Exception? lastRetryFailure = null;
        for (var attempt = 1; ; attempt++)
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(HistoryRequestTimeout);
            var requestStartedAt = Stopwatch.GetTimestamp();
            try
            {
                var json = await RequestHistoryJsonAsync(path, deadline.Token).ConfigureAwait(false);
                var parsed = ParseSniperSalesBatch(json, scope, homeWorldId, itemIds, historyDays, DateTimeOffset.UtcNow);
                RecordSniperRequest($"Sniper history success: scope={scope.Name}; ids={itemIdsPath}; requested={itemIds.Count}; returned={parsed.Count}; historyDays={historyDays}; attempt={attempt}; elapsedSeconds={Stopwatch.GetElapsedTime(requestStartedAt).TotalSeconds:F2}");
                return parsed;
            }
            catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
            {
                RecordSniperRequest($"Sniper history request failed: scope={scope.Name}; ids={itemIdsPath}; items={itemIds.Count}; historyDays={historyDays}; entryLimit={SniperHistoryEntryLimit}; attempt={attempt}/{MaximumSniperHistoryAttempts}; elapsedSeconds={Stopwatch.GetElapsedTime(requestStartedAt).TotalSeconds:F2}; error={ex.GetType().Name}: {ex.Message}");
                if (attempt >= MaximumSniperHistoryAttempts)
                    throw new InvalidOperationException("Universalis sales history did not respond in time after a retry.", lastRetryFailure ?? ex);
                lastRetryFailure = ex;
            }
            catch (HttpRequestException ex) when (IsTransientHistoryFailure(ex) && attempt < MaximumSniperHistoryAttempts)
            {
                RecordSniperRequest($"Sniper history request failed: scope={scope.Name}; ids={itemIdsPath}; items={itemIds.Count}; historyDays={historyDays}; entryLimit={SniperHistoryEntryLimit}; attempt={attempt}/{MaximumSniperHistoryAttempts}; elapsedSeconds={Stopwatch.GetElapsedTime(requestStartedAt).TotalSeconds:F2}; error={ex.GetType().Name}: {ex.Message}");
                // Universalis history requests can be slow or have their connection interrupted,
                // especially for regional batches. Retry once without abandoning the entire batch.
                lastRetryFailure = ex;
            }
            catch (HttpRequestException ex) when (IsTransientHistoryFailure(ex))
            {
                RecordSniperRequest($"Sniper history request failed: scope={scope.Name}; ids={itemIdsPath}; items={itemIds.Count}; historyDays={historyDays}; entryLimit={SniperHistoryEntryLimit}; attempt={attempt}/{MaximumSniperHistoryAttempts}; elapsedSeconds={Stopwatch.GetElapsedTime(requestStartedAt).TotalSeconds:F2}; error={ex.GetType().Name}: {ex.Message}");
                if (ex.StatusCode is { } statusCode)
                    throw new InvalidOperationException($"Universalis sales history returned HTTP {(int)statusCode} after a retry.", ex);
                throw new InvalidOperationException("Could not reach Universalis sales history after a retry.", ex);
            }
            catch (HttpRequestException ex)
            {
                RecordSniperRequest($"Sniper history request failed: scope={scope.Name}; ids={itemIdsPath}; items={itemIds.Count}; historyDays={historyDays}; entryLimit={SniperHistoryEntryLimit}; attempt={attempt}/{MaximumSniperHistoryAttempts}; elapsedSeconds={Stopwatch.GetElapsedTime(requestStartedAt).TotalSeconds:F2}; error={ex.GetType().Name}: {ex.Message}");
                throw new InvalidOperationException("Could not reach Universalis sales history.", ex);
            }
            catch (IOException ex) when (attempt < MaximumSniperHistoryAttempts)
            {
                RecordSniperRequest($"Sniper history request failed: scope={scope.Name}; ids={itemIdsPath}; items={itemIds.Count}; historyDays={historyDays}; entryLimit={SniperHistoryEntryLimit}; attempt={attempt}/{MaximumSniperHistoryAttempts}; elapsedSeconds={Stopwatch.GetElapsedTime(requestStartedAt).TotalSeconds:F2}; error={ex.GetType().Name}: {ex.Message}");
                // Retry interrupted response reads once; user cancellation still propagates above.
                lastRetryFailure = ex;
            }
            catch (IOException ex)
            {
                RecordSniperRequest($"Sniper history request failed: scope={scope.Name}; ids={itemIdsPath}; items={itemIds.Count}; historyDays={historyDays}; entryLimit={SniperHistoryEntryLimit}; attempt={attempt}/{MaximumSniperHistoryAttempts}; elapsedSeconds={Stopwatch.GetElapsedTime(requestStartedAt).TotalSeconds:F2}; error={ex.GetType().Name}: {ex.Message}");
                throw new InvalidOperationException("The Universalis sales-history response was interrupted after a retry.", ex);
            }

            finally
            {
                if (slowRescan) await Task.Delay(TimeSpan.FromSeconds(5), ct).ConfigureAwait(false);
            }
            if (!slowRescan) await Task.Delay(TimeSpan.FromSeconds(attempt), ct).ConfigureAwait(false);
        }
    }

    private static bool IsTransientHistoryFailure(HttpRequestException exception) =>
        exception.StatusCode is null or HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests ||
        exception.StatusCode is { } statusCode && (int)statusCode >= 500;

    private async Task<byte[]> RequestHistoryJsonAsync(string path, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://universalis.app/api/v2/{path}");
        request.Headers.UserAgent.ParseAdd(UserAgent);
        request.Headers.Accept.ParseAdd("application/json");
        await RequestConcurrencyGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await WaitForHistoryBatchSlotAsync(ct).ConfigureAwait(false);
            await WaitForRequestSlotAsync(ct).ConfigureAwait(false);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.TooManyRequests ||
                response.StatusCode == HttpStatusCode.RequestTimeout || (int)response.StatusCode >= 500)
                throw new HttpRequestException($"Universalis temporarily returned HTTP {(int)response.StatusCode} for sales history.", null, response.StatusCode);
            if (response.StatusCode == HttpStatusCode.NotFound)
                throw new InvalidOperationException("Universalis has no sales history for this item batch and world.");
            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException($"Universalis returned HTTP {(int)response.StatusCode} for sales history.");
            if (response.Content.Headers.ContentLength > MaximumHistoryResponseBytes)
                throw new InvalidOperationException("Universalis returned too much sales history for this item batch.");

            await using var source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var buffer = new MemoryStream();
            var chunk = new byte[16_384];
            while (true)
            {
                var read = await source.ReadAsync(chunk, ct).ConfigureAwait(false);
                if (read == 0) break;
                if (buffer.Length + read > MaximumHistoryResponseBytes)
                    throw new InvalidOperationException("Universalis returned too much sales history for this item batch.");
                buffer.Write(chunk, 0, read);
            }
            return buffer.ToArray();
        }
        finally
        {
            Interlocked.Exchange(ref nextHistoryBatchTimestamp, Stopwatch.GetTimestamp() + Stopwatch.Frequency + Stopwatch.Frequency / 100);
            RequestConcurrencyGate.Release();
        }
    }

    private static IReadOnlyDictionary<uint, SniperSalesSnapshot> ParseSniperSalesBatch(
        byte[] json, SniperHistoryScope scope, uint homeWorldId, IReadOnlyList<uint> itemIds,
        int historyDays, DateTimeOffset retrievedAt)
    {
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 32 });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new InvalidOperationException("Universalis returned unusable sales history.");
            var scopeProperty = scope.Kind switch
            {
                SniperHistoryScopeKind.World => "worldID",
                SniperHistoryScopeKind.DataCenter => "dcName",
                _ => "regionName",
            };
            if (scope.Kind == SniperHistoryScopeKind.World)
            {
                if (!root.TryGetProperty(scopeProperty, out var returnedWorld) ||
                    !returnedWorld.TryGetUInt32(out var parsedWorld) ||
                    !StringComparer.Ordinal.Equals(parsedWorld.ToString(CultureInfo.InvariantCulture), scope.Name))
                    throw new InvalidOperationException("Universalis sales history belongs to another world.");
            }
            else if (!root.TryGetProperty(scopeProperty, out var returnedScope) || returnedScope.ValueKind != JsonValueKind.String ||
                     !StringComparer.OrdinalIgnoreCase.Equals(returnedScope.GetString(), scope.Name))
                throw new InvalidOperationException("Universalis sales history does not match the selected market scope.");

            var results = new Dictionary<uint, SniperSalesSnapshot>();
            if (root.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Object)
            {
                foreach (var itemId in itemIds.Distinct())
                {
                    if (!items.TryGetProperty(itemId.ToString(CultureInfo.InvariantCulture), out var entryRoot) ||
                        entryRoot.ValueKind != JsonValueKind.Object ||
                        !entryRoot.TryGetProperty("entries", out var entries) || entries.ValueKind != JsonValueKind.Array)
                        continue;
                    results[itemId] = ParseSniperItem(itemId, homeWorldId, entries, retrievedAt, historyDays);
                }
            }
            else if (itemIds.Distinct().Take(2).Count() == 1 && root.TryGetProperty("entries", out var entries) &&
                     entries.ValueKind == JsonValueKind.Array)
            {
                var itemId = itemIds.Distinct().Single();
                results[itemId] = ParseSniperItem(itemId, homeWorldId, entries, retrievedAt, historyDays);
            }
            else if (itemIds.Distinct().Take(2).Count() == 1)
                throw new InvalidOperationException("Universalis returned malformed sales history.");
            // Explicit unresolved IDs mean no stored item data, not a failed HTTP request.
            if (root.TryGetProperty("unresolvedItems", out var unresolved) && unresolved.ValueKind == JsonValueKind.Array)
                foreach (var value in unresolved.EnumerateArray())
                    if (value.TryGetUInt32(out var itemId) && itemIds.Contains(itemId) && !results.ContainsKey(itemId))
                        results[itemId] = new SniperSalesSnapshot(itemId, homeWorldId, retrievedAt, [], []);
            return results;
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException("Universalis returned malformed sales history.", ex);
        }
    }

    private static SniperSalesSnapshot ParseSniperItem(uint itemId, uint homeWorldId, JsonElement entries,
        DateTimeOffset retrievedAt, int historyDays)
    {
        var minimumTimestamp = historyDays == 0 ? 1 : retrievedAt.AddDays(-historyDays).ToUnixTimeSeconds();
        var sales = new List<SniperSale>();
        foreach (var entry in entries.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object ||
                !entry.TryGetProperty("timestamp", out var timestamp) || !timestamp.TryGetInt64(out var seconds) ||
                seconds < minimumTimestamp || seconds > retrievedAt.ToUnixTimeSeconds() ||
                !entry.TryGetProperty("pricePerUnit", out var price) || !price.TryGetUInt32(out var gil) || gil == 0 ||
                !entry.TryGetProperty("hq", out var hq) || hq.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                continue;
            sales.Add(new SniperSale(gil, hq.GetBoolean(), DateTimeOffset.FromUnixTimeSeconds(seconds)));
        }

        var qualities = new List<SniperQualityBaseline>(2);
        foreach (var quality in sales.GroupBy(sale => sale.IsHq))
        {
            var ordered = quality.Select(sale => sale.PricePerUnit).OrderBy(price => price).ToArray();
            if (ordered.Length == 0) continue;
            var middle = ordered.Length / 2;
            var median = ordered.Length % 2 == 0
                ? (uint)(((ulong)ordered[middle - 1] + ordered[middle]) / 2)
                : ordered[middle];
            qualities.Add(new SniperQualityBaseline(quality.Key, ordered.Length, median));
        }
        return new SniperSalesSnapshot(itemId, homeWorldId, retrievedAt, qualities.AsReadOnly(), sales.AsReadOnly());
    }

    private async Task<string> GetRegionForDataCenterAsync(string dataCenterName, CancellationToken ct)
    {
        var centers = await GetDataCentersAsync(ct).ConfigureAwait(false);
        if (!centers.TryGetValue(dataCenterName, out var info))
            throw new InvalidOperationException($"Universalis could not map the home Data Center '{dataCenterName}' to a region.");
        return info.Region;
    }

    private async Task<IReadOnlyDictionary<string, DataCenterInfo>> GetDataCentersAsync(CancellationToken ct)
    {
        await dataCenterRegionLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (dataCenters is null)
            {
                var json = await RequestJsonAsync("data-centers", "Data Center information", ct).ConfigureAwait(false);
                try
                {
                    using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 16 });
                    if (document.RootElement.ValueKind != JsonValueKind.Array)
                        throw new InvalidOperationException("Universalis returned invalid Data Center information.");
                    var centers = new Dictionary<string, DataCenterInfo>(StringComparer.OrdinalIgnoreCase);
                    foreach (var entry in document.RootElement.EnumerateArray())
                    {
                        if (entry.ValueKind != JsonValueKind.Object ||
                            !entry.TryGetProperty("name", out var name) || name.ValueKind != JsonValueKind.String ||
                            !entry.TryGetProperty("region", out var region) || region.ValueKind != JsonValueKind.String ||
                            !entry.TryGetProperty("worlds", out var worlds) || worlds.ValueKind != JsonValueKind.Array)
                            throw new InvalidOperationException("Universalis returned incomplete Data Center information.");
                        var dcName = name.GetString();
                        var regionValue = region.GetString();
                        if (string.IsNullOrWhiteSpace(dcName) || string.IsNullOrWhiteSpace(regionValue))
                            throw new InvalidOperationException("Universalis returned incomplete Data Center information.");
                        var worldIds = worlds.EnumerateArray()
                            .Where(world => world.TryGetUInt32(out var id) && id != 0)
                            .Select(world => world.GetUInt32()).Distinct().ToArray();
                        centers[dcName] = new DataCenterInfo(dcName, regionValue, worldIds);
                    }
                    if (centers.Count == 0)
                        throw new InvalidOperationException("Universalis returned no Data Center information.");
                    dataCenters = centers;
                }
                catch (JsonException ex)
                {
                    throw new InvalidOperationException("Universalis returned malformed Data Center information.", ex);
                }
            }

            return dataCenters;
        }
        finally { dataCenterRegionLock.Release(); }
    }

    private async Task<PriceSnapshot> FetchScopeAsync(uint worldId, uint itemId, ScopeKind kind,
        string scopeName, CancellationToken ct)
    {
        // https://docs.universalis.app/ — current listings and sales in the configured history window.
        var escapedScope = Uri.EscapeDataString(scopeName);
        var json = await RequestJsonAsync($"{escapedScope}/{itemId}?entries={HistoryEntryLimit}&entriesWithin={HistoryWindowSeconds}",
            scopeName, ct).ConfigureAwait(false);
        return Parse(json, worldId, itemId, kind, scopeName);
    }

    private async Task<byte[]> RequestJsonAsync(string path, string scopeDescription, CancellationToken ct, int maximumResponseBytes = MaximumResponseBytes)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://universalis.app/api/v2/{path}");
        request.Headers.UserAgent.ParseAdd(UserAgent);
        request.Headers.Accept.ParseAdd("application/json");
        await RequestConcurrencyGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await WaitForRequestSlotAsync(ct).ConfigureAwait(false);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                var wait = response.Headers.RetryAfter?.Delta;
                var advice = wait is { TotalSeconds: > 0 }
                    ? $" Try again in {Math.Ceiling(wait.Value.TotalSeconds):N0} seconds."
                    : " Wait a moment, then try again.";
                throw new InvalidOperationException("Universalis has temporarily limited requests." + advice);
            }
            if (response.StatusCode == HttpStatusCode.NotFound)
                throw new InvalidOperationException($"Universalis has no market data for {scopeDescription}.");
            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException($"Universalis returned HTTP {(int)response.StatusCode} for {scopeDescription}. Try again later.");
            if (response.Content.Headers.ContentLength > maximumResponseBytes)
                throw new InvalidOperationException($"Universalis returned too much market data for {scopeDescription}. Try again later.");

            await using var source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var buffer = new MemoryStream();
            var chunk = new byte[16_384];
            while (true)
            {
                var read = await source.ReadAsync(chunk, ct).ConfigureAwait(false);
                if (read == 0) break;
                if (buffer.Length + read > maximumResponseBytes)
                    throw new InvalidOperationException($"Universalis returned too much market data for {scopeDescription}. Try again later.");
                buffer.Write(chunk, 0, read);
            }
            return buffer.ToArray();
        }
        finally { RequestConcurrencyGate.Release(); }
    }

    private static async Task WaitForHistoryBatchSlotAsync(CancellationToken ct)
    {
        await HistoryBatchRateGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var remaining = nextHistoryBatchTimestamp - Stopwatch.GetTimestamp();
            if (remaining > 0)
                await Task.Delay(TimeSpan.FromSeconds((double)remaining / Stopwatch.Frequency), ct).ConfigureAwait(false);
            nextHistoryBatchTimestamp = Stopwatch.GetTimestamp() + Stopwatch.Frequency + Stopwatch.Frequency / 100;
        }
        finally { HistoryBatchRateGate.Release(); }
    }
    private static async Task WaitForRequestSlotAsync(CancellationToken ct)
    {
        await RequestRateGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var now = Stopwatch.GetTimestamp();
            var remainingTicks = nextRequestTimestamp - now;
            if (remainingTicks > 0)
                await Task.Delay(TimeSpan.FromSeconds((double)remainingTicks / Stopwatch.Frequency), ct).ConfigureAwait(false);
            nextRequestTimestamp = Stopwatch.GetTimestamp() + Math.Max(1, Stopwatch.Frequency / UniversalisRequestsPerSecond);
        }
        finally { RequestRateGate.Release(); }
    }

    private static PriceSnapshot CombineRegions(uint worldId, uint itemId, string homeDataCenter,
        string regionalScope, IReadOnlyList<PriceSnapshot> snapshots)
    {
        var recentSales = snapshots.Where(snapshot => snapshot.MostRecentSaleAt.HasValue)
            .Select(snapshot => snapshot.MostRecentSaleAt!.Value).ToArray();
        return new PriceSnapshot(itemId, worldId, PriceSource.Universalis,
            snapshots.Min(snapshot => snapshot.ObservedAt), snapshots.SelectMany(snapshot => snapshot.Listings).ToArray(),
            snapshots.All(snapshot => snapshot.IsComplete), recentSales.Length == 0 ? null : recentSales.Max(),
            DataCenterName: homeDataCenter, RegionName: regionalScope,
            Sales: snapshots.SelectMany(snapshot => snapshot.Sales ?? []).ToArray());
    }

    private static PriceSnapshot Parse(byte[] json, uint worldId, uint itemId, ScopeKind scopeKind, string scopeName)
    {
        static InvalidOperationException Invalid(string detail) => new("Universalis returned unusable market data: " + detail);
        static uint UInt(JsonElement row, string property)
        {
            if (!row.TryGetProperty(property, out var value) || !value.TryGetUInt32(out var number))
                throw Invalid($"missing or invalid {property}.");
            return number;
        }
        static bool Bool(JsonElement row, string property)
        {
            if (!row.TryGetProperty(property, out var value) || value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                throw Invalid($"missing or invalid {property}.");
            return value.GetBoolean();
        }

        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 32 });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw Invalid("expected an item response.");
            if (UInt(root, "itemID") != itemId)
                throw Invalid("the item does not match the request.");
            if (scopeKind == ScopeKind.World)
            {
                if (UInt(root, "worldID") != worldId)
                    throw Invalid("the world does not match the request.");
            }
            else
            {
                var property = scopeKind == ScopeKind.DataCenter ? "dcName" : "regionName";
                if (!root.TryGetProperty(property, out var scope) || scope.ValueKind != JsonValueKind.String ||
                    !StringComparer.OrdinalIgnoreCase.Equals(scope.GetString(), scopeName))
                    throw Invalid(scopeKind == ScopeKind.DataCenter
                        ? "the data center does not match the request."
                        : "the region does not match the request.");
            }
            if (root.TryGetProperty("hasData", out var hasData) && hasData.ValueKind == JsonValueKind.False)
                throw new InvalidOperationException("Universalis has not received market data for this item and world yet.");
            if (!root.TryGetProperty("lastUploadTime", out var upload) || !upload.TryGetInt64(out var milliseconds) || milliseconds <= 0)
                throw Invalid("missing market upload time.");
            var observedAt = DateTimeOffset.FromUnixTimeMilliseconds(milliseconds);
            if (!root.TryGetProperty("listings", out var listings) || listings.ValueKind != JsonValueKind.Array)
                throw Invalid("missing listings.");
            var totalCount = UInt(root, "listingsCount");
            if (totalCount < listings.GetArrayLength()) throw Invalid("inconsistent listing count.");

            var results = new List<MarketListing>(listings.GetArrayLength());
            foreach (var listing in listings.EnumerateArray())
            {
                if (listing.ValueKind != JsonValueKind.Object) throw Invalid("invalid listing.");
                var price = UInt(listing, "pricePerUnit");
                var quantity = UInt(listing, "quantity");
                if (price is 0 or > PriceCalculator.MaximumPrice || quantity == 0) throw Invalid("invalid listing price or quantity.");
                if (listing.TryGetProperty("worldID", out var listingWorld) &&
                    (!listingWorld.TryGetUInt32(out var listingWorldId) || listingWorldId == 0 ||
                     (scopeKind == ScopeKind.World && listingWorldId != worldId)))
                    throw Invalid("a listing belongs to another market scope.");
                if (listing.TryGetProperty("itemID", out _) && UInt(listing, "itemID") != itemId)
                    throw Invalid("a listing belongs to another item.");
                // Universalis documents retainerID as optional. Keep the market response readable
                // when it is absent; PriceCalculator blocks a quote if an unknown owner could affect it.
                ulong retainerId = 0;
                if (listing.TryGetProperty("retainerID", out var retainer) && retainer.ValueKind != JsonValueKind.Null)
                {
                    var validRetainer = retainer.ValueKind switch
                    {
                        JsonValueKind.String => ulong.TryParse(retainer.GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out retainerId),
                        JsonValueKind.Number => retainer.TryGetUInt64(out retainerId),
                        _ => false,
                    };
                    if (!validRetainer || retainerId == 0) retainerId = 0;
                }
                var rowWorldId = listing.TryGetProperty("worldID", out var rowWorld) && rowWorld.TryGetUInt32(out var id)
                    ? id : scopeKind == ScopeKind.World ? worldId : 0;
                var rowWorldName = listing.TryGetProperty("worldName", out var name) && name.ValueKind == JsonValueKind.String
                    ? name.GetString() : null;
                DateTimeOffset? reviewedAt = listing.TryGetProperty("lastReviewTime", out var review) && review.TryGetInt64(out var reviewSeconds) && reviewSeconds > 0
                    ? DateTimeOffset.FromUnixTimeSeconds(reviewSeconds) : null;
                var rowRetainerName = listing.TryGetProperty("retainerName", out var retainerNameValue) && retainerNameValue.ValueKind == JsonValueKind.String
                    ? retainerNameValue.GetString() : null;
                results.Add(new MarketListing(itemId, Bool(listing, "hq"), price, quantity, retainerId, Bool(listing, "onMannequin"),
                    rowWorldId, rowWorldName, reviewedAt, rowRetainerName));
            }

            var sales = new List<MarketSale>();
            DateTimeOffset? mostRecentSaleAt = null;
            if (root.TryGetProperty("recentHistory", out var recentHistory) && recentHistory.ValueKind != JsonValueKind.Null)
            {
                if (recentHistory.ValueKind != JsonValueKind.Array)
                    throw Invalid("invalid recent sale history.");
                foreach (var sale in recentHistory.EnumerateArray())
                {
                    if (sale.ValueKind != JsonValueKind.Object || !sale.TryGetProperty("timestamp", out var timestamp)
                        || !timestamp.TryGetInt64(out var seconds) || seconds <= 0)
                        throw Invalid("invalid recent sale timestamp.");
                    var soldAt = DateTimeOffset.FromUnixTimeSeconds(seconds);
                    if (sale.TryGetProperty("pricePerUnit", out var salePrice) && salePrice.TryGetUInt32(out var saleGil) && saleGil > 0 &&
                        sale.TryGetProperty("hq", out var saleHq) && saleHq.ValueKind is JsonValueKind.True or JsonValueKind.False)
                    {
                        var saleWorldId = sale.TryGetProperty("worldID", out var saleWorld) && saleWorld.TryGetUInt32(out var id)
                            ? id : scopeKind == ScopeKind.World ? worldId : 0;
                        var saleWorldName = sale.TryGetProperty("worldName", out var name) && name.ValueKind == JsonValueKind.String
                            ? name.GetString() : null;
                        sales.Add(new MarketSale(saleHq.GetBoolean(), saleGil, saleWorldId, saleWorldName, soldAt));
                    }
                    if (mostRecentSaleAt is null || soldAt > mostRecentSaleAt.Value)
                        mostRecentSaleAt = soldAt;
                }
            }

            // Use upload age, never request completion time, to detect stale cached prices.
            return new(itemId, worldId, PriceSource.Universalis, observedAt, results.AsReadOnly(),
                totalCount == results.Count, mostRecentSaleAt,
                DataCenterName: scopeKind == ScopeKind.DataCenter ? scopeName : null,
                RegionName: scopeKind == ScopeKind.Region ? scopeName : null, Sales: sales.AsReadOnly());
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException("Universalis returned malformed JSON. Try again later.", ex);
        }
        catch (ArgumentOutOfRangeException ex)
        {
            throw new InvalidOperationException("Universalis returned an invalid market timestamp. Try again later.", ex);
        }
        catch (InvalidOperationException ex) when (!ex.Message.StartsWith("Universalis", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Universalis returned malformed market fields. Try again later.", ex);
        }
    }

    public void Dispose()
    {
        lock (cacheLock) cache.Clear();
        dataCenterRegionLock.Dispose();
        if (ownsClient) client.Dispose();
    }
}
