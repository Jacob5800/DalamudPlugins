namespace RetainerPricer;

// Retry only the observed transient market rejection, before any price is submitted.
internal sealed class MarketComparisonRetry
{
    public const int MaxAttempts = 3;

    private DateTimeOffset retryAt;
    private DateTimeOffset closeRetryAt;
    private bool closeRetried;
    private (bool Visible, bool Busy)? lastState;
    public bool StateChanged(bool visible, bool busy)
    {
        if (lastState == (visible, busy)) return false;
        lastState = (visible, busy);
        return true;
    }

    public bool TakeCloseRetry(DateTimeOffset now, bool visible, bool busy)
    {
        if (Attempts == 0 || !visible || busy || closeRetried || now < closeRetryAt) return false;
        closeRetried = true;
        return true;
    }
    public int Attempts { get; private set; }
    public int DelayMilliseconds { get; private set; }
    public bool IsReady(DateTimeOffset now) => now >= retryAt;
    public bool TrySchedule(int error, DateTimeOffset now)
    {
        if (error != 0x70000003 || Attempts >= MaxAttempts) return false;
        Attempts++;
        closeRetryAt = now.AddSeconds(1);
        closeRetried = false;
        lastState = null;
        DelayMilliseconds = 500 << (Attempts - 1);
        retryAt = now.AddMilliseconds(DelayMilliseconds);
        return true;
    }
    public void Reset()
    {
        Attempts = 0;
        DelayMilliseconds = 0;
        retryAt = default;
    }
}
