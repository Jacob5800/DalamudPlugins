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
    private readonly Func<bool> enabled, otherBusy;
    private readonly DalamudLinkPayload link;

    internal HouseAddressLinks(IDalamudPluginInterface pi, IChatGui chat, ICondition condition, IReadOnlyDictionary<string, string> worlds,
        Func<string> currentWorld, Func<bool> enabled, Func<bool> otherBusy)
    {
        (this.pi, this.chat, this.condition, this.worlds, this.currentWorld, this.enabled, this.otherBusy) =
            (pi, chat, condition, worlds, currentWorld, enabled, otherBusy);
        link = chat.AddChatLinkHandler(LinkId, Clicked);
    }

    internal void Add(IHandleableChatMessage message)
    {
        if (!enabled() || message.IsHandled || !FromPlayer(message.LogKind)) return;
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
