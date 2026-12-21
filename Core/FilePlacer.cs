using static EmbedItems.Core.PathUtils;

namespace EmbedItems.Core;

/// <summary>One file of the Items folder as it goes into a map.</summary>
public sealed class PlacedFile
{
    /// <summary>Items-relative path on disk.</summary>
    public required string Original { get; init; }

    /// <summary>Items-relative path in the map's zip (Original, or a name in the Items root if it had to move).</summary>
    public string Entry { get; set; } = "";

    /// <summary>Content for the map, references rewritten for Entry. Null: not found (a missing texture shows black).</summary>
    public byte[]? Bytes { get; set; }

    /// <summary>GbxFileUtils.Hash of the disk file (the source), stored in the map's EmbedTable.</summary>
    public string Hash { get; set; } = "";

    /// <summary>Files it references (Items-relative originals, in reference-table order).</summary>
    public List<string> Targets { get; } = [];

    /// <summary>Texture files named by its custom materials (plain strings, location-independent).</summary>
    public List<string> Materials { get; } = [];

    /// <summary>The references in Bytes differ from the disk file (moved, a target moved, or non-canonical paths).</summary>
    public bool RefsRewritten { get; set; }

    /// <summary>The disk file had absolute or indirect references ("..\", ancestor levels, ContentLoaded).</summary>
    public bool HadIndirectRefs { get; set; }

    public bool IsPrefab { get; set; }
    public string? Error { get; set; }
    public List<string> Notes { get; } = [];

    public bool Moved => !Entry.Equals(Original, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Decides where each file goes in a map, with one rule for every file (items and dependencies alike):
///   - A file whose references all resolve below its own folder keeps its path, so items can share it.
///   - A file with any reference above its own folder moves to the Items root as "name_hash.ext" (hash of the
///     original path), where everything in the Items folder is below it. Its references are rewritten for there.
///   - Files that reference a moved file get their references rewritten; if that leaves a reference above their
///     folder (every non-root file pointing at the root does), they move too. This cascades up to the items.
///   - A file the map's EmbedTable already has at the root stays there (no churn for maps embedded before, where
///     every item with files sat at the root).
/// Results are cached: a file shared by many items is placed once.
/// </summary>
public sealed class FilePlacer(TrackmaniaFolder tm, Func<string, byte[]?> source, Func<string, bool> existsForOptional, Func<string, bool> wasMoved)
{
    readonly Dictionary<string, PlacedFile> placed = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> inProgress = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Folder links the references went through (their files are placed under the real path).</summary>
    public HashSet<FolderLink> Links { get; } = [];

    public PlacedFile Get(string original)
    {
        if (placed.TryGetValue(original, out var known)) return known;

        var file = new PlacedFile { Original = original, Entry = original };
        var bytes = source(original);
        if (bytes is null)
        {
            if (IsGbx(original))
                file.Error = $"It needs Items\\{ToRef(original)}, which is neither in the map nor in your Items folder. The game would drop the item.";
            else
                file.Notes.Add($"Items\\{ToRef(original)} is missing (neither in the map nor in your Items folder); that texture will show black.");
            return placed[original] = file;
        }
        file.Hash = GbxFileUtils.Hash(bytes);
        file.Bytes = bytes;
        if (!IsGbx(original)) return placed[original] = file;

        List<GbxFileUtils.Ref> refs;
        try { refs = GbxFileUtils.ReadRefs(bytes); }
        catch (Exception ex)
        {
            file.Notes.Add($"Can't read the references of Items\\{ToRef(original)} ({ex.Message}); embedded as it is.");
            refs = [];
        }
        foreach (var r in refs)
        {
            var (t, canonical) = Resolve(original, r.AncestorLevel, r.FilePath, tm);
            if (t is null)
            {
                file.Error = $"Items\\{ToRef(original)} uses a file outside the Items folder ({r.FilePath}).";
                return placed[original] = file;
            }
            // a file reached through a folder link is the same file as reached directly: one copy in the map
            var real = tm.RealRelative(t, Links);
            file.HadIndirectRefs |= !canonical || !real.Equals(t, StringComparison.OrdinalIgnoreCase);
            file.Targets.Add(real);
        }
        file.Materials.AddRange(MaterialFiles(bytes, out bool isPrefab));
        file.IsPrefab = isPrefab;

        // place the targets first: whether this file moves depends on where they end up. A reference cycle
        // (not seen in practice) is cut by treating the file still being placed as not moved.
        inProgress.Add(original);
        var targetEntries = file.Targets.Select(t => inProgress.Contains(t) ? t : Get(t).Entry).ToList();
        inProgress.Remove(original);

        var folder = Folder(original);
        bool move = targetEntries.Any(e => !IsBelow(e, folder)) || wasMoved(original);
        if (move) file.Entry = MovedName(original);

        // references relative to where the file sits in the map: plain paths straight down from its folder
        var newRefs = targetEntries.Select(e => RelativeTo(Folder(file.Entry), e)).ToList();
        bool rewrite = refs.Where((r, i) => r.AncestorLevel != 0 || r.FilePath != newRefs[i]).Any();
        if (rewrite)
        {
            try
            {
                file.Bytes = GbxFileUtils.RewriteRefs(bytes, newRefs);
                file.RefsRewritten = true;
            }
            catch (Exception ex) { file.Error = $"Can't rewrite the references of Items\\{ToRef(original)}: {ex.Message}"; }
        }
        return placed[original] = file;
    }

    /// <summary>
    /// The file and everything it needs, recursively (first element: the file itself). Files that don't exist
    /// (missing textures) are left out; their notes are added. Returns null and sets error if a file can't work.
    /// </summary>
    public List<PlacedFile>? Closure(string original, List<string> notes, out string? error)
    {
        error = null;
        var result = new List<PlacedFile>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<string>([original]);
        while (queue.Count > 0)
        {
            var path = queue.Dequeue();
            if (!seen.Add(path)) continue;
            var file = Get(path);
            if (file.Error is not null)
            {
                error = file.Error;
                return null;
            }
            notes.AddRange(file.Notes);
            if (file.Bytes is null) continue;
            result.Add(file);
            foreach (var t in file.Targets.Concat(file.Materials)) queue.Enqueue(t);
        }
        return result;
    }

    /// <summary>
    /// Items-relative texture files named by the custom materials of a Gbx file (see GbxFileUtils.ReadMaterialTextures).
    /// Game textures are skipped (they come from the game data). Optional BaseTexture candidates only count when the
    /// file exists on disk or in the map.
    /// </summary>
    public List<string> MaterialFiles(byte[] gbx, out bool isPrefab)
    {
        isPrefab = false;
        GbxFileUtils.MaterialTextures textures;
        try { textures = GbxFileUtils.ReadMaterialTextures(gbx); }
        catch { return []; }   // not readable as item / mesh / material: nothing to add
        isPrefab = textures.IsPrefab;

        var files = new List<string>();
        foreach (var p in textures.Required)
            if (MaterialTextureTarget(p) is { } t) files.Add(t);
        foreach (var p in textures.Optional)
            if (MaterialTextureTarget(p) is { } t && existsForOptional(t)) files.Add(t);
        return files.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// "Testing/Trees/Tree.Item.Gbx" -> "Tree_3fa2c1d4.Item.Gbx" (postfix from the original path). Gbx files keep both
    /// extensions (".Texture.Gbx", ".Item.Gbx"): the game tells the file's class by them.
    /// </summary>
    public static string MovedName(string originalPath)
    {
        var name = FileName(originalPath);
        int dot = name.LastIndexOf('.');
        if (dot > 0 && IsGbx(name))
        {
            int second = name.LastIndexOf('.', dot - 1);
            if (second > 0) dot = second;
        }
        if (dot <= 0) dot = name.Length;
        return $"{name[..dot]}_{GbxFileUtils.PathHash(originalPath)}{name[dot..]}";
    }
}
