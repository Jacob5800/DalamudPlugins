using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Memory;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel;
using Lumina.Excel.Sheets;
using NativeObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace RetainerPricer;

/// <summary>One submersible as the deployables table shows it: rank, part build (S/U/W/C/Y, + for modified), route.</summary>
public sealed record SubmarineOverview(string Name, int Rank, uint CurrentExp, uint NextLevelExp, string Build, string Route,
    DateTimeOffset? Returns, string RouteIds = "");

public sealed class SubmarineRoutePlan
{
    public string Name { get; set; } = "New plan";
    public List<uint> Points { get; set; } = [];
}

internal sealed record SubmarineState(int Index, string Name, DateTimeOffset? Returns, IReadOnlyList<BrokenPart> Broken, bool PartsKnown)
{
    public bool NeedsRepair => Broken.Count > 0;
}

/// <summary>
/// At the voyage control panel: for each submersible whose voyage is complete or that is idle, open its report
/// (the previous voyage log when idle) and redeploy it on the same route. A finished report is finalized first, parts
/// at 0% are repaired, and nothing is bought or re-routed; anything unexpected stops it.
/// </summary>
internal sealed unsafe class SubmarineController(IGameGui gui, IDataManager data, IObjectTable objects,
    ITargetManager targets, ICondition condition, NativeMarketBridge bridge, Func<bool> otherBusy,
    Func<bool> autoRetainerLoaded, IDalamudPluginInterface pi, WorkshopEntry workshop, Func<bool> travelEnabled,
    Func<bool> includeAirships, Func<bool> borrowSupplies, ISigScanner scanner, Func<ulong> contentId)
{
    private const uint PanelNameRow = 2005274, ManagementTalkRow = 721343, AirshipTalkRow = 721154;
    private const string SubmarineSheet = "custom/004/HouFixCompanySubmarine_00447", AirshipSheet = "custom/002/CmnDefCompanyCommanderBoard_00258";

    // Submersibles first, then airships when asked for: the same panel, report windows and steps, with their own menu text.
    private bool airships;
    private string Kind => airships ? "airship" : "submersible";
    private string KindText(uint submarineRow, uint airshipRow) => data.GetExcelSheet<RawRow>(name: airships ? AirshipSheet : SubmarineSheet)
        .GetRow(airships ? airshipRow : submarineRow).ReadStringColumn(1).ExtractText();
    private string ExitText() => KindText(6, 5);
    private string DeployText() => KindText(8, 7);
    private string LogText() => KindText(9, 8);
    private string RepairText() => KindText(11, 10);
    // A voyage covers up to 5 sectors and each can give two different items, so up to 10 new stacks.
    private const uint FreeSlotsToCollect = 10;
    private enum Stage { Idle, Travel, OpenPanel, ChooseSubmarines, PickVessel, Finalize, AfterFinalize, VesselMenu, Repair, Report, Confirm, Verify, Leave, ExitForChest, ExitAndStop, SupplyChest, CloseChest, ResumePanel, PickMap, PickPoints }

    /// <summary>Route plan points for a submersible by name, or null to redeploy on its last route.</summary>
    public Func<string, IReadOnlyList<uint>?>? PlanFor { get; set; }
    private IReadOnlyList<uint>? planRoute;
    private int planPoint;
    private DateTimeOffset pointsDoneAt;

    private IReadOnlyList<uint> CurrentRoute(int index)
    {
        var housing = HousingManager.Instance();
        if (housing == null || housing->WorkshopTerritory == null) return [];
        var sub = housing->WorkshopTerritory->Submersible.DataPointers[index].Value;
        if (sub == null) return [];
        var route = new List<uint>();
        foreach (var point in sub->CurrentExplorationPoints) if (point != 0) route.Add(point);
        return route;
    }

    private Stage stage;
    private readonly WorkshopChest chest = new(scanner);
    private readonly HashSet<(bool Airship, int Vessel, uint Item)> supplyAttempts = [];
    private uint supplyItem;
    private ulong supplyOwner;
    private int supplyTarget;
    private int? resumeVesselIndex;
    private bool returningSupplies;
    private string? finishAfterChest;
    private DateTimeOffset next, deadline;
    private readonly HashSet<int> handled = [];
    private readonly List<string> problems = [];
    private SubmarineState? vessel;
    private int redeployed, finalized;
    private int repairSlot = -1, repairTries;
    private bool unrepairedApproved, partsWarned, embarkRefused;
    private DateTimeOffset travelDeadline;

    /// <summary>Set while the player decides about a submersible there are not enough repair materials for.</summary>
    public string? MaterialsQuestion { get; private set; }

    public void AnswerMaterials(bool continueAnyway)
    {
        if (MaterialsQuestion is null || !IsRunning) return;
        MaterialsQuestion = null;
        var now = DateTimeOffset.UtcNow;
        deadline = now.AddSeconds(30);
        if (continueAnyway) { unrepairedApproved = true; Status = $"Continuing with {vessel!.Name} without repairing."; }
        else unrepairedSkip = true;
        bridge.LogAutomationDiagnostic($"Submarines: {vessel!.Name} short of repair materials; chose {(continueAnyway ? "continue anyway" : "skip")}.");
    }
    private bool unrepairedSkip;

    public bool IsRunning => stage != Stage.Idle;
    public bool AutoRetainerLoaded => autoRetainerLoaded();
    public string Status { get; private set; } = "Submarines are idle.";

    public IReadOnlyList<SubmarineState> Read() => Read(airships);

    public IReadOnlyList<SubmarineState> Read(bool forAirships)
    {
        var previous = airships;
        airships = forAirships;
        try { return ReadCurrentKind(); }
        finally { airships = previous; }
    }

    private IReadOnlyList<SubmarineState> ReadCurrentKind()
    {
        var result = new List<SubmarineState>();
        var housing = HousingManager.Instance();
        if (housing == null || housing->WorkshopTerritory == null) return result;
        var inventory = InventoryManager.Instance();
        var parts = inventory == null ? null : inventory->GetInventoryContainer(
            airships ? InventoryType.HousingInteriorPlacedItems1 : InventoryType.HousingInteriorPlacedItems2);
        for (var index = 0; index < 4; index++)
        {
            string name;
            uint returnTime;
            if (airships)
            {
                if (index >= housing->WorkshopTerritory->Airship.AirshipCount) continue;
                ref var ship = ref housing->WorkshopTerritory->Airship.Data[index];
                (name, returnTime) = (ship.NameString, ship.ReturnTime);
            }
            else
            {
                var sub = housing->WorkshopTerritory->Submersible.DataPointers[index].Value;
                if (sub == null) continue;
                (name, returnTime) = (sub->NameString, sub->ReturnTime);
            }
            if (string.IsNullOrEmpty(name)) continue;
            var broken = new List<BrokenPart>();
            var known = parts != null && parts->IsLoaded;
            if (known)
                for (var part = 0; part < 4; part++)
                {
                    // Airship components start at slot 30 in their inventory container.
                    var slotIndex = (airships ? 30 : 0) + index * 5 + part;
                    var slot = slotIndex < parts->Size ? parts->GetInventorySlot(slotIndex) : null;
                    if (slot == null || slot->IsEmpty()) { known = false; continue; }
                    if (slot->Condition == 0) broken.Add(new BrokenPart(part, RepairCost(slot->ItemId)));
                }
            result.Add(new SubmarineState(index, name,
                returnTime == 0 ? null : DateTimeOffset.FromUnixTimeSeconds(returnTime), broken, known));
        }
        return result;
    }

    /// <summary>Every voyage sector for the route plan editor, grouped by map.</summary>
    public IReadOnlyList<(uint Id, uint Map, string MapName, string Name, string Letter)> Sectors() =>
        data.GetExcelSheet<SubmarineExploration>()
            .Where(row => !row.StartingPoint && row.Map.RowId != 0 && !row.Destination.IsEmpty)
            .Select(row => (row.RowId, row.Map.RowId, row.Map.Value.Name.ExtractText(), row.Destination.ExtractText(), row.Location.ExtractText()))
            .ToList();

    /// <summary>Submersibles with rank, build and route; empty outside the workshop.</summary>
    public IReadOnlyList<SubmarineOverview> ReadOverview()
    {
        var result = new List<SubmarineOverview>();
        var housing = HousingManager.Instance();
        if (housing == null || housing->WorkshopTerritory == null) return result;
        var exploration = data.GetExcelSheet<SubmarineExploration>();
        for (var index = 0; index < 4; index++)
        {
            var sub = housing->WorkshopTerritory->Submersible.DataPointers[index].Value;
            if (sub == null || string.IsNullOrEmpty(sub->NameString)) continue;
            // SubmarinePart rows come in groups of four per class (hull, stern, bow, bridge): Shark, Unkiu, Whale,
            // Coelacanth, Syldra, then their modified versions.
            static string Part(ushort id) => id == 0 ? "?" : "SUWCY"[(id - 1) / 4 % 5] + ((id - 1) / 4 >= 5 ? "+" : "");
            var build = Part(sub->HullId) + Part(sub->SternId) + Part(sub->BowId) + Part(sub->BridgeId);
            var route = string.Empty;
            var ids = new List<uint>();
            foreach (var point in sub->CurrentExplorationPoints)
                if (point != 0 && exploration.TryGetRow(point, out var row)) { route += row.Location.ExtractText(); ids.Add(point); }
            result.Add(new SubmarineOverview(sub->NameString, sub->RankId, sub->CurrentExp, sub->NextLevelExp, build, route,
                sub->ReturnTime == 0 ? null : DateTimeOffset.FromUnixTimeSeconds(sub->ReturnTime), string.Join(",", ids)));
        }
        return result;
    }

    public void Start()
    {
        if (IsRunning) return;
        // AutoRetainer drives the same panel on its own; two plugins answering the same windows is unsafe.
        if (AutoRetainerLoaded) { Status = "Pause AutoRetainer (busy, multi mode or Retainer Sense) before redeploying submarines; it controls the same voyage control panel."; return; }
        if (otherBusy()) { Status = "Wait for other Retainer Pricer operations to finish."; return; }
        if (bridge.IsClientStateUnavailable) { Status = "Log in first."; return; }
        var atPanel = PanelInReach();
        if (!atPanel && !travelEnabled())
        { Status = "Stand next to the voyage control panel in your free company workshop, or enable Travel to the workshop."; return; }
        if (!atPanel)
        {
            // Getting there needs both: Lifestream enters the workshop, vnavmesh walks to the panel.
            try
            {
                _ = pi.GetIpcSubscriber<bool>("Lifestream.IsBusy").InvokeFunc();
                _ = pi.GetIpcSubscriber<bool>("vnavmesh.Path.IsRunning").InvokeFunc();
            }
            catch { Status = "Enable Lifestream and vnavmesh to travel to the workshop, or stand next to the voyage control panel."; return; }
        }
        handled.Clear();
        problems.Clear();
        supplyAttempts.Clear();
        resumeVesselIndex = null;
        finishAfterChest = null;
        if (chest.Unsettled)
        {
            if (supplyOwner != contentId()) { Status = "Log into the character that borrowed the Company Chest supplies."; return; }
            returningSupplies = true;
            finishAfterChest = "Previous run's supply return checked.";
            workshop.Reset();
            Move(Stage.SupplyChest, DateTimeOffset.UtcNow, "Returning supplies from the previous run...");
            return;
        }
        airships = false;
        vessel = null;
        redeployed = finalized = 0;
        embarkRefused = false;
        awaitClose = null;
        var now = DateTimeOffset.UtcNow;
        workshop.Reset();
        travelDeadline = now.AddMinutes(5);
        if (atPanel) Move(Stage.OpenPanel, now, "Opening the voyage control panel...");
        else Move(Stage.Travel, now, "Going to your free company workshop...");
    }

    private const uint NoMoreVoyagesRow = 6064;

    /// <summary>Watches for the game refusing a deployment, for voyages that could not be counted beforehand.</summary>
    public void NoteChat(string message)
    {
        if (IsRunning && message == data.GetExcelSheet<LogMessage>().GetRow(NoMoreVoyagesRow).Text.ExtractText())
            embarkRefused = true;
    }

    public void Stop(string reason = "Submarine redeploy stopped.")
    {
        if (!IsRunning) return;
        EndTravel();
        stage = Stage.Idle;
        airships = false;
        MaterialsQuestion = null;
        Status = $"{reason} {redeployed} redeployed.";
        if (chest.Unsettled) Status += $" Company Chest return pending. {chest.Outstanding}";
        bridge.LogAutomationDiagnostic($"Submarines: {Status}");
    }

    internal System.Action? BeforeSubmarineCollection { get; set; }

    public void Update()
    {
        if (!IsRunning) return;
        var now = DateTimeOffset.UtcNow;
        if (now < next) return;
        // Walking and travel keep the slower pace; menu steps run fast and wait for the clicked window instead.
        next = now.AddMilliseconds(stage is Stage.Travel or Stage.SupplyChest or Stage.ResumePanel ? 700 : 150);
        if (awaitClose != null)
        {
            if (now < awaitUntil && Addon(awaitClose) != null) return;
            awaitClose = null;
        }
        // The player may take any time to answer.
        if (MaterialsQuestion is not null) { deadline = now.AddSeconds(30); return; }
        // The trip to the workshop goes through loading screens, which are expected there.
        if (stage == Stage.Travel && (condition[ConditionFlag.BetweenAreas] || condition[ConditionFlag.BetweenAreas51]) &&
            !condition[ConditionFlag.LoggingOut] && !condition[ConditionFlag.SystemError])
        {
            workshop.Waiting(now);
            deadline = now.AddSeconds(30);
            if (now > travelDeadline) Stop("The trip to the workshop took too long.");
            return;
        }
        if (bridge.IsClientStateUnavailable || condition[ConditionFlag.InCombat] || condition[ConditionFlag.BoundByDuty])
        { Stop("Submarine redeploy stopped: character unavailable."); return; }
        if (now > deadline)
        {
            // Says what was on screen, so a stall can be diagnosed from the log.
            var open = string.Join(", ", new[] { "SelectString", "SelectYesno", "Talk", "AirShipExplorationResult", "AirShipExplorationDetail", "CompanyCraftSupply", "AirShipPartsMenu" }
                .Where(name => Addon(name) != null));
            bridge.LogAutomationDiagnostic($"Submarines stalled in {stage}: open=[{open}], menu=[{string.Join(" | ", MenuEntries())}]");
            Stop($"Submarine redeploy stopped: the game did not respond while '{Status}'. Check the open window.");
            return;
        }
        if (AutoRetainerLoaded) { Stop("Submarine redeploy stopped: AutoRetainer became active."); return; }
        try { if (!SkipCutscene(now)) Tick(now); }
        catch (Exception ex) { Stop("Submarine redeploy stopped: " + ex.Message); }
    }

    private void Tick(DateTimeOffset now)
    {
        if (embarkRefused && stage is Stage.Report or Stage.Confirm or Stage.Verify)
        {
            var window = Addon("AirShipExplorationDetail");
            if (window == null) window = Addon("AirShipExplorationResult");
            Fire(window, -1);
            StopAfterLeaving($"{vessel!.Name} was left docked: no more airships or submersibles may embark.", now);
            return;
        }
        switch (stage)
        {
            case Stage.Travel:
                Travel(now);
                break;

            case Stage.ExitAndStop:
                // Same exit as before a chest trip: wait for the report windows to go, close the voyage menu, then stop.
                if (Addon("AirShipExplorationDetail") != null || Addon("AirShipExplorationResult") != null) return;
                if (MenuEntries().Count > 0) { SelectLeave(); return; }
                if (!condition[ConditionFlag.OccupiedInEvent] && !condition[ConditionFlag.OccupiedInQuestEvent])
                {
                    var reason = stopAfterLeaving ?? "Submarine redeploy stopped.";
                    stopAfterLeaving = null;
                    Stop(reason);
                }
                break;

            case Stage.ExitForChest:
                if (Addon("AirShipExplorationDetail") != null || Addon("AirShipExplorationResult") != null) return;
                if (MenuEntries().Count > 0) { SelectLeave(); return; }
                if (!condition[ConditionFlag.OccupiedInEvent] && !condition[ConditionFlag.OccupiedInQuestEvent])
                {
                    workshop.Reset();
                    Move(Stage.SupplyChest, now, "Opening the workshop Company Chest...");
                }
                break;

            case Stage.SupplyChest:
                var chestWindow = Addon("FreeCompanyChest");
                if (chestWindow == null)
                {
                    if (NearestChest() is not { } target) { Stop("No Company Chest detected in this workshop."); return; }
                    if (!workshop.WalkTowards(target, now, "Walking to the Company Chest...", out var chestError))
                    {
                        if (chestError != null) Stop(chestError);
                        return;
                    }
                    targets.Target = target;
                    TargetSystem.Instance()->InteractWithObject((NativeObject*)target.Address);
                    next = now.AddSeconds(2);
                    return;
                }
                // Packed two-bit permissions for Items 1 through 5 in the current chest addon.
                var result = chest.Step(supplyItem, supplyTarget, returningSupplies, *(uint*)((byte*)chestWindow + 0x4DC), now);
                if (result == null) return;
                if (chest.HasUnconfirmedTransfer) { Stop(result); return; }
                if (result.Length > 0) problems.Add(result);
                var close = stackalloc AtkValue[2];
                close[0] = new AtkValue { Type = AtkValueType.Int, Int = -1 };
                close[1] = default;
                chestWindow->FireCallback(2, close, true);
                Move(Stage.CloseChest, now, "Closing the Company Chest...");
                break;

            case Stage.CloseChest:
                if (Addon("FreeCompanyChest") != null || condition[ConditionFlag.OccupiedInEvent] || condition[ConditionFlag.OccupiedInQuestEvent]) return;
                if (returningSupplies)
                {
                    Stop((finishAfterChest ?? "Voyages done.") + (problems.Count > 0 ? $" {string.Join("; ", problems)}." : ""));
                    return;
                }
                workshop.Reset();
                Move(Stage.ResumePanel, now, "Returning to the voyage control panel...");
                break;

            case Stage.ResumePanel:
                if (NearestPanel() is not { } resumePanel) { Stop("The voyage control panel could not be found."); return; }
                if (!workshop.WalkTowards(resumePanel, now, "Walking back to the voyage control panel...", out var returnError))
                {
                    if (returnError != null) Stop(returnError);
                    return;
                }
                Move(Stage.OpenPanel, now, "Reopening the voyage control panel...");
                break;

            case Stage.OpenPanel:
                if (MenuContains(ManagementText())) { Move(Stage.ChooseSubmarines, now, $"Choosing {Kind} management..."); return; }
                // This panel's menu has no entry for this kind (for example no airships): note it and close the panel.
                if (MenuEntries().Count > 0)
                {
                    problems.Add($"no {Kind} management was offered at this panel");
                    if (SelectLeave()) Move(Stage.Leave, now, "Closing the voyage control panel...");
                    return;
                }
                if (condition[ConditionFlag.OccupiedInEvent] || condition[ConditionFlag.OccupiedInQuestEvent]) return;
                if (!UsePanel()) { Stop("Stand next to the voyage control panel and start again."); return; }
                next = now.AddSeconds(2);
                break;

            case Stage.ChooseSubmarines:
                if (Select(text => text == ManagementText())) Move(Stage.PickVessel, now, $"Waiting for the {Kind} list...");
                break;

            case Stage.PickVessel:
                // The list is open once its closing "Nothing." entry is there.
                if (!MenuContains(ExitText())) return;
                var states = Read();
                if (states.Count == 0) return;
                // Finished voyages open their report directly; idle ones go through their previous voyage log.
                var due = states.FirstOrDefault(sub => !handled.Contains(sub.Index) &&
                    (resumeVesselIndex == null || sub.Index == resumeVesselIndex) &&
                    (sub.Returns is null || sub.Returns <= now) &&
                    // Finalize-only submersibles are only opened to collect a finished voyage.
                    (sub.Returns is not null || airships || BehaviorFor?.Invoke(sub.Name) != FinalizeOnly));
                if (resumeVesselIndex != null && due == null)
                {
                    Stop("The vessel changed while fetching Company Chest supplies.");
                    return;
                }
                resumeVesselIndex = null;
                if (due is null)
                {
                    if (Select(text => text == ExitText())) Move(Stage.Leave, now, "Closing the voyage control panel...");
                    return;
                }
                handled.Add(due.Index);
                partsWarned = false;
                // Checked before the report is opened: collecting into a full inventory leaves the window stuck.
                var inventory = InventoryManager.Instance();
                var free = inventory == null ? 0 : inventory->GetEmptySlotsInBag();
                if (due.Returns is not null && free < FreeSlotsToCollect)
                {
                    problems.Add($"{due.Name} was not collected: inventory is full ({free} free slot(s), {FreeSlotsToCollect} needed)");
                    Move(Stage.PickVessel, now, $"Inventory too full to collect {due.Name}.");
                    return;
                }
                unrepairedApproved = unrepairedSkip = false;
                if (!Select(text => text.StartsWith(due.Name + ".", StringComparison.Ordinal)))
                { Stop($"Could not pick {due.Name} from the list."); return; }
                vessel = due;
                levelUpCalculation = null;
                if (due.Returns is null) Move(Stage.VesselMenu, now, $"Opening {due.Name}...");
                else Move(Stage.Finalize, now, $"Opening {due.Name}'s voyage report...");
                break;

            case Stage.Finalize:
                var finished = Addon("AirShipExplorationResult");
                if (finished == null) return;
                // 0 finalizes: the rewards are collected before anything else is decided.
                if (!airships) BeforeSubmarineCollection?.Invoke();
                Fire(finished, 0);
                finalized++;
                Move(Stage.AfterFinalize, now, $"Finalizing {vessel!.Name}'s voyage...");
                AfterClick("AirShipExplorationResult", now, 2);
                break;

            case Stage.AfterFinalize:
                if (Addon("AirShipExplorationResult") != null) return;
                if (MenuContains(DeployText())) { Move(Stage.VesselMenu, now, $"Checking {vessel!.Name}'s parts..."); return; }
                // Back on the list instead: open the same submersible again.
                if (MenuContains(ExitText()) && Select(text => text.StartsWith(vessel!.Name + ".", StringComparison.Ordinal)))
                    Move(Stage.VesselMenu, now, $"Checking {vessel!.Name}'s parts...");
                break;

            case Stage.VesselMenu:
                // The vessel's own menu offers a deployment, and the previous log only when it has one.
                if (!MenuContains(DeployText()))
                {
                    // A selection made while the list was still appearing is lost; choose the submersible again.
                    if (MenuContains(ExitText()) && Select(text => text.StartsWith(vessel!.Name + ".", StringComparison.Ordinal)))
                        AfterClick("SelectString", now, 3);
                    return;
                }
                var current = Read().FirstOrDefault(sub => sub.Index == vessel!.Index);
                if (current is null) { Stop($"{vessel!.Name} could not be read, so it was not redeployed."); return; }
                // Finalize only: the report was collected; no repair and no new voyage.
                if (!airships && BehaviorFor?.Invoke(vessel!.Name) == FinalizeOnly)
                {
                    LeaveVessel(now, $"{vessel!.Name} finalized and left docked (Finalize only)", problem: false);
                    return;
                }
                // Airship parts are not always readable here; then the repair check is skipped and the game decides.
                if (!current.PartsKnown && !partsWarned)
                {
                    partsWarned = true;
                    problems.Add($"{vessel!.Name}'s parts could not be checked for repairs");
                    bridge.LogAutomationDiagnostic($"Submarines: {vessel.Name}'s parts could not be read; redeploying without a repair check.");
                }
                if (current.NeedsRepair && !unrepairedApproved)
                {
                    var shortfall = SubmarineRepairPlan.Shortfall(current.Broken, CarriedRepairMaterials());
                    if (shortfall > 0)
                    {
                        if (TryBorrow(SubmarineRepairPlan.RepairMaterialsItemId, CarriedRepairMaterials() + shortfall, now)) return;
                        if (unrepairedSkip)
                            LeaveVessel(now, $"{vessel!.Name} is short {shortfall} magitek repair material(s) and was left docked");
                        else
                            MaterialsQuestion = $"You don't have enough magitek repair materials for {vessel!.Name}: {shortfall} short, with {current.Broken.Count} part(s) at 0%.{MissingCompanyChestNotice()}";
                        return;
                    }
                    if (!Select(text => text == RepairText())) return;
                    repairSlot = -1;
                    repairTries = 0;
                    Move(Stage.Repair, now, $"Repairing {vessel!.Name}...");
                    return;
                }
                // At the limit, finished voyages are still collected but nothing more is sent out.
                if (SubmarineRepairPlan.FleetFull(Read(false).Concat(Read(true)).Select(other => other.Returns), now))
                {
                    LeaveVessel(now, $"{vessel!.Name} was left docked: {SubmarineRepairPlan.MaxVoyages} voyages are already out");
                    return;
                }
                // A route plan that differs from the last route is sent as a new voyage instead of a redeploy.
                var behavior = airships ? null : BehaviorFor?.Invoke(vessel!.Name);
                planRoute = airships ? null : PlanFor?.Invoke(vessel!.Name);
                if (behavior == LevelUpMode)
                {
                    levelUpCalculation ??= StartLevelUpCalculation(vessel!.Index);
                    if (levelUpCalculation is { IsCompleted: false }) { Status = $"Finding the best EXP route for {vessel!.Name}..."; return; }
                    var best = levelUpCalculation is { IsCompletedSuccessfully: true } done ? done.Result : null;
                    levelUpCalculation = null;
                    planRoute = best?.Points;
                    if (best is null)
                        bridge.LogAutomationDiagnostic($"Submarines: no EXP route found for {vessel!.Name}; redeploying on the same route.");
                    else
                        bridge.LogAutomationDiagnostic($"Submarines: best EXP route for {vessel!.Name}: {string.Join(",", best.Points)} ({best.Exp} EXP, {best.Duration:d\\.hh\\:mm}).");
                }
                if (behavior == UnlockMode)
                {
                    planRoute = NextUnlockRoute(vessel!.Index);
                    if (planRoute is null)
                        bridge.LogAutomationDiagnostic($"Submarines: {vessel.Name} has nothing left to unlock within its rank; redeploying on the same route.");
                }
                if (planRoute is { Count: > 0 } plan && !plan.SequenceEqual(CurrentRoute(vessel!.Index)))
                {
                    if (!Select(text => text == DeployText())) return;
                    planPoint = 0;
                    Move(Stage.PickMap, now, $"Sending {vessel.Name} on its route plan...");
                    AfterClick("SelectString", now, 2);
                    return;
                }
                planRoute = null;
                if (Select(text => text == LogText())) { Move(Stage.Report, now, $"Reading {vessel!.Name}'s previous voyage log..."); return; }
                LeaveVessel(now, $"{vessel!.Name} has no previous voyage to repeat");
                break;

            case Stage.Repair:
                var prompt = (AddonSelectYesno*)Addon("SelectYesno");
                if (prompt != null)
                {
                    var asked = MemoryHelper.ReadSeStringNullTerminated((nint)prompt->PromptText->NodeText.StringPtr.Value).TextValue;
                    if (!IsRepairPrompt(asked)) { Stop($"Unexpected question while repairing, left unanswered: {asked}"); return; }
                    Fire((AtkUnitBase*)prompt, 0);
                    AfterClick("SelectYesno", now, 2);
                    return;
                }
                var supply = Addon(airships ? "AirShipPartsMenu" : "CompanyCraftSupply");
                if (supply == null) return;
                var damaged = Read().FirstOrDefault(sub => sub.Index == vessel!.Index);
                if (damaged is null || !damaged.PartsKnown) { Stop("The parts could not be read during the repair."); return; }
                if (!damaged.NeedsRepair)
                {
                    Fire(supply, 5);
                    Move(Stage.VesselMenu, now, $"{vessel!.Name} repaired.");
                    AfterClick(airships ? "AirShipPartsMenu" : "CompanyCraftSupply", now, 2);
                    return;
                }
                var part = damaged.Broken[0].Slot;
                repairTries = part == repairSlot ? repairTries + 1 : 1;
                if (repairTries > 3) { Stop($"{vessel!.Name}'s part {part + 1} did not repair."); return; }
                repairSlot = part;
                RequestRepair(supply, part);
                deadline = now.AddSeconds(30);
                next = now.AddSeconds(2);
                break;

            case Stage.Report:
                var report = Addon("AirShipExplorationResult");
                if (report == null) return;
                // 1 is "redeploy": the same route is offered for confirmation.
                Fire(report, 1);
                Move(Stage.Confirm, now, $"Redeploying {vessel!.Name} on the same route...");
                AfterClick("AirShipExplorationResult", now, 2);
                break;

            case Stage.Confirm:
                var detail = Addon("AirShipExplorationDetail");
                if (detail == null) return;
                if (!TryReadFuel(detail, out var required, out var carried))
                { Stop("The ceruleum tank count could not be read; nothing was confirmed."); return; }
                if (required > carried)
                {
                    Fire(detail, -1);
                    if (TryBorrow(WorkshopChest.Fuel, required, now)) return;
                    StopAfterLeaving($"Not enough ceruleum tanks for {vessel!.Name}: {required} needed, {carried} carried.{MissingCompanyChestNotice()}", now);
                    return;
                }
                Fire(detail, 0);
                Move(Stage.Verify, now, $"Waiting for {vessel!.Name} to leave...");
                AfterClick("AirShipExplorationDetail", now, 3);
                break;

            case Stage.PickMap:
            {
                if (Addon("AirShipExploration") != null) { Move(Stage.PickPoints, now, $"Choosing {vessel!.Name}'s sectors..."); return; }
                var mapSelect = Addon("SubmarineExplorationMapSelect");
                if (mapSelect == null || planRoute is null) return;
                if (!data.GetExcelSheet<SubmarineExploration>().TryGetRow(planRoute[0], out var first))
                { Stop($"{vessel!.Name}'s route plan has an unknown sector."); return; }
                // The map list is in SubmarineMap row order, so the row ID is its position.
                FireValues(mapSelect, 2, 0, (int)first.Map.RowId);
                AfterClick("SubmarineExplorationMapSelect", now, 2);
                break;
            }

            case Stage.PickPoints:
            {
                var map = Addon("AirShipExploration");
                if (map == null || planRoute is null) return;
                if (planPoint < planRoute.Count)
                {
                    if (!data.GetExcelSheet<SubmarineExploration>().TryGetRow(planRoute[planPoint], out var sector))
                    { Fire(map, -1); Stop($"{vessel!.Name}'s route plan has an unknown sector."); return; }
                    var position = FindDestination(map, sector.Destination.ExtractText(), sector.Location.ExtractText(), out var selectable);
                    if (position < 0 || !selectable)
                    {
                        Fire(map, -1);
                        Stop($"{vessel!.Name} could not go to {sector.Destination.ExtractText()} ({(position < 0 ? "not on the map" : "not unlocked or out of range")}); nothing was sent.");
                        return;
                    }
                    SelectDestination(map, position);
                    planPoint++;
                    pointsDoneAt = now;
                    next = now.AddSeconds(1);
                    return;
                }
                // The game enables the deploy button only for a valid route.
                if (map->UldManager.NodeListCount > 2 && map->UldManager.NodeList[2] != null &&
                    map->UldManager.NodeList[2]->GetAsAtkComponentButton() is var button && button != null && !button->IsEnabled)
                {
                    if (now < pointsDoneAt.AddSeconds(5)) return;
                    Fire(map, -1);
                    Stop($"The game did not accept {vessel!.Name}'s route plan (too long for its range?); nothing was sent.");
                    return;
                }
                Fire(map, 0);
                Move(Stage.Confirm, now, $"Confirming {vessel!.Name}'s new route...");
                AfterClick("AirShipExploration", now, 2);
                break;
            }

            case Stage.Verify:
                var sent = Read().FirstOrDefault(sub => sub.Index == vessel!.Index);
                if (sent?.Returns is { } returns && returns > now)
                {
                    if (planRoute is { } wanted && !wanted.SequenceEqual(CurrentRoute(vessel!.Index)))
                        problems.Add($"{vessel!.Name} left on a different route than its plan");
                    planRoute = null;
                    redeployed++;
                    bridge.LogAutomationDiagnostic($"Submarines: {vessel!.Name} redeployed, returns {returns:O}.");
                    Move(Stage.PickVessel, now, $"Checking the next {Kind}...");
                }
                break;

            case Stage.Leave:
                if (!condition[ConditionFlag.OccupiedInEvent] && !condition[ConditionFlag.OccupiedInQuestEvent])
                {
                    // Airships go after the submersibles, from the same panel.
                    if (!airships && includeAirships())
                    {
                        airships = true;
                        handled.Clear();
                        Move(Stage.OpenPanel, now, "Opening the voyage control panel for the airships...");
                        next = now.AddSeconds(2);
                        return;
                    }
                    chest.ReconcileUse();
                    if (chest.Unsettled)
                    {
                        returningSupplies = true;
                        finishAfterChest = $"Voyages done: {finalized} report(s) finalized.";
                        workshop.Reset();
                        Move(Stage.SupplyChest, now, "Returning unused workshop supplies...");
                        return;
                    }
                    stage = Stage.Idle;
                    airships = false;
                    Status = $"Voyages done: {finalized} report(s) finalized, {redeployed} redeployed." + (problems.Count > 0 ? $" {string.Join("; ", problems)}." : "");
                    bridge.LogAutomationDiagnostic($"Submarines: {Status}");
                    return;
                }
                if (SelectLeave()) AfterClick("SelectString", now, 1);
                else next = now.AddSeconds(1);
                break;
        }
    }

    private void LeaveVessel(DateTimeOffset now, string why, bool problem = true)
    {
        if (!SelectLeave()) return;
        if (problem) problems.Add(why);
        Move(Stage.PickVessel, now, $"{why}. Checking the next {Kind}...");
    }

    public const string FinalizeOnly = "@finalize", UnlockMode = "@unlock", LevelUpMode = "@levelup";

    private Task<SubmarineRouteCalculator.Route?>? levelUpCalculation;

    // Snapshots the game data on this thread; the search itself runs in the background.
    private Task<SubmarineRouteCalculator.Route?>? StartLevelUpCalculation(int index)
    {
        var housing = HousingManager.Instance();
        if (housing == null || housing->WorkshopTerritory == null) return null;
        var sub = housing->WorkshopTerritory->Submersible.DataPointers[index].Value;
        if (sub == null || !RangeAndSpeed(sub, out var range, out var speed)) return null;
        var rank = sub->RankId;
        var starts = new Dictionary<uint, SubmarineRouteCalculator.Sector>();
        var sectors = new List<SubmarineRouteCalculator.Sector>();
        foreach (var row in data.GetExcelSheet<SubmarineExploration>())
        {
            var sector = new SubmarineRouteCalculator.Sector(row.RowId, row.Map.RowId, new System.Numerics.Vector3(row.X, row.Y, row.Z),
                row.SurveyDurationmin, row.SurveyDistance, row.ExpReward);
            // The first row of each sea is its starting point.
            if (row.Map.RowId != 0 && !starts.ContainsKey(row.Map.RowId)) { starts[row.Map.RowId] = sector; continue; }
            if (row.StartingPoint || row.Map.RowId == 0 || row.RankReq > rank || row.RowId > byte.MaxValue ||
                !HousingManager.IsSubmarineExplorationUnlocked((byte)row.RowId)) continue;
            sectors.Add(sector);
        }
        return Task.Run(() => SubmarineRouteCalculator.Best(starts, sectors, range, speed));
    }

    /// <summary>"@finalize", "@unlock" or null (redeploy or a route plan) for a submersible by name.</summary>
    public Func<string, string?>? BehaviorFor { get; set; }

    private bool RangeAndSpeed(HousingWorkshopSubmersibleSubData* sub, out int range, out int speed)
    {
        range = speed = 0;
        if (!data.GetExcelSheet<SubmarineRank>().TryGetRow(sub->RankId, out var bonus)) return false;
        (range, speed) = (bonus.RangeBonus, bonus.SpeedBonus);
        var parts = data.GetExcelSheet<SubmarinePart>();
        foreach (var id in new uint[] { sub->HullId, sub->SternId, sub->BowId, sub->BridgeId })
        {
            if (!parts.TryGetRow(id, out var part)) return false;
            range += part.Range;
            speed += part.Speed;
        }
        return true;
    }

    // Up to 5 sectors that each unlock something, on the sea of the most important one (submersible slots first, then
    // the next sea), in the shortest order; the least important are dropped until the route fits the range.
    // Null when nothing is left.
    private IReadOnlyList<uint>? NextUnlockRoute(int index)
    {
        var housing = HousingManager.Instance();
        if (housing == null || housing->WorkshopTerritory == null) return null;
        var sub = housing->WorkshopTerritory->Submersible.DataPointers[index].Value;
        if (sub == null) return null;
        var rank = sub->RankId;
        var sheet = data.GetExcelSheet<SubmarineExploration>();
        var targets = SubmarineUnlocks.NextTargets(
            sector => sector <= byte.MaxValue && HousingManager.IsSubmarineExplorationUnlocked((byte)sector),
            sector => sheet.TryGetRow(sector, out var row) && row.RankReq <= rank);
        if (targets.Count == 0) return null;
        if (!RangeAndSpeed(sub, out var range, out _) || !sheet.TryGetRow(targets[0], out var first)) return [targets[0]];
        var map = first.Map.RowId;
        SubmarineRouteCalculator.Sector? start = null;
        foreach (var row in sheet)
            if (row.Map.RowId == map) { start = ToSector(row); break; }
        var picked = targets.Select(id => sheet.TryGetRow(id, out var row) ? row : (SubmarineExploration?)null)
            .Where(row => row is { } found && found.Map.RowId == map).Select(row => ToSector(row!.Value)).Take(5).ToList();
        if (start is null) return [targets[0]];
        for (; picked.Count > 0; picked.RemoveAt(picked.Count - 1))
            if (SubmarineRouteCalculator.ShortestOrder(start, picked, range) is { } order) return order;
        return [targets[0]];
    }

    private static SubmarineRouteCalculator.Sector ToSector(SubmarineExploration row) =>
        new(row.RowId, row.Map.RowId, new System.Numerics.Vector3(row.X, row.Y, row.Z), row.SurveyDurationmin, row.SurveyDistance, row.ExpReward);

    // The item's data row points at the submersible part, which carries its fixed repair cost.
    private int RepairCost(uint itemId)
    {
        var item = data.GetExcelSheet<Item>().GetRowOrDefault(itemId);
        if (item is not { } found) return int.MaxValue / 4;
        // An unknown part counts as unaffordable rather than free.
        var cost = airships
            ? data.GetExcelSheet<AirshipExplorationPart>().GetRowOrDefault(found.AdditionalData.RowId)?.RepairMaterials ?? 0
            : data.GetExcelSheet<SubmarinePart>().GetRowOrDefault(found.AdditionalData.RowId)?.RepairMaterials ?? 0;
        return cost > 0 ? cost : int.MaxValue / 4;
    }

    private static int CarriedRepairMaterials()
    {
        var inventory = InventoryManager.Instance();
        return inventory == null ? 0 : inventory->GetInventoryItemCount(SubmarineRepairPlan.RepairMaterialsItemId);
    }

    private bool IsRepairPrompt(string asked)
    {
        // The game's wording with its two item names left out; the longest remaining piece identifies it.
        var wording = data.GetExcelSheet<Addon>().GetRow(6587).Text.ExtractText().Split("  ")
            .OrderByDescending(piece => piece.Length).First().Trim().TrimEnd('?', ' ');
        return wording.Length > 5 && asked.Contains(wording, StringComparison.OrdinalIgnoreCase);
    }

    private static void RequestRepair(AtkUnitBase* supply, int slot)
    {
        var values = stackalloc AtkValue[6];
        int[] arguments = [3, 0, slot, 0, 0, 0];
        for (var i = 0; i < arguments.Length; i++) values[i] = new AtkValue { Type = AtkValueType.Int, Int = arguments[i] };
        supply->FireCallback(6, values, true);
    }

    private bool SelectLeave()
    {
        var quit = data.GetExcelSheet<Addon>().GetRow(5).Text.ToString();
        var cancel = data.GetExcelSheet<Addon>().GetRow(2).Text.ToString();
        return Select(text => text == quit || text == cancel);
    }

    private string? stopAfterLeaving;

    // Stops for a reason, but first closes the voyage menu this run opened so the player does not have to.
    private void StopAfterLeaving(string reason, DateTimeOffset now)
    {
        stopAfterLeaving = reason;
        Move(Stage.ExitAndStop, now, "Closing the voyage control panel...");
    }

    private string? awaitClose;
    private DateTimeOffset awaitUntil;

    /// <summary>Waits until the clicked window closes, at most the old fixed delay, so a click is never repeated on it.</summary>
    private void AfterClick(string addon, DateTimeOffset now, double maxSeconds)
    {
        awaitClose = addon;
        awaitUntil = now.AddSeconds(maxSeconds);
        next = now.AddMilliseconds(250);
    }

    private void Move(Stage to, DateTimeOffset now, string status)
    {
        stage = to;
        deadline = now.AddSeconds(30);
        if (next < now.AddMilliseconds(250)) next = now.AddMilliseconds(250);
        Status = status;
        bridge.LogAutomationDiagnostic($"Submarines: {status}");
    }

    private string ManagementText() => data.GetExcelSheet<CustomTalk>().GetRow(airships ? AirshipTalkRow : ManagementTalkRow).MainOption.ToString();

    private string Dialogue(uint row) => data.GetExcelSheet<RawRow>(name: "custom/004/HouFixCompanySubmarine_00447")
        .GetRow(row).ReadStringColumn(1).ExtractText();

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr window, uint message, IntPtr key, IntPtr state);
    private const uint KeyDown = 0x0100, KeyUp = 0x0101;
    private const int EscapeKey = 0x1B;

    // Deploying plays a departure scene. Escape opens the game's skip prompt, whose first entry is "yes".
    // Only ever acts while the game reports a cutscene, so no key reaches ordinary windows.
    private bool SkipCutscene(DateTimeOffset now)
    {
        if (!condition[ConditionFlag.OccupiedInCutSceneEvent] && !condition[ConditionFlag.WatchingCutscene] &&
            !condition[ConditionFlag.WatchingCutscene78]) return false;
        deadline = now.AddSeconds(60);
        var prompt = Addon("SelectString");
        if (prompt != null && MenuEntries().Count == 2)
        {
            Fire(prompt, 0);
            bridge.LogAutomationDiagnostic("Submarines: skipping the cutscene.");
        }
        else
        {
            var window = System.Diagnostics.Process.GetCurrentProcess().MainWindowHandle;
            if (window != IntPtr.Zero)
            {
                PostMessage(window, KeyDown, EscapeKey, IntPtr.Zero);
                PostMessage(window, KeyUp, EscapeKey, IntPtr.Zero);
            }
        }
        next = now.AddSeconds(1);
        return true;
    }

    private void Travel(DateTimeOffset now)
    {
        if (now > travelDeadline) { Stop($"The trip to the workshop took too long while '{Status}'."); return; }
        // Loading and Lifestream's own steps take as long as they take, within the overall limit.
        deadline = now.AddSeconds(30);
        if (condition[ConditionFlag.BetweenAreas] || condition[ConditionFlag.BetweenAreas51] || condition[ConditionFlag.Casting] ||
            pi.GetIpcSubscriber<bool>("Lifestream.IsBusy").InvokeFunc())
        {
            workshop.Waiting(now);
            return;
        }
        if (PanelInReach())
        {
            EndTravel();
            Move(Stage.OpenPanel, now, "Opening the voyage control panel...");
            return;
        }
        string? failure;
        // Inside the workshop already: walk to its panel.
        if (NearestPanel() is { } panel) workshop.WalkTowards(panel, now, "Walking to the voyage control panel...", out failure);
        else failure = workshop.Step(now);
        if (failure is not null) { Stop($"Could not get to the voyage control panel: {failure}."); return; }
        if (workshop.Status.Length > 0) Status = workshop.Status;
    }

    private void EndTravel() => workshop.Stop();

    private bool TryBorrow(uint item, int target, DateTimeOffset now)
    {
        if (!borrowSupplies() || NearestChest() == null || vessel == null ||
            !supplyAttempts.Add((airships, vessel.Index, item))) return false;
        returningSupplies = false;
        chest.ReconcileUse();
        supplyOwner = contentId();
        resumeVesselIndex = vessel.Index;
        supplyItem = item;
        supplyTarget = target;
        handled.Remove(vessel.Index);
        Move(Stage.ExitForChest, now, $"Leaving the voyage panel to get supplies for {vessel.Name}...");
        return true;
    }

    private Dalamud.Game.ClientState.Objects.Types.IGameObject? NearestChest() =>
        objects.FirstOrDefault(candidate => candidate.IsTargetable &&
            string.Equals(candidate.Name.TextValue, "Company Chest", StringComparison.OrdinalIgnoreCase));

    private string MissingCompanyChestNotice()
    {
        return borrowSupplies() && NearestChest() == null ? " No Company Chest detected in this workshop." : string.Empty;
    }

    private Dalamud.Game.ClientState.Objects.Types.IGameObject? NearestPanel()
    {
        var local = objects.LocalPlayer;
        var name = data.GetExcelSheet<EObjName>().GetRowOrDefault(PanelNameRow)?.Singular.ToString();
        if (local == null || string.IsNullOrEmpty(name)) return null;
        return objects.Where(candidate => candidate.ObjectKind == ObjectKind.EventObj && candidate.IsTargetable &&
                string.Equals(candidate.Name.TextValue, name, StringComparison.OrdinalIgnoreCase))
            .OrderBy(candidate => System.Numerics.Vector3.Distance(local.Position, candidate.Position)).FirstOrDefault();
    }

    // Same reach as the walk uses, so the walk never stops just outside it.
    private bool PanelInReach() => objects.LocalPlayer is { } local && NearestPanel() is { } panel && WorkshopEntry.InReach(local, panel);

    private bool UsePanel()
    {
        var panel = NearestPanel();
        if (panel == null || !PanelInReach()) return false;
        targets.Target = panel;
        TargetSystem.Instance()->InteractWithObject((NativeObject*)panel.Address);
        return true;
    }

    private AtkUnitBase* Addon(string name)
    {
        var addon = (AtkUnitBase*)gui.GetAddonByName(name).Address;
        return addon != null && addon->IsReady && addon->IsVisible ? addon : null;
    }

    private List<string> MenuEntries()
    {
        var entries = new List<string>();
        var menu = (AddonSelectString*)Addon("SelectString");
        if (menu == null) return entries;
        var popup = menu->PopupMenu.PopupMenu;
        if (popup.EntryNames == null || popup.EntryCount is <= 0 or > 64) return entries;
        for (var index = 0; index < popup.EntryCount; index++)
        {
            var name = popup.EntryNames[index].Value;
            entries.Add(name == null ? "" : MemoryHelper.ReadSeStringNullTerminated((nint)name).TextValue);
        }
        return entries;
    }

    private bool MenuContains(string text) => MenuEntries().Contains(text);

    private bool Select(Func<string, bool> match)
    {
        var entries = MenuEntries();
        var found = entries.Select((text, index) => (text, index)).Where(entry => match(entry.text)).ToList();
        if (found.Count != 1) return false;
        Fire(Addon("SelectString"), found[0].index);
        // Until the menu closes, its old entries could be read as the next menu's.
        AfterClick("SelectString", DateTimeOffset.UtcNow, 0.7);
        return true;
    }

    private static void Fire(AtkUnitBase* addon, int value)
    {
        if (addon == null) return;
        var argument = new AtkValue { Type = AtkValueType.Int, Int = value };
        addon->FireCallback(1, &argument, true);
    }

    private static void FireValues(AtkUnitBase* addon, params int[] values)
    {
        if (addon == null) return;
        var arguments = stackalloc AtkValue[values.Length];
        for (var index = 0; index < values.Length; index++)
            arguments[index] = new AtkValue { Type = AtkValueType.Int, Int = values[index] };
        addon->FireCallback((uint)values.Length, arguments, true);
    }

    // The sector list in AirShipExploration: from AtkValue 13, 7 values per sector (full name at +1, short at +2,
    // status at +6 where 0 or 1 means it can be chosen).
    private static int FindDestination(AtkUnitBase* map, string fullName, string shortName, out bool selectable)
    {
        selectable = false;
        for (var position = 0; 13 + position * 7 + 6 < map->AtkValuesCount; position++)
        {
            var at = 13 + position * 7;
            var full = AtkText(map->AtkValues[at + 1]);
            var brief = AtkText(map->AtkValues[at + 2]);
            if (full.Length == 0 && brief.Length == 0) break;
            if (!string.Equals(full, fullName, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(brief, shortName, StringComparison.OrdinalIgnoreCase)) continue;
            var status = map->AtkValues[at + 6];
            selectable = status.Type is AtkValueType.UInt or AtkValueType.Int && status.UInt <= 1;
            return position;
        }
        return -1;
    }

    private static string AtkText(AtkValue value) =>
        value.Type is AtkValueType.String or AtkValueType.ManagedString or AtkValueType.ConstString && value.String.Value != null
            ? MemoryHelper.ReadSeStringNullTerminated((nint)value.String.Value).TextValue.Trim() : string.Empty;

    // Choosing a sector is a list event on the window (event 35) carrying the sector's position; the same input the
    // game sends for a click, as used by AutoRetainer.
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Explicit, Size = 0x40)]
    private struct DestinationInput { [System.Runtime.InteropServices.FieldOffset(0)] public int Position; [System.Runtime.InteropServices.FieldOffset(4)] public int Zero; [System.Runtime.InteropServices.FieldOffset(8)] public nint Next; }
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Explicit, Size = 0x40)]
    private struct DestinationInput2 { [System.Runtime.InteropServices.FieldOffset(0)] public nint Next; }
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Explicit, Size = 0x40)]
    private struct DestinationInput3 { [System.Runtime.InteropServices.FieldOffset(0)] public int Value; }

    private static void SelectDestination(AtkUnitBase* map, int position)
    {
        var third = new DestinationInput3 { Value = 0x0FFFFFFF };
        var second = new DestinationInput2 { Next = (nint)(&third) };
        var input = new DestinationInput { Position = position, Zero = 0, Next = (nint)(&second) };
        var atkEvent = new AtkEvent();
        map->ReceiveEvent((AtkEventType)35, 0, &atkEvent, (AtkEventData*)&input);
    }

    // The deployment window shows the tank cost as "required/carried".
    private static bool TryReadFuel(AtkUnitBase* detail, out int required, out int carried)
    {
        required = carried = 0;
        if (detail->AtkValues == null || detail->AtkValuesCount < 2) return false;
        var value = detail->AtkValues[1];
        if (value.Type is not (AtkValueType.String or AtkValueType.ManagedString or AtkValueType.ConstString) ||
            value.String.Value == null) return false;
        var text = MemoryHelper.ReadSeStringNullTerminated((nint)value.String.Value).TextValue.Split('/');
        return text.Length == 2 && int.TryParse(text[0].Trim(), out required) && int.TryParse(text[1].Trim(), out carried);
    }
}
