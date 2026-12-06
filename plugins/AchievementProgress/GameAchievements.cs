using System.Collections.Concurrent;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using AchievementState = FFXIVClientStructs.FFXIV.Client.Game.UI.Achievement.AchievementState;
using NearSlot = FFXIVClientStructs.FFXIV.Client.Game.UI.Achievement.NearCompletionAchievementSlot;

namespace AchievementProgress;

public readonly record struct ProgressReply(uint Id, uint Current, uint Max);

/// <summary>
/// Wrapper over the client's Achievement state. Call members from the framework thread.
/// Progress replies are captured by hooking ReceiveAchievementProgress, so replies to requests
/// made by the game's own Achievements window are recorded too. If the hook cannot be created,
/// the client's last-reply fields are polled instead.
/// </summary>
internal sealed unsafe class GameAchievements : IDisposable
{
    private const NearSlot Slot = NearSlot.AchievementAddon;

    private readonly Hook<Achievement.Delegates.ReceiveAchievementProgress>? receiveHook;
    private readonly ConcurrentQueue<ProgressReply> replies = new();
    private ProgressReply lastPolled;

    public GameAchievements(IGameInteropProvider interop, IPluginLog log)
    {
        try
        {
            receiveHook = interop.HookFromAddress<Achievement.Delegates.ReceiveAchievementProgress>(
                (nint)Achievement.MemberFunctionPointers.ReceiveAchievementProgress, ReceiveDetour);
            receiveHook.Enable();
        }
        catch (Exception ex)
        {
            receiveHook = null;
            log.Warning(ex, "Could not hook achievement progress replies; reading the client's last reply instead.");
        }
    }

    public bool Hooked => receiveHook is not null;

    private static Achievement* Instance => Achievement.Instance();

    public bool CompletedLoaded => Instance != null && Instance->IsLoaded();

    public string CompletedState => Instance == null ? "unavailable" : Describe(Instance->State);

    public string NearState => Instance == null ? "unavailable" : Describe(Instance->GetNearCompletionAchievementState(Slot));

    public bool NearLoaded => Instance != null && Instance->GetNearCompletionAchievementState(Slot) == AchievementState.Loaded;

    public bool IsComplete(uint id) => CompletedLoaded && Instance->IsComplete((int)id);

    public bool IsNearCompletion(uint id) => NearLoaded && Instance->IsNearCompletionAchievement(Slot, id);

    /// <summary>Asks the server for the completion list and the near-completion list when they are not loaded yet.</summary>
    public void RequestLists()
    {
        var a = Instance;
        if (a == null) return;
        if (a->State == AchievementState.Invalid) a->RequestCompletedAchievements();
        if (a->GetNearCompletionAchievementState(Slot) == AchievementState.Invalid) a->RequestNearCompletionAchievementSlot(Slot);
    }

    public void RequestProgress(uint id)
    {
        var a = Instance;
        if (a != null) a->RequestAchievementProgress(id);
    }

    /// <summary>Opens the game's Achievements window on this achievement.</summary>
    public bool OpenInGame(uint id)
    {
        var agent = AgentAchievement.Instance();
        if (agent == null) return false;
        agent->OpenById(id);
        return true;
    }

    /// <summary>Replies received since the last call.</summary>
    public IEnumerable<ProgressReply> DrainReplies()
    {
        if (receiveHook is null) PollLastReply();
        while (replies.TryDequeue(out var reply)) yield return reply;
    }

    private void PollLastReply()
    {
        var a = Instance;
        if (a == null || a->ProgressRequestState != AchievementState.Loaded || a->ProgressAchievementId == 0) return;
        var reply = new ProgressReply(a->ProgressAchievementId, a->ProgressCurrent, a->ProgressMax);
        if (reply == lastPolled) return;
        lastPolled = reply;
        replies.Enqueue(reply);
    }

    private void ReceiveDetour(Achievement* achievement, uint id, uint current, uint max)
    {
        try
        {
            if (id != 0) replies.Enqueue(new ProgressReply(id, current, max));
        }
        catch
        {
            // Never let a recording failure break the game's own handling.
        }

        receiveHook!.Original(achievement, id, current, max);
    }

    private static string Describe(AchievementState state) => state switch
    {
        AchievementState.Loaded => "loaded",
        AchievementState.Requested => "waiting for server",
        _ => "not loaded",
    };

    public void Dispose() => receiveHook?.Dispose();
}
