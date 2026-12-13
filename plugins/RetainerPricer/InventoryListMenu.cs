using Dalamud.Game.Gui.ContextMenu;
using Dalamud.Plugin.Services;
using Dalamud.Game.Text.SeStringHandling;

namespace RetainerPricer;

internal sealed class InventoryListMenu : IDisposable
{
    private readonly IContextMenu menus;
    private readonly PluginConfig config;
    private readonly Action save;
    private readonly IReadOnlyDictionary<uint, (bool Marketable, bool Vendorable)> eligibility;
    private readonly NativeMarketBridge bridge;
    public IReadOnlySet<uint> DesynthesizableItemIds { get; set; } = new HashSet<uint>();
    public Action<uint>? SearchUniversalis { get; set; }

    public InventoryListMenu(IContextMenu menus, PluginConfig config, Action save, NativeMarketBridge bridge,
        IReadOnlyDictionary<uint, (bool Marketable, bool Vendorable)> eligibility)
    {
        (this.menus, this.config, this.save) = (menus, config, save);
        this.eligibility = eligibility;
        this.bridge = bridge;
        menus.OnMenuOpened += OnMenuOpened;
    }

    private void OnMenuOpened(IMenuOpenedArgs args)
    {
        if (args.AddonName is "ItemSearchResult" or "ItemSearch")
        {
            var rawId = bridge.GetMarketboardContextItemId();
            var marketItemId = rawId >= 1_000_000 ? rawId - 1_000_000 : rawId;
            if (eligibility.TryGetValue(marketItemId, out var capability) && capability.Marketable)
                args.AddMenuItem(new MenuItem { Name = "Search on Universalis", OnClicked = _ => SearchUniversalis?.Invoke(rawId) });
        }
        if (!config.ShowInventoryContextMenu) return;
        if (args.Target is not MenuTargetInventory target || target.TargetItem is not { } item) return;
        var id = item.BaseItemId;
        if (!eligibility.TryGetValue(id, out var capabilities)) return;
        var marketable = capabilities.Marketable && !item.IsCollectable && item.SpiritbondOrCollectability == 0;
        if (marketable)
        {
            var lookupId = item.IsHq ? id + 1_000_000u : id;
            args.AddMenuItem(new MenuItem { Name = "Price lookup", OnClicked = _ => SearchUniversalis?.Invoke(lookupId) });
        }
        var vendorable = capabilities.Vendorable && !item.IsCollectable;
        var protectionsAvailable = ItemProtection.TryGetExcludedItemIds(bridge, config, out var protectedIds, out _, out _);
        var eligibleForSale = protectionsAvailable && !protectedIds.Contains(id);
        AddList(args, id, "desynthesis list", RuleList.Desynthesis, DesynthesizableItemIds.Contains(id) && !item.IsCollectable);
        AddList(args, id, "exceptions", RuleList.Exceptions, marketable || vendorable);
        AddList(args, id, "don't market", RuleList.DontMarket, capabilities.Marketable);
        AddList(args, id, "don't reprice", RuleList.NoReprice, marketable && eligibleForSale);
        var batchOwner = config.LoggedIn();
        var removeBatch = config.Shortcut(RuleList.Batch).Amounts.ContainsKey(id);
        if (removeBatch || (marketable && eligibleForSale)) args.AddMenuItem(new MenuItem
        {
            Name = ColoredName(removeBatch, "batch selling", config.PersonalShortcut(RuleList.Batch)),
            OnClicked = _ =>
            {
                if (batchOwner == 0 || batchOwner != config.LoggedIn()) return;
                if (removeBatch)
                {
                    config.Shortcut(RuleList.Batch).Amounts.Remove(id);
                    config.Shortcut(RuleList.Batch).Maximums.Remove(id);
                }
                else config.Shortcut(RuleList.Batch).Amounts.TryAdd(id, 10);
                save();
            }
        });
        AddList(args, id, "retainer sale whitelist", RuleList.Sell,
            vendorable && eligibleForSale && !config.Active(RuleList.DontVendor).Items.Contains(id));
        AddList(args, id, "don't vendor", RuleList.DontVendor, vendorable);
    }

    private void AddList(IMenuOpenedArgs args, uint id, string name, RuleList kind, bool canAdd)
    {
        var owner = config.LoggedIn();
        var remove = config.Shortcut(kind).Items.Contains(id);
        if (!remove && !canAdd) return;
        args.AddMenuItem(new MenuItem
        {
            Name = ColoredName(remove, name, config.PersonalShortcut(kind)),
            OnClicked = _ =>
            {
                if (owner == 0 || owner != config.LoggedIn()) return;
                var list = config.Shortcut(kind).Items;
                if (remove) list.RemoveAll(value => value == id);
                else if (!list.Contains(id)) list.Add(id);
                save();
            }
        });
    }

    private static SeString ColoredName(bool remove, string list, bool personal) => new SeStringBuilder()
        .AddUiForeground((ushort)(remove ? 17 : list == "desynthesis list" ? 37 : list is "retainer sale whitelist" or "don't vendor" ? 31 : 45))
        .AddText($"{(remove ? "Remove from" : "Add to")} {list}{(personal ? " (this character)" : "")}")
        .AddUiForegroundOff().Build();

    public void Dispose() => menus.OnMenuOpened -= OnMenuOpened;
}
