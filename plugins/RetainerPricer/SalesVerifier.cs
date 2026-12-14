using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace RetainerPricer;

/// <summary>
/// Compares recorded sales with Universalis sale history. A sale bought by one buyer can end up recorded under several
/// retainers; Universalis lists each purchase once. Only sales Universalis does show are checked: when it holds k matching
/// purchases (item, quality, quantity, buyer, within two minutes) and k+n are recorded, the n extra copies are reported.
/// Sales missing from Universalis are left alone, since it only knows sales someone uploaded.
/// </summary>
internal static class SalesVerifier
{
    internal sealed record Result(IReadOnlyList<RetainerSaleRecord> Extras, int Checked, int Confirmed, string? Error);

    private static readonly HttpClient Client = new(new HttpClientHandler
    {
        AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
    }) { Timeout = TimeSpan.FromSeconds(20) };

    private sealed record Entry(bool Hq, uint Quantity, string Buyer, long Timestamp);

    public static async Task<Result> CheckAsync(IReadOnlyList<RetainerSaleRecord> sales, TimeSpan window, CancellationToken ct)
    {
        var since = DateTimeOffset.UtcNow - window;
        var records = sales.Where(sale => sale.SoldAt is { } at && at >= since && !string.IsNullOrEmpty(sale.Buyer) && sale.WorldId != 0).ToList();
        if (records.Count == 0) return new([], 0, 0, null);
        var extras = new List<RetainerSaleRecord>();
        var confirmed = 0;
        try
        {
            foreach (var world in records.GroupBy(sale => sale.WorldId))
            {
                var history = new Dictionary<uint, List<Entry>>();
                var ids = world.Select(sale => sale.ItemId).Distinct().ToList();
                for (var start = 0; start < ids.Count; start += 50)
                {
                    var chunk = ids.Skip(start).Take(50).ToList();
                    var url = $"https://universalis.app/api/v2/history/{world.Key}/{string.Join(',', chunk)}?entriesToReturn=999&entriesWithin={(long)(window.TotalSeconds + 86400)}";
                    using var request = new HttpRequestMessage(HttpMethod.Get, url);
                    request.Headers.UserAgent.ParseAdd("RetainerPricer");
                    using var response = await Client.SendAsync(request, ct).ConfigureAwait(false);
                    response.EnsureSuccessStatusCode();
                    using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
                    if (chunk.Count == 1) history[chunk[0]] = Read(doc.RootElement);
                    else if (doc.RootElement.TryGetProperty("items", out var items))
                        foreach (var item in items.EnumerateObject())
                            if (uint.TryParse(item.Name, out var id)) history[id] = Read(item.Value);
                    await Task.Delay(250, ct).ConfigureAwait(false);
                }

                foreach (var group in world.GroupBy(sale => (sale.ItemId, sale.IsHq, sale.Quantity, sale.Buyer,
                             Minute: sale.SoldAt!.Value.ToUnixTimeSeconds() / 60)))
                {
                    var key = group.Key;
                    var at = key.Minute * 60;
                    if (!history.TryGetValue(key.ItemId, out var entries) || entries.Count == 0) continue;
                    // At the oldest end of what Universalis holds, an upload may have cut a group of purchases in half.
                    if (at <= entries.Min(entry => entry.Timestamp) + 300) continue;
                    var known = entries.Count(entry => entry.Hq == key.IsHq && entry.Quantity == key.Quantity &&
                        entry.Buyer == key.Buyer && Math.Abs(entry.Timestamp - at) <= 120);
                    if (known == 0) continue;
                    var list = group.ToList();
                    confirmed += Math.Min(known, list.Count);
                    // Universalis keeps one row for identical purchases in the same second, so several retainers' own
                    // Sale History rows at that exact second are separate sales, not duplicates.
                    known += MergedSameSecond(list, second => entries.Count(entry => entry.Hq == key.IsHq &&
                        entry.Quantity == key.Quantity && entry.Buyer == key.Buyer && entry.Timestamp == second));
                    if (list.Count <= known) continue;
                    // Keep records the plugin saw sell itself; drop history-only copies first.
                    extras.AddRange(list.OrderBy(sale => SalesDuplicates.IsImportOnly(sale) ? 1 : 0).Skip(known));
                }
            }
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { return new(extras, records.Count, confirmed, $"Universalis could not be read: {ex.Message}"); }
        return new(extras, records.Count, confirmed, null);
    }

    /// <summary>Sales Universalis likely merged: per exact second, Sale History rows from more than one retainer beyond
    /// the rows Universalis shows for that second.</summary>
    internal static int MergedSameSecond(IEnumerable<RetainerSaleRecord> group, Func<long, int> universalisRowsAt) =>
        group.Where(sale => !sale.FromGameMessage && sale.RetainerId != 0 && sale.SoldAt != null)
            .GroupBy(sale => sale.SoldAt!.Value.ToUnixTimeSeconds())
            .Where(second => second.Select(sale => sale.RetainerId).Distinct().Count() > 1)
            .Sum(second => Math.Max(0, second.Count() - Math.Max(1, universalisRowsAt(second.Key))));

    private static List<Entry> Read(JsonElement item)
    {
        var list = new List<Entry>();
        if (!item.TryGetProperty("entries", out var entries)) return list;
        foreach (var entry in entries.EnumerateArray())
            list.Add(new(entry.TryGetProperty("hq", out var hq) && hq.GetBoolean(),
                entry.TryGetProperty("quantity", out var quantity) ? quantity.GetUInt32() : 0,
                entry.TryGetProperty("buyerName", out var buyer) ? buyer.GetString() ?? "" : "",
                entry.TryGetProperty("timestamp", out var time) ? time.GetInt64() : 0));
        return list;
    }
}
