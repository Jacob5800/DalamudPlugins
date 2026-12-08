using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Plugin.Services;
using Dalamud.Utility;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace RetainerPricer;

/// <summary>
/// Reads the game's own retainer Sale History window (Summoning Bell, retainer, View sale history) when the player opens it,
/// and hands its rows to <see cref="PricingController.ImportRetainerHistory"/>. It only reads: it never opens or clicks anything.
/// </summary>
internal sealed unsafe class RetainerHistoryImport : IDisposable
{
    private const string AddonName = "RetainerHistory";
    private readonly IAddonLifecycle lifecycle;
    private readonly IPluginLog log;
    private readonly PricingController controller;
    private readonly Func<string, uint?> itemIdByName;
    private readonly HashSet<string> discovered = [];
    private string lastSignature = string.Empty;
    private DateTimeOffset nextRead;
    private bool disposed;

    public string Status { get; private set; } = "Open the retainer's Sale History window to import its sales.";

    // Receives the history the server sends; the window text stays as the fallback if a game patch breaks this.
    private delegate nint ProcessHistory(nint self, nint data);
    private const string ProcessHistorySignature = "40 53 56 57 41 57 48 83 EC 38 48 8B F1";
    private readonly Dalamud.Hooking.Hook<ProcessHistory>? hook;

    private ulong exactRetainer;
    private DateTimeOffset exactAt;

    private nint OnHistoryData(nint self, nint data)
    {
        var result = hook!.Original(self, data);
        try
        {
            if (disposed || data == 0) return result;
            var sales = RetainerHistoryPacket.Parse(new ReadOnlySpan<byte>((void*)data, RetainerHistoryPacket.Size), DateTimeOffset.UtcNow);
            var manager = FFXIVClientStructs.FFXIV.Client.Game.RetainerManager.Instance();
            var active = manager == null ? null : manager->GetActiveRetainer();
            if (sales.Count == 0 || active == null || active->RetainerId == 0) return result;
            var id = active->RetainerId;
            var retainer = controller.KnownRetainers().FirstOrDefault(known => known.Id == id);
            if (retainer.Id == 0) return result;
            var changed = controller.ImportExactSales(retainer.Id, retainer.Name, retainer.WorldId, sales);
            (exactRetainer, exactAt) = (retainer.Id, DateTimeOffset.UtcNow);
            Status = $"Sale History of {retainer.Name}: {sales.Count} sale(s) received, {changed} added or confirmed.";
            log.Information(Status);
        }
        catch (Exception ex) { log.Warning(ex, "Could not record the retainer's sale history data."); }
        return result;
    }

    public RetainerHistoryImport(IAddonLifecycle lifecycle, IPluginLog log, PricingController controller, Func<string, uint?> itemIdByName,
        IGameInteropProvider interop)
    {
        this.lifecycle = lifecycle;
        this.log = log;
        this.controller = controller;
        this.itemIdByName = itemIdByName;
        lifecycle.RegisterListener(AddonEvent.PostSetup, AddonName, OnShown);
        lifecycle.RegisterListener(AddonEvent.PostRefresh, AddonName, OnShown);
        lifecycle.RegisterListener(AddonEvent.PostRequestedUpdate, AddonName, OnShown);
        lifecycle.RegisterListener(AddonEvent.PostUpdate, AddonName, OnUpdate);
        lifecycle.RegisterListener(AddonEvent.PreFinalize, AddonName, OnClosed);
        // If the window has another name on this client, say so once in the log instead of staying silent.
        lifecycle.RegisterListener(AddonEvent.PostSetup, OnAnySetup);
        try
        {
            hook = interop.HookFromSignature<ProcessHistory>(ProcessHistorySignature, OnHistoryData);
            hook.Enable();
        }
        catch (Exception ex)
        {
            hook?.Dispose();
            hook = null;
            log.Warning(ex, "Exact sale history is unavailable on this game version; the Sale History window text is read instead.");
        }
    }

    private void OnAnySetup(AddonEvent _, AddonArgs args)
    {
        if (disposed || args.AddonName == AddonName || !args.AddonName.Contains("History", StringComparison.OrdinalIgnoreCase)) return;
        if (discovered.Add(args.AddonName))
            log.Information($"Retainer Pricer saw a window named '{args.AddonName}'; sale import only reads '{AddonName}'.");
    }

    private void OnClosed(AddonEvent _, AddonArgs args) { lastSignature = string.Empty; }
    private void OnShown(AddonEvent _, AddonArgs args) { if (!disposed) { nextRead = DateTimeOffset.MinValue; Read((AtkUnitBase*)args.Addon.Address); } }

    // The rows arrive after the window opens, so look again about twice a second while it is open.
    private void OnUpdate(AddonEvent _, AddonArgs args)
    {
        if (disposed) return;
        var now = DateTimeOffset.UtcNow;
        if (now < nextRead) return;
        nextRead = now.AddMilliseconds(500);
        Read((AtkUnitBase*)args.Addon.Address);
    }

    private void Read(AtkUnitBase* addon)
    {
        try
        {
            if (addon == null || !addon->IsReady) return;
            var allTexts = new List<string>();
            var rows = new List<IReadOnlyList<HistoryText>>();
            CollectTexts(&addon->UldManager, allTexts, rows, 0);
            var retainers = controller.KnownRetainers();
            var owner = retainers.Where(retainer => retainer.Name.Length > 0 && allTexts.Any(text =>
                string.Equals(RetainerHistoryParser.Clean(text), retainer.Name, StringComparison.OrdinalIgnoreCase))).ToList();
            var now = DateTimeOffset.UtcNow;
            var parsed = rows.Select(row => RetainerHistoryParser.ParseRow(row, now)).OfType<HistoryRow>().ToList();
            var signature = $"{owner.FirstOrDefault().Id}|{rows.Count}|{string.Join(";", parsed.Select(row => $"{row.Item}/{row.Quantity}/{row.Price}/{row.SoldAt:O}"))}";
            if (signature == lastSignature) return;
            lastSignature = signature;
            if (parsed.Count == 0)
            {
                Status = rows.Count == 0 ? "Sale History is open but no rows have loaded yet."
                    : "Sale History rows could not be read on this client.";
                if (rows.Count > 0)
                    log.Warning($"Sale History rows were found but not understood. First row texts: {string.Join(" | ", rows[0].Select(text => text.Text))}");
                return;
            }
            if (owner.Count != 1)
            {
                Status = "Sale History is open, but its retainer is not one of the read retainers. Read the retainer listings first.";
                return;
            }
            var retainer = owner[0];
            // The exact data for this window already arrived; reading its text as well would record sales twice.
            if (retainer.Id == exactRetainer && now - exactAt < TimeSpan.FromMinutes(5)) return;
            var changed = controller.ImportRetainerHistory(retainer.Id, retainer.Name, retainer.WorldId, parsed, itemIdByName);
            Status = $"Sale History of {retainer.Name}: {parsed.Count} sale(s) read, {changed} added or completed.";
            log.Information(Status);
        }
        catch (Exception ex) { log.Warning(ex, "Could not read the retainer Sale History window."); }
    }

    // Walks the window's nodes: texts that sit in list rows are grouped per row, every other text is kept for the retainer name.
    private static void CollectTexts(AtkUldManager* manager, List<string> all, List<IReadOnlyList<HistoryText>> rows, int depth)
    {
        if (manager == null || depth > 6) return;
        for (var i = 0; i < manager->NodeListCount; i++)
        {
            var node = manager->NodeList[i];
            if (node == null || !node->IsVisible()) continue;
            if (node->Type == NodeType.Text)
            {
                var text = ((AtkTextNode*)node)->NodeText.ExtractText();
                if (!string.IsNullOrWhiteSpace(text)) all.Add(text);
                continue;
            }
            if ((int)node->Type < 1000) continue;
            var component = ((AtkComponentNode*)node)->Component;
            if (component == null) continue;
            if (component->GetComponentType() is ComponentType.List or ComponentType.TreeList)
            {
                var list = (AtkComponentList*)component;
                for (var row = 0; row < Math.Min(list->ListLength, 100); row++)
                {
                    var renderer = list->GetItemRenderer(row);
                    if (renderer == null || renderer->OwnerNode == null || !renderer->OwnerNode->IsVisible()) continue;
                    var texts = new List<HistoryText>();
                    CollectRowTexts(&renderer->UldManager, texts, 0);
                    if (texts.Count > 0) rows.Add(texts);
                }
                continue;
            }
            CollectTexts(&component->UldManager, all, rows, depth + 1);
        }
    }

    private static void CollectRowTexts(AtkUldManager* manager, List<HistoryText> texts, int depth)
    {
        if (manager == null || depth > 6) return;
        for (var i = 0; i < manager->NodeListCount; i++)
        {
            var node = manager->NodeList[i];
            if (node == null || !node->IsVisible()) continue;
            if (node->Type == NodeType.Text)
            {
                var text = ((AtkTextNode*)node)->NodeText.ExtractText();
                if (!string.IsNullOrWhiteSpace(text)) texts.Add(new HistoryText(text, node->ScreenX));
            }
            else if ((int)node->Type >= 1000)
            {
                var component = ((AtkComponentNode*)node)->Component;
                if (component != null) CollectRowTexts(&component->UldManager, texts, depth + 1);
            }
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        hook?.Dispose();
        lifecycle.UnregisterListener(AddonEvent.PostSetup, AddonName, OnShown);
        lifecycle.UnregisterListener(AddonEvent.PostRefresh, AddonName, OnShown);
        lifecycle.UnregisterListener(AddonEvent.PostRequestedUpdate, AddonName, OnShown);
        lifecycle.UnregisterListener(AddonEvent.PostUpdate, AddonName, OnUpdate);
        lifecycle.UnregisterListener(AddonEvent.PreFinalize, AddonName, OnClosed);
        lifecycle.UnregisterListener(AddonEvent.PostSetup, OnAnySetup);
    }
}
