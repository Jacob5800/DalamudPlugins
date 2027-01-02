using Dalamud.Game.Command;
using Dalamud.Game.ClientState.Keys;
using Dalamud.Game.Gui.Dtr;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Dalamud.Game.Text;
using Dalamud.Game.Text.SeStringHandling;
using Item = Lumina.Excel.Sheets.Item;
using World = Lumina.Excel.Sheets.World;

namespace RetainerPricer;

public sealed class Plugin : IDalamudPlugin
{
    private readonly IDalamudPluginInterface pluginInterface;
    private readonly ICommandManager commands;
    private readonly IFramework framework;
    private readonly IKeyState keyState;
    private readonly IPluginLog log;
    private readonly StatusHistory statusHistory;
    private readonly IDtrBarEntry serverInfoBarEntry;
    private DateTimeOffset nextServerBarUpdate;
    private readonly WindowSystem windows = new("RetainerPricer");
    private readonly PluginConfig config;
    private readonly NativeMarketBridge bridge;
    private readonly UniversalisClient universalis = new();
    private readonly FeedbackClient feedback = new();
    private readonly PricingController controller;
    private readonly SniperMonitor sniper;
    private readonly AutoVendorController vendor;
    private readonly VentureController ventures;
    private readonly AutomationController automation;
    private readonly MainWindow window;
    private readonly DesynthesisController desynthesis;
    private readonly DutyGearPopup dutyGear;
    private readonly CutsceneSkip cutsceneSkip;
    private readonly HouseAddressLinks houseLinks;
    private readonly TtCardSaleController ttCards;
    private readonly GrandCompanyTravel companyTravel;
    private readonly RetainerJobPurchaseController jobPurchase;
    private int observedFullSequences;
    private int observedVendorRuns;
    private readonly SubmarineController submarines;
    private readonly LootObserver lootObserver;
    private readonly IMarketBoard marketBoard;
    private readonly MultiCharacterHost multiCharacterHost;
    private readonly MultiCharacterRun multiCharacters;
    private readonly InventoryListMenu inventoryMenus;
    private readonly UndercutNotifier dashboard;
    private readonly ICondition condition;
    private readonly IChatGui chat;
    private readonly IClientState clientState;
    private void OnLogin() => window.SessionStartedAt = DateTimeOffset.Now;
    private readonly INotificationManager notifications;
    private readonly HashSet<(ulong, long)> notifiedVentures = [];
    private DateTimeOffset nextVentureNoticeCheck;
    private readonly ItemPriceTooltip itemPriceTooltip;
    private readonly RetainerHistoryImport retainerHistory;
    private readonly MarketboardRoi marketboardRoi;
    private readonly ArmouryGearsetMarkers armouryMarkers;
    private bool wasOpen;
    private bool ventureVisitHandled;
    private DateTimeOffset? venturePickerReadyAt;
    private DateTimeOffset? ventureInteractionClosedAt;
    private volatile bool disposed;
    private readonly ShutdownSequence shutdown = new();
    private readonly bool rpAliasRegistered;
    private readonly bool rpmRegistered;
    private readonly bool marketRegistered;
    private readonly BoardProbe boardProbe;
    private readonly PurchaseTrace purchaseTrace = new();
    private readonly IAddonLifecycle boardLifecycle;

    public Plugin(IDalamudPluginInterface pluginInterface, ICommandManager commands, IFramework framework,
        IGameGui gameGui, IDataManager data, IPlayerState player, IClientState clientState,
        ICondition condition, IAddonLifecycle addons, IDtrBar dtrBar,
        IGameInteropProvider interop, ISigScanner sigScanner, IPluginLog log, IContextMenu contextMenu, IChatGui chat, INotificationManager notifications, IObjectTable objects, ITargetManager targets, IKeyState keyState, IMarketBoard marketBoard, IToastGui toasts, ITextureProvider lootTextures)
    {
        (this.pluginInterface, this.commands, this.framework, this.log) = (pluginInterface, commands, framework, log);
        this.keyState = keyState;
        this.notifications = notifications;
        statusHistory = new StatusHistory(log);
        (this.condition, this.chat) = (condition, chat);
        playerState = player;
        config = pluginInterface.GetPluginConfig() as PluginConfig ?? new PluginConfig();
        config.LoggedIn = () => clientState.IsLoggedIn && player.IsLoaded ? player.ContentId : 0;
        var migrateConfig = config.Version < 20;
        salesFile = new SalesHistoryFile(System.IO.Path.Combine(pluginInterface.GetPluginConfigDirectory(), "sales-history.json"),
            message => log.Warning("{Message}", message));
        salesFile.Load(config);
        if (config.SalesStorage != SalesStorage.OwnFile)
        {
            // Moves the sales to their own file on the save below. The old settings file is kept once.
            try
            {
                var before = pluginInterface.ConfigFile.FullName + ".before-sales-file";
                if (config.SalesHistory.Count > 0 && pluginInterface.ConfigFile.Exists && !System.IO.File.Exists(before))
                    pluginInterface.ConfigFile.CopyTo(before);
                migrateConfig = true;
            }
            catch (Exception ex)
            {
                config.SalesStorage = SalesStorage.Settings;
                moveSales = false;
                log.Warning(ex, "Sales history stays in the settings file because the settings backup failed.");
            }
        }
        if (config.Version < 8)
        {
            // Move users from the former 0.10 default while preserving any custom threshold.
            if (Math.Abs(config.SniperThresholdFraction - 0.10) < 0.000001)
                config.SniperThresholdFraction = 0.910;
        }
        if (config.Version < 15) config.SniperSkipOneGilLookup = true;
        if (config.Version < 16 && config.AutoRunVentures) config.AutoReassignVentures = true;
        // Venture-ready notifications are on by default again; this turns them back on once for existing settings.
        if (config.Version < 17) config.NotifyCompletedVentures = true;
        // Strife pricing shipped switched on by mistake; it is off by default, so this turns it off once.
        if (config.Version < 18) config.StrifeMatchPricing = false;
        // Three more Strife retainers join the default list; existing lists get them added once.
        if (config.Version < 19)
            foreach (var strifeName in new[] { "Maethisaltfour", "Maethisthree", "Maethistwo" })
                if (config.StrifeRetainerNames is { } strifeNames && !strifeNames.Contains(strifeName, StringComparer.OrdinalIgnoreCase))
                    strifeNames.Add(strifeName);
        // Existing settings skip the first-run setup wizard; only brand-new configs see it.
        if (config.Version < 20) config.SetupWizardDone = true;
        if (migrateConfig) config.Version = 20;
        config.Normalize();
        foreach (var character in config.MultiCharacters)
            if (!string.IsNullOrWhiteSpace(character.Name)) config.ListCharacters.TryAdd(character.ContentId, character.Label);
        if (!config.SalesDuplicatesCleaned)
        {
            try
            {
                if (config.SalesHistory.Count > 0 && pluginInterface.ConfigFile.Exists)
                    pluginInterface.ConfigFile.CopyTo(pluginInterface.ConfigFile.FullName + ".before-sales-cleanup", true);
                var duplicates = SalesDuplicates.Clean(config.SalesHistory);
                config.SalesDuplicatesCleaned = true;
                migrateConfig = true;
                log.Information("Removed {Count} sale(s) that had been recorded twice.", duplicates);
            }
            catch (Exception ex) { log.Warning(ex, "Duplicate sales were left in place because the settings backup failed."); }
        }
        var offerSetup = !config.SetupWizardOffered;
        if (offerSetup) { config.SetupWizardOffered = true; config.SetupWizardDone = false; migrateConfig = true; }
        if (config.SalesConfirmationSince is null) { config.SalesConfirmationSince = DateTimeOffset.UtcNow; migrateConfig = true; }
        if (config.SeedSalvageWhitelist()) migrateConfig = true;
        if (config.SeedVoyageExceptions()) migrateConfig = true;
        if (SettingsProfiles.Initialize(config) || migrateConfig)
        {
            if (moveSales) salesFile.Save(config);
            pluginInterface.SavePluginConfig(config);
        }
        serverInfoBarEntry = dtrBar.Get("Retainer Pricer", "RP");
        serverInfoBarEntry.Tooltip = "Click to open Retainer Pricer";
        serverInfoBarEntry.OnClick = _ => Toggle();
        serverInfoBarEntry.Shown = config.ShowServerInfoBarButton;
        bridge = new NativeMarketBridge(gameGui, data, player, clientState, condition, addons, interop, sigScanner, log);
        marketboardRoi = new MarketboardRoi(gameGui, bridge, universalis, config, AutomationBusy);
        var itemSheet = data.GetExcelSheet<Item>();
        var itemChoices = itemSheet
            .Select(item => new ItemChoice(item.RowId, item.Name.ToString()))
            .Where(item => item.ItemId != 0 && !string.IsNullOrWhiteSpace(item.Name))
            .OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
        var marketableItemIds = itemSheet
            .Where(item => item.RowId != 0 && !item.IsUntradable && item.ItemSearchCategory.RowId != 0)
            .Select(item => item.RowId)
            .ToHashSet();
        armouryMarkers = new ArmouryGearsetMarkers(gameGui, bridge, config, marketableItemIds);
        itemPriceTooltip = new ItemPriceTooltip(gameGui, bridge, universalis, config, addons, marketableItemIds, data);
        var marketableItemChoices = itemChoices.Where(item => marketableItemIds.Contains(item.ItemId)).ToArray();
        var worldNames = data.GetExcelSheet<World>()
            .Where(world => world.RowId != 0)
            .GroupBy(world => world.RowId)
            .ToDictionary(group => group.Key, group => group.First().Name.ToString());
        var liveObservations = new LiveMarketObservations();
        controller = new PricingController(bridge, universalis, config, marketableItemIds, Save, liveObservations);
        var itemIdsByName = itemChoices.GroupBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Min(item => item.ItemId), StringComparer.OrdinalIgnoreCase);
        retainerHistory = new RetainerHistoryImport(addons, log, controller,
            name => itemIdsByName.TryGetValue(name, out var id) ? id : null, interop);
        this.marketBoard = marketBoard;
        marketBoard.HistoryReceived += OnSaleHistory;
        universalis.DiagnosticLog = message => statusHistory.Add("Universalis", message);
        sniper = new SniperMonitor(universalis, config, marketableItemChoices, worldNames);
        vendor = new AutoVendorController(bridge, universalis, config, marketableItemIds);
        ventures = new VentureController(bridge, config);
        automation = new AutomationController(bridge, controller, ventures, vendor, config, IsAutoRetainerActive);
        dashboard = new UndercutNotifier(universalis, config, liveObservations: liveObservations);
        inventoryMenus = new InventoryListMenu(contextMenu, config, Save, bridge, itemSheet
            .Where(item => item.RowId != 0)
            .ToDictionary(item => item.RowId, item =>
                (!item.IsUntradable && item.ItemSearchCategory.RowId != 0, item.PriceLow > 0)));
        ttCards = new TtCardSaleController(pluginInterface, gameGui, data, objects, targets, clientState, player, condition,
            config, bridge, () => jobPurchase?.IsRunning == true || controller.Busy || automation.IsRunning || vendor.IsRunning || ventures.IsRunning || desynthesis?.IsRunning == true || multiCharacters?.IsRunning == true);
        desynthesis = new DesynthesisController(config, bridge, data, condition, objects, gameGui,
            () => jobPurchase?.IsRunning == true || controller.Busy || vendor.IsRunning || ventures.IsRunning || ttCards.IsRunning ||
                !automation.IsDesynthesizing && (automation.IsRunning || multiCharacters?.IsRunning == true));
        inventoryMenus.DesynthesizableItemIds = itemSheet.Where(item => item.Desynth > 0).Select(item => item.RowId).ToHashSet();
        jobPurchase = new RetainerJobPurchaseController(pluginInterface, gameGui, data, objects, targets, clientState, player, condition, bridge,
            () => controller.Busy || automation.IsRunning || vendor.IsRunning || ventures.IsRunning || desynthesis.IsRunning || ttCards.IsRunning || multiCharacters?.IsRunning == true);
        multiCharacterHost = new MultiCharacterHost(pluginInterface, gameGui, data, objects, targets, clientState, player, condition,
            config, bridge, automation, () => controller.Busy || vendor.IsRunning || ventures.IsRunning || desynthesis.IsRunning || ttCards.IsRunning || jobPurchase.IsRunning,
            new WorkshopEntry(gameGui, data, objects, targets, clientState, pluginInterface, bridge, () => true));
        multiCharacters = new MultiCharacterRun(multiCharacterHost);
        automation.Desynthesis = new DesynthesisStep(new DesynthesisHost(desynthesis, multiCharacterHost));
        submarines = new SubmarineController(gameGui, data, objects, targets, condition, bridge, () => controller.Busy || automation.IsRunning ||
            vendor.IsRunning || ventures.IsRunning || desynthesis.IsRunning || ttCards.IsRunning || jobPurchase.IsRunning || multiCharacters.IsRunning && !multiCharacterHost.SubmarineTurn, IsAutoRetainerActive, pluginInterface,
            new WorkshopEntry(gameGui, data, objects, targets, clientState, pluginInterface, bridge, () => config.UseAmberHousePath), () => config.SubmarineTravel,
            () => config.IncludeAirships, () => config.BorrowWorkshopSupplies, sigScanner, () => player.ContentId);
        multiCharacterHost.Submarines = submarines;
        submarines.BehaviorFor = name =>
            config.SubmarinePlanAssignments.TryGetValue($"{player.ContentId}:{name}", out var mode) &&
            mode is SubmarineController.FinalizeOnly or SubmarineController.UnlockMode or SubmarineController.LevelUpMode ? mode : null;
        submarines.PlanFor = name =>
            config.SubmarinePlanAssignments.TryGetValue($"{player.ContentId}:{name}", out var planName)
                ? config.SubmarineRoutePlans.FirstOrDefault(plan => plan.Name == planName && plan.Points.Count is > 0 and <= 5)?.Points
                : null;
        window = new MainWindow(config, controller, itemChoices, bridge.GetHomeWorld, Save, Dispatch,
            () => bridge.RetainerAvailabilityError, feedback, sniper, vendor,
            shown => serverInfoBarEntry.Shown = shown, ventures, automation, pluginInterface.IsTesting, dashboard,
            desynthesis, inventoryMenus.DesynthesizableItemIds, ttCards, jobPurchase);
        companyTravel = new GrandCompanyTravel(pluginInterface, objects, targets, condition, bridge,
            new WorkshopEntry(gameGui, data, objects, targets, clientState, pluginInterface, bridge, () => false),
            () => controller.Busy || automation.IsRunning || vendor.IsRunning || ventures.IsRunning || desynthesis.IsRunning ||
                ttCards.IsRunning || jobPurchase.IsRunning || submarines.IsRunning || multiCharacters.IsRunning);
        window.ExpertDelivery = new ExpertDeliveryTab(gameGui, bridge, config) {
            Travel = companyTravel,
            TurnInSeals = () => expertDelivery!.TravelAndTurnIn(),
            StopTurnIn = () => expertDelivery!.StopAll("Stopped."),
            IsTurnInActive = () => expertDelivery?.IsActive == true,
            PluginLoaded = name => pluginInterface.InstalledPlugins.Any(plugin => plugin.IsLoaded &&
                string.Equals(plugin.InternalName, name, StringComparison.OrdinalIgnoreCase)),
        };
        var english = data.GetExcelSheet<Item>(Dalamud.Game.ClientLanguage.English);
        var gearPieces = new Lazy<Dictionary<uint, GearPiece>>(() => itemSheet.Where(item => item.Desynth > 0 && item.EquipSlotCategory.RowId != 0)
            .Select(item => new GearPiece(item.RowId, item.Name.ExtractText(), english.GetRow(item.RowId).Name.ExtractText(),
                item.LevelItem.RowId, item.LevelEquip, !item.IsUntradable))
            .Where(piece => piece.Name.Length > 0 && piece.EnglishName.Length > 0).ToDictionary(piece => piece.ItemId));
        window.GearSets = new(() => GearSet.Build(gearPieces.Value.Values));
        dutyGear = new DutyGearPopup(config, desynthesis, Save, Dispatch, DutyDesynthesisBlock, window.ShowGearSet)
        {
            CurrentDuty = () => { unsafe { var main = FFXIVClientStructs.FFXIV.Client.Game.GameMain.Instance(); return main == null ? 0u : main->CurrentContentFinderConditionId; } }
        };
        cutsceneSkip = new CutsceneSkip(sigScanner, log, () => config.SkipMsqCutscenes,
            () => pluginInterface.InstalledPlugins.Any(plugin => plugin.IsLoaded && plugin.InternalName == "SkipCutscene"));
        window.CutsceneSkipStatus = () => cutsceneSkip.Status;
        var duties = data.GetExcelSheet<Lumina.Excel.Sheets.ContentFinderCondition>();
        window.Dungeons = sets => DungeonGear.Build(
            duties.Where(duty => (duty.ContentType.RowId == 2 || config.DutyGearSeen.ContainsKey(duty.RowId)) && !duty.Name.IsEmpty)
                .Select(duty => (duty.RowId, duty.Name.ExtractText(), (uint)duty.ClassJobLevelRequired)),
            sets, gearPieces.Value, config.DutyGearSeen);
        inventoryMenus.SearchUniversalis = window.SearchMarketboardItem;
        windows.AddWindow(window);
        if (offerSetup) window.IsOpen = true;
        if (bridge.LocalAvailabilityError is { } localCompatibilityError)
            log.Warning("Retainer Pricer local pricing: {Error}", localCompatibilityError);
        if (bridge.RetainerAvailabilityError is { } retainerCompatibilityError)
            log.Warning("Retainer Pricer: {Error}", retainerCompatibilityError);
        if (bridge.ItemSelectorAvailabilityError is { } selectorCompatibilityError)
            log.Warning("Retainer Pricer: {Error}", selectorCompatibilityError);
        window.OperationHistory = statusHistory;
        window.MultiCharacters = multiCharacters;
        window.Submarines = submarines;
        var loot = new SubmarineLoot(System.IO.Path.Combine(pluginInterface.GetPluginConfigDirectory(), "submarine-loot.json"),
            message => log.Warning("{Message}", message));
        lootObserver = new LootObserver(loot, gameGui, data, clientState, condition, log);
        submarines.BeforeSubmarineCollection = () => lootObserver.Update(collecting: true);
        window.Loot = loot;
        window.LootDefaults = PluginConfig.SalvageItemIds.Select(id =>
        {
            var item = data.GetExcelSheet<Lumina.Excel.Sheets.Item>().GetRowOrDefault(id);
            return new LootDrop(id, item?.Name.ExtractText() ?? $"Item {id}", item?.Icon ?? 0, 0, 0, false);
        }).ToArray();
        window.LootTextures = lootTextures;
        window.AmberMember = () => WorkshopEntry.IsAmberCharacter(objects);
        window.CurrentContentId = () => clientState.IsLoggedIn ? player.ContentId : 0;
        window.LifestreamLoaded = () => pluginInterface.InstalledPlugins.Any(plugin => plugin.IsLoaded &&
            string.Equals(plugin.InternalName, "Lifestream", StringComparison.OrdinalIgnoreCase));
        window.MarketboardRoiDiagnostics = () => marketboardRoi.Diagnostics;
        pluginInterface.UiBuilder.Draw += windows.Draw;
        pluginInterface.UiBuilder.Draw += DrawMarketboardClipboard;
        pluginInterface.UiBuilder.Draw += DrawRetainerVentureButton;
        pluginInterface.UiBuilder.Draw += DrawRetainerListingButton;
        pluginInterface.UiBuilder.Draw += DrawRetainerAutomationToggle;
        pluginInterface.UiBuilder.Draw += DrawInventoryDesynthesisButton;
        pluginInterface.UiBuilder.Draw += dutyGear.Draw;
        expertDelivery = new ExpertDeliveryAuto(gameGui, data, bridge, config, log, Save) { Travel = companyTravel, Report = message => statusHistory.Add("Grand Company", message) };
        window.GrandCompanyRunning = () => expertDelivery.IsActive;
        window.GrandCompanyStatus = () => expertDelivery.Status;
        window.StopGrandCompany = () => expertDelivery.StopAll("Stopped from the status bar.");
        this.keys = keyState;
        pluginInterface.UiBuilder.Draw += DrawExpertDelivery;
        pluginInterface.UiBuilder.Draw += itemPriceTooltip.Draw;
        pluginInterface.UiBuilder.Draw += marketboardRoi.Draw;
        pluginInterface.UiBuilder.Draw += armouryMarkers.Draw;
        pluginInterface.UiBuilder.OpenMainUi += Toggle;
        pluginInterface.UiBuilder.OpenConfigUi += Toggle;
        framework.Update += Update;
        houseLinks = new HouseAddressLinks(pluginInterface, chat, condition,
            data.GetExcelSheet<World>().Where(world => world.IsPublic && !world.Name.IsEmpty).Select(world => world.Name.ExtractText())
                .Distinct(StringComparer.OrdinalIgnoreCase).ToDictionary(name => name, StringComparer.OrdinalIgnoreCase),
            () => playerState.IsLoaded ? playerState.CurrentWorld.ValueNullable?.Name.ExtractText() ?? "" : "",
            config, Save, Dispatch, AutomationBusy);
        pluginInterface.UiBuilder.Draw += houseLinks.Draw;
        chat.ChatMessage += OnChatMessage;
        this.clientState = clientState;
        clientState.Login += OnLogin;
        boardProbe = new BoardProbe(gameGui, marketBoard, chat, clientState, objects, condition, targets, toasts,
            () => controller.Busy || automation.IsRunning || vendor.IsRunning || ventures.IsRunning ||
                desynthesis.IsRunning || ttCards.IsRunning || jobPurchase.IsRunning || submarines.IsRunning ||
                multiCharacters.IsRunning || expertDelivery.IsActive);
        commands.AddHandler("/retainerpricer", new CommandInfo((command, args) =>
        {
            if (args.Trim() is "board-test" or "board-close")
                _ = framework.RunOnFrameworkThread(() => { if (!disposed) boardProbe.Command(args.Trim() == "board-close" ? "close" : ""); });
            else Toggle();
        })
        { HelpMessage = "Open Retainer Pricer: automatically price new listings and review existing listing updates." });
        commands.AddHandler("/retainer", new CommandInfo((_, _) => Toggle())
        { HelpMessage = "Open Retainer Pricer." });
        rpAliasRegistered = commands.AddHandler("/rp", new CommandInfo((_, _) => Toggle())
        { HelpMessage = "Open Retainer Pricer." });
        void RemoteBoard(string command, string args) =>
            _ = framework.RunOnFrameworkThread(() => { if (!disposed) boardProbe.Command(args.Trim()); });
        marketRegistered = commands.AddHandler("/market", new CommandInfo(RemoteBoard)
        { HelpMessage = "Open the remote market board (same as /rpm). Use /market close to close it." });
        rpmRegistered = commands.AddHandler("/rpm", new CommandInfo(RemoteBoard) { HelpMessage = "Experimental remote market board. Use /rpm close to close search results and the board. /rpm buytest buys the cheapest listing without confirmation. Yes in the purchase dialog buys normally." });
        boardLifecycle = addons;
        window.OpenRemoteBoard = () => _ = framework.RunOnFrameworkThread(() => { if (!disposed) boardProbe.Command(""); });
        bridge.ListingHeader += boardProbe.OnListingHeader;
        boardProbe.Listen(addons, log);
        pluginInterface.UiBuilder.Draw += boardProbe.ObserveMouse;
        marketBoard.PurchaseRequested += OnPurchaseRequested;
        marketBoard.ItemPurchased += OnItemPurchased;
        if (!marketRegistered) log.Warning("/market is in use by another plugin. Use /rpm.");
        if (!rpmRegistered) log.Warning("/rpm is in use. Use /retainerpricer board-test.");
        if (!rpAliasRegistered) log.Warning("The /rp command is already registered by another plugin. Use /retainerpricer or /retainer.");
    }

    private void WritePurchase(string message) => log.Information("[BoardPurchase] {Message}", message);

    private void OnPurchaseRequested(Dalamud.Game.Network.Structures.IMarketBoardPurchaseHandler request)
    {
        if (disposed) return;
        var remote = boardProbe.RemoteOpen;
        var at = Environment.TickCount64;
        var item = request.CatalogId;
        var qty = request.ItemQuantity;
        var details = $" hq={request.IsHq} unitGil={request.PricePerUnit} tax={request.TotalTax}";
        lock (purchaseTrace) WritePurchase(purchaseTrace.Request(item, qty, remote, at) + details);
        // keepopen probe: which game code reached the purchase request (native Yes on a real board).
        if (boardProbe.Probe) WritePurchase($"keepopen purchase chain remote={remote}: {BoardProbe.GameCallChain()}");
    }

    private void OnItemPurchased(Dalamud.Game.Network.Structures.IMarketBoardPurchase response)
    {
        if (disposed) return;
        var at = Environment.TickCount64;
        var item = response.CatalogId;
        var qty = response.ItemQuantity;
        lock (purchaseTrace) WritePurchase(purchaseTrace.Response(item, qty, at));
    }

    private void OnSaleHistory(Dalamud.Game.Network.Structures.IMarketBoardHistory history)
    {
        if (disposed) return;
        try
        {
            controller.GameHistory.Record(history.ItemId, history.HistoryListings
                .Where(sale => !sale.OnMannequin && sale.SalePrice > 0)
                .Select(sale => new MarketSale(sale.IsHq, sale.SalePrice, 0, "Home", new DateTimeOffset(
                    sale.PurchaseTime.Kind == DateTimeKind.Local ? sale.PurchaseTime.ToUniversalTime()
                        : DateTime.SpecifyKind(sale.PurchaseTime, DateTimeKind.Utc))))
                .ToList(), DateTimeOffset.UtcNow);
        }
        catch (Exception ex) { log.Warning(ex, "Retainer Pricer could not read the marketboard sale history"); }
    }

    private void Dispatch(Action action)
    {
        _ = framework.RunOnFrameworkThread(() =>
        {
            if (disposed) return;
            try { action(); }
            catch (Exception ex)
            {
                log.Error(ex, "Retainer Pricer operation failed");
                StopTripsAfterError();
                multiCharacters.Stop("Multi-character run stopped after an unexpected error.");
                desynthesis.Stop("Desynthesis stopped after an unexpected error.");
                automation.Cancel("Full sequence stopped after an unexpected error.");
                controller.Cancel("The operation failed. No further prices will be submitted; see Dalamud's log.");
                vendor.Cancel("Retainer selling stopped after an unexpected error. Check the retainer inventory before continuing.");
                ventures.Cancel("Venture cycle stopped after an unexpected error. Check the current retainer window before continuing.");
            }
        });
    }

    private void Update(IFramework _)
    {
        if (disposed) return;
        try
        {
            lock (purchaseTrace) purchaseTrace.Expire(Environment.TickCount64, WritePurchase);
            boardProbe.Tick();
            if (saveRetryAt is { } retryAt && DateTimeOffset.UtcNow >= retryAt) Save();
            // A multi-character run spans logins and loading screens, so Shift stops it anywhere.
            if (multiCharacters.IsRunning && config.ShiftStopsAutomation &&
                (keyState[VirtualKey.SHIFT] || keyState[VirtualKey.LSHIFT] || keyState[VirtualKey.RSHIFT]))
            {
                multiCharacters.Stop("Multi-character run stopped: Shift held.");
                ventureVisitHandled = true;
            }
            // Check before any controller can submit its next action. Do not consume Shift.
            if (ShiftStopPolicy.ShouldStop(config.ShiftStopsAutomation,
                keyState[VirtualKey.SHIFT] || keyState[VirtualKey.LSHIFT] || keyState[VirtualKey.RSHIFT],
                condition[ConditionFlag.OccupiedSummoningBell] || automation.IsDesynthesizing, automation.IsRunning, ventures.IsRunning))
            {
                if (automation.IsRunning) automation.Cancel("Automation stopped for this run: Shift held at the summoning bell.");
                else ventures.Cancel("Venture cycle stopped for this run: Shift held at the summoning bell.");
                ventureVisitHandled = true;
                venturePickerReadyAt = null;
            }
            // Update existing listings started on its own (not part of automation) stops on Shift too.
            else if (config.ShiftStopsAutomation && !automation.IsRunning && controller.IsUpdatingListings &&
                (keyState[VirtualKey.SHIFT] || keyState[VirtualKey.LSHIFT] || keyState[VirtualKey.RSHIFT]))
                controller.Cancel("Update existing listings stopped: Shift held. Already submitted price changes remain applied.");
            cutsceneSkip.Update(DateTimeOffset.UtcNow);
            UpdateVentureNotice();
            UpdateRetainerOwners();
            if (config.StrifeMatchPricing && playerState.IsLoaded && playerState.ContentId != 0 &&
                playerState.CharacterName.Length > 0 && DateTimeOffset.UtcNow >= nextStockCheck)
            {
                nextStockCheck = DateTimeOffset.UtcNow.AddSeconds(5);
                controller.CaptureStock(playerState.ContentId, $"{playerState.CharacterName} @ {playerState.HomeWorld.Value.Name}");
            }
            UpdateSubmarineNotice();
            desynthesis.Update();
            dutyGear.Update(DateTimeOffset.UtcNow, bridge.IsClientStateUnavailable ? DutyGear.Place.Unavailable
                : condition[ConditionFlag.BoundByDuty] || condition[ConditionFlag.BoundByDuty56] || condition[ConditionFlag.BoundByDuty95]
                    ? DutyGear.Place.InDuty : DutyGear.Place.Outside, playerState.ContentId);
            if (desynthesis.WaitingForBuff || desynthesis.WaitingForMateria) window.IsOpen = true;
            statusHistory.Observe("Desynthesis", desynthesis.Status);
            automation.Update();
            if (observedFullSequences != automation.CompletedRuns)
            {
                observedFullSequences = automation.CompletedRuns;

                // The TT card trip teleports away, which would strand the character from its bell.
                if (config.AutoSellTTCards && !multiCharacters.IsRunning) ttCards.Start();
            }
            jobPurchase.Update();
            // Every finished NPC sale run reports its gil in chat, whether started by hand or by a sequence.
            if (observedVendorRuns != vendor.CompletedRuns)
            {
                observedVendorRuns = vendor.CompletedRuns;
                if (vendor.StacksSold > 0)
                    chat.Print(new XivChatEntry { Type = XivChatType.Echo,
                        Message = new SeStringBuilder().AddText($"[Retainer Pricer] Retainer sell complete: {vendor.StacksSold} stack(s) sold to the NPC for {vendor.GilEarned:N0} gil.").Build() });
            }            if (submarines.IsRunning && (keyState[VirtualKey.SHIFT] || keyState[VirtualKey.LSHIFT] || keyState[VirtualKey.RSHIFT]) && config.ShiftStopsAutomation)
                submarines.Stop("Submarine redeploy stopped: Shift held.");
            lootObserver.Update();
            submarines.Update();
            if (submarines.MaterialsQuestion is not null) window.IsOpen = true;
            statusHistory.Observe("Submarines", submarines.Status);
            if (companyTravel.IsRunning && config.ShiftStopsAutomation &&
                (keyState[VirtualKey.SHIFT] || keyState[VirtualKey.LSHIFT] || keyState[VirtualKey.RSHIFT]))
                companyTravel.Stop("Travel stopped: Shift held.");
            companyTravel.Update();
            ttCards.Update();
            statusHistory.Observe("TT card sales", ttCards.Status);
            if (config.AutoRunVentures && ventures.IsRunning && IsAutoRetainerActive())
                ventures.Cancel("Venture automation stopped because AutoRetainer is active.");
            controller.Update();
            if (controller.WaitingForPriceReviews || controller.HistoryReviewItem is not null || controller.MateriaWarningItem is not null || controller.PriceIncreaseItem is not null || controller.BelowVendorItem is not null || controller.LargeStackReviewItem is not null || controller.StrifeStockReviewItem is not null) window.IsOpen = true;
            vendor.Update();
            ventures.Update();
            UpdateAutomaticVentures();
            if (config.MultiCharacterEnabled && multiCharacterHost.RememberCurrentCharacter()) Save();
            multiCharacters.Update(DateTimeOffset.UtcNow);
            statusHistory.Observe("Multi-character", multiCharacters.Status);
            statusHistory.Observe("Automation", automation.Status);
            statusHistory.Observe("Pricing", controller.Status, controller.Progress);
            statusHistory.Observe("Retainer sales", vendor.Status);
            statusHistory.Observe("Ventures", ventures.Status);
            foreach (var row in controller.Rows.Where(row => StatusHistory.IsFailure(row.Status)))
                statusHistory.Observe($"Listing {row.Item.Session.RetainerId}/{row.Item.Slot}/{row.Item.ItemId}", $"{row.Item.Name} ({(row.Item.IsHq ? "HQ" : "NQ")}): {row.Status}");
            var automationBusy = AutomationBusy();
            dashboard.Update(bridge.GetHomeWorld(), automationBusy);
            var scanning = sniper.IsInitialScanRunning || sniper.IsVerifyingCandidate || dashboard.Checking;
            if (DateTimeOffset.UtcNow >= nextServerBarUpdate)
            {
                window.PriceInsightLoaded = pluginInterface.InstalledPlugins.Any(plugin => plugin.IsLoaded &&
                    (string.Equals(plugin.InternalName.Replace(" ", ""), "PriceInsight", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(plugin.Name, "Price Insight", StringComparison.OrdinalIgnoreCase)));
                nextServerBarUpdate = DateTimeOffset.UtcNow.AddSeconds(1);
                var completed = bridge.GetCompletedVentureNames();
                var text = new SeStringBuilder();
                if (completed.Count > 0) text.AddUiForeground(45);
                text.AddText("\uE049 ");
                // Fixed text: a longer label while scanning left the bar entry wide afterwards.
                text.AddText("RP");
                if (completed.Count > 0) text.AddUiForegroundOff();
                serverInfoBarEntry.Text = text.Build();
                serverInfoBarEntry.Tooltip = (completed.Count > 0
                    ? $"Completed ventures on available retainers ({completed.Count}): {string.Join(", ", completed)}.\n"
                    : "No completed ventures on available retainers.\n")
                    + (scanning ? "Fetching Sniper history or checking undercuts.\n" : "")
                    + "Click to open Retainer Pricer. " + bridge.VentureReadinessStatus;
            }
            var open = controller.HasRetainer;
            if (config.OpenWithRetainer && open && !wasOpen) window.IsOpen = true;
            wasOpen = open;
        }
        catch (Exception ex)
        {
            log.Error(ex, "Retainer Pricer stopped after an unexpected error");
            StopTripsAfterError();
            multiCharacters.Stop("Multi-character run stopped after an unexpected error.");
            desynthesis.Stop("Desynthesis stopped after an unexpected error.");
            automation.Cancel("Full sequence stopped after an unexpected error.");
            controller.Cancel("Pricing stopped after an unexpected error. Reopen the plugin to check its status.");
            vendor.Cancel("Retainer selling stopped after an unexpected error. Check the retainer inventory before continuing.");
            ventures.Cancel("Venture cycle stopped after an unexpected error. Check the current retainer window before continuing.");
        }
    }

    // Only stop running trips, so an unrelated error does not overwrite an idle or completed status.
    private void StopTripsAfterError()
    {
        companyTravel.Stop("Travel stopped after an unexpected error.");
        if (ttCards.IsRunning) ttCards.Stop("TT card selling stopped after an unexpected error.");
        if (submarines.IsRunning) submarines.Stop("Submarine redeploy stopped after an unexpected error.");
        if (jobPurchase.IsRunning) jobPurchase.Stop("Modern Vocation purchase stopped after an unexpected error. Check NPC dialogue and inventory.");
    }

    // True while AutoRetainer is working or set to act on its own (multi mode, or Retainer Sense taking over at the
    // bell). Asked through AutoRetainer's IPC; if that is unavailable (older AutoRetainer), being loaded counts.
    // Checked at most once a second: it runs every frame at the bell.
    private bool autoRetainerActive;
    private long autoRetainerCheckedAt = long.MinValue;
    private bool IsAutoRetainerActive()
    {
        var now = Environment.TickCount64;
        if (now - autoRetainerCheckedAt < 1000) return autoRetainerActive;
        autoRetainerCheckedAt = now;
        var loaded = pluginInterface.InstalledPlugins.Any(plugin =>
            plugin.IsLoaded && string.Equals(plugin.InternalName, "AutoRetainer", StringComparison.OrdinalIgnoreCase));
        if (!loaded) return autoRetainerActive = false;
        try
        {
            bool Ask(string gate) => pluginInterface.GetIpcSubscriber<bool>(gate).InvokeFunc();
            return autoRetainerActive = Ask("AutoRetainer.PluginState.IsBusy") || Ask("AutoRetainer.GetMultiModeEnabled") ||
                Ask("AutoRetainer.PluginState.GetOptionRetainerSense");
        }
        catch (Exception)
        {
            return autoRetainerActive = true;
        }
    }

    private DateTimeOffset nextStockCheck;
    private DateTimeOffset nextRetainerOwnerCheck;

    // Remembers which character each retainer belongs to, for the Sales tab's per-character split.
    private void UpdateRetainerOwners()
    {
        if (DateTimeOffset.UtcNow < nextRetainerOwnerCheck) return;
        nextRetainerOwnerCheck = DateTimeOffset.UtcNow.AddSeconds(10);
        if (config.LoggedIn() == 0 || playerState.CharacterName.Length == 0) return;
        var owner = $"{playerState.CharacterName} @ {playerState.HomeWorld.Value.Name}";
        var changed = config.ListCharacters.GetValueOrDefault(playerState.ContentId) != owner;
        if (changed) config.ListCharacters[playerState.ContentId] = owner;
        if (!bridge.TryGetOwnRetainerIds(out var ids)) { if (changed) Save(); return; }
        foreach (var id in ids)
            if (!config.RetainerOwners.TryGetValue(id, out var known) || known != owner) { config.RetainerOwners[id] = owner; changed = true; }
        if (changed) Save();
    }

    private void UpdateVentureNotice()
    {
        if (!config.NotifyCompletedVentures || DateTimeOffset.UtcNow < nextVentureNoticeCheck) return;
        nextVentureNoticeCheck = DateTimeOffset.UtcNow.AddSeconds(5);
        if (bridge.IsClientStateUnavailable || condition[ConditionFlag.BoundByDuty] ||
            condition[ConditionFlag.BoundByDuty56] || condition[ConditionFlag.BoundByDuty95]) return;

        var completed = bridge.GetCompletedVentures();
        var newlyReady = completed.Where(v => notifiedVentures.Add((v.Id, v.EndsAt))).ToArray();
        if (newlyReady.Length == 0) return;
        notifications.AddNotification(new Dalamud.Interface.ImGuiNotification.Notification
        {
            Title = "Retainer ventures ready",
            Content = string.Join(", ", newlyReady.Select(v => v.Name)),
        });
    }

    private readonly HashSet<(ulong, string, DateTimeOffset)> notifiedSubmarines = [];
    private DateTimeOffset nextSubmarineNoticeCheck;
    private readonly IPlayerState playerState;

    // From the saved deployables of every character, so a voyage is announced wherever the player is.
    private void UpdateSubmarineNotice()
    {
        var now = DateTimeOffset.UtcNow;
        if (now < nextSubmarineNoticeCheck) return;
        nextSubmarineNoticeCheck = now.AddSeconds(15);
        // Keep the saved deployables current while in the workshop, also when the window is closed.
        var live = submarines.ReadOverview();
        if (live.Count > 0 && multiCharacterHost.ContentId != 0 &&
            (!config.SubmarineOverviews.TryGetValue(multiCharacterHost.ContentId, out var saved) || !saved.SequenceEqual(live)))
        { config.SubmarineOverviews[multiCharacterHost.ContentId] = live.ToList(); Save(); }
        // Remember whose fleet it is, so it can be listed from any character.
        if (multiCharacterHost.ContentId != 0 && playerState.IsLoaded && playerState.CharacterName.Length > 0 &&
            config.SubmarineOverviews.ContainsKey(multiCharacterHost.ContentId))
        {
            var ownerName = $"{playerState.CharacterName} @ {playerState.HomeWorld.Value.Name}";
            if (config.SubmarineOwners.GetValueOrDefault(multiCharacterHost.ContentId) != ownerName)
            { config.SubmarineOwners[multiCharacterHost.ContentId] = ownerName; Save(); }
        }
        if (!config.NotifySubmarinesReady) return;
        if (bridge.IsClientStateUnavailable || condition[ConditionFlag.BoundByDuty] ||
            condition[ConditionFlag.BoundByDuty56] || condition[ConditionFlag.BoundByDuty95]) return;
        var lines = new List<string>();
        foreach (var (contentId, subs) in config.SubmarineOverviews)
        {
            var ready = subs.Where(sub => sub.Returns is { } back && back <= now && notifiedSubmarines.Add((contentId, sub.Name, back)))
                .Select(sub => sub.Name).ToArray();
            if (ready.Length == 0) continue;
            var owner = config.MultiCharacters.FirstOrDefault(character => character.ContentId == contentId)?.Name;
            lines.Add(owner is null || contentId == multiCharacterHost.ContentId ? string.Join(", ", ready) : $"{owner}: {string.Join(", ", ready)}");
        }
        if (lines.Count > 0)
            notifications.AddNotification(new Dalamud.Interface.ImGuiNotification.Notification
            { Title = "Submarines ready", Content = string.Join("\n", lines) });
    }

    private void UpdateAutomaticVentures()
    {
        if (ttCards.IsRunning || jobPurchase.IsRunning) return;
        // The multi-character run starts each sequence itself.
        if (multiCharacters.IsRunning) { ventureVisitHandled = true; venturePickerReadyAt = null; return; }
        // Child addon transitions can briefly hide every retainer window. Only
        // ending the bell interaction can re-arm a completed automatic visit.
        var interactionVisible = bridge.IsRetainerPickerVisible || bridge.IsRetainerMenuVisible ||
            bridge.IsRetainerDialogueVisible || bridge.IsRetainerSellListVisible ||
            bridge.IsSellWindowVisible || bridge.IsComparisonVisible ||
            bridge.IsVentureTaskAskVisible || bridge.IsVentureTaskResultVisible || bridge.IsVentureTaskSupplyVisible;
        if (bridge.IsClientStateUnavailable)
        {
            ventureVisitHandled = false;
            ventureInteractionClosedAt = null;
        }
        else if (interactionVisible || condition[ConditionFlag.OccupiedSummoningBell] ||
                 automation.IsRunning || ventures.IsRunning || controller.Busy || vendor.IsRunning)
            ventureInteractionClosedAt = null;
        else
        {
            ventureInteractionClosedAt ??= DateTimeOffset.UtcNow;
            if (DateTimeOffset.UtcNow - ventureInteractionClosedAt.Value >= TimeSpan.FromSeconds(4))
                ventureVisitHandled = false;
        }

        if (automation.IsRunning)
        { ventureVisitHandled = true; venturePickerReadyAt = null; return; }
        if (IsAutoRetainerActive())
        { venturePickerReadyAt = null; return; }
        // Retainer UI has a single owner. Never start a cycle during pricing,
        // price lookups, listing, selling, or an existing venture operation.
        if (ventures.IsRunning)
        {
            ventureVisitHandled = true;
            venturePickerReadyAt = null;
            return;
        }
        if (controller.Busy || vendor.IsRunning)
        {
            // An explicit operation owns this visit. The full sequence owns its own
            // ordered transitions and never uses this standalone trigger.
            ventureVisitHandled = true;
            venturePickerReadyAt = null;
            return;
        }
        if (!bridge.IsRetainerPickerVisible || bridge.IsClientStateUnavailable)
        {
            venturePickerReadyAt = null;
            return;
        }
        if (!config.AutoRunVentures && !config.AutoRunFullSequence && !config.AutoUpdateExistingListings && !config.AutoListNewItems && !config.AutoReassignVentures)
        {
            venturePickerReadyAt = null;
            return;
        }
        if (ventureVisitHandled) return;
        if (!IsIdleVenturePicker)
        {
            venturePickerReadyAt = null;
            return;
        }

        // Let picker transitions settle and give explicit user operations priority.
        var now = DateTimeOffset.UtcNow;
        venturePickerReadyAt ??= now.AddSeconds(1);
        if (now < venturePickerReadyAt.Value) return;
        ventureVisitHandled = true;
        automation.StartConfigured();
    }

    private bool IsIdleVenturePicker => bridge.IsRetainerPickerVisible &&
        !bridge.IsRetainerMenuVisible && !bridge.IsRetainerDialogueVisible &&
        !bridge.IsRetainerSellListVisible && !bridge.IsSellWindowVisible && !bridge.IsComparisonVisible &&
        !bridge.IsVentureTaskAskVisible && !bridge.IsVentureTaskResultVisible && !bridge.IsVentureTaskSupplyVisible &&
        !bridge.IsClientStateUnavailable;

    private string clipboardSearchMessage = "";
    private void DrawMarketboardClipboard()
    {
        if (disposed) return;
        if (disposed || !bridge.TryGetMarketboardMenuPosition(out var position)) return;
        Dalamud.Bindings.ImGui.ImGui.SetNextWindowPos(new System.Numerics.Vector2(position.X, Math.Max(0, position.Y - 62)), Dalamud.Bindings.ImGui.ImGuiCond.Always);
        Dalamud.Bindings.ImGui.ImGui.SetNextWindowBgAlpha(1);
        var flags = Dalamud.Bindings.ImGui.ImGuiWindowFlags.NoDecoration | Dalamud.Bindings.ImGui.ImGuiWindowFlags.AlwaysAutoResize |
            Dalamud.Bindings.ImGui.ImGuiWindowFlags.NoSavedSettings | Dalamud.Bindings.ImGui.ImGuiWindowFlags.NoMove | Dalamud.Bindings.ImGui.ImGuiWindowFlags.NoFocusOnAppearing;
        if (Dalamud.Bindings.ImGui.ImGui.Begin("Marketboard clipboard##RetainerPricer", flags))
        {
            if (Dalamud.Bindings.ImGui.ImGui.Button("Open buy list")) window.OpenBuyList();
            Dalamud.Bindings.ImGui.ImGui.BeginDisabled(!controller.CanSearchBuyListItem);
            if (Dalamud.Bindings.ImGui.ImGui.Button("Paste clipboard and search"))
            {
                var name = Dalamud.Bindings.ImGui.ImGui.GetClipboardText()?.Trim();
                var item = sniper.MarketableItems.FirstOrDefault(item => string.Equals(item.Name, name, StringComparison.CurrentCultureIgnoreCase));
                if (item is null) clipboardSearchMessage = "Copy an exact marketable item name first.";
                else { clipboardSearchMessage = ""; Dispatch(() => controller.SearchBuyListItem(item.ItemId)); }
            }
            Dalamud.Bindings.ImGui.ImGui.EndDisabled();
            if (!string.IsNullOrEmpty(clipboardSearchMessage)) Dalamud.Bindings.ImGui.ImGui.TextUnformatted(clipboardSearchMessage);
        }
        Dalamud.Bindings.ImGui.ImGui.End();
    }

    private void DrawRetainerListingButton()
    {
        if (disposed) return;
        if ((!config.ShowRetainerListingButton && !config.ShowRetainerUpdateButton && !config.ShowRetainerVendorButton) || disposed || !bridge.TryGetRetainerListingButtonPosition(out var position)) return;
        var vendorWidth = Dalamud.Bindings.ImGui.ImGui.CalcTextSize("Retainer vendor items").X + 2 * Dalamud.Bindings.ImGui.ImGui.GetStyle().FramePadding.X;
        var updateWidth = Dalamud.Bindings.ImGui.ImGui.CalcTextSize("Update existing listings").X + 2 * Dalamud.Bindings.ImGui.ImGui.GetStyle().FramePadding.X;
        position.X -= vendorWidth + Dalamud.Bindings.ImGui.ImGui.GetStyle().ItemSpacing.X;
        if (config.ShowRetainerUpdateButton) position.X -= updateWidth + Dalamud.Bindings.ImGui.ImGui.GetStyle().ItemSpacing.X;
        Dalamud.Bindings.ImGui.ImGui.SetNextWindowPos(position);
        var flags = Dalamud.Bindings.ImGui.ImGuiWindowFlags.NoDecoration | Dalamud.Bindings.ImGui.ImGuiWindowFlags.AlwaysAutoResize |
            Dalamud.Bindings.ImGui.ImGuiWindowFlags.NoSavedSettings | Dalamud.Bindings.ImGui.ImGuiWindowFlags.NoMove |
            Dalamud.Bindings.ImGui.ImGuiWindowFlags.NoBackground | Dalamud.Bindings.ImGui.ImGuiWindowFlags.NoFocusOnAppearing;
        Dalamud.Bindings.ImGui.ImGui.PushStyleVar(Dalamud.Bindings.ImGui.ImGuiStyleVar.WindowPadding, System.Numerics.Vector2.Zero);
        if (Dalamud.Bindings.ImGui.ImGui.Begin("Retainer listing shortcut##RetainerPricer", flags))
        {
            if (config.ShowRetainerListingButton)
            {
            Dalamud.Bindings.ImGui.ImGui.BeginDisabled(!controller.CanStartListingItems || controller.Busy || automation.IsRunning || vendor.IsRunning || ventures.IsRunning);
            if (Dalamud.Bindings.ImGui.ImGui.Button("Start listing items")) window.RequestListingFromMarketMenu();
            Dalamud.Bindings.ImGui.ImGui.EndDisabled();
            if (Dalamud.Bindings.ImGui.ImGui.IsItemHovered(Dalamud.Bindings.ImGui.ImGuiHoveredFlags.AllowWhenDisabled))
                Dalamud.Bindings.ImGui.ImGui.SetTooltip("List eligible carried inventory using your current pricing rules and exclusions. Existing confirmation prompts still apply.");
            }
            if (config.ShowRetainerUpdateButton)
            {
                if (config.ShowRetainerListingButton) Dalamud.Bindings.ImGui.ImGui.SameLine();
                Dalamud.Bindings.ImGui.ImGui.BeginDisabled(!controller.CanApplyExisting || controller.Busy || automation.IsRunning || vendor.IsRunning || ventures.IsRunning || desynthesis.IsRunning);
                if (Dalamud.Bindings.ImGui.ImGui.Button("Update existing listings", new System.Numerics.Vector2(updateWidth, 0)))
                    Dispatch(controller.UpdateExistingListings);
                Dalamud.Bindings.ImGui.ImGui.EndDisabled();
                if (Dalamud.Bindings.ImGui.ImGui.IsItemHovered(Dalamud.Bindings.ImGui.ImGuiHoveredFlags.AllowWhenDisabled))
                    Dalamud.Bindings.ImGui.ImGui.SetTooltip("Update existing listings using your pricing scope, exclusions and price-drop checks. Same action as the main window.");
            }
            if (config.ShowRetainerVendorButton)
            {
                if (config.ShowRetainerListingButton || config.ShowRetainerUpdateButton) Dalamud.Bindings.ImGui.ImGui.SameLine();
            Dalamud.Bindings.ImGui.ImGui.BeginDisabled(controller.Busy || automation.IsRunning || vendor.IsRunning || ventures.IsRunning || bridge.RetainerSaleAvailabilityError is not null);
            if (Dalamud.Bindings.ImGui.ImGui.Button("Retainer vendor items", new System.Numerics.Vector2(vendorWidth, 0)))
            {
                window.IsOpen = true;
                Dispatch(vendor.Start);
            }
            Dalamud.Bindings.ImGui.ImGui.EndDisabled();
            if (Dalamud.Bindings.ImGui.ImGui.IsItemHovered(Dalamud.Bindings.ImGui.ImGuiHoveredFlags.AllowWhenDisabled))
                Dalamud.Bindings.ImGui.ImGui.SetTooltip("Same as Start retainer sales: uses your price threshold, retainer-sale whitelist, Don't vendor list, exclusions and saved-gearset protections. Unsellable items are skipped.");
            }
        }
        Dalamud.Bindings.ImGui.ImGui.End();
        Dalamud.Bindings.ImGui.ImGui.PopStyleVar();
    }

    private void DrawRetainerVentureButton()
    {
        if (disposed) return;
        var showVenture = config.ShowVentures && config.ShowRetainerVentureButton;
        if ((!config.ShowRetainerUpdateButton && !showVenture) || disposed || !bridge.TryGetRetainerVentureButtonPosition(out var position)) return;
        var updateWidth = Dalamud.Bindings.ImGui.ImGui.CalcTextSize("Update existing listings").X + 2 * Dalamud.Bindings.ImGui.ImGui.GetStyle().FramePadding.X;
        position.X -= updateWidth + Dalamud.Bindings.ImGui.ImGui.GetStyle().ItemSpacing.X;
        Dalamud.Bindings.ImGui.ImGui.SetNextWindowPos(position);
        var flags = Dalamud.Bindings.ImGui.ImGuiWindowFlags.NoDecoration | Dalamud.Bindings.ImGui.ImGuiWindowFlags.AlwaysAutoResize |
            Dalamud.Bindings.ImGui.ImGuiWindowFlags.NoSavedSettings | Dalamud.Bindings.ImGui.ImGuiWindowFlags.NoMove |
            Dalamud.Bindings.ImGui.ImGuiWindowFlags.NoBackground | Dalamud.Bindings.ImGui.ImGuiWindowFlags.NoFocusOnAppearing;
        Dalamud.Bindings.ImGui.ImGui.PushStyleVar(Dalamud.Bindings.ImGui.ImGuiStyleVar.WindowPadding, System.Numerics.Vector2.Zero);
        if (Dalamud.Bindings.ImGui.ImGui.Begin("Retainer venture shortcut##RetainerPricer", flags))
        {
            if (config.ShowRetainerUpdateButton)
            {
            Dalamud.Bindings.ImGui.ImGui.BeginDisabled(controller.Busy || automation.IsRunning || vendor.IsRunning || ventures.IsRunning);
            if (Dalamud.Bindings.ImGui.ImGui.Button("Update existing listings", new System.Numerics.Vector2(updateWidth, 0))) Dispatch(controller.UpdateExistingListings);
            Dalamud.Bindings.ImGui.ImGui.EndDisabled();
            if (Dalamud.Bindings.ImGui.ImGui.IsItemHovered(Dalamud.Bindings.ImGui.ImGuiHoveredFlags.AllowWhenDisabled))
                Dalamud.Bindings.ImGui.ImGui.SetTooltip("Update existing retainer listings using your configured pricing rules, exclusions, and price-drop checks.");
            }
            if (showVenture)
            {
                if (config.ShowRetainerUpdateButton) Dalamud.Bindings.ImGui.ImGui.SameLine();
            Dalamud.Bindings.ImGui.ImGui.BeginDisabled(!config.RunVentures || controller.Busy || automation.IsRunning || vendor.IsRunning || ventures.IsRunning);
            Dalamud.Bindings.ImGui.ImGui.PushStyleColor(Dalamud.Bindings.ImGui.ImGuiCol.Button, new System.Numerics.Vector4(0.84f, 0.70f, 0.12f, 1));
            Dalamud.Bindings.ImGui.ImGui.PushStyleColor(Dalamud.Bindings.ImGui.ImGuiCol.ButtonHovered, new System.Numerics.Vector4(0.96f, 0.82f, 0.22f, 1));
            Dalamud.Bindings.ImGui.ImGui.PushStyleColor(Dalamud.Bindings.ImGui.ImGuiCol.ButtonActive, new System.Numerics.Vector4(0.70f, 0.57f, 0.08f, 1));
            Dalamud.Bindings.ImGui.ImGui.PushStyleColor(Dalamud.Bindings.ImGui.ImGuiCol.Text, new System.Numerics.Vector4(0.08f, 0.07f, 0.02f, 1));
            if (Dalamud.Bindings.ImGui.ImGui.Button(ventures.IsRunning ? "Venture cycle running..." : "Start venture cycle")) Dispatch(ventures.Start);
            Dalamud.Bindings.ImGui.ImGui.PopStyleColor(4);
            Dalamud.Bindings.ImGui.ImGui.EndDisabled();
            if (Dalamud.Bindings.ImGui.ImGui.IsItemHovered(Dalamud.Bindings.ImGui.ImGuiHoveredFlags.AllowWhenDisabled))
                Dalamud.Bindings.ImGui.ImGui.SetTooltip(config.RunVentures ? "Start your configured Retainer Pricer venture cycle. Finish active operations first." : "Enable Run ventures in Retainer Pricer's Ventures tab first.");
            }
        }
        Dalamud.Bindings.ImGui.ImGui.End();
        Dalamud.Bindings.ImGui.ImGui.PopStyleVar();
    }

    private int inventoryDesynthesisCount;
    private string? inventoryDesynthesisBlock;
    private DateTimeOffset nextInventoryDesynthesisCheck;

    private string? OtherRunBlock() => submarines.IsRunning || expertDelivery.IsActive || automation.IsRunning
        ? "Wait for other Retainer Pricer operations to finish." : null;
    private string? InventoryDesynthesisBlock() => OtherRunBlock() ?? desynthesis.InventoryStartBlock;
    private string? DutyDesynthesisBlock() => OtherRunBlock() ?? desynthesis.StartBlock;

    private void DrawInventoryDesynthesisButton()
    {
        if (disposed || !config.ShowDesynthesisList || !config.ShowInventoryDesynthesisButton ||
            !bridge.TryGetInventoryButtonPosition(out var position)) return;
        var running = desynthesis.IsRunning;
        var now = DateTimeOffset.UtcNow;
        // Counting walks every bag and the armoury chest, so refresh it twice a second instead of every frame.
        if (!running && now >= nextInventoryDesynthesisCheck)
        {
            nextInventoryDesynthesisCheck = now.AddMilliseconds(500);
            inventoryDesynthesisBlock = InventoryDesynthesisBlock();
            inventoryDesynthesisCount = inventoryDesynthesisBlock is null ? desynthesis.CountItems() : 0;
        }
        Dalamud.Bindings.ImGui.ImGui.SetNextWindowPos(position, Dalamud.Bindings.ImGui.ImGuiCond.Always, new System.Numerics.Vector2(1, 0));
        var flags = Dalamud.Bindings.ImGui.ImGuiWindowFlags.NoDecoration | Dalamud.Bindings.ImGui.ImGuiWindowFlags.AlwaysAutoResize |
            Dalamud.Bindings.ImGui.ImGuiWindowFlags.NoSavedSettings | Dalamud.Bindings.ImGui.ImGuiWindowFlags.NoMove |
            Dalamud.Bindings.ImGui.ImGuiWindowFlags.NoBackground | Dalamud.Bindings.ImGui.ImGuiWindowFlags.NoFocusOnAppearing;
        Dalamud.Bindings.ImGui.ImGui.PushStyleVar(Dalamud.Bindings.ImGui.ImGuiStyleVar.WindowPadding, System.Numerics.Vector2.Zero);
        if (Dalamud.Bindings.ImGui.ImGui.Begin("Inventory desynthesis shortcut##RetainerPricer", flags))
        {
            if (running)
            {
                if (Dalamud.Bindings.ImGui.ImGui.Button("Stop desynth###inventoryDesynth")) Dispatch(() => desynthesis.Stop());
                if (Dalamud.Bindings.ImGui.ImGui.IsItemHovered()) Dalamud.Bindings.ImGui.ImGui.SetTooltip(desynthesis.Status);
            }
            else
            {
                Dalamud.Bindings.ImGui.ImGui.BeginDisabled(inventoryDesynthesisCount == 0);
                var label = inventoryDesynthesisCount > 0 ? $"Desynth now ({inventoryDesynthesisCount})" : "Desynth now";
                if (Dalamud.Bindings.ImGui.ImGui.Button(label + "###inventoryDesynth")) Dispatch(StartInventoryDesynthesis);
                Dalamud.Bindings.ImGui.ImGui.EndDisabled();
                if (Dalamud.Bindings.ImGui.ImGui.IsItemHovered(Dalamud.Bindings.ImGui.ImGuiHoveredFlags.AllowWhenDisabled))
                    Dalamud.Bindings.ImGui.ImGui.SetTooltip(inventoryDesynthesisBlock ?? (inventoryDesynthesisCount == 0
                        ? "Nothing on your desynthesis list is in your bags or armoury chest. Protected items are skipped."
                        : "Desynthesizes the items on your desynthesis list, from your bags and armoury chest. This cannot be undone. Exceptions, gear-set items and collectables are skipped."));
            }
        }
        Dalamud.Bindings.ImGui.ImGui.End();
        Dalamud.Bindings.ImGui.ImGui.PopStyleVar();
    }

    private void StartInventoryDesynthesis()
    {
        // The label can be half a second old, so check again before anything is destroyed.
        nextInventoryDesynthesisCheck = DateTimeOffset.MinValue;
        if (desynthesis.IsRunning || InventoryDesynthesisBlock() is not null || desynthesis.CountItems() == 0) return;
        desynthesis.Start();
    }

    private void DrawRetainerAutomationToggle()
    {
        if (disposed || !bridge.TryGetRetainerAutomationTogglePosition(out var position)) return;
        Dalamud.Bindings.ImGui.ImGui.SetNextWindowPos(position, Dalamud.Bindings.ImGui.ImGuiCond.Always,
            new System.Numerics.Vector2(1, 1));
        var flags = Dalamud.Bindings.ImGui.ImGuiWindowFlags.NoDecoration | Dalamud.Bindings.ImGui.ImGuiWindowFlags.AlwaysAutoResize |
            Dalamud.Bindings.ImGui.ImGuiWindowFlags.NoSavedSettings | Dalamud.Bindings.ImGui.ImGuiWindowFlags.NoMove |
            Dalamud.Bindings.ImGui.ImGuiWindowFlags.NoBackground | Dalamud.Bindings.ImGui.ImGuiWindowFlags.NoFocusOnAppearing;
        Dalamud.Bindings.ImGui.ImGui.PushStyleVar(Dalamud.Bindings.ImGui.ImGuiStyleVar.WindowPadding, System.Numerics.Vector2.Zero);
        if (Dalamud.Bindings.ImGui.ImGui.Begin("Retainer automation toggle##RetainerPricer", flags))
        {
            var busy = controller.Busy || automation.IsRunning || vendor.IsRunning || ventures.IsRunning ||
                desynthesis.IsRunning || ttCards.IsRunning || jobPurchase.IsRunning;
            Dalamud.Bindings.ImGui.ImGui.BeginDisabled(busy);
            var enabled = config.AutoRunFullSequence;
            if (Dalamud.Bindings.ImGui.ImGui.Checkbox("Automatically run the full sequence", ref enabled))
            {
                config.AutoRunFullSequence = enabled;
                Save();
            }
            Dalamud.Bindings.ImGui.ImGui.EndDisabled();
            if (Dalamud.Bindings.ImGui.ImGui.IsItemHovered(Dalamud.Bindings.ImGui.ImGuiHoveredFlags.AllowWhenDisabled))
                Dalamud.Bindings.ImGui.ImGui.SetTooltip(busy
                    ? "Finish the current operation before changing automatic runs."
                    : "Same setting as Automation: collect rewards, reassign ventures, list new items, then update listings at an idle retainer picker. Run ventures must be enabled for the venture steps.");
        }
        Dalamud.Bindings.ImGui.ImGui.End();
        Dalamud.Bindings.ImGui.ImGui.PopStyleVar();
    }

    private readonly ExpertDeliveryAuto expertDelivery;
    private readonly IKeyState keys;

    private void DrawExpertDelivery()
    {
        if (disposed || !config.ShowExpertDeliveryCheckbox) return;
        var busy = controller.Busy || automation.IsRunning || vendor.IsRunning || ventures.IsRunning ||
            desynthesis.IsRunning || ttCards.IsRunning || jobPurchase.IsRunning;
        expertDelivery.Draw(busy, keys[VirtualKey.SHIFT]);
    }

    private void Toggle() { if (!disposed) window.Toggle(); }
    private void OnChatMessage(Dalamud.Game.Chat.IHandleableChatMessage message) {
        if (disposed) return;
        submarines.NoteChat(message.Message.TextValue);
        try { controller.NoteSaleMessage(message.Message); }
        catch (Exception ex) { log.Warning(ex, "Could not record a retainer sale from chat."); }
        try { houseLinks.Add(message); }
        catch (Exception ex) { log.Warning(ex, "Could not add a house address link."); }
    }
    // Background undercut checks wait while any automation or pricing run is active, so they never compete with it for Universalis requests.
    private bool AutomationBusy() => controller.Busy || automation.IsRunning || vendor.IsRunning || ventures.IsRunning ||
        submarines.IsRunning || desynthesis?.IsRunning == true || ttCards?.IsRunning == true || jobPurchase?.IsRunning == true ||
        multiCharacters?.IsRunning == true;
    private DateTimeOffset? saveRetryAt;
    private readonly SalesHistoryFile salesFile;
    private readonly bool moveSales = true;

    // Another program holding the settings file must not stop a run: keep the settings in memory and save again shortly.
    private void Save()
    {
        config.CommitLists();
        SettingsProfiles.Capture(config);
        try
        {
            if (moveSales) salesFile.Save(config);
            pluginInterface.SavePluginConfig(config);
            saveRetryAt = null;
        }
        catch (Exception ex)
        {
            saveRetryAt = DateTimeOffset.UtcNow.AddSeconds(3);
            log.Warning(ex, "Settings could not be saved; trying again shortly.");
        }
    }

    public void Dispose()
    {
        disposed = true;
        if (saveRetryAt is not null) Save();
        var failures = shutdown.Run(
            ("Board test", () => boardProbe.Stop()), ("Framework update", () => framework.Update -= Update),
            ("Cutscene skip", cutsceneSkip.Restore),
            ("Chat listener", () => chat.ChatMessage -= OnChatMessage),
            ("House address links", houseLinks.Dispose),
            ("House travel question", () => pluginInterface.UiBuilder.Draw -= houseLinks.Draw),
            ("Login listener", () => clientState.Login -= OnLogin),
            ("Board input diagnostics", () => pluginInterface.UiBuilder.Draw -= boardProbe.ObserveMouse),
            ("Board header", () => bridge.ListingHeader -= boardProbe.OnListingHeader),
            ("Board lifecycle", () => boardProbe.Unlisten(boardLifecycle)),
            ("Purchase request", () => marketBoard.PurchaseRequested -= OnPurchaseRequested),
            ("Purchase response", () => marketBoard.ItemPurchased -= OnItemPurchased),
            ("Sale history", () => marketBoard.HistoryReceived -= OnSaleHistory),
            ("Window drawing", () => pluginInterface.UiBuilder.Draw -= windows.Draw),
            ("Clipboard drawing", () => pluginInterface.UiBuilder.Draw -= DrawMarketboardClipboard),
            ("Venture button", () => pluginInterface.UiBuilder.Draw -= DrawRetainerVentureButton),
            ("Listing button", () => pluginInterface.UiBuilder.Draw -= DrawRetainerListingButton),
            ("Automation toggle", () => pluginInterface.UiBuilder.Draw -= DrawRetainerAutomationToggle),
            ("Inventory desynthesis button", () => pluginInterface.UiBuilder.Draw -= DrawInventoryDesynthesisButton),
            ("Duty gear question", () => pluginInterface.UiBuilder.Draw -= dutyGear.Draw),
            ("Expert delivery", () => pluginInterface.UiBuilder.Draw -= DrawExpertDelivery),
            ("Tooltip drawing", () => pluginInterface.UiBuilder.Draw -= itemPriceTooltip.Draw),
            ("ROI drawing", () => pluginInterface.UiBuilder.Draw -= marketboardRoi.Draw),
            ("Armoury markers", () => pluginInterface.UiBuilder.Draw -= armouryMarkers.Draw),
            ("Main UI", () => pluginInterface.UiBuilder.OpenMainUi -= Toggle),
            ("Config UI", () => pluginInterface.UiBuilder.OpenConfigUi -= Toggle),
            ("Inventory menus", inventoryMenus.Dispose),
            ("Main command", () => commands.RemoveHandler("/retainerpricer")),
            ("Retainer command", () => commands.RemoveHandler("/retainer")),
            ("Market command", () => { if (marketRegistered) commands.RemoveHandler("/market"); }),
            ("RPM command", () => { if (rpmRegistered) commands.RemoveHandler("/rpm"); }),
            ("RP command", () => { if (rpAliasRegistered) commands.RemoveHandler("/rp"); }),
            ("Server bar", () => { serverInfoBarEntry.OnClick = null; serverInfoBarEntry.Remove(); }),
            ("Multi-character run", () => multiCharacters.Stop()),
            ("Submarines", () => submarines.Stop()),
            ("Grand Company travel", () => companyTravel.Stop("Plugin unloaded.")),
            ("TT cards", () => ttCards.Stop()),
            ("Modern Vocation", () => jobPurchase.Stop()),
            ("Desynthesis", () => desynthesis.Stop()),
            // Cancel the parent before disposing controllers it calls.
            ("Automation", () => automation.Cancel()),
            ("Pricing", controller.Dispose),
            ("Vendor", vendor.Dispose),
            ("Ventures", () => ventures.Cancel()),
            ("Sniper", sniper.Dispose),
            ("Listings dashboard", dashboard.Dispose),
            ("Tooltip", itemPriceTooltip.Dispose),
            ("Sale history import", retainerHistory.Dispose),
            ("ROI", marketboardRoi.Dispose),
            ("Native hooks", bridge.Dispose),
            ("Market HTTP client", universalis.Dispose),
            ("Feedback HTTP client", feedback.Dispose),
            ("Windows", windows.RemoveAllWindows));
        foreach (var (step, error) in failures)
            log.Error(error, "Retainer Pricer shutdown cleanup failed: {Step}. Other cleanup steps were still attempted.", step);
    }
}
