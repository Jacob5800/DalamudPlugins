using FFXIVClientStructs.FFXIV.Client.Game;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace RetainerPricer;

internal sealed unsafe class ExpertDeliveryTab(IGameGui gui, NativeMarketBridge bridge, PluginConfig config)
{
    private string status = "";

    internal GrandCompanyTravel? Travel { get; init; }
    internal Func<string, bool>? PluginLoaded { get; init; }
    internal Action? TurnInSeals { get; init; }
    internal Action? StopTurnIn { get; init; }
    internal Func<bool>? IsTurnInActive { get; init; }

    // Same wording and colours as the requirement lines on the other tabs.
    private void DrawRequirement(string name)
    {
        var loaded = PluginLoaded?.Invoke(name) == true;
        ImGui.TextColored(loaded ? new System.Numerics.Vector4(.3f, .85f, .4f, 1) : new System.Numerics.Vector4(1, .3f, .3f, 1),
            $"Requires {name} - {(loaded ? "enabled" : "missing or disabled")}");
    }

    // Which Grand Company this character belongs to, the seals it holds, and where its officer stands.
    private void DrawCompany(bool busy)
    {
        var player = FFXIVClientStructs.FFXIV.Client.Game.UI.PlayerState.Instance();
        var inventory = InventoryManager.Instance();
        if (player == null || inventory == null) return;
        var company = player->GrandCompany;
        var name = company switch { 1 => "Maelstrom", 2 => "Order of the Twin Adder", 3 => "Immortal Flames", _ => null };
        if (name is null) { ImGui.TextUnformatted("Grand Company: none joined"); return; }
        ImGui.TextUnformatted($"Grand Company: {name} · {inventory->GetCompanySeals(company):N0} / {inventory->GetMaxCompanySeals(company):N0} seals");
        // Territory, map and map coordinates of each company's Personnel Officer, from the game's Level data.
        var (territory, map, x, y) = company switch
        {
            1 => (128u, 11u, 13.2f, 12.7f),
            2 => (132u, 2u, 9.9f, 11.1f),
            _ => (130u, 13u, 8.4f, 9.1f),
        };
        if (ImGui.SmallButton("Flag Personnel Officer on map"))
            gui.OpenMapWithMapLink(new MapLinkPayload(territory, map, x, y));
        if (Travel is { } travel)
        {
            ImGui.SameLine();
            if (travel.IsRunning)
            {
                if (ImGui.SmallButton("Stop travel")) travel.Stop("Travel stopped.");
            }
            else
            {
                ImGui.BeginDisabled(busy);
                if (ImGui.SmallButton("Travel there")) travel.Start();
                ImGui.EndDisabled();
                if (ImGui.IsItemHovered()) ImGui.SetTooltip("Needs Lifestream and vnavmesh. Costs the normal teleport fee.");
            }
            if (StopTurnIn is { } stopTurnIn && IsTurnInActive?.Invoke() == true)
            {
                ImGui.SameLine();
                if (ImGui.SmallButton("Stop##gcStop")) stopTurnIn();
            }
            else if (TurnInSeals is { } turnIn && !travel.IsRunning)
            {
                ImGui.SameLine();
                ImGui.BeginDisabled(busy);
                if (ImGui.SmallButton("Travel and turn in seals")) turnIn();
                ImGui.EndDisabled();
                if (ImGui.IsItemHovered()) ImGui.SetTooltip("Travels to the officer and guides you to the Expert Delivery list. Once it is open, hands in eligible items until your seal cap is reached (up to a few hundred over).");
            }
            DrawRequirement("Lifestream");
            ImGui.SameLine();
            DrawRequirement("vnavmesh");
            if (travel.Status.Length > 0) ImGui.TextWrapped(travel.Status);
        }
        ImGui.Separator();
    }

    public void Draw(bool busy)
    {
        DrawCompany(busy);
        var addon = gui.GetAddonByName<AddonGrandCompanySupplyList>("GrandCompanySupplyList");
        if (addon == null || !addon->IsVisible || addon->SelectedTab != 2)
        {
            status = "";
            ImGui.TextWrapped("Speak to your Grand Company personnel officer, open Supply and Provisioning Missions, and select Expert Delivery.");
            return;
        }
        if (addon->SealCountTextNode != null)
            ImGui.TextUnformatted($"Company seals: {addon->SealCountTextNode->NodeText.ToString()}");
        ImGui.TextWrapped("Inventory items only. Gear sets, Exceptions and Don’t vendor items are protected. Confirm each delivery in the game’s reward window.");
        var reward = gui.GetAddonByName<AddonGrandCompanySupplyReward>("GrandCompanySupplyReward");
        if (reward != null && reward->IsVisible)
        {
            ImGui.TextUnformatted("Review the reward in the game and choose Deliver or Cancel.");
            return;
        }
        var agent = AgentGrandCompanySupply.Instance();
        var list = addon->ExpertDeliveryList;
        if (agent == null || agent->ItemArray == null || agent->NumItems is < 11 or > 1000 || list == null)
            return;
        int shown = 0;
        for (int i = 11; i < agent->NumItems; ++i)
        {
            ref var item = ref agent->ItemArray[i];
            if (item.Inventory is < InventoryType.Inventory1 or > InventoryType.Inventory4)
                continue;
            uint id = item.ItemId;
            if (config.Active(RuleList.Exceptions).Items.Contains(id) || config.Active(RuleList.DontVendor).Items.Contains(id)) continue;
            string name = Dalamud.Utility.Utf8StringExtensions.ExtractText(item.ItemName).Trim();
            ImGui.PushID(i);
            ImGui.BeginDisabled(busy || addon->NumBlockingAddons != 0);
            if (ImGui.SmallButton("Review"))
            {
                if (!bridge.TryReadSavedGearsetItemIds(out var protectedIds, out string error))
                    status = error;
                else if (protectedIds.Contains(id))
                    status = "This item belongs to a saved gear set.";
                else
                    status = SelectItem(agent, list, i, name);
            }
            ImGui.EndDisabled();
            ImGui.SameLine();
            ImGui.TextUnformatted($"{name}  ·  {item.SealReward:N0} seals");
            ImGui.PopID();
            ++shown;
        }
        if (shown == 0) ImGui.TextUnformatted("No inventory items match these filters.");
        if (status.Length > 0) ImGui.TextWrapped(status);
    }

    private static string SelectItem(AgentGrandCompanySupply* agent, AtkComponentList* list, int index, string name)
    {
        // The officer can sort or filter the visible rows independently of the inventory array.
        for (int i = 11; i < agent->NumItems; ++i)
            if (i != index && agent->ItemArray[i].ItemId == agent->ItemArray[index].ItemId)
                return "Multiple copies found. Select the intended copy in the officer’s list.";
        int match = -1;
        for (int row = 0; row < list->ListLength; ++row)
        {
            var label = list->GetItemLabel(row);
            if (label.Value == null || SeString.Parse(label.Value).TextValue.Trim() != name.Trim()) continue;
            if (match >= 0) return "Multiple matching rows. Select the item in the officer’s list.";
            match = row;
        }
        if (match < 0 || list->GetItemDisabledState(match))
            return "This item could not be matched to an available row in the officer’s list.";
        list->DispatchItemEvent(match, AtkEventType.ListItemClick);
        return "Review the selected item and seal reward in the game.";
    }
}
