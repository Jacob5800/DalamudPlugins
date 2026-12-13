# Shared agent notes

Working notes for any coding agent or person working in this repository. They are not tied to one tool. `AGENTS.md` holds the binding rules; this file holds practical release knowledge and hand-over state. Keep it short, factual and current: fix or delete a line when it stops being true, and never put secrets, personal data or machine-specific paths here.

## Before any release or version change

- Run `git pull --ff-only` first, then read the root `AGENTS.md` and `AGENT-NOTES.md`. Release workflows commit a `chore: update feed` change to `main`, and several agents and people release from this repository, so the local clone is often one or more commits behind.
- Do not trust a version written in a note. Read the real latest version from `repo.json` (the plugin's entry) or the newest `<PluginName>-v<version>` tag, then pick the next one.
- The version number is the owner's choice. Retainer Pricer uses four-part versions such as `0.5.4.13`, and the last part can have two digits.
- Release only when explicitly requested. For a Dalamud plugin, a push request authorizes publication to the feed.

## What a plugin release touches

- Project version in `<PluginName>.csproj`, `AssemblyVersion` in `<PluginName>.json`, and the tag `<PluginName>-v<version>` must match.
- User-facing text: `CHANGELOG.md`, the manifest `Changelog` field, `RELEASE-NOTES.md` (it can go stale; overwrite it each release) and the plugin `README.md`.
- Review the in-game help (`?` tab) and its version label for Retainer Pricer.
- Commit and push the source change first, then create and push the tag. The workflow packages, stamps `LastUpdate`, updates `repo.json` and posts the Discord announcement.

## After the tag is pushed

- Check the release workflow, the validate workflow and the new `chore: update feed` commit on `main`.
- The Discord announcement step is `continue-on-error`, so a green run can hide a failed post. It cannot always be checked without signing in; say so instead of assuming it worked. Short versions (for example `0.5.2`) once broke the announcement script, so re-check whenever the version format changes.
- Pull again before the next change, because the feed commit now sits on `main`.

## Building and checking locally

- `dotnet build` and the plugin's check projects (for example Retainer Pricer's `profile-checks` and `checks`) may need unrestricted access to NuGet and the Dalamud dev hooks folder. A sandboxed first build can fail for that reason alone; retry without the sandbox before assuming a code problem.
- Check projects are plain console programs: add a check for each behaviour you change and keep the totals green.
- Git may not be on `PATH` on Windows. The GitHub Desktop copy of `git.exe` works.

## Retainer Pricer facts worth knowing

- At most 4 voyages can be out across submarines and airships combined. Submarines are handled before airships. The game refuses the extra voyage with log message row 6064, which the plugin detects through chat.
- Pricing reviews run through `PriceReviewReason` / `AddPriceReview` and the "Review pending prices" panel. Market snapshots contain both normal and high-quality listings; `PriceCalculator` filters by the item's quality, and an NQ item priced above the cheapest HQ listing is held for review with an "HQ-based price" option.


## Hand-over log

Newest first. One line per release or open item: what changed, and anything left unverified.
- Retainer Pricer 0.5.4.109 — Experimental `/rpm buytest`: one direct `SetLastPurchasedItem` + `SendPurchaseRequestPacket` for the cheapest listing ≤10 gil incl. tax on a remote board. Confirmed 13-12-2026: remote purchase completed (item 4773, 10 gil, PurchaseRequested source=rpm, ItemPurchased after 203 ms). The server accepts purchases away from a board; only the native Yes path needs the board interaction. Plugin build clean; the `checks` suite stalled during compilation again (not run).
- Remote purchase research (13-12-2026): Dalamud raises PurchaseRequested inside its hook on `InfoProxyItemSearch.SendPurchaseRequestPacket`, before the original runs. The /rpm stall logged no PurchaseRequested, so the game never called that function: the block is earlier, in the Yes-click path, not in the server or the packet. Same-item comparison: the normal board had `OccupiedInEvent` and the board object (2000402) selected; /rpm had neither. Leading theory: the Yes path needs the marketboard event handler that interacting with the board starts. Next read-only step: log active EventFramework handlers on both paths. Riskier test, needs the user's OK and gil: `SetLastPurchasedItem(listing)` + `SendPurchaseRequestPacket()` from /rpm. Its result shows whether the game builds the packet, and the server's reply whether remote buying is accepted.
- Retainer Pricer 0.5.4.108 — Added passive board condition, selected/scene object, confirmation input and nearby error diagnostics. Same-item in-game comparison pending.
- Retainer Pricer 0.5.4.107 — Added board lifecycle snapshots and immediate purchase logs. Normal and /rpm dialogs both showed no opener and zero event tasks. Dialog closure alone does not confirm a purchase.
- Retainer Pricer 0.5.4.106 — Passive [BoardPurchase] request, response and timeout diagnostics. Normal purchase logged both events. The reported /rpm stall logged neither.
- Retainer Pricer 0.5.4.105 — User confirmed /rpm close worked after a stalled purchase. Automatic leftover result cleanup remains unverified.
- Retainer Pricer 0.5.4.104 — Experimental /rpm displayed listings in a user screenshot but the window stuck. Manual pricing still uses Universalis.
- Retainer Pricer 0.5.4.103 — Independent per-list character overrides default to All characters. Verify scope controls, inventory shortcuts and automation across logins in game. Profile checks now include the missing test host types and submarine methods.
- Retainer Pricer 0.5.4.102 — Sales places Items left directly above Profit and preserves access without history. In-game layout check pending.
- Retainer Pricer 0.5.4.101 — Sales remembers the period and custom dates across characters and restarts. Verify in-game reload.
- Retainer Pricer 0.5.4.100 — Strife stock now saves per character with combined and individual views. Sales clears both filters when the selected owner disappears. Verify character switching, bell refresh and owner linking in game.
- Retainer Pricer 0.5.4.99 — Sales > Items left shows only Strife sheet parts with positive known stock. In-game verification pending.
- Retainer Pricer 0.5.4.98 — Strife Sales > Items left counts submarine parts in bags, retainer storage and active listings. Release build and 111 pricing checks passed. Verify bell refresh and counts in game.
- Achievement Progress 0.1.0.14 published. Ixali Fearcaller destination corrected. Feed and downloaded ZIP verified. In-game travel verification pending.
- Achievement Progress 0.1.0.13 published. Hunting Log handles active attackers before resuming the hunt. Feed and downloaded ZIP verified. Mounted and on-foot combat behavior await in-game verification.
- Achievement Progress 0.1.0.12 published. Route recovery, nearby target switching, position capture and stall history. Feed and downloaded ZIP verified. In-game verification pending. Camp approach overrides await verified entrance positions.
- Achievement Progress 0.1.0.11 published. Nearby Hunting Log target grouping. Feed and downloaded ZIP verified. In-game verification pending.
- Achievement Progress 0.1.0.10 published. Sandgate Javelinier route and rate-limited Hunting Log diagnostics. Feed and downloaded ZIP verified. In-game verification pending.
- Achievement Progress 0.1.0.9 published. Oakwood flight detection and ferry directions on travel timeout. Feed and downloaded ZIP verified. In-game travel verification pending.
- Achievement Progress 0.1.0.8 published: Hunting Log shows only the selected combat plugin's status and has a rank filter (other ranks shown as done/locked; the game only stores current-rank kills). Feed commit present; feed and ZIP show 0.1.0.8, changelog and positive LastUpdate. Workflow status not read (API rate limit); Discord post not checked. Unverified in game.
- Achievement Progress 0.1.0.7 published: Wrath Combo combat option (lease IPC: RegisterForLease, SetAutoRotationState, SetCurrentJobAutoRotationReady, ReleaseControl) for the Hunting Log (mode 2) and battle leves (mode 3, after Manual). Workflows passed; feed and ZIP show 0.1.0.7, changelog and positive LastUpdate. Discord post not checked. IPC signatures written from memory, unverified in game.
- Achievement Progress 0.1.0.6 published: Hunting Log tab and hunter (class/job and Grand Company logs; MonsterNote row = key*10000 + rank*10 + entry, key = base ClassJob or 100*GC; areas via MapMarker PlaceNameSubtext). Release and validate workflows passed; feed and downloaded ZIP show 0.1.0.6, the changelog and positive LastUpdate. Discord post not checked. Unverified in game: MonsterNoteManager.RankData indexing/Rank meaning, map-marker walk targets, combat hand-off, dungeon-entrance entries.
- Retainer Pricer 0.5.4.80 published. Faster submarine redeploy menu transitions. Feed and downloaded ZIP verified. In-game verification pending.
- Retainer Pricer 0.5.4.63 published: 1-gil vendor review. Stable feed and downloaded ZIP verified. Four focused checks passed; the full profile-check suite has pre-existing compile errors, and in-game verification is pending.
- Retainer Pricer 0.5.4.62 published. Feed and downloaded ZIP verified. Final automation banner after repricing awaits an in-game check.
- Retainer Pricer 0.5.4.61 published. Feed and downloaded ZIP verified. Expert Delivery and desynthesis window expansion await in-game verification.
- Achievement Progress 0.1.0.5 published: sortable leve browser columns. Release workflow passed; feed and downloaded ZIP show 0.1.0.5, the changelog and positive LastUpdate. Sorting not seen in game.
- Achievement Progress 0.1.0.4 published: battlecraft leve farming (Leve.LevelLevemete = levemete, LevelStart = start point; journal OpenForQuest + Initiate button, GuildLeveDifficulty button 7; targets by nameplate icon 71244, area markers icon 60492; combat BossMod preset / RSR Henched (5) / Manual). Release workflow passed; feed and downloaded ZIP show 0.1.0.4, the changelog and positive LastUpdate. Unverified in game: initiate and difficulty clicks, targeting, BossMod/RSR IPC, return prompt, failed leves counted as runs.
- Achievement Progress 0.1.0.3 published: Leves tab (browser by kind/zone with completion from QuestManager) and queue Levefarmer (teleport, mount, batch accept via AgentLeveQuest event 3, Request slot fill, TextAdvance external control). Feed and downloaded ZIP show 0.1.0.3, the changelog and positive LastUpdate; workflow status not read (API rate limit). Client NPC = Leve.LevelLevemete (LevelStart is empty for delivery leves); issuers = ENpcBase with handler type 6 minus Grand Company assignments 23-31, 920/1240 unique, the rest tried in turn. Unverified in game: accept, hand-in, levemete fallback, Limsa/Ul'dah aethernet sub-zones (no aethernet support yet).
- Achievement Progress 0.1.0.2 published with the optional Levefarmer (vnavmesh + TextAdvance, off by default). Release workflow passed; feed and downloaded ZIP show 0.1.0.2, the changelog and positive LastUpdate. Entirely unverified in game: the GuildLeve accept callback (3, leveId), the Request hand-over callback 0, and the levemete-to-leve matching via Leve.LevelLevemete.
- Achievement Progress 0.1.0.1 published. Verified the feed and downloaded package; all 42 checks passed. In-game button visibility, click, and restart persistence remain unverified.
- AchievementProgress 0.1.0.0 published. Release build and checks passed. Verified installer feed and packaged manifest version, changelog, and positive timestamps. In-game list loading, scan replies, and opening an achievement remain unverified.
- 0.5.4.82: Grand Company tab shows the company name and seals. Untested in game.
- 0.5.4.81: sale history once per retainer per automation run and closed on data arrival (SaleHistoryReceivedAt); HeldListingReviews remembers undecided holds across retainers; Submarines tab lists all saved fleets (SubmarineOwners). Untested in game.
- 0.5.4.75: Expert Delivery compares plain item names (ExtractText) with row label/renderer texts and logs 'Expert delivery skipped' reasons. Cause of the in-game miss unconfirmed.
- 0.5.4.74: Retainer sell tab moved under Lists.
- 0.5.4.73: removed the Expert Delivery minimum-seals filter (overlay and tab) on request.
- 0.5.4.72: setup wizard now 9 steps (tooltips/markers, notifications/behaviour, Company Chest option). Untested in game.
- 0.5.4.71: setup offered once to all (SetupWizardOffered; closing counts), 7 steps. SetupWizardOffered/SalesDuplicatesCleaned/SalesConfirmationSince are omitted from profiles and backups. Untested in game.
- 0.5.4.70: ExpertDeliveryAuto.cs, overlay checkbox on GrandCompanySupplyList tab 2 (clicks list row, then reward DeliverButton; stops on SelectYesno, seal cap, timeouts). Untested in game.
- 0.5.4.69: window text is ignored after the exact history arrives; ImportExactSales removes unmatched records inside the history's time range; Plugin.Save catches and retries. Do not read the live RetainerPricer.json while the game runs without share-delete (it can make SavePluginConfig fail).
- 0.5.4.68: RetainerHistoryVisit opens View sale history (Strife only); RetainerHistoryImport hooks the history data (signature 40 53 56 57 41 57 48 83 EC 38 48 8B F1, one match in the 01-12-2026 exe; layout from Restocky, MIT) -> ImportExactSales; window text is the fallback. Recheck the signature after game patches. Untested in game.
- 0.5.4.67: SalesDuplicates.cs pairs Sale History imports with detected/chat sales (RecordSales, NoteSaleMessage) and cleans existing duplicates once (config SalesDuplicatesCleaned, backup .before-sales-cleanup). Clean() is only safe to run once. Untested in game.
- 0.5.4.66: setup wizard now has 5 steps (exceptions how-to, visible-features checkboxes, How to start; Strife step removed on request, default Strife list intentionally unchanged). Untested in game.
- 0.5.4.60: SubmarineController not-enough-ceruleum / embark-refused stops now close the voyage panel first (Stage.ExitAndStop). Untested in game; the first run likely had Borrow workshop supplies off.
- HousingTimeoutReminder 1.0.5.19: Eureka Flag buttons disabled outside the current zone (map shows only the current zone). Untested in game.
- HousingTimeoutReminder 1.0.5.18: Eureka toggle now lists Krile's in-zone story steps (hard-coded wiki map coords, MapLinkPayload with map coordinates). Untested in game.
- HousingTimeoutReminder 1.0.5.17: Eureka toggle in Settings listing Eureka-genre quest givers (Quest sheet IssuerLocation) with map-flag buttons. Untested in game.
- 0.5.4.49: Sales tab Per item Reset button (ResetItemSales). Untested in game.
- 0.5.4.48: stale-listing reminder popup (7 days, ListedSince per listing) with Keep/Withdraw/Skip item/Reprice; Withdraw = withdrawOnly path of the vendor state machine during the existing-listing scan. Untested in game; to test set Days unsold to 1.
- 0.5.4.47: MainWindow status box holds the last non-pricing operation's status until the pricing status changes (a finished Retainer sales run reverted to the old red 20-slots message).
- 0.5.4.46: batch-listing full-slot stop cross-checks the sale list with the RetainerMarket container (CountOccupiedMarketSlots), retries up to 5 ticks and logs Full-slot check. A run stopped at 20 slots while the game showed 18/20; cause unconfirmed, read the Full-slot check line next time.

- 0.5.4.45: `PriceCalculator.Calculate` now wraps `CalculateCore` and attaches `PriceProposal.SalesUsed` (the sales behind the median, newest first); the review dialog lists them and the `Price result` log line ends with `sales=[price@date, ...]`. Pricing rules unchanged. Cause that prompted it: Shark-class Bow showed a home-world median of 449,999 from the game's 20 sales while Universalis showed about 600,000-666,660; the sales were not visible. Not tested in game.
- 0.5.4.44: `RetainerHistoryImport` (lifecycle listeners on addon `RetainerHistory`, read-only) collects row texts from the window's list renderers and `RetainerHistoryParser.ParseRow` turns them into `HistoryRow` (qty = number left of the item name, price = rightmost number, buyer = rightmost word, date d/M or M/d, 12 or 24 h); `PricingController.ImportRetainerHistory` completes inferred sales (`RetainerSaleRecord.SoldAt`/`Buyer`, true net gil), adds unseen rows newer than the oldest tracked sale, skips already imported rows. Parser checked against the screenshot rows in a scratch project (9 pass); addon name `RetainerHistory` and row layout NOT verified in game; if nothing imports, read the plugin log (it prints unknown window names and unreadable row texts). Not tested in game.
- 0.5.4.43: `RecordSales` names announced sales with RetainerId 0 before the gil checks (any such sale from the last 24 h, not only since the last read) and skips gone listings already tied to that retainer's announced sales; `ResolveUnknownSaleRetainers` runs at the end of a retainer traversal (names a sale when exactly one retainer has a matching `PendingSold` entry). The Individual sales filter shows count, units and gil next to it. Cause, from a screenshot: an 18:12 chat sale older than the retainer's last read was missed, so the 18:19 visit recorded the same sale again. Not tested in game. `checks` hung here and `profile-checks` did not build (`SellItem` missing in `AutomationRunSummary.cs` from 0.5.4.42), so neither was run.
- 0.5.4.42: `AutomationRunSummary.Items` (`RunItem`) recorded at the Listed/Repriced/Vendored counters; "Item details" table + Copy in `DrawRunSummary`. Not tested in game.
- 0.5.4.41: `ShowSales` visible-tab toggle (default on); `ListCrystals` defaults to true (saved values kept). Not tested in game.
- 0.5.4.40: Sales tab Retainer filter (by name) and "This session" period (`MainWindow.SessionStartedAt`, set on plugin load and `IClientState.Login`). `RecordSales` rewrites an announced sale with RetainerId 0 to the visited retainer (name, world, listed unit price) when its gone listing matches. Not tested in game.
- 0.5.4.39: `NoteSaleMessage` records online sales from the game's sale notice (ItemPayload + regex; retainer attributed only when one cached listing matches, else RetainerId 0) with `FromGameMessage`; `RecordSales` skips those and keeps gone-but-unpaid listings in `RetainerListingCache.PendingSold` for 1 h with the old gil baseline. Evidence: 07:44 run, Windurst dropped 20→19 listings with stale gil, the +11,635 appeared only after relisting. Regex checked on the message text; not tested in game; JP/DE/FR clients not matched.
- 0.5.4.38: server bar entry always "RP" (scanning only in tooltip) to stop a leftover wide gap. Cause not confirmed in game.
- 0.5.4.37: Sales baseline is now taken before any change each visit (`TryBeginExistingListingScan` always snapshots; `CaptureSalesBaseline` before auto/batch listing), so relisting the same item+quantity no longer masks a sale. First visit after a cache without `Gil` only seeds. Not tested in game; check programs not run (they did not finish within 5 min).
- 0.5.4.36: Sales tab (`DrawSales`). `RefreshRetainerListingCache` now stores retainer gil (`RetainerListingCache.Gil`, via `bridge.TryGetActiveRetainerGil`, tax 3% Kugane/Crystarium/Sharlayan else 5%) and calls `RecordSales`, which diffs the previous vs current listings (same item+HQ+quantity = reprice) and records gone listings as `RetainerSaleRecord` in `PluginConfig.SalesHistory` while the gil rise covers their after-tax value (Allagan Market method). Not tested in game; no unit check.
- 0.5.4.35: listing traversal picker check excludes items at their limit (`ListingLimitReached`: Strife 5 or `ListingCapFor`, counted via `StrifeListedCount(item,0,[])`); the pre-listing `SnapshotAllRetainerListings` runs only if `CarriesLimitedItem()`. Not tested in game.
- 0.5.4.34: reverts the 0.5.4.32/33 Strife overrides. Submarine parts keep the item's own scope/source; `StrifeStrategy` returns MatchLowest when a Strife retainer is cheapest in that snapshot, else null (normal rule). Not tested in game.
- 0.5.4.33: Strife submarine parts (`IsStrifePart`) always use Universalis via `SourceFor`, at least DC scope (`ScopeFor`, Region kept). Strife cheapest → MatchLowest on DC rows; else UndercutByOne on home-world rows only (filtered by `WorldId` in `Calculate`). Not tested in game.
- 0.5.4.32: `StrifeStrategy` in `PricingController`: submarine parts with `StrifeMatchPricing` on use MatchLowest when a Strife retainer is cheapest, else UndercutByOne regardless of `config.PriceStrategy`; other items keep the 0.5.4.31 rule. Not tested in game.
- 0.5.4.31: Strife pricing matches only when the cheapest competing row is a Strife retainer (`CheapestIsStrifeRetainer`), otherwise the normal strategy undercuts. Native market rows carry no retainer names, so Strife IDs come from saved retainer snapshots plus `PluginConfig.StrifeRetainerIds`, learned from Universalis `retainerName` (new `MarketListing.RetainerName`). Unknown Strife IDs are undercut until learned. Not tested in game.
- 0.5.4.30: Strife stock limit is automatic (no popup): `StrifeListedCount` counts only the live own-retainer IDs (saved snapshots of other characters were counted before), skip at `StrifeStockWarningCount` (5) and cap the listing quantity to the rest. The `StrifeStockReviewItem` popup code remains but is no longer triggered. Not tested in game.
- 0.5.4.29: crystal listing (`PluginConfig.ListCrystals`/`CrystalKeepAmount`/`CrystalPerListing`/`CrystalMaxListingsPerType`/`CrystalKeepOverrides`; UI `DrawCrystalListingSettings` under the listing options). `ReadCarriedInventory(includeCrystals)` appends the Crystals container; `PricingController.ApplyCrystalRules` drops crystals at or below the keep amount and pre-creates a `LargeStackListingPlan` so the run splits without the prompt. The open check accepts any crystal dialog quantity within the stack (prefill cap unknown). Not tested in game: whether the retainer sell window opens from the Crystals container, and the largest crystal listing quantity, are unverified.
- 0.5.4.28: per-item listing cap (`PluginConfig.ItemListingCaps`, `ListingCapFor`; UI in `DrawItemListingCap` on Price lookup). Checked in the listing loop in `PricingController` through `StrifeListedCount` (all retainers, run listings now counted by quantity), so manual, batch and automatic runs obey it; automatic all-retainer runs refresh every retainer snapshot first when any cap is set. Not tested in game; `profile-checks` has 3 new config checks (163 pass), the loop itself has no unit check.

- 0.5.4.27: per-item price scope (`ItemPriceScopeOverrides`, `PluginConfig.PriceScopeFor`, UI in `DrawItemScopeOverride` on Price lookup; `workSource` is now derived from `batchSource` plus the item's scope) and one automatic retry of a timed-out approved vendor operation (`vendorRetried`). Not tested in game. `profile-checks` had a stale HQ-minimum check (fixed, 160 pass); the `checks` project hangs on build/run here and was not verified.
- 0.5.4.26: default Strife retainer list extended (config version 19 adds the new names once to existing lists). Changelog is deliberately vague about names. Not tested in game.
- 0.5.4.25: Strife tab (`DrawStrife`, shown only while `StrifeMatchPricing` is on). Manifest `Changelog` holds ONLY the current version's section: Discord posts that whole field, and 0.5.4.22 to 0.5.4.24 wrongly stacked older sections into it. Not tested in game.
- 0.5.4.24: Strife pricing is off by default; config version 18 switches `StrifeMatchPricing` off once for existing settings. Not tested in game.
- 0.5.4.23: Strife stock warning (submarine part with 5+ listed asks skip/continue; `IsSubmarinePartItem` = "-class" name + SubmarinePart row) and automatic all-retainer snapshot before `ListNewItemsAllRetainers` (`strifeListAfterSnapshot`), both only with `StrifeMatchPricing` on. Not tested in game; no unit checks; the chained snapshot-to-listing start and the "+" part names are the unverified parts.
- 0.5.4.22: Strife pricing (`StrifeMatchPricing` + `StrifeRetainerNames`, applied in `PricingController.Calculate(snapshot, item)` via `IsStrifeRetainer`): listed retainers always match the lowest listing. Not tested in game; no unit check. Feed, ZIP and Discord delivery unverified.
- 0.5.4.21: Eligible 1-gil offers can trigger NPC sale review. Downloaded ZIP and stable feed verified. In-game behavior and Discord delivery unverified.
- 0.5.4.20: Repricing refreshes Listings dashboard snapshots, including unchanged prices. Downloaded ZIP and stable feed verified. Discord delivery and in-game behavior remain unverified.
- 0.5.4.19: Marketboard ROI pauses during automation. Downloaded ZIP and stable feed verified. Discord delivery and in-game behavior remain unverified. The 0.5.4.18 tag had mismatched version metadata.
- 0.5.4.17: NQ price review covers cheaper live HQ offers when using NQ sale history or keeping the current asking price. Downloaded ZIP and stable feed verified. Discord delivery and in-game behavior remain unverified.

- Release procedure clarified: after pulling, read both root instruction files before changing a version or releasing.
- 0.5.4.16: on World scope the undercut views (Review undercuts, alerts) prefer a live marketboard check made by automation (LiveMarketObservations, in memory only, 6 h) over Universalis. Not tested in game; the UndercutNotifier scan itself has no unit check.
- 0.5.4.15: the NQ-above-HQ price review now also covers automatic single-item listings (held, nothing listed) and update rows whose price is unchanged; venture-ready notification is on by default again (config version 17 turns it on once for existing settings). Not tested in game; no new unit checks because the logic is in `PricingController`.
- 0.5.4.14: undercut checks and the Listings dashboard refresh pause while any automation, pricing or retainer run is active (`AutomationBusy()` in `Plugin.cs`). Not tested in game. `CHANGELOG.md` was missing 0.5.4.11 to 0.5.4.13, so those entries were backfilled from the release manifests.
- 0.5.4.13: completed-venture popup and collapsible Visible tabs. Downloaded ZIP version and changelog verified against the historical feed at `7e51b04`; positive package timestamp verified. In-game behavior and Discord delivery unverified.
- 0.5.4.10: NQ-above-HQ price review. Not tested in game.
- 0.5.4.6: respects the 4-voyage fleet limit, submarines before airships. Not tested in game.

- 04-12-2026 (Claude): RetainerPricer 0.5.4.54 route plan export/import (MainWindow ImportRoutePlan, RPPlan: prefix). Untested in game.
- 04-12-2026 (Claude): RetainerPricer 0.5.4.55 sub ready notifications, Unlock up to 5 sectors (shortest order), faster LevelUp, multi-character submarines toggle. Untested in game.
- 04-12-2026 (Claude): RetainerPricer 0.5.4.56 route/build hover tooltips. Untested in game.
- Retainer Pricer 0.5.4.57 adds a Strife-only submarine parts listing button. In-game verification is pending.
- Retainer Pricer 0.5.4.58 adds submarine-only repricing, a retainer-storage fallback, and four Strife defaults. Live listing and repricing remain unverified. The separate profile-checks project has pre-existing missing submarine types and host implementations.
- Retainer Pricer 0.5.4.59 adds venture and dashboard visibility controls and removes the separate undercut notifier. In-game verification is pending.
- Retainer Pricer 0.5.4.83 adds a Personnel Officer map flag and Lifestream/vnavmesh travel on the Grand Company tab. In-game verification is pending.
- Retainer Pricer 0.5.4.84 adds Lifestream/vnavmesh status lines on the Grand Company tab. In-game verification is pending.
- Retainer Pricer 0.5.4.85 adds a Profit section under Market > Sales (editable cost per unit, Strife sheet defaults). In-game verification is pending.
- Retainer Pricer 0.5.4.86 adds Profit reset/total fixes and a Grand Company guide + travel-and-turn-in (cap + 300 overshoot). In-game verification is pending.
- Retainer Pricer 0.5.4.87 automates officer talk, menu pick and Expert Delivery tab (callback 0,2 unverified). In-game verification is pending.
- Retainer Pricer 0.5.4.88 adds Stop for the Grand Company turn-in (tab, guide, shared status bar). 0.5.4.87 automation was confirmed working by the user; Stop is unverified.
- Retainer Pricer 0.5.4.89 adds the GC seal summary, Sales custom range and header tooltips, and a Recent results list. In-game verification is pending.
- Retainer Pricer 0.5.4.90 halves the retainer dialogue click delay to 250 ms. Watch for runs stopping with 'dialogue did not advance'; revert to 500 ms if so.
- Retainer Pricer 0.5.4.91 fixes the custom Sales range DST offset (bounds used today's UTC offset). Not verified in game.
- Retainer Pricer 0.5.4.92 makes the GC turn-in skip refused items and protects crafted gear-set items. Not verified in game.
- Retainer Pricer 0.5.4.93 limits the melded-materia pricing warning to equipment (defensive guard, bug not reproduced). Not verified in game.
