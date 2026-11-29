namespace RetainerPricer;

/// <summary>A broken part (slot 0-3) and the repair materials it takes.</summary>
internal sealed record BrokenPart(int Slot, int Materials);

internal static class SubmarineRepairPlan
{
    public const uint RepairMaterialsItemId = 10373;
    // Submersibles and airships share one limit on voyages out at the same time.
    public const int MaxVoyages = 4;

    public static bool FleetFull(IEnumerable<DateTimeOffset?> returns, DateTimeOffset now) =>
        returns.Count(returning => returning > now) >= MaxVoyages;

    /// <summary>Only parts at 0% are repaired. Zero when the carried materials cover all of them.</summary>
    public static int Shortfall(IReadOnlyList<BrokenPart> broken, int carried) =>
        Math.Max(0, broken.Sum(part => part.Materials) - carried);
}