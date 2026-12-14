using System.Text.Json;
using System.Text.Json.Nodes;

namespace RetainerPricer;

internal static class SettingsProfiles
{
    // Records, not settings: they belong to the account and must survive a profile switch. Keeping them out also
    // stops every save from writing a second copy of the sales history.
    internal static readonly string[] Records =
        [nameof(PluginConfig.SalesHistory), nameof(PluginConfig.RetainerOwners), nameof(PluginConfig.SubmarineOverviews)];

    // Removes the records from a stored profile, first merging any the account does not already have into config:
    // before 0.5.5.0 a profile could hold sales recorded while it was active that are no longer in the main history.
    private static string Strip(PluginConfig config, string json)
    {
        if (JsonNode.Parse(json) is not JsonObject settings || !Records.Any(settings.ContainsKey)) return json;
        if (settings[nameof(PluginConfig.SalesHistory)] is JsonArray sales)
        {
            config.SalesHistory ??= [];
            var known = config.SalesHistory.Select(sale => JsonSerializer.Serialize(sale)).ToHashSet();
            foreach (var sale in sales.Deserialize<List<RetainerSaleRecord?>>() ?? [])
                if (sale is not null && sale.ItemId != 0 && sale.Quantity != 0 && known.Add(JsonSerializer.Serialize(sale)))
                    config.SalesHistory.Add(sale);
        }
        if (settings[nameof(PluginConfig.RetainerOwners)] is JsonObject owners)
        {
            config.RetainerOwners ??= [];
            foreach (var (id, owner) in owners.Deserialize<Dictionary<ulong, string>>() ?? [])
                config.RetainerOwners.TryAdd(id, owner);
        }
        if (settings[nameof(PluginConfig.SubmarineOverviews)] is JsonObject overviews)
        {
            config.SubmarineOverviews ??= [];
            foreach (var (id, list) in overviews.Deserialize<Dictionary<ulong, List<SubmarineOverview>>>() ?? [])
                if (list is not null) config.SubmarineOverviews.TryAdd(id, list);
        }
        foreach (var key in Records) settings.Remove(key);
        return settings.ToJsonString();
    }

    internal static bool Initialize(PluginConfig config)
    {
        config.SettingsProfiles ??= [];
        var stripped = false;
        foreach (var profile in config.SettingsProfiles.Keys.ToList())
        {
            var json = Strip(config, config.SettingsProfiles[profile]);
            if (json.Length == config.SettingsProfiles[profile].Length) continue;
            config.SettingsProfiles[profile] = json;
            stripped = true;
        }
        if (stripped && config.ActiveSettingsProfile != null && config.SettingsProfiles.ContainsKey(config.ActiveSettingsProfile)) return true;
        if (config.SettingsProfiles.Count == 0)
        {
            config.ActiveSettingsProfile = "Default";
            Capture(config);
            return true;
        }
        if (config.ActiveSettingsProfile != null && config.SettingsProfiles.ContainsKey(config.ActiveSettingsProfile)) return false;
        // Preserve the currently loaded settings rather than applying an arbitrary saved profile.
        var name = "Recovered settings";
        for (var i = 2; config.SettingsProfiles.ContainsKey(name); i++) name = $"Recovered settings {i}";
        config.ActiveSettingsProfile = name;
        Capture(config);
        return true;
    }

    internal static void Capture(PluginConfig config)
    {
        if (string.IsNullOrEmpty(config.ActiveSettingsProfile)) return;
        var settings = SettingsBackup.Export(config)["Settings"]!.AsObject();
        foreach (var key in Records) settings.Remove(key);
        settings[nameof(config.CharacterLists)] = JsonSerializer.SerializeToNode(config.CharacterLists);
        config.SettingsProfiles[config.ActiveSettingsProfile] = settings.ToJsonString();
    }

    private static string NewName(PluginConfig config, string name)
    {
        name = name.Trim();
        if (name.Length is < 1 or > 64 || name.Any(char.IsControl))
            throw new InvalidOperationException("Use a profile name of 1–64 characters without control characters.");
        if (config.SettingsProfiles.Keys.Any(key => string.Equals(key, name, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("A profile with that name already exists.");
        return name;
    }

    internal static void Create(PluginConfig config, string name)
    {
        name = NewName(config, name);
        Capture(config);
        config.ActiveSettingsProfile = name;
        Capture(config);
    }

    internal static void Switch(PluginConfig config, string name)
    {
        if (name == config.ActiveSettingsProfile) return;
        if (!config.SettingsProfiles.TryGetValue(name, out var json)) throw new InvalidOperationException("Profile not found.");
        var settings = JsonNode.Parse(json)?.AsObject() ?? throw new InvalidOperationException("Invalid profile settings.");
        foreach (var key in Records) settings.Remove(key);
        _ = settings.Deserialize<PluginConfig>() ?? throw new InvalidOperationException("Invalid profile settings.");
        Capture(config);
        SettingsBackup.Apply(config, settings, false);
        config.CharacterLists = settings[nameof(config.CharacterLists)]?.Deserialize<Dictionary<RuleList, Dictionary<ulong, ListChanges>>>() ?? [];
        config.ActiveSettingsProfile = name;
    }

    internal static void Rename(PluginConfig config, string oldName, string newName)
    {
        newName = NewName(config, newName);
        if (!config.SettingsProfiles.TryGetValue(oldName, out var json)) throw new InvalidOperationException("Profile not found.");
        config.SettingsProfiles.Add(newName, json);
        config.SettingsProfiles.Remove(oldName);
        if (config.ActiveSettingsProfile == oldName) config.ActiveSettingsProfile = newName;
    }

    internal static void Delete(PluginConfig config, string name)
    {
        if (config.ActiveSettingsProfile == name) throw new InvalidOperationException("Switch to another profile before deleting this one.");
        if (!config.SettingsProfiles.Remove(name)) throw new InvalidOperationException("Profile not found.");
    }
}
