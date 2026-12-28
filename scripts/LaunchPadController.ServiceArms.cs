using Godot;
using System.Collections.Generic;
using System.Linq;
using Exosphere.Simulation.Visual;

namespace Exosphere.Game;

/// <summary>
/// Service arms between the umbilical tower and the vehicle: nine on a Saturn V, five of which swing
/// away at liftoff, and one parked access arm for the other vehicles.
/// </summary>
public partial class LaunchPadController
{
    private readonly List<(Node3D Hinge, ServiceArm Arm, float JoinedYaw, float SwingYaw)> _serviceArms = new();
    private double _armReleaseTime = double.NegativeInfinity;
    private float _armDatumY;

    private static bool SaturnVOnPad => SimulationBridge.Instance?.ActiveVessel?.Parts.Parts
        .Any(p => p.Definition.HasVehicleRole("sic_tank")) == true;

    /// <summary>
    /// <paramref name="faceM"/> is the distance from the vehicle axis to the tower face, on the -X
    /// side, and <paramref name="halfWidthM"/> where the hinges stand on that face.
    /// </summary>
    private void BuildServiceArms(float faceM, float halfWidthM, float otherVehicleArmM)
    {
        bool saturnV = SaturnVOnPad;
        IReadOnlyList<ServiceArm> arms = saturnV
            ? ServiceArms.SaturnV
            : new[] { new ServiceArm(1, "Access", (otherVehicleArmM - 2.93) / 0.0254, 2.0) };
        var steel = saturnV ? Mat(new Color(0.42f, 0.10f, 0.07f), 0.62f, 0.25f) : Mat(new Color(0.28f, 0.28f, 0.31f), 0.60f, 0.80f);
        var white = Mat(new Color(0.72f, 0.72f, 0.69f), 0.70f, 0.05f);
        foreach (var arm in arms)
        {
            // The command module arm hangs from the other corner: it sits less than its depth above arm 8.
            float side = arm.Number == 9 ? -1f : 1f;
            var hinge = new ServiceArmHinge(faceM, halfWidthM);
            float joined = side * Mathf.Atan2(halfWidthM, faceM);
            var node = new Node3D
            {
                Name = $"ServiceArm{arm.Number}Hinge",
                Position = new Vector3(-faceM, 0f, side * halfWidthM) * U,
            };
            AddChild(node);
            BuildServiceArm(node, arm, (float)hinge.LengthM(arm), steel, white);
            _serviceArms.Add((node, arm, joined, -side * (float)hinge.SwingRad));
        }
        _armDatumY = (float)VehicleInterfaceElevationM * U;
        UpdateServiceArms();
    }

    private void UpdateServiceArms()
    {
        if (_serviceArms.Count == 0 || SimulationBridge.Instance is not { ActiveVessel: { } vessel } bridge) return;
        double now = bridge.Universe.CurrentTime;
        if (vessel.IsGroundHeld)
        {
            _armReleaseTime = double.PositiveInfinity;
            // The active vehicle is drawn at the origin; its hold does not count the site altitude.
            _armDatumY = ToLocal(Vector3.Zero).Y;
        }
        else if (double.IsPositiveInfinity(_armReleaseTime)) _armReleaseTime = now;
        foreach (var (hinge, arm, joined, swing) in _serviceArms)
        {
            hinge.Position = hinge.Position with { Y = _armDatumY + (float)arm.HeightM * U };
            hinge.Rotation = new Vector3(0f, joined + swing * (float)ServiceArms.SwingFraction(arm, now - _armReleaseTime), 0f);
        }
    }

    /// <summary>Box truss along +X with its walkway, lines and the umbilical carrier at the tip.</summary>
    private static void BuildServiceArm(Node3D hinge, ServiceArm arm, float lengthM, Material steel, Material white)
    {
        const float chord = 0.16f, brace = 0.09f;
        float w = 0.5f * ((float)ServiceArms.WidthM - chord), h = 0.5f * ((float)ServiceArms.DepthM - chord);
        var frame = new SurfaceTool();
        frame.Begin(Mesh.PrimitiveType.Triangles);
        AddMember(frame, new Vector3(0, -h - 0.4f, 0), new Vector3(0, h + 0.4f, 0), 0.45f);
        int bays = Mathf.Max(1, Mathf.RoundToInt(lengthM / 2f));
        for (int i = 0; i <= bays; i++)
        {
            float x = lengthM * i / bays, next = lengthM * (i + 1) / bays;
            foreach (float z in new[] { -w, w })
            {
                AddMember(frame, new Vector3(x, -h, z), new Vector3(x, h, z), brace);
                if (i == bays) continue;
                float low = i % 2 == 0 ? -h : h;
                AddMember(frame, new Vector3(x, low, z), new Vector3(next, -low, z), brace);
            }
            foreach (float y in new[] { -h, h })
                AddMember(frame, new Vector3(x, y, -w), new Vector3(x, y, w), brace);
        }
        foreach (float y in new[] { -h, h })
            foreach (float z in new[] { -w, w })
                AddMember(frame, new Vector3(0, y, z), new Vector3(lengthM, y, z), chord);
        AddBlock(frame, new Vector3(0.5f * lengthM, -h + 0.1f, 0), new Vector3(lengthM, 0.06f, 2f * w));
        AddArmMesh(hinge, $"ServiceArm{arm.Number}", frame, steel);

        var fittings = new SurfaceTool();
        fittings.Begin(Mesh.PrimitiveType.Triangles);
        if (arm.Number == 9)
            AddBlock(fittings, new Vector3(lengthM - 1.2f, 0.1f, 0), new Vector3(2.4f, 2.4f, 2.2f)); // white room
        else
        {
            AddBlock(fittings, new Vector3(lengthM - 0.25f, 0, 0), new Vector3(0.5f, 1.5f, 1.5f));
            foreach (float z in new[] { -0.45f, 0f, 0.45f })
                AddMember(fittings, new Vector3(0, 0.45f, z), new Vector3(lengthM, 0.45f, z), 0.22f);
        }
        AddArmMesh(hinge, $"ServiceArm{arm.Number}Umbilical", fittings, white);
    }

    private static void AddArmMesh(Node3D parent, string name, SurfaceTool tool, Material material)
    {
        var node = new MeshInstance3D { Name = name, Mesh = tool.Commit() };
        node.SetSurfaceOverrideMaterial(0, material);
        parent.AddChild(node);
    }

    private static void AddBlock(SurfaceTool tool, Vector3 centreM, Vector3 sizeM) =>
        tool.AppendFrom(new BoxMesh { Size = sizeM * U }, 0, new Transform3D(Basis.Identity, centreM * U));

    /// <summary>Square bar between two points of the X-Y plane or along Z.</summary>
    private static void AddMember(SurfaceTool tool, Vector3 fromM, Vector3 toM, float thicknessM)
    {
        Vector3 along = toM - fromM;
        var up = Mathf.Abs(along.Normalized().Y) > 0.99f ? Vector3.Right : Vector3.Up;
        tool.AppendFrom(new BoxMesh { Size = new Vector3(thicknessM, thicknessM, along.Length()) * U }, 0,
            new Transform3D(Basis.LookingAt(along, up), 0.5f * (fromM + toM) * U));
    }
}
