namespace RetainerPricer;

internal static class BoardEvidence
{
    internal enum CloseStep { Abort, Results, Search, Done }

    internal static CloseStep NextClose(bool blocked, bool results, bool search) =>
        blocked ? CloseStep.Abort : results ? CloseStep.Results : search ? CloseStep.Search : CloseStep.Done;

    internal static bool Matches(uint previous, uint selected, uint received, long ageMs) =>
        ageMs >= 0 && ageMs < 60000 && selected != 0 && selected != previous && received == selected;
}
