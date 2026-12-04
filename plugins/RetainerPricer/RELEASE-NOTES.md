## 0.5.4.50

- Holding Shift now also stops Update existing listings when you start it on its own (with "Shift stops automation" on).
- 0.5.4.50: Plugin.Update cancels controller.IsUpdatingListings on Shift when automation is not running. Untested in game.

## 0.5.4.49

- Sales tab: each row in the Per item table has a Reset button that removes every recorded sale of that item (after a confirmation).
- 0.5.4.49: PricingController.ResetItemSales(itemId, isHq) removes the item's SalesHistory and PendingSold entries; a later Sale History window import can re-add rows newer than the oldest remaining sale. Untested in game.

## 0.5.4.48

- New reminder for listings that have not sold: after 7 days (adjustable, or off, in settings) a popup lists them with Keep (another 7 days), Withdraw (takes the item back during the next Update existing listings run so you can list it again), and Skip this item (remembered). Reprice runs Update existing listings. Counting starts from the first retainer visit after this update.
- 0.5.4.48: RetainerListingCache.ListedSince (item|hq|qty first seen unsold, kept across reprices), PricingController.FindStaleListings/KeepStaleListing/IgnoreStaleItem/QueueWithdraw, config StaleListingAlerts/StaleListingDays/StaleIgnoredItemIds. Withdraw reuses the below-NPC vendor state machine with withdrawOnly (stages 1-3, no sale) and is triggered in the existing-listing scan at Step.Closing. Untested in game.

## 0.5.4.47

- The status box keeps the result of Retainer sales, ventures, desynthesis or automation after they finish, instead of the older red pricing message (such as the 20-slots stop) coming back.
- 0.5.4.47: MainWindow holds the last non-pricing operation's status (heldOperation/heldStatus) until PricingController.Status changes, so a finished Retainer sales run no longer reverts to the stale pricing status.

## 0.5.4.46

- The listing run no longer stops early with "all 20 listing slots filled" when the retainer's inventory shows free slots. It re-checks a few times first, and the log records the slot count it saw.
- 0.5.4.46: the full-slot stop in the batch listing now cross-checks the sale list against the RetainerMarket inventory container (CountOccupiedMarketSlots), retries up to 5 ticks, and logs a Full-slot check diagnostic (sale list count, inventory count, slots). Cause unconfirmed: a run reported 20 slots while the game showed 18/20.

## 0.5.4.45

- Review pending prices: under the history median there is now an expandable list of the sales it was taken from (date, time and price), so you can see why a price is held.
