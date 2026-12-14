namespace RetainerPricer;

internal sealed class BoardRefresh(uint item, uint quantity, int first)
{
    internal uint Item => item;
    internal volatile bool Confirmed;
    internal long ClosedAt, RequestedAt;
    internal volatile int Expected = -1;
    internal void Header(uint id, int count, int error)
    {
        if (System.Threading.Volatile.Read(ref RequestedAt) == 0 || id != item) return;
        Expected = error == 0 && count is >= 0 and <= 100 ? count : -2;
    }

    internal bool Ready(int listings, int rows, int visible, bool scroll, int max)
    {
        var expected = Expected;
        if (expected < 0 || listings != expected || rows != expected) return false;
        return expected == 0 || (visible > 0 && (rows <= visible || (scroll && max >= rows - visible)));
    }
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
