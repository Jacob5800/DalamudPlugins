using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace AchievementProgress;

/// <summary>
/// Works through the open entries of the current class's (or Grand Company's) hunting log rank: teleports to the
/// monster's zone, walks to the area the log names with vnavmesh, targets the monster and lets BossMod or
/// RotationSolver fight it. Progress is read from the game's own hunting log counters, so kills made by hand count
/// too. Entries inside duties, or without a known position, are skipped. It stops on death, a duty pop, entering a
/// duty, a missing plugin or the Stop button, and switches off whatever combat plugin mode it turned on.
/// </summary>
internal sealed unsafe class HuntingLogRunner : IDisposable
{
    internal static readonly string[] SourceNames = ["Current class/job", "Grand Company"];

    private const float SearchRadius = 60f;
    private const float AreaReached = 25f;
    private const float MountDistance = 60f;
    private static readonly TimeSpan TravelTimeout = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan SearchTimeout = TimeSpan.FromMinutes(4);
    private static readonly TimeSpan FightTimeout = TimeSpan.FromMinutes(3);

    private enum Step { Idle, Decide, Travel, Hunt }
    private enum RsrState : byte { Off = 0, Henched = 5 }

    private readonly IDalamudPluginInterface pi;
    private readonly IObjectTable objects;
    private readonly IClientState clientState;
    private readonly ICondition condition;
    private readonly IChatGui chat;
    private readonly IPluginLog log;
    private readonly Func<HuntingLogCatalog> catalog;
    private readonly Func<LeveCatalog> aetherytes;
    private readonly ICallGateSubscriber<Vector3, bool, bool> navMoveTo;
    private readonly ICallGateSubscriber<bool> navPathRunning;
    private readonly ICallGateSubscriber<bool> navPathfinding;
    private readonly ICallGateSubscriber<object> navStop;
    private readonly ICallGateSubscriber<Vector3, float, float, Vector3?> navNearestPoint;
    private readonly ICallGateSubscriber<string, bool> bmSetActive;
    private readonly ICallGateSubscriber<bool> bmClearActive;
    private readonly ICallGateSubscriber<RsrState, object> rsrMode;
    private readonly Dictionary<string, DateTime> throttles = [];
    private readonly WrathCombo wrath;
    private readonly HashSet<(uint, uint)> skipped = [];
    private readonly Random random = new();

    private Configuration config = null!;
    private Step step = Step.Idle;
    private DateTime stepStarted;
    private DateTime? combatPausedAt;
    private bool combatMovementStopped;
    private DateTime lastProgress;
    private bool teleportIssued;
    private bool walkIssued;
    private readonly Queue<string> recentRouteStalls = new();
    internal IReadOnlyCollection<string> RecentRouteStalls => recentRouteStalls;

    internal string? ApproachPosition()
    {
        if (objects.LocalPlayer is not { } player) return null;
        var pos = player.Position;
        return FormattableString.Invariant($"Territory {clientState.TerritoryType} | World X={pos.X:F2}, Y={pos.Y:F2}, Z={pos.Z:F2}");
    }

    internal void PrintApproachPosition()
    {
        chat.Print(ApproachPosition() is { } position
            ? $"[Hunting Log] {position}"
            : "[Hunting Log] Enter the game to capture an approach position.");
    }

    private void RecordRouteStall(string reason, string outcome)
    {
        var goal = searchPoint;
        if (recentRouteStalls.Count >= 12) recentRouteStalls.Dequeue();
        recentRouteStalls.Enqueue(FormattableString.Invariant(
            $"[{DateTime.Now:HH:mm:ss}] {target!.Name} | {target.LocationName} | {reason} | {outcome} | territory {target.Territory}, goal X={goal.X:F2}, Y={goal.Y:F2}, Z={goal.Z:F2} | {ApproachPosition()}"));
    }

    private bool retriedTravelRoute;
    private Vector3 routeProgressPosition;
    private DateTime routeProgressAt;
    private DateTime nextRouteDiagnostic;
    private bool combatOn;
    private int combatModeUsed;
    private HuntLog? huntLog;
    private HuntEntry? entry;
    private HuntTarget? target;
    private int kills;
    private Vector3 searchPoint;

    internal HuntingLogRunner(IDalamudPluginInterface pi, IObjectTable objects, IClientState clientState,
        ICondition condition, IChatGui chat, IPluginLog log, Func<HuntingLogCatalog> catalog, Func<LeveCatalog> aetherytes)
    {
        this.pi = pi;
        this.objects = objects;
        this.clientState = clientState;
        this.condition = condition;
        this.chat = chat;
        this.log = log;
        this.catalog = catalog;
        this.aetherytes = aetherytes;
        navMoveTo = pi.GetIpcSubscriber<Vector3, bool, bool>("vnavmesh.SimpleMove.PathfindAndMoveTo");
        navPathRunning = pi.GetIpcSubscriber<bool>("vnavmesh.Path.IsRunning");
        navPathfinding = pi.GetIpcSubscriber<bool>("vnavmesh.Nav.PathfindInProgress");
        navStop = pi.GetIpcSubscriber<object>("vnavmesh.Path.Stop");
        navNearestPoint = pi.GetIpcSubscriber<Vector3, float, float, Vector3?>("vnavmesh.Query.Mesh.NearestPoint");
        bmSetActive = pi.GetIpcSubscriber<string, bool>("BossMod.Presets.SetActive");
        bmClearActive = pi.GetIpcSubscriber<bool>("BossMod.Presets.ClearActive");
        rsrMode = pi.GetIpcSubscriber<RsrState, object>("RotationSolverReborn.ChangeOperatingMode");
        wrath = new WrathCombo(pi, log);
    }

    internal bool Running => step != Step.Idle;
    internal string Status { get; private set; } = "Stopped.";
    internal HuntTarget? Target => target;
    internal HuntEntry? Entry => entry;
    internal int TargetKills => kills;

    internal bool HasPlugin(string internalName) =>
        pi.InstalledPlugins.Any(p => p.IsLoaded && string.Equals(p.InternalName, internalName, StringComparison.OrdinalIgnoreCase));

    internal bool HasVnavmesh => HasPlugin("vnavmesh");
    internal bool HasBossMod => HasPlugin("BossMod") || HasPlugin("BossModReborn");
    internal bool HasRotationSolver => HasPlugin("RotationSolver");
    internal bool HasWrath => wrath.Loaded;

    /// <summary>The log selected in the settings for the logged-in character, or null.</summary>
    internal HuntLog? SelectedLog(Configuration cfg)
    {
        if (objects.LocalPlayer is not { } player) return null;
        return cfg.HuntSource == 1
            ? catalog().ForGrandCompany(PlayerGrandCompany())
            : catalog().ForClassJob(player.ClassJob.RowId);
    }

    private static uint PlayerGrandCompany()
    {
        var ps = PlayerState.Instance();
        return ps == null ? 0u : (uint)ps->GrandCompany;
    }

    internal string? StartBlocker(Configuration cfg)
    {
        if (!HasVnavmesh) return "vnavmesh is not loaded.";
        if (cfg.HuntCombatMode == 0 && !HasBossMod) return "Combat is set to BossMod, but BossMod is not loaded.";
        if (cfg.HuntCombatMode == 1 && !HasRotationSolver) return "Combat is set to RotationSolver, but it is not loaded.";
        if (cfg.HuntCombatMode == 2 && !HasWrath) return "Combat is set to Wrath Combo, but it is not loaded.";
        if (objects.LocalPlayer is null) return "Log in first.";
        if (condition[ConditionFlag.BoundByDuty]) return "Leave the duty first.";
        if (SelectedLog(cfg) is null)
            return cfg.HuntSource == 1 ? "You are not in a Grand Company." : "Your current class or job has no hunting log.";
        return null;
    }

    internal void Start(Configuration cfg)
    {
        config = cfg;
        if (StartBlocker(cfg) is { } blocker) { Status = blocker; Notify(blocker); return; }
        huntLog = SelectedLog(cfg);
        skipped.Clear();
        entry = null;
        target = null;
        Enter(Step.Decide);
        Status = "Starting.";
        log.Information($"[HuntingLog] Start {huntLog!.Name}");
    }

    internal void Stop(string reason)
    {
        if (step == Step.Idle) return;
        Cleanup();
        Status = reason;
        Notify(reason);
    }

    public void Dispose()
    {
        if (step != Step.Idle) Cleanup();
    }

    private void Cleanup()
    {
        StopWalking();
        CombatOff();
        step = Step.Idle;
        entry = null;
        target = null;
    }

    private void Enter(Step next)
    {
        step = next;
        combatPausedAt = null;
        combatMovementStopped = false;
        stepStarted = DateTime.UtcNow;
        lastProgress = stepStarted;
        teleportIssued = false;
        nextRouteDiagnostic = DateTime.MinValue;
        retriedTravelRoute = false;
        routeProgressAt = DateTime.MinValue;
        walkIssued = false;
    }

    internal void Update(Configuration cfg)
    {
        if (step == Step.Idle) return;
        config = cfg;
        if (!cfg.HuntingLogEnabled) { Stop("Hunting log switched off."); return; }
        if (condition[ConditionFlag.BetweenAreas] || condition[ConditionFlag.BetweenAreas51]) return;
        if (objects.LocalPlayer is not { } player) return;
        if (player.IsDead || player.CurrentHp == 0) { Stop("Stopped: you died."); return; }
        if (Ready("ContentsFinderConfirm")) { Stop("Stopped: a duty is ready."); return; }
        if (condition[ConditionFlag.BoundByDuty]) { Stop("Stopped: you entered a duty."); return; }
        if (!HasVnavmesh) { Stop("Stopped: vnavmesh was unloaded."); return; }
        if (config.HuntCombatMode == 0 && !HasBossMod) { Stop("Stopped: BossMod was unloaded."); return; }
        if (config.HuntCombatMode == 1 && !HasRotationSolver) { Stop("Stopped: RotationSolver was unloaded."); return; }
        if (config.HuntCombatMode == 2 && !HasWrath) { Stop("Stopped: Wrath Combo was unloaded."); return; }
        if (huntLog is not null && SelectedLog(config)?.NoteIndex != huntLog.NoteIndex) { Stop("Stopped: your class or Grand Company changed."); return; }

        var now = DateTime.UtcNow;
        if (condition[ConditionFlag.InCombat])
        {
            combatPausedAt ??= now;
            bool mounted = condition[ConditionFlag.Mounted];
            bool ridingThrough = step == Step.Travel && walkIssued && mounted
                && now - combatPausedAt.Value < TimeSpan.FromSeconds(6)
                && (navPathRunning.InvokeFunc() || navPathfinding.InvokeFunc());
            if (condition[ConditionFlag.InFlight] || ridingThrough)
            {
                Status = "Waiting for mounted aggro to clear before choosing another target.";
                return;
            }
            if (!combatMovementStopped)
            {
                StopWalking();
                walkIssued = false;
                combatMovementStopped = true;
                Status = "Finishing combat before continuing the hunt.";
            }
            if (!mounted) CombatOn();
            var current = TargetSystem.Instance()->Target;
            IBattleNpc? attacker = null;
            var nearest = float.MaxValue;
            foreach (var obj in objects)
            {
                if (obj is not IBattleNpc npc || npc.IsDead || !npc.IsTargetable
                    || npc.BattleNpcKind != BattleNpcSubKind.Combatant || npc.TargetObjectId != player.GameObjectId)
                    continue;
                if ((GameObjectStruct*)npc.Address == current)
                {
                    attacker = npc;
                    break;
                }
                var distance = Vector3.DistanceSquared(player.Position, npc.Position);
                if (distance >= nearest) continue;
                attacker = npc;
                nearest = distance;
            }
            if (attacker is not null)
            {
                if (mounted)
                {
                    if (Throttle("dismount", TimeSpan.FromSeconds(2), now))
                        ActionManager.Instance()->UseAction(ActionType.GeneralAction, 23);
                }
                else
                    TargetSystem.Instance()->Target = (GameObjectStruct*)attacker.Address;
            }
            return;
        }
        if (combatPausedAt is { } pausedAt)
        {
            var pausedFor = now - pausedAt;
            stepStarted += pausedFor;
            lastProgress += pausedFor;
            combatPausedAt = null;
            combatMovementStopped = false;
            if (walkIssued) routeProgressAt += pausedFor;
            CombatOff();
        }

        switch (step)
        {
            case Step.Decide: Decide(); break;
            case Step.Travel: Travel(player, now); break;
            case Step.Hunt: Hunt(player, now); break;
        }
    }

    private void Decide()
    {
        CombatOff();
        var log = huntLog!;
        var open = HuntingLogCatalog.Open(log).ToList();
        if (open.Count == 0)
        {
            var rank = HuntingLogCatalog.CurrentRank(log.NoteIndex);
            Stop(rank + 1 >= log.Ranks || rank < 0
                ? $"{log.Name} hunting log: nothing left to hunt."
                : $"{log.Name} hunting log rank {rank + 1} is done.");
            return;
        }

        var here = clientState.TerritoryType;
        var next = open
            .Where(o => !skipped.Contains((o.Entry.RowId, o.Target.BNpcNameId)))
            .OrderBy(o => o.Target.Territory == here ? 0 : 1)
            .ThenBy(o => entry?.Rank == o.Entry.Rank && SharesHuntingArea(target, o.Target) ? 0 : 1)
            .ThenBy(o => o.Target.Territory)
            .Select(o => ((HuntEntry, HuntTarget, int)?)o)
            .FirstOrDefault(o => Huntable(o!.Value.Item2) is null);
        if (next is not { } pick)
        {
            var reasons = open.Select(o => $"{o.Target.Name} ({Huntable(o.Target) ?? "skipped"})").Distinct();
            Stop($"Only entries the hunter cannot do are left: {string.Join(", ", reasons)}.");
            return;
        }

        if (target is { } previous && entry?.Rank == pick.Item1.Rank && SharesHuntingArea(previous, pick.Item2))
            this.log.Information("[HuntingLog] Staying in {Area} for {NextMonster} after {PreviousMonster}.",
                pick.Item2.LocationName, pick.Item2.Name, previous.Name);

        (entry, target, kills) = pick;
        searchPoint = target.Position!.Value;
        Status = $"Going to {target.Name} ({kills}/{target.Needed}) in {target.LocationName}, {target.ZoneName}.";
        Enter(Step.Travel);
    }

    private static bool SharesHuntingArea(HuntTarget? previous, HuntTarget next)
    {
        if (previous is null || previous.Territory != next.Territory) return false;
        if (!string.IsNullOrWhiteSpace(previous.LocationName) && previous.LocationName == next.LocationName)
            return true;
        return previous.Position is { } from && next.Position is { } to && Flat(from, to) <= SearchRadius;
    }

    /// <summary>Why the hunter cannot do this target, or null.</summary>
    internal static string? Huntable(HuntTarget t)
    {
        if (t.InDuty) return "inside a duty";
        if (t.Territory == 0) return "zone unknown";
        if (t.Position is null) return "in a dungeon or unmapped area";
        return null;
    }

    private void Travel(IPlayerCharacter player, DateTime now)
    {
        var t = target!;
        if (now - stepStarted > TravelTimeout)
        {
            RecordRouteStall("travel timed out", "Stopped");
            log.Warning("[HuntingLog] Travel timeout for {Monster} at {Location}. Territory {Territory}/{DestinationTerritory}, player {Position}, goal {Goal}, teleport issued {TeleportIssued}, route requested {WalkIssued}.",
                t.Name, t.LocationName, clientState.TerritoryType, t.Territory, player.Position, searchPoint, teleportIssued, walkIssued);
            Stop(t.Territory == 139 && t.LocationName.Equals("Oakwood", StringComparison.OrdinalIgnoreCase)
                ? "Could not reach Oakwood. Take the Ferry Skipper at Upper La Noscea (25.9, 26.6) to Memeroon's Trading Post, then restart the hunt."
                : $"Stopped: could not reach {t.LocationName}.");
            return;
        }
        if (clientState.TerritoryType != t.Territory)
        {
            if (teleportIssued || condition[ConditionFlag.Casting] || condition[ConditionFlag.InCombat]) return;
            if (!aetherytes().Aetherytes.TryGetValue(t.Territory, out var aetheryte))
            {
                Skip($"no aetheryte in {t.ZoneName}");
                return;
            }
            if (!Throttle("teleport", TimeSpan.FromSeconds(3), now)) return;
            StopWalking();
            Status = $"Teleporting to {aetheryte.Name}.";
            teleportIssued = Telepo.Instance()->Teleport(aetheryte.AetheryteId, 0);
            log.Information("[HuntingLog] Teleport {Aetheryte} ({AetheryteId}) from territory {Territory} to {DestinationTerritory}, accepted {Accepted}.",
                aetheryte.Name, aetheryte.AetheryteId, clientState.TerritoryType, t.Territory, teleportIssued);
            if (!teleportIssued) Skip($"cannot teleport to {aetheryte.Name}");
            return;
        }

        // Monsters met on the way count too.
        if (FindMonster(player, SearchRadius) is not null) { Enter(Step.Hunt); return; }
        if (Flat(player.Position, searchPoint) <= AreaReached) { StopWalking(); Enter(Step.Hunt); return; }
        bool oakwood = t.Territory == 139 && t.LocationName.Equals("Oakwood", StringComparison.OrdinalIgnoreCase);
        bool flightUnlocked = oakwood && QuestManager.IsQuestComplete(66060);
        MoveTowards(player, searchPoint, now, $"Moving to {t.LocationName}.",
            flyWhenMounted: flightUnlocked);
    }

    private void Hunt(IPlayerCharacter player, DateTime now)
    {
        var t = target!;
        var current = HuntingLogCatalog.Kills(huntLog!.NoteIndex, entry!.Index, t.Slot);
        if (current != kills) { kills = current; lastProgress = now; }
        if (kills >= t.Needed || HuntingLogCatalog.CurrentRank(huntLog.NoteIndex) != entry.Rank)
        {
            log.Information($"[HuntingLog] Done {t.Name}");
            StopWalking();
            Enter(Step.Decide);
            return;
        }

        var monster = FindMonster(player, SearchRadius * 2);
        if (monster is null)
        {
            if (now - lastProgress > SearchTimeout) { Skip("none found nearby"); return; }
            if (condition[ConditionFlag.InCombat]) { CombatOn(); return; }
            if (Throttle("nearby-hunt", TimeSpan.FromSeconds(1), now) && TrySwitchNearbyHunt(player))
                return;
            // Wander around the area until one spawns or comes into view.
            if (Flat(player.Position, searchPoint) <= 5f || !walkIssued) searchPoint = Wander(t.Position!.Value);
            MoveTowards(player, searchPoint, now, $"Looking for {t.Name} ({kills}/{t.Needed}).");
            return;
        }

        if (now - lastProgress > FightTimeout + SearchTimeout) { Skip("could not defeat it"); return; }
        Status = $"Hunting {t.Name} ({kills}/{t.Needed}).";
        CombatOn();
        var role = player.ClassJob.ValueNullable?.Role ?? 0;
        var range = role is 1 or 2 ? 3f : 20f;
        var distance = Vector3.Distance(player.Position, monster.Position) - monster.HitboxRadius;
        if (TargetSystem.Instance()->Target != (GameObjectStruct*)monster.Address)
            TargetSystem.Instance()->Target = (GameObjectStruct*)monster.Address;
        if (distance <= range)
        {
            if (walkIssued || navPathRunning.InvokeFunc()) { StopWalking(); walkIssued = false; }
            if (condition[ConditionFlag.Mounted] && Throttle("dismount", TimeSpan.FromSeconds(1), now))
                ActionManager.Instance()->UseAction(ActionType.GeneralAction, 23);
            return;
        }
        if (Throttle("chase", TimeSpan.FromSeconds(1), now))
        {
            navMoveTo.InvokeFunc(monster.Position, false);
            walkIssued = true;
        }
    }

    private void Skip(string reason)
    {
        var t = target!;
        Notify($"Skipping {t.Name}: {reason}.");
        skipped.Add((entry!.RowId, t.BNpcNameId));
        StopWalking();
        Enter(Step.Decide);
    }

    private bool TrySwitchNearbyHunt(IPlayerCharacter player)
    {
        foreach (var candidate in HuntingLogCatalog.Open(huntLog!))
        {
            if (candidate.Entry.Rank != entry!.Rank || candidate.Target.BNpcNameId == target!.BNpcNameId
                || !SharesHuntingArea(target, candidate.Target) || Huntable(candidate.Target) is not null
                || skipped.Contains((candidate.Entry.RowId, candidate.Target.BNpcNameId))
                || FindMonster(player, SearchRadius, candidate.Target.BNpcNameId) is null)
                continue;

            log.Information("[HuntingLog] Switching from {Previous} to nearby {Next}.", target.Name, candidate.Target.Name);
            StopWalking();
            (entry, target, kills) = candidate;
            searchPoint = target.Position!.Value;
            Enter(Step.Hunt);
            return true;
        }

        return false;
    }

    private IBattleNpc? FindMonster(IPlayerCharacter player, float radius, uint? targetNameId = null)
    {
        var nameId = targetNameId ?? target!.BNpcNameId;
        IBattleNpc? best = null;
        var bestScore = float.MaxValue;
        foreach (var o in objects)
        {
            if (o is not IBattleNpc npc || npc.NameId != nameId || npc.IsDead || !npc.IsTargetable) continue;
            if (npc.BattleNpcKind != BattleNpcSubKind.Combatant) continue;
            var d = Vector3.Distance(player.Position, npc.Position);
            if (d > radius) continue;
            // Prefer the one already fighting us, then the nearest unclaimed one.
            var score = d - (npc.TargetObjectId == player.GameObjectId ? 1000 : 0) + (npc.TargetObjectId != 0 && npc.TargetObjectId != player.GameObjectId ? 500 : 0);
            if (score < bestScore) { bestScore = score; best = npc; }
        }
        return best;
    }

    private Vector3 Wander(Vector3 center)
    {
        var angle = random.NextSingle() * MathF.Tau;
        var dist = 10f + random.NextSingle() * 40f;
        var guess = center + new Vector3(MathF.Cos(angle) * dist, 0, MathF.Sin(angle) * dist);
        try { return navNearestPoint.InvokeFunc(guess, 50f, 200f) ?? guess; }
        catch { return guess; }
    }

    private void MoveTowards(IPlayerCharacter player, Vector3 goal, DateTime now, string status, bool flyWhenMounted = false)
    {
        if (condition[ConditionFlag.Casting]) return;
        if (config.HuntUseMount && Flat(player.Position, goal) > MountDistance && !condition[ConditionFlag.Mounted]
            && !condition[ConditionFlag.InCombat] && !walkIssued)
        {
            if (Throttle("mount", TimeSpan.FromSeconds(2), now) && ActionManager.Instance()->GetActionStatus(ActionType.GeneralAction, 9) == 0)
            {
                ActionManager.Instance()->UseAction(ActionType.GeneralAction, 9);
                return;
            }
        }
        if (walkIssued)
        {
            bool active = navPathRunning.InvokeFunc() || navPathfinding.InvokeFunc();
            if (step == Step.Travel)
            {
                if (Vector3.DistanceSquared(player.Position, routeProgressPosition) >= 4f)
                {
                    routeProgressPosition = player.Position;
                    routeProgressAt = now;
                }
                if (!active && now - routeProgressAt < TimeSpan.FromSeconds(2)) return;
                if (!active || now - routeProgressAt >= TimeSpan.FromSeconds(18))
                {
                    RecoverTravelRoute(active ? "no movement for 18 seconds" : "route ended before arrival");
                    return;
                }
            }
            if (active) return;
        }
        if (!Throttle("walk", TimeSpan.FromSeconds(1), now)) return;
        Status = status;
        // Map markers have no height: ask vnavmesh for the nearest walkable point.
        var dest = goal;
        if (goal.Y == 0)
        {
            try { dest = navNearestPoint.InvokeFunc(goal with { Y = player.Position.Y }, 30f, 300f) ?? goal with { Y = player.Position.Y }; }
            catch { dest = goal with { Y = player.Position.Y }; }
        }
        bool mounted = condition[ConditionFlag.Mounted];
        bool fly = flyWhenMounted && mounted;
        bool accepted = navMoveTo.InvokeFunc(dest, fly);
        if (now >= nextRouteDiagnostic)
        {
            nextRouteDiagnostic = now.AddSeconds(15);
            log.Information("[HuntingLog] {Status} Territory {Territory}, player {Position}, goal {Goal}, projected destination {Destination}, mounted {Mounted}, flight eligible {FlightEligible}, flight requested {Fly}, vnavmesh accepted {Accepted}.",
                status, clientState.TerritoryType, player.Position, goal, dest, mounted, flyWhenMounted, fly, accepted);
        }
        walkIssued = accepted;
        if (step != Step.Travel) return;
        if (!accepted)
        {
            RecoverTravelRoute("vnavmesh rejected the route");
            return;
        }
        routeProgressPosition = player.Position;
        routeProgressAt = now;
    }

    private void RecoverTravelRoute(string reason)
    {
        StopWalking();
        walkIssued = false;
        RecordRouteStall(reason, retriedTravelRoute ? "Skipped" : "Retrying");
        log.Warning("[HuntingLog] Route to {Monster} at {Location} ({Goal}) failed: {Reason}. Retrying: {Retry}.",
            target!.Name, target.LocationName, searchPoint, reason, !retriedTravelRoute);
        if (!retriedTravelRoute)
        {
            retriedTravelRoute = true;
            Status = $"Retrying route to {target.LocationName}: {reason}.";
            return;
        }
        string ferry = target.Territory == 139 && target.LocationName.Equals("Oakwood", StringComparison.OrdinalIgnoreCase)
            ? " Take the Ferry Skipper at Upper La Noscea (25.9, 26.6) to reach Oakwood."
            : "";
        Skip($"route to {target.LocationName} failed after retry ({reason}).{ferry}".TrimEnd('.'));
    }

    private void StopWalking()
    {
        try { if (HasVnavmesh) navStop.InvokeAction(); }
        catch (Exception ex) { log.Debug(ex, "vnavmesh stop failed."); }
    }

    private void CombatOn()
    {
        if (combatOn) return;
        combatOn = true;
        combatModeUsed = config.HuntCombatMode;
        try
        {
            switch (combatModeUsed)
            {
                case 0: bmSetActive.InvokeFunc(string.IsNullOrWhiteSpace(config.HuntBossModPreset) ? "VBM Default" : config.HuntBossModPreset); break;
                case 1: rsrMode.InvokeAction(RsrState.Henched); break;
                case 2: wrath.On("Achievement Progress Hunting Log"); break;
            }
        }
        catch (Exception ex) { log.Warning(ex, "[HuntingLog] Could not switch the combat plugin on."); }
    }

    private void CombatOff()
    {
        if (!combatOn) return;
        combatOn = false;
        try
        {
            switch (combatModeUsed)
            {
                case 0: bmClearActive.InvokeFunc(); break;
                case 1: rsrMode.InvokeAction(RsrState.Off); break;
                case 2: wrath.Off(); break;
            }
        }
        catch (Exception ex) { log.Debug(ex, "Combat plugin release failed."); }
    }

    private static float Flat(Vector3 a, Vector3 b) => Vector2.Distance(new Vector2(a.X, a.Z), new Vector2(b.X, b.Z));

    private bool Throttle(string key, TimeSpan gap, DateTime now)
    {
        if (throttles.TryGetValue(key, out var next) && now < next) return false;
        throttles[key] = now + gap;
        return true;
    }

    private static bool Ready(string name)
    {
        var addon = RaptureAtkUnitManager.Instance()->GetAddonByName(name);
        return addon != null && addon->IsVisible;
    }

    private void Notify(string message)
    {
        log.Information($"[HuntingLog] {message}");
        chat.Print($"[Achievement Progress] {message}");
    }
}
