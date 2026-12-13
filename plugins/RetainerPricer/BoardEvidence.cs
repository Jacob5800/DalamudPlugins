namespace RetainerPricer;

internal static class BoardEvidence
{
    internal static bool Matches(uint previous, uint selected, uint received, long ageMs) =>
        ageMs >= 0 && ageMs < 60000 && selected != 0 && selected != previous && received == selected;
}
