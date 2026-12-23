# EmbedItems

Embeds the custom items used in a Trackmania map into the map file, **together with every file they use**
(meshes, textures, materials, ...), so other players see them without having your Items folder.
It can also update embedded items from your Items folder, repair maps after an editor save, and extract
embedded items back to their original place.

## Download

From the [Releases](../../releases) page:

- **`EmbedItems.exe`**: the app. Double-click it.
- **`EmbedItemsCli.exe`**: the command line version, with the same features (for scripts or automation).

Both are single self-contained files (no .NET install needed). Put them anywhere.

## Before you start

1. **Validate your map** in the editor first. Only validated maps can be played directly.
2. Embed it with EmbedItems. The result is saved as `<name> (embedded).Map.Gbx` next to it (or over the original,
   if you choose). The map name in game stays the same unless you change it.
3. **Share the embedded map as it is.** If you open and save it in the editor, the game removes the embedded
   files again. That's not a problem: just embed that map once more and they're back.

## Using the app

- **Map tab**: choose a map. EmbedItems scans it and lists every custom item and what will happen to it.
  - **Embed** writes the embedded map.
  - **Extract items...** writes the items embedded in a map back to their original place in your Items
    folder (or any folder you choose), together with their files. Existing files are skipped unless you tick
    "Overwrite existing files".
- **Folder tab**: scans all maps below a folder and lists those that need embedding (choose what to look for:
  items not embedded yet, embedded items with missing files, embedded items older than your Items folder).
  Tick the ones you want and press **Embed selected**.
- **Watch tab**: embeds every map you save in the editor, automatically.
- **Embed options** (top):
  - *Update embedded items from my Items folder* (on by default): items embedded before are replaced by the
    current version from your Items folder. Off: they're kept and only missing files are put back.
  - *Re-embed everything*: writes every file already in the map again, even when nothing changed (item icons
    removed, current compression). Use it to make maps embedded with older versions smaller. With it, the
    Folder tab lists every map that has embedded files.
  - *Keep item icons* (off by default): for sharing items through a map, so that items extracted from it have their
    icon in the editor. Makes the map a bit bigger. Items embedded without icon before get it back from your Items
    folder (when updating from it is on).
  - *Save as new file* or *Replace the original map*.

You can also drop a map onto `EmbedItems.exe` to open it.

**Updates**: at the first start the app asks whether it may check for new versions. If you agree, it asks GitHub
at most once a day (a normal web request to the release page, no personal data) and shows an entry at the right
of the menu bar when a new release exists. Nothing is downloaded automatically. Under **Help**, *Check for updates
at start* changes your answer and *Check for updates* checks right away. The command line never checks.

**What's new**: the first start after an update shows what changed (from [CHANGELOG.md](CHANGELOG.md)).
*Don't show again* turns that off; *Help > Show changes after updates* turns it back on, and *Help > Changelog*
shows all versions.

## Command line

```
EmbedItemsCli scan <map> [<map> ...]                    show what embedding would do, change nothing
EmbedItemsCli embed <map> [<map> ...] [embed options]   embed
EmbedItemsCli scan-folder <folder> [--filter <list>] [--embed] [embed options]
EmbedItemsCli extract <map> [--target <ItemsFolder>] [--overwrite]
EmbedItemsCli watch [<mapsFolder>] [embed options]

Embed options:
  --no-overwrite        keep items embedded earlier as they are (only put back missing files)
  --replace             save over the original map
  --reembed             write every file already in the map again (icons removed, current compression)
  --keep-icons          keep the items' icons, so extracted items have them (map gets a bit bigger)
  --map-name <name>     new map name (default: unchanged)

--filter <list>         not-embedded, missing, outdated, all (default: all)
--tm <folder>           your Trackmania folder (the one containing Items\), if auto-detection fails
```

## What happens to an item

Trackmania only loads an embedded file's dependencies if they are **below that file's own folder** in the map.
A part in `Items\Trees\_Shared\` that uses `Items\_Assets\Tex.Texture.Gbx` therefore doesn't work when simply copied
into the map. EmbedItems places every file (items and the files they use alike) by one rule:

- A file whose references all lead below its own folder keeps its path, so items that share a file share one copy.
- A file with a reference above its own folder moves to the map's **Items root** as `<name>_<id>.<ext>` (for example
  `Tree_3fa2c1d4.Item.Gbx`), where every other file is below it. Its references are rewritten for its new place.
- Files that use a moved file get their references rewritten too; if that leaves them pointing above their own folder,
  they move as well, up to the items. Files below a moved file keep their paths.
- Where each file came from is stored in the map's metadata (a script metadata trait named `EmbedItems`: zip entry,
  original path, and a hash of the file on disk). That's how EmbedItems sees which files changed in your Items folder
  or went missing after an editor save, and how Extract puts every file back where it was. Files in the map that
  aren't listed there were put there by the game or another tool and are left alone. Maps embedded with versions
  before 3.0 stored the original path in each item's description instead; those are still read.
- The item's author is never changed (items whose author was changed afterwards don't show in play mode).
- Like the editor does when it embeds items, their icons are left out (they're only for the editor's item
  browser). Items extracted from such a map have no icon until you save them in the item editor again. Turn on
  *Keep item icons* (`--keep-icons`) to embed the icons too.
- The map is kept as small as possible: items are stored uncompressed inside the map's zip (it compresses them
  better), and the zip is written in two ways (the classic one and libdeflate); the smaller map file is saved.
  Extracted Gbx files are therefore uncompressed; the game reads them the same way.
- Items without extra files that aren't in the map yet are added unchanged at their own path, the way the editor
  does when saving. So a map that never went through the editor (for example a generated one) is complete too.
- Textures named by custom materials (UserTextures / BaseTexture, `Items\...` paths) are embedded at that path.
  Moving items never read those from the map, only from the Items folder.

An item can't be embedded (and is reported and left unchanged) when it, or a file it uses, references a file
outside your Items folder.

Custom blocks aren't supported yet.

## Building

```
dotnet test Tests/EmbedItems.Tests.csproj
dotnet publish App/EmbedItems.App.csproj -c Release -o publish
dotnet publish Cli/EmbedItems.Cli.csproj -c Release -o publish
```

Projects: `Core` (all embedding logic), `App` (WinForms UI), `Cli` (command line), `Tests`.

## Credits

- [GBX.NET](https://github.com/BigBang1112/gbx-net) by BigBang1112, for reading and writing Gbx files (MIT)
- GBX.NET.LZO and [NativeSharpLzo](https://github.com/BigBang1112/NativeSharpLzo), for Gbx LZO compression (GPL-3.0-or-later)
- [LZO](https://www.oberhumer.com/opensource/lzo/) by Markus F.X.J. Oberhumer (GPL)
- Developed with help from [Claude](https://claude.ai) by Anthropic

## License

EmbedItems is licensed under the [GNU General Public License v3.0 or later](LICENSE).
It has to be, because the exes bundle GBX.NET.LZO / NativeSharpLzo, which are GPL-3.0-or-later.
