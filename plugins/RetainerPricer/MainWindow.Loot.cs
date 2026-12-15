using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Plugin.Services;
using Dalamud.Interface.Textures;

namespace RetainerPricer;

internal sealed partial class MainWindow
{
    internal LootDrop[] LootDefaults { get; set; } = [];
    private readonly Dictionary<uint, LootDrop> lootCatalog = [];
    private int indexedVoyages;
    internal SubmarineLoot? Loot { get; set; }
    internal ITextureProvider? LootTextures { get; set; }
    private ulong lootCompany;
    private int lootPeriod = 8;
    private string lootSet = "Default", lootName = "";
    private static readonly string[] LootPeriods = ["No limit", "1 day", "3 days", "5 days", "1 week",
        "2 weeks", "3 weeks", "4 weeks", "1 month", "3 months", "6 months", "1 year"];

    private void DrawLootOverview()
    {
        if (Loot is not { } history || !ImGui.CollapsingHeader("Loot overview##subLoot")) return;
        ImGui.PushID("SubLoot");
        if (history.Error != null) ImGui.TextWrapped(history.Error);
        var archive = history.Archive;
        var companies = history.Companies();
        if (ImGui.BeginCombo("Free company", companies.GetValueOrDefault(lootCompany) ?? "All"))
        {
            if (ImGui.Selectable("All", lootCompany == 0)) lootCompany = 0;
            foreach (var (id, label) in companies.OrderBy(x => x.Value))
                if (ImGui.Selectable($"{label}##{id}", lootCompany == id)) lootCompany = id;
            ImGui.EndCombo();
        }
        if (companies.Count == 0) ImGui.TextDisabled("No FC detected yet. Open the Free Company window to load its details.");
        else if (lootCompany != 0 && !archive.Voyages.Any(v => v.Company == lootCompany))
            ImGui.TextDisabled("No voyages recorded for this free company yet.");
        if (ImGui.BeginCombo("Collection", lootSet))
        {
            foreach (var key in archive.Collections.Keys.Order().Prepend("All loot").Prepend("Default"))
                if (ImGui.Selectable(key, lootSet == key)) lootSet = key;
            ImGui.EndCombo();
        }
        ImGui.Combo("Period", ref lootPeriod, LootPeriods, LootPeriods.Length);
        var now = DateTimeOffset.UtcNow;
        var since = lootPeriod switch
        {
            0 => DateTimeOffset.MinValue,
            1 => now.AddDays(-1), 2 => now.AddDays(-3), 3 => now.AddDays(-5),
            8 => now.AddMonths(-1), 9 => now.AddMonths(-3), 10 => now.AddMonths(-6),
            11 => now.AddYears(-1), _ => now.AddDays(-7 * (lootPeriod - 3))
        };
        var voyages = history.Filter(lootCompany, since).OrderByDescending(v => v.Collected).ToList();
        var catalog = lootCatalog;
        if (catalog.Count == 0)
            foreach (var item in LootDefaults) catalog[item.Item] = item;
        while (indexedVoyages < archive.Voyages.Count)
            foreach (var drop in archive.Voyages[indexedVoyages++].Drops) catalog[drop.Item] = drop;
        var custom = archive.Collections.GetValueOrDefault(lootSet);
        if (ImGui.TreeNode("Manage collections"))
        {
            ImGui.InputText("New collection", ref lootName, 48);
            var name = lootName.Trim();
            ImGui.BeginDisabled(name.Length == 0 || name.Contains('#') || name is "All loot" or "Default" || archive.Collections.ContainsKey(name));
            if (ImGui.Button("Create from default"))
            {
                archive.Collections[name] = new(PluginConfig.SalvageItemIds);
                history.Save();
                lootName = "";
                lootSet = name;
                custom = archive.Collections[name];
            }
            ImGui.EndDisabled();
            if (custom != null)
            {
                ImGui.TextDisabled("Select from salvage and previously collected items.");
                ImGui.BeginChild("Choose loot", new Vector2(0, ImGui.GetTextLineHeightWithSpacing() * 7), true);
                foreach (var id in PluginConfig.SalvageItemIds.Union(catalog.Keys))
                {
                    var include = custom.Contains(id);
                    if (ImGui.Checkbox($"{LootLabel(id)}##{id}", ref include))
                    {
                        if (include) custom.Add(id); else custom.Remove(id);
                        history.Save();
                    }
                }
                ImGui.EndChild();
            }
            ImGui.TreePop();
        }
        string LootLabel(uint id) => catalog.GetValueOrDefault(id)?.Name ??
            itemChoices.FirstOrDefault(x => x.ItemId == id)?.Name ?? $"Item {id}";
        var ids = lootSet == "All loot" ? voyages.SelectMany(v => v.Drops).Select(d => d.Item).ToHashSet()
            : custom ?? new HashSet<uint>(PluginConfig.SalvageItemIds);
        IEnumerable<LootDrop> Items(LootVoyage v) => v.Drops.Where(d => ids.Contains(d.Item));
        var totals = voyages.SelectMany(Items).ToLookup(d => d.Item);
        var value = SubmarineLoot.Value(voyages.SelectMany(Items));
        var vessels = voyages.Select(v => (v.Company, v.Slot, v.Registered)).Distinct().Count();
        ImGui.TextColored(new Vector4(.4f,.9f,.9f,1), $"{voyages.Count:N0} voyages    {vessels:N0} submarines    {value:N0} gil NPC value");
        ImGui.TextDisabled("Observed collections only. NPC value excludes fuel and repairs.");
        if (archive.Voyages.Count == 0)
            ImGui.TextWrapped("Collect a completed submarine voyage in the workshop to start tracking. Past voyages cannot be reconstructed from fleet status.");
        if (ImGui.BeginTabBar("Loot views"))
        {
            if (ImGui.BeginTabItem("Overview"))
            {
                if (BeginLootTable("Items", "Item", "Quantity", "NPC value"))
                {
                    foreach (var id in ids.Order())
                    {
                        ImGui.TableNextRow();
                        ImGui.TableNextColumn();
                        if (catalog.TryGetValue(id, out var item) && item.Icon != 0 && LootTextures != null &&
                            LootTextures.GetFromGameIcon(new GameIconLookup(item.Icon)).TryGetWrap(out var icon, out _))
                        { ImGui.Image(icon.Handle, new Vector2(ImGui.GetTextLineHeight())); ImGui.SameLine(); }
                        ImGui.TextUnformatted(LootLabel(id));
                        ImGui.TableNextColumn(); ImGui.TextUnformatted($"{totals[id].Sum(d => (long)d.Count):N0}");
                        ImGui.TableNextColumn(); ImGui.TextUnformatted($"{SubmarineLoot.Value(totals[id]):N0}");
                    }
                    ImGui.EndTable();
                }
                ImGui.EndTabItem();
            }
            if (ImGui.BeginTabItem("History"))
            {
                if (ImGui.Button("Copy filtered history (TSV)"))
                {
                    var lines = voyages.Select(v => $"{v.Collected.LocalDateTime:g}\t{v.Label}\t{v.Vessel}\t{v.Route}\t{Describe(v)}\t{SubmarineLoot.Value(Items(v))}");
                    ImGui.SetClipboardText("Collected\tFC\tSubmarine\tRoute\tLoot\tNPC value\n" + string.Join("\n", lines));
                }
                string Describe(LootVoyage v) => string.Join(", ", Items(v).Select(d => $"{d.Count}x {d.Name}{(d.Hq ? " HQ" : "")}"));
                if (BeginLootTable("History", "Collected", "FC", "Submarine", "Route", "Loot", "NPC value"))
                {
                    foreach (var v in voyages)
                        LootRow(v.Collected.LocalDateTime.ToString("g"), v.Label, v.Vessel, v.Route, Describe(v), $"{SubmarineLoot.Value(Items(v)):N0}");
                    ImGui.EndTable();
                }
                ImGui.EndTabItem();
            }
            if (ImGui.BeginTabItem("Routes"))
            {
                if (BeginLootTable("Routes", "Route", "Voyages", "NPC value", "Gil per voyage"))
                {
                    foreach (var g in voyages.GroupBy(v => v.Route).OrderByDescending(g => g.Count()))
                    {
                        var gil = SubmarineLoot.Value(g.SelectMany(Items));
                        LootRow(g.Key.Length == 0 ? "Unknown" : g.Key, $"{g.Count():N0}", $"{gil:N0}", $"{gil / (double)g.Count():N0}");
                    }
                    ImGui.EndTable();
                }
                ImGui.EndTabItem();
            }
            ImGui.EndTabBar();
        }
        ImGui.Separator();
        ImGui.PopID();
    }

    private static bool BeginLootTable(string name, params string[] labels)
    {
        if (!ImGui.BeginTable(name, labels.Length, ImGuiTableFlags.RowBg | ImGuiTableFlags.Resizable |
            ImGuiTableFlags.ScrollY | ImGuiTableFlags.BordersInnerV, new Vector2(0, ImGui.GetFrameHeightWithSpacing() * 10))) return false;
        foreach (var label in labels) ImGui.TableSetupColumn(label);
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableHeadersRow();
        return true;
    }

    private static void LootRow(params string[] values)
    {
        ImGui.TableNextRow();
        foreach (var text in values)
        {
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(text);
            if (ImGui.IsItemHovered()) ImGui.SetTooltip(text);
        }
    }
}
