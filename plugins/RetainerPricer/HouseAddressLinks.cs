using Dalamud.Bindings.ImGui;
using Dalamud.Game.Chat;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.Text;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace RetainerPricer;

/// <summary>Adds a link to chat messages with a house address. Only a click travels, through Lifestream.</summary>
internal sealed class HouseAddressLinks : IDisposable
{
    private const uint LinkId = 1;
    private readonly IDalamudPluginInterface pi;
    private readonly IChatGui chat;
    private readonly ICondition condition;
    private readonly IReadOnlyDictionary<string, string> worlds;
    private readonly Func<string> currentWorld;
    private readonly PluginConfig config;
    private readonly Action save;
    private readonly Action<Action> dispatch;
    private readonly Func<bool> otherBusy;
    private string? asking;
    private readonly DalamudLinkPayload link;

    internal HouseAddressLinks(IDalamudPluginInterface pi, IChatGui chat, ICondition condition, IReadOnlyDictionary<string, string> worlds,
        Func<string> currentWorld, PluginConfig config, Action save, Action<Action> dispatch, Func<bool> otherBusy)
    {
        (this.pi, this.chat, this.condition, this.worlds, this.currentWorld, this.config, this.save, this.dispatch, this.otherBusy) =
            (pi, chat, condition, worlds, currentWorld, config, save, dispatch, otherBusy);
        link = chat.AddChatLinkHandler(LinkId, Clicked);
    }

    internal void Add(IHandleableChatMessage message)
    {
        if (!config.LinkHouseAddresses || message.IsHandled || !FromPlayer(message.LogKind)) return;
        var text = message.Message.TextValue;
        // Plugins print to echo as "[Name] ..."; only the player's own /echo counts.
        if (message.LogKind == XivChatType.Echo && text.StartsWith('[')) return;
        if (HouseAddress.Find(text, worlds, currentWorld()) is not { } address) return;
        message.Message = new SeString(new List<Payload>([.. message.Message.Payloads, new TextPayload(" "), new UIForegroundPayload(45), link,
            new TextPayload(HouseAddress.Link(address)), RawPayload.LinkTerminator, new UIForegroundPayload(0)]));
    }

    private static bool FromPlayer(XivChatType kind) => kind is XivChatType.Echo or XivChatType.Say or XivChatType.Shout or XivChatType.Yell or
        XivChatType.TellIncoming or XivChatType.TellOutgoing or XivChatType.Party or XivChatType.CrossParty or XivChatType.Alliance or
        XivChatType.FreeCompany or XivChatType.NoviceNetwork or XivChatType.CustomEmote or XivChatType.CrossLinkShell1 or
        (>= XivChatType.Ls1 and <= XivChatType.Ls8) or (>= XivChatType.CrossLinkShell2 and <= XivChatType.CrossLinkShell8);

    private void Clicked(uint id, SeString clicked)
    {
        if (HouseAddress.FromLink(clicked.TextValue, worlds) is not { } address) { Say("That address could not be read."); return; }
        if (config.ConfirmHouseTravel) asking = address; else Travel(address);
    }

    /// <summary>Asks before travelling, when that is on.</summary>
    internal void Draw()
    {
        if (asking is not { } address) return;
        var open = true;
        ImGui.SetNextWindowPos(ImGui.GetMousePos(), ImGuiCond.Appearing, new System.Numerics.Vector2(0, 1)); // Above the mouse: chat is usually at the bottom.
        if (ImGui.Begin("Travel?##RetainerPricerHouse", ref open, ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoSavedSettings))
        {
            ImGui.TextUnformatted($"Travel to {address} with Lifestream?");
            if (ImGui.Button("Travel")) { open = false; dispatch(() => Travel(address)); }
            ImGui.SameLine();
            if (ImGui.Button("Cancel")) open = false;
            var ask = config.ConfirmHouseTravel;
            if (ImGui.Checkbox("Ask every time (Kira protection)", ref ask)) { config.ConfirmHouseTravel = ask; save(); }
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Off: a click on a link travels right away. Change it later in Settings, under House links and cutscenes.");
        }
        ImGui.End();
        if (!open) asking = null;
    }

    private void Travel(string address)
    {
        if (otherBusy()) { Say("Finish other Retainer Pricer operations first."); return; }
        if (condition[ConditionFlag.InCombat] || condition[ConditionFlag.BoundByDuty]) { Say("Leave combat and duties first."); return; }
        try
        {
            if (pi.GetIpcSubscriber<bool>("Lifestream.IsBusy").InvokeFunc()) { Say("Lifestream is busy. Wait for it to finish first."); return; }
            pi.GetIpcSubscriber<string, object>("Lifestream.ExecuteCommand").InvokeAction(address);
        }
        catch (Dalamud.Plugin.Ipc.Exceptions.IpcNotReadyError) { Say("Install and enable Lifestream to travel to addresses."); }
    }

    private void Say(string text) => chat.Print(text, "Retainer Pricer");

    public void Dispose() => chat.RemoveChatLinkHandler(LinkId);
}
