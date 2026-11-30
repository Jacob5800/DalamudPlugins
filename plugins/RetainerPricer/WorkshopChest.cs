using System.Runtime.InteropServices;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace RetainerPricer;

internal sealed unsafe class WorkshopChest(ISigScanner scanner)
{
    internal const uint Fuel = 10155;
    private const string MoveSignature = "48 89 5C 24 10 48 89 6C 24 18 56 57 41 55 41 56 41 57 48 83 EC 30 8D BA 60 F0 FF FF 45 0F BF E8 8D 82 FC EF FF FF 41 8B E9 44 8B FA 4C 8B F1";
    private delegate int MoveItem(InventoryManager* manager, InventoryType source, ushort sourceSlot, InventoryType destination, ushort destinationSlot, int quantity);
    private MoveItem? move;
    private static readonly InventoryType[] Bags = [InventoryType.Inventory1, InventoryType.Inventory2, InventoryType.Inventory3, InventoryType.Inventory4];
    private static readonly InventoryType[] Pages = [InventoryType.FreeCompanyPage1, InventoryType.FreeCompanyPage2, InventoryType.FreeCompanyPage3, InventoryType.FreeCompanyPage4, InventoryType.FreeCompanyPage5];
    private readonly Dictionary<(uint Item, InventoryType Page), int> borrowed = [];
    private readonly Dictionary<uint, int> personal = [];
    private readonly record struct Slot(InventoryType Bag, ushort Index, int Count);
    private sealed record Transfer(uint Item, Slot From, Slot To, int Amount, bool Return, DateTimeOffset Deadline);
    private Transfer? pending;

    internal bool Unsettled => pending != null || borrowed.Count > 0;
    internal bool HasUnconfirmedTransfer => pending != null;
    internal string Outstanding => string.Join(", ", borrowed.Select(x => $"{x.Value} of item {x.Key.Item} from Items {Array.IndexOf(Pages, x.Key.Page) + 1}"));

    internal void ReconcileUse()
    {
        var manager = InventoryManager.Instance();
        if (manager == null || pending != null) return;
        foreach (var item in borrowed.Keys.Select(key => key.Item).Distinct().ToArray())
        {
            var held = Math.Max(0, manager->GetInventoryItemCount(item) - personal.GetValueOrDefault(item));
            var recorded = borrowed.Where(entry => entry.Key.Item == item).Sum(entry => entry.Value);
            if (recorded > held) RecordUse(item, recorded - held);
        }
        if (borrowed.Count == 0) personal.Clear();
    }

    private void RecordUse(uint item, int amount)
    {
        foreach (var key in borrowed.Keys.Where(key => key.Item == item).ToArray())
        {
            var used = Math.Min(amount, borrowed[key]);
            if (used == borrowed[key]) borrowed.Remove(key);
            else borrowed[key] -= used;
            amount -= used;
        }
    }

    // Only called while the chest addon is open. An unknown result is never retried.
    internal string? Step(uint item, int target, bool returning, uint permissions, DateTimeOffset now)
    {
        var manager = InventoryManager.Instance();
        if (manager == null) return "Inventory unavailable.";
        if (pending is { } transfer)
        {
            if (Count(manager, transfer.From, transfer.Item) == transfer.From.Count - transfer.Amount &&
                Count(manager, transfer.To, transfer.Item) == transfer.To.Count + transfer.Amount)
            {
                var key = (transfer.Item, transfer.Return ? transfer.To.Bag : transfer.From.Bag);
                var remaining = borrowed.GetValueOrDefault(key) + (transfer.Return ? -transfer.Amount : transfer.Amount);
                if (remaining == 0) borrowed.Remove(key);
                else borrowed[key] = remaining;
                pending = null;
            }
            else return now >= transfer.Deadline ? "Company Chest transfer could not be confirmed. Check both inventories." : null;
        }

        InventoryType[] from, to;
        int amount;
        if (returning)
        {
            ReconcileUse();
            if (borrowed.Count == 0) return "";
            var entry = borrowed.First();
            (item, var page) = entry.Key;
            amount = Math.Min(entry.Value, Math.Max(0, manager->GetInventoryItemCount(item) - personal.GetValueOrDefault(item)));
            if (amount == 0) return "No unused borrowed supplies could be identified.";
            if (Access(page, permissions) < 2) return "The original Company Chest tab no longer allows deposits.";
            from = Bags;
            to = [page];
        }
        else
        {
            var have = manager->GetInventoryItemCount(item);
            amount = target - have;
            if (amount <= 0) return "";
            personal.TryAdd(item, have);
            from = Pages.Where(page => Access(page, permissions) == 3).ToArray();
            to = Bags;
        }

        var source = Find(manager, from, item, false);
        var destination = Find(manager, to, item, true);
        if (source is not { } src || destination is not { } dst)
            return returning ? "No usable slot in the original Company Chest tab." : "No available supplies or inventory space.";
        amount = Math.Min(amount, Math.Min(src.Count, 999 - dst.Count));
        if (move == null)
        {
            if (!scanner.TryScanText(MoveSignature, out var address)) return "Company Chest quantity transfers are unavailable on this game build.";
            move = Marshal.GetDelegateForFunctionPointer<MoveItem>(address);
        }
        pending = new(item, src, dst, amount, returning, now.AddSeconds(8));
        move(manager, src.Bag, src.Index, dst.Bag, dst.Index, amount);
        return null;
    }

    private static uint Access(InventoryType page, uint permissions) => (permissions >> (2 * Array.IndexOf(Pages, page))) & 3;

    private static int Count(InventoryManager* manager, Slot slot, uint item)
    {
        var bag = manager->GetInventoryContainer(slot.Bag);
        if (bag == null || !bag->IsLoaded || slot.Index >= bag->Size) return -1;
        var entry = bag->GetInventorySlot(slot.Index);
        if (entry == null) return -1;
        return entry->IsEmpty() ? 0 : entry->ItemId == item ? (int)entry->GetQuantity() : -1;
    }

    private static Slot? Find(InventoryManager* manager, InventoryType[] containers, uint item, bool destination)
    {
        Slot? empty = null;
        foreach (var type in containers)
        {
            var bag = manager->GetInventoryContainer(type);
            if (bag == null || !bag->IsLoaded) continue;
            for (ushort index = 0; index < bag->Size; index++)
            {
                var slot = new Slot(type, index, 0);
                var count = Count(manager, slot, item);
                if (destination && count == 0) empty ??= slot;
                if (count > 0 && (!destination || count < 999)) return slot with { Count = count };
            }
        }
        return empty;
    }
}