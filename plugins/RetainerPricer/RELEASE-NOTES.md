## 0.5.4.56

- Submarines tab: hover over a route (such as JORZ) to see the sea and each sector's name, or over a build (such as SSUC) to see each part's class. Sector names show after the next workshop visit.
- 0.5.4.56: SubmarineOverview.RouteIds (comma string, keeps record equality); MainWindow BuildDetails/RouteDetails tooltips. Untested in game.

## 0.5.4.55

- Submarines: notifications when a voyage is back (on by default, in settings), for every character whose submarines Retainer Pricer has seen; the saved state now also refreshes in the workshop with the window closed.
- Submarines: "Unlock" now sends up to 5 unlocking sectors on one sea per voyage, in the shortest order, dropping the least important ones until the route fits the submersible's range.
- Submarines: LevelUp route search is faster.
- Multi-character runs: new "Also redeploy submarines on each character" option (off by default). It runs Redeploy submarines after the retainer steps when a saved submersible is back or none are known yet.- 0.5.4.55: SubmarineRouteCalculator.ShortestOrder (all orders of up to 5, pruned), leg costs precomputed per sea in Best; SubmarineUnlocks.NextTargets; SubmarineController.NextUnlockRoute/RangeAndSpeed; MultiCharacterRun Stage.Submarines via IMultiCharacterHost.StartSubmarines (SubmarineTurn lets the submarine run start during a multi-character run); Plugin.UpdateSubmarineNotice. Cutscene skip already covered all submarine modes. Untested in game.

## 0.5.4.54

- Route plans: Export copies the selected plan to the clipboard as text you can share; Import from clipboard adds a shared plan (renamed if the name is taken).
- 0.5.4.54: export text is "RPPlan:" + base64 JSON {Name, Points}; import keeps 1-5 distinct nonzero sector IDs. Untested in game.

## 0.5.4.53

- Submarines tab: new "LevelUp" choice per submersible. Each voyage takes the route of up to 5 unlocked sectors within its range and rank with the most EXP per minute (base sector EXP; the retrieval bonus is not counted). If no route fits, it redeploys on the same route.
- 0.5.4.53: SubmarineRouteCalculator (formulas from SubmarineTracker/AutoRetainer: 0.035 distance factor, 3990/7000 time factors, 12 h fixed, SubmarinePart+SubmarineRank Range/Speed) runs on a background task from Stage.VesselMenu and reuses the route-plan deploy path. Route order is the search order (AutoRetainer reorders by shortest legs for the range check). Untested in game.

## 0.5.4.52

- Submarines tab: two more choices per submersible. "Finalize only" collects a finished voyage and leaves it docked (no repair, no new voyage). "Unlock" sends it to one sector per voyage that unlocks something new: submersible slots first, then the next sea, then the rest, skipping sectors above its rank; with nothing left it redeploys on the same route.
- 0.5.4.52: SubmarineUnlocks.cs holds the unlock table (SubmarineTracker MIT / AutoRetainer BSD-3 data, verified against AutoRetainer master Unlocks.cs); unlocked state via HousingManager.IsSubmarineExplorationUnlocked. Unlock reuses the route-plan deploy path with a single sector. Untested in game.

## 0.5.4.51

- Submarines tab: a deployables table shows each submersible's name, rank with progress to the next rank, build (S/U/W/C/Y, + for modified parts), route and time until its voyage returns. It is saved per character, so the last known state also shows outside the workshop. A submersible that needs repair is shown in red.
- Submarines tab: route plans. Make named routes of up to 5 sectors on one sea, then set a submersible to "Use plan" in the table. When Redeploy submarines reaches it and its last route differs, it is sent on the plan's route instead of the same route; a locked or out-of-range sector stops the run without sending anything.
- 0.5.4.51 route plans: SubmarineController PickMap (SubmarineExplorationMapSelect callback 2,0,mapRowId) and PickPoints (AirShipExploration sectors from AtkValue 13 stride 7, selected with ReceiveEvent 35 and AutoRetainer's input layout; deploy button node 2), then the existing Confirm/Verify. Approach learned from AutoRetainer (BSD-3); code written here. Untested in game: map index = row ID and the event input layout are unverified.
- 0.5.4.51: SubmarineController.ReadOverview (SubmersibleData RankId/CurrentExp/NextLevelExp, part IDs mapped by (id-1)/4 class groups, SubmarineExploration.Location letters), cached in config.SubmarineOverviews per content ID. Build letter mapping and route letters not yet compared with AutoRetainer in game.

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
