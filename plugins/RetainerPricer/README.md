# Retainer Pricer

Dalamud API 15 plugin for pricing items in the retainer sale window.

Open **Ventures & Subs > Submarines > Loot overview** to review voyages collected while the plugin is running. Filter by free company and period. The dropdown remembers detected companies even before their first collection. Default tracks eight salvaged accessories. Choose All loot or create a collection. History supports clipboard export, and Routes shows average gil per voyage. Values use NPC prices before expenses. History is local, shared across settings profiles and starts with newly observed collections.

Enable **Show Grand Company seal turn-ins** under Settings > Visible tabs to review items at your Expert Delivery officer. Desynthesis buff confirmations automatically expand the plugin window. The automation banner shows the final result when a run ends.

If a competitor already lists an item for 1 gil, you can choose **Vendor item instead** in price review whenever the NPC pays at least 1 gil. This also applies when updating existing listings.

## Use

1. Open the plugin with `/retainerpricer` or the short alias `/retainer`, from the main menu, while viewing a retainer's selling list, or from the optional server info bar shortcut when enabled in Settings. Follow the setup wizard to configure the plugin, or reopen it from **Settings → Setup**.
2. Automatic new-item pricing and both batch actions use Universalis. A price is suggested from current competing listings of the same quality; no recent sale is required. With no competitors, existing prices stay unchanged; new listings use the same-quality 45-day sales median, applying the selected pricing rule and minimum. Without usable recent sales either, new listings are skipped.
3. Open a retainer's sale list and click **Start listing items**. It processes all eligible carried inventory automatically: skips bound, untradeable, nonmarketable, excluded, saved gear-set, or inactive items; checks Universalis; prices each item with your selected pricing rule; and confirms each new sale. Each sale is capped at 99 items; larger stacks continue in follow-up listings. Items configured on the **Batch selling** tab are split into smaller listings; other items stay as full stacks up to that cap. Current competitors take priority. Without competitors, new listings use the matching-quality 45-day sales median; without either source, they are skipped. If **Exceptions** is empty, a confirmation offers **Proceed**, **Stop**, or **Proceed and don't show again**; only the last choice is remembered. It stops when eligible inventory is done, the retainer's 20 slots are full, or you press **Stop**. If it cannot verify that a sale reached the retainer list, it stops before trying another item.
   With Strife enabled, open **Lists → Strife** and click **List eligible submarine parts** to list submarine parts on the current retainer. If your bags contain no eligible submarine parts when you start, the button uses parts from that retainer’s storage. Normal exclusions, Strife stock limits, and pricing rules apply. To reprice eligible submarine parts already on that retainer, click **Update submarine part listings**. This uses your existing pricing rules and respects **Don't reprice**.

    Submarine parts priced below their cost plus a minimum profit after tax (50,000 gil by default) wait for your choice: continue at that price, use the lowest price that keeps the profit, enter your own price, or skip. The warning also shows the lowest price from other sellers and the average sale price of the last 7 days in the same scope, and tells you when the price you entered is above that lowest price. It asks once per part per run: your choice, or skipping, counts for every listing of that part on all retainers. Set the profit and the cost per part on the Strife tab.
4. In **Batch selling**, use **Add current inventory** to add eligible carried items in one step, or add items individually. Set a maximum quantity per listing and an optional maximum total for that item in a **Start batch selling only** run. No sale exceeds 99 items; larger quantities continue in another listing if space remains. For example, a batch size of 5 and total limit of 20 lists at most 20 items in four listings; 0 means no total limit. **Start listing items** still processes all eligible inventory, using the per-listing size. **Start batch selling only** processes only configured items; all other carried inventory is ignored. Exclusions take priority, and listing stops at the normal 20-slot limit. If Exceptions is empty, a confirmation appears before either listing start action.
5. To check a price without listing, open **Market → Price lookup** and retrieve from Search or a captured inventory or retainer-list row. The result appears below Search and on the **Retrieved price** subtab, with cheapest and home-world listing prices, recent purchase prices, world names, and data ages for your selected HQ/NQ quality. The suggested price using your selected pricing rule remains below. When **Automatically price and confirm new listings** is enabled, opening an eligible new sale window checks live marketboard listings in World scope (Universalis in Data Center/Region scope), submits the listed price, and verifies it in the retainer list. Use **Start listing items** to process all eligible carried inventory in one run.
6. To only reprice existing listings, use **Update existing listings** from the retainer picker to go top-to-bottom, or open a retainer's selling list to process that retainer first. **Auto update** starts the full collect/reassign/list/reprice sequence from the retainer picker. Each pass visits each available retainer once. Inactive retainers are skipped. Auto update advances the selected retainer's greeting dialogue, retrying while the Talk box remains open, then opens its options menu. It uses your price scope and exclusions, verifies every changed listing, shows the current retainer and item, and displays an approximate ETA after the first retainer finishes; the estimate updates as the run progresses. It stops if the character, world, or selected retainer changes unexpectedly. **Stop** prevents further submissions; already submitted changes remain applied. This currently requires the game UI language to show the standard English retainer menu labels.
7. To reprice only the active retainer, click **Update existing listings**. It checks each eligible listing against Universalis, applies your selected pricing rule, submits the update, and verifies it before moving to the next item. A proposed drop beyond the configured percentage is held while the rest of the retainer is processed, then asks **Approve this price** or **Ignore**. In **Market → Existing listings**, set separate thresholds for listings under 10,000 gil (default 50%), 10,000–999,999 gil (25%), 1,000,000–9,999,999 gil (10%), and 10,000,000 gil or more (5%). Auto update uses the same thresholds and pauses at the same review for each retainer. Approval triggers a fresh quote before applying; rows show whether a price was applied or skipped for missing recent history or competition. Use **Exclude** to add an item to the persistent exception list. Changing character, world, or active retainer stops an update.
8. Use **Lists → Don't reprice** to block price changes to selected existing listings through **Update existing listings**, **Auto update**, and current-item price controls. Refresh carried inventory to fill its item picker, or search the full item list. Read-only price lookup still works, and the item remains eligible for new listings from inventory. In **Exceptions**, refresh carried inventory or the chocobo saddlebag to find items, add one selected item, or bulk-add either snapshot. Exceptions are item-based and apply when the item is later in carried inventory or selected for Retainer sell. Items assigned to a saved gear set are automatically protected from automatic listing, repricing, and Retainer sell; removing them from Exceptions does not override this protection.
9. In **Sniper**, choose the lookback window (0–14 days; 0 ignores sale age), deal threshold, minimum sales, and minimum listing value, then click **Start watching**. The configurable threshold defaults to **91.0%** of the median. Ordinary deals below the minimum per-item value are hidden; new 1-gil listings always bypass this filter and remain highlighted once per item, world, and quality. Sniper's independent **Market scope** selector uses your home world by default, the full Data Center, or the home-world region only (Materia/Oceania is included only if it is your home region). All marketable items is the default; use the Sniper item search and picker before Start watching to scan and watch one specific item instead (both HQ and NQ). It scans the selected items in Universalis history batches of up to 100 item IDs, with one batch at a time sharing the plugin-wide 25-requests-per-second and eight-connection limits while monitoring live listings. New 1-gil alerts appear immediately; other new listings can appear as their history batch finishes. In Region scope, server names include their Data Center, such as **Alpha (Light)**. An ETA appears during this initial scan only; background listening does not repeat the full scan. Click the **Server** column header to group deals by server; click **Listing** to sort prices ascending or descending. A listing becomes a deal when its unit price meets the minimum value, is at or below the chosen percentage of its same-quality median sale price, and that quality has at least the configured number of sales in the chosen window. The API returns up to 500 recent sales per item for this all-item scan. Later updates refresh an existing 1-gil alert instead of adding duplicate rows. Alerts are informational; purchases remain manual. Use **Stop watching** to cancel the scan or disconnect the feed.
10. In **Lists → Retainer sell**, summon a retainer and open **Sell items in your inventory**, set the maximum market price (default **1 gil**), and click **Start retainer sales**. By default, the plugin checks marketable carried items with Universalis and sells a whole stack through **Have Retainer Sell Items** only when its lowest matching HQ/NQ listing is at or below your threshold. Refresh carried inventory in this tab to select items for the **Retainer sale whitelist**, or search the full item list. Whitelisted items bypass marketability and price checks and send them straight to the retainer sale action. Other items still need a complete matching market price, and the plugin skips your own retainer listings. Bound items can be sold only when whitelisted; Exceptions and saved gear-set items remain protected. The game decides whether each whitelisted item is sellable. Sales use the game's NPC base gil value, not a marketboard listing price. The plugin verifies each inventory change before continuing. Sales cannot be undone, so review the whitelist and exclusions first; use **Stop** to halt further sales.
11. In **Market → Universalis lookup**, open the retainer picker or any retainer's selling list and click **Refresh all retainer listings**. The plugin advances each retainer's greeting and farewell dialogue automatically, then saves a separate snapshot for each retainer and queues item IDs whose listings were added, changed, or removed. The snapshots and queue persist between sessions; refreshing again reconciles that retainer's snapshot, removes IDs no longer listed by any retainer, and searches each remaining item ID only once. Click **Look up listed items on Marketboard** to process the queue. If no marketboard is open, the plugin asks you to open one, then automatically searches each queued item and opens its listings. Completed results leave the queue; items not reached remain queued if you stop or a request fails. Universalis contribution depends on XIVLauncher marketboard reporting being enabled; Retainer Pricer itself does not upload market data.

Prices compare HQ and NQ separately, exclude all of your retainers, and follow the pricing rule selected in **Settings**: match the lowest usable competing listing or price one gil below it. Existing-listing repricing uses configurable price-drop review bands based on the current listing price: 50% below 10,000 gil, 25% from 10,000 to 999,999 gil, 10% from 1,000,000 to 9,999,999 gil, and 5% at 10,000,000 gil or more by default. Change the percentages in **Market → Existing listings**; Update existing listings and Auto update share them. A proposal beyond its band joins the current retainer's review panel with sale-history, below-NPC and price-increase decisions. Select several items, edit prices, and approve the selection or skip all. Approved items are reopened and checked against current protections before applying the chosen price. Inventory snapshots read the four carried inventory bags; bound gear (detected from spiritbond), untradeable items, and items without a marketboard search category are skipped automatically. The optional maximum-age filter is off by default. Use the **Exceptions** tab to grab carried inventory, filter item names, select an item from the dropdown, and add or remove persistent exclusions. **Lists → Don't reprice** uses the same carried-inventory and chocobo saddlebag picker for its protected-list entries. The picker hides items already excluded; use **Add current inventory** to exclude all marketable items in your carried inventory at once. The separate **Don't reprice** list blocks plugin price changes to selected existing listings through automated repricing and current-item controls; read-only lookups still work, and those items remain eligible for new listings. Excluded items remain visible in the list with a **Remove** button, while manual price lookups remain available. On-screen price checks and new-listing batches use Universalis. Existing-listing updates use the game’s live Compare prices results when Pricing is set to World, including the update stage of Auto update; Data Center and Region updates use Universalis. Live requests wait for a complete matching-item response and close the comparison before changing a price. A failed or incomplete live lookup leaves that listing unchanged. A successful World comparison with no same-quality competitors can use the median of same-quality home-world sales within the last 45 days (from the history the game shows with Compare prices, or Universalis when the game sends none); insufficient history prompts for a price or skip. Existing below-vendor, large-drop and price-increase confirmations still apply. When there are three or fewer competing listings, a new price or a raise over 200% of the recent sales median is held for review; with fewer than three recent sales, a price of 100,000 gil or more is held instead. Automated runs stop if the character disconnects, begins loading or logging out, changes character or world, or the active retainer/item/menu transition cannot be verified; an item without a usable price is skipped. If **Start batch selling only** is clicked before adding any items to the **Batch selling** tab, the plugin shows “Batch selling list is empty.”

**Venture cycle:** At a summoning bell, open the retainer picker, enable **Run ventures** in **Ventures & Subs → Ventures**, and click **Start venture cycle**. Retainer jobs are detected automatically; use the per-retainer job dropdown only if you need to override detection. Each retainer defaults to Quick Exploration. Other venture choices are generated automatically from each retainer's job and level; miner, botanist, and fisher choices are limited to items recorded in your Gathering Log. No venture item menu needs to be opened. Use **Refresh available ventures** after unlocking new gathering items; the Gathering Log check also refreshes automatically while the tab is open. Choose whether idle retainers receive their selected venture and whether completed ventures are repeated. The cycle uses Retainer Pricer's game UI controls and does not require AutoRetainer; Auto update remains a separate action. Stop leaves the current game window open.

Successful Universalis responses are cached in memory for 5 minutes by default, keyed by market scope and item. Change the cache window or turn it off in **Settings**; the optional price-upload age filter remains independent. The **Pricing rule** selector chooses whether suggestions match the lowest eligible listing or undercut it by 1 gil. The **Pricing** selector in **Settings** offers three choices: **World** (the default, using your home-world listings), **Data Center** (all worlds on your home-world Data Center), or **Region** (all Data Centers in your home-world region plus Materia/Oceania). This scope applies to automatic pricing and manual lookups. To use another market for one item, search it in **Market → Price lookup** and choose World, Data Center or Region for all characters or for each character separately. World existing-listing updates read the live home-world marketboard; other lookups and Data Center/Region updates use Universalis. Sniper's market scope is configured separately on the **Sniper** tab. The **On-screen price check source** selector offers Universalis. Per-item batch sizes affect new listings only; the batch-only total cap limits how much of that item is listed during one batch-only run. Existing listings are repriced without changing their quantities. The plugin version appears at the top of the **?** tab.

Universalis requests for pricing are on demand and limited to the selected item and configured market scope. Sniper loads the chosen 0–14-day history window (0 ignores age) for every marketable item in batches of up to 100 IDs, running one history batch at a time with at least one second between request starts. While those batches run, it monitors live listings across the same scope. New 1-gil alerts show immediately; ordinary new listings appear as their item's history batch finishes. In Region scope, each server name includes its Data Center. Temporary history request failures are retried once, and persistent failures are shown in Sniper status. Sniper keeps watching the same scope after the initial scan. Up to 500 recent sales per item are used to calculate separate HQ/NQ medians; highly traded items can have additional older sales omitted by that per-item limit. New 1-gil listings are always flagged even when they are below the configured minimum listing value. Alerts never buy items. Retainer sell uses the shared price scope from Settings and checks each eligible carried stack before invoking the retainer's NPC-value sale action. The plugin itself does not upload player or market data; Universalis lookup relies on the separate XIVLauncher marketboard data reporter, when enabled.

## Install

In Dalamud Settings → Experimental → Custom Plugin Repositories, add `https://raw.githubusercontent.com/Jacob5800/DalamudPlugins/main/repo.json` for installer updates.

### Feedback and privacy

The **?** tab has an optional feedback box. Only when you click **Send feedback**, the plugin sends the note you typed and the plugin version to a Google Apps Script relay, which emails it to the developer. No character, world, retainer or market data is attached. Nothing is sent otherwise. The plugin waits 60 seconds between sends, and the shared relay accepts a limited number of notes per day.

### Don't vendor

The **Don't vendor** list at the bottom of **Retainer sell** blocks NPC sales of selected items (HQ and NQ), even when whitelisted. It does not exclude items from **Start listing items** or batch marketboard listings. Use the search/picker and Add/Remove controls as with the other lists.

Retainer sell's whitelist and Don't vendor lists can be expanded or collapsed using their headers, which show saved item counts. Collapsing a list does not disable it. The green Start retainer sales button remains outside these sections.


Auto update runs **Collect and reassign each retainer → List new items → Update existing listings**. Start it from the retainer picker with **Run ventures** enabled. It uses your existing venture settings and remembers the collected task when repeating ventures. A failed or stopped pass prevents subsequent passes. Auto update is orange.


**Update existing listings** reprices all retainers, without collecting rewards, listing new items, or assigning ventures. It can start from the picker or an open selling list. **Auto update** runs the full sequence from the retainer picker; the new-item pass uses the existing exclusions, protections, per-listing quantities and selling-slot limit.


The green **Update listings current retainer only** button below Existing listings updates only the open retainer and does not start ventures.


Saved retainer snapshots include **Time left in venture**; refresh snapshots to capture current venture completion times. The countdown is based on the saved completion time. **Which venture** includes an item-name search field: leave it empty to browse all available choices.


The Ventures table expands with the window and has resizable columns, with extra width for Which Venture.


## Inventory list shortcuts and undercut notifications

Inventory right-click menus provide separate Add/Remove entries for Exceptions, Don't reprice, Batch selling, Retainer sale whitelist, and Don't vendor. Disable all five using Settings → Show inventory right-click list options (enabled by default). Entries apply to both HQ and NQ. Batch entries start at 10 per listing with no total limit; edit their quantities in Batch selling. Existing Exceptions and saved gear-set protections still take priority.

Pricing rules include Match lowest, Undercut by 1 gil, Custom gil amount (1–10,000), and Percentage (1–100%). An amount input appears beside the dropdown only for the custom rules. Percentage prices round down to whole gil; reductions cannot produce less than 1 gil. Prices below the configured minimum are skipped, and existing price-drop review bands still apply. Inventory Add menu labels are green for market lists and yellow for Retainer sale whitelist / Don't vendor. Remove labels are always red.

Inventory Add options are filtered per action: market options require a tradable, searchable, unbound, non-collectible item; vendor options require an NPC sell value. Exceptions can protect either category. Batch, repricing, and sale-whitelist additions also respect existing Exceptions and saved gear sets; Don't vendor takes priority over the sale whitelist. Saved entries always retain their Remove option even if the current stack is ineligible.

Experimental remote board command

## 0.5.5.3

- Faster automatic repricing and listing: the plugin now moves between windows in 100 ms steps instead of 250 ms during automatic runs.
- Market price checks are spaced to what the server accepts (about one every 1.85 seconds), so "Market request rejected" retries should become rare instead of costing time on about one in six items.
- Faster venture cycles: retainer dialogue advances every 250 ms instead of 350 ms, and venture steps check for the next window every 100 ms instead of 200 ms.

## 0.5.4.125

- Current character now appears in light blue in list dropdowns. The selector turns blue when it follows the logged-in character.

## 0.5.4.124

- When a market request is rejected during automatic listing or repricing, Retainer Pricer tries once more to close the comparison after one second if the same item is still open and the search is idle. Timeout messages now distinguish an open comparison from a busy search.

## 0.5.4.123

- Experimental /rpm keepopen now waits for the old results window to close fully before reopening listings after a purchase. If the window stays open, the refresh stops. Use /rpm close to dismiss it.

## 0.5.4.122

- With /rpm keepopen enabled, the Dalamud log now shows which window is under the pointer and whether the results window is ignoring input. Search for [BoardInput] to help diagnose frozen controls.

## 0.5.4.121

- Experimental /rpm keepopen now waits for all listings and the scrollbar to load before restoring your position. If the results freeze, use /rpm close.

## 0.5.4.120

- Experimental /rpm keepopen now reopens the same item once after a confirmed remote purchase and tries to restore your scroll position. It never retries the purchase. Use /rpm close if the window freezes.

## 0.5.4.119

- With /rpm keepopen enabled, search the Dalamud log for [BoardInput] to compare listing counts, focus, clicks, scrolling and control states before and after a purchase. If the results freeze, use /rpm close.

## 0.5.4.117

- Experimental `/rpm keepopen`: logs more diagnostics while researching how to make the purchase confirmation work normally on the remote market board. No change unless you turn it on.

## 0.5.4.116

- Experimental `/rpm keepopen`: fixed an extra listing disappearing from the results after a purchase. The experiment now only logs diagnostics; it does not yet keep the results usable.

## 0.5.4.115

- Experimental: `/rpm keepopen` keeps the results list open after a remote purchase instead of closing it. Off by default; type it again to turn it off. If the results get stuck, use `/rpm close`.

## 0.5.4.114

- Price lookup has a new Remote marketboard button that opens the market board from anywhere (same as /rpm).
- The remote market board no longer posts routine status messages in chat; they go to the Dalamud log.

## 0.5.4.113

- Remote market board (/rpm): the results list now closes as soon as the purchase goes through, instead of after a fixed delay.

## 0.5.4.112

- Remote market board (/rpm): after a purchase, the results list now closes itself so it no longer stays stuck; the search window stays open for the next item.

## 0.5.4.111

- Fixed remote market board buying (/rpm): pressing Yes now buys the listing you selected instead of failing with "Unable to complete market transaction", and the purchase window no longer freezes afterwards.

## 0.5.4.110

- Buying now works on the remote market board (/rpm): pressing Yes in the purchase confirmation buys the item.
- `/rpm buytest` no longer has a 10 gil limit; it buys the cheapest listing without a confirmation.

## 0.5.4.109

- Experimental: `/rpm buytest` sends one purchase request for the cheapest listing on a remote board that costs 10 gil or less including tax, and reports whether the game sent it.

## 0.5.4.108

- [BoardPurchase] now logs active game conditions, selected and soft targets, the scene object and confirmation button clicks to help compare normal market board and /rpm interactions.
- The log also captures up to 180 characters of error messages shown within five seconds of a confirmation click.

## 0.5.4.107

- [BoardPurchase] now logs when market windows and confirmation dialogs open and close, including the board mode and interaction state.
- Purchase events are logged immediately. Matching now recognizes HQ item IDs in confirmations.

## 0.5.4.106

- Search the Dalamud log for [BoardPurchase] to compare /rpm purchases with other market board purchases. Entries include item ID, quantity, quality, unit price, tax and response timing.
- If no unique confirmation arrives within 15 seconds, the log reports an unknown outcome. No purchase is retried.

- Use /rpm close to dismiss search results and the market board, including a window stuck before updating. Use /retainerpricer board-close if /rpm is taken.
- Closing the remote board also cleans up leftover search results.

- Try /rpm while idle to request the native market board and search manually. If the command is taken, use /retainerpricer board-test. This experimental feature may be unstable.
- Chat reports whether fresh listings arrive for a different item within 60 seconds. Pricing defaults are unchanged.

Open the plugin with /retainerpricer, /retainer, or /rp. If another plugin already owns /rp, the original commands remain available.

Start listing items and Start batch selling only save the active retainer's full listing snapshot after each confirmed listing, reusing the existing confirmation read without additional market requests. The Listings dashboard uses this saved stock. Other retainers still require their own snapshot refresh.

A yellow Start venture cycle shortcut sits beside Start batch selling only at the top. The existing button in Ventures remains available. Both use the same venture settings and require Run ventures to be enabled.

Percentage undercut accepts up to two decimal places within 1–100%, for example 5.2%. Existing whole-number settings are preserved. The resulting asking price rounds down to whole gil.

## Sniper buying metrics

Deals show discount versus the matching-quality sales median, recorded transactions per day, estimated purchase cost including a configurable fee, savings versus the median, and potential resale profit per item and whole stack. Profit estimates assume resale at the selected-scope median after the configured resale tax and purchase fee (both default to 5%); real prices and fees vary. Profit columns show by default and can be hidden with Show estimated resale profit. Optional minimum discount, savings and profit filters default to off and apply immediately to received deals. 1-gil alerts bypass minimum discount and savings, but must meet the minimum profit value when enabled. Alerts with unknown profit stay hidden by that filter until sales history is available. Sales/day counts recorded transactions divided by the captured history window; the history entry cap can underestimate high-volume markets. Latest-sale age reflects actual recorded sale time; History checked reflects when the baseline was fetched. History baselines are not continuously refreshed during a watch session. Restart watching to refresh them. Columns are sortable and hideable, with horizontal scrolling for narrow windows. Purchases remain manual.

Existing listings has an All retainers / individual retainer dropdown and item-name search. Click headers to sort, including Retainer to group names. Last sold price uses the latest same-quality sale in loaded 45-day market data; hover for the timestamp. Saved-only rows show a dash when no sales data has been loaded. Sniper values have hover explanations and calculations, including whole-stack profit and savings on their per-item values; separate stack-profit/savings columns have been removed. Venture cycles and Sniper can run together; competing game-UI actions remain mutually exclusive. Live removed listings and updated prices that cease to qualify still remove deals, while unrelated removals no longer clear 1-gil alerts.

Sniper columns are Item | Data Center | Server | Quality | Quantity | Listing | history-window median | Discount | Sales/day | Last sale age | Est. profit/item | Savings/item. Sort Data Center or Server to group deals. Hover Quantity or Listing for whole-stack purchase cost; hover profit/item or savings/item for whole-stack totals. History-check time is on the median tooltip. All columns can be sorted and hidden, and the profit toggle remains enabled by default.

Sniper retries timed-out or temporarily failed 100-item history batches as sequential groups of 50, then 25 if necessary. New batches start at 100 again. If any items still fail, the status says Scan incomplete and Retry failed items repeats only those items while keeping the live feed and successful baselines.

Specific-item mode is highlighted orange. Sniper history days 0 uses any-age returned sales (up to 500 per item) while still requiring minimum sales; Estimated sales/day uses returned sample coverage in that mode, requiring at least two same-quality sales and a usable time span.

Est. sales/day uses the configured days for uncapped fixed-window scans, or the oldest returned sale-to-history-check span for capped or any-age samples. Hover for sample count and coverage.

History days 0 uses one history batch at a time with at least one second between request starts, including retry and smaller fallback requests. Fixed-window scans use the same slower pacing. Both keep 100-item starting batches and the 50/25-item fallback.

### Sniper cached discovery and verification
Sniper reads cached four-day HQ/NQ average references in 100-item batches with up to six requests at once. New live candidates receive sequential detailed-history verification using the configured window and minimum sales; cached averages never become displayed verified medians. Pending history verification lists queued or failed items. Failed candidates remain pending and retry after 15/30/45/60 seconds, then every 60 seconds while watching remains active. New ready candidates take priority; manual retry is available. The collapsible Sniper request debug panel provides names/IDs, failed-pass counts, next retry times and recent request details with a copy button. Successful history is kept and 1-gil alerts remain immediate.

The screen allows the selected threshold plus 25 percentage points, capped at 125% of the cached average. Unknown references are verified rather than discarded. Cache refresh age is unavailable; source upload times are not cache-refresh times. Screening can miss opportunities compared with a full history scan. Purchases remain manual.

Cached one-gil minima also trigger targeted startup listing lookups. Only offers still present in the current API response become alerts; failed lookups retry after 30 seconds. Candidate history requests up to 750 sales shared across HQ/NQ. In history-days 0 mode the Last sale price column shows the latest dated same-quality unit price, separately from the median. Scan options can be collapsed while controls, status and results remain visible.

Search the Sniper deals table by item name, 1 gil for 1-gil alerts, or deal/deals for ordinary deals. Clear restores the view; search does not change watched items.

Skip 1 gil lookup (off by default) disables existing-offer startup checks while keeping live alerts. Startup checks batch up to 100 flagged items without history; successful results are kept and unresolved IDs retry. Deal headers start wide enough for full names and sort arrows.

Hide 1gil deals is a display-only option, off by default, available while watching. Sale-age cells warn yellow over one day, orange over seven days, and red over thirty days in any-age mode. Estimated sales/day is light green at 15–<30 and green at 30+.

Sniper retains up to 5,000 results in pages of 100. ROI is estimated net resale profit divided by purchase cost including fees; Minimum ROI % is a display filter (0 disables it). Right-click an item name to move its captured rows to the saved Buy list next to Sniper. Buy list suppresses that item in Sniper until removed or cleared, and offers Copy item name and confirmed Clear list. Saved rows are snapshots, not purchases. With Skip 1 gil lookup enabled, live 1-gil alerts require matching-quality history meeting minimum sales. Sale-age yellow now starts at 3 days.

ROI appears before Discount: negative is red, 25–<100% light green, and 100%+ green. In Buy list, Copy item name then Paste clipboard and search uses the open current-world marketboard while pricing is idle. Purchases are manual.

### Melded items

New listings with materia require a Proceed or Skip decision before plugin pricing. Proceed uses normal HQ/NQ pricing, which does not match melds; Universalis sale history does not record materia. Skip leaves a manually opened sale unchanged or skips that item in an automatic listing batch.

### Item tooltip prices

Enable **Show home prices in item tooltips** in Settings to append prices inside the native item tooltip. It shows home-world NQ/HQ asking prices and latest purchases with separate ages, plus Universalis cached four-day daily sale velocity. Tooltip data comes from batched aggregate requests (up to 50 items), is cached for 90 minutes, and is prefetched from loaded inventory, saddlebag and retainer inventory before hovering. Unavailable values show a dash.

### Character lists

Every list starts on **All characters**. Existing entries stay shared. Select **Current character** to follow login, or a name to edit a saved character. Each list remembers its own selection. Automation always uses the logged-in character.

- Add and remove entries in a character view to override the shared list. **Independent list** ignores all shared entries for that list, including any protections. **Revert to shared list** removes the overrides.
- **Copy missing entries** adds entries without overwriting existing rules or restoring hidden items. Open **Entry sources and overrides** to reset one override or promote an entry to the shared list.
- Inventory shortcuts marked **this character** apply to the logged-in character. Other shortcuts edit shared lists.
- Vendor-only items use both **Don't market** and the **Retainer sale whitelist**. Set their scopes separately.
- Character overrides are saved locally with the active settings profile. Portable settings backups contain shared lists only.

### Sales period

Sales remembers your selected period and custom dates across character switches and plugin restarts. The character and retainer filters, and the character under Items left, are remembered separately for each character you log in on.

### Submarine parts in Sales

With Strife enabled, expand Items left just above Profit in Sales to see which of the seven Strife sheet parts you have in bags, retainer storage or market listings. Parts with zero known stock are hidden. Choose the current character, all characters or one saved character. Bags are sampled automatically every five seconds. Refresh at a summoning bell on each character to update retainer counts.

### Marketboard ROI

Enable **Show ROI beside marketboard search results** in Settings. A column beside the result window follows visible offers and estimates resale at the cheapest matching HQ/NQ home-world listing minus 1 gil, using Sniper purchase fee and resale tax assumptions. Prices are cached for five minutes. Missing home prices show a dash; melds are not matched.

### Venture readiness indicator

The RP server-bar label turns green when an available retainer has an active venture whose completion time has passed. It uses the game server clock and native availability flags, excluding inactive extra retainers. Live home-world data takes priority; while unavailable, this character's last observed timers continue counting down. The tooltip reports the data source. Open the summoning bell on your home world once if retainer data has not loaded.

### Troubleshooting status

Pending price reviews and pricing confirmations automatically reopen and expand the main window, including when it was minimized.

A normal-quality item whose price would be above the cheapest high-quality listing of the same item is held for review. Tick it to keep the price, or use **Use the HQ-based price** to apply your pricing rule to the cheapest HQ listing instead. Your own and mannequin HQ listings are ignored.

Live comparisons include ordinary individually purchasable listings and exclude set-only mannequin offers; competitor stack quantity does not need to match yours.

With listing-selector debugging enabled, Dalamud logs record each pricing row: unit price, quantity, HQ/mannequin flags, ownership, exclusion reason and resulting price. Each snapshot/dialog is logged once.

The Status tab keeps the latest 300 messages for the current plugin session, including pricing, retainer sales, ventures, individual listing failures and Universalis diagnostics. Use Failures only, Copy shown messages, Copy all messages or a row's Copy button to report an issue with its timestamp and plugin version. Messages are also written to Dalamud's normal log. Clearing the tab does not delete log entries. Completed auto-update summaries are green even when inactive retainers were skipped.


### Automation

The **Automation** tab has two independent settings, both **off by default**, including for existing users:

- **Auto ventures:** run the normal venture cycle once at an idle retainer picker, using the collection/repeat/assignment settings in Ventures. No repricing or new-item listing.
- **Automatically run the full sequence:** collect rewards and reassign each retainer in the same visit, list eligible carried items across available retainers, then update existing listings. The same saved checkbox is available at the bottom right of the game retainer picker. If both toggles are enabled, only the full sequence starts.

**Run ventures** in Ventures must be enabled. The manual **Auto update** button starts the full sequence once without enabling either automatic trigger. Review Exceptions, gear protections and listing quantities before using the full sequence. If Exceptions is empty, manual Auto update uses the existing listing confirmation; unattended full runs require the saved acknowledgement first.

An automatic run requires the picker to remain idle for one second. Opening a retainer and returning to the list does not start another run. Automation only rearms after all retainer windows are closed and the bell interaction has ended for four seconds. Price checks, repricing, listing and retainer selling take priority. The sequence owns the UI through all selected steps; standalone venture automation cannot double-run between them. When collection and reassignment are both selected, each retainer is collected and reassigned in the same visit before moving to the next retainer. Running ventures are left alone; reassignment before market work respects the selected venture or repeats the collected task according to your settings.

**AutoRetainer conflict protection:** automatic ventures and the full sequence are blocked whenever the AutoRetainer plugin is loaded. This checks the loaded plugin, not merely whether its files are installed. Unload AutoRetainer before using these automations. Loading it during a full sequence stops the remaining work.

**Stop** cancels the remaining sequence and does not immediately restart it. Already submitted prices/listings, collected rewards and reassigned ventures remain applied; retainers collected before a cancellation may be left idle until you manually reassign them or run another cycle. Close the bell UI and reopen the picker to permit another automatic run. Disconnects, character/world changes and controller failures stop progression. Price-drop and materia prompts still require a decision.

Automatic market listing skips untradeable, market-prohibited, bound/spiritbonded, collectable, and company-crested inventory stacks. NPC sales retain their separate whitelist and protection rules.

### Multi-character runs

Off by default and requires the Lifestream plugin; everything else works without it. Enable **Multi-character runs** in the Automation tab, log into each character once to list it, tick the ones to include and press **Run multi char sequence** (in the Automation tab, or beside Retainer sales at the top while the option is enabled). For each character the plugin asks Lifestream to log in, uses the summoning bell within reach, runs your selected automation steps (all four if none are selected), closes the retainer list and moves on. The character already logged in goes first.

By default, park every character within reach of a bell; a character without one is skipped and named in the final status. **Teleport to a city bell when none is in reach** (off by default) first walks to any bell visible nearby (the game loads them within roughly a hundred yalms); if there is none, or it is not reached within 45 seconds, it teleports to Ul'dah, Gridania or Limsa Lominsa, your choice, and walks there with vnavmesh; Ul'dah and Gridania also use Lifestream for the aethernet hop to Sapphire Avenue Exchange or the Leatherworkers' Guild. It costs the normal teleport fee and needs those aetherytes unlocked. **Free company estate** teleports to your FC house with Lifestream and uses a bell outside it. **Amber's workshop** (for the Amber free company) is also a destination: the character walks in through its free company house doors (Lifestream teleports there first when needed), and a summoning bell must be reachable there. If no bell is found within about 30 seconds of arriving, or you have no workshop, the private estate is tried next and then Limsa Lominsa; an **My own estate** destination falls back to Limsa Lominsa the same way. **My own estate** is a further destination: Lifestream takes the character to its personal house (`/li home`) and the bell there is walked to; a bell inside the house is only reached if Lifestream takes you inside. The run status says what the trip is doing, and each step is written to the Dalamud log. A failed or unexpected login, or a sequence that does not complete, ends the run. Price review prompts pause the run until you answer them. TT card selling is not run. **Stop** or Shift (with Hold Shift to stop automation enabled) ends the run, but a login Lifestream has already started still finishes. Unload AutoRetainer first. The character list is not part of settings profiles or backups. Unattended character switching is easy to recognise as automation; use it at your own risk.

### Auto Desynthesis

On by default for new users, and it only acts when something on your desynthesis list is carried. When **Auto Desynthesis** is ticked in the Automation tab and something on your desynthesis list is carried or in the armoury chest, a sequence finishes the venture steps (so new rewards are included), then, before listing, closes the retainer list, runs desynthesis with its usual settings and prompts, then uses the same summoning bell again and continues. If desynthesis stops early or the bell cannot be reopened, the sequence stops. With nothing to desynthesize, the bell is not left.

### Submarines

Off by default; enable **Show Submarines**. Disable AutoRetainer first: it controls the same panel, so the button stays disabled while it is loaded. Press **Redeploy submarines** next to the voyage control panel. **Travel to the workshop** (off by default) lets it start from elsewhere: vnavmesh walks you in through the estate hall door and the additional chambers door (**Move to the company workshop**) to the panel. If you are not already at your free company house, Lifestream is asked to take you to the workshop first (`/li ws`): with a house path registered in Lifestream it walks you in itself, otherwise it only teleports and the plugin walks the rest. Both are needed. Cutscenes during a submarine run are skipped. Each completed voyage is collected and the submersible redeployed on the same route; an idle submersible is redeployed through **View previous voyage log**, and one that has never voyaged is left alone. A finished report is finalized first, so rewards are collected. With fewer than 10 free inventory slots (a voyage covers up to 5 sectors with up to two items each), finished submersibles are not opened and the status says your inventory is full. Parts at 0% are then repaired using the magitek repair materials you carry; if there are not enough for all of that submersible's broken parts, a prompt asks you to **Skip submarine** (it stays docked and the shortfall is reported), **Continue anyway** (redeploy without repairing, which the game may refuse) or **Stop**. Parts above 0% are not repaired. It does not buy materials or fuel or change routes, and too few ceruleum tanks or an unexpected window stops the run.

### Selling whitelisted items after a sequence

On by default (Automation tab). During the last retainer visit of the listing update, carried items on the retainer sale whitelist are sold to the NPC (without an update visit, one retainer is opened for it afterwards), and the gil made is shown in the status and chat. Exceptions, saved gear-set items and Don't vendor stay protected. Salvaged and Extravagant Salvaged accessories are added to the whitelist once; removing them keeps them off. NPC sales cannot be undone.

**Include airships** (Submarines tab, off by default) handles the airships at the same voyage control panel after the submersibles, with the same report, repair and redeploy steps. Submersibles and airships share a limit of 4 voyages out at once; at the limit, finished voyages are still collected but nothing more is sent out. If the panel offers no airship management, that is noted and the run ends normally. Every retainer NPC sale run also posts the stacks sold and gil made to chat.

### Desynthesis list

Add items with the light-blue **Add to desynthesis list** inventory context-menu entry, or search for them in the **Desynthesis** tab. The blue **Run Desynthesis** button at the top processes all matching copies in the four carried bags and armoury chest, one at a time. Listed, unprotected armoury items are moved into a free carried slot and verified before desynthesis. Exceptions, saved gear-set items, collectables and items without the required crafting level are skipped. Melded copies prompt you to retrieve their materia automatically before desynthesis, skip that copy, or stop. Retrieval starts only after Yes; grade-dependent retrieval failures can destroy materia. Keep five carried inventory slots free. Desynthesis must be unlocked. Close other interaction windows; Stop Desynthesis cancels further requests. The list persists and participates in settings export/import. A failed request stops the run rather than retrying indefinitely.

With the Desynthesis list enabled, a **Desynth now** button also appears in the title bar of the game's Inventory window. It does the same as **Run Desynthesis**, shows how many listed, unprotected items a run would desynthesize, and becomes **Stop desynth** during a run. Hover over it when it is greyed out to see why. Turn it off with **Show Desynth now on the Inventory window** in the Desynthesis tab.

**Ask after a duty** (Desynthesis tab, off by default) shows a small window when you leave a duty with the gear you got there. Tick the pieces to desynthesize and confirm; only those copies are used, once, and your list does not change. Pieces that can be sold or may be an upgrade are not ticked beforehand. Gear you already had, saved gear-set items, Exceptions and pieces that were worn, melded, dyed or glamoured are never offered. **Stop asking** turns it off.

**Dungeons and gear sets** in the same tab lists every dungeon that drops gear, grouped by level. Tick a dungeon to put all its gear on the list, or open it to choose single pieces. Gear that can be sold is never added by a tick. Searching finds dungeons, items and other gear sets. Dungeons that share gear are ticked together. The list is built in up to patch 7.5; the plugin also remembers which gear you got in which duty (while Show Desynthesis list is on), so a newer dungeon appears after your first drop there. Dungeon drops come from [Garland Tools](https://www.garlandtools.org/) (MIT).

The Desynthesis tab also offers **Grab carried inventory** and **Grab chocobo saddlebag** with per-item Add/Remove buttons. Open the saddlebag before capturing it; only loaded containers are available. Premium saddlebags are included when loaded. These captures only populate the picker and never move or destroy items. Move saddlebag items into carried bags before running.

**Use Bacon Broth** in Desynthesis is off by default. When enabled, an existing Bacon Broth food buff is reused; otherwise the run uses HQ from carried bags before falling back to NQ and waits for the buff. If another food buff is active, a popup offers **Replace food** (uses Bacon Broth over it), **Continue without Bacon Broth** or **Stop**. If none is found, a popup offers **Continue without Bacon Broth** for that run or **Stop**. The preference is saved and included in settings backups.

**Use Tinker's Calm** is a separate option, also off by default, and can be combined with Bacon Broth. It uses the medicine in the same way: an active Tinker's Calm is reused, otherwise HQ then NQ from carried bags, with the same Continue/Stop choice if it is missing, cannot be confirmed, or another medicine buff is active. It is applied once per run unless **Renew Tinker's Calm when it runs out** (off by default) is enabled; then another is used before the next item once its 10 minutes expire. Choosing Continue without it stops renewal for that run. For both Bacon Broth and Tinker's Calm, stand still: the plugin waits until you stop moving and tries up to three times if the item was not consumed. Neither is used while mounted. It also waits up to about 10 seconds for the game to allow item use before trying.

### House addresses in chat

**Add travel links to house addresses in chat** in Settings is off by default and needs Lifestream. A message such as `Dynamis, Kraken, Mist, Ward 10, Plot 2` gets a `[Go: Kraken Mist W10 P2]` link behind it; clicking it asks whether to travel there with Lifestream. Turn off **Ask before travelling (Kira protection)** to go right away on a click. Nothing travels without a click. A housing area and ward are required; a plot or apartment is optional. Without a world name, the world you are on is used. For an address from outside the game, type `/echo` and paste it.

### Main Scenario roulette cutscenes

**Skip Main Scenario roulette cutscenes** in Settings is off by default. While on, it changes two instructions of the game in memory so the cutscenes that normally cannot be skipped in Duty Roulette: Main Scenario are skipped. They are put back when you turn it off or the plugin unloads. If a game update changes that code, the setting reports that it is not available and changes nothing. Use it or the SkipCutscene plugin, not both. The method comes from [SkipCutscene](https://github.com/a08381/Dalamud.SkipCutscene) by a08381 (MIT).

### Selected-item Sniper scans

When specific items are selected, Sniper loads their price references and configured sales history, checks up to 100 current listings per selected item in the chosen world/data-center/region, then continues live monitoring for those items only. Existing offers use the same HQ/NQ baselines, minimum-sales requirement and deal filters as incoming offers. The all-items discovery mode keeps its existing cache-and-live-candidate behaviour. Failed current-listing requests are reported rather than counted as empty successful results.

### Sniper results layout

**Sniper** contains scan controls; **Results here** opens **Sniper results**, which contains the deal search, server filter, fee assumptions and scrollable results. The optional **Hide below estimated sales/day** filter under Scan options hides lower or unknown estimates from Sniper results, including 1-gil alerts, without changing scanning or the saved Buy list. Its threshold and enabled state persist in settings backups.

### Optional automation and interface controls

- **Auto sell TT cards** in Automation is off by default. When enabled, a successful full sequence starts the card sale trip. **Run now** starts it manually. This closes the idle retainer picker, teleports to the Gold Saucer using the normal teleport action, and uses **vnavmesh** to walk to the Triple Triad Trader. Only carried cards already registered in the collection are eligible; Exceptions and unregistered cards are kept. Each sale is verified against inventory before another request. Stop cancels owned movement. Gold Saucer access and vnavmesh are required.
- Full sequences skip the initial reward-collection pass only when every currently available retainer has cache data less than one hour old, matching the current world, with its venture ending more than one minute later. Missing, stale, idle or nearly complete venture records retain the normal collection pass.
- Settings offers separate **Show Don't reprice**, **Show Batch selling**, and **Show Retainer sell** switches, off by default. Hiding a list preserves its data and rules. **Show undercuts** controls Listings dashboard visibility. Its configured auto-refresh continues while hidden. **Show Ventures tab** controls the Ventures tab and manual Start venture cycle shortcuts.
- **Show saved gearsets in item tooltips** optionally adds matching saved gearset numbers and names. It works independently of home-price tooltips and matches normal/HQ item identity.


Enable **Show saved gearsets in item tooltips** in Settings to display matching saved gearset numbers, names and their class/job icons.

Existing-listing price increases require confirmation before filling or submitting a higher price, including automatic updates. Choose Yes or No for one listing, or remember either choice for future increases. Settings can restore Ask each time. Decreases and new listings are unaffected.

For intermittent automatic new-listing failures, enable **Debug automatic listing selector** in Settings, reproduce an initial failure and successful retry, then inspect `[Listing selector ...]` entries in the Dalamud log. These record requested inventory/slot and the sale-form lifecycle without changing retry behavior. Disable afterward.

Automatic bell visits can run any selected steps, in this order: collect venture rewards, reassign ventures, list new items, update existing listings. Automatically run the full sequence overrides these four choices. Existing Auto ventures users retain collection and reassignment. Venture collection and reassignment skip retainers whose live home-world timer shows more than one minute remaining; listing work still visits them when selected.

Desynthesis extracts materia from eligible 100%-spiritbond items first and waits for the spiritbond reset. Existing prompts for retrieving melded materia remain separate. A failed extraction stops without desynthesizing that item.

With **Hold Shift to stop automation** enabled (the default), hold either Shift key during a summoning-bell interaction to stop the active full sequence or standalone venture cycle, including greeting, reward and assignment windows. Submitted actions remain applied. Saved automatic settings stay enabled, but the visit will not restart automatically until the bell interaction ends.

When lowering an existing listing below its NPC sale value, review **Approve this price**, **Vendor item instead**, or **Skip**. Vendor returns the listed stack to carried inventory, verifies it, and uses the retainer NPC-sale action. Item protections and Don't vendor still apply. If it merges into another stack or cannot be isolated, no sale is submitted. After a verified NPC sale, the update run refreshes remaining listing slots and continues. Unexpected listing changes stop the run safely. This compares per-item prices before market tax.

Shutdown detaches update/UI callbacks before cancelling operations and disposing their dependencies. Cleanup failures are logged per step while remaining cleanup is still attempted. Repeated shutdown calls are ignored. Pending network cancellation may finish asynchronously; this is not a runtime unload guarantee.

## Named settings profiles

**Settings → Profiles** saves settings, toggles, item lists (including Exceptions, Don't reprice, Don't vendor, batch selling and desynthesis), quantities, and venture assignments. Existing settings become **Default** on first use. Changes save automatically to the active profile. **Save current as new profile** copies the current setup and activates the new profile. Select a saved profile and use **Switch to selected**; the outgoing profile is saved first. You can rename profiles or delete an inactive profile after confirmation. Stop active operations, Sniper and active dashboard checks before switching. Profiles are shared by this plugin installation; retainer-specific assignments keep their retainer IDs. Market caches and listing snapshots remain shared.

Backup/import/export is now in **Settings → Profiles** and applies to the active profile. Existing backup JSON files remain supported. Create a new profile before importing when you want to keep the imported settings as a separate preset. Imports preserve the profile library and shared caches; exports contain one profile's settings without embedding the entire library.

**Hold Shift to stop automation** also stops standalone venture cycles, including greetings, rewards and assignment windows. Either Shift key works during the bell interaction; automatic runs stay stopped for that bell visit. Approved **Vendor item instead** withdrawal opens its context menu once, then waits for it to be ready before selecting the localized return action. Inventory and quantity verification remain in place; confirmed sales resume the current sequence.

Desynthesis opens the Extract/Retrieve Materia context menu once and waits for readiness before selecting the action. It still verifies extraction or retrieval completed before desynthesizing the item.

During a new-item listing pass, a 1-gil price that cannot be undercut or a proposed price below the configured minimum is remembered for that item and quality across all remaining stacks and retainers. Remaining copies skip before opening their price windows. HQ and NQ are separate. This memory lasts only for the current run; a new run rechecks prices. Network failures, incomplete data and other transient errors do not enter this price-rejection memory.

The materia listing prompt’s **Don’t ask again during this run (all retainers)** choice applies after choosing Proceed for the whole current listing pass, including later retainers in a full sequence. It is not saved to settings or profiles and resets for a new run.

New-item listing, batch selling, automatic single-item listing and manual price filling also pause for **Below NPC sale value** review before submitting/filling a price that nets no more than the NPC value after market tax. Choose Approve this price, Skip or Vendor item instead. The comparison takes 5% tax off the price, rounds down, and compares that with the quality-adjusted per-item NPC value. Vendoring a new listing requires the approved quantity to match an exact carried stack; changed or partial stacks are not sold. A verified NPC sale continues the current listing sequence.

**Mark saved gearset items red in armoury chest** in Settings adds translucent red slot fills for items referenced by saved in-game gearsets. NQ/HQ are distinguished; identical copies receive the same marker. Disabled by default.

When both collection and reassignment are enabled (including the full sequence), they share one retainer traversal. Collection-only and reassignment-only remain independent options. Listing and repricing follow the combined venture pass.

The optional **Blue fill on items in the desynthesis list** setting is available in Settings and Desynthesis, off by default. It marks matching HQ/NQ item types in carried bags, chocobo saddlebags and the armoury chest. The fill shows list membership, not permission to destroy an item; existing protections still apply. Enabled red gear-set markers take priority in the armoury chest.

After a verified **Vendor item instead** sale, an ongoing retainer traversal confirms the matching buyback-on-recall warning before continuing. Other confirmation prompts are left alone. The Modern Vocation trip confirms only its expected 40-Venture purchase and waits for the item to arrive.

Auto list pauses before opening a carried stack over 50 items. Choose **Items per listing** (default 50) and **Total items to sell**, keep the full stack, or stop. The chosen total is a run-wide cap for that item and HQ/NQ quality across retainers; remaining inventory is left carried. **No, don’t split and don’t ask again** disables future prompts and keeps full stacks in Auto list; restore **Ask before splitting Auto list stacks over 50** in Settings. Batch selling keeps its own quantity rules. All prices, exclusions and selling-slot limits still apply.

Desynthesis waits for its confirmation dialog and verifies the carried item and slot before acknowledging item warnings and pressing Desynthesize. Preparation and confirmation diagnostics are recorded in the log; the completed count increases only after the inventory item is consumed.

The automated new-item listing pass rechecks carried inventory before opening each retainer. When no eligible items remain (including run-wide rejected item/quality pairs and exhausted approved quantity limits), it finishes at the picker so the next configured automation step can begin. Retainers with full selling slots do not end the pass while eligible inventory remains.

### Don't market and vendor-only items

**Don't market** skips new market listings in Start listing items, Batch selling and Auto update, without blocking NPC sales or changing existing listing prices. Add items from the tab's inventory/saddlebag picker or the item's right-click menu. To vendor an item without listing it on the market, add it to both **Don't market** and the **Retainer sale whitelist**, and remove it from **Exceptions**. Exceptions, saved gearsets and Don't vendor still prevent NPC sales. Don't reprice remains the separate protection for existing market listings.

### Visible tabs

Settings groups the tab checkboxes under **Visible tabs**. **Show sniper** controls Sniper, Sniper results and Buy list together; it is off by default. **Show Desynthesis list** is also off by default and controls its tab, the top Run Desynthesis button and **Desynth now** on the Inventory window. **Show don't market** is on by default and hides only that tab; its rules remain active. **Show debug status** controls the Status tab and is on by default. Choices are saved and included in settings profiles/backups. Hiding these tabs preserves their saved lists and does not stop already-running Sniper or Desynthesis operations; use Stop first if needed.

The Markets window also has an **Update existing listings** shortcut next to **Start listing items**, controlled by the shared update-shortcut checkbox. Live World comparisons rejected with the transient market error are retried after at least 500 ms, at most twice for that listing, before any price is submitted. Persistent failures leave that price unchanged and remain visible in Status/log diagnostics.

**Show automation list** controls the Automation tab, is off by default, and preserves saved automation settings when hidden. Hiding it does not disable previously enabled automation.

History fallback requires at least three same-quality sales in the last 45 days. With fewer sales, a popup pauses the run so you can enter/approve a price or skip that stack. Existing price protections still apply.

Price review also pauses for history fallback containing sales below 25% or above 5x its median, and for proposed prices outside those bounds when at least three recent matching-quality sales provide a median. Exact boundary values are permitted; approval applies only to that stack.

Automatic World pricing checks live same-quality competitor listings first for both new and existing listings. Only when no competitors remain after excluding your retainers does it fetch Universalis home-world sales history, using the configured Universalis cache. Remote listings do not replace live results. The three-sale/45-day minimum and 25%/5x review checks remain; unavailable history requires a user price decision or skip. The native game-history fallback has been removed.

Repeated items of the same quality reuse completed price checks during one automation run, across retainers and the listing/repricing passes. When the reused result leaves a listing at its current price, its sale window is not opened. HQ/NQ, character, world and market scope are separate. Each stack still uses current pricing settings and protection/review checks. The cache clears on completion or cancellation; approved stacks are reopened and verified, and configured price-age limits remain enforced.

Batch listing and repricing now collect pending sale-history, large-drop, below-NPC and price-increase approvals in one review panel for the current retainer. Select multiple items, edit the per-item price, and choose Approve selected and skip the rest or Skip all. Below-NPC reviews also retain Vendor instead. Each approved item is reopened and revalidated before applying the chosen price. A full retainer can leave carried items for another retainer.

After a full or configured automation sequence finishes or stops, its summary appears above the tabs. It reports elapsed phase times (including review waits), price-check cache hits, listing/repricing totals, grouped skip reasons, item details and the stop reason. The summary lasts until the next run or plugin reload.
