using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.UI;

namespace RetainerPricer;

/// <summary>
/// Takes the character to its Grand Company's Personnel Officer: Lifestream's /li gc gets it to the company,
/// vnavmesh covers the last steps. It targets the officer and leaves the conversation to the player.
/// </summary>
internal sealed unsafe class GrandCompanyTravel(IDalamudPluginInterface pi, IObjectTable objects, ITargetManager targets,
    ICondition condition, NativeMarketBridge bridge, WorkshopEntry walker, Func<bool> otherBusy)
{
    private bool lifestreamAsked, walking;
    private DateTimeOffset lastActivity;

    public bool IsRunning { get; private set; }
    public string Status { get; private set; } = "";

    public void Start()
    {
        if (IsRunning) return;
        if (otherBusy()) { Status = "Finish other Retainer Pricer operations first."; return; }
        if (condition[ConditionFlag.InCombat] || condition[ConditionFlag.BoundByDuty]) { Status = "Leave combat and duties first."; return; }
        try
        {
            if (pi.GetIpcSubscriber<bool>("vnavmesh.Path.IsRunning").InvokeFunc()) { Status = "Stop the current navigation path first."; return; }
            if (pi.GetIpcSubscriber<bool>("Lifestream.IsBusy").InvokeFunc()) { Status = "Lifestream is busy. Wait for it to finish first."; return; }
            walker.Reset();
            lifestreamAsked = walking = false;
            // An officer already in sight needs no teleport.
            if (Officer() is null)
            {
                pi.GetIpcSubscriber<string, object>("Lifestream.ExecuteCommand").InvokeAction("gc");
                lifestreamAsked = true;
            }
        }
        catch (Dalamud.Plugin.Ipc.Exceptions.IpcNotReadyError) { Status = "Install and enable Lifestream and vnavmesh first."; return; }
        lastActivity = DateTimeOffset.UtcNow;
        IsRunning = true;
        Status = lifestreamAsked ? "Lifestream is taking you to your Grand Company..." : "Walking to the Personnel Officer...";
    }

    public void Stop(string reason)
    {
        if (!IsRunning) return;
        IsRunning = false;
        walker.Stop();
        if (lifestreamAsked && !walking)
            try
            {
                if (pi.GetIpcSubscriber<bool>("Lifestream.IsBusy").InvokeFunc())
                    pi.GetIpcSubscriber<object>("Lifestream.Abort").InvokeAction();
            }
            catch (Exception ex) { bridge.LogAutomationDiagnostic($"Lifestream could not be stopped: {ex.Message}"); }
        Status = reason;
    }

    public void Update()
    {
        if (!IsRunning) return;
        var now = DateTimeOffset.UtcNow;
        if (otherBusy()) { Stop("Travel stopped: another operation started."); return; }
        if (condition[ConditionFlag.BetweenAreas] || condition[ConditionFlag.BetweenAreas51] || condition[ConditionFlag.Casting])
        {
            lastActivity = now;
            walker.Waiting(now);
            return;
        }
        if (objects.LocalPlayer is null) return;
        try
        {
            if (!walking)
            {
                // Lifestream walks part of the way itself: let it finish before taking over.
                if (lifestreamAsked && pi.GetIpcSubscriber<bool>("Lifestream.IsBusy").InvokeFunc()) { lastActivity = now; return; }
                if (lifestreamAsked && now - lastActivity < TimeSpan.FromSeconds(3)) return;
                if (Officer() is null)
                {
                    if (now - lastActivity > TimeSpan.FromSeconds(15)) Stop("The Personnel Officer was not found after travelling.");
                    return;
                }
                walking = true;
            }
            if (Officer() is not { } officer) { Stop("The Personnel Officer is no longer in sight."); return; }
            if (walker.WalkTowards(officer, now, "Walking to the Personnel Officer...", out var failure))
            {
                targets.Target = officer;
                Stop("Arrived at your Personnel Officer.");
            }
            else if (failure is not null) Stop($"Travel stopped: {failure}.");
            else Status = "Walking to the Personnel Officer...";
        }
        catch (Dalamud.Plugin.Ipc.Exceptions.IpcNotReadyError) { Stop("Travel stopped: Lifestream or vnavmesh is no longer available."); }
    }

    /// <summary>Your Personnel Officer when it is in sight, for drawing a guide beside it.</summary>
    public IGameObject? OfficerInSight => Officer();

    /// <summary>True when the officer is close enough to talk to.</summary>
    public bool OfficerNearby(float yalms = 12f) =>
        Officer() is { } officer && objects.LocalPlayer is { } me && System.Numerics.Vector3.Distance(officer.Position, me.Position) <= yalms;

    private IGameObject? Officer()
    {
        var player = PlayerState.Instance();
        if (player == null) return null;
        var id = player->GrandCompany switch { 1 => 1002388u, 2 => 1002394u, 3 => 1002391u, _ => 0u };
        return id == 0 ? null : objects.FirstOrDefault(candidate =>
            candidate.ObjectKind == ObjectKind.EventNpc && candidate.BaseId == id && candidate.IsTargetable);
    }
}
