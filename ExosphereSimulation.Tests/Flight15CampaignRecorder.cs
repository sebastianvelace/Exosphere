namespace ExosphereSimulation.Tests;

using System.Globalization;
using System.Text;
using Exosphere.Simulation.Flight;
using Exosphere.Simulation.Math;

/// <summary>
/// Read-only per-flight observer for Flight 15 campaigns. It samples the bench after the
/// commands are set and never writes vehicle state, so a flight with and without the
/// recorder follows the same trajectory. Positions and velocities are those of the centre
/// of mass relative to the cradle and the rotating surface, resolved along the arms
/// (<c>along</c>) and along up × arms (<c>across</c>); the datum is reported separately.
/// </summary>
internal sealed class Flight15CampaignRecorder
{
    private static readonly double[] GlideAltitudes = [60000, 52000, 40000, 30000, 20000, 14500, 10000, 7000, 5400, 4500, 4000, 3000, 2000, 1500];
    private static readonly double[] BurnTimes = [1, 2, 3, 4, 5, 6, 8, 10, 12, 14, 16, 17, 18, 19, 20, 22, 25];
    public const string EventHeader =
        "event,t,alt,along,across,vAlong,vAcross,vDown,datumAlong,datumAcross,windAlong,windAcross,air,aoa,noseHeadingArmDeg,tilt,wTrans,wRoll,throttle,engines,thrustN,clearance,pinGap,railSlack,rollErrDeg,phase,cutoffReason";
    public const string TraceHeader =
        "t,simT,alt,along,across,vAlong,vAcross,vDown,windAlong,windAcross,aoa,tilt,wTrans,wRoll,throttle,engines,thrustN,speedCom,aGravityAlongV,aThrustAlongV,aAeroAlongV,aMeasuredAlongV,clearance,cmdAlong,cmdAcross,aimTiltDeg,aimAlong,aimAcross,thrLatAlong,thrLatAcross,aeroLatAlong,aeroLatAcross,measLatAlong,measLatAcross,ttg,axisAlong,axisAcross,thrDirAlong,thrDirAcross,thrAccel,axisRateAlong,axisRateAcross,authority,cmdPitch,cmdYaw,cmdRoll,planAlong,planAcross,measAlong,measAcross,sideAlong,sideAcross,arriveAlong,arriveAcross,time";

    private readonly StringBuilder _events = new();
    private readonly StringBuilder? _trace;
    private readonly double _traceInterval;
    private int _nextAltitude;
    private int _nextBurnTime;
    private bool _ignitionSeen;
    private int _lastEngines = -1;
    private double _lastTraceT = double.NegativeInfinity;
    private Vector3d _lastComVelocity;
    private double _lastTime = double.NaN;
    private string _lastPhase = "";
    private bool _wasUpright;
    private bool _holdEnded;

    public Flight15CampaignRecorder(bool trace, double traceIntervalS = 0.1)
    {
        _trace = trace ? new StringBuilder() : null;
        _traceInterval = traceIntervalS;
    }

    public string Events => _events.ToString();
    public string? Trace => _trace?.ToString();

    public void Observe(Flight15CatchBench b)
    {
        var ship = b.Ship;
        var earth = b.Universe.Bodies.First();
        double time = b.Universe.CurrentTime;
        double altitude = earth.GetAltitude(ship.Position);
        var burn = b.Burn;
        double t = burn?.ElapsedS(b.Universe) ?? double.NaN;

        if (burn == null)
        {
            while (_nextAltitude < GlideAltitudes.Length && altitude <= GlideAltitudes[_nextAltitude])
            {
                Write(b, FormattableString.Invariant($"alt{GlideAltitudes[_nextAltitude]:F0}"), t);
                _nextAltitude++;
            }
        }
        else
        {
            if (!_ignitionSeen) { _ignitionSeen = true; Write(b, "ignition", t); }
            if (!_holdEnded && double.IsFinite(burn.StartHoldEndS)) { _holdEnded = true; Write(b, "holdEnd", t); }
            int engines = burn.EngineSteps.Count > 0 ? burn.EngineSteps[^1].EngineCount : 3;
            if (_lastEngines >= 0 && engines != _lastEngines) Write(b, $"engines{_lastEngines}to{engines}", t);
            _lastEngines = engines;
            string phase = burn.Phase.ToString();
            if (phase != _lastPhase && _lastPhase.Length > 0) Write(b, "phase" + phase, t);
            _lastPhase = phase;
            var up = ship.CatchTargetUpWorld.Normalized;
            double tilt = System.Math.Acos(System.Math.Clamp(ship.Orientation.Rotate(Vector3d.Up).Normalized.Dot(up), -1, 1))
                * MathUtils.RAD_TO_DEG;
            if (!_wasUpright && tilt < 15) { _wasUpright = true; Write(b, "upright", t); }
            while (_nextBurnTime < BurnTimes.Length && t >= BurnTimes[_nextBurnTime])
            {
                Write(b, FormattableString.Invariant($"t{BurnTimes[_nextBurnTime]:F0}"), t);
                _nextBurnTime++;
            }
        }

        if (_trace != null && (burn != null || altitude < 6000) && time - _lastTraceT >= _traceInterval - 1e-9)
        {
            _lastTraceT = time;
            TraceRow(b, t);
        }
        _lastComVelocity = ship.GetSurfaceVelocity(earth);
        _lastTime = time;
    }

    public void Finish(Flight15CatchBench b) => Write(b, "end", b.Burn?.ElapsedS(b.Universe) ?? double.NaN);

    private (Vector3d Arms, Vector3d Across, Vector3d Up) Frame(Flight15CatchBench b)
    {
        var ship = b.Ship;
        var up = ship.CatchTargetUpWorld.Normalized;
        var arms = ship.CatchTargetRails.ArmAxisWorld;
        arms = (arms - up * arms.Dot(up)).Normalized;
        return (arms, up.Cross(arms).Normalized, up);
    }

    private void Write(Flight15CatchBench b, string name, double t)
    {
        var ship = b.Ship;
        var earth = b.Universe.Bodies.First();
        double time = b.Universe.CurrentTime;
        var (arms, across, up) = Frame(b);
        var cradle = ship.GetCatchTargetPositionAt(time);
        var r = ship.CenterOfMass - cradle;
        var datum = ship.Position - cradle;
        var v = ship.GetSurfaceVelocity(earth);
        var air = ship.GetAirRelativeVelocity(earth);
        var wind = v - air;
        var axis = ship.Orientation.Rotate(Vector3d.Up).Normalized;
        double aoa = air.Magnitude > 1e-3
            ? System.Math.Acos(System.Math.Clamp(axis.Dot(air.Normalized), -1, 1)) * MathUtils.RAD_TO_DEG : double.NaN;
        var noseH = axis - up * axis.Dot(up);
        double heading = noseH.MagnitudeSquared > 1e-9
            ? System.Math.Atan2(noseH.Dot(across), noseH.Dot(arms)) * MathUtils.RAD_TO_DEG : double.NaN;
        double tilt = System.Math.Acos(System.Math.Clamp(axis.Dot(up), -1, 1)) * MathUtils.RAD_TO_DEG;
        var (wTrans, wRoll) = TowerCatchBurn.SplitAngularRate(ship);
        double pressure = ship.GetAmbientPressure(earth);
        double thrust = ship.Parts.GetTotalThrust(pressure).Magnitude;
        var burn = b.Burn;
        int engines = burn?.EngineSteps.Count > 0 ? burn.EngineSteps[^1].EngineCount : 0;
        double clearance = TowerCatchBurn.UprightPinClearanceM(ship, time);
        var geometry = TowerCatchPinGeometry.Measure(ship.CatchContactPoints, datum, ship.Orientation, up,
            ship.CatchTargetRails, 0.5 * ship.MaximumDiameter);
        double roll = TowerCatchBurn.PinRollErrorRad(ship.Orientation, up, ship.CatchTargetRails.ArmAxisWorld) * MathUtils.RAD_TO_DEG;
        _events.AppendLine(string.Join(",",
            name, F(t), F(earth.GetAltitude(ship.Position)), F(r.Dot(arms)), F(r.Dot(across)), F(v.Dot(arms)), F(v.Dot(across)),
            F(-v.Dot(up)), F(datum.Dot(arms)), F(datum.Dot(across)), F(wind.Dot(arms)), F(wind.Dot(across)), F(air.Magnitude),
            F(aoa), F(heading), F(tilt), F(wTrans), F(wRoll), F(ship.Throttle), engines.ToString(CultureInfo.InvariantCulture),
            F(thrust), F(clearance), F(geometry.LastPinGapM), F(geometry.RailSlackM), F(roll), burn?.Phase.ToString() ?? "Glide",
            (burn?.LastCutoffDecision.Reason ?? "").Replace(',', ';')));
    }

    private void TraceRow(Flight15CatchBench b, double key)
    {
        var ship = b.Ship;
        var earth = b.Universe.Bodies.First();
        double time = b.Universe.CurrentTime;
        var (arms, across, up) = Frame(b);
        var r = ship.CenterOfMass - ship.GetCatchTargetPositionAt(time);
        var v = ship.GetSurfaceVelocity(earth);
        var air = ship.GetAirRelativeVelocity(earth);
        var wind = v - air;
        var axis = ship.Orientation.Rotate(Vector3d.Up).Normalized;
        double aoa = air.Magnitude > 1e-3 ? System.Math.Acos(System.Math.Clamp(axis.Dot(air.Normalized), -1, 1)) * MathUtils.RAD_TO_DEG : double.NaN;
        double tilt = System.Math.Acos(System.Math.Clamp(axis.Dot(up), -1, 1)) * MathUtils.RAD_TO_DEG;
        var (wTrans, wRoll) = TowerCatchBurn.SplitAngularRate(ship);
        double pressure = ship.GetAmbientPressure(earth);
        var thrustWorld = ship.Orientation.Rotate(ship.Parts.GetTotalThrust(pressure));
        double mass = ship.TotalMass;
        // Decompose the centre-of-mass acceleration along its surface velocity. The proper
        // acceleration holds thrust, aerodynamics and contact; gravity is the field at the ship.
        var vhat = v.Magnitude > 1e-6 ? v.Normalized : -up;
        var proper = ship.GetProperAcceleration(earth);
        var aThrust = thrustWorld / mass;
        var aAero = proper - aThrust - ship.LastContactForceWorld / mass;
        var g = earth.GetGravityAt(ship.Position);
        double measured = double.IsFinite(_lastTime) && time > _lastTime
            ? (v.Magnitude - _lastComVelocity.Magnitude) / (time - _lastTime) : double.NaN;
        var burn = b.Burn;
        int engines = burn?.EngineSteps.Count > 0 ? burn.EngineSteps[^1].EngineCount : 0;
        _trace!.AppendLine(string.Join(",", F(key), F(time), F(earth.GetAltitude(ship.Position)), F(r.Dot(arms)), F(r.Dot(across)),
            F(v.Dot(arms)), F(v.Dot(across)), F(-v.Dot(up)), F(wind.Dot(arms)), F(wind.Dot(across)), F(aoa), F(tilt),
            F(wTrans), F(wRoll), F(ship.Throttle), engines.ToString(CultureInfo.InvariantCulture), F(thrustWorld.Magnitude),
            F(v.Magnitude), F(g.Dot(vhat)), F(aThrust.Dot(vhat)), F(aAero.Dot(vhat)), F(measured),
            F(TowerCatchBurn.UprightPinClearanceM(ship, time)),
            F(burn?.LastHorizontalAccelerationCommand.Dot(arms) ?? double.NaN), F(burn?.LastHorizontalAccelerationCommand.Dot(across) ?? double.NaN),
            F(burn == null ? double.NaN : System.Math.Acos(System.Math.Clamp(burn.LastAimWorld.Dot(up), -1, 1)) * MathUtils.RAD_TO_DEG),
            F(burn?.LastAimWorld.Dot(arms) ?? double.NaN), F(burn?.LastAimWorld.Dot(across) ?? double.NaN),
            F(aThrust.Dot(arms)), F(aThrust.Dot(across)), F(aAero.Dot(arms)), F(aAero.Dot(across)),
            F(double.IsFinite(_lastTime) && time > _lastTime ? (v - _lastComVelocity).Dot(arms) / (time - _lastTime) : double.NaN),
            F(double.IsFinite(_lastTime) && time > _lastTime ? (v - _lastComVelocity).Dot(across) / (time - _lastTime) : double.NaN),
            F(burn?.LastTimeToGoS ?? double.NaN),
            F(axis.Dot(arms)), F(axis.Dot(across)),
            F(thrustWorld.Magnitude > 1 ? thrustWorld.Normalized.Dot(arms) : double.NaN),
            F(thrustWorld.Magnitude > 1 ? thrustWorld.Normalized.Dot(across) : double.NaN),
            F(aThrust.Magnitude),
            // Rate of the axis's horizontal components: d(axis)/dt = ω × axis.
            F(ship.AngularVelocity.Cross(axis).Dot(arms)),
            F(ship.AngularVelocity.Cross(axis).Dot(across)),
            F(ship.Parts.GetDifferentialTVCAngularAccelerationEnvelope(pressure).X),
            F(ship.PitchYawRoll.X), F(ship.PitchYawRoll.Y), F(ship.PitchYawRoll.Z),
            F(burn?.PlannedLeanAcceleration.Dot(arms) ?? 0), F(burn?.PlannedLeanAcceleration.Dot(across) ?? 0),
            F(burn?.MeasuredLeanAcceleration.Dot(arms) ?? 0), F(burn?.MeasuredLeanAcceleration.Dot(across) ?? 0),
            F(burn?.SideForceEstimate.Dot(arms) ?? 0), F(burn?.SideForceEstimate.Dot(across) ?? 0),
            F(burn?.PlannedArrivalOffsetM.Along ?? 0), F(burn?.PlannedArrivalOffsetM.Across ?? 0), F(time)));
    }

    private static string F(double value) => value.ToString("G7", CultureInfo.InvariantCulture);
}
