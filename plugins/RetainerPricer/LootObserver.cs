using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Info;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;

namespace RetainerPricer;

internal sealed unsafe class LootObserver(SubmarineLoot loot, IGameGui gui, IDataManager data,
    IClientState client, ICondition conditions, IPluginLog log)
{
    private long next, nextCompany;

    private string CompanyLabel(InfoProxyFreeCompany* fc)
    {
        var world = data.GetExcelSheet<World>().GetRowOrDefault(fc->HomeWorldId)?.Name.ExtractText();
        var label = string.IsNullOrWhiteSpace(fc->NameString) ? $"FC {fc->Id}" : fc->NameString;
        return string.IsNullOrEmpty(world) ? label : label + "@" + world;
    }
    private ulong house;
    private DateTimeOffset lastReport;

    internal void Update(bool collecting = false)
    {
        if (!client.IsLoggedIn ||
            conditions[ConditionFlag.BetweenAreas] || conditions[ConditionFlag.BetweenAreas51])
        {
            if (loot.Pending != null) loot.Cancel();
            return;
        }
        var ticks = Environment.TickCount64;
        var workshop = client.TerritoryType is 423 or 424 or 425 or 653 or 984;
        if (!collecting && ticks < next && (!workshop || next != nextCompany)) return;
        next = ticks + 100;
        try
        {
            if (ticks >= nextCompany)
            {
                nextCompany = ticks + 5000;
                var fc = InfoProxyFreeCompany.Instance();
                if (fc != null && fc->Id != 0 && !string.IsNullOrWhiteSpace(fc->NameString))
                    loot.RememberCompany(fc->Id, CompanyLabel(fc));
            }
            if (workshop) Sample(DateTimeOffset.UtcNow);
            else { loot.Cancel(); next = nextCompany; }
        }
        catch (Exception e)
        {
            loot.Cancel();
            log.Warning(e, "Submarine loot capture paused for 30 seconds.");
            next = ticks + 30000;
        }
    }

    private void Sample(DateTimeOffset now)
    {
        var housing = HousingManager.Instance();
        if (housing == null || housing->WorkshopTerritory == null) return;
        var workshop = housing->WorkshopTerritory;
        var report = (AtkUnitBase*)gui.GetAddonByName("AirShipExplorationResult").Address;
        var open = report != null && report->IsReady && report->IsVisible;
        if (!open && loot.Pending == null) return;
        var fc = InfoProxyFreeCompany.Instance();
        if (fc == null || fc->Id == 0) return;
        var subs = workshop->Submersible.DataPointers;
        if (loot.Pending is { } pending)
        {
            var previous = subs[pending.Slot].Value;
            if (house != workshop->HouseId.Id || now - lastReport > TimeSpan.FromSeconds(15)) loot.Cancel();
            else if (previous != null && previous->NameString == pending.Vessel)
                loot.CheckReturn(fc->Id, previous->RegisterTime, previous->ReturnTime, now);
        }
        if (!open) return;
        var active = subs[4].Value;
        if (active == null || active->ReturnTime == 0 || active->ReturnTime > now.ToUnixTimeSeconds()) return;
        var slot = 0;
        while (slot < 4 && subs[slot].Value != active) slot++;
        if (slot == 4 || string.IsNullOrEmpty(active->NameString)) return;
        var drops = new List<LootDrop>();
        void Add(uint id, uint count, bool hq)
        {
            if (id == 0 || count == 0 || !data.GetExcelSheet<Item>().TryGetRow(id, out var item)) return;
            uint price = item.PriceLow;
            drops.Add(new(id, item.Name.ExtractText(), item.Icon, count, hq ? price * 11 / 10 : price, hq));
        }
        foreach (var reward in active->GatheredData)
        {
            Add(reward.ItemIdPrimary, reward.ItemCountPrimary, reward.ItemHQPrimary);
            Add(reward.ItemIdAdditional, reward.ItemCountAdditional, reward.ItemHQAdditional);
        }
        var route = string.Empty;
        foreach (var id in active->CurrentExplorationPoints)
            if (id != 0 && data.GetExcelSheet<SubmarineExploration>().TryGetRow(id, out var point))
                route += point.Location.ExtractText();
        var label = CompanyLabel(fc);
        lastReport = now;
        house = workshop->HouseId.Id;
        loot.Observe(new(fc->Id, label, slot, active->RegisterTime, active->NameString,
            active->ReturnTime, route, now, drops));
    }
}
