namespace Exosphere.Game;

using Godot;
using Exosphere.Simulation;
using Exosphere.Simulation.Acoustics;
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
    private const double PlasmaRoarDb  = 110.0;

    /// <summary>Density (kg/m³) under which the air no longer hides the structure-borne rumble.</summary>
    private const float AirborneDensityRef = 0.05f;

    /// <summary>Sound power level minus the level conducted to the hull and cabin, dB.</summary>
    private const double StructurePathLossDb = 106.0;

    /// <summary>Wind, sea and pad machinery on a quiet pad.</summary>
    private const double AmbienceDb = 60.0;

    /// <summary>Mean-square pressures (Pa²) at the listener, and the timbre that goes with them.</summary>
    private struct HeardSound
    {
        public double Engine, Structure, Airflow, Plasma, Ambience;
        public float Brightness, BuffetDepth;

        public readonly float Gain(double voice) => (float)LaunchAcoustics.PlaybackGain(
            voice, Engine + Structure + Airflow + Plasma + Ambience);
    }

    // The voices fill continuously; the physical inputs behind them are refreshed at 20 Hz.
    private const double PhysicsSamplePeriodSeconds = 1.0 / 20.0;
    private double _physicsSampleTimer;
    private Vessel? _sampledVessel;
    private Universe? _sampledUniverse;
    private HeardSound _sampled;

    /// <summary>The listener stands at the camera; the active vessel is drawn at the origin.</summary>
    private double ListenerDistanceM() =>
        (GetViewport()?.GetCamera3D()?.GlobalPosition.Length() ?? 0f) * MetresPerRenderUnit;

    private void SampleAudioLevels(Vessel? vessel, Universe? universe)
    {
        _sampled = default;
        if (vessel == null || universe == null) return;

        // Whatever body we are actually flying at: a Mars entry has to sound like a Mars entry.
        var body = universe.GetDominantBody(vessel.Position);
        double alt      = body.GetAltitude(vessel.Position);
        double rho      = body.GetAtmosphericDensity(vessel.Position);
        var    surfVel  = vessel.GetAirRelativeVelocity(body);
        double q        = vessel.GetDynamicPressure(body);
        double soundSpeed = body.Atmosphere is { } atmosphere
            ? System.Math.Sqrt(atmosphere.SoundSpeedConstant * body.AtmosphericTemperatureAt(vessel.Position, alt))
            : 0.0;
        double mach = soundSpeed > 0.0 ? surfVel.Magnitude / soundSpeed : 0.0;

        var exhaust = EngineExhaust.Sample(vessel.Parts, body.GetAtmosphericPressure(vessel.Position));
        if (exhaust.ThrustN > 0.0)
        {
            double distance = ListenerDistanceM();
            _sampled.Engine = LaunchAcoustics.ReceivedMeanSquarePa2(
                    exhaust.SoundPowerW, distance, 1.0, rho, rho, soundSpeed)
                * LaunchAcoustics.AbsorptionShare(
                    LaunchAcoustics.PeakFrequencyHz(exhaust.ExhaustSpeedMps, exhaust.EffectiveDiameterM),
                    LaunchAcoustics.AbsorptionCornerHz(distance));
            _sampled.Structure = LaunchAcoustics.MeanSquarePa2(
                    10.0 * System.Math.Log10(exhaust.SoundPowerW / 1e-12) - StructurePathLossDb)
                * System.Math.Clamp(1.0 - rho / AirborneDensityRef, 0.0, 1.0);
        }

        _sampled.Airflow = LaunchAcoustics.AirflowMeanSquarePa2(q, mach);
        _sampled.Brightness = Mathf.Clamp((float)mach / MachRef, 0f, 1f);

        // Plasma roar rides the flux gate the visuals use, including its descending gate: flux alone
        // crosses 25 kW/m² during ascent above ~40 km, where no fireball is drawn.
        double flux = vessel.ComputeStagnationHeatFlux(rho, surfVel);
        double radialSpeed = surfVel.Dot((vessel.Position - body.Position).Normalized);
        float plasma = VehicleVisualPhysics.IsVisibleReentryHeating(radialSpeed, flux)
            ? Mathf.Clamp((float)((flux - FluxThreshold) / (FluxPeak - FluxThreshold)), 0f, 1f)
            : 0f;
        _sampled.Plasma = plasma * LaunchAcoustics.MeanSquarePa2(PlasmaRoarDb);

        // Buffet has three sources, all scaled by q because nothing shakes an airframe in vacuum: the
        // transonic band (roughest), the aerodynamic load itself and entry turbulence.
        float qNorm = Mathf.Clamp((float)q / MaxQRefPa, 0f, 1f);
        float transonic = Mathf.Exp(-Mathf.Pow(((float)mach - 1f) / 0.35f, 2f));
        _sampled.BuffetDepth = Mathf.Clamp(
            (transonic * 0.55f + qNorm * 0.35f + plasma * 0.35f) * qNorm, 0f, 0.75f);

        // Full at the ground, silent above ~80 km.
        _sampled.Ambience = LaunchAcoustics.MeanSquarePa2(AmbienceDb)
            * System.Math.Clamp(1.0 - alt / 80_000.0, 0.0, 1.0);
    }
}
