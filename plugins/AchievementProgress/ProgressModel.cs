namespace AchievementProgress;

/// <summary>Static achievement data from the game sheets.</summary>
public sealed record AchievementInfo(
    uint Id,
    string Name,
    string Description,
    uint CategoryId,
    string CategoryName,
    uint KindId,
    string KindName,
    int Points,
    int Order,
    /// <summary>Count needed according to the game sheet, for plain counter types only; replies from the server win.</summary>
    uint? Target = null,
    /// <summary>Has multi-step progress worth asking the server about (counters, levels, ranks, sets).</summary>
    bool Scannable = false)
{
    /// <summary>Achievement.Type values whose Data[0] is the count needed (not a quest, item or achievement id).</summary>
    public static readonly IReadOnlySet<byte> CountTypes = new HashSet<byte> { 1, 3, 5, 11, 15, 18, 21, 26, 27, 28, 29, 32 };

    /// <summary>Types whose Data[0] is a row id of another sheet, so it says nothing about progress.</summary>
    public static readonly IReadOnlySet<byte> IdTypes = new HashSet<byte> { 6, 9, 31 };

    public static (uint? Target, bool Scannable) Classify(byte type, uint data0)
    {
        if (data0 <= 1 || IdTypes.Contains(type)) return (null, false);
        return (CountTypes.Contains(type) ? data0 : null, true);
    }
}

/// <summary>Progress the game returned for one achievement.</summary>
public sealed class ProgressRecord
{
    public uint Current { get; set; }
    public uint Max { get; set; }
    public DateTime ObservedUtc { get; set; }

    public double Percent => Max == 0 ? 0 : Math.Min(100.0, Current * 100.0 / Max);
}

public enum SortColumn { Name, Category, Progress, Percent, Remaining, Points, Observed }

public sealed class ProgressFilter
{
    public string Search { get; init; } = string.Empty;
    /// <summary>0 means every kind.</summary>
    public uint KindId { get; init; }
    /// <summary>0 means every category of the kind.</summary>
    public uint CategoryId { get; init; }
    /// <summary>Categories switched off in the Categories tab.</summary>
    public IReadOnlySet<uint>? ExcludedCategories { get; init; }
    /// <summary>0 means no limit.</summary>
    public int MaxRows { get; init; }
    public double MinPercent { get; init; } = 80;
    /// <summary>Show the game's own near-completion picks even before their counts arrive.</summary>
    public bool IncludeNearCompletionWithoutCounts { get; init; } = true;
    public SortColumn Sort { get; init; } = SortColumn.Percent;
    public bool Descending { get; init; } = true;
}

public sealed record ProgressRow(AchievementInfo Info, ProgressRecord? Progress, bool GameNearCompletion)
{
    public double Percent => Progress?.Percent ?? 0;
    public long Remaining => Progress is null ? long.MaxValue : Math.Max(0L, (long)Progress.Max - Progress.Current);
}

public static class ProgressQuery
{
    /// <summary>
    /// Achievements a scan should ask the server about: the game's near-completion picks first,
    /// then (for a full scan) every incomplete counter achievement in an enabled category whose
    /// saved progress is missing or older than <paramref name="staleAfter"/>; highest known percent first.
    /// </summary>
    public static List<uint> ScanOrder(
        IEnumerable<AchievementInfo> achievements,
        IReadOnlyDictionary<uint, ProgressRecord> progress,
        Func<uint, bool> isComplete,
        Func<uint, bool> isNearCompletion,
        IReadOnlySet<uint> excludedCategories,
        bool full,
        TimeSpan staleAfter,
        DateTime nowUtc)
    {
        var near = new List<uint>();
        var rest = new List<(uint Id, double Percent)>();
        foreach (var info in achievements)
        {
            if (isComplete(info.Id)) continue;
            if (isNearCompletion(info.Id)) { near.Add(info.Id); continue; }
            if (!full || !info.Scannable || excludedCategories.Contains(info.CategoryId)) continue;
            if (progress.TryGetValue(info.Id, out var record))
            {
                if (record.Max > 0 && record.Current >= record.Max) continue;
                if (nowUtc - record.ObservedUtc < staleAfter) continue;
                rest.Add((info.Id, record.Percent));
            }
            else
            {
                rest.Add((info.Id, -1));
            }
        }

        near.AddRange(rest.OrderByDescending(r => r.Percent).ThenBy(r => r.Id).Select(r => r.Id));
        return near;
    }

    /// <summary>
    /// Incomplete achievements at or above the minimum percent, plus (optionally) the game's
    /// near-completion picks whose counts are not known yet. Completed achievements are excluded.
    /// </summary>
    public static List<ProgressRow> Build(
        IEnumerable<AchievementInfo> achievements,
        IReadOnlyDictionary<uint, ProgressRecord> progress,
        Func<uint, bool> isComplete,
        Func<uint, bool> isNearCompletion,
        ProgressFilter filter)
    {
        var search = filter.Search.Trim();
        var rows = new List<ProgressRow>();
        foreach (var info in achievements)
        {
            if (filter.KindId != 0 && info.KindId != filter.KindId) continue;
            if (filter.CategoryId != 0 && info.CategoryId != filter.CategoryId) continue;
            if (filter.ExcludedCategories is { } excluded && excluded.Contains(info.CategoryId)) continue;
            if (isComplete(info.Id)) continue;

            progress.TryGetValue(info.Id, out var record);
            var near = isNearCompletion(info.Id);
            var hasCounts = record is not null && record.Max > 0;
            if (hasCounts)
            {
                if (record!.Current >= record.Max) continue; // finished; completion bitmap not refreshed yet
                if (record.Percent < filter.MinPercent) continue;
            }
            else if (!(near && filter.IncludeNearCompletionWithoutCounts))
            {
                continue;
            }

            if (search.Length > 0 &&
                !info.Name.Contains(search, StringComparison.OrdinalIgnoreCase) &&
                !info.Description.Contains(search, StringComparison.OrdinalIgnoreCase) &&
                !info.CategoryName.Contains(search, StringComparison.OrdinalIgnoreCase))
                continue;

            rows.Add(new ProgressRow(info, hasCounts ? record : null, near));
        }

        Sort(rows, filter.Sort, filter.Descending);
        if (filter.MaxRows > 0 && rows.Count > filter.MaxRows) rows.RemoveRange(filter.MaxRows, rows.Count - filter.MaxRows);
        return rows;
    }

    public static void Sort(List<ProgressRow> rows, SortColumn column, bool descending)
    {
        Comparison<ProgressRow> primary = column switch
        {
            SortColumn.Name => (a, b) => string.Compare(a.Info.Name, b.Info.Name, StringComparison.CurrentCultureIgnoreCase),
            SortColumn.Category => (a, b) =>
            {
                var c = string.Compare(a.Info.KindName, b.Info.KindName, StringComparison.CurrentCultureIgnoreCase);
                return c != 0 ? c : string.Compare(a.Info.CategoryName, b.Info.CategoryName, StringComparison.CurrentCultureIgnoreCase);
            },
            SortColumn.Progress => (a, b) => (a.Progress?.Current ?? 0).CompareTo(b.Progress?.Current ?? 0),
            SortColumn.Remaining => (a, b) => a.Remaining.CompareTo(b.Remaining),
            SortColumn.Points => (a, b) => a.Info.Points.CompareTo(b.Info.Points),
            SortColumn.Observed => (a, b) => (a.Progress?.ObservedUtc ?? DateTime.MinValue).CompareTo(b.Progress?.ObservedUtc ?? DateTime.MinValue),
            _ => (a, b) => a.Percent.CompareTo(b.Percent),
        };

        rows.Sort((a, b) =>
        {
            var c = primary(a, b);
            if (descending) c = -c;
            if (c != 0) return c;
            // Stable, useful tie-breakers: fewer remaining first, then game order.
            c = a.Remaining.CompareTo(b.Remaining);
            if (c != 0) return c;
            c = a.Info.Order.CompareTo(b.Info.Order);
            return c != 0 ? c : a.Info.Id.CompareTo(b.Info.Id);
        });
    }
}
