namespace EmbedItems.Core;

/// <summary>
/// Reads CHANGELOG.md (embedded in the app): every "## &lt;version&gt;" line starts a version, everything up to the
/// next one is its text. Used for the "what's new" window after an update and Help > Changelog.
/// </summary>
public static class Changelog
{
    public record Entry(Version Version, string Text);

    /// <summary>Entries in file order (newest first, as written). Text before the first version line is skipped.</summary>
    public static List<Entry> Parse(string markdown)
    {
        var entries = new List<Entry>();
        Version? version = null;
        var text = new List<string>();
        void Flush()
        {
            if (version is not null) entries.Add(new Entry(version, string.Join(Environment.NewLine, text).Trim()));
            text.Clear();
        }

        foreach (var line in markdown.Split('\n').Select(l => l.TrimEnd('\r')))
        {
            if (line.StartsWith("## ") && UpdateChecker.ParseTag(line[3..].Trim().Split(' ')[0]) is { } v)
            {
                Flush();
                version = v;
            }
            // an indented line continues the bullet above: joined, so the window can wrap it at its own width
            else if (version is not null && line.StartsWith("  ") && text.Count > 0 && text[^1].Length > 0)
                text[^1] += " " + line.Trim();
            else if (version is not null) text.Add(line);
        }
        Flush();
        return entries;
    }

    /// <summary>Entries newer than <paramref name="lastSeen"/> up to <paramref name="current"/> (what an update brought).</summary>
    public static List<Entry> Between(List<Entry> entries, Version lastSeen, Version current) =>
        entries.Where(e => e.Version > lastSeen && e.Version <= current).ToList();

    /// <summary>Entries as plain text for a text box, each under a "Version x.y.z" heading.</summary>
    public static string Format(IEnumerable<Entry> entries) =>
        string.Join(Environment.NewLine + Environment.NewLine,
            entries.Select(e => $"Version {e.Version.ToString(3)}{Environment.NewLine}{e.Text}"));
}
