using System.IO.Compression;

namespace EmbedItems.Core;

public static class Embedder
{
    const string EmbeddedSuffix = " (embedded)";
    const string PlaceholderSuffix = " (placeholders)";

    /// <summary>What the names of new files and maps end with.</summary>
    public static string Suffix(bool placeholders) => placeholders ? PlaceholderSuffix : EmbeddedSuffix;

    /// <summary>The name without the suffix of an embedded, placeholder or restored copy.</summary>
    public static string WithoutSuffix(string name)
    {
        foreach (var suffix in new[] { EmbeddedSuffix, PlaceholderSuffix, Restorer.Suffix })
            if (name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) name = name[..^suffix.Length];
        return name;
    }

    /// <summary>Plans and embeds one map. Returns the written file, or null if nothing had to change.</summary>
    public static string? EmbedFile(string mapPath, TrackmaniaFolder tm, EmbedOptions options, Action<string> log)
    {
        log($"Embedding {Path.GetFileName(mapPath)} ...");
        log("  Reading the map and its items ...");
        var plan = MapPlanner.Plan(mapPath, tm, options);
        foreach (var w in plan.Warnings) log("  ! " + w);
        foreach (var item in plan.Items.Where(i => i.State == ItemState.CannotEmbed))
            log($"  ! {PlanText.ItemName(item)}: {PlanText.ItemText(item)}");
        return Apply(plan, options, log);
    }

    /// <summary>Carries out a plan from MapPlanner. Returns the written file, or null if nothing had to change.</summary>
    public static string? Apply(MapPlan plan, EmbedOptions options, Action<string> log)
    {
        var newName = options.AddNameSuffix ? WithoutSuffix(plan.MapName) + Suffix(options.Placeholders) : options.MapName;
        bool rename = !string.IsNullOrWhiteSpace(newName) && newName != plan.MapName;
        if (!plan.NeedsWork && (!rename || options.AddNameSuffix))
        {
            log("  Nothing to do: everything that can be embedded already is.");
            return null;
        }

        var writes = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        var deletes = new HashSet<string>(plan.StaleFiles, StringComparer.OrdinalIgnoreCase);
        var shown = new HashSet<string>();
        foreach (var item in plan.Items.Where(i => i.Changes))
        {
            foreach (var (path, bytes) in item.FilesToWrite)
                if (!writes.ContainsKey(path)) writes[path] = Clean(path, bytes, options.KeepIcons);   // items share files
            if (item.OldZipKey is not null) deletes.Add(item.OldZipKey);

            // logged here and not after saving, so one sees the progress: maps with hundreds of items take a while
            log($"  {PlanText.ItemName(item)}: {PlanText.Done(item)}");
            foreach (var n in item.Notes.Where(shown.Add)) log("      - " + n);   // items share files: each note once
        }

        var map = plan.Gbx.Node;
        var zips = new List<byte[]>();   // candidate zips; the map is saved with each and the smallest file wins (SaveSmallest)
        int rewritten = 0;
        if (writes.Count > 0 || deletes.Count > 0 || plan.Reembed)
        {
            log($"  Compressing {(writes.Count > 0 ? $"{writes.Count} file(s)" : "the map's files")} ...");
            var original = (map.EmbeddedZipData ?? []).ToArray();
            bool Replaced(string entryName) => PathUtils.ZipKey(entryName) is { } key && (writes.ContainsKey(key) || deletes.Contains(key));

            // Re-embed everything: the other files in the map are cleaned too, under their own entry names (the
            // game sometimes writes absolute paths like "C:/Users/x/Documents/Trackmania/Items/...", keep those).
            var kept = ZipUtils.Read(original).Where(e => !Replaced(e.Name)).ToList();
            if (plan.Reembed)
            {
                kept = kept.Select(e => e with { Data = Clean(e.Name, e.Data, options.KeepIcons) }).ToList();
                rewritten = kept.Count;
            }

            // 1. the way EmbedItems always did it: existing entries stay as they are, new ones .NET SmallestSize
            map.UpdateEmbeddedZipData(zip =>
            {
                foreach (var entry in zip.Entries.ToList())
                    if (Replaced(entry.FullName) || (plan.Reembed && !entry.FullName.EndsWith('/')))
                        entry.Delete();
                var added = writes.Select(w => ("Items/" + w.Key, w.Value));
                if (plan.Reembed) added = kept.Select(e => (e.Name, e.Data)).Concat(added);
                foreach (var (name, bytes) in added)
                {
                    using var s = zip.CreateEntry(name, CompressionLevel.SmallestSize).Open();
                    s.Write(bytes);
                }
            });
            zips.Add(map.EmbeddedZipData!);

            // 2. the whole zip written again with the smallest compression per file (libdeflate)
            var entries = kept.Concat(writes.Select(w => new ZipUtils.Entry("Items/" + w.Key, w.Value, DateTime.Now)));
            zips.Add(ZipUtils.Write(entries));
        }

        // Placed objects point to the embedded copy. The author comes from the item itself: the map's list of
        // embedded items (rebuilt by GBX.NET on save) takes it from there, and they have to match.
        var targets = new Dictionary<string, ItemPlan>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in plan.Items.Where(i => i.IsOurs))
            foreach (var id in item.PlacedIds) targets[id] = item;
        int moved = 0;
        foreach (var o in map.AnchoredObjects ?? [])
        {
            if (o.ItemModel.Id is not { } id || !targets.TryGetValue(PathUtils.Norm(id), out var item) || item.Ident is not { } ident)
                continue;
            // backslashes like the game writes item paths (an item that kept its path sits in a folder)
            o.ItemModel = o.ItemModel with { Id = PathUtils.ToRef(item.EmbeddedName!), Collection = ident.Collection, Author = ident.Author };
            moved++;
        }

        if (rename) map.MapName = newName!;
        EmbedTable.Write(map, plan.Rows.Values, plan.Links);

        var outPath = options.ReplaceOriginal ? plan.MapPath : OutputPath(plan.MapPath, options.Placeholders);
        log("  Saving the map ...");
        if (zips.Count == 0) plan.Gbx.Save(outPath);
        else File.WriteAllBytes(outPath, SaveSmallest(plan.Gbx, zips));

        if (deletes.Count > 0) log($"  Removed {deletes.Count} file(s) no longer used.");
        if (rewritten > 0) log($"  Re-embedded {rewritten} file(s) already in the map.");
        log($"Saved {Path.GetFileName(outPath)} ({moved} placed object(s) use embedded items).");
        if (options.Placeholders)
            log("  Everyone can edit and save this map. When it is finished, embed it without placeholders to put the real items back.");
        else
            log("  Share this file as it is. Saving it in the editor removes the embedded files again (then just embed it once more).");
        if (plan.Items.Any(i => i.ReplacesPlaceholder))
            log("  ! The real items are back. Shadows and validation were made with placeholders: open this map in the editor, compute shadows, validate, save, and embed it once more.");
        return outPath;
    }

    /// <summary>
    /// A file as it goes into the map, like the editor embeds items: items without icon (unless keepIcons), Gbx
    /// files with an uncompressed body (the zip deflates them better than LZO does).
    /// </summary>
    static byte[] Clean(string name, byte[] bytes, bool keepIcons)
    {
        if (!keepIcons && name.EndsWith(".Item.Gbx", StringComparison.OrdinalIgnoreCase)) bytes = GbxFileUtils.WithoutIcon(bytes);
        return PathUtils.IsGbx(name) ? GbxFileUtils.Uncompressed(bytes) : bytes;
    }

    /// <summary>
    /// The map file, saved with the candidate zip that gives the smallest file. The map body is LZO compressed over
    /// everything, zip included, so the smallest zip isn't always the smallest map: maps with many similar items came
    /// out 3% bigger with libdeflate, because .NET's Deflate output of similar files stays similar and LZO finds those
    /// repeats. With the original way among the candidates, a map never gets bigger than before.
    /// </summary>
    static byte[] SaveSmallest(GBX.NET.Gbx<GBX.NET.Engines.Game.CGameCtnChallenge> gbx, List<byte[]> zips)
    {
        byte[]? best = null;
        foreach (var zip in zips)
        {
            gbx.Node.EmbeddedZipData = zip;
            var ms = new MemoryStream();
            gbx.Save(ms);
            if (best is null || ms.Length < best.Length) best = ms.ToArray();
        }
        return best!;
    }

    /// <summary>
    /// "Map.Map.Gbx" -> "Map (embedded).Map.Gbx", or "Map (placeholders).Map.Gbx". A map that already is such a copy is
    /// updated in place; the other kind of copy gets the other suffix instead of both.
    /// </summary>
    public static string OutputPath(string mapPath, bool placeholders = false) => OutputPath(mapPath, Suffix(placeholders));

    internal static string OutputPath(string mapPath, string suffix)
    {
        var name = Path.GetFileName(mapPath);
        // case-insensitive on purpose: a plain Replace would leave "x.map.gbx" and overwrite the original
        var stem = name.EndsWith(".Map.Gbx", StringComparison.OrdinalIgnoreCase) ? name[..^".Map.Gbx".Length] : Path.GetFileNameWithoutExtension(name);
        return Path.Combine(Path.GetDirectoryName(mapPath)!, WithoutSuffix(stem) + suffix + ".Map.Gbx");
    }
}
