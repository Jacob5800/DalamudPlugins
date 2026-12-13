using Dalamud.Game.ClientState.Conditions;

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

    public void Start()
    {
        if (handler != null || !Idle() || Visible("ItemSearch") || Visible("ItemSearchResult"))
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
