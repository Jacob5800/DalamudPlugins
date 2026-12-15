using System.IO;
using System.Text.Json;

namespace RetainerPricer;

internal sealed record LootDrop(uint Item, string Name, uint Icon, uint Count, uint Price, bool Hq);
internal sealed record LootVoyage(ulong Company, string Label, int Slot, uint Registered, string Vessel,
    uint ReturnTime, string Route, DateTimeOffset Collected, List<LootDrop> Drops);

internal sealed class LootArchive
{
    public Dictionary<ulong, string> Companies { get; set; } = [];
    public List<LootVoyage> Voyages { get; set; } = [];
    public Dictionary<string, HashSet<uint>> Collections { get; set; } = [];
}

internal sealed class SubmarineLoot
{
    private readonly string path;
    private readonly Action<string> warn;
    private bool readOnly;
    internal LootArchive Archive { get; private set; } = new();
    internal string? Error { get; private set; }
    internal LootVoyage? Pending { get; private set; }

    internal SubmarineLoot(string file, Action<string> warning)
    {
        path = file;
        warn = warning;
        try
        {
            if (!File.Exists(path)) return;
            var saved = JsonSerializer.Deserialize<LootArchive>(File.ReadAllText(path));
            if (saved?.Voyages == null || saved.Collections == null ||
                saved.Voyages.Any(v => v?.Drops == null || v.Drops.Any(d => d == null)) ||
                saved.Collections.Values.Any(v => v == null)) throw new InvalidDataException("Invalid loot history.");
            saved.Companies ??= [];
            Archive = saved;
        }
        catch (Exception e)
        {
            readOnly = true;
            Error = "Loot history could not be loaded. Original file preserved.";
            warn(Error + " " + e.Message);
        }
    }

    internal void Save()
    {
        if (readOnly) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(Archive));
            File.Move(path + ".tmp", path, true);
            Error = null;
        }
        catch (Exception e)
        {
            Error = "Loot history could not be saved. Changes are in memory only.";
            warn(Error + " " + e.Message);
        }
    }

    internal void RememberCompany(ulong id, string label)
    {
        if (readOnly || id == 0 || string.IsNullOrWhiteSpace(label) ||
            Archive.Companies.GetValueOrDefault(id) == label) return;
        Archive.Companies[id] = label;
        Save();
    }

    internal Dictionary<ulong, string> Companies()
    {
        var result = new Dictionary<ulong, string>(Archive.Companies);
        foreach (var voyage in Archive.Voyages.AsEnumerable().Reverse())
            result.TryAdd(voyage.Company, voyage.Label);
        return result;
    }

    internal void Cancel() => Pending = null;
    internal void Observe(LootVoyage report)
    {
        if (!readOnly && report.Company != 0 && report.ReturnTime > 0 &&
            report.ReturnTime <= report.Collected.ToUnixTimeSeconds()) Pending = report;
    }

    internal void CheckReturn(ulong company, uint registered, uint current, DateTimeOffset now)
    {
        if (Pending is not { } v) return;
        if (company != v.Company || registered != v.Registered) { Cancel(); return; }
        if (current == v.ReturnTime) return;
        Cancel();
        if (current != 0 && current <= now.ToUnixTimeSeconds()) return;
        if (Archive.Voyages.Any(x => x.Company == v.Company && x.Slot == v.Slot &&
            x.Registered == v.Registered && x.ReturnTime == v.ReturnTime)) return;
        Archive.Voyages.Add(v with { Collected = now });
        Save();
    }

    internal IEnumerable<LootVoyage> Filter(ulong company, DateTimeOffset since) =>
        Archive.Voyages.Where(v => (company == 0 || company == v.Company) && v.Collected >= since);

    internal static long Value(IEnumerable<LootDrop> drops) => drops.Sum(d => (long)d.Count * d.Price);
}
