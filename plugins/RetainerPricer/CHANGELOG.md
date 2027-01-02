## 0.5.5.25

- The question before travelling to a house address is now officially called **Kira protection**.

## 0.5.5.24

- Clicking a house travel link in chat now asks whether you want to travel there first. Turn off **Ask every time** in that window, or **Ask before travelling** in Settings under House links and cutscenes, to travel right away.

## 0.5.5.23

- Fixed the chat travel links not appearing for addresses written like "Alpha - Lav'Beds - W7 - P33".
- Travel links also understand more short names (Lav, LavBeds, Gob, Emp) and addresses with the housing area written last.

## 0.5.5.22

- The Settings tab is tidier: all options now sit in sections you can open and close, and they start closed. The Pricing section shows your current rule and market in its title.
- Every option is still there and keeps its current value.

## 0.5.5.21

- New **Add travel links to house addresses in chat** in Settings, off by default. When someone posts an address such as "Dynamis, Kraken, Mist, Ward 10, Plot 2", a green **[Go: Kraken Mist W10 P2]** link appears behind it. Click it to travel there with Lifestream.
- Nothing travels without a click, and the link always shows where it goes. Without a world name, the world you are on is used.
- For an address from Discord or a website, type /echo and paste it to get a link.

## 0.5.5.20

- New dungeon list in the Desynthesis tab, under **Dungeons and gear sets**. Every dungeon that drops gear is listed by level, so you no longer have to search for it. Tick a dungeon to put all its gear on your list, or open it to choose single pieces.
- Gear you can sell is never added by a tick. Dungeons that share the same gear are ticked together.
- Searching still works for dungeons, items and other gear sets. Dungeons added in later patches appear after your first drop there.

## 0.5.5.19

- New **Skip Main Scenario roulette cutscenes** in Settings, off by default. It skips the cutscenes you normally cannot skip in Duty Roulette: Main Scenario.
- Use it or the SkipCutscene plugin, not both. While that plugin is loaded, this setting does nothing and tells you so.
- If a game update changes the code it needs, the setting says it is not available and changes nothing.

## 0.5.5.18

- New **Ask after a duty** in the Desynthesis tab, off by default. When you leave a duty, a small window shows the gear you just got and asks which pieces to desynthesize. Only the pieces you tick are used, once, and your list does not change.
- Gear you already had, saved gear sets and Exceptions are never offered. Pieces that can be sold or may be an upgrade are not ticked beforehand. **Stop asking** turns it off.
- New **Add a dungeon or gear set** in the Desynthesis tab: search a gear set, item or dungeon and add the whole set to your list at once, or remove it again.
- The plugin remembers which gear you got in which duty, so after your first drop a dungeon can be found by its own name.

## 0.5.5.17

- The character and retainer filters in Market > Sales, and the character under Items left, are now remembered separately for each character you log in on. Before, one choice applied to all your characters.
- The period and custom dates are still shared by all characters.

## 0.5.5.16

- The low-profit warning for submarine parts now shows the lowest price from other sellers in the scope the part is priced in.
- It also tells you when the price you entered is above that lowest price, and by how much, because it may not sell until the cheaper ones are gone.

## 0.5.5.15

- Choose the market per item and per character in one place: search an item in Market > Price lookup and pick World, Data Center or Region for all characters or for each character.
- Items with their own market are listed there with the characters they apply to. Click one to change it.
- Settings > Pricing has a button that opens it.

## 0.5.5.14

- Fixed: the character and retainer filters in Market > Sales, and the character under Items left, went back to the default after the plugin updated or restarted. They are now remembered.

## 0.5.5.13

- The low-profit warning now asks once per part per run. The price you choose, or skipping, counts for every listing of that part on all your retainers until the run ends. The next run asks again.
- Several listings of the same part now show as one entry in the warning.

## 0.5.5.12

- The low-profit warning for submarine parts now shows the average sale price of the last 7 days, and whether that is enough for your minimum profit. It uses the same scope as the part's price: your server, data center or region.

## 0.5.5.11

- Strife: submarine parts now ask before they are listed or repriced with too little profit. By default each part must make 50,000 gil after tax on top of its cost.
- The warning shows the profit or loss. Continue at the market price, use the lowest price that keeps your profit, enter your own price, or skip.
- Set the minimum profit and the cost per part in Lists > Strife, or turn the warning off there. Costs are shared with Sales > Profit.

## 0.5.5.10

- New **Desynth now** button on the game's Inventory window. It does the same as Run Desynthesis: it uses your desynthesis list, covers your bags and armoury chest, and keeps the same item protections and questions. It shows how many items it would desynthesize and becomes a Stop button during a run.
- The button shows when Show Desynthesis list is enabled. Turn it off in the Desynthesis tab or the setup wizard.
- Fixed: the question about retrieving materia before desynthesis could stay hidden while the plugin window was collapsed.

## 0.5.5.9

- Full sequence: whitelisted items are now sold to the NPC during the last retainer visit of the listing update, instead of opening one more retainer at the end. An extra retainer is only opened when there was no suitable update visit or something is left to sell.
- Stopping a run while whitelisted items are being sold now stops the selling too.
- Fixed: after stopping such a sale, refreshing retainer snapshots could sell whitelisted items.

## 0.5.5.8

- Faster listing updates: when an item was already checked in the same run and its listing already has the right price, its sale window is no longer opened.
- Sales history is now kept in its own file with a backup copy, so saving settings writes much less. Existing sales are moved automatically. If you go back to an older version, your sales history looks empty there until you update again.

## 0.5.5.7

- Automatic listing waits three seconds for a missing sale list, then tries to reopen it once. If recovery fails, it skips the retainer when safe and reports the reason.
- Submarine loot filters remember detected free companies even before their first recorded voyage.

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

## 0.5.5.2

- Settings profiles: sales, retainer owners and submarine data stored in older profiles are now moved into your main data on load instead of being discarded.

## 0.5.5.1

- AutoRetainer: Retainer Pricer now only steps aside while AutoRetainer is busy, in multi mode or has Retainer Sense on, instead of whenever it is loaded.

## 0.5.5.0

- Settings profiles no longer keep their own copy of your sales history: switching profiles keeps every recorded sale, and saving settings writes about half as much. Small performance improvement at the summoning bell.

## 0.5.4.129

- The Remote marketboard button is now a green button at the top of the window, next to Copy status, so it can be opened from any tab.

## 0.5.4.128

- Character selectors (list scopes, Market > Sales and Items left) are blue throughout, including every option, so they stand out from other menus.

## 0.5.4.127

- Remote market board (/rpm): after a purchase the results now reopen with fresh listings by default. /rpm keepopen turns that off for the session; /rpm debug turns on detailed logging.

## 0.5.4.126

- Sales: the Universalis check no longer marks a sale as a duplicate when two of your retainers sold the same item to the same buyer in the same second.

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

## 0.5.4.118

- Strife: Items left always lists all seven Strife parts; a part you have none of shows 0 instead of disappearing.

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

## 0.5.4.105

- Use /rpm close to dismiss search results and the market board, including a window stuck before updating. Use /retainerpricer board-close if /rpm is taken.
- Closing the remote board also cleans up leftover search results.

## 0.5.4.104

- Try /rpm while idle to request the native market board and search manually. If the command is taken, use /retainerpricer board-test. This experimental feature may be unstable.
- Chat reports whether fresh listings arrive for a different item within 60 seconds. Pricing defaults are unchanged.

## 0.5.4.103

- Choose All characters, Current character or a named character separately for each list. Existing lists remain shared by default.
- Copy missing entries, override shared rules or keep an independent list. Automation follows the logged-in character even while you edit another character.

## 0.5.4.102

- In Sales, the collapsible Items left section now sits directly above Profit and remains available without sales history.

## 0.5.4.101

- Sales remembers your selected period and custom dates across character switches and plugin restarts.

## 0.5.4.100

- With Strife enabled, Items left in Sales saves submarine part counts per character. View one character or combined stock with refresh times.
- Sales resets both filters when the selected character disappears, including when the last unknown retainer is linked.

## 0.5.4.99

- Sales now shows only the seven Strife sheet parts with stock in your bags, retainer storage or market listings under Items left.

## 0.5.4.98

- With Strife enabled, expand Items left in Sales to see submarine parts in your bags, retainer storage and market listings for the current character. Refresh at a summoning bell to update retainer counts.

## 0.5.4.97

- Sales tab: with retainers on more than one character, a Character filter and a Per character table split sales by character. Each retainer is linked to its character when that character is logged in.

## 0.5.4.96

- Fixed: the venture cycle could stop with "The venture Assign button is not enabled" when the confirmation window opened before its button was ready; it now waits for the button.

## 0.5.4.95

- After listing an item or selling one to the NPC, automation continues after 250 ms instead of 1 second.

## 0.5.4.94

- Venture cycles advance as soon as the clicked window closes instead of waiting 700 ms per step, and retainer dialogue is clicked through faster.

## 0.5.4.93

- The melded-item materia warning while pricing now only applies to equipment, so listing materia or other stacks can no longer trigger it.

## 0.5.4.92

- The Grand Company seal turn-in skips an item the game will not take (it declines the game's question and moves on) instead of stopping, and saved gear-set items are recognised even when they are the crafted version.

## 0.5.4.91

- The Sales custom range now uses the time zone offset of the chosen days, so around daylight-saving changes a sale just after midnight is counted on the right day.

## 0.5.4.90

- Retainer greeting and farewell dialogue clicks wait 250 ms instead of 500 ms, so each retainer visit is a little faster.

## 0.5.4.89

- The Grand Company turn-in ends with a summary of the items and seals handed in and your seal total against the cap.
- The Sales tab has a Custom range period with From and To dates.
- The Gil and Average per unit columns on the Sales tab have tooltips explaining after-tax and before-tax.
- A Recent results list under the status box keeps the last few finished or failed operations visible.

## 0.5.4.88

- The Grand Company turn-in has a Stop button on its tab, beside the guide at your Personnel Officer and in the shared status bar.

## 0.5.4.87

- Travel and turn in seals now talks to your Personnel Officer, picks Supply and Provisioning Missions and opens the Expert Delivery tab for you, then hands in items until your seal cap.

## 0.5.4.86

- The Sales tab's Profit section has a Reset costs to defaults button, and its Total row now shows total units, cost and profit in the right columns.
- The Grand Company tab and a guide box beside your Personnel Officer have a Travel and turn in seals button. It travels to the officer, guides you to Expert Delivery, then hands in items and stops at your seal cap (up to 300 over).

## 0.5.4.85

- The Sales tab has a collapsible Profit section: gil received minus an editable cost per unit (defaults from the Strife sheet) for each item sold.

## 0.5.4.84

- The Grand Company tab shows whether Lifestream and vnavmesh are enabled.

## 0.5.4.83

- The Grand Company tab can flag your Personnel Officer on the map, or travel there with Lifestream and vnavmesh.

## 0.5.4.82

- The Grand Company tab shows your Grand Company and company seals.

## 0.5.4.81

- Strife: during an automation run each retainer's sale history is read once, and the window closes as soon as its data arrives.
- Items held for review are remembered for the rest of the run, so later retainers do not price-check them again.
- Submarines: new option to show the submarines of all your characters, with time left or voyage complete.

## 0.5.4.80

- Submarine redeploy advances as soon as the clicked window closes, reducing pauses between steps.

## 0.5.4.79

- Grand Company turn-ins are faster: items are selected straight from the list and **Deliver** is pressed as soon as it is ready.
- New **Also confirm high-quality items** option beside **Hand in all eligible items** answers the game's high-quality trade question. Off by default; any other question still stops the run.

## 0.5.4.78

- Grand Company turn-ins: **Hand in all eligible items** now presses **Deliver** in the reward window instead of stopping when it opens.

## 0.5.4.77

- Sales: **Check against Universalis** compares the last 30 days of recorded sales with Universalis sale history and finds sales recorded more than once, for example the same purchase under two retainers. Review the list and confirm before they are removed.

## 0.5.4.76

- Grand Company turn-ins: **Hand in all eligible items** no longer skips every item as "not available for turn-in". Items on Exceptions, Don't vendor or in saved gear sets are still skipped one by one.

## 0.5.4.75

- Expert Delivery: fixed the hand-in box reporting no eligible items while the list had some. If an item is skipped, the box now says why.

## 0.5.4.74

- Retainer sell moved into the Lists tab group.

## 0.5.4.73

- Grand Company turn-ins: removed the minimum seals setting; every eligible item is shown and handed in.

## 0.5.4.72

- Setup has two new pages: tooltips and item markers, and notifications and behaviour.
- Setup offers the Company Chest supply option when Submarines is shown.

## 0.5.4.71

- The setup is shown once to everyone, including existing users. Skipping or closing it changes nothing; reopen it under Settings, Setup.
- Setup now explains every optional tab, and has new pages for the retainer shortcut buttons, the unsold-listing reminder and crystal listing.

## 0.5.4.70

- Grand Company: a checkbox on the Expert Delivery window hands in all eligible inventory gear one item at a time. Gear sets, Exceptions and Don't vendor items are kept; hold Shift to stop. It starts unticked, and can be hidden in Settings.

## 0.5.4.69

- Fixed some sales being recorded twice after their Sale History was read; repeats are removed the next time that retainer's history is read.
- A failed settings save no longer stops a run; it is retried a few seconds later.
- The progress line shows when a retainer's sale history is being checked.

## 0.5.4.68

- Strife: automation, all-retainer runs and the submarine part buttons now read each retainer's Sale History first.
- Sales are read from the data the game receives for Sale History (exact time to the second, buyer and gil received).
- Strife: sales the plugin detected itself show as pending and are not counted until Sale History confirms them.

## 0.5.4.67

- Sales: fixed sales being counted twice after opening a retainer's Sale History window.
- Sales: existing duplicate entries are removed once when this update loads (your settings are backed up first), so totals will be lower.

## 0.5.4.66

- Setup wizard: explains how to keep items from being sold (right-click Add to exceptions, or the Exceptions tab).
- Setup wizard: new step to choose which extra tabs to show (Ventures, Submarines, Desynthesis, Sniper).
- Setup wizard: the retainer step is replaced by a short How to start guide.

## 0.5.4.65

- New **Market** tab group: Price lookup, Listings dashboard, Existing listings, Sales and Universalis lookup. Optional tabs keep their show/hide settings.

## 0.5.4.64

- The tabs are grouped: **Lists** (Don't market, Don't reprice, Strife), **Ventures & Subs** (Ventures, Submarines, Grand Company) and **Settings** (Settings, Profiles, Status, Help, Setup). Each tab keeps its own show/hide setting.
- New users get a short setup: price source, pricing rule, minimum price and Strife retainers. Run it again from Settings > Setup.
- The status panel shows a progress bar and a **Stop** button for whatever is running, including multi-character runs and submarines. The Status tab shows the current step and the last failure.
- Exceptions, Don't market and Don't reprice have a search box and sortable columns. Sales and the Listings dashboard sort by column, and the dashboard has a search box.
- The window reopens on the last tab you used.

## 0.5.4.63

- When the lowest competitor is at 1 gil, new and existing listings offer vendor review if an NPC pays at least 1 gil. Your current asking price does not affect the offer. Items on the Don't vendor list stay protected.

## 0.5.4.62

- Fixed the automation banner getting stuck on Updating existing listings after the run finished.

## 0.5.4.61

- Enable Grand Company seal turn-ins under Settings > Visible tabs to review inventory gear at the Expert Delivery officer and filter by minimum seals.
- A collapsed Retainer Pricer window expands when desynthesis needs a decision about a missing buff.

## 0.5.4.60

- Submarines: when a redeploy stops because there are not enough ceruleum tanks (or no more voyages may embark), the voyage report and control panel are now closed for you before it stops.

## 0.5.4.59

- **Show Ventures tab** controls the Ventures tab and manual Start venture cycle buttons.
- **Show undercuts** controls the Listings dashboard. Its configured auto-refresh continues while hidden.
- Removed the separate Undercut notifier tab and its Echo alerts.

## 0.5.4.58

- Use **Update submarine part listings** on the Strife tab to reprice eligible parts on the current retainer.
- **List eligible submarine parts** now checks the current retainer's storage if your bags have no eligible parts when the run starts.
- New Strife lists include Buergergeld, Indiecompany, Oizini, and Pfanessi.

## 0.5.4.57

- The Strife tab now has a List eligible submarine parts button. It lists only carried submarine parts on the current retainer and applies your exclusions, pricing rules, and Strife stock limits.

## 0.5.4.56

- Submarines tab: hover over a route (such as JORZ) to see the sea and each sector's name, or over a build (such as SSUC) to see each part's class. Sector names show after the next workshop visit.

## 0.5.4.55

- Submarines: notifications when a voyage is back (on by default, in settings), for every character whose submarines Retainer Pricer has seen; the saved state now also refreshes in the workshop with the window closed.
- Submarines: "Unlock" now sends up to 5 unlocking sectors on one sea per voyage, in the shortest order, dropping the least important ones until the route fits the submersible's range.
- Submarines: LevelUp route search is faster.
- Multi-character runs: new "Also redeploy submarines on each character" option (off by default). It runs Redeploy submarines after the retainer steps when a saved submersible is back or none are known yet.
## 0.5.4.54

- Route plans: Export copies the selected plan to the clipboard as text you can share; Import from clipboard adds a shared plan (renamed if the name is taken).

## 0.5.4.53

- Submarines tab: new "LevelUp" choice per submersible. Each voyage takes the route of up to 5 unlocked sectors within its range and rank with the most EXP per minute (base sector EXP; the retrieval bonus is not counted). If no route fits, it redeploys on the same route.

## 0.5.4.52

- Submarines tab: two more choices per submersible. "Finalize only" collects a finished voyage and leaves it docked (no repair, no new voyage). "Unlock" sends it to one sector per voyage that unlocks something new: submersible slots first, then the next sea, then the rest, skipping sectors above its rank; with nothing left it redeploys on the same route.

## 0.5.4.51

- Submarines tab: a deployables table shows each submersible's name, rank with progress to the next rank, build (S/U/W/C/Y, + for modified parts), route and time until its voyage returns. It is saved per character, so the last known state also shows outside the workshop. A submersible that needs repair is shown in red.
- Submarines tab: route plans. Make named routes of up to 5 sectors on one sea, then set a submersible to "Use plan" in the table. When Redeploy submarines reaches it and its last route differs, it is sent on the plan's route instead of the same route; a locked or out-of-range sector stops the run without sending anything.

## 0.5.4.50

- Holding Shift now also stops Update existing listings when you start it on its own (with "Shift stops automation" on).

## 0.5.4.49

- Sales tab: each row in the Per item table has a Reset button that removes every recorded sale of that item (after a confirmation).

## 0.5.4.48

- New reminder for listings that have not sold: after 7 days (adjustable, or off, in settings) a popup lists them with Keep (another 7 days), Withdraw (takes the item back during the next Update existing listings run so you can list it again), and Skip this item (remembered). Reprice runs Update existing listings. Counting starts from the first retainer visit after this update.

## 0.5.4.47

- The status box keeps the result of Retainer sales, ventures, desynthesis or automation after they finish, instead of the older red pricing message (such as the 20-slots stop) coming back.

## 0.5.4.46

- The listing run no longer stops early with "all 20 listing slots filled" when the retainer's inventory shows free slots. It re-checks a few times first, and the log records the slot count it saw.

## 0.5.4.45

- Review pending prices: under the history median there is now an expandable list of the sales it was taken from (date, time and price), so you can see why a price is held.

## 0.5.4.44

- Sales tab: opening a retainer's Sale History window in the game (Summoning Bell, retainer, View sale history) now imports its sales. Sales the plugin already inferred get the real time, buyer and gil received, and sales it missed are added.
- Sales tab: new Buyer column in the Individual sales table.

## 0.5.4.43

- Sales tab: a sale the game announced in chat that had no retainer is now named when its retainer is read, and reading a retainer no longer records the same sale a second time.
- Sales tab: typing in the Individual sales filter now shows the sales, units and gil for that filter in the chosen period, next to the filter.

## 0.5.4.42

- Last automation run: new expandable "Item details" table showing each item listed, repriced or sold to an NPC, with quantity and old → new price, the total value newly listed, and a Copy button.

## 0.5.4.41

- Visible tabs: new "Show Sales" toggle (on by default).
- "Start listing items also lists crystals" is now on by default for new setups.

## 0.5.4.40

- Sales tab: new Retainer filter next to Period to show one retainer's sales.
- Sales tab: new "This session" period: sales detected since you last logged in, including offline sales found on your first retainer visit.
- Sales tab: a sale from the game's sale message that could not be tied to a retainer is assigned to the right retainer, with its listed price, once automation visits that retainer.

## 0.5.4.39

- Sales tab: sales made while you are online are recorded straight from the game's "…have sold for … gil (after fees)" message.
- Sales tab: offline sales are no longer lost when the game shows the retainer's new gil only on a later visit in the same run.

## 0.5.4.38

- Server info bar: the RP entry keeps a fixed width; scanning is shown only in its tooltip, so no wide gap is left behind.

## 0.5.4.37

- Sales tab: sales are no longer missed when the plugin relists the same item and quantity during a visit, or when a retainer has listings to reprice. Each retainer's first visit only records its listings and gil, so sales show up from the next visit.

## 0.5.4.36

- New Sales tab: sales are recorded when a retainer is visited, with gil earned after tax per retainer and per item, and a list of individual sales (item, quantity, price, retainer). A sale counts when a listing is gone and the retainer's gil rose by its value. History starts from this version.

## 0.5.4.35

- Listing on all retainers: the run now stops once every carried item has reached its Strife maximum or listing cap, instead of opening each remaining retainer only to skip everything.
- The all-retainer refresh before listing now only runs when you carry a Strife submarine part or an item with a listing cap.

## 0.5.4.34

- Strife: submarine parts use your own price scope again (world, Data Center or Region). When a Strife retainer is cheapest within that scope, the price matches it; otherwise your normal pricing rule applies.

## 0.5.4.33

- Strife: with Strife pricing on, submarine parts always check Universalis prices for your Data Center. When a Strife retainer is cheapest, the price matches it; otherwise the part is listed 1 gil below the lowest listing on your home world.

## 0.5.4.32

- Strife: with Strife pricing on, submarine parts match the price when a Strife retainer is cheapest, and undercut by 1 gil when anyone else is cheaper, whatever your pricing rule is.

## 0.5.4.31

- Strife: retainers on the Strife list still match each other's prices, but when someone else is cheaper your normal pricing rule now undercuts them. Strife retainers are recognised from your saved retainers and from seller names in Universalis data.

## 0.5.4.30

- Strife: submarine parts are now limited to 5 listed across your own retainers, without asking. Parts already at 5 are skipped, and fewer than 5 are topped up to 5. Retainers of your other characters no longer count toward the 5.

## 0.5.4.29

- Start listing items can now list crystals, shards and clusters (off by default; turn it on in Settings). You choose how many of each to keep (default 2,000), the size of each listing (default 500) and the most listings per crystal per run (default 2); you can also set a different keep amount for one crystal. Crystals are listed after your other items.

## 0.5.4.28

- Price lookup: set a maximum number of one item that may be listed across all your retainers (for example submarine parts). Manual, batch and automatic runs skip the item once it is reached, counting listings already up; existing listings still update. With a limit set, automatic runs refresh every retainer's listings first so the count is accurate.

## 0.5.4.27

- Price lookup: lock a single item to World, Data Center or Region pricing, with a scrollable list of locked items. Other items keep your global scope.
- Approved vendor sales that time out are now retried once automatically.

## 0.5.4.26

- Strife tab: the default retainer list was extended.

## 0.5.4.25

- New Strife tab (shown while Strife is on): tick your retainers to match the lowest price, add names by hand, and refresh listed counts. The Settings page only keeps the Strife toggle.

## 0.5.4.24

- Strife pricing is now off by default (existing settings are switched off once); tick it in Settings to use it.

## 0.5.4.23

- Strife: with the setting on, listing across all retainers first refreshes every retainer's listing snapshot, and listing a submarine part you already have 5 or more of listed asks to skip or continue.

## 0.5.4.22

- Strife pricing: a new setting lets listed retainers (editable list, cyan in Settings) always match the lowest listing instead of undercutting.

## 0.5.4.21

- Offer Sell to NPC in price review when a 1-gil competitor blocks undercutting and the NPC pays more.

## 0.5.4.20

- Repricing refreshes saved asking prices in the Listings dashboard, including when listings are already at target.

## 0.5.4.19

- Marketboard ROI pauses during automation and resumes when the run ends.

## 0.5.4.17

- Review NQ prices against cheaper live HQ offers, including when pricing from NQ sale history or keeping the current asking price.

## 0.5.4.16

- On World pricing scope, Review undercuts and the undercut alerts now prefer a recent live marketboard check made by automation (up to 6 hours old) over Universalis data, so a wrong Universalis quote no longer lists an item as undercut.

## 0.5.4.15

- Automatic single-item listings and unchanged update rows now also hold a normal-quality item for review when its price would sit above the cheapest high-quality listing.
- The Notify when retainer ventures are ready outside duties option is on by default again, and is switched back on once for existing settings.

## 0.5.4.14

- Undercut checks and the Listings dashboard refresh now pause while automation, pricing or another retainer run is active, and resume afterwards.

## 0.5.4.13

- Added an opt-in popup that lists retainers with completed ventures when outside duties.
- The Visible tabs section in Settings can now be collapsed.

## 0.5.4.12

- Review undercuts uses the pricing scope in Settings. Undercut listings appear first with a red highlight.
- Dashboard auto-refresh is enabled by default while open. Choose an interval from 1 to 30 minutes or switch to manual review.

## 0.5.4.11

- Added Price lookup to marketable inventory items and a Listings dashboard with on-demand undercut review.

## 0.5.4.10

- A normal-quality item that would be priced above the cheapest high-quality listing of the same item is now held for review. Keep the price, or use the new button to price it by your rule on the cheapest HQ listing.

## 0.5.4.9

- Added an optional Company Chest supply toggle for submersibles and airships. Borrow missing Magitek Repair Materials and Ceruleum Tanks and return unused supplies to their original tabs.

## 0.5.4.8

- Show when no Company Chest is detected during a repair material or Ceruleum Tank shortage.

## 0.5.4.7

- Fixed automatic airship repairs when Airships is enabled in Submarines automation.

## 0.5.4.6

- Submersibles and airships now respect the limit of 4 voyages out at once: finished voyages are still collected, but nothing more is sent out at the limit. Submersibles go first.

## 0.5.4.5

- Auto Desynthesis is now on by default for new users. It only runs when an item on your desynthesis list is carried; existing settings are unchanged.
- Multi-character runs can now finish by logging into a chosen character, or the one you started on. Off by default.

## 0.5.4.4

- Airships whose parts cannot be read are now redeployed without a repair check instead of stopping the run, and the Submarines list no longer shows airships as submersibles after a stopped run.
- Magitek Repair Materials and Grade 6 Dark Matter are now added to Exceptions once, so they are kept for repairs instead of being listed or sold. Remove them there if you want to sell them.

## 0.5.4.3

- Added Include airships to the Submarines tab, off by default: after the submersibles, airships are collected, repaired and redeployed the same way.
- Every retainer NPC sale run now reports the number of stacks sold and the gil made in chat.

## 0.5.4.2

- The Amber option and Amber's workshop destination are now only shown to characters in the Amber free company.

## 0.5.4.1

- The Amber path is now only used by characters in the Amber free company. Others fall back to their own free company estate in multi-character runs, and submarine travel tells them instead of walking a path that does not fit.

## 0.5.4

- Multi-character destinations: Free company workshop is now Amber's workshop, and Free company estate is new for a bell outside your free company house. Fallbacks go Amber's workshop, free company estate, own estate, then Limsa Lominsa.
- Multi-character travel now walks to a bell the same reliable way as to doors, and uses it from a little further away.

## 0.5.3.9

- Inside the house, travel now walks the last stretch to the additional chambers door if the Amber path stops short, and uses the voyage control panel from as far away as it walks to it.

## 0.5.3.8

- Workshop travel now opens the house entrance when the Amber path or a Lifestream path ends in front of it, instead of stopping there.

## 0.5.3.7

- Added an Amber option to workshop travel: characters in the Amber free company use a built-in path to its house and workshop, with nothing to register in Lifestream.

## 0.5.3.6

- Workshop travel now always lets Lifestream walk your registered house paths first, also when you start on your own plot, and opens each door once you reach it.
- Travelling to the workshop for submarines is now an option, off by default. Turn on Travel to the workshop after registering your free company house paths in Lifestream; otherwise start next to the voyage control panel.

## 0.5.3.5

- Workshop travel now asks Lifestream for the workshop, so a house path registered in Lifestream is used to walk in; Retainer Pricer then opens the doors, answers the entrance prompt and picks the workshop from where Lifestream stops.

## 0.5.3.4

- Workshop travel now finds a walkable spot in front of the house entrance, so it walks up to the door instead of failing to find a path.

## 0.5.3.3

- Workshop travel now finds your free company house door after the teleport, instead of giving up at the estate's aetheryte.

## 0.5.3.2

- Workshop travel now walks to the house door: it aims at the nearest walkable spot instead of the door itself, and gives up with a reason if the character does not move.

## 0.5.3.1

- Multi-character workshop travel uses the same door walking.
- Submarines now walks you into your free company workshop itself, so no Lifestream house path is needed, and it no longer teleports when you are already at your free company house.

## 0.5.3

- Submarines now checks for free inventory space before collecting a finished voyage, and tells you when your inventory is full.

## 0.5.2

- Submarines: the trip to the workshop no longer stops at the loading screen, and a lost submersible selection after finalizing is retried.
- A sequence now ends by selling your whitelisted items to the NPC and reports the gil made. Turn it off in Automation if you prefer.
- Salvaged and Extravagant Salvaged accessories are now on the retainer sale whitelist by default; remove any you want to keep.
- Redeploy submarines also appears at the top beside the multi-character button while Show Submarines is enabled.

## 0.5.1.103

- Redeploy submarines now travels to your free company workshop and walks to the voyage control panel when you are not already there.
- Cutscenes during a submarine run are now skipped.

## 0.5.1.102

- The Submarines tab now asks you to disable AutoRetainer, and will not run while it is enabled.

## 0.5.1.101

- Added an optional Submarines tab (off by default; enable Show Submarines): at the voyage control panel it collects finished submersible voyages and redeploys them, and idle ones from their previous voyage log, on the same route. Parts at 0% are repaired first; without enough repair materials you are asked to skip that submersible or continue anyway.

## 0.5.1.100

- Multi-character travel can now go to your free company workshop.
- If the workshop has no reachable bell, travel tries your private estate and then Limsa Lominsa; an estate destination falls back to Limsa Lominsa.

## 0.5.1.99

- The multi-character Start button is now **Run multi char sequence**, and also appears at the top beside Retainer sales while multi-character runs are enabled.
- **Start batch selling only** at the top is now hidden when Show Batch selling is turned off.

## 0.5.1.98

- Added Auto Desynthesis in Automation, off by default: after the venture steps and before listing, it leaves the bell, desynthesizes your listed items and opens the same bell again.
- Multi-character runs now show whether Lifestream is enabled, in green or red.

## 0.5.1.97

- An item you skip during a run is no longer offered again on each following retainer. It is asked about again on your next run.

## 0.5.1.96

- With three or fewer competing listings, a price over 200% of recent sales is now held for review before listing or raising it. Without enough sales to compare, prices of 100,000 gil or more are held.
- Sale history now comes from the marketboard itself, with Universalis used only when the game sends none.

## 0.5.1.95

- Multi-character travel now walks to any bell visible nearby before teleporting, not only one within 30 yalms.
- Venture cycles now skip a retainer with no class assigned instead of stopping the whole run.
- Multi-character travel can go to your own estate.
- Multi-character travel now shows and logs what it is doing, so a stalled trip can be diagnosed.

## 0.5.1.94

- Added optional multi-character runs through Lifestream, off by default: tick your characters and each one is logged into, uses the summoning bell in reach and runs your automation steps.
- Multi-character runs can optionally walk to a nearby bell, or teleport to one in Ul'dah, Gridania or Limsa Lominsa when there is none.

## 0.5.1.93

- New listings now wait and retry up to three times when the game rejects a marketboard request, instead of skipping the item straight away.
- The below-NPC value check now counts market tax, so prices that net no more than selling to the NPC are held for review.

## 0.5.1.92

- Desynthesis now waits for Bacon Broth or Tinker's Calm to become usable, for example right after choosing Continue without a buff, instead of wasting the first attempt.

## 0.5.1.91

- Desynthesis now waits until you stand still before using Bacon Broth or Tinker's Calm, so movement no longer wastes the attempt.
- If a buff item is not used, desynthesis now tries again, up to three times, before asking what to do.

## 0.5.1.90

- Added an optional Renew Tinker's Calm when it runs out setting for long desynthesis runs.
- Interrupted teleports during TT card selling and the Modern Vocation purchase are now retried.
- Unexpected errors now also stop TT card selling and the Modern Vocation purchase.

## 0.5.1.89

- When another food buff is active, desynthesis can now replace it with Bacon Broth, continue without it, or stop.

## 0.5.1.88

- Desynthesis has a new Use Tinker's Calm option, which can be combined with Bacon Broth. It is used once per run, HQ before NQ.

## 0.5.1.87

- Settings and Help now always show a wider scrollbar. Long automation summaries scroll separately so the tabs stay accessible.

## 0.5.1.86

- Tabs now support mouse-wheel scrolling and show a vertical scrollbar when their contents exceed the available space.

## 0.5.1.85

- The Auto update ETA is more accurate: it now counts retainers finished in the new-listing pass, ignores time spent waiting for your price decisions, and scales by each retainer's listings.
- The plugin version now shows at the top of the ? tab.
- Universalis requests now identify the real plugin version.

## 0.5.1.84

- Added a safety check for the retainer sale action: it is only used when the game code it depends on is verified, and it works as before on the current game version.
- Feedback waits 60 seconds between notes, and the help text and README explain that notes are sent through a Google relay.
- Fixed garbled separator and ellipsis characters in the Undercut notifier and Desynthesis status text.
- Failed Sniper one-gil lookups, undercut checks and vnavmesh stops are now written to the log.

## 0.5.1.83

- Automation clears earlier price lookup failures from the run summary when a later lookup for the same item, quality, and pricing scope succeeds.

## 0.5.1.82

- If the live marketboard rejects a listing comparison twice, the final retry waits 1 second. Successful comparisons keep their existing timing.

## 0.5.1.81

- Automation waits 950 ms before retrying an unopened sale window.

## 0.5.1.80

- Automation retries an unopened sale window after 750 ms instead of 3 seconds.

## 0.5.1.79

- Automation moves to the next inventory item sooner after confirming a listing.

## 0.5.1.78

- Automatically expand Retainer Pricer when pending price reviews or pricing confirmations require your input, so prompts remain visible when the window was minimized.

## 0.5.1.77

- Fixed live marketboard pricing incorrectly skipping cheaper ordinary listings as mannequin offers. Only set-only offers are excluded from live comparisons.
- Applied the same correction to marketboard ROI overlays.

## 0.5.1.76

- Added detailed pricing diagnostics when listing-selector debugging is enabled, showing each market row, exclusion reason and selected price.
- Corrected live marketboard pricing status messages that incorrectly named Universalis.

## 0.5.1.75

- Batch listing and repricing collect pending price decisions into one scrollable panel per retainer, with editable prices, multiple selection, and a shared skip action.
- Added an end-of-run automation summary with phase timings, cache hits, listing/repricing totals, skipped-item reasons, and stopped-run details.

## 0.5.1.74

- Reuse completed price checks for repeated items of the same quality throughout one automation run, including the new-listing and repricing passes. Each new run starts fresh.

## 0.5.1.73

- Existing listings that need sale-history approval only prompt when the history median is below the current asking price. If the median is missing or at or above the asking price, the current price is kept.

## 0.5.1.72

- Desynthesis preserves an active food buff and asks whether to continue without Bacon Broth. If Bacon Broth use fails, the same prompt lets you continue or stop.

## 0.5.1.71

- Extended pricing sale history to 45 days. Sale-history approval applies only when pricing falls back to history because no eligible same-quality competitor exists.

## 0.5.1.70

- Skip retainers with no items for sale during repricing, and skip retainers with all 20 market slots filled during new listing runs.

## 0.5.1.69

- Automatic World pricing checks live marketboard listings for both new and existing listings, falling back to Universalis home-world sales history only when no same-quality competitors exist.
- Replaced the game-history fallback. Three recent matching-quality sales are still required; insufficient, unavailable or unusual history pauses for price approval or skip.

## 0.5.1.68

- World repricing uses recent matching-quality sales history when no competing listings are available.
- Require at least three matching-quality sales in the last 30 days for automatic history pricing. Otherwise, approve/edit a price or skip in a popup.
- Ask before using history containing sales below 25% or above 5x its median, or submitting a price outside those bounds. Existing price protections still apply.
- Added Show automation list in Visible tabs, disabled by default. Hiding the tab preserves automation settings.

## 0.5.1.67

- Retry rejected live market comparisons after half a second, up to two retries per listing. Failed lookups leave prices unchanged.
- Added Update existing listings beside Start listing items in the Markets window.
- Show Desynthesis list now also controls the top Run Desynthesis button. Added Show don't market, enabled by default, alongside the other visibility settings.

## 0.5.1.66

- Fixed World repricing waiting for an old marketboard flag before clicking Compare prices. Live quotes wait for complete matching results.
- Grouped tab visibility settings in a separate section. Show sniper controls Sniper, Sniper results and Buy list together; Sniper and Desynthesis are hidden by default, while Debug status is shown. Visibility choices are saved.

## 0.5.1.65

- World pricing now uses live home-world marketboard listings when updating existing listings, including Auto update. Your own retainers are excluded; Data Center and Region continue using Universalis.
- Added a Don't market list and item right-click option to skip new listings and batch selling while allowing whitelisted NPC sales. Exceptions, saved gearsets and Don't vendor remain protected.
- Desynthesis now waits for the Bacon Broth buff after requesting food, even if the game returns a negative item-use result, then continues the same run.

## 0.5.1.64

- Reduced the stable armoury-transfer wait to 1.5 seconds while preserving transfer verification.
- Removed extra one-second pauses after successful desynthesis and materia handling, and made readiness checks more responsive.

## 0.5.1.63

- Use the game's Return to Inventory action for listed armoury items before desynthesis.
- Preserve item protections and the two-second stable-transfer check.

## 0.5.1.62

- Require armoury transfers to remain stable for two seconds, with no matching pending inventory operation, before desynthesis.
- Reset the wait if the item returns to the armoury chest; items already in inventory keep their existing timing.

## 0.5.1.61

- Wait three seconds after a verified armoury-to-inventory transfer before selecting the item for desynthesis.
- Retained detailed inventory and desynthesis result diagnostics for failed attempts.

## 0.5.1.60

- Added selected inventory slot and desynthesis result details to diagnostics when confirmation closes without consuming the item.

## 0.5.1.59

- Wait for action readiness before desynthesis confirmation and retry unaccepted confirmations only while the same verified dialog remains open.
- Added clearer armoury transfer and desynthesis-start diagnostics.

## 0.5.1.58

- Fixed the unique/untradeable desynthesis checkbox appearing checked while the Desynthesize button remained disabled.

## 0.5.1.57

- Added an Automatically run the full sequence checkbox at the bottom right of the game retainer picker, linked to the Automation setting.

## 0.5.1.56

- Check the unique/untradeable desynthesis warning using the native checkbox state change before confirming the verified item.

## 0.5.1.55

- Finish the new-item listing pass at the retainer picker once no eligible carried items remain, so automation can advance without visiting empty retainers.

## 0.5.1.54

- Wait for the desynthesis confirmation dialog, verify the carried item, and acknowledge its item warning before confirming.
- Add detailed desynthesis preparation and confirmation diagnostics instead of reporting a cast before confirmation.

## 0.5.1.53

- Include listed armoury-chest items in desynthesis: move each eligible item into inventory first, skipping Exceptions and saved gearsets, including HQ gear.

## 0.5.1.52

- Keep verified repriced values and refresh all unsold rows after an NPC sale, including earlier price-drop reviews.
- Resume the correct review cursor after vendoring and record detailed listing-refresh mismatches in the log.

## 0.5.1.51

- Keep approved NPC-sale departure state for the whole retainer visit, including remaining listings, and restore it when choosing Quit.

## 0.5.1.50

- Handle the exact retainer buyback prompt across modal instances after an approved NPC sale, with departure diagnostics.
- Ask before Auto list sells stacks over 50; choose a listing size and total quantity to sell, keep the stack whole, or stop.
- Add a remembered “don’t split and don’t ask again” choice, reversible in Settings.

## 0.5.1.49

- Recognise the exact 40-Venture Modern Vocation confirmation when its item name wraps onto another line.

## 0.5.1.48

- Confirm the retainer buyback warning after an approved vendor sale so automation can return to the retainer picker.
- Fix the Yes button at the 40-Venture Modern Vocation purchase confirmation.

## 0.5.1.47

- Add an optional blue fill for desynthesis-listed items in carried bags, chocobo saddlebags and armoury chest.

## 0.5.1.46

- Fix “Vendor item instead” getting stuck after opening a listed item’s withdrawal menu when the game offers “Retrieve from Retainer”.

## 0.5.1.45

- Show the vnavmesh requirement green when enabled, or red when missing/disabled, for TT card sales and Modern Vocation trips.

## 0.5.1.44

- Mark marketable, unbound armoury items green, with a Settings toggle. Red saved-gearset markers take priority.
- Show a popup when vnavmesh is missing or disabled before a Modern Vocation trip.
- Add a manual Modern Vocation purchase trip in Automation, with Start/Stop. Requires vnavmesh, Limsa Lominsa teleport, English NPC menus and 40 Ventures; buys one copy without changing retainer jobs.

## 0.5.1.43

- Collect rewards and reassign ventures during the same retainer visit when both actions or the full sequence are enabled, avoiding a second venture pass.

## 0.5.1.42

- Handle the retainer buyback warning when automated pricing or ventures dismisses a retainer after NPC sales.
- Read the withdrawal option from the context menu list instead of assuming a fixed text offset; include observed menu labels when waiting.
- Fill saved-gearset armoury markers with translucent red.
- Add Retainer sales beside Run Desynthesis and group Price lookup, Existing listings and Universalis lookup together.

## 0.5.1.41

- Continue automation after an approved NPC sale, refreshing remaining listing slots before repricing.
- Add an optional red armoury-chest marker for items referenced by saved gearsets.

## 0.5.1.40

- Pause new-item and batch listings for review when the proposed price is below NPC sale value, including automatic single-item listings. Offer Approve, Skip, or Vendor instead before submitting the market listing.

## 0.5.1.39

- Keep the materia listing warning’s Don’t ask again choice for the entire current listing sequence across all retainers. Reset it when starting a new run.

## 0.5.1.38

- Remember new-item price rejections across all retainers for the current listing run, avoiding repeat checks for 1-gil undercuts and prices below your minimum. Track NQ/HQ separately and recheck on a new run.

## 0.5.1.37

- Add named settings profiles with automatic saving, create/switch/rename/delete controls, and profile import/export.
- Make Shift stop standalone venture cycles as well as full sequences, including venture and dialogue windows.
- Wait for the withdrawal context menu before selecting Return Items to Inventory for an approved NPC sale.
- Wait for Extract/Retrieve Materia menus during desynthesis instead of requiring a second start attempt.

## 0.5.1.36

- Run the full sequence in this order: collect venture rewards, reassign ventures, list new items, then update existing listings. The manual Auto update button uses the same order.

## 0.5.1.35

- Improve disable/update cleanup: stop callbacks first, attempt remaining cleanup after an error, and ignore repeated shutdown calls.
- Add review choices when lowering an existing listing below NPC sale value: approve, vendor instead, or skip. Vendor verifies the returned stack and stops afterward to refresh listing slots.

## 0.5.1.34

- Add an enabled-by-default option to stop the current automation run by holding Shift while a retainer menu is open. Automatic runs remain stopped for that bell visit; saved settings are unchanged.

## 0.5.1.33

- Fix an unload error during plugin updates.
- Add individual automatic collection, repricing, listing and reassignment steps; full sequence overrides individual choices.
- Skip venture visits while live timers show retainers are still away.
- Extract materia from 100%-spiritbond items before desynthesis.
- Fix Triple Triad card sale confirmation using the native Sell button.
- Enable listing-selector diagnostics by default for new settings.

## 0.5.1.32

- Ask before raising existing listing prices, with optional remembered Yes/No choices and a Settings reset.
- Add optional detailed automatic listing-selector logs to investigate failed first attempts and successful retries without changing listing behavior.

## 0.5.1.31

- Show the corresponding class/job icon beside each saved gearset in item tooltips.

## 0.5.1.30

- Add optional Auto sell TT cards after a full sequence, plus Run now: teleport to the Gold Saucer and navigate with vnavmesh to exchange registered duplicate cards. Unregistered cards and Exceptions are kept.
- Add an optional saved-gearset tooltip showing matching gearset numbers and names.
- Skip venture reward collection when every retainer has fresh cached data showing it is still away.
- Color Sniper, Sniper results and Buy list purple.
- Add separate Settings switches for Undercut notifier, Don't reprice, Batch selling and Retainer sell tabs, hidden by default. Hidden lists retain their rules; hidden notifier monitoring pauses.
- Let confirmed listings settle before opening the next item, and retry once if its sale window does not appear while the listing slots remain unchanged.

## 0.5.1.29

- Fix Yes - retrieve materia selecting the native inventory menu entry. Show a specific reason when retrieval cannot start.

## 0.5.1.28

- Ask before retrieving materia from each melded desynthesis item, with Retrieve, Skip and Stop choices. Approved retrieval waits for materia removal before desynthesis.

## 0.5.1.27

- Added Exclude my server to the Sniper results server filter.
- Enlarged the Results here button.

## 0.5.1.26

- Moved Sniper deals and deal search into a separate Sniper results tab, linked by Results here.
- Added a results server filter and an optional customizable minimum estimated sales/day filter.
- Fit the results table to remaining window space.

## 0.5.1.25

- Selected-item Sniper scans now check current listings after loading selected-item price references and sales history, then continue live monitoring.

## 0.5.1.24

- Enable Skip 1-gil lookup for new and existing users once. Later changes to this setting remain saved.

## 0.5.1.23

- Coloured Ventures yellow, Desynthesis blue, and Automation red.

- Added optional Bacon Broth use before desynthesis, preferring HQ, with Continue/Stop choices when missing.
- Hide already-listed items from desynthesis inventory captures.
- Include the exact item and inventory slot in market-listing opening and timeout messages.

## 0.5.1.22

- Changed Add to desynthesis list to light blue.
- Moved Run Desynthesis beside Start venture cycle.
- Added carried-inventory and chocobo-saddlebag pickers to the Desynthesis list.

## 0.5.1.21

- Added a saved desynthesis list, a grey inventory right-click entry, and a blue Run Desynthesis button.
- Desynthesis respects Exceptions and saved gear sets and skips collectables and melded items.

## 0.5.1.20

- Automatic listing now skips bound, untradeable, collectable, crested, and market-prohibited items before attempting to list them.

## 0.5.1.19

- Fixed automation restarting when opening a retainer and returning to the retainer list. Automatic runs now rearm only after leaving the bell interaction for four seconds.

## 0.5.1.18

- Added an Automation tab with separate Auto ventures and full-sequence toggles, both off by default. Full-sequence automation takes priority when both are enabled.
- Auto update now collects venture rewards, updates existing listings, lists eligible new items across retainers, then reassigns ventures. Manual pricing and listing controls remain separate.
- Added checks that prevent duplicate venture runs, stop subsequent passes after a failure or cancellation, and block automatic runs while the AutoRetainer plugin is loaded.

## 0.5.1.17

- Successful Sniper scans now appear as Complete in Status when failed batches and unresolved items are both zero.
- The minimum-profit filter now applies to 1-gil alerts too. Alerts without a known profit estimate remain hidden while this filter is enabled.

## 0.5.1.16

- Fixed data-center and regional pricing to use your home world's logical data center after the FFXIV hotfix.

## 0.5.1.15

- Added a gil symbol beside the RP server-bar entry.

## 0.5.1.14

- Added a Status tab with timestamped messages, a failures-only filter, and copy controls. Operation changes, listing failures and Universalis diagnostics are also written to Dalamud logs. History keeps the latest 300 messages for the current session.

- Successful auto-update summaries now show green with COMPLETE, even when unavailable retainers were skipped.

## 0.5.1.13

- Operation status now appears in a prominent colored panel with Copy status, including the plugin version and progress for troubleshooting.

## 0.5.1.12

- Shortened the marketboard ROI hover explanation to two lines. Sniper tooltips are unchanged.

## 0.5.1.11

- Settings now has separate visibility toggles for all four retainer and Markets menu shortcut buttons, enabled by default.

## 0.5.1.10

- Shifted retainer and Markets header shortcuts right while preserving space for close controls.
- Removed the redundant On-screen price check source selector.

- Marketboard ROI labels now sit inside Search Results, to the right of retainer names and before the scrollbar.

## 0.5.1.9

- Fixed marketboard ROI being hidden when the native loading flag remains set after results are displayed. Visible listing rows are checked directly.

- Added Retainer vendor items beside Start listing items in the Markets header, using the existing retainer-sales lists and protections. Shifted the picker header shortcuts slightly right.

- Hovering marketable items retries incomplete tooltip data at most once per minute per item while keeping available cached values visible. HQ data is only required for items that support HQ.

- Retainer sales skip items with no NPC selling price, including unsellable starter equipment, even when whitelisted or Universalis reports a low market price.

## 0.5.1.8

- Added Start listing items to the top-right of the retainer Markets window, using existing listing confirmations and protections.

- Moved Start venture cycle into the retainer menu header and added Update existing listings immediately to its left.

## 0.5.1.7

- Tooltip prices are orange with a gil symbol; sales/day amounts are orange without a symbol. Ages are gray below 7 days, yellow at 7 days, orange at 8–30 days, and red above 30 days.
- Added a yellow Start venture cycle shortcut to the top of the game retainer menu, beside the Venture heading.

## 0.5.1.5

- Venture readiness uses native retainer availability and the server clock; live venture timers take priority over old lookup snapshots. Tooltip explains live versus last-observed data.
- Marketboard ROI reads visible rows through the native list API and shows diagnostic status in Settings.

## 0.5.1.4

- Home prices now appear inside the native item tooltip instead of a separate panel.
- Tooltip prices, recent purchases and sales/day use one cached aggregate request per batch, with up to 50 items and a 90-minute local cache.
- Prefetches marketable items in loaded inventory, saddlebags and retainer inventory before hovering.

## 0.5.1.3

- Warns when Price Insight is loaded, since enabling both tooltip price displays may show duplicate panels.

- Optional marketboard ROI column follows visible search-result rows, comparing each offer against matching home-world HQ/NQ prices with configured fees.

- Optional item-tooltip panel shows home-world NQ/HQ listings, latest purchases, ages, and cached four-day sales/day. Enable Show home prices in item tooltips in Settings.

- Added Copy price beside the suggested lookup price, copying a plain gil amount without separators.

- Failed price lookups now offer Retry on the Retrieved price tab, preserving the item and HQ/NQ quality.

- Listing items with melded materia now pauses for a Proceed or Skip warning. Normal pricing does not match materia and may compare against unmelded items. Batch listing continues past skipped items. An optional Don't ask again during current listing checkbox suppresses further warnings after Proceed for that batch only.

## 0.5.1.2

- Retrieved price shows estimated ROI beside Cheapest and Home marketboard prices, based on resale on your home world with the configured Sniper fee assumptions. Hover ROI for its calculation.
- Sniper item selection now says Add item(s) to watch.

# Retainer Pricer changelog

## 0.5.1.1

- Search on Universalis from marketboard result menus now reads the selected listing's HQ/NQ flag, so an HQ offer retrieves matching HQ prices instead of defaulting to NQ.
- The selected listing index is checked against the loaded result count and item ID before its quality is used. Your configured Pricing scope still determines the lookup market.

## 0.5.1.0

- Added checkboxes to Buy list offers, with Select all offers and Clear selection. Totals cover selected whole stacks across all pages and show estimated purchase cost including assumed fees and estimated resale profit after tax. Unknown-profit offers are counted separately and excluded from the profit total; their purchase cost is included.
- Added Search this offer to Buy list right-click menus alongside the existing clipboard search. It copies the clicked item's name and searches its item ID directly. You must stand at a marketboard with its menu open and finish active pricing operations first. Searches use the current world; purchases remain manual.
- Updated the version series to 0.5.1.0.

- Adjusted Search on Universalis context-menu handling to recognize both Item Search and Search Results and read the active item from the search agent first. This targets the missing option reported in-game; runtime confirmation is still needed.

## 0.5.0.38

- Added Open buy list above Paste clipboard and search on the marketboard overlay. It opens Retainer Pricer directly on the Buy list tab.
- Buy list offers now have an X button beside their item name. X asks for confirmation and removes only that offer. Right-click Remove item from buy list remains immediate and also removes only that offer.
- Added Search on Universalis to context menus on marketboard result items. It opens Price lookup on Retrieved price and retrieves the selected item through the existing read-only lookup, using your Pricing scope settings. Purchases and listing prices are not changed.

## 0.5.0.37

- Remove item from buy list now removes only the clicked offer row. Other saved offers for the same item remain intact.
- Add to buy list continues to move all currently captured Sniper offers with that item name, preserving each offer's data. The item stays suppressed in Sniper while any of its rows remain in Buy list.

## 0.5.0.36

- Added a Paste clipboard and search button directly above the game's open Item Search marketboard menu. It follows the menu position and disappears when the menu closes; opening Buy list is no longer required.
- The button resolves an exact marketable item name from your clipboard and uses the existing marketboard search helper on your current world. It is disabled while pricing is busy. Invalid clipboard text displays an explanation. Purchases remain manual.

## 0.5.0.35

- Sniper and Buy list now place rows with known negative estimated profit or ROI at the bottom by default, before pagination. Unknown-history rows are not classified as losses.
- Clicking a column header still applies your selected ascending/descending sort. Headers support clearing the sort to restore the default loss-last order.
- Updated default table layouts so old saved sorts do not prevent the new default ordering from appearing.

## 0.5.0.34

- ROI now appears directly before Discount in Sniper and Buy list, with corrected sorting and default layouts.
- ROI is red below 0%, light green from 25% to under 100%, and green at 100% or more. Values from 0% to under 25% remain neutral. Tooltips explain the estimated return after configured fees and that actual resale can differ.
- Added Paste clipboard and search to Buy list item-name right-click menus. With a marketboard open and pricing idle, an exact marketable item name from the clipboard is resolved and searched using the existing game search helper. Use Copy item name first. Search uses the current world's marketboard; purchases remain manual.

## 0.5.0.33

- When Skip 1 gil lookup is enabled, live 1-gil alerts now require verified matching-quality history meeting your minimum sales before appearing. Failed verification remains pending for retry. With the option off, confirmed startup and live 1-gil alerts remain immediate.
- Added a sortable ROI column: estimated resale profit divided by purchase cost including assumed fees, expressed as a percentage. Unknown history shows a dash. Added Minimum ROI % under Scan options (0 = off), a display filter applying to all alert types without changing scanning.
- Increased retained Sniper results from 250 to 5,000 rows and added 100-row pages with Previous/Next controls. Filtering and sorting apply before pagination.
- Added Buy list immediately after Sniper. Right-click an item name in Sniper to move all currently captured rows with that name to Buy list, preserving their data. Items on Buy list are suppressed from Sniper until removed or cleared. Buy list is saved across restarts and uses the same data columns and pagination.
- Right-click a Buy list item to copy its name or remove that item. Clear list has a confirmation prompt. Buy list entries are captured snapshots, not purchases or guarantees that listings remain available.
- Last sale age now turns yellow at 3 through 7 days instead of over 1 day. Orange above 7 days, recent-sale green at 1–120 minutes, and red above 30 days in any-age mode remain.

## 0.5.0.32

- When Skip 1 gil lookup is off, confirmed 1-gil candidates now take priority over ordinary candidates for detailed-history verification, in addition to the existing startup listing-lookup priority.
- Fresh candidates still run ahead of previously failed candidates, preserving deferred retry behavior. All candidates still use the same sequential history checks, selected history window and minimum sales.
- Updated the Skip 1 gil lookup tooltip to explain both priorities. Changes apply when watching starts.
- Includes the preceding release's RP venture indicator fix: remembered current-character timers and newer saved lookup snapshots can turn the bar green after the picker closes, while unavailable retainers remain excluded.

## 0.5.0.31

- Fixed RP venture readiness turning neutral when the game retainer roster is unavailable after closing the picker. The indicator now retains last observed timers for the current character's confirmed available retainers and turns green when those timers expire.
- Newer saved venture snapshots shown in Universalis lookup can update the remembered timer. Greyed-out/unavailable retainers remain excluded. Remembered availability and timers clear on logout or character change; open the summoning bell to establish or refresh availability.
- Tooltip explains that readiness uses last observed/saved data and can be refreshed at the bell. This is an estimate from known timers, not a fresh server-side venture query.
- Includes the preceding update's cyan HQ labels, discount/recent-sale colors, negative profit/savings warnings and color explanations.

## 0.5.0.30

- Added tooltip explanations for the sales-rate colors: orange below 1, yellow from 1 through 3, light green from 15 to under 30, and green at 30+ estimated sale transactions per day.
- Last sale age is green from 1 through 120 minutes, with a recent-activity explanation. Tooltips also explain the existing yellow over 1 day, orange over 7 days, and red over 30 days in any-age mode.
- Discounts are light green from 25% to under 50%, and green at 50% or more, with explanations that discounts compare against the history median and do not guarantee profit or demand.
- Negative estimated profit/item and savings/item now appear red with a loss/cost explanation. Unknown values remain neutral.
- Includes cyan HQ labels from 0.5.0.29; NQ keeps the normal text color.

## 0.5.0.29

- HQ labels in the Sniper Quality column are highlighted cyan; NQ keeps the normal text color.
- Fixed existing 1-gil batches exceeding the response-size limit. Requests now return only price, quantity, quality and world fields, with sales history disabled. The targeted lookup has an 8 MB bounded response allowance; other market request limits remain unchanged.
- Existing 1-gil checks still batch up to 100 selected/flagged items. They are processed before history verification; failed lookups are deferred so verification can continue. A selected-item watch list limits both lookup and live verification scope.

## 0.5.0.28

- Last sale age is yellow when over 1 day and orange when over 7 days. In 0-day history mode, the existing red warning over 30 days takes priority.
- Estimated sales/day is light green from 15 up to (but not including) 30, and green at 30 or more. Existing warnings remain orange below 1 and yellow from 1 through 3.
- Added Hide 1gil deals under Scan options, off by default. It can be changed while watching and hides only 1-gil rows from the table. Alerts are still collected and reappear when the toggle is disabled; it does not skip listing lookups.

## 0.5.0.27

- Added Skip 1 gil lookup under Scan options, off by default. It skips targeted startup lookups for existing 1-gil offers; new live 1-gil alerts still appear normally. Applies when watching starts.
- Existing 1-gil listing lookups now request up to 100 flagged items together, with sales history disabled. Successful item responses are retained; only missing or failed items stay pending for retry. Confirmed offers still receive history verification afterward.
- Sniper deals-table default widths now fit complete column headings and sort arrows at the current font size. Updated the layout identifier so old narrow saved widths do not carry over. Columns remain resizable and the table scrolls horizontally when necessary.

## 0.5.0.26

- Set candidate sales-history requests to up to 750 recent sales per item, shared across HQ/NQ. The sample-limit calculations and labels use the same cap.
- Added search above the Sniper deals table: item names match without case sensitivity; 1 gil (also 1gil or 1-gil) shows only 1-gil alerts; deal or deals shows ordinary deals. Clear restores all alert types. Search does not change scanning or watching.
- Counts distinguish rows hidden by existing filters from rows hidden by search; a no-match message makes active searches clear.
- Includes the preceding update's existing 1-gil startup checks, sortable Last sale price column for 0-day history, and collapsible Scan options.

## 0.5.0.25

- Cached HQ/NQ minima priced at 1 gil now trigger targeted current-listing lookups at startup. Only confirmed 1-gil offers are shown, with server and quantity; stale cached offers produce no alert. Failed lookups remain pending and retry after 30 seconds. Live alerts continue alongside startup lookups.
- Increased candidate history from 500 to up to 1,000 recent sales per item, shared across HQ/NQ. Updated capped-sample calculations, logs and tooltips. This does not guarantee fewer upstream timeouts.
- Added a sortable Last sale price column, visible only with history days 0. It shows the most recent dated same-quality sale price per item in the selected market scope, with its date on hover. It is separate from the median; unknown values show a dash.
- Item selection, market scope and scan settings are now under a collapsible Scan options header. Start/Stop, scope summary, live status and deals remain visible to leave more room for results.

## 0.5.0.24

- Sniper status now updates live after cached discovery: watching for new candidates, verifying a named item, processing ready candidates, or waiting with a countdown for failed-candidate retries.
- Shows new listing events received, ready/deferred candidates, items checked, items with usable history, pending history failures and cache-batch failures. Empty but successfully checked history is distinct from a failed request.
- Clarifies that cached discovery finishes once and Sniper then watches new live listings; it does not repeatedly scan existing listings. Keeps six concurrent cache batches, sequential verification, persistent deferred retries and the request debug panel.

## 0.5.0.23

- Keeps the new two-stage Sniper scan: cached four-day references in 100-item batches with up to six concurrent requests, then sequential detailed-history verification for live candidates. Verified deal prices still use your selected history window and minimum sales. Cached freshness is not guaranteed; screening can miss some opportunities.
- Failed candidate verification now stays pending and continues retrying while watching is active. New ready candidates are checked first. Failed candidates wait 15, 30, 45, then 60 seconds between verification passes; later waits stay at 60 seconds. Stop watching cancels retries. Successful items leave the retry queue.
- Added Sniper request debug: current pending/failed item names and IDs, failed-pass counts, next retry times, and the latest 100 cache/history request successes and failures with scope, IDs, duration and error details. Copy Sniper debug captures the information. A 504 identifies a failed request, not a particular culprit item.
- Explicit API results saying no stored item data now count as an empty successful history response, preventing endless retries for items without data. Unexpected missing responses and actual request failures remain eligible for retry.

## 0.5.0.22

- Sniper now starts with cached aggregate discovery for all marketable items or your selected list: 100 items per batch, up to six concurrent cached requests. It no longer downloads detailed sales history for the entire catalog at startup.
- New live listings are screened against separate HQ/NQ cached four-day averages. To allow extra margin, candidates priced at or below your threshold plus 25 percentage points (capped at 125% of the cached average) enter history verification. Missing cached references are checked too; 1-gil alerts remain immediate.
- Ordinary deals appear only after detailed history verifies your chosen history window, minimum sales and pricing rules. The displayed median, latest sale, sales estimate and profit still come from detailed history, not the cached average.
- Added Pending history verification so you can see items waiting for checks or retry. Verification runs one request at a time, preserves successful history, and retries failed candidates after 15 and 30 seconds, up to three verification passes. Manual retry remains available. No smaller-batch fallback was added.
- Cache freshness is not guaranteed: the aggregate endpoint does not provide a cache-refresh timestamp. Four days describes its sales calculation window, not cache age. A generous screening margin reduces but cannot eliminate missed deals compared with downloading every item's history.
- RP shows scanning while candidate history is being verified. History request pacing now guarantees at least 1.01 seconds after the previous history request finishes.

## 0.5.0.21

- Restored up to 100 items per Sniper history batch in every scope and history mode.
- The automatic failed-item rescan now starts after a 15-second cooldown. Automatic and manual failed-item rescans wait 5 seconds after each history request finishes, including the retry of a temporarily failed request.
- Initial scans keep their normal one-second minimum between request starts and one retry for temporary errors. Rescans request only unresolved items; successful history and live watching are preserved. Smaller-batch fallbacks remain disabled.

## 0.5.0.20

- Sniper uses up to 90 items per history request only for Data Center or Region scope with history days set to 0. World scope and history days 1–14 keep 100-item requests. Automatic and manual retries use the same conditional limit; the 500-sale sample limit is unchanged.
- Fixed the selected-item search offering unmarketable items. It now uses the same marketable-item catalog as the full scan.
- All marketable items (default) now has a clear green label with its explanation underneath. Selected-item scope remains orange.

## 0.5.0.19

- Sniper can watch multiple selected items: search and add items, remove each with X, or clear the selection to scan all marketable items. All marketable items remains the default when the plugin loads; selected lists are temporary for focused scans and testing. HQ/NQ are handled separately.
- Selected-item scope and explanatory labels now reflect the selected list instead of incorrectly claiming all items are scanned. Limited scope is highlighted orange.
- Partial history responses now count results per item. Successful items are kept; only missing or failed items enter automatic and manual retry passes. A valid empty sales-history response counts as loaded, even when it cannot establish a deal baseline.
- Retained original-size requests, one retry for temporary request errors, and the retry pass after the full scan. No smaller-batch fallback or additional request delays were added.

## 0.5.0.18

- Removed the 50-item Sniper history fallback. Failed requests are no longer split into smaller batches, reducing time spent on failing requests during the initial scan.
- Temporary request failures still get one retry at the original batch size. Unresolved items are automatically retried once after the full scan and its five-second cooldown; manual retry remains available.
- History requests still run one batch at a time with at least one second between request starts. Live alerts continue during the scan and retry pass.

## 0.5.0.17

- Fixed the green RP venture indicator counting unavailable, greyed-out retainers. It now counts completed ventures only for retainers confirmed available in the summoning-bell picker.
- Retainer availability is refreshed when the picker is open and cleared when changing characters. Before availability is known, the indicator stays neutral.
- The tooltip identifies completed ventures on available retainers and explains how to refresh availability.

## 0.5.0.16

- The optional RP server-bar button turns green when the current character has completed ventures in loaded retainer data.
- Hover over RP to see the completed venture count and retainer names. If none are detected, the tooltip explains that opening the summoning bell refreshes the loaded roster.
- The scanning indicator remains visible while Sniper history or undercut checks are running.

## 0.5.0.15

- Sniper estimated sales/day is orange below 1 and yellow from 1 through 3, warning about slower resale.
- Removed the 25-item history fallback to reduce time spent retrying failed batches. Failed 100-item batches can still split into 50-item groups; unresolved items are retried automatically after the full scan.

## 0.5.0.14

- Added Backup / export settings in Settings. Export pricing, Sniper, venture settings and all item lists to a JSON file. Market caches and retainer listing snapshots are excluded; venture assignments retain their retainer IDs.
- Preview a backup before importing, then merge lists or replace included settings. Merge adds missing list/dictionary entries while preserving existing entries; included scalar settings are applied. A timestamped backup of your previous settings is saved beside the imported file first. Stop active operations and watching before import.

## 0.5.0.13

- After a full Sniper history scan, unresolved items are automatically retried once after a five-second cooldown before the scan is declared complete. Successful history and live watching are preserved. Stop watching cancels the retry; manual Retry failed items remains available for unresolved failures.
- Undercut notifier now uses World, Data Center and Region radio buttons, matching the scope layout elsewhere in the plugin.

## 0.5.0.12

- All Sniper history modes now use one batch at a time, with at least one second between request starts, including retries. Keeps the 500-sale cap and 100 → 50 → 25 fallback.
- Added Filter by minimum profit value beside Minimum item value. Enabling it turns on Show estimated resale profit and reveals a gil-per-item amount. Disabling the filter hides the amount; disabling profit display also disables the filter. Ordinary deals must have a known estimated profit at or above the amount.
- 1-gil alerts bypass the minimum-profit amount, including unknown-history alerts. The existing rule still hides known zero/negative-profit 1-gil alerts when estimated resale profit is enabled.
- The optional RP server-bar button shows RP (scanning…) while Sniper fetches or retries history, or Undercut notifier checks prices. It returns to RP between checks and during live-feed-only watching.
- Est. sales/day below 1 is yellow, with a hover warning that low sales activity may mean slower resale and less dependable price estimates. Unknown estimates remain a dash.

## 0.5.0.11

- When Show estimated resale profit is enabled, 1-gil alerts with a known estimated profit of zero or less are hidden. This updates immediately as sales history arrives or fee assumptions change.
- 1-gil alerts with unknown sales history remain visible in yellow. Turning Show estimated resale profit off shows the hidden alerts again. Estimates use the returned same-quality sales median and configured fee assumptions; actual resale results can differ.

## 0.5.0.10

- History days 0 (any age) now uses one history batch at a time, with at least one second between request starts, including retries and smaller fallback requests.
- Fixed-window scans keep two concurrent batches. Both modes retain 100-item starting batches, 50/25-item fallback and the 500-sale cap. This change reduces request pressure; persistent Universalis timeouts may still occur.

## 0.5.0.9

- Reduced Sniper to two concurrent 100-item history batches. Smaller 50/25-item fallback retries remain available. This reduces load but does not guarantee Universalis timeouts are resolved.
- Scan progress now says items and batches attempted, with separate history-loaded and failed-item counts. The disabled retry button explains that retries become available after the scan finishes.
- Added Dalamud log diagnostics for failed history requests: scope, item IDs, batch size, history days, sales cap, attempt number, elapsed time and error. Logs also record fallback splitting and scan summaries to help diagnose persistent failures.
- The bottom-left version label and feedback reports now display all four version numbers, such as 0.5.0.9.

## 0.5.0.8

- Reduced Sniper history requests from up to 1,800 to 500 sales per item (HQ and NQ combined) to reduce request size. The minimum-sales setting is now capped at 500.
- Renamed Sales/day to Est. sales/day. Fixed-window scans use the chosen window when fewer than 500 sales are returned. When the cap is reached, or history days is 0, the estimate uses the time from the oldest returned sale to the history check.
- Hover the estimate to see the same-quality sample count, actual time coverage and calculation basis. Sample-based rates show a dash when there are fewer than two matching-quality sales or no usable time span. Medians continue using the returned matching-quality sales; estimates can differ from actual demand.

## 0.5.0.7

- Fixed selecting or clearing a specific Sniper item corrupting UI text colors and making other labels disappear. Orange highlighting now resets correctly. Reload the plugin after updating if your UI is already affected.
- Added an independent World (default), Data Center, or Region (home region only) selector to Undercut notifier. The Server column identifies the lowest matching competitor in that scope.
- Starting Sniper with the same market scope also runs notifier checks every 60 seconds. Stopping Sniper ends linked checks unless independent notifier watching is active. Starting the notifier alone never starts Sniper. Notifier checks use separate current-listing requests, not Sniper sales-history estimates.

## 0.5.0.6

- Reduced Sniper to three concurrent history batches. The 100 → 50 → 25 fallback and Retry failed items remain available.
- Fixed 1-gil alerts failing to attach available same-quality sales history. They still appear immediately and now update when their history batch finishes, even if the sales count is below the ordinary-deal minimum.
- 1-gil alerts show their type, item name and listing price in yellow while the last-sale date is unknown, and red when it is available. Unknown can mean history is pending, failed, or no matching sales were returned.
- With History days set to 0, Last sale age turns red when the latest recorded sale is more than 30 days old.

## 0.5.0.5

- Sniper highlights specific-item mode in orange, making it clear when you are not watching all marketable items.
- History days now accepts 0 for any-age sales history. The configured minimum sales count still applies, using up to 1,800 returned sales per item. This removes the age cutoff; it does not retrieve unlimited history.
- Any-age mode labels the median accordingly and shows a dash for Sales/day because there is no fixed time window.

## 0.5.0.4

- Sniper now uses up to four concurrent history batches. Batches start at 100 items; persistent timeouts or temporary network/server failures retry as sequential groups of 50, then 25. Each new batch starts at 100 again.
- If history requests still fail, Sniper shows Scan incomplete and the unresolved item count instead of implying full coverage. Ordinary deals need successful sales history; 1-gil alerts remain available.
- Added Retry failed items. It requests only unresolved items while preserving successful history and the live listing feed. Stop watching also cancels retries.
- Includes the specific-item search from testing 0.5.0.3. All marketable items remains the default; select an item to scan its history and watch only its new HQ/NQ listings in the selected market scope.

## 0.5.0.3 (testing)

- Added a specific-item search and picker in Sniper. All marketable items remains the default. Select an item before Start watching to scan only its history and watch new HQ/NQ listings for that item in the selected market scope. Choose All marketable items to return to the full scan.

## 0.5.0.2

- Sniper scans history in 100-item batches with up to six batches running concurrently. Removed the fixed one-second pause between batches. All plugin requests still share limits of 25 requests per second and eight active connections; scan speed depends on Universalis response times.
- Renamed Sniper's Listing column to Listing price.
- Sniper hides the Data Center column in World and Data Center scope, and shows it in Region scope.

## 0.5.0.1

- Undercut notifier now shows a Server column beside Lowest competitor. It identifies the home-world server checked for that price; notifier checks remain home-world only.
- Sniper now has a sortable Type of alert column before Item, showing 1 gil or Deal. Item names no longer include the 1 GIL ALERT prefix. 1-gil alerts retain red text.

## 0.5.0.0

#### Inventory right-click shortcuts
- Added five separate Add/Remove options: Exceptions, Don't reprice, Batch selling, Retainer sale whitelist, and Don't vendor.
- Add options are green for market lists and yellow for the two vendor lists. Remove options are always red.
- Options are on by default. Turn them off with Settings → Show inventory right-click list options.
- Add options are hidden when the selected item cannot use that action, or a protection prevents it. Saved entries still have a Remove option. These lists apply to both HQ and NQ items.
- Adding to Batch selling starts at 10 items per listing with no total limit. Change those amounts in Batch selling.

#### Pricing rules and items with no competitors
- Added Custom gil amount (1–10,000 gil) and Percentage (1–100%, with up to two decimal places, such as 5.2%). The amount input appears only when that rule is selected. Match lowest and Undercut by 1 gil remain available.
- Auto update, Update existing listings, Start listing items, and Start batch selling only use current same-quality competitor listings first. A recent sale is no longer required when competitors exist.
- With no competing listings, existing prices stay unchanged. New-item listing and batch selling can use the same-quality sales median from the last 30 days, applying your selected pricing rule and minimum price. Without usable sales or listings, the item is skipped.
- The minimum price and large-price-drop approval bands still apply. A large drop during repricing is held for your approval rather than applied automatically.

#### Undercut notifier
- Added a tab showing saved retainer prices, cheaper home-world competitors, and the last recorded same-quality sale. Hover the sale price for its date.
- Start watching checks every 60 seconds. Echo alerts are on by default and can be turned off. Repeated alerts for the same retainer, item, quality and saved price are suppressed during the plugin session.
- Pause and hide in duties is on by default. This pauses checks and hides notifier results while you are in a duty.
- Starting Sniper in World scope also runs notifier checks. Stopping Sniper ends linked checks unless you started independent notifier watching. Starting the notifier alone never starts Sniper. Data Center and Region Sniper runs are not linked.
- Listing and batch-selling runs save the current retainer's listings after each confirmed new listing, without starting watching. Use Refresh all retainer listings to capture other retainers or refresh prices after sales and repricing.
- The notifier compares home-world listings of the same HQ/NQ quality. It ignores saved own-retainer IDs and unknown owners. Saved prices and Universalis data can be outdated; both timestamps are shown. Alerts do not require recent sales.

#### Existing listings
- Results now remain visible across the entire retainer update run, including reasons an item was skipped. An empty final retainer no longer clears earlier results.
- Added a retainer dropdown, item-name search, and clickable column sorting. Click Retainer to group results by retainer.
- Added Last sold price with the sale date on hover, and a 30-day sales median reference. Saved listings are shown when no live results are available. A dash means sales data has not been loaded or no matching sale was returned.

#### Sniper deal information
- Deal columns now show Item, Data Center, Server, Quality, Quantity, Listing, history-window median, Discount, Sales/day, Last sale age, Est. profit/item, and Savings/item.
- Discount shows how far the asking price is below the sales median. Sales/day shows recorded transactions divided by the chosen history window. Sniper's history window remains separately configurable from 3–14 days.
- Hover numbers for plain-language explanations. Hover Quantity or Listing for whole-stack purchase cost; hover profit/item or savings/item for whole-stack totals. Separate stack-profit and stack-savings columns have been removed.
- Estimated profit is shown by default. Turn off Show estimated resale profit to hide its column. Estimates assume resale at the median, using configurable purchase-fee and resale-tax assumptions, both defaulting to 5%. Actual fees and sale prices can vary.
- Added optional minimum discount, savings per item, and estimated profit per item filters. All three default to off and update the displayed deals immediately. 1-gil alerts bypass these filters and do not need sales history.
- Columns can be sorted and hidden. Latest-sale age and the history-check time on hover help identify stale estimates. Restart watching to refresh the sales baseline. Purchases remain manual.
- Fixed a different listing's removal incorrectly hiding a grouped 1-gil alert. Deals still disappear when their listing is removed or its updated price no longer qualifies.

#### Ventures and commands
- Added a yellow Start venture cycle button beside Start batch selling only at the top. The original Ventures-tab button remains available; both use your venture settings.
- Venture cycles can run while Sniper watches. Pricing, retainer selling and venture actions still avoid overlapping game menus.
- Added /rp as an alternative to /retainerpricer and /retainer. If another plugin already uses /rp, the existing commands remain available.

## 0.4.57.0
- Reorganized Sniper deals into Item, Data Center, Server, Quality, Quantity, Listing, sales median, Discount, Sales/day, Last sale age, estimated profit/item, and Savings/item.
- Whole-stack purchase cost, profit and savings remain in hover explanations instead of separate columns.

## 0.4.56.0
- Existing listings now supports retainer and item-name filters, clickable column sorting, and Last sold price with sale-date tooltips.
- Added plain-language hover explanations to Sniper deal values. Whole-stack profit and savings are shown on hover over per-item values instead of separate columns.
- Venture cycles can run while Sniper watches.
- Fixed unrelated listing removals hiding grouped 1-gil alerts.

## 0.4.55.0
- Sniper now shows discount, recorded sales per day, estimated purchase cost, savings, and estimated resale profit per item and stack. Profit columns are on by default and can be hidden.
- Added optional minimum discount, savings and profit filters with configurable fee assumptions. 1-gil alerts bypass these filters.
- Added latest-sale age and history-check age; deal columns can be sorted and hidden.

## 0.4.54.0
- Added Last recorded sale beside Lowest competitor in Undercut notifier. Shows the latest same-quality sale price, with its date on hover, or no sale in the last 30 days.

## 0.4.53.0
- Clarified the listing progress and help text for pricing from recent sales when no competitors exist.

## 0.4.52.0
- New-item listing and batch selling use the same-quality 30-day sales median when no competing listings exist. The selected pricing rule and minimum price still apply. Items without usable sales or listings are skipped.

## 0.4.51.0
- Current competing listings now drive all pricing actions without requiring recent sales. With no competitors, existing prices remain unchanged and new listings are skipped; same-quality 30-day sales medians are reference only.
- Existing listings now retains item results across the whole retainer run, including skip reasons, and shows saved listings when no live results are available.

## 0.4.50.0
- Percentage undercut pricing now accepts up to two decimal places, such as 5.2%.

## 0.4.49.0
- Added a yellow Start venture cycle button beside Start batch selling only at the top of the window. The existing Ventures-tab button remains available.

## 0.4.48.0
- Start listing items and Start batch selling only now refresh the current retainer's saved listings after each confirmed new listing. Undercut notifier can use these snapshots without starting watching automatically.

## 0.4.47.0
- Sniper watching in World scope also runs Undercut notifier checks. Independent notifier watching never starts Sniper and can continue after Sniper stops.

## 0.4.46.0
- Added /rp as an alternative command.
- Add to retainer sale whitelist and Add to don't vendor are yellow. Other Add options stay green and all Remove options stay red.

## 0.4.45.0
- Hide inventory Add options when an item cannot use the corresponding market or vendor action, including protected-item conflicts. Remove options remain available for saved entries.

## 0.4.44.0
- Added custom 1–10,000 gil and 1–100% undercut rules. Their amount inputs appear only when selected.
- Inventory right-click Add options are green; Remove options are red.

## 0.4.43.0
- Added separate inventory right-click Add/Remove options for Exceptions, Don't reprice, Batch selling, Retainer sale whitelist, and Don't vendor. Enable or disable them in Settings; enabled by default.
- Added Undercut notifier with saved-price comparisons, optional Echo alerts, and an option to pause and hide in duties.

## 0.4.42.0
- Updated compatibility for FFXIV patch 7.57.

## 0.4.41.0
- Expanded the venture table to use the available window height, widened Which Venture, and made its columns resizable.

## 0.4.40.0
- Added Time left in venture to saved retainer snapshots, with a countdown and Complete/No venture status after refresh.
- Added item-name search to each retainer's Which venture dropdown.

## 0.4.39.0
- Auto update now updates prices first, then runs ventures when enabled, and has an orange button.
- Update existing listings now processes all retainers without ventures.
- Added a green Update listings current retainer only button at the bottom of Existing listings.

## 0.4.38.0
- Made Start retainer sales, Start venture cycle, and Start watching green.
- Added collapsible Retainer sale whitelist and Don't vendor sections with item counts; the start button remains visible.

## 0.4.37.0
- Added a Don't vendor list to Retainer sell. Protected items skip NPC sales, including whitelisted items, while remaining eligible for marketboard listing.

## 0.4.36.0

- Retainer sell can now sell bound items added to its whitelist. Bound items not on the whitelist remain protected.

## 0.4.35.0

- Remember approve or ignore choices for a large price drop on the same item throughout the current repricing run; ask again on the next run.

## 0.4.34.0

- In Region scope, Sniper now shows each server's Data Center beside its world name.

## 0.4.33.0 (testing)

- Sniper now monitors live listings during the initial history scan. New 1-gil alerts appear immediately, and other deals appear as their history batches complete.

## 0.4.32.0 (testing)

- Sniper's Region scope now uses only the home-world region; Materia/Oceania is no longer added to other regions.
- Venture choices are generated from each retainer's job and level, with gathering choices limited to items recorded in the Gathering Log. No venture item menu capture is needed.
- Refresh available ventures now shows the result beside the button, including the number of options found or what is needed to refresh.

## 0.4.31.0

- Sniper retries temporary Universalis history request failures once, so a brief timeout or interrupted connection does not discard the whole item batch.
- Sniper reports the first failed batch reason when history could not be retrieved.

## 0.4.30.0 (testing)

- Added per-retainer venture selection, defaulting to Quick Exploration, with task options captured from the game's open venture list.
- Miner, botanist, and fisher choices are checked against the Gathering Log and only appear after the item has been gathered; capture options per retainer and level range.

## 0.4.29.0

- Added automatic retainer venture job detection and a per-retainer dropdown override for Combat, Miner, Botanist, and Fisher.

## 0.4.28.0 (testing)

- Keep marketboard results open for an extra 0.2 seconds after receiving complete listings before closing and continuing the queue.

## 0.4.27.0 (testing)

- Fixed queued marketboard lookups stopping on partially populated results while moving between items.

## 0.4.26.0 (testing)

- Added (testing) beside the window version and to feedback reports when running a Dalamud testing build.

## 0.4.25.0 (testing)

- Fixed selecting the matching marketboard search result by using the list item click event.
- Retrieved prices now show data age in days and hours instead of rounded day abbreviations.

## 0.4.24.0

- Fixed submitting queued item-name searches by activating the marketboard Search button.
- Redesigned Retrieved price with cheapest and home-world marketboard prices, recent purchase prices, world names, and data ages for the selected HQ/NQ quality.

## 0.4.23.0
- Fixed marketboard lookup waiting on the listings-state flag before it could search. Lookup completion now checks the received response and matching listing count.

## 0.4.22.0
- Fixed queued marketboard lookups timing out by searching the item name and selecting the matching search result before requesting listings.

## 0.4.21.0
- Renamed the marketboard lookup button for clarity, fixed detection of the open Item Search window, and fixed the marketboard prompt width.
- Added chocobo saddlebag refresh to Don't reprice.
- Removed New / selected item, moved Sniper to the second tab, and placed Help last.
- Fixed the venture cycle getting stuck on dialogue after assigning or collecting a venture.

## 0.4.20.0
- Fixed Refresh all retainer listings and Auto update getting stuck on retainer farewell dialogue after choosing Quit. The dialogue handling works across retainer personalities. Also fixed the venture cycle getting stuck on farewell dialogue after choosing Quit.

## 0.4.19.0
- Added an optional venture cycle with settings for idle Quick Exploration and repeating completed ventures. It uses Retainer Pricer's game UI and does not require AutoRetainer.
- Added a pricing rule to match the lowest eligible listing or undercut it by 1 gil.

## 0.4.18.0
- Added chocobo saddlebag snapshots to the Exceptions item picker, including the premium saddlebag when available.
- Added bulk addition of saddlebag items to Exceptions. Exclusions remain item-based and apply to carried inventory and Retainer sell.

## 0.4.17.0
- Added a Retrieved price subtab in Price lookup.
- Showed the retrieved price for Search and Captured items, including inventory and retainer-list Retrieve buttons.

## 0.4.16.0
- Added saved retainer listing snapshots and a deduplicated queue of changed item IDs.
- Added a separate marketboard lookup that waits for an open board, searches queued items, and opens each item's listings.

## 0.4.15.0
- Reverted automatic Compare Prices views after listings and repricing.
- Made the retrieved market price easier to spot in a dedicated Price Lookup result row.

## 0.4.14.0
- Added Universalis market data uploads after new listings and confirmed repricing, using Dalamud's Compare Prices flow when the uploader is enabled.

## 0.4.13.0
- Added carried-inventory pickers to Retainer sale whitelist and Don't reprice.
- Added an empty-Exceptions warning before listing, with an option to suppress future warnings.
- Enlarged the Discord button beside feedback in Help.

## 0.4.12.0
- Added explicit World, Data Center, and Region pricing choices in Settings.
- Added a Retainer sale whitelist that bypasses marketability and price checks for selected items; bound items, Exceptions, and saved gear-set items stay protected.
- Fixed Auto update to advance the retainer's departure dialogue when returning from a selling list.
- Restored the Discord invite button in Help.

## 0.4.11.0
- Added independent Sniper scope options for World, Data Center, and Region, including Materia.
- Changed Auto vendor to use the retainer's “Have Retainer Sell Items” option; a vendor window is no longer required.

## 0.4.10.0
- Added an ETA to Sniper's one-time initial market scan; background listening does not repeat the full scan.
- Added an approximate Auto update ETA after the first retainer finishes; it updates as the run progresses.
- Added a Settings toggle for the clickable server info bar shortcut.

## 0.4.9.0
- Added an Auto vendor list for items to sell regardless of market price; exceptions and saved gear set protections still apply.
- Added an optional server info bar button that opens Retainer Pricer.
- Added a Discord invite button beside Send feedback.
