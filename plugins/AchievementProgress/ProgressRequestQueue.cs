namespace AchievementProgress;

/// <summary>
/// Paces progress requests: one request in flight at a time, a pause between requests,
/// and a timeout so a missing reply never blocks the queue. Pure logic, driven by the caller's clock.
/// </summary>
public sealed class ProgressRequestQueue
{
    private readonly LinkedList<uint> pending = new();
    private readonly HashSet<uint> queued = [];

    public TimeSpan Delay { get; set; } = TimeSpan.FromMilliseconds(1500);
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(6);

    public uint? InFlight { get; private set; }
    public DateTime InFlightSince { get; private set; }
    public DateTime NextAllowed { get; private set; } = DateTime.MinValue;
    public int Count => pending.Count;
    public int TimedOut { get; private set; }

    public void Enqueue(uint id, bool front = false)
    {
        if (InFlight == id || !queued.Add(id)) return;
        if (front) pending.AddFirst(id); else pending.AddLast(id);
    }

    public void Clear()
    {
        pending.Clear();
        queued.Clear();
    }

    /// <summary>Returns the id to request now, or null when nothing should be sent this tick.</summary>
    public uint? NextToSend(DateTime now)
    {
        if (InFlight is not null)
        {
            if (now - InFlightSince < Timeout) return null;
            TimedOut++;
            InFlight = null;
            NextAllowed = now + Delay;
        }

        if (now < NextAllowed || pending.First is null) return null;
        var id = pending.First.Value;
        pending.RemoveFirst();
        queued.Remove(id);
        InFlight = id;
        InFlightSince = now;
        return id;
    }

    /// <summary>Call when a reply for <paramref name="id"/> arrived; frees the slot if it was in flight.</summary>
    public bool Complete(uint id, DateTime now)
    {
        if (InFlight != id) return false;
        InFlight = null;
        NextAllowed = now + Delay;
        return true;
    }
}
