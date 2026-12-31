namespace RetainerPricer;

/// <summary>One carried, armoury or worn piece of gear. Key is the item ID, plus 1,000,000 for HQ.</summary>
/// <param name="Untouched">Exactly as dropped: no spiritbond, wear, materia, glamour or dye.</param>
internal readonly record struct GearCopy(uint Key, bool Untouched, bool Worn);

/// <summary>Works out which gear was gained during a duty by comparing what is owned before and after it.</summary>
internal sealed class DutyGear
{
    internal enum Place { Unavailable, InDuty, Outside }
    private static readonly TimeSpan Settle = TimeSpan.FromSeconds(3);
    private ulong owner;
    private Dictionary<uint, int>? before;
    private DateTimeOffset? outsideSince;
    private uint duty;

    /// <summary>The duty the last returned gear came from; 0 when unknown or when several duties followed each other.</summary>
    internal uint LastDuty { get; private set; }

    internal void Reset() { before = null; outsideSince = null; }

    /// <summary>Returns the gained gear once, shortly after a duty was left; null at any other time.</summary>
    /// <param name="read">Returns null while the inventory is not loaded.</param>
    internal Dictionary<uint, int>? Update(DateTimeOffset now, Place place, ulong character, uint currentDuty, Func<List<GearCopy>?> read)
    {
        // Loading screens keep the starting point; the character is not known during them.
        if (place == Place.Unavailable) { outsideSince = null; return null; }
        if (before != null && owner != character) Reset();
        if (place == Place.InDuty)
        {
            outsideSince = null;
            if (before == null && read() is { } start) { owner = character; before = Count(start); duty = currentDuty; }
            else if (currentDuty != 0 && duty != currentDuty) duty = 0;
            return null;
        }
        if (before == null) return null;
        outsideSince ??= now;
        if (now - outsideSince < Settle || read() is not { } after) return null;
        var gained = Gained(before, after);
        LastDuty = duty;
        Reset();
        return gained;
    }

    /// <summary>Remembers which gear came from a duty. Returns whether anything new was added.</summary>
    internal static bool Remember(Dictionary<uint, List<uint>> seen, uint duty, IEnumerable<uint> keys)
    {
        if (duty == 0) return false;
        var added = false;
        foreach (var id in keys.Select(key => key % 1_000_000))
        {
            if (!seen.TryGetValue(duty, out var items)) seen[duty] = items = [];
            if (items.Contains(id)) continue;
            items.Add(id);
            added = true;
        }
        return added;
    }

    private static Dictionary<uint, int> Count(IEnumerable<GearCopy> gear) =>
        gear.GroupBy(copy => copy.Key).ToDictionary(group => group.Key, group => group.Count());

    // Worn gear counts as owned, so taking a piece off during the duty never makes it look new.
    // Only untouched copies qualify: an older copy with spiritbond, materia or a glamour can never be offered.
    internal static Dictionary<uint, int> Gained(IReadOnlyDictionary<uint, int> before, IReadOnlyCollection<GearCopy> after)
    {
        var result = new Dictionary<uint, int>();
        foreach (var group in after.GroupBy(copy => copy.Key))
        {
            var gained = Math.Min(group.Count() - before.GetValueOrDefault(group.Key),
                group.Count(copy => copy.Untouched && !copy.Worn));
            if (gained > 0) result[group.Key] = gained;
        }
        return result;
    }
}

internal sealed record GearPiece(uint ItemId, string Name, string EnglishName, uint ItemLevel, uint EquipLevel, bool Sellable);

internal sealed record GearSet(string Name, uint ItemLevel, bool Sellable, IReadOnlyList<GearPiece> Pieces)
{
    // The game has no drop tables or general set data, but pieces of a set share their first word, item level and equip level.
    internal static IReadOnlyList<GearSet> Build(IEnumerable<GearPiece> gear) => gear
        .GroupBy(piece => (piece.ItemLevel, piece.EquipLevel, piece.Sellable, First: FirstWords(piece.EnglishName)))
        .Where(group => group.Count() >= 3)
        .Select(group => new GearSet(Common(group.Select(piece => piece.EnglishName).ToList()), group.Key.ItemLevel,
            group.Key.Sellable, group.OrderBy(piece => piece.ItemId).ToList()))
        .OrderByDescending(set => set.ItemLevel).ThenBy(set => set.Name, StringComparer.Ordinal).ToList();

    private static string FirstWords(string name)
    {
        var words = name.Split(' ');
        return words.Length > 1 && words[0] is "Augmented" or "The" ? string.Join(' ', words.Take(2)) : words[0];
    }

    private static string Common(IReadOnlyList<string> names)
    {
        var words = names[0].Split(' ').ToList();
        foreach (var other in names.Select(name => name.Split(' ')))
        {
            var same = 0;
            while (same < words.Count && same < other.Length && words[same] == other[same]) same++;
            words.RemoveRange(same, words.Count - same);
        }
        while (words.Count > 1 && words[^1] is "of" or "the") words.RemoveAt(words.Count - 1);
        return string.Join(' ', words);
    }

    /// <summary>Matches a set or item name, and dungeon names that contain the set's name ("The Skydeep Cenote").</summary>
    internal bool Matches(string search)
    {
        search = search.Trim();
        if (search.Length < 3) return false;
        if (Name.Contains(search, StringComparison.OrdinalIgnoreCase)) return true;
        var first = Name.Split(' ')[0];
        if (first.Length >= 5 && first != "Augmented" && search.Split(' ').Contains(first, StringComparer.OrdinalIgnoreCase)) return true;
        return Pieces.Any(piece => piece.Name.Contains(search, StringComparison.CurrentCultureIgnoreCase) ||
            piece.EnglishName.Contains(search, StringComparison.OrdinalIgnoreCase));
    }
}
