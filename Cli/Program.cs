using EmbedItems.Core;

// Command line front end. Same features as the UI: scan, embed, folder scan, extract, restore, watch.

if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
{
    PrintHelp();
    // double-clicked in Explorer: keep the window open so the help can be read
    if (args.Length == 0 && !Console.IsInputRedirected)
    {
        Console.WriteLine("Press any key to exit.");
        Console.ReadKey(true);
    }
    return 0;
}

var command = args[0].ToLowerInvariant();
var positional = new List<string>();
var options = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
for (int i = 1; i < args.Length; i++)
{
    var a = args[i];
    if (!a.StartsWith("--")) { positional.Add(a); continue; }
    // options with a value
    if (a is "--tm" or "--map-name" or "--target" or "--filter")
    {
        if (i + 1 >= args.Length) return Error($"{a} needs a value.");
        options[a] = args[++i];
    }
    else options[a] = null;
}

var tm = options.TryGetValue("--tm", out var tmArg) ? new TrackmaniaFolder(tmArg!) : TrackmaniaFolder.Find(positional.FirstOrDefault());
if (tm is null || !Directory.Exists(tm.ItemsPath))
    return Error("Could not find your Trackmania folder (the one that contains Items\\). Pass it with --tm \"D:\\Documents\\Trackmania\".");

var embedOptions = new EmbedOptions
{
    OverwriteFromDisk = !options.ContainsKey("--no-overwrite"),
    ReplaceOriginal = options.ContainsKey("--replace"),
    ReembedAll = options.ContainsKey("--reembed"),
    KeepIcons = options.ContainsKey("--keep-icons"),
    Placeholders = options.ContainsKey("--placeholders"),
    MapName = options.GetValueOrDefault("--map-name"),
};

Console.WriteLine($"Trackmania folder: {tm.Root}");
try
{
    switch (command)
    {
        case "scan":
            foreach (var map in RequireMaps()) foreach (var line in PlanText.Describe(MapPlanner.Plan(map, tm, embedOptions))) Console.WriteLine(line);
            return 0;

        case "embed":
            foreach (var map in RequireMaps()) EmbedOne(map);
            Console.WriteLine("Done.");
            return 0;

        case "scan-folder":
        {
            if (positional.Count != 1 || !Directory.Exists(positional[0])) return Error("scan-folder needs one existing folder.");
            var found = FolderScanner.Scan(positional[0], tm, embedOptions, ParseFilter(options.GetValueOrDefault("--filter")), Console.WriteLine);
            foreach (var m in found.Where(m => m.Error is null)) Console.WriteLine($"  {m.MapPath}  [{m.Summary}]");
            if (options.ContainsKey("--embed"))
                foreach (var m in found.Where(m => m.Error is null && m.NeedsWork)) EmbedOne(m.MapPath);
            Console.WriteLine("Done.");
            return 0;
        }

        case "extract":
        {
            var map = RequireMaps().Single();
            var target = options.GetValueOrDefault("--target") ?? tm.ItemsPath;
            Console.WriteLine($"Extracting into {target}");
            var result = Extractor.Extract(map, target, tm, new ExtractOptions { Overwrite = options.ContainsKey("--overwrite") }, Console.WriteLine);
            return result.Problems.Count == 0 ? 0 : 1;
        }

        case "restore":
        {
            var map = RequireMaps().Single();
            var output = embedOptions.ReplaceOriginal ? map : Restorer.OutputPath(map);
            // unlike an embedded copy, a restored map is one people go on editing
            if (File.Exists(output) && !embedOptions.ReplaceOriginal && !options.ContainsKey("--overwrite"))
                return Error($"{output} already exists. Use --overwrite to replace it.");
            Restorer.Restore(map, output, tm, Console.WriteLine);
            return 0;
        }

        case "watch":
        {
            var folder = positional.FirstOrDefault() ?? tm.MapsPath;
            if (!Directory.Exists(folder)) return Error($"Folder not found: {folder}");
            Console.WriteLine($"Watching {folder}. Every map you save is embedded. Press Ctrl+C to stop.");
            MapWatcher? watcher = null;
            watcher = new MapWatcher(folder, path =>
            {
                lock (Console.Out)
                {
                    try { if (Embedder.EmbedFile(path, tm, embedOptions, Console.WriteLine) is { } written) watcher?.Ignore(written); }
                    catch (Exception ex) { Console.WriteLine($"{Path.GetFileName(path)}: {ex.Message}"); }
                }
            });
            Thread.Sleep(Timeout.Infinite);
            return 0;
        }

        default:
            return Error($"Unknown command \"{args[0]}\". Run EmbedItemsCli --help.");
    }
}
catch (ArgumentException ex) { return Error(ex.Message); }

void EmbedOne(string map)
{
    try { Embedder.EmbedFile(map, tm, embedOptions, Console.WriteLine); }
    catch (Exception ex) { Console.WriteLine($"{Path.GetFileName(map)}: {ex.Message}"); }
    Console.WriteLine();
}

List<string> RequireMaps()
{
    if (positional.Count == 0) throw new ArgumentException($"{command} needs at least one map file.");
    foreach (var p in positional)
        if (!File.Exists(p)) throw new ArgumentException($"Map not found: {p}");
    return positional.Select(Path.GetFullPath).ToList();
}

static ScanFilter ParseFilter(string? value)
{
    if (value is null) return ScanFilter.All;
    var filter = ScanFilter.None;
    foreach (var part in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        filter |= part.ToLowerInvariant() switch
        {
            "not-embedded" => ScanFilter.NotEmbedded,
            "missing" => ScanFilter.MissingFiles,
            "outdated" => ScanFilter.Outdated,
            "all" => ScanFilter.All,
            _ => throw new ArgumentException($"Unknown filter \"{part}\" (use not-embedded, missing, outdated, all)."),
        };
    return filter;
}

static int Error(string message)
{
    Console.Error.WriteLine(message);
    return 2;
}

static void PrintHelp() => Console.WriteLine("""
    EmbedItemsCli - embeds custom items and the files they use into Trackmania maps.

    EmbedItemsCli scan <map> [<map> ...]                    show what embedding would do, change nothing
    EmbedItemsCli embed <map> [<map> ...] [embed options]   embed
    EmbedItemsCli scan-folder <folder> [--filter <list>] [--embed] [embed options]
                                                            list maps below a folder that need embedding;
                                                            --embed also embeds them
    EmbedItemsCli extract <map> [--target <ItemsFolder>] [--overwrite]
                                                            write the embedded items back to their original
                                                            place in the Items folder (existing files are skipped)
    EmbedItemsCli restore <map> [--replace] [--overwrite]   the opposite of embedding, for editing the map again:
                                                            placeholders and embedded items become the items in
                                                            your Items folder, nothing is embedded. Written as
                                                            "<name> (restored).Map.Gbx"
    EmbedItemsCli watch [<mapsFolder>] [embed options]      embed every map you save (default: your Maps folder)

    Embed options:
      --no-overwrite        keep items embedded earlier as they are (only put back missing files),
                            instead of updating them from your Items folder
      --replace             save over the original map instead of "<name> (embedded).Map.Gbx"
      --reembed             write every file already in the map again (item icons removed, current
                            compression), even when nothing changed; makes older embedded maps smaller
      --keep-icons          keep the items' icons, for sharing items through the map: extracted items
                            then have their icon in the editor (makes the map a bit bigger)
      --placeholders        for maps several people edit: items that use extra files are replaced by boxes of the
                            same size, which the editor keeps on every save. Written as "<name> (placeholders).Map.Gbx".
                            Embedding without this option puts the real items back (needs them in your Items folder)
      --map-name <name>     new map name (default: unchanged)

    --filter <list>         comma separated: not-embedded, missing, outdated, all (default: all)
    --tm <folder>           your Trackmania folder (the one containing Items\), if auto-detection fails

    What embedding does: items are copied into the map with every file they use (textures, meshes, ...).
    A file that uses files above its own folder moves to the map's Items root as "<name>_<id>.<ext>"
    (and the files using it follow); all others keep their paths. Where each file came from is stored
    in the map's metadata, so items can be updated or extracted to their original place later.
    Validate the map BEFORE embedding, and don't save the embedded map in the editor (the game removes
    the extra files again; embed it once more if you did).
    """);
