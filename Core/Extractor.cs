using GBX.NET;
using GBX.NET.Engines.Game;
using static EmbedItems.Core.PathUtils;

namespace EmbedItems.Core;

public sealed record ExtractOptions
{
    /// <summary>Overwrite files that already exist in the target folder (default: skip them).</summary>
    public bool Overwrite { get; init; }
}

public sealed record ExtractResult(List<string> Written, List<string> Skipped, List<string> Problems);

/// <summary>
/// Writes the files EmbedItems embedded in a map back to disk, each at its original place in the Items folder (read
/// from the map's EmbedTable), so the original folder structure comes back. References to files that were moved in
/// the map are turned back into paths relative to the original folder ("..\..\Tex\x.dds"). Files where nothing moved
/// are written exactly as they are in the map. Folder links (junctions) the files were reached through when embedding
/// are made again, and references that went through one go through it again (FolderLink).
/// </summary>
public static class Extractor
{
    public static ExtractResult Extract(string mapPath, string targetItemsFolder, TrackmaniaFolder tm, ExtractOptions options, Action<string> log)
    {
        GbxSetup.Init();
        var map = Gbx.ParseNode<CGameCtnChallenge>(mapPath);
        var result = new ExtractResult([], [], []);
        if (map.EmbeddedZipData is not { Length: > 0 })
        {
            log("The map has no embedded files.");
            return result;
        }

        var zip = MapPlanner.ReadZip(map);
        var rows = EmbedTable.Read(map, zip, tm);
        foreach (var key in zip.Keys.Where(k => IsItem(k) && !rows.ContainsKey(k)))
            log($"  Items\\{ToRef(key)}: {(Placeholder.OriginalOf(key) is null ? "not embedded by EmbedItems" : "a placeholder")}, skipped.");

        string OriginalOf(string entry) => rows.TryGetValue(entry, out var r) ? r.Original : entry;

        // folder links first: a link that can't be made (the place is taken by a real folder or another link) is
        // not used, those references climb to the real place instead
        var links = new List<FolderLink>();
        foreach (var link in EmbedTable.ReadLinks(map))
        {
            var linkPath = Path.Combine(targetItemsFolder, link.Link.Replace('/', Path.DirectorySeparatorChar));
            var targetPath = Path.Combine(targetItemsFolder, link.Target.Replace('/', Path.DirectorySeparatorChar));
            if (FolderLink.PointsTo(linkPath, targetPath))
                links.Add(link);
            else if (Directory.Exists(linkPath) || File.Exists(linkPath))
                result.Problems.Add($"Items\\{ToRef(link.Link)} should be a link to Items\\{ToRef(link.Target)} but already exists; " +
                                    $"references go to Items\\{ToRef(link.Target)} directly.");
            else if (FolderLink.CreateJunction(linkPath, targetPath) is { } error)
                result.Problems.Add($"Can't make the folder link Items\\{ToRef(link.Link)} -> Items\\{ToRef(link.Target)}: {error}");
            else
            {
                links.Add(link);
                log($"  folder link Items\\{ToRef(link.Link)} -> Items\\{ToRef(link.Target)}");
            }
        }

        foreach (var row in rows.Values.OrderBy(r => r.Original, StringComparer.OrdinalIgnoreCase))
        {
            if (!zip.TryGetValue(row.Entry, out var bytes))
            {
                result.Problems.Add($"Items\\{ToRef(row.Original)} is not in the map (probably removed by an editor save).");
                continue;
            }
            if (row.Moved) log($"  {ToRef(row.Entry)} -> Items\\{ToRef(row.Original)}");

            try
            {
                if (IsGbx(row.Entry))
                {
                    // references point at zip entries; send each to its target's original place, relative to this
                    // file's original folder. Unchanged when nothing involved moved.
                    var refs = GbxFileUtils.ReadRefs(bytes);
                    var newRefs = new List<string>();
                    foreach (var r in refs)
                    {
                        var target = Resolve(row.Entry, r.AncestorLevel, r.FilePath, tm).Target
                                     ?? throw new InvalidOperationException($"reference outside the Items folder: {r.FilePath}");
                        newRefs.Add(RefTo(Folder(row.Original), OriginalOf(target), links));
                    }
                    if (refs.Where((r, i) => r.AncestorLevel != 0 || r.FilePath != newRefs[i]).Any())
                        bytes = GbxFileUtils.RewriteRefs(bytes, newRefs);

                    // items embedded before 3.0 carry an "[EmbedItems] ..." line in their Description: take it out
                    if (IsItem(row.Entry) && OriginalPathMarker.Read(GbxFileUtils.ReadDescription(bytes)) is not null)
                        (bytes, _) = GbxFileUtils.SetDescription(bytes, OriginalPathMarker.Remove);
                }
                Write(row.Original, bytes);
            }
            catch (Exception ex) { result.Problems.Add($"{row.Entry}: {ex.Message}"); }
        }

        int items = rows.Values.Count(r => IsItem(r.Original));
        log($"Extracted {items} item(s): {result.Written.Count} file(s) written, {result.Skipped.Count} skipped because they already exist.");
        foreach (var s in result.Skipped) log("  skipped (exists): Items\\" + ToRef(s));
        foreach (var p in result.Problems) log("  ! " + p);
        return result;

        void Write(string rel, byte[] bytes)
        {
            var path = Path.Combine(targetItemsFolder, rel.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(path) && !options.Overwrite)
            {
                result.Skipped.Add(rel);
                return;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, bytes);
            result.Written.Add(rel);
        }
    }

    /// <summary>
    /// Reference from a folder to a file. Through a folder link when one leads to the file and hangs in the folder
    /// or above it, and climbs less than the direct path (that's what such links are for: the game only loads
    /// references that climb at most 4 folders).
    /// </summary>
    internal static string RefTo(string folder, string target, IReadOnlyList<FolderLink> links)
    {
        var best = RelativeTo(folder, target);
        foreach (var link in links)
        {
            var linkParent = Folder(link.Link);
            if (!IsBelow(target, link.Target) || !(folder.Equals(linkParent, StringComparison.OrdinalIgnoreCase) || IsBelow(folder, linkParent)))
                continue;
            var viaLink = RelativeTo(folder, link.Link + target[link.Target.Length..]);
            if (Climbs(viaLink) < Climbs(best)) best = viaLink;
        }
        return best;

        static int Climbs(string reference) => reference.Split('\\').Count(s => s == "..");
    }
}
