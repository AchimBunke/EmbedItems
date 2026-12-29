# Changelog

The app shows the new entries once after an update (Help > Changelog shows all of them).
Each version starts with a "## <version>" line; everything up to the next one belongs to it.

## 3.5.0

- New button "Restore items" in the Map tab (command line: `restore`), the opposite of embedding: placeholders and
  embedded items become the normal items in your Items folder again, and nothing is embedded. For editing such a map
  with the real items. Items you don't have stay as they are. Saved as "<name> (restored).Map.Gbx".

## 3.4.0

- New option "Use placeholders" (`--placeholders`) for maps several people edit: items that use extra files are
  replaced by boxes of the same size. The editor keeps those on every save, so nobody loses the placed items when
  someone without the item files saves the map. Embedding the finished map without the option puts the real items back.
- Maps with hundreds of items no longer flood the messages: notes about changed paths are only in the item's tooltip,
  other notes are shown once per map, and the window no longer stays busy after the work is done.
- The messages appear one after another while the map is being embedded, not all at once at the end.
- The Folder and Watch tabs can add "(embedded)" or "(placeholders)" to the map names too. Like in the Map tab, this is
  on when saving as new file and off when replacing the original map.
- Watch no longer embeds the file it just wrote a second time.

## 3.3.0

- New option "Keep item icons" (`--keep-icons`, off by default): embeds items with their icons, so items extracted
  from the map have them in the editor's item browser. Useful for sharing items through a map. Items embedded without
  icon before get it back from your Items folder. Makes the map a bit bigger.

## 3.2.0

- Folder links (junctions) in the Items folder: a file reached through a link is embedded once, under its real
  path, instead of a second copy under the link's path. The map remembers the link, and Extract makes it again
  (a junction, no admin rights needed), so extracted items use it like before. Useful for items deep in folders:
  the game only places items whose files are at most 4 folders above them, and a link to a shared asset library
  keeps that short without copying the files.
- Embedding a map that has such a second copy from an older version replaces it with the single copy.

## 3.1.0

- Map tab: "Show all files" (off by default) also lists every file embedded in the map (textures, images,
  meshes, materials, ...): under each item the files it uses, with their state, size and where they came from.
  A file several items share is stored once; it is listed in full under the first item and marked "shared" under
  the others. At the end come the files no placed item uses (older copies that embedding removes, files of others).

## 3.0.0

- Every file follows the same rule now, items and the files they use alike: a file keeps its path when everything it
  uses is below its folder, otherwise it moves to the map's Items root (`<name>_<id>.<ext>`), and the files using it
  follow. So files that use files elsewhere in your Items folder (for example a shared part using a texture in a
  library folder) can be embedded now; before, such an item couldn't be embedded.
- Items whose files are all below them keep their own path in the map instead of moving to the root.
- Where each file came from is stored in the map's metadata instead of the item's Description. It survives an editor
  save, so embedding again knows exactly which files went missing. Extract rebuilds your original folders from it.
- Files of embedded items that are no longer placed in the map are removed when embedding.
- Maps embedded with older versions are still read (from the Description line) and keep their layout.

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
