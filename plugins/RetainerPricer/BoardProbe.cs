using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using FFXIVClientStructs.FFXIV.Client.UI;

using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Event;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using FFXIVClientStructs.FFXIV.Client.UI.Info;

namespace RetainerPricer;

internal sealed unsafe partial class BoardProbe(IGameGui gui, IMarketBoard market, IChatGui chat,
    IClientState client, IObjectTable objects, ICondition conditions, ITargetManager targets, IToastGui toasts, Func<bool> busy)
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
    private long? dialogInput;
    private string? dialogSource;
    private string? sessionSource;

    private static readonly string[] Observed = ["ItemSearch", "ItemSearchResult", "SelectYesno"];

    public void Listen(IAddonLifecycle addons, IPluginLog log)
    {
        diagnostic = log;
        addons.RegisterListener(AddonEvent.PreReceiveEvent, "ItemSearchResult", OnResultInput);
        addons.RegisterListener(AddonEvent.PreReceiveEvent, "SelectYesno", OnDialogInput);
        toasts.ErrorToast += OnError;
        market.ItemPurchased += OnBought;
        foreach (var name in Observed)
        {
            addons.RegisterListener(AddonEvent.PostSetup, name, Snapshot);
            addons.RegisterListener(AddonEvent.PreFinalize, name, Snapshot);
        }
    }

    public void Unlisten(IAddonLifecycle addons)
    {
        diagnostic = null;
        addons.UnregisterListener(AddonEvent.PreReceiveEvent, "ItemSearchResult", OnResultInput);
        addons.UnregisterListener(AddonEvent.PreReceiveEvent, "SelectYesno", OnDialogInput);
        toasts.ErrorToast -= OnError;
        market.ItemPurchased -= OnBought;
        foreach (var name in Observed)
        {
            addons.UnregisterListener(AddonEvent.PostSetup, name, Snapshot);
            addons.UnregisterListener(AddonEvent.PreFinalize, name, Snapshot);
        }
    }

    private void OnDialogInput(AddonEvent stage, AddonArgs args)
    {
        if (dialogSource == null || args is not AddonReceiveEventArgs input ||
            (AtkEventType)input.AtkEventType != AtkEventType.ButtonClick ||
            !Visible("ItemSearch") || !Visible("ItemSearchResult")) return;
        dialogInput = Environment.TickCount64;
        diagnostic?.Information("[BoardPurchase] SelectYesno button source={Source} param={Param}",
            dialogSource, input.EventParam);
        if (probe) diagnostic?.Information("[BoardPurchase] keepopen yes chain source={Source}: {Chain}", dialogSource, GameCallChain());
        Snapshot(stage, args);
        // On a remote board the native Yes path never sends the request (it needs a board interaction),
        // so send the listing the game staged for this confirmation ourselves.
        if (dialogSource == "rpm" && owned && input.EventParam == 0)
        {
            RemoteBuy();
            // The native Yes path waits for a board interaction that never comes and leaves the window stuck.
            // Hand the game a No instead so the dialog closes normally; the purchase was already sent above.
            input.EventParam = 1;
        }
    }

    private void RemoteBuy()
    {
        var info = InfoModule.Instance();
        var proxy = info == null ? null : (InfoProxyItemSearch*)info->GetInfoProxyById(InfoProxyId.ItemSearch);
        var agent = AgentItemSearch.Instance();
        // The game does not stage the clicked row on a remote board; take it from the agent's selected result.
        var index = agent == null ? uint.MaxValue : agent->ResultSelectedIndex;
        if (proxy == null || agent == null || index >= Math.Min(proxy->ListingCount, 100u))
        {
            diagnostic?.Warning("[BoardPurchase] Remote buy skipped: selected index {Index} out of range.", index);
            chat.Print("Remote buy: could not find the selected listing. Nothing was bought.");
            return;
        }
        ref var row = ref proxy->Listings[(int)index];
        var searched = agent->ResultItemId % 1000000;
        if (row.ListingId == 0 || row.ItemId % 1000000 != searched)
        {
            diagnostic?.Warning("[BoardPurchase] Remote buy skipped: row item {Row} != searched {Searched} (index {Index}).",
                row.ItemId, searched, index);
            chat.Print("Remote buy: the selected listing did not match the item. Nothing was bought.");
            return;
        }
        if (!proxy->SetLastPurchasedItem((MarketBoardListing*)Unsafe.AsPointer(ref row)))
        {
            chat.Print("Remote buy: the game rejected the listing. Nothing was bought.");
            return;
        }
        ref var staged = ref proxy->LastPurchasedMarketboardItem;
        var sent = proxy->SendPurchaseRequestPacket();
        diagnostic?.Information("[BoardPurchase] Remote buy item={Item} qty={Qty} unit={Unit} tax={Tax} sent={Sent}",
            staged.ItemId, staged.Quantity, staged.UnitPrice, staged.TotalTax, sent);
        if (!sent) chat.Print("Remote buy: the game did not send the purchase. Use /rpm close.");
        // The results window hangs after the purchase reply on a remote board; close it for the user shortly after.
        else
        {
            var result = (AddonItemSearchResult*)gui.GetAddonByName("ItemSearchResult").Address;
            refresh = keepOpen && result != null && result->Results != null
                ? new BoardRefresh(searched, staged.Quantity, result->Results->FirstVisibleItemIndex) : null;
            remoteBuyAnswered = false;
            remoteBuyAt = Environment.TickCount64;
            if (probe) LogResultState("at send");
        }
    }

    private volatile BoardRefresh? refresh;
    private long remoteBuyAt;
    private volatile bool remoteBuyAnswered;

    // The purchase reply (success or error) arrives in roughly 0.2-0.5 s; close as soon as it does.
    private void OnBought(Dalamud.Game.Network.Structures.IMarketBoardPurchase purchase)
    {
        // keepopen probe: also diff normal-board purchases, to compare with the remote board.
        if (probe && yesSnapshot != null) keepOpenBought = true;
        if (remoteBuyAt == 0) return;
        refresh?.Reply(purchase.CatalogId, purchase.ItemQuantity);
        remoteBuyAnswered = true;
    }

    // Experiment (/rpm keepopen): refresh remote results once. Normal boards only log which bytes of the
    // item-search agent and the results window changed between the confirmation and 1.5 s after the reply.
    // Running it on a normal board and on /rpm shows which state the remote board never gets back.
    // (0.5.4.115 also called ProcessPurchaseResponse; the game already runs it remotely, so that removed a second row.)
    // On by default since 0.5.4.127 (confirmed in game 14-12-2026). /rpm keepopen turns it off for the session;
    // /rpm debug turns on the research logging (call chains, byte diffs, input samples).
    private bool keepOpen = true;
    private bool probe;
    private volatile bool keepOpenBought;
    private long keepOpenCheckAt;
    private byte[]? yesSnapshot;
    private string yesSource = "";

    private void KeepOpenAfterBuy()
    {
        LogResultState("reply");
        keepOpenCheckAt = Environment.TickCount64;
    }

    private const int ResultsBytes = 0x400;

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern ushort RtlCaptureStackBackTrace(uint skip, uint count, nint* frames, nint hash);

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern void GetCurrentThreadStackLimits(out nint low, out nint high);

    // keepopen probe: game-module return addresses (as offsets) on the current thread, to map the native Yes path.
    public static string GameCallChain()
    {
        var module = System.Diagnostics.Process.GetCurrentProcess().MainModule;
        if (module == null) return "no module";
        var start = (nint)module.BaseAddress;
        var end = start + module.ModuleMemorySize;
        var frames = stackalloc nint[62];
        var count = RtlCaptureStackBackTrace(0, 62, frames, 0);
        var parts = new List<string>();
        for (var i = 0; i < count; i++)
            if (frames[i] >= start && frames[i] < end) parts.Add($"+{frames[i] - start:X}");
        // The walk can stop at hook trampolines without unwind data; also scan the raw stack for values that
        // point just after a call instruction in the game module.
        var scan = new List<string>();
        nint marker = 0;
        var sp = (nint*)&marker;
        GetCurrentThreadStackLimits(out _, out var high);
        for (var i = 0; i < 0x1000 && scan.Count < 40 && (nint)(sp + i + 1) <= high; i++)
        {
            var v = sp[i];
            if (v < start + 0x1000 || v >= end) continue;
            var p = (byte*)v;
            var isCall = p[-5] == 0xE8 || (p[-2] == 0xFF && (p[-1] & 0x38) == 0x10) ||
                (p[-3] == 0xFF && (p[-2] & 0x38) == 0x10) || (p[-6] == 0xFF && (p[-5] & 0x38) == 0x10);
            if (isCall) scan.Add($"+{v - start:X}");
        }
        return $"walk[{string.Join(" ", parts)}] scan[{string.Join(" ", scan)}]";
    }

    public bool Probe => probe;

    private byte[]? TakeSnapshot()
    {
        var agent = AgentItemSearch.Instance();
        var results = (byte*)gui.GetAddonByName("ItemSearchResult").Address;
        if (agent == null || results == null) return null;
        var size = sizeof(AgentItemSearch);
        var bytes = new byte[size + ResultsBytes];
        new ReadOnlySpan<byte>(agent, size).CopyTo(bytes);
        new ReadOnlySpan<byte>(results, ResultsBytes).CopyTo(bytes.AsSpan(size));
        return bytes;
    }

    private void LogSnapshotDiff()
    {
        var before = yesSnapshot;
        yesSnapshot = null;
        var after = TakeSnapshot();
        if (before == null || after == null || before.Length != after.Length)
        {
            diagnostic?.Information("[BoardPurchase] keepopen diff skipped (results window gone).");
            return;
        }
        var agentSize = sizeof(AgentItemSearch);
        var parts = new List<string>();
        for (var i = 0; i + 4 <= before.Length && parts.Count < 120; i += 4)
        {
            var a = BitConverter.ToUInt32(before, i);
            var b = BitConverter.ToUInt32(after, i);
            if (a == b) continue;
            parts.Add(i < agentSize ? $"A+{i:X}:{a:X}>{b:X}" : $"R+{i - agentSize:X}:{a:X}>{b:X}");
        }
        diagnostic?.Information("[BoardPurchase] keepopen diff source={Source} changes={Count}: {Diff}",
            yesSource, parts.Count, string.Join(" ", parts));
    }

    private void LogResultState(string when)
    {
        LogControls(when);
        var proxy = (InfoProxyItemSearch*)InfoModule.Instance()->GetInfoProxyById(InfoProxyId.ItemSearch);
        var agent = AgentItemSearch.Instance();
        var results = (AtkUnitBase*)gui.GetAddonByName("ItemSearchResult").Address;
        diagnostic?.Information("[BoardPurchase] keepopen {When}: waitingListings={Wait} listings={Count} staged={Staged} pushPending={Push} resultsVisible={Vis} resultsReady={Ready} blocked={Blocked}",
            when, proxy != null && proxy->WaitingForListings, proxy == null ? 0 : proxy->ListingCount,
            proxy != null && proxy->LastPurchasedMarketboardItem.Present, agent != null && agent->IsItemPushPending,
            results != null && results->IsVisible, results != null && results->IsReady, Blocked());
    }

    private void OnError(ref Dalamud.Game.Text.SeStringHandling.SeString message, ref bool isHandled)
    {
        var now = Environment.TickCount64;
        if (dialogInput is not long at || !PurchaseTrace.InErrorWindow(at, now)) return;
        if (remoteBuyAt != 0) { refresh = null; remoteBuyAnswered = true; }
        diagnostic?.Information("[BoardPurchase] Error toast near dialog input +{Ms}ms text={Text}",
            now - at, PurchaseTrace.ErrorText(message.TextValue));
    }

    private static string Describe(Dalamud.Game.ClientState.Objects.Types.IGameObject? obj) =>
        obj == null ? "none" : $"{obj.ObjectKind}/{obj.BaseId}";

    private void Snapshot(AddonEvent stage, AddonArgs args)
    {
        if (args.AddonName == "ItemSearchResult" && refresh is { } pending &&
            ((stage == AddonEvent.PreFinalize && !pending.AcceptFinalize(args.Addon.Address)) ||
             (stage == AddonEvent.PostSetup && !pending.AcceptSetup())))
        {
            refresh = null;
            remoteBuyAt = 0;
        }
        if (stage == AddonEvent.PreFinalize && args.AddonName == "ItemSearch")
        {
            refresh = null;
            remoteBuyAt = 0;
        }
        if (args.AddonName == "SelectYesno" && stage == AddonEvent.PreFinalize) dialogSource = null;
        if (diagnostic == null || !client.IsLoggedIn || conditions[ConditionFlag.BetweenAreas]) return;
        var board = (AddonItemSearch*)gui.GetAddonByName("ItemSearch").Address;
        if (args.AddonName == "SelectYesno" && (board == null || !Visible("ItemSearchResult"))) return;
        if (args.AddonName == "ItemSearchResult" && board == null && !owned) return;
        var agent = AgentItemSearch.Instance();
        var events = EventFramework.Instance();
        var mode = board != null && board->AtkUnitBase.IsReady ? board->Mode.ToString() : "unknown";
        if (args.AddonName == "ItemSearch" && stage == AddonEvent.PostSetup)
        {
            sessionSource = owned || handler != null ? "rpm" : "other";
            dialogInput = null;
        }
        var source = sessionSource ?? (owned || handler != null ? "rpm" : "other");
        if (args.AddonName == "ItemSearchResult")
        {
            lastHover = null;
            inputSession = stage == AddonEvent.PostSetup ? source : null;
            sampleNextFrame = inputSession != null && probe;
        }
        if (args.AddonName == "ItemSearch" && stage == AddonEvent.PreFinalize) inputSession = null;
        if (probe && args.AddonName == "SelectYesno") LogControls(stage.ToString());
        if (args.AddonName == "SelectYesno" && stage == AddonEvent.PostSetup)
        {
            dialogSource = source;
            dialogInput = null;
            if (probe) { yesSnapshot = TakeSnapshot(); yesSource = source; keepOpenBought = false; }
        }
        if (args.AddonName == "ItemSearch" && stage == AddonEvent.PreFinalize)
        {
            sessionSource = null;
            dialogSource = null;
            dialogInput = null;
        }
        var tasks = events == null ? -1L : (long)events->EventSceneModule.TaskManager.Tasks.LongCount;
        diagnostic.Information("[BoardPurchase] {Stage} {Window} source={Source} mode={Mode} openerPresent={Opener} eventTasks={Tasks} item={Item}",
            stage, args.AddonName, source, mode, agent != null && agent->OpenerEventInterface != null,
            tasks, agent == null ? 0u : agent->ResultItemId);
        var sceneId = events == null ? 0UL : (ulong)events->SceneGameObjectId;
        var scene = sceneId is 0 or 0xE0000000 ? "none" :
            objects.SearchById(sceneId) is { } obj ? Describe(obj) : "unresolved";
        diagnostic.Information("[BoardPurchase] flags={Flags} selected={Selected} soft={Soft} scene={Scene}",
            string.Join(",", conditions.AsReadOnlySet().Order()), Describe(targets.Target), Describe(targets.SoftTarget), scene);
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
        else if (args.Equals("buytest", StringComparison.OrdinalIgnoreCase)) BuyTest();
        else if (args.Equals("keepopen", StringComparison.OrdinalIgnoreCase))
        {
            keepOpen = !keepOpen;
            if (!keepOpen) refresh = null;
            chat.Print(keepOpen
                ? "Results stay open after a remote purchase (default). /rpm keepopen turns it off."
                : "Results close after a remote purchase for this session. /rpm keepopen turns keeping them open back on.");
        }
        else if (args.Equals("debug", StringComparison.OrdinalIgnoreCase))
        {
            probe = !probe;
            chat.Print(probe ? "Market board research logging on. /rpm debug turns it off." : "Market board research logging off.");
        }
        else if (args.Length == 0) Start();
        else chat.Print("Use /rpm, /rpm close, /rpm buytest, /rpm keepopen or /rpm debug.");
    }

    // Experimental: one direct purchase of the cheapest listing per remote board session (no price cap, no confirmation).
    private bool buyTested;

    private void BuyTest()
    {
        if (!owned || !Visible("ItemSearchResult"))
        {
            chat.Print("Open /rpm and search an item first; the buy test only runs on a remote board with results open.");
            return;
        }
        if (buyTested) { chat.Print("Buy test already ran for this board. Close it with /rpm close and reopen to retry."); return; }
        if (Blocked()) { chat.Print("Close any open dialog before the buy test."); return; }
        var info = InfoModule.Instance();
        var proxy = info == null ? null : (InfoProxyItemSearch*)info->GetInfoProxyById(InfoProxyId.ItemSearch);
        if (proxy == null || proxy->ListingCount == 0) { chat.Print("No listings loaded."); return; }
        var count = Math.Min(proxy->ListingCount, 100u);
        int pick = -1;
        ulong pickTotal = ulong.MaxValue;
        for (var i = 0; i < count; i++)
        {
            ref var row = ref proxy->Listings[i];
            var total = (ulong)row.UnitPrice * row.Quantity + row.TotalTax;
            if (row.ListingId != 0 && total < pickTotal) { pick = i; pickTotal = total; }
        }
        if (pick < 0) { chat.Print("No listings loaded."); return; }
        buyTested = true;
        ref var listing = ref proxy->Listings[pick];
        var item = listing.ItemId;
        var set = proxy->SetLastPurchasedItem((MarketBoardListing*)Unsafe.AsPointer(ref listing));
        var sent = set && proxy->SendPurchaseRequestPacket();
        diagnostic?.Information("[BoardPurchase] Buy test item={Item} qty={Qty} total={Total} setLast={Set} sent={Sent}",
            item, listing.Quantity, pickTotal, set, sent);
        chat.Print(sent
            ? $"Buy sent for item {item} ({pickTotal} gil incl. tax). Watch chat for the purchase result."
            : $"Buy test: the game refused to build the request (setLast={set}). Remote purchasing needs a board interaction.");
    }

    private bool Blocked() => busy() || conditions[ConditionFlag.OccupiedSummoningBell] ||
        conditions[ConditionFlag.BetweenAreas] || conditions[ConditionFlag.BetweenAreas51] ||
        conditions[ConditionFlag.LoggingOut] || Visible("RetainerSell") || Visible("RetainerSellList") ||
        Visible("SelectYesno") || Visible("InputNumeric") || Visible("ItemSearchHistory");

    private void BeginClose()
    {
        Stop();
        owned = false;
        remoteBuyAt = 0;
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
        diagnostic?.Information("[BoardPurchase] Market board closed.");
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
        buyTested = false;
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

    internal void OnListingHeader(uint item, int count, int error) => refresh?.Header(item, count, error);

    private bool TickRefresh(BoardRefresh job)
    {
        var now = Environment.TickCount64;
        var agent = AgentItemSearch.Instance();
        if (job.ClosedAt == 0 && Visible("SelectYesno") && now - remoteBuyAt < 1500) return true;
        var board = (AddonItemSearch*)gui.GetAddonByName("ItemSearch").Address;
        if (!owned || !keepOpen || !Visible("ItemSearch") || board == null || agent == null ||
            Blocked() || conditions[ConditionFlag.InCombat] || conditions[ConditionFlag.BoundByDuty])
        {
            refresh = null;
            return false;
        }
        var selected = agent->ResultItemId % 1000000;
        var result = (AddonItemSearchResult*)gui.GetAddonByName("ItemSearchResult").Address;
        var visible = result != null && Visible("ItemSearchResult");
        if (job.ClosedAt == 0)
        {
            if (!visible || selected != job.Item) { refresh = null; remoteBuyAt = 0; return false; }
            if (!job.Confirmed) return false;
            remoteBuyAt = 0;
            // Close can synchronously raise PreFinalize. Record the original window first.
            job.BeginClose(now, (nint)result);
            result->AtkUnitBase.Close(true);
            return true;
        }
        if (job.Expired(now) ||
            job.Expected == -2 || (selected != 0 && selected != job.Item))
        {
            refresh = null;
            diagnostic?.Information("[BoardInput] Refresh incomplete item={Item} expected={Count} selected={Selected} requested={Sent} preFinalize={Finalizing} windowPresent={Present} postSetup={Setup}",
                job.Item, job.Expected, selected, job.RequestedAt != 0, job.Finalizing, result != null, job.Setup);
            if (visible && selected == job.Item) LogResultState("incomplete");
            return false;
        }
        if (job.RequestedAt != 0)
        {
            if (!job.Setup || !visible || selected != job.Item || !result->IsReady || result->Results == null ||
                result->Results->IsUpdatePending) return true;
            var proxy = InfoProxyItemSearch.Instance();
            var rows = result->Results;
            if (proxy == null || proxy->SearchItemId != job.Item ||
                !job.Ready((int)proxy->ListingCount, rows->ListLength, rows->VisibleRowCount,
                    rows->IsScrollBarEnabled, rows->ScrollMaxIndex)) return true;
            for (var index = 0; index < rows->ListLength; index++)
            {
                ref var row = ref proxy->Listings[index];
                if (row.ItemId != job.Item || row.ListingId == 0 || row.Quantity == 0) return true;
            }
            refresh = null;
            var first = job.ScrollIndex(rows->ListLength);
            if (first > 0) result->Results->ScrollToItem(first);
            LogResultState("refreshed");
            return true;
        }
        if (!job.CanRequest(now, selected, result == null) || !board->IsReady || !agent->ListingPageLoaded) return true;
        var list = board->ResultsList;
        if (list == null || list->IsUpdatePending) return true;
        for (var i = 0; i < Math.Min((int)agent->ListingPageItemCount, 100) && i < list->ListLength; i++)
        {
            if (agent->ListingPageItems[i].ItemId != job.Item) continue;
            if (list->GetItemDisabledState(i) || list->GetItemRenderer(i) == null) return true;
            System.Threading.Volatile.Write(ref job.RequestedAt, now);
            diagnostic?.Information("[BoardInput] Reopening results for {Item}", job.Item);
            list->SelectItem(i);
            list->DispatchItemEvent(i, AtkEventType.ListItemClick);
            return true;
        }
        refresh = null;
        return false;
    }

    public void Tick()
    {
        // keepopen probe runs for normal boards too, so it sits before the remote-board early return.
        if (keepOpenBought && keepOpenCheckAt == 0)
        {
            keepOpenBought = false;
            if (remoteBuyAt == 0) KeepOpenAfterBuy();
        }
        if (keepOpenCheckAt != 0 && Environment.TickCount64 - keepOpenCheckAt >= 1500)
        {
            keepOpenCheckAt = 0;
            LogResultState("after 1.5s");
            LogSnapshotDiff();
        }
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
        if (refresh is { } pending && TickRefresh(pending)) return;
        if (remoteBuyAt != 0 && (remoteBuyAnswered || Environment.TickCount64 - remoteBuyAt >= 1500) && !Blocked())
        {
            refresh = null;
            // Close only the stuck results list; the search window stays open for the next item.
            remoteBuyAt = 0;
            if (Visible("ItemSearchResult"))
                ((AtkUnitBase*)gui.GetAddonByName("ItemSearchResult").Address)->Close(true);
            return;
        }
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
            diagnostic?.Information("[BoardPurchase] Remote board opened.");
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
        refresh = null;
        remoteBuyAt = 0;
        if (handler != null) market.OfferingsReceived -= handler;
        handler = null;
        replies.Clear();
        // Routine status goes to the log only, so the remote board does not spam chat.
        if (message != null) diagnostic?.Information("[BoardPurchase] {Message}", message);
    }
}
