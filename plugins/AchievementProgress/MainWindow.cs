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
        if (Config.LevefarmerEnabled && ImGui.BeginTabItem("Leves")) { DrawLeves(); ImGui.EndTabItem(); }
        if (Config.HuntingLogEnabled && ImGui.BeginTabItem("Hunting Log")) { DrawHuntingLog(); ImGui.EndTabItem(); }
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
        if (ImGui.Checkbox("Enable Leves tab and Levefarmer", ref leve))
        {
            Config.LevefarmerEnabled = leve;
            if (!leve) plugin.Levefarmer.Stop("Levefarmer switched off.");
            plugin.SaveSoon();
        }
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Lists every leve with what you have completed, and farms queued crafting and fisher leves. The farmer needs vnavmesh and TextAdvance.");

        var hunt = Config.HuntingLogEnabled;
        if (ImGui.Checkbox("Enable Hunting Log tab and hunter", ref hunt))
        {
            Config.HuntingLogEnabled = hunt;
            if (!hunt) plugin.Hunter.Stop("Hunting log switched off.");
            plugin.SaveSoon();
        }
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Shows your class or Grand Company hunting log and hunts its open entries. Needs vnavmesh, and BossMod or RotationSolver Reborn.");

        ImGui.Spacing();
        if (ImGui.Button("Forget saved counts for this character"))
        {
            if (Config.Progress.Remove(plugin.CurrentCharacterKey)) plugin.SaveSoon();
        }

        ImGui.Spacing();
        ImGui.TextDisabled($"Progress replies: {(plugin.Game.Hooked ? "hooked" : "polled")}  |  sent this session: {plugin.SentThisSession}  |  " +
                           $"replies: {plugin.RepliesThisSession}  |  no reply: {plugin.Queue.TimedOut}");
    }

    private static readonly Vector4 Good = new(0.5f, 1, 0.5f, 1);
    private static readonly Vector4 Bad = new(1, 0.45f, 0.45f, 1);
    private static readonly string[] KindNames = ["Battle", "Gathering", "Crafting"];
    private string leveSearch = string.Empty;
    private int leveSortColumn = 1;
    private bool leveSortDescending;

    /// <summary>Orders the leve list by the clicked column; ties keep level, then name order.</summary>
    private List<LeveInfo> SortLeves(List<LeveInfo> rows)
    {
        IOrderedEnumerable<LeveInfo> ordered = leveSortColumn switch
        {
            0 => Order(rows, l => LeveCatalog.IsCompleted(l.Id) ? 1 : 0),
            2 => Order(rows, l => l.Name),
            3 => Order(rows, l => l.JobName),
            4 => Order(rows, l => l.PlaceName),
            5 => Order(rows, l => l.ItemId == 0 ? -1 : LeveCatalog.ItemCount(l.ItemId) >= l.ItemCount ? 1 : 0),
            6 => Order(rows, l => l.Gil),
            -1 => rows.OrderBy(l => 0),
            _ => Order(rows, l => l.Level),
        };
        return ordered.ThenBy(l => l.Level).ThenBy(l => l.Name).ToList();
    }

    private IOrderedEnumerable<LeveInfo> Order<TKey>(IEnumerable<LeveInfo> rows, Func<LeveInfo, TKey> key) =>
        leveSortDescending ? rows.OrderByDescending(key) : rows.OrderBy(key);

    private int huntRankView;

    private static readonly string[] HuntCombatNames = ["BossMod", "RotationSolver", "Wrath Combo"];

    private void DrawHuntingLog()
    {
        var hunter = plugin.Hunter;
        ImGui.TextColored(hunter.HasVnavmesh ? Good : Bad, $"vnavmesh: {(hunter.HasVnavmesh ? "loaded" : "missing (required)")}");
        ImGui.SameLine();
        // Only the combat plugin chosen below matters, so only its status is shown.
        var combatLoaded = Config.HuntCombatMode switch { 0 => hunter.HasBossMod, 1 => hunter.HasRotationSolver, _ => hunter.HasWrath };
        var combatName = HuntCombatNames[Math.Clamp(Config.HuntCombatMode, 0, HuntCombatNames.Length - 1)];
        ImGui.TextColored(combatLoaded ? Good : Bad, $"{combatName}: {(combatLoaded ? "loaded" : "missing (required)")}");
        ImGui.TextWrapped("The hunter teleports to each open entry's zone, walks to the area the log names, targets the monster and " +
                          "lets the chosen combat plugin (BossMod, RotationSolver Reborn or Wrath Combo) fight. Kills are read from the game's own hunting log. It stops when the " +
                          "rank is done, on death, a duty pop, or when you press Stop. Entries inside dungeons are skipped.");

        if (hunter.Running)
        {
            if (ImGui.Button("Stop")) hunter.Stop("Stopped.");
        }
        else
        {
            var blocker = hunter.StartBlocker(Config);
            ImGui.BeginDisabled(blocker is not null);
            if (ImGui.Button("Start")) hunter.Start(Config);
            ImGui.EndDisabled();
            if (blocker is not null) { ImGui.SameLine(); ImGui.TextColored(Bad, blocker); }
        }
        ImGui.TextWrapped(hunter.Status);
        ImGui.BeginDisabled(hunter.ApproachPosition() is null);
        if (ImGui.Button("Copy approach position") && hunter.ApproachPosition() is { } position)
            ImGui.SetClipboardText(position);
        ImGui.EndDisabled();
        if (ImGui.CollapsingHeader("Recent route stalls"))
        {
            if (hunter.RecentRouteStalls.Count == 0) ImGui.TextDisabled("No route stalls this session.");
            else
            {
                if (ImGui.Button("Copy route stalls"))
                    ImGui.SetClipboardText(string.Join(Environment.NewLine, hunter.RecentRouteStalls));
                foreach (var stall in hunter.RecentRouteStalls.Reverse())
                    ImGui.TextWrapped(stall);
            }
        }

        ImGui.BeginDisabled(hunter.Running);
        var source = Config.HuntSource;
        ImGui.SetNextItemWidth(180);
        if (ImGui.Combo("Log", ref source, HuntingLogRunner.SourceNames, HuntingLogRunner.SourceNames.Length)) { Config.HuntSource = source; plugin.SaveSoon(); }
        ImGui.SameLine();
        var combat = Config.HuntCombatMode;
        ImGui.SetNextItemWidth(140);
        if (ImGui.Combo("Combat", ref combat, HuntCombatNames, HuntCombatNames.Length)) { Config.HuntCombatMode = combat; plugin.SaveSoon(); }
        if (Config.HuntCombatMode == 0)
        {
            ImGui.SameLine();
            var preset = Config.HuntBossModPreset;
            ImGui.SetNextItemWidth(140);
            if (ImGui.InputText("BossMod preset##hunt", ref preset, 64)) { Config.HuntBossModPreset = preset; plugin.SaveSoon(); }
        }
        ImGui.SameLine();
        var mount = Config.HuntUseMount;
        if (ImGui.Checkbox("Mount for long walks##hunt", ref mount)) { Config.HuntUseMount = mount; plugin.SaveSoon(); }
        ImGui.EndDisabled();

        if (hunter.SelectedLog(Config) is not { } log) return;
        var rank = HuntingLogCatalog.CurrentRank(log.NoteIndex);
        ImGui.Separator();
        ImGui.TextUnformatted($"{log.Name} hunting log, rank {rank + 1}/{log.Ranks}");
        ImGui.SameLine();
        var rankNames = new[] { "Current rank" }.Concat(Enumerable.Range(1, log.Ranks).Select(r => $"Rank {r}")).ToArray();
        ImGui.SetNextItemWidth(130);
        ImGui.Combo("Show##huntRank", ref huntRankView, rankNames, rankNames.Length);
        huntRankView = Math.Clamp(huntRankView, 0, rankNames.Length - 1);
        var shown = huntRankView == 0 ? rank : huntRankView - 1;
        if (shown != rank)
            ImGui.TextDisabled(shown < rank ? "An earlier rank: all done." : "A later rank: kills are counted once you reach it; the hunter only works on your current rank.");
        if (!ImGui.BeginTable("##hunt", 4, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.ScrollY)) return;
        ImGui.TableSetupColumn("Monster", ImGuiTableColumnFlags.WidthStretch, 2);
        ImGui.TableSetupColumn("Kills", ImGuiTableColumnFlags.WidthFixed, 60);
        ImGui.TableSetupColumn("Where", ImGuiTableColumnFlags.WidthStretch, 3);
        ImGui.TableSetupColumn("State", ImGuiTableColumnFlags.WidthStretch, 1.5f);
        ImGui.TableHeadersRow();
        foreach (var e in log.Entries.Where(e => e.Rank == shown))
            foreach (var t in e.Targets)
            {
                var kills = shown < rank ? t.Needed : shown > rank ? 0 : HuntingLogCatalog.Kills(log.NoteIndex, e.Index, t.Slot);
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.TextUnformatted(t.Name);
                ImGui.TableNextColumn();
                ImGui.TextColored(kills >= t.Needed ? Good : new Vector4(1, 1, 1, 1), $"{Math.Min(kills, t.Needed)}/{t.Needed}");
                ImGui.TableNextColumn();
                ImGui.TextUnformatted(string.IsNullOrEmpty(t.LocationName) ? t.ZoneName : $"{t.LocationName}, {t.ZoneName}");
                ImGui.TableNextColumn();
                var why = HuntingLogRunner.Huntable(t);
                if (kills >= t.Needed) ImGui.TextColored(Good, "done");
                else if (shown > rank) ImGui.TextDisabled("locked");
                else if (hunter.Running && hunter.Target == t && hunter.Entry == e) ImGui.TextUnformatted("hunting");
                else if (why is not null) ImGui.TextColored(Bad, why);
            }
        ImGui.EndTable();
    }

    private void DrawLeves()
    {
        var farmer = plugin.Levefarmer;
        var leves = plugin.Leves;

        ImGui.TextColored(farmer.HasVnavmesh ? Good : Bad, $"vnavmesh: {(farmer.HasVnavmesh ? "loaded" : "missing")}");
        ImGui.SameLine();
        ImGui.TextColored(farmer.HasTextAdvance ? Good : Bad, $"TextAdvance: {(farmer.HasTextAdvance ? "loaded" : "missing")}");
        ImGui.SameLine();
        ImGui.TextUnformatted($"Allowances: {Levefarmer.RemainingAllowances()}  |  Accepted: {Levefarmer.AcceptedLeves()}/16");
        var allDone = leves.All.Count(l => LeveCatalog.IsCompleted(l.Id));
        ImGui.SameLine();
        ImGui.TextDisabled($"|  Leves completed: {allDone}/{leves.All.Count}");

        if (!ImGui.BeginTabBar("##leveTabs")) return;
        if (ImGui.BeginTabItem("Browse")) { DrawLeveBrowser(leves); ImGui.EndTabItem(); }
        if (ImGui.BeginTabItem($"Queue ({Config.LeveQueue.Count})###leveQueue")) { DrawLeveQueue(leves, farmer); ImGui.EndTabItem(); }
        ImGui.EndTabBar();
    }

    private void DrawLeveBrowser(LeveCatalog leves)
    {
        var kindIndex = Config.LeveBrowserKind;
        for (var i = 0; i < KindNames.Length; i++)
        {
            if (i > 0) ImGui.SameLine();
            var kind = (LeveKind)i;
            var total = leves.All.Count(l => l.Kind == kind);
            var done = leves.All.Count(l => l.Kind == kind && LeveCatalog.IsCompleted(l.Id));
            if (ImGui.RadioButton($"{KindNames[i]} ({done}/{total})", ref kindIndex, i))
            {
                Config.LeveBrowserKind = kindIndex;
                Config.LeveBrowserPlace = 0;
                plugin.SaveSoon();
            }
        }
        var browseKind = (LeveKind)Config.LeveBrowserKind;

        var places = leves.Places(browseKind).ToList();
        var placeLabel = Config.LeveBrowserPlace == 0 ? "All zones" : places.FirstOrDefault(p => p.PlaceId == Config.LeveBrowserPlace).Name ?? "All zones";
        ImGui.SetNextItemWidth(240);
        if (ImGui.BeginCombo("##levePlace", placeLabel))
        {
            if (ImGui.Selectable("All zones", Config.LeveBrowserPlace == 0)) { Config.LeveBrowserPlace = 0; plugin.SaveSoon(); }
            foreach (var place in places)
            {
                var inPlace = leves.All.Where(l => l.Kind == browseKind && l.PlaceId == place.PlaceId).ToList();
                var done = inPlace.Count(l => LeveCatalog.IsCompleted(l.Id));
                if (ImGui.Selectable($"{place.Name} ({done}/{inPlace.Count})##p{place.PlaceId}", Config.LeveBrowserPlace == place.PlaceId))
                {
                    Config.LeveBrowserPlace = place.PlaceId;
                    plugin.SaveSoon();
                }
            }
            ImGui.EndCombo();
        }
        ImGui.SameLine();
        ImGui.SetNextItemWidth(200);
        ImGui.InputTextWithHint("##leveSearch", "Search leve, job or item", ref leveSearch, 64);
        ImGui.SameLine();
        var hide = Config.LeveHideCompleted;
        if (ImGui.Checkbox("Hide completed", ref hide)) { Config.LeveHideCompleted = hide; plugin.SaveSoon(); }

        var rows = leves.All.Where(l => l.Kind == browseKind && (Config.LeveBrowserPlace == 0 || l.PlaceId == Config.LeveBrowserPlace))
            .Where(l => !Config.LeveHideCompleted || !LeveCatalog.IsCompleted(l.Id))
            .Where(l => leveSearch.Length == 0 || l.Name.Contains(leveSearch, StringComparison.OrdinalIgnoreCase) ||
                        l.JobName.Contains(leveSearch, StringComparison.OrdinalIgnoreCase) || l.ItemName.Contains(leveSearch, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (browseKind == LeveKind.Battle)
            ImGui.TextDisabled("Battlecraft leves can be queued; set how the farmer fights in the Queue tab. Grand Company leves are tracked only.");
        else if (browseKind == LeveKind.Gathering)
            ImGui.TextDisabled("Fisher leves can be queued. Miner and botanist leves are tracked only; the farmer does not gather.");

        const ImGuiTableFlags flags = ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.ScrollY |
                                      ImGuiTableFlags.Resizable | ImGuiTableFlags.SizingStretchProp |
                                      ImGuiTableFlags.Sortable | ImGuiTableFlags.SortTristate;
        if (!ImGui.BeginTable("##leves", 8, flags, new Vector2(0, ImGui.GetContentRegionAvail().Y))) return;
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("Done", ImGuiTableColumnFlags.WidthFixed, 40);
        ImGui.TableSetupColumn("Lv", ImGuiTableColumnFlags.WidthFixed | ImGuiTableColumnFlags.DefaultSort, 30);
        ImGui.TableSetupColumn("Leve", ImGuiTableColumnFlags.WidthStretch, 3);
        ImGui.TableSetupColumn("Job", ImGuiTableColumnFlags.WidthStretch, 1.2f);
        ImGui.TableSetupColumn("Zone", ImGuiTableColumnFlags.WidthStretch, 1.5f);
        ImGui.TableSetupColumn("Items (have/need)", ImGuiTableColumnFlags.WidthStretch, 2.2f);
        ImGui.TableSetupColumn("Reward", ImGuiTableColumnFlags.WidthStretch | ImGuiTableColumnFlags.PreferSortDescending, 1.2f);
        ImGui.TableSetupColumn("##q", ImGuiTableColumnFlags.WidthFixed | ImGuiTableColumnFlags.NoSort, 70);
        ImGui.TableHeadersRow();

        var specs = ImGui.TableGetSortSpecs();
        if (specs.SpecsDirty)
        {
            leveSortColumn = specs.SpecsCount > 0 ? specs.Specs.ColumnIndex : -1;
            leveSortDescending = specs.SpecsCount > 0 && specs.Specs.SortDirection == ImGuiSortDirection.Descending;
            specs.SpecsDirty = false;
        }
        rows = SortLeves(rows);

        foreach (var leve in rows)
        {
            ImGui.TableNextRow();
            ImGui.PushID((int)leve.Id);
            ImGui.TableNextColumn();
            if (LeveCatalog.IsCompleted(leve.Id)) ImGui.TextColored(Good, "done");
            else ImGui.TextDisabled("-");
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(leve.Level.ToString());
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(leve.Name);
            if (LeveCatalog.IsAccepted(leve.Id)) { ImGui.SameLine(); ImGui.TextColored(Good, "(accepted)"); }
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(leve.JobName);
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(leve.PlaceName);
            ImGui.TableNextColumn();
            if (leve.ItemId != 0)
            {
                var have = LeveCatalog.ItemCount(leve.ItemId);
                ImGui.TextColored(have >= leve.ItemCount ? Good : Bad, $"{leve.ItemName} {have}/{leve.ItemCount}");
                if (leve.Deliveries > 1 && ImGui.IsItemHovered())
                    ImGui.SetTooltip($"Up to {leve.Deliveries} deliveries ({leve.ItemCount * leve.Deliveries} items) for bonus rewards.");
            }
            ImGui.TableNextColumn();
            ImGui.TextUnformatted($"{leve.Gil:N0} gil");
            if (ImGui.IsItemHovered()) ImGui.SetTooltip($"{leve.Exp:N0} exp, {leve.AllowanceCost} allowance(s)");
            ImGui.TableNextColumn();
            if (leve.CanFarm)
            {
                var queued = Config.LeveQueue.Any(q => q.LeveId == leve.Id);
                ImGui.BeginDisabled(queued);
                if (ImGui.SmallButton(queued ? "queued" : "Queue"))
                {
                    Config.LeveQueue.Add(new QueuedLeve { LeveId = leve.Id });
                    plugin.SaveSoon();
                }
                ImGui.EndDisabled();
            }
            ImGui.PopID();
        }
        ImGui.EndTable();
    }

    private void DrawLeveQueue(LeveCatalog leves, Levefarmer farmer)
    {
        ImGui.TextWrapped("The farmer goes through the queue: it teleports to each levemete's zone and accepts every queued leve " +
                          "of the same type there. Delivery leves are handed in at their client; battle leves are started at " +
                          "their start point and fought with the combat option below. It repeats until the runs are done or " +
                          "items or allowances run out. Runs 0 = no limit.");

        if (farmer.Running)
        {
            if (ImGui.Button("Stop")) farmer.Stop("Stopped.");
            ImGui.SameLine();
            var after = farmer.StopAfterCurrent;
            if (ImGui.Checkbox("Stop after the current leve", ref after)) farmer.StopAfterCurrent = after;
        }
        else
        {
            var blocker = farmer.StartBlocker(Config);
            ImGui.BeginDisabled(blocker is not null);
            if (ImGui.Button("Start")) farmer.Start(Config);
            ImGui.EndDisabled();
            if (blocker is not null) { ImGui.SameLine(); ImGui.TextColored(Bad, blocker); }
        }
        ImGui.TextWrapped($"{farmer.Status}  (this run: {farmer.Completed}, all runs: {Config.LeveCompletions})");

        ImGui.BeginDisabled(farmer.Running);
        var keep = Config.KeepAllowances;
        ImGui.SetNextItemWidth(120);
        if (ImGui.InputInt("Keep allowances", ref keep)) { Config.KeepAllowances = Math.Clamp(keep, 0, 100); plugin.SaveSoon(); }
        ImGui.SameLine();
        var mount = Config.LeveUseMount;
        if (ImGui.Checkbox("Mount for long walks", ref mount)) { Config.LeveUseMount = mount; plugin.SaveSoon(); }
        ImGui.SameLine();
        var settle = Config.LeveSettleMs;
        ImGui.SetNextItemWidth(120);
        if (ImGui.SliderInt("Dialog wait (ms)", ref settle, 100, 2000)) { Config.LeveSettleMs = settle; plugin.SaveSoon(); }
        var combat = Config.LeveCombatMode;
        ImGui.SetNextItemWidth(160);
        if (ImGui.Combo("Battle leve combat", ref combat, Levefarmer.CombatModeNames, Levefarmer.CombatModeNames.Length))
        {
            Config.LeveCombatMode = combat;
            plugin.SaveSoon();
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("BossMod: activates a BossMod autorotation preset during the leve.\n" +
                             "RotationSolver: runs RotationSolver Reborn while the farmer picks targets.\n" +
                             "Wrath Combo: turns on Wrath Combo Auto-Rotation for your job while the farmer picks targets.\n" +
                             "Manual: the farmer does not attack; you or your own setup fight.");
        ImGui.SameLine();
        if (Config.LeveCombatMode == 0)
        {
            var preset = Config.LeveBossModPreset;
            ImGui.SetNextItemWidth(160);
            if (ImGui.InputText("BossMod preset", ref preset, 64)) { Config.LeveBossModPreset = preset; plugin.SaveSoon(); }
        }
        else if (Config.LeveCombatMode == 2)
        {
            var moves = Config.LeveManualMoves;
            if (ImGui.Checkbox("Still move to and target leve monsters", ref moves)) { Config.LeveManualMoves = moves; plugin.SaveSoon(); }
        }
        else ImGui.NewLine();

        if (ImGui.Button("Clear queue")) { Config.LeveQueue.Clear(); plugin.SaveSoon(); }
        ImGui.SameLine();
        if (ImGui.Button("Reset run counts")) { foreach (var q in Config.LeveQueue) q.Done = 0; plugin.SaveSoon(); }
        ImGui.EndDisabled();

        if (!ImGui.BeginTable("##queue", 6, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.SizingStretchProp)) return;
        ImGui.TableSetupColumn("Leve", ImGuiTableColumnFlags.WidthStretch, 3);
        ImGui.TableSetupColumn("Levemete", ImGuiTableColumnFlags.WidthStretch, 2);
        ImGui.TableSetupColumn("Items", ImGuiTableColumnFlags.WidthStretch, 2);
        ImGui.TableSetupColumn("Runs", ImGuiTableColumnFlags.WidthFixed, 140);
        ImGui.TableSetupColumn("State", ImGuiTableColumnFlags.WidthStretch, 1.6f);
        ImGui.TableSetupColumn("##move", ImGuiTableColumnFlags.WidthFixed, 80);
        ImGui.TableHeadersRow();

        var removeAt = -1;
        var moveUp = -1;
        for (var i = 0; i < Config.LeveQueue.Count; i++)
        {
            var entry = Config.LeveQueue[i];
            if (!leves.ById.TryGetValue(entry.LeveId, out var leve)) continue;
            ImGui.TableNextRow();
            ImGui.PushID(i);
            ImGui.TableNextColumn();
            ImGui.TextUnformatted($"Lv{leve.Level} {leve.Name}");
            if (farmer.CurrentLeveId == leve.Id) { ImGui.SameLine(); ImGui.TextColored(Good, "<"); }
            ImGui.TableNextColumn();
            ImGui.TextUnformatted($"{farmer.NpcName(leve.Levemete.NpcId)} ({leve.PlaceName})");
            ImGui.TableNextColumn();
            if (leve.IsBattle) ImGui.TextDisabled($"battle ({leve.JobName})");
            else
            {
                var have = LeveCatalog.ItemCount(leve.ItemId);
                ImGui.TextColored(have >= leve.ItemCount ? Good : Bad, $"{leve.ItemName} {have}/{leve.ItemCount}");
            }
            ImGui.TableNextColumn();
            var runs = entry.Runs;
            ImGui.SetNextItemWidth(80);
            ImGui.BeginDisabled(farmer.Running);
            if (ImGui.InputInt("##runs", ref runs)) { entry.Runs = Math.Max(0, runs); plugin.SaveSoon(); }
            ImGui.EndDisabled();
            ImGui.SameLine();
            ImGui.TextDisabled($"{entry.Done} done");
            ImGui.TableNextColumn();
            var blocker = Levefarmer.Blocker(leve, entry);
            if (LeveCatalog.IsAccepted(leve.Id)) ImGui.TextColored(Good, "accepted");
            else if (blocker is null) ImGui.TextColored(Good, "ready");
            else ImGui.TextColored(Bad, blocker);
            ImGui.TableNextColumn();
            ImGui.BeginDisabled(farmer.Running);
            if (ImGui.SmallButton("^") && i > 0) moveUp = i;
            ImGui.SameLine();
            if (ImGui.SmallButton("x")) removeAt = i;
            ImGui.EndDisabled();
            ImGui.PopID();
        }
        ImGui.EndTable();

        if (moveUp > 0) { (Config.LeveQueue[moveUp - 1], Config.LeveQueue[moveUp]) = (Config.LeveQueue[moveUp], Config.LeveQueue[moveUp - 1]); plugin.SaveSoon(); }
        if (removeAt >= 0) { Config.LeveQueue.RemoveAt(removeAt); plugin.SaveSoon(); }
    }

    private static string Age(TimeSpan age) =>
        age.TotalDays >= 1 ? $"{(int)age.TotalDays}d"
        : age.TotalHours >= 1 ? $"{(int)age.TotalHours}h"
        : age.TotalMinutes >= 1 ? $"{(int)age.TotalMinutes}m"
        : "now";
}
