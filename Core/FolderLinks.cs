using System.Diagnostics;

namespace EmbedItems.Core;

/// <summary>
/// A folder link (junction or symbolic link) inside the Items folder that points to another folder inside it, both
/// Items-relative ("Proj/_Assets" -> "_Blendermania/Assets/Lib"). The game only loads an item whose references climb
/// at most 4 folders ("..\" x4, in-game tests), so items deep below Items reach a shared asset library through such
/// a link instead of copies. Embedding stores the files once, under their real path, and remembers the link in the
/// map's EmbedTable so Extract can make it again.
/// </summary>
public sealed record FolderLink(string Link, string Target)
{
    /// <summary>
    /// Makes <paramref name="linkPath"/> a junction to <paramref name="targetPath"/> (absolute paths; the target is
    /// created if missing). Junctions need no admin rights, unlike symbolic links. Returns an error text, or null.
    /// </summary>
    public static string? CreateJunction(string linkPath, string targetPath)
    {
        try
        {
            Directory.CreateDirectory(targetPath);
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(linkPath))!);
            if (!OperatingSystem.IsWindows())
            {
                Directory.CreateSymbolicLink(linkPath, targetPath);
                return null;
            }
            var psi = new ProcessStartInfo("cmd.exe")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            foreach (var a in new[] { "/c", "mklink", "/J", Path.GetFullPath(linkPath), Path.GetFullPath(targetPath) })
                psi.ArgumentList.Add(a);
            using var p = Process.Start(psi)!;
            var output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
            p.WaitForExit();
            return p.ExitCode == 0 && Directory.Exists(linkPath) ? null : output.Trim();
        }
        catch (Exception ex) { return ex.Message; }
    }

    /// <summary>True if <paramref name="linkPath"/> is a link whose final target is <paramref name="targetPath"/>.</summary>
    public static bool PointsTo(string linkPath, string targetPath)
    {
        try
        {
            var dir = new DirectoryInfo(linkPath);
            if (dir.LinkTarget is null) return false;
            var final = dir.ResolveLinkTarget(returnFinalTarget: true)?.FullName;
            return final is not null && string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(final)),
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(targetPath)), StringComparison.OrdinalIgnoreCase);
        }
        catch (IOException) { return false; }
    }
}
