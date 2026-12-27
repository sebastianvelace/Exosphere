namespace Exosphere.Game;

using Godot;
using Exosphere.Simulation;
using Exosphere.Simulation.Acoustics;
using Exosphere.Simulation.Math;
using Exosphere.Simulation.Physics;

/// <summary>What the listener hears: the sound pressure of every voice, read from the flight at 20 Hz.</summary>
public partial class AudioManager
{
    private const double MetresPerRenderUnit = 2.8;

    /// <summary>Dynamic pressure (Pa) of a hard Max-Q, where buffet saturates.</summary>
    private const float MaxQRefPa = 35_000f;

    /// <summary>Mach at which airflow brightness saturates into a hard shear hiss.</summary>
    private const float MachRef = 5f;

    // Heat-flux gates (W/m²), the ones of ReentryPlasmaController: roar and fireball ignite together.
    private const double FluxThreshold = VehicleVisualPhysics.VisibleReentryFluxWm2;
    private const double FluxPeak      = VehicleVisualPhysics.SaturatedReentryFluxWm2;

    // The voices fill continuously; the physical inputs behind them are refreshed at 20 Hz.
    private const double PhysicsSamplePeriodSeconds = 1.0 / 20.0;
    private double _physicsSampleTimer;
    private Vessel? _sampledVessel;
    private Universe? _sampledUniverse;
    private Soundscape _sampled;
    private float _sampledBrightness, _sampledBuffetDepth;
    private bool _sampledGusts;

    /// <summary>False when there is nothing between an event and the listener to carry its sound.</summary>
    private bool _soundCarries = true;
    /// <summary>Seconds a sound made by the vehicle now takes to the listener.</summary>
    private double _soundDelay;

    // What the engines did, for a listener whom the sound reaches late. It records in every view.
    private readonly RetardedSource _flown = new();
    private CelestialBody? _flownBody;

    private static ListenerPlace PlaceOf(CameraView? view) => view switch
    {
        CameraView.Ground => ListenerPlace.Ground,
        CameraView.Onboard => ListenerPlace.Hull,
        CameraView.Cockpit => ListenerPlace.Cabin,
        _ => ListenerPlace.Outside,
    };

    private void SampleAudioLevels(Vessel? vessel, Universe? universe)
    {
        _sampled = default;
        _sampledBrightness = _sampledBuffetDepth = 0f;
        _soundCarries = true;
        _soundDelay = 0.0;
        if (vessel == null || universe == null) return;

        // Whatever body we are actually flying at: a Mars entry has to sound like a Mars entry.
        var body = universe.GetDominantBody(vessel.Position);
        double alt      = body.GetAltitude(vessel.Position);
        double rho      = AirDensityAt(body, vessel.Position, alt);
        var    surfVel  = vessel.GetAirRelativeVelocity(body);
        double q        = vessel.GetDynamicPressure(body);
        double soundSpeed = SoundSpeedAt(body, vessel.Position, alt);
        double mach = soundSpeed > 0.0 ? surfVel.Magnitude / soundSpeed : 0.0;

        // The cabin rides at the top of the stack; every other microphone stands at the camera, and the
        // active vessel is drawn at the origin.
        var place = PlaceOf(CameraController.Instance?.View);
        var axis = vessel.Orientation.Rotate(Vector3d.Up);
        var ear = vessel.Position;
        if (place == ListenerPlace.Cabin)
            ear += axis * vessel.VehicleLength;
        else if (GetViewport()?.GetCamera3D() is { } camera)
            ear += new Vector3d(camera.GlobalPosition.X, camera.GlobalPosition.Y, camera.GlobalPosition.Z)
                * MetresPerRenderUnit;
        double earAltitude = body.GetAltitude(ear);
        double earDensity = AirDensityAt(body, ear, earAltitude);

        // Air and ground turn with the body, so sound is followed in its rotating frame.
        body.GetRotatingBasis(out var x, out var y, out var z);
        Vector3d Fixed(Vector3d v) => new(v.Dot(x), v.Dot(y), v.Dot(z));
        var earFixed = Fixed(ear - body.Position);
        double earSoundSpeed = SoundSpeedAt(body, ear, earAltitude);

        // Recorded with the engines off too: a cutoff is heard as late as an ignition.
        var exhaust = EngineExhaust.Sample(vessel.Parts, body.GetAtmosphericPressure(vessel.Position));
        var plume = PlumeState.At(universe.CurrentTime, Fixed(vessel.Position - body.Position), Fixed(surfVel),
            Fixed(-axis), alt, rho, exhaust);
        double secondsPerMetre = RetardedSource.SecondsPerMetre(body, vessel.Position, alt);
        if (!ReferenceEquals(body, _flownBody)) _flown.Clear();
        _flownBody = body;
        _flown.Record(plume, soundSpeed, secondsPerMetre);

        var roar = default(Roar);
        if (place == ListenerPlace.Ground)
        {
            _soundDelay = (plume.Position - earFixed).Magnitude * secondsPerMetre;
            if (_flown.TryHear(universe.CurrentTime, earFixed, out var heard, out double doppler))
            {
                roar = heard.HeardAt(earFixed, earDensity, earSoundSpeed, microphoneOnGround: true);
                roar = roar with { PeakHz = roar.PeakHz * doppler };
            }
        }
        else if (exhaust.ThrustN > 0.0 && soundSpeed > 0.0)
        {
            // The chase camera has no microphone to copy: it hears the vehicle at its distance, without delay.
            roar = plume.HeardAt(earFixed, earDensity, earSoundSpeed);
            if (place != ListenerPlace.Outside)
                roar = Soundscape.Aboard(roar, place,
                    plume.Velocity.Dot((earFixed - plume.Position).Normalized) / soundSpeed);
        }
        if (roar.PeakHz > 0.0) _roarSynth.Tune(roar.PeakHz, roar.CornerHz, roar.ShockShare);

        // Plasma roar rides the flux gate the visuals use, including its descending gate: flux alone
        // crosses 25 kW/m² during ascent above ~40 km, where no fireball is drawn.
        double flux = vessel.ComputeStagnationHeatFlux(rho, surfVel);
        double radialSpeed = surfVel.Dot((vessel.Position - body.Position).Normalized);
        float plasma = VehicleVisualPhysics.IsVisibleReentryHeating(radialSpeed, flux)
            ? Mathf.Clamp((float)((flux - FluxThreshold) / (FluxPeak - FluxThreshold)), 0f, 1f)
            : 0f;

        _sampled = Soundscape.Hear(place, roar, exhaust.SoundPowerW, rho > 0.0 ? q : 0.0, mach, plasma,
            earDensity, earAltitude, (ear - vessel.Position).Magnitude / System.Math.Max(1.0, vessel.VehicleLength));
        _soundCarries = place is ListenerPlace.Hull or ListenerPlace.Cabin || earDensity > 0.0;
        _sampledGusts = place != ListenerPlace.Cabin;
        _sampledBrightness = Mathf.Clamp((float)mach / MachRef, 0f, 1f);

        // Buffet has three sources, all scaled by q because nothing shakes an airframe in vacuum: the
        // transonic band (roughest), the aerodynamic load itself and entry turbulence.
        float qNorm = Mathf.Clamp((float)q / MaxQRefPa, 0f, 1f);
        float transonic = Mathf.Exp(-Mathf.Pow(((float)mach - 1f) / 0.35f, 2f));
        _sampledBuffetDepth = Mathf.Clamp(
            (transonic * 0.55f + qNorm * 0.35f + plasma * 0.35f) * qNorm, 0f, 0.75f);
    }

    /// <summary>The residual thermosphere above the atmosphere still drags, but is too thin to carry sound.</summary>
    private static double AirDensityAt(CelestialBody body, Vector3d position, double altitude) =>
        body.Atmosphere is { } atmosphere && altitude < atmosphere.MaxAltitude
            ? body.AtmosphericDensityAt(position, altitude) : 0.0;

    private static double SoundSpeedAt(CelestialBody body, Vector3d position, double altitude) =>
        body.Atmosphere is { } atmosphere && altitude < atmosphere.MaxAltitude
            ? System.Math.Sqrt(atmosphere.SoundSpeedConstant * body.AtmosphericTemperatureAt(position, altitude))
            : 0.0;
}
