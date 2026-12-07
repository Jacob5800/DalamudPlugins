using System.Numerics;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Excel.Sheets;

namespace AchievementProgress;

internal enum LeveKind { Battle, Gathering, Crafting }

/// <summary>A place in the world from the game's Level sheet: an NPC and where it stands.</summary>
internal readonly record struct LevePoint(uint NpcId, uint Territory, Vector3 Position)
{
    public bool IsSet => NpcId != 0 && Territory != 0;
}

/// <summary>One levequest, flattened from the Leve, CraftLeve and Level sheets.</summary>
internal sealed record LeveInfo(
    uint Id,
    string Name,
    LeveKind Kind,
    uint Category,
    string JobName,
    uint Level,
    uint PlaceId,
    string PlaceName,
    IReadOnlyList<LevePoint> Levemetes,
    LevePoint Client,
    uint ItemId,
    string ItemName,
    int ItemCount,
    int Deliveries,
    uint Gil,
    uint Exp,
    int AllowanceCost)
{
    /// <summary>Item delivery leves (Disciples of the Hand and Fisher) are the ones the farmer can run.</summary>
    public bool IsDelivery => Kind != LeveKind.Battle && ItemId != 0 && Levemetes.Count > 0 && Client.IsSet;

    /// <summary>Battlecraft leves (not Grand Company ones); for these <see cref="Client"/> is the start point in the field.</summary>
    public bool IsBattle { get; init; }

    public bool CanFarm => IsDelivery || IsBattle;
    public LevePoint Levemete => Levemetes.Count > 0 ? Levemetes[0] : default;
    public bool IsFisher => Category == LeveCatalog.FisherCategory;
}

/// <summary>Every named levequest, grouped by kind and by the place that issues it.</summary>
internal sealed class LeveCatalog
{
    internal const uint FisherCategory = 19;

    public IReadOnlyList<LeveInfo> All { get; }
    public IReadOnlyDictionary<uint, LeveInfo> ById { get; }

    /// <summary>Main aetheryte per territory, with its position, for teleporting to a levemete's zone.</summary>
    public IReadOnlyDictionary<uint, (uint AetheryteId, string Name, Vector3 Position)> Aetherytes { get; }

    public LeveCatalog(IDataManager data)
    {
        var territories = data.GetExcelSheet<TerritoryType>();
        var levemetes = FindLevemetes(data);
        uint PlaceOf(uint territory) => territories.GetRowOrDefault(territory)?.PlaceName.RowId ?? 0;
        uint ZoneOf(uint territory) => territories.GetRowOrDefault(territory)?.PlaceNameZone.RowId ?? 0;

        // The Leve sheet's "levemete" level is where the leve is handed in (the client). The issuing levemete is
        // found among the NPCs with a leve-assignment event: first in the issuing place, then in the client's zone.
        List<LevePoint> IssuersFor(uint placeIssued, LevePoint client)
        {
            var found = levemetes.Where(m => PlaceOf(m.Territory) == placeIssued).ToList();
            if (found.Count == 0) found = levemetes.Where(m => m.Territory == client.Territory).ToList();
            if (found.Count == 0) found = levemetes.Where(m => ZoneOf(m.Territory) != 0 && ZoneOf(m.Territory) == ZoneOf(client.Territory)).ToList();
            return found;
        }

        var craftLeves = data.GetExcelSheet<CraftLeve>();
        var list = new List<LeveInfo>();
        foreach (var row in data.GetExcelSheet<Leve>())
        {
            if (row.Name.IsEmpty || row.PlaceNameIssued.RowId == 0) continue;
            var category = row.ClassJobCategory.RowId;
            var kind = category switch
            {
                >= 9 and <= 16 => LeveKind.Crafting,
                >= 17 and <= 19 => LeveKind.Gathering,
                _ => LeveKind.Battle,
            };

            uint itemId = 0;
            var itemName = string.Empty;
            var itemCount = 0;
            var deliveries = 0;
            if (kind != LeveKind.Battle && craftLeves.GetRowOrDefault(row.DataId.RowId) is { } craft && craft.Item.Count > 0 && craft.Item[0].RowId != 0)
            {
                itemId = craft.Item[0].RowId;
                itemName = craft.Item[0].ValueNullable?.Name.ExtractText() ?? $"Item {itemId}";
                itemCount = Math.Max(1, (int)craft.ItemCount[0]);
                deliveries = craft.Repeats + 1;
            }

            // Battlecraft leves: LevelLevemete is the levemete itself and LevelStart where the leve begins.
            // Delivery leves: LevelLevemete is the client, and the issuer is looked up among the levemetes.
            if (kind == LeveKind.Battle)
            {
                var mete = Point(row.LevelLevemete.ValueNullable);
                var start = Point(row.LevelStart.ValueNullable);
                var isBattlecraft = row.LeveAssignmentType.RowId == 1 && mete.IsSet && start.Territory != 0;
                list.Add(new LeveInfo(row.RowId, row.Name.ExtractText(), kind, category,
                    row.ClassJobCategory.ValueNullable?.Name.ExtractText() ?? string.Empty, row.ClassJobLevel,
                    row.PlaceNameIssued.RowId, row.PlaceNameIssued.ValueNullable?.Name.ExtractText() ?? string.Empty,
                    mete.IsSet ? [mete] : [], start with { NpcId = 0 }, 0, string.Empty, 0, 0, row.GilReward, row.ExpReward, row.AllowanceCost)
                {
                    IsBattle = isBattlecraft,
                });
                continue;
            }

            var client = Point(row.LevelLevemete.ValueNullable);
            list.Add(new LeveInfo(
                row.RowId,
                row.Name.ExtractText(),
                kind,
                category,
                row.ClassJobCategory.ValueNullable?.Name.ExtractText() ?? string.Empty,
                row.ClassJobLevel,
                row.PlaceNameIssued.RowId,
                row.PlaceNameIssued.ValueNullable?.Name.ExtractText() ?? string.Empty,
                itemId != 0 && client.IsSet ? IssuersFor(row.PlaceNameIssued.RowId, client) : [],
                client,
                itemId,
                itemName,
                itemCount,
                deliveries,
                row.GilReward,
                row.ExpReward,
                row.AllowanceCost));
        }

        All = list.OrderBy(l => l.Kind).ThenBy(l => l.PlaceName).ThenBy(l => l.Level).ThenBy(l => l.Name).ToList();
        ById = All.ToDictionary(l => l.Id);

        var aetherytes = new Dictionary<uint, (uint, string, Vector3)>();
        foreach (var a in data.GetExcelSheet<Aetheryte>())
        {
            if (!a.IsAetheryte || a.Territory.RowId == 0 || aetherytes.ContainsKey(a.Territory.RowId)) continue;
            var level = a.Level[0].ValueNullable;
            aetherytes[a.Territory.RowId] = (a.RowId, a.PlaceName.ValueNullable?.Name.ExtractText() ?? $"Aetheryte {a.RowId}",
                level is { } l ? new Vector3(l.X, l.Y, l.Z) : Vector3.Zero);
        }
        Aetherytes = aetherytes;
    }

    /// <summary>Grand Company leve officers (assignments 23-31) hand out only Grand Company leves.</summary>
    private static bool IsGrandCompanyAssignment(uint handler) => (handler & 0xFFFF) is >= 23 and <= 31;

    /// <summary>Every NPC with a leve-assignment event handler (type 6), with where it stands.</summary>
    private static List<LevePoint> FindLevemetes(IDataManager data)
    {
        var npcs = new HashSet<uint>();
        foreach (var npc in data.GetExcelSheet<ENpcBase>())
            foreach (var handler in npc.ENpcData)
                if (handler.RowId >> 16 == 6 && !IsGrandCompanyAssignment(handler.RowId)) npcs.Add(npc.RowId);

        var result = new List<LevePoint>();
        var placed = new HashSet<uint>();
        foreach (var level in data.GetExcelSheet<Level>())
            if (npcs.Contains(level.Object.RowId) && placed.Add(level.Object.RowId))
                result.Add(Point(level));
        return result;
    }

    private static LevePoint Point(Level? level) =>
        level is { } l ? new LevePoint(l.Object.RowId, l.Territory.RowId, new Vector3(l.X, l.Y, l.Z)) : default;

    public IEnumerable<(uint PlaceId, string Name)> Places(LeveKind kind) =>
        All.Where(l => l.Kind == kind).GroupBy(l => l.PlaceId).Select(g => (g.Key, g.First().PlaceName)).OrderBy(p => p.Item2);

    public static unsafe bool IsCompleted(uint leveId)
    {
        var qm = QuestManager.Instance();
        return qm != null && qm->IsLevequestComplete((ushort)leveId);
    }

    public static unsafe bool IsAccepted(uint leveId)
    {
        var qm = QuestManager.Instance();
        return qm != null && qm->GetLeveQuestById((ushort)leveId) != null;
    }

    /// <summary>NQ and HQ copies in the main inventory, the bags a hand-over draws from.</summary>
    public static unsafe int ItemCount(uint itemId)
    {
        var inv = InventoryManager.Instance();
        return inv == null || itemId == 0 ? 0 : inv->GetInventoryItemCount(itemId) + inv->GetInventoryItemCount(itemId, true);
    }
}
