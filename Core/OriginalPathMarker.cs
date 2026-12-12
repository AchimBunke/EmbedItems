namespace EmbedItems.Core;

/// <summary>
/// The line EmbedItems before 3.0 added to an embedded item's Description:
///   [EmbedItems] Items\Testing\Trees\Tree.Item.Gbx #3fa2c1d4e5f60718
/// (original path + hash of the disk file). No longer written: the map's EmbedTable replaced it. Still read, so maps
/// embedded with older versions keep working (EmbedTable turns the markers into rows), and removed when extracting.
/// </summary>
public static class OriginalPathMarker
{
    const string Prefix = "[EmbedItems] Items\\";

    public record Info(string OriginalPath, string Hash);

    public static Info? Read(string? description)
    {
        if (description is null) return null;
        foreach (var line in description.Split('\n'))
        {
            var l = line.TrimEnd('\r');
            if (!l.StartsWith(Prefix, StringComparison.Ordinal)) continue;
            var body = l[Prefix.Length..];
            int hash = body.LastIndexOf(" #", StringComparison.Ordinal);
            return hash < 0
                ? new Info(PathUtils.Norm(body), "")
                : new Info(PathUtils.Norm(body[..hash]), body[(hash + 2)..]);
        }
        return null;
    }

    /// <summary>The Description without the marker line (what the item had before embedding).</summary>
    public static string Remove(string? description)
    {
        if (string.IsNullOrEmpty(description)) return "";
        var lines = description.Split('\n').Where(l => !l.TrimEnd('\r').StartsWith(Prefix, StringComparison.Ordinal));
        return string.Join('\n', lines).TrimEnd('\n', '\r');
    }
}
