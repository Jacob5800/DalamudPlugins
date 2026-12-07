# Achievement Progress

A Dalamud API 15 plugin that lists the FFXIV achievements you are closest to finishing, with the exact current/needed counts the game reports.

The game's own Achievements window has a Near Completion page, but it shows only about 20 picks. This plugin goes further: it reads progress for every multi-step achievement in the categories you choose and lists everything at or above your percent threshold.

## Features

- **Almost done** list of incomplete achievements at or above a minimum percent (default 80%), with current / needed, a progress bar, the count left, points and when the count was last read.
- Sort by any column (percent, count left, name, category, points, last read).
- Search by name, description or category, and filter by group (Battle, Character, Items, ...) and category.
- **Categories** tab: switch whole groups or single categories off; they are neither scanned nor listed. New categories from patches are on by default.
- The game's own Near Completion picks are always scanned first and marked in the tooltip.
- Per-row **Refresh** (re-read one count) and **Open** (show it in the game's Achievements window).
- Counts are saved per character, so later scans only re-read entries older than the re-read age (default 24 h).
- Counts the game receives while you browse its own Achievements window are recorded too.

## Use in game

1. Open the window with `/achprogress`. In Settings, enable **Show AP button on the server info bar** for a clickable shortcut.
2. Press **Scan**. The first full scan reads every incomplete multi-step achievement in your enabled categories, one request at a time (1.5 s apart by default). With every category on this can take a while the first time; the remaining time is shown and **Stop** cancels. Switch off categories you do not care about to make it shorter.
3. **Quick scan** reads only the game's own Near Completion picks.
4. Raise or lower **Min %** to widen or narrow the list.

If the status line says the completion list did not load, open the game's Achievements window once and scan again.

## Leves and Levefarmer (optional, off by default)

Enable **Leves tab and Levefarmer** in Settings to add a **Leves** tab.

**Browse** lists every leve. Choose Battle, Gathering or Crafting, then a zone, and search by leve, job or item. Each leve shows whether you have completed it, with done/total counts per type and zone, its level, job, the items it needs (and how many you have) and its rewards.

**Queue** runs crafting and fisher delivery leves you queued from the list. For each leve the farmer teleports to the levemete's zone, mounts for long walks, accepts every queued leve of the same type at that levemete, then delivers each at its client (repeat deliveries included). It keeps going until each leve's run count is reached or your items or allowances run out. You can keep some allowances back, or stop after the current leve.

Battle leves and miner/botanist leves are listed and tracked, but the farmer does not run them.

Dependencies for the farmer: [vnavmesh](https://github.com/awgil/ffxiv_navmesh) (walking) and [TextAdvance](https://github.com/NightmareXIV/TextAdvance) (dialogue). Both must be installed and loaded. While the farmer runs it takes TextAdvance's external control, and gives it back when it stops. Any step that takes too long stops the farmer with a message in chat.

## How it reads progress

The game client asks the server for one achievement's progress at a time (this is what happens when you click an achievement in the Achievements window). The plugin sends the same request, paced by the **Pause between requests** setting, and records each reply. It also loads the game's completion list and Near Completion list the same way the Achievements window does. Nothing is sent anywhere else.

## Build

Requires the local Dalamud API 15 SDK and the .NET SDK used by that install.

```powershell
dotnet build .\AchievementProgress.csproj
dotnet run --project .\tests\AchievementProgressChecks.csproj
```

The plugin build writes to `dist/dev`. Add `dist/dev/AchievementProgress.dll` in Dalamud Settings → Experimental → Dev Plugin Locations.
