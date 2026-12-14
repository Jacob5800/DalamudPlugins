using Dalamud.Bindings.ImGui;

namespace RetainerPricer;

internal sealed partial class MainWindow
{
    private void DrawListScope(RuleList kind)
    {
        ImGui.PushID("Scope" + kind);
        var current = config.LoggedIn();
        var selection = config.ListEditors.GetValueOrDefault(kind);
        string Label(ulong id) => id switch
        {
            0 => "All characters",
            PluginConfig.FollowLogin => "Current character (follow login)",
            _ => config.ListCharacters.GetValueOrDefault(id) ?? "Saved character"
        };
        ImGui.BeginDisabled(UiBusy || automation.IsRunning || vendor.IsRunning || desynthesis.IsRunning || ventures.IsRunning);
        var caption = kind switch
        {
            RuleList.Prices => "Edit price scopes",
            RuleList.Caps => "Edit listing limits",
            _ => "Edit list"
        };
        var followsLogin = selection == PluginConfig.FollowLogin;
        if (followsLogin)
        {
            ImGui.PushStyleColor(ImGuiCol.FrameBg, new System.Numerics.Vector4(0.06f, 0.29f, 0.57f, 1f));
            ImGui.PushStyleColor(ImGuiCol.FrameBgHovered, new System.Numerics.Vector4(0.09f, 0.39f, 0.71f, 1f));
        }
        var open = ImGui.BeginCombo(caption, Label(selection));
        if (followsLogin) ImGui.PopStyleColor(2);
        if (open)
        {
            foreach (var choice in config.ListCharacters.Keys.OrderBy(Label).Prepend(PluginConfig.FollowLogin).Prepend(0UL))
            {
                if (choice == PluginConfig.FollowLogin)
                    ImGui.PushStyleColor(ImGuiCol.Text, new System.Numerics.Vector4(0.48f, 0.82f, 1f, 1f));
                var picked = ImGui.Selectable(Label(choice), selection == choice);
                if (choice == PluginConfig.FollowLogin) ImGui.PopStyleColor();
                if (picked)
                {
                    config.ListEditors[kind] = selection = choice;
                    save();
                }
            }
            ImGui.EndCombo();
        }
        var id = config.EditorId(kind);
        if (selection != 0 && id == 0)
        {
            ImGui.TextDisabled("Log in to edit this character's list.");
            ImGui.EndDisabled();
            ImGui.PopID();
            return;
        }
        if (id == 0)
            ImGui.TextWrapped("Shared list. Character overrides still apply. Select a character to edit its combined list.");
        else
        {
            ImGui.TextWrapped($"Editing {Label(id)}. Runs and inventory shortcuts use the logged-in character.");
            var independent = config.Changes(kind,id)?.Independent == true;
            if (ImGui.Checkbox("Independent list (ignore shared entries)", ref independent))
            {
                config.EnsureChanges(kind,id).Independent = independent;
                save();
            }
            if (independent) ImGui.TextWrapped("Shared entries, including protections, are ignored for this list. Uncheck to inherit again.");
            else ImGui.TextWrapped("Removing a shared entry here hides it for this character only.");
            if (ImGui.BeginCombo("Copy missing entries", "Choose source"))
            {
                foreach (var source in config.ListCharacters.Keys.OrderBy(Label).Prepend(0UL))
                    if (source != id && ImGui.Selectable(Label(source)))
                    {
                        var incoming = config.ForOwner(kind,source).Read();
                        config.EnsureChanges(kind,id).CopyMissing(config.Shared(kind).Read(), incoming);
                        save();
                    }
                ImGui.EndCombo();
            }
            if (config.Changes(kind,id) is { Independent: true } or { Entries.Count: > 0 })
            {
                if (ImGui.SmallButton("Revert to shared list")) ImGui.OpenPopup("Reset character list");
                if (ImGui.BeginPopup("Reset character list"))
                {
                    ImGui.TextUnformatted($"Discard this list's overrides for {Label(id)}?");
                    if (ImGui.Button("Discard overrides"))
                    {
                        config.CharacterLists[kind].Remove(id);
                        config.ListEditors[kind] = 0;
                        save();
                        ImGui.CloseCurrentPopup();
                    }
                    ImGui.EndPopup();
                }
            }
            if (ImGui.TreeNode("Entry sources and overrides"))
            {
                var changes = config.Changes(kind,id);
                var shared = config.Shared(kind);
                var effective = config.Edit(kind).Read();
                foreach (var key in effective.Keys.Union(changes?.Entries.Keys.AsEnumerable() ?? [], StringComparer.OrdinalIgnoreCase))
                {
                    var local = changes?.Entries.ContainsKey(key) == true;
                    var present = effective.TryGetValue(key, out var value);
                    var name = kind == RuleList.Strife || !uint.TryParse(key,out var item) ? key : ItemName(item);
                    ImGui.PushID(key);
                    ImGui.TextUnformatted($"{name} · {(!present ? "Hidden" : local ? "Character" : "Shared")}");
                    if (local)
                    {
                        ImGui.SameLine();
                        if (ImGui.SmallButton("Reset override"))
                        {
                            changes!.Entries.Remove(key);
                            save();
                            ImGui.PopID();
                            break;
                        }
                        if (present)
                        {
                            ImGui.SameLine();
                            if (ImGui.SmallButton("Move to all characters")) ImGui.OpenPopup("Share entry");
                            if (ImGui.BeginPopup("Share entry"))
                            {
                                ImGui.TextWrapped("Apply to all inheriting characters? This replaces any shared value.");
                                if (ImGui.Button("Apply to all"))
                                {
                                    shared.Set(key,value!);
                                    if (!independent) changes!.Entries.Remove(key);
                                    save();
                                    ImGui.CloseCurrentPopup();
                                }
                                ImGui.EndPopup();
                            }
                        }
                    }
                    ImGui.PopID();
                }
                ImGui.TreePop();
            }
        }
        ImGui.EndDisabled();
        ImGui.PopID();
    }
}
