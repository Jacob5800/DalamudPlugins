## 0.5.5.6

- Submarines > Loot overview tracks newly collected voyages by free company, period and route. View salvage or custom collections, estimated NPC value and gil per voyage, and copy filtered history to the clipboard.

## 0.5.5.5

- Remote market board: /market now opens it too, and takes the same options as /rpm (for example /market close).

## 0.5.5.4

- Listing: a skipped item no longer stops the full sequence when the previous item's comparison window is still closing; the leftover window is closed instead.

## 0.5.5.3

- Faster automatic repricing and listing: the plugin now moves between windows in 100 ms steps instead of 250 ms during automatic runs.
- Market price checks are spaced to what the server accepts (about one every 1.85 seconds), so "Market request rejected" retries should become rare instead of costing time on about one in six items.
- Faster venture cycles: retainer dialogue advances every 250 ms instead of 350 ms, and venture steps check for the next window every 100 ms instead of 200 ms.
