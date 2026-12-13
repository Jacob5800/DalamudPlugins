using Dalamud.Bindings.ImGui;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Interface.Utility;
using Dalamud.Plugin.Services;
using Dalamud.Utility;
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
internal sealed unsafe class ExpertDeliveryAuto(IGameGui gui, IDataManager data, NativeMarketBridge bridge, PluginConfig config, IPluginLog log, Action save)
{
    // About 10 frames at 60 fps, like other turn-in tools; each step still waits for the game window to be ready.
    private const int StepMs = 150;
    private string[]? hqPrompts;
    private DateTimeOffset yesnoAnsweredAt;
    private bool running;
    private string status = "";
    private DateTimeOffset next;
    private DateTimeOffset deadline;
    private uint pendingItem;
    private int pendingCopies;
    private int pendingSeals;
    private bool delivering;
    // Items the game would not take this run (a question we declined, no reward window); they are skipped, not retried.
    private readonly HashSet<uint> refused = [];
    private int delivered;
    private long seals;

    // A seal turn-in is allowed to take the total a little past the cap; the run stops once the cap is reached.
    private const int CapOvershoot = 300;
    private bool armed;

    internal GrandCompanyTravel? Travel { get; init; }
    internal Action<string>? Report { get; init; }

    /// <summary>Travels to the Personnel Officer, then hands in items as soon as the Expert Delivery list is open.</summary>
    public void TravelAndTurnIn()
    {
        if (Travel is not { } travel || running) return;
        armed = true;
        status = "";
        travel.Start();
    }

    private DateTimeOffset lastMenuStep;

    /// <summary>True while travelling, waiting for the Expert Delivery list, or handing items in.</summary>
    public bool IsActive => running || armed || Travel?.IsRunning == true;

    public string Status => running || status.Length > 0 && !armed ? status : Travel?.Status.Length > 0 ? Travel.Status : "Waiting for the Expert Delivery list...";

    /// <summary>Stops the travel, the menu steps and any hand-in in progress.</summary>
    public void StopAll(string reason = "Stopped.")
    {
        armed = false;
        Travel?.Stop(reason);
        if (running) Stop(reason);
        else { status = reason; Report?.Invoke(reason); }
    }

    // After the travel: talk to the officer and pick Supply and Provisioning Missions. The Expert Delivery tab stays the player's click.
    private void OpenMenus(Dalamud.Game.ClientState.Objects.Types.IGameObject? officer)
    {
        var now = DateTimeOffset.UtcNow;
        if (officer is null || now - lastMenuStep < TimeSpan.FromSeconds(1.5)) return;
        var list = gui.GetAddonByName<AddonGrandCompanySupplyList>("GrandCompanySupplyList");
        if (list != null && list->IsVisible)
        {
            // Same callback the game's own tab buttons send: (0, tab); Expert Delivery is tab 2, the list click below uses (1, row, 0).
            if (list->SelectedTab != 2 && ((AtkUnitBase*)list)->IsReady)
            {
                AtkValue* tab = stackalloc AtkValue[2];
                tab[0] = new AtkValue { Type = AtkValueType.Int, Int = 0 };
                tab[1] = new AtkValue { Type = AtkValueType.Int, Int = 2 };
                ((AtkUnitBase*)list)->FireCallback(2, tab, true);
                lastMenuStep = now;
            }
            return;
        }
        var menu = (AddonSelectString*)gui.GetAddonByName("SelectString").Address;
        if (menu != null && ((AtkUnitBase*)menu)->IsVisible && ((AtkUnitBase*)menu)->IsReady)
        {
            var popup = menu->PopupMenu.PopupMenu;
            if (popup.EntryNames == null || popup.EntryCount is <= 0 or > 64) return;
            var matches = new List<int>();
            for (var i = 0; i < popup.EntryCount; i++)
            {
                var text = popup.EntryNames[i].Value == null ? "" : Dalamud.Memory.MemoryHelper.ReadSeStringNullTerminated((nint)popup.EntryNames[i].Value).TextValue;
                if (text.Contains("Provisioning", StringComparison.OrdinalIgnoreCase)) matches.Add(i);
            }
            // Any other menu is left to the player.
            if (matches.Count != 1) return;
            var argument = new AtkValue { Type = AtkValueType.Int, Int = matches[0] };
            ((AtkUnitBase*)menu)->FireCallback(1, &argument, true);
            lastMenuStep = now;
            return;
        }
        if (gui.GetAddonByName("Talk").Address != nint.Zero && ((AtkUnitBase*)gui.GetAddonByName("Talk").Address)->IsVisible) return;
        if (!travel0().OfficerNearby(8f)) return;
        FFXIVClientStructs.FFXIV.Client.Game.Control.TargetSystem.Instance()->InteractWithObject(
            (FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)officer.Address);
        lastMenuStep = now;
    }

    private GrandCompanyTravel travel0() => Travel!;

    private void DrawGuide(bool busy, bool shiftHeld)
    {
        if (Travel is not { } travel) return;
        if (armed && (shiftHeld || (!travel.IsRunning && !travel.OfficerNearby()))) { armed = false; return; }
        var officer = travel.OfficerInSight;
        if (!armed && (officer is null || !travel.OfficerNearby())) return;
        if (armed && !travel.IsRunning) OpenMenus(officer);
        string step;
        if (gui.GetAddonByName<AddonGrandCompanySupplyList>("GrandCompanySupplyList") is var list && list != null && list->IsVisible)
            step = armed ? "3. Opening the Expert Delivery tab..." : "3. Select the Expert Delivery tab.";
        else if (gui.GetAddonByName("SelectString") is var menu && menu.Address != nint.Zero && ((AtkUnitBase*)menu.Address)->IsVisible)
            step = "2. Choose Supply and Provisioning Missions.";
        else if (travel.IsRunning) step = "Travelling to your Personnel Officer...";
        else step = "1. Talk to the Personnel Officer.";

        var position = ImGuiHelpers.MainViewport.Pos + ImGuiHelpers.MainViewport.Size * new System.Numerics.Vector2(.5f, .25f);
        if (officer is not null && gui.WorldToScreen(officer.Position + new System.Numerics.Vector3(0, 2.6f, 0), out var screen))
            position = screen;
        ImGui.SetNextWindowPos(position, ImGuiCond.Always, new System.Numerics.Vector2(.5f, 1f));
        if (!ImGui.Begin("GC seals guide##RetainerPricer", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.AlwaysAutoResize |
                ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoFocusOnAppearing)) { ImGui.End(); return; }
        ImGui.TextUnformatted("Grand Company seals (Retainer Pricer)");
        ImGui.TextColored(new System.Numerics.Vector4(1f, .85f, .3f, 1f), step);
        if (armed)
        {
            ImGui.TextDisabled("Hand-in starts when the Expert Delivery list opens. Hold Shift to cancel.");
            if (ImGui.SmallButton("Stop##gcGuideStop")) { StopAll("Stopped."); ImGui.End(); return; }
        }
        else
        {
            ImGui.BeginDisabled(busy);
            if (ImGui.Button("Turn in seals until the cap")) TravelAndTurnIn();
            ImGui.EndDisabled();
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Gets ready to hand in every eligible item. Open the Expert Delivery list and it starts by itself. Stops at your seal cap (up to a few hundred over).");
        }
        if (travel.Status.Length > 0 && travel.IsRunning) ImGui.TextWrapped(travel.Status);
        ImGui.End();
    }

    public void Draw(bool busy, bool shiftHeld)
    {
        var addon = gui.GetAddonByName<AddonGrandCompanySupplyList>("GrandCompanySupplyList");
        if (!running && (addon == null || !addon->IsVisible || addon->SelectedTab != 2)) DrawGuide(busy, shiftHeld);
        else if (!running && armed && addon != null && !busy) { armed = false; Start(); }
        if (addon == null || !addon->IsVisible || addon->SelectedTab != 2)
        {
            // The game hides the list while the Deliver confirmation is open; keep going until the delivery finishes.
            if (running && pendingItem != 0)
            {
                var now = DateTimeOffset.UtcNow;
                if (shiftHeld) Stop("Stopped: Shift held.");
                else if (now >= next)
                {
                    next = now.AddMilliseconds(StepMs);
                    try { if (!HandleReward(now) && now > deadline) Stop("Stopped: the Expert Delivery list did not come back."); }
                    catch (Exception ex) { log.Warning(ex, "Expert delivery failed."); Stop("Stopped after an error."); }
                }
                return;
            }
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
            var confirmHq = config.ExpertDeliveryConfirmHq;
            ImGui.BeginDisabled(running);
            if (ImGui.Checkbox("Also confirm high-quality items", ref confirmHq)) { config.ExpertDeliveryConfirmHq = confirmHq; save(); }
            ImGui.EndDisabled();
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("When the game asks whether you really want to trade a high-quality item, answer Yes and keep going. Off: the run stops and you answer it yourself. Any other question always stops the run.");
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
        refused.Clear();
        var now = "";
        var player = PlayerState.Instance();
        var inventory = InventoryManager.Instance();
        if (player != null && inventory != null && player->GrandCompany != 0)
            now = $", now at {inventory->GetCompanySeals(player->GrandCompany):N0} / {inventory->GetMaxCompanySeals(player->GrandCompany):N0}";
        status = delivered > 0 ? $"{reason} Handed in {delivered} item(s) for {seals:N0} seals{now}." : reason;
        log.Information($"Expert delivery: {status}");
        Report?.Invoke(status);
    }

    private void Tick(AddonGrandCompanySupplyList* addon)
    {
        var now = DateTimeOffset.UtcNow;
        if (now < next) return;
        next = now.AddMilliseconds(StepMs);

        if (HandleReward(now)) return;
        if (addon->NumBlockingAddons != 0) return;

        var agent = AgentGrandCompanySupply.Instance();
        var list = addon->ExpertDeliveryList;
        if (agent == null || agent->ItemArray == null || agent->NumItems is < 11 or > 1000 || list == null) return;

        if (pendingItem != 0)
        {
            if (!delivering)
            {
                if (now > deadline) { refused.Add(pendingItem); pendingItem = 0; }
                return;
            }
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
        if (carried >= cap) { Stop("Stopped: your seal cap is reached."); return; }

        var skipped = new List<string>();
        for (var i = 11; i < agent->NumItems; i++)
        {
            ref var item = ref agent->ItemArray[i];
            uint id = item.ItemId;
            if (id == 0) continue;
            // The game stores names with colour codes; compare the plain text.
            var name = Plain(item.ItemName.ExtractText());
            var reason = !InBags(item.Inventory) ? $"not in the bags ({item.Inventory})"
                : config.Active(RuleList.Exceptions).Items.Contains(id) ? "on Exceptions"
                : config.Active(RuleList.DontVendor).Items.Contains(id) ? "on Don't vendor"
                : protectedIds.Contains(id) ? "in a saved gear set"
                : refused.Contains(id) ? "the game would not take it"
                // The list shows names only, so a copy kept outside the bags makes the row ambiguous.
                : AnyOutsideBags(agent, id) ? "another copy is outside the bags"
                : null;
            if (reason is not null) { skipped.Add($"{name}: {reason}"); continue; }
            if (carried + item.SealReward > cap + CapOvershoot) { capReached = true; continue; }
            var found = false;
            for (var row = 0; row < list->ListLength; row++)
            {
                if (!RowTexts(list, row).Contains(name) || list->GetItemDisabledState(row)) continue;
                found = true;
                pendingItem = id;
                pendingCopies = Copies(agent, id);
                pendingSeals = (int)item.SealReward;
                delivering = false;
                deadline = now.AddSeconds(8);
                status = $"Handing in {name}...";
                // Select the row through the list's own callback, as the game does when the row is clicked.
                AtkValue* args = stackalloc AtkValue[3];
                args[0] = new AtkValue { Type = AtkValueType.Int, Int = 1 };
                args[1] = new AtkValue { Type = AtkValueType.Int, Int = row };
                args[2] = new AtkValue { Type = AtkValueType.Int, Int = 0 };
                ((AtkUnitBase*)addon)->FireCallback(3, args, true);
                return;
            }
            if (!found) skipped.Add($"{name}: no matching row in the list");
        }
        if (skipped.Count > 0)
        {
            var rows = Enumerable.Range(0, Math.Min(list->ListLength, 12)).Select(row => string.Join(" / ", RowTexts(list, row)));
            log.Information($"Expert delivery skipped: {string.Join("; ", skipped.Take(40))}. Rows: {string.Join(" | ", rows)}");
        }
        Stop(capReached ? "Stopped: the remaining items would go too far over your seal cap."
            : delivered == 0 && skipped.Count > 0 ? $"Nothing handed in. First item skipped: {skipped[0]}."
            : "Done: no more eligible items in the list.");
    }

    // Handles the game's own question and the Deliver confirmation. True while either is on screen.
    private bool HandleReward(DateTimeOffset now)
    {
        var question = gui.GetAddonByName<AddonSelectYesno>("SelectYesno");
        if (question != null && question->IsVisible)
        {
            if (!question->IsReady) return true;
            // Only the game's high-quality trade question is answered, and only when the option is on; anything else is the player's.
            if (config.ExpertDeliveryConfirmHq && pendingItem != 0 && IsHqPrompt(question))
            {
                if (now - yesnoAnsweredAt > TimeSpan.FromSeconds(1) && question->YesButton != null && question->YesButton->IsEnabled &&
                    NativeUiButton.Click((AtkUnitBase*)question, question->YesButton))
                {
                    yesnoAnsweredAt = now;
                    deadline = now.AddSeconds(8);
                }
                return true;
            }
            // Any other question about the item being handed in is declined and the item skipped; with no item pending it is the player's.
            if (pendingItem != 0 && question->NoButton != null && question->NoButton->IsEnabled)
            {
                if (now - yesnoAnsweredAt > TimeSpan.FromSeconds(1) && NativeUiButton.Click((AtkUnitBase*)question, question->NoButton))
                {
                    yesnoAnsweredAt = now;
                    refused.Add(pendingItem);
                    pendingItem = 0;
                    delivering = false;
                }
                return true;
            }
            Stop("Stopped: the game is asking for confirmation. Answer it yourself.");
            return true;
        }

        var reward = gui.GetAddonByName<AddonGrandCompanySupplyReward>("GrandCompanySupplyReward");
        if (reward == null || !reward->IsVisible) return false;
        if (pendingItem == 0) { Stop("Stopped: a reward window was already open."); return true; }
        if (!delivering)
        {
            // Press Deliver as soon as the window has finished opening and the button is live.
            if (!reward->IsReady || reward->DeliverButton == null || !reward->DeliverButton->IsEnabled)
            {
                if (now > deadline) Stop("Stopped: the Deliver button could not be used.");
                return true;
            }
            if (NativeUiButton.Click((AtkUnitBase*)reward, reward->DeliverButton))
            {
                delivering = true;
                deadline = now.AddSeconds(10);
            }
            else if (now > deadline) Stop("Stopped: the Deliver button could not be used.");
        }
        else if (now > deadline) Stop("Stopped: the delivery was not confirmed.");
        return true;
    }

    // Addon rows 102434 ("Do you really want to trade a high-quality item?") and 4605, the questions other turn-in tools accept.
    private bool IsHqPrompt(AddonSelectYesno* question)
    {
        if (question->PromptText == null) return false;
        hqPrompts ??= new uint[] { 102434, 4605 }
            .Select(row => data.GetExcelSheet<Lumina.Excel.Sheets.Addon>().GetRowOrDefault(row)?.Text.ExtractText() ?? "")
            .Where(text => text.Length > 0).Select(Clean).ToArray();
        var prompt = Clean(question->PromptText->NodeText.ExtractText());
        return hqPrompts.Any(text => text == prompt);
    }

    private static string Clean(string text) => new string(Plain(text).Where(c => !char.IsWhiteSpace(c)).ToArray());

    private static string Plain(string text) => new string(text.Where(c => !char.IsControl(c) && c is < '' or > '').ToArray()).Trim();

    // A row's name can be its label or one of the texts drawn in it.
    private static List<string> RowTexts(AtkComponentList* list, int row)
    {
        var texts = new List<string>();
        var label = list->GetItemLabel(row);
        if (label.Value != null) texts.Add(Plain(SeString.Parse(label.Value).TextValue));
        var renderer = list->GetItemRenderer(row);
        if (renderer == null) return texts;
        var nodes = &renderer->UldManager;
        for (var i = 0; i < nodes->NodeListCount; i++)
        {
            var node = nodes->NodeList[i];
            if (node != null && node->Type == NodeType.Text) texts.Add(Plain(((AtkTextNode*)node)->NodeText.ExtractText()));
        }
        return texts;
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
