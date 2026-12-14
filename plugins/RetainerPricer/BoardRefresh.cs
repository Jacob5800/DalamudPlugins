namespace RetainerPricer;

internal sealed class BoardRefresh(uint item, uint quantity, int first)
{
    internal uint Item => item;
    internal volatile bool Confirmed;
    internal long ClosedAt, RequestedAt;
    internal void Reply(uint catalog, uint count)
    {
        if (item != 0 && catalog % 1000000 == item && count == quantity && count > 0)
            Confirmed = true;
    }
    internal bool CanRequest(long now, uint selected) =>
        Confirmed && ClosedAt > 0 && now - ClosedAt is >= 100 and < 3000 &&
        RequestedAt == 0 && (selected == 0 || selected == item);
    internal short ScrollIndex(int length) => (short)Math.Clamp(first, 0, Math.Max(0, length - 1));
}
