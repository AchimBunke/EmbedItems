using GBX.NET;
using GBX.NET.Engines.Game;

namespace EmbedItems.Core;

public sealed record EmbedOptions
{
    /// <summary>Replace items embedded by EmbedItems with the current version from the Items folder (when found).</summary>
    public bool OverwriteFromDisk { get; init; } = true;

    /// <summary>Save over the original map instead of writing "&lt;name&gt; (embedded).Map.Gbx" next to it.</summary>
    public bool ReplaceOriginal { get; init; }

    /// <summary>New map name (the name shown in game). Null or empty keeps the current name.</summary>
    public string? MapName { get; init; }

    /// <summary>
    /// Instead of MapName: every map keeps its own name, with " (embedded)" or " (placeholders)" at the end. For
    /// embedding several maps; a map that has nothing to embed isn't written just for its name.
    /// </summary>
    public bool AddNameSuffix { get; init; }

    /// <summary>
    /// Re-embed everything: write every file already in the map again with the current cleanup (no icons unless
    /// KeepIcons, uncompressed item bodies, smallest zip), even when nothing else changed. Content stays the same.
    /// </summary>
    public bool ReembedAll { get; init; }

    /// <summary>
    /// Keep the items' icons, so items extracted from the map show them in the editor's item browser. Items already
    /// in the map without icon get it back from the Items folder (needs OverwriteFromDisk).
    /// </summary>
    public bool KeepIcons { get; init; }

    /// <summary>
    /// For maps several people work on: items that use extra files are replaced by placeholder boxes (Placeholder)
    /// instead of being embedded. Without this option, placeholders in the map are replaced by the real items again.
    /// </summary>
    public bool Placeholders { get; init; }
}

public enum ItemState
{
    /// <summary>From the Items folder; will be embedded with its files (moved to the Items root if it has to).</summary>
    WillEmbed,
    /// <summary>Embedded by EmbedItems before; will be replaced by the newer version from the Items folder.</summary>
    WillUpdate,
    /// <summary>Embedded by EmbedItems, but files are missing (map saved in the editor); they will be added again.</summary>
    WillRestoreFiles,
    /// <summary>Embedded by EmbedItems and complete.</summary>
    UpToDate,
    /// <summary>
    /// Uses no extra files and is not in the map yet; its file is added unchanged at its own path, like the editor does
    /// when saving. Needed for maps that are never saved in the editor (e.g. generated ones). It gets a row in the
    /// map's EmbedTable like any other file, so later it is updated like the others.
    /// </summary>
    WillAddUnchanged,
    /// <summary>Embedded by the game or another tool; left alone.</summary>
    EmbeddedByOthers,
    /// <summary>Neither embedded nor in the Items folder (stock item, or missing).</summary>
    NotFound,
    /// <summary>Can't work when embedded (see the summary); left unchanged.</summary>
    CannotEmbed,
    /// <summary>Uses extra files; its placed objects will use a placeholder box (EmbedOptions.Placeholders).</summary>
    WillUsePlaceholder,
    /// <summary>A placeholder in the map that stays: wanted, or the real item isn't in the Items folder.</summary>
    IsPlaceholder,
}

/// <summary>What happens to one file of the map's embedded zip (see MapPlan.FilesOf / OtherFiles).</summary>
public enum MapFileState
{
    /// <summary>In the map and kept as it is.</summary>
    InMap,
    /// <summary>Not in the map yet; will be added.</summary>
    WillAdd,
    /// <summary>In the map; will be written again (newer version, or references fixed).</summary>
    WillUpdate,
    /// <summary>Needed but neither in the map nor written (e.g. files the game didn't embed with its items).</summary>
    Missing,
    /// <summary>In the map; will be removed (an older copy nobody uses anymore).</summary>
    WillRemove,
    /// <summary>In the map, but no placed item uses it; left alone.</summary>
    Unused,
}

/// <summary>
/// One file of the map's embedded zip. Entry is Items-relative; Original is where it came from in the Items folder
/// (null = same as Entry or unknown). InItems false: an entry outside the zip's Items folder (e.g. Blocks\...),
/// Entry is then its path in the zip.
/// </summary>
public sealed record MapFile(string Entry, string? Original, MapFileState State, long Size, bool InItems = true);

/// <summary>What happens to one placed item model.</summary>
public sealed class ItemPlan
{
    /// <summary>Path relative to the Items folder where the item lives on disk (or came from).</summary>
    public required string OriginalPath { get; init; }

    /// <summary>Zip entry of the item in the map (Items-relative): its original path, or e.g. "Tree_3fa2c1d4.Item.Gbx" in the root.</summary>
    public string? EmbeddedName { get; set; }

    public ItemState State { get; set; }
    public string Summary { get; set; } = "";
    public List<string> Notes { get; } = [];

    /// <summary>Files that got another path in the map. Nothing to act on and often hundreds, so only the UI's tooltip shows them.</summary>
    public List<string> PathNotes { get; } = [];

    /// <summary>How many objects in the map use this item.</summary>
    public int PlacedCount { get; set; }

    /// <summary>Number of files (besides the item) it uses.</summary>
    public int FileCount { get; set; }

    // --- used when embedding -------------------------------------------------------------------------------

    /// <summary>Item ids of placed objects that should point to the embedded item afterwards.</summary>
    internal HashSet<string> PlacedIds { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Ident of the embedded item; placed objects must carry the same author.</summary>
    internal Ident? Ident { get; set; }

    /// <summary>Files to write into the map, the item included (zip entry, Items-relative -> content).</summary>
    internal Dictionary<string, byte[]> FilesToWrite { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>All zip entries the item needs after embedding, itself included (to know which old files nobody uses anymore).</summary>
    internal HashSet<string> NeededFiles { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>EmbedTable rows of those files.</summary>
    internal List<EmbedTable.Row> Rows { get; } = [];

    /// <summary>Entry of an item the game embedded (not ours) to remove because it is now embedded properly under EmbeddedName.</summary>
    internal string? OldZipKey { get; set; }

    public bool Changes => State is ItemState.WillEmbed or ItemState.WillUpdate or ItemState.WillRestoreFiles or ItemState.WillAddUnchanged or ItemState.WillUsePlaceholder;

    /// <summary>True once the item is (or will be) embedded by EmbedItems under its own name (placed objects point to it).</summary>
    internal bool IsOurs => State is ItemState.WillEmbed or ItemState.WillUpdate or ItemState.WillRestoreFiles or ItemState.UpToDate or ItemState.WillAddUnchanged
        or ItemState.WillUsePlaceholder or ItemState.IsPlaceholder;

    /// <summary>Its placed objects are placeholders now and will use the real item.</summary>
    public bool ReplacesPlaceholder => IsOurs && State != ItemState.WillUsePlaceholder && State != ItemState.IsPlaceholder
        && PlacedIds.Any(id => Placeholder.OriginalOf(id) is not null);
}

/// <summary>Result of scanning a map: what embedding would do. Embedder.Apply carries it out.</summary>
public sealed class MapPlan
{
    public required string MapPath { get; init; }
    public required string MapName { get; init; }

    /// <summary>False if the map has no author time. Such maps must be validated in the editor before playing.</summary>
    public bool Validated { get; init; }

    public List<ItemPlan> Items { get; } = [];
    public List<string> Warnings { get; } = [];

    internal Gbx<CGameCtnChallenge> Gbx { get; init; } = null!;   // always set by MapPlanner

    /// <summary>Map entries EmbedItems wrote earlier that no item needs anymore (older versions, items no longer placed).</summary>
    internal HashSet<string> StaleFiles { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The EmbedTable to store with the map, by zip entry.</summary>
    internal Dictionary<string, EmbedTable.Row> Rows { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Folder links whose files are in the map under their real path (stored with the table, Extract makes them again).</summary>
    internal List<FolderLink> Links { get; } = [];

    /// <summary>Some placed objects still point to the original item instead of the embedded copy.</summary>
    internal bool NeedsRedirect => Items.Any(i => i.IsOurs && i.PlacedIds.Any(id => !id.Equals(i.EmbeddedName, StringComparison.OrdinalIgnoreCase)));

    /// <summary>All files already in the map will be written again (EmbedOptions.ReembedAll, map has embedded files).</summary>
    public bool Reembed { get; init; }

    public bool NeedsWork => Items.Any(i => i.Changes) || NeedsRedirect || StaleFiles.Count > 0 || Reembed;

    /// <summary>Sizes of the files in the map's embedded zip as it is now, by entry.</summary>
    internal Dictionary<string, long> ZipSizes { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Zip entries outside its Items folder (EmbedItems never touches them), by path in the zip.</summary>
    internal Dictionary<string, long> ZipOutsideItems { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The map's EmbedTable as it is now, by zip entry.</summary>
    internal Dictionary<string, EmbedTable.Row> OldRows { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The files of the item in the map after embedding: the item itself first, then everything it uses (a file
    /// shared by several items is listed with each), and the game's copy it replaces, if any.
    /// </summary>
    public List<MapFile> FilesOf(ItemPlan item)
    {
        var entries = item.NeededFiles.ToList();
        if (entries.Count == 0 && ZipSizes.ContainsKey(item.OriginalPath)) entries.Add(item.OriginalPath);
        var first = item.EmbeddedName ?? item.OriginalPath;
        var files = entries
            .OrderBy(e => e.Equals(first, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(e => e, StringComparer.OrdinalIgnoreCase)
            .Select(e => FileOf(item, e))
            .ToList();
        if (item.OldZipKey is { } old && ZipSizes.TryGetValue(old, out var size))
            files.Add(new MapFile(old, null, MapFileState.WillRemove, size));
        return files;
    }

    /// <summary>Files in the map that no placed item uses: older copies that will be removed, and files of others (left alone, also those outside Items).</summary>
    public List<MapFile> OtherFiles()
    {
        var claimed = new HashSet<string>(Items.SelectMany(i => FilesOf(i).Select(f => f.Entry)), StringComparer.OrdinalIgnoreCase);
        return ZipSizes
            .Where(z => !claimed.Contains(z.Key))
            .OrderBy(z => z.Key, StringComparer.OrdinalIgnoreCase)
            .Select(z => new MapFile(z.Key, OriginalOf(OldRows.GetValueOrDefault(z.Key)),
                                     StaleFiles.Contains(z.Key) ? MapFileState.WillRemove : MapFileState.Unused, z.Value))
            .Concat(ZipOutsideItems.OrderBy(z => z.Key, StringComparer.OrdinalIgnoreCase)
                .Select(z => new MapFile(z.Key, null, MapFileState.Unused, z.Value, InItems: false)))
            .ToList();
    }

    MapFile FileOf(ItemPlan item, string entry)
    {
        bool inMap = ZipSizes.TryGetValue(entry, out var size);
        var row = item.Rows.FirstOrDefault(r => r.Entry.Equals(entry, StringComparison.OrdinalIgnoreCase)) ?? OldRows.GetValueOrDefault(entry);
        if (item.FilesToWrite.TryGetValue(entry, out var bytes))
            return new MapFile(entry, OriginalOf(row), inMap ? MapFileState.WillUpdate : MapFileState.WillAdd, bytes.Length);
        return new MapFile(entry, OriginalOf(row), inMap ? MapFileState.InMap : MapFileState.Missing, inMap ? size : 0);
    }

    static string? OriginalOf(EmbedTable.Row? row) => row is { Moved: true } ? row.Original : null;

    public bool HasNotEmbedded => Items.Any(i => i.State is ItemState.WillEmbed or ItemState.WillAddUnchanged or ItemState.WillUsePlaceholder);
    public bool HasMissingFiles => Items.Any(i => i.State == ItemState.WillRestoreFiles);
    public bool HasOutdated => Items.Any(i => i.State == ItemState.WillUpdate);
}
