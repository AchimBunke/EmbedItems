using System.IO.Compression;
using GBX.NET;
using GBX.NET.Engines.Game;
using static EmbedItems.Core.PathUtils;

namespace EmbedItems.Core;

/// <summary>
/// Works out what embedding a map would do, without changing anything (this is also the "scan").
///
/// How embedded files have to look, found by in-game tests:
///   - An embedded file only loads files BELOW its own folder in the map. "..\", ancestor levels, absolute paths
///     and "ContentLoaded\" references all fail. A missing .Gbx dependency makes the item disappear; a missing
///     texture only makes it black.
///   - So every file (item or dependency, same rule) that references something above its own folder is moved to
///     the Items ROOT ("name_hash.ext"), where every file in the Items folder is below it. Files that reference a
///     moved file move too (FilePlacer). Files that don't need to move keep their paths, so items share them.
///   - Where each file came from is recorded in the map's metadata (EmbedTable, one row per zip entry), so Extract
///     can rebuild the original folders and a scan can tell what changed on disk or went missing. Maps embedded
///     before 3.0 have a "[EmbedItems]" line in each item's Description instead; those are read as rows.
///   - The item's author must never change: an item whose author was edited after it was built doesn't show in
///     play mode. Placed objects get the item's author instead.
///   - Saving a map in the editor drops the extra files and rewrites the references to "ContentLoaded\Items\...".
///     The metadata stays, so embedding again knows which files are missing and restores them.
///   - Custom materials name textures by plain strings (UserTextures / BaseTexture), relative to Documents\Trackmania
///     ("Items\X\t.dds"), not by references. The game never embeds those files. Static items find them in the map
///     at that path (in play mode only there); moving items (prefabs) only ever look in the Items folder on disk.
///     Those paths don't depend on where the file sits, so they never make a file move.
/// </summary>
public static class MapPlanner
{
    public static MapPlan Plan(string mapPath, TrackmaniaFolder tm, EmbedOptions options)
    {
        GbxSetup.Init();
        var gbx = Gbx.Parse<CGameCtnChallenge>(mapPath);
        var map = gbx.Node;

        var plan = new MapPlan
        {
            MapPath = mapPath,
            MapName = map.MapName,
            Validated = map.AuthorTime is not null,
            Reembed = options.ReembedAll && map.EmbeddedZipData is { Length: > 0 },
            Gbx = gbx,
        };
        var zip = ReadZip(map);
        var ctx = new Context(tm, zip, EmbedTable.Read(map, zip, tm), options);
        foreach (var (key, bytes) in zip) plan.ZipSizes[key] = bytes.Length;
        foreach (var (name, size) in OutsideItems(map)) plan.ZipOutsideItems[name] = size;
        foreach (var (key, row) in ctx.OldRows) plan.OldRows[key] = row;

        // one plan per original item; an original and its embedded copy placed in the same map share it
        var byOriginal = new Dictionary<string, ItemPlan>(StringComparer.OrdinalIgnoreCase);
        var groups = (map.AnchoredObjects ?? [])
            .Where(o => o.ItemModel.Id is { } id && IsItem(id))
            .GroupBy(o => Norm(o.ItemModel.Id), StringComparer.OrdinalIgnoreCase);

        foreach (var group in groups)
        {
            // an original whose embedded copy was already planned (or the other way round): don't plan twice
            var item = byOriginal.TryGetValue(group.Key, out var known) ? known : PlanPlaced(group.Key, ctx);
            if (byOriginal.TryGetValue(item.OriginalPath, out var existing))
                item = existing;
            else
            {
                byOriginal[item.OriginalPath] = item;
                plan.Items.Add(item);
            }
            item.PlacedIds.Add(group.Key);
            item.PlacedCount += group.Count();
        }

        // files EmbedItems wrote earlier (rows of the table) that nothing uses anymore: an older version of an
        // item, or an item that is no longer placed
        var stillNeeded = new HashSet<string>(plan.Items.SelectMany(i => i.NeededFiles).Concat(ctx.UsedByOthers), StringComparer.OrdinalIgnoreCase);
        foreach (var row in ctx.OldRows.Values)
            if (!stillNeeded.Contains(row.Entry) && ctx.Zip.ContainsKey(row.Entry))
                plan.StaleFiles.Add(row.Entry);
        // placeholders have no rows, their folder says what they are. One whose real item can't be embedded stays.
        foreach (var key in ctx.Zip.Keys)
            if (Placeholder.OriginalOf(key) is not null && !stillNeeded.Contains(key) && !plan.Items.Any(i => !i.IsOurs && i.PlacedIds.Contains(key)))
                plan.StaleFiles.Add(key);
        // the real item the game embedded without its files, now that all its objects use the placeholder
        foreach (var item in plan.Items.Where(i => i.State is ItemState.WillUsePlaceholder or ItemState.IsPlaceholder))
            if (ctx.Zip.ContainsKey(item.OriginalPath) && !stillNeeded.Contains(item.OriginalPath))
                plan.StaleFiles.Add(item.OriginalPath);

        // the table written with the map: one row per file the items need (a shared file once)
        foreach (var row in plan.Items.SelectMany(i => i.Rows))
            plan.Rows.TryAdd(row.Entry, row);

        // folder links the embedded files were reached through (new ones and those of the old table), as long as
        // a file of the map still lies below their target
        foreach (var link in ctx.Placer.Links.Concat(EmbedTable.ReadLinks(map)))
            if (!plan.Links.Contains(link) && plan.Rows.Values.Any(r => IsBelow(r.Original, link.Target)))
                plan.Links.Add(link);

        if (!options.Placeholders && plan.Items.Any(i => i.State == ItemState.IsPlaceholder))
            plan.Warnings.Add("Some items are still placeholders: the real ones aren't in your Items folder. Someone who has them can embed this map to replace them.");
        if (!plan.Validated && !options.Placeholders)   // a map with placeholders is still being worked on
            plan.Warnings.Add("The map is not validated (no author time). Validate it in the editor BEFORE embedding: " +
                              "validating or saving an embedded map in the editor removes the embedded files again.");
        if (map.Blocks?.Any(b => b.Name?.EndsWith(".Block.Gbx", StringComparison.OrdinalIgnoreCase) == true) == true)
            plan.Warnings.Add("The map uses custom blocks. Blocks are not supported yet and are left unchanged.");

        return plan;
    }

    /// <summary>Files of the map's embedded zip, by Items-relative path.</summary>
    internal static Dictionary<string, byte[]> ReadZip(CGameCtnChallenge map)
    {
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        if (map.EmbeddedZipData is not { Length: > 0 } data) return files;

        using var zip = new ZipArchive(new MemoryStream(data));
        foreach (var entry in zip.Entries)
        {
            if (entry.FullName.EndsWith('/') || ZipKey(entry.FullName) is not { } key) continue;
            using var s = entry.Open();
            var ms = new MemoryStream();
            s.CopyTo(ms);
            files.TryAdd(key, ms.ToArray());
        }
        return files;
    }

    /// <summary>Entries of the map's embedded zip that ReadZip skips (not below an Items folder), with their sizes.</summary>
    static IEnumerable<(string Name, long Size)> OutsideItems(CGameCtnChallenge map)
    {
        if (map.EmbeddedZipData is not { Length: > 0 } data) yield break;
        using var zip = new ZipArchive(new MemoryStream(data));
        foreach (var entry in zip.Entries)
            if (!entry.FullName.EndsWith('/') && ZipKey(entry.FullName) is null)
                yield return (Norm(entry.FullName), entry.Length);
    }

    sealed class Context
    {
        public TrackmaniaFolder Tm { get; }
        public Dictionary<string, byte[]> Zip { get; }
        public EmbedOptions Options { get; }

        /// <summary>The map's EmbedTable as it is before embedding, by zip entry.</summary>
        public Dictionary<string, EmbedTable.Row> OldRows { get; }

        public FilePlacer Placer { get; }

        /// <summary>Files referenced by items that are embedded by someone else (never removed).</summary>
        public HashSet<string> UsedByOthers { get; } = new(StringComparer.OrdinalIgnoreCase);

        readonly Dictionary<string, byte[]?> diskCache = new(StringComparer.OrdinalIgnoreCase);

        public Context(TrackmaniaFolder tm, Dictionary<string, byte[]> zip, Dictionary<string, EmbedTable.Row> oldRows, EmbedOptions options)
        {
            Tm = tm;
            Zip = zip;
            OldRows = oldRows;
            Options = options;
            var movedBefore = new HashSet<string>(oldRows.Values.Where(r => r.Moved).Select(r => r.Original), StringComparer.OrdinalIgnoreCase);
            // a file missing on disk but in the map at its own path is taken from there (as before 3.0)
            Placer = new FilePlacer(tm, p => Disk(p) ?? FromZip(p), p => Disk(p) is not null || FromZip(p) is not null, movedBefore.Contains);
        }

        public byte[]? Disk(string rel)
        {
            if (!diskCache.TryGetValue(rel, out var bytes))
            {
                var path = Tm.DiskPath(rel);
                diskCache[rel] = bytes = File.Exists(path) ? File.ReadAllBytes(path) : null;
            }
            return bytes;
        }

        public byte[]? FromZip(string rel) => Zip.GetValueOrDefault(rel);
    }

    static ItemPlan PlanPlaced(string placedId, Context ctx)
    {
        if (Placeholder.OriginalOf(placedId) is { } original)
            return PlanPlaceholderObject(placedId, original, ctx);

        if (ctx.Options.Placeholders)
        {
            var real = ctx.OldRows.GetValueOrDefault(placedId)?.Original ?? placedId;
            var placeholder = NeedsPlaceholder(real, ctx) ? PlanPlaceholder(real, ctx) : null;
            if (placeholder is not null && placeholder.State != ItemState.CannotEmbed) return placeholder;

            var normal = PlanReal(placedId, ctx);
            if (placeholder is not null)
                normal.Notes.Insert(0, placeholder.Summary + " The real item is used; the next save in the editor may lose it.");
            if (ctx.Disk(real) is null && normal.NeededFiles.Count > 1)
                normal.Notes.Insert(0, "It uses extra files but isn't in your Items folder, so no placeholder can be made. " +
                                       "The next save in the editor may lose it: extract it from the map first, then try again.");
            return normal;
        }
        return PlanReal(placedId, ctx);
    }

    /// <summary>The item is on disk and the editor couldn't embed it completely (it uses files, or it can't be embedded at all).</summary>
    static bool NeedsPlaceholder(string original, Context ctx) =>
        ctx.Disk(original) is not null && PlanFromDisk(original, ctx, ours: null).State != ItemState.WillAddUnchanged;

    /// <summary>Placed objects of the item use its placeholder: the one already in the map, or a new one.</summary>
    static ItemPlan PlanPlaceholder(string original, Context ctx)
    {
        var entry = Placeholder.EntryOf(original);
        var plan = new ItemPlan { OriginalPath = original, EmbeddedName = entry };
        plan.NeededFiles.Add(entry);

        var bytes = ctx.FromZip(entry);
        try
        {
            if (bytes is null) plan.FilesToWrite[entry] = bytes = Placeholder.Create(ctx.Tm.DiskPath(original));
            plan.Ident = GbxFileUtils.ReadIdent(bytes);
        }
        catch (Exception ex) { return Fail(plan, $"Can't make a placeholder: {ex.Message}"); }

        plan.State = ItemState.WillUsePlaceholder;
        plan.Summary = plan.FilesToWrite.Count > 0 ? "uses extra files, will be replaced by a new placeholder box."
                                                   : "uses extra files, will be replaced by its placeholder already in the map.";
        return plan;
    }

    /// <summary>An object that is placed as placeholder: stays one, or gets the real item back.</summary>
    static ItemPlan PlanPlaceholderObject(string placedId, string original, Context ctx)
    {
        bool onDisk = ctx.Disk(original) is not null;
        if (!ctx.Options.Placeholders)
        {
            // someone else may have put the real item back already: then it is in the map
            var embedded = ctx.OldRows.Values.FirstOrDefault(r => IsItem(r.Entry) && r.Original.Equals(original, StringComparison.OrdinalIgnoreCase));
            if (embedded is not null) return PlanOurs(embedded, ctx);
            if (onDisk) return PlanFromDisk(original, ctx, ours: null);
        }

        if (ctx.FromZip(placedId) is not { } bytes)
            return onDisk ? PlanPlaceholder(original, ctx)
                          : Simple(placedId, ItemState.NotFound, "a placeholder that is no longer in the map; the real item isn't in your Items folder. Left unchanged.");

        // without the real item it goes by its own path: it must not take over objects that use the real one
        var plan = new ItemPlan { OriginalPath = onDisk ? original : placedId, EmbeddedName = placedId, State = ItemState.IsPlaceholder };
        plan.Summary = onDisk ? "is a placeholder." : $"is a placeholder; the real item (Items\\{ToRef(original)}) isn't in your Items folder.";
        plan.NeededFiles.Add(placedId);
        try { plan.Ident = GbxFileUtils.ReadIdent(bytes); }
        catch { }   // unreadable: its objects just aren't touched
        return plan;
    }

    static ItemPlan PlanReal(string placedId, Context ctx)
    {
        if (ctx.OldRows.TryGetValue(placedId, out var row))
            return PlanOurs(row, ctx);

        if (ctx.FromZip(placedId) is { } zipBytes)
        {
            // Embedded by the game or another tool. The game embeds items that use files without those files
            // (it only stores "ContentLoaded\..." references, and ignores the textures named by custom materials),
            // so such an item is broken for other players. If the original is still in the Items folder, embed it
            // properly instead.
            var refs = TryReadRefs(zipBytes);
            var textures = ctx.Placer.MaterialFiles(zipBytes, out _);
            if ((refs.Count > 0 || textures.Count > 0) && ctx.Disk(placedId) is not null)
            {
                var fixedPlan = PlanFromDisk(placedId, ctx, ours: null);
                if (fixedPlan.State == ItemState.WillEmbed)
                {
                    if (!placedId.Equals(fixedPlan.EmbeddedName, StringComparison.OrdinalIgnoreCase))
                        fixedPlan.OldZipKey = placedId;
                    fixedPlan.Notes.Add("It was embedded by the game without its files (broken for other players); it is embedded again properly.");
                }
                return fixedPlan;
            }

            var others = Simple(placedId, ItemState.EmbeddedByOthers, "already embedded by the game or another tool, left unchanged.");
            others.NeededFiles.Add(placedId);
            foreach (var r in refs)
                if (Resolve(placedId, r.AncestorLevel, r.FilePath, ctx.Tm).Target is { } t)
                    others.NeededFiles.Add(t);
            foreach (var t in textures)
                others.NeededFiles.Add(t);
            ctx.UsedByOthers.UnionWith(others.NeededFiles);
            return others;
        }

        if (ctx.Disk(placedId) is not null)
        {
            // The original placed again in a map that already has its embedded copy (e.g. the embedded map was
            // edited and the item placed from the item browser): treat it like that copy.
            var copy = ctx.OldRows.Values.FirstOrDefault(r => IsItem(r.Entry) && r.Original.Equals(placedId, StringComparison.OrdinalIgnoreCase));
            if (copy is not null)
                return PlanOurs(copy, ctx);
            return PlanFromDisk(placedId, ctx, ours: null);
        }

        return Simple(placedId, ItemState.NotFound, "not embedded and not in your Items folder (stock item or missing file), left unchanged.");
    }

    /// <summary>An item EmbedItems embedded before (it has a row in the map's EmbedTable).</summary>
    static ItemPlan PlanOurs(EmbedTable.Row row, Context ctx)
    {
        bool onDisk = ctx.Disk(row.Original) is not null;

        if (ctx.Options.OverwriteFromDisk && onDisk)
        {
            var fromDisk = PlanFromDisk(row.Original, ctx, row);
            if (fromDisk.State != ItemState.CannotEmbed)
                return fromDisk;

            var kept = PlanKeep(row, ctx);
            kept.Notes.Insert(0, $"The version in your Items folder can't be embedded ({fromDisk.Summary}). The embedded version is kept.");
            return kept;
        }

        var restore = PlanKeep(row, ctx);
        if (!onDisk)
            restore.Notes.Insert(0, $"The original (Items\\{ToRef(row.Original)}) is not in your Items folder; the embedded version is kept.");
        return restore;
    }

    enum FileStatus { Current, Missing, RefsBroken, IconMissing, Changed }

    /// <summary>Embed (or re-embed) the item and everything it uses from the Items folder.</summary>
    static ItemPlan PlanFromDisk(string originalPath, Context ctx, EmbedTable.Row? ours)
    {
        var plan = new ItemPlan { OriginalPath = originalPath };
        var files = ctx.Placer.Closure(originalPath, plan.Notes, out var error);
        if (files is null) return Fail(plan, error!);

        var item = files[0];
        plan.EmbeddedName = item.Entry;
        plan.FileCount = files.Count - 1;
        try { plan.Ident = GbxFileUtils.ReadIdent(item.Bytes!); }
        catch (Exception ex) { return Fail(plan, $"Can't read the item file: {ex.Message}"); }
        if (item.IsPrefab && item.Materials.Count > 0)
            plan.Notes.Add(PrefabTextureNote);

        bool changed = false;
        bool onlyIcons = true;   // nothing but icons to add
        foreach (var f in files)
        {
            plan.NeededFiles.Add(f.Entry);
            plan.Rows.Add(new EmbedTable.Row(f.Entry, f.Original, f.Hash));
            var status = Status(f, ctx);
            if (status == FileStatus.Current) continue;
            changed |= status == FileStatus.Changed;
            onlyIcons &= status == FileStatus.IconMissing;
            plan.FilesToWrite[f.Entry] = f.Bytes!;
        }
        NoteFiles(plan, files);

        if (ours is null)
        {
            if (files.Count == 1 && !item.Moved && !item.RefsRewritten)
            {
                plan.State = ItemState.WillAddUnchanged;
                plan.Summary = "uses no extra files, will be added to the map unchanged.";
            }
            else
            {
                plan.State = ItemState.WillEmbed;
                plan.Summary = $"will be embedded as {ToRef(plan.EmbeddedName)} with {plan.FileCount} file(s).";
            }
        }
        else if (plan.FilesToWrite.Count == 0)
        {
            plan.State = ItemState.UpToDate;
            plan.Summary = $"embedded as {ToRef(plan.EmbeddedName)}, up to date.";
        }
        else if (changed)
        {
            plan.State = ItemState.WillUpdate;
            plan.Summary = $"changed in your Items folder, the embedded copy {ToRef(plan.EmbeddedName)} will be updated.";
        }
        else if (onlyIcons)
        {
            plan.State = ItemState.WillUpdate;
            plan.Summary = $"embedded as {ToRef(plan.EmbeddedName)} without its icon; the icon will be added.";
        }
        else
        {
            plan.State = ItemState.WillRestoreFiles;
            plan.Summary = $"embedded as {ToRef(plan.EmbeddedName)}, but {plan.FilesToWrite.Count} file(s) are missing (map saved in the editor?); they will be added again.";
        }
        return plan;
    }

    /// <summary>
    /// How the map's copy of a disk file compares. The table's hash says whether the map was built from this disk
    /// version. Rows without a hash (maps embedded before 3.0) and files without a row are compared by content
    /// instead; rewritten ones can't be (GBX.NET's output contains a timestamp), so for those being present counts.
    /// </summary>
    static FileStatus Status(PlacedFile f, Context ctx)
    {
        var inZip = ctx.FromZip(f.Entry);
        var row = ctx.OldRows.GetValueOrDefault(f.Entry);
        if (row is { Hash.Length: > 0 })
        {
            if (row.Hash != f.Hash || !row.Original.Equals(f.Original, StringComparison.OrdinalIgnoreCase)) return FileStatus.Changed;
        }
        else if (inZip is null) return row is null ? FileStatus.Changed : FileStatus.Missing;
        // the map holds Gbx files uncompressed (see Embedder), the disk usually LZO-compressed: compare both forms
        else if (!f.RefsRewritten && !f.Bytes.AsSpan().SequenceEqual(inZip) &&
                 !(IsGbx(f.Entry) && GbxFileUtils.Uncompressed(f.Bytes!).AsSpan().SequenceEqual(inZip)))
            return FileStatus.Changed;

        if (inZip is null) return FileStatus.Missing;
        if (IsGbx(f.Entry) && !RefsCanonical(f.Entry, inZip, ctx)) return FileStatus.RefsBroken;
        // same disk file, but its references now lead elsewhere in the map (e.g. a target reached through a folder
        // link sits under its real path now): the map's copy would point at files that are removed
        if (IsGbx(f.Entry) && !SameTargets(f, inZip, ctx)) return FileStatus.Changed;
        // embedded without icons before (or the editor removed them)
        return ctx.Options.KeepIcons && IsItem(f.Entry) && !GbxFileUtils.HasIcon(inZip) && GbxFileUtils.HasIcon(f.Bytes!)
            ? FileStatus.IconMissing : FileStatus.Current;
    }

    static bool SameTargets(PlacedFile f, byte[] inZip, Context ctx)
    {
        try
        {
            var inMap = GbxFileUtils.ReadRefs(inZip).Select(r => Resolve(f.Entry, r.AncestorLevel, r.FilePath, ctx.Tm).Target ?? "");
            var now = f.Targets.Select(t => ctx.Placer.Get(t).Entry);
            return inMap.SequenceEqual(now, StringComparer.OrdinalIgnoreCase);
        }
        catch { return true; }   // unreadable: nothing to compare
    }

    /// <summary>Every reference of the map entry is a plain path down from its folder (the editor rewrites them to "ContentLoaded\...").</summary>
    static bool RefsCanonical(string entry, byte[] bytes, Context ctx)
    {
        try { return GbxFileUtils.ReadRefs(bytes).All(r => Resolve(entry, r.AncestorLevel, r.FilePath, ctx.Tm) is { Target: not null, Canonical: true }); }
        catch { return true; }   // unreadable: nothing we could fix
    }

    /// <summary>
    /// Keep the embedded item and its files as they are in the map, but put back missing files (rebuilt from the
    /// Items folder at the place the table records) and fix references the editor rewrote.
    /// </summary>
    static ItemPlan PlanKeep(EmbedTable.Row row, Context ctx)
    {
        var plan = new ItemPlan { OriginalPath = row.Original, EmbeddedName = row.Entry };
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<string>([row.Entry]);
        while (queue.Count > 0)
        {
            var entry = queue.Dequeue();
            if (!seen.Add(entry)) continue;
            bool isItem = entry.Equals(row.Entry, StringComparison.OrdinalIgnoreCase);
            var targets = new List<string>();

            if (ctx.FromZip(entry) is not { } bytes)
            {
                // dropped by an editor save: rebuild it from its original on disk (files without a row never moved)
                var original = ctx.OldRows.GetValueOrDefault(entry)?.Original ?? entry;
                var f = ctx.Placer.Get(original);
                if (f.Error is not null) return Protect(Fail(plan, f.Error), row, ctx);
                plan.Notes.AddRange(f.Notes);
                if (f.Bytes is null) continue;
                if (!f.Entry.Equals(entry, StringComparison.OrdinalIgnoreCase))
                    return Protect(Fail(plan, $"Items\\{ToRef(entry)} is missing in the map, and the version of Items\\{ToRef(original)} in your Items folder " +
                                              "now goes to a different place in the map. Embed it with updating from the Items folder turned on."), row, ctx);
                plan.FilesToWrite[entry] = f.Bytes;
                plan.Rows.Add(new EmbedTable.Row(entry, original, f.Hash));
                targets.AddRange(f.Targets.Select(t => ctx.Placer.Get(t).Entry));
                targets.AddRange(f.Materials);
                bytes = f.Bytes;
            }
            else
            {
                if (IsGbx(entry))
                {
                    List<GbxFileUtils.Ref> refs;
                    try { refs = GbxFileUtils.ReadRefs(bytes); }
                    catch (Exception ex)
                    {
                        if (isItem) return Protect(Fail(plan, $"Can't read the embedded item: {ex.Message}"), row, ctx);
                        plan.Notes.Add($"Can't read the references of Items\\{ToRef(entry)} ({ex.Message}); kept as it is.");
                        refs = [];
                    }
                    bool canonical = true;
                    foreach (var r in refs)
                    {
                        var (t, c) = Resolve(entry, r.AncestorLevel, r.FilePath, ctx.Tm);
                        if (t is null) return Protect(Fail(plan, $"Items\\{ToRef(entry)} in the map uses a file outside the Items folder ({r.FilePath})."), row, ctx);
                        targets.Add(t);
                        canonical &= c;
                    }
                    if (!canonical)
                    {
                        try { plan.FilesToWrite[entry] = GbxFileUtils.RewriteRefs(bytes, targets.Select(t => RelativeTo(Folder(entry), t)).ToList()); }
                        catch (Exception ex) { return Protect(Fail(plan, $"Can't fix the references of Items\\{ToRef(entry)}: {ex.Message}"), row, ctx); }
                    }
                    targets.AddRange(ctx.Placer.MaterialFiles(bytes, out _));
                }
                plan.Rows.Add(ctx.OldRows.GetValueOrDefault(entry) ?? new EmbedTable.Row(entry, entry, ""));
            }

            if (isItem)
            {
                try { plan.Ident = GbxFileUtils.ReadIdent(bytes); }
                catch (Exception ex) { return Protect(Fail(plan, $"Can't read the embedded item: {ex.Message}"), row, ctx); }
            }
            else plan.FileCount++;
            plan.NeededFiles.Add(entry);
            foreach (var t in targets) queue.Enqueue(t);
        }

        if (plan.FilesToWrite.Count == 0)
        {
            plan.State = ItemState.UpToDate;
            plan.Summary = $"embedded as {ToRef(row.Entry)}, complete.";
        }
        else
        {
            plan.State = ItemState.WillRestoreFiles;
            plan.Summary = $"embedded as {ToRef(row.Entry)}, but {plan.FilesToWrite.Count} file(s) are missing (map saved in the editor?); they will be added again.";
        }
        return plan;
    }

    /// <summary>An item of ours that can't be handled now: keep its files and rows as they are in the map.</summary>
    static ItemPlan Protect(ItemPlan plan, EmbedTable.Row row, Context ctx)
    {
        foreach (var entry in EmbedTable.ZipClosure(row.Entry, ctx.Zip, ctx.Tm))
        {
            plan.NeededFiles.Add(entry);
            if (ctx.OldRows.TryGetValue(entry, out var r)) plan.Rows.Add(r);
        }
        return plan;
    }

    static void NoteFiles(ItemPlan plan, List<PlacedFile> files)
    {
        foreach (var f in files.Where(f => plan.FilesToWrite.ContainsKey(f.Entry)))
        {
            if (f.Moved && !IsItem(f.Original))
                plan.PathNotes.Add($"Items\\{ToRef(f.Original)} uses files above its folder; in the map it goes to Items\\{ToRef(f.Entry)}.");
            else if (f.HadIndirectRefs)
                plan.PathNotes.Add($"Items\\{ToRef(f.Original)} used absolute or indirect paths; in the map they become plain relative paths.");
        }
    }

    static List<GbxFileUtils.Ref> TryReadRefs(byte[] bytes)
    {
        try { return GbxFileUtils.ReadRefs(bytes); }
        catch { return []; }
    }

    const string PrefabTextureNote =
        "It's a moving item (prefab): those never read textures from the map, only from the Items folder (in-game tests). " +
        "Its own textures only show for players who have them at the same path; for shared maps use game textures.";

    static ItemPlan Simple(string path, ItemState state, string summary) =>
        new() { OriginalPath = path, State = state, Summary = summary };

    static ItemPlan Fail(ItemPlan plan, string reason)
    {
        plan.State = ItemState.CannotEmbed;
        plan.Summary = reason;
        plan.FilesToWrite.Clear();
        plan.NeededFiles.Clear();
        plan.Rows.Clear();
        return plan;
    }
}
