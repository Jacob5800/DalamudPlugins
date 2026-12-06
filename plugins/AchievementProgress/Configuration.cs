using Dalamud.Configuration;

namespace AchievementProgress;

public sealed class Configuration : IPluginConfiguration
{
    public bool ShowServerBar { get; set; }
    public int Version { get; set; } = 1;

    /// <summary>Only incomplete achievements at or above this percent are listed.</summary>
    public float MinPercent { get; set; } = 80;
    public bool IncludeNearCompletionWithoutCounts { get; set; } = true;
    /// <summary>0 = no limit.</summary>
    public int MaxRows { get; set; }

    /// <summary>Pause between progress requests to the server.</summary>
    public int RequestDelayMs { get; set; } = 1500;
    /// <summary>A full scan skips achievements whose saved progress is younger than this.</summary>
    public int RescanAfterHours { get; set; } = 24;
    /// <summary>Scan once per session when the window is first opened.</summary>
    public bool ScanOnFirstOpen { get; set; } = true;

    /// <summary>Categories switched off; anything not listed (including new categories) is on.</summary>
    public HashSet<uint> ExcludedCategories { get; set; } = [];

    /// <summary>Saved progress per character (content id), then per achievement id.</summary>
    public Dictionary<ulong, Dictionary<uint, ProgressRecord>> Progress { get; set; } = new();

    public void Normalize()
    {
        MinPercent = Math.Clamp(MinPercent, 0, 99.9f);
        MaxRows = Math.Max(0, MaxRows);
        RequestDelayMs = Math.Clamp(RequestDelayMs, 750, 10000);
        RescanAfterHours = Math.Clamp(RescanAfterHours, 0, 24 * 30);
        ExcludedCategories ??= [];
        Progress ??= new();
    }
}
