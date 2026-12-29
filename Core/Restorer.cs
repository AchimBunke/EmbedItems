using GBX.NET;
using GBX.NET.Engines.Game;
using static EmbedItems.Core.PathUtils;

namespace EmbedItems.Core;

/// <summary>
/// The way back from an embedded map or one with placeholders to a normal one for the editor: placed objects use the
/// items in the Items folder again, and what EmbedItems put into the map is removed. An item that isn't in the Items
/// folder stays as it is in the map (placeholder or embedded copy).
/// </summary>
public static class Restorer
{
    public const string Suffix = " (restored)";

    /// <summary>"Map (placeholders).Map.Gbx" -> "Map (restored).Map.Gbx"</summary>
    public static string OutputPath(string mapPath) => Embedder.OutputPath(mapPath, Suffix);

    /// <summary>Restores one map and writes it to outPath. Returns false (nothing written) if there is nothing to restore.</summary>
    public static bool Restore(string mapPath, string outPath, TrackmaniaFolder tm, Action<string> log)
    {
        GbxSetup.Init();
        log($"Restoring {Path.GetFileName(mapPath)} ...");
        var gbx = Gbx.Parse<CGameCtnChallenge>(mapPath);
        var map = gbx.Node;
        var zip = MapPlanner.ReadZip(map);
        var rows = EmbedTable.Read(map, zip, tm);
        // only finds the files an item uses, so it looks at the disk alone
        var placer = new FilePlacer(tm, p => File.Exists(tm.DiskPath(p)) ? File.ReadAllBytes(tm.DiskPath(p)) : null,
                                    p => File.Exists(tm.DiskPath(p)), _ => false);

        var objects = (map.AnchoredObjects ?? [])
            .Where(o => o.ItemModel.Id is { } id && IsItem(id))
            .GroupBy(o => Norm(o.ItemModel.Id), StringComparer.OrdinalIgnoreCase);
        // items that stay in the map; those of the game or other tools aren't ours to remove, placed or not
        var staying = zip.Keys.Where(k => IsItem(k) && !rows.ContainsKey(k) && Placeholder.OriginalOf(k) is null).ToList();
        int restored = 0, stayingObjects = 0;
        foreach (var group in objects)
        {
            var original = Placeholder.OriginalOf(group.Key) ?? rows.GetValueOrDefault(group.Key)?.Original;
            if (original is null) continue;   // already the normal item (or a stock item)

            var name = $"Items\\{ToRef(original)} ({group.Count()}x)";
            if (WhyNot(group.Key, original, zip, rows, placer, out var ident) is { } reason)
            {
                log($"  ! {name}: {reason}");
                staying.Add(group.Key);
                stayingObjects += group.Count();
                continue;
            }
            foreach (var o in group)
                o.ItemModel = o.ItemModel with { Id = ToRef(original), Collection = ident!.Collection, Author = ident.Author };
            restored += group.Count();
            log($"  {name}: uses the item in your Items folder again.");
        }

        var needed = new HashSet<string>(staying.SelectMany(i => EmbedTable.ZipClosure(i, zip, tm)), StringComparer.OrdinalIgnoreCase);
        var removed = zip.Keys.Where(k => (rows.ContainsKey(k) || Placeholder.OriginalOf(k) is not null) && !needed.Contains(k))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (restored == 0 && removed.Count == 0)
        {
            log("  Nothing to restore.");
            return false;
        }

        if (removed.Count > 0)
        {
            var left = ZipUtils.Read(map.EmbeddedZipData!).Where(e => ZipKey(e.Name) is not { } key || !removed.Contains(key));
            map.EmbeddedZipData = ZipUtils.Write(left);   // with nothing left an empty zip, like in maps without custom items
        }

        // Rows of files that stay. Rows without a file (removed by an editor save) stay as long as items do: whoever
        // has the item needs them to put the files back.
        var keptRows = rows.Values.Where(r => zip.ContainsKey(r.Entry) ? !removed.Contains(r.Entry) : stayingObjects > 0).ToList();
        var links = EmbedTable.ReadLinks(map).Where(l => keptRows.Any(r => IsBelow(r.Original, l.Target)));
        EmbedTable.Write(map, keptRows, links);

        map.MapName = Embedder.WithoutSuffix(map.MapName);
        log("  Saving the map ...");
        gbx.Save(outPath);

        if (removed.Count > 0) log($"  Removed {removed.Count} file(s) from the map.");
        log($"Saved {Path.GetFileName(outPath)} ({restored} placed object(s) use the items in your Items folder).");
        if (stayingObjects > 0) log($"  ! {stayingObjects} placed object(s) could not be restored, see above.");
        log("  For editing on a PC that has these items. Before you share the map, embed it (with or without placeholders).");
        return true;
    }

    /// <summary>Why the placed item can't use the one in the Items folder, or null (then ident is that item's).</summary>
    static string? WhyNot(string placedId, string original, Dictionary<string, byte[]> zip, Dictionary<string, EmbedTable.Row> rows,
                          FilePlacer placer, out Ident? ident)
    {
        ident = null;
        var what = Placeholder.OriginalOf(placedId) is null ? "the embedded copy" : "the placeholder";
        if (placer.Get(original).Bytes is not { } bytes) return $"isn't in your Items folder, {what} stays.";

        // a file that is only in the map would be lost: the item would disappear or be black
        var inMap = rows.Values.Where(r => zip.ContainsKey(r.Entry)).Select(r => r.Original).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (MissingOnDisk(original, placer).FirstOrDefault(inMap.Contains) is { } missing)
            return $"uses Items\\{ToRef(missing)}, which is only in the map and not in your Items folder. Extract the items first; {what} stays.";

        try { ident = GbxFileUtils.ReadIdent(bytes); }
        catch (Exception ex) { return $"can't read the item in your Items folder ({ex.Message}), {what} stays."; }
        return null;
    }

    static List<string> MissingOnDisk(string original, FilePlacer placer)
    {
        var missing = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<string>([original]);
        while (queue.Count > 0)
        {
            var path = queue.Dequeue();
            if (!seen.Add(path)) continue;
            var file = placer.Get(path);
            if (file.Bytes is null) missing.Add(path);
            foreach (var t in file.Targets.Concat(file.Materials)) queue.Enqueue(t);
        }
        return missing;
    }
}
