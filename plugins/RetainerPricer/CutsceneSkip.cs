using Dalamud;
using Dalamud.Plugin.Services;

namespace RetainerPricer;

/// <summary>
/// Makes the unskippable Main Scenario roulette cutscenes skippable by removing two conditional jumps in the game's code.
/// Method from SkipCutscene by a08381 (MIT, see third-party/SkipCutscene-LICENSE.txt).
/// </summary>
internal sealed class CutsceneSkip(ISigScanner scanner, IPluginLog log, Func<bool> wanted, Func<bool> otherPluginLoaded)
{
    // Covers both jumps, so a game update that changes this code makes it unavailable instead of writing in the wrong place.
    private const string Signature = "75 39 48 8B 0D ?? ?? ?? ?? BA ?? 00 00 00 48 83 C1 10 E8 ?? ?? ?? ?? " +
        "83 78 ?? ?? 74 ?? 83 78 ?? ?? 74 18 8B D7 48 8D 0D";
    private const int SecondJump = 0x21;

    private nint address;
    private bool searched, applied, failed;
    private DateTimeOffset next;

    /// <summary>Shown under the setting; empty while it is off.</summary>
    internal string Status { get; private set; } = "";

    internal void Update(DateTimeOffset now)
    {
        if (now < next) return;
        next = now.AddSeconds(1);
        if (!wanted()) { Restore(); failed = false; Status = ""; return; }
        if (failed) return;
        // Before the search: that plugin's own change would hide the code from it.
        if (!applied && otherPluginLoaded())
        {
            Status = "The SkipCutscene plugin is loaded, so this one does nothing. Disable that plugin to use this setting.";
            return;
        }
        if (!searched)
        {
            searched = true;
            if (!scanner.TryScanText(Signature, out address)) address = 0;
        }
        if (address == 0) { Status = "Not available on this game version. Nothing was changed."; return; }
        var state = Read(out var first, out var second) ? CutsceneSkipState.From(first, second) : CutsceneSkipState.Kind.Unknown;
        if (state == CutsceneSkipState.Kind.Skipping)
        {
            Status = applied ? "On." : "Already done by another plugin.";
            return;
        }
        applied = false;
        if (state == CutsceneSkipState.Kind.Original && Write(CutsceneSkipState.Removed, CutsceneSkipState.Removed))
        {
            applied = true;
            Status = "On.";
            return;
        }
        failed = true;
        Status = "Could not be turned on. Nothing was changed.";
    }

    /// <summary>Puts the game's own code back, only when this plugin changed it.</summary>
    internal void Restore()
    {
        if (!applied) return;
        applied = false;
        if (Read(out var first, out var second) && CutsceneSkipState.From(first, second) == CutsceneSkipState.Kind.Skipping)
            Write(CutsceneSkipState.FirstOriginal, CutsceneSkipState.SecondOriginal);
    }

    private bool Read(out ushort first, out ushort second)
    {
        second = 0;
        return SafeMemory.Read(address, out first) && SafeMemory.Read(address + SecondJump, out second);
    }

    private bool Write(ushort first, ushort second)
    {
        if (!Read(out var oldFirst, out _)) return false;
        if (!SafeMemory.Write(address, first)) return false;
        if (SafeMemory.Write(address + SecondJump, second)) return true;
        // Never leave only one of the two changed.
        SafeMemory.Write(address, oldFirst);
        log.Warning("The cutscene skip could not be changed; the first change was undone.");
        return false;
    }
}
