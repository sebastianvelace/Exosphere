using Godot;
using System.Collections.Generic;
using Exosphere.Simulation.Parts;

namespace Exosphere.Game;

/// <summary>Flames of the solid motors that part the stages, lit while the simulation burns them.</summary>
public partial class VesselRenderer
{
    private const float MotorFlameLengthM = 13f, MotorFlameRadiusM = 2.2f;
    private readonly List<(Part Part, Node3D Flames)> _motorFlames = new();

    private void AddSeparationMotorFlames(Part part, Node3D partNode)
    {
        if (part.Definition.SeparationMotors is not { } motors) return;
        var root = new Node3D { Name = "SeparationMotorFlames", Visible = false };
        var material = new ShaderMaterial { Shader = GD.Load<Shader>("res://assets/shaders/solid_motor_flame.gdshader") };
        material.SetShaderParameter("flame_length", MotorFlameLengthM / MetresPerUnit);
        var mesh = new CylinderMesh
        {
            TopRadius = 0.12f / MetresPerUnit, BottomRadius = MotorFlameRadiusM / MetresPerUnit,
            Height = MotorFlameLengthM / MetresPerUnit, RadialSegments = 20, CapTop = false, CapBottom = false,
        };
        bool inFairings = part.Definition.HasVehicleRole("sic_tank");
        for (int k = 0; k < motors.Count; k++)
        {
            // The S-IC carries two in each engine fairing, the interstages one at a time around the skin.
            float theta = inFairings
                ? Mathf.Tau * (k / 2 + 0.5f) / 4f + (k % 2 == 0 ? -0.12f : 0.12f)
                : Mathf.Tau * (k + 0.5f) / motors.Count;
            Vector3 outward = Radial(theta);
            float cant = Mathf.DegToRad((float)motors.CantDeg);
            Vector3 exhaust = (Vector3.Down * (float)motors.DirectionY * Mathf.Cos(cant) + outward * Mathf.Sin(cant)).Normalized();
            Vector3 nozzle = outward * (float)motors.RadiusM + Vector3.Up * (float)motors.PositionYM;
            Vector3 side = exhaust.Cross(outward).Normalized();
            root.AddChild(new MeshInstance3D
            {
                Mesh = mesh, MaterialOverride = material,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                Transform = new Transform3D(new Basis(-exhaust.Cross(side), -exhaust, side),
                    (nozzle + exhaust * 0.5f * MotorFlameLengthM) / MetresPerUnit),
            });
        }
        partNode.AddChild(root);
        _motorFlames.Add((part, root));
    }

    private void UpdateSeparationMotorFlames()
    {
        foreach (var (part, flames) in _motorFlames) flames.Visible = part.SeparationMotorsBurning;
    }
}
