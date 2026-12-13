using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using FFXIVClientStructs.FFXIV.Client.UI;

using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Event;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using System.Collections.Concurrent;

namespace RetainerPricer;

internal sealed unsafe class BoardProbe(IGameGui gui, IMarketBoard market, IChatGui chat,
    IClientState client, IObjectTable objects, ICondition conditions, Func<bool> busy)
{
    private readonly ConcurrentQueue<(long Run, uint Item)> replies = new();
    private long started;
    private long ready;
    private uint previous;
    private uint territory;
    private ulong player;
    private IMarketBoard.OfferingsReceivedDelegate? handler;

    private bool Idle() => client.IsLoggedIn && !gui.GameUiHidden &&
        objects.LocalPlayer is { IsDead: false } && conditions[ConditionFlag.NormalConditions] &&
        !conditions.AnyExcept(ConditionFlag.NormalConditions) && !busy();

    private bool Visible(string name)
    {
        var addon = (AtkUnitBase*)gui.GetAddonByName(name).Address;
        return addon != null && addon->IsVisible && addon->IsReady;
    }

    private volatile bool owned;
    private IPluginLog? diagnostic;

    private static readonly string[] Observed = ["ItemSearch", "ItemSearchResult", "SelectYesno"];

    public void Listen(IAddonLifecycle addons, IPluginLog log)
    {
        diagnostic = log;
        foreach (var name in Observed)
        {
            addons.RegisterListener(AddonEvent.PostSetup, name, Snapshot);
            addons.RegisterListener(AddonEvent.PreFinalize, name, Snapshot);
        }
    }

    public void Unlisten(IAddonLifecycle addons)
    {
        diagnostic = null;
        foreach (var name in Observed)
        {
            addons.UnregisterListener(AddonEvent.PostSetup, name, Snapshot);
            addons.UnregisterListener(AddonEvent.PreFinalize, name, Snapshot);
        }
    }

    private void Snapshot(AddonEvent stage, AddonArgs args)
    {
        if (diagnostic == null || !client.IsLoggedIn || conditions[ConditionFlag.BetweenAreas]) return;
        var board = (AddonItemSearch*)gui.GetAddonByName("ItemSearch").Address;
        if (args.AddonName == "SelectYesno" && (board == null || !Visible("ItemSearchResult"))) return;
        if (args.AddonName == "ItemSearchResult" && board == null && !owned) return;
        var agent = AgentItemSearch.Instance();
        var events = EventFramework.Instance();
        var mode = board != null && board->AtkUnitBase.IsReady ? board->Mode.ToString() : "unknown";
        var source = owned || handler != null ? "rpm" : "other";
        var tasks = events == null ? -1L : (long)events->EventSceneModule.TaskManager.Tasks.LongCount;
        diagnostic.Information("[BoardPurchase] {Stage} {Window} source={Source} mode={Mode} openerPresent={Opener} eventTasks={Tasks} item={Item}",
            stage, args.AddonName, source, mode, agent != null && agent->OpenerEventInterface != null,
            tasks, agent == null ? 0u : agent->ResultItemId);
    }
    public bool RemoteOpen => owned;
    private long closeDeadline;
    private bool sentResults, sentSearch, sentHide;
    private long fallbackAt;

    public void Command(string args)
    {
        if (args.Equals("close", StringComparison.OrdinalIgnoreCase))
        {
            if (closeDeadline != 0) return;
            if (!client.IsLoggedIn || objects.LocalPlayer == null || Blocked())
            {
                chat.Print("Finish any confirmation or retainer interaction before closing the board.");
                return;
            }
            if (!Visible("ItemSearch") && !Visible("ItemSearchResult"))
            {
                chat.Print("No market board window is open.");
                return;
            }
            // Explicit recovery also works for a window opened before the plugin updated.
            territory = client.TerritoryType;
            player = objects.LocalPlayer.GameObjectId;
            BeginClose();
        }
        else if (args.Length == 0) Start();
        else chat.Print("Use /rpm or /rpm close.");
    }

    private bool Blocked() => busy() || conditions[ConditionFlag.OccupiedSummoningBell] ||
        conditions[ConditionFlag.BetweenAreas] || conditions[ConditionFlag.BetweenAreas51] ||
        conditions[ConditionFlag.LoggingOut] || Visible("RetainerSell") || Visible("RetainerSellList") ||
        Visible("SelectYesno") || Visible("InputNumeric") || Visible("ItemSearchHistory");

    private void BeginClose()
    {
        Stop();
        owned = false;
        sentResults = sentSearch = sentHide = false;
        closeDeadline = Environment.TickCount64 + 3000;
    }

    private void CloseTick(long now)
    {
        var step = BoardEvidence.NextClose(Blocked() || now >= closeDeadline, Visible("ItemSearchResult"), Visible("ItemSearch"));
        if (step == BoardEvidence.CloseStep.Abort)
        {
            closeDeadline = 0;
            chat.Print("Could not confirm the board closed. Finish any dialog and retry /rpm close.");
            return;
        }
        // Reacquire each window on its own frame. Closing a child can invalidate its parent.
        if (step == BoardEvidence.CloseStep.Results)
        {
            if (!sentResults)
            {
                sentResults = true;
                ((AtkUnitBase*)gui.GetAddonByName("ItemSearchResult").Address)->Close(true);
            }
            return;
        }
        if (step == BoardEvidence.CloseStep.Search)
        {
            if (!sentSearch)
            {
                sentSearch = true;
                fallbackAt = now + 500;
                ((AtkUnitBase*)gui.GetAddonByName("ItemSearch").Address)->Close(true);
            }
            else if (!sentHide && now >= fallbackAt)
            {
                sentHide = true;
                var agent = AgentItemSearch.Instance();
                if (agent != null && agent->IsAgentActive()) agent->Hide();
            }
            return;
        }
        closeDeadline = 0;
        chat.Print("Market board closed.");
    }

    private void Start()
    {
        if (closeDeadline != 0 || owned || handler != null || !Idle() || Visible("ItemSearch") || Visible("ItemSearchResult"))
        {
            chat.Print("Board test requires an idle character with all market windows closed.");
            return;
        }
        var events = EventFramework.Instance();
        var agent = AgentItemSearch.Instance();
        if (events == null || events->EventSceneModule.TaskManager.Tasks.LongCount != 0 ||
            agent == null || agent->IsAgentActive() || !agent->IsActivatable())
        {
            chat.Print("Board test blocked by game state. No window requested.");
            return;
        }
        territory = client.TerritoryType;
        player = objects.LocalPlayer!.GameObjectId;
        previous = agent->ResultItemId;
        var run = started = Environment.TickCount64;
        ready = 0;
        handler = offers =>
        {
            var rows = offers.ItemListings;
            if (rows.Count > 0) replies.Enqueue((run, rows[0].ItemId));
        };
        market.OfferingsReceived += handler;
        agent->Show();
    }

    public void Tick()
    {
        if (handler == null && !owned && closeDeadline == 0) return;
        if (!client.IsLoggedIn || territory != client.TerritoryType || objects.LocalPlayer?.GameObjectId != player ||
            conditions[ConditionFlag.BetweenAreas] || conditions[ConditionFlag.BetweenAreas51] ||
            conditions[ConditionFlag.LoggingOut] || conditions[ConditionFlag.OccupiedSummoningBell])
        {
            owned = false;
            closeDeadline = 0;
            Stop();
            return;
        }
        if (closeDeadline != 0) { CloseTick(Environment.TickCount64); return; }
        if (owned && !Visible("ItemSearch"))
        {
            owned = false;
            Stop();
            if (Visible("ItemSearchResult") && !Blocked()) BeginClose();
            return;
        }
        if (handler == null) return;
        if (!client.IsLoggedIn || territory != client.TerritoryType || objects.LocalPlayer?.GameObjectId != player ||
            busy() || conditions[ConditionFlag.BoundByDuty] || conditions[ConditionFlag.BetweenAreas] ||
            conditions[ConditionFlag.InCombat]) { Stop("Test cancelled on state change."); return; }
        var now = Environment.TickCount64;
        var open = Visible("ItemSearch");
        if (ready == 0)
        {
            if (!open)
            {
                if (now - started >= 5000) Stop("No ready board window appeared.");
                return;
            }
            owned = true;
            ready = now;
            replies.Clear();
            chat.Print("Board test started. Search for a different common item and select it within 60 seconds.");
        }
        if (!open && !Visible("ItemSearchResult")) { Stop("Board test closed."); return; }
        if (now - ready >= 60000) { Stop("Inconclusive. No matching fresh listings."); return; }
        var agent = AgentItemSearch.Instance();
        if (agent == null || !Visible("ItemSearchResult")) return;
        while (replies.TryDequeue(out var reply))
            if (reply.Run == started && BoardEvidence.Matches(previous, agent->ResultItemId, reply.Item, now - ready))
            {
                Stop($"Received live listings for item {reply.Item}.");
                return;
            }
    }

    public void Stop(string? message = null)
    {
        if (handler != null) market.OfferingsReceived -= handler;
        handler = null;
        replies.Clear();
        if (message != null) chat.Print(message);
    }
}
