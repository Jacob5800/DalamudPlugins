using System.IO;
using System.Text.Json;

namespace RetainerPricer;

// Where the complete sales history is. Stored in the settings file, so a load knows which copy to trust.
public enum SalesStorage
{
    Unknown = 0,  // Settings written before 0.5.5.8 (or by an older version after a rollback): sales are in the settings.
    OwnFile = 1,  // Sales are in sales-history.json and left out of the settings.
    Settings = 2, // The sales file could not be used; the settings hold the complete history.
}

// Keeps the sales history out of the settings file, which is rewritten on every small change.
// The file is only written when a sale was added, changed or removed.
internal sealed class SalesHistoryFile(string path, Action<string> warn)
{
    private RetainerSaleRecord[]? written;
    // The existing file could be neither read nor copied (for example locked), so this session must not replace it.
    private bool blocked;
    private string BackupPath => path + ".bak";

    internal void Load(PluginConfig config)
    {
        config.SalesHistory ??= [];
        if (config.SalesStorage == SalesStorage.Settings) return;
        var exists = File.Exists(path) || File.Exists(BackupPath);
        if (config.SalesStorage == SalesStorage.Unknown && !exists) return;
        var stored = Read(path);
        var recovered = false;
        if (stored is null)
        {
            // Keep an unreadable file for inspection; the next save must not overwrite it.
            blocked = File.Exists(path) && !TryCopy(path, $"{path}.unreadable-{DateTimeOffset.Now:yyyyMMdd-HHmmss}");
            stored = Read(BackupPath);
            recovered = stored is not null;
            warn(recovered ? "Sales history was restored from its backup copy."
                : "Sales history could not be loaded. Any existing file was kept.");
        }
        stored ??= [];
        if (!recovered) written = stored.ToArray();
        // Usually empty. After a rollback to an older version it holds the sales recorded there.
        var known = stored.ToHashSet();
        foreach (var sale in config.SalesHistory)
            if (sale is not null && known.Add(sale)) stored.Add(sale);
        config.SalesHistory = stored;
    }

    // Call before every settings save: decides whether the settings may leave the sales out.
    internal void Save(PluginConfig config)
    {
        var sales = config.SalesHistory ??= [];
        // Unknown keeps this session's sales in the settings and merges them with the file on the next load.
        if (blocked) { config.SalesStorage = SalesStorage.Unknown; return; }
        if (config.SalesStorage == SalesStorage.OwnFile && written is not null && File.Exists(path) && written.AsSpan().SequenceEqual(sales.ToArray())) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var snapshot = sales.ToArray();
            var temporary = path + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(snapshot));
            // Only replace the backup with a file that reads back, so one bad write cannot damage both.
            if (File.Exists(path) && Read(path) is not null) File.Replace(temporary, path, BackupPath);
            else File.Move(temporary, path, true);
            written = snapshot;
            config.SalesStorage = SalesStorage.OwnFile;
        }
        catch (Exception ex)
        {
            if (config.SalesStorage != SalesStorage.Settings)
                warn("Sales history could not be written to its own file, so it stays in the settings file for now. " + ex.Message);
            config.SalesStorage = SalesStorage.Settings;
        }
    }

    private static List<RetainerSaleRecord>? Read(string file)
    {
        try
        {
            if (!File.Exists(file)) return null;
            return JsonSerializer.Deserialize<List<RetainerSaleRecord?>>(File.ReadAllText(file))?
                .Where(sale => sale is not null).Select(sale => sale!).ToList();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    private static bool TryCopy(string from, string to)
    {
        try { File.Copy(from, to, true); return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }
}
