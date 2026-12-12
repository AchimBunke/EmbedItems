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
/// are written exactly as they are in the map.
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
            log($"  Items\\{ToRef(key)}: not embedded by EmbedItems, skipped.");

        string OriginalOf(string entry) => rows.TryGetValue(entry, out var r) ? r.Original : entry;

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
                        newRefs.Add(RelativeTo(Folder(row.Original), OriginalOf(target)));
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
}
