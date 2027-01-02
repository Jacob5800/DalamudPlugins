using Dalamud.Configuration;

namespace RetainerPricer;

// FreeCompanyWorkshop is shown as Amber's workshop; values stay in this order so saved choices keep their meaning.
public enum MultiCharacterCity { Uldah, Gridania, LimsaLominsa, OwnEstate, FreeCompanyWorkshop, FreeCompanyEstate }

public sealed class MultiCharacter
{
    public ulong ContentId { get; set; }
    public string Name { get; set; } = "";
    public string World { get; set; } = "";
    public bool Included { get; set; }
    internal string Label => $"{Name}@{World}";
}

public sealed partial class PluginConfig : IPluginConfiguration
{
    // Kept outside settings profiles and backups: it identifies the player's own characters.
    public bool MultiCharacterEnabled { get; set; }
    public bool MultiCharacterTeleport { get; set; }
    public bool MultiCharacterEndOn { get; set; }
    // 0 means the character the run was started on.
    public ulong MultiCharacterEndOnId { get; set; }
    public MultiCharacterCity MultiCharacterCity { get; set; }
    public List<MultiCharacter> MultiCharacters { get; set; } = [];

    public Dictionary<string, string> SettingsProfiles { get; set; } = [];
    public string ActiveSettingsProfile { get; set; } = "";

    // null asks before each increase; true allows; false skips increases.
    public bool DebugListingSelector { get; set; } = true;
    public bool StaleListingAlerts { get; set; } = true;
    public int StaleListingDays { get; set; } = 7;
    public List<uint> StaleIgnoredItemIds { get; set; } = [];
    public bool? AllowListingPriceIncreases { get; set; }
    public bool ShowSniper { get; set; }
    public bool ShowDebugStatus { get; set; } = true;
    public SalesPeriodPreference SalesRange { get; set; } = new();
    public string LastOpenTab { get; set; } = "";
    public bool SetupWizardDone { get; set; }
    // The setup is offered once to everyone, existing users included, so they can see the settings.
    public bool SetupWizardOffered { get; set; }
    public bool ShowDesynthesisList { get; set; }
    public bool NotifyCompletedVentures { get; set; } = true;
    public bool NotifySubmarinesReady { get; set; } = true;
    public bool MultiCharacterSubmarines { get; set; }
    public bool DashboardAutoRefresh { get; set; } = true;
    public int DashboardRefreshMinutes { get; set; } = 1;
    public bool ShowUndercuts { get; set; } = true;
    public bool ShowVentures { get; set; } = true;
    public bool ShowAutomationList { get; set; }
    public bool ShowDontMarket { get; set; } = true;
    public bool ShowDontReprice { get; set; }
    public bool ShowBatchSelling { get; set; }
    public bool ShowRetainerSell { get; set; }
    public bool ShowGearsetTooltip { get; set; }
    public bool MarkArmouryGearsetItems { get; set; }
    public bool MarkMarketableArmouryItems { get; set; } = true;
    public bool AutoSellTTCards { get; set; }

    public List<SniperDeal> SniperBuyList { get; set; } = [];
    public double SniperMinimumRoiPercent { get; set; } = 0;
    public bool MarkDesynthesisItems { get; set; }
    public bool UseBaconBroth { get; set; }
    public bool UseTinkersCalm { get; set; }
    public bool RenewTinkersCalm { get; set; }
    public List<uint> DesynthesisItemIds { get; set; } = [];
    public int Version { get; set; } = 20;
    // Sales recorded twice before 0.5.4.67 are removed once.
    public bool SalesDuplicatesCleaned { get; set; }
    // Sales detected from this moment can be "pending" until Sale History confirms them; older ones stay counted.
    public DateTimeOffset? SalesConfirmationSince { get; set; }
    public bool AskBeforeSplittingLargeStacks { get; set; } = true;
    public bool AutoPriceNewListings { get; set; } = true;
    public bool OpenWithRetainer { get; set; } = true;
    public bool ShowServerInfoBarButton { get; set; } = true;
    public bool ShowRetainerUpdateButton { get; set; } = true;
    public bool ShowRetainerVentureButton { get; set; } = true;
    public bool ShowRetainerListingButton { get; set; } = true;
    public bool ShowRetainerVendorButton { get; set; } = true;
    public bool ShowInventoryDesynthesisButton { get; set; } = true;
    // Off by default: a question after every duty is only for people who want it.
    public bool AskDesynthesisAfterDuty { get; set; }
    // Gear gained per duty (ContentFinderCondition), so its sets can be found by the duty's name. A local record, not a setting.
    public Dictionary<uint, List<uint>> DutyGearSeen { get; set; } = [];
    // Changes game code while on, so it is off unless chosen.
    public bool SkipMsqCutscenes { get; set; }
    public bool LinkHouseAddresses { get; set; }
    public bool ConfirmHouseTravel { get; set; } = true;
    public bool ShowMarketboardRoi { get; set; } = false;
    public bool ShowItemTooltipPrices { get; set; } = false;
    public bool ShowInventoryContextMenu { get; set; } = true;
    public PriceSource Source { get; set; } = PriceSource.Universalis;
    public int MaximumAgeMinutes { get; set; } = 15;
    public bool UseMaximumPriceAge { get; set; }
    public int UniversalisCacheMinutes { get; set; } = 5;
    public bool UseDataCenterPrices { get; set; }
    public bool UseRegionPrices { get; set; }
    // Per-item price scope that replaces the global one: 0 = World, 1 = Data Center, 2 = Region. Missing = use the global scope.
    public Dictionary<uint, int> ItemPriceScopeOverrides { get; set; } = [];
    // Per-item cap on the total quantity listed across all your retainers. Missing or 0 = no cap.
    public Dictionary<uint, uint> ItemListingCaps { get; set; } = [];
    // Start listing items: also list crystals, shards and clusters above a kept amount.
    public bool ListCrystals { get; set; } = true;
    // Sales tab visibility; recording continues while hidden.
    public bool ShowSales { get; set; } = true;
    public int CrystalKeepAmount { get; set; } = 2000;
    public int CrystalPerListing { get; set; } = 500;
    public int CrystalMaxListingsPerType { get; set; } = 2;
    // Per-crystal keep amount that replaces CrystalKeepAmount.
    public Dictionary<uint, int> CrystalKeepOverrides { get; set; } = [];
    public int MinimumPrice { get; set; } = 1;
    public PriceStrategy PriceStrategy { get; set; } = PriceStrategy.UndercutByOne;
    public int UndercutGilAmount { get; set; } = 1;
    public double UndercutPercentage { get; set; } = 1;
    // "Strife" pricing: the named retainers always match the lowest listing, whatever the pricing rule is.
    public bool StrifeMatchPricing { get; set; } = false;
    // Retainer IDs learned for Strife-list names (Universalis rows carry names; game rows carry only IDs).
    public Dictionary<ulong, string> StrifeRetainerIds { get; set; } = [];
    // Last submersible overview read in the workshop, per character content ID, so it shows anywhere.
    public Dictionary<ulong, List<SubmarineOverview>> SubmarineOverviews { get; set; } = [];
    // "Name @ World" for each saved fleet, and whether the Submarines tab lists them all.
    public Dictionary<ulong, string> SubmarineOwners { get; set; } = [];
    public bool ShowAllCharacterSubmarines { get; set; }
    // Named routes of 1-5 SubmarineExploration row IDs on one map.
    public List<SubmarineRoutePlan> SubmarineRoutePlans { get; set; } = [];
    // "contentId:submersible name" -> plan name; missing means redeploy on the same route.
    public Dictionary<string, string> SubmarinePlanAssignments { get; set; } = [];
    public List<string> StrifeRetainerNames { get; set; } =
        ["Sand'oria", "Elvaan", "Galka", "Hume", "Jeuno", "Ronfau", "Windurst", "Bunnypie", "Bnuyyyy", "Cattyyy", "Maethisaltfour", "Maethisthree", "Maethistwo", "Buergergeld", "Indiecompany", "Oizini", "Pfanessi"];
    public bool RunVentures { get; set; }
    public bool AutoRunVentures { get; set; } = false;
    public bool AutoUpdateExistingListings { get; set; }
    // Harmless when the desynthesis list is empty: the step only runs when a listed item is carried.
    public bool AutoDesynthesis { get; set; } = true;
    public bool AutoSellWhitelist { get; set; } = true;
    public bool SalvageWhitelistSeeded { get; set; }
    public bool VoyageExceptionsSeeded { get; set; }
    // Magitek Repair Materials and Grade 6 Dark Matter: kept for repairing submersibles and airships.
    internal static readonly uint[] VoyageSupplyItemIds = [10373, 10386];

    /// <summary>Adds the voyage supplies to Exceptions once, so removing them later sticks. True when settings changed.</summary>
    internal bool SeedVoyageExceptions()
    {
        if (VoyageExceptionsSeeded) return false;
        VoyageExceptionsSeeded = true;
        foreach (var id in VoyageSupplyItemIds)
            if (!ExcludedItemIds.Contains(id)) ExcludedItemIds.Add(id);
        return true;
    }    // Salvaged and Extravagant Salvaged rings, bracelets, earrings and necklaces: submarine loot meant for NPCs.
    internal static readonly uint[] SalvageItemIds = [22500, 22501, 22502, 22503, 22504, 22505, 22506, 22507];

    /// <summary>Adds the salvage items once, so removing them later sticks. True when settings changed.</summary>
    internal bool SeedSalvageWhitelist()
    {
        if (SalvageWhitelistSeeded) return false;
        SalvageWhitelistSeeded = true;
        foreach (var id in SalvageItemIds)
            if (!RetainerSaleWhitelistItemIds.Contains(id) && !DontVendorItemIds.Contains(id)) RetainerSaleWhitelistItemIds.Add(id);
        return true;
    }
    public bool ShowExpertDelivery { get; set; }
    // The hand-in checkbox beside the officer's Expert Delivery list; it always starts unticked.
    public bool ShowExpertDeliveryCheckbox { get; set; } = true;
    // Answer Yes when the game asks to confirm trading a high-quality item during Expert Delivery hand-ins.
    public bool ExpertDeliveryConfirmHq { get; set; }
    public bool ShowSubmarines { get; set; }
    public bool SubmarineTravel { get; set; }
    public bool IncludeAirships { get; set; }
    public bool BorrowWorkshopSupplies { get; set; }
    public bool UseAmberHousePath { get; set; }
    public bool AutoListNewItems { get; set; }
    public bool AutoReassignVentures { get; set; }
    public bool ShiftStopsAutomation { get; set; } = true;
    public bool AutoRunFullSequence { get; set; } = false;
    public bool AssignQuickExplorationWhenIdle { get; set; } = true;
    public bool RepeatCompletedVentures { get; set; } = true;
    public Dictionary<ulong, RetainerVentureJob> RetainerVentureJobOverrides { get; set; } = [];
    public Dictionary<ulong, uint> RetainerVentureTaskOverrides { get; set; } = [];
    public int AutoVendorPriceThreshold { get; set; } = 1;
    public List<uint> DontVendorItemIds { get; set; } = [];
    public Dictionary<uint, int> ItemCostPrices { get; set; } = [];
    // Strife: ask before pricing a submarine part below its cost plus this much profit after tax.
    public bool PartProfitWarning { get; set; } = true;
    public int PartMinimumProfit { get; set; } = 50_000;
    public List<uint> RetainerSaleWhitelistItemIds { get; set; } = [];
    public bool DontShowEmptyExceptionsWarningAgain { get; set; }
    public int PriceDropUnder10KPercent { get; set; } = 50;
    public int PriceDrop10KTo999KPercent { get; set; } = 25;
    public int PriceDrop1MTo9999KPercent { get; set; } = 10;
    public int PriceDrop10MPlusPercent { get; set; } = 5;
    public List<uint> ExcludedItemIds { get; set; } = [];
    public List<uint> NoRepriceItemIds { get; set; } = [];
    public List<uint> DontMarketItemIds { get; set; } = [];
    public Dictionary<uint, uint> BatchSaleQuantities { get; set; } = [];
    // Zero or missing means unlimited total quantity for that item during one listing run.
    public Dictionary<uint, uint> BatchSaleMaxQuantities { get; set; } = [];
    public Dictionary<ulong, RetainerListingCache> UniversalisRetainerListings { get; set; } = [];
    public List<RetainerSaleRecord> SalesHistory { get; set; } = [];
    // Which copy of the sales history is complete; see SalesHistoryFile.
    public SalesStorage SalesStorage { get; set; }
    // Read by Newtonsoft (Dalamud's settings writer): leaves the sales out once they are in their own file.
    public bool ShouldSerializeSalesHistory() => SalesStorage != SalesStorage.OwnFile;
    /// <summary>Which character ("Name @ World") owns each retainer, so sales can be split per character.</summary>
    public Dictionary<ulong, CharacterPartStock> StrifeStock { get; set; } = [];
    public Dictionary<ulong, string> RetainerOwners { get; set; } = [];
    public List<uint> UniversalisPendingItemIds { get; set; } = [];
    public Dictionary<uint, DateTimeOffset> UniversalisLastBoardSearchAt { get; set; } = [];
    public double SniperThresholdFraction { get; set; } = 0.910;
    public int SniperMinimumSales14Days { get; set; } = 5;
    public bool SniperHideOneGilDeals { get; set; } = false;
    public bool SniperSkipOneGilLookup { get; set; } = true;
    public int SniperHistoryDays { get; set; } = 7;
    public int SniperMinimumItemPrice { get; set; } = 1;
    public bool SniperMinimumSalesPerDayEnabled { get; set; }
    public double SniperMinimumSalesPerDay { get; set; } = 1;
    public double SniperMinimumDiscountPercent { get; set; }
    public bool SniperMinimumProfitEnabled { get; set; }
    public int SniperMinimumUnitProfit { get; set; }
    public int SniperMinimumUnitSaving { get; set; }
    public bool SniperShowProfitEstimates { get; set; } = true;
    public double SniperResaleTaxPercent { get; set; } = 5;
    public double SniperPurchaseFeePercent { get; set; } = 5;
    public bool SniperUseDataCenterPrices { get; set; }
    public bool SniperUseRegionPrices { get; set; }

    public void Normalize()
    {
        CommitLists();
        ListCharacters ??= [];
        DutyGearSeen ??= [];
        CharacterLists ??= [];
        ListEditors ??= [];
        MultiCharacters = (MultiCharacters ?? []).Where(character => character is { ContentId: not 0 })
            .DistinctBy(character => character.ContentId).ToList();
        DesynthesisItemIds = (DesynthesisItemIds ?? []).Where(id => id != 0).Distinct().ToList();
        if (!Enum.IsDefined(Source)) Source = PriceSource.Universalis;
        if (!Enum.IsDefined(PriceStrategy)) PriceStrategy = PriceStrategy.UndercutByOne;
        UndercutGilAmount = Math.Clamp(UndercutGilAmount, 1, 10_000);
        UndercutPercentage = double.IsFinite(UndercutPercentage)
            ? Math.Round(Math.Clamp(UndercutPercentage, 1, 100), 2) : 1;
        StrifeRetainerNames = (StrifeRetainerNames ?? []).Select(name => (name ?? "").Trim())
            .Where(name => name.Length is > 0 and <= 64).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        RetainerVentureJobOverrides = (RetainerVentureJobOverrides ?? [])
            .Where(pair => pair.Key != 0 && Enum.IsDefined(pair.Value) && pair.Value != RetainerVentureJob.Auto)
            .ToDictionary(pair => pair.Key, pair => pair.Value);
        RetainerVentureTaskOverrides = (RetainerVentureTaskOverrides ?? [])
            .Where(pair => pair.Key != 0 && pair.Value != 0)
            .ToDictionary(pair => pair.Key, pair => pair.Value);
        MaximumAgeMinutes = Math.Clamp(MaximumAgeMinutes, 1, 120);
        UniversalisCacheMinutes = Math.Clamp(UniversalisCacheMinutes, 0, 60);
        if (UseRegionPrices) UseDataCenterPrices = false;
        ItemPriceScopeOverrides = (ItemPriceScopeOverrides ?? [])
            .Where(pair => pair.Key != 0 && pair.Value is >= 0 and <= 2)
            .ToDictionary(pair => pair.Key, pair => pair.Value);
        ItemListingCaps = (ItemListingCaps ?? [])
            .Where(pair => pair.Key != 0 && pair.Value != 0)
            .ToDictionary(pair => pair.Key, pair => (uint)Math.Clamp((long)pair.Value, 1, 999_999));
        StrifeRetainerIds = (StrifeRetainerIds ?? []).Where(pair => pair.Key != 0 && !string.IsNullOrWhiteSpace(pair.Value))
            .ToDictionary(pair => pair.Key, pair => pair.Value.Trim());
        CrystalKeepAmount = Math.Clamp(CrystalKeepAmount, 0, 999_999);
        CrystalPerListing = Math.Clamp(CrystalPerListing, 1, 999);
        CrystalMaxListingsPerType = Math.Clamp(CrystalMaxListingsPerType, 1, 20);
        CrystalKeepOverrides = (CrystalKeepOverrides ?? [])
            .Where(pair => pair.Key != 0)
            .ToDictionary(pair => pair.Key, pair => Math.Clamp(pair.Value, 0, 999_999));
        MinimumPrice = Math.Clamp(MinimumPrice, 1, 999_999_999);
        ItemCostPrices ??= [];
        PartMinimumProfit = Math.Clamp(PartMinimumProfit, 0, 100_000_000);
        AutoVendorPriceThreshold = Math.Clamp(AutoVendorPriceThreshold, 1, 999_999_999);
        DontVendorItemIds = (DontVendorItemIds ?? []).Where(id => id != 0).Distinct().ToList();
        StaleIgnoredItemIds = (StaleIgnoredItemIds ?? []).Where(id => id != 0).Distinct().ToList();
        StaleListingDays = Math.Clamp(StaleListingDays, 1, 60);
        RetainerSaleWhitelistItemIds = (RetainerSaleWhitelistItemIds ?? []).Where(id => id != 0).Distinct().ToList();
        PriceDropUnder10KPercent = Math.Clamp(PriceDropUnder10KPercent, 1, 99);
        PriceDrop10KTo999KPercent = Math.Clamp(PriceDrop10KTo999KPercent, 1, 99);
        PriceDrop1MTo9999KPercent = Math.Clamp(PriceDrop1MTo9999KPercent, 1, 99);
        PriceDrop10MPlusPercent = Math.Clamp(PriceDrop10MPlusPercent, 1, 99);
        ExcludedItemIds = (ExcludedItemIds ?? []).Where(id => id != 0).Distinct().ToList();
        NoRepriceItemIds = (NoRepriceItemIds ?? []).Where(id => id != 0).Distinct().ToList();
        DontMarketItemIds = (DontMarketItemIds ?? []).Where(id => id != 0).Distinct().ToList();
        BatchSaleQuantities = (BatchSaleQuantities ?? []).Where(pair => pair.Key != 0)
            .ToDictionary(pair => pair.Key, pair => (uint)Math.Clamp((long)pair.Value, 1, 9_999));
        BatchSaleMaxQuantities = (BatchSaleMaxQuantities ?? []).Where(pair => pair.Key != 0 && BatchSaleQuantities.ContainsKey(pair.Key))
            .ToDictionary(pair => pair.Key, pair => pair.Value == 0 ? 0 : (uint)Math.Clamp((long)pair.Value, 1, 999_999_999));
        UniversalisRetainerListings = (UniversalisRetainerListings ?? [])
            .Where(pair => pair.Key != 0 && pair.Value is not null && pair.Value.RetainerId == pair.Key)
            .ToDictionary(pair => pair.Key, pair => new RetainerListingCache
            {
                RetainerId = pair.Key,
                RetainerName = pair.Value.RetainerName ?? string.Empty,
                WorldId = pair.Value.WorldId,
                RefreshedAt = pair.Value.RefreshedAt,
                VentureId = pair.Value.VentureId,
                VentureCompletesAt = pair.Value.VentureCompletesAt,
                StoredParts = pair.Value.StoredParts,
                Listings = (pair.Value.Listings ?? []).Where(item => item.ItemId != 0 && item.Quantity != 0).ToList(),
                Gil = pair.Value.Gil
            });
        SalesHistory = (SalesHistory ?? []).Where(sale => sale is not null && sale.ItemId != 0 && sale.Quantity != 0).ToList();
        UniversalisPendingItemIds = (UniversalisPendingItemIds ?? []).Where(id => id != 0).Distinct().ToList();
        UniversalisLastBoardSearchAt = (UniversalisLastBoardSearchAt ?? []).Where(pair => pair.Key != 0)
            .ToDictionary(pair => pair.Key, pair => pair.Value);
        SniperThresholdFraction = double.IsFinite(SniperThresholdFraction)
            ? Math.Clamp(SniperThresholdFraction, 0.01, 1.0) : 0.910;
        SniperMinimumSales14Days = Math.Clamp(SniperMinimumSales14Days, 1, 500);
        DashboardRefreshMinutes = Math.Clamp(DashboardRefreshMinutes, 1, 30);
        SniperHistoryDays = Math.Clamp(SniperHistoryDays, 0, 14);
        SniperMinimumItemPrice = Math.Clamp(SniperMinimumItemPrice, 1, 999_999_999);
        SniperMinimumSalesPerDay = double.IsFinite(SniperMinimumSalesPerDay) ? Math.Clamp(SniperMinimumSalesPerDay, 0, 1000000) : 1;
        SniperMinimumDiscountPercent = double.IsFinite(SniperMinimumDiscountPercent) ? Math.Clamp(SniperMinimumDiscountPercent, 0, 100) : 0;
        SniperMinimumUnitProfit = Math.Clamp(SniperMinimumUnitProfit, 0, 999_999_999);
        SniperMinimumUnitSaving = Math.Clamp(SniperMinimumUnitSaving, 0, 999_999_999);
        SniperResaleTaxPercent = double.IsFinite(SniperResaleTaxPercent) ? Math.Clamp(SniperResaleTaxPercent, 0, 100) : 5;
        SniperPurchaseFeePercent = double.IsFinite(SniperPurchaseFeePercent) ? Math.Clamp(SniperPurchaseFeePercent, 0, 100) : 5;
        if (SniperUseRegionPrices) SniperUseDataCenterPrices = false;
    }

    /// <summary>Most units of an item that may be listed across all retainers; 0 means no cap.</summary>
    public uint ListingCapFor(uint itemId) =>
        Active(RuleList.Caps).Amounts.TryGetValue(itemId, out var cap) ? cap : 0;

    public int CrystalKeepFor(uint itemId) =>
        CrystalKeepOverrides.TryGetValue(itemId, out var keep) ? keep : CrystalKeepAmount;

    public int GlobalPriceScope => UseRegionPrices ? 2 : UseDataCenterPrices ? 1 : 0;

    /// <summary>Effective price scope for an item: its override when set, otherwise the global scope (0 World, 1 Data Center, 2 Region).</summary>
    public int PriceScopeFor(uint itemId) =>
        Active(RuleList.Prices).Prices.TryGetValue(itemId, out var scope) && scope is >= 0 and <= 2 ? scope : GlobalPriceScope;

    public int PriceDropReviewPercentFor(uint currentPrice) => currentPrice < 10_000
        ? PriceDropUnder10KPercent
        : currentPrice < 1_000_000
            ? PriceDrop10KTo999KPercent
            : currentPrice < 10_000_000
                ? PriceDrop1MTo9999KPercent
                : PriceDrop10MPlusPercent;
}
