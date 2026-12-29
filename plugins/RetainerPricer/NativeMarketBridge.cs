using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Memory;
using Dalamud.Utility;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Client.UI.Info;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;
using System.Runtime.InteropServices;

namespace RetainerPricer;

public sealed record MarketSession(ulong ContentId, ulong RetainerId, uint WorldId, string WorldName,
    string? DataCenterName = null);

public sealed record SavedGearsetMatch(int Number, string Name, byte ClassJobId);

public sealed record RetainerIdentity(ulong RetainerId, string Name, byte ClassJobId = 0, byte Level = 0);

public sealed record RetainerVentureMenuLabels(string Quit, string ViewReport,
    IReadOnlyList<string> AssignOptions, string QuickExploration,
    IReadOnlyList<string> ItemVentureCategories, IReadOnlyList<string> FieldExplorationCategories);

internal sealed record RetainerPickerEntry(RetainerIdentity Retainer, bool IsAvailable);

public sealed record SellItem(MarketSession Session, uint ItemId, string Name, bool IsHq,
    uint Quantity, uint CurrentPrice, int InventoryType, int Slot, long DialogGeneration = 0, int MateriaCount = 0)
{
    public bool IsExisting => InventoryType == (int)FFXIVClientStructs.FFXIV.Client.Game.InventoryType.RetainerMarket;
}

/// <summary>
/// Native UI operations must be called on the framework thread. No background task may retain native pointers.
/// A successful submit means the native Confirm button was dispatched, not that the server accepted the change.
/// </summary>
public sealed unsafe class NativeMarketBridge : IDisposable
{
    private const uint MaximumPrice = 999_999_999;
    private readonly IGameGui gameGui;
    private readonly IDataManager data;
    private readonly IPlayerState player;
    private readonly IClientState clientState;
    private readonly ICondition condition;
    private readonly IAddonLifecycle lifecycle;
    private readonly IPluginLog log;
    private readonly OpenRetainerSellDelegate? openRetainerSell;
    private readonly RetainerItemCommandDelegate? retainerItemCommandAction;
    private readonly bool retainerFieldsSupported;
    private Hook<RequestResultDelegate>? resultHook;
    private Hook<EndRequestDelegate>? endHook;
    private SellItem? compareItem;
    private PriceSnapshot? localSnapshot;
    private bool resultReceived;
    private bool requestComplete;
    private int expectedListingCount;
    public int LastLocalRequestError { get; private set; }
    private uint boardSearchItemId;
    private int boardSearchExpectedListingCount = -1;
    private bool boardSearchResultReceived;
    private bool boardSearchComplete;
    private DateTimeOffset boardSearchCloseNotBefore;
    private PriceSnapshot? boardSearchSnapshot;
    private string boardSearchError = string.Empty;
    private readonly Dictionary<uint, bool> gatheringItemUnlockCache = [];
    private Dictionary<uint, ushort[]>? gatheringItemIdsByItemId;
    private string localError = "Compare prices in the current sell window first.";
    private nint sellAddress;
    private bool sellWasVisible;
    private bool disposed;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void RequestResultDelegate(InfoProxyItemSearch* proxy, byte count, int error);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void EndRequestDelegate(InfoProxyItemSearch* proxy);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void OpenRetainerSellDelegate(AgentRetainer* agent, InventoryType inventoryType, ushort inventorySlot);

    private const long HaveRetainerSellItemsCommand = 5;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void RetainerItemCommandDelegate(nint agentItemCommandModule, uint inventorySlot,
        InventoryType inventoryType, uint unused, long command);

    public long DialogGeneration { get; private set; } = 1;
    public string? LocalAvailabilityError { get; private set; }
    public string? RetainerAvailabilityError { get; private set; }
    public string? ItemSelectorAvailabilityError { get; private set; }
    public string? RetainerSaleAvailabilityError { get; private set; }
    public bool TryGetRetainerListingButtonPosition(out System.Numerics.Vector2 position)
    {
        position = default;
        var addon = (AtkUnitBase*)gameGui.GetAddonByName("RetainerSellList").Address;
        if (addon == null || !addon->IsReady || !addon->IsVisible) return false;
        position = new System.Numerics.Vector2(addon->X + addon->GetScaledWidth(true) - 170 * addon->Scale, addon->Y + 8 * addon->Scale);
        return true;
    }

    public bool TryGetRetainerVentureButtonPosition(out System.Numerics.Vector2 position)
    {
        position = default;
        var addon = (AtkUnitBase*)gameGui.GetAddonByName("RetainerList").Address;
        if (addon == null || !addon->IsReady || !addon->IsVisible) return false;
        position = new System.Numerics.Vector2(addon->X + addon->GetScaledWidth(true) - 290 * addon->Scale, addon->Y + 8 * addon->Scale);
        return true;
    }

    /// <summary>Top-right anchor in the title bar of whichever inventory layout is open, left of its corner buttons.</summary>
    public bool TryGetInventoryButtonPosition(out System.Numerics.Vector2 position)
    {
        position = default;
        foreach (var name in new[] { "InventoryExpansion", "InventoryLarge", "Inventory" })
        {
            var addon = (AtkUnitBase*)gameGui.GetAddonByName(name).Address;
            if (addon == null || !addon->IsReady || !addon->IsVisible) continue;
            position = new System.Numerics.Vector2(
                addon->X + addon->GetScaledWidth(true) - 60 * addon->Scale, addon->Y + 8 * addon->Scale);
            return true;
        }
        return false;
    }

    public bool TryGetRetainerAutomationTogglePosition(out System.Numerics.Vector2 position)
    {
        position = default;
        var addon = (AtkUnitBase*)gameGui.GetAddonByName("RetainerList").Address;
        if (addon == null || !addon->IsReady || !addon->IsVisible) return false;
        position = new System.Numerics.Vector2(
            addon->X + addon->GetScaledWidth(true) - 12 * addon->Scale,
            addon->Y + addon->GetScaledHeight(true) - 12 * addon->Scale);
        return true;
    }

    public bool IsComparisonVisible => IsAddonVisible("ItemSearchResult");
    public bool IsSellWindowVisible => GetSellAddon() != null;
    public bool IsClientStateUnavailable => !clientState.IsLoggedIn || !player.IsLoaded || player.ContentId == 0 ||
        condition[ConditionFlag.BetweenAreas] || condition[ConditionFlag.BetweenAreas51] ||
        condition[ConditionFlag.LoggingOut] || condition[ConditionFlag.SystemError];
    public bool IsRetainerPickerVisible => IsAddonVisible("RetainerList");
    public bool IsRetainerMenuVisible => IsAddonVisible("SelectString");
    public bool IsSaleHistoryOpen => IsAddonVisible("RetainerHistory");
    // When the game last delivered a retainer's sale history, so the window can be closed straight away.
    public DateTimeOffset SaleHistoryReceivedAt { get; set; }
    public void CloseSaleHistory()
    {
        var history = (AtkUnitBase*)gameGui.GetAddonByName("RetainerHistory").Address;
        if (history != null && history->IsReady && history->IsVisible) history->Close(true);
    }
    public bool IsRetainerDialogueVisible => IsAddonVisible("Talk");
    public bool IsRetainerSellListVisible => IsAddonVisible("RetainerSellList");
    public bool IsVentureTaskAskVisible => IsAddonVisible("RetainerTaskAsk");
    public bool IsVentureTaskResultVisible => IsAddonVisible("RetainerTaskResult");
    public bool IsVentureTaskSupplyVisible => IsAddonVisible("RetainerTaskSupply");
    public uint GetMarketboardContextItemId()
    {
        if (!IsMarketBoardOpen) return 0;
        var agent = AgentItemSearch.Instance();
        var proxy = InfoProxyItemSearch.Instance();
        var id = agent != null && agent->ResultItemId != 0 ? agent->ResultItemId : proxy == null ? 0 : proxy->SearchItemId;
        if (id == 0) return 0;
        var baseId = id >= 1_000_000 ? id - 1_000_000 : id;
        if (agent != null && proxy != null && IsComparisonVisible && agent->ResultSelectedIndex < proxy->ListingCount && agent->ResultSelectedIndex < 100)
        {
            var listing = proxy->Listings[(int)agent->ResultSelectedIndex];
            if (listing.ItemId == baseId) return baseId + (listing.IsHqItem ? 1_000_000u : 0u);
        }
        return id;
    }
    public bool TryGetMarketboardMenuPosition(out System.Numerics.Vector2 position)
    {
        position = default;
        if (!IsMarketBoardOpen) return false;
        var addon = (AtkUnitBase*)gameGui.GetAddonByName("ItemSearch").Address;
        if (addon == null || !addon->IsReady || !addon->IsVisible) return false;
        position = new System.Numerics.Vector2(addon->X, addon->Y);
        return true;
    }
    public bool IsMarketBoardOpen => !IsRetainerSellListVisible && !IsSellWindowVisible &&
        (IsAddonVisible("ItemSearch") || IsComparisonVisible);
    // The proxy's WaitingForListings flag can remain set while no request is active.
    // Track only requests submitted by this bridge and their verified completion.
    public bool IsLocalSearchBusy => (compareItem is not null && !requestComplete) ||
        (boardSearchItemId != 0 && !boardSearchComplete);

    public MarketWorld? GetHomeWorld()
    {
        if (disposed || !player.IsLoaded || player.ContentId == 0 || player.HomeWorld.RowId == 0) return null;
        return new MarketWorld(player.HomeWorld.RowId, player.HomeWorld.Value.Name.ToString(), GetHomeDataCenterName());
    }

    public NativeMarketBridge(IGameGui gameGui, IDataManager data, IPlayerState player,
        IClientState clientState, ICondition condition,
        IAddonLifecycle lifecycle, IGameInteropProvider interop, ISigScanner scanner, IPluginLog log)
    {
        this.gameGui = gameGui;
        this.data = data;
        this.player = player;
        this.clientState = clientState;
        this.condition = condition;
        this.lifecycle = lifecycle;
        this.log = log;
        retainerFieldsSupported = RetainerAgentView.IsSupported;
        lifecycle.RegisterListener(AddonEvent.PostSetup, "RetainerSell", OnSellLifecycle);
        lifecycle.RegisterListener(AddonEvent.PreFinalize, "RetainerSell", OnSellLifecycle);
        if (retainerFieldsSupported)
        {
            try
            {
                // Use the FFXIVClientStructs AgentRetainer.OpenRetainerSell call-site signature and Dalamud's
                // standard ScanText resolver, which follows the E8 call to its target. ScanAllText can find
                // additional callers that share this pattern and reject a valid client when their targets differ.
                const string openSellCall = "E8 ?? ?? ?? ?? EB ?? 48 83 BF ?? ?? ?? ?? ?? 74 ?? 8B CE";
                var target = scanner.ScanText(openSellCall);
                openRetainerSell = Marshal.GetDelegateForFunctionPointer<OpenRetainerSellDelegate>(target);
            }
            catch (Exception ex) { log.Warning(ex, "Retainer stock-opening callback is not available on this game build."); }
        }
        if (!retainerFieldsSupported)
            RetainerAvailabilityError = "This FFXIV client layout differs from its verified retainer fields. Reload a matching Dalamud SDK before pricing listings.";
        else if (openRetainerSell is null)
            ItemSelectorAvailabilityError = "The game's retainer item selector could not be verified. Price scanning is available, but automatic applying is disabled on this client build.";
        try
        {
            // AgentRetainer's inventory context command uses the retainer agent's item-command submodule.
            // The pattern is only a function prologue, so a game patch could make it match another function.
            // Require exactly one match, and require that the verified OpenRetainerSell call site lies inside
            // the matched function. Otherwise the action stays disabled instead of calling an unknown function.
            const string retainerItemCommandSignature = "48 89 5C 24 ?? 48 89 6C 24 ?? 48 89 74 24 ?? 57 48 83 EC 30 48 8B 5C 24 ?? 41 8B F0";
            const string retainerSellCallSite = "E8 ?? ?? ?? ?? EB ?? 48 83 BF ?? ?? ?? ?? ?? 74 ?? 8B CE";
            const int maximumFunctionSpan = 0x800;
            var functionMatches = scanner.ScanAllText(retainerItemCommandSignature).Distinct().Take(2).ToArray();
            if (functionMatches.Length != 1)
                throw new InvalidOperationException($"The retainer item-command signature matched {functionMatches.Length} locations; expected exactly one.");
            var callSiteMatches = scanner.ScanAllText(retainerSellCallSite).Distinct().Take(2).ToArray();
            if (callSiteMatches.Length != 1)
                throw new InvalidOperationException($"The retainer sell call-site signature matched {callSiteMatches.Length} locations; expected exactly one.");
            var span = callSiteMatches[0] - functionMatches[0];
            if (span <= 0 || span >= maximumFunctionSpan)
                throw new InvalidOperationException("The retainer sell call site is not inside the matched item-command function.");
            retainerItemCommandAction = Marshal.GetDelegateForFunctionPointer<RetainerItemCommandDelegate>(functionMatches[0]);
        }
        catch (Exception ex)
        {
            RetainerSaleAvailabilityError = "The retainer's inventory sale action could not be verified on this client build.";
            log.Warning(ex, "Retainer inventory sale action is not available on this game build.");
        }
        try
        {
            // EndRequest is the documented all-pages-complete callback. ProcessRequestResult supplies
            // the response status and exact expected row count, including the empty-market case.
            resultHook = interop.HookFromAddress<RequestResultDelegate>(
                InfoProxyItemSearch.Addresses.ProcessRequestResult.Value, OnRequestResult);
            endHook = interop.HookFromAddress<EndRequestDelegate>(
                (nint)InfoProxyItemSearch.StaticVirtualTablePointer->EndRequest, OnEndRequest);
            resultHook.Enable();
            endHook.Enable();

        }
        catch (Exception ex)
        {
            resultHook?.Dispose();
            endHook?.Dispose();
            resultHook = null;
            endHook = null;
            LocalAvailabilityError = "Local price reading is unavailable on this game build. Use Universalis.";
            log.Error(ex, "Could not initialize complete local market response tracking.");
        }
    }

    public bool TryGetSession(out MarketSession session, out string error)
    {
        session = null!;
        error = "Open a retainer's sale list on your home world.";
        if (!retainerFieldsSupported) { error = RetainerAvailabilityError ?? "Retainer data is unavailable on this client build."; return false; }
        if (disposed || !player.IsLoaded || player.ContentId == 0 || player.CurrentWorld.RowId == 0)
        { error = "Character or world data is unavailable."; return false; }
        if (player.CurrentWorld.RowId != player.HomeWorld.RowId)
        { error = "Return to your home world before listing items."; return false; }
        var manager = RetainerManager.Instance();
        var agent = AgentRetainer.Instance();
        var agentView = RetainerAgentView.For(agent);
        var list = (AtkUnitBase*)gameGui.GetAddonByName("RetainerSellList").Address;
        if (manager == null || !manager->IsReady)
        { error = "Retainer data is still loading."; return false; }
        if (manager->LastSelectedRetainerId == 0)
        { error = "No retainer is selected."; return false; }
        if (agentView == null || !agent->IsAgentActive())
        { error = "The retainer session is inactive."; return false; }
        if (list == null || !list->IsReady)
        { error = list == null ? "The sale list is closed." : "The sale list is still loading."; return false; }
        if (agentView->SellListAddonId != list->Id)
        { error = "The sale list does not match the current retainer session."; return false; }
        var active = manager->GetActiveRetainer();
        if (active == null || active->RetainerId != manager->LastSelectedRetainerId)
        { error = active == null ? "No active retainer." : "The active retainer changed."; return false; }
        // The parent list may be visually hidden by its modal sell/compare window.
        var sell = (AtkUnitBase*)gameGui.GetAddonByName("RetainerSell").Address;
        if (!list->IsVisible && (sell == null || !sell->IsReady))
        { error = "The sale list is hidden."; return false; }
        session = new MarketSession(player.ContentId, active->RetainerId,
            player.CurrentWorld.RowId, player.CurrentWorld.Value.Name.ToString(), GetHomeDataCenterName());
        error = string.Empty;
        return true;
    }

    public bool IsSessionIdentityChanged(MarketSession expected)
    {
        if (!player.IsLoaded || player.ContentId == 0 || player.ContentId != expected.ContentId ||
            player.CurrentWorld.RowId != expected.WorldId)
            return true;

        var manager = RetainerManager.Instance();
        if (manager == null || !manager->IsReady) return false;
        if (manager->LastSelectedRetainerId != 0 && manager->LastSelectedRetainerId != expected.RetainerId)
            return true;

        var agent = AgentRetainer.Instance();
        if (RetainerAgentView.For(agent) is null || !agent->IsAgentActive()) return false;
        var active = manager->GetActiveRetainer();
        return active != null && active->RetainerId != expected.RetainerId;
    }

    public bool IsCharacterOrWorldChanged(ulong expectedContentId, uint expectedWorldId) =>
        !player.IsLoaded || player.ContentId == 0 || player.ContentId != expectedContentId ||
        player.CurrentWorld.RowId != expectedWorldId || player.HomeWorld.RowId != expectedWorldId;

    public bool TryGetSelectedRetainerId(out ulong retainerId)
    {
        retainerId = 0;
        var manager = RetainerManager.Instance();
        if (manager == null || !manager->IsReady || manager->LastSelectedRetainerId == 0) return false;
        retainerId = manager->LastSelectedRetainerId;
        return true;
    }

    public bool TryGetActiveRetainerVenture(RetainerIdentity expected, out ushort ventureId, out string error)
    {
        ventureId = 0;
        if (!retainerFieldsSupported)
        { error = RetainerAvailabilityError ?? "Retainer venture data is unavailable on this client build."; return false; }
        var manager = RetainerManager.Instance();
        if (manager == null || !manager->IsReady || manager->LastSelectedRetainerId != expected.RetainerId)
        { error = "The expected retainer is not selected yet."; return false; }
        var active = manager->GetActiveRetainer();
        if (active == null || active->RetainerId != expected.RetainerId || active->NameString != expected.Name)
        { error = "The selected retainer does not match the venture queue."; return false; }
        ventureId = active->VentureId;
        error = string.Empty;
        return true;
    }

    // Gil held by the active retainer and its market tax rate (3% in Kugane, the Crystarium and Old Sharlayan, else 5%).
    public bool TryGetActiveRetainerGil(ulong expectedRetainerId, out uint gil, out double taxRate)
    {
        gil = 0;
        taxRate = 0.05;
        if (!retainerFieldsSupported) return false;
        var manager = RetainerManager.Instance();
        if (manager == null || !manager->IsReady) return false;
        var active = manager->GetActiveRetainer();
        if (active == null || active->RetainerId != expectedRetainerId) return false;
        gil = active->Gil;
        var town = active->Town.ToString();
        if (town.Contains("Kugane") || town.Contains("Crystarium") || town.Contains("Sharlayan")) taxRate = 0.03;
        return true;
    }

    public bool TryGetActiveRetainerVentureSnapshot(RetainerIdentity expected, out ushort? ventureId,
        out DateTimeOffset? completesAt)
    {
        ventureId = null;
        completesAt = null;
        if (!TryGetActiveRetainerVenture(expected, out var id, out _)) return false;
        var active = RetainerManager.Instance()->GetActiveRetainer();
        ventureId = id;
        if (id != 0 && active->VentureComplete != 0)
            completesAt = DateTimeOffset.FromUnixTimeSeconds(active->VentureComplete);
        return true;
    }
    public bool TryGetRetainerVentureMenuLabels(out RetainerVentureMenuLabels labels, out string error)
    {
        labels = null!;
        try
        {
            var addonSheet = data.GetExcelSheet<Addon>();
            var quit = addonSheet.GetRow(2383).Text.ToDalamudString().TextValue;
            var viewReport = addonSheet.GetRow(2385).Text.ToDalamudString().TextValue;
            var assign = new[]
            {
                addonSheet.GetRow(2386).Text.ToDalamudString().TextValue,
                addonSheet.GetRow(2387).Text.ToDalamudString().TextValue
            }.Where(text => !string.IsNullOrWhiteSpace(text)).Distinct(StringComparer.Ordinal).ToArray();
            var bellSheet = data.GetExcelSheet<QuestDialogueTextRow>(name: "custom/000/CmnDefRetainerCall_00010");
            var quickExploration = bellSheet.GetRow(402).Value.ToString();
            var itemVentureCategories = new[] { 195, 197, 199, 201 }
                .Select(row => bellSheet.GetRow((uint)row).Value.ToString()).ToArray();
            var fieldExplorationCategories = new[] { 196, 198, 200, 202 }
                .Select(row => bellSheet.GetRow((uint)row).Value.ToString()).ToArray();
            if (string.IsNullOrWhiteSpace(quit) || string.IsNullOrWhiteSpace(viewReport) ||
                assign.Length == 0 || string.IsNullOrWhiteSpace(quickExploration) ||
                itemVentureCategories.Any(string.IsNullOrWhiteSpace) ||
                fieldExplorationCategories.Any(string.IsNullOrWhiteSpace))
            { error = "The game's localized venture menu labels could not be loaded."; return false; }
            labels = new RetainerVentureMenuLabels(quit, viewReport, assign, quickExploration,
                itemVentureCategories, fieldExplorationCategories);
            error = string.Empty;
            return true;
        }
        catch (Exception ex)
        {
            error = $"The game's venture menu labels could not be read: {ex.Message}";
            return false;
        }
    }

    public bool TryRetainerMenuContains(string expectedText, out bool contains, out string error)
    {
        contains = false;
        var menu = (AddonSelectString*)gameGui.GetAddonByName("SelectString").Address;
        if (menu == null || !menu->IsReady || !menu->IsVisible)
        { error = "The retainer option menu is not open."; return false; }
        var popup = menu->PopupMenu.PopupMenu;
        if (popup.EntryNames == null || popup.EntryCount is <= 0 or > 64)
        { error = "The retainer option menu entries could not be read safely."; return false; }
        for (var index = 0; index < popup.EntryCount; index++)
        {
            var name = popup.EntryNames[index].Value;
            if (name == null) continue;
            var text = MemoryHelper.ReadSeStringNullTerminated((nint)name).TextValue;
            if (string.Equals(text, expectedText, StringComparison.Ordinal)) contains = true;
        }
        error = string.Empty;
        return true;
    }

    public bool TryClickVentureResult(bool reassign, out string error)
    {
        var addon = (AddonRetainerTaskResult*)gameGui.GetAddonByName("RetainerTaskResult").Address;
        if (addon == null || !addon->AtkUnitBase.IsReady || !addon->AtkUnitBase.IsVisible)
        { error = "The venture result window is not ready."; return false; }
        var button = reassign ? addon->ReassignButton : addon->ConfirmButton;
        if (button == null || !button->IsEnabled)
        { error = reassign ? "The venture Reassign button is not enabled." : "The venture Confirm button is not enabled."; return false; }
        return ClickRegisteredButton(button, &addon->AtkUnitBase, out error);
    }

    public bool TryClickVentureAssign(out string error)
    {
        var addon = (AddonRetainerTaskAsk*)gameGui.GetAddonByName("RetainerTaskAsk").Address;
        if (addon == null || !addon->AtkUnitBase.IsReady || !addon->AtkUnitBase.IsVisible)
        { error = "The venture assignment confirmation is not ready."; return false; }
        var button = addon->AssignButton;
        if (button == null || !button->IsEnabled)
        { error = "The venture Assign button is not enabled."; return false; }
        return ClickRegisteredButton(button, &addon->AtkUnitBase, out error);
    }

    public IReadOnlyList<RetainerVentureOption> GetRetainerVentureOptions(IEnumerable<uint> taskIds)
    {
        var results = new List<RetainerVentureOption>();
        var tasks = data.GetExcelSheet<RetainerTask>();
        foreach (var taskId in taskIds.Distinct())
        {
            var task = tasks.GetRowOrDefault(taskId);
            if (task is null) continue;
            var row = task.Value;
            string name;
            uint itemId = 0;
            if (row.IsRandom)
            {
                var random = data.GetExcelSheet<RetainerTaskRandom>().GetRowOrDefault(row.Task.RowId);
                name = random?.Name.ToDalamudString().TextValue ?? string.Empty;
            }
            else
            {
                var normal = data.GetExcelSheet<RetainerTaskNormal>().GetRowOrDefault(row.Task.RowId);
                name = normal?.Item.ValueNullable?.Name.ToString() ?? string.Empty;
                itemId = normal?.Item.ValueNullable?.RowId ?? 0;
            }
            if (string.IsNullOrWhiteSpace(name)) continue;
            var classJobCategoryRowId = row.ClassJobCategory.Value.RowId;
            if ((classJobCategoryRowId is 17 or 18 or 19) && row.MaxTimemin != 1080 &&
                !IsGatheringItemRecorded(itemId))
                continue;
            results.Add(new RetainerVentureOption(taskId, name, row.RetainerLevel, row.MaxTimemin,
                classJobCategoryRowId));
        }
        return results.OrderBy(option => option.RetainerLevel).ThenBy(option => option.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    public IReadOnlyList<RetainerVentureOption> GetRetainerVentureOptions(byte retainerLevel, RetainerVentureJob job)
    {
        var category = job.ClassJobCategoryRowId();
        var taskIds = new HashSet<uint> { RetainerVentureIds.QuickExploration };
        if (category != 0)
        {
            foreach (var task in data.GetExcelSheet<RetainerTask>())
            {
                if (task.RetainerLevel <= retainerLevel && task.ClassJobCategory.Value.RowId == category)
                    taskIds.Add(task.RowId);
            }
        }
        return GetRetainerVentureOptions(taskIds);
    }

    public void RefreshVentureGatheringLogCache() => gatheringItemUnlockCache.Clear();

    private bool IsGatheringItemRecorded(uint itemId)
    {
        if (itemId == 0) return false;
        if (gatheringItemUnlockCache.TryGetValue(itemId, out var recorded)) return recorded;

        gatheringItemIdsByItemId ??= data.GetExcelSheet<GatheringItem>()
            .Where(item => item.Item.RowId != 0 && item.RowId is > 0 and <= ushort.MaxValue)
            .GroupBy(item => item.Item.RowId)
            .ToDictionary(group => group.Key, group => group.Select(item => (ushort)item.RowId).Distinct().ToArray());
        recorded = gatheringItemIdsByItemId.TryGetValue(itemId, out var gatheringItemIds) &&
            gatheringItemIds.Any(QuestManager.IsGatheringItemGathered);
        gatheringItemUnlockCache[itemId] = recorded;
        return recorded;
    }

    public bool TryGetRetainerVentureCategory(uint taskId, RetainerVentureMenuLabels ventureLabels,
        out string category, out string error)
    {
        category = string.Empty;
        var task = data.GetExcelSheet<RetainerTask>().GetRowOrDefault(taskId);
        if (task is null)
        { error = $"Venture task {taskId} could not be read from game data."; return false; }

        var categoryIndex = task.Value.ClassJobCategory.Value.RowId switch
        {
            34 => 0,
            17 => 1,
            18 => 2,
            19 => 3,
            _ => -1
        };
        if (categoryIndex < 0)
        { error = $"Venture task {taskId} has an unsupported retainer job category."; return false; }

        var categories = task.Value.MaxTimemin == 1080
            ? ventureLabels.FieldExplorationCategories
            : ventureLabels.ItemVentureCategories;
        if (categoryIndex >= categories.Count || string.IsNullOrWhiteSpace(categories[categoryIndex]))
        { error = "The game's venture category label is unavailable."; return false; }
        category = categories[categoryIndex];
        error = string.Empty;
        return true;
    }

    public bool TrySelectRetainerVentureTask(uint taskId, bool allowLevelGroupChange,
        out bool changedLevelGroup, out string error)
    {
        changedLevelGroup = false;
        var addon = (AtkUnitBase*)gameGui.GetAddonByName("RetainerTaskSupply").Address;
        if (addon == null || !addon->IsReady || !addon->IsVisible || addon->AtkValues == null || addon->AtkValuesCount <= 107)
        { error = "The retainer venture item list is not ready."; return false; }
        var count = addon->AtkValues[107].UInt;
        if (count > 256 || addon->AtkValuesCount < 42 + count)
        { error = "The retainer venture item list returned an unexpected number of entries."; return false; }

        for (var index = 0; index < count; index++)
        {
            var pointer = (nint)addon->AtkValues[42 + (int)index].Pointer;
            if (pointer == 0 || *(uint*)pointer != taskId) continue;
            var callback = stackalloc AtkValue[3];
            callback[0] = new AtkValue { Type = AtkValueType.Int, Int = 5 };
            callback[1] = new AtkValue { Type = AtkValueType.Int, Int = (int)index };
            callback[2] = default;
            addon->FireCallback(3, callback, true);
            error = string.Empty;
            return true;
        }

        var task = data.GetExcelSheet<RetainerTask>().GetRowOrDefault(taskId);
        if (task is null)
        { error = $"Venture task {taskId} could not be read from game data."; return false; }
        if (!allowLevelGroupChange)
        { error = "The selected venture did not appear in the loaded game list."; return false; }
        var levelIndex = (task.Value.RetainerLevel - 1) / 5;
        var listIndex = addon->AtkValues[40].Int - levelIndex - 1;
        if (listIndex >= 0 && listIndex < 64)
        {
            var callback = stackalloc AtkValue[3];
            callback[0] = new AtkValue { Type = AtkValueType.Int, Int = 4 };
            callback[1] = new AtkValue { Type = AtkValueType.Int, Int = listIndex };
            callback[2] = default;
            addon->FireCallback(3, callback, true);
            changedLevelGroup = true;
            error = string.Empty;
            return false;
        }

        error = "The selected venture is not available in this retainer's game list. Refresh its options while the corresponding venture list is open.";
        return false;
    }

    public bool TryGetCharacterContext(out ulong contentId, out uint worldId, out string error)
    {
        contentId = 0;
        worldId = 0;
        if (disposed || !player.IsLoaded || player.ContentId == 0 || player.CurrentWorld.RowId == 0)
        { error = "Log in before starting a retainer action."; return false; }
        if (player.CurrentWorld.RowId != player.HomeWorld.RowId)
        { error = "Retainer automation is available only while you are on your home world."; return false; }
        contentId = player.ContentId;
        worldId = player.CurrentWorld.RowId;
        error = string.Empty;
        return true;
    }

    private static readonly System.Reflection.PropertyInfo? LogicalDataCenterProperty =
        typeof(World).GetProperty("LogicalDataCenter");
    private static readonly System.Reflection.PropertyInfo? LegacyLogicalDataCenterProperty =
        typeof(World).GetProperty("Unknown0");

    private string? GetHomeDataCenterName()
    {
        if (!player.IsLoaded || player.HomeWorld.RowId == 0) return null;
        // 7.57's physical DataCenter no longer identifies the Universalis pricing group.
        // EXDSchema f3cacf3 -> a1e24a0 names the existing Unknown0 column
        // LogicalDataCenter. Support both API15 schema snapshots without guessing offsets.
        var world = player.HomeWorld.Value;
        var logical = LogicalDataCenterProperty?.GetValue(world);
        if (logical is Lumina.Excel.RowRef<WorldDCGroupType> reference)
            return reference.RowId == 0 ? null : reference.Value.Name.ToString();
        var legacy = LegacyLogicalDataCenterProperty?.GetValue(world);
        uint rowId = legacy switch { byte v => v, ushort v => v, uint v => v, _ => 0 };
        if (rowId == 0) return null;
        return data.GetExcelSheet<WorldDCGroupType>().GetRowOrDefault(rowId)?.Name.ToString();
    }

    public bool TryReadSellItem(out SellItem item, out string error)
    {
        item = null!;
        if (!TryGetSession(out var session, out error)) return false;
        var addon = GetSellAddon();
        var agent = AgentRetainer.Instance();
        var agentView = RetainerAgentView.For(agent);
        if (addon == null || agentView == null || addon->Id != agentView->SellAddonId ||
            addon->AskingPrice == null || addon->Quantity == null)
        {
            error = "Open the item's Set Sale Price window.";
            return false;
        }
        if (!TryGetStock(agentView->SellInventoryType, agentView->SellInventorySlot, out var stock, out error))
            return false;
        if (!CanListOnMarketboard(stock))
        {
            error = "This item is bound, untradeable, collectable, or market prohibited and cannot be listed on the marketboard.";
            return false;
        }
        var quantity = addon->Quantity->Value;
        var price = addon->AskingPrice->Value;
        if (quantity <= 0 || quantity > stock->GetQuantity() || price < 0 || price > MaximumPrice ||
            quantity != agentView->SellQuantity || price != agentView->SellUnitPrice)
        {
            error = "The sell window is still updating; wait a moment.";
            return false;
        }
        var itemId = stock->GetBaseItemId();
        // Only equipment can be melded; materia and other stacks never trigger the melded-item warning.
        var equipment = data.GetExcelSheet<Lumina.Excel.Sheets.Item>().GetRowOrDefault(itemId) is { EquipSlotCategory.RowId: not 0 };
        item = new SellItem(session, itemId, ItemName(itemId), stock->IsHighQuality(),
            (uint)quantity, (uint)price, (int)agentView->SellInventoryType,
            agentView->SellInventorySlot, DialogGeneration, equipment ? stock->GetMateriaCount() : 0);
        error = string.Empty;
        return true;
    }

    public IReadOnlyList<SellItem> ReadExistingListings(out string error)
    {
        var result = new List<SellItem>();
        if (!TryGetSession(out var session, out error)) return result;
        var inventory = InventoryManager.Instance();
        var agent = AgentRetainer.Instance();
        var agentView = RetainerAgentView.For(agent);
        var container = inventory == null ? null : inventory->GetInventoryContainer(InventoryType.RetainerMarket);
        if (container == null || !container->IsLoaded || container->Size != 20 || agentView == null ||
            agentView->SellListCount is < 0 or > 20)
        {
            error = "The retainer's stock is still loading.";
            return result;
        }
        var usedSlots = new HashSet<ushort>();
        for (var index = 0; index < agentView->SellListCount; index++)
        {
            ref var entry = ref agentView->SellList[index];
            var slot = entry.InventorySlot;
            if (slot >= 20 || !usedSlots.Add(slot))
            {
                error = "The sale list changed while it was being read. Refresh it.";
                return [];
            }
            var stock = container->GetInventorySlot(slot);
            if (stock == null || stock->IsEmpty() || stock->GetQuantity() != entry.Quantity ||
                stock->GetItemId() != entry.ItemId && stock->GetBaseItemId() != entry.ItemId)
            {
                error = "The sale list and inventory do not agree. Reopen the sale list.";
                return [];
            }
            var price = inventory->GetRetainerMarketPrice((short)slot);
            if (price is 0 or > MaximumPrice)
            {
                error = "A listing has no valid loaded price. Refresh the sale list.";
                return [];
            }
            var id = stock->GetBaseItemId();
            result.Add(new SellItem(session, id, ItemName(id), stock->IsHighQuality(),
                stock->GetQuantity(), (uint)price, (int)InventoryType.RetainerMarket, slot));
        }
        error = string.Empty;
        return result;
    }

    /// <summary>Counts the occupied retainer market slots straight from the inventory container, as a cross-check on the sale list.</summary>
    public int CountOccupiedMarketSlots(out string description)
    {
        description = string.Empty;
        var inventory = InventoryManager.Instance();
        var container = inventory == null ? null : inventory->GetInventoryContainer(InventoryType.RetainerMarket);
        if (container == null || !container->IsLoaded) return -1;
        var occupied = 0;
        var parts = new List<string>();
        for (var slot = 0; slot < container->Size && slot < 20; slot++)
        {
            var stock = container->GetInventorySlot(slot);
            if (stock == null || stock->IsEmpty()) continue;
            occupied++;
            parts.Add($"{slot}:{stock->GetBaseItemId()}x{stock->GetQuantity()}");
        }
        description = string.Join(", ", parts);
        return occupied;
    }

    internal void LogAutomationDiagnostic(string message) => log.Information("[Automation diagnostic] {Detail}", message);

    private string? buybackRecallPrompt;
    private MarketSession? approvedVendorDeparture;
    internal string BuybackRecallStatus { get; private set; } = "No approved vendor sale recorded.";
    private void RecallStatus(string text)
    {
        if (BuybackRecallStatus == text) return;
        BuybackRecallStatus = text;
        log.Information("[Retainer departure] {Detail}", text);
    }
    internal void MarkApprovedVendorSale(MarketSession soldSession)
    {
        approvedVendorDeparture = soldSession;
        RecallStatus("Approved vendor sale verified; departure confirmation armed.");
    }
    internal void ClearApprovedVendorDeparture() => approvedVendorDeparture = null;
    public bool HandleBuybackRecallPrompt(ulong expectedRetainerId, ref bool submitted)
    {
        var approved = approvedVendorDeparture;
        if (approved is null || approved.RetainerId != expectedRetainerId)
        { RecallStatus("No matching approved vendor sale for this retainer departure."); return false; }
        if (IsCharacterOrWorldChanged(approved.ContentId, approved.WorldId))
        { RecallStatus("Character or world changed before vendor departure."); return false; }
        if (TryGetSelectedRetainerId(out var selected) && selected != 0 && selected != expectedRetainerId)
        { RecallStatus("A different retainer is selected; departure was not confirmed."); return false; }
        static string Plain(string text) => string.Join(" ", text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        const string englishPrompt = "Your retainer will be unable to process item buyback requests once recalled. Are you sure you wish to proceed?";
        if (buybackRecallPrompt is null)
        {
            var row = data.GetExcelSheet<Addon>(Dalamud.Game.ClientLanguage.English).FirstOrDefault(x =>
                Plain(x.Text.ExtractText()).Equals(englishPrompt, StringComparison.OrdinalIgnoreCase));
            buybackRecallPrompt = row.RowId != 0 ? Plain(data.GetExcelSheet<Addon>().GetRow(row.RowId).Text.ExtractText()) :
                clientState.ClientLanguage == Dalamud.Game.ClientLanguage.English ? englishPrompt : string.Empty;
        }
        // Modal SelectYesno instances can coexist. Read the actual callback prompt instead
        // of relying on one instance or a text node's inserted layout breaks.
        for (var instance = 1; instance <= 10; instance++)
        {
            var addon = (AddonSelectYesno*)gameGui.GetAddonByName("SelectYesno", instance).Address;
            if (disposed || addon == null || !addon->IsVisible || !addon->IsReady) continue;
            string actual = "";
            if (addon->AtkValues != null && addon->AtkValuesCount > 0 &&
                addon->AtkValues[0].Type is AtkValueType.String or AtkValueType.ManagedString && addon->AtkValues[0].String.Value != null)
                actual = Plain(Dalamud.Game.Text.SeStringHandling.SeString.Parse(addon->AtkValues[0].String.Value).TextValue);
            if (actual.Length == 0 && addon->PromptText != null) actual = Plain(addon->PromptText->NodeText.ExtractText());
            if (buybackRecallPrompt.Length == 0 || !actual.Equals(buybackRecallPrompt, StringComparison.OrdinalIgnoreCase))
            { RecallStatus("Unmatched departure confirmation: " + actual); continue; }
            if (submitted) { RecallStatus("Departure Yes submitted; waiting for the retainer picker."); return true; }
            if (addon->YesButton == null || !addon->YesButton->IsEnabled)
            { RecallStatus("Matched buyback warning; waiting for its Yes button."); return true; }
            // SelectYesno callback 0 is Yes. Close the owned modal as part of submission.
            var choice = new AtkValue { Type = AtkValueType.Int, Int = 0 };
            if (!addon->AtkUnitBase.FireCallback(1, &choice, true))
            { RecallStatus("Matched buyback warning; Yes callback was not accepted."); return true; }
            submitted = true;
            RecallStatus("Matched buyback warning; Yes callback accepted.");
            return true;
        }
        return false;
    }

    public IReadOnlyList<SavedGearsetMatch> ReadSavedGearsets(uint rawItemId)
    {
        if (disposed || !player.IsLoaded || player.ContentId == 0) return [];
        var module = RaptureGearsetModule.Instance();
        if (module == null) return [];
        List<SavedGearsetMatch> matches = [];
        for (int i=0; i<100; i++)
        {
            ref var set = ref module->Entries[i];
            if ((set.Flags & RaptureGearsetModule.GearsetFlag.Exists) == 0) continue;
            for (int slot=0;slot<14;slot++)
                if (set.Items[slot].ItemId == rawItemId)
                { matches.Add(new SavedGearsetMatch(set.Id + 1, set.NameString, set.ClassJob)); break; }
        }
        return matches;
    }

    public bool TryReadSavedGearsetItemIds(out IReadOnlySet<uint> itemIds, out string error)
    {
        itemIds = new HashSet<uint>();
        error = "Saved gear-set data is not ready. Wait for your character to finish loading, then retry.";
        if (disposed || !player.IsLoaded || player.ContentId == 0) return false;

        var module = RaptureGearsetModule.Instance();
        if (module == null) return false;

        var protectedIds = new HashSet<uint>();
        var entries = module->Entries;
        for (var gearsetIndex = 0; gearsetIndex < 100; gearsetIndex++)
        {
            ref var gearset = ref entries[gearsetIndex];
            if ((gearset.Flags & RaptureGearsetModule.GearsetFlag.Exists) == RaptureGearsetModule.GearsetFlag.None)
                continue;

            var items = gearset.Items;
            for (var slot = 0; slot < 14; slot++)
            {
                var itemId = items[slot].ItemId;
                if (itemId == 0) continue;
                protectedIds.Add(itemId);
                // Crafted (HQ) and collectable items can carry a flag offset; protect the plain item as well.
                if (itemId >= 1_000_000) protectedIds.Add(itemId % 1_000_000);
                else if (itemId >= 500_000) protectedIds.Add(itemId - 500_000);
            }
        }

        itemIds = protectedIds;
        error = string.Empty;
        return true;
    }

    public IReadOnlyList<CarriedItemCandidate> ReadCarriedInventory(IReadOnlySet<uint> marketableItemIds,
        IReadOnlySet<uint> excludedItemIds, out int exceptionSkipped, out int unmarketableSkipped, out string error,
        IReadOnlySet<uint>? additionalAllowedItemIds = null, bool includeUnmarketable = false, IReadOnlySet<uint>? allowedBoundItemIds = null, bool includeBound = false,
        bool includeCrystals = false, bool retainerPartsOnly = false)
    {
        var result = new List<CarriedItemCandidate>();
        exceptionSkipped = 0;
        unmarketableSkipped = 0;
        error = "Log in before taking an inventory snapshot.";
        if (disposed || !player.IsLoaded || player.ContentId == 0) return result;
        var inventory = InventoryManager.Instance();
        if (inventory == null) { error = "The character inventory is not available yet."; return result; }

        InventoryType[] containers = retainerPartsOnly ? RetainerStoragePages : [InventoryType.Inventory1, InventoryType.Inventory2,
            InventoryType.Inventory3, InventoryType.Inventory4];
        foreach (var type in containers)
        {
            var container = inventory->GetInventoryContainer(type);
            if (container == null || !container->IsLoaded)
            {
                error = retainerPartsOnly ? "The current retainer’s storage is unavailable. Open its inventory and retry from its selling list." : "The carried inventory is still loading. Try the snapshot again in a moment.";
                return [];
            }
            for (var slot = 0; slot < container->Size; slot++)
            {
                var stock = container->GetInventorySlot(slot);
                if (stock == null || stock->IsEmpty() || stock->GetQuantity() == 0) continue;
                var itemId = stock->GetBaseItemId();
                if (itemId == 0 || (retainerPartsOnly && !IsSubmarinePartItem(itemId))) continue;
                // Bound items stay out of market actions and normal Retainer sell runs. The picker can display them, but active sales allow them only when whitelisted.
                // The game may still allow the retainer to sell those items for NPC base gil.
                if (IsBound(stock) && !includeBound && allowedBoundItemIds?.Contains(itemId) != true) { unmarketableSkipped++; continue; }
                if (!includeUnmarketable && !marketableItemIds.Contains(itemId) && additionalAllowedItemIds?.Contains(itemId) != true)
                { unmarketableSkipped++; continue; }
                // Normal market listing snapshots must apply live-slot eligibility too.
                // Additional allowed items belong to the separately protected NPC-sale path.
                if (!includeUnmarketable && additionalAllowedItemIds?.Contains(itemId) != true && !CanListOnMarketboard(stock))
                { unmarketableSkipped++; continue; }
                if (excludedItemIds.Contains(itemId)) { exceptionSkipped++; continue; }
                var name = ItemName(itemId);
                if (string.IsNullOrWhiteSpace(name)) { unmarketableSkipped++; continue; }
                result.Add(new CarriedItemCandidate(itemId, name, stock->IsHighQuality(),
                    stock->GetQuantity(), (int)type, slot));
            }
        }
        if (includeCrystals && !retainerPartsOnly)
        {
            // Crystals, shards and clusters live in their own container. They are listed after the
            // normal bags so the crystal keep/limit rules in the controller apply to them.
            var crystals = inventory->GetInventoryContainer(InventoryType.Crystals);
            if (crystals == null || !crystals->IsLoaded)
            {
                error = "The crystal inventory is still loading. Try again in a moment.";
                return [];
            }
            for (var slot = 0; slot < crystals->Size; slot++)
            {
                var stock = crystals->GetInventorySlot(slot);
                if (stock == null || stock->IsEmpty() || stock->GetQuantity() == 0) continue;
                var itemId = stock->GetBaseItemId();
                if (itemId == 0 || !marketableItemIds.Contains(itemId) || !CanListOnMarketboard(stock)) { unmarketableSkipped++; continue; }
                if (excludedItemIds.Contains(itemId)) { exceptionSkipped++; continue; }
                var name = ItemName(itemId);
                if (string.IsNullOrWhiteSpace(name)) { unmarketableSkipped++; continue; }
                result.Add(new CarriedItemCandidate(itemId, name, false, stock->GetQuantity(), (int)InventoryType.Crystals, slot));
            }
        }
        error = string.Empty;
        return result;
    }

    private static readonly InventoryType[] RetainerStoragePages = [
        InventoryType.RetainerPage1, InventoryType.RetainerPage2, InventoryType.RetainerPage3,
        InventoryType.RetainerPage4, InventoryType.RetainerPage5, InventoryType.RetainerPage6, InventoryType.RetainerPage7];

    public static bool IsRetainerStorage(int inventoryType) => Array.IndexOf(RetainerStoragePages, (InventoryType)inventoryType) >= 0;

    public static bool IsCrystalContainer(int inventoryType) => inventoryType == (int)InventoryType.Crystals;

    private static bool IsListableCarriedContainer(InventoryType type) =>
        type is InventoryType.Inventory1 or InventoryType.Inventory2 or InventoryType.Inventory3 or InventoryType.Inventory4
            or InventoryType.Crystals;

    public IReadOnlyList<CarriedItemCandidate> ReadSaddlebagInventory(out int untradeableSkipped, out string error)
    {
        var result = new List<CarriedItemCandidate>();
        untradeableSkipped = 0;
        error = "Log in before taking a saddlebag snapshot.";
        if (disposed || !player.IsLoaded || player.ContentId == 0) return result;
        var inventory = InventoryManager.Instance();
        if (inventory == null) { error = "The character inventory is not available yet."; return result; }

        InventoryType[] saddlebagContainers = [InventoryType.SaddleBag1, InventoryType.SaddleBag2,
            InventoryType.PremiumSaddleBag1, InventoryType.PremiumSaddleBag2];
        foreach (var type in saddlebagContainers)
        {
            var container = inventory->GetInventoryContainer(type);
            var premiumContainer = type is InventoryType.PremiumSaddleBag1 or InventoryType.PremiumSaddleBag2;
            // Premium containers do not exist for every character. The regular saddlebag must be
            // loaded, while unavailable premium containers are simply ignored.
            if (container == null || !container->IsLoaded)
            {
                if (premiumContainer) continue;
                error = "The chocobo saddlebag is still loading or unavailable. Try again in a moment.";
                return [];
            }

            for (var slot = 0; slot < container->Size; slot++)
            {
                var stock = container->GetInventorySlot(slot);
                if (stock == null || stock->IsEmpty() || stock->GetQuantity() == 0) continue;
                var itemId = stock->GetBaseItemId();
                if (itemId == 0) continue;
                if (IsBound(stock)) { untradeableSkipped++; continue; }
                var name = ItemName(itemId);
                if (string.IsNullOrWhiteSpace(name)) { untradeableSkipped++; continue; }
                result.Add(new CarriedItemCandidate(itemId, name, stock->IsHighQuality(),
                    stock->GetQuantity(), (int)type, slot));
            }
        }

        error = string.Empty;
        return result;
    }

    public bool TryReadCarriedStackQuantity(CarriedItemCandidate expected, out uint quantity, out string error)
    {
        quantity = 0;
        var type = (InventoryType)expected.InventoryType;
        if (!IsListableCarriedContainer(type))
        { error = "The original carried inventory slot is invalid."; return false; }
        var inventory = InventoryManager.Instance();
        var container = inventory == null ? null : inventory->GetInventoryContainer(type);
        if (container == null || !container->IsLoaded || expected.Slot < 0 || expected.Slot >= container->Size)
        { error = "The carried inventory is still loading."; return false; }
        var stock = container->GetInventorySlot(expected.Slot);
        if (stock == null)
        { error = "The original carried inventory slot is unavailable."; return false; }
        if (stock->IsEmpty()) { error = string.Empty; return true; }
        if (stock->GetBaseItemId() != expected.ItemId || stock->IsHighQuality() != expected.IsHq)
        { error = "The original inventory slot now contains a different item. The batch stopped."; return false; }
        if (!CanListOnMarketboard(stock)) { error = $"{expected.Name} is bound, untradeable, collectable, or market prohibited and cannot be listed."; return false; }
        quantity = stock->GetQuantity();
        error = string.Empty;
        return true;
    }

    public string? RetainerNameById(ulong retainerId)
    {
        if (retainerId == 0 || !player.IsLoaded) return null;
        var manager = RetainerManager.Instance();
        if (manager == null || !manager->IsReady) return null;
        var count = manager->GetRetainerCount();
        if (count > 10) return null;
        for (uint index = 0; index < count; index++)
        {
            var retainer = manager->GetRetainerBySortedIndex(index);
            if (retainer != null && retainer->RetainerId == retainerId) return retainer->NameString;
        }
        return null;
    }

    public IReadOnlySet<ulong> OwnRetainerIds()
    {
        return TryGetOwnRetainerIds(out var ids) ? ids : new HashSet<ulong>();
    }

    public bool TryGetOwnRetainerIds(out IReadOnlySet<ulong> ids)
    {
        var loadedIds = new HashSet<ulong>();
        ids = loadedIds;
        if (!player.IsLoaded || player.ContentId == 0) return false;
        var manager = RetainerManager.Instance();
        if (manager == null || !manager->IsReady) return false;
        var count = manager->GetRetainerCount();
        if (count > 10) return false;
        for (uint index = 0; index < count; index++)
        {
            var retainer = manager->GetRetainerBySortedIndex(index);
            if (retainer == null || retainer->RetainerId == 0) return false;
            loadedIds.Add(retainer->RetainerId);
        }
        ids = loadedIds;
        return true;
    }

    private ulong ventureAvailabilityCharacter;
    private readonly HashSet<ulong> availableVentureRetainers = [];

    private readonly Dictionary<ulong, (string Name, ushort Venture, long EndsAt, DateTimeOffset ChangedAt)> knownVentureTimers = [];
    public string VentureReadinessStatus { get; private set; } = "Waiting for retainer data.";
    public IReadOnlyList<string> GetCompletedVentureNames() => GetCompletedVentures().Select(v => v.Name).ToArray();

    public IReadOnlyList<(ulong Id, long EndsAt, string Name)> GetCompletedVentures()
    {
        if (!player.IsLoaded || ventureAvailabilityCharacter != player.ContentId)
        {
            availableVentureRetainers.Clear();
            knownVentureTimers.Clear();
            ventureAvailabilityCharacter = player.IsLoaded ? player.ContentId : 0;
        }
        if (!player.IsLoaded) { VentureReadinessStatus = "Waiting for character data."; return []; }
        var live = false;
        // Only refresh ownership/timers on the home world; otherwise retain this character's last observed data.
        if (player.CurrentWorld.RowId == player.HomeWorld.RowId && TryGetOwnRetainers(out var roster))
        {
            var manager = RetainerManager.Instance();
            availableVentureRetainers.Clear();
            var present = new HashSet<ulong>();
            for (uint index = 0; index < roster.Count; index++)
            {
                var retainer = manager->GetRetainerBySortedIndex(index);
                if (retainer == null || retainer->RetainerId == 0) continue;
                present.Add(retainer->RetainerId);
                // The native Available flag excludes inactive extra retainers without requiring an open picker.
                if (retainer->Available && retainer->ClassJob != 0) availableVentureRetainers.Add(retainer->RetainerId);
                knownVentureTimers[retainer->RetainerId] = (retainer->NameString, retainer->VentureId, retainer->VentureComplete, DateTimeOffset.UtcNow);
            }
            foreach (var id in knownVentureTimers.Keys.Where(id => !present.Contains(id)).ToArray()) knownVentureTimers.Remove(id);
            live = true;
        }
        VentureReadinessStatus = live ? "Readiness uses live retainer availability and venture timers." :
            knownVentureTimers.Count > 0 ? "Readiness uses this character's last observed retainer timers. Open the bell on your home world to refresh." :
            "Retainer data is not loaded yet. Open the bell on your home world once to load it.";
        var serverTime = FFXIVClientStructs.FFXIV.Client.System.Framework.Framework.GetServerTime();
        var now = serverTime > 0 ? serverTime : DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        return availableVentureRetainers.Where(id => knownVentureTimers.TryGetValue(id, out var timer) &&
            timer.Venture != 0 && timer.EndsAt > 0 && timer.EndsAt <= now).Select(id => (id, knownVentureTimers[id].EndsAt, knownVentureTimers[id].Name)).ToArray();
    }

    public bool IsRetainerStillOnVenture(RetainerIdentity expected, DateTimeOffset now)
    {
        if (!player.IsLoaded || player.CurrentWorld.RowId != player.HomeWorld.RowId) return false;
        var manager = RetainerManager.Instance();
        if (manager == null || !manager->IsReady) return false;
        var count = manager->GetRetainerCount();
        if (count is 0 or > 10) return false;
        for (uint i = 0; i < count; i++)
        {
            var retainer = manager->GetRetainerBySortedIndex(i);
            if (retainer == null || retainer->RetainerId != expected.RetainerId) continue;
            return retainer->Available && retainer->NameString == expected.Name &&
                retainer->VentureId != 0 && retainer->VentureComplete > now.AddMinutes(1).ToUnixTimeSeconds();
        }
        return false;
    }

    public const int RetainerMarketSlotLimit = 20;

    public bool TryGetPickerMarketItemCount(RetainerIdentity expected, out int count)
    {
        count = 0;
        if (!IsRetainerPickerVisible || !player.IsLoaded || player.CurrentWorld.RowId != player.HomeWorld.RowId)
            return false;
        var manager = RetainerManager.Instance();
        if (manager == null || !manager->IsReady) return false;
        var retainerCount = manager->GetRetainerCount();
        if (retainerCount is 0 or > 10) return false;
        for (uint index = 0; index < retainerCount; index++)
        {
            var retainer = manager->GetRetainerBySortedIndex(index);
            if (retainer == null || retainer->RetainerId != expected.RetainerId) continue;
            if (!retainer->Available || retainer->NameString != expected.Name ||
                retainer->MarketItemCount > RetainerMarketSlotLimit) return false;
            count = retainer->MarketItemCount;
            return true;
        }
        return false;
    }

    public bool TryGetOwnRetainers(out IReadOnlyList<RetainerIdentity> retainers)
    {
        var result = new List<RetainerIdentity>();
        retainers = result;
        if (!player.IsLoaded || player.ContentId == 0) return false;
        var manager = RetainerManager.Instance();
        if (manager == null || !manager->IsReady) return false;
        var count = manager->GetRetainerCount();
        if (count is 0 or > 10) return false;
        var ids = new HashSet<ulong>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        for (uint index = 0; index < count; index++)
        {
            var retainer = manager->GetRetainerBySortedIndex(index);
            if (retainer == null || retainer->RetainerId == 0) return false;
            var name = retainer->NameString;
            if (string.IsNullOrWhiteSpace(name) || !ids.Add(retainer->RetainerId) || !names.Add(name)) return false;
            result.Add(new RetainerIdentity(retainer->RetainerId, name, retainer->ClassJob, retainer->Level));
        }
        retainers = result;
        return true;
    }

    public bool TryGetRetainerPickerOrder(out IReadOnlyList<RetainerIdentity> retainers, out string error)
    {
        retainers = [];
        if (!TryReadRetainerPickerEntries(out var entries, out error)) return false;
        retainers = entries.Select(entry => entry.Retainer).ToArray();
        error = string.Empty;
        return true;
    }

    private bool TryReadRetainerPickerEntries(out List<RetainerPickerEntry> entries, out string error)
    {
        entries = [];
        var picker = (AtkUnitBase*)gameGui.GetAddonByName("RetainerList").Address;
        if (picker == null || !picker->IsReady || !picker->IsVisible)
        { error = "The retainer picker is not ready."; return false; }
        if (!TryGetOwnRetainers(out var roster))
        { error = "The retainer ownership list could not be read safely."; return false; }

        for (var index = 0; index < roster.Count; index++)
        {
            var valueIndex = 3 + index * 10;
            if (picker->AtkValues == null || valueIndex + 8 >= picker->AtkValuesCount)
            { error = "The retainer picker's visible rows could not be verified."; return false; }
            ref var nameValue = ref picker->AtkValues[valueIndex];
            if (nameValue.Type is not (AtkValueType.String or AtkValueType.ManagedString or AtkValueType.ConstString) ||
                nameValue.String.Value == null)
            { error = "The retainer picker's row names are unavailable."; return false; }
            var name = MemoryHelper.ReadSeStringNullTerminated((nint)nameValue.String.Value).TextValue;
            var matches = roster.Where(retainer => retainer.Name == name).ToArray();
            if (matches.Length != 1)
            { error = "A retainer picker row could not be matched uniquely to your roster."; return false; }
            ref var activeValue = ref picker->AtkValues[valueIndex + 8];
            if (activeValue.Type != AtkValueType.Bool)
            { error = "The game's retainer availability flag could not be verified."; return false; }
            entries.Add(new RetainerPickerEntry(matches[0], activeValue.Bool));
        }
        if (entries.Count != roster.Count)
        { error = "The retainer picker did not show the complete retainer roster."; return false; }
        error = string.Empty;
        return true;
    }
    public bool TryCloseRetainerSellList(MarketSession expected, out string error)
    {
        if (IsSessionIdentityChanged(expected))
        { error = "The active retainer changed before the sale list could be closed."; return false; }
        if (GetSellAddon() != null || IsComparisonVisible)
        { error = "Close the item price and comparison windows before moving to another retainer."; return false; }
        var list = (AtkUnitBase*)gameGui.GetAddonByName("RetainerSellList").Address;
        if (list == null || !list->IsReady || !list->IsVisible)
        { error = "The current retainer's selling list is no longer open."; return false; }
        if (!list->Close(true))
        { error = "The game did not close the current retainer's selling list."; return false; }
        error = string.Empty;
        return true;
    }

    public bool TrySelectRetainerById(RetainerIdentity expected, out bool unavailable, out string error)
    {
        unavailable = false;
        if (!TryReadRetainerPickerEntries(out var entries, out error)) return false;

        var rowIndex = -1;
        for (var index = 0; index < entries.Count; index++)
        {
            var entry = entries[index];
            if (entry.Retainer.RetainerId != expected.RetainerId || entry.Retainer.Name != expected.Name) continue;
            if (rowIndex != -1)
            { error = "More than one retainer row matches the queued identity; selection was stopped safely."; return false; }
            rowIndex = index;
            if (!entry.IsAvailable)
            {
                unavailable = true;
                error = string.Empty;
                return false;
            }
        }
        if (rowIndex < 0)
        { error = "The queued retainer was not found in the visible picker."; return false; }

        var callback = stackalloc AtkValue[4];
        callback[0] = new AtkValue { Type = AtkValueType.Int, Int = 2 };
        callback[1] = new AtkValue { Type = AtkValueType.UInt, UInt = (uint)rowIndex };
        callback[2] = default;
        callback[3] = default;
        var picker = (AtkUnitBase*)gameGui.GetAddonByName("RetainerList").Address;
        if (picker == null || !picker->IsReady || !picker->IsVisible)
        { error = "The retainer picker closed before selection."; return false; }
        picker->FireCallback(4, callback, true);
        error = string.Empty;
        return true;
    }
    public bool TrySelectRetainerMenuEntry(Func<string, bool> match, out string selectedText, out string error)
    {
        selectedText = string.Empty;
        var menu = (AddonSelectString*)gameGui.GetAddonByName("SelectString").Address;
        if (menu == null || !menu->IsReady || !menu->IsVisible)
        { error = "The retainer option menu is not open."; return false; }
        var popup = menu->PopupMenu.PopupMenu;
        if (popup.EntryNames == null || popup.EntryCount is <= 0 or > 64)
        { error = "The retainer option menu entries could not be read safely."; return false; }
        var matchIndex = -1;
        for (var index = 0; index < popup.EntryCount; index++)
        {
            var name = popup.EntryNames[index].Value;
            if (name == null) continue;
            var text = MemoryHelper.ReadSeStringNullTerminated((nint)name).TextValue;
            if (!match(text)) continue;
            if (matchIndex >= 0)
            { error = "The retainer option menu contains multiple matching entries; no choice was made."; return false; }
            matchIndex = index;
            selectedText = text;
        }
        if (matchIndex < 0)
        { error = "The expected retainer option was not found in the menu."; return false; }
        var callback = stackalloc AtkValue[1];
        callback[0] = new AtkValue { Type = AtkValueType.Int, Int = matchIndex };
        menu->FireCallback(1, callback, true);
        error = string.Empty;
        return true;
    }

    public bool TryAdvanceRetainerDialogue(RetainerIdentity expected, ulong previouslySelectedRetainerId, out string error)
    {
        var addon = (AtkUnitBase*)gameGui.GetAddonByName("Talk").Address;
        if (addon == null || !addon->IsReady || !addon->IsVisible)
        { error = "The retainer dialogue is no longer open."; return false; }
        if (IsRetainerPickerVisible)
        { error = "The retainer picker is still open; the dialogue was not advanced."; return false; }
        // RetainerManager.LastSelectedRetainerId can remain unset or refer to the previous
        // retainer while the Talk greeting is displayed. The selection callback has already
        // targeted `expected`; allow that transition state, but reject any other resolved ID.
        if (TryGetSelectedRetainerId(out var selectedId) && selectedId != expected.RetainerId &&
            selectedId != previouslySelectedRetainerId)
        { error = "The selected retainer no longer matches the queued retainer."; return false; }

        var stage = AtkStage.Instance();
        if (stage == null)
        { error = "The game's dialogue input handler is not available."; return false; }

        // Advance the active retainer dialogue during Auto update, including greeting and departure screens.
        var click = stackalloc AtkEvent[1];
        click[0] = new AtkEvent
        {
            Listener = (AtkEventListener*)addon,
            Target = &stage->AtkEventTarget,
            State = new() { StateFlags = (AtkEventStateFlags)132 }
        };
        var data = stackalloc AtkEventData[1];
        data[0] = default;
        addon->ReceiveEvent(AtkEventType.MouseDown, 0, click, data);
        addon->ReceiveEvent(AtkEventType.MouseClick, 0, click, data);
        addon->ReceiveEvent(AtkEventType.MouseUp, 0, click, data);
        error = string.Empty;
        return true;
    }
    public bool TryFillPrice(SellItem expected, uint price, out string error)
    {
        if (price is 0 or > MaximumPrice)
        {
            error = "Price must be between 1 and 999,999,999 gil.";
            return false;
        }
        if (!MatchesCurrentDialog(expected, true, out _, out error)) return false;
        var addon = GetSellAddon();
        var agent = AgentRetainer.Instance();
        var agentView = RetainerAgentView.For(agent);
        if (addon == null || agentView == null || addon->AskingPrice == null ||
            price > agentView->SellPriceLimit)
        {
            error = "The game does not currently allow this price.";
            return false;
        }
        // Trigger the numeric component's normal value callback so the agent receives the price too.
        addon->AskingPrice->InnerSetValue((int)price, true, false);
        if (addon->AskingPrice->Value != price || agentView->SellUnitPrice != price)
        {
            error = "The game's price field did not accept the update. Nothing was confirmed.";
            return false;
        }
        error = string.Empty;
        return true;
    }

    public bool TrySetNewListingQuantity(SellItem expected, uint quantity, out SellItem updated, out string error)
    {
        updated = null!;
        if (expected.IsExisting || expected.DialogGeneration == 0 || quantity == 0 || quantity > expected.Quantity)
        { error = "Choose a valid quantity for a new inventory listing."; return false; }
        if (!MatchesCurrentDialog(expected, true, out _, out error)) return false;
        var addon = GetSellAddon();
        var agent = AgentRetainer.Instance();
        var agentView = RetainerAgentView.For(agent);
        if (addon == null || agentView == null || addon->Quantity == null)
        { error = "The game's sale quantity field is unavailable."; return false; }

        // Use the game's numeric-input callback so its retainer agent receives the quantity too.
        addon->Quantity->InnerSetValue((int)quantity, true, false);
        if (addon->Quantity->Value != quantity || agentView->SellQuantity != quantity)
        { error = "The game's sale quantity field did not accept the batch size. No listing was confirmed."; return false; }
        if (!TryReadSellItem(out updated, out error)) return false;
        if (updated.ItemId != expected.ItemId || updated.IsHq != expected.IsHq || updated.Slot != expected.Slot ||
            updated.InventoryType != expected.InventoryType || updated.Quantity != quantity)
        { error = "The sale item changed while its batch size was being set. No listing was confirmed."; return false; }
        return true;
    }

    public bool TryOpenExisting(SellItem expected, out string error)
    {
        if (!expected.IsExisting)
        {
            error = "This is not an existing retainer listing.";
            return false;
        }
        if (GetSellAddon() != null || IsAddonReady("ItemSearchResult"))
        {
            error = "Close the current price or comparison window first.";
            return false;
        }
        if (!TryReadExistingPrice(expected, out var currentPrice, out error)) return false;
        if (currentPrice != expected.CurrentPrice)
        {
            error = "This listing's price changed. Review it again.";
            return false;
        }
        var agent = AgentRetainer.Instance();
        if (RetainerAgentView.For(agent) == null || !agent->IsAgentActive())
        { error = "The active retainer changed. Reopen its sale list and retry."; return false; }
        return OpenRetainerSell(agent, InventoryType.RetainerMarket, checked((ushort)expected.Slot), out error);
    }

    private bool debugInventorySelector;
    private long selectorAttempt;

    public bool TryOpenInventoryItem(CarriedItemCandidate expected, out string error, bool diagnostics = false)
    {
        if (!TryGetSession(out _, out error)) return false;
        if (GetSellAddon() != null || IsAddonReady("ItemSearchResult"))
        {
            error = "Close the current price or comparison window before opening another item.";
            return false;
        }
        var type = (InventoryType)expected.InventoryType;
        if (!(IsListableCarriedContainer(type) || (IsRetainerStorage(expected.InventoryType) && IsSubmarinePartItem(expected.ItemId))) ||
            !TryGetStock(type, expected.Slot, out var stock, out error)) return false;
        if (stock->GetBaseItemId() != expected.ItemId || stock->IsHighQuality() != expected.IsHq ||
            stock->GetQuantity() != expected.Quantity)
        {
            error = "That inventory slot changed after the snapshot. Take a fresh snapshot before opening it.";
            return false;
        }
        if (!CanListOnMarketboard(stock))
        {
            error = $"{expected.Name} is bound, untradeable, collectable, or market prohibited. It was skipped.";
            return false;
        }
        var agent = AgentRetainer.Instance();
        if (RetainerAgentView.For(agent) == null || !agent->IsAgentActive())
        { error = "The active retainer changed. Reopen its sale list and retry."; return false; }
        debugInventorySelector = diagnostics;
        selectorAttempt++;
        if (diagnostics)
        {
            var view = RetainerAgentView.For(agent);
            log.Information("[Listing selector {Attempt}] Request item={Item} HQ={HQ} quantity={Quantity} inventory={Inventory} slot={Slot}; sellListVisible={ListVisible}, sellVisible={SellVisible}, comparisonVisible={CompareVisible}; agent inventory={AgentInventory} slot={AgentSlot} sellAddon={Addon}",
                selectorAttempt, expected.ItemId, expected.IsHq, expected.Quantity, expected.InventoryType, expected.Slot,
                IsRetainerSellListVisible, IsSellWindowVisible, IsComparisonVisible,
                (int)view->SellInventoryType, view->SellInventorySlot, view->SellAddonId);
        }
        return OpenRetainerSell(agent, type, checked((ushort)expected.Slot), out error);
    }

    public bool TryOpenListingReturnMenu(SellItem expected, out string error)
    {
        if (!expected.IsExisting || !TryReadExistingPrice(expected, out var price, out error))
        { error = "Listing could not be verified before withdrawal."; return false; }
        if (price != expected.CurrentPrice) { error = "Listing price changed before withdrawal."; return false; }
        if (IsSessionIdentityChanged(expected.Session)) { error = "Retainer changed before withdrawal."; return false; }
        var context = AgentInventoryContext.Instance();
        if (context == null) { error = "Inventory context unavailable."; return false; }
        var owner = gameGui.GetAddonByName<AtkUnitBase>("RetainerSellList");
        if (owner == null || !owner->IsVisible || !owner->IsReady)
        { error = "Wait for the retainer selling list before opening the withdrawal menu."; return false; }
        context->OpenForItemSlot(InventoryType.RetainerMarket, expected.Slot, 0, owner->Id);
        error = "";
        return true;
    }

    public bool TrySelectListingReturn(SellItem expected, out bool pending, out string error)
    {
        pending = false;
        if (!TryReadExistingPrice(expected, out var price, out error) || price != expected.CurrentPrice || IsSessionIdentityChanged(expected.Session))
        { error = "Listing or retainer changed before withdrawal; no withdrawal submitted."; return false; }
        var context = AgentInventoryContext.Instance();
        if (context == null) { error = "Inventory context unavailable."; return false; }
        // RetainerMarket can expose the standard inventory-context retrieval command,
        // not just the sell-list-specific "Return Items to Inventory" label.
        // Resolve exact localized labels; never select Retrieve Quantity or a sale command.
        var english = data.GetExcelSheet<Addon>(Dalamud.Game.ClientLanguage.English);
        var localizedSheet = data.GetExcelSheet<Addon>();
        var returnLabels = english.Where(row =>
                row.Text.ToString().Equals("Return Items to Inventory", StringComparison.OrdinalIgnoreCase) ||
                row.Text.ToString().Equals("Retrieve from Retainer", StringComparison.OrdinalIgnoreCase))
            .Select(row => localizedSheet.GetRow(row.RowId).Text.ToString().Trim())
            .Where(text => text.Length > 0).ToHashSet(StringComparer.Ordinal);
        if (returnLabels.Count == 0) { error = "Retainer withdrawal labels unavailable."; return false; }
        if (context->TargetInventoryId != InventoryType.RetainerMarket || context->TargetInventorySlotId != expected.Slot)
        { error = "Withdrawal menu targets a different listing."; return false; }
        var menu = gameGui.GetAddonByName<AtkUnitBase>("ContextMenu");
        error = "Retainer withdrawal is unavailable or disabled; no withdrawal submitted.";
        if (menu == null || !menu->IsVisible || !menu->IsReady || menu->AtkValues == null || menu->AtkValuesCount < 9)
        { pending = true; error = ""; return false; }
        var list = menu->GetComponentListById(2);
        if (list == null) { pending = true; error = ""; return false; }
        int count = list->GetItemCount();
        if (count < 1 || count > 32) { pending = true; error = ""; return false; }
        var observedLabels = new List<string>();
        for (int i = 0; i < count; i++)
        {
            // Read the actual list labels rather than assuming a fixed AtkValues string offset.
            var labelPointer = list->GetItemLabel(i);
            if (labelPointer.Value == null) { pending = true; continue; }
            var actual = Dalamud.Game.Text.SeStringHandling.SeString.Parse(labelPointer.Value).TextValue;
            observedLabels.Add(actual);
            if (!returnLabels.Contains(actual.Trim())) continue;
            if (list->GetItemDisabledState(i) || context->IsContextItemDisabled(i))
            { error = "Retainer withdrawal is disabled for this listing; no withdrawal submitted."; return false; }
            AtkValue* args = stackalloc AtkValue[3];
            args[0] = new AtkValue { Type = AtkValueType.Int, Int = 0 };
            args[1] = new AtkValue { Type = AtkValueType.Int, Int = i };
            args[2] = new AtkValue { Type = AtkValueType.Int, Int = 0 };
            menu->FireCallback(3, args, true);
            error = ""; return true;
        }
        pending = true;
        error = "Waiting for retainer withdrawal (Return Items to Inventory / Retrieve from Retainer). Observed menu: " + string.Join(" | ", observedLabels);
        return false;
    }

    public uint VendorUnitPrice(uint itemId, bool isHq)
    {
        var price = data.GetExcelSheet<Item>().GetRowOrDefault(itemId)?.PriceLow ?? 0;
        return isHq ? checked((uint)(price * 11 / 10)) : price;
    }

    // Submersible parts (Shark-class Pressure Hull and so on): the item points at a SubmarinePart row.
    public bool IsSubmarinePartItem(uint itemId)
    {
        if (data.GetExcelSheet<Item>().GetRowOrDefault(itemId) is not { } item || item.AdditionalData.RowId == 0) return false;
        return item.Name.ToString().Contains("-class", StringComparison.OrdinalIgnoreCase) &&
               data.GetExcelSheet<SubmarinePart>().GetRowOrDefault(item.AdditionalData.RowId) is { RepairMaterials: > 0 };
    }

    public bool CanVendorItem(uint itemId) => data.GetExcelSheet<Item>().GetRowOrDefault(itemId) is { PriceLow: > 0 };

    public bool TrySellInventoryItemThroughRetainer(CarriedItemCandidate expected, MarketSession expectedSession,
        bool allowBound, out string error)
    {
        if (!CanVendorItem(expected.ItemId)) { error = "This item has no NPC selling price and cannot be vendored."; return false; }
        if (!TryGetSession(out var session, out error)) return false;
        if (session.ContentId != expectedSession.ContentId || session.RetainerId != expectedSession.RetainerId ||
            session.WorldId != expectedSession.WorldId)
        {
            error = "The active retainer changed. Reopen its inventory-selling screen before continuing.";
            return false;
        }
        if (retainerItemCommandAction is null)
        {
            error = RetainerSaleAvailabilityError ?? "The retainer's inventory sale action is unavailable on this client build.";
            return false;
        }
        var type = (InventoryType)expected.InventoryType;
        if (type is not (InventoryType.Inventory1 or InventoryType.Inventory2 or InventoryType.Inventory3 or InventoryType.Inventory4))
        { error = "The selected item is not in carried inventory."; return false; }
        if (!TryGetStock(type, expected.Slot, out var stock, out error)) return false;
        if (stock->GetBaseItemId() != expected.ItemId || stock->IsHighQuality() != expected.IsHq ||
            stock->GetQuantity() != expected.Quantity)
        { error = "The inventory item changed before the retainer sale. The run stopped safely."; return false; }
        if (IsBound(stock) && !allowBound)
        { error = $"{expected.Name} is bound and cannot be sold. It was skipped."; return false; }

        var agent = AgentRetainer.Instance();
        if (agent == null || !agent->IsAgentActive())
        { error = "The active retainer is no longer available."; return false; }

        try
        {
            // The game's Have Retainer Sell Items command is command 5 on AgentRetainer's item-command submodule.
            retainerItemCommandAction((nint)agent + 40, (uint)expected.Slot, type, 0, HaveRetainerSellItemsCommand);
            error = string.Empty;
            return true;
        }
        catch (Exception ex)
        {
            error = "The retainer's item sale action failed. No next item was attempted.";
            log.Warning(ex, "Calling the retainer sale action failed for {ItemName} in slot {Slot}.", expected.Name, expected.Slot);
            return false;
        }
    }

    public bool TryGetCarriedItemTotal(uint itemId, bool isHq, out uint quantity, out string error)
    {
        quantity = 0;
        var inventory = InventoryManager.Instance();
        if (inventory == null) { error = "The carried inventory is not available."; return false; }
        foreach (var type in new[] { InventoryType.Inventory1, InventoryType.Inventory2,
                     InventoryType.Inventory3, InventoryType.Inventory4 })
        {
            var container = inventory->GetInventoryContainer(type);
            if (container == null || !container->IsLoaded)
            { error = "The carried inventory is still updating."; return false; }
            for (var slot = 0; slot < container->Size; slot++)
            {
                var stock = container->GetInventorySlot(slot);
                if (stock == null || stock->IsEmpty() || stock->GetBaseItemId() != itemId || stock->IsHighQuality() != isHq)
                    continue;
                quantity = checked(quantity + stock->GetQuantity());
            }
        }
        error = string.Empty;
        return true;
    }

    private bool OpenRetainerSell(AgentRetainer* agent, InventoryType inventoryType, ushort slot, out string error)
    {
        if (openRetainerSell is null)
        {
            error = ItemSelectorAvailabilityError ?? "The game's retainer item selector is unavailable.";
            return false;
        }
        try
        {
            openRetainerSell(agent, inventoryType, slot);
            error = string.Empty;
            return true;
        }
        catch (Exception ex)
        {
            error = "The retainer item selector failed on this client build. No listing was changed.";
            log.Warning(ex, "Opening a retainer listing item failed.");
            return false;
        }
    }

    public bool TrySetExistingPrice(SellItem expected, uint price, out string error)
    {
        if (!expected.IsExisting || expected.DialogGeneration == 0)
        {
            error = "Open and recheck the existing listing before applying its price.";
            return false;
        }
        if (!TryFillPrice(expected, price, out error)) return false;
        if (!MatchesCurrentDialog(expected with { CurrentPrice = price }, true, out _, out error)) return false;
        var addon = GetSellAddon();
        if (addon == null) { error = "The sell window closed."; return false; }
        return ClickRegisteredButton(addon->Confirm, (AtkUnitBase*)addon, out error);
    }

    public bool TryConfirmNewListing(SellItem expected, uint price, out string error)
    {
        if (expected.IsExisting || expected.DialogGeneration == 0)
        {
            error = "Open a new inventory item for sale before confirming a listing.";
            return false;
        }
        if (!TryFillPrice(expected, price, out error)) return false;
        if (!MatchesCurrentDialog(expected with { CurrentPrice = price }, true, out _, out error)) return false;
        var addon = GetSellAddon();
        if (addon == null) { error = "The sell window closed before the listing could be confirmed."; return false; }
        return ClickRegisteredButton(addon->Confirm, (AtkUnitBase*)addon, out error);
    }

    public bool TryReadExistingPrice(SellItem expected, out uint price, out string error)
    {
        price = 0;
        var listings = ReadExistingListings(out error);
        if (error.Length > 0) return false;
        var current = listings.FirstOrDefault(x => SameStock(x, expected));
        if (current == null)
        {
            error = "The retainer, item, quality, quantity or inventory slot changed.";
            return false;
        }
        price = current.CurrentPrice;
        return true;
    }

    public bool RequestCompare(SellItem expected, out string error)
    {
        if (LocalAvailabilityError != null) { error = LocalAvailabilityError; return false; }
        if (boardSearchItemId != 0)
        {
            if (!boardSearchComplete)
            { error = "A marketboard item search is still finishing."; return false; }
            if (!TryCloseMarketBoardSearchResult(boardSearchItemId, out error)) return false;
        }
        if (!MatchesCurrentDialog(expected, true, out _, out error)) return false;
        var proxy = InfoProxyItemSearch.Instance();
        var addon = GetSellAddon();
        if (proxy == null || addon == null)
        {
            error = "The marketboard search is not available.";
            return false;
        }
        if (IsLocalSearchBusy)
        {
            error = "The previous marketboard search is still finishing.";
            return false;
        }
        if (IsComparisonVisible)
        {
            error = "A market comparison is already open. Close it before continuing.";
            return false;
        }
        compareItem = expected;
        localSnapshot = null;
        resultReceived = false;
        requestComplete = false;
        expectedListingCount = -1;
        LastLocalRequestError = 0;
        localError = "Waiting for the complete local market response.";
        var clicked = ClickRegisteredButton(addon->ComparePrices, (AtkUnitBase*)addon, out error);
        log.Information("[Live repricing] Compare prices item={Item} retainer={Retainer} dialog={Dialog} nativeFlag={Flag} clickSent={Clicked} error={Error}",
            expected.ItemId, expected.Session.RetainerId, expected.DialogGeneration, proxy->WaitingForListings, clicked, error);
        if (!clicked)
        {
            compareItem = null;
            return false;
        }
        return true;
    }

    private bool boardSearchResultClicked;
    public string MarketboardSearchProgress => boardSearchResultReceived
        ? $"Received listings header; waiting for {boardSearchExpectedListingCount} verified listing(s)."
        : boardSearchResultClicked
            ? "Selected the matching item; waiting for its listings response."
            : "Searching the item name; waiting for a matching item result.";

    public bool TryStartMarketBoardSearch(uint itemId, out string error)
    {
        error = "Open a marketboard before searching these items.";
        if (itemId == 0 || !IsMarketBoardOpen) return false;
        if (LocalAvailabilityError is not null) { error = LocalAvailabilityError; return false; }
        if (boardSearchItemId != 0)
        {
            if (!boardSearchComplete)
            {
                error = "The previous item search has not completed yet.";
                return false;
            }
            if (!TryCloseMarketBoardSearchResult(boardSearchItemId, out error)) return false;
        }
        var proxy = InfoProxyItemSearch.Instance();
        var agent = AgentItemSearch.Instance();
        if (proxy == null || agent == null)
        {
            error = "The game's marketboard search is unavailable on this client build.";
            return false;
        }
        if (IsComparisonVisible)
        {
            error = "Close the current item listings window before starting the lookup.";
            return false;
        }
        boardSearchItemId = itemId;
        boardSearchExpectedListingCount = -1;
        boardSearchResultReceived = false;
        boardSearchComplete = false;
        boardSearchSnapshot = null;
        boardSearchError = "Waiting for the marketboard response.";
        var search = (AddonItemSearch*)gameGui.GetAddonByName("ItemSearch").Address;
        if (search == null || search->SearchTextInput == null)
        { ResetBoardSearch(); error = "The marketboard item search input is unavailable."; return false; }
        search->SetModeFilter(AddonItemSearch.SearchMode.Normal, 0);
        var searchName = ItemName(itemId);
        search->SearchTextInput->SetText(searchName);
        search->SearchText.SetString(searchName);
        agent->ListingPageLoaded = false;
        boardSearchResultClicked = false;
        if (!ClickRegisteredButton(search->SearchButton, &search->AtkUnitBase, out error))
        {
            ResetBoardSearch();
            error = "Could not activate the marketboard Search button: " + error;
            return false;
        }
        error = string.Empty;
        return true;
    }

    public bool TryGetMarketBoardSearchResult(uint itemId, out bool complete, out PriceSnapshot? snapshot, out string error)
    {
        complete = false;
        snapshot = null;
        error = string.Empty;
        if (boardSearchItemId != itemId)
        {
            error = "The active marketboard request changed; this item remains queued.";
            return false;
        }
        // Run the normal item-name search first, then click its matching result.
        // Opening the agent alone does not initiate the game's listings UI flow.
        if (!boardSearchResultClicked && !boardSearchResultReceived && !IsComparisonVisible)
        {
            var agent = AgentItemSearch.Instance();
            var search = (AddonItemSearch*)gameGui.GetAddonByName("ItemSearch").Address;
            if (agent != null && agent->ListingPageLoaded && search != null && search->ResultsList != null)
            {
                for (var i = 0; i < Math.Min((int)agent->ListingPageItemCount, 100); i++)
                {
                    if (agent->ListingPageItems[i].ItemId != itemId) continue;
                    if (i >= search->ResultsList->ListLength) break;
                    var list = search->ResultsList;
                    if (!search->IsReady || list->IsUpdatePending || list->GetItemDisabledState(i)) break;
                    if (list->GetItemRenderer(i) == null) break;
                    // Results are list rows. Let the list construct its normal click event,
                    // including the selected index and renderer, instead of fabricating a button click.
                    list->SelectItem(i);
                    list->DispatchItemEvent(i, AtkEventType.ListItemClick);
                    boardSearchResultClicked = true;
                    break;
                }
            }
        }
        if (boardSearchResultReceived && !boardSearchComplete)
            CaptureBoardSearchSnapshot(InfoProxyItemSearch.Instance());
        // Keep verified listings visible briefly before the controller closes them.
        complete = boardSearchComplete && (boardSearchSnapshot is null || DateTimeOffset.UtcNow >= boardSearchCloseNotBefore);
        if (!complete) return true;
        snapshot = boardSearchSnapshot;
        error = boardSearchError;
        return true;
    }

    public bool TryCloseMarketBoardSearchResult(uint expectedItemId, out string error)
    {
        error = string.Empty;
        if (boardSearchItemId != expectedItemId || !boardSearchComplete)
        { error = "The marketboard search result was not verified."; return false; }
        if (IsComparisonVisible)
        {
            var agent = AgentItemSearch.Instance();
            if (agent == null || agent->ResultItemId != expectedItemId)
            { error = "The open listings window belongs to another item; it was left open."; return false; }
            var comparison = (AtkUnitBase*)gameGui.GetAddonByName("ItemSearchResult").Address;
            if (comparison == null || !comparison->IsReady || !comparison->IsVisible)
            { error = "The marketboard listings window changed before it could be closed."; return false; }
            comparison->Close(true);
        }
        ResetBoardSearch();
        return true;
    }

    private void ResetBoardSearch()
    {
        boardSearchItemId = 0;
        boardSearchCloseNotBefore = default;
        boardSearchResultClicked = false;
        boardSearchExpectedListingCount = -1;
        boardSearchResultReceived = false;
        boardSearchComplete = false;
        boardSearchSnapshot = null;
        boardSearchError = string.Empty;
    }

    public bool TryGetLocalSnapshot(SellItem expected, out PriceSnapshot? snapshot, out string error)
    {
        snapshot = null;
        error = "";
        if (LocalAvailabilityError is not null) { error = LocalAvailabilityError; return false; }
        if (compareItem == null || !SameStock(compareItem, expected) ||
            compareItem.DialogGeneration != expected.DialogGeneration ||
            !MatchesCurrentDialog(expected, true, out _, out error)) return false;
        // EndRequest normally captures this, but some client builds expose the completed proxy state
        // to the framework update before the hooked callback runs. Recover from that state rather than
        // leaving the caller waiting until its timeout.
        var proxy = InfoProxyItemSearch.Instance();
        if (localSnapshot == null && resultReceived && proxy != null)
            CaptureLocalSnapshot(proxy);
        if (localSnapshot == null)
        {
            if (requestComplete && !string.IsNullOrEmpty(localError)) error = localError;
            return false;
        }
        snapshot = localSnapshot;
        error = string.Empty;
        return true;
    }

    // Dalamud supplies the same history rows used by the game's History window.
    // Copy only rows received for this fresh comparison; never reuse a previous item/session.
    public bool TryCloseCompare(SellItem expected, out string error)
    {
        if (!MatchesCurrentDialog(expected, false, out _, out error)) return false;
        var comparison = (AtkUnitBase*)gameGui.GetAddonByName("ItemSearchResult").Address;
        if (comparison == null || !comparison->IsReady || !comparison->IsVisible) { error = string.Empty; return true; }
        // No comparison was requested since this price window opened, so the one on screen is a leftover from
        // the previous item that was still closing (seen 14-12-2026 after a listing). Closing it loses nothing.
        if (compareItem == null) { comparison->Close(true); error = string.Empty; return true; }
        var search = AgentItemSearch.Instance();
        if (!SameStock(compareItem, expected) ||
            compareItem.DialogGeneration != expected.DialogGeneration || search == null ||
            search->ResultItemId != expected.ItemId)
        {
            error = "The comparison window belongs to another item; it was left open.";
            return false;
        }
        comparison->Close(true);
        error = string.Empty;
        return true;
    }

    public bool TryClosePriceWindows(SellItem expected, out string error)
    {
        if (!TryCloseCompare(expected, out error)) return false;
        if (!MatchesCurrentDialog(expected, false, out _, out error)) return false;
        var addon = GetSellAddon();
        if (addon == null) { error = "The price window closed."; return false; }
        return ClickRegisteredButton(addon->Cancel, (AtkUnitBase*)addon, out error);
    }

    private void OnSellLifecycle(AddonEvent eventType, AddonArgs args)
    {
        if (debugInventorySelector)
        {
            var view = RetainerAgentView.For(AgentRetainer.Instance());
            if (view != null)
                log.Information("[Listing selector {Attempt}] RetainerSell {Event}; actual inventory={Inventory} slot={Slot} quantity={Quantity} unitPrice={Price} addon={Addon}",
                    selectorAttempt, eventType, (int)view->SellInventoryType, view->SellInventorySlot,
                    view->SellQuantity, view->SellUnitPrice, view->SellAddonId);
        }
        DialogGeneration++;
        sellAddress = eventType == AddonEvent.PostSetup ? args.Addon.Address : 0;
        sellWasVisible = false;
        compareItem = null;
        localSnapshot = null;
        resultReceived = false;
        requestComplete = false;
    }

    private AddonRetainerSell* GetSellAddon()
    {
        var addon = (AddonRetainerSell*)gameGui.GetAddonByName("RetainerSell").Address;
        if (addon == null || !addon->IsReady || !addon->IsVisible)
        {
            sellWasVisible = false;
            return null;
        }
        var agentView = RetainerAgentView.For(AgentRetainer.Instance());
        if (agentView == null || agentView->SellAddonId != addon->Id) return null;
        if (!sellWasVisible)
        {
            sellWasVisible = true;
            DialogGeneration++;
            compareItem = null;
            localSnapshot = null;
        }
        if (sellAddress != (nint)addon)
        {
            sellAddress = (nint)addon;
            DialogGeneration++;
        }
        return addon;
    }

    private bool IsAddonReady(string name)
    {
        var addon = (AtkUnitBase*)gameGui.GetAddonByName(name).Address;
        return addon != null && addon->IsReady;
    }

    private bool IsAddonVisible(string name)
    {
        var addon = (AtkUnitBase*)gameGui.GetAddonByName(name).Address;
        return addon != null && addon->IsReady && addon->IsVisible;
    }

    private bool MatchesCurrentDialog(SellItem expected, bool requireSamePrice, out SellItem current, out string error)
    {
        if (!TryReadSellItem(out current, out error)) return false;
        if (expected.DialogGeneration == 0 || expected.DialogGeneration != current.DialogGeneration ||
            !SameStock(expected, current) || requireSamePrice && expected.CurrentPrice != current.CurrentPrice)
        {
            error = "The item, price, quantity, retainer or sell window changed. Get a fresh quote.";
            return false;
        }
        return true;
    }

    private static bool SameStock(SellItem a, SellItem b) =>
        a.Session.ContentId == b.Session.ContentId && a.Session.RetainerId == b.Session.RetainerId &&
        a.Session.WorldId == b.Session.WorldId && a.ItemId == b.ItemId && a.IsHq == b.IsHq &&
        a.Quantity == b.Quantity && a.InventoryType == b.InventoryType && a.Slot == b.Slot;

    private static bool TryGetStock(InventoryType type, int slot, out InventoryItem* stock, out string error)
    {
        stock = null;
        error = "The item's inventory slot is not loaded.";
        var inventory = InventoryManager.Instance();
        if (inventory == null || slot < 0) return false;
        var container = inventory->GetInventoryContainer(type);
        if (container == null || !container->IsLoaded || slot >= container->Size) return false;
        stock = container->GetInventorySlot(slot);
        if (stock == null || stock->IsEmpty() || stock->GetBaseItemId() == 0) return false;
        error = string.Empty;
        return true;
    }

    // Recheck the live slot at every market entry point, even if a stale snapshot or
    // whitelist previously admitted it. NPC selling has separate eligibility rules.
    private bool CanListOnMarketboard(InventoryItem* stock)
    {
        if (stock == null || stock->IsEmpty() || IsBound(stock) || stock->IsCollectable()) return false;
        if ((stock->GetFlags() & InventoryItem.ItemFlags.CompanyCrestApplied) != 0) return false;
        var row = data.GetExcelSheet<Item>().GetRowOrDefault(stock->GetBaseItemId());
        return row is { IsUntradable: false } item && item.ItemSearchCategory.RowId != 0;
    }

    private static bool IsBound(InventoryItem* stock) =>
        stock != null && stock->GetSpiritbondOrCollectability() != 0;

    private string ItemName(uint id) => data.GetExcelSheet<Item>().GetRow(id).Name.ToString();

    private static bool ClickRegisteredButton(AtkComponentButton* button, AtkUnitBase* owner, out string error)
    {
        error = "The game's button is not ready or its registered action could not be identified.";
        if (button == null || button->OwnerNode == null || !button->IsEnabled || owner == null || !owner->IsReady)
            return false;
        var node = &button->OwnerNode->AtkResNode;
        AtkEvent* matched = null;
        var count = 0;
        for (var evt = node->AtkEventManager.Event; evt != null && count++ < 64; evt = evt->NextEvent)
        {
            if (evt->State.EventType != AtkEventType.ButtonClick || evt->Listener != (AtkEventListener*)owner ||
                (evt->State.StateFlags & AtkEventStateFlags.IsGlobalEvent) != 0) continue;
            if (matched != null) return false;
            matched = evt;
        }
        if (matched == null || count >= 64) return false;
        // Preserve the registered target and event parameter; never assume undocumented callback numbers.
        var copy = *matched;
        copy.NextEvent = null;
        copy.State.ReturnFlags = 0;
        copy.State.StateFlags &= ~(AtkEventStateFlags.Handled | AtkEventStateFlags.HasReturnFlags);
        AtkEventData eventData = default;
        matched->Listener->ReceiveEvent(AtkEventType.ButtonClick, checked((int)matched->Param), &copy, &eventData);
        error = string.Empty;
        return true;
    }

    internal event Action<uint, int, int>? ListingHeader;

    private void OnRequestResult(InfoProxyItemSearch* proxy, byte count, int error)
    {
        try
        {
            if (proxy != null) ListingHeader?.Invoke(proxy->SearchItemId, count, error);
            if (boardSearchItemId != 0 && proxy != null && proxy->SearchItemId == boardSearchItemId)
            {
                boardSearchResultReceived = error == 0;
                boardSearchExpectedListingCount = count;
                boardSearchError = error == 0 ? "Waiting for all marketboard listings." :
                    $"The marketboard request failed (0x{error:X8}); the item remains queued.";
                if (error != 0) boardSearchComplete = true;
            }
            if (compareItem != null && proxy != null && proxy->SearchItemId == compareItem.ItemId)
            {
                resultReceived = error == 0;
                LastLocalRequestError = error;
                requestComplete = error != 0;
                expectedListingCount = count;
                localSnapshot = null;
                localError = error == 0 ? "Waiting for all local listings." :
                    $"The local market request failed (0x{error:X8}). Wait before retrying.";
            }
        }
        catch (Exception ex) { log.Error(ex, "Tracking local market request status failed."); }
        resultHook!.Original(proxy, count, error);
    }

    private void OnEndRequest(InfoProxyItemSearch* proxy)
    {
        try
        {
            // Capture before the game's EndRequest handler gets a chance to reset its proxy state.
            CaptureBoardSearchSnapshot(proxy);
            CaptureLocalSnapshot(proxy);
        }
        catch (Exception ex)
        {
            MarkLocalCaptureFailure(ex);
        }

        // On some builds EndRequest itself clears WaitingForListings. If the pre-call capture saw
        // that transient state, retry after the original handler has finalized the proxy.
        endHook!.Original(proxy);
        if (boardSearchItemId != 0 && boardSearchResultReceived && !boardSearchComplete)
        {
            try { CaptureBoardSearchSnapshot(proxy); }
            catch (Exception ex) { MarkBoardSearchCaptureFailure(ex); }
        }
        if (localSnapshot == null && resultReceived)
        {
            try { CaptureLocalSnapshot(proxy); }
            catch (Exception ex) { MarkLocalCaptureFailure(ex); }
        }
    }

    private void MarkLocalCaptureFailure(Exception ex)
    {
        localSnapshot = null;
        localError = "The local response could not be verified. Request prices again.";
        requestComplete = true;
        log.Error(ex, "Copying complete market response failed.");
    }

    private void CaptureLocalSnapshot(InfoProxyItemSearch* proxy)
    {
        if (compareItem == null || proxy == null || proxy->SearchItemId != compareItem.ItemId) return;
        if (!resultReceived || requestComplete) return;
        if (expectedListingCount is < 0 or > 100)
        {
            localError = "The local response has an invalid listing count. No price was applied.";
            requestComplete = true;
            return;
        }
        if (proxy->ListingCount != expectedListingCount || !MatchesCurrentDialog(compareItem, true, out _, out _))
        {
            // The response header may precede the actual listing rows. Keep waiting.
            localError = "Waiting for the complete matching local response.";
            return;
        }

        // Only set-only offers cannot be bought individually. IsMannequin is not
        // a reliable exclusion flag for ordinary live market rows.
        var rows = new List<MarketListing>(expectedListingCount);
        for (var i = 0; i < expectedListingCount; i++)
        {
            ref var row = ref proxy->Listings[i];
            if (row.ItemId != compareItem.ItemId || row.UnitPrice is 0 or > MaximumPrice ||
                row.Quantity == 0 || row.ListingId == 0)
            {
                localSnapshot = null;
                localError = "Waiting for all matching local market listing rows.";
                return;
            }
            rows.Add(new MarketListing(row.ItemId, row.IsHqItem, row.UnitPrice,
                row.Quantity, row.RetainerId, row.IsSellingAsSet));
        }

        localSnapshot = new PriceSnapshot(compareItem.ItemId, compareItem.Session.WorldId,
            PriceSource.Local, DateTimeOffset.UtcNow, rows, true);
        localError = string.Empty;
        requestComplete = true;
        log.Information("[Live repricing] Complete response item={Item} retainer={Retainer} listings={Count}; nativeFlag={Flag}",
            compareItem.ItemId, compareItem.Session.RetainerId, rows.Count, proxy->WaitingForListings);
    }

    private void CaptureBoardSearchSnapshot(InfoProxyItemSearch* proxy)
    {
        if (boardSearchItemId == 0 || proxy == null || proxy->SearchItemId != boardSearchItemId ||
            !boardSearchResultReceived || boardSearchComplete) return;
        if (boardSearchExpectedListingCount is < 0 or > 100 ||
            proxy->ListingCount != boardSearchExpectedListingCount)
        {
            boardSearchSnapshot = null;
            boardSearchError = "The complete marketboard response could not be verified; the item remains queued.";
            return;
        }

        var rows = new List<MarketListing>(boardSearchExpectedListingCount);
        for (var i = 0; i < boardSearchExpectedListingCount; i++)
        {
            ref var row = ref proxy->Listings[i];
            if (row.ItemId != boardSearchItemId || row.UnitPrice is 0 or > MaximumPrice ||
                row.Quantity == 0 || row.ListingId == 0)
            {
                boardSearchSnapshot = null;
                // RequestResult can arrive before AddData has replaced the previous item's
                // rows. Keep polling; only a complete, matching response can finish the item.
                boardSearchError = "Waiting for all matching marketboard listing rows.";
                return;
            }
            rows.Add(new MarketListing(row.ItemId, row.IsHqItem, row.UnitPrice,
                row.Quantity, row.RetainerId, row.IsSellingAsSet));
        }

        var worldId = player.CurrentWorld.RowId;
        boardSearchSnapshot = new PriceSnapshot(boardSearchItemId, worldId,
            PriceSource.Local, DateTimeOffset.UtcNow, rows, true);
        boardSearchError = string.Empty;
        boardSearchCloseNotBefore = DateTimeOffset.UtcNow.AddMilliseconds(200);
        boardSearchComplete = true;
    }

    private void MarkBoardSearchCaptureFailure(Exception ex)
    {
        boardSearchSnapshot = null;
        boardSearchError = "The complete marketboard response could not be read; the item remains queued.";
        boardSearchComplete = true;
        log.Error(ex, "Copying complete marketboard lookup response failed.");
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        var failures = new ShutdownSequence().Run(
            ("Retainer setup listener", () => lifecycle.UnregisterListener(AddonEvent.PostSetup, "RetainerSell", OnSellLifecycle)),
            ("Retainer finalize listener", () => lifecycle.UnregisterListener(AddonEvent.PreFinalize, "RetainerSell", OnSellLifecycle)),
            ("Search end hook", () => endHook?.Dispose()),
            ("Search result hook", () => resultHook?.Dispose()));
        if (failures.Count > 0) throw new AggregateException(failures.Select(x => x.Error));
    }
}
