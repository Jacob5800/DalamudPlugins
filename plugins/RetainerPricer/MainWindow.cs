using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using Dalamud.Utility;

namespace RetainerPricer;

internal sealed partial class MainWindow : Window
{
    private const string EmptyBatchListPopup = "Batch selling list is empty.";
    private const string EmptyExceptionsWarningPopup = "Your Exceptions list is empty";
    private const string MarketboardRequiredPopup = "Open a marketboard first";
    private const string DiscordInviteUrl = "https://discord.gg/TTPZ82xaUd";
    private readonly PluginConfig config;
    private readonly PricingController controller;
    private readonly IReadOnlyList<ItemChoice> itemChoices;
    private readonly Func<MarketWorld?> homeWorld;
    private readonly Action save;
    private readonly Action<Action> dispatch;
    private readonly Func<string?> retainerError;
    private readonly FeedbackClient feedback;
    private readonly SniperMonitor sniper;
    private readonly AutoVendorController vendor;
    private readonly Action<bool> setServerInfoBarShown;
    private readonly VentureController ventures;
    private readonly AutomationController automation;
    private readonly DesynthesisController desynthesis;
    private readonly TtCardSaleController ttCards;
    private readonly RetainerJobPurchaseController jobPurchase;
    private readonly IReadOnlySet<uint> desynthesizableIds;
    private string profileName = "", selectedProfile = "", profileStatus = "";
    private string desynthesisSearch = "";
    private bool openDesynthesisTab, openGearSets;
    private string gearSetSearch = "", gearSetSearched = "";
    private IReadOnlyList<GearSet> gearSetResults = [];
    // Built on first use: it reads every piece of gear in the game.
    internal Lazy<IReadOnlyList<GearSet>>? GearSets { get; set; }
    /// <summary>The dungeons with their gear, including what the player got there.</summary>
    internal Func<IReadOnlyList<GearSet>, IReadOnlyList<Dungeon>> Dungeons { get; set; } = _ => [];
    private IReadOnlyList<Dungeon> dungeons = [], dungeonResults = [];
    private int gearSetSeen = -1;
    private string strifeNewName = "";
    private static readonly System.Numerics.Vector4 StrifeCyan = new(0.25f, 0.9f, 1f, 1f);
    private IReadOnlyList<uint> desynthesisSnapshot = [];
    private string desynthesisSnapshotStatus = "";
    internal MultiCharacterRun? MultiCharacters { get; set; }
    internal Func<bool>? LifestreamLoaded { get; set; }
    internal Func<string>? CutsceneSkipStatus { get; set; }
    /// <summary>The logged-in character is in the Amber free company; its options are only shown then.</summary>
    internal Func<bool>? AmberMember { get; set; }
    internal Func<ulong>? CurrentContentId { get; set; }
    internal SubmarineController? Submarines { get; set; }
    internal ExpertDeliveryTab? ExpertDelivery { get; set; }
    private bool UiBusy => Submarines?.IsRunning == true || MultiCharacters?.IsRunning == true || controller.Busy || automation.IsRunning || desynthesis.IsRunning || ttCards.IsRunning || jobPurchase.IsRunning;
    private readonly bool isTesting;
    private readonly UndercutNotifier dashboard;
    private readonly Dictionary<ulong, string> ventureSearches = [];
    private string sniperItemSearch = "";
    private CarriedItemCandidate? largeStackPopupItem;
    private int largeStackPerListing = 50, largeStackTotal;
    private SellItem? historyPopupItem;
    private int historyPrice;
    private int sniperDealsPage;
    private bool openBuyListTab;
    private SniperDeal? pendingBuyListRemoval;
    public void OpenBuyList() { IsOpen = true; openBuyListTab = true; }
    private readonly HashSet<string> selectedBuyOffers = [];
    private int buyListPage;
    private string buyListSearchMessage = "";
    private string sniperDealSearch = "";
    private bool openSniperResultsTab;
    private uint sniperResultsWorldId;
    private bool sniperExcludeHomeWorld;
    private readonly List<ItemChoice> sniperItemSelections = [];
    private string backupPath = "";
    private string backupStatus = "";
    private System.Text.Json.Nodes.JsonObject? backupPreview;
    private string lookupSearch = "";
    private string lookupSearchCache = "";
    private List<ItemChoice> lookupMatches = [];
    private bool openPriceLookupTab;
    private bool openPriceSearchTab;
    internal Action? OpenRemoteBoard { get; set; }
    private bool openRetrievedPriceTab;
    private ItemChoice? lookupSelection;
    private bool lookupHq;
    private ulong existingRetainerFilter;
    private string existingListingSearch = "";
    private string exceptionSearch = "";
    private string exceptionSearchCache = "";
    private List<ItemChoice> exceptionMatches = [];
    private ItemChoice? exceptionSelection;
    private string? exceptionBulkAddMessage;
    private string noRepriceSearch = "";
    private string noRepriceSearchCache = "";
    private List<ItemChoice> noRepriceMatches = [];
    private ItemChoice? noRepriceSelection;
    private string dontMarketSearch = "";
    private string dontMarketSearchCache = "";
    private List<ItemChoice> dontMarketMatches = [];
    private ItemChoice? dontMarketSelection;
    private string batchSearch = "";
    private string batchSearchCache = "";
    private List<ItemChoice> batchMatches = [];
    private ItemChoice? batchSelection;
    private int batchQuantityInput = 10;
    private int batchMaximumTotalInput;
    private string? heldOperation, heldStatus, heldPricingStatus;
    private (uint ItemId, bool IsHq)? resetSalesItem;
    private bool openResetPopup;
    private string dontVendorSearch = "";
    private string dontVendorSearchCache = "";
    private List<ItemChoice> dontVendorMatches = [];
    private ItemChoice? dontVendorSelection;
    private string retainerSaleSearch = "";
    private string retainerSaleSearchCache = "";
    private List<ItemChoice> retainerSaleMatches = [];
    private ItemChoice? retainerSaleSelection;
    private string? batchBulkAddMessage;
    private string feedbackMessage = "";
    private string? feedbackStatus;
    private bool feedbackSending;
    private Action? pendingEmptyExceptionsListingStart;
    private bool startListingFromShortcut;
    public void RequestListingFromMarketMenu() { IsOpen = true; startListingFromShortcut = true; }

    public Func<string>? MarketboardRoiDiagnostics { get; set; }
    public StatusHistory? OperationHistory { get; set; }
    private bool statusFailuresOnly = true;
    public bool PriceInsightLoaded { get; set; }

    public MainWindow(PluginConfig config, PricingController controller, IReadOnlyList<ItemChoice> itemChoices,
        Func<MarketWorld?> homeWorld, Action save, Action<Action> dispatch,
        Func<string?> retainerError, FeedbackClient feedback, SniperMonitor sniper, AutoVendorController vendor,
        Action<bool> setServerInfoBarShown, VentureController ventures, AutomationController automation, bool isTesting,
        UndercutNotifier dashboard, DesynthesisController desynthesis, IReadOnlySet<uint> desynthesizableIds, TtCardSaleController ttCards, RetainerJobPurchaseController jobPurchase) : base("Retainer Pricer")
    {
        (this.config, this.controller, this.itemChoices, this.homeWorld, this.save, this.dispatch, this.retainerError) =
            (config, controller, itemChoices, homeWorld, save, dispatch, retainerError);
        this.desynthesis = desynthesis;
        this.ttCards = ttCards;
        this.jobPurchase = jobPurchase;
        this.desynthesizableIds = desynthesizableIds;
        this.feedback = feedback;
        this.sniper = sniper;
        this.vendor = vendor;
        this.setServerInfoBarShown = setServerInfoBarShown;
        this.ventures = ventures;
        this.automation = automation;
        this.isTesting = isTesting;
        this.dashboard = dashboard;
        if (config.Source != PriceSource.Universalis)
        {
            config.Source = PriceSource.Universalis;
            save();
        }
        Size = new Vector2(860, 640);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    private void RequestListingStart(Action start)
    {
        if (config.Active(RuleList.Exceptions).Items.Count == 0 && !config.DontShowEmptyExceptionsWarningAgain)
        {
            pendingEmptyExceptionsListingStart = start;
            ImGui.OpenPopup(EmptyExceptionsWarningPopup);
            return;
        }

        dispatch(start);
    }

    private void FinishEmptyExceptionsListingStart(bool rememberChoice)
    {
        var start = pendingEmptyExceptionsListingStart;
        pendingEmptyExceptionsListingStart = null;
        if (rememberChoice)
        {
            config.DontShowEmptyExceptionsWarningAgain = true;
            save();
        }
        ImGui.CloseCurrentPopup();
        if (start is not null) dispatch(start);
    }

    private void CancelEmptyExceptionsListingStart()
    {
        pendingEmptyExceptionsListingStart = null;
        ImGui.CloseCurrentPopup();
    }

    // Closing the window counts as having seen the setup; it is under Settings, Setup afterwards.
    public override void OnClose()
    {
        if (config.SetupWizardDone) return;
        config.SetupWizardDone = true;
        setupStep = 0;
        save();
    }

    public override void PreDraw()
    {
        // Draw() is skipped when collapsed, so reveal reviews before ImGui.Begin.
        if (controller.WaitingForPriceReviews || controller.HistoryReviewItem is not null ||
            controller.MateriaWarningItem is not null || controller.PriceIncreaseItem is not null ||
            controller.BelowVendorItem is not null || controller.LargeStackReviewItem is not null ||
            controller.StrifeStockReviewItem is not null || desynthesis.WaitingForBuff || desynthesis.WaitingForMateria)
            ImGui.SetNextWindowCollapsed(false, ImGuiCond.Always);
    }

    public override void Draw()
    {
        if (startListingFromShortcut) { startListingFromShortcut = false; RequestListingStart(controller.StartListingItems); }
        if (controller.LargeStackReviewItem is { } large)
        {
            if (!ReferenceEquals(largeStackPopupItem, large))
            { largeStackPopupItem = large; largeStackPerListing = 50; largeStackTotal = (int)large.Quantity; }
            ImGui.OpenPopup("Large inventory stack");
        }
        // Unsold-listing reminder: only while nothing else is running or waiting for a decision.
        if (!UiBusy && !desynthesis.IsRunning && !automation.IsRunning && !ventures.IsRunning && !vendor.IsRunning &&
            controller.LargeStackReviewItem is null && controller.StrifeStockReviewItem is null && controller.BelowVendorItem is null &&
            controller.HistoryReviewItem is null && controller.PriceIncreaseItem is null && controller.MateriaWarningItem is null &&
            !controller.WaitingForPriceReviews)
        {
            var staleNow = controller.FindStaleListings();
            if (staleNow.Count > 0) ImGui.OpenPopup("Unsold listings");
        }
        if (ImGui.BeginPopupModal("Unsold listings", ImGuiWindowFlags.AlwaysAutoResize))
        {
            var shownStale = controller.FindStaleListings();
            if (shownStale.Count == 0) ImGui.CloseCurrentPopup();
            else
            {
                ImGui.TextWrapped($"These listings have been up for {config.StaleListingDays}+ days without selling. Keep them, reprice them, withdraw them to relist, or stop asking about an item.");
                if (controller.QueuedWithdrawCount > 0) ImGui.TextColored(new Vector4(0.45f, 0.85f, 1f, 1f), $"{controller.QueuedWithdrawCount} listing(s) will be withdrawn in the next Update existing listings run.");
                foreach (var stale in shownStale.Take(15))
                {
                    var days = (int)(DateTimeOffset.UtcNow - stale.Since).TotalDays;
                    ImGui.TextUnformatted($"{ItemName(stale.ItemId)}{(stale.IsHq ? " (HQ)" : "")} x{stale.Quantity} · {stale.Price:N0} gil · {stale.RetainerName} · {days} days");
                    ImGui.SameLine();
                    if (ImGui.SmallButton($"Keep##k{stale.RetainerId}{stale.Key}")) controller.KeepStaleListing(stale);
                    ImGui.SameLine();
                    if (ImGui.SmallButton($"Withdraw##w{stale.RetainerId}{stale.Key}")) controller.QueueWithdraw(stale);
                    if (ImGui.IsItemHovered()) ImGui.SetTooltip("Takes it back to your inventory during the next Update existing listings run, so the next listing run lists it again.");
                    ImGui.SameLine();
                    if (ImGui.SmallButton($"Skip this item##s{stale.RetainerId}{stale.Key}")) controller.IgnoreStaleItem(stale.ItemId);
                }
                if (shownStale.Count > 15) ImGui.TextDisabled($"…and {shownStale.Count - 15} more.");
                if (ImGui.Button("Reprice (Update existing listings)")) { controller.DismissStaleListingsThisSession(shownStale); dispatch(controller.UpdateExistingListings); ImGui.CloseCurrentPopup(); }
                ImGui.SameLine();
                if (ImGui.Button("Keep all")) { foreach (var stale in shownStale) controller.KeepStaleListing(stale); ImGui.CloseCurrentPopup(); }
                ImGui.SameLine();
                if (ImGui.Button("Ask me later")) { controller.DismissStaleListingsThisSession(shownStale); ImGui.CloseCurrentPopup(); }
            }
            ImGui.EndPopup();
        }
        if (controller.StrifeStockReviewItem is not null) ImGui.OpenPopup("Strife: already listed");
        if (ImGui.BeginPopupModal("Strife: already listed", ImGuiWindowFlags.AlwaysAutoResize))
        {
            if (controller.StrifeStockReviewItem is not { } strifeItem) ImGui.CloseCurrentPopup();
            else
            {
                ImGui.TextColored(new System.Numerics.Vector4(0.25f, 0.9f, 1f, 1f), strifeItem.Name);
                ImGui.TextWrapped($"You already listed {controller.StrifeStockReviewCount} of this item. Skip it, or continue listing more?");
                if (ImGui.Button("Continue listing")) { controller.ResolveStrifeStock(true); ImGui.CloseCurrentPopup(); }
                ImGui.SameLine();
                if (ImGui.Button("Skip")) { controller.ResolveStrifeStock(false); ImGui.CloseCurrentPopup(); }
                ImGui.SameLine();
                if (ImGui.Button("Stop listing")) { controller.Cancel("Listing stopped at the Strife stock warning."); ImGui.CloseCurrentPopup(); }
            }
            ImGui.EndPopup();
        }
        if (ImGui.BeginPopupModal("Large inventory stack", ImGuiWindowFlags.AlwaysAutoResize))
        {
            if (controller.LargeStackReviewItem is not { } stack) ImGui.CloseCurrentPopup();
            else
            {
                ImGui.TextUnformatted($"{stack.Name} ({(stack.IsHq ? "HQ" : "NQ")}) x {stack.Quantity}");
                ImGui.TextWrapped("This stack contains more than 50 items. Choose a listing size and total to sell, or keep it whole.");
                ImGui.SetNextItemWidth(160);
                ImGui.InputInt("Items per listing", ref largeStackPerListing);
                largeStackPerListing = Math.Clamp(largeStackPerListing, 1, (int)stack.Quantity);
                ImGui.SetNextItemWidth(160);
                ImGui.InputInt("Total items to sell", ref largeStackTotal);
                largeStackTotal = Math.Clamp(largeStackTotal, 1, (int)stack.Quantity);
                ImGui.TextUnformatted($"Up to {(largeStackTotal + largeStackPerListing - 1) / largeStackPerListing} listing(s); leave {stack.Quantity - largeStackTotal} carried.");
                ImGui.TextWrapped("The approved total applies to this item and quality for this listing run, across retainers. Stops when selling slots run out. Existing price and item-protection checks still apply.");
                if (ImGui.Button("Split / sell chosen amount"))
                { controller.ResolveLargeStack(true, largeStackPerListing, largeStackTotal); ImGui.CloseCurrentPopup(); }
                if (ImGui.Button("No, keep the full stack"))
                { controller.ResolveLargeStack(false); ImGui.CloseCurrentPopup(); }
                if (ImGui.Button("No, don't split and don't ask again"))
                { controller.ResolveLargeStack(false, dontAskAgain: true); ImGui.CloseCurrentPopup(); }
                if (ImGui.Button("Stop listing")) { controller.Cancel("Listing stopped at large-stack review."); ImGui.CloseCurrentPopup(); }
            }
            ImGui.EndPopup();
        }
        if (Submarines?.MaterialsQuestion is { } question)
        {
            ImGui.OpenPopup("Repair materials");
            if (ImGui.BeginPopupModal("Repair materials", ImGuiWindowFlags.AlwaysAutoResize))
            {
                ImGui.TextUnformatted(question);
                ImGui.TextUnformatted("Continue anyway redeploys without repairing; the game may refuse a submersible with a broken part.");
                if (ImGui.Button("Skip submarine")) { dispatch(() => Submarines.AnswerMaterials(false)); ImGui.CloseCurrentPopup(); }
                ImGui.SameLine();
                if (ImGui.Button("Continue anyway")) { dispatch(() => Submarines.AnswerMaterials(true)); ImGui.CloseCurrentPopup(); }
                ImGui.SameLine();
                if (ImGui.Button("Stop##Submarines")) { dispatch(() => Submarines.Stop()); ImGui.CloseCurrentPopup(); }
                ImGui.EndPopup();
            }
        }
        if (controller.BelowVendorItem is { } cheap)
        {
            ImGui.OpenPopup("Below NPC sale value");
            if (ImGui.BeginPopupModal("Below NPC sale value", ImGuiWindowFlags.AlwaysAutoResize))
            {
                ImGui.TextUnformatted($"{cheap.Name} ({(cheap.IsHq ? "HQ" : "NQ")}) x {cheap.Quantity}");
                ImGui.TextUnformatted(cheap.IsExisting
                    ? $"Current: {cheap.CurrentPrice:N0} | Proposed: {controller.BelowVendorTarget:N0} | NPC: {controller.BelowVendorValue:N0} gil each"
                    : $"Proposed: {controller.BelowVendorTarget:N0} | NPC: {controller.BelowVendorValue:N0} gil each");
                ImGui.TextUnformatted($"The market sale nets about {BelowVendorPolicy.NetAfterTax(controller.BelowVendorTarget):N0} gil each after tax.");
                if (ImGui.Button("Approve this price")) { controller.ResolveBelowVendor(true);ImGui.CloseCurrentPopup(); }
                ImGui.SameLine();
                if (ImGui.Button("Skip")) { controller.ResolveBelowVendor(false); ImGui.CloseCurrentPopup(); }
                if (ImGui.Button("Vendor item instead")) { controller.VendorReviewedListing(); if (controller.BelowVendorItem is null) ImGui.CloseCurrentPopup(); }
                ImGui.TextWrapped(cheap.IsExisting
                    ? "Vendor withdraws this stack and sells it through the retainer, then refreshes remaining listing slots and continues the run. Don't vendor and item protections still apply."
                    : "Vendor sells this exact carried stack through the retainer, then continues the run after verifying the inventory change. Don't vendor and item protections still apply; partial or changed stacks are not sold.");
                ImGui.TextWrapped(controller.Status);
                ImGui.EndPopup();
            }
        }
        if (controller.HistoryReviewItem is { } historyItem)
        {
            if (historyPopupItem != historyItem)
            {
                historyPopupItem = historyItem;
                historyPrice = (int)(controller.HistoryReviewProposal is { SuggestedPrice: > 0 } proposed ? proposed.SuggestedPrice : controller.HistoryReviewProposal?.SaleHistoryMedian ?? historyItem.CurrentPrice);
            }
            ImGui.OpenPopup("Review sale-history price");
            if (ImGui.BeginPopupModal("Review sale-history price", ImGuiWindowFlags.AlwaysAutoResize))
            {
                ImGui.TextUnformatted($"{historyItem.Name} ({(historyItem.IsHq ? "HQ" : "NQ")}) x {historyItem.Quantity}");
                var lowProfit = controller.ProfitReviewReason;
                if (lowProfit is null) ImGui.TextUnformatted($"Recent matching-quality sales: {controller.HistoryReviewProposal?.MatchingSales ?? 0} (3 required for automatic pricing)");
                ImGui.TextWrapped(lowProfit ?? controller.HistoryReviewProposal?.Error ?? "Review this price.");
                ImGui.TextWrapped("Enter a price to approve for this stack, or skip it. No price is submitted without your choice.");
                if (lowProfit is not null)
                {
                    if (controller.HistoryReviewProposal is { } market) DrawLowestListing(historyItem, market, historyPrice);
                    DrawWeekAverage(historyItem);
                    var wanted = controller.PartProfitPrice(historyItem.ItemId, historyItem.Name);
                    if (wanted > 0 && ImGui.Button($"Fill in the minimum-profit price ({wanted:N0} gil)")) historyPrice = (int)wanted;
                }
                else if (controller.HistoryReviewProposal?.SaleHistoryMedian is { } median)
                    ImGui.TextUnformatted($"Recent history median: {median:N0} gil each (reference only)");
                else ImGui.TextUnformatted("No usable recent sales. Any current asking price is reference only.");
                ImGui.InputInt("Price per item (gil)", ref historyPrice);
                ImGui.BeginDisabled(historyPrice < Math.Max(1, config.MinimumPrice) || historyPrice > PriceCalculator.MaximumPrice);
                if (ImGui.Button("Use this price")) { controller.ResolveHistoryReview((uint)historyPrice); historyPopupItem = null; ImGui.CloseCurrentPopup(); }
                ImGui.EndDisabled();
                ImGui.SameLine();
                if (ImGui.Button("Skip item")) { controller.ResolveHistoryReview(null); historyPopupItem = null; ImGui.CloseCurrentPopup(); }
                ImGui.EndPopup();
            }
        }
        if (controller.PriceIncreaseItem is { } increasing)
        {
            ImGui.OpenPopup("Confirm listing price increase");
            if (ImGui.BeginPopupModal("Confirm listing price increase", ImGuiWindowFlags.AlwaysAutoResize))
            {
                ImGui.TextUnformatted($"{increasing.Name} ({(increasing.IsHq ? "HQ" : "NQ")})");
                ImGui.TextUnformatted($"{increasing.CurrentPrice:N0} to {controller.PriceIncreaseTarget:N0} gil each");
                ImGui.TextWrapped("Raise this existing listing's price? Remembered choices apply to future listing increases. Reset this choice in Settings.");
                void Choice(string label, bool allow, bool remember)
                {
                    if (ImGui.Button(label)) { controller.ResolvePriceIncrease(allow, remember); ImGui.CloseCurrentPopup(); }
                }
                Choice("Yes", true, false); ImGui.SameLine(); Choice("No", false, false);
                Choice("Yes, don't ask again", true, true); ImGui.SameLine(); Choice("No, don't ask again", false, true);
                ImGui.EndPopup();
            }
        }
        if (controller.MateriaWarningItem is { } melded)
        {
            ImGui.OpenPopup("Materia pricing warning");
            if (ImGui.BeginPopupModal("Materia pricing warning", ImGuiWindowFlags.AlwaysAutoResize))
            {
                ImGui.TextUnformatted($"{melded.Name} · {(melded.IsHq ? "HQ" : "NQ")} · {melded.MateriaCount} materia");
                ImGui.TextWrapped("Retainer Pricer does not match materia on listings, and sale history does not record melds. Proceeding may price this item against unmelded items of the same quality. Proceed with normal pricing, or skip this item?");
                if (controller.IsMateriaListingBatch)
                {
                    var dontAsk = controller.DontAskMateriaAgainThisRun;
                    if (ImGui.Checkbox("Don't ask again during this run (all retainers)", ref dontAsk)) controller.DontAskMateriaAgainThisRun = dontAsk;
                    if (ImGui.IsItemHovered()) ImGui.SetTooltip("Proceed without further materia warnings for this listing batch only. Resets when a new batch starts. Skip still skips only this item.");
                }
                if (ImGui.Button("Proceed")) { controller.ResolveMateriaWarning(true); ImGui.CloseCurrentPopup(); }
                ImGui.SameLine();
                if (ImGui.Button("Skip")) { controller.ResolveMateriaWarning(false); ImGui.CloseCurrentPopup(); }
                ImGui.EndPopup();
            }
        }
        if (PriceInsightLoaded && config.ShowItemTooltipPrices)
            ImGui.TextColored(new Vector4(1f, 0.8f, 0.25f, 1f), "Price Insight is also loaded: item-tooltip prices may overlap. See Settings.");
        var world = homeWorld();
        var priceScope = config.UseRegionPrices
            ? "your home-world region and Materia (Oceania)"
            : config.UseDataCenterPrices
            ? world?.DataCenterName is { Length: > 0 } dcName ? $"the {dcName} data center" : "your home-world data center"
            : "your home world";
        ImGui.TextWrapped($"Pricing scope: {priceScope}. Automatic World pricing uses live marketboard listings, with Universalis home-world sales history when no same-quality competitors exist. Other lookups use Universalis. HQ and NQ are compared separately; your own retainers are excluded.");
        if (retainerError() is { } nativeError) ImGui.TextWrapped(nativeError);
        var busy = UiBusy || vendor.IsRunning || ventures.IsRunning;
        ImGui.BeginDisabled(busy);
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.75f, 0.35f, 0.08f, 1));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.90f, 0.45f, 0.12f, 1));
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(0.60f, 0.25f, 0.05f, 1));
        if (controller.IsAutoUpdatingAllRetainers)
            ImGui.Button("Auto update...");
        else if (ImGui.Button("Auto update")) RequestListingStart(() => automation.Start(allowEmptyExceptions: true));
        ImGui.PopStyleColor(3);
        ImGui.SameLine();
        if (controller.IsListingItemsRunning && !controller.IsBatchSellingOnlyRunning)
        {
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.12f, 0.48f, 0.2f, 1));
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.16f, 0.58f, 0.25f, 1));
            ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(0.09f, 0.4f, 0.16f, 1));
            ImGui.Button("Listing items...");
            ImGui.PopStyleColor(3);
        }
        else if (ImGui.Button("Start listing items")) RequestListingStart(controller.StartListingItems);
        ImGui.SameLine();
        if (controller.IsUpdatingListings && !controller.IsAutoUpdatingAllRetainers)
        {
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.12f, 0.48f, 0.2f, 1));
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.16f, 0.58f, 0.25f, 1));
            ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(0.09f, 0.4f, 0.16f, 1));
            ImGui.Button("Updating listings...");
            ImGui.PopStyleColor(3);
        }
        else if (ImGui.Button("Update existing listings")) dispatch(controller.UpdateExistingListings);
        // Hidden with its tab; a run already under way keeps its indicator.
        if (config.ShowBatchSelling || controller.IsBatchSellingOnlyRunning)
        {
            ImGui.SameLine();
            if (controller.IsBatchSellingOnlyRunning)
            {
                ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.12f, 0.48f, 0.2f, 1));
                ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.16f, 0.58f, 0.25f, 1));
                ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(0.09f, 0.4f, 0.16f, 1));
                ImGui.Button("Batch selling only...");
                ImGui.PopStyleColor(3);
            }
            else if (ImGui.Button("Start batch selling only"))
            {
                if (config.Active(RuleList.Batch).Amounts.Count == 0) ImGui.OpenPopup(EmptyBatchListPopup);
                else RequestListingStart(controller.StartBatchSellingOnly);
            }
        }
        if (config.ShowVentures)
        {
            ImGui.SameLine();
            ImGui.BeginDisabled(!config.RunVentures);
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.84f, 0.70f, 0.12f, 1));
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.96f, 0.82f, 0.22f, 1));
            ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(0.70f, 0.57f, 0.08f, 1));
            ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(0.08f, 0.07f, 0.02f, 1));
            if (ImGui.Button(ventures.IsRunning ? "Venture cycle running...##topVentures" : "Start venture cycle##topVentures"))
                dispatch(ventures.Start);
            ImGui.PopStyleColor(4);
            ImGui.EndDisabled();
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                ImGui.SetTooltip(config.RunVentures ? "Start the configured venture cycle. Also available in Ventures." : "Enable Run ventures in the Ventures tab first.");
        }
        if (config.ShowDesynthesisList)
        {
            ImGui.SameLine();
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(.08f, .35f, .70f, 1));
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(.12f, .48f, .85f, 1));
            ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(.06f, .25f, .55f, 1));
            if (ImGui.Button("Run Desynthesis")) dispatch(desynthesis.Start);
            ImGui.PopStyleColor(3);
        }
        if (config.ShowRetainerSell)
        {
            ImGui.SameLine();
            if (ImGui.Button("Retainer sales")) dispatch(vendor.Start);
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Run retainer NPC sales using your configured threshold, whitelist and item protections. Open Sell items in your inventory first.");
        }
        ImGui.EndDisabled();
        // Outside the busy block above, so a run in progress can still be stopped from here.
        if (config.MultiCharacterEnabled && MultiCharacters is { } multi)
        {
            ImGui.SameLine();
            DrawMultiCharacterButton(multi, "##topMultiCharacter");
        }
        if (config.ShowSubmarines && Submarines is { } submarines)
        {
            ImGui.SameLine();
            ImGui.BeginDisabled(!submarines.IsRunning && (submarines.AutoRetainerLoaded || UiBusy || ventures.IsRunning || vendor.IsRunning));
            if (ImGui.Button(submarines.IsRunning ? "Stop submarines##top" : "Redeploy submarines##top"))
                dispatch(() => { if (submarines.IsRunning) submarines.Stop(); else submarines.Start(); });
            ImGui.EndDisabled();
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                ImGui.SetTooltip(submarines.AutoRetainerLoaded ? "AutoRetainer is busy or in multi mode. Pause it to redeploy submarines here." : submarines.Status);
        }
        if (desynthesis.IsRunning)
        {
            ImGui.SameLine();
            if (ImGui.Button("Stop Desynthesis")) dispatch(() => desynthesis.Stop());
        }
        ImGui.TextWrapped(desynthesis.Status);
        const string materiaPopup = "Retrieve materia before desynthesis?";
        if (desynthesis.WaitingForMateria) ImGui.OpenPopup(materiaPopup);
        if (ImGui.BeginPopupModal(materiaPopup, ImGuiWindowFlags.AlwaysAutoResize))
        {
            ImGui.TextUnformatted(desynthesis.MateriaItemName);
            ImGui.TextWrapped("This listed item has materia melded. Retrieve its materia automatically, then desynthesize it? Retrieval can fail and destroy materia depending on its grade. Free at least five carried inventory slots first.");
            if (ImGui.Button("Yes - retrieve materia")) { dispatch(() => desynthesis.AnswerMateria(true)); ImGui.CloseCurrentPopup(); }
            ImGui.SameLine();
            if (ImGui.Button("No - skip this item")) { dispatch(() => desynthesis.AnswerMateria(false)); ImGui.CloseCurrentPopup(); }
            ImGui.SameLine();
            if (ImGui.Button("Stop desynthesis")) { dispatch(() => desynthesis.Stop()); ImGui.CloseCurrentPopup(); }
            if (!desynthesis.WaitingForMateria) ImGui.CloseCurrentPopup();
            ImGui.EndPopup();
        }
        const string buffReviewPopup = "Desynthesis buff unavailable";
        if (desynthesis.WaitingForBuff) ImGui.OpenPopup(buffReviewPopup);
        if (ImGui.BeginPopupModal(buffReviewPopup, ImGuiWindowFlags.AlwaysAutoResize))
        {
            ImGui.TextWrapped(desynthesis.BuffReviewReason);
            if (desynthesis.CanReplaceBuff)
            {
                if (ImGui.Button("Replace food")) { desynthesis.ReplaceBuff(); ImGui.CloseCurrentPopup(); }
                ImGui.SameLine();
            }
            if (ImGui.Button($"Continue without {desynthesis.BuffName}")) { desynthesis.ContinueWithoutBuff(); ImGui.CloseCurrentPopup(); }
            ImGui.SameLine();
            if (ImGui.Button("Stop")) { desynthesis.Stop(); ImGui.CloseCurrentPopup(); }
            if (!desynthesis.WaitingForBuff) ImGui.CloseCurrentPopup();
            ImGui.EndPopup();
        }
        if (ImGui.BeginPopupModal(EmptyBatchListPopup, ImGuiWindowFlags.AlwaysAutoResize))
        {
            ImGui.TextUnformatted(EmptyBatchListPopup);
            if (ImGui.Button("OK")) ImGui.CloseCurrentPopup();
            ImGui.EndPopup();
        }
        if (ImGui.BeginPopupModal(EmptyExceptionsWarningPopup, ImGuiWindowFlags.AlwaysAutoResize))
        {
            ImGui.TextWrapped("Your Exceptions list is empty. Listing can process every otherwise eligible item in your carried inventory. Protected, bound, and unsupported items are still skipped.");
            ImGui.Spacing();
            if (ImGui.Button("Proceed", new Vector2(95, 0))) FinishEmptyExceptionsListingStart(rememberChoice: false);
            ImGui.SameLine();
            if (ImGui.Button("Stop", new Vector2(80, 0))) CancelEmptyExceptionsListingStart();
            ImGui.SameLine();
            if (ImGui.Button("Proceed and don't show again", new Vector2(220, 0)))
                FinishEmptyExceptionsListingStart(rememberChoice: true);
            ImGui.EndPopup();
        }
        if (busy)
        {
            ImGui.SameLine();
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.68f, 0.12f, 0.12f, 1));
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.82f, 0.18f, 0.18f, 1));
            ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(0.55f, 0.08f, 0.08f, 1));
            if (ImGui.Button("Stop")) dispatch(() =>
            {
                if (desynthesis.IsRunning) desynthesis.Stop();
                else if (automation.IsRunning) automation.Cancel();
                else if (vendor.IsRunning) vendor.Cancel();
                else if (ventures.IsRunning) ventures.Cancel();
                else controller.Cancel();
            });
            ImGui.PopStyleColor(3);
        }
        ImGui.TextDisabled("Auto update: collect rewards, reassign ventures, list new items, then update existing listings. Optional automatic runs are in Automation.");
        if (UiBusy)
            ImGui.TextDisabled("The active listing task is highlighted. Stop cancels it; changes already submitted remain applied.");
        if (controller.StartListingAvailabilityError is { } pricingError) ImGui.TextWrapped(pricingError);
        ImGui.BeginDisabled(UiBusy || ventures.IsRunning || sniper.IsRunning || vendor.IsRunning);
        var automatic = config.AutoPriceNewListings;
        if (ImGui.Checkbox("Automatically price and confirm new listings", ref automatic)) { config.AutoPriceNewListings = automatic; save(); }
        ImGui.TextDisabled("This checkbox auto-prices only the currently opened sale item. Use Start listing items to process all eligible inventory and continue through the list automatically.");
        ImGui.TextWrapped(config.UseMaximumPriceAge
            ? $"Check price again uses Universalis. Upload data older than {config.MaximumAgeMinutes} minutes is skipped. Automatic pricing uses current listings first; new listings can fall back to 45-day sales."
            : "Check price again uses Universalis. Upload age is not filtered; automatic pricing uses current listings first; new listings can fall back to 45-day sales.");
        ImGui.EndDisabled();
        ImGui.Separator();

        var multiRunning = MultiCharacters?.IsRunning == true;
        var subsRunning = Submarines?.IsRunning == true;
        var gcRunning = GrandCompanyRunning?.Invoke() == true;
        var operation = multiRunning ? "Multi-character" : subsRunning ? "Submarines" : desynthesis.IsRunning ? "Desynthesis" : automation.IsRunning ? "Automation" : ventures.IsRunning ? "Ventures" : vendor.IsRunning ? "Retainer sales" : gcRunning ? "Grand Company" : "Pricing";
        var status = multiRunning ? MultiCharacters!.Status : subsRunning ? Submarines!.Status : desynthesis.IsRunning ? desynthesis.Status : automation.IsRunning ? automation.Status : ventures.IsRunning ? ventures.Status : vendor.IsRunning ? vendor.Status : gcRunning ? GrandCompanyStatus?.Invoke() ?? "" : controller.Status;
        var anyRunning = multiRunning || subsRunning || desynthesis.IsRunning || automation.IsRunning || ventures.IsRunning || vendor.IsRunning || controller.Busy || gcRunning;
        currentOperationLabel = anyRunning ? operation : "Idle";
        currentOperationStatus = status;
        // When another operation ends, keep its result on screen instead of the older pricing status coming back.
        if (operation != "Pricing") { heldOperation = operation; heldStatus = status; heldPricingStatus = controller.Status; }
        else if (heldStatus is not null)
        {
            if (controller.Status != heldPricingStatus) heldStatus = null;
            else { operation = heldOperation ?? operation; status = operation == "Automation" ? automation.Status : heldStatus; }
        }
        var completed = StatusHistory.IsComplete(status);
        var failed = StatusHistory.IsFailure(status);
        var awaiting = controller.MateriaWarningItem is not null || status.Contains("Review", StringComparison.OrdinalIgnoreCase) || status.Contains("choose", StringComparison.OrdinalIgnoreCase);
        var statusColor = completed ? new Vector4(0.4f, 0.9f, 0.55f, 1f) : failed ? new Vector4(1f, 0.4f, 0.35f, 1f) : awaiting ? new Vector4(1f, 0.82f, 0.25f, 1f) : new Vector4(0.45f, 0.85f, 1f, 1f);
        ImGui.PushStyleColor(ImGuiCol.ChildBg, new Vector4(0.08f, 0.10f, 0.13f, 0.94f));
        var statusWidth = Math.Max(100, ImGui.GetContentRegionAvail().X - 24);
        var statusHeight = ImGui.GetFrameHeightWithSpacing() + ImGui.CalcTextSize(status, false, statusWidth).Y + 24;
        if (UiBusy) statusHeight += ImGui.CalcTextSize(controller.Progress, false, statusWidth).Y;
        if (anyRunning) statusHeight += ImGui.GetFrameHeightWithSpacing();
        if (ImGui.BeginChild("Operation status##RetainerPricer", new Vector2(0, statusHeight), true))
        {
            ImGui.TextColored(statusColor, $"STATUS · {operation}{(completed ? " · COMPLETE" : failed ? " · ATTENTION" : awaiting ? " · ACTION REQUIRED" : "")}");
            ImGui.SameLine();
            if (ImGui.SmallButton("Copy status"))
                ImGui.SetClipboardText($"Retainer Pricer {typeof(MainWindow).Assembly.GetName().Version}\n{operation}: {status}\n{controller.Progress}");
            if (OpenRemoteBoard != null)
            {
                ImGui.SameLine();
                ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(.15f, .50f, .22f, 1));
                ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(.20f, .62f, .28f, 1));
                ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(.12f, .42f, .18f, 1));
                if (ImGui.SmallButton("Remote marketboard")) OpenRemoteBoard();
                ImGui.PopStyleColor(3);
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("Opens the in-game market board from anywhere (same as /market or /rpm). After a purchase the results reopen with fresh listings.");
            }
            if (anyRunning)
            {
                ImGui.SameLine();
                ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(.60f, .15f, .15f, 1));
                if (ImGui.SmallButton("Stop##sharedStop")) StopAllOperations();
                ImGui.PopStyleColor();
                if (ImGui.IsItemHovered()) ImGui.SetTooltip("Stops whatever is running: multi-character run, submarines, automation, ventures, retainer sell, desynthesis, listing or batch selling. Already submitted changes stay applied.");
            }
            ImGui.PushStyleColor(ImGuiCol.Text, statusColor);
            ImGui.TextWrapped(status);
            ImGui.PopStyleColor();
            var progressText = UiBusy && !string.IsNullOrEmpty(controller.Progress) ? controller.Progress : null;
            if (progressText is not null) ImGui.TextWrapped(progressText);
            if (anyRunning && ProgressFraction(progressText ?? status) is { } fraction)
                ImGui.ProgressBar(fraction.value, new Vector2(-1, 0), fraction.label);
        }
        ImGui.EndChild();
        ImGui.PopStyleColor();
        DrawRecentResults();
        DrawRunSummary();
        DrawMarketboardPrompt();
        DrawPriceReviewPanel();
        if (!config.SetupWizardDone)
        {
            DrawSetupWizard();
            return;
        }
        if (ImGui.BeginTabBar("##pricingTabs"))
        {
            if (BeginGroupTab("Market", openPriceLookupTab, nameof(DrawManualLookup), nameof(DrawListingsDashboard), nameof(DrawSales), nameof(DrawExisting), nameof(DrawUniversalisLookup)))
            {
                if (ImGui.BeginTabBar("##marketTabs"))
                {
                    if (ImGui.BeginTabItem("Price lookup", RestoreFlag(nameof(DrawManualLookup), openPriceLookupTab))) { openPriceLookupTab = false; DrawTabContents(nameof(DrawManualLookup), DrawManualLookup); ImGui.EndTabItem(); }
                    if (config.ShowUndercuts && ImGui.BeginTabItem("Listings dashboard", RestoreFlag(nameof(DrawListingsDashboard)))) { DrawTabContents(nameof(DrawListingsDashboard), DrawListingsDashboard); ImGui.EndTabItem(); }
                    if (ImGui.BeginTabItem("Existing listings", RestoreFlag(nameof(DrawExisting)))) { DrawTabContents(nameof(DrawExisting), DrawExisting); ImGui.EndTabItem(); }
                    if (config.ShowSales && ImGui.BeginTabItem("Sales", RestoreFlag(nameof(DrawSales)))) { DrawTabContents(nameof(DrawSales), DrawSales); ImGui.EndTabItem(); }
                    if (ImGui.BeginTabItem("Universalis lookup", RestoreFlag(nameof(DrawUniversalisLookup)))) { DrawTabContents(nameof(DrawUniversalisLookup), DrawUniversalisLookup); ImGui.EndTabItem(); }
                    ImGui.EndTabBar();
                }
                ImGui.EndTabItem();
            }
            if (config.ShowSniper && BeginColoredTab("Sniper", new Vector4(.46f,.26f,.68f,1), RestoreFlag(nameof(DrawSniper)))) { DrawTabContents(nameof(DrawSniper), DrawSniper); ImGui.EndTabItem(); }
            if (config.ShowSniper && BeginColoredTab("Sniper results", new Vector4(.46f,.26f,.68f,1), RestoreFlag(nameof(DrawSniperResults), openSniperResultsTab)))
            { openSniperResultsTab = false; DrawTabContents(nameof(DrawSniperResults), DrawSniperResults); ImGui.EndTabItem(); }
            if (config.ShowSniper && BeginColoredTab("Buy list", new Vector4(.46f,.26f,.68f,1), RestoreFlag(nameof(DrawBuyList), openBuyListTab))) { openBuyListTab = false; DrawTabContents(nameof(DrawBuyList), DrawBuyList); ImGui.EndTabItem(); }
            if (ImGui.BeginTabItem("Exceptions", RestoreFlag(nameof(DrawExceptions)))) { DrawTabContents(nameof(DrawExceptions), DrawExceptions); ImGui.EndTabItem(); }
            if ((config.StrifeMatchPricing || config.ShowDontMarket || config.ShowDontReprice || config.ShowRetainerSell) &&
                BeginGroupTab("Lists", nameof(DrawStrife), nameof(DrawDontMarket), nameof(DrawNoReprice), nameof(DrawAutoVendor)))
            {
                if (ImGui.BeginTabBar("##listsTabs"))
                {
                    if (config.ShowDontMarket && ImGui.BeginTabItem("Don't market", RestoreFlag(nameof(DrawDontMarket)))) { DrawTabContents(nameof(DrawDontMarket), DrawDontMarket); ImGui.EndTabItem(); }
                    if (config.ShowDontReprice && ImGui.BeginTabItem("Don't reprice", RestoreFlag(nameof(DrawNoReprice)))) { DrawTabContents(nameof(DrawNoReprice), DrawNoReprice); ImGui.EndTabItem(); }
                    if (config.ShowRetainerSell && ImGui.BeginTabItem("Retainer sell", RestoreFlag(nameof(DrawAutoVendor)))) { DrawTabContents(nameof(DrawAutoVendor), DrawAutoVendor); ImGui.EndTabItem(); }
                    if (config.StrifeMatchPricing)
                    {
                        ImGui.PushStyleColor(ImGuiCol.Text, StrifeCyan);
                        var strifeTab = ImGui.BeginTabItem("Strife", RestoreFlag(nameof(DrawStrife)));
                        ImGui.PopStyleColor();
                        if (strifeTab) { DrawTabContents(nameof(DrawStrife), DrawStrife); ImGui.EndTabItem(); }
                    }
                    ImGui.EndTabBar();
                }
                ImGui.EndTabItem();
            }
            if (config.ShowBatchSelling && ImGui.BeginTabItem("Batch selling", RestoreFlag(nameof(DrawBatchSelling)))) { DrawTabContents(nameof(DrawBatchSelling), DrawBatchSelling); ImGui.EndTabItem(); }
            if (config.ShowDesynthesisList && BeginColoredTab("Desynthesis", new Vector4(.08f, .35f, .70f, 1), RestoreFlag(nameof(DrawDesynthesis), openDesynthesisTab))) { openDesynthesisTab = false; DrawTabContents(nameof(DrawDesynthesis), DrawDesynthesis); ImGui.EndTabItem(); }
            if (config.ShowAutomationList && BeginColoredTab("Automation", new Vector4(.65f, .12f, .12f, 1), RestoreFlag(nameof(DrawAutomation)))) { DrawTabContents(nameof(DrawAutomation), DrawAutomation); ImGui.EndTabItem(); }
            var delivery = config.ShowExpertDelivery ? ExpertDelivery : null;
            if ((delivery is not null || config.ShowSubmarines || config.ShowVentures) &&
                BeginGroupTab("Ventures & Subs", nameof(DrawVentures), "ExpertDelivery", nameof(DrawSubmarines)))
            {
                if (ImGui.BeginTabBar("##voyageTabs"))
                {
                    if (config.ShowVentures && BeginColoredTab("Ventures", new Vector4(.72f, .57f, .06f, 1), RestoreFlag(nameof(DrawVentures)))) { DrawTabContents(nameof(DrawVentures), DrawVentures); ImGui.EndTabItem(); }
                    if (config.ShowSubmarines && ImGui.BeginTabItem("Submarines", RestoreFlag(nameof(DrawSubmarines)))) { DrawTabContents(nameof(DrawSubmarines), DrawSubmarines); ImGui.EndTabItem(); }
                    if (delivery is not null && ImGui.BeginTabItem("Grand Company", RestoreFlag("ExpertDelivery"))) { DrawTabContents("ExpertDelivery", () => delivery.Draw(UiBusy)); ImGui.EndTabItem(); }
                    ImGui.EndTabBar();
                }
                ImGui.EndTabItem();
            }
            if (BeginGroupTab("Settings", nameof(DrawSettings), nameof(DrawProfiles), nameof(DrawStatusHistory), nameof(DrawHelp), "Setup"))
            {
                if (ImGui.BeginTabBar("##settingsTabs"))
                {
                    if (ImGui.BeginTabItem("Settings", RestoreFlag(nameof(DrawSettings)))) { DrawTabContents(nameof(DrawSettings), DrawSettings); ImGui.EndTabItem(); }
                    if (ImGui.BeginTabItem("Profiles", RestoreFlag(nameof(DrawProfiles)))) { DrawTabContents(nameof(DrawProfiles), DrawProfiles); ImGui.EndTabItem(); }
                    if (config.ShowDebugStatus && ImGui.BeginTabItem("Status", RestoreFlag(nameof(DrawStatusHistory)))) { DrawTabContents(nameof(DrawStatusHistory), DrawStatusHistory); ImGui.EndTabItem(); }
                    if (ImGui.BeginTabItem("Help", RestoreFlag(nameof(DrawHelp)))) { DrawTabContents(nameof(DrawHelp), DrawHelp); ImGui.EndTabItem(); }
                    if (ImGui.BeginTabItem("Setup", RestoreFlag("Setup"))) { DrawTabContents("Setup", DrawSetupWizard); ImGui.EndTabItem(); }
                    ImGui.EndTabBar();
                }
                ImGui.EndTabItem();
            }
            ImGui.EndTabBar();
            if (restoreLastTabFrames > 0) restoreLastTabFrames--;
        }

    }

    private int restoreLastTabFrames = 4;
    private bool restoreLastTab => restoreLastTabFrames > 0;

    private ImGuiTabItemFlags RestoreFlag(string id, bool forced = false)
    {
        if (forced) { restoreLastTabFrames = 0; return ImGuiTabItemFlags.SetSelected; }
        return restoreLastTab && id == config.LastOpenTab ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None;
    }

    private static readonly System.Text.RegularExpressions.Regex ProgressPattern = new(@"(\d[\d,.]*) of (\d[\d,.]*)", System.Text.RegularExpressions.RegexOptions.Compiled);

    // Reads the first "X of Y" in a status or progress line; null when the text has no count.
    private static (float value, string label)? ProgressFraction(string text)
    {
        var match = ProgressPattern.Match(text);
        if (!match.Success) return null;
        static int Parse(string s) => int.TryParse(s.Replace(",", "").Replace(".", ""), out var n) ? n : 0;
        var done = Parse(match.Groups[1].Value);
        var total = Parse(match.Groups[2].Value);
        if (total <= 0) return null;
        return (Math.Clamp(done / (float)total, 0f, 1f), $"{done:N0} of {total:N0}");
    }

    private void StopAllOperations()
    {
        const string reason = "Stopped from the status bar. Already submitted changes stay applied.";
        if (MultiCharacters?.IsRunning == true) MultiCharacters.Stop(reason);
        if (Submarines?.IsRunning == true) Submarines.Stop(reason);
        if (automation.IsRunning) automation.Cancel(reason);
        if (ventures.IsRunning) ventures.Cancel(reason);
        if (vendor.IsRunning) vendor.Cancel(reason);
        if (desynthesis.IsRunning) desynthesis.Stop(reason);
        if (controller.Busy) controller.Cancel(reason);
        if (GrandCompanyRunning?.Invoke() == true) StopGrandCompany?.Invoke();
    }

    internal Func<bool>? GrandCompanyRunning { get; set; }
    internal Func<string>? GrandCompanyStatus { get; set; }
    internal Action? StopGrandCompany { get; set; }

    private string currentOperationLabel = "Idle";
    private string currentOperationStatus = "";
    private int setupStep;

    private void DrawSetupWizard()
    {
        const int lastStep = 8;
        var firstRun = !config.SetupWizardDone;
        ImGui.TextUnformatted(firstRun ? "Welcome to Retainer Pricer" : "Setup");
        ImGui.TextDisabled($"Step {setupStep + 1} of {lastStep + 1}. Everything here can be changed later in Settings.");
        if (firstRun) ImGui.TextWrapped("Already set up? Your current settings are shown, and Skip setup leaves them as they are.");
        ImGui.Separator();
        ImGui.BeginDisabled(UiBusy);
        switch (setupStep)
        {
            case 0:
                ImGui.TextUnformatted("Which market should prices come from?");
                var scope = config.UseRegionPrices ? 2 : config.UseDataCenterPrices ? 1 : 0;
                if (ImGui.RadioButton("World##setupScope", scope == 0)) { config.UseDataCenterPrices = false; config.UseRegionPrices = false; save(); }
                ImGui.SameLine();
                if (ImGui.RadioButton("Data Center##setupScope", scope == 1)) { config.UseDataCenterPrices = true; config.UseRegionPrices = false; save(); }
                ImGui.SameLine();
                if (ImGui.RadioButton("Region##setupScope", scope == 2)) { config.UseDataCenterPrices = false; config.UseRegionPrices = true; save(); }
                ImGui.TextWrapped("World uses listings on your home world, where your retainers sell. Data Center and Region also count cheaper listings on other worlds.");
                break;
            case 1:
                ImGui.TextUnformatted("How should your listings be priced?");
                var strategy = (int)config.PriceStrategy;
                ImGui.SetNextItemWidth(260);
                if (ImGui.Combo("Pricing rule##setup", ref strategy, "Match lowest listing\0Undercut by 1 gil\0Custom gil amount\0Percentage\0"))
                { config.PriceStrategy = (PriceStrategy)strategy; save(); }
                if (config.PriceStrategy == PriceStrategy.UndercutByAmount)
                {
                    var amount = config.UndercutGilAmount;
                    ImGui.SetNextItemWidth(160);
                    if (ImGui.InputInt("Undercut amount (gil)##setup", ref amount)) { config.UndercutGilAmount = amount; config.Normalize(); save(); }
                }
                else if (config.PriceStrategy == PriceStrategy.UndercutByPercentage)
                {
                    var percentage = config.UndercutPercentage;
                    ImGui.SetNextItemWidth(160);
                    if (ImGui.InputDouble("Undercut percentage (%)##setup", ref percentage, 0.1, 1, "%.2f")) { config.UndercutPercentage = percentage; config.Normalize(); save(); }
                }
                ImGui.TextDisabled($"Current rule: {PricingRuleName}.");
                break;
            case 2:
                ImGui.TextUnformatted("What is the lowest price you will list an item for?");
                var minimum = config.MinimumPrice;
                ImGui.SetNextItemWidth(160);
                if (ImGui.InputInt("Minimum price per item (gil)##setup", ref minimum)) { config.MinimumPrice = minimum; config.Normalize(); save(); }
                ImGui.TextWrapped("Items whose price would fall below this are not listed.");
                ImGui.Separator();
                ImGui.TextUnformatted("Keeping items you never want to sell");
                ImGui.TextWrapped("Add them to Exceptions, in either of two ways:");
                ImGui.BulletText("Right-click the item in your inventory and choose Add to exceptions.");
                ImGui.BulletText("Open the Exceptions tab, click Grab carried inventory (or search the item list) and add it.");
                ImGui.TextWrapped("Items in a saved gear set are already protected.");
                break;
            case 3:
                ImGui.TextUnformatted("Which tabs and features do you want to see?");
                ImGui.TextWrapped("Unticked ones stay hidden and keep their saved settings. Change this later in Settings, under Visible tabs.");
                ImGui.Spacing();
                void Option(string label, string explanation, bool value, Action<bool> update)
                {
                    if (ImGui.Checkbox($"{label}##setup", ref value)) { update(value); save(); }
                    ImGui.Indent();
                    ImGui.PushStyleColor(ImGuiCol.Text, ImGui.GetStyle().Colors[(int)ImGuiCol.TextDisabled]);
                    ImGui.TextWrapped(explanation);
                    ImGui.PopStyleColor();
                    ImGui.Unindent();
                }
                Option("Sales", "What your retainers sold and the gil you received.", config.ShowSales, v => config.ShowSales = v);
                Option("Undercuts (Listings dashboard)", "Shows which of your listings someone else is now cheaper than.", config.ShowUndercuts, v => config.ShowUndercuts = v);
                Option("Ventures", "Collect and reassign retainer ventures.", config.ShowVentures, v => config.ShowVentures = v);
                Option("Automation list", "Pick the steps Auto update runs: ventures, listing, repricing and more.", config.ShowAutomationList, v => config.ShowAutomationList = v);
                Option("Don't market", "Items that are never listed on the market.", config.ShowDontMarket, v => config.ShowDontMarket = v);
                Option("Don't reprice", "Items whose listed price is never changed.", config.ShowDontReprice, v => config.ShowDontReprice = v);
                Option("Batch selling", "List chosen items in smaller stacks, with a limit per item.", config.ShowBatchSelling, v => config.ShowBatchSelling = v);
                Option("Retainer sell", "Have a retainer sell cheap items to the vendor. Sales cannot be undone.", config.ShowRetainerSell, v => config.ShowRetainerSell = v);
                Option("Grand Company seal turn-ins", "A tab for reviewing Expert Delivery items one by one.", config.ShowExpertDelivery, v => config.ShowExpertDelivery = v);
                Option("Hand-in checkbox on the Expert Delivery window", "Hands in all eligible gear when you tick it. Deliveries cannot be undone.", config.ShowExpertDeliveryCheckbox, v => config.ShowExpertDeliveryCheckbox = v);
                Option("Submarines", "Collect and redeploy your company's submersibles.", config.ShowSubmarines, v => config.ShowSubmarines = v);
                if (config.ShowSubmarines) Option("Borrow submarine supplies from the Company Chest", "Takes missing ceruleum tanks and repair materials from the workshop chest. Off: a redeploy stops when you run short.", config.BorrowWorkshopSupplies, v => config.BorrowWorkshopSupplies = v);
                Option("Desynthesis", "Desynthesize a list of items you choose.", config.ShowDesynthesisList, v => config.ShowDesynthesisList = v);
                Option("Sniper", "Watch the market for unusually cheap listings. Buying stays manual.", config.ShowSniper, v =>
                {
                    config.ShowSniper = v;
                    if (!v) openSniperResultsTab = openBuyListTab = false;
                });
                Option("Debug status", "A log of what the plugin did, useful when reporting a problem.", config.ShowDebugStatus, v => config.ShowDebugStatus = v);
                break;
            case 4:
                ImGui.TextUnformatted("Shortcut buttons and reminders");
                ImGui.TextWrapped("These put buttons on the game's own windows, so you do not need to open the plugin.");
                ImGui.Spacing();
                Option("Update existing listings", "On the retainer menu and the Markets window: reprices what you have listed.", config.ShowRetainerUpdateButton, v => config.ShowRetainerUpdateButton = v);
                Option("Start venture cycle", "On the retainer menu: collects and reassigns ventures.", config.ShowRetainerVentureButton, v => config.ShowRetainerVentureButton = v);
                Option("Start listing items", "On the Markets window: lists the eligible items in your inventory.", config.ShowRetainerListingButton, v => config.ShowRetainerListingButton = v);
                Option("Retainer vendor items", "On the Markets window: has the retainer sell cheap items to the vendor. Sales cannot be undone.", config.ShowRetainerVendorButton, v => config.ShowRetainerVendorButton = v);
                if (config.ShowDesynthesisList)
                    Option("Desynth now", "On your Inventory window: desynthesizes the items on your desynthesis list. This cannot be undone.", config.ShowInventoryDesynthesisButton, v => config.ShowInventoryDesynthesisButton = v);
                if (config.ShowDesynthesisList)
                    Option("Ask after a duty", "Shows the gear you just got and asks which pieces to desynthesize. Nothing happens unless you click.", config.AskDesynthesisAfterDuty, v => config.AskDesynthesisAfterDuty = v);
                Option("Remind me about unsold listings", "Asks what to do with listings that have not sold for a while.", config.StaleListingAlerts, v => config.StaleListingAlerts = v);
                if (config.StaleListingAlerts)
                {
                    var unsoldDays = config.StaleListingDays;
                    ImGui.SetNextItemWidth(100);
                    if (ImGui.InputInt("Days unsold before reminding##setup", ref unsoldDays)) { config.StaleListingDays = Math.Clamp(unsoldDays, 1, 60); save(); }
                }
                break;
            case 5:
                ImGui.TextUnformatted("Crystals");
                ImGui.TextWrapped("Start listing items can also sell shards, crystals and clusters. This is on by default: untick it if you want to keep all your crystals. Only the amount above what you keep is listed.");
                ImGui.Spacing();
                DrawCrystalListingSettings();
                break;
            case 6:
                ImGui.TextUnformatted("Tooltips and item markers");
                ImGui.TextWrapped("Extra information shown in the game's own windows.");
                ImGui.Spacing();
                Option("Home prices in item tooltips", "Hover an item to see what it sells for on your world.", config.ShowItemTooltipPrices, v => config.ShowItemTooltipPrices = v);
                Option("ROI on marketboard search results", "Shows the likely profit beside items you search on the marketboard.", config.ShowMarketboardRoi, v => config.ShowMarketboardRoi = v);
                Option("Gear sets in item tooltips", "Shows which saved gear sets use an item.", config.ShowGearsetTooltip, v => config.ShowGearsetTooltip = v);
                Option("Mark gear-set items red in the armoury chest", "So you do not sell or desynthesize them by hand.", config.MarkArmouryGearsetItems, v => config.MarkArmouryGearsetItems = v);
                Option("Mark marketable items green in the armoury chest", "Unbound gear you can still sell on the market.", config.MarkMarketableArmouryItems, v => config.MarkMarketableArmouryItems = v);
                if (config.ShowDesynthesisList)
                    Option("Blue fill on desynthesis-list items", "Marks the items the desynthesis run will use.", config.MarkDesynthesisItems, v => config.MarkDesynthesisItems = v);
                break;
            case 7:
                ImGui.TextUnformatted("Notifications and behaviour");
                ImGui.Spacing();
                Option("Tell me when ventures are ready", "A notification outside duties.", config.NotifyCompletedVentures, v => config.NotifyCompletedVentures = v);
                if (config.ShowSubmarines)
                    Option("Tell me when submarines are back", "A notification outside duties.", config.NotifySubmarinesReady, v => config.NotifySubmarinesReady = v);
                Option("Open with the retainer selling list", "The plugin window opens when you open a selling list.", config.OpenWithRetainer, v => config.OpenWithRetainer = v);
                Option("Inventory right-click menu", "Adds items to Exceptions and the other lists from your inventory.", config.ShowInventoryContextMenu, v => config.ShowInventoryContextMenu = v);
                Option("Server info bar shortcut", "An RP button in the bar at the top of the screen.", config.ShowServerInfoBarButton, v => { config.ShowServerInfoBarButton = v; setServerInfoBarShown(v); });
                Option("Hold Shift to stop automation", "Recommended: the quickest way to stop a run.", config.ShiftStopsAutomation, v => config.ShiftStopsAutomation = v);
                break;
            default:
                ImGui.TextUnformatted("How to start");
                ImGui.TextWrapped("1. Open a summoning bell and pick a retainer.");
                ImGui.TextWrapped("2. Open its selling list.");
                ImGui.TextWrapped("3. Click Start listing items.");
                ImGui.TextWrapped("It lists every eligible item in your inventory, so add anything you want to keep to the Exceptions tab first.");
                break;
        }
        ImGui.EndDisabled();
        ImGui.Separator();
        ImGui.BeginDisabled(setupStep == 0);
        if (ImGui.Button("Back##setup")) setupStep--;
        ImGui.EndDisabled();
        ImGui.SameLine();
        if (setupStep < lastStep)
        {
            if (ImGui.Button("Next##setup")) setupStep++;
        }
        else if (ImGui.Button(firstRun ? "Finish##setup" : "Done##setup"))
        {
            config.SetupWizardDone = true;
            setupStep = 0;
            save();
        }
        if (firstRun)
        {
            ImGui.SameLine();
            if (ImGui.Button("Skip setup##setup")) { config.SetupWizardDone = true; setupStep = 0; save(); }
        }
    }

    private bool BeginGroupTab(string label, params string[] ids) => BeginGroupTab(label, false, ids);

    private bool BeginGroupTab(string label, bool forced, params string[] ids) =>
        ImGui.BeginTabItem(label, forced || (restoreLastTab && ids.Contains(config.LastOpenTab)) ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None);

    private void DrawTabContents(string id, Action draw)
    {
        if (!restoreLastTab && config.LastOpenTab != id)
        {
            config.LastOpenTab = id;
            save();
        }
        var flags = id is nameof(DrawSettings) or nameof(DrawHelp)
            ? ImGuiWindowFlags.AlwaysVerticalScrollbar
            : ImGuiWindowFlags.None;
        var height = ImGui.GetContentRegionAvail().Y;
        ImGui.PushStyleVar(ImGuiStyleVar.ScrollbarSize, Math.Max(14f, ImGui.GetStyle().ScrollbarSize));
        var visible = ImGui.BeginChild(id, new Vector2(0, Math.Max(1f, height)), false, flags);
        ImGui.PopStyleVar();
        if (visible)
            draw();
        ImGui.EndChild();
    }

    private string VersionLabel()
    {
        var version = typeof(MainWindow).Assembly.GetName().Version;
        var label = version is null ? "Version unavailable" : $"v{version.Major}.{version.Minor}.{Math.Max(version.Build, 0)}.{Math.Max(version.Revision, 0)}";
        return isTesting ? label + " (testing)" : label;
    }

    private void DrawMarketboardPrompt()
    {
        if (controller.MarketboardPromptPending) ImGui.OpenPopup(MarketboardRequiredPopup);
        ImGui.SetNextWindowSize(new Vector2(480 * ImGui.GetIO().FontGlobalScale, 0), ImGuiCond.Always);
        if (!ImGui.BeginPopupModal(MarketboardRequiredPopup, ImGuiWindowFlags.AlwaysAutoResize)) return;
        ImGui.TextWrapped("Open a marketboard in game. Retainer Pricer will automatically search the queued items and open each item's listings as soon as it detects the marketboard.");
        ImGui.Spacing();
        if (ImGui.Button("Okay"))
        {
            ImGui.CloseCurrentPopup();
            dispatch(controller.DismissMarketboardPrompt);
        }
        ImGui.EndPopup();
    }

    private void DrawUniversalisLookup()
    {
        ImGui.TextWrapped("Refresh the saved listings for each retainer. New, changed, and removed listing entries queue their item IDs. When you start the lookup, open a marketboard if needed; the plugin will search each queued item and open its listings in turn.");
        ImGui.TextDisabled("This reads your own retainer listings and requests marketboard results. Universalis contribution still depends on XIVLauncher marketboard data reporting being enabled.");
        ImGui.Spacing();

        ImGui.BeginDisabled(UiBusy || ventures.IsRunning || sniper.IsRunning || vendor.IsRunning);
        if (ImGui.Button("Refresh all retainer listings")) dispatch(controller.SnapshotAllRetainerListings);
        ImGui.SameLine();
        if (ImGui.Button("Look up listed items on Marketboard")) dispatch(controller.SearchPendingUniversalisItems);
        ImGui.EndDisabled();

        ImGui.TextWrapped($"Queued item IDs: {controller.UniversalisPendingCount}. Searches are deduplicated by item ID, so the same item listed by multiple retainers is searched once.");
        if (controller.IsSearchingUniversalisItems)
            ImGui.TextUnformatted($"Search progress: {controller.MarketboardLookupCompleted} of {controller.MarketboardLookupTotal} complete" +
                (controller.MarketboardLookupCurrentItemId == 0 ? "" : $" · item #{controller.MarketboardLookupCurrentItemId}"));
        else if (controller.MarketboardPromptPending)
            ImGui.TextDisabled("Waiting for you to open a marketboard. The queued searches will start automatically.");

        if (controller.UniversalisPendingItemIds.Count > 0 &&
            ImGui.BeginTable("##universalisQueue", 3, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY,
                new Vector2(0, 150)))
        {
            ImGui.TableSetupColumn("Queued item");
            ImGui.TableSetupColumn("Item ID", ImGuiTableColumnFlags.WidthFixed, 100);
            ImGui.TableSetupColumn("Last searched", ImGuiTableColumnFlags.WidthFixed, 180);
            ImGui.TableHeadersRow();
            foreach (var itemId in controller.UniversalisPendingItemIds)
            {
                var itemName = itemChoices.FirstOrDefault(item => item.ItemId == itemId)?.Name ?? "Unknown item";
                ImGui.TableNextRow();
                ImGui.TableNextColumn(); ImGui.TextUnformatted(itemName);
                ImGui.TableNextColumn(); ImGui.TextUnformatted($"#{itemId}");
                ImGui.TableNextColumn();
                if (controller.UniversalisLastBoardSearchAt(itemId) is { } searchedAt)
                    ImGui.TextUnformatted(searchedAt.LocalDateTime.ToString("g"));
                else
                    ImGui.TextDisabled("Never");
            }
            ImGui.EndTable();
        }

        ImGui.Separator();
        ImGui.TextUnformatted("Saved retainer snapshots");
        if (controller.UniversalisRetainerSnapshots.Count == 0)
        {
            ImGui.TextDisabled("No retainer snapshots yet. Open the retainer picker or a selling list, then refresh.");
            return;
        }
        if (ImGui.BeginTable("##universalisRetainerSnapshots", 4,
                ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY, new Vector2(0, 180)))
        {
            ImGui.TableSetupColumn("Retainer");
            ImGui.TableSetupColumn("Listings", ImGuiTableColumnFlags.WidthFixed, 90);
            ImGui.TableSetupColumn("Time left in venture", ImGuiTableColumnFlags.WidthFixed, 160);
            ImGui.TableSetupColumn("Last refreshed", ImGuiTableColumnFlags.WidthFixed, 180);
            ImGui.TableHeadersRow();
            foreach (var snapshot in controller.UniversalisRetainerSnapshots)
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn(); ImGui.TextUnformatted(snapshot.RetainerName);
                ImGui.TableNextColumn(); ImGui.TextUnformatted(snapshot.Listings.Count.ToString());
                ImGui.TableNextColumn();
                if (snapshot.VentureId is null) ImGui.TextDisabled("Unknown — refresh");
                else if (snapshot.VentureId == 0) ImGui.TextDisabled("No venture");
                else if (snapshot.VentureCompletesAt is not { } endsAt) ImGui.TextDisabled("Unknown — refresh");
                else if (endsAt <= DateTimeOffset.UtcNow) ImGui.TextUnformatted("Complete");
                else ImGui.TextUnformatted((endsAt - DateTimeOffset.UtcNow).ToString(@"hh\:mm\:ss"));
                ImGui.TableNextColumn(); ImGui.TextUnformatted(snapshot.RefreshedAt.LocalDateTime.ToString("g"));
            }
            ImGui.EndTable();
        }
    }

    private void DrawCurrent()
    {
        var item = controller.CurrentItem;
        if (item is null)
        {
            ImGui.TextWrapped("Open Price lookup to search and retrieve a home-world price from the main menu. For batch listing, open a retainer's selling list and click Start listing items.");
            return;
        }
        ImGui.TextUnformatted($"{item.Name}{(item.IsHq ? " (HQ)" : " (NQ)")} · {item.Quantity:N0} items");
        ImGui.TextUnformatted($"{item.Session.WorldName} · current asking price: {item.CurrentPrice:N0} gil each");
        var protectedExisting = item.IsExisting && config.Active(RuleList.NoReprice).Items.Contains(item.ItemId);
        if (protectedExisting)
            ImGui.TextDisabled("This existing listing is protected by Don't reprice. Remove it from that list before changing its price.");
        ImGui.BeginDisabled(UiBusy || ventures.IsRunning || protectedExisting);
        if (ImGui.Button("Check price again")) dispatch(() => controller.CheckCurrent());
        ImGui.EndDisabled();
        if (controller.CurrentSnapshot is { } snapshot)
        {
            DrawAge(snapshot);
            if (controller.CurrentProposal is { } quote)
            {
                if (quote.CanApply)
                {
                    ImGui.TextUnformatted($"Lowest matching listing: {quote.LowestPrice:N0} gil each");
                    ImGui.TextColored(new Vector4(0.4f, 0.9f, 0.6f, 1), $"Your price: {quote.SuggestedPrice:N0} gil each");
                    ImGui.TextUnformatted($"Stack before tax: {(ulong)quote.SuggestedPrice * item.Quantity:N0} gil");
                    ImGui.BeginDisabled(UiBusy || ventures.IsRunning || protectedExisting);
                    if (ImGui.Button("Apply price to selling window")) dispatch(controller.FillCurrent);
                    ImGui.EndDisabled();
                }
                else ImGui.TextWrapped(quote.Error ?? "No usable price.");
            }
        }
    }

    private void DrawExisting()
    {
        ImGui.TextWrapped("The Update existing listings button checks live home-world marketboard listings in World scope, or Universalis in Data Center/Region scope, uses recent matching-quality Universalis home-world history if a live World comparison has no competitors (at least 3 matching sales in 45 days; otherwise asks you to approve a price or skip), applies your selected pricing rule, and verifies the retainer accepted each change. Excluded and Don't reprice items are skipped. Large price drops use the configurable review bands below for both Update existing listings and Auto update.");
        if (controller.ExistingUpdateError is { } updateError) ImGui.TextWrapped(updateError);
        if (controller.ExistingApplyError is { } applyError) ImGui.TextWrapped(applyError);
        ImGui.TextUnformatted("Large price-drop review bands");
        ImGui.TextDisabled("A proposal is held when it falls by more than the selected percentage from the current listing price.");
        ImGui.BeginDisabled(UiBusy || ventures.IsRunning || sniper.IsRunning || vendor.IsRunning);
        var under10K = config.PriceDropUnder10KPercent;
        ImGui.SetNextItemWidth(145);
        if (ImGui.InputInt("1–9,999 gil (%)", ref under10K))
        { config.PriceDropUnder10KPercent = under10K; config.Normalize(); save(); }
        ImGui.SameLine();
        var from10KTo999K = config.PriceDrop10KTo999KPercent;
        ImGui.SetNextItemWidth(175);
        if (ImGui.InputInt("10,000–999,999 gil (%)", ref from10KTo999K))
        { config.PriceDrop10KTo999KPercent = from10KTo999K; config.Normalize(); save(); }
        ImGui.NewLine();
        var from1MTo9999K = config.PriceDrop1MTo9999KPercent;
        ImGui.SetNextItemWidth(175);
        if (ImGui.InputInt("1m–9,999,999 gil (%)", ref from1MTo9999K))
        { config.PriceDrop1MTo9999KPercent = from1MTo9999K; config.Normalize(); save(); }
        ImGui.SameLine();
        var from10M = config.PriceDrop10MPlusPercent;
        ImGui.SetNextItemWidth(135);
        if (ImGui.InputInt("10m+ gil (%)", ref from10M))
        { config.PriceDrop10MPlusPercent = from10M; config.Normalize(); save(); }
        ImGui.EndDisabled();
        ImGui.Separator();
        var allListingResults = controller.ExistingListingResults;
        var retainerChoices = allListingResults.Select(row => (Id: row.Item.Session.RetainerId, Name: row.RetainerName))
            .Concat(controller.UniversalisRetainerSnapshots.Select(snapshot => (Id: snapshot.RetainerId, Name: snapshot.RetainerName)))
            .DistinctBy(retainer => retainer.Id).OrderBy(retainer => retainer.Name).ToArray();
        ImGui.SetNextItemWidth(220);
        var filterName = existingRetainerFilter == 0 ? "All retainers" : retainerChoices.FirstOrDefault(retainer => retainer.Id == existingRetainerFilter).Name ?? "Selected retainer";
        if (ImGui.BeginCombo("Retainer filter", filterName))
        {
            if (ImGui.Selectable("All retainers", existingRetainerFilter == 0)) existingRetainerFilter = 0;
            foreach (var retainer in retainerChoices)
                if (ImGui.Selectable($"{retainer.Name}##{retainer.Id}", existingRetainerFilter == retainer.Id)) existingRetainerFilter = retainer.Id;
            ImGui.EndCombo();
        }
        ImGui.SameLine(); ImGui.SetNextItemWidth(240);
        ImGui.InputText("Search listings", ref existingListingSearch, 128);
        var listingResults = allListingResults.Where(row =>
            (existingRetainerFilter == 0 || row.Item.Session.RetainerId == existingRetainerFilter) &&
            row.Item.Name.Contains(existingListingSearch.Trim(), StringComparison.CurrentCultureIgnoreCase)).ToList();
        if (allListingResults.Count > 0 && listingResults.Count == 0) ImGui.TextDisabled("No results match this retainer or search.");
        if (listingResults.Count != 0 && ImGui.BeginTable("##existingPrices", 11, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY
            | ImGuiTableFlags.ScrollX | ImGuiTableFlags.Sortable | ImGuiTableFlags.Resizable, new Vector2(0, Math.Max(150, ImGui.GetContentRegionAvail().Y - 95))))
        {
            ImGui.TableSetupColumn("Item");
            ImGui.TableSetupColumn("Retainer");
            ImGui.TableSetupColumn("Qty", ImGuiTableColumnFlags.WidthFixed, 45);
            ImGui.TableSetupColumn("Current", ImGuiTableColumnFlags.WidthFixed, 74);
            ImGui.TableSetupColumn("Target", ImGuiTableColumnFlags.WidthFixed, 74);
            ImGui.TableSetupColumn("30d sales median", ImGuiTableColumnFlags.WidthFixed, 100);
            ImGui.TableSetupColumn("Last sold price", ImGuiTableColumnFlags.WidthFixed, 100);
            ImGui.TableSetupColumn("Source", ImGuiTableColumnFlags.WidthFixed, 90);
            ImGui.TableSetupColumn("Age", ImGuiTableColumnFlags.WidthFixed, 55);
            ImGui.TableSetupColumn("Result");
            ImGui.TableSetupColumn("Action", ImGuiTableColumnFlags.WidthFixed | ImGuiTableColumnFlags.NoSort, 132);
            ImGui.TableSetupScrollFreeze(0, 1);
            ImGui.TableHeadersRow();
            var sorting = ImGui.TableGetSortSpecs();
            if (sorting.SpecsCount > 0)
            {
                var spec = sorting.Specs[0];
                Func<PriceRow, IComparable> key = spec.ColumnIndex switch
                {
                    0 => row => row.Item.Name,
                    1 => row => row.RetainerName,
                    2 => row => row.Item.Quantity,
                    3 => row => row.Item.CurrentPrice,
                    4 => row => row.Proposal?.SuggestedPrice ?? 0,
                    5 => row => row.Proposal?.SaleHistoryMedian ?? 0,
                    6 => row => row.LastRecordedSale?.PricePerUnit ?? 0,
                    7 => row => row.Snapshot?.Source.ToString() ?? "",
                    8 => row => row.Snapshot is { } data ? -data.ObservedAt.UtcTicks : long.MaxValue,
                    _ => row => row.Status
                };
                listingResults = spec.SortDirection == ImGuiSortDirection.Ascending
                    ? listingResults.OrderBy(key).ThenBy(row => row.Item.Name).ToList()
                    : listingResults.OrderByDescending(key).ThenBy(row => row.Item.Name).ToList();
            }
            foreach (var row in listingResults)
            {
                ImGui.PushID($"{row.Item.Session.RetainerId}:{row.Item.Slot}");
                ImGui.TableNextRow();
                ImGui.TableNextColumn(); ImGui.TextWrapped(row.Item.Name + (row.Item.IsHq ? " (HQ)" : ""));
                ImGui.TableNextColumn(); ImGui.TextUnformatted(row.RetainerName);
                ImGui.TableNextColumn(); ImGui.TextUnformatted(row.Item.Quantity.ToString("N0"));
                ImGui.TableNextColumn(); ImGui.TextUnformatted(row.Item.CurrentPrice.ToString("N0"));
                ImGui.TableNextColumn(); ImGui.TextUnformatted(row.Proposal is { CanApply: true } p ? p.SuggestedPrice.ToString("N0") : "—");
                ImGui.TableNextColumn(); ImGui.TextUnformatted(row.Proposal?.SaleHistoryMedian is { } median ? median.ToString("N0") : "—");
                ImGui.TableNextColumn(); ImGui.TextUnformatted(row.LastRecordedSale is { } sale ? sale.PricePerUnit.ToString("N0") : "—");
                if (ImGui.IsItemHovered()) ImGui.SetTooltip(row.LastRecordedSale is { } lastSale
                    ? $"Most recent same-quality sale returned within 45 days: {lastSale.SoldAt.ToLocalTime():g}"
                    : "No matching sale returned in the loaded 45-day market data.");
                ImGui.TableNextColumn(); ImGui.TextUnformatted(row.Snapshot?.Source.ToString() ?? "—");
                ImGui.TableNextColumn(); ImGui.TextUnformatted(row.Snapshot is { } data ? Age(data.ObservedAt) : "—");
                ImGui.TableNextColumn(); ImGui.TextWrapped(row.Status);
                ImGui.TableNextColumn();
                ImGui.BeginDisabled(UiBusy || ventures.IsRunning || config.Active(RuleList.Exceptions).Items.Contains(row.Item.ItemId));
                if (ImGui.SmallButton("Exclude")) AddExclusion(row.Item.ItemId);
                ImGui.SameLine();
                if (ImGui.SmallButton("Protect")) AddNoReprice(row.Item.ItemId);
                ImGui.EndDisabled();
                ImGui.PopID();
            }
            ImGui.EndTable();
        }
        if (allListingResults.Count == 0)
        {
            ImGui.TextDisabled("Saved listings · refresh at a summoning bell to update these snapshots.");
            if (ImGui.BeginTable("##savedExistingListings", 6, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.Sortable | ImGuiTableFlags.Resizable))
            {
                foreach (var title in new[] { "Item", "Retainer", "Qty", "Saved price", "Last sold price", "Snapshot" }) ImGui.TableSetupColumn(title);
                ImGui.TableHeadersRow();
                var savedRows = controller.UniversalisRetainerSnapshots
                    .Where(snapshot => existingRetainerFilter == 0 || snapshot.RetainerId == existingRetainerFilter)
                    .SelectMany(snapshot => snapshot.Listings.Select(listing => (Cache: snapshot, Listing: listing)))
                    .Where(row => ItemName(row.Listing.ItemId).Contains(existingListingSearch.Trim(), StringComparison.CurrentCultureIgnoreCase)).ToList();
                var savedSorting = ImGui.TableGetSortSpecs();
                if (savedSorting.SpecsCount > 0)
                {
                    var spec = savedSorting.Specs[0];
                    Func<(RetainerListingCache Cache, RetainerListingCacheEntry Listing), IComparable> key = spec.ColumnIndex switch
                    {
                        0 => row => ItemName(row.Listing.ItemId),
                        1 => row => row.Cache.RetainerName,
                        2 => row => row.Listing.Quantity,
                        3 => row => row.Listing.Price,
                        4 => row => SavedListingLastSale(row.Cache.RetainerId, row.Listing)?.PricePerUnit ?? 0,
                        _ => row => row.Cache.RefreshedAt.UtcTicks
                    };
                    savedRows = spec.SortDirection == ImGuiSortDirection.Ascending ? savedRows.OrderBy(key).ToList() : savedRows.OrderByDescending(key).ToList();
                }
                foreach (var (snapshot, listing) in savedRows)
                    {
                        ImGui.TableNextRow();
                        ImGui.TableNextColumn(); ImGui.TextUnformatted($"{ItemName(listing.ItemId)} ({(listing.IsHq ? "HQ" : "NQ")})");
                        ImGui.TableNextColumn(); ImGui.TextUnformatted(snapshot.RetainerName);
                        ImGui.TableNextColumn(); ImGui.TextUnformatted(listing.Quantity.ToString("N0"));
                        ImGui.TableNextColumn(); ImGui.TextUnformatted(listing.Price.ToString("N0"));
                        var lastSale = SavedListingLastSale(snapshot.RetainerId, listing);
                        ImGui.TableNextColumn(); ImGui.TextUnformatted(lastSale is { } sale ? sale.PricePerUnit.ToString("N0") : "—");
                        if (ImGui.IsItemHovered()) ImGui.SetTooltip(lastSale is { } knownSale
                            ? $"Latest same-quality sale returned by the dashboard: {knownSale.SoldAt.ToLocalTime():g}"
                            : "No sales data loaded for this saved listing. Repricing results show sales data after checking prices; dashboard checks also supply it for detected undercuts.");
                        ImGui.TableNextColumn(); ImGui.TextUnformatted(snapshot.RefreshedAt.ToLocalTime().ToString("g"));
                    }
                ImGui.EndTable();
            }
            ImGui.BeginDisabled(UiBusy || ventures.IsRunning || vendor.IsRunning);
            if (ImGui.Button("Refresh all retainer listings##existing")) dispatch(controller.SnapshotAllRetainerListings);
            ImGui.EndDisabled();
        }
        ImGui.Separator();
        ImGui.BeginDisabled(UiBusy || ventures.IsRunning || sniper.IsRunning || vendor.IsRunning || !controller.HasRetainer);
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.12f, 0.48f, 0.2f, 1));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.16f, 0.58f, 0.25f, 1));
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(0.09f, 0.4f, 0.16f, 1));
        if (ImGui.Button("Update listings current retainer only")) dispatch(controller.UpdateListingsCurrentRetainerOnly);
        ImGui.PopStyleColor(3);
        ImGui.EndDisabled();
        ImGui.TextDisabled("Open this retainer's selling list first. Updates only this retainer; does not run ventures.");
    }

    private void DrawPriceReviewPanel()
    {
        if (!controller.WaitingForPriceReviews) return;
        ImGui.OpenPopup("Review pending prices");
        ImGui.SetNextWindowSize(new Vector2(850, 520), ImGuiCond.FirstUseEver);
        if (!ImGui.BeginPopupModal("Review pending prices")) return;
        ImGui.TextWrapped("Review pending prices for this retainer. Select items to approve, edit prices if needed, then continue. Unselected items are skipped.");
        if (ImGui.Button("Select all"))
            foreach (var entry in controller.PendingPriceReviews.Where(entry => !entry.Decided)) entry.Selected = true;
        ImGui.SameLine();
        if (ImGui.Button("Clear selection"))
            foreach (var entry in controller.PendingPriceReviews.Where(entry => !entry.Decided)) entry.Selected = false;
        ImGui.BeginChild("PendingPriceRows", new Vector2(0, -65), true);
        int rowIndex = 0;
        foreach (var entry in controller.PendingPriceReviews.Where(entry => !entry.Decided && entry.Lead is null))
        {
            ImGui.PushID(rowIndex++);
            var selected = entry.Selected;
            if (ImGui.Checkbox($"{entry.Item.Name} ({(entry.Item.IsHq ? "HQ" : "NQ")}) x {entry.Item.Quantity}", ref selected)) entry.Selected = selected;
            ImGui.TextWrapped(entry.Reason);
            var copies = controller.PendingPriceReviews.Where(other => ReferenceEquals(other.Lead, entry)).Select(other => other.Item.CurrentPrice).Append(entry.Item.CurrentPrice).ToArray();
            ImGui.TextUnformatted(!entry.Item.IsExisting ? "New listing"
                : copies.Length == 1 ? $"Current asking price: {entry.Item.CurrentPrice:N0} gil each"
                : $"{copies.Length} listings here, current asking price: {(copies.Min() == copies.Max() ? $"{copies.Min():N0}" : $"{copies.Min():N0} to {copies.Max():N0}")} gil each");
            if (entry.ProfitPrice > 0) ImGui.TextDisabled("Your choice counts for every listing of this part until this run ends. Skipping keeps the current prices.");
            if (entry.Proposal.SaleHistoryMedian is { } median)
            {
                ImGui.TextUnformatted($"History median: {median:N0} gil · {entry.Proposal.MatchingSales} matching sales");
                if (entry.Proposal.SalesUsed is { Count: > 0 } used && ImGui.TreeNode($"Sales behind this median ({used[0].SoldAt.ToLocalTime():dd-MM} to {used[^1].SoldAt.ToLocalTime():dd-MM})##salesUsed"))
                {
                    foreach (var sale in used.Take(25))
                        ImGui.TextUnformatted($"{sale.SoldAt.ToLocalTime():dd-MM-yyyy HH:mm}   {sale.PricePerUnit:N0} gil{(string.IsNullOrEmpty(sale.WorldName) ? "" : $"   {sale.WorldName}")}");
                    ImGui.TreePop();
                }
            }
            var price = entry.Price;
            ImGui.SetNextItemWidth(160);
            if (ImGui.InputInt("Price per item", ref price)) entry.Price = price;
            if (entry.ProfitPrice > 0)
            {
                DrawLowestListing(entry.Item, entry.Proposal, entry.Price);
                DrawWeekAverage(entry.Item);
                if (ImGui.Button($"Use the minimum-profit price ({entry.ProfitPrice:N0} gil)")) { entry.Price = (int)entry.ProfitPrice; entry.VendorInstead = false; entry.Selected = true; }
                ImGui.SameLine();
                if (ImGui.Button($"Continue at {entry.Proposal.SuggestedPrice:N0} gil")) { entry.Price = (int)entry.Proposal.SuggestedPrice; entry.VendorInstead = false; entry.Selected = true; }
            }
            if (entry.Proposal.CheaperHqPrice is { } hqPrice && !entry.Item.IsHq)
            {
                if (ImGui.Button($"Use the HQ-based price ({hqPrice:N0} gil)")) { entry.Price = (int)hqPrice; entry.VendorInstead = false; entry.Selected = true; }
                if (ImGui.IsItemHovered()) ImGui.SetTooltip("Lists the normal-quality item with the pricing rule applied to the cheapest high-quality listing. Tick the item and leave the price as it is to keep the higher price instead.");
            }
            if (entry.CanVendor)
            {
                var vendor = entry.VendorInstead;
                if (ImGui.Checkbox("Vendor instead", ref vendor)) { entry.VendorInstead = vendor; entry.Selected = true; }
            }
            ImGui.Separator();
            ImGui.PopID();
        }
        ImGui.EndChild();
        if (ImGui.Button("Approve selected and skip the rest"))
        {
            controller.ApplyPriceReviewDecisions(false);
            if (!controller.WaitingForPriceReviews) ImGui.CloseCurrentPopup();
        }
        ImGui.SameLine();
        if (ImGui.Button("Skip all")) { controller.ApplyPriceReviewDecisions(true); ImGui.CloseCurrentPopup(); }
        ImGui.TextWrapped(controller.Status);
        ImGui.EndPopup();
    }

    private void DrawRunSummary()
    {
        if (automation.LastSummary is not { Finished: true } summary) return;
        if (!ImGui.CollapsingHeader($"Last automation run — {summary.Outcome} ({summary.Elapsed.TotalMinutes:F1} min)", ImGuiTreeNodeFlags.DefaultOpen)) return;
        var summaryHeight = Math.Clamp(ImGui.GetContentRegionAvail().Y * 0.3f, 48f, 180f);
        if (ImGui.BeginChild("##RunSummary", new Vector2(0, summaryHeight)))
        {
            ImGui.TextUnformatted($"Started {summary.StartedAt:g} · includes time waiting for review");
            ImGui.TextUnformatted($"Price checks {summary.PriceChecks} · reused {summary.CacheHits} · listed {summary.Listed} · repriced {summary.Repriced} · already at target {summary.AlreadyPriced} · vendored {summary.Vendored}");
            foreach (var phase in summary.Phases)
                ImGui.TextUnformatted($"{phase.Key}: {phase.Value.TotalSeconds:F1} seconds");
            foreach (var reason in summary.SkipReasons)
                ImGui.TextWrapped($"{reason.Value} skipped — {reason.Key}");
            ImGui.TextWrapped(summary.Detail);
            if (summary.Items.Count > 0 && ImGui.TreeNode($"Item details ({summary.Items.Count})"))
            {
                if (ImGui.BeginTable("RunItems", 4, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.Sortable, new Vector2(0, 200)))
                {
                    ImGui.TableSetupScrollFreeze(0, 1);
                    ImGui.TableSetupColumn("Action");
                    ImGui.TableSetupColumn("Item");
                    ImGui.TableSetupColumn("Qty");
                    ImGui.TableSetupColumn("Old → new price");
                    ImGui.TableHeadersRow();
                    foreach (var item in summary.Items)
                    {
                        ImGui.TableNextRow();
                        ImGui.TableNextColumn(); ImGui.TextUnformatted(item.Action);
                        ImGui.TableNextColumn(); ImGui.TextUnformatted(item.IsHq ? $"{item.Name} (HQ)" : item.Name);
                        ImGui.TableNextColumn(); ImGui.TextUnformatted($"{item.Quantity:N0}");
                        ImGui.TableNextColumn();
                        var oldText = item.OldPrice is { } o ? $"{o:N0}" : "";
                        var newText = item.NewPrice is { } n ? $"{n:N0}" : "";
                        ImGui.TextUnformatted(item.Action == "Vendored" ? "sold to NPC" : $"{oldText} → {newText}".Trim());
                    }
                    ImGui.EndTable();
                }
                var listedGil = summary.Items.Where(i => i.Action == "Listed" && i.NewPrice.HasValue).Sum(i => (long)i.NewPrice!.Value * i.Quantity);
                ImGui.TextUnformatted($"Newly listed value: {listedGil:N0} gil");
                if (ImGui.Button("Copy item details"))
                    ImGui.SetClipboardText(string.Join("\n", summary.Items.Select(i =>
                        $"{i.Action}\t{i.Name}{(i.IsHq ? " (HQ)" : "")}\t{i.Quantity}\t{i.OldPrice}\t{i.NewPrice}")));
                ImGui.TreePop();
            }
            if (summary.SkippedItems.Count > 0 && ImGui.TreeNode("Skipped item details"))
            {
                ImGui.BeginChild("SkippedRunItems", new Vector2(0, 160), true);
                foreach (var item in summary.SkippedItems) ImGui.TextWrapped($"{item.Name} — {item.Reason}");
                ImGui.EndChild();
                ImGui.TreePop();
            }
        }
        ImGui.EndChild();
    }

    private void DrawProfiles()
    {
        ImGui.TextUnformatted($"Active profile: {config.ActiveSettingsProfile}");
        ImGui.TextWrapped("Settings, toggles, item lists, batch quantities and venture assignments save automatically to the active profile. Switching saves the current profile first. Market caches and listing snapshots are shared. Venture assignments keep their retainer IDs.");
        if (!config.SettingsProfiles.ContainsKey(selectedProfile)) selectedProfile = config.ActiveSettingsProfile;
        var busy = UiBusy || ventures.IsRunning || vendor.IsRunning || sniper.IsRunning || dashboard.Checking;
        ImGui.BeginDisabled(busy);
        if (ImGui.BeginCombo("Saved profile", selectedProfile))
        {
            foreach (var name in config.SettingsProfiles.Keys.OrderBy(n => n, StringComparer.OrdinalIgnoreCase))
                if (ImGui.Selectable(name, name == selectedProfile)) selectedProfile = name;
            ImGui.EndCombo();
        }
        void Change(Action action, string message)
        {
            try { action(); setServerInfoBarShown(config.ShowServerInfoBarButton); save(); profileStatus = message; }
            catch (Exception ex) { profileStatus = ex.Message; }
        }
        ImGui.BeginDisabled(selectedProfile == config.ActiveSettingsProfile);
        if (ImGui.Button("Switch to selected"))
            Change(() => SettingsProfiles.Switch(config, selectedProfile), "Profile loaded.");
        ImGui.SameLine();
        if (ImGui.Button("Delete selected")) ImGui.OpenPopup("Delete saved profile?");
        ImGui.EndDisabled();
        if (ImGui.BeginPopupModal("Delete saved profile?", ImGuiWindowFlags.AlwaysAutoResize))
        {
            ImGui.TextUnformatted($"Delete '{selectedProfile}'?");
            if (ImGui.Button("Delete"))
            {
                Change(() => SettingsProfiles.Delete(config, selectedProfile), "Profile deleted.");
                selectedProfile = config.ActiveSettingsProfile;
                ImGui.CloseCurrentPopup();
            }
            ImGui.SameLine();
            if (ImGui.Button("Cancel")) ImGui.CloseCurrentPopup();
            ImGui.EndPopup();
        }
        ImGui.InputText("Profile name", ref profileName, 65);
        if (ImGui.Button("Save current as new profile"))
            Change(() => { SettingsProfiles.Create(config, profileName); selectedProfile = config.ActiveSettingsProfile; profileName = ""; }, "New profile created and active.");
        ImGui.SameLine();
        if (ImGui.Button("Rename selected"))
            Change(() => { SettingsProfiles.Rename(config, selectedProfile, profileName); selectedProfile = profileName.Trim(); profileName = ""; }, "Profile renamed.");
        ImGui.EndDisabled();
        if (busy) ImGui.TextDisabled("Stop active operations and watchers before changing profiles.");
        if (profileStatus.Length > 0) ImGui.TextWrapped(profileStatus);
        ImGui.Separator();
        ImGui.TextWrapped("Import/export applies to the active profile. Create a new profile first to import into a separate preset. Existing backup files remain supported.");
        DrawSettingsBackup();
    }

    private void DrawSettingsBackup()
    {
        if (!ImGui.CollapsingHeader("Backup / export settings")) return;
        ImGui.TextWrapped("Includes settings, item lists, batch quantities and retainer venture assignments. Excludes market caches and retainer listing snapshots. Venture assignments retain their retainer IDs.");
        ImGui.InputText("Backup JSON path", ref backupPath, 1024);
        void ExportTo(string path) => File.WriteAllText(path, SettingsBackup.Export(config).ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        var busy = UiBusy || ventures.IsRunning || vendor.IsRunning || sniper.IsRunning || dashboard.Checking;
        if (ImGui.Button("Export settings"))
        {
            try { ExportTo(backupPath.Trim().Trim('"')); backupStatus = "Settings exported."; }
            catch (Exception ex) { backupStatus = ex.Message; }
        }
        ImGui.SameLine();
        if (ImGui.Button("Preview import"))
        {
            try { backupPreview = SettingsBackup.Read(backupPath); backupStatus = "Backup validated. Review the included settings below."; }
            catch (Exception ex) { backupPreview = null; backupStatus = ex.Message; }
        }
        if (backupPreview is { } preview)
        {
            ImGui.TextWrapped($"Includes: {string.Join(", ", preview.Select(pair => pair.Key))}");
            ImGui.TextWrapped("Merge preserves existing list entries and dictionary values, adding missing entries; included scalar settings are applied. Replace replaces included settings and lists. Both preserve your market caches and listing snapshots.");
            ImGui.BeginDisabled(busy);
            void Import(bool merge)
            {
                try
                {
                    var original = Path.GetFullPath(backupPath.Trim().Trim('"'));
                    var safetyPath = Path.Combine(Path.GetDirectoryName(original)!, $"RetainerPricer-before-import-{DateTime.Now:yyyyMMdd-HHmmssfff}.json");
                    ExportTo(safetyPath);
                    SettingsBackup.Apply(config, preview, merge);
                    setServerInfoBarShown(config.ShowServerInfoBarButton);
                    save();
                    backupStatus = $"Import completed. Previous settings backed up to {safetyPath}";
                    backupPreview = null;
                }
                catch (Exception ex) { backupStatus = $"Import failed: {ex.Message}"; }
            }
            if (ImGui.Button("Merge lists and apply settings")) Import(true);
            ImGui.SameLine();
            if (ImGui.Button("Replace included settings")) Import(false);
            ImGui.EndDisabled();
            if (busy) ImGui.TextDisabled("Stop watching and active operations before importing.");
        }
        if (!string.IsNullOrEmpty(backupStatus)) ImGui.TextWrapped(backupStatus);
    }
    private void DrawSettings()
    {
        void Feature(string name, bool value, Action<bool> update)
        { if (ImGui.Checkbox(name, ref value)) { update(value); save(); } }
        if (ImGui.CollapsingHeader($"Pricing · {PricingRuleName} · {(config.UseRegionPrices ? "region" : config.UseDataCenterPrices ? "data center" : "world")} prices###settingsPricing"))
        {
            ImGui.BeginDisabled(UiBusy || ventures.IsRunning || sniper.IsRunning || vendor.IsRunning);
            var strategy = (int)config.PriceStrategy;
            ImGui.SetNextItemWidth(260);
            if (ImGui.Combo("Pricing rule", ref strategy, "Match lowest listing\0Undercut by 1 gil\0Custom gil amount\0Percentage\0"))
            {
                config.PriceStrategy = (PriceStrategy)strategy;
                save();
            }
            if (config.PriceStrategy is PriceStrategy.UndercutByAmount or PriceStrategy.UndercutByPercentage)
            {
                ImGui.SameLine();
                ImGui.SetNextItemWidth(130);
                if (config.PriceStrategy == PriceStrategy.UndercutByAmount)
                {
                    var amount = config.UndercutGilAmount;
                    if (ImGui.InputInt("gil##undercutAmount", ref amount))
                    { config.UndercutGilAmount = amount; config.Normalize(); save(); }
                }
                else
                {
                    var percentage = config.UndercutPercentage;
                    if (ImGui.InputDouble("%##undercutAmount", ref percentage, 0.1, 1, "%.2f"))
                    { config.UndercutPercentage = percentage; config.Normalize(); save(); }
                }
                if (ImGui.IsItemHovered()) ImGui.SetTooltip("Gil: 1–10,000. Percentage: 1–100%, up to two decimal places (for example 5.2%). Resulting prices round down to whole gil. Your minimum and price-drop review still apply.");
            }
            ImGui.TextDisabled($"Pricing rule: {PricingRuleName} · same-quality competing listings.");
            var strifePricing = config.StrifeMatchPricing;
            ImGui.PushStyleColor(ImGuiCol.Text, StrifeCyan);
            if (ImGui.Checkbox("Strife: match lowest for listed retainers", ref strifePricing))
            { config.StrifeMatchPricing = strifePricing; save(); }
            ImGui.PopStyleColor();
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Retainers on the Strife tab always match the lowest competing listing instead of undercutting, whatever the pricing rule above is. Turning this on shows the Strife tab.");
            var minimum = config.MinimumPrice;
            ImGui.SetNextItemWidth(160);
            if (ImGui.InputInt("Minimum price per item (gil)", ref minimum))
            { config.MinimumPrice = minimum; config.Normalize(); save(); }
            var age = config.MaximumAgeMinutes;
            var filterAge = config.UseMaximumPriceAge;
            if (ImGui.Checkbox("Filter out prices older than", ref filterAge))
            { config.UseMaximumPriceAge = filterAge; save(); }
            if (config.UseMaximumPriceAge)
            {
                ImGui.SetNextItemWidth(160);
                if (ImGui.InputInt("Maximum age (minutes)", ref age))
                { config.MaximumAgeMinutes = age; config.Normalize(); save(); }
            }
            var cacheMinutes = config.UniversalisCacheMinutes;
            ImGui.SetNextItemWidth(160);
            if (ImGui.InputInt("Reuse Universalis cache (minutes; 0 = off)", ref cacheMinutes))
            { config.UniversalisCacheMinutes = cacheMinutes; config.Normalize(); save(); }
            ImGui.TextDisabled(config.UniversalisCacheMinutes == 0
                ? "Always fetch fresh Universalis data."
                : $"Reuse successful Universalis responses for up to {config.UniversalisCacheMinutes} minutes in this session, for the same item and market scope.");
            ImGui.Separator();
            var pricingScope = config.UseRegionPrices ? 2 : config.UseDataCenterPrices ? 1 : 0;
            if (ImGui.RadioButton("World", pricingScope == 0))
            {
                config.UseDataCenterPrices = false;
                config.UseRegionPrices = false;
                pricingScope = 0;
                save();
            }
            ImGui.SameLine();
            if (ImGui.RadioButton("Data Center", pricingScope == 1))
            {
                config.UseDataCenterPrices = true;
                config.UseRegionPrices = false;
                pricingScope = 1;
                save();
            }
            ImGui.SameLine();
            if (ImGui.RadioButton("Region", pricingScope == 2))
            {
                config.UseDataCenterPrices = false;
                config.UseRegionPrices = true;
                pricingScope = 2;
                save();
            }
            ImGui.TextDisabled(pricingScope switch
            {
                0 => "Use listings on your home world for automatic pricing and manual lookups.",
                1 => "Include all worlds on your home-world Data Center. Local marketboard checks stay on your home world.",
                _ => "Include all Data Centers in your home-world region plus Materia (Oceania) for automatic pricing and manual lookups.",
            });
            if (ImGui.Button("Set the market per item or character")) { openPriceLookupTab = true; openPriceSearchTab = true; }
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Opens Market > Price lookup. Search an item there and choose World, Data Center or Region for each character.");
            ImGui.EndDisabled();
            ImGui.Separator();
            ImGui.TextWrapped("Prices are per item, before tax. If the selected pricing rule would go below your minimum, or no matching competitor is available, that item is left unchanged.");
            ImGui.TextWrapped("Changing character, world, or active retainer stops a batch. Each price submission rechecks the exact item window first. Stop prevents further submissions; completed price changes stay applied.");
        }
        if (ImGui.CollapsingHeader("Listing items"))
        {
            ImGui.TextUnformatted("Existing listing increases: " + (config.AllowListingPriceIncreases is true ? "Always allow" : config.AllowListingPriceIncreases is false ? "Always skip" : "Ask each time"));
            if (ImGui.Button("Ask before price increases again")) { config.AllowListingPriceIncreases = null; save(); }
            Feature("Ask before splitting Auto list stacks over 50", config.AskBeforeSplittingLargeStacks, v => config.AskBeforeSplittingLargeStacks = v);
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Restore the large-stack prompt after choosing Do not ask again. When disabled, Auto list keeps full carried stacks; Batch selling retains its own rules.");
            DrawCrystalListingSettings();
        }
        if (ImGui.CollapsingHeader("Reminders and notifications"))
        {
            var staleAlerts = config.StaleListingAlerts;
            if (ImGui.Checkbox("Remind me about listings that have not sold", ref staleAlerts)) { config.StaleListingAlerts = staleAlerts; save(); }
            if (config.StaleListingAlerts)
            {
                ImGui.SetNextItemWidth(100);
                var staleDays = config.StaleListingDays;
                if (ImGui.InputInt("Days unsold before reminding", ref staleDays)) { config.StaleListingDays = Math.Clamp(staleDays, 1, 60); save(); }
                if (config.StaleIgnoredItemIds.Count > 0)
                {
                    ImGui.TextDisabled($"{config.StaleIgnoredItemIds.Count} item(s) are skipped.");
                    ImGui.SameLine();
                    if (ImGui.SmallButton("Ask about all items again")) { config.StaleIgnoredItemIds.Clear(); save(); }
                }
            }
            Feature("Notify when retainer ventures are ready outside duties", config.NotifyCompletedVentures, v => config.NotifyCompletedVentures = v);
            Feature("Notify when submarines are back outside duties", config.NotifySubmarinesReady, v => config.NotifySubmarinesReady = v);
        }
        if (ImGui.CollapsingHeader("Item tooltips and markers"))
        {
            Feature("Show saved gearsets in item tooltips", config.ShowGearsetTooltip, v => config.ShowGearsetTooltip = v);
            var tooltipPrices = config.ShowItemTooltipPrices;
            if (ImGui.Checkbox("Show home prices in item tooltips", ref tooltipPrices)) { config.ShowItemTooltipPrices = tooltipPrices; save(); }
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Show home-world NQ/HQ listings, recent purchases and cached four-day sales velocity inside item tooltips. Marketable inventory items are prefetched in batches of up to 50; results are cached for 90 minutes.");
            if (PriceInsightLoaded)
                ImGui.TextWrapped("Price Insight is loaded. Both plugins can show item-tooltip prices; enabling this option may display duplicate price panels. Disable one plugin's tooltip prices if desired.");
            var marketRoi = config.ShowMarketboardRoi;
            if (ImGui.Checkbox("Show ROI beside marketboard search results", ref marketRoi)) { config.ShowMarketboardRoi = marketRoi; save(); }
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Show estimated per-offer ROI using matching home-world HQ/NQ listings minus 1 gil and your Sniper fee assumptions.");
            var showInventoryMenu = config.ShowInventoryContextMenu;
            if (ImGui.Checkbox("Show inventory right-click list options", ref showInventoryMenu))
            {
                config.ShowInventoryContextMenu = showInventoryMenu;
                save();
            }
            Feature("Mark saved gearset items red in armoury chest", config.MarkArmouryGearsetItems, v => config.MarkArmouryGearsetItems = v);
            Feature("Blue fill on items in the desynthesis list", config.MarkDesynthesisItems, v => config.MarkDesynthesisItems = v);
            Feature("Mark marketable unbound items green in armoury chest", config.MarkMarketableArmouryItems, v => config.MarkMarketableArmouryItems = v);
            ImGui.TextDisabled("Bound, untradeable and collectable items are excluded. Enabled red gearset markers take priority.");
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("A translucent red fill identifies items referenced by saved gearsets, matching HQ quality too. Identical copies share the marker.");
        }
        if (ImGui.CollapsingHeader("Window and shortcut buttons"))
        {
            ImGui.BeginDisabled(UiBusy || ventures.IsRunning || sniper.IsRunning || vendor.IsRunning);
            var open = config.OpenWithRetainer;
            if (ImGui.Checkbox("Open this window with the retainer selling list", ref open)) { config.OpenWithRetainer = open; save(); }
            var showServerInfoBarButton = config.ShowServerInfoBarButton;
            if (ImGui.Checkbox("Show button in the server info bar", ref showServerInfoBarButton))
            {
                config.ShowServerInfoBarButton = showServerInfoBarButton;
                setServerInfoBarShown(showServerInfoBarButton);
                save();
            }
            ImGui.TextDisabled("Click the RP entry to open Retainer Pricer. You can also hide or reorder it in /xlsettings → Server Info Bar.");
            ImGui.EndDisabled();
            ImGui.Separator();
            var showUpdate = config.ShowRetainerUpdateButton;
            if (ImGui.Checkbox("Show Update existing listings on retainer and Markets menus", ref showUpdate)) { config.ShowRetainerUpdateButton = showUpdate; save(); }
            var showVenture = config.ShowRetainerVentureButton;
            if (ImGui.Checkbox("Show Start venture cycle on retainer menu", ref showVenture)) { config.ShowRetainerVentureButton = showVenture; save(); }
            var showListing = config.ShowRetainerListingButton;
            if (ImGui.Checkbox("Show Start listing items on Markets menu", ref showListing)) { config.ShowRetainerListingButton = showListing; save(); }
            var showVendor = config.ShowRetainerVendorButton;
            if (ImGui.Checkbox("Show Retainer vendor items on Markets menu", ref showVendor)) { config.ShowRetainerVendorButton = showVendor; save(); }
        }
        if (ImGui.CollapsingHeader("Visible tabs"))
        {
            Feature("Show Sales", config.ShowSales, v => config.ShowSales = v);
            Feature("Show undercuts", config.ShowUndercuts, v => config.ShowUndercuts = v);
            Feature("Show Ventures tab", config.ShowVentures, v => config.ShowVentures = v);
            Feature("Show automation list", config.ShowAutomationList, v => config.ShowAutomationList = v);
            Feature("Show don't market", config.ShowDontMarket, v => config.ShowDontMarket = v);
            Feature("Show Don't reprice", config.ShowDontReprice, v => config.ShowDontReprice = v);
            Feature("Show Batch selling", config.ShowBatchSelling, v => config.ShowBatchSelling = v);
            Feature("Show Retainer sell", config.ShowRetainerSell, v => config.ShowRetainerSell = v);
            Feature("Show Grand Company seal turn-ins", config.ShowExpertDelivery, v => config.ShowExpertDelivery = v);
            Feature("Show the hand-in checkbox on the Expert Delivery window", config.ShowExpertDeliveryCheckbox, v => config.ShowExpertDeliveryCheckbox = v);
            Feature("Show Submarines", config.ShowSubmarines, v => config.ShowSubmarines = v);
            Feature("Show debug status", config.ShowDebugStatus, v => config.ShowDebugStatus = v);
            Feature("Show Desynthesis list", config.ShowDesynthesisList, v => config.ShowDesynthesisList = v);
            Feature("Show sniper", config.ShowSniper, v => {
                config.ShowSniper = v;
                if (!v) openSniperResultsTab = openBuyListTab = false;
            });
            ImGui.TextWrapped("Show sniper controls Sniper, Sniper results and Buy list together. Hidden lists retain saved rules. Dashboard auto-refresh continues while hidden when enabled.");
        }
        if (ImGui.CollapsingHeader("House links and cutscenes"))
        {
            var linkAddresses = config.LinkHouseAddresses;
            if (ImGui.Checkbox("Add travel links to house addresses in chat", ref linkAddresses)) { config.LinkHouseAddresses = linkAddresses; save(); }
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Adds a green [Go: Kraken Mist W10 P2] link behind chat messages with a housing area and ward. Click it to travel there with Lifestream.\nFor an address from somewhere else, type /echo and paste it. Without a world name, the world you are on is used.");
            if (config.LinkHouseAddresses)
            {
                ImGui.Indent();
                Feature("Ask before travelling (Kira protection)", config.ConfirmHouseTravel, v => config.ConfirmHouseTravel = v);
                if (ImGui.IsItemHovered()) ImGui.SetTooltip("A click on a link first asks whether to travel there. Off: it travels right away.");
                ImGui.Unindent();
            }
            if (config.LinkHouseAddresses && LifestreamLoaded?.Invoke() == false) ImGui.TextDisabled("Install and enable Lifestream to use the links.");
            var skipCutscenes = config.SkipMsqCutscenes;
            if (ImGui.Checkbox("Skip Main Scenario roulette cutscenes", ref skipCutscenes)) { config.SkipMsqCutscenes = skipCutscenes; save(); }
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Skips the cutscenes you normally cannot skip in Duty Roulette: Main Scenario. This changes the game's code in memory while it is on, and puts it back when you turn it off or the plugin unloads. Use this or the SkipCutscene plugin, not both.");
            if (config.SkipMsqCutscenes && CutsceneSkipStatus?.Invoke() is { Length: > 0 } cutsceneStatus) ImGui.TextDisabled(cutsceneStatus);
        }
        if (ImGui.CollapsingHeader("Troubleshooting"))
        {
            Feature("Debug automatic listing selector", config.DebugListingSelector, v => config.DebugListingSelector = v);
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Log each initial attempt, retry and opened selling form to the Dalamud log. No listing behavior changes. Disable after reproducing the issue.");
            if (config.ShowMarketboardRoi && MarketboardRoiDiagnostics is not null) ImGui.TextWrapped(MarketboardRoiDiagnostics());
        }
    }

    private static readonly string[] PartSlots = ["Hull", "Stern", "Bow", "Bridge"];

    private static string BuildDetails(string build)
    {
        var lines = new List<string>();
        for (int position = 0, slot = 0; position < build.Length && slot < 4; position++, slot++)
        {
            var modified = position + 1 < build.Length && build[position + 1] == '+';
            var name = build[position] switch
            {
                'S' => "Shark", 'U' => "Unkiu", 'W' => "Whale", 'C' => "Coelacanth", 'Y' => "Syldra", _ => "Unknown",
            };
            lines.Add($"{PartSlots[slot]}: {(modified ? "Modified " : "")}{name}-class");
            if (modified) position++;
        }
        return string.Join("\n", lines);
    }

    private static string RouteDetails(SubmarineController submarines, SubmarineOverview sub)
    {
        var ids = sub.RouteIds.Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(text => uint.TryParse(text, out var id) ? id : 0).Where(id => id != 0).ToArray();
        // Saved before sector IDs were kept: only the letters are known until the next workshop visit.
        if (ids.Length == 0) return $"Route {sub.Route}\nVisit the workshop to see the sector names.";
        var sectors = submarines.Sectors().ToDictionary(sector => sector.Id);
        var lines = new List<string>();
        if (sectors.TryGetValue(ids[0], out var first)) lines.Add(first.MapName);
        lines.AddRange(ids.Select(id => sectors.TryGetValue(id, out var sector) ? $"{sector.Letter}  {sector.Name}" : $"?  Sector {id}"));
        return string.Join("\n", lines);
    }

    // Deployables overview: read live in the workshop and saved per character, so the last known state shows anywhere.
    private void DrawDeployables(SubmarineController submarines, IReadOnlyList<SubmarineState> states)
    {
        var contentId = CurrentContentId?.Invoke() ?? 0;
        var live = submarines.ReadOverview();
        if (live.Count > 0 && contentId != 0 &&
            (!config.SubmarineOverviews.TryGetValue(contentId, out var saved) || !saved.SequenceEqual(live)))
        { config.SubmarineOverviews[contentId] = live.ToList(); save(); }
        var rows = live.Count > 0 ? live : config.SubmarineOverviews.GetValueOrDefault(contentId) ?? [];
        if (rows.Count == 0)
        {
            ImGui.TextWrapped("Submersible data appears once you have been in the workshop on this character; open the panel once if the list stays empty.");
            return;
        }
        if (live.Count == 0) ImGui.TextDisabled("Last seen in the workshop; times count down from then.");
        if (!ImGui.BeginTable("Deployables", 6, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg)) { DrawRoutePlans(submarines); return; }
        ImGui.TableSetupColumn("Name"); ImGui.TableSetupColumn("Rank"); ImGui.TableSetupColumn("Build");
        ImGui.TableSetupColumn("Route"); ImGui.TableSetupColumn("Voyage"); ImGui.TableSetupColumn("When it returns");
        ImGui.TableHeadersRow();
        var now = DateTimeOffset.UtcNow;
        foreach (var sub in rows)
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            var repair = states.FirstOrDefault(state => state.Name == sub.Name)?.NeedsRepair == true;
            if (repair) ImGui.TextColored(new Vector4(1, .3f, .3f, 1), sub.Name); else ImGui.TextUnformatted(sub.Name);
            if (repair && ImGui.IsItemHovered()) ImGui.SetTooltip("A part is at 0% and needs repair.");
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(sub.NextLevelExp > 0 ? $"Lv{sub.Rank} ({100.0 * sub.CurrentExp / sub.NextLevelExp:0.00}%)" : $"Lv{sub.Rank}");
            ImGui.TableNextColumn(); ImGui.TextUnformatted(sub.Build);
            if (ImGui.IsItemHovered()) ImGui.SetTooltip(BuildDetails(sub.Build));
            ImGui.TableNextColumn(); ImGui.TextUnformatted(sub.Route.Length == 0 ? "-" : sub.Route);
            if (sub.Route.Length > 0 && ImGui.IsItemHovered()) ImGui.SetTooltip(RouteDetails(submarines, sub));
            ImGui.TableNextColumn();
            if (sub.Returns is not { } at) ImGui.TextDisabled("No voyage");
            else if (at <= now) ImGui.TextColored(new Vector4(.3f, .85f, .4f, 1), "Voyage complete");
            else
            {
                var left = at - now;
                ImGui.TextUnformatted(left.TotalDays >= 1 ? $"{(int)left.TotalDays} days {left:hh\\:mm\\:ss}" : $"{left:hh\\:mm\\:ss}");
                if (ImGui.IsItemHovered()) ImGui.SetTooltip($"Returns {at.ToLocalTime():dd/MM HH:mm}");
            }
            ImGui.TableNextColumn();
            var key = $"{contentId}:{sub.Name}";
            var assigned = config.SubmarinePlanAssignments.GetValueOrDefault(key) ?? "";
            ImGui.SetNextItemWidth(-1);
            var label = assigned switch
            {
                "" => "Redeploy",
                SubmarineController.FinalizeOnly => "Finalize only",
                SubmarineController.UnlockMode => "Unlock",
                SubmarineController.LevelUpMode => "LevelUp",
                _ => $"Use plan: {assigned}"
            };
            if (ImGui.BeginCombo($"##plan{sub.Name}", label))
            {
                if (ImGui.Selectable("Redeploy (same route)", assigned.Length == 0))
                { config.SubmarinePlanAssignments.Remove(key); save(); }
                if (ImGui.Selectable("Finalize only (collect, stay docked)", assigned == SubmarineController.FinalizeOnly))
                { config.SubmarinePlanAssignments[key] = SubmarineController.FinalizeOnly; save(); }
                if (ImGui.Selectable("LevelUp (best EXP route)", assigned == SubmarineController.LevelUpMode))
                { config.SubmarinePlanAssignments[key] = SubmarineController.LevelUpMode; save(); }
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("Each voyage takes the route of up to 5 unlocked sectors within range and rank with the most EXP per minute (base sector EXP; the retrieval bonus is not counted).");
                if (ImGui.Selectable("Unlock (next locked sector)", assigned == SubmarineController.UnlockMode))
                { config.SubmarinePlanAssignments[key] = SubmarineController.UnlockMode; save(); }
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("Each voyage goes to one sector that unlocks something new: submersible slots first, then the next sea, then the rest. When nothing is left within its rank, it redeploys on the same route.");
                foreach (var plan in config.SubmarineRoutePlans)
                    if (ImGui.Selectable($"Use plan: {plan.Name}", plan.Name == assigned))
                    { config.SubmarinePlanAssignments[key] = plan.Name; save(); }
                ImGui.EndCombo();
            }
        }
        ImGui.EndTable();
        DrawRoutePlans(submarines);
    }

    private const string RoutePlanPrefix = "RPPlan:";
    private string routePlanMessage = string.Empty;

    // Accepts the Export text; the imported plan gets a free name and only valid sector IDs (1-5, nonzero).
    private string ImportRoutePlan(string text)
    {
        text = text.Trim();
        if (!text.StartsWith(RoutePlanPrefix, StringComparison.Ordinal)) return "The clipboard does not hold an exported route plan.";
        try
        {
            var json = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(text[RoutePlanPrefix.Length..]));
            var imported = System.Text.Json.JsonSerializer.Deserialize<SubmarineRoutePlan>(json);
            var points = imported?.Points?.Where(point => point is > 0 and < 10_000).Distinct().Take(5).ToList() ?? [];
            if (imported is null || points.Count == 0) return "The exported plan has no sectors.";
            var baseName = string.IsNullOrWhiteSpace(imported.Name) ? "Imported plan" : imported.Name.Trim();
            if (baseName.Length > 40) baseName = baseName[..40];
            var name = baseName;
            for (var number = 2; config.SubmarineRoutePlans.Any(plan => plan.Name == name); number++) name = $"{baseName} {number}";
            config.SubmarineRoutePlans.Add(new SubmarineRoutePlan { Name = name, Points = points });
            routePlanIndex = config.SubmarineRoutePlans.Count - 1;
            save();
            return $"Imported \"{name}\".";
        }
        catch (Exception ex) when (ex is FormatException or System.Text.Json.JsonException or ArgumentException)
        {
            return "The exported plan could not be read.";
        }
    }

    private int routePlanIndex;
    private uint routePlanMap;

    // Route plans: named lists of 1-5 sectors on one map. A submersible set to "Use plan" is sent on that route when it
    // differs from its last one; otherwise it is redeployed as usual.
    private void DrawRoutePlans(SubmarineController submarines)
    {
        if (!ImGui.CollapsingHeader($"Route plans · {config.SubmarineRoutePlans.Count}##routePlans")) return;
        var plans = config.SubmarineRoutePlans;
        if (ImGui.Button("New plan"))
        {
            var name = "New plan";
            for (var number = 2; plans.Any(plan => plan.Name == name); number++) name = $"New plan {number}";
            plans.Add(new SubmarineRoutePlan { Name = name });
            routePlanIndex = plans.Count - 1;
            save();
        }
        ImGui.SameLine();
        if (ImGui.Button("Import from clipboard")) routePlanMessage = ImportRoutePlan(ImGui.GetClipboardText() ?? "");
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Adds a plan copied with Export (Retainer Pricer route plan text).");
        if (routePlanMessage.Length > 0) ImGui.TextDisabled(routePlanMessage);
        if (plans.Count == 0) { ImGui.TextDisabled("No route plans yet."); return; }
        routePlanIndex = Math.Clamp(routePlanIndex, 0, plans.Count - 1);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(200);
        if (ImGui.BeginCombo("##routePlanPick", plans[routePlanIndex].Name))
        {
            for (var index = 0; index < plans.Count; index++)
                if (ImGui.Selectable($"{plans[index].Name}##plan{index}", index == routePlanIndex)) routePlanIndex = index;
            ImGui.EndCombo();
        }
        var selected = plans[routePlanIndex];
        var oldName = selected.Name;
        var newName = oldName;
        ImGui.SetNextItemWidth(200);
        if (ImGui.InputText("Name##routePlanName", ref newName, 40, ImGuiInputTextFlags.EnterReturnsTrue) &&
            newName.Trim().Length > 0 && plans.All(plan => plan == selected || plan.Name != newName.Trim()))
        {
            selected.Name = newName.Trim();
            foreach (var key in config.SubmarinePlanAssignments.Where(pair => pair.Value == oldName).Select(pair => pair.Key).ToList())
                config.SubmarinePlanAssignments[key] = selected.Name;
            save();
        }
        var used = config.SubmarinePlanAssignments.Count(pair => pair.Value == selected.Name);
        ImGui.TextDisabled($"Used by {used} submersible(s). Press Enter to rename.");
        ImGui.SameLine();
        if (ImGui.SmallButton("Export"))
        {
            var json = System.Text.Json.JsonSerializer.Serialize(new { selected.Name, selected.Points });
            ImGui.SetClipboardText(RoutePlanPrefix + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(json)));
            routePlanMessage = $"Copied \"{selected.Name}\" to the clipboard.";
        }
        ImGui.SameLine();
        if (ImGui.SmallButton("Delete plan (hold Ctrl)") && ImGui.GetIO().KeyCtrl)
        {
            foreach (var key in config.SubmarinePlanAssignments.Where(pair => pair.Value == selected.Name).Select(pair => pair.Key).ToList())
                config.SubmarinePlanAssignments.Remove(key);
            plans.Remove(selected);
            save();
            return;
        }

        var sectors = submarines.Sectors();
        var maps = sectors.GroupBy(sector => sector.Map).OrderBy(group => group.Key).ToList();
        if (maps.Count == 0) return;
        // A plan stays on the map of its first sector.
        if (selected.Points.Count > 0) routePlanMap = sectors.FirstOrDefault(sector => sector.Id == selected.Points[0]).Map;
        if (maps.All(group => group.Key != routePlanMap)) routePlanMap = maps[0].Key;
        ImGui.BeginDisabled(selected.Points.Count > 0);
        ImGui.SetNextItemWidth(200);
        if (ImGui.BeginCombo("Sea##routePlanMap", maps.First(group => group.Key == routePlanMap).First().MapName))
        {
            foreach (var group in maps)
                if (ImGui.Selectable(group.First().MapName, group.Key == routePlanMap)) routePlanMap = group.Key;
            ImGui.EndCombo();
        }
        ImGui.EndDisabled();
        if (selected.Points.Count > 0 && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip("Remove the plan's sectors to pick another sea.");

        if (ImGui.BeginTable("routePlanEditor", 2, ImGuiTableFlags.BordersInnerV))
        {
            ImGui.TableNextColumn();
            ImGui.TextDisabled("Click a sector to add it (up to 5):");
            if (ImGui.BeginChild("routePlanSectors", new Vector2(0, 260)))
            {
                foreach (var sector in maps.First(group => group.Key == routePlanMap).OrderBy(sector => sector.Id))
                {
                    var inPlan = selected.Points.Contains(sector.Id);
                    if (ImGui.Selectable($"[{sector.Letter}] {sector.Name}##sector{sector.Id}", inPlan) && !inPlan && selected.Points.Count < 5)
                    { selected.Points.Add(sector.Id); save(); }
                }
            }
            ImGui.EndChild();
            ImGui.TableNextColumn();
            ImGui.TextDisabled("Route, in order:");
            for (var index = 0; index < selected.Points.Count; index++)
            {
                var sector = sectors.FirstOrDefault(entry => entry.Id == selected.Points[index]);
                ImGui.PushID($"routePoint{index}");
                if (ImGui.SmallButton("Up") && index > 0)
                { (selected.Points[index - 1], selected.Points[index]) = (selected.Points[index], selected.Points[index - 1]); save(); }
                ImGui.SameLine();
                if (ImGui.SmallButton("Down") && index < selected.Points.Count - 1)
                { (selected.Points[index + 1], selected.Points[index]) = (selected.Points[index], selected.Points[index + 1]); save(); }
                ImGui.SameLine();
                var remove = ImGui.SmallButton("Remove");
                ImGui.SameLine();
                ImGui.TextUnformatted($"[{sector.Letter}] {sector.Name}");
                ImGui.PopID();
                if (remove) { selected.Points.RemoveAt(index); save(); break; }
            }
            if (selected.Points.Count == 0) ImGui.TextDisabled("Empty: submersibles using it are redeployed instead.");
            ImGui.EndTable();
        }
    }

    private void DrawSubmarines()
    {
        if (Submarines is not { } submarines) return;
        DrawLootOverview();
        ImGui.TextWrapped("Stand next to the voyage control panel in your free company workshop, or turn on travel below. Each submersible whose voyage is complete has its report collected and is redeployed on the same route; an idle one is redeployed from its previous voyage log. Finished reports are finalized first. Parts at 0% are repaired with the magitek repair materials you carry; if you are short for a submersible, you are asked to skip it or continue anyway. Nothing is bought or re-routed, and too few ceruleum tanks or any unexpected window stops the run. Shift or Stop ends it.");
        var blocked = submarines.AutoRetainerLoaded;
        ImGui.TextColored(blocked ? new Vector4(1, .3f, .3f, 1) : new Vector4(.3f, .85f, .4f, 1),
            blocked ? "AutoRetainer is enabled - disable it to redeploy submarines" : "AutoRetainer - not enabled");
        var borrow = config.BorrowWorkshopSupplies;
        if (ImGui.Checkbox("Borrow repair materials and fuel from Company Chest", ref borrow))
        { config.BorrowWorkshopSupplies = borrow; save(); }
        var includeAirships = config.IncludeAirships;
        ImGui.BeginDisabled(submarines.IsRunning);
        if (ImGui.Checkbox("Include airships", ref includeAirships)) { config.IncludeAirships = includeAirships; save(); }
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Off by default. After the submersibles, the airships at the same panel are collected, repaired and redeployed the same way.");
        var travel = config.SubmarineTravel;
        ImGui.BeginDisabled(submarines.IsRunning);
        if (ImGui.Checkbox("Travel to the workshop (advanced)", ref travel))
        {
            // Turning it on asks first; turning it off never does.
            if (travel) ImGui.OpenPopup("Travel to the workshop?");
            else { config.SubmarineTravel = false; save(); }
        }
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip("Leave this off unless you have registered your free company house paths in Lifestream.\nWithout them, travel teleports you to your estate and stops outside.");
        if (ImGui.BeginPopupModal("Travel to the workshop?", ImGuiWindowFlags.AlwaysAutoResize))
        {
            ImGui.TextUnformatted("Most players should leave this off and start next to the voyage control panel.");
            ImGui.Spacing();
            ImGui.TextUnformatted("Travel only works if, for every character that uses it, you have registered in Lifestream:");
            ImGui.BulletText("House Registration > Free Company House");
            ImGui.BulletText("Path to house: from the plot entrance to the front door");
            ImGui.BulletText("Path to workshop: from inside the front door to the additional chambers door");
            ImGui.Spacing();
            ImGui.TextUnformatted("Without these, you are teleported to your estate and the run stops outside.");
            ImGui.TextUnformatted("It also needs Lifestream and vnavmesh, and costs the normal teleport fee.");
            ImGui.Spacing();
            if (ImGui.Button("Still continue")) { config.SubmarineTravel = true; save(); ImGui.CloseCurrentPopup(); }
            ImGui.SameLine();
            if (ImGui.Button("No, keep it off")) ImGui.CloseCurrentPopup();
            ImGui.EndPopup();
        }
        if (config.SubmarineTravel)
        {
            var lifestream = LifestreamLoaded?.Invoke() == true;
            ImGui.TextColored(lifestream ? new Vector4(.3f, .85f, .4f, 1) : new Vector4(1, .3f, .3f, 1),
                lifestream ? "Requires Lifestream - enabled" : "Requires Lifestream - missing or disabled");
            DrawNavigationRequirement();
            var amber = config.UseAmberHousePath;
            // Shown to Amber members, and to anyone who already has it on so it can be turned off.
            if ((AmberMember?.Invoke() == true || amber) && ImGui.Checkbox("Amber", ref amber)) { config.UseAmberHousePath = amber; save(); }
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("For characters in the Amber free company only. Uses the built-in path to the Amber house (The Goblet) and its workshop, so nothing has to be registered in Lifestream.");
            if (!config.UseAmberHousePath)
                ImGui.TextWrapped("Register a free company house path for each character in Lifestream: Path to house (plot entrance to front door) and Path to workshop (inside to the additional chambers door).");
        }
        var states = submarines.Read(false);
        DrawDeployables(submarines, states);
        DrawAllCharacterSubmarines();
        if (config.IncludeAirships)
            foreach (var ship in submarines.Read(true))
            {
                var state = ship.Returns is not { } at ? "not deployed"
                    : at <= DateTimeOffset.UtcNow ? "voyage complete"
                    : $"returns {at.ToLocalTime():dd/MM HH:mm}";
                ImGui.BulletText($"{ship.Name} (airship): {state}{(ship.NeedsRepair ? " - needs repair" : "")}");
            }
        ImGui.BeginDisabled(!submarines.IsRunning && (blocked || UiBusy || ventures.IsRunning || vendor.IsRunning));
        if (ImGui.Button(submarines.IsRunning ? "Stop##Submarines" : "Redeploy submarines"))
            dispatch(() => { if (submarines.IsRunning) submarines.Stop(); else submarines.Start(); });
        ImGui.EndDisabled();
        ImGui.TextWrapped(submarines.Status);
    }

    private void DrawAllCharacterSubmarines()
    {
        var showAll = config.ShowAllCharacterSubmarines;
        if (ImGui.Checkbox("Show submarines of all my characters", ref showAll)) { config.ShowAllCharacterSubmarines = showAll; save(); }
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("As last seen in each workshop. Visit a character's voyage control panel once to add or refresh it.");
        if (!config.ShowAllCharacterSubmarines) return;
        if (config.SubmarineOverviews.Count == 0) { ImGui.TextDisabled("No fleets saved yet."); return; }
        if (!ImGui.BeginTable("AllSubmarines", 5, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg)) return;
        ImGui.TableSetupColumn("Character"); ImGui.TableSetupColumn("Submersible"); ImGui.TableSetupColumn("Rank");
        ImGui.TableSetupColumn("Status"); ImGui.TableSetupColumn("Route");
        ImGui.TableHeadersRow();
        var now = DateTimeOffset.UtcNow;
        string? forget = null;
        ulong forgetId = 0;
        // Soonest first, so the next fleet to visit is on top.
        foreach (var (contentId, subs) in config.SubmarineOverviews.OrderBy(pair => pair.Value.Min(sub => sub.Returns ?? DateTimeOffset.MinValue)))
        {
            var owner = config.SubmarineOwners.GetValueOrDefault(contentId)
                ?? config.MultiCharacters.FirstOrDefault(character => character.ContentId == contentId)?.Name ?? "Unnamed character";
            foreach (var sub in subs)
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn(); ImGui.TextUnformatted(owner);
                if (ImGui.IsItemHovered()) ImGui.SetTooltip("Right-click to forget this character's saved submarines.");
                if (ImGui.IsItemClicked(ImGuiMouseButton.Right)) { forget = owner; forgetId = contentId; }
                ImGui.TableNextColumn(); ImGui.TextUnformatted(sub.Name);
                ImGui.TableNextColumn(); ImGui.TextUnformatted($"{sub.Rank}");
                ImGui.TableNextColumn();
                if (sub.Returns is not { } back) ImGui.TextDisabled("Not deployed");
                else if (back <= now) ImGui.TextColored(new Vector4(.3f, .85f, .4f, 1), "Voyage complete");
                else
                {
                    var left = back - now;
                    ImGui.TextUnformatted(left.TotalDays >= 1 ? $"{(int)left.TotalDays}d {left.Hours}h" : $"{left.Hours}h {left.Minutes}m");
                    if (ImGui.IsItemHovered()) ImGui.SetTooltip($"Returns {back.ToLocalTime():dd/MM HH:mm}");
                }
                ImGui.TableNextColumn(); ImGui.TextUnformatted(sub.Route);
            }
        }
        ImGui.EndTable();
        if (forget is not null)
        {
            config.SubmarineOverviews.Remove(forgetId);
            config.SubmarineOwners.Remove(forgetId);
            save();
        }
    }

    // The character to finish on, if that option is on: a chosen one, or whoever is logged in when the run starts.
    private MultiCharacter? EndOnCharacter()
    {
        if (!config.MultiCharacterEndOn) return null;
        var id = config.MultiCharacterEndOnId != 0 ? config.MultiCharacterEndOnId : CurrentContentId?.Invoke() ?? 0;
        return config.MultiCharacters.FirstOrDefault(character => character.ContentId == id);
    }

    private void DrawMultiCharacterButton(MultiCharacterRun run, string id)
    {
        ImGui.BeginDisabled(!run.IsRunning && (UiBusy || ventures.IsRunning || vendor.IsRunning));
        if (ImGui.Button((run.IsRunning ? "Stop multi char sequence" : "Run multi char sequence") + id))
            dispatch(() => { if (run.IsRunning) run.Stop(); else run.Start(config.MultiCharacters.ToList(), DateTimeOffset.UtcNow, EndOnCharacter()); });
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip(run.Status);
    }

    private void DrawMultiCharacters()
    {
        if (MultiCharacters is not { } run) return;
        var enabled = config.MultiCharacterEnabled;
        ImGui.BeginDisabled(run.IsRunning);
        if (ImGui.Checkbox("Multi-character runs", ref enabled)) { config.MultiCharacterEnabled = enabled; save(); }
        ImGui.EndDisabled();
        var lifestream = LifestreamLoaded?.Invoke() == true;
        ImGui.TextColored(lifestream ? new Vector4(.3f, .85f, .4f, 1) : new Vector4(1, .3f, .3f, 1),
            lifestream ? "Requires Lifestream - enabled" : "Requires Lifestream - missing or disabled");
        if (!config.MultiCharacterEnabled && !run.IsRunning) return;
        ImGui.TextWrapped("Log into each character once to list it, then tick the ones to include. Without the teleport option below, park each one within reach of a summoning bell; a character without a bell in reach is skipped. Each runs your selected automation steps, or all of them if none are selected. TT card selling is not run. Shift or Stop ends the run, but a login Lifestream has already started still finishes. Unattended character switching is easy to recognise as automation; use it at your own risk.");
        ImGui.BeginDisabled(run.IsRunning);
        var multiSubs = config.MultiCharacterSubmarines;
        if (ImGui.Checkbox("Also redeploy submarines on each character", ref multiSubs)) { config.MultiCharacterSubmarines = multiSubs; save(); }
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Off by default. After the retainer steps, runs Redeploy submarines on that character (with your submarine settings, including Travel to the workshop) when any of its saved submersibles is back or none are known yet.");
        var travel = config.MultiCharacterTeleport;
        if (ImGui.Checkbox("Teleport to a bell when none is in reach", ref travel)) { config.MultiCharacterTeleport = travel; save(); }
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Off by default. A bell visible nearby is walked to first. Otherwise it costs the normal teleport fee, needs that city's aetheryte and aethernet unlocked, and uses vnavmesh to walk. Ul'dah and Gridania also use Lifestream for the aethernet hop. My own estate and Free company estate teleport there with Lifestream and use a bell outside the house. Amber's workshop walks the built-in Amber path into the workshop and uses its bell. Each falls back in turn: Amber's workshop, free company estate, own estate, then Limsa Lominsa.");
        if (config.MultiCharacterTeleport)
        {
            // Amber's workshop is only offered to Amber members (or kept visible while it is the current choice).
            var showAmber = AmberMember?.Invoke() == true || config.MultiCharacterCity == MultiCharacterCity.FreeCompanyWorkshop;
            var options = new List<(MultiCharacterCity City, string Name)>
            {
                (MultiCharacterCity.Uldah, "Ul'dah"), (MultiCharacterCity.Gridania, "Gridania"), (MultiCharacterCity.LimsaLominsa, "Limsa Lominsa"),
                (MultiCharacterCity.OwnEstate, "My own estate (bell outside)"), (MultiCharacterCity.FreeCompanyEstate, "Free company estate (bell outside)"),
            };
            if (showAmber) options.Add((MultiCharacterCity.FreeCompanyWorkshop, "Amber's workshop"));
            ImGui.SetNextItemWidth(220);
            if (ImGui.BeginCombo("Destination##MultiCharacter", options.FirstOrDefault(option => option.City == config.MultiCharacterCity).Name ?? "Ul'dah"))
            {
                foreach (var option in options)
                    if (ImGui.Selectable(option.Name, option.City == config.MultiCharacterCity)) { config.MultiCharacterCity = option.City; save(); }
                ImGui.EndCombo();
            }
            DrawNavigationRequirement();
        }
        var endOn = config.MultiCharacterEndOn;
        if (ImGui.Checkbox("Log into a character when finished", ref endOn)) { config.MultiCharacterEndOn = endOn; save(); }
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Off by default. After the last character, log into this one. Nothing is run on it unless it is also ticked.");
        if (config.MultiCharacterEndOn)
        {
            var chosen = config.MultiCharacters.FirstOrDefault(character => character.ContentId == config.MultiCharacterEndOnId);
            ImGui.SetNextItemWidth(220);
            if (ImGui.BeginCombo("Finish on##MultiCharacter", chosen is null ? "The character I started on" : $"{chosen.Name}@{chosen.World}"))
            {
                if (ImGui.Selectable("The character I started on", config.MultiCharacterEndOnId == 0)) { config.MultiCharacterEndOnId = 0; save(); }
                foreach (var character in config.MultiCharacters)
                    if (ImGui.Selectable($"{character.Name}@{character.World}##end{character.ContentId}", character.ContentId == config.MultiCharacterEndOnId))
                    { config.MultiCharacterEndOnId = character.ContentId; save(); }
                ImGui.EndCombo();
            }
        }
        MultiCharacter? remove = null;
        foreach (var character in config.MultiCharacters)
        {
            var included = character.Included;
            if (ImGui.Checkbox($"{character.Name}@{character.World}##multi{character.ContentId}", ref included)) { character.Included = included; save(); }
            ImGui.SameLine();
            if (ImGui.SmallButton($"Remove##multi{character.ContentId}")) remove = character;
        }
        if (remove is not null) { config.MultiCharacters.Remove(remove); save(); }
        ImGui.EndDisabled();
        DrawMultiCharacterButton(run, "##MultiCharacter");
        ImGui.TextWrapped(run.Status);
    }

    private void DrawAutomation()
    {
        ImGui.TextWrapped("Optional automatic steps at an idle retainer picker. Selected steps run in the order shown. Hold Shift during a bell interaction to stop the current sequence or venture cycle; automatic runs stay stopped until you leave the bell. Manual pricing and listing take priority; no automatic run takes over a busy controller.");
        var busy = UiBusy || ventures.IsRunning || vendor.IsRunning;
        ImGui.BeginDisabled(busy);
        var autoDesynthesis = config.AutoDesynthesis;
        if (ImGui.Checkbox("Auto Desynthesis", ref autoDesynthesis)) { config.AutoDesynthesis = autoDesynthesis; save(); }
        ImGui.TextWrapped("On by default; it only does anything when an item on your desynthesis list is carried. After the venture steps and before listing, leaves the bell, desynthesizes the items on your desynthesis list using its settings, then opens the same bell again.");
        var sellWhitelist = config.AutoSellWhitelist;
        if (ImGui.Checkbox("Sell whitelisted items at the end of a sequence", ref sellWhitelist)) { config.AutoSellWhitelist = sellWhitelist; save(); }
        ImGui.TextWrapped("Sells carried items on your retainer sale whitelist to the NPC during the last retainer visit of the listing update and reports the gil. Without an update visit, one retainer is opened for it. Salvaged and Extravagant Salvaged accessories are on the whitelist by default. NPC sales cannot be undone.");
        var autoVentures = config.AutoRunVentures;
        if (ImGui.Checkbox("Auto collect venture rewards", ref autoVentures))
        { config.AutoRunVentures = autoVentures; save(); }
        ImGui.TextWrapped("Collect completed rewards using your Ventures settings. Enable Auto reassign ventures to send retainers back out.");
        var assign = config.AutoReassignVentures;
        if (ImGui.Checkbox("Auto reassign ventures", ref assign)) { config.AutoReassignVentures = assign; save(); }
        var list = config.AutoListNewItems;
        if (ImGui.Checkbox("Auto list new items", ref list)) { config.AutoListNewItems = list; save(); }
        var reprice = config.AutoUpdateExistingListings;
        if (ImGui.Checkbox("Auto update existing listings", ref reprice)) { config.AutoUpdateExistingListings = reprice; save(); }
        var shiftStop = config.ShiftStopsAutomation;
        if (ImGui.Checkbox("Hold Shift to stop automation", ref shiftStop)) { config.ShiftStopsAutomation = shiftStop; save(); }
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Enabled by default. Holding either Shift key during a summoning-bell interaction stops an active full sequence or standalone venture cycle, including dialogue and venture result/assignment windows. It will not restart automatically during the same bell visit. Saved step settings are unchanged.");
        var full = config.AutoRunFullSequence;
        if (ImGui.Checkbox("Automatically run the full sequence", ref full))
        { config.AutoRunFullSequence = full; save(); }
        ImGui.TextWrapped("Collect and reassign each retainer in one visit -> list eligible new items across retainers -> update existing listings. Full sequence overrides the individual toggles and runs all four steps.");
        ImGui.TextWrapped("Listing uses Exceptions, gear protections, quantity settings and available selling slots. Review these before enabling. Run ventures must be enabled when collection or reassignment is selected. Manual Auto update runs this same full sequence once without enabling automatic runs.");
        ImGui.EndDisabled();
        if (automation.AutoRetainerLoaded)
            ImGui.TextWrapped("Blocked: AutoRetainer is active (busy, multi mode, or Retainer Sense on). Pause it before using Retainer Pricer automation so both plugins do not control the retainer UI.");
        ImGui.TextWrapped("Runs once per picker visit. Stop cancels the remaining sequence; submitted changes stay applied. Close and reopen the picker for another automatic attempt.");
        ImGui.TextWrapped(automation.Status);
        ImGui.Separator();
        DrawMultiCharacters();
        ImGui.Separator();
        var sellCards = config.AutoSellTTCards;
        if (ImGui.Checkbox("Auto sell TT cards", ref sellCards)) { config.AutoSellTTCards = sellCards; save(); }
        ImGui.SameLine();
        ImGui.BeginDisabled(UiBusy || ventures.IsRunning || vendor.IsRunning);
        if (ImGui.Button("Run now##TTCards")) dispatch(ttCards.Start);
        ImGui.EndDisabled();
        if (ttCards.IsRunning && ImGui.Button("Stop TT card sale")) dispatch(() => ttCards.Stop());
        ImGui.TextWrapped("When enabled, runs after a successful full sequence. Teleports to the Gold Saucer, then uses vnavmesh to walk to the Triple Triad Trader and exchange registered duplicate cards in carried bags for MGP. Unregistered cards and Exceptions are kept. Requires Gold Saucer access.");
        DrawNavigationRequirement();
        ImGui.TextWrapped(ttCards.Status);
        ImGui.Separator();
        ImGui.TextUnformatted("Buy retainer job item - Modern Vocation (40 Ventures)");
        ImGui.SameLine();
        ImGui.BeginDisabled(!jobPurchase.IsRunning && (UiBusy || ventures.IsRunning || vendor.IsRunning));
        if (ImGui.Button(jobPurchase.IsRunning ? "Stop##ModernVocation" : "Start##ModernVocation"))
            dispatch(() => { if (jobPurchase.IsRunning) jobPurchase.Stop(); else jobPurchase.Start(); });
        ImGui.EndDisabled();
        ImGui.TextWrapped("Buys one copy from Frydwyb. Requires Limsa Lominsa teleport and 40 Ventures. English menus only. Does not change your retainer's job.");
        DrawNavigationRequirement();
        ImGui.TextWrapped(jobPurchase.Status);
        if (jobPurchase.MissingNavigationPopup)
        {
            ImGui.OpenPopup("vnavmesh required");
            jobPurchase.MissingNavigationPopup = false;
        }
        if (ImGui.BeginPopupModal("vnavmesh required", ImGuiWindowFlags.AlwaysAutoResize))
        {
            ImGui.TextUnformatted("Install and enable vnavmesh in Dalamud before starting this trip.");
            ImGui.TextUnformatted("Once it is enabled, close this popup and press Start again.");
            if (ImGui.Button("OK##MissingVnavmesh")) ImGui.CloseCurrentPopup();
            ImGui.EndPopup();
        }

    }

    private void DrawNavigationRequirement()
    {
        bool loaded = jobPurchase.NavigationLoaded;
        ImGui.TextColored(loaded ? new Vector4(.3f, .85f, .4f, 1) : new Vector4(1, .3f, .3f, 1),
            loaded ? "Requires vnavmesh - enabled" : "Requires vnavmesh - missing or disabled");
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Checks whether vnavmesh is loaded. Navigation mesh readiness is checked after arrival.");
    }

    private void DrawVentures()
    {
        ImGui.TextWrapped("Run a venture cycle from the retainer picker at a summoning bell. Use the manual start button, or enable automatic cycles below. Automatic triggers are configured separately in Automation.");
        var busy = UiBusy || vendor.IsRunning || ventures.IsRunning;
        ImGui.BeginDisabled(busy);
        var runVentures = config.RunVentures;
        if (ImGui.Checkbox("Run ventures", ref runVentures))
        { config.RunVentures = runVentures; save(); }
        ImGui.EndDisabled();
        ImGui.TextDisabled("Turn this on to enable the venture cycle button.");

        ImGui.BeginDisabled(busy);
        var assignIdle = config.AssignQuickExplorationWhenIdle;
        if (ImGui.Checkbox("Assign the selected venture when a retainer is idle", ref assignIdle))
        { config.AssignQuickExplorationWhenIdle = assignIdle; save(); }
        var repeatCompleted = config.RepeatCompletedVentures;
        if (ImGui.Checkbox("Repeat a completed venture", ref repeatCompleted))
        { config.RepeatCompletedVentures = repeatCompleted; save(); }
        ImGui.EndDisabled();
        ImGui.TextDisabled("Each retainer defaults to Quick Exploration. Choose an available item venture in the table to use that instead. When repeat is off, completed ventures are collected before the selected venture is assigned.");

        ImGui.Separator();
        ImGui.TextUnformatted("Retainer venture jobs");
        ImGui.TextDisabled("Jobs are detected automatically from the game. Use a dropdown to override a retainer if detection is unavailable or incorrect; overrides are saved per retainer.");
        ImGui.TextDisabled("Available ventures are generated from each retainer's job and level, with gathering tasks limited to items recorded in your Gathering Log. Open the retainer picker at a summoning bell to load your roster; no venture menu navigation is needed.");
        ImGui.BeginDisabled(busy);
        if (ImGui.Button("Refresh available ventures"))
            dispatch(() =>
            {
                ventures.RefreshVentureOptions(out _);
            });
        ImGui.EndDisabled();
        ImGui.TextWrapped(ventures.VentureOptionsStatus);
        if (!ventures.TryGetRetainerRoster(out var roster))
        {
            ImGui.TextDisabled("Open the retainer picker at a summoning bell to load your retainer list.");
        }
        else if (ImGui.BeginTable("##retainerVentureJobs", 3,
                     ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.Resizable,
                     new Vector2(0, Math.Max(160, ImGui.GetContentRegionAvail().Y - 125))))
        {
            ImGui.TableSetupColumn("Retainer", ImGuiTableColumnFlags.WidthStretch, 1);
            ImGui.TableSetupColumn("Venture job", ImGuiTableColumnFlags.WidthFixed, 220);
            ImGui.TableSetupColumn("Which Venture?", ImGuiTableColumnFlags.WidthStretch, 2);
            ImGui.TableHeadersRow();
            foreach (var retainer in roster)
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.TextUnformatted(retainer.Name);
                ImGui.TableNextColumn();

                var detected = RetainerVentureJobExtensions.DetectFromClassJobId(retainer.ClassJobId);
                var hasOverride = config.RetainerVentureJobOverrides.TryGetValue(retainer.RetainerId, out var overrideJob);
                var selectedJob = hasOverride ? overrideJob : RetainerVentureJob.Auto;
                var preview = hasOverride
                    ? $"{overrideJob.DisplayName()} (manual)"
                    : detected == RetainerVentureJob.Auto
                        ? "Auto-detect (unknown)"
                        : $"Auto-detect ({detected.DisplayName()})";
                ImGui.SetNextItemWidth(-1);
                if (ImGui.BeginCombo($"##ventureJob_{retainer.RetainerId}", preview))
                {
                    DrawRetainerVentureJobOption(retainer.RetainerId, RetainerVentureJob.Auto,
                        detected == RetainerVentureJob.Auto ? "Auto-detect (unknown)" : $"Auto-detect ({detected.DisplayName()})",
                        selectedJob == RetainerVentureJob.Auto);
                    DrawRetainerVentureJobOption(retainer.RetainerId, RetainerVentureJob.Combat, "Combat", selectedJob == RetainerVentureJob.Combat);
                    DrawRetainerVentureJobOption(retainer.RetainerId, RetainerVentureJob.Miner, "Miner", selectedJob == RetainerVentureJob.Miner);
                    DrawRetainerVentureJobOption(retainer.RetainerId, RetainerVentureJob.Botanist, "Botanist", selectedJob == RetainerVentureJob.Botanist);
                    DrawRetainerVentureJobOption(retainer.RetainerId, RetainerVentureJob.Fisher, "Fisher", selectedJob == RetainerVentureJob.Fisher);
                    ImGui.EndCombo();
                }

                var ventureJob = selectedJob == RetainerVentureJob.Auto ? detected : selectedJob;
                var options = ventures.GetVentureOptions(retainer, ventureJob);
                var selectedTaskId = config.RetainerVentureTaskOverrides.TryGetValue(retainer.RetainerId, out var taskOverride)
                    ? taskOverride
                    : RetainerVentureIds.QuickExploration;
                var selectedOption = options.FirstOrDefault(option => option.TaskId == selectedTaskId);
                var venturePreview = selectedOption is null
                    ? selectedTaskId == RetainerVentureIds.QuickExploration
                        ? "Quick Exploration (default)"
                        : $"Unavailable venture (#{selectedTaskId})"
                    : FormatVentureOption(selectedOption);
                ImGui.TableNextColumn();
                ImGui.BeginDisabled(busy);
                ImGui.SetNextItemWidth(-1);
                var ventureSearch = ventureSearches.GetValueOrDefault(retainer.RetainerId, string.Empty);
                if (ImGui.InputTextWithHint($"##ventureSearch_{retainer.RetainerId}", "Type an item or venture name...", ref ventureSearch, 128))
                    ventureSearches[retainer.RetainerId] = ventureSearch;
                var ventureFilter = ventureSearch.Trim();
                ImGui.SetNextItemWidth(-1);
                if (ImGui.BeginCombo($"##ventureTask_{retainer.RetainerId}", venturePreview))
                {
                    var quickMatches = "Quick Exploration".Contains(ventureFilter, StringComparison.CurrentCultureIgnoreCase);
                    if (quickMatches)
                        DrawRetainerVentureTaskOption(retainer.RetainerId, RetainerVentureIds.QuickExploration,
                            "Quick Exploration (default)", selectedTaskId == RetainerVentureIds.QuickExploration);
                    var matchingOptions = options.Where(option => option.TaskId != RetainerVentureIds.QuickExploration &&
                        option.Name.Contains(ventureFilter, StringComparison.CurrentCultureIgnoreCase)).ToList();
                    if (!quickMatches && matchingOptions.Count == 0)
                        ImGui.TextDisabled("No available ventures match this name.");
                    foreach (var option in matchingOptions)
                        DrawRetainerVentureTaskOption(retainer.RetainerId, option.TaskId,
                            FormatVentureOption(option), option.TaskId == selectedTaskId);
                    ImGui.EndCombo();
                }
                ImGui.EndDisabled();
            }
            ImGui.EndTable();
        }

        ImGui.Separator();

        ImGui.BeginDisabled(UiBusy || ventures.IsRunning || vendor.IsRunning || !config.RunVentures);
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.12f, 0.48f, 0.2f, 1));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.16f, 0.58f, 0.25f, 1));
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(0.09f, 0.4f, 0.16f, 1));
        if (ImGui.Button(ventures.IsRunning ? "Venture cycle running..." : "Start venture cycle"))
            dispatch(ventures.Start);
        ImGui.PopStyleColor(3);
        ImGui.EndDisabled();
        if (ventures.IsRunning)
        {
            ImGui.SameLine();
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.68f, 0.12f, 0.12f, 1));
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.82f, 0.18f, 0.18f, 1));
            ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(0.55f, 0.08f, 0.08f, 1));
            if (ImGui.Button("Stop venture cycle")) dispatch(() => ventures.Cancel());
            ImGui.PopStyleColor(3);
        }
        ImGui.TextWrapped(ventures.Status);
        ImGui.TextDisabled("Start only while the retainer picker is open. The cycle skips unavailable retainers and retainers with an ongoing venture. If it cannot verify a menu or retainer, it stops and leaves the current game window open.");
    }

    private void DrawRetainerVentureJobOption(ulong retainerId, RetainerVentureJob job, string label, bool selected)
    {
        if (ImGui.Selectable(label, selected))
        {
            if (job == RetainerVentureJob.Auto)
                config.RetainerVentureJobOverrides.Remove(retainerId);
            else
                config.RetainerVentureJobOverrides[retainerId] = job;
            config.RetainerVentureTaskOverrides.Remove(retainerId);
            save();
        }
        if (selected) ImGui.SetItemDefaultFocus();
    }

    private void DrawRetainerVentureTaskOption(ulong retainerId, uint taskId, string label, bool selected)
    {
        if (ImGui.Selectable(label, selected))
        {
            if (taskId == RetainerVentureIds.QuickExploration)
                config.RetainerVentureTaskOverrides.Remove(retainerId);
            else
                config.RetainerVentureTaskOverrides[retainerId] = taskId;
            save();
        }
        if (selected) ImGui.SetItemDefaultFocus();
    }

    private static string FormatVentureOption(RetainerVentureOption option)
    {
        var duration = option.DurationMinutes == 1080 ? "18h" : $"{option.DurationMinutes / 60}h";
        return $"{option.Name} · Lv {option.RetainerLevel} · {duration}";
    }

    internal string ItemName(uint id) => itemChoices.FirstOrDefault(item => item.ItemId == id)?.Name ?? $"Item #{id}";

    // Last login, or when the plugin loaded if you were already logged in.
    public DateTimeOffset SessionStartedAt { get; set; } = DateTimeOffset.Now;
    private string salesFilter = string.Empty;
    private string dashboardFilter = string.Empty;
    private static readonly string[] SalesPeriods = ["Today", "Last 7 days", "Last 30 days", "All time", "This session", "Custom range"];

    // A header row whose cells can carry a tooltip, for the columns that need an explanation.
    private static void HeaderRowWithTips(string[] names, string?[] tips)
    {
        ImGui.TableNextRow(ImGuiTableRowFlags.Headers);
        for (var column = 0; column < names.Length; column++)
        {
            ImGui.TableSetColumnIndex(column);
            ImGui.TableHeader(names[column]);
            if (tips[column] is { } tip && ImGui.IsItemHovered()) ImGui.SetTooltip(tip);
        }
    }

    private const string GilTip = "Gil you received after market tax.";
    private const string AverageTip = "Average listed price per unit before market tax, so it is higher than Gil divided by Units.";

    private Task<SalesVerifier.Result>? salesCheck;
    private SalesVerifier.Result? salesCheckResult;

    private void DrawSalesVerification(IReadOnlyList<RetainerSaleRecord> all)
    {
        ImGui.SameLine();
        var running = salesCheck is { IsCompleted: false };
        ImGui.BeginDisabled(running);
        if (ImGui.Button(running ? "Checking Universalis..." : "Check against Universalis"))
        {
            salesCheckResult = null;
            salesCheck = SalesVerifier.CheckAsync(all.ToList(), TimeSpan.FromDays(30), CancellationToken.None);
        }
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Compares your recorded sales from the last 30 days with Universalis sale history (item, quality, quantity, buyer and time). Finds sales recorded more often than they happened, for example under two retainers. Sales Universalis does not know are left alone. Nothing is removed until you confirm.");
        if (salesCheck is { IsCompleted: true } done)
        {
            salesCheckResult = done.IsCompletedSuccessfully ? done.Result : new SalesVerifier.Result([], 0, 0, done.Exception?.GetBaseException().Message);
            salesCheck = null;
        }
        if (salesCheckResult is not { } result) return;
        if (result.Error is { } error) ImGui.TextColored(new Vector4(1f, 0.4f, 0.35f, 1f), error);
        if (result.Extras.Count == 0)
        {
            ImGui.TextDisabled($"Universalis check: {result.Confirmed:N0} of {result.Checked:N0} recorded sales confirmed; no duplicates found.");
            return;
        }
        var extraGil = result.Extras.Sum(sale => (long)sale.NetGil);
        ImGui.TextColored(new Vector4(1f, 0.82f, 0.25f, 1f),
            $"Universalis check: {result.Extras.Count:N0} sale(s) recorded more often than Universalis shows ({extraGil:N0} gil). {result.Confirmed:N0} of {result.Checked:N0} recorded sales confirmed.");
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(string.Join("\n", result.Extras.Take(30).Select(sale =>
                $"{ItemName(sale.ItemId)} x{sale.Quantity} · {sale.NetGil:N0} gil · {sale.Buyer} · {sale.RetainerName} · {sale.SoldAt?.ToLocalTime():dd-MM HH:mm}")));
        ImGui.SameLine();
        if (ImGui.Button("Remove duplicates")) ImGui.OpenPopup("##confirmSalesDuplicates");
        ImGui.SameLine();
        if (ImGui.Button("Dismiss##salesCheck")) salesCheckResult = null;
        if (ImGui.BeginPopup("##confirmSalesDuplicates"))
        {
            ImGui.TextUnformatted($"Remove {result.Extras.Count:N0} duplicate sale(s) worth {extraGil:N0} gil?");
            if (ImGui.Button("Remove"))
            {
                foreach (var sale in result.Extras) controller.DeleteSale(sale);
                salesCheckResult = null;
                ImGui.CloseCurrentPopup();
            }
            ImGui.SameLine();
            if (ImGui.Button("Cancel##salesDuplicates")) ImGui.CloseCurrentPopup();
            ImGui.EndPopup();
        }
    }

    private void DrawSalesProfit(IReadOnlyList<RetainerSaleRecord> sales)
    {
        if (!ImGui.CollapsingHeader("Profit")) return;
        ImGui.TextWrapped("Profit = gil received after tax minus units sold times the cost per unit. Cost starts from the Strife sheet prices; edit it per item. Items without a cost are left out (set one to include them).");
        config.ItemCostPrices ??= new();
        ImGui.BeginDisabled(config.ItemCostPrices.Count == 0);
        if (ImGui.Button("Reset costs to defaults##profitReset")) { config.ItemCostPrices.Clear(); save(); }
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip("Removes every cost you edited and goes back to the Strife sheet prices. Items without a sheet price are left out again.");
        var rows = sales.GroupBy(sale => sale.ItemId)
            .Select(group =>
            {
                var name = ItemName(group.Key);
                var cost = PartProfitPolicy.CostFor(config.ItemCostPrices, group.Key, name);
                return (Id: group.Key, Name: name, Units: group.Sum(sale => (long)sale.Quantity), Gil: group.Sum(sale => (long)sale.NetGil),
                    Cost: cost, Retainers: string.Join(", ", group.Select(sale => sale.RetainerName).Distinct()));
            })
            .Where(row => row.Cost > 0)
            .OrderByDescending(row => row.Gil - row.Units * row.Cost)
            .ToList();
        if (rows.Count == 0) { ImGui.TextDisabled("No sold items have a cost set."); return; }
        if (!ImGui.BeginTable("SalesProfit", 7, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg)) return;
        ImGui.TableSetupColumn("Item"); ImGui.TableSetupColumn("Units"); ImGui.TableSetupColumn("Gil");
        ImGui.TableSetupColumn("Average per unit"); ImGui.TableSetupColumn("Cost per unit"); ImGui.TableSetupColumn("Total cost"); ImGui.TableSetupColumn("Profit");
        HeaderRowWithTips(["Item", "Units", "Gil", "Average per unit", "Cost per unit", "Total cost", "Profit"],
            [null, null, GilTip, AverageTip, null, null, "Gil after tax minus total cost."]);
        long totalGil = 0, totalProfit = 0;
        foreach (var row in rows)
        {
            var profit = row.Gil - row.Units * row.Cost;
            totalGil += row.Gil; totalProfit += profit;
            ImGui.TableNextRow();
            ImGui.TableNextColumn(); ImGui.TextUnformatted(row.Name);
            ImGui.TableNextColumn(); ImGui.TextUnformatted($"{row.Units:N0}");
            ImGui.TableNextColumn(); ImGui.TextUnformatted($"{row.Gil:N0}");
            ImGui.TableNextColumn(); ImGui.TextUnformatted(row.Units == 0 ? "-" : $"{row.Gil / row.Units:N0}");
            ImGui.TableNextColumn();
            var edit = row.Cost;
            ImGui.SetNextItemWidth(-1);
            if (ImGui.InputInt($"##cost{row.Id}", ref edit, 0, 0))
            {
                config.ItemCostPrices[row.Id] = Math.Max(0, edit);
                save();
            }
            ImGui.TableNextColumn(); ImGui.TextUnformatted($"{row.Units * row.Cost:N0}");
            ImGui.TableNextColumn();
            ImGui.TextColored(profit >= 0 ? new Vector4(0.15f, 0.9f, 0.25f, 1f) : new Vector4(1f, 0.35f, 0.3f, 1f), $"{profit:N0}");
        }
        ImGui.TableNextRow();
        ImGui.TableNextColumn(); ImGui.TextUnformatted("Total");
        ImGui.TableNextColumn(); ImGui.TextUnformatted($"{rows.Sum(row => row.Units):N0}");
        ImGui.TableNextColumn(); ImGui.TextUnformatted($"{totalGil:N0}");
        ImGui.TableNextColumn(); ImGui.TableNextColumn();
        ImGui.TableNextColumn(); ImGui.TextUnformatted($"{totalGil - totalProfit:N0}");
        ImGui.TableNextColumn();
        ImGui.TextColored(totalProfit >= 0 ? new Vector4(0.15f, 0.9f, 0.25f, 1f) : new Vector4(1f, 0.35f, 0.3f, 1f), $"{totalProfit:N0}");
        ImGui.EndTable();
    }

    private string OwnerOf(RetainerSaleRecord sale) =>
        config.RetainerOwners.TryGetValue(sale.RetainerId, out var owner) ? owner : "Unknown character";

    private ItemChoice[]? stockParts;
    private ItemChoice[] StrifeParts => stockParts ??= itemChoices
        .Where(item => PartProfitPolicy.DefaultCosts.ContainsKey(item.Name) && controller.IsPart(item.ItemId))
        .OrderBy(item => item.Name).ToArray();
    private ulong stockOwner;
    private DateTimeOffset stockRefresh;
    private Dictionary<uint, long>? liveStockBags;
    private void DrawPartStock()
    {
        if (!ImGui.CollapsingHeader("Items left##StrifeSales")) return;
        var owner = CurrentContentId?.Invoke() ?? 0;
        var now = DateTimeOffset.UtcNow;
        if (owner != stockOwner || now >= stockRefresh)
        {
            liveStockBags = owner == 0 ? null : controller.LiveBags();
            stockOwner = owner;
            stockRefresh = now.AddSeconds(1);
        }
        var records = config.StrifeStock;
        var range = config.SalesRange ??= new();
        var choice = range.FilterFor(owner, config.ListCharacters.GetValueOrDefault(owner));
        var stockFilter = choice.StockCharacter; // 0 follows login, MaxValue combines saved characters.
        if (stockFilter != ulong.MaxValue && !records.ContainsKey(stockFilter)) stockFilter = 0;
        string Label(ulong id) => id switch
        {
            0 => "Current character",
            ulong.MaxValue => "All characters combined",
            _ => records[id].Name
        };
        if (BeginCharacterCombo("Character##stock", Label(stockFilter)))
        {
            foreach (var id in records.Keys.Where(k => records[k].Name.Length > 0).OrderBy(Label).Prepend(ulong.MaxValue).Prepend(0UL))
                if (ImGui.Selectable(Label(id), stockFilter == id)) { choice.StockCharacter = stockFilter = id; range.Remember(owner, choice); save(); }
            EndCharacterCombo();
        }
        var selected = stockFilter == 0 ? owner : stockFilter;
        var rows = records.Where(p => selected == ulong.MaxValue || p.Key == selected).ToDictionary(p => p.Key, p => p.Value);
        if (owner != 0 && (selected == owner || selected == ulong.MaxValue))
            rows[owner] = new CharacterPartStock
            {
                Name = "Current character", Bags = liveStockBags ?? records.GetValueOrDefault(owner)?.Bags,
                BagsAt = records.GetValueOrDefault(owner)?.BagsAt ?? default,
                RosterSize = records.GetValueOrDefault(owner)?.RosterSize,
                Retainers = records.GetValueOrDefault(owner)?.Retainers ?? []
            };
        var bags = CharacterPartStock.SumBags(rows.Values);
        var snapshots = rows.Values.SelectMany(c => c.Retainers.Values).ToList();
        var stored = snapshots.Count(snapshot => snapshot.StoredParts != null);
        var partial = rows.Count == 0 || rows.Values.Any(c => c.Bags == null || c.RosterSize != c.Retainers.Count)
            || stored != snapshots.Count;
        ImGui.TextWrapped("All seven Strife parts are shown, including those at 0. Bell refresh updates the logged-in character only.");
        static string Stamp(DateTimeOffset time) => time == default ? "unknown" : time.LocalDateTime.ToString("g");
        foreach (var (id, row) in rows)
        {
            var name = records.GetValueOrDefault(id)?.Name;
            var bagTime = id == owner && liveStockBags != null ? "live" : Stamp(row.BagsAt);
            var oldest = row.Retainers.Values.Select(r => r.StorageAt is { } time && time < r.RefreshedAt ? time : r.RefreshedAt).DefaultIfEmpty().Min();
            ImGui.TextWrapped($"{(string.IsNullOrEmpty(name) ? row.Name : name)} · Bags {bagTime} · Retainers {row.Retainers.Count}/{row.RosterSize?.ToString() ?? "?"} · Oldest {Stamp(oldest)}");
        }
        if (partial) ImGui.TextWrapped("Partial totals. Refresh at the bell on each character to fill missing counts.");
        ImGui.BeginDisabled(UiBusy || controller.Busy || owner == 0 || (selected != owner && selected != ulong.MaxValue));
        if (ImGui.Button("Refresh retainer stock##StrifeSales"))
        {
            controller.SnapshotAllRetainerListings();
            stockRefresh = default;
        }
        ImGui.EndDisabled();
        if (!ImGui.BeginTable("##PartStock", 5, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.Resizable)) return;
        ImGui.TableSetupColumn("Submarine part", ImGuiTableColumnFlags.WidthStretch, 3f);
        ImGui.TableSetupColumn("Bags");
        ImGui.TableSetupColumn("Retainers");
        ImGui.TableSetupColumn("Listed");
        ImGui.TableSetupColumn(partial ? "Known total" : "Items left");
        ImGui.TableHeadersRow();
        foreach (var part in StrifeParts)
        {
            var counts = PartStock.Count(part.ItemId, bags, snapshots);
            ImGui.TableNextRow();
            ImGui.TableNextColumn(); ImGui.TextUnformatted(part.Name);
            ImGui.TableNextColumn(); ImGui.TextUnformatted(bags == null ? "-" : $"{counts.Bags:N0}");
            ImGui.TableNextColumn(); ImGui.TextUnformatted(stored == 0 ? "-" : $"{counts.Storage:N0}");
            ImGui.TableNextColumn(); ImGui.TextUnformatted(snapshots.Count == 0 ? "-" : $"{counts.Listed:N0}");
            ImGui.TableNextColumn(); ImGui.TextUnformatted(bags == null && snapshots.Count == 0 ? "-" : $"{counts.Total:N0}");
        }
        ImGui.EndTable();
        ImGui.Separator();
    }

    private void DrawSales()
    {
        ImGui.TextWrapped("Sales are detected when a retainer is visited: a listing that is gone while the retainer's gil went up by at least its after-tax value counts as sold. Gil is after market tax. Sales between two visits share one detection time, and gil you withdraw from a retainer in between can hide sales.");
        var all = controller.SalesHistory;
        if (all.Count == 0 && config.StrifeMatchPricing) DrawPartStock();
        if (all.Count == 0) { ImGui.TextDisabled("No sales recorded yet. Each retainer's first visit only records its listings and gil; sales show up from the next visit once something has sold."); return; }
        ImGui.SetNextItemWidth(160);
        var range = config.SalesRange ??= new();
        var salesPeriod = range.Selected(SalesPeriods.Length);
        if (ImGui.Combo("Period", ref salesPeriod, SalesPeriods, SalesPeriods.Length))
        {
            range.Period = salesPeriod;
            save();
        }
        // Only offered once retainers of more than one character are known.
        var characters = all.Select(OwnerOf).Distinct().Order().ToList();
        // The saved choice is kept even when it cannot be shown right now, so it comes back once its sales are there again.
        var loggedIn = CurrentContentId?.Invoke() ?? 0;
        var filter = range.FilterFor(loggedIn, config.ListCharacters.GetValueOrDefault(loggedIn));
        var salesCharacter = filter.Character ?? "";
        var salesRetainer = filter.Retainer ?? "";
        SalesFilters.ValidateOwner(characters, ref salesCharacter, ref salesRetainer);
        void ChooseSales(string character, string retainer)
        {
            filter.Character = salesCharacter = character;
            filter.Retainer = salesRetainer = retainer;
            range.Remember(loggedIn, filter);
            save();
        }
        if (characters.Count > 1)
        {
            ImGui.SameLine();
            ImGui.SetNextItemWidth(220);
            if (BeginCharacterCombo("Character##salesCharacter", salesCharacter.Length == 0 ? "All characters" : salesCharacter))
            {
                if (ImGui.Selectable("All characters", salesCharacter.Length == 0)) { ChooseSales("", ""); }
                foreach (var name in characters)
                    if (ImGui.Selectable(name, name == salesCharacter)) { ChooseSales(name, ""); }
                EndCharacterCombo();
            }
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("A retainer is linked to its character when that character is logged in. Sales of retainers not seen since then show as 'Unknown character'.");
        }
        ImGui.SameLine();
        ImGui.SetNextItemWidth(180);
        var retainerNames = all.Where(sale => salesCharacter.Length == 0 || OwnerOf(sale) == salesCharacter).Select(sale => sale.RetainerName).Distinct().Order().ToList();
        if (!retainerNames.Contains(salesRetainer)) salesRetainer = "";
        if (ImGui.BeginCombo("Retainer##salesRetainer", salesRetainer.Length == 0 ? "All retainers" : salesRetainer))
        {
            if (ImGui.Selectable("All retainers", salesRetainer.Length == 0)) ChooseSales(salesCharacter, "");
            foreach (var name in retainerNames)
                if (ImGui.Selectable(name, name == salesRetainer)) ChooseSales(salesCharacter, name);
            ImGui.EndCombo();
        }
        var now = DateTimeOffset.Now;
        DateTimeOffset? to = null;
        DateTimeOffset? customFrom = null;
        if (salesPeriod == 5)
        {
            ImGui.SetNextItemWidth(110);
            var salesRangeFrom = range.From ?? "";
            if (ImGui.InputTextWithHint("##salesFrom", "From yyyy-mm-dd", ref salesRangeFrom, 11))
                range.From = salesRangeFrom;
            if (ImGui.IsItemDeactivatedAfterEdit()) save();
            ImGui.SameLine();
            ImGui.SetNextItemWidth(110);
            var salesRangeTo = range.To ?? "";
            if (ImGui.InputTextWithHint("##salesTo", "To yyyy-mm-dd", ref salesRangeTo, 11))
                range.To = salesRangeTo;
            if (ImGui.IsItemDeactivatedAfterEdit()) save();
            ImGui.SameLine();
            ImGui.TextDisabled("Both days are included. Leave one empty for no limit.");
            if (DateTime.TryParse(salesRangeFrom, out var fromDay)) customFrom = new DateTimeOffset(fromDay.Date, TimeZoneInfo.Local.GetUtcOffset(fromDay.Date));
            if (DateTime.TryParse(salesRangeTo, out var toDay)) to = new DateTimeOffset(toDay.Date.AddDays(1), TimeZoneInfo.Local.GetUtcOffset(toDay.Date.AddDays(1)));
        }
        DrawSalesVerification(all);
        DateTimeOffset? from = salesPeriod switch
        {
            0 => new DateTimeOffset(now.Date, now.Offset),
            1 => now.AddDays(-7),
            2 => now.AddDays(-30),
            4 => SessionStartedAt,
            5 => customFrom,
            _ => null
        };
        var sales = all.Where(sale => (from is null || (sale.SoldAt ?? sale.DetectedAt) >= from) &&
            (to is null || (sale.SoldAt ?? sale.DetectedAt) < to) &&
            (salesCharacter.Length == 0 || OwnerOf(sale) == salesCharacter) &&
            (salesRetainer.Length == 0 || sale.RetainerName == salesRetainer)).ToList();
        // With Strife on, totals count what the game's Sale History confirmed; the plugin's own detections wait for it.
        bool Pending(RetainerSaleRecord sale) => config.StrifeMatchPricing && sale.SoldAt is null &&
            config.SalesConfirmationSince is { } confirmFrom && sale.DetectedAt >= confirmFrom;
        var everySale = sales;
        var waiting = sales.Where(Pending).ToList();
        sales = sales.Where(sale => !Pending(sale)).ToList();
        ImGui.TextUnformatted($"{sales.Count:N0} sale(s), {sales.Sum(sale => (long)sale.NetGil):N0} gil after tax.");
        if (waiting.Count > 0)
            ImGui.TextDisabled($"Not counted yet: {waiting.Count:N0} sale(s), {waiting.Sum(sale => (long)sale.NetGil):N0} gil, waiting for the retainer's Sale History to confirm them.");

        if (characters.Count > 1 && salesCharacter.Length == 0 &&
            ImGui.CollapsingHeader("Per character", ImGuiTreeNodeFlags.DefaultOpen) &&
            ImGui.BeginTable("SalesByCharacter", 3, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg))
        {
            ImGui.TableSetupColumn("Character"); ImGui.TableSetupColumn("Sales"); ImGui.TableSetupColumn("Gil");
            ImGui.TableHeadersRow();
            foreach (var group in sales.GroupBy(OwnerOf).OrderByDescending(group => group.Sum(sale => (long)sale.NetGil)))
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn(); ImGui.TextUnformatted(group.Key);
                ImGui.TableNextColumn(); ImGui.TextUnformatted($"{group.Count():N0}");
                ImGui.TableNextColumn(); ImGui.TextUnformatted($"{group.Sum(sale => (long)sale.NetGil):N0}");
            }
            ImGui.EndTable();
        }

        if (ImGui.CollapsingHeader("Per retainer", ImGuiTreeNodeFlags.DefaultOpen) &&
            ImGui.BeginTable("SalesByRetainer", 3, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg))
        {
            ImGui.TableSetupColumn("Retainer"); ImGui.TableSetupColumn("Sales"); ImGui.TableSetupColumn("Gil");
            ImGui.TableHeadersRow();
            foreach (var group in sales.GroupBy(sale => sale.RetainerId).OrderByDescending(group => group.Sum(sale => (long)sale.NetGil)))
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn(); ImGui.TextUnformatted(group.Last().RetainerName);
                ImGui.TableNextColumn(); ImGui.TextUnformatted($"{group.Count():N0}");
                ImGui.TableNextColumn(); ImGui.TextUnformatted($"{group.Sum(sale => (long)sale.NetGil):N0}");
            }
            ImGui.EndTable();
        }

        if (ImGui.CollapsingHeader("Per item", ImGuiTreeNodeFlags.DefaultOpen) &&
            ImGui.BeginTable("SalesByItem", 6, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg))
        {
            ImGui.TableSetupColumn("Item"); ImGui.TableSetupColumn("Units"); ImGui.TableSetupColumn("Gil");
            ImGui.TableSetupColumn("Average per unit"); ImGui.TableSetupColumn("Retainers"); ImGui.TableSetupColumn("");
            HeaderRowWithTips(["Item", "Units", "Gil", "Average per unit", "Retainers", ""], [null, null, GilTip, AverageTip, null, null]);
            foreach (var group in sales.GroupBy(sale => (sale.ItemId, sale.IsHq)).OrderByDescending(group => group.Sum(sale => (long)sale.NetGil)))
            {
                var units = group.Sum(sale => (long)sale.Quantity);
                var gross = group.Sum(sale => (long)sale.UnitPrice * sale.Quantity);
                ImGui.TableNextRow();
                ImGui.TableNextColumn(); ImGui.TextUnformatted(ItemName(group.Key.ItemId) + (group.Key.IsHq ? " (HQ)" : ""));
                ImGui.TableNextColumn(); ImGui.TextUnformatted($"{units:N0}");
                ImGui.TableNextColumn(); ImGui.TextUnformatted($"{group.Sum(sale => (long)sale.NetGil):N0}");
                ImGui.TableNextColumn(); ImGui.TextUnformatted(units == 0 ? "-" : $"{gross / units:N0}");
                ImGui.TableNextColumn(); ImGui.TextUnformatted(string.Join(", ", group.Select(sale => sale.RetainerName).Distinct()));
                ImGui.TableNextColumn();
                if (ImGui.SmallButton($"Reset##resetItem{group.Key.ItemId}{group.Key.IsHq}")) { resetSalesItem = (group.Key.ItemId, group.Key.IsHq); openResetPopup = true; }
                if (ImGui.IsItemHovered()) ImGui.SetTooltip("Removes every recorded sale of this item (all periods and retainers).");
            }
            ImGui.EndTable();
        }
        if (config.StrifeMatchPricing) DrawPartStock();
        DrawSalesProfit(sales);
        if (openResetPopup) { ImGui.OpenPopup("Reset item sales"); openResetPopup = false; }
        if (ImGui.BeginPopupModal("Reset item sales", ImGuiWindowFlags.AlwaysAutoResize))
        {
            if (resetSalesItem is not { } resetting) ImGui.CloseCurrentPopup();
            else
            {
                var count = all.Count(sale => sale.ItemId == resetting.ItemId && sale.IsHq == resetting.IsHq);
                ImGui.TextWrapped($"Remove all {count:N0} recorded sale(s) of {ItemName(resetting.ItemId)}{(resetting.IsHq ? " (HQ)" : "")}? This cannot be undone.");
                if (ImGui.Button("Reset item")) { controller.ResetItemSales(resetting.ItemId, resetting.IsHq); resetSalesItem = null; ImGui.CloseCurrentPopup(); }
                ImGui.SameLine();
                if (ImGui.Button("Cancel")) { resetSalesItem = null; ImGui.CloseCurrentPopup(); }
            }
            ImGui.EndPopup();
        }

        if (ImGui.CollapsingHeader("Individual sales"))
        {
            ImGui.SetNextItemWidth(220);
            ImGui.InputTextWithHint("##salesFilter", "Filter by item or retainer", ref salesFilter, 64);
            var shown = salesFilter.Length == 0 ? everySale : everySale.Where(sale =>
                ItemName(sale.ItemId).Contains(salesFilter, StringComparison.OrdinalIgnoreCase) ||
                sale.RetainerName.Contains(salesFilter, StringComparison.OrdinalIgnoreCase)).ToList();
            if (salesFilter.Length > 0)
            {
                ImGui.SameLine();
                var counted = shown.Where(sale => !Pending(sale)).ToList();
                ImGui.TextUnformatted($"{counted.Count:N0} sale(s), {counted.Sum(sale => (long)sale.Quantity):N0} unit(s), {counted.Sum(sale => (long)sale.NetGil):N0} gil after tax ({SalesPeriods[salesPeriod].ToLowerInvariant()}){(shown.Count > counted.Count ? $", {shown.Count - counted.Count} pending" : "")}.");
            }
            RetainerSaleRecord? delete = null;
            if (ImGui.BeginTable("SalesList", 8, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.Sortable, new Vector2(0, 320)))
            {
                ImGui.TableSetupScrollFreeze(0, 1);
                ImGui.TableSetupColumn("Sold", ImGuiTableColumnFlags.DefaultSort | ImGuiTableColumnFlags.PreferSortDescending); ImGui.TableSetupColumn("Retainer"); ImGui.TableSetupColumn("Item");
                ImGui.TableSetupColumn("Quantity"); ImGui.TableSetupColumn("Unit price"); ImGui.TableSetupColumn("Gil after tax");
                ImGui.TableSetupColumn("Buyer"); ImGui.TableSetupColumn("", ImGuiTableColumnFlags.NoSort);
                ImGui.TableHeadersRow();
                var specs = ImGui.TableGetSortSpecs();
                var column = specs.SpecsCount > 0 ? specs.Specs.ColumnIndex : 0;
                var descending = specs.SpecsCount == 0 || specs.Specs.SortDirection == ImGuiSortDirection.Descending;
                Func<RetainerSaleRecord, IComparable> key = column switch
                {
                    1 => sale => sale.RetainerName,
                    2 => sale => ItemName(sale.ItemId),
                    3 => sale => sale.Quantity,
                    4 => sale => sale.UnitPrice,
                    5 => sale => sale.NetGil,
                    6 => sale => sale.Buyer ?? "",
                    _ => sale => sale.SoldAt ?? sale.DetectedAt,
                };
                var orderedSales = descending ? shown.OrderByDescending(key) : shown.OrderBy(key);
                var index = 0;
                foreach (var sale in orderedSales)
                {
                    var name = ItemName(sale.ItemId);
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn(); ImGui.TextUnformatted((sale.SoldAt ?? sale.DetectedAt).ToLocalTime().ToString("dd-MM-yyyy HH:mm") + (Pending(sale) ? " (pending)" : ""));
                    if (ImGui.IsItemHovered()) ImGui.SetTooltip(sale.SoldAt is null
                        ? $"Sold between {sale.ListedSeenAt.ToLocalTime():dd-MM-yyyy HH:mm} and {sale.DetectedAt.ToLocalTime():dd-MM-yyyy HH:mm}."
                        : "Time taken from the game's Sale History window.");
                    ImGui.TableNextColumn(); ImGui.TextUnformatted(sale.RetainerName);
                    ImGui.TableNextColumn(); ImGui.TextUnformatted(name + (sale.IsHq ? " (HQ)" : ""));
                    ImGui.TableNextColumn(); ImGui.TextUnformatted($"{sale.Quantity:N0}");
                    ImGui.TableNextColumn(); ImGui.TextUnformatted($"{sale.UnitPrice:N0}");
                    ImGui.TableNextColumn(); ImGui.TextUnformatted($"{sale.NetGil:N0}");
                    ImGui.TableNextColumn(); ImGui.TextUnformatted(sale.Buyer ?? "-");
                    ImGui.TableNextColumn();
                    if (ImGui.SmallButton($"Remove##sale{index++}")) delete = sale;
                    if (ImGui.IsItemHovered()) ImGui.SetTooltip("Remove this entry if it was not really a sale.");
                }
                ImGui.EndTable();
            }
            if (delete is not null) controller.DeleteSale(delete);
        }
    }

    private void DrawListingsDashboard()
    {
        var world = homeWorld();
        if (world is null) return;
        ImGui.BeginDisabled(UiBusy || ventures.IsRunning || vendor.IsRunning);
        if (ImGui.Button("Refresh all retainer listings##dashboard")) dispatch(controller.SnapshotAllRetainerListings);
        ImGui.EndDisabled();
        ImGui.SameLine();
        var autoRefresh = config.DashboardAutoRefresh;
        var minutes = config.DashboardRefreshMinutes;
        var refreshLabel = minutes == 1 ? "Refresh every 60 seconds" : $"Refresh every {minutes} minutes";
        if (ImGui.Checkbox(refreshLabel + "###dashboardAutoRefresh", ref autoRefresh))
        {
            config.DashboardAutoRefresh = autoRefresh;
            save();
        }
        ImGui.SetNextItemWidth(180);
        if (ImGui.SliderInt("Refresh interval (minutes)", ref minutes, 1, 30))
        {
            config.DashboardRefreshMinutes = Math.Clamp(minutes, 1, 30);
            dashboard.RescheduleDashboardRefresh();
            save();
        }
        ImGui.BeginDisabled(dashboard.Checking || dashboard.ReviewRequested);
        if (ImGui.Button("Review undercuts")) dashboard.RequestReview();
        ImGui.EndDisabled();
        ImGui.TextWrapped(dashboard.Status);
        ImGui.SetNextItemWidth(260);
        ImGui.InputTextWithHint("##dashboardFilter", "Search by item or retainer", ref dashboardFilter, 64);
        if (!ImGui.BeginTable("##listingDashboard", 6, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.Resizable | ImGuiTableFlags.Sortable | ImGuiTableFlags.SortTristate)) return;
        foreach (var column in new[] { "Retainer", "Item", "Quantity", "Unit price", "Cheaper competitor", "Snapshot" }) ImGui.TableSetupColumn(column);
        ImGui.TableHeadersRow();
        var term = dashboardFilter.Trim();
        var rows = from snapshot in config.UniversalisRetainerListings.Values
                   where snapshot.WorldId == world.WorldId
                   from listing in snapshot.Listings
                   where term.Length == 0 || snapshot.RetainerName.Contains(term, StringComparison.CurrentCultureIgnoreCase)
                       || ItemName(listing.ItemId).Contains(term, StringComparison.CurrentCultureIgnoreCase)
                   let match = dashboard.Rows.FirstOrDefault(row => row.RetainerId == snapshot.RetainerId &&
                       row.Listing.ItemId == listing.ItemId && row.Listing.IsHq == listing.IsHq &&
                       row.Listing.Price == listing.Price && row.SnapshotAt == snapshot.RefreshedAt)
                   orderby (match != null) descending, snapshot.RetainerName, listing.ItemId
                   select (snapshot, listing, match);
        var specs = ImGui.TableGetSortSpecs();
        if (specs.SpecsCount > 0)
        {
            var sortColumn = specs.Specs.ColumnIndex;
            IComparable Key((RetainerListingCache snapshot, RetainerListingCacheEntry listing, UndercutRow? match) r) => sortColumn switch
            {
                0 => r.snapshot.RetainerName,
                1 => ItemName(r.listing.ItemId),
                2 => r.listing.Quantity,
                3 => r.listing.Price,
                4 => r.match is null ? uint.MaxValue : r.match.LowestPrice,
                _ => r.snapshot.RefreshedAt,
            };
            rows = specs.Specs.SortDirection == ImGuiSortDirection.Descending ? rows.OrderByDescending(Key) : rows.OrderBy(Key);
        }
        foreach (var (snapshot, listing, match) in rows)
        {
            ImGui.TableNextRow();
            if (match is not null)
                ImGui.TableSetBgColor(ImGuiTableBgTarget.RowBg0, ImGui.GetColorU32(new Vector4(.58f, .12f, .14f, .80f)));
            ImGui.TableNextColumn(); ImGui.TextUnformatted(snapshot.RetainerName);
            ImGui.TableNextColumn(); ImGui.TextUnformatted($"{ItemName(listing.ItemId)} ({(listing.IsHq ? "HQ" : "NQ")})");
            ImGui.TableNextColumn(); ImGui.TextUnformatted($"{listing.Quantity:N0}");
            ImGui.TableNextColumn(); ImGui.TextUnformatted($"{listing.Price:N0}");
            ImGui.TableNextColumn(); ImGui.TextUnformatted(match is null ? "—" : $"{match.LowestPrice:N0} · {match.CompetitorServer}");
            if (match is not null && ImGui.IsItemHovered()) ImGui.SetTooltip($"Market data: {match.MarketAt.ToLocalTime():g}");
            ImGui.TableNextColumn(); ImGui.TextUnformatted(snapshot.RefreshedAt.ToLocalTime().ToString("g"));
        }
        ImGui.EndTable();
    }

    // The last few finished or failed operations, so a result stays readable after the run ends. The full list is on the history tab.
    private void DrawRecentResults()
    {
        var recent = (OperationHistory?.Snapshot() ?? [])
            .Where(entry => entry.Level != "Info" && !entry.Source.StartsWith("Listing", StringComparison.Ordinal) && entry.Source != "Universalis")
            .TakeLast(5).Reverse().ToArray();
        if (recent.Length == 0) return;
        if (!ImGui.TreeNode($"Recent results · {recent.Length}##recentResults")) return;
        foreach (var entry in recent)
        {
            var color = entry.Level == "Warning" ? new Vector4(1f, 0.4f, 0.35f, 1f) : new Vector4(0.4f, 0.9f, 0.55f, 1f);
            ImGui.TextColored(color, $"{entry.Time:HH:mm} · {entry.Source}");
            ImGui.SameLine();
            ImGui.TextWrapped(entry.Message);
        }
        ImGui.TreePop();
    }

    private void DrawStatusHistory()
    {
        ImGui.TextWrapped("Recent operation messages and failures. The latest 300 entries are kept for this plugin session; entries are also written to Dalamud's log.");
        var entries = OperationHistory?.Snapshot() ?? [];
        ImGui.TextUnformatted($"Current step · {currentOperationLabel}");
        ImGui.TextWrapped(currentOperationStatus);
        var lastFailure = entries.LastOrDefault(entry => entry.Level == "Warning");
        if (lastFailure is not null)
        {
            ImGui.TextColored(new Vector4(1f, 0.4f, 0.35f, 1f), $"Last failure · {lastFailure.Time:HH:mm:ss} · {lastFailure.Source}");
            ImGui.TextWrapped(lastFailure.Message);
        }
        else ImGui.TextDisabled("No failures recorded this session.");
        ImGui.Separator();
        ImGui.Checkbox("Failures only", ref statusFailuresOnly);
        var shown = entries.Where(entry => !statusFailuresOnly || entry.Level == "Warning").ToArray();
        if (ImGui.Button("Copy shown messages") && OperationHistory is not null) ImGui.SetClipboardText(OperationHistory.Export(shown));
        ImGui.SameLine();
        if (ImGui.Button("Copy all messages") && OperationHistory is not null) ImGui.SetClipboardText(OperationHistory.Export(entries));
        ImGui.SameLine();
        if (ImGui.Button("Clear history")) OperationHistory?.Clear();
        if (shown.Length == 0) ImGui.TextDisabled("No matching messages recorded.");
        if (ImGui.BeginChild("Status history", new Vector2(0, 0), true))
        {
            foreach (var entry in shown.Reverse())
            {
                ImGui.PushID(entry.Time.ToUnixTimeMilliseconds().ToString() + entry.Source + entry.Message);
                var color = entry.Level == "Warning" ? new Vector4(1f, 0.4f, 0.35f, 1f) : entry.Level == "Complete" ? new Vector4(0.4f, 0.9f, 0.55f, 1f) : new Vector4(0.45f, 0.85f, 1f, 1f);
                ImGui.TextColored(color, $"{entry.Time:HH:mm:ss} · {entry.Source} · {entry.Level}");
                ImGui.SameLine();
                if (ImGui.SmallButton("Copy") && OperationHistory is not null) ImGui.SetClipboardText(OperationHistory.Export([entry]));
                ImGui.TextWrapped(entry.Message);
                if (!string.IsNullOrWhiteSpace(entry.Progress)) ImGui.TextWrapped(entry.Progress);
                ImGui.Separator();
                ImGui.PopID();
            }
        }
        ImGui.EndChild();
    }

    private void DrawHelp()
    {
        ImGui.TextDisabled($"Retainer Pricer {VersionLabel()}");
        ImGui.Separator();
        ImGui.TextWrapped("Each list starts on All characters. Choose Current character to follow login or a name to edit that character. Automation uses the logged-in character. Portable backups include shared lists only.");
        ImGui.TextWrapped("Sales remembers your period and custom dates for all characters. The character and retainer filters, and the character under Items left, are remembered separately for each character you log in on.");
        ImGui.TextWrapped("With Strife enabled, expand Items left just above Profit in Sales to see which of the seven Strife sheet parts you have in bags, retainer storage or market listings. Parts with zero stock stay listed with 0. Choose the current character, all characters or one saved character. Bags are sampled automatically every five seconds. Refresh at a summoning bell on each character to update retainer counts.");
        ImGui.TextWrapped("Auto list stacks over 50 ask for a listing size and total to sell. The chosen total applies across retainers for the current run and leaves excess inventory carried. No, don’t split and don’t ask again keeps full stacks; restore the prompt in Settings. Batch selling uses its own rules.");
        ImGui.TextWrapped("New-item listing remembers 1-gil undercut and below-minimum price rejections for the current run across all retainers, with HQ/NQ tracked separately. Start a new run to check those items again.");
        ImGui.TextWrapped("Profiles: create, rename and switch named settings presets in the Profiles tab. Changes save automatically to the active profile, including item lists and toggles. Stop active operations and watchers before switching. Import/export shares the active profile without including market caches.");
        ImGui.TextWrapped("Automation can run selected collection, reassignment, listing and repricing steps in order; full sequence enables all four. Venture visits skip live timers still running. Desynthesis extracts 100%-spiritbond materia before destroying the item.");
        ImGui.TextWrapped("Existing listing price increases ask for confirmation by default. Remember Yes or No to allow or skip future increases; restore prompts in Settings. Optional listing-selector debugging records opening attempts in the Dalamud log.");
        ImGui.TextWrapped("Optional blue desynthesis-list fill is available in Settings and Desynthesis. It marks list membership in bags, saddlebags and armoury chest; item protections still apply.");
        ImGui.TextWrapped("Desynthesis: add items through the inventory right-click menu or Desynthesis tab, then use the blue Run Desynthesis button or Desynth now on the game's Inventory window (hide it in the Desynthesis tab). Matching copies in carried bags and armoury chest are processed. Eligible armoury items move into a free carried slot first; Exceptions, saved gear sets and collectables stay protected. Melded items ask before automatically retrieving materia; choose Yes, Skip or Stop. Stop Desynthesis cancels further requests.");
        ImGui.TextWrapped("Add travel links to house addresses in chat (Settings, off by default) adds a [Go: ...] link behind messages with a house address. Click it to travel there with Lifestream. Use /echo with a pasted address to get a link for it.");
        ImGui.TextWrapped("Skip Main Scenario roulette cutscenes (Settings, off by default) skips the cutscenes you normally cannot skip there. Use it or the SkipCutscene plugin, not both.");
        ImGui.TextWrapped("Ask after a duty (Desynthesis tab, off by default) shows the gear you just got and asks which pieces to desynthesize. Only ticked pieces are used and your list does not change. Dungeons and gear sets puts all gear of a dungeon on your list with one tick.");
        ImGui.TextWrapped("Optional Use Bacon Broth and Use Tinker's Calm in Desynthesis apply each buff once per run, HQ before NQ, and reuse an active one. Tinker's Calm lasts 10 minutes; enable Renew Tinker's Calm when it runs out to use another during long runs. If a buff is unavailable, choose Continue without it or Stop. With another food active, Replace food eats Bacon Broth over it. Stand still while buffs are used: the plugin waits for you to stop, tries up to three times, and does not use them while mounted.");
        ImGui.TextWrapped("Quick guide: choose a pricing rule in Settings (match lowest, 1 gil, custom gil, or percentage with up to two decimal places), set your exclusions and optional batch sizes once, open a retainer's selling list, then choose the action you need.");
        ImGui.TextDisabled("Open this window with /retainerpricer, /retainer, or /rp.");
        ImGui.TextWrapped("Experimental /market, /rpm or /retainerpricer board-test requests the market board while idle. Search manually. After a remote purchase the results reopen with fresh listings; /rpm keepopen turns that off for the session. Use /rpm close or /retainerpricer board-close to dismiss both windows. Buying works on a remote board: press Yes in the purchase dialog. /rpm buytest buys the cheapest listing without confirmation.");
        ImGui.TextWrapped("/rpm debug logs market board research details under [BoardInput] and [BoardPurchase]. Use /rpm close if results freeze.");
        ImGui.TextWrapped("Search the Dalamud log for [BoardPurchase] to compare game conditions, targets, confirmation clicks and purchase events. Error messages may be logged for five seconds after a click. Check inventory before retrying an unconfirmed purchase.");
        ImGui.BulletText("Inventory right-click: green Add options for market lists, yellow Add options for vendor lists, and red Remove options manage Exceptions, Don't reprice, Batch selling, Retainer sale whitelist, and Don't vendor. Batch entries start at 10 per listing with no total limit; adjust them in Batch selling. Add options only appear when feasible for the selected stack; Remove remains available for saved entries. These lists apply to both HQ and NQ; Exceptions and saved gear-set protections still take priority.");
        ImGui.BulletText("Listings dashboard: review saved listings and check for cheaper competitors. Right-click a marketable inventory item for Price lookup.");
        ImGui.BulletText("Listing-selector debugging writes market-row prices, quality/mannequin flags, ownership exclusions and the final pricing decision to the Dalamud log. Live comparisons exclude set-only offers, not ordinary individually purchasable listings. Stack sizes do not need to match. Pending pricing decisions automatically reopen and expand the window.");
        ImGui.Separator();

        ImGui.TextUnformatted("Top buttons");
        ImGui.BulletText("Auto update: start from the retainer picker to visit retainers top-to-bottom, or start from any retainer's selling list to process that one first. It advances greeting and departure dialogue, retrying while the Talk box remains open, and skips unavailable retainers. An approximate ETA appears after the first retainer finishes and updates as the run progresses. Stop halts the run; already submitted changes remain applied.");
        ImGui.BulletText("Venture cycles can run while Sniper watches. Venture cycle: use the yellow top button or the existing Ventures-tab button. At a summoning bell, enable Run ventures and start the separate cycle from the retainer picker. Each retainer defaults to Quick Exploration, and the Which Venture? dropdown includes the item ventures available for that retainer's job and level. Gathering jobs are filtered using your Gathering Log. Open the retainer picker to load your roster; no venture task list needs to be opened. Use Refresh available ventures after unlocking a gathering item; unlock checks refresh automatically while the tab is open. Jobs are detected automatically and can be overridden per retainer. The cycle uses the game's own menus and does not require AutoRetainer.");
        ImGui.BulletText("With Strife enabled, submarine parts priced below their cost plus the minimum profit after tax (50,000 gil by default) ask first: continue, change the price or skip. The warning also shows the average sale price of the last 7 days. It asks once per part per run; your choice counts for all listings of that part. Set the profit and the cost per part on the Strife tab.");
        ImGui.BulletText("With Strife enabled, use List eligible submarine parts on the Strife tab to list parts on the current retainer with your usual exclusions and Strife stock limits. If your bags have no eligible parts, the listing run checks retainer storage. Update submarine part listings reprices eligible parts already listed here.");
        ImGui.BulletText("Start listing items: checks eligible items in your carried inventory and lists them one by one. If Exceptions is empty, a prompt lets you Proceed, Stop, or Proceed and don't show again; only the last choice saves that preference. No sale exceeds 99 items; larger stacks continue in follow-up listings. Exceptions, items in saved gear sets, bound items, untradeable items, and items the market does not support are skipped. The run stops when it finishes or the retainer's 20 listing slots are full.");
        ImGui.BulletText("Update existing listings: reprices eligible listings across all retainers using live home-world marketboard results in World scope, or Universalis in Data Center/Region scope. If a live World comparison has no same-quality competitors, it checks Universalis home-world matching-quality sales from the last 45 days. Insufficient or unavailable history asks you to approve a price or skip. It does not run ventures. Price drops above the configured band, price increases requiring confirmation, below-NPC prices, and sale-history decisions are collected in the current retainer's review panel. Select items to approve, edit prices, or skip them together. Set the four bands in the Existing listings tab.");
        ImGui.BulletText("Start batch selling only: lists only the items in the Batch selling tab. If Exceptions is empty, the same Proceed, Stop, or Proceed and don't show again prompt appears. It ignores other inventory, respects each item's per-listing size and optional per-run total, and caps each sale at 99 items before continuing the remainder.");
        ImGui.BulletText("Auto update collects rewards, reassigns ventures, lists new items, then updates existing listings. Automation has separate default-off triggers for ventures only and the full sequence; the full sequence takes priority. AutoRetainer must be unloaded. Stopping or a failure prevents further steps; already reassigned ventures remain running. Your existing venture selections and repeat/assignment settings apply.");
        ImGui.BulletText("Stop: stops further actions in the current run. Any price changes already submitted remain in place.");

        ImGui.Separator();
        ImGui.TextUnformatted("Tabs");
        ImGui.BulletText("Saved retainer snapshots show venture time remaining after refreshing. Which venture lets you type an item name to filter the dropdown; leave the search empty to browse.");
        ImGui.BulletText("New / selected item: shows the item sale window currently open in game. Check price again gets a suggestion; Apply price to selling window fills the price without confirming the sale. The automatic new-item option can price and confirm newly opened eligible sale windows.");
        ImGui.BulletText("Price lookup also sets a maximum number of one item that may be listed across all your retainers; manual, batch and automatic runs skip the item once it is reached, and existing listings keep updating.");
        ImGui.BulletText("Settings can enable home-world item-tooltip prices and marketboard ROI labels. Lookup results provide Retry after failures and Copy price. New listings with materia require Proceed or Skip; the batch-only checkbox suppresses further warnings for that run.");
        ImGui.BulletText("Price lookup: use Search or Captured items to retrieve a read-only Universalis price. The result appears below the search and on the Retrieved price tab, including when you use a Retrieve button in an inventory or retainer-list row. Marketboard Price shows the cheapest and home-world listings; Most Recent Purchase shows available sales for the selected HQ/NQ quality, with world names and data ages. The two Marketboard Price rows also estimate ROI against the cheapest matching home-world listing minus 1 gil, using Sniper purchase fee and resale tax assumptions. Under a selected item you can lock it to World, Data Center or Region pricing instead of the global scope.");
        ImGui.BulletText("Submarines > Loot overview tracks completed voyages collected while the plugin is running. Default covers the eight salvaged accessories. Use All loot for every reward. Values are NPC estimates, not market sales or net profit. History stays on this device across profile changes.");
        ImGui.BulletText("Universalis lookup: refresh snapshots from the retainer picker or a selling list, then obtain Universalis info for queued item IDs. If no marketboard is open, dismiss the prompt and open one; searches start automatically. Results are opened one by one, and completed items leave the queue. XIVLauncher marketboard reporting must be enabled for contribution; Retainer Pricer does not upload the data itself.");
        ImGui.BulletText("Don't market: skip new listings and batch selling without preventing NPC sales. For vendor-only items, combine Don't market with the Retainer sale whitelist and remove them from Exceptions. Exceptions, saved gearsets and Don't vendor still take priority.");
        ImGui.BulletText("Existing listings: filter by retainer or item name and click column headers to sort. Last sold price shows loaded sales data; hover for its date. Set the four configurable price-drop review percentages for listings from 1–9,999 gil, 10,000–999,999 gil, 1,000,000–9,999,999 gil, and 10,000,000 gil or more. Both Update existing listings and Auto update use the percentage band selected by the listing's current price. Review scan results below and use Exclude beside an item to add it to your exception list.");
        ImGui.BulletText("Exceptions: items here are skipped by automatic listing and repricing. Items assigned to saved gear sets are automatically protected too; they do not need to be added here. Refresh carried inventory or the chocobo saddlebag to find items, filter by name, add a selected item, or bulk-add either snapshot. Exceptions are item-based, so the same item is skipped if it is later in carried inventory or selected for Retainer sell.");
        ImGui.BulletText("Don't vendor: protects selected items from NPC sales in Retainer sell, even when whitelisted. Marketboard listing and repricing remain available.");
        ImGui.BulletText("Don't reprice: block price changes to existing listings through Update existing listings, Auto update, or the current-item price controls. Refresh carried inventory to add a held item from the picker, or search the full item list. Read-only lookups still work. These items can still be listed from your carried inventory; use Exceptions to skip both listing and repricing.");
        ImGui.BulletText("Batch selling: choose items and set the maximum quantity in each listing. The optional total limit caps how much of that item is listed in one batch-only run; 0 means no total cap. Add current inventory adds marketable carried items using the current size and limit.");
        ImGui.BulletText("Retainer sell: summon a retainer, open “Sell items in your inventory,” set the price threshold, and start. Refresh carried inventory to select items for the Retainer sale whitelist; the picker also supports item-name search. Normal eligible stacks need a complete matching Universalis listing at or below the threshold and skip your own retainer listings. Items on the Retainer sale whitelist bypass marketability, price checks, and the threshold. All sales use “Have Retainer Sell Items” at NPC base price. Bound items can be sold only when whitelisted; Exceptions and saved gear-set items stay protected. The game decides whether a whitelisted item can be sold, and the plugin verifies each inventory change before continuing.");
        ImGui.BulletText("The optional RP server-bar button turns green for completed ventures on retainers confirmed available in the current character's summoning-bell picker. Hover it for retainer names; open a summoning bell to refresh the roster.");
        ImGui.BulletText("Sniper: all marketable items is the default; search and add multiple items to scan their history and watch only their new listings. Remove individual items with X or clear the selection to scan everything. Choose its independent World, Data Center, or home-world Region market scope, then set the lookback window, deal threshold, minimum sales, and minimum listing value. Region includes only Data Centers in your home world's region; Materia is not added unless it is your home region. Start watching discovers cached four-day averages in 100-item batches with up to six requests at once; live candidates receive sequential history verification using your settings. Cached reference prices are not guaranteed fresh and may miss candidates; final deals use verified history. 1-gil alerts show immediately in yellow while their last-sale date is unknown, and attach available history as scanning finishes. In any-age mode, last-sale ages over 30 days are red. New 1-gil alerts show immediately; other deals appear as each item's history batch finishes. An ETA appears during the initial scan; afterward, Sniper keeps listening without repeating the scan. Ordinary deals below the minimum value are hidden. Deal rows separate Data Center, Server and Quantity, then show price, median, discount, sales/day, latest-sale age, estimated profit/item and savings/item. Stack purchase cost is on Quantity and Listing hover. Hover values for explanations; whole-stack profit and savings are included in the per-item tooltips. Show estimated resale profit is on by default and can hide the profit columns. Optional minimum discount, savings and profit filters apply immediately. 1-gil alerts bypass minimum discount and savings, but must meet the minimum profit value when enabled; unknown profit stays hidden until history is available. Fee assumptions are configurable. Click headers to sort and use the header menu to hide columns. Purchases are manual.");
        ImGui.BulletText("Ventures: opt in with Run ventures. Each retainer defaults to Quick Exploration; available item tasks are generated from its job and level, and gathering jobs are filtered by your Gathering Log. Open the retainer picker at a summoning bell to load your roster, then select a task in Which Venture? Refresh available ventures after unlocking new gathering items. You can choose whether to assign the selected venture to idle retainers and whether to repeat completed ventures. Jobs are auto-detected and can be overridden per retainer. The cycle does not use or require AutoRetainer.");
        ImGui.BulletText("Automation: the bottom-right checkbox on the game retainer picker mirrors Automatically run the full sequence and saves the same preference. Auto sell TT cards or Run now uses normal teleport plus vnavmesh to reach the Gold Saucer trader. Only registered duplicate cards in carried bags are sold; Exceptions stay protected. Stop cancels the trip.");
        ImGui.BulletText("Settings offers optional gearset tooltips with set numbers, names and class/job icons and separate switches for Listings dashboard, Ventures, Don't reprice, Batch selling and Retainer sell tabs. Hidden lists keep their rules; dashboard auto-refresh continues when enabled.");
        ImGui.BulletText("Visible tabs: Show sniper controls Sniper, Sniper results and Buy list together. Show Desynthesis list also hides the top Run Desynthesis button and Desynth now on the Inventory window. Show don't market controls its tab while preserving its rules. Debug status is visible by default; visibility choices are saved.");
        ImGui.BulletText("Settings: choose whether prices match the lowest eligible listing or undercut by 1 gil, set the minimum price, optionally reject old price data, choose how long successful Universalis results are reused, and select a pricing scope: World (home world), Data Center, or Region (including Materia). Sniper's market scope is set separately on its tab. You can also show or hide the server info bar shortcut.");

        ImGui.Separator();
        ImGui.TextUnformatted("How prices work");
        ImGui.BulletText("Automatic new listings and listing updates use live marketboard prices in World scope, falling back to Universalis home-world sales history when no same-quality competitors exist. Data Center/Region pricing and other lookups use Universalis. HQ and normal-quality items are checked separately. The plugin ignores your own retainers and follows your selected pricing rule: match the lowest eligible competitor or undercut it by 1 gil, while respecting your minimum price.");
        ImGui.BulletText("Automatic listing and repricing use current competing listings without requiring a recent sale. When there are no competitors, World pricing can use the same-quality 45-day sales median with your pricing rule and minimum, or skip when recent sales are unavailable. The optional upload-age filter still applies.");
        ImGui.BulletText("Batch listing and repricing collect pending price decisions for the current retainer in one review panel. Select multiple items, edit their per-item prices, or skip them together. Reviewed items are reopened and checked against current item protections before applying your chosen prices. New listings can continue as quantities and available market slots allow.");
        ImGui.BulletText("The completed automation summary shows phase timings including review waits, price-check cache hits, listing/repricing totals, and skip reasons. Stopped runs retain their failure details. The summary is available above the tabs even when the Automation tab is hidden.");
        ImGui.BulletText("Repeated items of the same quality reuse completed price checks during one automation run, across retainers and the listing/repricing passes. Repeated listings that already have the right price are not opened. A new run checks prices again. Each stack still follows your pricing settings and protection/review rules. Approved prices are applied after reopening and verifying each item.");
        ImGui.BulletText("Prices shown are per item and before tax. If there is no safe price, the plugin leaves that item unchanged.");
        ImGui.BulletText("Use this on your home world with a retainer's selling list open. Switching character, world, or active retainer, disconnecting, or entering a loading state stops the active run.");

        ImGui.Separator();
        ImGui.TextUnformatted("Send feedback");
        ImGui.TextWrapped("Describe what happened, what you expected, and which button or tab you used. Please do not include passwords or account details.");
        const float discordWidth = 156f;
        const float feedbackGap = 8f;
        var availableWidth = ImGui.GetContentRegionAvail().X;
        var feedbackWidth = Math.Max(120f, availableWidth - discordWidth - feedbackGap);
        ImGui.InputTextMultiline("##feedbackMessage", ref feedbackMessage, 4001, new Vector2(feedbackWidth, 120));
        ImGui.SameLine(0, feedbackGap);
        if (DrawDiscordButton(new Vector2(discordWidth, 120))) Util.OpenLink(DiscordInviteUrl);
        ImGui.TextDisabled($"{feedbackMessage.Length}/4000 characters · your note and plugin version are sent through a Google Apps Script relay and emailed to the developer; no character or market data is attached.");
        ImGui.BeginDisabled(!feedback.IsConfigured || feedbackSending || string.IsNullOrWhiteSpace(feedbackMessage) || feedbackMessage.Trim().Length > 4000);
        if (ImGui.Button(feedbackSending ? "Sending feedback..." : "Send feedback")) StartFeedbackSend();
        ImGui.EndDisabled();
        if (!feedback.IsConfigured)
            ImGui.TextDisabled("Feedback email setup is not finished yet.");
        if (feedbackStatus is { Length: > 0 } status) ImGui.TextWrapped(status);
    }

    private static bool DrawDiscordButton(Vector2 buttonSize)
    {
        const string label = "Discord";
        const float baseIconSize = 18f;
        const float iconSize = 42f;
        var cursor = ImGui.GetCursorScreenPos();
        var clicked = ImGui.Button("##retainerPricerDiscord", buttonSize);
        var drawList = ImGui.GetWindowDrawList();
        var iconMin = cursor + new Vector2((buttonSize.X - iconSize) * 0.5f, 14f);
        var scale = iconSize / baseIconSize;
        Vector2 Point(float x, float y) => iconMin + new Vector2(x, y) * scale;
        const uint discordBlue = 0xFFF26558;
        const uint white = 0xFFFFFFFF;
        drawList.AddRectFilled(iconMin, iconMin + new Vector2(iconSize), discordBlue, 9f);

        // A compact Discord-style mark, drawn directly so no external icon asset is required.
        drawList.AddTriangleFilled(Point(2.5f, 8.4f), Point(5.2f, 3.1f), Point(8.1f, 7.2f), white);
        drawList.AddTriangleFilled(Point(9.9f, 7.2f), Point(12.8f, 3.1f), Point(15.5f, 8.4f), white);
        drawList.AddRectFilled(Point(3f, 5.8f), Point(15f, 13.3f), white, 3.5f * scale);
        drawList.AddTriangleFilled(Point(7.7f, 11.8f), Point(9f, 14.8f), Point(10.3f, 11.8f), discordBlue);
        drawList.AddCircleFilled(Point(7f, 9.4f), 1.05f * scale, discordBlue);
        drawList.AddCircleFilled(Point(12f, 9.4f), 1.05f * scale, discordBlue);

        var labelSize = ImGui.CalcTextSize(label);
        drawList.AddText(
            cursor + new Vector2((buttonSize.X - labelSize.X) * 0.5f, buttonSize.Y - labelSize.Y - 13f),
            ImGui.GetColorU32(ImGuiCol.Text),
            label);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Join the Retainer Pricer Discord");
        return clicked;
    }

    private void DrawSniper()
    {
        var world = homeWorld();
        var marketScope = config.SniperUseRegionPrices
            ? "your home-world region"
            : config.SniperUseDataCenterPrices
                ? world?.DataCenterName is { Length: > 0 } dataCenterName
                    ? $"the {dataCenterName} Data Center"
                    : "your home-world Data Center"
                : "your home world";
        ImGui.TextWrapped($"Start watching to scan {(sniperItemSelections.Count == 0 ? "every marketable item" : $"{sniperItemSelections.Count} selected item(s)")} in {marketScope}. Sniper connects to live listings during the scan, so new deals can appear before the scan finishes. In Region scope, each server name includes its Data Center. Sniper highlights deals and 1-gil listings for you to review; it never buys automatically.");
        ImGui.TextWrapped(sniper.DiscoveryHelp);
        ImGui.TextDisabled("Cached discovery uses 100-item batches with up to 6 concurrent requests. Live candidate history is verified sequentially with your selected window and minimum sales. Failed verification returns to the queue with 15/30/45/60-second delays, then keeps retrying at 60-second intervals while watching. Other ready candidates are checked first; manual retry remains available. Cache failures fall back to checking unknown-reference live candidates. Cached 1-gil minima trigger targeted current-listing lookups; only confirmed offers are shown, then history is checked.");
        if (ImGui.CollapsingHeader("Sniper request debug"))
        {
            ImGui.TextWrapped("Latest 100 requests this session: cache/history successes and failures. A 504 affects the entire request and does not identify a culprit item. Failed candidates remain queued until verified or watching stops.");
            if (ImGui.Button("Copy Sniper debug")) ImGui.SetClipboardText(string.Join("\n", sniper.CandidateDebug) + "\n\n" + string.Join("\n", sniper.RequestDebug));
            if (ImGui.BeginChild("SniperDebugLog", new Vector2(0, 180)))
            {
                foreach (var line in sniper.CandidateDebug) ImGui.TextWrapped(line);
                ImGui.Separator();
                foreach (var line in sniper.RequestDebug.Reverse()) ImGui.TextWrapped(line);
            }
            ImGui.EndChild();
        }
        if (ImGui.CollapsingHeader("Pending history verification"))
        {
            ImGui.TextWrapped("These items are not verified deals. Failed requests cannot establish a price; they remain pending for retry.");
            foreach (var name in sniper.PendingVerificationItems.Take(100)) ImGui.TextUnformatted(name);
        }

        var isRunning = sniper.IsRunning;
        if (ImGui.CollapsingHeader("Scan options##sniper", ImGuiTreeNodeFlags.DefaultOpen))
        {
        var hideSlowSales = config.SniperMinimumSalesPerDayEnabled;
        if (ImGui.Checkbox("Hide below estimated sales/day", ref hideSlowSales))
        { config.SniperMinimumSalesPerDayEnabled = hideSlowSales; sniperDealsPage = 0; save(); }
        if (hideSlowSales)
        {
            var minimumSalesPerDay = config.SniperMinimumSalesPerDay;
            ImGui.SetNextItemWidth(150);
            if (ImGui.InputDouble("Minimum estimated sales/day", ref minimumSalesPerDay, .1, 1, "%.2f"))
            { config.SniperMinimumSalesPerDay = minimumSalesPerDay; config.Normalize(); sniperDealsPage = 0; save(); }
            ImGui.TextDisabled("Filters Sniper results immediately, including 1-gil alerts. Unknown estimates are hidden. Scanning and the Buy list are unchanged.");
        }

        ImGui.BeginDisabled(isRunning);
        ImGui.SetNextItemWidth(300);
        ImGui.InputText("Search specific items##sniper", ref sniperItemSearch, 128);
        if (ImGui.BeginCombo("Add item(s) to watch##sniper", "Search and add items"))
        {
            if (!string.IsNullOrWhiteSpace(sniperItemSearch))
                foreach (var item in sniper.MarketableItems.Where(item => item.Name.Contains(sniperItemSearch.Trim(), StringComparison.CurrentCultureIgnoreCase)
                    && !sniperItemSelections.Any(selected => selected.ItemId == item.ItemId)).Take(100))
                    if (ImGui.Selectable($"{item.Name}##sniperItem{item.ItemId}")) sniperItemSelections.Add(item);
            ImGui.EndCombo();
        }
        if (sniperItemSelections.Count > 0)
        {
            ImGui.TextColored(new Vector4(1f, 0.6f, 0.15f, 1f), $"Selected items only: {sniperItemSelections.Count} (HQ and NQ)");
            ImGui.TextDisabled("Checks reference history and up to 100 current listings per selected item, then watches for new listings.");
            if (ImGui.Button("Clear selection — scan all items")) sniperItemSelections.Clear();
            if (ImGui.BeginChild("SelectedSniperItems", new Vector2(0, Math.Min(150, sniperItemSelections.Count * 28 + 8))))
                foreach (var selected in sniperItemSelections.ToArray())
                {
                    ImGui.PushID($"sniperSelected{selected.ItemId}");
                    if (ImGui.SmallButton("X")) sniperItemSelections.Remove(selected);
                    if (ImGui.IsItemHovered()) ImGui.SetTooltip("Remove this item from the selected watch list.");
                    ImGui.SameLine(); ImGui.TextUnformatted(selected.Name);
                    ImGui.PopID();
                }
            ImGui.EndChild();
        }
        else
        {
            ImGui.TextColored(new Vector4(0.35f, 0.9f, 0.55f, 1f), "All marketable items (default)");
            ImGui.TextDisabled("Add items above only to limit the scan, for example when testing.");
        }
        ImGui.EndDisabled();
        var minimumRoi = config.SniperMinimumRoiPercent;
        ImGui.SetNextItemWidth(150);
        if (ImGui.InputDouble("Minimum ROI % (0 = off)", ref minimumRoi)) { config.SniperMinimumRoiPercent = Math.Clamp(minimumRoi, 0, 100000); save(); }
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Display only rows with known estimated ROI at or above this value, including 1-gil alerts. Does not change scanning.");
        var hideOneGilDeals = config.SniperHideOneGilDeals;
        if (ImGui.Checkbox("Hide 1gil deals", ref hideOneGilDeals))
        { config.SniperHideOneGilDeals = hideOneGilDeals; save(); }
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Hide 1-gil alerts from the deals table. They are still collected; turn this off to show them again. This does not skip lookups.");
        ImGui.BeginDisabled(isRunning);
        var skipOneGilLookup = config.SniperSkipOneGilLookup;
        if (ImGui.Checkbox("Skip 1 gil lookup", ref skipOneGilLookup))
        { config.SniperSkipOneGilLookup = skipOneGilLookup; save(); }
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Skip targeted startup lookups for existing 1-gil offers. New live 1-gil alerts still appear normally. When off, confirmed 1-gil items also take priority over ordinary candidates for history verification. Applies when you start watching.");
        ImGui.TextUnformatted("Market scope");
        var worldScope = !config.SniperUseDataCenterPrices && !config.SniperUseRegionPrices;
        if (ImGui.RadioButton("World", worldScope))
        { config.SniperUseDataCenterPrices = false; config.SniperUseRegionPrices = false; save(); }
        ImGui.SameLine();
        if (ImGui.RadioButton("Data Center", config.SniperUseDataCenterPrices))
        { config.SniperUseDataCenterPrices = true; config.SniperUseRegionPrices = false; save(); }
        ImGui.SameLine();
        if (ImGui.RadioButton("Region (home region only)", config.SniperUseRegionPrices))
        { config.SniperUseDataCenterPrices = false; config.SniperUseRegionPrices = true; save(); }
        ImGui.TextDisabled("Region includes only Data Centers in your home-world region. Materia is not added unless it is your home region. This scope is independent of the pricing options in Settings.");
        var thresholdPercent = (float)(config.SniperThresholdFraction * 100.0);
        ImGui.SetNextItemWidth(120);
        if (ImGui.InputFloat("Threshold (% of median)", ref thresholdPercent, 1.0f, 5.0f, "%.1f%%"))
        {
            config.SniperThresholdFraction = Math.Clamp(thresholdPercent / 100.0f, 0.01f, 1.0f);
            config.Normalize();
            save();
        }
        ImGui.SameLine();
        var historyDays = config.SniperHistoryDays;
        ImGui.SetNextItemWidth(130);
        if (ImGui.InputInt("History days (0–14; 0 = any age)", ref historyDays))
        {
            config.SniperHistoryDays = historyDays;
            config.Normalize();
            save();
        }
        ImGui.SameLine();
        var minimumSales = config.SniperMinimumSales14Days;
        ImGui.SetNextItemWidth(100);
        if (ImGui.InputInt("Minimum sales in window", ref minimumSales))
        {
            config.SniperMinimumSales14Days = minimumSales;
            config.Normalize();
            save();
        }
        ImGui.SetNextItemWidth(150);
        var minimumItemPrice = config.SniperMinimumItemPrice;
        if (ImGui.InputInt("Minimum item value (gil each)", ref minimumItemPrice))
        {
            config.SniperMinimumItemPrice = minimumItemPrice;
            config.Normalize();
            save();
        }
        ImGui.TextDisabled("Ordinary deals below this price are hidden. 1-gil alerts always show.");
        var minimumProfitEnabled = config.SniperMinimumProfitEnabled;
        if (ImGui.Checkbox("Filter by minimum profit value", ref minimumProfitEnabled))
        {
            config.SniperMinimumProfitEnabled = minimumProfitEnabled;
            if (minimumProfitEnabled)
            {
                config.SniperShowProfitEstimates = true;
                config.SniperMinimumUnitProfit = Math.Max(1, config.SniperMinimumUnitProfit);
            }
            save();
        }
        if (config.SniperMinimumProfitEnabled && config.SniperShowProfitEstimates)
        {
            var minimumProfit = config.SniperMinimumUnitProfit;
            ImGui.SetNextItemWidth(150);
            if (ImGui.InputInt("Minimum profit value (gil per item)", ref minimumProfit))
            { config.SniperMinimumUnitProfit = Math.Clamp(minimumProfit, 1, 999_999_999); save(); }
            ImGui.TextDisabled("All deals, including 1-gil alerts, need a known estimated profit at or above this amount.");
        }
        else ImGui.TextDisabled("Minimum profit filter is off; its gil amount is hidden. Turning off Show estimated resale profit also disables this filter.");

        ImGui.EndDisabled();
        }

        ImGui.Separator();
        if (sniperItemSelections.Count > 0)
            ImGui.TextColored(new Vector4(1f, 0.55f, 0.1f, 1f), $"Search scope · {sniperItemSelections.Count} selected item(s) only (HQ and NQ) · {marketScope}");
        else
            ImGui.TextUnformatted($"Search scope · all {sniper.MarketableItemCount:N0} marketable items · {marketScope}");
        ImGui.TextDisabled(sniperItemSelections.Count > 0
            ? "Start watching checks selected-item references, history and current listings, then watches new listings."
            : "Cached discovery screens new live candidates for history verification and checks existing cached 1-gil offers.");

        ImGui.Separator();
        ImGui.BeginDisabled(isRunning || world is null);
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.12f, 0.48f, 0.2f, 1));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.16f, 0.58f, 0.25f, 1));
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(0.09f, 0.4f, 0.16f, 1));
        if (ImGui.Button("Start watching")) sniper.Start(world, config.SniperUseDataCenterPrices, config.SniperUseRegionPrices, sniperItemSelections.Select(item => item.ItemId).ToArray());
        ImGui.PopStyleColor(3);
        ImGui.EndDisabled();
        if (sniper.IsRunning)
        {
            ImGui.SameLine();
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.68f, 0.12f, 0.12f, 1));
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.82f, 0.18f, 0.18f, 1));
            ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(0.55f, 0.08f, 0.08f, 1));
            if (ImGui.Button("Stop watching")) sniper.Stop();
            ImGui.PopStyleColor(3);
        }
        if (sniper.IsRunning && sniper.FailedHistoryItemCount > 0)
        {
            ImGui.BeginDisabled(sniper.IsInitialScanRunning);
            var retryLabel = sniper.IsInitialScanRunning
                ? $"{sniper.FailedHistoryItemCount:N0} failed items · retry available after scan finishes"
                : $"Retry failed items ({sniper.FailedHistoryItemCount:N0})";
            if (ImGui.Button(retryLabel)) sniper.RetryFailedItems();
            ImGui.EndDisabled();
        }
        ImGui.TextWrapped(sniper.Status);
        ImGui.TextDisabled($"Deals: listing ≥ {config.SniperMinimumItemPrice:N0} gil each and ≤ {config.SniperThresholdFraction:P1} of the {(config.SniperHistoryDays == 0 ? "any-age" : $"{config.SniperHistoryDays}-day")} HQ/NQ median, with at least {config.SniperMinimumSales14Days} recorded sales. Up to {UniversalisClient.SniperHistoryEntryLimit:N0} recent sales are used per item. New 1-gil listings always show; purchases are manual.");

        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(.38f,.20f,.57f,1));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(.53f,.32f,.74f,1));
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(.46f,.26f,.68f,1));
        if (ImGui.Button("Results here", new Vector2(220, 42) * Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale)) openSniperResultsTab = true;
        ImGui.PopStyleColor(3);
        ImGui.SameLine(); ImGui.TextDisabled($"{sniper.Deals.Count:N0} received deals · search and server filters are in Sniper results.");
    }

    private void DrawSniperResults()
    {
        ImGui.TextUnformatted(sniper.IsRunning ? "Sniper is watching · results update live." : "Sniper is stopped · showing retained results.");
        if (ImGui.CollapsingHeader("Scan status")) ImGui.TextWrapped(sniper.Status);
        var showProfit = config.SniperShowProfitEstimates;
        if (ImGui.Checkbox("Show estimated resale profit", ref showProfit))
        { config.SniperShowProfitEstimates = showProfit; if (!showProfit) config.SniperMinimumProfitEnabled = false; save(); }
        if (ImGui.CollapsingHeader("Deal filters and fee assumptions"))
        {
            var discount = config.SniperMinimumDiscountPercent;
            ImGui.SetNextItemWidth(130);
            if (ImGui.InputDouble("Minimum discount % (0 = off)", ref discount, 1, 5, "%.1f"))
            { config.SniperMinimumDiscountPercent = discount; config.Normalize(); save(); }
            var saving = config.SniperMinimumUnitSaving;
            ImGui.SetNextItemWidth(130);
            if (ImGui.InputInt("Minimum savings per item (0 = off)", ref saving))
            { config.SniperMinimumUnitSaving = saving; config.Normalize(); save(); }
            var resaleTax = config.SniperResaleTaxPercent;
            ImGui.SetNextItemWidth(130);
            if (ImGui.InputDouble("Assumed resale tax %", ref resaleTax, 1, 5, "%.1f"))
            { config.SniperResaleTaxPercent = resaleTax; config.Normalize(); save(); }
            var purchaseFee = config.SniperPurchaseFeePercent;
            ImGui.SetNextItemWidth(130);
            if (ImGui.InputDouble("Assumed purchase fee %", ref purchaseFee, 1, 5, "%.1f"))
            { config.SniperPurchaseFeePercent = purchaseFee; config.Normalize(); save(); }
            ImGui.TextWrapped("Profit estimates assume resale at the sales median and the fees above. Actual tax, purchase fees, demand and resale prices can vary. 1-gil alerts bypass minimum filters. With Show estimated resale profit enabled, 1-gil alerts with a known estimated profit of zero or less are hidden; unknown-history alerts remain visible. Filters apply immediately to received deals.");
        }
        DrawSniperDeals(false);
    }

    private void DrawBuyList()
    {
        config.SniperBuyList ??= [];
        ImGui.TextWrapped("Saved purchase candidates. These are captured snapshots, not confirmed purchases or guaranteed current offers. Right-click an item to copy its name or remove it.");
        selectedBuyOffers.RemoveWhere(key => !config.SniperBuyList.Any(row => row.Key == key));
        var selectedOffers = config.SniperBuyList.Where(row => selectedBuyOffers.Contains(row.Key)).ToArray();
        var selectedCost = selectedOffers.Sum(row => decimal.Ceiling(row.EstimatedUnitCost(config.SniperPurchaseFeePercent) * row.Quantity));
        var valuedOffers = selectedOffers.Where(row => row.MedianSalePrice > 0).ToArray();
        var selectedProfit = valuedOffers.Sum(row => decimal.Floor(row.EstimatedUnitProfit(config.SniperResaleTaxPercent, config.SniperPurchaseFeePercent) * row.Quantity));
        ImGui.TextUnformatted($"Selected offers: {selectedOffers.Length:N0} · estimated purchase cost: {selectedCost:N0} gil");
        ImGui.TextColored(selectedProfit < 0 ? new Vector4(1f, 0.35f, 0.25f, 1) : new Vector4(1, 1, 1, 1), $"Estimated profit: {selectedProfit:N0} gil · {selectedOffers.Length - valuedOffers.Length:N0} selected offers with unknown profit");
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Totals include whole stacks across all pages, using your assumed purchase fee and resale tax. Offers without a verified median contribute purchase cost but are excluded from the profit total. Checking multiple offers assumes you buy each stack.");
        if (ImGui.Button("Select all offers")) foreach (var row in config.SniperBuyList) selectedBuyOffers.Add(row.Key);
        ImGui.SameLine(); if (ImGui.Button("Clear selection")) selectedBuyOffers.Clear();
        if (ImGui.Button("Clear list")) ImGui.OpenPopup("Clear buy list?");
        if (ImGui.BeginPopupModal("Clear buy list?", ImGuiWindowFlags.AlwaysAutoResize))
        {
            ImGui.TextUnformatted("Remove all saved purchase candidates?");
            if (ImGui.Button("Clear all")) { config.SniperBuyList.Clear(); save(); ImGui.CloseCurrentPopup(); }
            ImGui.SameLine(); if (ImGui.Button("Cancel")) ImGui.CloseCurrentPopup();
            ImGui.EndPopup();
        }
        if (!string.IsNullOrEmpty(buyListSearchMessage)) ImGui.TextWrapped(buyListSearchMessage);
        ImGui.TextDisabled("Search this offer or Paste clipboard and search requires standing at a marketboard with its menu open. Searches your current world; purchases are manual.");
        if (pendingBuyListRemoval is not null) ImGui.OpenPopup("Remove buy-list offer?");
        if (ImGui.BeginPopupModal("Remove buy-list offer?", ImGuiWindowFlags.AlwaysAutoResize))
        {
            ImGui.TextWrapped($"Remove {pendingBuyListRemoval?.ItemName} on {pendingBuyListRemoval?.WorldName}? Only this offer will be removed.");
            if (ImGui.Button("Remove offer")) { if (pendingBuyListRemoval is not null) config.SniperBuyList.Remove(pendingBuyListRemoval); pendingBuyListRemoval = null; save(); ImGui.CloseCurrentPopup(); }
            ImGui.SameLine(); if (ImGui.Button("Cancel")) { pendingBuyListRemoval = null; ImGui.CloseCurrentPopup(); }
            ImGui.EndPopup();
        }
        DrawSniperDeals(true);
    }

    private void DrawSniperDeals(bool buyList)
    {
        ImGui.SetNextItemWidth(300);
        ImGui.InputTextWithHint("##SniperDealSearch", "Search deals: item name, 1 gil, deals", ref sniperDealSearch, 128);
        ImGui.SameLine();
        if (ImGui.SmallButton("Clear##SniperDealSearch")) sniperDealSearch = "";
        IReadOnlyList<SniperDeal> allDeals = buyList ? config.SniperBuyList : sniper.Deals;
        var deals = allDeals.Where(deal => !config.SniperHideOneGilDeals || !deal.IsOneGilAlert).Where(deal => !config.SniperMinimumProfitEnabled || !config.SniperShowProfitEstimates ||
            (deal.MedianSalePrice > 0 && deal.EstimatedUnitProfit(config.SniperResaleTaxPercent, config.SniperPurchaseFeePercent) >= config.SniperMinimumUnitProfit)).Where(deal =>
            (deal.IsOneGilAlert && (!config.SniperShowProfitEstimates || deal.MedianSalePrice == 0 ||
                deal.EstimatedUnitProfit(config.SniperResaleTaxPercent, config.SniperPurchaseFeePercent) > 0)) ||
            (!deal.IsOneGilAlert &&
            (deal.DiscountPercent >= (decimal)config.SniperMinimumDiscountPercent &&
             (config.SniperMinimumUnitSaving == 0 || deal.EstimatedUnitSaving(config.SniperPurchaseFeePercent) >= config.SniperMinimumUnitSaving) &&
             (!config.SniperMinimumProfitEnabled || !config.SniperShowProfitEstimates || deal.EstimatedUnitProfit(config.SniperResaleTaxPercent, config.SniperPurchaseFeePercent) >= config.SniperMinimumUnitProfit)))).ToArray();
        if (buyList) deals = allDeals.ToArray();
        else if (config.SniperMinimumRoiPercent > 0)
            deals = deals.Where(deal => deal.MedianSalePrice > 0 && deal.RoiPercent(config.SniperResaleTaxPercent, config.SniperPurchaseFeePercent) >= (decimal)config.SniperMinimumRoiPercent).ToArray();
        if (!buyList && config.SniperMinimumSalesPerDayEnabled)
            deals = deals.Where(deal => deal.MedianSalePrice > 0 && deal.HasSalesPerDayEstimate
                && deal.SalesPerDay >= (decimal)config.SniperMinimumSalesPerDay).ToArray();
        var hiddenByRules = allDeals.Count - deals.Length;
        int hiddenByServer = 0;
        if (!buyList)
        {
            var worlds = allDeals.GroupBy(deal => deal.WorldId)
                .Select(group => (Id: group.Key, Name: group.First().WorldName))
                .OrderBy(world => world.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
            var home = homeWorld();
            var selectedName = sniperExcludeHomeWorld ? "Exclude my server" : sniperResultsWorldId == 0 ? "All servers"
                : worlds.FirstOrDefault(world => world.Id == sniperResultsWorldId).Name ?? $"World {sniperResultsWorldId}";
            ImGui.SetNextItemWidth(240);
            if (ImGui.BeginCombo("Server##sniperResults", selectedName))
            {
                if (ImGui.Selectable("All servers", sniperResultsWorldId == 0 && !sniperExcludeHomeWorld))
                { sniperResultsWorldId = 0; sniperExcludeHomeWorld = false; sniperDealsPage = 0; }
                ImGui.BeginDisabled(home is null);
                if (ImGui.Selectable("Exclude my server", sniperExcludeHomeWorld))
                { sniperResultsWorldId = 0; sniperExcludeHomeWorld = true; sniperDealsPage = 0; }
                ImGui.EndDisabled();
                if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                    ImGui.SetTooltip(home is null ? "Log in to identify your home server." : $"Show all servers except your home world, {home.Name}.");
                foreach (var world in worlds)
                    if (ImGui.Selectable(world.Name + "##world" + world.Id, !sniperExcludeHomeWorld && sniperResultsWorldId == world.Id))
                    { sniperResultsWorldId = world.Id; sniperExcludeHomeWorld = false; sniperDealsPage = 0; }
                ImGui.EndCombo();
            }
            if (sniperResultsWorldId != 0 || sniperExcludeHomeWorld)
            {
                var before = deals.Length;
                deals = sniperExcludeHomeWorld
                    ? deals.Where(deal => home is not null && deal.WorldId != home.WorldId).ToArray()
                    : deals.Where(deal => deal.WorldId == sniperResultsWorldId).ToArray();
                hiddenByServer = before - deals.Length;
            }
        }
        var search = sniperDealSearch.Trim();
        var compactSearch = search.Replace(" ", "").Replace("-", "");
        if (search.Length > 0)
            deals = deals.Where(deal => compactSearch.Equals("1gil", StringComparison.OrdinalIgnoreCase)
                ? deal.IsOneGilAlert
                : search.Equals("deal", StringComparison.OrdinalIgnoreCase) || search.Equals("deals", StringComparison.OrdinalIgnoreCase)
                    ? !deal.IsOneGilAlert : deal.ItemName.Contains(search, StringComparison.CurrentCultureIgnoreCase)).ToArray();
        ImGui.Separator();
        ImGui.TextUnformatted($"Deals · {deals.Length} shown · {hiddenByRules} hidden by filters · {hiddenByServer} hidden by server · {allDeals.Count - hiddenByRules - hiddenByServer - deals.Length} hidden by search");
        if (deals.Length == 0)
        {
            ImGui.TextDisabled(search.Length > 0 ? "No visible deals match this search. Clear it to show all alert types." : sniper.IsInitialScanRunning
                ? "No verified deals yet. Sniper is watching new live listings and verifying qualifying candidates; cached 1-gil candidates also receive a current-listing check."
                : "No qualifying new listings received yet.");
            return;
        }
        if (ImGui.BeginTable(buyList ? "##buyListDealsV3" : "##sniperDealsLayoutV8", 15, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg |
                ImGuiTableFlags.Sortable | ImGuiTableFlags.SortTristate | ImGuiTableFlags.ScrollY | ImGuiTableFlags.ScrollX |
                ImGuiTableFlags.Resizable | ImGuiTableFlags.Hideable,
                new Vector2(0, Math.Max(150, ImGui.GetContentRegionAvail().Y - 65))))
        {
            void SetupDealColumn(string heading, ImGuiTableColumnFlags flags, float width)
            {
                var headerWidth = ImGui.CalcTextSize(heading).X + ImGui.GetStyle().CellPadding.X * 2 + ImGui.GetFontSize() * 1.5f;
                ImGui.TableSetupColumn(heading, flags, Math.Max(width, headerWidth));
            }
            SetupDealColumn("Type of alert", ImGuiTableColumnFlags.WidthFixed, 100);
            SetupDealColumn("Item", ImGuiTableColumnFlags.WidthStretch, 220);
            SetupDealColumn("Data Center", ImGuiTableColumnFlags.WidthFixed, 100);
            SetupDealColumn("Server", ImGuiTableColumnFlags.WidthFixed, 110);
            SetupDealColumn("Quality", ImGuiTableColumnFlags.WidthFixed, 58);
            SetupDealColumn("Quantity", ImGuiTableColumnFlags.WidthFixed, 70);
            SetupDealColumn("Listing price", ImGuiTableColumnFlags.WidthFixed | ImGuiTableColumnFlags.PreferSortDescending, 100);
            SetupDealColumn(config.SniperHistoryDays == 0 ? "Any-age median" : $"{config.SniperHistoryDays}d median", ImGuiTableColumnFlags.WidthFixed, 88);
            SetupDealColumn("ROI", ImGuiTableColumnFlags.WidthFixed, 90);
            SetupDealColumn("Discount", ImGuiTableColumnFlags.WidthFixed, 90);
            SetupDealColumn("Est. sales/day", ImGuiTableColumnFlags.WidthFixed, 80);
            SetupDealColumn("Last sale age", ImGuiTableColumnFlags.WidthFixed, 100);
            SetupDealColumn("Est. profit/item", ImGuiTableColumnFlags.WidthFixed, 105);
            SetupDealColumn("Savings/item", ImGuiTableColumnFlags.WidthFixed, 95);
            SetupDealColumn("Last sale price", ImGuiTableColumnFlags.WidthFixed, 105);
            ImGui.TableSetColumnEnabled(14, config.SniperHistoryDays == 0);
            ImGui.TableSetColumnEnabled(2, config.SniperUseRegionPrices);
            ImGui.TableSetColumnEnabled(12, config.SniperShowProfitEstimates);
            ImGui.TableSetupScrollFreeze(0, 1);
            ImGui.TableHeadersRow();
            var sortedDeals = deals.ToList();
            var sorting = ImGui.TableGetSortSpecs();
            if (sorting.SpecsCount > 0)
            {
                var spec = sorting.Specs[0];
                Func<SniperDeal, IComparable> key = spec.ColumnIndex switch
                {
                    0 => deal => deal.IsOneGilAlert ? "1 gil" : "Deal",
                    1 => deal => deal.ItemName,
                    2 => deal => deal.DataCenterName ?? "",
                    3 => deal => deal.WorldName,
                    4 => deal => deal.IsHq,
                    5 => deal => deal.Quantity,
                    6 => deal => deal.PricePerUnit,
                    7 => deal => deal.MedianSalePrice,
                    9 => deal => deal.DiscountPercent,
                    10 => deal => deal.SalesPerDay,
                    11 => deal => deal.LastSaleAt is { } at ? -at.UtcTicks : long.MaxValue,
                    8 => deal => deal.RoiPercent(config.SniperResaleTaxPercent, config.SniperPurchaseFeePercent),
                    14 => deal => deal.LastSalePrice ?? 0,
                    12 => deal => deal.EstimatedUnitProfit(config.SniperResaleTaxPercent, config.SniperPurchaseFeePercent),
                    _ => deal => deal.EstimatedUnitSaving(config.SniperPurchaseFeePercent)
                };
                sortedDeals = spec.SortDirection == ImGuiSortDirection.Ascending
                    ? sortedDeals.OrderBy(key).ThenBy(deal => deal.ItemName).ToList()
                    : sortedDeals.OrderByDescending(key).ThenBy(deal => deal.ItemName).ToList();
            }
            else
            {
                sortedDeals = sortedDeals.OrderBy(deal => deal.MedianSalePrice > 0 &&
                    (deal.EstimatedUnitProfit(config.SniperResaleTaxPercent, config.SniperPurchaseFeePercent) < 0 ||
                     deal.RoiPercent(config.SniperResaleTaxPercent, config.SniperPurchaseFeePercent) < 0)).ToList();
            }
            void Cell(string text, string help, bool alert = false, bool unknownHistory = false, bool slowSales = false, bool healthySales = false, bool strongSales = false, bool hqQuality = false)
            {
                ImGui.TableNextColumn();
                if (hqQuality) ImGui.TextColored(new Vector4(0.3f, 0.85f, 1f, 1f), text);
                else if (strongSales) ImGui.TextColored(new Vector4(0.15f, 0.9f, 0.25f, 1f), text);
                else if (healthySales) ImGui.TextColored(new Vector4(0.6f, 1f, 0.65f, 1f), text);
                else if (slowSales) ImGui.TextColored(new Vector4(1f, 0.55f, 0.1f, 1f), text);
                else if (unknownHistory) ImGui.TextColored(new Vector4(1f, 0.85f, 0.2f, 1f), text);
                else if (alert) ImGui.TextColored(new Vector4(1f, 0.35f, 0.25f, 1f), text);
                else ImGui.TextWrapped(text);
                SniperMetricHelp(help);
            }
            var pageCount = Math.Max(1, (sortedDeals.Count + 99) / 100);
            var page = Math.Clamp(buyList ? buyListPage : sniperDealsPage, 0, pageCount - 1);
            if (buyList) buyListPage = page; else sniperDealsPage = page;
            foreach (var deal in sortedDeals.Skip(page * 100).Take(100))
            {
                ImGui.TableNextRow();
                var hasMedian = deal.MedianSalePrice > 0;
                var missing = "No qualifying same-quality sales baseline is attached to this row. 1-gil alerts do not require sales history, so value and profit can be unknown.";
                var unitProfit = deal.EstimatedUnitProfit(config.SniperResaleTaxPercent, config.SniperPurchaseFeePercent);
                var unitSaving = deal.EstimatedUnitSaving(config.SniperPurchaseFeePercent);
                var purchase = decimal.Ceiling(deal.EstimatedUnitCost(config.SniperPurchaseFeePercent) * deal.Quantity);
                Cell(deal.IsOneGilAlert ? "1 gil" : "Deal",
                    deal.IsOneGilAlert ? "Listing priced at 1 gil per item. These alerts bypass ordinary deal filters. When Skip 1 gil lookup is enabled, matching-quality history must meet your minimum sales before the alert appears." : "Listing qualifies against your configured sales-median threshold.", deal.IsOneGilAlert, deal.IsOneGilAlert && deal.LastSaleAt is null);
                if (buyList)
                {
                    ImGui.TableNextColumn();
                    var selectedOffer = selectedBuyOffers.Contains(deal.Key);
                    if (ImGui.Checkbox($"##buySelect{deal.Key}", ref selectedOffer)) { if (selectedOffer) selectedBuyOffers.Add(deal.Key); else selectedBuyOffers.Remove(deal.Key); }
                    ImGui.SameLine();
                    if (ImGui.SmallButton($"X##buyRemove{deal.Key}")) pendingBuyListRemoval = deal;
                    ImGui.SameLine();
                    ImGui.TextUnformatted(deal.ItemName);
                }
                else Cell(deal.ItemName,
                    $"{deal.ItemName}\nLive listing received: {deal.DetectedAt.ToLocalTime():g}. Purchases are manual; availability can change.", deal.IsOneGilAlert, deal.IsOneGilAlert && deal.LastSaleAt is null);
                if (ImGui.BeginPopupContextItem($"dealMenu-{deal.Key}"))
                {
                    if (!buyList && ImGui.MenuItem("Add to buy list"))
                    {
                        config.SniperBuyList ??= [];
                        foreach (var row in sniper.TakeItemForBuyList(deal.ItemName))
                            if (!config.SniperBuyList.Any(saved => saved.Key == row.Key)) config.SniperBuyList.Add(row);
                        save();
                    }
                    if (ImGui.MenuItem("Copy item name")) ImGui.SetClipboardText(deal.ItemName);
                    if (buyList)
                    {
                        ImGui.BeginDisabled(!controller.CanSearchBuyListItem);
                        if (ImGui.MenuItem("Search this offer (requires open marketboard)"))
                        {
                            ImGui.SetClipboardText(deal.ItemName);
                            buyListSearchMessage = "";
                            dispatch(() => controller.SearchBuyListItem(deal.ItemId));
                        }
                        if (ImGui.MenuItem("Paste clipboard and search"))
                        {
                            var clipboardName = ImGui.GetClipboardText()?.Trim();
                            var selectedItem = sniper.MarketableItems.FirstOrDefault(item => string.Equals(item.Name, clipboardName, StringComparison.CurrentCultureIgnoreCase));
                            if (selectedItem is not null) dispatch(() => controller.SearchBuyListItem(selectedItem.ItemId));
                            else buyListSearchMessage = "Clipboard must contain an exact marketable item name. Use Copy item name first.";
                        }
                        ImGui.EndDisabled();
                    }
                    if (buyList && ImGui.MenuItem("Remove item from buy list")) { config.SniperBuyList.Remove(deal); save(); }
                    ImGui.EndPopup();
                }
                Cell(deal.DataCenterName ?? "—", "Data Center containing the listing's server. A dash means its Data Center could not be resolved.");
                Cell(deal.WorldName, "Server where this listing was received. Visit this server to check and purchase it manually.");
                Cell(deal.IsHq ? "HQ" : "NQ", "HQ and NQ sales are compared separately. HQ is highlighted cyan.", hqQuality: deal.IsHq);
                Cell(deal.Quantity.ToString("N0"), $"{deal.Quantity:N0} items in this stack. Estimated purchase cost including the {config.SniperPurchaseFeePercent:0.##}% assumed fee: {purchase:N0} gil.");
                Cell(deal.PricePerUnit.ToString("N0"),
                    $"Listed price per item: {deal.PricePerUnit:N0} gil.\nStack before fees: {(ulong)deal.Quantity * deal.PricePerUnit:N0} gil.\nEstimated stack purchase: {deal.Quantity:N0} × {deal.PricePerUnit:N0} × (1 + {config.SniperPurchaseFeePercent:0.##}% fee) = {purchase:N0} gil, rounded up. Actual fees vary.", deal.IsOneGilAlert, deal.IsOneGilAlert && deal.LastSaleAt is null);
                Cell(hasMedian ? deal.MedianSalePrice.ToString("N0") : "—", hasMedian
                    ? $"Middle same-quality sale price from {deal.SalesInHistoryWindow:N0} recorded transactions {(deal.HistoryDays == 0 ? "of any age (returned sample only)" : $"in {deal.HistoryDays} days")}. History checked: {deal.HistoryFetchedAt?.ToLocalTime().ToString("g") ?? "unknown"}. Restart watching to refresh the baseline."
                    : missing);
                var roi = deal.RoiPercent(config.SniperResaleTaxPercent, config.SniperPurchaseFeePercent);
                Cell(hasMedian ? $"{roi:0.0}%" : "—", "Estimated ROI = estimated resale profit divided by purchase cost including assumed fees, times 100. Uses recorded median; actual returns may differ. " +
                    (roi < 0 ? "Red: estimated loss after fees." : roi >= 100 ? "Green: estimated return is at least 100% of purchase cost." : roi >= 25 ? "Light green: estimated return is 25% to under 100% of purchase cost." : "Normal color: estimated return is 0% to under 25%."),
                    alert: hasMedian && roi < 0,
                    healthySales: hasMedian && roi >= 25 && roi < 100,
                    strongSales: hasMedian && roi >= 100);
                Cell(hasMedian ? $"{deal.DiscountPercent:0.0}% cheaper" : "—", hasMedian
                    ? $"Listing {deal.PricePerUnit:N0} versus median {deal.MedianSalePrice:N0}: {deal.DiscountPercent:0.0}% cheaper before purchase fees." +
                        (deal.DiscountPercent >= 50 ? " Green: at least 50% below the recorded sales median." : deal.DiscountPercent >= 25 ? " Light green: 25% to under 50% below the recorded sales median." : "") +
                        " A large discount does not guarantee resale profit or demand."
                    : missing,
                    healthySales: hasMedian && deal.DiscountPercent >= 25 && deal.DiscountPercent < 50,
                    strongSales: hasMedian && deal.DiscountPercent >= 50);
                var coverageText = deal.SampleCoverageDays is { } days
                    ? days < 1 ? $"{days * 24:0.##} hours" : $"{days:0.##} days" : "unknown";
                var sampleHelp = $"{deal.SalesInHistoryWindow:N0} same-quality sales in the returned sample (up to {UniversalisClient.SniperHistoryEntryLimit:N0} HQ/NQ sales combined). Oldest returned sale to history check: {coverageText}.";
                Cell(deal.HasSalesPerDayEstimate && hasMedian ? deal.SalesPerDay.ToString("0.00") : "—", hasMedian
                    ? sampleHelp + (deal.HistoryDays == 0 || deal.HistoryWasCapped
                        ? " Estimated sales/day uses that sampled time coverage, not the configured maximum age. Capped samples may not represent the full history; demand on this server can differ."
                        : $" Sales/day uses the full configured {deal.HistoryDays}-day window because the returned sample did not reach the cap.")
                        + (!deal.HasSalesPerDayEstimate ? " Not enough dated sales to estimate a daily rate." : "")
                        + (deal.HasSalesPerDayEstimate && deal.SalesPerDay < 1 ? " Orange warning: fewer than one estimated sale per day. Resale may be slow and the price estimate less dependable." : deal.HasSalesPerDayEstimate && deal.SalesPerDay <= 3 ? " Yellow warning: one to three estimated sales per day. Resale may be slow." : deal.HasSalesPerDayEstimate && deal.SalesPerDay >= 30 ? " Green: at least 30 estimated sale transactions per day, indicating an active market in this scope. This does not guarantee fast resale on your world." : deal.HasSalesPerDayEstimate && deal.SalesPerDay >= 15 ? " Light green: 15 to under 30 estimated sale transactions per day, indicating healthy activity in this scope. This does not guarantee fast resale." : "") : missing,
                    unknownHistory: hasMedian && deal.HasSalesPerDayEstimate && deal.SalesPerDay >= 1 && deal.SalesPerDay <= 3,
                    slowSales: hasMedian && deal.HasSalesPerDayEstimate && deal.SalesPerDay < 1,
                    healthySales: hasMedian && deal.HasSalesPerDayEstimate && deal.SalesPerDay >= 15 && deal.SalesPerDay < 30,
                    strongSales: hasMedian && deal.HasSalesPerDayEstimate && deal.SalesPerDay >= 30);
                var saleAgeDays = deal.LastSaleAt is { } latestSale ? (DateTimeOffset.UtcNow - latestSale).TotalDays : 0;
                var veryOldSale = deal.HistoryDays == 0 && saleAgeDays > 30;
                var recentSale = deal.LastSaleAt is not null && saleAgeDays * 1440 >= 1 && saleAgeDays * 1440 <= 120;
                Cell(deal.LastSaleAt is { } lastAt ? Age(lastAt) : "—", deal.LastSaleAt is { } saleAt
                    ? $"Most recent same-quality sale in the sample: {saleAt.ToLocalTime():g}. Older sales can mean a less current value estimate. " + (recentSale ? "Green: the most recent recorded sale was 1–120 minutes ago, indicating recent activity. One recent sale does not guarantee fast resale." : veryOldSale ? "Red: last sale is over 30 days old in any-age mode." : saleAgeDays > 7 ? "Orange: last sale is over 7 days old." : saleAgeDays >= 3 ? "Yellow: last sale is 3 to 7 days old." : "Normal color: last sale is less than 3 days old and outside the recent-sale green range.") : missing,
                    alert: veryOldSale,
                    unknownHistory: !veryOldSale && saleAgeDays >= 3 && saleAgeDays <= 7,
                    slowSales: !veryOldSale && saleAgeDays > 7,
                    strongSales: recentSale);
                Cell(hasMedian ? decimal.Floor(unitProfit).ToString("N0") : "—", hasMedian
                    ? $"Estimated resale profit per item:\n{deal.MedianSalePrice:N0} median × (1 − {config.SniperResaleTaxPercent:0.##}% resale tax) − {deal.PricePerUnit:N0} asking price × (1 + {config.SniperPurchaseFeePercent:0.##}% purchase fee).\nWhole stack ({deal.Quantity:N0} items): {decimal.Floor(unitProfit * deal.Quantity):N0} gil estimated profit. Rounded down; real prices and fees vary." + (unitProfit < 0 ? " Red: the estimated resale would lose gil after the assumed fees." : "") : missing, alert: hasMedian && unitProfit < 0);
                Cell(hasMedian ? decimal.Floor(unitSaving).ToString("N0") : "—", hasMedian
                    ? $"Purchase savings versus median: {deal.MedianSalePrice:N0} minus asking price including {config.SniperPurchaseFeePercent:0.##}% assumed purchase fee.\nWhole stack ({deal.Quantity:N0} items): {decimal.Floor(unitSaving * deal.Quantity):N0} gil estimated savings. This is purchase savings before resale." + (unitSaving < 0 ? " Red: the estimated purchase cost exceeds the sales median." : "") : missing, alert: hasMedian && unitSaving < 0);
                Cell(deal.LastSalePrice is { } lastPrice ? lastPrice.ToString("N0") : "—",
                    deal.LastSaleAt is { } soldAt && deal.LastSalePrice is not null
                        ? $"Most recent recorded same-quality sale in the selected market scope: {deal.LastSalePrice:N0} gil per item at {soldAt.ToLocalTime():g}. This is one sale, not the median; it may be old in any-age mode."
                        : "No dated same-quality sale is available yet.");
            }
            ImGui.EndTable();
            if (ImGui.Button("Previous page")) { if (buyList) buyListPage = Math.Max(0, buyListPage - 1); else sniperDealsPage = Math.Max(0, sniperDealsPage - 1); }
            ImGui.SameLine(); ImGui.TextUnformatted($"Page {(buyList ? buyListPage : sniperDealsPage) + 1} / {Math.Max(1, (deals.Length + 99) / 100)} · 100 rows per page");
            ImGui.SameLine(); if (ImGui.Button("Next page")) { if (buyList) buyListPage = Math.Min((deals.Length - 1) / 100, buyListPage + 1); else sniperDealsPage = Math.Min((deals.Length - 1) / 100, sniperDealsPage + 1); }
        }
    }

    private MarketSale? SavedListingLastSale(ulong retainerId, RetainerListingCacheEntry listing) =>
        dashboard.Rows.FirstOrDefault(row => row.RetainerId == retainerId && row.Listing.ItemId == listing.ItemId && row.Listing.IsHq == listing.IsHq)?.LastRecordedSale;

    private static void SniperMetricHelp(string message)
    {
        if (!ImGui.IsItemHovered()) return;
        ImGui.BeginTooltip();
        ImGui.PushTextWrapPos(430);
        ImGui.TextUnformatted(message);
        ImGui.PopTextWrapPos();
        ImGui.EndTooltip();
    }

    private static bool BeginColoredTab(string name, Vector4 color, ImGuiTabItemFlags flags = ImGuiTabItemFlags.None)
    {
        ImGui.PushStyleColor(ImGuiCol.Tab, color * new Vector4(.60f, .60f, .60f, 1));
        ImGui.PushStyleColor(ImGuiCol.TabHovered, Vector4.Min(color * new Vector4(1.25f, 1.25f, 1.25f, 1), Vector4.One));
        ImGui.PushStyleColor(ImGuiCol.TabActive, color);
        bool visible = ImGui.BeginTabItem(name, flags);
        ImGui.PopStyleColor(3);
        return visible;
    }

    private void DrawDesynthesis()
    {
        DrawListScope(RuleList.Desynthesis);
        ImGui.TextWrapped("Run Desynthesis processes all copies of listed items in your four carried bags and armoury chest. Listed, unprotected armoury items are moved into a free carried slot and verified before desynthesis. Exceptions, saved gear sets, collectables and items you cannot desynthesize are skipped. Melded copies ask before retrieving materia and continuing; No skips that copy. Add or remove items here or through their inventory right-click menu. Settings backups include the shared list. Character overrides stay local.");
        var markItems = config.MarkDesynthesisItems;
        if (ImGui.Checkbox("Blue fill on items in the desynthesis list", ref markItems)) { config.MarkDesynthesisItems = markItems; save(); }
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Marks listed item types in carried bags, chocobo saddlebags and armoury chest, including HQ copies. This marks list membership, not eligibility: exceptions and gear-set protections still apply. Red saved-gear-set markers take priority in the armoury chest.");
        var inventoryButton = config.ShowInventoryDesynthesisButton;
        if (ImGui.Checkbox("Show Desynth now on the Inventory window", ref inventoryButton)) { config.ShowInventoryDesynthesisButton = inventoryButton; save(); }
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Same action as Run Desynthesis. The number is how many listed, unprotected items a run would desynthesize. It becomes a Stop button during a run.");
        var askAfterDuty = config.AskDesynthesisAfterDuty;
        if (ImGui.Checkbox("Ask after a duty", ref askAfterDuty)) { config.AskDesynthesisAfterDuty = askAfterDuty; save(); }
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("When you leave a duty, a small window shows the gear you got there and asks which pieces to desynthesize. Only the pieces you tick are used, once. Gear you already had, saved gear sets and Exceptions are never offered.");
        var useBroth = config.UseBaconBroth;
        ImGui.BeginDisabled(desynthesis.IsRunning);
        if (ImGui.Checkbox("Use Bacon Broth", ref useBroth)) { config.UseBaconBroth = useBroth; save(); }
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Use Bacon Broth before desynthesis. Prefer HQ over NQ; an existing Bacon Broth food buff is reused. If another food buff is active, choose Replace food, Continue or Stop. If Bacon Broth cannot be used, choose Continue or Stop.");
        var useCalm = config.UseTinkersCalm;
        ImGui.BeginDisabled(desynthesis.IsRunning);
        if (ImGui.Checkbox("Use Tinker's Calm", ref useCalm)) { config.UseTinkersCalm = useCalm; save(); }
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Use Tinker's Calm (medicine, 10 minutes) before desynthesis. Prefer HQ over NQ; an active Tinker's Calm is reused. If another medicine buff is active or Tinker's Calm cannot be used, choose Continue or Stop.");
        var renewCalm = config.RenewTinkersCalm;
        ImGui.BeginDisabled(desynthesis.IsRunning || !config.UseTinkersCalm);
        if (ImGui.Checkbox("Renew Tinker's Calm when it runs out", ref renewCalm)) { config.RenewTinkersCalm = renewCalm; save(); }
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Uses another Tinker's Calm before the next item once the buff runs out. Off: used once per run.");
        ImGui.BeginDisabled(UiBusy || vendor.IsRunning || ventures.IsRunning);
        if (ImGui.Button("Grab carried inventory"))
            dispatch(() => desynthesisSnapshot = desynthesis.Snapshot(false, out desynthesisSnapshotStatus));
        ImGui.SameLine();
        if (ImGui.Button("Grab chocobo saddlebag"))
            dispatch(() => desynthesisSnapshot = desynthesis.Snapshot(true, out desynthesisSnapshotStatus));
        ImGui.TextWrapped(desynthesisSnapshotStatus);
        foreach (var id in desynthesisSnapshot.Where(id => !config.Edit(RuleList.Desynthesis).Items.Contains(id)).ToArray())
        {
            ImGui.PushID("desynthSnapshot" + id);
            bool listed = config.Edit(RuleList.Desynthesis).Items.Contains(id);
            if (ImGui.SmallButton(listed ? "Remove" : "Add"))
            { if (listed) config.Edit(RuleList.Desynthesis).Items.Remove(id); else config.Edit(RuleList.Desynthesis).Items.Add(id); save(); }
            ImGui.SameLine(); ImGui.TextUnformatted(ItemName(id)); ImGui.PopID();
        }
        ImGui.Separator();
        DrawGearSets();
        ImGui.Separator();
        ImGui.InputText("Search desynthesis items", ref desynthesisSearch, 128);
        if (!string.IsNullOrWhiteSpace(desynthesisSearch))
            foreach (var item in itemChoices.Where(item => desynthesizableIds.Contains(item.ItemId)
                && item.Name.Contains(desynthesisSearch.Trim(), StringComparison.CurrentCultureIgnoreCase)).Take(25))
            {
                ImGui.PushID((int)item.ItemId);
                bool listed = config.Edit(RuleList.Desynthesis).Items.Contains(item.ItemId);
                if (ImGui.SmallButton(listed ? "Remove" : "Add"))
                { if (listed) config.Edit(RuleList.Desynthesis).Items.Remove(item.ItemId); else config.Edit(RuleList.Desynthesis).Items.Add(item.ItemId); save(); }
                ImGui.SameLine(); ImGui.TextUnformatted(item.Name); ImGui.PopID();
            }
        ImGui.Separator();
        ImGui.TextUnformatted($"Desynthesis list · {config.Edit(RuleList.Desynthesis).Items.Count}");
        foreach (var id in config.Edit(RuleList.Desynthesis).Items.ToArray())
        {
            ImGui.PushID("desynth" + id);
            if (ImGui.SmallButton("Remove")) { config.Edit(RuleList.Desynthesis).Items.Remove(id); save(); }
            ImGui.SameLine(); ImGui.TextUnformatted(ItemName(id)); ImGui.PopID();
        }
        ImGui.EndDisabled();
    }

    internal void ShowGearSet(uint itemId)
    {
        var set = GearSets?.Value.FirstOrDefault(set => set.Pieces.Any(piece => piece.ItemId == itemId));
        gearSetSearch = set?.Name ?? ItemName(itemId);
        IsOpen = openDesynthesisTab = openGearSets = true;
    }

    private void DrawGearSets()
    {
        if (openGearSets) { openGearSets = false; ImGui.SetNextItemOpen(true); }
        if (GearSets is null || !ImGui.CollapsingHeader("Dungeons and gear sets")) return;
        ImGui.TextWrapped("Tick a dungeon to put all its gear on the list. Every run then desynthesizes all copies you carry, now and later. Saved gear sets and Exceptions stay protected, and gear you can sell is not added by a tick.");
        ImGui.InputText("Search dungeons and gear", ref gearSetSearch, 128);
        var seenCount = config.DutyGearSeen.Sum(duty => duty.Value.Count);
        if (gearSetSearch != gearSetSearched || seenCount != gearSetSeen)
        {
            if (seenCount != gearSetSeen) dungeons = Dungeons(GearSets.Value);
            gearSetSearched = gearSetSearch;
            gearSetSeen = seenCount;
            var search = gearSetSearch.Trim();
            dungeonResults = search.Length < 3 ? [] : dungeons.Where(dungeon => dungeon.Matches(search)).Take(20).ToList();
            var dropped = dungeonResults.SelectMany(dungeon => dungeon.Pieces).Select(piece => piece.ItemId).ToHashSet();
            // Sets that only come from the dungeons above would be listed twice.
            gearSetResults = search.Length < 3 ? [] : GearSets.Value.Where(set => set.Matches(search) && !set.Pieces.All(piece => dropped.Contains(piece.ItemId))).Take(20).ToList();
        }
        var list = config.Edit(RuleList.Desynthesis).Items;
        var listed = list.ToHashSet();
        if (gearSetSearch.Trim().Length < 3)
        {
            foreach (var group in dungeons.GroupBy(dungeon => dungeon.Group))
            {
                var all = group.Count(dungeon => dungeon.Ticked.Count > 0 && dungeon.Ticked.All(piece => listed.Contains(piece.ItemId)));
                if (!ImGui.TreeNode($"{group.Key} - {all}/{group.Count()} ticked###dungeons{group.Key}")) continue;
                foreach (var dungeon in group) DrawDungeon(dungeon, list, listed);
                ImGui.TreePop();
            }
            return;
        }
        if (dungeonResults.Count + gearSetResults.Count == 0) { ImGui.TextDisabled("Nothing found."); return; }
        foreach (var dungeon in dungeonResults) DrawDungeon(dungeon, list, listed);
        if (gearSetResults.Count > 0) ImGui.TextDisabled("Other gear sets");
        foreach (var set in gearSetResults)
            DrawGearGroup("gearSet" + set.Pieces[0].ItemId, $"{set.Name} - item level {set.ItemLevel}{(set.Sellable ? " - can be sold" : "")}", set.Pieces, set.Pieces, list, listed);
        if (dungeonResults.Count == 20 || gearSetResults.Count == 20) ImGui.TextDisabled("Only the first 20 are shown. Type more of the name to narrow it down.");
    }

    private void DrawDungeon(Dungeon dungeon, List<uint> list, HashSet<uint> listed) =>
        DrawGearGroup("dungeon" + dungeon.Id, $"{dungeon.Name} ({dungeon.Level})", dungeon.Pieces, dungeon.Ticked, list, listed);

    /// <param name="ticked">The pieces the checkbox adds or removes.</param>
    private void DrawGearGroup(string id, string label, IReadOnlyList<GearPiece> pieces, IReadOnlyList<GearPiece> ticked, List<uint> list, HashSet<uint> listed)
    {
        ImGui.PushID(id);
        var on = ticked.Count > 0 && ticked.All(piece => listed.Contains(piece.ItemId));
        ImGui.BeginDisabled(ticked.Count == 0);
        if (ImGui.Checkbox("##all", ref on))
        {
            var ids = ticked.Select(piece => piece.ItemId).ToHashSet();
            if (on) list.AddRange(ids.Where(item => !listed.Contains(item))); else list.RemoveAll(ids.Contains);
            save();
        }
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip(ticked.Count == 0 ? "All of this gear can be sold. Open it to add single pieces."
            : on ? $"Takes these {ticked.Count} pieces off the list. Dungeons that share this gear change too." : $"Adds {ticked.Count} pieces to the list.");
        ImGui.SameLine();
        if (ImGui.TreeNode($"{label} - {pieces.Count(piece => listed.Contains(piece.ItemId))}/{pieces.Count} on the list###pieces"))
        {
            foreach (var piece in pieces)
            {
                ImGui.PushID((int)piece.ItemId);
                var has = listed.Contains(piece.ItemId);
                if (ImGui.Checkbox(piece.Name, ref has)) { if (has) list.Add(piece.ItemId); else list.Remove(piece.ItemId); save(); }
                if (piece.Sellable) { ImGui.SameLine(); ImGui.TextDisabled("can be sold"); }
                ImGui.PopID();
            }
            ImGui.TreePop();
        }
        ImGui.PopID();
    }

    private void DrawAutoVendor()
    {
        var scope = config.UseRegionPrices
            ? "the home-world region plus Oceania (Materia)"
            : config.UseDataCenterPrices
                ? $"the {homeWorld()?.DataCenterName ?? "home-world"} Data Center"
                : "your home world";
        ImGui.TextWrapped("Retainer sell checks marketable carried inventory by default and sells whole stacks whose matching HQ/NQ market listing is at or below the threshold. Items on the whitelist bypass both the marketability and price checks. It uses the price scope from Settings and skips Exceptions, saved gear-set items, and your own retainer listings for normal price checks.");
        ImGui.TextWrapped("Summon a retainer and open “Sell items in your inventory” before starting. For each qualifying item, the plugin uses the retainer's “Have Retainer Sell Items” action, which sells it for the same base gil as an NPC shop; it does not create a marketboard listing. Whitelisted items bypass market-price checks, and bound items can be sold only through this whitelist. Exceptions and saved gear-set items remain protected; the game decides whether each selected item can be sold. The plugin verifies the inventory change before continuing.");
        ImGui.TextDisabled($"Price scope: {scope}. Missing, incomplete, or failed price checks are skipped. Retainer sales cannot be undone; add items to Don't vendor below to protect them from NPC sales while keeping marketboard listing eligibility. Saved gear-set items are protected automatically.");

        ImGui.BeginDisabled(UiBusy || ventures.IsRunning || vendor.IsRunning);
        var threshold = config.AutoVendorPriceThreshold;
        ImGui.SetNextItemWidth(170);
        if (ImGui.InputInt("Sell through retainer at or below (gil per item)", ref threshold))
        {
            config.AutoVendorPriceThreshold = threshold;
            config.Normalize();
            save();
        }
        ImGui.EndDisabled();

        ImGui.Separator();
        if (ImGui.CollapsingHeader($"Retainer sale whitelist · {config.Edit(RuleList.Sell).Items.Count}##saleWhitelistSection"))
        {
        DrawListScope(RuleList.Sell);
        ImGui.TextWrapped("Items on this list skip the marketability and price checks and are sent straight to the retainer sale action at NPC base value. Other eligible stacks still need a matching market price and skip your own retainer listings. Exceptions, saved gear-set items, and bound items stay protected; the game still decides whether each whitelisted item can be sold.");
        ImGui.BeginDisabled(UiBusy || ventures.IsRunning || vendor.IsRunning);
        if (ImGui.Button(vendor.RetainerSaleInventorySnapshotAt is null ? "Grab carried inventory" : "Refresh carried inventory"))
        {
            dispatch(vendor.SnapshotSaleWhitelistInventory);
            retainerSaleSelection = null;
        }
        ImGui.EndDisabled();
        if (vendor.RetainerSaleInventorySnapshotError is { } saleInventoryError)
            ImGui.TextWrapped(saleInventoryError);
        else if (vendor.RetainerSaleInventorySnapshotAt is { } saleSnapshotAt)
            ImGui.TextDisabled($"Carried inventory refreshed · {vendor.RetainerSaleInventoryCandidates.Select(item => item.ItemId).Distinct().Count()} item(s), including nonmarketable · {vendor.RetainerSaleInventoryOmitted} bound or unnamed stack(s) omitted · {saleSnapshotAt:HH:mm:ss}.");
        else
            ImGui.TextDisabled("Refresh carried inventory to fill the picker, or search the full item list.");

        ImGui.BeginDisabled(UiBusy || ventures.IsRunning || vendor.IsRunning);
        ImGui.SetNextItemWidth(360);
        ImGui.InputText("Search item names", ref retainerSaleSearch, 128);
        if (!StringComparer.CurrentCultureIgnoreCase.Equals(retainerSaleSearch, retainerSaleSearchCache))
            retainerSaleSelection = null;
        RefreshMatches(retainerSaleSearch, ref retainerSaleSearchCache, ref retainerSaleMatches);
        var saleSearch = retainerSaleSearch.Trim();
        var saleInventoryItems = vendor.RetainerSaleInventoryCandidates
            .Where(item => saleSearch.Length == 0 || item.Name.Contains(saleSearch, StringComparison.CurrentCultureIgnoreCase))
            .GroupBy(item => item.ItemId)
            .Select(group => new ItemChoice(group.Key, group.First().Name))
            .ToList();
        var availableSaleMatches = saleInventoryItems.Concat(retainerSaleMatches)
            .Where(item => !config.Edit(RuleList.Sell).Items.Contains(item.ItemId) &&
                !config.Active(RuleList.Exceptions).Items.Contains(item.ItemId))
            .GroupBy(item => item.ItemId)
            .Select(group => group.First())
            .ToList();
        var saleWhitelistPreview = retainerSaleSelection is { } selectedSaleItem
            ? $"{selectedSaleItem.Name}  ·  #{selectedSaleItem.ItemId}"
            : "Select an inventory or matching item...";
        ImGui.SetNextItemWidth(420);
        if (ImGui.BeginCombo("Whitelist item", saleWhitelistPreview))
        {
            if (availableSaleMatches.Count == 0)
                ImGui.TextDisabled(retainerSaleSearch.Trim().Length < 2 && saleInventoryItems.Count == 0
                    ? "Enter at least two characters to search the item list."
                    : "No additional matching or carried items found.");
            foreach (var item in availableSaleMatches)
            {
                var label = $"{item.Name}  ·  #{item.ItemId}";
                if (ImGui.Selectable(label, retainerSaleSelection?.ItemId == item.ItemId))
                    retainerSaleSelection = item;
            }
            ImGui.EndCombo();
        }
        var canAddSaleItem = retainerSaleSelection is { } chosenSaleItem &&
            !config.Edit(RuleList.Sell).Items.Contains(chosenSaleItem.ItemId) &&
            !config.Active(RuleList.Exceptions).Items.Contains(chosenSaleItem.ItemId);
        ImGui.BeginDisabled(!canAddSaleItem);
        if (ImGui.Button("Add to retainer sale whitelist") && retainerSaleSelection is { } addSaleItem)
        {
            config.Edit(RuleList.Sell).Items.Add(addSaleItem.ItemId);
            config.Normalize();
            save();
            retainerSaleSelection = null;
        }
        ImGui.EndDisabled();
        ImGui.EndDisabled();

        ImGui.Separator();
        ImGui.TextUnformatted($"Always sell · {config.Edit(RuleList.Sell).Items.Count}");
        if (config.Edit(RuleList.Sell).Items.Count == 0)
            ImGui.TextDisabled("No items are whitelisted. All other eligible stacks use the market-price threshold.");
        else
        {
            if (ImGui.BeginChild("##retainerSaleWhitelist", new Vector2(0, 150), true))
            {
                foreach (var itemId in config.Edit(RuleList.Sell).Items.ToArray())
                {
                    var name = itemChoices.FirstOrDefault(item => item.ItemId == itemId)?.Name ?? $"Item {itemId}";
                    ImGui.PushID((int)itemId);
                    ImGui.TextUnformatted($"{name}  ·  #{itemId}");
                    ImGui.SameLine();
                    ImGui.BeginDisabled(UiBusy || ventures.IsRunning || vendor.IsRunning);
                    if (ImGui.SmallButton("Remove"))
                    {
                        config.Edit(RuleList.Sell).Items.Remove(itemId);
                        config.Normalize();
                        save();
                    }
                    ImGui.EndDisabled();
                    ImGui.PopID();
                }
            }
            ImGui.EndChild();
        }

        }
        ImGui.Separator();
        if (ImGui.CollapsingHeader($"Don't vendor · {config.Edit(RuleList.DontVendor).Items.Count}##dontVendorSection"))
        {
        DrawListScope(RuleList.DontVendor);
        ImGui.PushID("dontVendor");
        ImGui.TextWrapped("Protect these items from NPC sales, even if they are whitelisted. Start listing items and batch marketboard listings can still list them under the normal listing rules. Applies to HQ and NQ.");
        ImGui.BeginDisabled(UiBusy || ventures.IsRunning || vendor.IsRunning);
        ImGui.SetNextItemWidth(360);
        ImGui.InputText("Search item names", ref dontVendorSearch, 128);
        if (!StringComparer.CurrentCultureIgnoreCase.Equals(dontVendorSearch, dontVendorSearchCache))
            dontVendorSelection = null;
        RefreshMatches(dontVendorSearch, ref dontVendorSearchCache, ref dontVendorMatches);
        var protectedSearch = dontVendorSearch.Trim();
        var protectedInventoryItems = vendor.RetainerSaleInventoryCandidates
            .Where(item => protectedSearch.Length == 0 || item.Name.Contains(protectedSearch, StringComparison.CurrentCultureIgnoreCase))
            .GroupBy(item => item.ItemId)
            .Select(group => new ItemChoice(group.Key, group.First().Name))
            .ToList();
        var availableProtectedMatches = protectedInventoryItems.Concat(dontVendorMatches)
            .Where(item => !config.Edit(RuleList.DontVendor).Items.Contains(item.ItemId) &&
                !config.Active(RuleList.Exceptions).Items.Contains(item.ItemId))
            .GroupBy(item => item.ItemId)
            .Select(group => group.First())
            .ToList();
        var protectedItemPreview = dontVendorSelection is { } selectedProtectedItem
            ? $"{selectedProtectedItem.Name}  ·  #{selectedProtectedItem.ItemId}"
            : "Select an inventory or matching item...";
        ImGui.SetNextItemWidth(420);
        if (ImGui.BeginCombo("Don't vendor item", protectedItemPreview))
        {
            if (availableProtectedMatches.Count == 0)
                ImGui.TextDisabled(dontVendorSearch.Trim().Length < 2 && protectedInventoryItems.Count == 0
                    ? "Enter at least two characters to search the item list."
                    : "No additional matching or carried items found.");
            foreach (var item in availableProtectedMatches)
            {
                var label = $"{item.Name}  ·  #{item.ItemId}";
                if (ImGui.Selectable(label, dontVendorSelection?.ItemId == item.ItemId))
                    dontVendorSelection = item;
            }
            ImGui.EndCombo();
        }
        var canAddProtectedItem = dontVendorSelection is { } chosenProtectedItem &&
            !config.Edit(RuleList.DontVendor).Items.Contains(chosenProtectedItem.ItemId) &&
            !config.Active(RuleList.Exceptions).Items.Contains(chosenProtectedItem.ItemId);
        ImGui.BeginDisabled(!canAddProtectedItem);
        if (ImGui.Button("Add to Don't vendor") && dontVendorSelection is { } addProtectedItem)
        {
            config.Edit(RuleList.DontVendor).Items.Add(addProtectedItem.ItemId);
            config.Normalize();
            save();
            dontVendorSelection = null;
        }
        ImGui.EndDisabled();
        ImGui.EndDisabled();

        ImGui.Separator();
        ImGui.TextUnformatted($"Don't vendor · {config.Edit(RuleList.DontVendor).Items.Count}");
        if (config.Edit(RuleList.DontVendor).Items.Count == 0)
            ImGui.TextDisabled("No protected items yet. Add an item above to prevent NPC sales.");
        else
        {
            if (ImGui.BeginChild("##dontVendorWhitelist", new Vector2(0, 150), true))
            {
                foreach (var itemId in config.Edit(RuleList.DontVendor).Items.ToArray())
                {
                    var name = itemChoices.FirstOrDefault(item => item.ItemId == itemId)?.Name ?? $"Item {itemId}";
                    ImGui.PushID((int)itemId);
                    ImGui.TextUnformatted($"{name}  ·  #{itemId}");
                    ImGui.SameLine();
                    ImGui.BeginDisabled(UiBusy || ventures.IsRunning || vendor.IsRunning);
                    if (ImGui.SmallButton("Remove"))
                    {
                        config.Edit(RuleList.DontVendor).Items.Remove(itemId);
                        config.Normalize();
                        save();
                    }
                    ImGui.EndDisabled();
                    ImGui.PopID();
                }
            }
            ImGui.EndChild();
        }

        ImGui.PopID();
        }
        if (!vendor.IsRunning)
        {
            ImGui.BeginDisabled(UiBusy || ventures.IsRunning);
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.12f, 0.48f, 0.2f, 1));
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.16f, 0.58f, 0.25f, 1));
            ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(0.09f, 0.4f, 0.16f, 1));
            if (ImGui.Button("Start retainer sales")) dispatch(vendor.Start);
            ImGui.PopStyleColor(3);
            ImGui.EndDisabled();
        }
        else
        {
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.12f, 0.48f, 0.2f, 1));
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.16f, 0.58f, 0.25f, 1));
            ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(0.09f, 0.4f, 0.16f, 1));
            ImGui.Button("Selling through retainer…");
            ImGui.PopStyleColor(3);
            ImGui.SameLine();
            ImGui.TextDisabled($"{vendor.Progress} / {vendor.CandidateCount} stacks");
        }
        ImGui.TextWrapped(vendor.Status);
    }

    private void StartFeedbackSend()
    {
        if (feedbackSending || string.IsNullOrWhiteSpace(feedbackMessage)) return;
        var submittedMessage = feedbackMessage.Trim();
        var version = typeof(MainWindow).Assembly.GetName().Version;
        var versionLabel = version is null ? "unknown" : $"{version.Major}.{version.Minor}.{Math.Max(version.Build, 0)}.{Math.Max(version.Revision, 0)}";
        if (isTesting) versionLabel += " (testing)";
        feedbackSending = true;
        feedbackStatus = "Sending your note…";
        _ = SendFeedbackAsync(submittedMessage, versionLabel);
    }

    private async Task SendFeedbackAsync(string message, string version)
    {
        string result;
        var sent = false;
        try
        {
            await feedback.SendAsync(message, version).ConfigureAwait(false);
            result = "Feedback sent. Thank you.";
            sent = true;
        }
        catch (Exception ex)
        {
            result = ex is InvalidOperationException
                ? ex.Message
                : "Feedback could not be sent. Check your connection and try again later.";
        }

        dispatch(() =>
        {
            feedbackSending = false;
            feedbackStatus = result;
            if (sent) feedbackMessage = "";
        });
    }

    public void SearchMarketboardItem(uint rawItemId)
    {
        var id = rawItemId >= 1_000_000 ? rawItemId - 1_000_000 : rawItemId;
        var item = sniper.MarketableItems.FirstOrDefault(item => item.ItemId == id);
        var world = homeWorld();
        if (item is null || world is null) return;
        lookupSelection = item;
        lookupHq = rawItemId >= 1_000_000;
        IsOpen = true;
        openPriceLookupTab = true;
        openRetrievedPriceTab = true;
        dispatch(() => controller.CheckManualItem(item, lookupHq, world));
    }

    private void DrawManualLookup()
    {
        ImGui.TextWrapped("Search any item and retrieve its Universalis price from your selected market scope without opening a retainer sale window. This lookup is read-only; it never changes a listing.");
        if (ImGui.BeginTabBar("##manualLookupTabs"))
        {
            if (ImGui.BeginTabItem("Search", openPriceSearchTab ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None))
            {
                openPriceSearchTab = false;
                DrawManualLookupSearch();
                ImGui.EndTabItem();
            }
            if (ImGui.BeginTabItem("Retrieved price", openRetrievedPriceTab ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None))
            {
                openRetrievedPriceTab = false;
                DrawManualLookupResult();
                ImGui.EndTabItem();
            }
            ImGui.EndTabBar();
        }
    }

    private void DrawManualLookupSearch()
    {
        ImGui.SetNextItemWidth(360);
        ImGui.InputText("Search item", ref lookupSearch, 128);
        if (!StringComparer.CurrentCultureIgnoreCase.Equals(lookupSearch, lookupSearchCache))
            lookupSelection = null;
        RefreshMatches(lookupSearch, ref lookupSearchCache, ref lookupMatches);
        if (!string.IsNullOrWhiteSpace(lookupSearch) && lookupMatches.Count > 0)
        {
            ImGui.BeginChild("##lookupMatches", new Vector2(0, Math.Min(160, lookupMatches.Count * 22 + 8)), true);
            foreach (var candidate in lookupMatches)
            {
                ImGui.PushID((int)candidate.ItemId);
                if (ImGui.Selectable($"{candidate.Name}  ·  #{candidate.ItemId}", lookupSelection?.ItemId == candidate.ItemId))
                {
                    lookupSelection = candidate;
                    lookupSearch = candidate.Name;
                    lookupSearchCache = lookupSearch;
                    lookupMatches = [];
                }
                ImGui.PopID();
            }
            ImGui.EndChild();
        }
        else if (lookupSearch.Trim().Length >= 2)
            ImGui.TextDisabled("No item names match that search.");

        if (lookupSelection is { } selected)
        {
            ImGui.TextUnformatted($"Selected: {selected.Name} · item {selected.ItemId}");
            var hq = lookupHq;
            ImGui.BeginDisabled(UiBusy || ventures.IsRunning);
            if (ImGui.Checkbox("High Quality", ref hq)) lookupHq = hq;
            ImGui.EndDisabled();
            var world = homeWorld();
            ImGui.TextUnformatted(world is null ? "Waiting for character home-world data." : $"World: {world.Name}");
            DrawItemScopeOverride(selected.ItemId, selected.Name);
            DrawItemListingCap(selected.ItemId);
            ImGui.BeginDisabled(UiBusy || ventures.IsRunning || world is null);
            if (ImGui.Button("Retrieve price") && world is not null)
                dispatch(() => controller.CheckManualItem(selected, lookupHq, world));
            ImGui.EndDisabled();
        }

        DrawItemScopeOverview();

        if (controller.ManualResultItem is not null)
        {
            ImGui.Separator();
            DrawManualLookupResult();
            ImGui.TextDisabled("The same result is available on the Retrieved price tab.");
        }
        DrawCapturedItems();
    }

    private static readonly string[] ScopeNames = ["World", "Data Center", "Region"];

    // Caps how many units of one item may be listed across all retainers (0 = no cap), plus a list of items that have one.
    private int crystalOverrideItemIndex;
    private int crystalOverrideKeep = 2000;

    private void DrawCrystalListingSettings()
    {
        var listCrystals = config.ListCrystals;
        if (ImGui.Checkbox("Start listing items also lists crystals", ref listCrystals)) { config.ListCrystals = listCrystals; save(); }
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Lists shards, crystals and clusters from the crystal inventory after your normal items, only above the amount you keep.");
        if (!config.ListCrystals) return;
        ImGui.Indent();
        var keep = config.CrystalKeepAmount;
        ImGui.SetNextItemWidth(120);
        if (ImGui.InputInt("Keep at least (each crystal)", ref keep)) { config.CrystalKeepAmount = Math.Clamp(keep, 0, 999_999); save(); }
        var perListing = config.CrystalPerListing;
        ImGui.SetNextItemWidth(120);
        if (ImGui.InputInt("Crystals per listing", ref perListing)) { config.CrystalPerListing = Math.Clamp(perListing, 1, 999); save(); }
        var maxListings = config.CrystalMaxListingsPerType;
        ImGui.SetNextItemWidth(120);
        if (ImGui.InputInt("Most listings per crystal per run", ref maxListings)) { config.CrystalMaxListingsPerType = Math.Clamp(maxListings, 1, 20); save(); }
        ImGui.TextDisabled($"Example: with {config.CrystalKeepAmount + config.CrystalPerListing * config.CrystalMaxListingsPerType:N0} of one crystal, {config.CrystalMaxListingsPerType} listing(s) of {config.CrystalPerListing:N0} are made and {config.CrystalKeepAmount:N0} kept.");

        // Item IDs 2-19 are the fire..water shards, crystals and clusters.
        var crystalIds = Enumerable.Range(2, 18).Select(id => (uint)id).ToArray();
        crystalOverrideItemIndex = Math.Clamp(crystalOverrideItemIndex, 0, crystalIds.Length - 1);
        ImGui.SetNextItemWidth(200);
        if (ImGui.BeginCombo("##crystalOverrideItem", ItemName(crystalIds[crystalOverrideItemIndex])))
        {
            for (var i = 0; i < crystalIds.Length; i++)
                if (ImGui.Selectable(ItemName(crystalIds[i]), i == crystalOverrideItemIndex)) crystalOverrideItemIndex = i;
            ImGui.EndCombo();
        }
        ImGui.SameLine();
        ImGui.SetNextItemWidth(100);
        ImGui.InputInt("##crystalOverrideKeep", ref crystalOverrideKeep);
        crystalOverrideKeep = Math.Clamp(crystalOverrideKeep, 0, 999_999);
        ImGui.SameLine();
        if (ImGui.Button("Set keep amount")) { config.CrystalKeepOverrides[crystalIds[crystalOverrideItemIndex]] = crystalOverrideKeep; save(); }
        foreach (var pair in config.CrystalKeepOverrides.OrderBy(pair => pair.Key).ToArray())
        {
            ImGui.PushID("crystalKeep" + pair.Key);
            if (ImGui.SmallButton("Remove")) { config.CrystalKeepOverrides.Remove(pair.Key); save(); }
            ImGui.SameLine();
            ImGui.TextUnformatted($"{ItemName(pair.Key)}: keep {pair.Value:N0}");
            ImGui.PopID();
        }
        ImGui.Unindent();
    }

    private void DrawItemListingCap(uint itemId)
    {
        DrawListScope(RuleList.Caps);
        var cap = (int)Math.Min(config.Edit(RuleList.Caps).Amounts.GetValueOrDefault(itemId), int.MaxValue);
        ImGui.BeginDisabled(UiBusy || ventures.IsRunning);
        ImGui.SetNextItemWidth(140);
        if (ImGui.InputInt($"Maximum listed across retainers (0 = no limit)##itemCap{itemId}", ref cap))
        {
            cap = Math.Clamp(cap, 0, 999_999);
            if (cap == 0) config.Edit(RuleList.Caps).Amounts.Remove(itemId);
            else config.Edit(RuleList.Caps).Amounts[itemId] = (uint)cap;
            save();
        }
        ImGui.EndDisabled();
        ImGui.TextDisabled("Applies to every listing run, manual or automatic: once this many units are listed across your retainers (counting ones already up), the item is skipped. It only limits new listings; existing ones keep updating. With a limit set, automatic runs refresh every retainer's listings first so the count is accurate.");
        if (config.Edit(RuleList.Caps).Amounts.Count == 0) return;
        ImGui.TextUnformatted($"Items with a listing limit · {config.Edit(RuleList.Caps).Amounts.Count}");
        if (ImGui.BeginChild("##itemCapList", new Vector2(0, Math.Min(150, config.Edit(RuleList.Caps).Amounts.Count * 24 + 8)), true))
        {
            foreach (var pair in config.Edit(RuleList.Caps).Amounts.OrderBy(pair => ItemName(pair.Key)).ToArray())
            {
                ImGui.PushID("listingCap" + pair.Key);
                if (ImGui.SmallButton("Remove")) { config.Edit(RuleList.Caps).Amounts.Remove(pair.Key); save(); }
                ImGui.SameLine();
                ImGui.TextUnformatted($"{ItemName(pair.Key)} · max {pair.Value:N0}");
                ImGui.PopID();
            }
        }
        ImGui.EndChild();
    }

    // One row for all characters and one per character, so an item can use a different market on each.
    private void DrawItemScopeOverride(uint itemId, string itemName)
    {
        var loggedIn = config.LoggedIn();
        ImGui.TextUnformatted($"Which market should {itemName} be priced against?");
        ImGui.BeginDisabled(UiBusy || automation.IsRunning || ventures.IsRunning);
        if (ImGui.BeginTable("##itemScopeRows", 2, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingFixedFit))
        {
            ImGui.TableSetupColumn("Character"); ImGui.TableSetupColumn("Market");
            ImGui.TableHeadersRow();
            foreach (var id in config.ListCharacters.Keys.OrderBy(id => id != loggedIn).ThenBy(id => config.ListCharacters[id]).Prepend(0UL))
            {
                ImGui.PushID(id.ToString());
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.AlignTextToFramePadding();
                if (id == 0) ImGui.TextUnformatted("All characters");
                else ImGui.TextColored(CharacterText, config.ListCharacters[id] + (id == loggedIn ? " (logged in)" : ""));
                ImGui.TableNextColumn();
                ImGui.SetNextItemWidth(300);
                DrawItemScopeCombo(id, itemId);
                ImGui.PopID();
            }
            ImGui.EndTable();
        }
        ImGui.EndDisabled();
        ImGui.TextDisabled("Used for pricing, price checks and undercut alerts. Data Center and Region prices come from Universalis. Retrieve the price again after changing it.");
        if (ImGui.TreeNode("More options: separate lists and copying between characters"))
        {
            DrawListScope(RuleList.Prices);
            ImGui.TreePop();
        }
    }

    private void DrawItemScopeCombo(ulong id, uint itemId)
    {
        var choice = config.ItemScopeChoice(id, itemId);
        var independent = id != 0 && config.Changes(RuleList.Prices, id)?.Independent == true;
        var normal = $"Pricing setting ({ScopeNames[config.GlobalPriceScope]})";
        var inherit = id == 0 || independent ? normal : $"Same as all characters ({ScopeNames[config.ItemScopeFor(0, itemId)]})";
        if (ImGui.BeginCombo("##market", choice switch { null => inherit, -1 => normal, { } own => ScopeNames[own] }))
        {
            void Option(string label, int? value)
            {
                if (!ImGui.Selectable(label, choice == value) || choice == value) return;
                config.SetItemScope(id, itemId, value);
                save();
            }
            Option(inherit, null);
            // Only differs from the first option while all characters have their own choice for this item.
            if (id != 0 && !independent && (choice == -1 || config.ItemScopeChoice(0, itemId) is not null)) Option(normal, -1);
            for (var scope = 0; scope <= 2; scope++) Option(ScopeNames[scope], scope);
            ImGui.EndCombo();
        }
        if (independent && ImGui.IsItemHovered())
            ImGui.SetTooltip("This character has a separate list, so choices for all characters do not apply here. Change that under More options.");
    }

    private readonly Dictionary<uint, string> scopeItemNames = [];

    // Every item with its own market, for all characters and per character. Click one to change it.
    private void DrawItemScopeOverview()
    {
        var own = config.CharacterLists.GetValueOrDefault(RuleList.Prices);
        var ids = config.Shared(RuleList.Prices).Prices.Keys.ToHashSet();
        foreach (var changes in own?.Values.AsEnumerable() ?? [])
            foreach (var key in changes.Entries.Keys)
                if (uint.TryParse(key, out var id)) ids.Add(id);
        if (ids.Count == 0) return;
        string Name(uint id) => scopeItemNames.TryGetValue(id, out var name) ? name : scopeItemNames[id] = ItemName(id);
        static string Market(int scope) => scope < 0 ? "Pricing setting" : ScopeNames[scope];
        if (!ImGui.CollapsingHeader($"Items with their own market ({ids.Count})###itemScopeOverview", ImGuiTreeNodeFlags.DefaultOpen)) return;
        ImGui.TextDisabled("Click an item to change it.");
        if (ImGui.BeginChild("##itemScopeList", new Vector2(0, Math.Min(220, ids.Count * 24 + 8)), true))
        {
            foreach (var id in ids.OrderBy(Name))
            {
                var parts = new List<string>();
                if (config.ItemScopeChoice(0, id) is { } shared) parts.Add($"All characters: {Market(shared)}");
                foreach (var character in own?.Keys.AsEnumerable() ?? [])
                    if (config.ItemScopeChoice(character, id) is { } choice)
                        parts.Add($"{config.ListCharacters.GetValueOrDefault(character) ?? "Saved character"}: {Market(choice)}");
                ImGui.PushID((int)id);
                if (ImGui.Selectable($"{Name(id)}  ·  {string.Join("  ·  ", parts)}", lookupSelection?.ItemId == id))
                {
                    lookupSelection = new ItemChoice(id, Name(id));
                    lookupSearch = lookupSearchCache = Name(id);
                    lookupMatches = [];
                }
                ImGui.PopID();
            }
        }
        ImGui.EndChild();
    }

    private void DrawManualLookupResult()
    {
        if (controller.ManualResultItem is not { } item)
        {
            ImGui.TextDisabled("Retrieve a price from Search or Captured items to see it here.");
            return;
        }

        var hq = controller.ManualResultIsHq;
        ImGui.TextUnformatted($"{item.Name} · item {item.ItemId} · {(hq ? "HQ" : "NQ")}");
        if (controller.ManualQuoteWarning is { } warning) ImGui.TextWrapped(warning);
        if (controller.IsManualLookupInProgress)
        {
            ImGui.TextDisabled(controller.ManualResultStatus ?? "Retrieving price...");
            return;
        }
        if (controller.ManualSnapshot is not { } snapshot)
        {
            ImGui.TextDisabled(controller.ManualResultStatus ?? "No Universalis result is available for this item.");
            var retryWorld = homeWorld();
            ImGui.BeginDisabled(UiBusy || ventures.IsRunning || retryWorld is null);
            if (ImGui.Button("Retry##manualLookup") && retryWorld is not null)
                dispatch(() => controller.CheckManualItem(item, hq, retryWorld));
            ImGui.EndDisabled();
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Retry this item and HQ/NQ quality using your current Pricing settings.");
            return;
        }

        DrawAge(snapshot);
        var comparable = snapshot.Listings.Where(listing => listing.IsHq == hq && !listing.OnMannequin).ToArray();
        var home = homeWorld();
        string WorldLabel(uint id, string? name) => name ?? (home?.WorldId == id ? home.Name : id > 0 ? $"World #{id}" : "Unknown world");
        var homeListing = comparable.Where(listing => listing.WorldId == snapshot.WorldId).OrderBy(listing => listing.PricePerUnit).FirstOrDefault();
        void PriceLine(string label, uint? price, DateTimeOffset? time, bool showRoi = false)
        {
            ImGui.TextUnformatted(label);
            ImGui.SameLine();
            if (price is { } gil)
            {
                ImGui.TextColored(new Vector4(1f, 0.85f, 0.25f, 1f), $"{gil:N0} gil each");
                if (time is { } at) { ImGui.SameLine(); ImGui.TextDisabled($"({PriceAge(at)} ago)"); }
                if (showRoi)
                {
                    ImGui.SameLine();
                    if (homeListing is { PricePerUnit: > 0 } && gil > 0)
                    {
                        var resale = Math.Max(1m, (decimal)homeListing.PricePerUnit - 1m);
                        var cost = gil * (1m + (decimal)config.SniperPurchaseFeePercent / 100m);
                        var roi = (resale * (1m - (decimal)config.SniperResaleTaxPercent / 100m) - cost) / cost * 100m;
                        var color = roi < 0 ? new Vector4(1f, 0.35f, 0.35f, 1f) : roi >= 100 ? new Vector4(0.2f, 1f, 0.3f, 1f) : roi >= 25 ? new Vector4(0.6f, 0.9f, 0.6f, 1f) : new Vector4(1f, 1f, 1f, 1f);
                        ImGui.TextColored(color, $"ROI: {roi:0.0}%");
                        if (ImGui.IsItemHovered()) ImGui.SetTooltip($"Estimated resale on your home world at {resale:N0} gil (cheapest matching HQ/NQ listing minus 1 gil). Includes {config.SniperPurchaseFeePercent:0.##}% purchase fee and {config.SniperResaleTaxPercent:0.##}% resale tax from Sniper assumptions. Red: loss; light green: 25–100%; green: 100% or more. Current listing estimate, not a sales-history median or guaranteed return.");
                    }
                    else
                    {
                        ImGui.TextDisabled("ROI: —");
                        if (ImGui.IsItemHovered()) ImGui.SetTooltip("ROI requires a matching home-world listing and a positive purchase price.");
                    }
                }
            }
            else ImGui.TextDisabled("No matching data");
        }
        ImGui.Separator();
        ImGui.TextUnformatted("Marketboard Price:");
        var cheapest = comparable.OrderBy(listing => listing.PricePerUnit).FirstOrDefault();
        PriceLine(cheapest is null ? "Cheapest:" : $"Cheapest ({WorldLabel(cheapest.WorldId, cheapest.WorldName)}):",
            cheapest?.PricePerUnit, cheapest?.ReviewedAt ?? snapshot.ObservedAt, showRoi: true);
        PriceLine($"Home ({WorldLabel(snapshot.WorldId, null)}):", homeListing?.PricePerUnit,
            homeListing?.ReviewedAt ?? snapshot.ObservedAt, showRoi: true);
        ImGui.Spacing();
        ImGui.TextUnformatted("Most Recent Purchase:");
        var sales = (snapshot.Sales ?? []).Where(sale => sale.IsHq == hq).OrderByDescending(sale => sale.SoldAt).ToArray();
        var latest = sales.FirstOrDefault();
        PriceLine(latest is null ? "Latest:" : $"Latest ({WorldLabel(latest.WorldId, latest.WorldName)}):", latest?.PricePerUnit, latest?.SoldAt);
        var homeSale = sales.FirstOrDefault(sale => sale.WorldId == snapshot.WorldId);
        PriceLine($"Home ({WorldLabel(snapshot.WorldId, null)}):", homeSale?.PricePerUnit, homeSale?.SoldAt);
        ImGui.Separator();
        if (controller.ManualProposal is { } proposal)
        {
            if (proposal.CanApply)
            {
                if (controller.ManualQuoteWarning is null)
                    ImGui.TextColored(new Vector4(0.4f, 0.9f, 0.6f, 1), $"Suggested price ({PricingRuleName}): {proposal.SuggestedPrice:N0} gil each");
                else
                    ImGui.TextUnformatted($"Reference price ({PricingRuleName}): {proposal.SuggestedPrice:N0} gil each");
                ImGui.SameLine();
                if (ImGui.Button("Copy price##manualSuggestedPrice"))
                    ImGui.SetClipboardText(proposal.SuggestedPrice.ToString(System.Globalization.CultureInfo.InvariantCulture));
                if (ImGui.IsItemHovered()) ImGui.SetTooltip("Copy the price per item as a plain number, without separators or gil text.");
            }
            else
                ImGui.TextWrapped(proposal.Error ?? "No usable price.");
        }
    }

    private void DrawCapturedItems()
    {
        ImGui.Separator();
        ImGui.TextUnformatted("Captured items");
        ImGui.TextWrapped("Open a retainer's selling list and use Start listing items or Start batch selling only above. The first processes all eligible carried inventory; the second processes only items in the Batch selling tab. Both skip untradeable, nonmarketable, and excluded items and stop when the 20 listing slots are full. Use Stop to halt the batch.");
        ImGui.BeginDisabled(UiBusy || ventures.IsRunning);
        if (ImGui.Button("Snapshot inventory")) dispatch(controller.SnapshotInventory);
        ImGui.SameLine();
        if (ImGui.Button("Snapshot retainer listings")) dispatch(controller.SnapshotListedItems);
        ImGui.EndDisabled();
        if (controller.StartListingAvailabilityError is { } listingAvailabilityError)
            ImGui.TextWrapped(listingAvailabilityError);

        if (controller.InventorySnapshotError is { } inventoryError) ImGui.TextWrapped(inventoryError);
        else if (controller.InventorySnapshotAt is { } inventoryAt)
        {
            ImGui.TextUnformatted($"Inventory snapshot · {controller.InventoryCandidates.Count} stack(s) · {inventoryAt:HH:mm:ss}");
            ImGui.TextDisabled($"Skipped {controller.InventoryExceptionSkipped} excluded stack(s) and {controller.InventoryUnmarketableSkipped} bound, untradeable, or nonmarketable stack(s).");
            DrawInventoryCandidates();
        }

        if (controller.ListedSnapshotError is { } listedError) ImGui.TextWrapped(listedError);
        else if (controller.ListedSnapshotAt is { } listedAt)
        {
            ImGui.TextUnformatted($"Retainer listing snapshot · {controller.ListedCandidates.Count} item(s) · {listedAt:HH:mm:ss}");
            ImGui.TextDisabled($"Skipped {controller.ListedExceptionSkipped} excluded listing(s) and {controller.ListedUnmarketableSkipped} unmarketable listing(s).");
            DrawListedCandidates();
        }
    }

    private void DrawInventoryCandidates()
    {
        if (controller.InventoryCandidates.Count == 0) { ImGui.TextDisabled("No eligible inventory stacks to list or price."); return; }
        if (!ImGui.BeginTable("##inventorySnapshot", 4, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg |
                ImGuiTableFlags.ScrollY | ImGuiTableFlags.Resizable, new Vector2(0, 190))) return;
        ImGui.TableSetupColumn("Item");
        ImGui.TableSetupColumn("Qty", ImGuiTableColumnFlags.WidthFixed, 48);
        ImGui.TableSetupColumn("Price", ImGuiTableColumnFlags.WidthFixed, 62);
        ImGui.TableSetupColumn("Actions", ImGuiTableColumnFlags.WidthFixed, 150);
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableHeadersRow();
        var world = homeWorld();
        foreach (var item in controller.InventoryCandidates.ToArray())
        {
            ImGui.PushID(HashCode.Combine(item.ItemId, item.InventoryType, item.Slot));
            ImGui.TableNextRow();
            ImGui.TableNextColumn(); ImGui.TextWrapped($"{item.Name}{(item.IsHq ? " (HQ)" : " (NQ)")}");
            ImGui.TableNextColumn(); ImGui.TextUnformatted(item.Quantity.ToString("N0"));
            ImGui.TableNextColumn();
            ImGui.BeginDisabled(UiBusy || ventures.IsRunning || world is null);
            if (ImGui.SmallButton("Retrieve")) dispatch(() => controller.CheckManualItem(new ItemChoice(item.ItemId, item.Name), item.IsHq, world!));
            ImGui.EndDisabled();
            ImGui.TableNextColumn();
            ImGui.BeginDisabled(UiBusy || ventures.IsRunning);
            if (ImGui.SmallButton("List")) dispatch(() => controller.OpenInventoryItem(item));
            ImGui.SameLine();
            if (ImGui.SmallButton("Exclude")) AddExclusion(item.ItemId);
            ImGui.EndDisabled();
            ImGui.PopID();
        }
        ImGui.EndTable();
    }

    private void DrawListedCandidates()
    {
        if (controller.ListedCandidates.Count == 0) { ImGui.TextDisabled("No eligible listings on this retainer."); return; }
        if (!ImGui.BeginTable("##retainerSnapshot", 4, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg |
                ImGuiTableFlags.ScrollY | ImGuiTableFlags.Resizable, new Vector2(0, 160))) return;
        ImGui.TableSetupColumn("Item");
        ImGui.TableSetupColumn("Qty", ImGuiTableColumnFlags.WidthFixed, 48);
        ImGui.TableSetupColumn("Current", ImGuiTableColumnFlags.WidthFixed, 72);
        ImGui.TableSetupColumn("Actions", ImGuiTableColumnFlags.WidthFixed, 260);
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableHeadersRow();
        var world = homeWorld();
        foreach (var item in controller.ListedCandidates.ToArray())
        {
            ImGui.PushID(HashCode.Combine(item.ItemId, item.Slot));
            ImGui.TableNextRow();
            ImGui.TableNextColumn(); ImGui.TextWrapped($"{item.Name}{(item.IsHq ? " (HQ)" : " (NQ)")}");
            ImGui.TableNextColumn(); ImGui.TextUnformatted(item.Quantity.ToString("N0"));
            ImGui.TableNextColumn(); ImGui.TextUnformatted(item.CurrentPrice.ToString("N0"));
            ImGui.TableNextColumn();
            ImGui.BeginDisabled(UiBusy || ventures.IsRunning || world is null);
            if (ImGui.SmallButton("Retrieve")) dispatch(() => controller.CheckManualItem(new ItemChoice(item.ItemId, item.Name), item.IsHq, world!));
            ImGui.EndDisabled();
            ImGui.SameLine();
            ImGui.BeginDisabled(UiBusy || ventures.IsRunning);
            if (ImGui.SmallButton("Exclude")) AddExclusion(item.ItemId);
            ImGui.EndDisabled();
            ImGui.SameLine();
            if (config.Active(RuleList.NoReprice).Items.Contains(item.ItemId))
                ImGui.TextDisabled("Protected");
            else
            {
                ImGui.BeginDisabled(UiBusy || ventures.IsRunning || config.Active(RuleList.Exceptions).Items.Contains(item.ItemId));
                if (ImGui.SmallButton("Don't reprice")) AddNoReprice(item.ItemId);
                ImGui.EndDisabled();
            }
            ImGui.PopID();
        }
        ImGui.EndTable();
    }

    private void AddExclusion(uint itemId, bool fromEditor = false)
    {
        var items = (fromEditor ? config.Edit(RuleList.Exceptions) : config.Shortcut(RuleList.Exceptions)).Items;
        if (!items.Contains(itemId)) items.Add(itemId);
        config.Normalize();
        if (config.Active(RuleList.Exceptions).Items.Contains(itemId)) controller.ExcludeItem(itemId);
        save();
    }

    private void DrawExceptions()
    {
        DrawListScope(RuleList.Exceptions);
        ImGui.TextUnformatted("Exception list");
        ImGui.TextWrapped("Items in Exceptions are always skipped by automatic listing, existing-listing updates, and Retainer sell. Add items from carried inventory, the chocobo saddlebag, or the item search. Exceptions are item-based, so an item added from either snapshot stays excluded wherever you later carry it. Items assigned to saved gear sets are also protected automatically. Manual price lookups remain available.");

        ImGui.BeginDisabled(UiBusy || ventures.IsRunning);
        if (ImGui.Button(controller.ExceptionInventorySnapshotAt is null ? "Grab carried inventory" : "Refresh carried inventory"))
            dispatch(controller.SnapshotExceptionInventory);
        ImGui.SameLine();
        if (ImGui.Button(controller.ExceptionSaddlebagSnapshotAt is null ? "Grab chocobo saddlebag" : "Refresh chocobo saddlebag"))
            dispatch(controller.SnapshotExceptionSaddlebag);
        ImGui.EndDisabled();
        if (controller.ExceptionInventorySnapshotError is { } inventoryError)
            ImGui.TextWrapped(inventoryError);
        else if (controller.ExceptionInventorySnapshotAt is { } snapshotAt)
        {
            ImGui.TextUnformatted($"Inventory snapshot · {controller.ExceptionInventoryCandidates.Count} marketable stack(s) · {snapshotAt:HH:mm:ss}");
            ImGui.TextDisabled($"{controller.ExceptionInventoryUnmarketableSkipped} bound, untradeable, or nonmarketable stack(s) omitted.");
        }
        else
            ImGui.TextDisabled("Grab carried inventory to populate the picker, or search the full item list below.");

        if (controller.ExceptionSaddlebagSnapshotError is { } saddlebagError)
            ImGui.TextWrapped(saddlebagError);
        else if (controller.ExceptionSaddlebagSnapshotAt is { } saddlebagAt)
        {
            ImGui.TextUnformatted($"Saddlebag snapshot · {controller.ExceptionSaddlebagCandidates.Count} item stack(s) · {saddlebagAt:HH:mm:ss}");
            ImGui.TextDisabled($"{controller.ExceptionSaddlebagUntradeableSkipped} bound or unnamed stack(s) omitted; premium saddlebag included when available.");
        }
        else
            ImGui.TextDisabled("Grab the chocobo saddlebag to include its items in the picker, or search the full item list.");

        ImGui.SetNextItemWidth(360);
        ImGui.InputText("Search item names", ref exceptionSearch, 128);
        if (!StringComparer.CurrentCultureIgnoreCase.Equals(exceptionSearch, exceptionSearchCache))
            exceptionSelection = null;
        RefreshMatches(exceptionSearch, ref exceptionSearchCache, ref exceptionMatches);

        var inventoryItems = controller.ExceptionInventoryCandidates
            .GroupBy(item => item.ItemId)
            .Select(group => new ItemChoice(group.Key, group.First().Name))
            .ToList();
        var saddlebagItems = controller.ExceptionSaddlebagCandidates
            .GroupBy(item => item.ItemId)
            .Select(group => new ItemChoice(group.Key, group.First().Name))
            .ToList();
        var pickerItems = inventoryItems.Concat(saddlebagItems).Concat(exceptionMatches)
            .Where(item => !config.Edit(RuleList.Exceptions).Items.Contains(item.ItemId))
            .GroupBy(item => item.ItemId).Select(group => group.First()).ToList();
        var preview = exceptionSelection is { } selected
            ? $"{selected.Name}  ·  #{selected.ItemId}"
            : "Select an inventory, saddlebag, or matching item...";
        ImGui.SetNextItemWidth(420);
        if (ImGui.BeginCombo("Item to add", preview))
        {
            if (pickerItems.Count == 0)
                ImGui.TextDisabled(exceptionSearch.Trim().Length < 2
                    ? "Enter at least two characters to search the item list."
                    : "No items to add match that search.");
            foreach (var candidate in pickerItems)
            {
                var label = $"{candidate.Name}  ·  #{candidate.ItemId}";
                if (ImGui.Selectable(label, exceptionSelection?.ItemId == candidate.ItemId))
                    exceptionSelection = candidate;
            }
            ImGui.EndCombo();
        }
        var canAddException = exceptionSelection is { } choice && !config.Edit(RuleList.Exceptions).Items.Contains(choice.ItemId);
        ImGui.BeginDisabled(UiBusy || ventures.IsRunning || !canAddException);
        if (ImGui.Button("Add to exceptions") && exceptionSelection is { } addChoice)
        {
            AddExclusion(addChoice.ItemId, true);
            exceptionSelection = null;
            exceptionBulkAddMessage = null;
        }
        ImGui.EndDisabled();
        ImGui.SameLine();
        ImGui.BeginDisabled(UiBusy || ventures.IsRunning);
        if (ImGui.Button("Add current inventory"))
            dispatch(AddCurrentInventoryToExceptions);
        ImGui.EndDisabled();
        ImGui.SameLine();
        ImGui.BeginDisabled(UiBusy || ventures.IsRunning);
        if (ImGui.Button("Add chocobo saddlebag"))
            dispatch(AddSaddlebagToExceptions);
        ImGui.EndDisabled();
        if (exceptionBulkAddMessage is { Length: > 0 } bulkMessage)
            ImGui.TextDisabled(bulkMessage);

        ImGui.Separator();
        ImGui.TextUnformatted($"Items on Exceptions · {config.Edit(RuleList.Exceptions).Items.Count}");
        if (config.Edit(RuleList.Exceptions).Items.Count == 0) { ImGui.TextDisabled("No items on Exceptions yet."); return; }
        DrawItemRuleTable("exceptions", config.Edit(RuleList.Exceptions).Items, 220, itemId =>
            itemChoices.FirstOrDefault(x => x.ItemId == itemId)?.Name
            ?? controller.ExceptionInventoryCandidates.FirstOrDefault(x => x.ItemId == itemId)?.Name
            ?? controller.ExceptionSaddlebagCandidates.FirstOrDefault(x => x.ItemId == itemId)?.Name
            ?? $"Item {itemId}");
    }

    private readonly Dictionary<string, string> itemRuleFilters = new();

    private void DrawItemRuleTable(string id, List<uint> itemIds, float height, Func<uint, string> nameOf)
    {
        var filter = itemRuleFilters.TryGetValue(id, out var existing) ? existing : "";
        ImGui.SetNextItemWidth(260);
        if (ImGui.InputTextWithHint($"##ruleFilter_{id}", "Search this list by name or ID", ref filter, 64))
            itemRuleFilters[id] = filter;
        var term = filter.Trim();
        var rows = itemIds.Select(itemId => (itemId, name: nameOf(itemId)))
            .Where(row => term.Length == 0 || row.name.Contains(term, StringComparison.CurrentCultureIgnoreCase) || row.itemId.ToString().Contains(term))
            .ToList();
        if (term.Length > 0) { ImGui.SameLine(); ImGui.TextDisabled($"{rows.Count} of {itemIds.Count} shown"); }
        if (!ImGui.BeginTable($"##ruleTable_{id}", 3, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.Sortable, new Vector2(0, height)))
            return;
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("Item", ImGuiTableColumnFlags.DefaultSort | ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("Item ID", ImGuiTableColumnFlags.WidthFixed, 80);
        ImGui.TableSetupColumn("", ImGuiTableColumnFlags.NoSort | ImGuiTableColumnFlags.WidthFixed, 70);
        ImGui.TableHeadersRow();
        var specs = ImGui.TableGetSortSpecs();
        var byId = specs.SpecsCount > 0 && specs.Specs.ColumnIndex == 1;
        var descending = specs.SpecsCount > 0 && specs.Specs.SortDirection == ImGuiSortDirection.Descending;
        IEnumerable<(uint itemId, string name)> ordered = byId
            ? rows.OrderBy(row => row.itemId)
            : rows.OrderBy(row => row.name, StringComparer.CurrentCultureIgnoreCase);
        if (descending) ordered = ordered.Reverse();
        uint? remove = null;
        foreach (var (itemId, name) in ordered)
        {
            ImGui.PushID((int)itemId);
            ImGui.TableNextRow();
            ImGui.TableNextColumn(); ImGui.TextUnformatted(name);
            ImGui.TableNextColumn(); ImGui.TextUnformatted($"#{itemId}");
            ImGui.TableNextColumn();
            ImGui.BeginDisabled(UiBusy || ventures.IsRunning);
            if (ImGui.SmallButton("Remove")) remove = itemId;
            ImGui.EndDisabled();
            ImGui.PopID();
        }
        ImGui.EndTable();
        if (remove is { } removed)
        {
            itemIds.Remove(removed);
            config.Normalize();
            save();
        }
    }

    private void AddCurrentInventoryToExceptions()
    {
        if (UiBusy) return;
        controller.SnapshotExceptionInventory();
        if (controller.ExceptionInventorySnapshotError is { } snapshotError)
        {
            exceptionBulkAddMessage = $"Could not add current inventory: {snapshotError}";
            return;
        }

        AddExceptionSnapshotItems(controller.ExceptionInventoryCandidates.Select(item => item.ItemId), "inventory");
    }

    private void AddSaddlebagToExceptions()
    {
        if (UiBusy) return;
        controller.SnapshotExceptionSaddlebag();
        if (controller.ExceptionSaddlebagSnapshotError is { } snapshotError)
        {
            exceptionBulkAddMessage = $"Could not add chocobo saddlebag: {snapshotError}";
            return;
        }

        AddExceptionSnapshotItems(controller.ExceptionSaddlebagCandidates.Select(item => item.ItemId), "saddlebag");
    }

    private void AddExceptionSnapshotItems(IEnumerable<uint> snapshotItemIds, string source)
    {
        var itemIds = snapshotItemIds.Distinct().ToList();
        var newItemIds = itemIds.Where(itemId => !config.Edit(RuleList.Exceptions).Items.Contains(itemId)).ToList();
        if (newItemIds.Count > 0)
        {
            config.Edit(RuleList.Exceptions).Items.AddRange(newItemIds);
            config.Normalize();
            foreach (var itemId in newItemIds)
                if (config.Active(RuleList.Exceptions).Items.Contains(itemId)) controller.ExcludeItem(itemId);
            save();
        }

        exceptionSelection = null;
        exceptionBulkAddMessage = itemIds.Count == 0
            ? $"No {source} items to add."
            : $"Added {newItemIds.Count} {source} item(s); {itemIds.Count - newItemIds.Count} were already excluded.";
    }

    private void DrawStrife()
    {
        DrawListScope(RuleList.Strife);
        ImGui.BeginDisabled(!controller.CanStartListingItems || controller.Busy || automation.IsRunning || vendor.IsRunning || ventures.IsRunning);
        if (ImGui.Button("List eligible submarine parts"))
            RequestListingStart(controller.StartListingSubmarineParts);
        ImGui.EndDisabled();
        ImGui.BeginDisabled(!controller.CanApplyExisting || controller.Busy || automation.IsRunning || vendor.IsRunning || ventures.IsRunning || desynthesis.IsRunning);
        if (ImGui.Button("Update submarine part listings"))
            dispatch(controller.UpdateSubmarinePartListings);
        ImGui.EndDisabled();
        ImGui.PushStyleColor(ImGuiCol.Text, StrifeCyan);
        ImGui.TextWrapped("Retainers ticked here always match the lowest competing listing instead of undercutting, whatever the pricing rule is. Submarine parts you already have 5 or more of listed ask before listing more.");
        var known = controller.KnownRetainerNames();
        var chosen = config.Edit(RuleList.Strife).Names.ToHashSet(StringComparer.OrdinalIgnoreCase);
        ImGui.TextUnformatted($"Your retainers · {chosen.Count(name => known.Contains(name, StringComparer.OrdinalIgnoreCase))} of {known.Count} on the Strife list");
        foreach (var name in known)
        {
            var on = chosen.Contains(name);
            if (ImGui.Checkbox($"{name}##strifeRetainer", ref on))
            {
                if (on) config.Edit(RuleList.Strife).Names.Add(name);
                else config.Edit(RuleList.Strife).Names.RemoveAll(existing => string.Equals(existing, name, StringComparison.OrdinalIgnoreCase));
                config.Normalize();
                save();
            }
        }
        ImGui.Spacing();
        ImGui.TextUnformatted("Add a name that is not listed above");
        ImGui.SetNextItemWidth(220);
        var entered = ImGui.InputTextWithHint("##strifeNew", "Retainer name", ref strifeNewName, 64, ImGuiInputTextFlags.EnterReturnsTrue);
        ImGui.SameLine();
        if ((ImGui.Button("Add##strifeAdd") || entered) && strifeNewName.Trim().Length > 0)
        {
            config.Edit(RuleList.Strife).Names.Add(strifeNewName);
            config.Normalize();
            strifeNewName = "";
            save();
        }
        var extra = config.Edit(RuleList.Strife).Names.Where(name => !known.Contains(name, StringComparer.OrdinalIgnoreCase)).ToArray();
        if (extra.Length > 0)
        {
            ImGui.Spacing();
            ImGui.TextUnformatted("On the list but not one of your current retainers");
            foreach (var name in extra)
            {
                ImGui.TextUnformatted(name);
                ImGui.SameLine();
                if (ImGui.SmallButton($"Remove##strifeExtra{name}"))
                { config.Edit(RuleList.Strife).Names.Remove(name); save(); }
            }
        }
        DrawPartProfitRule();
        ImGui.Separator();
        var oldestSnapshot = controller.OldestListingSnapshotAt;
        ImGui.TextUnformatted(oldestSnapshot is { } oldest
            ? $"Listed-item counts last refreshed: {oldest.LocalDateTime:g} (oldest retainer)"
            : "Listed-item counts: no retainer snapshot yet");
        ImGui.BeginDisabled(UiBusy || controller.Busy);
        if (ImGui.Button("Refresh listed counts (snapshot all retainers)##strifeRefresh"))
            controller.SnapshotAllRetainerListings();
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Open the retainer picker or a retainer's selling list first. Listing across all retainers does this automatically while Strife is on.");
        ImGui.PopStyleColor();
    }

    private void DrawLowestListing(SellItem item, PriceProposal proposal, int price)
    {
        ImGui.TextUnformatted(controller.LowestListingText(item, proposal));
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("The cheapest listing of the same quality when the price was checked, in the scope this part is priced in. Your own retainers are not counted.");
        if (PartProfitPolicy.AboveLowest(price, proposal.LowestPrice, proposal.MatchingListings) is not { } warning) return;
        ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(1f, 0.8f, 0.25f, 1f));
        ImGui.TextWrapped(warning);
        ImGui.PopStyleColor();
    }

    private void DrawWeekAverage(SellItem item)
    {
        var text = controller.WeekAverageText(item, out var enough);
        ImGui.TextColored(enough ? new Vector4(0.15f, 0.9f, 0.25f, 1f) : new Vector4(1f, 0.8f, 0.25f, 1f), text);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("What this part sold for recently according to Universalis, in the same scope its price is checked in: this server, its data center or its region. If it is above your minimum, waiting for a better price can pay off.");
    }

    private void DrawPartProfitRule()
    {
        ImGui.Separator();
        var warn = config.PartProfitWarning;
        if (ImGui.Checkbox("Ask before listing a submarine part with too little profit", ref warn)) { config.PartProfitWarning = warn; save(); }
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("New listings and price updates below the lowest price wait for you: continue, change the price or skip. The current price stays until you choose.");
        if (!warn) return;
        ImGui.SetNextItemWidth(160);
        var profit = config.PartMinimumProfit;
        if (ImGui.InputInt("Minimum profit per part after tax (gil)", ref profit, 5000, 50000))
        { config.PartMinimumProfit = Math.Clamp(profit, 0, 100_000_000); save(); }
        if (!ImGui.BeginTable("##PartProfitRule", 3, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg)) return;
        ImGui.TableSetupColumn("Submarine part"); ImGui.TableSetupColumn("Cost per unit"); ImGui.TableSetupColumn("Lowest price without asking");
        ImGui.TableHeadersRow();
        foreach (var part in StrifeParts)
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn(); ImGui.TextUnformatted(part.Name);
            ImGui.TableNextColumn();
            var cost = controller.PartCost(part.ItemId, part.Name);
            ImGui.SetNextItemWidth(-1);
            if (ImGui.InputInt($"##partCost{part.ItemId}", ref cost, 0, 0)) { config.ItemCostPrices[part.ItemId] = Math.Max(0, cost); save(); }
            ImGui.TableNextColumn();
            var lowest = controller.PartProfitPrice(part.ItemId, part.Name);
            ImGui.TextUnformatted(lowest == 0 ? "No cost set" : $"{lowest:N0}");
        }
        ImGui.EndTable();
        ImGui.TextWrapped("Costs are shared with Sales > Profit. Market tax is counted as 5%.");
    }

    private void DrawNoReprice()
    {
        DrawListScope(RuleList.NoReprice);
        ImGui.TextUnformatted("Never reprice these items");
        ImGui.TextWrapped("Items on this list are still eligible for new listings. Their existing listings cannot be repriced by Update existing listings, Auto update, or the current-item price controls. Read-only price lookups still work. Use Don't market to skip new listings while allowing NPC sales; Exceptions blocks both.");

        ImGui.BeginDisabled(UiBusy || ventures.IsRunning || vendor.IsRunning);
        if (ImGui.Button(controller.ExceptionInventorySnapshotAt is null ? "Grab carried inventory" : "Refresh carried inventory"))
        {
            dispatch(controller.SnapshotExceptionInventory);
            noRepriceSelection = null;
        }
        ImGui.SameLine();
        if (ImGui.Button(controller.ExceptionSaddlebagSnapshotAt is null ? "Grab chocobo saddlebag" : "Refresh chocobo saddlebag"))
        {
            dispatch(controller.SnapshotExceptionSaddlebag);
            noRepriceSelection = null;
        }
        ImGui.EndDisabled();
        if (controller.ExceptionSaddlebagSnapshotError is { } saddlebagError)
            ImGui.TextWrapped(saddlebagError);
        else if (controller.ExceptionSaddlebagSnapshotAt is { } saddlebagAt)
            ImGui.TextDisabled($"Saddlebag snapshot · {controller.ExceptionSaddlebagCandidates.Count} item stack(s) · {saddlebagAt:HH:mm:ss}");
        if (controller.ExceptionInventorySnapshotError is { } noRepriceInventoryError)
            ImGui.TextWrapped(noRepriceInventoryError);
        else if (controller.ExceptionInventorySnapshotAt is { } noRepriceSnapshotAt)
        {
            ImGui.TextDisabled($"Inventory snapshot · {controller.ExceptionInventoryCandidates.Count} marketable stack(s) · {noRepriceSnapshotAt:HH:mm:ss}");
            ImGui.TextDisabled($"{controller.ExceptionInventoryUnmarketableSkipped} bound, untradeable, or nonmarketable stack(s) omitted.");
        }
        else
            ImGui.TextDisabled("Grab carried inventory to populate the picker, or search the full item list.");

        ImGui.SetNextItemWidth(360);
        ImGui.InputText("Search item names", ref noRepriceSearch, 128);
        if (!StringComparer.CurrentCultureIgnoreCase.Equals(noRepriceSearch, noRepriceSearchCache))
            noRepriceSelection = null;
        RefreshMatches(noRepriceSearch, ref noRepriceSearchCache, ref noRepriceMatches);

        var noRepriceSearchTerm = noRepriceSearch.Trim();
        var noRepriceInventoryItems = controller.ExceptionInventoryCandidates
            .Concat(controller.ExceptionSaddlebagCandidates)
            .Where(item => noRepriceSearchTerm.Length == 0 ||
                item.Name.Contains(noRepriceSearchTerm, StringComparison.CurrentCultureIgnoreCase))
            .GroupBy(item => item.ItemId)
            .Select(group => new ItemChoice(group.Key, group.First().Name));
        var pickerItems = noRepriceInventoryItems.Concat(noRepriceMatches)
            .Where(item => !config.Edit(RuleList.NoReprice).Items.Contains(item.ItemId))
            .GroupBy(item => item.ItemId)
            .Select(group => group.First())
            .ToArray();
        var preview = noRepriceSelection is { } selected
            ? $"{selected.Name}  ·  #{selected.ItemId}"
            : "Select an inventory, saddlebag, or matching item...";
        ImGui.SetNextItemWidth(420);
        if (ImGui.BeginCombo("Item to add", preview))
        {
            if (pickerItems.Length == 0)
                ImGui.TextDisabled(noRepriceSearch.Trim().Length < 2
                    ? "Enter at least two characters to search the item list."
                    : "No items to add match that search.");
            foreach (var candidate in pickerItems)
            {
                var label = $"{candidate.Name}  ·  #{candidate.ItemId}";
                if (ImGui.Selectable(label, noRepriceSelection?.ItemId == candidate.ItemId))
                    noRepriceSelection = candidate;
            }
            ImGui.EndCombo();
        }

        var canAdd = noRepriceSelection is { } choice && !config.Edit(RuleList.NoReprice).Items.Contains(choice.ItemId);
        ImGui.BeginDisabled(UiBusy || ventures.IsRunning || !canAdd);
        if (ImGui.Button("Add to Don't reprice") && noRepriceSelection is { } addChoice)
        {
            AddNoReprice(addChoice.ItemId);
            noRepriceSelection = null;
        }
        ImGui.EndDisabled();

        ImGui.Separator();
        ImGui.TextUnformatted($"Items on Don't reprice · {config.Edit(RuleList.NoReprice).Items.Count}");
        if (config.Edit(RuleList.NoReprice).Items.Count == 0)
        {
            ImGui.TextDisabled("No items on Don't reprice yet.");
            return;
        }

        DrawItemRuleTable("noReprice", config.Edit(RuleList.NoReprice).Items, 260, itemId =>
            itemChoices.FirstOrDefault(item => item.ItemId == itemId)?.Name ?? $"Item {itemId}");
    }

    private void AddNoReprice(uint itemId)
    {
        if (!config.Edit(RuleList.NoReprice).Items.Contains(itemId)) config.Edit(RuleList.NoReprice).Items.Add(itemId);
        config.Normalize();
        save();
    }

    private void DrawDontMarket()
    {
        DrawListScope(RuleList.DontMarket);
        ImGui.TextUnformatted("Never create market listings for these items");
        ImGui.TextWrapped("Skip these items when creating new market listings, including Auto update and Batch selling. Existing listings can still be repriced. NPC vendoring stays available: add an item to the Retainer sale whitelist to always vendor it. Exceptions, saved gearsets and Don't vendor still take priority.");

        ImGui.BeginDisabled(UiBusy || ventures.IsRunning || vendor.IsRunning);
        if (ImGui.Button(controller.ExceptionInventorySnapshotAt is null ? "Grab carried inventory" : "Refresh carried inventory"))
        {
            dispatch(controller.SnapshotExceptionInventory);
            dontMarketSelection = null;
        }
        ImGui.SameLine();
        if (ImGui.Button(controller.ExceptionSaddlebagSnapshotAt is null ? "Grab chocobo saddlebag" : "Refresh chocobo saddlebag"))
        {
            dispatch(controller.SnapshotExceptionSaddlebag);
            dontMarketSelection = null;
        }
        ImGui.EndDisabled();
        if (controller.ExceptionSaddlebagSnapshotError is { } saddlebagError)
            ImGui.TextWrapped(saddlebagError);
        else if (controller.ExceptionSaddlebagSnapshotAt is { } saddlebagAt)
            ImGui.TextDisabled($"Saddlebag snapshot · {controller.ExceptionSaddlebagCandidates.Count} item stack(s) · {saddlebagAt:HH:mm:ss}");
        if (controller.ExceptionInventorySnapshotError is { } dontMarketInventoryError)
            ImGui.TextWrapped(dontMarketInventoryError);
        else if (controller.ExceptionInventorySnapshotAt is { } dontMarketSnapshotAt)
        {
            ImGui.TextDisabled($"Inventory snapshot · {controller.ExceptionInventoryCandidates.Count} marketable stack(s) · {dontMarketSnapshotAt:HH:mm:ss}");
            ImGui.TextDisabled($"{controller.ExceptionInventoryUnmarketableSkipped} bound, untradeable, or nonmarketable stack(s) omitted.");
        }
        else
            ImGui.TextDisabled("Grab carried inventory to populate the picker, or search the full item list.");

        ImGui.SetNextItemWidth(360);
        ImGui.InputText("Search item names", ref dontMarketSearch, 128);
        if (!StringComparer.CurrentCultureIgnoreCase.Equals(dontMarketSearch, dontMarketSearchCache))
            dontMarketSelection = null;
        RefreshMatches(dontMarketSearch, ref dontMarketSearchCache, ref dontMarketMatches);

        var dontMarketSearchTerm = dontMarketSearch.Trim();
        var dontMarketInventoryItems = controller.ExceptionInventoryCandidates
            .Concat(controller.ExceptionSaddlebagCandidates)
            .Where(item => dontMarketSearchTerm.Length == 0 ||
                item.Name.Contains(dontMarketSearchTerm, StringComparison.CurrentCultureIgnoreCase))
            .GroupBy(item => item.ItemId)
            .Select(group => new ItemChoice(group.Key, group.First().Name));
        var pickerItems = dontMarketInventoryItems.Concat(dontMarketMatches)
            .Where(item => !config.Edit(RuleList.DontMarket).Items.Contains(item.ItemId))
            .GroupBy(item => item.ItemId)
            .Select(group => group.First())
            .ToArray();
        var preview = dontMarketSelection is { } selected
            ? $"{selected.Name}  ·  #{selected.ItemId}"
            : "Select an inventory, saddlebag, or matching item...";
        ImGui.SetNextItemWidth(420);
        if (ImGui.BeginCombo("Item to add", preview))
        {
            if (pickerItems.Length == 0)
                ImGui.TextDisabled(dontMarketSearch.Trim().Length < 2
                    ? "Enter at least two characters to search the item list."
                    : "No items to add match that search.");
            foreach (var candidate in pickerItems)
            {
                var label = $"{candidate.Name}  ·  #{candidate.ItemId}";
                if (ImGui.Selectable(label, dontMarketSelection?.ItemId == candidate.ItemId))
                    dontMarketSelection = candidate;
            }
            ImGui.EndCombo();
        }

        var canAdd = dontMarketSelection is { } choice && !config.Edit(RuleList.DontMarket).Items.Contains(choice.ItemId);
        ImGui.BeginDisabled(UiBusy || ventures.IsRunning || !canAdd);
        if (ImGui.Button("Add to Don't market") && dontMarketSelection is { } addChoice)
        {
            AddDontMarket(addChoice.ItemId);
            dontMarketSelection = null;
        }
        ImGui.EndDisabled();

        ImGui.Separator();
        ImGui.TextUnformatted($"Items on Don't market · {config.Edit(RuleList.DontMarket).Items.Count}");
        if (config.Edit(RuleList.DontMarket).Items.Count == 0)
        {
            ImGui.TextDisabled("No items on Don't market yet.");
            return;
        }

        DrawItemRuleTable("dontMarket", config.Edit(RuleList.DontMarket).Items, 260, itemId =>
            itemChoices.FirstOrDefault(item => item.ItemId == itemId)?.Name ?? $"Item {itemId}");
    }

    private void AddDontMarket(uint itemId)
    {
        if (!config.Edit(RuleList.DontMarket).Items.Contains(itemId)) config.Edit(RuleList.DontMarket).Items.Add(itemId);
        config.Normalize();
        save();
    }

    private void DrawBatchSelling()
    {
        DrawListScope(RuleList.Batch);
        ImGui.TextUnformatted("Per-item batch sizes");
        ImGui.TextWrapped("Set a maximum per listing and, for batch-only runs, an optional total limit per item. For example, per listing 5 and total 20 lists no more than 20 items in four batches. A total of 0 means unlimited. Start listing items still processes all inventory, using the per-listing size. Exclusions take priority. Existing listings are not split.");

        ImGui.BeginDisabled(UiBusy || ventures.IsRunning);
        if (ImGui.Button(controller.ExceptionInventorySnapshotAt is null ? "Grab carried inventory" : "Refresh item picker"))
            dispatch(controller.SnapshotExceptionInventory);
        ImGui.EndDisabled();
        if (controller.ExceptionInventorySnapshotError is { } inventoryError)
            ImGui.TextWrapped(inventoryError);
        else if (controller.ExceptionInventorySnapshotAt is { } snapshotAt)
            ImGui.TextDisabled($"Inventory picker refreshed · {controller.ExceptionInventoryCandidates.Count} marketable item stack(s) · {snapshotAt:HH:mm:ss}.");

        ImGui.SetNextItemWidth(360);
        ImGui.InputText("Search item names", ref batchSearch, 128);
        if (!StringComparer.CurrentCultureIgnoreCase.Equals(batchSearch, batchSearchCache))
            batchSelection = null;
        RefreshMatches(batchSearch, ref batchSearchCache, ref batchMatches);

        var inventoryItems = controller.ExceptionInventoryCandidates
            .GroupBy(item => item.ItemId)
            .Select(group => new ItemChoice(group.Key, group.First().Name));
        var pickerItems = inventoryItems.Concat(batchMatches)
            .GroupBy(item => item.ItemId).Select(group => group.First()).ToList();
        var preview = batchSelection is { } selected
            ? $"{selected.Name}  ·  #{selected.ItemId}"
            : "Select an inventory or matching item...";
        ImGui.SetNextItemWidth(420);
        if (ImGui.BeginCombo("Item to sell in batches", preview))
        {
            if (pickerItems.Count == 0)
                ImGui.TextDisabled(batchSearch.Trim().Length < 2
                    ? "Grab carried inventory or enter at least two characters to search."
                    : "No inventory items or matching item names found.");
            foreach (var candidate in pickerItems)
            {
                var alreadyConfigured = config.Edit(RuleList.Batch).Amounts.ContainsKey(candidate.ItemId);
                var label = $"{candidate.Name}  ·  #{candidate.ItemId}" + (alreadyConfigured ? " (batch size set)" : "");
                ImGui.BeginDisabled(alreadyConfigured);
                if (ImGui.Selectable(label, batchSelection?.ItemId == candidate.ItemId))
                    batchSelection = candidate;
                ImGui.EndDisabled();
            }
            ImGui.EndCombo();
        }

        ImGui.SetNextItemWidth(140);
        ImGui.InputInt("Maximum items per listing", ref batchQuantityInput);
        batchQuantityInput = Math.Clamp(batchQuantityInput, 1, 9_999);
        ImGui.SetNextItemWidth(180);
        ImGui.InputInt("Maximum total to list per run (0 = unlimited)", ref batchMaximumTotalInput);
        batchMaximumTotalInput = Math.Clamp(batchMaximumTotalInput, 0, 999_999_999);
        var canAddBatchItem = batchSelection is { } choice && !config.Edit(RuleList.Batch).Amounts.ContainsKey(choice.ItemId);
        ImGui.BeginDisabled(UiBusy || ventures.IsRunning || !canAddBatchItem);
        if (ImGui.Button("Add to batch list") && batchSelection is { } addChoice)
        {
            config.Edit(RuleList.Batch).Amounts[addChoice.ItemId] = (uint)batchQuantityInput;
            config.Edit(RuleList.Batch).Maximums[addChoice.ItemId] = (uint)batchMaximumTotalInput;
            config.Normalize();
            save();
            batchSelection = null;
        }
        ImGui.EndDisabled();
        ImGui.SameLine();
        ImGui.BeginDisabled(UiBusy || ventures.IsRunning);
        if (ImGui.Button("Add current inventory"))
            dispatch(AddCurrentInventoryToBatchSelling);
        ImGui.EndDisabled();
        if (batchBulkAddMessage is { Length: > 0 } bulkMessage)
            ImGui.TextDisabled(bulkMessage);

        ImGui.Separator();
        ImGui.TextUnformatted($"Items sold in batches · {config.Edit(RuleList.Batch).Amounts.Count}");
        if (config.Edit(RuleList.Batch).Amounts.Count == 0)
        {
            ImGui.TextDisabled("No batch sizes set. Every item will be listed as one full stack.");
            return;
        }
        if (!ImGui.BeginTable("##batchSaleItems", 4, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg |
                ImGuiTableFlags.ScrollY | ImGuiTableFlags.Resizable, new Vector2(0, 220))) return;
        ImGui.TableSetupColumn("Item");
        ImGui.TableSetupColumn("Max per listing", ImGuiTableColumnFlags.WidthFixed, 130);
        ImGui.TableSetupColumn("Max total / run", ImGuiTableColumnFlags.WidthFixed, 130);
        ImGui.TableSetupColumn("Action", ImGuiTableColumnFlags.WidthFixed, 90);
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableHeadersRow();
        foreach (var entry in config.Edit(RuleList.Batch).Amounts.OrderBy(entry => itemChoices.FirstOrDefault(item => item.ItemId == entry.Key)?.Name ?? $"Item {entry.Key}").ToArray())
        {
            var name = itemChoices.FirstOrDefault(item => item.ItemId == entry.Key)?.Name
                ?? controller.ExceptionInventoryCandidates.FirstOrDefault(item => item.ItemId == entry.Key)?.Name
                ?? $"Item {entry.Key}";
            ImGui.PushID((int)entry.Key);
            ImGui.TableNextRow();
            ImGui.TableNextColumn(); ImGui.TextWrapped($"{name}  ·  #{entry.Key}");
            ImGui.TableNextColumn();
            var quantity = (int)Math.Min(entry.Value, 9_999);
            ImGui.SetNextItemWidth(110);
            ImGui.BeginDisabled(UiBusy || ventures.IsRunning);
            if (ImGui.InputInt("##batchQuantity", ref quantity))
            {
                config.Edit(RuleList.Batch).Amounts[entry.Key] = (uint)Math.Clamp(quantity, 1, 9_999);
                config.Normalize();
                save();
            }
            ImGui.TableNextColumn();
            var maximumTotal = (int)Math.Min(config.Edit(RuleList.Batch).Maximums.GetValueOrDefault(entry.Key), 999_999_999);
            ImGui.SetNextItemWidth(110);
            if (ImGui.InputInt("##batchMaximumTotal", ref maximumTotal))
            {
                config.Edit(RuleList.Batch).Maximums[entry.Key] = (uint)Math.Clamp(maximumTotal, 0, 999_999_999);
                config.Normalize();
                save();
            }
            ImGui.TableNextColumn();
            if (ImGui.SmallButton("Remove"))
            {
                config.Edit(RuleList.Batch).Amounts.Remove(entry.Key);
                config.Edit(RuleList.Batch).Maximums.Remove(entry.Key);
                save();
            }
            ImGui.EndDisabled();
            ImGui.PopID();
        }
        ImGui.EndTable();
    }

    private void AddCurrentInventoryToBatchSelling()
    {
        if (UiBusy) return;
        controller.SnapshotExceptionInventory();
        if (controller.ExceptionInventorySnapshotError is { } snapshotError)
        {
            batchBulkAddMessage = $"Could not add current inventory: {snapshotError}";
            return;
        }

        var inventoryItems = controller.ExceptionInventoryCandidates
            .Where(item => !config.Active(RuleList.Exceptions).Items.Contains(item.ItemId))
            .GroupBy(item => item.ItemId)
            .Select(group => group.First())
            .ToArray();
        var added = 0;
        foreach (var item in inventoryItems)
        {
            if (config.Edit(RuleList.Batch).Amounts.ContainsKey(item.ItemId)) continue;
            config.Edit(RuleList.Batch).Amounts[item.ItemId] = (uint)batchQuantityInput;
            config.Edit(RuleList.Batch).Maximums[item.ItemId] = (uint)batchMaximumTotalInput;
            added++;
        }
        config.Normalize();
        if (added > 0) save();
        batchBulkAddMessage = inventoryItems.Length == 0
            ? "No eligible carried inventory items to add; excluded and unmarketable items are skipped."
            : $"Added {added} item(s) to batch selling; {inventoryItems.Length - added} were already on the list. New entries use the current per-listing and total limits.";
    }

    private void RefreshMatches(string query, ref string previousQuery, ref List<ItemChoice> results)
    {
        if (StringComparer.CurrentCultureIgnoreCase.Equals(query, previousQuery)) return;
        previousQuery = query;
        results = query.Trim().Length < 2 ? [] : itemChoices
            .Where(item => item.Name.Contains(query.Trim(), StringComparison.CurrentCultureIgnoreCase))
            .Take(12)
            .ToList();
    }

    private static void DrawAge(PriceSnapshot snapshot)
    {
        var history = snapshot.Source != PriceSource.Universalis ? ""
            : snapshot.MostRecentSaleAt is { } saleAt ? $" · last sale {Age(saleAt)} ago"
            : " · no sale in the last 45 days";
        var cached = snapshot.WasCached && snapshot.RetrievedAt is { } retrievedAt
            ? $" · cached {Age(retrievedAt)} ago" : "";
        ImGui.TextUnformatted($"{snapshot.Source}: {Age(snapshot.ObservedAt)} old · {snapshot.ObservedAt.ToLocalTime():HH:mm:ss}{history}{cached}");
    }

    private string PricingRuleName => config.PriceStrategy switch
    {
        PriceStrategy.MatchLowest => "match lowest",
        PriceStrategy.UndercutByAmount => $"undercut by {config.UndercutGilAmount:N0} gil",
        PriceStrategy.UndercutByPercentage => $"undercut by {config.UndercutPercentage:0.##}%",
        _ => "undercut by 1 gil"
    };

    private static string PriceAge(DateTimeOffset time)
    {
        var age = DateTimeOffset.UtcNow - time;
        if (age < TimeSpan.Zero) age = TimeSpan.Zero;
        if (age.TotalDays >= 1) return $"{age.Days}d and {age.Hours}h";
        if (age.TotalHours >= 1) return $"{age.Hours}h and {age.Minutes}m";
        return age.TotalMinutes >= 1 ? $"{age.Minutes}m" : $"{age.Seconds}s";
    }

    private static string Age(DateTimeOffset time)
    {
        var age = DateTimeOffset.UtcNow - time;
        if (age.TotalDays >= 1) return $"{(int)age.TotalDays}d";
        if (age.TotalHours >= 1) return $"{(int)age.TotalHours}h";
        return age.TotalMinutes >= 1 ? $"{Math.Max(0, (int)age.TotalMinutes)}m" : $"{Math.Max(0, (int)age.TotalSeconds)}s";
    }
}
