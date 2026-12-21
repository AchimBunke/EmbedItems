namespace EmbedItems.Core;

/// <summary>The Trackmania user folder: the one that contains Items\ and Maps\.</summary>
public sealed class TrackmaniaFolder
{
    public string Root { get; }
    public string ItemsPath { get; }
    public string MapsPath => Path.Combine(Root, "Maps");

    // The Items folder as written in absolute references. Documents\Trackmania is often a symlink to another
    // drive, and exports then contain the link target (H:\...\Trackmania\Items\...), so both spellings count.
    readonly List<string> itemsSpellings = [];

    public TrackmaniaFolder(string root)
    {
        Root = Path.GetFullPath(root);
        ItemsPath = Path.Combine(Root, "Items");
        AddSpelling(ItemsPath);
        AddSpelling(Path.Combine(ResolveLinks(Root), "Items"));
        AddSpelling(ResolveLinks(ItemsPath));
    }

    void AddSpelling(string path)
    {
        var p = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (!itemsSpellings.Contains(p, StringComparer.OrdinalIgnoreCase)) itemsSpellings.Add(p);
    }

    static string ResolveLinks(string dir)
    {
        try { return new DirectoryInfo(dir).ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? dir; }
        catch (IOException) { return dir; }
    }

    readonly Dictionary<string, string?> linkTargets = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The Items-relative path with every folder link on the way (junction / symbolic link pointing into the Items
    /// folder) replaced by its target, so a file reached through a link and directly is the same file. Each link
    /// taken is added to <paramref name="used"/>. Links pointing outside the Items folder are kept as they are.
    /// </summary>
    public string RealRelative(string relPath, ICollection<FolderLink>? used = null)
    {
        for (int depth = 0; depth < 16; depth++)   // links to links; a loop of links gives up
        {
            var parts = relPath.Split('/');
            string? replaced = null;
            for (int i = 1; i < parts.Length && replaced is null; i++)
            {
                var prefix = string.Join('/', parts.Take(i));
                if (LinkTarget(prefix) is not { } target) continue;
                if (used is not null && !used.Contains(new FolderLink(prefix, target))) used.Add(new FolderLink(prefix, target));
                replaced = target + "/" + string.Join('/', parts.Skip(i));
            }
            if (replaced is null) return relPath;
            relPath = replaced;
        }
        return relPath;
    }

    string? LinkTarget(string folderRel)
    {
        if (linkTargets.TryGetValue(folderRel, out var known)) return known;
        string? target = null;
        try
        {
            var dir = new DirectoryInfo(DiskPath(folderRel));
            if (dir.Exists && dir.LinkTarget is not null && dir.ResolveLinkTarget(returnFinalTarget: true)?.FullName is { } final)
                target = ItemsRelative(final);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return linkTargets[folderRel] = target;
    }

    public string DiskPath(string relPath) => Path.Combine(ItemsPath, relPath.Replace('/', Path.DirectorySeparatorChar));

    /// <summary>Items-relative path of an absolute disk path, or null if it is not inside the Items folder.</summary>
    public string? ItemsRelative(string absolutePath)
    {
        string full;
        try { full = Path.GetFullPath(absolutePath); }
        catch (ArgumentException) { return null; }
        foreach (var items in itemsSpellings)
            if (full.StartsWith(items + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                return PathUtils.Norm(full[(items.Length + 1)..]);
        return null;
    }

    /// <summary>
    /// Finds the Trackmania folder: first upwards from a map (maps saved by the game live below it),
    /// then the default locations. The game uses Documents\Trackmania2020 when Documents\Trackmania already
    /// belongs to an older Trackmania, so that one is checked first. MyDocuments follows OneDrive redirection.
    /// </summary>
    public static TrackmaniaFolder? Find(string? nearPath = null)
    {
        if (nearPath is not null)
            for (var dir = Path.GetDirectoryName(Path.GetFullPath(nearPath)); dir is not null; dir = Path.GetDirectoryName(dir))
                if (Directory.Exists(Path.Combine(dir, "Items")))
                    return new TrackmaniaFolder(dir);

        var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        foreach (var name in new[] { "Trackmania2020", "Trackmania" })
        {
            var dir = Path.Combine(docs, name);
            if (Directory.Exists(Path.Combine(dir, "Items")))
                return new TrackmaniaFolder(dir);
        }
        return null;
    }
}
