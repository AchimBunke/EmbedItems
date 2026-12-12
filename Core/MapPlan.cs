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
    /// Re-embed everything: write every file already in the map again with the current cleanup (no icons,
    /// uncompressed item bodies, smallest zip), even when nothing else changed. Content stays the same.
    /// </summary>
    public bool ReembedAll { get; init; }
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
}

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

    public bool Changes => State is ItemState.WillEmbed or ItemState.WillUpdate or ItemState.WillRestoreFiles or ItemState.WillAddUnchanged;

    /// <summary>True once the item is (or will be) embedded by EmbedItems under its own name (placed objects point to it).</summary>
    internal bool IsOurs => State is ItemState.WillEmbed or ItemState.WillUpdate or ItemState.WillRestoreFiles or ItemState.UpToDate or ItemState.WillAddUnchanged;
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

    /// <summary>Some placed objects still point to the original item instead of the embedded copy.</summary>
    internal bool NeedsRedirect => Items.Any(i => i.IsOurs && i.PlacedIds.Any(id => !id.Equals(i.EmbeddedName, StringComparison.OrdinalIgnoreCase)));

    /// <summary>All files already in the map will be written again (EmbedOptions.ReembedAll, map has embedded files).</summary>
    public bool Reembed { get; init; }

    public bool NeedsWork => Items.Any(i => i.Changes) || NeedsRedirect || StaleFiles.Count > 0 || Reembed;

    public bool HasNotEmbedded => Items.Any(i => i.State is ItemState.WillEmbed or ItemState.WillAddUnchanged);
    public bool HasMissingFiles => Items.Any(i => i.State == ItemState.WillRestoreFiles);
    public bool HasOutdated => Items.Any(i => i.State == ItemState.WillUpdate);
}
