namespace Exosphere.Game;

using Godot;
using Exosphere.Simulation;
using Exosphere.Simulation.Visual;

/// <summary>Moonlight, airglow and city light for the materials of the Earth (<see cref="NightIllumination"/>).</summary>
public static class NightLight
{
    private static Vector3 _moonDirection = Vector3.Up;
    private static float _moonShare;

    /// <summary>Changes when a material has to be bound again.</summary>
    public static int Version { get; private set; }

    /// <summary>Follows the Moon of the simulation: its direction and its phase seen from the Earth.</summary>
    public static void Update(Universe universe, CelestialBody sun)
    {
        if (universe.GetBody("earth") is not { } earth || universe.GetBody("moon") is not { } moon) return;
        var toMoon = (moon.Position - earth.Position).Normalized;
        var moonToSun = (sun.Position - moon.Position).Normalized;
        double phaseAngle = Mathf.RadToDeg(System.Math.Acos(System.Math.Clamp(-toMoon.Dot(moonToSun), -1.0, 1.0)));
        var direction = new Vector3((float)toMoon.X, (float)toMoon.Y, (float)toMoon.Z);
        float share = (float)NightIllumination.MoonShare(phaseAngle);
        if (_moonDirection.DistanceSquaredTo(direction) < 1e-6f && Mathf.Abs(share - _moonShare) < 1e-5f) return;
        _moonDirection = direction;
        _moonShare = share;
        Version++;
    }

    public static void Bind(ShaderMaterial material, string cityUniform)
    {
        material.SetShaderParameter("moon_dir", _moonDirection);
        material.SetShaderParameter("moon_share", _moonShare);
        material.SetShaderParameter("night_sky_share", (float)NightIllumination.MoonlessSkyShare);
        material.SetShaderParameter(cityUniform, (float)NightIllumination.CityCentreShare);
    }
}
