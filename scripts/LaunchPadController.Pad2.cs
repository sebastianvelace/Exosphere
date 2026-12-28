namespace Exosphere.Game;

using Godot;
using Exosphere.Simulation;
using Exosphere.Simulation.Visual;

/// <summary>
/// Starbase Pad 2: the square mount over its open flame trench, the integration tower and the shorter
/// catch arms, from the SpaceX-Blender model (assets/third_party/spacex_blender/NOTICE.md). Drawing only.
/// The arms meet the hull where <see cref="LaunchComplexSpec.GetCatchArmRails"/> already holds it, so the
/// tower stands where the arm base of the physics is, 5 m farther from the mount than in the model.
/// </summary>
public partial class LaunchPadController
{
    private const string Pad2ModelPath = "res://assets/third_party/spacex_blender/starbase_pad2.glb";
    private const float Pad2SlabTopM = 5.5f;                // SLAB_RAISE of tools/assets/pack_starbase_pad2.py
    private const float Pad2BermWidthM = 13f;
    // The model holds its ship arm for a booster that stands on a deck 16.5 m high.
    private static readonly float ShipArmRaiseM = (float)Spec.VehicleInterfaceElevation - 16.5f;
    private const float ModelCarriageM = 108f, ModelHoistTopM = 142.8f, ModelHoistLengthM = 33.3f;
    // Hinges of the model, from its tower axis.
    private static readonly Vector3 ModelArmHinge = new(7.5f, ModelCarriageM, -6.5f);
    private static readonly Vector3 ModelShipArmHinge = new(-7.5f, 90.4f, 7.5f);
    private static readonly float ArmHingeEastM = (float)(Spec.OlitEast + 0.5 * Spec.OlitWidth);
    private static readonly Vector3 Pad2TowerM = new(ArmHingeEastM - ModelArmHinge.X, 0f, -ModelArmHinge.Z);

    // The ship arm of the model reaches 39.7 m to the vehicle axis and this one 46.2 m.
    private const float ShipArmStretch = 1.174f, ShipArmMatedDeg = 8.4f, ShipArmClearDeg = -48f;
    private const float ShipArmDegPerSecond = 9f, ArmDegPerSecond = 12f;

    // The box of the tower mesh takes in its stair and its base; the work lights go up its columns.
    private static readonly Aabb TowerLampBox = new(new Vector3(-7f, 12f, -7f), new Vector3(14f, 134f, 14f));

    private Node3D? _pad2ArmL, _pad2ArmR, _pad2ShipArm, _pad2Hoist;
    private readonly Node3D?[] _pad2Actuators = new Node3D?[4];
    private float _pad2RestHeightM = (float)Spec.VehicleInterfaceElevation;
    private float _pad2ArmAngleL = float.NaN, _pad2ArmAngleR = float.NaN, _pad2ShipArmDeg;
    private float _shipArmMatedDeg, _shipArmStretch = 1f;

    private bool IsPad2 => LaunchSiteId == "starbase_pad2";

    private bool BuildStarbasePad2()
    {
        if (GD.Load<PackedScene>(Pad2ModelPath) is not { } scene) return false;
        var model = scene.Instantiate<Node3D>();
        model = model.GetChild<Node3D>(0);
        var paint = Pad2Materials();

        Vector3 ground = new(0f, Pad2SlabTopM, 0f);
        PlaceModel(model, "Slab", ground, paint);
        BuildPad2Berm(CreateLaunchSurfaceMaterial(new Color(0.66f, 0.63f, 0.56f), 0.40f, 0.30f, 0.16f, 0.0f));
        PlaceModel(model, "Mount", ground, paint)?.SetMeta(PadNightLighting.LampBoxMeta,
            new Aabb(new Vector3(-8f, 13f, -8f), new Vector3(16f, 4f, 16f)));
        PlaceModel(model, "TrenchFloor", ground, paint);
        PlaceModel(model, "Tower", Pad2TowerM, paint)?.SetMeta(PadNightLighting.LampBoxMeta, TowerLampBox);
        PlaceShipArm(model, Pad2TowerM, paint);
        _pad2Hoist = PlaceModel(model, "HoistBelt", Pad2TowerM + new Vector3(7.5f, ModelHoistTopM, -6.5f), paint);
        // The exhaust leaves along the trench: LaunchEffectsController reads this direction.
        AddChild(new Node3D { Name = "FlameTrench", Position = new Vector3(0f, 0f, 31.5f * U) });

        float hingeY = (float)(Spec.ArmHeightM - CatchArmPose.PadTopAboveHingeM);
        Vector3 hinge = new(ArmHingeEastM, hingeY, 0f);
        int first = GetChildCount();
        PlaceModel(model, "Carriage", new Vector3(Pad2TowerM.X, hingeY, Pad2TowerM.Z), paint);
        _pad2ArmL = PlaceModel(model, "ArmL", hinge, paint);
        _pad2ArmR = PlaceModel(model, "ArmR", hinge, paint);
        // The catch pads slide along the arms; the pins of the game rest nearer to the tower than in the model.
        float slide = (float)(0.5 * Spec.ArmReachM - CatchArmPose.ModelPadStationM);
        var along = new Vector3(Mathf.Cos((float)CatchArmPose.ModelRailAngleRad), 0f, Mathf.Sin((float)CatchArmPose.ModelRailAngleRad));
        PlaceModel(model, "PusherL", along * slide, paint, _pad2ArmL);
        PlaceModel(model, "PusherR", along * slide, paint, _pad2ArmR);
        string[] rams = { "ActuatorBarrelL", "ActuatorRodL", "ActuatorBarrelR", "ActuatorRodR" };
        for (int i = 0; i < rams.Length; i++)
        {
            Vector3 fromHinge = (model.GetNodeOrNull<Node3D>(rams[i])?.Position ?? ModelArmHinge) - ModelArmHinge;
            _pad2Actuators[i] = PlaceModel(model, rams[i], hinge + fromHinge, paint);
        }
        for (int i = first; i < GetChildCount(); i++)
            if (GetChild(i) is Node3D node) _carriageNodes.Add((node, node.Position.Y));
        model.GetParent().Free();

        PoseHoist(Spec.ArmHeightM);
        PoseShipArm();
        PosePad2Arms(float.PositiveInfinity);
        return true;
    }

    /// <summary>
    /// The ship arm hinges on the tower and is turned and stretched until its head meets the vehicle on the mount.
    /// </summary>
    private void PlaceShipArm(Node3D model, Vector3 towerM, Dictionary<string, Material> paint)
    {
        Vector3 hinge = towerM + ModelShipArmHinge + Vector3.Up * ShipArmRaiseM;
        PlaceModel(model, "ShipArmMount", hinge, paint);
        _pad2ShipArm = PlaceModel(model, "ShipArm", hinge, paint);
        var fromPad2 = Pad2TowerM + ModelShipArmHinge;
        _shipArmMatedDeg = ShipArmMatedDeg
            + Mathf.RadToDeg(Mathf.Atan2(hinge.Z, -hinge.X) - Mathf.Atan2(fromPad2.Z, -fromPad2.X));
        _shipArmStretch = ShipArmStretch * new Vector2(hinge.X, hinge.Z).Length() / new Vector2(fromPad2.X, fromPad2.Z).Length();
        _pad2ShipArmDeg = _shipArmMatedDeg;
        PoseShipArm();
    }

    /// <summary>Four masts at the corners of the slab: two on the vehicle, two on the tower and the ground.</summary>
    private static (Vector3 position, Vector3 target)[] Pad2Floodlights() => new[]
    {
        (new Vector3(48f, 34f, 44f) * U, new Vector3(0f, 40f, 0f) * U),
        (new Vector3(48f, 34f, -44f) * U, new Vector3(-10f, 24f, 0f) * U),
        (new Vector3(-22f, 34f, 52f) * U, new Vector3(-14f, 40f, 0f) * U),
        (new Vector3(-74f, 34f, -40f) * U, new Vector3(-30f, 48f, 0f) * U),
    };

    // Outline of the slab of the model, from the mount axis.
    private static readonly Vector2[] Pad2SlabOutlineM = 
    {
        new(-62.5f, 22.5f), new(-19.5f, 22.5f), new(-13.5f, 35.8f), new(12.8f, 35.8f), new(16.2f, 22f), new(26.2f, 11.5f),
        new(26.2f, -11.5f), new(16.2f, -22f), new(12.8f, -35.8f), new(-13.5f, -35.8f), new(-19.5f, -22.5f), new(-62.5f, -22.5f),
    };

    /// <summary>Slope from the edge of the slab down to the ground.</summary>
    private void BuildPad2Berm(Material material)
    {
        int n = Pad2SlabOutlineM.Length;
        var foot = new Vector2[n];
        for (int i = 0; i < n; i++)
        {
            Vector2 here = Pad2SlabOutlineM[i];
            Vector2 a = (here - Pad2SlabOutlineM[(i + n - 1) % n]).Normalized(), b = (Pad2SlabOutlineM[(i + 1) % n] - here).Normalized();
            Vector2 na = new(-a.Y, a.X), nb = new(-b.Y, b.X), mean = (na + nb).Normalized();
            foot[i] = here + mean * Pad2BermWidthM / Mathf.Max(0.6f, mean.Dot(nb));
        }
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        const float top = Pad2SlabTopM - 0.06f;
        for (int i = 0; i < n; i++)
        {
            int j = (i + 1) % n;
            Vector3 a = new(Pad2SlabOutlineM[i].X, top, Pad2SlabOutlineM[i].Y), b = new(Pad2SlabOutlineM[j].X, top, Pad2SlabOutlineM[j].Y);
            Vector3 c = new(foot[j].X, -0.4f, foot[j].Y), d = new(foot[i].X, -0.4f, foot[i].Y);
            foreach (var v in new[] { a, b, c, a, c, d }) st.AddVertex(v * U);
        }
        st.GenerateNormals();
        Spawn("Pad2Berm", st.Commit(), material, Vector3.Zero);
    }

    /// <summary>One piece of the model at a place in metres; a child of an arm keeps the frame of the arm.</summary>
    private Node3D? PlaceModel(Node3D model, string piece, Vector3 placeM, Dictionary<string, Material> paint, Node3D? parent = null)
    {
        if (model.GetNodeOrNull<MeshInstance3D>(piece) is not { Mesh: { } mesh }) return null;
        var node = new MeshInstance3D { Name = "Pad2" + piece, Mesh = mesh };
        for (int i = 0; i < mesh.GetSurfaceCount(); i++)
            if (mesh.SurfaceGetMaterial(i) is { } source && paint.TryGetValue(source.ResourceName, out var material))
                node.SetSurfaceOverrideMaterial(i, material);
        if (parent != null)
        {
            node.Position = placeM;
            parent.AddChild(node);
            return node;
        }
        node.Position = placeM * U;
        node.Scale = Vector3.One * U;
        AddChild(node);
        return node;
    }

    private static Dictionary<string, Material> Pad2Materials() => new()
    {
        ["dark_steel"] = Mat(new Color(0.055f, 0.055f, 0.06f), 0.62f, 0.25f),
        ["mid_steel"] = Mat(new Color(0.20f, 0.20f, 0.21f), 0.66f, 0.30f),
        ["light_steel"] = Mat(new Color(0.46f, 0.47f, 0.48f), 0.58f, 0.35f),
        ["panel"] = Mat(new Color(0.27f, 0.28f, 0.29f), 0.80f, 0.10f),
        ["mount_steel"] = Mat(new Color(0.45f, 0.45f, 0.44f), 0.72f, 0.15f),
        ["concrete"] = CreateLaunchSurfaceMaterial(new Color(0.60f, 0.57f, 0.51f), 0.24f, 0.18f, 0.08f, 0.0f),
        ["white_paint"] = Mat(new Color(0.74f, 0.74f, 0.72f), 0.60f, 0.0f),
        ["yellow_paint"] = Mat(new Color(0.78f, 0.52f, 0.06f), 0.70f, 0.0f),
        ["beacon"] = Mat(new Color(0.55f, 0.04f, 0.02f), 0.50f, 0.0f),
    };

    private void UpdatePad2(float delta)
    {
        if (_pad2ShipArm == null) return;

        // The active vehicle is the render origin, so the pad sinks away from it at liftoff.
        float heightM = -Position.Dot(Basis.Y.Normalized()) / U;
        _pad2RestHeightM = Mathf.Min(_pad2RestHeightM, heightM);
        float wanted = heightM - _pad2RestHeightM > 0.3f ? ShipArmClearDeg : _shipArmMatedDeg;
        if (!Mathf.IsEqualApprox(_pad2ShipArmDeg, wanted))
        {
            _pad2ShipArmDeg = Mathf.MoveToward(_pad2ShipArmDeg, wanted, ShipArmDegPerSecond * delta);
            PoseShipArm();
        }
        if (_pad2ArmL != null) PosePad2Arms(ArmDegPerSecond * delta);
    }

    /// <summary>Swings each arm towards the hull of the vehicle that comes down between them, at a limited rate.</summary>
    private void PosePad2Arms(float maxStepDeg)
    {
        double along = 0.5 * Spec.ArmReachM, across = 0.0, clearance = Spec.ArmOpenHalfGapM;
        if (CatchVessel() is { } vessel && SimulationBridge.Instance?.Universe is { } universe)
        {
            var up = vessel.CatchTargetUpWorld;
            var east = vessel.CatchTargetRails.ArmAxisWorld;
            var offset = vessel.Position - vessel.GetCatchTargetPositionAt(universe.CurrentTime);
            double a = offset.Dot(east), b = -offset.Dot(up.Cross(east));
            // Beyond the reach of the open arms they wait: they never chase a vehicle that misses the tower.
            if (Math.Abs(a) <= Spec.ArmCatchZoneHalfLengthM && Math.Abs(b) <= Spec.ArmOpenHalfGapM - StarshipAirframe.HullRadiusM)
            {
                along += a;
                across = b;
                clearance = CatchArmPose.ClearanceFor(offset.Dot(up) + vessel.CatchPinContactHeightAboveDatumM,
                    Spec.ArmOpenHalfGapM, StarshipAirframe.HullRadiusM);
            }
        }
        float left = Mathf.RadToDeg((float)CatchArmPose.RailAngle(true, along, across, clearance));
        float right = Mathf.RadToDeg((float)CatchArmPose.RailAngle(false, along, across, clearance));
        if (float.IsNaN(_pad2ArmAngleL)) (_pad2ArmAngleL, _pad2ArmAngleR) = (left, right);
        float nextL = Mathf.MoveToward(_pad2ArmAngleL, left, maxStepDeg), nextR = Mathf.MoveToward(_pad2ArmAngleR, right, maxStepDeg);
        if (maxStepDeg < 360f && Mathf.Abs(nextL - _pad2ArmAngleL) < 0.005f && Mathf.Abs(nextR - _pad2ArmAngleR) < 0.005f) return;
        (_pad2ArmAngleL, _pad2ArmAngleR) = (nextL, nextR);
        float rest = Mathf.RadToDeg((float)CatchArmPose.ModelRailAngleRad);
        TurnArm(_pad2ArmL, rest - nextL, 0);
        TurnArm(_pad2ArmR, rest - nextR, 2);
    }

    /// <summary>Turns an arm about the tower column and keeps its ram between the carriage and the arm.</summary>
    private void TurnArm(Node3D? arm, float yawDeg, int ram)
    {
        if (arm == null) return;
        arm.RotationDegrees = new Vector3(0f, yawDeg, 0f);
        if (_pad2Actuators[ram] is not { } barrel || _pad2Actuators[ram + 1] is not { } rod) return;
        if (!rod.HasMeta("arm_point")) rod.SetMeta("arm_point", rod.Position - arm.Position);
        rod.Position = arm.Position + rod.GetMeta("arm_point").AsVector3().Rotated(Vector3.Up, Mathf.DegToRad(yawDeg));
        Vector3 run = rod.Position - barrel.Position;
        Vector3 rest = rod.GetMeta("arm_point").AsVector3() + arm.Position - barrel.Position;
        float turn = Mathf.Atan2(-run.Z, run.X) - Mathf.Atan2(-rest.Z, rest.X);
        barrel.Rotation = rod.Rotation = new Vector3(0f, turn, 0f);
    }

    private void PoseShipArm()
    {
        if (_pad2ShipArm == null) return;
        _pad2ShipArm.Scale = new Vector3(_shipArmStretch, 1f, 1f) * U;
        _pad2ShipArm.RotationDegrees = new Vector3(0f, _pad2ShipArmDeg, 0f);
    }

    private void PoseHoist(double carriageM)
    {
        if (_pad2Hoist == null) return;
        // The belt ends 1.5 m over the hinge origin, at the pulley of the carriage.
        float length = ModelHoistTopM - (float)carriageM - 1.5f;
        _pad2Hoist.Scale = new Vector3(1f, length / ModelHoistLengthM, 1f) * U;
    }

    private static Vessel? CatchVessel()
    {
        if (SimulationBridge.Instance?.Universe.Vessels is not { } vessels) return null;
        for (int i = 0; i < vessels.Count; i++)
            if ((vessels[i].IsCaught || vessels[i].IsAttemptingTowerCatch) && vessels[i].HasCatchPins
                && vessels[i].CatchTargetRails.IsDefined)
                return vessels[i];
        return null;
    }
}
