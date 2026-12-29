using System.Numerics;
using GBX.NET;
using GBX.NET.Engines.GameData;
using GBX.NET.Engines.Meta;
using GBX.NET.Engines.MetaNotPersistent;
using GBX.NET.Engines.MwFoundations;
using GBX.NET.Engines.Plug;

namespace EmbedItems.Core;

/// <summary>
/// Placeholder items for maps several people work on: a plain box with the size of the real item and no extra files.
/// The editor embeds such an item itself, so it survives saves by people who don't have the real item (those would
/// lose items that use extra files, and with them the placed objects).
///
/// The placeholder of Items\X\Tree.Item.Gbx is always Items\_EmbedItems\X\Tree.Item.Gbx. The path alone says which
/// item it stands for, so nothing else has to survive in the map.
/// </summary>
public static class Placeholder
{
    /// <summary>Folder (Items-relative) all placeholders are in. Only in maps, never on disk.</summary>
    public const string Folder = "_EmbedItems";

    public static string EntryOf(string originalPath) => Folder + "/" + originalPath;

    /// <summary>The item a placed object's path stands for, or null if it isn't a placeholder.</summary>
    public static string? OriginalOf(string path) =>
        PathUtils.IsBelow(path, Folder) ? path[(Folder.Length + 1)..] : null;

    /// <summary>
    /// Builds the placeholder of an item on disk. Taken over from the item, because placed objects depend on it:
    /// placement (pivots, grid), waypoint type and the number of variants (a placed object stores its variant as an
    /// index). Everything else comes from the template.
    /// </summary>
    public static byte[] Create(string itemFile)
    {
        // parsed from its path, so GBX.NET can load meshes that are in their own files
        var original = Gbx.ParseNode<CGameItemModel>(itemFile);
        var item = LoadTemplate();
        var entity = (CGameCommonItemEntityModel)item.EntityModel!;

        // The author stays the template's: an item whose author is changed afterwards doesn't show in play mode.
        item.Name = Path.GetFileName(itemFile)[..^".Item.Gbx".Length] + " (placeholder)";
        item.WaypointType = original.WaypointType;

        if (original.EntityModel is NPlugItem_SVariantList list)
        {
            item.EntityModel = new NPlugItem_SVariantList
            {
                Version = 1,
                Variants = (list.Variants ?? []).Select(v => new NPlugItem_SVariant
                {
                    Tags = v.Tags,
                    HiddenInManualCycle = v.HiddenInManualCycle,
                    EntityModel = BoxFor(v.EntityModel),
                }).ToArray(),
            };
        }
        else
        {
            var bounds = BoundsOf((CMwNod?)original.EntityModel ?? original.EntityModelEdition);
            SetBox(entity, bounds);
            if (original.WaypointType == CGameItemModel.EWaypointType.None) entity.TriggerShape = null;
            if (original.EntityModel is CGameCommonItemEntityModel common) entity.SpawnLoc = common.SpawnLoc;
        }

        var templatePlacement = item.DefaultPlacement;
        item.DefaultPlacement = original.DefaultPlacement ?? templatePlacement;
        var bytes = Save(item);
        if (GbxFileUtils.ReadRefs(bytes).Count == 0) return bytes;

        // the item's placement settings are in a file of their own: a placeholder must not need any file
        item.DefaultPlacement = templatePlacement;
        return Save(item);
    }

    static byte[] Save(CGameItemModel item)
    {
        var ms = new MemoryStream();
        item.Save(ms);
        return ms.ToArray();
    }

    /// <summary>
    /// The template: a static item with a unit cube (0..1), game material TrackBorders, no collision (the box of an
    /// arch or a tree would block the road) and a checkpoint trigger of the same shape. Built with the ItemCompiler of
    /// TM_CSharpMapping.
    /// </summary>
    static CGameItemModel LoadTemplate()
    {
        using var stream = typeof(Placeholder).Assembly.GetManifestResourceStream("PlaceholderBox.Item.Gbx")!;
        return Gbx.ParseNode<CGameItemModel>(stream);
    }

    static CPlugStaticObjectModel BoxFor(CMwNod? model)
    {
        var entity = (CGameCommonItemEntityModel)LoadTemplate().EntityModel!;   // its own copy: the vertices are changed
        SetBox(entity, BoundsOf(model));
        return entity.StaticObject!;
    }

    /// <summary>Stretches the template's unit cube (mesh and trigger) to the bounds.</summary>
    static void SetBox(CGameCommonItemEntityModel entity, Bounds bounds)
    {
        Vec3 Place(Vec3 p) => new(
            bounds.Min.X + p.X * bounds.Size.X,
            bounds.Min.Y + p.Y * bounds.Size.Y,
            bounds.Min.Z + p.Z * bounds.Size.Z);

        var visual = entity.StaticObject!.Mesh!.Visuals![0];
        var stream = visual.VertexStreams[0];
        stream.Positions = stream.Positions!.Select(Place).ToArray();
        var (center, half) = (bounds.Min + bounds.Size / 2, bounds.Size / 2);
        visual.BoundingBox = new BoxAligned(center.X, center.Y, center.Z, half.X, half.Y, half.Z);

        if (entity.TriggerShape is CPlugSurface { Surf: CPlugSurface.Mesh trigger })
            trigger.Vertices = trigger.Vertices.Select(Place).ToArray();
    }

    // --- size of the real item -------------------------------------------------------------------------------

    /// <summary>Axis-aligned box that grows with every point added.</summary>
    sealed class Bounds
    {
        public Vector3 Min = new(float.MaxValue);
        public Vector3 Max = new(float.MinValue);
        public Vector3 Size => Max - Min;
        public bool IsEmpty => Min.X > Max.X;

        public void Add(Vector3 p)
        {
            if (!float.IsFinite(p.X + p.Y + p.Z)) return;
            Min = Vector3.Min(Min, p);
            Max = Vector3.Max(Max, p);
        }
    }

    static Bounds BoundsOf(CMwNod? model)
    {
        var bounds = new Bounds();
        AddModel(bounds, model, Matrix4x4.Identity);
        if (bounds.IsEmpty)
        {
            // nothing visible (light, sound, trigger) or a file is missing: a 2 m box standing on the origin
            bounds.Add(new Vector3(-1, 0, -1));
            bounds.Add(new Vector3(1, 2, 1));
        }
        // flat items (decals, signs) still need a box one can see and click
        var pad = Vector3.Max(new Vector3(0.1f) - bounds.Size, Vector3.Zero) / 2;
        bounds.Min -= pad;
        bounds.Max += pad;
        return bounds;
    }

    /// <summary>Adds everything visible. Moving parts count where they are placed, not along their way.</summary>
    static void AddModel(Bounds bounds, CMwNod? model, Matrix4x4 transform)
    {
        switch (model)
        {
            case CGameCommonItemEntityModel common:
                AddModel(bounds, common.StaticObject, transform);
                break;
            case CGameCommonItemEntityModelEdition edition:   // made in the game's mesh modeler
                foreach (var layer in edition.MeshCrystal?.Layers.OfType<CPlugCrystal.GeometryLayer>() ?? [])
                    AddPoints(bounds, layer.Crystal?.Positions, transform);
                break;
            case CPlugPrefab prefab:
                foreach (var ent in prefab.Ents)
                {
                    var rotation = new Quaternion(ent.Rotation.X, ent.Rotation.Y, ent.Rotation.Z, ent.Rotation.W);
                    var local = Matrix4x4.CreateFromQuaternion(rotation) * Matrix4x4.CreateTranslation(ent.Position.X, ent.Position.Y, ent.Position.Z);
                    AddModel(bounds, ent.Model, local * transform);
                }
                break;
            case CPlugStaticObjectModel stat: AddModel(bounds, stat.Mesh, transform); break;
            case CPlugDynaObjectModel dyna: AddModel(bounds, dyna.Mesh, transform); break;
            case CPlugSolid2Model mesh:
                foreach (var visual in mesh.Visuals ?? []) AddVisual(bounds, visual, transform);
                break;
            case CPlugVegetTreeModel tree:
                foreach (var geometry in (tree.LodModels ?? []).SelectMany(l => l.ShadedGeoms ?? [])) AddVisual(bounds, geometry.Visual, transform);
                break;
        }
    }

    static void AddVisual(Bounds bounds, CPlugVisual? visual, Matrix4x4 transform)
    {
        foreach (var stream in visual?.VertexStreams ?? []) AddPoints(bounds, stream?.Positions, transform);
    }

    static void AddPoints(Bounds bounds, Vec3[]? points, Matrix4x4 transform)
    {
        foreach (var p in points ?? []) bounds.Add(Vector3.Transform(new Vector3(p.X, p.Y, p.Z), transform));
    }
}
