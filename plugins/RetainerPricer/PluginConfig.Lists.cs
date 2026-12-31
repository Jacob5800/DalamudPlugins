namespace RetainerPricer;

public sealed partial class PluginConfig
{
    public Dictionary<ulong, string> ListCharacters { get; set; } = [];
    public Dictionary<RuleList, Dictionary<ulong, ListChanges>> CharacterLists { get; set; } = [];
    public Dictionary<RuleList, ulong> ListEditors { get; set; } = [];
    internal Func<ulong> LoggedIn = () => 0;
    internal const ulong FollowLogin = ulong.MaxValue;
    private readonly Dictionary<(RuleList Kind, ulong Id), (ListView View, Dictionary<string,ListValue> Before)> views = [];
    private readonly Dictionary<RuleList, ListView> sharedViews = [];

    internal ulong EditorId(RuleList kind)
    {
        var id = ListEditors.GetValueOrDefault(kind);
        return id == FollowLogin ? LoggedIn() : id;
    }

    internal ListView Shared(RuleList kind)
    {
        if (sharedViews.TryGetValue(kind, out var cached)) return cached;
        var view = new ListView(kind);
        switch (kind)
        {
            case RuleList.Exceptions: view.Items = ExcludedItemIds; break;
            case RuleList.DontMarket: view.Items = DontMarketItemIds; break;
            case RuleList.NoReprice: view.Items = NoRepriceItemIds; break;
            case RuleList.Desynthesis: view.Items = DesynthesisItemIds; break;
            case RuleList.Sell: view.Items = RetainerSaleWhitelistItemIds; break;
            case RuleList.DontVendor: view.Items = DontVendorItemIds; break;
            case RuleList.Strife: view.Names = StrifeRetainerNames; break;
            case RuleList.Prices: view.Prices = ItemPriceScopeOverrides; break;
            case RuleList.Caps: view.Amounts = ItemListingCaps; break;
            case RuleList.Batch: view.Amounts = BatchSaleQuantities; view.Maximums = BatchSaleMaxQuantities; break;
        }
        return sharedViews[kind] = view;
    }

    internal ListChanges? Changes(RuleList kind, ulong id) =>
        CharacterLists.GetValueOrDefault(kind)?.GetValueOrDefault(id);

    internal ListChanges EnsureChanges(RuleList kind, ulong id)
    {
        if (id == 0) throw new InvalidOperationException("Select a character first.");
        if (!CharacterLists.TryGetValue(kind, out var byOwner)) CharacterLists[kind] = byOwner = [];
        if (!byOwner.TryGetValue(id, out var changes)) byOwner[id] = changes = new();
        return changes;
    }

    internal ListView Active(RuleList kind) => ForOwner(kind, LoggedIn());
    internal ListView Edit(RuleList kind)
    {
        var id = EditorId(kind);
        return id == 0 && ListEditors.GetValueOrDefault(kind) != 0 ? new ListView(kind) : ForOwner(kind, id, true);
    }
    // Inventory shortcuts never edit an offline character.
    internal bool PersonalShortcut(RuleList kind) =>
        ListEditors.GetValueOrDefault(kind) != 0 || Changes(kind, LoggedIn()) is { Independent: true } or { Entries.Count: > 0 };

    internal ListView Shortcut(RuleList kind) =>
        ForOwner(kind, PersonalShortcut(kind) ? LoggedIn() : 0, true);

    internal ListView ForOwner(RuleList kind, ulong id, bool editing = false)
    {
        if (id == 0) return Shared(kind);
        if (views.TryGetValue((kind,id), out var cached)) return cached.View;
        var changes = Changes(kind, id);
        if (!editing && changes == null) return Shared(kind);
        var before = (changes ?? new()).Resolve(Shared(kind).Read());
        var view = new ListView(kind);
        foreach (var (key, value) in before) view.Set(key, value);
        views[(kind,id)] = (view, before);
        return view;
    }

    // What was chosen for this item: null follows the shared entry, -1 uses the Pricing setting, 0-2 is a scope.
    // id 0 is the shared entry for all characters.
    internal int? ItemScopeChoice(ulong id, uint item)
    {
        if (id == 0) return Shared(RuleList.Prices).Prices.TryGetValue(item, out var shared) ? shared : null;
        return Changes(RuleList.Prices, id)?.Entries.TryGetValue(item.ToString(), out var own) == true ? own?.Value ?? -1 : null;
    }

    internal int ItemScopeFor(ulong id, uint item) =>
        ForOwner(RuleList.Prices, id).Prices.TryGetValue(item, out var scope) && scope is >= 0 and <= 2 ? scope : GlobalPriceScope;

    internal void SetItemScope(ulong id, uint item, int? choice)
    {
        CommitLists();
        if (id == 0)
        {
            if (choice is >= 0 and <= 2) ItemPriceScopeOverrides[item] = choice.Value;
            else ItemPriceScopeOverrides.Remove(item);
        }
        else
        {
            var changes = EnsureChanges(RuleList.Prices, id);
            if (choice is null) changes.Entries.Remove(item.ToString());
            else changes.Entries[item.ToString()] = choice is >= 0 and <= 2 ? new(choice.Value) : null;
            if (!changes.Independent && changes.Entries.Count == 0) CharacterLists[RuleList.Prices].Remove(id);
        }
        ResetListViews();
    }

    internal void CommitLists()
    {
        foreach (var ((kind,id), (view,before)) in views)
        {
            var after = view.Read();
            if (before.Count == after.Count && before.All(p => p.Value == after.GetValueOrDefault(p.Key))) continue;
            EnsureChanges(kind,id).Update(Shared(kind).Read(), before, after);
        }
        ResetListViews();
    }

    internal void ResetListViews()
    {
        views.Clear();
        sharedViews.Clear();
    }
}
