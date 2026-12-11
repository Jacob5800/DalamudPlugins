using System.Numerics;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Excel.Sheets;

namespace AchievementProgress;

/// <summary>One monster to defeat in a hunting log entry, with where the log says to find it.</summary>
internal sealed record HuntTarget(
    uint BNpcNameId,
    string Name,
    int Needed,
    int Slot,
    uint Territory,
    string ZoneName,
    string LocationName,
    Vector3? Position,
    bool InDuty);

/// <summary>One numbered hunting log entry (up to four monsters) in a rank.</summary>
internal sealed record HuntEntry(uint RowId, string Name, int Rank, int Index, IReadOnlyList<HuntTarget> Targets);

/// <summary>A class's or Grand Company's hunting log, read from the MonsterNote sheets.</summary>
internal sealed record HuntLog(string Name, int NoteIndex, IReadOnlyList<HuntEntry> Entries)
{
    public int Ranks => Entries.Count == 0 ? 0 : Entries.Max(e => e.Rank) + 1;
}

/// <summary>
/// Hunting logs from the game's sheets. MonsterNote rows are key*10000 + rank*10 + entry (1..10), where key is the
/// base class's ClassJob row, or 100 * the Grand Company row. Each MonsterNoteTarget names the monster and the zone
/// and area the log points to; the area is resolved to a position through the zone map's markers.
/// </summary>
internal sealed class HuntingLogCatalog
{
    private readonly Dictionary<uint, HuntLog> logs = [];
    private readonly IDataManager data;

    public HuntingLogCatalog(IDataManager data)
    {
        this.data = data;
    }

    /// <summary>The log for a ClassJob row (its base class is used), or null when that class has no log.</summary>
    public HuntLog? ForClassJob(uint classJobId)
    {
        var jobs = data.GetExcelSheet<ClassJob>();
        if (jobs.GetRowOrDefault(classJobId) is not { } job) return null;
        var baseId = job.ClassJobParent.RowId != 0 ? job.ClassJobParent.RowId : classJobId;
        var index = (int)job.MonsterNote.RowId;
        if (index is < 0 or >= 127) return null;
        return Get(baseId, index, jobs.GetRowOrDefault(baseId)?.Name.ExtractText() ?? job.Name.ExtractText());
    }

    /// <summary>The Grand Company log (1 Maelstrom, 2 Twin Adder, 3 Immortal Flames), or null.</summary>
    public HuntLog? ForGrandCompany(uint grandCompany)
    {
        if (grandCompany is < 1 or > 3) return null;
        var gc = data.GetExcelSheet<GrandCompany>().GetRowOrDefault(grandCompany);
        if (gc is null) return null;
        var index = (int)gc.Value.MonsterNote.RowId;
        if (index is < 0 or >= 127) return null;
        return Get(grandCompany * 100, index, gc.Value.Name.ExtractText());
    }

    private HuntLog Get(uint key, int index, string name)
    {
        if (logs.TryGetValue(key, out var cached)) return cached;
        var notes = data.GetExcelSheet<MonsterNote>();
        var entries = new List<HuntEntry>();
        for (var rank = 0; rank < 5; rank++)
        {
            for (var i = 1; i <= 10; i++)
            {
                var rowId = key * 10000 + (uint)(rank * 10 + i);
                if (notes.GetRowOrDefault(rowId) is not { } row || row.Name.IsEmpty) continue;
                var targets = new List<HuntTarget>();
                for (var slot = 0; slot < row.MonsterNoteTarget.Count; slot++)
                {
                    var count = row.Count[slot];
                    if (count == 0 || row.MonsterNoteTarget[slot].ValueNullable is not { } t || t.BNpcName.RowId == 0) continue;
                    targets.Add(Resolve(t, count, slot));
                }
                if (targets.Count > 0) entries.Add(new HuntEntry(rowId, row.Name.ExtractText(), rank, i - 1, targets));
            }
        }
        var log = new HuntLog(name, index, entries);
        logs[key] = log;
        return log;
    }

    private HuntTarget Resolve(MonsterNoteTarget t, int count, int slot)
    {
        var name = t.BNpcName.ValueNullable?.Singular.ExtractText() ?? $"Monster {t.BNpcName.RowId}";
        // The first zone with a matching overworld territory is used.
        for (var z = 0; z < t.PlaceNameZone.Count; z++)
        {
            var zone = t.PlaceNameZone[z].RowId;
            if (zone == 0) continue;
            var location = z < t.PlaceNameLocation.Count ? t.PlaceNameLocation[z].RowId : 0;
            var zoneName = t.PlaceNameZone[z].ValueNullable?.Name.ExtractText() ?? string.Empty;
            var locationName = location != 0 ? t.PlaceNameLocation[z].ValueNullable?.Name.ExtractText() ?? string.Empty : string.Empty;
            var territory = FindTerritory(zone, out var inDuty);
            if (territory is not { } tt) continue;
            return new HuntTarget(t.BNpcName.RowId, name, count, slot, tt.RowId, zoneName, locationName,
                inDuty ? null : FindHuntPosition(tt, location, name), inDuty);
        }
        var firstZone = t.PlaceNameZone.Count > 0 ? t.PlaceNameZone[0].ValueNullable?.Name.ExtractText() ?? string.Empty : string.Empty;
        return new HuntTarget(t.BNpcName.RowId, name, count, slot, 0, firstZone, string.Empty, null, false);
    }

    /// <summary>The territory named by this place; open-world zones are preferred over duties of the same name.</summary>
    private TerritoryType? FindTerritory(uint placeName, out bool inDuty)
    {
        TerritoryType? duty = null;
        foreach (var tt in data.GetExcelSheet<TerritoryType>())
        {
            if (tt.PlaceName.RowId != placeName || tt.Map.RowId == 0) continue;
            if (tt.ContentFinderCondition.RowId == 0 && tt.TerritoryIntendedUse.RowId is 1 or 0) { inDuty = false; return tt; }
            if (tt.ContentFinderCondition.RowId != 0) duty ??= tt;
        }
        inDuty = duty is not null;
        return duty;
    }

    private Vector3? FindHuntPosition(TerritoryType territory, uint location, string monster)
    {
        // Use the documented spawn area when the general area marker is too far away.
        (float X, float Y)? spawn = (territory.RowId, monster.ToUpperInvariant()) switch
        {
            (145, "AMALJ'AA JAVELINIER") => (19f, 27f),
            (155, "IXALI FEARCALLER") => (31f, 28f),
            _ => null
        };
        if (spawn is { } point && territory.Map.ValueNullable is { SizeFactor: > 0 } map)
        {
            const float mapUnits = 2048f / 41f;
            float scale = map.SizeFactor / 100f;
            return new Vector3(
                ((point.X - 1f) * mapUnits - 1024f) / scale - map.OffsetX,
                0f,
                ((point.Y - 1f) * mapUnits - 1024f) / scale - map.OffsetY);
        }

        return FindArea(territory, location);
    }

    /// <summary>The world position of a named area on the zone's map, from its map marker.</summary>
    private Vector3? FindArea(TerritoryType tt, uint location)
    {
        if (location == 0 || tt.Map.ValueNullable is not { } map) return null;
        var markers = data.GetSubrowExcelSheet<MapMarker>();
        if (!markers.TryGetRow(map.MapMarkerRange, out var rows)) return null;
        var scale = map.SizeFactor / 100f;
        foreach (var m in rows)
        {
            if (m.PlaceNameSubtext.RowId != location) continue;
            var x = (m.X - 1024f) / scale - map.OffsetX;
            var z = (m.Y - 1024f) / scale - map.OffsetY;
            return new Vector3(x, 0, z);
        }
        return null;
    }

    /// <summary>Current rank (0-based) of the log at this progress index.</summary>
    public static unsafe int CurrentRank(int noteIndex)
    {
        var mgr = MonsterNoteManager.Instance();
        if (mgr == null || noteIndex < 0 || noteIndex >= mgr->RankData.Length) return -1;
        return mgr->RankData[noteIndex].Rank;
    }

    /// <summary>Kills the game has recorded for one monster of an entry in the current rank.</summary>
    public static unsafe int Kills(int noteIndex, int entryIndex, int slot)
    {
        var mgr = MonsterNoteManager.Instance();
        if (mgr == null || noteIndex < 0 || noteIndex >= mgr->RankData.Length) return 0;
        var info = mgr->RankData[noteIndex];
        if (entryIndex < 0 || entryIndex >= info.RankData.Length) return 0;
        var counts = info.RankData[entryIndex].Counts;
        return slot < counts.Length ? counts[slot] : 0;
    }

    /// <summary>Entries of the log's current rank, with how many of each monster are still needed.</summary>
    public static IEnumerable<(HuntEntry Entry, HuntTarget Target, int Kills)> Open(HuntLog log)
    {
        var rank = CurrentRank(log.NoteIndex);
        if (rank < 0) yield break;
        foreach (var e in log.Entries.Where(e => e.Rank == rank))
            foreach (var t in e.Targets)
            {
                var kills = Kills(log.NoteIndex, e.Index, t.Slot);
                if (kills < t.Needed) yield return (e, t, kills);
            }
    }
}
