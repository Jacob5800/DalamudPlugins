using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace AchievementProgress;

/// <summary>A leve in the farmer's queue.</summary>
public sealed class QueuedLeve
{
    public uint LeveId { get; set; }
    /// <summary>How many times to complete it; 0 = while items and allowances last.</summary>
    public int Runs { get; set; }
    public int Done { get; set; }
}

/// <summary>TextAdvance's external-control options; null keeps the user's own setting.</summary>
public sealed class TextAdvanceControl
{
    public bool? EnableQuestAccept { get; set; }
    public bool? EnableQuestComplete { get; set; }
    public bool? EnableRewardPick { get; set; }
    public bool? EnableRequestHandin { get; set; }
    public bool? EnableCutsceneEsc { get; set; }
    public bool? EnableCutsceneSkipConfirm { get; set; }
    public bool? EnableTalkSkip { get; set; }
    public bool? EnableRequestFill { get; set; }
    public bool? EnableAutoInteract { get; set; }
}

/// <summary>
/// Works through a queue of item delivery leves (crafting and fishing). At each levemete it accepts every queued leve
/// of the same type it can, then delivers each at its client, and repeats while runs, items and allowances last.
/// <para>
/// NPCs, zones and positions come from the game's own Leve and Level sheets. Between zones it teleports to the
/// zone's aetheryte; inside a zone it walks with vnavmesh, mounting first for long distances. While running, TextAdvance
/// is taken under external control so it skips talk, fills and hands in the Request window and completes the leve
/// without interacting on its own. The remaining dialogs are answered here, using menu texts from the client's own
/// sheets, so every client language works. Every step has a timeout and stops the run with a reason.
/// </para>
/// </summary>
internal sealed unsafe class Levefarmer : IDisposable
{
    private const int MaxAcceptedLeves = 16;
    private const int MaxClientAttempts = 3;
    private const int MaxGuildLeveCloses = 3;
    private const uint AddonCancel = 581;
    private const uint AddonFieldcraft = 595;
    private const uint AddonTradecraft = 596;
    private const uint ClientContinue = 1;
    private const uint ClientEnd = 2;
    private const int ContextIconMenuFirstItem = 1021003;
    private const float InteractRange = 4f;
    private const float MountDistance = 40f;
    private const float NpcSearchRadius = 20f;

    private static readonly TimeSpan StepTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan DeliverTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan TravelTimeout = TimeSpan.FromMinutes(4);
    private static readonly TimeSpan Retry = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan InteractRetry = TimeSpan.FromMilliseconds(1000);
    private static readonly TimeSpan RequestWithTextAdvance = TimeSpan.FromMilliseconds(1000);
    private static readonly string[] TrackedAddons = ["Talk", "SelectYesno", "JournalResult", "Request", "SelectIconString", "SelectString", "GuildLeve", "ContextIconMenu", "JournalDetail", "GuildLeveDifficulty"];

    private enum Step { Idle, Decide, Travel, OpenLevemete, PickGenre, Accept, LeaveLevemete, Deliver, Initiate, Fight }

    private const uint AddonBattlecraft = 594;
    private const uint AddonHomePointWarning = 608;
    private const uint LeveTargetNameplateIcon = 71244;
    private const uint LeveAreaMapIcon = 60492;
    private static readonly TimeSpan InitiateTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan FightTimeout = TimeSpan.FromMinutes(25);

    /// <summary>RotationSolver Reborn operating modes used here; Henched runs the rotation and leaves targeting to us.</summary>
    private enum RsrState : byte { Off = 0, Henched = 5 }

    private ICallGateSubscriber<string, bool>? bmSetActive;
    private ICallGateSubscriber<bool>? bmClearActive;
    private ICallGateSubscriber<RsrState, object>? rsrMode;
    private bool combatOn;
    private int combatModeUsed;
    private readonly WrathCombo wrath;

    private readonly IDalamudPluginInterface pi;
    private readonly IDataManager data;
    private readonly IObjectTable objects;
    private readonly IClientState clientState;
    private readonly ICondition condition;
    private readonly IChatGui chat;
    private readonly IPluginLog log;
    private readonly Func<LeveCatalog> catalog;
    private readonly ICallGateSubscriber<Vector3, bool, bool> navMoveTo;
    private readonly ICallGateSubscriber<bool> navPathRunning;
    private readonly ICallGateSubscriber<bool> navPathfinding;
    private readonly ICallGateSubscriber<object> navStop;
    private readonly ICallGateSubscriber<string, TextAdvanceControl, bool> taEnable;
    private readonly ICallGateSubscriber<string, bool> taDisable;
    private readonly ICallGateSubscriber<bool> taEnabled;
    private readonly ICallGateSubscriber<bool> taFill;
    private readonly ICallGateSubscriber<bool> taHandIn;
    private readonly Dictionary<string, DateTime> readySince = [];
    private readonly Dictionary<string, DateTime> throttles = [];

    private Configuration config = null!;
    private Step step = Step.Idle;
    private Step afterTravel;
    private DateTime stepStarted;
    private LevePoint travelTarget;
    private bool walkIssued;
    private bool teleportIssued;
    private bool externalControl;
    private bool textAdvanceFillsRequest;
    private int requestSlot;
    private ulong requestReadyFrame;
    private int clientAttempts;
    private int guildLeveCloses;
    private LeveInfo? current;
    private List<LeveInfo> batch = [];
    private LevePoint batchMete;

    /// <summary>Which of a leve's possible levemetes to try; moves on when one does not offer the leve.</summary>
    private readonly Dictionary<uint, int> metePick = [];

    private LevePoint MeteFor(LeveInfo leve) =>
        leve.Levemetes[Math.Min(metePick.GetValueOrDefault(leve.Id), leve.Levemetes.Count - 1)];

    /// <summary>Marks this levemete as wrong for these leves; false when no other levemete is left to try.</summary>
    private bool TryNextLevemete(IEnumerable<LeveInfo> leves)
    {
        var any = false;
        foreach (var leve in leves)
        {
            var next = metePick.GetValueOrDefault(leve.Id) + 1;
            if (next >= leve.Levemetes.Count) continue;
            metePick[leve.Id] = next;
            any = true;
        }
        return any;
    }

    internal Levefarmer(IDalamudPluginInterface pi, IDataManager data, IObjectTable objects, IClientState clientState,
        ICondition condition, IChatGui chat, IPluginLog log, Func<LeveCatalog> catalog)
    {
        this.pi = pi;
        this.data = data;
        this.objects = objects;
        this.clientState = clientState;
        this.condition = condition;
        this.chat = chat;
        this.log = log;
        this.catalog = catalog;
        navMoveTo = pi.GetIpcSubscriber<Vector3, bool, bool>("vnavmesh.SimpleMove.PathfindAndMoveTo");
        navPathRunning = pi.GetIpcSubscriber<bool>("vnavmesh.Path.IsRunning");
        navPathfinding = pi.GetIpcSubscriber<bool>("vnavmesh.Nav.PathfindInProgress");
        navStop = pi.GetIpcSubscriber<object>("vnavmesh.Path.Stop");
        bmSetActive = pi.GetIpcSubscriber<string, bool>("BossMod.Presets.SetActive");
        bmClearActive = pi.GetIpcSubscriber<bool>("BossMod.Presets.ClearActive");
        rsrMode = pi.GetIpcSubscriber<RsrState, object>("RotationSolverReborn.ChangeOperatingMode");
        wrath = new WrathCombo(pi, log);
        taEnable = pi.GetIpcSubscriber<string, TextAdvanceControl, bool>("TextAdvance.EnableExternalControl");
        taDisable = pi.GetIpcSubscriber<string, bool>("TextAdvance.DisableExternalControl");
        taEnabled = pi.GetIpcSubscriber<bool>("TextAdvance.IsEnabled");
        taFill = pi.GetIpcSubscriber<bool>("TextAdvance.GetEnableRequestFill");
        taHandIn = pi.GetIpcSubscriber<bool>("TextAdvance.GetEnableRequestHandin");
    }

    internal bool Running => step != Step.Idle;
    internal string Status { get; private set; } = "Stopped.";
    internal int Completed { get; private set; }
    internal DateTime? StartedUtc { get; private set; }
    internal bool StopAfterCurrent { get; set; }
    internal uint CurrentLeveId => current?.Id ?? 0;

    internal bool HasPlugin(string internalName) =>
        pi.InstalledPlugins.Any(p => p.IsLoaded && string.Equals(p.InternalName, internalName, StringComparison.OrdinalIgnoreCase));

    internal bool HasVnavmesh => HasPlugin("vnavmesh");
    internal bool HasTextAdvance => HasPlugin("TextAdvance");

    internal static int RemainingAllowances()
    {
        var qm = QuestManager.Instance();
        return qm == null ? 0 : qm->NumLeveAllowances;
    }

    internal static int AcceptedLeves()
    {
        var qm = QuestManager.Instance();
        return qm == null ? 0 : qm->NumAcceptedLeveQuests;
    }

    /// <summary>Why this queued leve cannot run now, or null.</summary>
    internal static string? Blocker(LeveInfo leve, QueuedLeve entry)
    {
        if (!leve.CanFarm) return "the farmer cannot run this leve";
        if (entry.Runs > 0 && entry.Done >= entry.Runs) return "runs done";
        if (leve.IsDelivery && LeveCatalog.ItemCount(leve.ItemId) < leve.ItemCount) return $"need {leve.ItemCount}x {leve.ItemName}";
        return null;
    }

    internal static readonly string[] CombatModeNames = ["BossMod", "RotationSolver", "Manual", "Wrath Combo"];

    internal string? StartBlocker(Configuration cfg)
    {
        if (!HasVnavmesh) return "vnavmesh is not loaded.";
        if (!HasTextAdvance) return "TextAdvance is not loaded.";
        if (cfg.LeveQueue.Count == 0) return "The queue is empty; add leves from the list.";
        var hasBattle = cfg.LeveQueue.Any(q => catalog().ById.TryGetValue(q.LeveId, out var l) && l.IsBattle);
        if (hasBattle && cfg.LeveCombatMode == 0 && !HasPlugin("BossMod") && !HasPlugin("BossModReborn")) return "Combat is set to BossMod, but BossMod is not loaded.";
        if (hasBattle && cfg.LeveCombatMode == 1 && !HasPlugin("RotationSolver")) return "Combat is set to RotationSolver, but it is not loaded.";
        if (hasBattle && cfg.LeveCombatMode == 3 && !wrath.Loaded) return "Combat is set to Wrath Combo, but it is not loaded.";
        return null;
    }

    internal void Start(Configuration cfg)
    {
        config = cfg;
        if (StartBlocker(cfg) is { } blocker) { Status = blocker; Notify(blocker); return; }
        Completed = 0;
        StartedUtc = DateTime.UtcNow;
        StopAfterCurrent = false;
        current = null;
        batch = [];
        metePick.Clear();
        TakeTextAdvance();
        Enter(Step.Decide);
        Status = "Starting.";
        log.Information("[Levefarmer] Start");
    }

    internal void Stop(string reason)
    {
        if (step == Step.Idle) return;
        StopWalking();
        ReleaseTextAdvance();
        CombatOff();
        step = Step.Idle;
        current = null;
        Status = reason;
        Notify(reason);
    }

    public void Dispose()
    {
        if (step == Step.Idle) return;
        StopWalking();
        ReleaseTextAdvance();
        CombatOff();
        step = Step.Idle;
    }

    private void Enter(Step next)
    {
        log.Debug($"[Levefarmer] {step} -> {next}");
        step = next;
        stepStarted = DateTime.UtcNow;
        walkIssued = false;
        teleportIssued = false;
    }

    private void TravelTo(LevePoint point, Step then)
    {
        travelTarget = point;
        afterTravel = then;
        Enter(Step.Travel);
    }

    internal void Update(Configuration cfg)
    {
        if (step == Step.Idle) return;
        config = cfg;
        if (!cfg.LevefarmerEnabled) { Stop("Levefarmer switched off."); return; }
        if (objects.LocalPlayer is null || condition[ConditionFlag.BetweenAreas] || condition[ConditionFlag.BetweenAreas51]) return;
        // A started battle leve is a duty: whatever step we were in, fight it out.
        if (InLeve && step != Step.Fight) Enter(Step.Fight);
        if (condition[ConditionFlag.InCombat] && step != Step.Fight) { Stop("Stopped: you are in combat outside a leve."); return; }

        var now = DateTime.UtcNow;
        var limit = step switch
        {
            Step.Travel => TravelTimeout,
            Step.Deliver => DeliverTimeout,
            Step.Initiate => InitiateTimeout,
            Step.Fight => FightTimeout,
            _ => StepTimeout,
        };
        if (now - stepStarted > limit) { Stop($"Stopped: '{Describe(step)}' took too long."); return; }

        TrackAddons(now);
        if (step == Step.Deliver) HandleClientDialogs(now);
        HandleBattleDialogs(now);

        switch (step)
        {
            case Step.Decide: Decide(); break;
            case Step.Travel: Travel(now); break;
            case Step.OpenLevemete: OpenLevemete(now); break;
            case Step.PickGenre: PickGenre(now); break;
            case Step.Accept: AcceptBatch(now); break;
            case Step.LeaveLevemete: LeaveLevemete(now); break;
            case Step.Deliver: Deliver(now); break;
            case Step.Initiate: Initiate(now); break;
            case Step.Fight: Fight(now); break;
        }
    }

    /// <summary>Delivers an accepted queued leve if one is ready, otherwise goes to accept the next batch.</summary>
    private void Decide()
    {
        var cat = catalog();
        var active = config.LeveQueue
            .Where(q => cat.ById.ContainsKey(q.LeveId))
            .Select(q => (Entry: q, Leve: cat.ById[q.LeveId]))
            .Where(x => Blocker(x.Leve, x.Entry) is null)
            .ToList();

        var battle = active.Where(x => x.Leve.IsBattle && LeveCatalog.IsAccepted(x.Leve.Id))
            .OrderBy(x => x.Leve.Client.Territory == clientState.TerritoryType ? 0 : 1)
            .FirstOrDefault();
        if (battle.Leve is not null)
        {
            current = battle.Leve;
            Status = $"Going to start {current.Name}.";
            TravelTo(current.Client, Step.Initiate);
            return;
        }

        var deliver = active.FirstOrDefault(x => x.Leve.IsDelivery && LeveCatalog.IsAccepted(x.Leve.Id));
        if (deliver.Leve is not null)
        {
            current = deliver.Leve;
            clientAttempts = 0;
            Status = $"Delivering {current.Name}.";
            TravelTo(current.Client, Step.Deliver);
            return;
        }

        if (StopAfterCurrent) { Stop($"Stopped as asked; {Completed} leve(s) done."); return; }
        if (active.Count == 0) { Stop($"Queue finished; {Completed} leve(s) done."); return; }
        if (RemainingAllowances() <= config.KeepAllowances) { Stop($"No allowances left to use; {Completed} leve(s) done."); return; }
        if (AcceptedLeves() >= MaxAcceptedLeves) { Stop($"You hold {MaxAcceptedLeves} leves; finish or abandon some first."); return; }

        var first = active[0].Leve;
        batchMete = MeteFor(first);
        batch = active.Select(x => x.Leve)
            .Where(l => MeteFor(l).NpcId == batchMete.NpcId && Genre(l) == Genre(first))
            .Distinct()
            .ToList();
        current = first;
        guildLeveCloses = 0;
        Status = $"Accepting {batch.Count} leve(s) from {NpcName(batchMete.NpcId)}.";
        TravelTo(batchMete, Step.OpenLevemete);
    }

    private void Travel(DateTime now)
    {
        var target = travelTarget;
        if (clientState.TerritoryType != target.Territory)
        {
            if (teleportIssued || condition[ConditionFlag.Casting]) return;
            if (!catalog().Aetherytes.TryGetValue(target.Territory, out var aetheryte))
            {
                Stop($"No aetheryte in {TerritoryName(target.Territory)}; travel there yourself and press Start again.");
                return;
            }
            if (Occupied() || !Throttle("teleport", TimeSpan.FromSeconds(3), now)) return;
            StopWalking();
            Status = $"Teleporting to {aetheryte.Name}.";
            teleportIssued = Telepo.Instance()->Teleport(aetheryte.AetheryteId, 0);
            if (!teleportIssued) Stop($"Could not teleport to {aetheryte.Name} (not attuned, or not enough gil).");
            return;
        }

        var player = objects.LocalPlayer!;
        var npc = FindNpc(target);
        var goal = npc?.Position ?? target.Position;
        var distance = Vector3.Distance(player.Position, goal);
        // A battle leve's start point is an area, not an NPC: being near it is enough to initiate.
        if (distance <= (target.NpcId == 0 ? 15f : InteractRange))
        {
            if (walkIssued) StopWalking();
            if (condition[ConditionFlag.Mounted])
            {
                if (Throttle("dismount", InteractRetry, now)) ActionManager.Instance()->UseAction(ActionType.GeneralAction, 23);
                return;
            }
            Enter(afterTravel);
            return;
        }

        if (config.LeveUseMount && distance > MountDistance && !condition[ConditionFlag.Mounted] && !walkIssued)
        {
            if (condition[ConditionFlag.Casting] || Occupied()) return;
            if (Throttle("mount", TimeSpan.FromSeconds(2), now) && ActionManager.Instance()->GetActionStatus(ActionType.GeneralAction, 9) == 0)
            {
                ActionManager.Instance()->UseAction(ActionType.GeneralAction, 9);
                return;
            }
        }

        if (condition[ConditionFlag.Casting]) return;
        if (walkIssued && (navPathRunning.InvokeFunc() || navPathfinding.InvokeFunc())) return;
        if (!Throttle("walk", InteractRetry, now)) return;
        Status = $"Moving to {NpcName(target.NpcId)}.";
        navMoveTo.InvokeFunc(goal, false);
        walkIssued = true;
    }

    private void OpenLevemete(DateTime now)
    {
        if (Ready("GuildLeve")) { Enter(Step.Accept); return; }
        if (Ready("SelectString")) { Enter(Step.PickGenre); return; }
        if (!Occupied() && Throttle("interact", InteractRetry, now) && !Interact(batchMete))
            Stop($"{NpcName(batchMete.NpcId)} is not nearby.");
    }

    private void PickGenre(DateTime now)
    {
        if (Ready("GuildLeve")) { Enter(Step.Accept); return; }
        if (!Settled("SelectString", now) || !Throttle("genre", Retry, now)) return;
        var genre = AddonText(Genre(current!));
        if (SelectStringContaining(genre)) return;
        if (TryNextLevemete(batch)) { batch.Clear(); Enter(Step.LeaveLevemete); return; }
        Stop($"{NpcName(batchMete.NpcId)} has no '{genre}' entry and no other levemete offers these leves.");
    }

    private void AcceptBatch(DateTime now)
    {
        var next = batch.FirstOrDefault(l => !LeveCatalog.IsAccepted(l.Id));
        if (next is null || RemainingAllowances() <= config.KeepAllowances || AcceptedLeves() >= MaxAcceptedLeves)
        {
            Enter(Step.LeaveLevemete);
            return;
        }
        if (!Settled("GuildLeve", now) || !Throttle("accept", Retry * 2, now)) return;
        if (throttles.TryGetValue($"tries{next.Id}", out var firstTry) && now - firstTry > TimeSpan.FromSeconds(8))
        {
            log.Warning($"[Levefarmer] {NpcName(batchMete.NpcId)} did not give {next.Name}; trying another levemete for it.");
            if (!TryNextLevemete([next]))
            {
                Stop($"No levemete gave {next.Name}; remove it from the queue or accept it yourself.");
                return;
            }
            batch.Remove(next);
            return;
        }
        throttles.TryAdd($"tries{next.Id}", now);
        Status = $"Accepting {next.Name}.";
        AcceptLeve(next.Id);
    }

    private void LeaveLevemete(DateTime now)
    {
        if (Ready("GuildLeve"))
        {
            if (!Throttle("close", Retry, now)) return;
            if (++guildLeveCloses > MaxGuildLeveCloses) { Stop("The leve list keeps reopening; check other plugins' auto-select rules (for example YesAlready)."); return; }
            var guildLeve = Addon("GuildLeve");
            guildLeve->FireCloseCallback();
            guildLeve->Close(true);
            return;
        }
        if (Ready("SelectString"))
        {
            if (Settled("SelectString", now) && Throttle("cancel", Retry, now)) SelectStringContaining(AddonText(AddonCancel), exact: true);
            return;
        }
        if (Occupied()) return;
        foreach (var l in batch) throttles.Remove($"tries{l.Id}");
        Enter(Step.Decide);
    }

    private void Deliver(DateTime now)
    {
        var leve = current!;
        var busy = Occupied();
        if (!LeveCatalog.IsAccepted(leve.Id) && !busy)
        {
            Completed++;
            if (config.LeveQueue.FirstOrDefault(q => q.LeveId == leve.Id) is { } entry) entry.Done++;
            config.LeveCompletions++;
            Status = $"Completed {leve.Name} ({Completed} this run).";
            log.Information($"[Levefarmer] Completed {leve.Name} ({Completed})");
            Enter(Step.Decide);
            return;
        }
        if (busy || !Throttle("interact", InteractRetry, now)) return;
        if (++clientAttempts > MaxClientAttempts) { Stop($"Talking to the client {MaxClientAttempts} times did not finish {leve.Name}; another plugin may be closing the hand-in window."); return; }
        if (!Interact(leve.Client)) Stop($"{NpcName(leve.Client.NpcId)} is not nearby.");
    }

    // ---- Client-side dialogs ------------------------------------------------------------------------------------

    private void HandleClientDialogs(DateTime now)
    {
        if (current is not { } leve) return;

        if (Settled("SelectYesno", now) && Throttle("yesno", Retry, now)) Callback("SelectYesno", 0);

        if (Settled("SelectIconString", now) && Throttle("leveChoice", Retry, now))
        {
            var addon = (AddonSelectIconString*)Addon("SelectIconString");
            var index = FindEntry(&addon->PopupMenu.PopupMenu, leve.Name, false);
            if (index < 0) { Stop($"The client's menu has no '{leve.Name}'."); return; }
            Callback("SelectIconString", index);
        }

        if (Settled("SelectString", now) && Throttle("repeat", Retry, now))
        {
            var addon = (AddonSelectString*)Addon("SelectString");
            var more = ClientText(ClientContinue);
            if (more.Length > 0 && FindEntry(&addon->PopupMenu.PopupMenu, more, false) >= 0)
            {
                var wanted = LeveCatalog.ItemCount(leve.ItemId) >= leve.ItemCount ? more : ClientText(ClientEnd);
                var index = FindEntry(&addon->PopupMenu.PopupMenu, wanted, false);
                if (index >= 0) Callback("SelectString", index);
            }
        }

        HandleRequest(now);

        if (Settled("JournalResult", now) && Throttle("journal", Retry, now)) Callback("JournalResult", 0);
    }

    /// <summary>
    /// Hands the items over. TextAdvance fills and hands in when it is set to; otherwise each slot is opened and the
    /// first offered item picked. The hand-over is pressed a few frames after the window is ready, since pressing it
    /// on the first frames cancels the delivery.
    /// </summary>
    private void HandleRequest(DateTime now)
    {
        if (!Ready("Request")) { requestSlot = 0; return; }
        if (!Settled("Request", now, textAdvanceFillsRequest ? RequestWithTextAdvance : TimeSpan.Zero)) return;
        if (textAdvanceFillsRequest) return;

        var request = (AddonRequest*)Addon("Request");
        if (requestSlot < request->EntryCount)
        {
            if (Ready("ContextIconMenu"))
            {
                var values = stackalloc AtkValue[5];
                values[0].SetInt(0);
                values[1].SetInt(0);
                values[2].SetInt(ContextIconMenuFirstItem);
                values[3].SetUInt(0);
                values[4].SetInt(0);
                Addon("ContextIconMenu")->FireCallback(5, values, true);
                requestSlot++;
            }
            else if (Throttle("slot", Retry, now))
            {
                var values = stackalloc AtkValue[4];
                values[0].SetInt(2);
                values[1].SetInt(requestSlot);
                values[2].SetInt(0);
                values[3].SetInt(0);
                request->AtkUnitBase.FireCallback(4, values);
            }
            return;
        }

        if (pi.UiBuilder.FrameCount - requestReadyFrame >= 4 && Throttle("handOver", Retry, now)) Callback("Request", 0);
    }

    // ---- Helpers ------------------------------------------------------------------------------------------------

    /// <summary>The same event the leve list sends to the leve-quest agent when a leve is accepted.</summary>
    private static void AcceptLeve(uint leveId)
    {
        var agent = AgentModule.Instance()->GetAgentByInternalId(AgentId.LeveQuest);
        var ret = stackalloc AtkValue[1];
        var values = stackalloc AtkValue[2];
        values[0].SetInt(3);
        values[1].SetUInt(leveId);
        agent->ReceiveEvent(ret, values, 2, 0);
    }

    private void StopWalking()
    {
        try { if (HasVnavmesh) navStop.InvokeAction(); }
        catch (Exception ex) { log.Debug(ex, "vnavmesh stop failed."); }
    }

    /// <summary>The NPC standing at this point, if it is loaded; a level row can be shared by look-alike NPCs.</summary>
    private IGameObject? FindNpc(LevePoint point)
    {
        if (point.NpcId == 0 || clientState.TerritoryType != point.Territory) return null;
        return objects
            .Where(o => o.BaseId == point.NpcId && o.ObjectKind == ObjectKind.EventNpc && o.IsTargetable)
            .Where(o => Vector3.Distance(o.Position, point.Position) <= NpcSearchRadius)
            .OrderBy(o => Vector3.DistanceSquared(o.Position, point.Position))
            .FirstOrDefault();
    }

    private bool Interact(LevePoint point)
    {
        if (FindNpc(point) is not { } target) return false;
        var obj = (GameObjectStruct*)target.Address;
        TargetSystem.Instance()->Target = obj;
        TargetSystem.Instance()->InteractWithObject(obj, true);
        log.Debug($"[Levefarmer] Interact {target.Name}");
        return true;
    }

    private bool Occupied() =>
        condition[ConditionFlag.OccupiedInQuestEvent] || condition[ConditionFlag.OccupiedInEvent] ||
        condition[ConditionFlag.Occupied] || condition[ConditionFlag.Occupied33] || condition[ConditionFlag.OccupiedInCutSceneEvent];

    private void TakeTextAdvance()
    {
        try
        {
            externalControl = taEnable.InvokeFunc(pi.InternalName, new TextAdvanceControl
            {
                EnableTalkSkip = true,
                EnableQuestComplete = true,
                EnableRequestFill = true,
                EnableRequestHandin = true,
                EnableAutoInteract = false,
                EnableQuestAccept = false,
            });
        }
        catch (Exception ex)
        {
            externalControl = false;
            log.Warning(ex, "[Levefarmer] TextAdvance external control unavailable; using its own settings.");
        }
    }

    private static uint Genre(LeveInfo leve) => leve.IsBattle ? AddonBattlecraft : leve.IsFisher ? AddonFieldcraft : AddonTradecraft;

    // ---- Battle leves -------------------------------------------------------------------------------------------

    private bool InLeve => condition[ConditionFlag.BoundByDuty] && current is { IsBattle: true };

    /// <summary>At the start point: open the leve in the journal, press Initiate and take normal difficulty.</summary>
    private void Initiate(DateTime now)
    {
        var leve = current!;
        if (!LeveCatalog.IsAccepted(leve.Id)) { Enter(Step.Decide); return; }

        if (Ready("GuildLeveDifficulty"))
        {
            if (Settled("GuildLeveDifficulty", now) && Throttle("difficulty", InteractRetry, now))
            {
                var addon = Addon("GuildLeveDifficulty");
                ClickButton(addon, addon->GetComponentButtonById(7));
            }
            return;
        }

        if (Ready("JournalDetail"))
        {
            var detail = (AddonJournalDetail*)Addon("JournalDetail");
            if (Settled("JournalDetail", now) && Throttle("initiate", InteractRetry, now) && detail->InitiateButton != null && detail->InitiateButton->IsEnabled)
            {
                ClickButton(&detail->AtkUnitBase, detail->InitiateButton);
            }
            return;
        }

        if (Occupied() || condition[ConditionFlag.Casting] || !Throttle("journal", TimeSpan.FromSeconds(3), now)) return;
        if (condition[ConditionFlag.Mounted]) { ActionManager.Instance()->UseAction(ActionType.GeneralAction, 23); return; }
        Status = $"Starting {leve.Name}.";
        AgentQuestJournal.Instance()->OpenForQuest(leve.Id, 2);
    }

    /// <summary>
    /// Inside a started leve: target the nearest leve monster (the ones with the leve nameplate marker), move into
    /// range and let the chosen combat plugin attack. Without targets, walk to the leve's area markers on the map.
    /// The leve is over when the duty ends.
    /// </summary>
    private void Fight(DateTime now)
    {
        var leve = current;
        if (!condition[ConditionFlag.BoundByDuty])
        {
            CombatOff();
            StopWalking();
            if (leve is not null && !LeveCatalog.IsAccepted(leve.Id))
            {
                Completed++;
                if (config.LeveQueue.FirstOrDefault(q => q.LeveId == leve.Id) is { } entry) entry.Done++;
                config.LeveCompletions++;
                Status = $"Finished {leve.Name} ({Completed} this run).";
                log.Information($"[Levefarmer] Finished battle leve {leve.Name}");
            }
            if (!Occupied()) Enter(Step.Decide);
            return;
        }

        Status = $"Fighting: {leve?.Name ?? "leve"}.";
        CombatOn();
        if (Occupied() || condition[ConditionFlag.Casting]) return;

        var player = objects.LocalPlayer!;
        if (config.LeveCombatMode == 2 && !config.LeveManualMoves) return;

        var target = PickLeveTarget(player);
        if (target is null)
        {
            var marker = NearestLeveMarker(player.Position);
            if (marker is { } spot && Vector3.Distance(Flat(player.Position), Flat(spot)) > 20 && !(navPathRunning.InvokeFunc() || navPathfinding.InvokeFunc()) && Throttle("toArea", TimeSpan.FromSeconds(2), now))
            {
                Status = "Looking for leve targets.";
                navMoveTo.InvokeFunc(spot, false);
            }
            return;
        }

        var role = player.ClassJob.ValueNullable?.Role ?? 0;
        var range = role is 1 or 2 ? 3f : 20f;
        var distance = Vector3.Distance(player.Position, target.Position);
        if (distance <= range && MathF.Abs(player.Position.Y - target.Position.Y) < 10)
        {
            if (navPathRunning.InvokeFunc()) StopWalking();
            if (condition[ConditionFlag.Mounted])
            {
                if (Throttle("dismount", InteractRetry, now)) ActionManager.Instance()->UseAction(ActionType.GeneralAction, 23);
                return;
            }
            if (TargetSystem.Instance()->Target != (GameObjectStruct*)target.Address)
                TargetSystem.Instance()->Target = (GameObjectStruct*)target.Address;
            return;
        }

        if (Throttle("chase", InteractRetry, now))
        {
            if (config.LeveUseMount && distance > 50 && !condition[ConditionFlag.Mounted] && !condition[ConditionFlag.InCombat]
                && ActionManager.Instance()->GetActionStatus(ActionType.GeneralAction, 9) == 0)
            {
                ActionManager.Instance()->UseAction(ActionType.GeneralAction, 9);
                return;
            }
            navMoveTo.InvokeFunc(target.Position, false);
        }
    }

    private IBattleNpc? PickLeveTarget(IGameObject player)
    {
        IBattleNpc? best = null;
        var bestScore = float.MaxValue;
        foreach (var o in objects)
        {
            if (o is not IBattleNpc npc || npc.IsDead || !npc.IsTargetable) continue;
            if (((GameObjectStruct*)npc.Address)->NamePlateIconId != LeveTargetNameplateIcon) continue;
            // Monsters already attacking us come first.
            var score = Vector3.Distance(player.Position, npc.Position) - (npc.TargetObjectId == player.GameObjectId ? 1000 : 0);
            if (score < bestScore) { bestScore = score; best = npc; }
        }
        return best;
    }

    private static Vector3? NearestLeveMarker(Vector3 from)
    {
        Vector3? best = null;
        var bestDistance = float.MaxValue;
        foreach (var marker in AgentHUD.Instance()->MapMarkers)
        {
            if (marker.IconId != LeveAreaMapIcon) continue;
            var position = marker.Position;
            var d = Vector3.Distance(Flat(from), Flat(position));
            if (d < bestDistance) { bestDistance = d; best = position; }
        }
        return best;
    }

    private static Vector3 Flat(Vector3 v) => new(v.X, 0, v.Z);

    /// <summary>
    /// "Return to the levemete?" after a leve: stay in the field (No) while another accepted queued battle leve
    /// starts in this zone, otherwise go back (Yes). The home-point warning before a leve is confirmed.
    /// </summary>
    private void HandleBattleDialogs(DateTime now)
    {
        if (!Settled("SelectYesno", now) || !Throttle("battleYesno", Retry, now)) return;
        var text = YesnoText();
        if (text.Length == 0) return;

        var homeWarning = AddonText(AddonHomePointWarning);
        if (homeWarning.Length > 0 && text.StartsWith(homeWarning[..Math.Min(30, homeWarning.Length)], StringComparison.Ordinal))
        {
            Callback("SelectYesno", 0);
            return;
        }

        if (!IsReturnPrompt(text)) return;
        var cat = catalog();
        var moreHere = config.LeveQueue.Any(q => q.LeveId != current?.Id && cat.ById.TryGetValue(q.LeveId, out var l) && l.IsBattle
                                                 && LeveCatalog.IsAccepted(l.Id) && l.Client.Territory == clientState.TerritoryType);
        Callback("SelectYesno", moreHere ? 1 : 0);
    }

    private bool IsReturnPrompt(string text)
    {
        foreach (var row in new uint[] { 0, 1 })
        {
            var prompt = SheetText("leve/LeveDirector", row);
            var head = prompt.Split('?')[0];
            if (head.Length > 6 && text.StartsWith(head[..Math.Min(12, head.Length)], StringComparison.Ordinal)) return true;
        }
        return false;
    }

    private static string YesnoText()
    {
        var addon = (AddonSelectYesno*)Addon("SelectYesno");
        return addon == null || addon->PromptText == null ? string.Empty : addon->PromptText->NodeText.ToString();
    }

    private void CombatOn()
    {
        if (combatOn) return;
        combatOn = true;
        combatModeUsed = config.LeveCombatMode;
        try
        {
            switch (combatModeUsed)
            {
                case 0: bmSetActive?.InvokeFunc(string.IsNullOrWhiteSpace(config.LeveBossModPreset) ? "VBM Default" : config.LeveBossModPreset); break;
                case 1: rsrMode?.InvokeAction(RsrState.Henched); break;
                case 3: wrath.On("Achievement Progress Levefarmer"); break;
            }
        }
        catch (Exception ex) { log.Warning(ex, "[Levefarmer] Could not switch the combat plugin on."); }
    }

    private void CombatOff()
    {
        if (!combatOn) return;
        combatOn = false;
        try
        {
            switch (combatModeUsed)
            {
                case 0: bmClearActive?.InvokeFunc(); break;
                case 1: rsrMode?.InvokeAction(RsrState.Off); break;
                case 3: wrath.Off(); break;
            }
        }
        catch (Exception ex) { log.Debug(ex, "Combat plugin release failed."); }
    }

    /// <summary>Presses a window button through the event it already listens for.</summary>
    private static void ClickButton(AtkUnitBase* addon, AtkComponentButton* button)
    {
        if (addon == null || button == null || !button->IsEnabled) return;
        var node = button->AtkComponentBase.OwnerNode;
        if (node == null) return;
        var evt = node->AtkResNode.AtkEventManager.Event;
        if (evt == null) return;
        addon->ReceiveEvent(evt->State.EventType, (int)evt->Param, evt);
    }

    private void ReleaseTextAdvance()
    {
        if (!externalControl) return;
        try { taDisable.InvokeFunc(pi.InternalName); }
        catch (Exception ex) { log.Debug(ex, "TextAdvance release failed."); }
        externalControl = false;
    }

    private bool TextAdvanceFillsRequests()
    {
        try { return taEnabled.InvokeFunc() && (taFill.InvokeFunc() || taHandIn.InvokeFunc()); }
        catch { return false; }
    }

    private void TrackAddons(DateTime now)
    {
        foreach (var name in TrackedAddons)
        {
            if (!Ready(name)) readySince.Remove(name);
            else if (readySince.TryAdd(name, now) && name == "Request")
            {
                requestReadyFrame = pi.UiBuilder.FrameCount;
                textAdvanceFillsRequest = TextAdvanceFillsRequests();
            }
        }
    }

    private bool Settled(string name, DateTime now, TimeSpan minimum = default)
    {
        var settle = TimeSpan.FromMilliseconds(Math.Clamp(config.LeveSettleMs, 100, 2000));
        return readySince.TryGetValue(name, out var since) && now - since >= (minimum > settle ? minimum : settle);
    }

    private bool Throttle(string key, TimeSpan gap, DateTime now)
    {
        if (throttles.TryGetValue(key, out var next) && now < next) return false;
        throttles[key] = now + gap;
        return true;
    }

    private static AtkUnitBase* Addon(string name) => RaptureAtkUnitManager.Instance()->GetAddonByName(name);

    private static bool Ready(string name)
    {
        var addon = Addon(name);
        return addon != null && addon->IsVisible && addon->IsReady;
    }

    private void Callback(string name, int value)
    {
        var addon = Addon(name);
        if (addon == null) return;
        log.Debug($"[Levefarmer] {name} -> {value}");
        addon->FireCallbackInt(value);
    }

    private static int FindEntry(PopupMenu* menu, string text, bool exact)
    {
        if (string.IsNullOrEmpty(text)) return -1;
        for (var i = 0; i < menu->EntryCount; i++)
        {
            var entry = menu->EntryNames[i].ToString().Trim();
            if (exact ? entry == text : entry.Contains(text, StringComparison.OrdinalIgnoreCase)) return i;
        }
        return -1;
    }

    private bool SelectStringContaining(string text, bool exact = false)
    {
        var addon = (AddonSelectString*)Addon("SelectString");
        if (addon == null) return false;
        var index = FindEntry(&addon->PopupMenu.PopupMenu, text, exact);
        if (index < 0) return false;
        Callback("SelectString", index);
        return true;
    }

    private string AddonText(uint row) =>
        data.GetExcelSheet<Lumina.Excel.Sheets.Addon>().GetRowOrDefault(row)?.Text.ExtractText() ?? string.Empty;

    private string ClientText(uint row) => SheetText("leve/CraftLeveClient", row);

    /// <summary>Column 1 of a quest-text sheet: the dialog text in the client's own language.</summary>
    private string SheetText(string sheetName, uint row)
    {
        try
        {
            var sheet = data.Excel.GetSheet<RawRow>(null, sheetName);
            return sheet.GetRowOrDefault(row)?.ReadStringColumn(1).ExtractText() ?? string.Empty;
        }
        catch { return string.Empty; }
    }

    internal string NpcName(uint npcId) =>
        data.GetExcelSheet<Lumina.Excel.Sheets.ENpcResident>().GetRowOrDefault(npcId)?.Singular.ExtractText() is { Length: > 0 } name ? name : $"NPC {npcId}";

    internal string TerritoryName(uint territory) =>
        data.GetExcelSheet<Lumina.Excel.Sheets.TerritoryType>().GetRowOrDefault(territory)?.PlaceName.ValueNullable?.Name.ExtractText() ?? $"zone {territory}";

    private static string Describe(Step s) => s switch
    {
        Step.Decide => "choosing the next leve",
        Step.Travel => "travelling",
        Step.OpenLevemete => "talking to the levemete",
        Step.PickGenre => "choosing the leve type",
        Step.Accept => "accepting leves",
        Step.LeaveLevemete => "closing the leve list",
        Step.Deliver => "delivering",
        Step.Initiate => "starting the leve",
        Step.Fight => "the leve",
        _ => s.ToString(),
    };

    private void Notify(string message)
    {
        log.Information($"[Levefarmer] {message}");
        chat.Print($"[Achievement Progress] {message}");
    }
}
