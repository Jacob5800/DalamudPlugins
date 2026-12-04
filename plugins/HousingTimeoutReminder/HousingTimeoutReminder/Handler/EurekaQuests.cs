using System;
using System.Collections.Generic;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using ECommons.DalamudServices;
using Lumina.Excel.Sheets;

namespace NekoBoiNick.FFXIV.DalamudPlugin.HousingTimeoutReminder.Handler;

/// <summary>
/// Krile's in-zone story steps in each Eureka zone. They are not journal quests, so the game data
/// has no locations for them; map coordinates are from the FFXIV wiki zone pages.
/// </summary>
internal static class EurekaQuests {
  internal sealed record Step(int Level, string Objective, float X, float Y);
  internal sealed record Zone(string Name, uint TerritoryId, Step[] Steps);

  internal static readonly Zone[] Zones = [
    new("Anemos", 732, [
      new(1, "Gerolt (shop)", 18.0f, 32.3f),
      new(3, "Confluence - Observatory", 13.5f, 20.2f),
      new(5, "Confluence - The Orchard (below the cliff)", 24.4f, 23.1f),
      new(13, "Confluence - Val River Swale", 20.9f, 13.0f),
      new(17, "Confluence - Uncanny Valley", 32.8f, 18.3f),
      new(17, "Aethernet Relay - Aethernet Control", 25.5f, 16.1f),
    ]),
    new("Pagos", 763, [
      new(20, "Gerolt (shop)", 4.2f, 25.0f),
      new(21, "Depleted Aetherial Stream - The Cones (upper hill)", 16.5f, 28.8f),
      new(23, "Depleted Aetherial Stream - Val River Belly", 26.7f, 30.7f),
      new(25, "Magicite - Eastern Edge", 30.9f, 20.7f),
      new(29, "Ejika Tsunjika - Western Edge (drop from Hot Water)", 10.1f, 21.4f),
      new(35, "Aether column - Fumarole", 21.8f, 12.4f),
    ]),
    new("Pyros", 795, [
      new(35, "Gerolt (shop)", 15.3f, 23.6f),
      new(35, "Confluence - Northeastern Ice Needles", 27.7f, 27.1f),
      new(38, "Promising Scrap - Surgate Town House", 18.6f, 30.6f),
      new(38, "Confluence - Firing Chamber", 23.8f, 17.0f),
      new(40, "Confluence - West Flamerock", 17.2f, 11.6f),
      new(50, "Confluence - East Flamerock", 34.0f, 7.3f),
      new(50, "Cavern of the Second Cant", 14.5f, 37.6f),
    ]),
    new("Hydatos", 827, [
      new(50, "Gerolt (shop)", 21.4f, 13.6f),
      new(51, "Krile - Central Columns", 20.3f, 24.8f),
      new(51, "Pooled Aether - Val River Source", 25.7f, 30.7f),
      new(54, "Krile - Western Columns", 10.6f, 29.6f),
      new(54, "Pooled Aether - West Val River Bank (pillar top)", 6.5f, 15.7f),
      new(57, "Krile - Eastern Columns", 31.3f, 27.2f),
      new(57, "Pooled Aether - East Val River Bank", 30.8f, 14.4f),
      new(60, "Krile - Aetherbridge Foundation", 24.0f, 30.6f),
    ]),
  ];

  private static readonly Dictionary<uint, uint> mapIds = [];

  internal static bool IsCurrentZone(Zone zone) => Svc.ClientState.TerritoryType == zone.TerritoryId;

  /// <summary>Places a map flag on the step and opens the zone map.</summary>
  internal static void Flag(Zone zone, Step step) {
    try {
      if (!mapIds.TryGetValue(zone.TerritoryId, out var mapId)) {
        mapId = Svc.Data.GetExcelSheet<TerritoryType>().GetRow(zone.TerritoryId).Map.RowId;
        mapIds[zone.TerritoryId] = mapId;
      }
      Svc.GameGui.OpenMapWithMapLink(new MapLinkPayload(zone.TerritoryId, mapId, step.X, step.Y));
    } catch (Exception ex) {
      Svc.Log.Error(ex, "Could not place the Eureka map flag");
    }
  }
}
