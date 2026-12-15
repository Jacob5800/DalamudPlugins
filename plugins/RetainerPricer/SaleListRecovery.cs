namespace RetainerPricer;

// Limited to a pre-listing read. No price, sale or inventory request is repeated.
internal sealed class SaleListRecovery(DateTimeOffset started)
{
    internal enum Decision { Wait, Close, Select, Greet, Reopen, Skip, Stop }
    internal DateTimeOffset Started { get; } = started;
    internal bool Selected { get; private set; }
    internal bool Reopened { get; private set; }
    private bool closed;
    private DateTimeOffset until = started.AddSeconds(3);

    internal Decision Next(DateTimeOffset now, bool blocked, bool picker, bool menu, bool dialogue,
        bool list, bool selectedMatches, bool sessionMatches)
    {
        if (blocked || (list && (picker || menu || dialogue)) || (picker && (menu || dialogue)))
            return now >= until.AddSeconds(10) ? Decision.Stop : Decision.Wait;
        if (now < Started.AddSeconds(3)) return Decision.Wait;
        if (now >= until.AddSeconds(10)) return Decision.Stop;
        if (picker && now >= until)
        {
            if (Selected || Reopened) return Decision.Skip;
            Selected = true;
            until = now.AddSeconds(10);
            return Decision.Select;
        }
        if (Selected && !Reopened && dialogue && now < until) return Decision.Greet;
        if (menu && selectedMatches && !dialogue)
        {
            if (Reopened) return now >= until ? Decision.Skip : Decision.Wait;
            Reopened = true;
            until = now.AddSeconds(12);
            return Decision.Reopen;
        }
        if (list && sessionMatches && selectedMatches && now >= until)
        {
            if (Reopened) return Decision.Skip;
            if (!closed)
            {
                closed = true;
                until = now.AddSeconds(5);
                return Decision.Close;
            }
        }
        return Decision.Wait;
    }
}
