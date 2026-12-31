using Dalamud.Bindings.ImGui;
using System.Numerics;

namespace RetainerPricer;

/// <summary>After a duty, asks which of the newly gained gear to desynthesize. Nothing is destroyed without a click.</summary>
internal sealed class DutyGearPopup(PluginConfig config, DesynthesisController desynthesis, Action save,
    Action<Action> dispatch, Func<string?> blocked, Action<uint> showSet)
{
    private readonly DutyGear tracker = new();
    private Dictionary<uint, int> gained = [];
    private IReadOnlyList<DutyGearChoice> choices = [];
    private readonly HashSet<uint> selected = [];
    private DateTimeOffset nextUpdate;
    private string? block;
    private bool running;
    private Dictionary<uint, int> started = [];
    private string problem = "";
    private ulong owner;

    /// <summary>The duty the character is in (ContentFinderCondition), or 0.</summary>
    internal Func<uint> CurrentDuty { get; init; } = () => 0;

    private bool Enabled => config.ShowDesynthesisList && config.AskDesynthesisAfterDuty;

    private void Close() { gained = []; choices = []; selected.Clear(); running = false; problem = ""; }

    internal void Update(DateTimeOffset now, DutyGear.Place place, ulong character)
    {
        if (now < nextUpdate) return;
        nextUpdate = now.AddMilliseconds(500);
        // Drops are also remembered while the question is off, so dungeons can be found by name.
        if (!config.ShowDesynthesisList) { tracker.Reset(); Close(); return; }
        if (place == DutyGear.Place.InDuty || (place == DutyGear.Place.Outside && owner != character)) Close();
        if (tracker.Update(now, place, character, place == DutyGear.Place.InDuty ? CurrentDuty() : 0, desynthesis.ReadGear) is { } found)
        {
            if (DutyGear.Remember(config.DutyGearSeen, tracker.LastDuty, found.Keys)) save();
            Close();
            gained = found;
            owner = character;
            choices = desynthesis.DutyChoices(gained);
            foreach (var choice in choices.Where(choice => choice.Reason is null)) selected.Add(choice.Key);
        }
        if (!Enabled) { Close(); return; }
        if (gained.Count == 0 || place != DutyGear.Place.Outside) return;
        if (running)
        {
            if (desynthesis.IsRunning) return;
            running = false;
            if (desynthesis.LastRunSucceeded || desynthesis.ApprovedLeft is not { } left) { Close(); return; }
            // Stopped halfway: used copies no longer count, so an identical older copy is never offered in their place.
            foreach (var (key, count) in started) gained[key] -= count - left.GetValueOrDefault(key);
            problem = desynthesis.Status;
        }
        // Items sold, equipped, moved away or protected in the meantime disappear from the question.
        choices = desynthesis.DutyChoices(gained);
        if (choices.Count == 0) { Close(); return; }
        block = blocked();
    }

    private void Start()
    {
        // The window can be half a second old, so check everything again before anything is destroyed.
        if (!Enabled || desynthesis.IsRunning || blocked() is not null) return;
        var approved = desynthesis.DutyChoices(gained).Where(choice => selected.Contains(choice.Key))
            .ToDictionary(choice => choice.Key, choice => choice.Count);
        if (approved.Count == 0) return;
        started = approved;
        desynthesis.StartApproved(approved);
        running = desynthesis.IsRunning;
    }

    internal void Draw()
    {
        if (choices.Count == 0 || !Enabled) return;
        var open = true;
        ImGui.SetNextWindowPos(ImGui.GetMainViewport().GetCenter(), ImGuiCond.FirstUseEver, new Vector2(.5f, .5f));
        if (ImGui.Begin("Desynthesize new gear?##RetainerPricerDuty", ref open, ImGuiWindowFlags.AlwaysAutoResize |
            ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoFocusOnAppearing))
        {
            if (running)
            {
                ImGui.TextUnformatted(desynthesis.Status);
                if (ImGui.Button("Stop")) dispatch(() => desynthesis.Stop());
            }
            else
            {
                ImGui.TextUnformatted("You got this gear in your last duty. Tick what you want to desynthesize.");
                if (problem.Length > 0) ImGui.TextUnformatted(problem);
                foreach (var choice in choices)
                {
                    ImGui.PushID((int)choice.Key);
                    var tick = selected.Contains(choice.Key);
                    if (ImGui.Checkbox($"{(choice.Count > 1 ? $"{choice.Count} x " : "")}{choice.Name} (item level {choice.ItemLevel})", ref tick))
                    { if (tick) selected.Add(choice.Key); else selected.Remove(choice.Key); }
                    if (choice.Reason is not null) { ImGui.SameLine(); ImGui.TextDisabled(choice.Reason); }
                    ImGui.SameLine();
                    if (ImGui.SmallButton("Show set")) showSet(choice.Key % 1_000_000);
                    if (ImGui.IsItemHovered()) ImGui.SetTooltip("Opens the Desynthesis tab with the gear set of this item, so you can add the whole set to your list.");
                    ImGui.PopID();
                }
                var count = choices.Where(choice => selected.Contains(choice.Key)).Sum(choice => choice.Count);
                ImGui.BeginDisabled(count == 0 || block is not null);
                if (ImGui.Button($"Desynthesize {count} item(s)###dutyDesynth")) dispatch(Start);
                ImGui.EndDisabled();
                if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                    ImGui.SetTooltip(block ?? "Only the ticked items. This cannot be undone.");
                ImGui.SameLine();
                if (ImGui.Button("Keep everything")) open = false;
                ImGui.SameLine();
                if (ImGui.Button("Stop asking"))
                {
                    config.AskDesynthesisAfterDuty = false;
                    save();
                    open = false;
                }
                if (ImGui.IsItemHovered()) ImGui.SetTooltip("Turn it back on with Ask after a duty in the Desynthesis tab.");
            }
        }
        ImGui.End();
        // Closing the window during a run only hides the question; the run has its own Stop buttons.
        if (!open) Close();
    }
}

/// <param name="Reason">Why the item is not ticked beforehand, or null.</param>
internal sealed record DutyGearChoice(uint Key, string Name, int Count, uint ItemLevel, string? Reason);
