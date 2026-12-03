## 0.5.4.47

- The status box keeps the result of Retainer sales, ventures, desynthesis or automation after they finish, instead of the older red pricing message (such as the 20-slots stop) coming back.
- 0.5.4.47: MainWindow holds the last non-pricing operation's status (heldOperation/heldStatus) until PricingController.Status changes, so a finished Retainer sales run no longer reverts to the stale pricing status.

## 0.5.4.46

- The listing run no longer stops early with "all 20 listing slots filled" when the retainer's inventory shows free slots. It re-checks a few times first, and the log records the slot count it saw.
- 0.5.4.46: the full-slot stop in the batch listing now cross-checks the sale list against the RetainerMarket inventory container (CountOccupiedMarketSlots), retries up to 5 ticks, and logs a Full-slot check diagnostic (sale list count, inventory count, slots). Cause unconfirmed: a run reported 20 slots while the game showed 18/20.

## 0.5.4.45

- Review pending prices: under the history median there is now an expandable list of the sales it was taken from (date, time and price), so you can see why a price is held.
