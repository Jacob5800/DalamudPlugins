using AchievementProgress;

var passed = 0;
void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException("FAIL: " + message);
    passed++;
}

var now = new DateTime(2026, 12, 6, 12, 0, 0, DateTimeKind.Utc);
AchievementInfo A(uint id, string name, uint category, uint kind = 1, uint? target = 100, int order = 0) =>
    new(id, name, $"Do {name}", category, $"Cat{category}", kind, $"Kind{kind}", 10, order, target, target is not null);

var all = new[]
{
    A(1, "Ninety", 10), A(2, "Fifty", 10), A(3, "Done", 10), A(4, "NearNoCounts", 20, 2),
    A(5, "EightyFive", 20, 2), A(6, "Single", 20, 2, target: null), A(7, "FullButNotFlagged", 30),
    A(8, "AlsoNinety", 30, order: -1),
};
var progress = new Dictionary<uint, ProgressRecord>
{
    [1] = new() { Current = 90, Max = 100, ObservedUtc = now.AddHours(-1) },
    [2] = new() { Current = 50, Max = 100, ObservedUtc = now.AddHours(-48) },
    [3] = new() { Current = 100, Max = 100, ObservedUtc = now },
    [5] = new() { Current = 85, Max = 100, ObservedUtc = now },
    [7] = new() { Current = 100, Max = 100, ObservedUtc = now },
    [8] = new() { Current = 9, Max = 10, ObservedUtc = now },
};
bool IsComplete(uint id) => id == 3;
bool IsNear(uint id) => id is 4 or 1;

// Threshold, completion and default sort (percent desc, then fewer left, then game order).
var rows = ProgressQuery.Build(all, progress, IsComplete, IsNear, new ProgressFilter());
Check(rows.Select(r => r.Info.Id).SequenceEqual(new uint[] { 8, 1, 5, 4 }),
    "default list should be 8 (90%, 1 left), 1 (90%, 10 left), 5, then near pick 4 without counts; got " + string.Join(",", rows.Select(r => r.Info.Id)));
Check(rows.All(r => r.Info.Id != 2), "50% is below the 80% default threshold");
Check(rows.All(r => r.Info.Id != 3), "completed achievement excluded");
Check(rows.All(r => r.Info.Id != 7), "progress at max excluded even before the completion list updates");
Check(rows.Single(r => r.Info.Id == 4).Progress is null && rows.Single(r => r.Info.Id == 4).GameNearCompletion, "near pick shown without counts");

rows = ProgressQuery.Build(all, progress, IsComplete, IsNear, new ProgressFilter { IncludeNearCompletionWithoutCounts = false });
Check(rows.All(r => r.Info.Id != 4), "near pick without counts hidden when the option is off");

rows = ProgressQuery.Build(all, progress, IsComplete, IsNear, new ProgressFilter { MinPercent = 0 });
Check(rows.Any(r => r.Info.Id == 2), "0% threshold shows 50%");

// Filters.
rows = ProgressQuery.Build(all, progress, IsComplete, IsNear, new ProgressFilter { KindId = 2 });
Check(rows.Select(r => r.Info.Id).OrderBy(x => x).SequenceEqual(new uint[] { 4, 5 }), "kind filter");
rows = ProgressQuery.Build(all, progress, IsComplete, IsNear, new ProgressFilter { CategoryId = 30 });
Check(rows.Select(r => r.Info.Id).SequenceEqual(new uint[] { 8 }), "category filter");
rows = ProgressQuery.Build(all, progress, IsComplete, IsNear, new ProgressFilter { ExcludedCategories = new HashSet<uint> { 10 } });
Check(rows.All(r => r.Info.CategoryId != 10), "excluded categories hidden");
rows = ProgressQuery.Build(all, progress, IsComplete, IsNear, new ProgressFilter { Search = "eighty" });
Check(rows.Select(r => r.Info.Id).SequenceEqual(new uint[] { 5 }), "search by name, case-insensitive");
rows = ProgressQuery.Build(all, progress, IsComplete, IsNear, new ProgressFilter { Search = "cat30" });
Check(rows.Select(r => r.Info.Id).SequenceEqual(new uint[] { 8 }), "search by category name");
rows = ProgressQuery.Build(all, progress, IsComplete, IsNear, new ProgressFilter { MaxRows = 2 });
Check(rows.Count == 2 && rows[0].Info.Id == 8, "max rows keeps the top rows");

// Sorting.
rows = ProgressQuery.Build(all, progress, IsComplete, IsNear, new ProgressFilter { Sort = SortColumn.Remaining, Descending = false });
Check(rows[0].Info.Id == 8 && rows[^1].Info.Id == 4, "remaining ascending: 1 left first, unknown last");
rows = ProgressQuery.Build(all, progress, IsComplete, IsNear, new ProgressFilter { Sort = SortColumn.Name, Descending = false });
Check(rows.Select(r => r.Info.Name).SequenceEqual(rows.Select(r => r.Info.Name).OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase)), "name ascending");
rows = ProgressQuery.Build(all, progress, IsComplete, IsNear, new ProgressFilter { Sort = SortColumn.Percent, Descending = false });
Check(rows[0].Info.Id == 4, "percent ascending puts unknown first");

// Percent math.
Check(new ProgressRecord { Current = 1, Max = 3 }.Percent is > 33.3 and < 33.4, "percent 1/3");
Check(new ProgressRecord { Current = 5, Max = 0 }.Percent == 0, "zero max is 0%");
Check(new ProgressRecord { Current = 12, Max = 10 }.Percent == 100, "percent capped at 100");

// Scan order: near picks first, counters only, stale or unknown, enabled categories, best known first.
var scan = ProgressQuery.ScanOrder(all, progress, IsComplete, IsNear, new HashSet<uint>(), full: true, TimeSpan.FromHours(24), now);
Check(scan.Take(2).OrderBy(x => x).SequenceEqual(new uint[] { 1, 4 }), "near picks first (even when fresh)");
Check(scan.Skip(2).SequenceEqual(new uint[] { 2 }), "full scan adds only stale counter achievements: got " + string.Join(",", scan));
var quick = ProgressQuery.ScanOrder(all, progress, IsComplete, IsNear, new HashSet<uint>(), full: false, TimeSpan.FromHours(24), now);
Check(quick.OrderBy(x => x).SequenceEqual(new uint[] { 1, 4 }), "quick scan is near picks only");
var empty = new Dictionary<uint, ProgressRecord>();
scan = ProgressQuery.ScanOrder(all, empty, IsComplete, _ => false, new HashSet<uint> { 30 }, full: true, TimeSpan.FromHours(24), now);
Check(scan.OrderBy(x => x).SequenceEqual(new uint[] { 1, 2, 4, 5 }), "no saved data: every incomplete counter in enabled categories; got " + string.Join(",", scan));
Check(!scan.Contains(6u), "single-step achievements are not scanned");
scan = ProgressQuery.ScanOrder(all, progress, IsComplete, _ => false, new HashSet<uint>(), full: true, TimeSpan.Zero, now);
Check(scan.Take(2).OrderBy(x => x).SequenceEqual(new uint[] { 1, 8 }) && scan[^1] == 4 && scan.Contains(2u) && !scan.Contains(7u), "rescan everything when stale time is 0, best percent first, finished skipped");

// Sheet classification (from real rows: type 1 "Defeat 100 enemies", type 9 quest id 66103, type 2 achievement id 144).
Check(AchievementInfo.Classify(1, 100) == (100u, true), "counter type gives a target");
Check(AchievementInfo.Classify(3, 40) == (40u, true), "level type gives a target");
Check(AchievementInfo.Classify(9, 66103) == (null, false), "quest-id type is not scanned");
Check(AchievementInfo.Classify(2, 144) == (null, true), "achievement-set type is scanned but shows no sheet target");
Check(AchievementInfo.Classify(1, 1) == (null, false), "one-step achievement is not scanned");
Check(AchievementInfo.Classify(0, 0) == (null, false), "no data is not scanned");

// Request pacing.
var queue = new ProgressRequestQueue { Delay = TimeSpan.FromSeconds(1), Timeout = TimeSpan.FromSeconds(5) };
queue.Enqueue(10); queue.Enqueue(11); queue.Enqueue(10);
Check(queue.Count == 2, "duplicates ignored");
Check(queue.NextToSend(now) == 10u, "first request sent");
Check(queue.NextToSend(now.AddSeconds(1)) is null, "one in flight at a time");
Check(!queue.Complete(99, now), "unrelated reply does not free the slot");
Check(queue.Complete(10, now.AddSeconds(1)), "reply frees the slot");
Check(queue.NextToSend(now.AddSeconds(1.5)) is null, "pause after a reply");
Check(queue.NextToSend(now.AddSeconds(2)) == 11u, "next request after the pause");
Check(queue.NextToSend(now.AddSeconds(6.9)) is null, "still waiting before timeout");
queue.Enqueue(12);
queue.Enqueue(13, front: true);
Check(queue.NextToSend(now.AddSeconds(7.1)) is null && queue.TimedOut == 1, "timeout frees the slot and starts the pause");
Check(queue.NextToSend(now.AddSeconds(8.2)) == 13u, "front-queued request goes first");
queue.Clear();
Check(queue.Count == 0, "clear");

Console.WriteLine($"All {passed} checks passed.");
