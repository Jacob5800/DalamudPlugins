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

            void Walk(int depth, Sector from, long distance, long seconds, long exp)
            {
                for (var index = 0; index < candidates.Length; index++)
                {
                    if (used[index]) continue;
                    var next = candidates[index];
                    var legLength = Vector3.Distance(from.Position, next.Position);
                    var newDistance = distance + (long)Math.Floor(legLength * 0.035) + next.SurveyDistance;
                    if (newDistance > range) continue;
                    var newSeconds = seconds + (long)Math.Floor(legLength * 3990 / (speed * 100.0) * 60)
                        + (long)Math.Floor(next.SurveyMinutes * 7000 / (speed * 100.0) * 60);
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
                        Walk(depth + 1, next, newDistance, newSeconds, newExp);
                        used[index] = false;
                    }
                }
            }

            Walk(0, start, 0, 0, 0);
        }
        return best;
    }
}
