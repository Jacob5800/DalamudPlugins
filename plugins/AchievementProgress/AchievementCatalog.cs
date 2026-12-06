using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;

namespace AchievementProgress;

/// <summary>Achievement names and categories from the game sheets, loaded once.</summary>
internal sealed class AchievementCatalog
{
    public IReadOnlyList<AchievementInfo> All { get; }
    public IReadOnlyDictionary<uint, AchievementInfo> ById { get; }
    /// <summary>Kinds (the Achievements window's top-level groups) in game order, each with its categories.</summary>
    public IReadOnlyList<(uint Id, string Name, IReadOnlyList<(uint Id, string Name)> Categories)> Kinds { get; }

    public AchievementCatalog(IDataManager data)
    {
        var list = new List<AchievementInfo>();
        var kinds = new Dictionary<uint, (string Name, int Order, Dictionary<uint, (string Name, int Order)> Categories)>();
        var sheet = data.GetExcelSheet<Achievement>();
        foreach (var row in sheet)
        {
            var name = row.Name.ExtractText();
            if (string.IsNullOrWhiteSpace(name)) continue;
            if (row.AchievementCategory.RowId == 0 || row.AchievementCategory.ValueNullable is not { } category) continue;
            if (category.HideCategory) continue;
            var kind = category.AchievementKind.ValueNullable;
            var kindId = category.AchievementKind.RowId;
            var kindName = kind?.Name.ExtractText() ?? string.Empty;
            var categoryName = category.Name.ExtractText();

            // For counter achievements the first Data column holds the count needed; for some types it is an id.
            var (target, scannable) = AchievementInfo.Classify(row.Type, row.Data.Count > 0 ? row.Data[0].RowId : 0);
            list.Add(new AchievementInfo(row.RowId, name, row.Description.ExtractText(), category.RowId, categoryName,
                kindId, kindName, row.Points, row.Order, target, scannable));

            if (!kinds.TryGetValue(kindId, out var k))
            {
                k = (kindName, kind?.Order ?? 0, new Dictionary<uint, (string, int)>());
                kinds[kindId] = k;
            }
            k.Categories[category.RowId] = (categoryName, category.Order);
        }

        All = list;
        ById = list.ToDictionary(a => a.Id);
        Kinds = kinds
            .OrderBy(k => k.Value.Order).ThenBy(k => k.Key)
            .Select(k => (k.Key, k.Value.Name,
                (IReadOnlyList<(uint, string)>)k.Value.Categories
                    .OrderBy(c => c.Value.Order).ThenBy(c => c.Key)
                    .Select(c => (c.Key, c.Value.Name)).ToList()))
            .ToList();
    }
}
