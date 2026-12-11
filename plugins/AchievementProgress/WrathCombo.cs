using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;

namespace AchievementProgress;

/// <summary>
/// Wrath Combo's lease-based IPC: register for a lease, switch Auto-Rotation on and make the current job ready for it,
/// then release the lease, which hands every setting back to the user.
/// </summary>
internal sealed class WrathCombo
{
    /// <summary>Mirror of Wrath Combo's SetResult; only used to read the call's outcome.</summary>
    private enum SetResult { IGNORED = -1, Okay = 0, OkayWorking = 1 }

    private readonly IDalamudPluginInterface pi;
    private readonly IPluginLog log;
    private readonly ICallGateSubscriber<string, string, Guid?> register;
    private readonly ICallGateSubscriber<Guid, bool, SetResult> setAutoRotation;
    private readonly ICallGateSubscriber<Guid, SetResult> setJobReady;
    private readonly ICallGateSubscriber<Guid, object> release;
    private Guid? lease;

    internal WrathCombo(IDalamudPluginInterface pi, IPluginLog log)
    {
        this.pi = pi;
        this.log = log;
        register = pi.GetIpcSubscriber<string, string, Guid?>("WrathCombo.RegisterForLease");
        setAutoRotation = pi.GetIpcSubscriber<Guid, bool, SetResult>("WrathCombo.SetAutoRotationState");
        setJobReady = pi.GetIpcSubscriber<Guid, SetResult>("WrathCombo.SetCurrentJobAutoRotationReady");
        release = pi.GetIpcSubscriber<Guid, object>("WrathCombo.ReleaseControl");
    }

    internal bool Loaded => pi.InstalledPlugins.Any(p => p.IsLoaded && string.Equals(p.InternalName, "WrathCombo", StringComparison.OrdinalIgnoreCase));

    /// <summary>Takes a lease and turns Auto-Rotation on for the current job.</summary>
    internal bool On(string user)
    {
        try
        {
            lease ??= register.InvokeFunc(pi.InternalName, user);
            if (lease is not { } id) { log.Warning("[Wrath] Lease refused; is Wrath Combo blocking this plugin?"); return false; }
            setAutoRotation.InvokeFunc(id, true);
            setJobReady.InvokeFunc(id);
            return true;
        }
        catch (Exception ex) { log.Warning(ex, "[Wrath] Could not switch Wrath Combo on."); return false; }
    }

    /// <summary>Releases the lease; Wrath Combo restores the user's own settings.</summary>
    internal void Off()
    {
        if (lease is not { } id) return;
        lease = null;
        try { release.InvokeAction(id); }
        catch (Exception ex) { log.Debug(ex, "[Wrath] Release failed."); }
    }
}
