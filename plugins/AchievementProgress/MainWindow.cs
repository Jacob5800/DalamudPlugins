using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace AchievementProgress;

internal sealed class MainWindow : Window
{
    private static readonly SortColumn[] Columns =
        [SortColumn.Name, SortColumn.Category, SortColumn.Progress, SortColumn.Percent, SortColumn.Remaining, SortColumn.Points, SortColumn.Observed];

    private readonly Plugin plugin;
    private string search = string.Empty;
    private uint kindFilter;
    private uint categoryFilter;
    private SortColumn sort = SortColumn.Percent;
    private bool descending = true;
    private bool scannedThisSession;
    private List<ProgressRow> shownRows = [];

    public MainWindow(Plugin plugin) : base("Achievement Progress###AchievementProgressMain")
    {
        this.plugin = plugin;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(620, 320), MaximumSize = new Vector2(4000, 4000) };
        Size = new Vector2(900, 560);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    private Configuration Config => plugin.Config;

    public override void OnOpen()
    {
        if (Config.ScanOnFirstOpen && !scannedThisSession && plugin.LoggedIn)
        {
            scannedThisSession = true;
            plugin.StartScan(full: true);
        }
    }

    public override void Draw()
    {
        if (!plugin.LoggedIn)
        {
            ImGui.TextWrapped("Log in to a character to see achievement progress.");
            return;
        }

        if (!ImGui.BeginTabBar("##tabs")) return;
        if (ImGui.BeginTabItem("Almost done")) { DrawList(); ImGui.EndTabItem(); }
        if (ImGui.BeginTabItem("Categories")) { DrawCategories(); ImGui.EndTabItem(); }
        if (Config.LevefarmerEnabled && ImGui.BeginTabItem("Levefarmer")) { DrawLevefarmer(); ImGui.EndTabItem(); }
        if (ImGui.BeginTabItem("Settings")) { DrawSettings(); ImGui.EndTabItem(); }
        ImGui.EndTabBar();
    }

    private void DrawToolbar()
    {
        var busy = plugin.ScanPending || plugin.Queue.Count > 0 || plugin.Queue.InFlight is not null;
        if (ImGui.Button("Scan")) { scannedThisSession = true; plugin.StartScan(full: true); }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Reads current/needed counts for the game's Near Completion picks and for every incomplete\n" +
                             "counter achievement in your enabled categories whose saved progress is missing or older\n" +
                             $"than {Config.RescanAfterHours} h. Requests are paced ({Config.RequestDelayMs} ms apart).");
        ImGui.SameLine();
        if (ImGui.Button("Quick scan")) plugin.StartScan(full: false);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Only the game's own Near Completion picks (about 20).");
        ImGui.SameLine();
        if (ImGui.Button("Refresh shown") && shownRows.Count > 0) plugin.RefreshMany(shownRows.Select(r => r.Info.Id));
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Re-read the counts of every row currently listed.");
        if (busy)
        {
            ImGui.SameLine();
            if (ImGui.Button("Stop")) plugin.StopRequests();
            ImGui.SameLine();
            var left = plugin.Queue.Count + (plugin.Queue.InFlight is null ? 0 : 1);
            ImGui.TextUnformatted($"{left} left (~{Plugin.Format(TimeSpan.FromMilliseconds((double)left * Config.RequestDelayMs))})");
        }

        ImGui.TextDisabled($"Completion list: {plugin.Game.CompletedState}  |  Game near-completion list: {plugin.Game.NearState}  |  " +
                           $"Saved counts: {plugin.CurrentProgress.Count}");
        ImGui.TextWrapped(plugin.Status);
    }

    private void DrawFilters()
    {
        ImGui.SetNextItemWidth(220);
        ImGui.InputTextWithHint("##search", "Search name, description, category", ref search, 128);
        ImGui.SameLine();

        var kinds = plugin.Catalog.Kinds;
        var kindLabel = kindFilter == 0 ? "All groups" : kinds.FirstOrDefault(k => k.Id == kindFilter).Name ?? "All groups";
        ImGui.SetNextItemWidth(150);
        if (ImGui.BeginCombo("##kind", kindLabel))
        {
            if (ImGui.Selectable("All groups", kindFilter == 0)) { kindFilter = 0; categoryFilter = 0; }
            foreach (var kind in kinds)
                if (ImGui.Selectable($"{kind.Name}##k{kind.Id}", kindFilter == kind.Id)) { kindFilter = kind.Id; categoryFilter = 0; }
            ImGui.EndCombo();
        }

        ImGui.SameLine();
        var categories = kindFilter == 0
            ? kinds.SelectMany(k => k.Categories).ToList()
            : kinds.FirstOrDefault(k => k.Id == kindFilter).Categories?.ToList() ?? [];
        var categoryLabel = categoryFilter == 0 ? "All categories" : categories.FirstOrDefault(c => c.Id == categoryFilter).Name ?? "All categories";
        ImGui.SetNextItemWidth(170);
        if (ImGui.BeginCombo("##category", categoryLabel))
        {
            if (ImGui.Selectable("All categories", categoryFilter == 0)) categoryFilter = 0;
            foreach (var category in categories)
            {
                if (Config.ExcludedCategories.Contains(category.Id)) continue;
                if (ImGui.Selectable($"{category.Name}##c{category.Id}", categoryFilter == category.Id)) categoryFilter = category.Id;
            }
            ImGui.EndCombo();
        }

        ImGui.SameLine();
        var min = Config.MinPercent;
        ImGui.SetNextItemWidth(150);
        if (ImGui.SliderFloat("Min %", ref min, 0, 99, "%.0f%%"))
        {
            Config.MinPercent = Math.Clamp(min, 0, 99.9f);
            plugin.SaveSoon();
        }

        var includeNear = Config.IncludeNearCompletionWithoutCounts;
        if (ImGui.Checkbox("Include the game's near-completion picks before their counts arrive", ref includeNear))
        {
            Config.IncludeNearCompletionWithoutCounts = includeNear;
            plugin.SaveSoon();
        }
    }

    private void DrawList()
    {
        DrawToolbar();
        ImGui.Separator();
        DrawFilters();

        var filter = new ProgressFilter
        {
            Search = search,
            KindId = kindFilter,
            CategoryId = categoryFilter,
            ExcludedCategories = Config.ExcludedCategories,
            MaxRows = Config.MaxRows,
            MinPercent = Config.MinPercent,
            IncludeNearCompletionWithoutCounts = Config.IncludeNearCompletionWithoutCounts,
            Sort = sort,
            Descending = descending,
        };
        shownRows = ProgressQuery.Build(plugin.Catalog.All, plugin.CurrentProgress, plugin.Game.IsComplete, plugin.Game.IsNearCompletion, filter);

        ImGui.TextDisabled($"{shownRows.Count} achievement(s) at or above {Config.MinPercent:0}%" + (Config.MaxRows > 0 ? $" (limit {Config.MaxRows})" : string.Empty));

        const ImGuiTableFlags flags = ImGuiTableFlags.Sortable | ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerV |
                                      ImGuiTableFlags.ScrollY | ImGuiTableFlags.Resizable | ImGuiTableFlags.SizingStretchProp;
        if (!ImGui.BeginTable("##progress", 8, flags, new Vector2(0, ImGui.GetContentRegionAvail().Y))) return;

        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("Achievement", ImGuiTableColumnFlags.WidthStretch, 3.0f);
        ImGui.TableSetupColumn("Category", ImGuiTableColumnFlags.WidthStretch, 1.8f);
        ImGui.TableSetupColumn("Progress", ImGuiTableColumnFlags.WidthStretch, 1.3f);
        ImGui.TableSetupColumn("%", ImGuiTableColumnFlags.WidthStretch | ImGuiTableColumnFlags.DefaultSort | ImGuiTableColumnFlags.PreferSortDescending, 1.4f);
        ImGui.TableSetupColumn("Left", ImGuiTableColumnFlags.WidthStretch, 0.9f);
        ImGui.TableSetupColumn("Pts", ImGuiTableColumnFlags.WidthStretch | ImGuiTableColumnFlags.PreferSortDescending, 0.5f);
        ImGui.TableSetupColumn("Updated", ImGuiTableColumnFlags.WidthStretch | ImGuiTableColumnFlags.PreferSortDescending, 0.8f);
        ImGui.TableSetupColumn("##actions", ImGuiTableColumnFlags.WidthFixed | ImGuiTableColumnFlags.NoSort, 110);
        ImGui.TableHeadersRow();

        var specs = ImGui.TableGetSortSpecs();
        if (specs.SpecsDirty && specs.SpecsCount > 0)
        {
            var spec = specs.Specs;
            if (spec.ColumnIndex >= 0 && spec.ColumnIndex < Columns.Length)
            {
                sort = Columns[spec.ColumnIndex];
                descending = spec.SortDirection == ImGuiSortDirection.Descending;
            }
            specs.SpecsDirty = false;
        }

        var now = DateTime.UtcNow;
        foreach (var row in shownRows)
        {
            var info = row.Info;
            ImGui.TableNextRow();
            ImGui.PushID((int)info.Id);

            ImGui.TableNextColumn();
            ImGui.TextUnformatted(info.Name);
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip(info.Description + (row.GameNearCompletion ? "\n\nOn the game's Near Completion list." : string.Empty));

            ImGui.TableNextColumn();
            ImGui.TextUnformatted(string.IsNullOrEmpty(info.KindName) ? info.CategoryName : $"{info.KindName} / {info.CategoryName}");

            ImGui.TableNextColumn();
            if (row.Progress is { } p) ImGui.TextUnformatted($"{p.Current:N0} / {p.Max:N0}");
            else ImGui.TextDisabled(info.Target is { } target ? $"? / {target:N0}" : "?");

            ImGui.TableNextColumn();
            if (row.Progress is not null) ImGui.ProgressBar((float)(row.Percent / 100.0), new Vector2(-1, 0), $"{row.Percent:0.0}%");
            else ImGui.TextDisabled(plugin.Queue.InFlight == info.Id ? "reading..." : "not read yet");

            ImGui.TableNextColumn();
            if (row.Progress is not null) ImGui.TextUnformatted($"{row.Remaining:N0}");

            ImGui.TableNextColumn();
            ImGui.TextUnformatted(info.Points.ToString());

            ImGui.TableNextColumn();
            if (row.Progress is { } observed) ImGui.TextDisabled(Age(now - observed.ObservedUtc));

            ImGui.TableNextColumn();
            if (ImGui.SmallButton("Refresh")) plugin.RefreshOne(info.Id);
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Re-read this achievement's count.");
            ImGui.SameLine();
            if (ImGui.SmallButton("Open")) plugin.Game.OpenInGame(info.Id);
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Show it in the game's Achievements window.");

            ImGui.PopID();
        }

        ImGui.EndTable();
    }

    private void DrawCategories()
    {
        ImGui.TextWrapped("Switched-off categories are neither scanned nor listed. Only achievements with steps to count " +
                          "(counters, levels, ranks, sets) are scanned; one-off achievements have no progress to read.");
        if (ImGui.Button("All on")) { Config.ExcludedCategories.Clear(); plugin.SaveSoon(); }
        ImGui.SameLine();
        if (ImGui.Button("All off"))
        {
            foreach (var category in plugin.Catalog.Kinds.SelectMany(k => k.Categories)) Config.ExcludedCategories.Add(category.Id);
            plugin.SaveSoon();
        }

        var counters = plugin.Catalog.All.Where(a => a.Scannable).GroupBy(a => a.CategoryId).ToDictionary(g => g.Key, g => g.Count());
        ImGui.BeginChild("##categories", new Vector2(0, 0));
        foreach (var kind in plugin.Catalog.Kinds)
        {
            var onCount = kind.Categories.Count(c => !Config.ExcludedCategories.Contains(c.Id));
            var open = ImGui.TreeNodeEx($"{(string.IsNullOrEmpty(kind.Name) ? "Other" : kind.Name)} ({onCount}/{kind.Categories.Count} on)###kind{kind.Id}");
            ImGui.SameLine(ImGui.GetContentRegionAvail().X - 90);
            ImGui.PushID((int)kind.Id);
            if (ImGui.SmallButton("on")) { foreach (var c in kind.Categories) Config.ExcludedCategories.Remove(c.Id); plugin.SaveSoon(); }
            ImGui.SameLine();
            if (ImGui.SmallButton("off")) { foreach (var c in kind.Categories) Config.ExcludedCategories.Add(c.Id); plugin.SaveSoon(); }
            ImGui.PopID();
            if (!open) continue;

            foreach (var category in kind.Categories)
            {
                var on = !Config.ExcludedCategories.Contains(category.Id);
                counters.TryGetValue(category.Id, out var count);
                if (ImGui.Checkbox($"{category.Name} ({count} with progress)##cat{category.Id}", ref on))
                {
                    if (on) Config.ExcludedCategories.Remove(category.Id); else Config.ExcludedCategories.Add(category.Id);
                    plugin.SaveSoon();
                }
            }
            ImGui.TreePop();
        }
        ImGui.EndChild();
    }

    private void DrawSettings()
    {
        var delay = Config.RequestDelayMs;
        ImGui.SetNextItemWidth(200);
        if (ImGui.SliderInt("Pause between requests (ms)", ref delay, 750, 5000))
        {
            Config.RequestDelayMs = delay;
            plugin.ApplyRequestDelay();
            plugin.SaveSoon();
        }
        ImGui.TextDisabled("Progress is asked from the server one achievement at a time, like clicking through the Achievements window.");

        var rescan = Config.RescanAfterHours;
        ImGui.SetNextItemWidth(200);
        if (ImGui.SliderInt("Re-read saved counts after (hours)", ref rescan, 0, 168))
        {
            Config.RescanAfterHours = rescan;
            plugin.SaveSoon();
        }

        var maxRows = Config.MaxRows;
        ImGui.SetNextItemWidth(200);
        if (ImGui.InputInt("Max rows (0 = no limit)", ref maxRows))
        {
            Config.MaxRows = Math.Max(0, maxRows);
            plugin.SaveSoon();
        }

        var showServerBar = Config.ShowServerBar;
        if (ImGui.Checkbox("Show AP button on the server info bar", ref showServerBar))
            plugin.SetServerBarVisible(showServerBar);

        var scanOnOpen = Config.ScanOnFirstOpen;
        if (ImGui.Checkbox("Scan when the window is first opened each session", ref scanOnOpen))
        {
            Config.ScanOnFirstOpen = scanOnOpen;
            plugin.SaveSoon();
        }

        var leve = Config.LevefarmerEnabled;
        if (ImGui.Checkbox("Enable Levefarmer (adds a Levefarmer tab)", ref leve))
        {
            Config.LevefarmerEnabled = leve;
            if (!leve) plugin.Levefarmer.Stop("Levefarmer switched off.");
            plugin.SaveSoon();
        }
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Repeats an item turn-in leve for leve achievements. Needs vnavmesh and TextAdvance.");

        ImGui.Spacing();
        if (ImGui.Button("Forget saved counts for this character"))
        {
            if (Config.Progress.Remove(plugin.CurrentCharacterKey)) plugin.SaveSoon();
        }

        ImGui.Spacing();
        ImGui.TextDisabled($"Progress replies: {(plugin.Game.Hooked ? "hooked" : "polled")}  |  sent this session: {plugin.SentThisSession}  |  " +
                           $"replies: {plugin.RepliesThisSession}  |  no reply: {plugin.Queue.TimedOut}");
    }

    private void DrawLevefarmer()
    {
        var farmer = plugin.Levefarmer;
        ImGui.TextWrapped("Repeats one item turn-in leve (tradecraft or fieldcraft): accept it at the levemete, hand the " +
                          "items to the client, and start again until allowances or items run out. Stand in the same zone " +
                          "as both NPCs; the farmer walks but does not teleport. Requires vnavmesh and TextAdvance.");
        ImGui.TextColored(farmer.HasVnavmesh ? new Vector4(0.5f, 1, 0.5f, 1) : new Vector4(1, 0.4f, 0.4f, 1), $"vnavmesh: {(farmer.HasVnavmesh ? "loaded" : "missing")}");
        ImGui.SameLine();
        ImGui.TextColored(farmer.HasTextAdvance ? new Vector4(0.5f, 1, 0.5f, 1) : new Vector4(1, 0.4f, 0.4f, 1), $"TextAdvance: {(farmer.HasTextAdvance ? "loaded" : "missing")}");
        ImGui.SameLine();
        ImGui.TextUnformatted($"Allowances: {Levefarmer.RemainingAllowances()}");

        ImGui.BeginDisabled(farmer.Running);
        if (ImGui.Button("Set levemete = target") && farmer.RecordTarget() is { } mete) { Config.LevemeteNpc = mete; Config.LeveId = 0; plugin.SaveSoon(); }
        ImGui.SameLine();
        ImGui.TextUnformatted(Config.LevemeteNpc?.Name ?? "(not set)");
        if (ImGui.Button("Set client = target") && farmer.RecordTarget() is { } client) { Config.ClientNpc = client; plugin.SaveSoon(); }
        ImGui.SameLine();
        ImGui.TextUnformatted(Config.ClientNpc?.Name ?? "(not set)");

        var menuText = Config.LevemeteMenuText;
        ImGui.SetNextItemWidth(200);
        if (ImGui.InputText("Levemete menu entry", ref menuText, 64)) { Config.LevemeteMenuText = menuText; plugin.SaveSoon(); }
        var stopAfter = Config.StopAfter;
        ImGui.SetNextItemWidth(200);
        if (ImGui.InputInt("Stop after turn-ins (0 = no limit)", ref stopAfter)) { Config.StopAfter = Math.Max(0, stopAfter); plugin.SaveSoon(); }

        var options = farmer.LevesFor(Config.LevemeteNpc?.DataId ?? 0);
        var chosen = options.FirstOrDefault(o => o.LeveId == Config.LeveId);
        ImGui.SetNextItemWidth(420);
        if (ImGui.BeginCombo("Leve", chosen is null ? "(pick a leve)" : $"Lv{chosen.Level} {chosen.Name}"))
        {
            foreach (var o in options)
            {
                var have = Levefarmer.ItemCount(o.ItemId);
                if (ImGui.Selectable($"Lv{o.Level} {o.Name} - {o.ItemCount * o.Repeats}x {o.ItemName} (have {have})##l{o.LeveId}", o.LeveId == Config.LeveId))
                {
                    Config.LeveId = o.LeveId;
                    plugin.SaveSoon();
                }
            }
            ImGui.EndCombo();
        }
        ImGui.EndDisabled();

        if (farmer.Running) { if (ImGui.Button("Stop")) farmer.Stop("Stopped."); }
        else if (ImGui.Button("Start")) farmer.Start(Config);
        ImGui.SameLine();
        ImGui.TextWrapped($"{farmer.Status}  (turn-ins this run: {farmer.Completed})");
    }

    private static string Age(TimeSpan age) =>
        age.TotalDays >= 1 ? $"{(int)age.TotalDays}d"
        : age.TotalHours >= 1 ? $"{(int)age.TotalHours}h"
        : age.TotalMinutes >= 1 ? $"{(int)age.TotalMinutes}m"
        : "now";
}
