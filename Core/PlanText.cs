namespace EmbedItems.Core;

/// <summary>Plain-language description of a scan result, shared by the UI and the command line.</summary>
public static class PlanText
{
    public static string StateLabel(ItemState state) => state switch
    {
        ItemState.WillEmbed => "will embed",
        ItemState.WillUpdate => "will update",
        ItemState.WillRestoreFiles => "files missing",
        ItemState.UpToDate => "embedded",
        ItemState.WillAddUnchanged => "will add",
        ItemState.EmbeddedByOthers => "embedded by game",
        ItemState.NotFound => "not found",
        ItemState.CannotEmbed => "CAN'T EMBED",
        ItemState.WillUsePlaceholder => "will replace",
        ItemState.IsPlaceholder => "placeholder",
        _ => state.ToString(),
    };

    public static string FileStateLabel(MapFileState state) => state switch
    {
        MapFileState.InMap => "in map",
        MapFileState.WillAdd => "will add",
        MapFileState.WillUpdate => "will update",
        MapFileState.Missing => "missing",
        MapFileState.WillRemove => "will remove",
        MapFileState.Unused => "not used",
        _ => state.ToString(),
    };

    /// <summary>"12.3 KB" style size.</summary>
    public static string Size(long bytes) =>
        bytes < 1024 ? $"{bytes} B" : bytes < 1024 * 1024 ? $"{bytes / 1024.0:0.#} KB" : $"{bytes / (1024.0 * 1024):0.#} MB";

    /// <summary>
    /// Scan result, one line per item. Conventions the UI colors by: warnings start with "!",
    /// items that can't be embedded contain "can't be embedded".
    /// </summary>
    public static IEnumerable<string> Describe(MapPlan plan)
    {
        yield return $"{Path.GetFileName(plan.MapPath)}  (map name \"{plan.MapName}\")";
        foreach (var w in plan.Warnings) yield return "  ! " + w;
        if (plan.Items.Count == 0) yield return "  No custom items are placed in this map.";

        var shown = new HashSet<string>();
        foreach (var item in plan.Items)
        {
            yield return $"  {ItemName(item)}: {ItemText(item)}";
            foreach (var n in item.Notes.Where(shown.Add)) yield return "      - " + n;   // items share files: each note once
        }
        if (plan.StaleFiles.Count > 0)
            yield return $"  {plan.StaleFiles.Count} file(s) in the map are no longer used and will be removed.";
        if (plan.Reembed)
            yield return "  Re-embed everything: all files in the map will be written again (smaller, same content).";
    }

    public static string ItemName(ItemPlan item) => $"Items\\{PathUtils.ToRef(item.OriginalPath)} ({item.PlacedCount}x)";

    public static string ItemText(ItemPlan item) =>
        item.State == ItemState.CannotEmbed ? "can't be embedded. " + item.Summary : item.Summary;

    /// <summary>What embedding did to an item (only for items that changed).</summary>
    public static string Done(ItemPlan item) => item.State switch
    {
        ItemState.WillEmbed => $"embedded as {PathUtils.ToRef(item.EmbeddedName ?? "")} with {item.FileCount} file(s)",
        ItemState.WillUpdate => $"updated {PathUtils.ToRef(item.EmbeddedName ?? "")} from your Items folder",
        ItemState.WillRestoreFiles => $"put back {item.FilesToWrite.Count} missing file(s) of {PathUtils.ToRef(item.EmbeddedName ?? "")}",
        ItemState.WillAddUnchanged => "added to the map unchanged",
        ItemState.WillUsePlaceholder => "replaced by a placeholder",
        _ => item.Summary,
    };

    /// <summary>One line for folder scan lists.</summary>
    public static string Short(MapPlan plan)
    {
        var parts = new List<string>();
        void Add(int n, string what) { if (n > 0) parts.Add($"{n} {what}"); }
        Add(plan.Items.Count(i => i.State is ItemState.WillEmbed or ItemState.WillAddUnchanged), "to embed");
        Add(plan.Items.Count(i => i.State == ItemState.WillUpdate), "outdated");
        Add(plan.Items.Count(i => i.State == ItemState.WillRestoreFiles), "missing files");
        Add(plan.Items.Count(i => i.State == ItemState.CannotEmbed), "can't embed");
        Add(plan.Items.Count(i => i.State == ItemState.UpToDate), "embedded");
        Add(plan.Items.Count(i => i.State == ItemState.WillUsePlaceholder), "to replace by placeholders");
        Add(plan.Items.Count(i => i.State == ItemState.IsPlaceholder), "placeholders");
        if (plan.Reembed) parts.Add("re-embed");
        if (!plan.Validated) parts.Add("not validated");
        return parts.Count == 0 ? "nothing to embed" : string.Join(", ", parts);
    }
}
