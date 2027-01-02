namespace RetainerPricer;

/// <param name="Id">ContentFinderCondition row.</param>
/// <param name="Pieces">Everything that drops there and can be desynthesized.</param>
internal sealed record Dungeon(uint Id, string Name, uint Level, IReadOnlyList<GearPiece> Pieces)
{
    /// <summary>What ticking the dungeon adds. Gear that can be sold is left for the player to choose.</summary>
    internal IReadOnlyList<GearPiece> Ticked { get; } = Pieces.Where(piece => !piece.Sellable).ToList();

    internal bool Matches(string search) => Name.Contains(search, StringComparison.CurrentCultureIgnoreCase) ||
        Pieces.Any(piece => piece.Name.Contains(search, StringComparison.CurrentCultureIgnoreCase) ||
            piece.EnglishName.Contains(search, StringComparison.OrdinalIgnoreCase));

    /// <summary>Max-level dungeons of each expansion get their own group, as there are many of them.</summary>
    internal string Group => Level switch
    {
        < 50 => "Level 15-49",
        _ when Level % 10 == 0 => $"Level {Level}",
        _ => $"Level {Level / 10 * 10 + 1}-{Level / 10 * 10 + 9}"
    };
}

internal static partial class DungeonGear
{
    /// <summary>Lists the dungeons with their gear, newest first. Duties without known gear are left out.</summary>
    /// <param name="seen">Gear the player got per duty; adds to the built-in list and covers dungeons newer than it.</param>
    internal static IReadOnlyList<Dungeon> Build(IEnumerable<(uint Id, string Name, uint Level)> dungeons, IReadOnlyList<GearSet> sets,
        IReadOnlyDictionary<uint, GearPiece> gear, IReadOnlyDictionary<uint, List<uint>> seen)
    {
        var drops = Parse(Drops);
        var result = new List<Dungeon>();
        foreach (var (id, name, level) in dungeons)
        {
            var items = new HashSet<uint>(drops.GetValueOrDefault(id) ?? []);
            var known = items.Count > 0;
            foreach (var item in seen.GetValueOrDefault(id) ?? [])
            {
                if (!items.Add(item) || known) continue;
                // A dungeon that is not built in: one drop tells which set it has.
                if (sets.FirstOrDefault(set => !set.Sellable && set.Pieces.Any(piece => piece.ItemId == item)) is { } whole)
                    items.UnionWith(whole.Pieces.Select(piece => piece.ItemId));
            }
            var pieces = items.Order().Where(gear.ContainsKey).Select(item => gear[item]).ToList();
            if (pieces.Count > 0) result.Add(new(id, name.Length > 0 ? char.ToUpper(name[0]) + name[1..] : name, level, pieces));
        }
        return result.OrderByDescending(dungeon => dungeon.Level).ThenByDescending(dungeon => dungeon.Pieces.Max(piece => piece.ItemLevel))
            .ThenByDescending(dungeon => dungeon.Id).ToList();
    }

    internal static Dictionary<uint, uint[]> Parse(string drops)
    {
        var result = new Dictionary<uint, uint[]>();
        foreach (var line in drops.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var halves = line.Split(':');
            var items = halves[1].Split(',').SelectMany(part =>
            {
                var ends = part.Split('-');
                var first = uint.Parse(ends[0]);
                return Enumerable.Range(0, (int)(uint.Parse(ends[^1]) - first) + 1).Select(offset => first + (uint)offset);
            }).ToArray();
            foreach (var id in halves[0].Split(',')) result[uint.Parse(id)] = items;
        }
        return result;
    }

    internal static Dictionary<uint, uint[]> BuiltIn => Parse(Drops);
}
