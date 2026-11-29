using EmbedItems.Core;

namespace EmbedItems.Tests;

public class ChangelogTests
{
    const string Sample = "# Changelog\r\n\r\nIntro text.\r\n\r\n## 2.3.0\r\n\r\n- Smaller\r\n  maps.\r\n- Re-embed.\r\n\r\n" +
                          "## 2.2.0 (2026-11-25)\r\n- Update check.\r\n\r\n## 1.0.0\r\n- First release.\r\n";

    [Fact]
    public void Parse_splits_at_version_lines_joins_wrapped_bullets_and_skips_the_intro()
    {
        var entries = Changelog.Parse(Sample);
        Assert.Equal(["2.3.0", "2.2.0", "1.0.0"], entries.Select(e => e.Version.ToString(3)));
        Assert.Equal("- Smaller maps.\r\n- Re-embed.".ReplaceLineEndings(), entries[0].Text);
        Assert.Equal("- First release.", entries[2].Text);
    }

    [Fact]
    public void Between_returns_what_an_update_brought()
    {
        var entries = Changelog.Parse(Sample);
        Assert.Equal(["2.3.0", "2.2.0"], Changelog.Between(entries, new Version(1, 0, 0), new Version(2, 3, 0)).Select(e => e.Version.ToString(3)));
        Assert.Empty(Changelog.Between(entries, new Version(2, 3, 0), new Version(2, 3, 0)));
    }

    [Fact]
    public void The_real_changelog_has_an_entry_for_every_release()
    {
        // CHANGELOG.md is embedded in the app; a version without entry would show an empty window after updating
        var file = Path.Combine(AppContext.BaseDirectory, "CHANGELOG.md");
        var entries = Changelog.Parse(File.ReadAllText(file));
        Assert.Contains(entries, e => e.Version == new Version(2, 2, 0));
        Assert.All(entries, e => Assert.False(string.IsNullOrWhiteSpace(e.Text)));
        Assert.Equal(entries.OrderByDescending(e => e.Version).Select(e => e.Version), entries.Select(e => e.Version));
    }
}
