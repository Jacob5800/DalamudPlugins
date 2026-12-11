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

**Queue** runs the leves you queued from the list. For each leve the farmer teleports to the levemete's zone, mounts for long walks and accepts every queued leve of the same type at that levemete. It keeps going until each leve's run count is reached or your items or allowances run out. You can keep some allowances back, or stop after the current leve.

- **Crafting and fisher leves** are delivered at their client, repeat deliveries included.
- **Battlecraft leves** are started at their start point (normal difficulty). The farmer then targets the leve's monsters and moves into range. If more queued battle leves wait in the same zone, it stays in the field after a leve; otherwise it returns to the levemete. Choose how it fights under **Battle leve combat**:
  - **BossMod**: activates a BossMod autorotation preset (default `VBM Default`) during the leve.
  - **RotationSolver**: runs RotationSolver Reborn while the farmer picks the targets.
  - **Manual**: the farmer does not attack; you, or your own rotation plugin, fight. It can still move to and target the monsters for you.

Grand Company leves and miner/botanist leves are listed and tracked, but the farmer does not run them.

Dependencies for the farmer: [vnavmesh](https://github.com/awgil/ffxiv_navmesh) (walking) and [TextAdvance](https://github.com/NightmareXIV/TextAdvance) (dialogue). Both must be installed and loaded. Battle leves also need [BossMod](https://github.com/awgil/ffxiv_bossmod) or [RotationSolver Reborn](https://github.com/FFXIV-CombatReborn/RotationSolverReborn), unless combat is set to Manual. While the farmer runs it takes TextAdvance's external control, and gives it back when it stops. Any step that takes too long stops the farmer with a message in chat.

## Hunting Log (optional, off by default)

Enable the Hunting Log tab in Settings. It shows the current rank of your class/job or Grand Company hunting log with kills read from the game. Press Start to hunt the open entries: it teleports to each monster's zone, walks to the area the log names with vnavmesh, targets the monster and lets BossMod, RotationSolver Reborn or Wrath Combo fight. It stops when the rank is done, on death, a duty pop, a missing plugin or the Stop button, and switches the combat plugin off again. Monsters inside dungeons are skipped.

## How it reads progress

The game client asks the server for one achievement's progress at a time (this is what happens when you click an achievement in the Achievements window). The plugin sends the same request, paced by the **Pause between requests** setting, and records each reply. It also loads the game's completion list and Near Completion list the same way the Achievements window does. Nothing is sent anywhere else.

## Build

Requires the local Dalamud API 15 SDK and the .NET SDK used by that install.

```powershell
dotnet build .\AchievementProgress.csproj
dotnet run --project .\tests\AchievementProgressChecks.csproj
```

The plugin build writes to `dist/dev`. Add `dist/dev/AchievementProgress.dll` in Dalamud Settings â†’ Experimental â†’ Dev Plugin Locations.

If Oakwood travel times out, take the ferry from Upper La Noscea (25.9, 26.6), then restart the hunt.

Search the Dalamud log for [HuntingLog] to see navigation requests and travel timeouts.

Hunting Log prioritizes nearby unfinished targets in the current rank.

Use **Copy approach position** or **Recent route stalls** in Hunting Log to report routing issues. The /achprogress huntpos command prints your current territory and world coordinates.

Hunting Log waits for combat to clear before choosing the next target.

The Ixali Fearcaller route uses its spawn area at X:31, Y:28 in Coerthas Central Highlands.
