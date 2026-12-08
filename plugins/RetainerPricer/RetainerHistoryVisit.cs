using System;

namespace RetainerPricer;

/// <summary>
/// Opens the active retainer's Sale History window, waits for <see cref="RetainerHistoryImport"/> to read it, and closes it
/// again. Starts and ends on the retainer menu, or on the selling list when started from there.
/// </summary>
internal sealed class RetainerHistoryVisit(NativeMarketBridge bridge, bool fromSellList, MarketSession? session)
{
    private enum Stage { CloseSellList, OpenHistory, Reading, Closing, OpenSellList, WaitSellList, Done }

    private Stage stage = fromSellList ? Stage.CloseSellList : Stage.OpenHistory;
    private DateTimeOffset deadline;
    private DateTimeOffset readAt;
    private DateTimeOffset askedAt;

    public bool Read { get; private set; }

    /// <summary>Why the visit could not finish, when the window it started on could not be reached again.</summary>
    public string? Failure { get; private set; }

    /// <returns>True once the visit is over.</returns>
    public bool Tick(DateTimeOffset now)
    {
        if (deadline == default) deadline = now.AddSeconds(10);
        var late = now > deadline;
        switch (stage)
        {
            case Stage.CloseSellList:
                if (session is not null && bridge.TryCloseRetainerSellList(session, out var closeError)) { Go(Stage.OpenHistory, now); return false; }
                return late && Fail("The selling list could not be closed to read the sale history.");

            case Stage.OpenHistory:
                if (!bridge.IsRetainerMenuVisible)
                    return late && Fail("The retainer menu did not appear for the sale history.");
                if (bridge.TrySelectRetainerMenuEntry(text => text.Contains("sale history", StringComparison.OrdinalIgnoreCase), out _, out var openError))
                { askedAt = now; Go(Stage.Reading, now); return false; }
                // No history entry: carry on without it.
                bridge.LogAutomationDiagnostic($"Sale history was not read: {openError}");
                Go(fromSellList ? Stage.OpenSellList : Stage.Done, now);
                return !fromSellList;

            case Stage.Reading:
                if (bridge.IsSaleHistoryOpen)
                {
                    // Close as soon as the history data is in; without it, give the window's text time to fill.
                    if (readAt == default) readAt = now.AddSeconds(2);
                    if (bridge.SaleHistoryReceivedAt < askedAt && now < readAt) return false;
                    Read = true;
                    bridge.CloseSaleHistory();
                    Go(Stage.Closing, now);
                    return false;
                }
                if (!late) return false;
                bridge.LogAutomationDiagnostic("Sale history window did not open.");
                Go(Stage.Closing, now);
                return false;

            case Stage.Closing:
                if (bridge.IsSaleHistoryOpen || !bridge.IsRetainerMenuVisible)
                    return late && Fail("The sale history window did not return to the retainer menu.");
                Go(fromSellList ? Stage.OpenSellList : Stage.Done, now);
                return !fromSellList;

            case Stage.OpenSellList:
                if (bridge.TrySelectRetainerMenuEntry(text => text.Contains("sell", StringComparison.OrdinalIgnoreCase) &&
                        text.Contains("retainer", StringComparison.OrdinalIgnoreCase) &&
                        text.Contains("market", StringComparison.OrdinalIgnoreCase), out _, out var sellError))
                { Go(Stage.WaitSellList, now); return false; }
                return late && Fail($"The selling list could not be reopened: {sellError}");

            case Stage.WaitSellList:
                if (bridge.IsRetainerSellListVisible && bridge.TryGetSession(out var opened, out _) && opened.RetainerId == session!.RetainerId)
                { Go(Stage.Done, now); return true; }
                return late && Fail("The selling list did not reopen after reading the sale history.");

            default:
                return true;
        }
    }

    private void Go(Stage next, DateTimeOffset now) { stage = next; deadline = now.AddSeconds(10); }

    private bool Fail(string message) { Failure = message; stage = Stage.Done; return true; }
}
