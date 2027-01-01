namespace RetainerPricer;

/// <summary>The two jumps the cutscene skip removes, as little-endian instruction bytes.</summary>
internal static class CutsceneSkipState
{
    internal const ushort FirstOriginal = 0x3975, SecondOriginal = 0x1874, Removed = 0x9090;
    internal enum Kind { Unknown, Original, Skipping }

    internal static Kind From(ushort first, ushort second) => (first, second) switch
    {
        (FirstOriginal, SecondOriginal) => Kind.Original,
        (Removed, Removed) => Kind.Skipping,
        _ => Kind.Unknown
    };
}
