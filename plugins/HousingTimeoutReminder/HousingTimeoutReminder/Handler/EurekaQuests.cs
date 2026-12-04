using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using ECommons.DalamudServices;
using Lumina.Excel.Sheets;

namespace NekoBoiNick.FFXIV.DalamudPlugin.HousingTimeoutReminder.Handler;

/// <summary>
/// Eureka quest givers, read from the game's Quest sheet (journal genre "Eureka") so the
/// locations come from the client data instead of hard-coded coordinates.
/// </summary>
internal static class EurekaQuests {
  internal sealed record Entry(uint QuestId, string Name, string Place, uint TerritoryId, uint MapId, float X, float Z, float MapX, float MapY);

  private static List<Entry>? cache;

  internal static IReadOnlyList<Entry> All => cache ??= Load();

  private static List<Entry> Load() {
    var result = new List<Entry>();
    try {
      var english = Svc.Data.GetExcelSheet<Quest>(ClientLanguage.English);
      var local = Svc.Data.GetExcelSheet<Quest>();
      foreach (var quest in english) {
        if (!quest.JournalGenre.IsValid) continue;
        var genre = quest.JournalGenre.Value.Name.ExtractText();
        if (!genre.Contains("Eureka", StringComparison.OrdinalIgnoreCase)) continue;
        if (!quest.IssuerLocation.IsValid || quest.IssuerLocation.RowId == 0) continue;
        var level = quest.IssuerLocation.Value;
        if (!level.Map.IsValid || !level.Territory.IsValid) continue;
        var map = level.Map.Value;
        var name = local.TryGetRow(quest.RowId, out var localQuest) ? localQuest.Name.ExtractText() : quest.Name.ExtractText();
        if (string.IsNullOrWhiteSpace(name)) continue;
        var place = map.PlaceName.IsValid ? map.PlaceName.Value.Name.ExtractText() : string.Empty;
        result.Add(new Entry(quest.RowId, name, place, level.Territory.RowId, level.Map.RowId, level.X, level.Z,
          ToMapCoordinate(level.X, map.OffsetX, map.SizeFactor), ToMapCoordinate(level.Z, map.OffsetY, map.SizeFactor)));
      }
    } catch (Exception ex) {
      Svc.Log.Error(ex, "Could not read Eureka quests from the game data");
    }

    return [.. result.OrderBy(entry => entry.QuestId)];
  }

  private static float ToMapCoordinate(float world, short offset, ushort sizeFactor) {
    var scale = sizeFactor / 100f;
    return (41f / scale * (((world + offset) * scale + 1024f) / 2048f)) + 1f;
  }

  /// <summary>Places a map flag on the quest giver and opens the map.</summary>
  internal static void Flag(Entry entry) {
    var payload = new MapLinkPayload(entry.TerritoryId, entry.MapId, (int)(entry.X * 1000f), (int)(entry.Z * 1000f));
    Svc.GameGui.OpenMapWithMapLink(payload);
  }
}
