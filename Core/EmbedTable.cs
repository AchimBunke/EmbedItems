using System.Text.Json;
using System.Text.Json.Serialization;
using GBX.NET.Engines.Game;
using GBX.NET.Engines.Script;
using static EmbedItems.Core.PathUtils;

namespace EmbedItems.Core;

/// <summary>
/// The record of what EmbedItems wrote into a map: one row per zip entry, stored as JSON in the map's script
/// metadata (trait "EmbedItems"). Map metadata survives saving the map in the editor (in-game test, 20 KB of text
/// fine), unlike the extra files themselves.
///   Entry:    Items-relative path of the zip entry
///   Original: where the file lives in the Items folder (left out in the JSON when it is the same as Entry)
///   Hash:     GbxFileUtils.Hash of the disk file it was built from ("" = unknown, from maps embedded before 3.0)
/// Zip entries without a row are not EmbedItems' (the game or another tool put them there) and are left alone.
/// </summary>
public static class EmbedTable
{
    public const string TraitName = "EmbedItems";

    public sealed record Row(string Entry, string Original, string Hash)
    {
        public bool Moved => !Entry.Equals(Original, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Rows by zip entry. Reads the trait; maps embedded before it existed get rows from their Description markers.</summary>
    public static Dictionary<string, Row> Read(CGameCtnChallenge map, IReadOnlyDictionary<string, byte[]> zip, TrackmaniaFolder tm)
    {
        var rows = new Dictionary<string, Row>(StringComparer.OrdinalIgnoreCase);
        if (Parse(map.ScriptMetadata?.GetText(TraitName)) is { } stored)
        {
            foreach (var r in stored) rows.TryAdd(r.Entry, r);
            return rows;
        }
        foreach (var r in FromMarkers(zip, tm)) rows.TryAdd(r.Entry, r);
        return rows;
    }

    /// <summary>Stores the rows in the map (replacing the old ones); no rows removes the trait.</summary>
    public static void Write(CGameCtnChallenge map, IEnumerable<Row> rows)
    {
        var list = rows.OrderBy(r => r.Entry, StringComparer.OrdinalIgnoreCase).ToList();
        if (list.Count == 0)
        {
            map.ScriptMetadata?.Traits.Remove(TraitName);
            return;
        }
        map.ScriptMetadata ??= new CScriptTraitsMetadata();
        map.ScriptMetadata.Declare(TraitName, Format(list));
    }

    public static string Format(IEnumerable<Row> rows)
    {
        var doc = new TableJson
        {
            Files = rows.Select(r => new RowJson { Entry = ToRef(r.Entry), Original = r.Moved ? ToRef(r.Original) : null, Hash = r.Hash }).ToList(),
        };
        return JsonSerializer.Serialize(doc, TableJsonContext.Default.TableJson);
    }

    /// <summary>Rows from the JSON text, or null when there is none or it can't be read.</summary>
    public static List<Row>? Parse(string? text)
    {
        if (string.IsNullOrEmpty(text)) return null;
        TableJson? doc;
        try { doc = JsonSerializer.Deserialize(text, TableJsonContext.Default.TableJson); }
        catch (JsonException) { return null; }
        return doc?.Files
            .Where(f => !string.IsNullOrEmpty(f.Entry))
            .Select(f => new Row(Norm(f.Entry), Norm(f.Original ?? f.Entry), f.Hash ?? ""))
            .ToList();
    }

    /// <summary>
    /// Maps embedded before 3.0: every item with an "[EmbedItems]" line in its Description is ours (it sits at
    /// Entry, came from the marker's path), and so is every file it reaches in the map. Those files were never
    /// moved, so their original path is their entry; their disk hash wasn't recorded.
    /// </summary>
    static List<Row> FromMarkers(IReadOnlyDictionary<string, byte[]> zip, TrackmaniaFolder tm)
    {
        var rows = new List<Row>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, bytes) in zip)
        {
            if (!IsItem(key)) continue;
            OriginalPathMarker.Info? marker;
            try { marker = OriginalPathMarker.Read(GbxFileUtils.ReadDescription(bytes)); }
            catch { continue; }   // not readable as an item: not ours
            if (marker is null || !seen.Add(key)) continue;
            rows.Add(new Row(key, marker.OriginalPath, marker.Hash));
            foreach (var dep in ZipClosure(key, zip, tm).Skip(1))
                if (seen.Add(dep)) rows.Add(new Row(dep, dep, ""));
        }
        return rows;
    }

    /// <summary>
    /// The entry and every entry it reaches through references and custom-material textures, as far as they are in
    /// the zip (first element: the entry itself). References are resolved from each entry's place in the zip.
    /// </summary>
    public static List<string> ZipClosure(string entry, IReadOnlyDictionary<string, byte[]> zip, TrackmaniaFolder tm)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<string>([entry]);
        while (queue.Count > 0)
        {
            var e = queue.Dequeue();
            if (!seen.Add(e)) continue;
            result.Add(e);
            if (!IsGbx(e) || !zip.TryGetValue(e, out var bytes)) continue;
            try
            {
                foreach (var r in GbxFileUtils.ReadRefs(bytes))
                    if (Resolve(e, r.AncestorLevel, r.FilePath, tm).Target is { } t) queue.Enqueue(t);
            }
            catch { }   // unreadable: nothing more to find
            try
            {
                var textures = GbxFileUtils.ReadMaterialTextures(bytes);
                foreach (var p in textures.Required.Concat(textures.Optional))
                    if (MaterialTextureTarget(p) is { } t && zip.ContainsKey(t)) queue.Enqueue(t);
            }
            catch { }
        }
        return result;
    }

    // JSON shape: {"Format":1,"Files":[{"Entry":"A_1234abcd.Item.Gbx","Original":"X\\A.Item.Gbx","Hash":"..."}]}
    // Paths use backslashes like Gbx references do.
    internal sealed class TableJson
    {
        public int Format { get; set; } = 1;
        public List<RowJson> Files { get; set; } = [];
    }

    internal sealed class RowJson
    {
        public string Entry { get; set; } = "";
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Original { get; set; }
        public string? Hash { get; set; }
    }
}

// source-generated, so the trimmed exes need no reflection for the JSON
[JsonSerializable(typeof(EmbedTable.TableJson))]
internal partial class TableJsonContext : JsonSerializerContext;
