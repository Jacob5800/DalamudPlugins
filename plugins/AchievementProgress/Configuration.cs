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

    /// <summary>Shows the Levefarmer tab and allows it to run. Off by default.</summary>
    public bool LevefarmerEnabled { get; set; }
    /// <summary>Delivery leves the farmer works through, in order.</summary>
    public List<QueuedLeve> LeveQueue { get; set; } = [];
    /// <summary>The farmer stops accepting when this many allowances are left.</summary>
    public int KeepAllowances { get; set; }
    /// <summary>How long a dialog must be open before the farmer answers it.</summary>
    public int LeveSettleMs { get; set; } = 300;
    public bool LeveUseMount { get; set; } = true;
    /// <summary>Battle leves: 0 = BossMod, 1 = RotationSolver, 2 = Manual (you or your own setup attack), 3 = Wrath Combo.</summary>
    public int LeveCombatMode { get; set; }
    public string LeveBossModPreset { get; set; } = "VBM Default";
    /// <summary>Manual combat: still move to and target the leve's monsters.</summary>
    public bool LeveManualMoves { get; set; } = true;
    /// <summary>Leves the farmer has completed, all runs together.</summary>
    public int LeveCompletions { get; set; }
    public int LeveBrowserKind { get; set; } = (int)LeveKind.Crafting;
    public uint LeveBrowserPlace { get; set; }
    public bool LeveHideCompleted { get; set; }

    /// <summary>Shows the Hunting Log tab and allows the hunter to run. Off by default.</summary>
    public bool HuntingLogEnabled { get; set; }
    /// <summary>0 = current class/job's log, 1 = Grand Company log.</summary>
    public int HuntSource { get; set; }
    /// <summary>0 = BossMod, 1 = RotationSolver, 2 = Wrath Combo.</summary>
    public int HuntCombatMode { get; set; }
    public string HuntBossModPreset { get; set; } = "VBM Default";
    public bool HuntUseMount { get; set; } = true;

    public void Normalize()
    {
        HuntSource = Math.Clamp(HuntSource, 0, 1);
        HuntCombatMode = Math.Clamp(HuntCombatMode, 0, 2);
        HuntBossModPreset ??= "VBM Default";
        LeveQueue ??= [];
        LeveQueue.RemoveAll(q => q is null);
        KeepAllowances = Math.Clamp(KeepAllowances, 0, 100);
        LeveSettleMs = Math.Clamp(LeveSettleMs, 100, 2000);
        LeveBrowserKind = Math.Clamp(LeveBrowserKind, 0, 2);
        LeveCombatMode = Math.Clamp(LeveCombatMode, 0, 3);
        LeveBossModPreset ??= "VBM Default";
        MinPercent = Math.Clamp(MinPercent, 0, 99.9f);
        MaxRows = Math.Max(0, MaxRows);
        RequestDelayMs = Math.Clamp(RequestDelayMs, 750, 10000);
        RescanAfterHours = Math.Clamp(RescanAfterHours, 0, 24 * 30);
        ExcludedCategories ??= [];
        Progress ??= new();
    }
}
