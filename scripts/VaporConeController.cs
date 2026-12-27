namespace Exosphere.Game;

using Godot;
using Exosphere.Simulation;
using Exosphere.Simulation.Flight;
using Exosphere.Simulation.Visual;

/// <summary>
/// Draws the cone of condensed vapour a vehicle wears while it climbs through the speed of sound
/// in humid air (<see cref="VaporCone"/>). It is sized to the vehicle and turns with it.
/// </summary>
[GlobalClass]
public partial class VaporConeController : Node3D
{
    private const double VisualSamplePeriodSeconds = 1.0 / 20.0;
    private const float MetresPerRenderUnit = 2.8f;
    // Shape in hull diameters, estimated from footage.
    private const float FrontRadius = 0.53f, RearRadius = 1.45f, Length = 1.40f;

    private MeshInstance3D? _cone;
    private ShaderMaterial? _material;
    private Node3D? _vesselFrame;
    private double _visualSampleTimer;
    private (Vessel? Vessel, double LengthM) _shape;

    public override void _Ready()
    {
        _material = new ShaderMaterial { Shader = GD.Load<Shader>("res://assets/shaders/vapor_cone.gdshader") };
        _cone = new MeshInstance3D
        {
            Name = "VaporConeShell",
            Mesh = new CylinderMesh
            {
                TopRadius = FrontRadius, BottomRadius = RearRadius, Height = 1f,
                RadialSegments = 48, Rings = 1, CapTop = false, CapBottom = false,
            },
            MaterialOverride = _material,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Visible = false,
        };
        AddChild(_cone);
    }

    public override void _Process(double delta)
    {
        if (_cone == null || _material == null) return;
        if (_cone.Visible) SyncToVesselFrame();
        _visualSampleTimer -= System.Math.Max(0.0, delta);
        if (_visualSampleTimer > 0.0) return;
        _visualSampleTimer = VisualSamplePeriodSeconds;

        double strength = 0.0;
        if (SimulationBridge.Instance is { ActiveVessel: { IsDestroyed: false, ReferenceBodyId: "earth" } vessel } bridge
            && bridge.Universe.GetBody("earth") is { } earth)
        {
            // Air data, not the speed about the centre of the Earth: a vehicle on the pad is at rest.
            var air = EntryFlightDiagnostics.Evaluate(vessel, earth);
            strength = VaporCone.Strength(air.Mach, air.AltitudeM,
                System.Math.Cos(air.AngleOfAttackDegrees * System.Math.PI / 180.0));
            if (strength > 0.01)
            {
                // The hull only changes shape when it stages.
                if (_shape != (vessel, vessel.VehicleLength))
                {
                    _shape = (vessel, vessel.VehicleLength);
                    var (frontM, diameterM) = VaporCone.Front(vessel.Parts);
                    float diameter = (float)diameterM / MetresPerRenderUnit;
                    _cone.Scale = new Vector3(diameter, diameter * Length, diameter);
                    _cone.Position = Vector3.Up * ((float)frontM / MetresPerRenderUnit - diameter * Length * 0.5f);
                }
                _material.SetShaderParameter("opacity", (float)strength);
                // The sun the picture is lit with, as shown on the flight display.
                _material.SetShaderParameter("daylight", double.IsFinite(SunController.SolarElevationDegrees)
                    ? Mathf.SmoothStep(-3f, 10f, (float)SunController.SolarElevationDegrees) : 0f);
            }
        }
        bool visible = strength > 0.01;
        if (_cone.Visible == visible) return;
        _cone.Visible = visible;
        if (visible) SyncToVesselFrame();
    }

    private void SyncToVesselFrame()
    {
        if (_vesselFrame == null || !IsInstanceValid(_vesselFrame))
            _vesselFrame = GetTree().Root.FindChild("ActiveVesselRenderer", true, false) as Node3D;
        if (_vesselFrame == null) return;
        Position = _vesselFrame.Position;
        Quaternion = _vesselFrame.Quaternion;
    }
}
