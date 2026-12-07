using System.Numerics;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace AchievementProgress;

/// <summary>A turn-in (tradecraft/fieldcraft) leve that a recorded levemete offers.</summary>
internal sealed record LeveOption(uint LeveId, string Name, uint Level, uint ItemId, string ItemName, int ItemCount, int Repeats);

/// <summary>A levemete or client NPC recorded from the player's target.</summary>
public sealed class LeveNpc
{
    public uint DataId { get; set; }
    public string Name { get; set; } = string.Empty;
    public uint Territory { get; set; }
    public float X { get; set; }
    public float Y { get; set; }
    public float Z { get; set; }
    internal Vector3 Position => new(X, Y, Z);
}

/// <summary>
/// Repeats one item turn-in leve: walk to the levemete, accept the leve, walk to the client, hand the items
/// over, complete it, and start again while allowances and items last. Movement uses vnavmesh; dialogue text
/// is advanced by TextAdvance. Every step has a timeout and stops the farmer instead of retrying forever.
/// </summary>
internal sealed unsafe class Levefarmer : IDisposable
{
    private enum Step { Idle, GoLevemete, TalkLevemete, AcceptLeve, CloseLevemete, GoClient, TalkClient, HandOver, Finish }

    private const float InteractRange = 4.5f;
    private static readonly TimeSpan StepTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan WalkTimeout = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan ActionGap = TimeSpan.FromMilliseconds(600);

    private readonly IDalamudPluginInterface pi;
    private readonly IDataManager data;
    private readonly IObjectTable objects;
    private readonly IClientState clientState;
    private readonly IPluginLog log;
    private readonly ICallGateSubscriber<Vector3, bool, bool> navMoveTo;
    private readonly ICallGateSubscriber<bool> navPathRunning;
    private readonly ICallGateSubscriber<bool> navPathfinding;
    private readonly ICallGateSubscriber<object> navStop;

    private Step step = Step.Idle;
    private DateTime stepStarted;
    private DateTime nextAction;
    private bool walkIssued;
    private int completed;
    private uint cachedFor;
    private List<LeveOption> cachedLeves = [];

    internal Levefarmer(IDalamudPluginInterface pi, IDataManager data, IObjectTable objects, IClientState clientState, IPluginLog log)
    {
        this.pi = pi;
        this.data = data;
        this.objects = objects;
        this.clientState = clientState;
        this.log = log;
        navMoveTo = pi.GetIpcSubscriber<Vector3, bool, bool>("vnavmesh.SimpleMove.PathfindAndMoveTo");
        navPathRunning = pi.GetIpcSubscriber<bool>("vnavmesh.Path.IsRunning");
        navPathfinding = pi.GetIpcSubscriber<bool>("vnavmesh.Nav.PathfindInProgress");
        navStop = pi.GetIpcSubscriber<object>("vnavmesh.Path.Stop");
    }

    internal bool Running => step != Step.Idle;
    internal string Status { get; private set; } = "Stopped.";
    internal int Completed => completed;

    internal bool HasPlugin(string internalName) =>
        pi.InstalledPlugins.Any(p => p.IsLoaded && string.Equals(p.InternalName, internalName, StringComparison.OrdinalIgnoreCase));

    internal bool HasVnavmesh => HasPlugin("vnavmesh");
    internal bool HasTextAdvance => HasPlugin("TextAdvance");

    internal static int RemainingAllowances()
    {
        var qm = QuestManager.Instance();
        return qm == null ? 0 : qm->NumLeveAllowances;
    }

    internal static bool IsLeveActive(uint leveId)
    {
        var qm = QuestManager.Instance();
        if (qm == null) return false;
        foreach (var leve in qm->LeveQuests)
            if (leve.LeveId == leveId) return true;
        return false;
    }

    internal static int ItemCount(uint itemId)
    {
        var inv = InventoryManager.Instance();
        return inv == null ? 0 : inv->GetInventoryItemCount(itemId) + inv->GetInventoryItemCount(itemId, true);
    }

    internal LeveNpc? RecordTarget()
    {
        var target = objects.LocalPlayer?.TargetObject;
        if (target is null || target.ObjectKind != Dalamud.Game.ClientState.Objects.Enums.ObjectKind.EventNpc) return null;
        return new LeveNpc
        {
            DataId = target.BaseId,
            Name = target.Name.TextValue,
            Territory = clientState.TerritoryType,
            X = target.Position.X,
            Y = target.Position.Y,
            Z = target.Position.Z,
        };
    }

    /// <summary>Item turn-in leves offered by this levemete (matched through each leve's levemete Level row).</summary>
    internal List<LeveOption> LevesFor(uint levemeteDataId)
    {
        if (levemeteDataId == cachedFor) return cachedLeves;
        var result = new List<LeveOption>();
        cachedFor = levemeteDataId;
        cachedLeves = result;
        if (levemeteDataId == 0) return result;
        var craftLeves = data.GetExcelSheet<CraftLeve>();
        foreach (var leve in data.GetExcelSheet<Leve>())
        {
            if (leve.LevelLevemete.ValueNullable is not { } level || level.Object.RowId != levemeteDataId) continue;
            if (!craftLeves.TryGetRow(leve.DataId.RowId, out var craft)) continue;
            var item = craft.Item[0];
            if (item.RowId == 0) continue;
            result.Add(new LeveOption(leve.RowId, leve.Name.ExtractText(), leve.ClassJobLevel, item.RowId,
                item.ValueNullable?.Name.ExtractText() ?? $"Item {item.RowId}", Math.Max(1, (int)craft.ItemCount[0]), craft.Repeats + 1));
        }
        result.Sort((a, b) => a.Level != b.Level ? a.Level.CompareTo(b.Level) : string.CompareOrdinal(a.Name, b.Name));
        return result;
    }

    internal void Start(Configuration config)
    {
        if (!HasVnavmesh) { Status = "vnavmesh is not loaded."; return; }
        if (config.LevemeteNpc is null || config.ClientNpc is null || config.LeveId == 0) { Status = "Record the levemete and client, and pick a leve."; return; }
        completed = 0;
        Enter(Step.GoLevemete);
        Status = "Starting.";
    }

    internal void Stop(string reason)
    {
        if (step != Step.Idle) StopWalking();
        step = Step.Idle;
        Status = reason;
    }

    public void Dispose() => Stop("Stopped.");

    private void Enter(Step next)
    {
        step = next;
        stepStarted = DateTime.UtcNow;
        walkIssued = false;
    }

    private void StopWalking()
    {
        try { if (HasVnavmesh) navStop.InvokeAction(); } catch (Exception ex) { log.Debug(ex, "vnavmesh stop failed."); }
    }

    internal void Update(Configuration config)
    {
        if (step == Step.Idle) return;
        if (!config.LevefarmerEnabled) { Stop("Levefarmer switched off."); return; }
        if (config.LevemeteNpc is not { } levemete || config.ClientNpc is not { } client) { Stop("Levemete or client is not set."); return; }
        if (objects.LocalPlayer is null) { Stop("Not logged in."); return; }

        var now = DateTime.UtcNow;
        var timeout = step is Step.GoLevemete or Step.GoClient ? WalkTimeout : StepTimeout;
        if (now - stepStarted > timeout) { Stop($"Stopped: '{step}' took too long."); return; }
        if (now < nextAction) return;

        var option = LevesFor(levemete.DataId).FirstOrDefault(o => o.LeveId == config.LeveId);
        if (option is null) { Stop("The chosen leve is not offered by this levemete."); return; }

        switch (step)
        {
            case Step.GoLevemete:
                if (IsLeveActive(option.LeveId)) { Enter(Step.GoClient); break; }
                if (config.StopAfter > 0 && completed >= config.StopAfter) { Stop($"Done: {completed} turn-in(s)."); break; }
                if (RemainingAllowances() <= 0) { Stop($"Out of leve allowances after {completed} turn-in(s)."); break; }
                if (ItemCount(option.ItemId) < option.ItemCount * option.Repeats) { Stop($"Not enough {option.ItemName} after {completed} turn-in(s)."); break; }
                if (WalkTo(levemete)) Enter(Step.TalkLevemete);
                break;

            case Step.TalkLevemete:
                if (AddonReady("GuildLeve")) { Enter(Step.AcceptLeve); break; }
                if (AddonReady("SelectString")) { PickMenu(config.LevemeteMenuText); break; }
                Interact(levemete);
                break;

            case Step.AcceptLeve:
                if (IsLeveActive(option.LeveId)) { Enter(Step.CloseLevemete); break; }
                if (AddonReady("SelectYesNo")) { Callback("SelectYesNo", 0); break; }
                if (Addon("GuildLeve") is var guildLeve && guildLeve != null && guildLeve->IsVisible)
                {
                    var values = stackalloc AtkValue[2];
                    values[0].SetInt(3);
                    values[1].SetUInt(option.LeveId);
                    guildLeve->FireCallback(2, values);
                    Status = $"Accepting {option.Name}.";
                    nextAction = now + ActionGap * 2;
                }
                break;

            case Step.CloseLevemete:
                if (CloseIfOpen("GuildLeve") || CloseIfOpen("SelectString")) break;
                Enter(Step.GoClient);
                break;

            case Step.GoClient:
                if (!IsLeveActive(option.LeveId)) { Enter(Step.GoLevemete); break; }
                if (WalkTo(client)) Enter(Step.TalkClient);
                break;

            case Step.TalkClient:
                if (AddonReady("Request")) { Enter(Step.HandOver); break; }
                if (AddonReady("SelectYesNo")) { Callback("SelectYesNo", 0); break; }
                if (AddonReady("SelectIconString")) { Callback("SelectIconString", 0); break; }
                if (AddonReady("SelectString")) { PickMenu(option.Name); break; }
                if (AddonReady("JournalResult")) { Enter(Step.Finish); break; }
                if (!IsLeveActive(option.LeveId)) { completed++; Enter(Step.GoLevemete); break; }
                if (!AddonReady("Talk")) Interact(client);
                break;

            case Step.HandOver:
                if (AddonReady("Request")) { Callback("Request", 0); Status = $"Handing over {option.ItemName}."; break; }
                if (AddonReady("SelectYesNo")) { Callback("SelectYesNo", 0); break; }
                Enter(AddonReady("JournalResult") ? Step.Finish : Step.TalkClient);
                break;

            case Step.Finish:
                if (AddonReady("JournalResult")) { Callback("JournalResult", 0); break; }
                if (IsLeveActive(option.LeveId)) { Enter(Step.TalkClient); break; }
                completed++;
                Status = $"Completed {completed} turn-in(s).";
                Enter(Step.GoLevemete);
                break;
        }
    }

    private bool WalkTo(LeveNpc npc)
    {
        if (clientState.TerritoryType != npc.Territory) { Stop($"Go to {npc.Name}'s zone first; the farmer does not teleport."); return false; }
        var player = objects.LocalPlayer!;
        if (Vector3.Distance(player.Position, npc.Position) <= InteractRange)
        {
            if (walkIssued) StopWalking();
            return true;
        }
        if (walkIssued && (navPathRunning.InvokeFunc() || navPathfinding.InvokeFunc())) return false;
        Status = $"Walking to {npc.Name}.";
        navMoveTo.InvokeFunc(npc.Position, false);
        walkIssued = true;
        nextAction = DateTime.UtcNow + ActionGap * 2;
        return false;
    }

    private void Interact(LeveNpc npc)
    {
        var target = objects.FirstOrDefault(o => o.BaseId == npc.DataId && o.IsTargetable);
        if (target is null) { Stop($"{npc.Name} is not nearby."); return; }
        TargetSystem.Instance()->InteractWithObject((GameObjectStruct*)target.Address, true);
        Status = $"Talking to {npc.Name}.";
        nextAction = DateTime.UtcNow + ActionGap * 2;
    }

    private void PickMenu(string text)
    {
        var addon = (AddonSelectString*)Addon("SelectString");
        if (addon == null) return;
        var menu = addon->PopupMenu.PopupMenu;
        for (var i = 0; i < menu.EntryCount; i++)
        {
            var entry = menu.EntryNames[i].ToString();
            if (!string.IsNullOrEmpty(text) && entry.Contains(text, StringComparison.OrdinalIgnoreCase))
            {
                Callback("SelectString", i);
                return;
            }
        }
        Stop($"No menu entry contains '{text}'.");
    }

    private static AtkUnitBase* Addon(string name) => RaptureAtkUnitManager.Instance()->GetAddonByName(name);

    private static bool AddonReady(string name)
    {
        var addon = Addon(name);
        return addon != null && addon->IsVisible && addon->IsReady;
    }

    private void Callback(string name, int value)
    {
        var addon = Addon(name);
        if (addon == null) return;
        addon->FireCallbackInt(value);
        nextAction = DateTime.UtcNow + ActionGap;
    }

    private bool CloseIfOpen(string name)
    {
        var addon = Addon(name);
        if (addon == null || !addon->IsVisible) return false;
        addon->Close(true);
        nextAction = DateTime.UtcNow + ActionGap;
        return true;
    }
}
