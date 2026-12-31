using System.Text.Json;
using System.Text.Json.Nodes;

namespace RetainerPricer;
internal static class SettingsBackup
{
    private static readonly HashSet<string> Omitted = [nameof(PluginConfig.DutyGearSeen), nameof(PluginConfig.ListCharacters), nameof(PluginConfig.ListEditors), nameof(PluginConfig.CharacterLists), nameof(PluginConfig.StrifeStock), nameof(PluginConfig.UniversalisRetainerListings), nameof(PluginConfig.UniversalisPendingItemIds), nameof(PluginConfig.UniversalisLastBoardSearchAt), nameof(PluginConfig.Version), nameof(PluginConfig.SettingsProfiles), nameof(PluginConfig.ActiveSettingsProfile), nameof(PluginConfig.SalvageWhitelistSeeded), nameof(PluginConfig.VoyageExceptionsSeeded), nameof(PluginConfig.MultiCharacterEnabled), nameof(PluginConfig.MultiCharacterTeleport), nameof(PluginConfig.MultiCharacterEndOn), nameof(PluginConfig.MultiCharacterEndOnId), nameof(PluginConfig.MultiCharacterCity), nameof(PluginConfig.MultiCharacters), nameof(PluginConfig.SetupWizardDone), nameof(PluginConfig.SetupWizardOffered), nameof(PluginConfig.SalesDuplicatesCleaned), nameof(PluginConfig.SalesStorage), nameof(PluginConfig.SalesConfirmationSince), nameof(PluginConfig.SalesRange), nameof(PluginConfig.LastOpenTab)];
    internal static JsonObject Export(PluginConfig config)
    {
        var settings = new JsonObject();
        foreach (var property in typeof(PluginConfig).GetProperties().Where(p => p.CanRead && !Omitted.Contains(p.Name)))
            settings[property.Name] = JsonSerializer.SerializeToNode(property.GetValue(config), property.PropertyType);
        return new JsonObject { ["Plugin"] = "RetainerPricer", ["BackupVersion"] = 1, ["Settings"] = settings };
    }
    internal static JsonObject Read(string path)
    {
        var file = new FileInfo(path.Trim().Trim('"'));
        if (!file.Exists || file.Length > 5 * 1024 * 1024) throw new InvalidOperationException("Choose a backup JSON smaller than 5 MB.");
        var root = JsonNode.Parse(File.ReadAllText(file.FullName))?.AsObject() ?? throw new InvalidOperationException("Invalid JSON.");
        if (root["Plugin"]?.GetValue<string>() != "RetainerPricer" || root["BackupVersion"]?.GetValue<int>() != 1)
            throw new InvalidOperationException("Not a supported Retainer Pricer backup.");
        var settings = root["Settings"]?.AsObject() ?? throw new InvalidOperationException("Missing settings.");
        foreach (var key in Omitted) settings.Remove(key);
        // Validate before displaying a preview; normalization is applied when importing.
        _ = settings.Deserialize<PluginConfig>() ?? throw new InvalidOperationException("Invalid settings.");
        return settings;
    }
    internal static void Apply(PluginConfig target, JsonObject settings, bool mergeLists)
    {
        target.ResetListViews();
        var current = JsonSerializer.SerializeToNode(target)!.AsObject();
        foreach (var pair in settings)
        {
            if (Omitted.Contains(pair.Key) || !current.ContainsKey(pair.Key)) continue;
            if (mergeLists && pair.Value is JsonArray imported && current[pair.Key] is JsonArray existing)
            {
                var known = existing.Select(value => value?.ToJsonString()).ToHashSet();
                foreach (var value in imported) if (known.Add(value?.ToJsonString())) existing.Add(value?.DeepClone());
            }
            else if (mergeLists && pair.Value is JsonObject additions && current[pair.Key] is JsonObject dictionary)
            {
                foreach (var entry in additions) if (!dictionary.ContainsKey(entry.Key)) dictionary[entry.Key] = entry.Value?.DeepClone();
            }
            else current[pair.Key] = pair.Value?.DeepClone();
        }
        var normalized = current.Deserialize<PluginConfig>()!;
        normalized.Normalize();
        foreach (var property in typeof(PluginConfig).GetProperties().Where(property => property.CanWrite && !Omitted.Contains(property.Name)))
            property.SetValue(target, property.GetValue(normalized));
    }
}