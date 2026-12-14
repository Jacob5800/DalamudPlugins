using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Info;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace RetainerPricer;

internal sealed unsafe partial class BoardProbe
{
    private string? inputSession;
    private long nextWheel, nextNativeWheel;
    private bool sampleNextFrame;
    private long nextHoverSample;
    private string? lastHover;

    private void OnResultInput(AddonEvent stage, AddonArgs args)
    {
        if (!keepOpen || inputSession == null || args is not AddonReceiveEventArgs input) return;
        var kind = (AtkEventType)input.AtkEventType;
        if (kind is not (AtkEventType.MouseDown or AtkEventType.MouseUp or AtkEventType.MouseWheel or
            AtkEventType.ButtonClick or AtkEventType.ListItemClick or AtkEventType.ListItemSelect or
            AtkEventType.FocusStart or AtkEventType.FocusStop)) return;
        if (kind == AtkEventType.MouseWheel && !BoardInputGate.AllowWheel(ref nextNativeWheel, Environment.TickCount64)) return;
        diagnostic?.Information("[BoardInput] {Source} addon event={Kind} param={Param}", inputSession, kind, input.EventParam);
        sampleNextFrame = true;
    }

    public void ObserveMouse()
    {
        if (!keepOpen || inputSession == null || diagnostic == null || !client.IsLoggedIn || gui.GameUiHidden) return;
        if (sampleNextFrame)
        {
            sampleNextFrame = false;
            LogControls("follow-up");
        }
        var wheel = ImGui.GetIO().MouseWheel;
        var left = ImGui.IsMouseClicked(ImGuiMouseButton.Left);
        var right = ImGui.IsMouseClicked(ImGuiMouseButton.Right);
        var hoverOnly = !left && !right && wheel == 0;
        var now = Environment.TickCount64;
        if (hoverOnly && now < nextHoverSample) return;
        nextHoverSample = now + 250;
        var unit = (AtkUnitBase*)gui.GetAddonByName("ItemSearchResult").Address;
        if (unit == null || !unit->IsReady || !unit->IsVisible || unit->RootNode == null) return;
        var root = unit->RootNode;
        var mouse = ImGui.GetMousePos() - ImGui.GetMainViewport().Pos;
        if (!BoardInputGate.Inside(mouse.X - root->ScreenX, mouse.Y - root->ScreenY,
            root->Width * unit->Scale, root->Height * unit->Scale)) { lastHover = null; return; }
        var stage = AtkStage.Instance();
        if (stage != null)
        {
            var collision = stage->AtkCollisionManager;
            var hit = collision == null ? null : collision->IntersectingAddon;
            var node = collision == null ? null : collision->IntersectingCollisionNode;
            var target = hit == null ? "none" : hit == unit ? "results" :
                hit == (AtkUnitBase*)gui.GetAddonByName("SelectYesno").Address ? "confirmation" :
                hit == (AtkUnitBase*)gui.GetAddonByName("ItemSearch").Address ? "search" : "other";
            var area = node == null ? "none" : node == unit->WindowHeaderCollisionNode ? "header" :
                node == unit->WindowCollisionNode ? "window" : "control";
            var state = $"hit={target} area={area} ignore={unit->ShouldIgnoreInputs()} collisions={unit->CollisionNodeListCount} imguiCapture={ImGui.GetIO().WantCaptureMouse}";
            if (!hoverOnly || state != lastHover)
                diagnostic.Information("[BoardInput] {Source} pointer {State} relative={X},{Y}", inputSession, state,
                    (int)(mouse.X - root->ScreenX), (int)(mouse.Y - root->ScreenY));
            lastHover = state;
        }
        if (hoverOnly) return;
        if (!left && !right && !BoardInputGate.AllowWheel(ref nextWheel, Environment.TickCount64)) return;
        LogControls(left ? "mouse-left" : right ? "mouse-right" : wheel > 0 ? "wheel-up" : "wheel-down");
        sampleNextFrame = true;
    }

    private static string Flags(AtkResNode* node) => node == null ? "missing" : $"{node->NodeId}:{node->NodeFlags}";

    private void LogControls(string reason)
    {
        if (!keepOpen || inputSession == null || diagnostic == null || !client.IsLoggedIn) return;
        var unit = (AtkUnitBase*)gui.GetAddonByName("ItemSearchResult").Address;
        var stage = AtkStage.Instance();
        if (stage == null || unit == null || !unit->IsReady || !unit->IsVisible) return;
        var manager = stage->RaptureAtkUnitManager;
        var focus = manager == null ? null : manager->AtkUnitManager.FocusedAddon;
        var dialog = (AtkUnitBase*)gui.GetAddonByName("SelectYesno").Address;
        var window = unit->WindowNode == null ? null : (AtkComponentWindow*)unit->WindowNode->Component;
        var close = window == null || window->NodeIds[2] <= 0 ? null : window->GetNodeById((uint)window->NodeIds[2]);
        var details = new System.Text.StringBuilder();
        details.Append($" ignore={unit->ShouldIgnoreInputs()} collisions={unit->CollisionNodeListCount}");
        var list = ((AddonItemSearchResult*)unit)->Results;
        var proxy = InfoProxyItemSearch.Instance();
        if (proxy != null) details.Append($" item={proxy->SearchItemId} listings={proxy->ListingCount}");
        if (list != null)
        {
            details.Append($" list={Flags((AtkResNode*)list->OwnerNode)} rows={list->ListLength} visibleRows={list->VisibleRowCount}");
            details.Append($" interact={list->IsItemInteractionEnabled} click={list->IsItemClickEnabled} menu={list->IsInputMenuOptionEnabled} updating={list->IsUpdatePending}");
            details.Append($" scroll={list->IsScrollBarEnabled} offset={list->ScrollOffset} first={list->FirstVisibleItemIndex} max={list->ScrollMaxIndex}");
        }
        var uld = &unit->UldManager;
        for (int i = 0; uld->NodeList != null && i < uld->NodeListCount; i++)
        {
            var node = uld->NodeList[i];
            if (node == null || (ushort)node->Type < 1000) continue;
            var check = node->GetAsAtkComponentCheckBox();
            if (check != null) details.Append($" checkbox={Flags(node)} checked={check->IsChecked}");
        }
        var focused = focus == null ? "none" : focus == unit ? "results" : focus == dialog ? "confirmation" : "other";
        diagnostic.Information("[BoardInput] {Source} {Reason} focus={Focus} dialogVisible={Dialog} blockers={Count} root={Root} close={Close} controls={Controls}",
            inputSession, reason, focused, dialog != null && dialog->IsVisible, unit->NumBlockingAddons,
            Flags(unit->RootNode), Flags(close), details.ToString());
    }
}
