namespace Exosphere.Game;

using System.Collections.Generic;
using System.Linq;
using Exosphere.Simulation;
using Godot;

/// <summary>
/// Equipment of the Starbase launch site: tanks, pump houses, pipe racks, vaporizers, deluge tanks and bunkers of
/// the SpaceX-Blender model. <c>tools/assets/pack_starbase_site.py</c> has put it on the OpenStreetMap positions of
/// <c>starbase_openmap.json</c>, so it is placed as a whole at the origin of that map.
/// </summary>
public partial class LaunchPadController
{
    private const string StarbaseSiteModelPath = "res://assets/third_party/spacex_blender/starbase_site.glb";

    /// <summary>Mapped buildings that the model draws. The others keep their plain volume.</summary>
    private static readonly HashSet<string> BuildingsInSiteModel = new()
    {
        "Megabunker", "Power Bunker", "Pad 2 Power & Comms", "Pad 2 LOX GSE", "Pad 2 CH4 GSE",
    };

    private bool BuildStarbaseSiteModel(SiteMap map)
    {
        if (GD.Load<PackedScene>(StarbaseSiteModelPath) is not { } scene) return false;
        var paint = new Dictionary<string, Material>
        {
            ["matte"] = VertexPaint(0.62f, 0.0f),
            ["metal"] = VertexPaint(0.42f, 0.55f),
        };
        var model = scene.Instantiate<Node3D>();
        var origin = map.SourceOrigin;
        foreach (var piece in model.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>())
        {
            if (piece.Mesh is not { } mesh) continue;
            var node = new MeshInstance3D { Name = "Site" + piece.Name, Mesh = mesh };
            for (int i = 0; i < mesh.GetSurfaceCount(); i++)
                if (mesh.SurfaceGetMaterial(i) is { } source && paint.TryGetValue(source.ResourceName, out var material))
                    node.SetSurfaceOverrideMaterial(i, material);
            node.Position = new Vector3((float)origin.EastM * U, GradeY, (float)origin.SouthM * U);
            node.Scale = Vector3.One * U;
            AddChild(node);
        }
        model.Free();
        return true;
    }

    /// <summary>Tower 1 is the same lattice of prefabricated segments; its arms stay those of the simulated catch.</summary>
    private bool BuildTowerModel(Vector3 placeM)
    {
        if (GD.Load<PackedScene>(Pad2ModelPath) is not { } scene) return false;
        var model = scene.Instantiate<Node3D>();
        var parts = model.GetChild<Node3D>(0);
        var paint = Pad2Materials();
        PlaceModel(parts, "Tower", placeM, paint)?.SetMeta(PadNightLighting.LampBoxMeta, TowerLampBox);
        PlaceShipArm(parts, placeM, paint);
        model.Free();
        return true;
    }

    /// <summary>The tower of the other pad, turned so that its arms reach over that pad's own mount.</summary>
    private bool BuildNeighbourTower(SiteMapFeature tower, SiteMap map)
    {
        var site = LaunchSite.LoadFromJson(GameDataPath.Combine("launch_sites", $"{tower.DrawnBySite}.json"));
        if (GD.Load<PackedScene>(Pad2ModelPath) is not { } scene) return false;
        var model = scene.Instantiate<Node3D>();
        var parts = model.GetChild<Node3D>(0);
        var paint = Pad2Materials();
        var mount = map.ToLocal(site.MountLatitude, site.MountLongitude);
        float turn = -Mathf.Atan2((float)(mount.SouthM - tower.Centre.SouthM), (float)(mount.EastM - tower.Centre.EastM));
        var root = new Node3D
        {
            Name = $"GeoTower_{tower.Id}",
            Position = new Vector3((float)tower.Centre.EastM * U, GradeY, (float)tower.Centre.SouthM * U),
            Rotation = new Vector3(0f, turn, 0f),
            Scale = Vector3.One * U,
        };
        AddChild(root);
        PlaceModel(parts, "Tower", Vector3.Zero, paint, root);
        // No record says where the arms of the other pad were on a launch day: tower 1 shows them parked low,
        // tower 2, which had not flown when Pad 1 did, shows none.
        if (tower.DrawnBySite == "starbase")
        {
            const float parkedM = 34f;
            var hinge = new Vector3(ModelArmHinge.X, parkedM, ModelArmHinge.Z);
            PlaceModel(parts, "Carriage", new Vector3(0f, parkedM, 0f), paint, root);
            PlaceModel(parts, "ArmL", hinge, paint, root);
            PlaceModel(parts, "ArmR", hinge, paint, root);
        }
        model.Free();
        return true;
    }

    private static StandardMaterial3D VertexPaint(float roughness, float metallic) => new()
    {
        VertexColorUseAsAlbedo = true,
        VertexColorIsSrgb = true,
        Roughness = roughness,
        Metallic = metallic,
    };
}
