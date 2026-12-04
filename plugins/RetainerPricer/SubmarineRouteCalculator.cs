using System.Numerics;

namespace RetainerPricer;

/// <summary>
/// Best-EXP voyage for LevelUp: the route of 1-5 unlocked sectors on one sea, within the submersible's range, with the
/// most EXP per minute of voyage. Formulas follow SubmarineTracker (MIT, (c) 2023 Infi) as used in AutoRetainer
/// (BSD-3-Clause, (c) 2023 Puni.sh): distance = floor(|a-b| * 0.035) per leg plus each sector's survey distance;
/// time = floor(|a-b| * 3990 / (speed*100) * 60) per leg + floor(survey minutes * 7000 / (speed*100) * 60) per
/// sector + 12 h. EXP is the sectors' base EXP (the retrieval bonus is not counted).
/// </summary>
internal static class SubmarineRouteCalculator
{
    public sealed record Sector(uint Id, uint Map, Vector3 Position, uint SurveyMinutes, uint SurveyDistance, uint Exp);

    public sealed record Route(IReadOnlyList<uint> Points, double ExpPerMinute, uint Exp, TimeSpan Duration);

    private const uint FixedVoyageSeconds = 43_200;

    public static Route? Best(IReadOnlyDictionary<uint, Sector> starts, IReadOnlyList<Sector> sectors, int range, int speed)
    {
        if (speed < 1) speed = 1;
        Route? best = null;
        foreach (var group in sectors.GroupBy(sector => sector.Map))
        {
            if (!starts.TryGetValue(group.Key, out var start)) continue;
            var candidates = group.ToArray();
            var path = new Sector[5];
            var used = new bool[candidates.Length];

            // Leg costs are worked out once per sea instead of on every step of the search.
            var count = candidates.Length;
            var legDistance = new long[count + 1, count];
            var legSeconds = new long[count + 1, count];
            for (var to = 0; to < count; to++)
            {
                var survey = (long)Math.Floor(candidates[to].SurveyMinutes * 7000 / (speed * 100.0) * 60);
                for (var from = 0; from <= count; from++)
                {
                    var origin = from == count ? start : candidates[from];
                    var length = Vector3.Distance(origin.Position, candidates[to].Position);
                    legDistance[from, to] = (long)Math.Floor(length * 0.035) + candidates[to].SurveyDistance;
                    legSeconds[from, to] = (long)Math.Floor(length * 3990 / (speed * 100.0) * 60) + survey;
                }
            }

            void Walk(int depth, int fromIndex, long distance, long seconds, long exp)
            {
                for (var index = 0; index < count; index++)
                {
                    if (used[index]) continue;
                    var next = candidates[index];
                    var newDistance = distance + legDistance[fromIndex, index];
                    if (newDistance > range) continue;
                    var newSeconds = seconds + legSeconds[fromIndex, index];
                    var newExp = exp + next.Exp;
                    path[depth] = next;
                    var minutes = (newSeconds + FixedVoyageSeconds) / 60.0;
                    var score = newExp / minutes;
                    if (best is null || score > best.ExpPerMinute)
                        best = new Route(path.Take(depth + 1).Select(sector => sector.Id).ToArray(), score, (uint)newExp,
                            TimeSpan.FromSeconds(newSeconds + FixedVoyageSeconds));
                    if (depth + 1 < 5)
                    {
                        used[index] = true;
                        Walk(depth + 1, index, newDistance, newSeconds, newExp);
                        used[index] = false;
                    }
                }
            }

            Walk(0, count, 0, 0, 0);
        }
        return best;
    }

    /// <summary>
    /// The order of these sectors (all on one sea) with the shortest total distance, as AutoRetainer checks range:
    /// tries every order of up to 5 sectors (at most 120). Null when even the shortest order is out of range.
    /// </summary>
    public static IReadOnlyList<uint>? ShortestOrder(Sector start, IReadOnlyList<Sector> sectors, int range)
    {
        if (sectors.Count == 0 || sectors.Count > 5) return null;
        Sector[]? bestOrder = null;
        var bestDistance = long.MaxValue;
        var path = new Sector[sectors.Count];
        var used = new bool[sectors.Count];

        void Walk(int depth, Sector from, long distance)
        {
            if (distance >= bestDistance) return;
            if (depth == sectors.Count) { bestDistance = distance; bestOrder = (Sector[])path.Clone(); return; }
            for (var index = 0; index < sectors.Count; index++)
            {
                if (used[index]) continue;
                var next = sectors[index];
                used[index] = true;
                path[depth] = next;
                Walk(depth + 1, next, distance + Leg(from, next));
                used[index] = false;
            }
        }

        Walk(0, start, 0);
        return bestOrder is null || bestDistance > range ? null : bestOrder.Select(sector => sector.Id).ToArray();
    }

    private static long Leg(Sector from, Sector to) =>
        (long)Math.Floor(Vector3.Distance(from.Position, to.Position) * 0.035) + to.SurveyDistance;
}
