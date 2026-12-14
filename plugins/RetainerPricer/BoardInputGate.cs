namespace RetainerPricer;

internal static class BoardInputGate
{
    public static bool Inside(float x, float y, float width, float height) =>
        x >= 0 && y >= 0 && x < width && y < height;

    public static bool AllowWheel(ref long next, long now)
    {
        if (now < next) return false;
        next = now + 250;
        return true;
    }
}
