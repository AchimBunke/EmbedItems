# Changelog

The app shows the new entries once after an update (Help > Changelog shows all of them).
Each version starts with a "## <version>" line; everything up to the next one belongs to it.

## 2.3.0

- Smaller maps: items are stored without their icons (like the editor does when it embeds items), and the map is
  compressed in two ways (the classic one and libdeflate); the smaller file is saved. Typically 3-10% smaller.
- New option "Re-embed everything" (`--reembed`): writes every file already in a map again with the current
  compression, even when nothing else changed. Makes maps embedded with older versions smaller.
- Items extracted from a map have no icon until you save them in the item editor again.
- After an update the app shows what changed once ("Don't show again" turns it off). Help > Changelog shows all
  versions.

## 2.2.0

- Help menu: check for updates (at most once a day, if you allow it at the first start) and an About window.
- When a new version exists, an entry at the right of the menu bar links to its release page. Nothing is
  downloaded automatically.

## 2.1.0

- Textures named by custom materials (UserTextures / BaseTexture) are embedded too.
- Items that use no extra files are added to maps that never went through the editor (e.g. generated maps).

## 2.0.0

- New app with Map, Folder and Watch tabs, and a command line version with the same features.
- Items that use extra files are moved to the map's Items root, so every file they need is found in game.
- Re-embedding repairs maps saved in the editor and updates items from your Items folder.
- Folder scans are much faster; double-click or right-click items and maps to show them in Explorer.

## 1.0.0

- First release.
