using Dalamud.Bindings.ImGui;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Interface.Utility;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace RetainerPricer;

/// <summary>
/// A checkbox beside the officer's Expert Delivery list that hands in every eligible inventory item, one at a time.
/// It always starts unticked, and stops on anything unexpected.
/// </summary>
internal sealed unsafe class ExpertDeliveryAuto(IGameGui gui, NativeMarketBridge bridge, PluginConfig config, IPluginLog log, Action save)
{
    private bool running;
    private string status = "";
    private DateTimeOffset next;
    private DateTimeOffset deadline;
    private uint pendingItem;
    private int pendingCopies;
    private int pendingSeals;
    private bool delivering;
    private int delivered;
    private long seals;

    public void Draw(bool busy, bool shiftHeld)
    {
        var addon = gui.GetAddonByName<AddonGrandCompanySupplyList>("GrandCompanySupplyList");
        if (addon == null || !addon->IsVisible || addon->SelectedTab != 2)
        {
            if (running) Stop("Stopped: the Expert Delivery list was closed.");
            return;
        }

        var viewport = ImGuiHelpers.MainViewport.Pos;
        ImGui.SetNextWindowPos(viewport + new System.Numerics.Vector2(addon->X, addon->Y), ImGuiCond.Always, new System.Numerics.Vector2(0, 1));
        if (ImGui.Begin("Expert delivery##RetainerPricer", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.AlwaysAutoResize |
                ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoFocusOnAppearing))
        {
            var ticked = running;
            ImGui.BeginDisabled(busy && !running);
            if (ImGui.Checkbox("Hand in all eligible items (Retainer Pricer)", ref ticked))
            {
                if (ticked) Start();
                else Stop("Stopped.");
            }
            ImGui.EndDisabled();
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Delivers inventory gear one item at a time. Gear sets, Exceptions and Don't vendor items are kept. Hold Shift to stop. Deliveries cannot be undone.");
            ImGui.BeginDisabled(running);
            ImGui.SetNextItemWidth(120);
            var minimum = config.ExpertDeliveryMinimumSeals;
            if (ImGui.InputInt("Minimum seals per item", ref minimum)) { config.ExpertDeliveryMinimumSeals = Math.Max(0, minimum); save(); }
            ImGui.EndDisabled();
            if (status.Length > 0) ImGui.TextUnformatted(status);
        }
        ImGui.End();

        if (!running) return;
        if (shiftHeld) { Stop("Stopped: Shift held."); return; }
        try { Tick(addon); }
        catch (Exception ex) { log.Warning(ex, "Expert delivery failed."); Stop("Stopped after an error."); }
    }

    private void Start()
    {
        running = true;
        delivering = false;
        pendingItem = 0;
        delivered = 0;
        seals = 0;
        next = DateTimeOffset.UtcNow.AddMilliseconds(500);
        status = "Starting...";
    }

    private void Stop(string reason)
    {
        running = false;
        status = delivered > 0 ? $"{reason} Delivered {delivered} item(s) for {seals:N0} seals." : reason;
        log.Information($"Expert delivery: {status}");
    }

    private void Tick(AddonGrandCompanySupplyList* addon)
    {
        var now = DateTimeOffset.UtcNow;
        if (now < next) return;
        next = now.AddMilliseconds(600);

        // Melded or otherwise unusual items make the game ask first: that answer is the player's.
        var question = (AtkUnitBase*)gui.GetAddonByName("SelectYesno").Address;
        if (question != null && question->IsVisible) { Stop("Stopped: the game is asking for confirmation. Answer it yourself."); return; }

        var reward = gui.GetAddonByName<AddonGrandCompanySupplyReward>("GrandCompanySupplyReward");
        if (reward != null && reward->IsVisible)
        {
            if (pendingItem == 0) { Stop("Stopped: a reward window was already open."); return; }
            if (!delivering && NativeUiButton.Click((AtkUnitBase*)reward, reward->DeliverButton))
            {
                delivering = true;
                deadline = now.AddSeconds(10);
            }
            else if (now > deadline) Stop("Stopped: the Deliver button could not be used.");
            return;
        }
        if (addon->NumBlockingAddons != 0) return;

        var agent = AgentGrandCompanySupply.Instance();
        var list = addon->ExpertDeliveryList;
        if (agent == null || agent->ItemArray == null || agent->NumItems is < 11 or > 1000 || list == null) return;

        if (pendingItem != 0)
        {
            if (!delivering) { if (now > deadline) Stop("Stopped: the reward window did not open."); return; }
            if (Copies(agent, pendingItem) >= pendingCopies) { if (now > deadline) Stop("Stopped: the delivery was not confirmed."); return; }
            delivered++;
            seals += pendingSeals;
            pendingItem = 0;
            delivering = false;
        }

        if (!bridge.TryReadSavedGearsetItemIds(out var protectedIds, out var error)) { Stop("Stopped: " + error); return; }
        var player = PlayerState.Instance();
        var inventory = InventoryManager.Instance();
        if (player == null || inventory == null || player->GrandCompany == 0) { Stop("Stopped: your company seals could not be read."); return; }
        var carried = inventory->GetCompanySeals(player->GrandCompany);
        var cap = inventory->GetMaxCompanySeals(player->GrandCompany);
        var capReached = false;

        for (var i = 11; i < agent->NumItems; i++)
        {
            ref var item = ref agent->ItemArray[i];
            if (!InBags(item.Inventory) || !item.IsTurnInAvailable || item.SealReward < config.ExpertDeliveryMinimumSeals) continue;
            uint id = item.ItemId;
            if (config.ExcludedItemIds.Contains(id) || config.DontVendorItemIds.Contains(id) || protectedIds.Contains(id)) continue;
            // The list shows names only, so a copy kept outside the bags makes the row ambiguous.
            if (AnyOutsideBags(agent, id)) continue;
            if (carried + item.SealReward > cap) { capReached = true; continue; }
            var name = item.ItemName.ToString().Trim();
            for (var row = 0; row < list->ListLength; row++)
            {
                var label = list->GetItemLabel(row);
                if (label.Value == null || SeString.Parse(label.Value).TextValue.Trim() != name || list->GetItemDisabledState(row)) continue;
                pendingItem = id;
                pendingCopies = Copies(agent, id);
                pendingSeals = (int)item.SealReward;
                delivering = false;
                deadline = now.AddSeconds(8);
                status = $"Handing in {name}...";
                list->DispatchItemEvent(row, AtkEventType.ListItemClick);
                return;
            }
        }
        Stop(capReached ? "Stopped: more items would go over your seal cap." : "Done: no more eligible items in the list.");
    }

    private static bool InBags(InventoryType type) => type is >= InventoryType.Inventory1 and <= InventoryType.Inventory4;

    private static int Copies(AgentGrandCompanySupply* agent, uint id)
    {
        var count = 0;
        for (var i = 11; i < agent->NumItems; i++)
            if (agent->ItemArray[i].ItemId == id) count++;
        return count;
    }

    private static bool AnyOutsideBags(AgentGrandCompanySupply* agent, uint id)
    {
        for (var i = 11; i < agent->NumItems; i++)
            if (agent->ItemArray[i].ItemId == id && !InBags(agent->ItemArray[i].Inventory)) return true;
        return false;
    }
}
