namespace Exosphere.Game;

using Godot;
using Exosphere.Simulation;
using Exosphere.Simulation.Flight;
using Exosphere.Simulation.Math;
using Exosphere.Simulation.Parts;

/// <summary>
/// Launch-to-orbit autopilot (toggle with <b>G</b>). Flies the active vessel from the
/// pad to a circular orbit just above the dominant body's atmosphere: a gravity-turn
/// ascent that lofts the apoapsis to target, a coast to apoapsis, then a closed-loop
/// PEG-lite insertion burn that holds altitude (pointing the thrust at the angle whose
/// vertical component cancels gravity minus the centrifugal term) while building orbital
/// velocity — the correct profile for a TWR~1 upper stage that cannot circularize
/// impulsively. Auto-stages spent boosters. Publishes <see cref="BannerStatus"/> for the
/// single HUD phase banner instead of drawing its own.
///
/// A lighter <b>assist mode</b> (toggle with <b>H</b>) provides ONLY the gravity-turn
/// pitch guidance — steering the nose along the same program via PitchYawRoll — while
/// the player keeps the throttle ([Z]/[X]). Manual attitude input (W/S/A/D/Q/E) always
/// wins: the assist yields any frame the player commands attitude. The two modes are
/// mutually exclusive.
/// </summary>
public partial class AscentController : Control, IResumedGuidance
{
    public static AscentController? Instance { get; private set; }

    private enum Phase { Idle, Ignition, Ascent, Coast, Insert, Done }
    private Phase _phase = Phase.Idle;
    private bool  _active;

    /// <summary>Read-only diagnostic state consumed by the playtest harness.</summary>
    public string GuidancePhase => _phase.ToString();
    public bool IsEngaged => _active;
    public bool IsAssistEngaged => _assist;

    // ── Assist mode ([H]) ───────────────────────────────────────────────────────
    // Pilot-in-the-loop helper: applies ONLY the gravity-turn PITCH GUIDANCE (commanded
    // through PitchYawRoll, NOT by overriding Orientation), leaving THROTTLE to the player
    // (hold-[Z]/[X]). If the player commands attitude (W/S/A/D/Q/E) the assist yields that
    // frame, so manual input always wins. Independent of the full [G] autopilot; engaging
    // one disengages the other.
    // Ayuda con el piloto en el bucle: aplica SOLO la GUÍA de pitch del giro gravitacional
    // (vía PitchYawRoll, sin pisar Orientation) y deja el ACELERADOR al jugador ([Z]/[X]).
    // Si el jugador comanda actitud, el assist cede ese frame: el input manual siempre gana.
    private bool _assist;
    // P-gain on attitude error and damping on body rate — tuned for a smooth, non-twitchy
    // curve the weathervaning aero torque can settle without oscillation.
    private const double AssistGain = 2.2;
    private const double AssistDamp = 0.9;

    // ── Staging (hot-stage at MECO, not at depletion) ──────────────────────────────
    // Criteria live in AscentStagingPolicy — sole [G] MECO authority; MissionManager must
    // not cut throttle or trigger MECO on fuel depletion.
    private bool _mecoStaged;

    private double _ignitionT;
    private double _twr, _q;   // live readout (thrust-to-weight, dynamic pressure)

    // Targets (computed from the body's atmosphere on engage).
    private double _apoTarget, _holdAlt, _peTarget;
    private string _bodyName = "";

    // Live readout.
    private double _apo, _per, _ecc, _alt;

    public override void _ExitTree()
    {
        if (ReferenceEquals(Instance, this)) Instance = null;
    }

    public override void _Ready()
    {
        Instance = this;
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        Visible = false;
        // Run AFTER the HUD's manual-input pass so the assist's PitchYawRoll guidance
        // overrides the zero the HUD writes when no attitude key is held. (Higher
        // ProcessPriority = later in the frame.)
        // Correr DESPUÉS del pase de input manual del HUD para que la guía del assist
        // sobreescriba el cero que el HUD escribe cuando no se pulsa ninguna tecla.
        ProcessPriority = 100;
    }

    public override void _UnhandledInput(InputEvent ev)
    {
        if (ev is InputEventKey { Pressed: true, Echo: false } key)
        {
            if (key.Keycode == Key.G)
            {
                if (_active) Disengage(preserveFlightThrottle: true);
                else         Engage();
                GetViewport().SetInputAsHandled();
            }
            else if (key.Keycode == Key.H)
            {
                if (_assist) DisengageAssist();
                else         EngageAssist();
                GetViewport().SetInputAsHandled();
            }
        }
    }

    public void Engage()
    {
        var bridge = SimulationBridge.Instance;
        var vessel = bridge?.ActiveVessel;
        var universe = bridge?.Universe;
        if (vessel == null || universe == null) return;

        var body = universe.GetDominantBody(vessel.Position);
        SetTargets(body);
        PrepareCommercial(bridge!, vessel, body);
        PrepareSaturn(vessel, body, universe.CurrentTime);
        PrepareLauncher(bridge!, vessel, body, universe.CurrentTime);

        vessel.SASEnabled = false;
        _active = true;
        _mecoStaged = false;
        // Start with a real ignition sequence when still clamped: spool the engines up and only
        // release the hold-downs at commit-to-launch. Preserve throttle if [L] countdown already
        // ramped it — do not zero and re-spool from scratch. If already flying, skip to ascent.
        if (vessel.IsGroundHeld)
        {
            _phase = Phase.Ignition;
            _ignitionT = System.Math.Clamp(vessel.Throttle, 0.0, 1.0) * AscentProgram.IgnitionSeconds;
            MissionManager.Instance?.EnterPhase(MissionPhase.IGNITION);
        }
        else
        {
            _phase = Phase.Ascent;
            MissionManager.Instance?.EnterPhase(MissionPhase.LIFTOFF);
        }
        Visible = true;
        GD.Print($"[ASCENT-AP] engaged → target {_holdAlt/1000:F0} km circular over {_bodyName}");
    }

    private void SetTargets(CelestialBody body)
    {
        double atmoTop = body.Atmosphere?.MaxAltitude ?? 0.0;
        // Park just above the aerodynamically significant atmosphere, with a sane
        // floor. Note: a residual thermosphere now gives this parking orbit a slow
        // (RK4-only) decay rather than being eternal — acceptable for a low LEO hold.
        _holdAlt   = System.Math.Max(atmoTop + 10_000.0, 80_000.0);
        _apoTarget = _holdAlt + 2_000.0;
        _peTarget  = _holdAlt - 7_000.0;
        _bodyName  = body.Name;
    }

    /// <summary>
    /// Drop full ascent guidance. When <paramref name="preserveFlightThrottle"/> is set,
    /// keep commanded throttle if the player is holding [Z] or the stack is already flying
    /// under power — only cut to idle on the pad with no stick input.
    /// </summary>
    public void OnGuidanceResumed()
    {
        Visible = _active || _assist;
        if (_active) GD.Print($"[ASCENT-AP] resumed in {_phase} → target {_holdAlt/1000:F0} km circular over {_bodyName}");
    }

    private void Disengage(bool preserveFlightThrottle = true)
    {
        _active = false;
        _phase  = Phase.Idle;
        Visible = _assist;   // keep banner if the assist is still on
        var bridge = SimulationBridge.Instance;
        if (bridge?.ActiveVessel is { } v)
        {
            bool holdingZ = Input.IsPhysicalKeyPressed(Key.Z);
            bool flyingUnderPower = !v.IsGroundHeld && v.Throttle > 0.0;
            bool keep = preserveFlightThrottle && (holdingZ || flyingUnderPower || v.Throttle >= 0.5);
            if (!keep)
                v.Throttle = 0.0;
        }
        if (bridge?.Universe is { } u && u.TimeScale > 1.0) u.TimeScale = 1.0;
    }

    // ── Assist ([H]): gravity-turn PITCH GUIDANCE only; player keeps the throttle ──
    public void EngageAssist()
    {
        var bridge = SimulationBridge.Instance;
        var vessel = bridge?.ActiveVessel;
        if (vessel == null || bridge?.Universe == null) return;

        // Mutually exclusive with the full autopilot: turning on the assist drops [G].
        if (_active) Disengage();
        var body = bridge.Universe.GetDominantBody(vessel.Position);
        SetTargets(body);
        PrepareCommercial(bridge, vessel, body);
        PrepareSaturn(vessel, body, bridge.Universe.CurrentTime);
        PrepareLauncher(bridge, vessel, body, bridge.Universe.CurrentTime);
        _assist = true;
        vessel.SASEnabled = false;   // SAS would fight the guidance torque
        Visible = true;
        GD.Print("[ASCENT-AP] gravity-turn ASSIST engaged — pitch guidance on, throttle is yours");
    }

    public void DisengageAssist()
    {
        _assist = false;
        if (!_active) Visible = false;
        var bridge = SimulationBridge.Instance;
        // Stop steering, but DO NOT touch throttle — the player owns it in assist mode.
        if (bridge?.ActiveVessel is { } v) v.PitchYawRoll = Vector3d.Zero;
        GD.Print("[ASCENT-AP] gravity-turn ASSIST disengaged");
    }

    /// <summary>
    /// Cancels every ascent writer before a discontinuous map jump.  The map jump changes
    /// body, position and velocity immediately; leaving this controller engaged would make
    /// its old phase write a gravity-turn command into the new body's orbit on the next
    /// frame, which presents as an uncontrolled post-jump tumble.
    /// </summary>
    public void CancelGuidanceForTeleport()
    {
        _active = false;
        _assist = false;
        _phase = Phase.Idle;
        _mecoStaged = false;
        _ignitionT = 0.0;
        Visible = false;

        var bridge = SimulationBridge.Instance;
        if (bridge?.ActiveVessel is { } vessel)
        {
            vessel.Throttle = 0.0;
            vessel.PitchYawRoll = Vector3d.Zero;
            vessel.SASEnabled = true;
        }
        if (bridge?.Universe is { } universe && universe.TimeScale > 1.0)
            universe.TimeScale = 1.0;
    }

    /// <summary>Presentation only; guidance runs on the simulation's fixed control clock.</summary>
    public override void _Process(double delta)
    {
        if (_active || _assist) QueueRedraw();
    }

    /// <summary>True while [G] or [H] needs the fixed 20 ms control clock.</summary>
    public bool RequiresFixedPhysicsCadence => _active || _assist;

    /// <summary>
    /// Advances ascent guidance at a simulation control boundary, before the forces of that
    /// interval are integrated. Commands therefore no longer depend on render frame rate.
    /// </summary>
    public void AdvancePhysicsStep(double controlIntervalSeconds)
    {
        if (!double.IsFinite(controlIntervalSeconds) || controlIntervalSeconds <= 0.0) return;
        StepGuidance(controlIntervalSeconds);
    }

    private void StepGuidance(double delta)
    {
        // Assist mode runs on its own (it does not require the full autopilot to be active).
        if (_assist && !_active) { ProcessAssist(); return; }
        if (!_active) return;
        if (MissionManager.Instance?.InDescent == true)
        {
            // EDL is the sole attitude/throttle owner from entry onward.
            _active = false;
            _assist = false;
            _phase = Phase.Idle;
            Visible = false;
            return;
        }

        // Same yield as [H]: WASDQE takes the stick. Soft-disengage so throttle is not
        // slammed to zero mid-climb when the player overrides.
        if (PlayerAttitudeInputHeld())
        {
            Disengage(preserveFlightThrottle: true);
            return;
        }

        var bridge = SimulationBridge.Instance;
        var vessel = bridge?.ActiveVessel;
        var universe = bridge?.Universe;
        if (vessel == null || universe == null) { Disengage(preserveFlightThrottle: false); return; }

        var body = universe.GetDominantBody(vessel.Position);

        Vector3d rel  = vessel.Position - body.Position;
        Vector3d vel  = vessel.Velocity - body.Velocity;
        Vector3d up   = rel.Normalized;

        // East is defined by the body's spin axis (east = ω̂ × r̂), not by an inertial
        // axis: turning downrange has to chase the same direction the ground is already
        // carrying us, otherwise the gravity turn throws away the launch site's boost.
        Vector3d east = body.GetEastDirection(vessel.Position);
        if (east.Magnitude < 1e-6) east = new Vector3d(0, 0, 1);   // polar pad: any azimuth
        double vUp = vel.Dot(up);
        _alt = body.GetAltitude(vessel.Position);

        // ── Ignition: spool the engines while clamped, lift off only at TWR > 1 ──────
        if (_phase == Phase.Ignition && _saturn != null)
        {
            StepSaturn(bridge!, vessel, body, universe, east);
            return;
        }
        if (_phase == Phase.Ignition && _launcher != null)
        {
            StepLauncher(bridge!, vessel, body, universe);
            return;
        }
        if (_phase == Phase.Ignition)
        {
            _ignitionT += delta;
            bool release = AscentProgram.StepIgnition(vessel, body, _ignitionT, out _twr);
            if (universe.TimeScale > 1.0) universe.TimeScale = 1.0;
            _q = vessel.GetDynamicPressure(body);

            if (vessel.IsGroundHeld)
            {
                if (release)
                {
                    vessel.ReleaseGroundHold();
                    MissionManager.Instance?.NotifyHoldDownReleased();
                    GD.Print($"[ASCENT-AP] liftoff — TWR {_twr:F2}");
                }
            }
            else if (_alt > 40.0)
            {
                _phase = Phase.Ascent;     // cleared the pad
            }
            QueueRedraw();
            return;
        }

        var oe = OrbitalElements.FromStateVector(rel, vel, body.GM, body.Id, universe.CurrentTime);
        _apo = oe.Apoapsis  - body.Radius;
        _per = oe.Periapsis - body.Radius;
        _ecc = oe.Eccentricity;

        if (_commercial != null && !vessel.StructuralControlLost)
        {
            StepCommercial(bridge!, vessel, body, universe);
            return;
        }
        if (_saturn != null && !vessel.StructuralControlLost)
        {
            StepSaturn(bridge!, vessel, body, universe, east);
            return;
        }
        if (_launcher != null && !vessel.StructuralControlLost)
        {
            StepLauncher(bridge!, vessel, body, universe);
            return;
        }

        Vector3d prograde = vel.Magnitude > 1e-3 ? vel.Normalized : east;
        Vector3d tang = prograde - up * prograde.Dot(up);
        tang = tang.Magnitude > 1e-3 ? tang.Normalized : east;

        // Once apoapsis reaches target, leave the powered gravity turn and enter a short
        // ballistic coast.  Coast is a real state: once insertion starts it is latched and
        // must never flip back to Coast merely because radial thrust raises vUp again.
        if (_phase == Phase.Ascent && _apo >= _apoTarget) _phase = Phase.Coast;

        Vector3d dir;
        double throttle;
        double warp = universe.TimeScale;

        if (_per > _peTarget && _phase != Phase.Ascent)
        {
            // Stable orbit reached (periapsis clears the atmosphere) — cut and hand back.
            _phase = Phase.Done;
            vessel.Throttle = 0.0;
            vessel.PitchYawRoll = Vector3d.Zero;
            if (universe.TimeScale > 1.0) universe.TimeScale = 1.0;
            MissionManager.Instance?.EnterPhase(MissionPhase.ORBIT);
            GD.Print($"[ASCENT-AP] orbit reached {_apo/1000:F0}×{_per/1000:F0} km (e={_ecc:F3}) — disengaging");
            _active = false;
            QueueRedraw();
            return;
        }

        if (_phase == Phase.Ascent)
        {
            // Realistic gravity turn: vertical off the pad, then pitch over by an
            // altitude-scheduled elevation angle (aggressive — builds horizontal velocity
            // early instead of lofting). dir = horizon·cos(elev) + up·sin(elev).
            // The loft floor keeps the low-TWR upper stage climbing until the apoapsis is there.
            double elevDeg = AscentProgram.LoftedElevationDeg(_alt, _apo, _apoTarget);
            double elev = elevDeg * System.Math.PI / 180.0;
            dir = (east * System.Math.Cos(elev) + up * System.Math.Sin(elev)).Normalized;
            // Ease the throttle down through peak dynamic pressure to limit aero loads, then
            // back to full once past Max-Q — the real "throttling down … throttle up" profile.
            _q = vessel.GetDynamicPressure(body);
            throttle = AscentProgram.DynamicPressureThrottle(_q);
            // Real time during powered ascent so the climb to orbit takes its full, realistic
            // duration (~8-9 min) and is actually experienced — no fast-forward through it.
            warp = 1.0;
        }
        else if (_phase == Phase.Coast
            && !AscentInsertionPolicy.ShouldBeginInsertion(
                oe,
                universe.CurrentTime,
                body.GM,
                vUp))
        {
            // Coast close to apoapsis, but reserve enough time for attitude guidance and
            // engine startup so radial support exists before vertical speed crosses zero.
            dir = prograde; throttle = 0.0; warp = 4.0;
        }
        else
        {
            // PEG-lite insertion: thrust angle whose vertical component cancels (gravity −
            // centrifugal) holds altitude exactly while the horizontal component builds
            // orbital velocity; the required pitch falls to zero as speed reaches circular.
            // Latching this state prevents an insertion/coast throttle oscillation when
            // the commanded radial support temporarily lifts vUp above the old threshold.
            _phase = Phase.Insert;
            double r = rel.Magnitude;
            double gLocal = body.GM / (r * r);
            double vH = (vel - up * vUp).Magnitude;
            double centrifugal = vH * vH / r;
            double aThrust = vessel.GetMaximumThrust(body) /
                System.Math.Max(vessel.TotalMass, 1.0);
            double sinFF  = (gLocal - centrifugal) / System.Math.Max(aThrust, 0.1);
            double altCorr = 0.00002 * (_holdAlt - _alt) - 0.002 * vUp;
            double sinCmd = System.Math.Clamp(sinFF + altCorr, -0.3, 0.95);
            double cosCmd = System.Math.Sqrt(System.Math.Max(0.0, 1.0 - sinCmd * sinCmd));
            dir = (tang * cosCmd + up * sinCmd).Normalized;
            throttle = 1.0; warp = 1.0;   // real-time circularization burn

            // G-cap: limit throttle during insertion to avoid sustained >4.5 g loads
            double gForce = vessel.GetProperAcceleration(body).Magnitude / 9.80665;
            if (gForce > 4.0)
            {
                double targetThrottle = vessel.Throttle * (4.0 / gForce);
                throttle = System.Math.Max(0.2, targetThrottle);
            }
        }

        if (vessel.StructuralControlLost)
        {
            _active = false;
            _assist = false;
            vessel.Throttle = 0.0;
            vessel.PitchYawRoll = Vector3d.Zero;
            QueueRedraw();
            return;
        }

        if (warp != universe.TimeScale) universe.TimeScale = warp;
        if (CommercialAscentProfile.Flies(vessel))
            vessel.PitchYawRoll = CommercialAscentProfile.ComputePointingCommand(vessel, body, dir);
        else
            CommandAttitude(vessel, dir);
        vessel.Throttle        = throttle;

        AutoStage(vessel, bridge!, body);
        QueueRedraw();
    }

    // ── Assist guidance: command PitchYawRoll toward the gravity-turn heading ─────
    // Same pitch program as the [G] Ascent phase, but we steer with body-rate commands
    // (PitchYawRoll) instead of snapping Orientation, so the curve feels flown rather than
    // teleported — and we yield the moment the player commands attitude.
    // Mismo programa de pitch que la fase Ascent de [G], pero guiando con PitchYawRoll en
    // vez de fijar Orientation: la curva se siente pilotada y cedemos en cuanto el jugador
    // comanda actitud.
    private void ProcessAssist()
    {
        var bridge = SimulationBridge.Instance;
        var vessel = bridge?.ActiveVessel;
        var universe = bridge?.Universe;
        if (vessel == null || universe == null) { DisengageAssist(); return; }
        if (vessel.StructuralControlLost)
        {
            DisengageAssist();
            vessel.Throttle = 0.0;
            vessel.PitchYawRoll = Vector3d.Zero;
            return;
        }

        var body = universe.GetDominantBody(vessel.Position);
        Vector3d rel  = vessel.Position - body.Position;
        Vector3d vel  = vessel.Velocity - body.Velocity;
        Vector3d up   = rel.Magnitude > 1e-6 ? rel.Normalized : Vector3d.Up;
        // East from the body's spin axis, as in the [G] ascent: an inertial +Y axis is not
        // the planet's pole, and steering toward it throws the launch-site boost away.
        Vector3d east = body.GetEastDirection(vessel.Position);
        if (east.Magnitude < 1e-6) east = new Vector3d(0, 0, 1);
        _alt = body.GetAltitude(vessel.Position);

        // Live readout so the banner shows the orbit building under the player's throttle.
        var oe = OrbitalElements.FromStateVector(rel, vel, body.GM, body.Id, universe.CurrentTime);
        _apo = oe.Apoapsis  - body.Radius;
        _per = oe.Periapsis - body.Radius;
        _ecc = oe.Eccentricity;
        _bodyName = body.Name;
        _q = vessel.GetDynamicPressure(body);

        QueueRedraw();

        // If the player is steering, get out of the way this frame — the HUD already wrote
        // their PitchYawRoll, and running later we must NOT clobber it.
        if (Input.IsKeyPressed(Key.W) || Input.IsKeyPressed(Key.S) ||
            Input.IsKeyPressed(Key.A) || Input.IsKeyPressed(Key.D) ||
            Input.IsKeyPressed(Key.Q) || Input.IsKeyPressed(Key.E))
            return;

        if (_commercial != null)
        {
            AssistCommercial(vessel, body, up, universe.CurrentTime);
            return;
        }
        if (_saturn != null)
        {
            vessel.PitchYawRoll = AttitudeGuidance.ComputeAxisPointingCommand(vessel.Orientation, Vector3d.Up,
                _alt < 200.0 ? up : _saturn.ComputeAim(vessel, body, universe.CurrentTime, east), vessel.AngularVelocity,
                proportionalGain: 2.3,
                dampingGain: Apollo8FlightProfile.AscentDampingGain(vessel.GetPitchYawAngularAuthority(body)));
            return;
        }
        if (_launcher != null)
        {
            FlownAscentController.Point(vessel, body, _launcher.ComputeAim(vessel, body, universe.CurrentTime));
            return;
        }

        // Desired heading: straight up until the tower is cleared, then pitch over with
        // altitude toward the horizon (keep ~10% vertical so apoapsis keeps climbing).
        // Dirección deseada: vertical hasta despejar la torre, luego cabeceo con la altitud
        // hacia el horizonte (conservar ~10% vertical para que el apoapsis siga subiendo).
        Vector3d desired;
        if (_alt < 200.0)
        {
            desired = up;
        }
        else
        {
            // Same aggressive gravity-turn elevation schedule as the [G] autopilot.
            double elev = AscentProgram.GravityTurnElevationDeg(_alt) * System.Math.PI / 180.0;
            desired = (east * System.Math.Cos(elev) + up * System.Math.Sin(elev)).Normalized;
        }

        // Attitude error: rotate the world error axis (nose × desired) into body space and
        // feed it as a proportional body-rate command, damped by the current body rate.
        Vector3d nose = vessel.Orientation.Rotate(Vector3d.Up).Normalized;
        Vector3d errAxisWorld = nose.Cross(desired);
        double sinErr = System.Math.Clamp(errAxisWorld.Magnitude, 0.0, 1.0);
        double angErr = System.Math.Asin(sinErr);                 // radians off-heading
        Vector3d cmd = Vector3d.Zero;
        if (angErr > 0.0008 && errAxisWorld.Magnitude > 1e-9)
        {
            Quaterniond inv = vessel.Orientation.Inverse();
            Vector3d errLocal  = inv.Rotate(errAxisWorld.Normalized) * angErr;
            Vector3d rateLocal = inv.Rotate(vessel.AngularVelocity);
            cmd = errLocal * AssistGain - rateLocal * AssistDamp;
        }

        ApplyLocalTorqueCommand(vessel, cmd, allowRoll: false);
    }

    private static void CommandAttitude(Vessel vessel, Vector3d desiredDirection)
    {
        Vector3d nose = vessel.Orientation.Rotate(Vector3d.Up).Normalized;
        Vector3d desired = desiredDirection.Normalized;
        Vector3d cross = nose.Cross(desired);
        double sin = System.Math.Clamp(cross.Magnitude, 0.0, 1.0);
        double cos = System.Math.Clamp(nose.Dot(desired), -1.0, 1.0);
        double angle = System.Math.Atan2(sin, cos);

        Vector3d localCommand = Vector3d.Zero;
        if (angle > 0.0005 && cross.Magnitude > 1e-9)
        {
            var inv = vessel.Orientation.Inverse();
            Vector3d errorLocal = inv.Rotate(cross.Normalized) * angle;
            Vector3d rateLocal = inv.Rotate(vessel.AngularVelocity);
            localCommand = errorLocal * AssistGain - rateLocal * AssistDamp;
        }
        ApplyLocalTorqueCommand(vessel, localCommand, allowRoll: false);
    }

    private static void ApplyLocalTorqueCommand(Vessel vessel, Vector3d localTorqueCommand, bool allowRoll)
    {
        // Vessel.PitchYawRoll is semantic, not a raw XYZ angular vector:
        // local X→pitch, local Z→yaw, local Y→roll because +Y is the long axis.
        vessel.PitchYawRoll = new Vector3d(
            System.Math.Clamp(localTorqueCommand.X, -1.0, 1.0),
            System.Math.Clamp(localTorqueCommand.Z, -1.0, 1.0),
            allowRoll ? System.Math.Clamp(localTorqueCommand.Y, -1.0, 1.0) : 0.0);
    }

    // Staging logic. For the Super Heavy first stage, HOT-STAGE at MECO — when it reaches
    // staging velocity (with a boostback/landing reserve still in the tanks) — rather than
    // burning it to depletion at apoapsis. Real SH MECO ~2.3-2.4 km/s, ~65 km; the upper stage
    // then flies the orbital insertion. For any other (upper) stage, drop it at near-depletion.
    private void AutoStage(Vessel vessel, SimulationBridge bridge, CelestialBody body)
    {
        Part? sh = null;
        foreach (var p in vessel.Parts.Parts)
            if (p.Definition.IsStarshipFamily
                && p.Definition.HasVehicleRole("booster")) { sh = p; break; }

        if (sh != null)
        {
            if (_mecoStaged) return;   // already separated this flight (booster may still be in debris)
            double surfSpeed = vessel.GetSurfaceVelocity(body).Magnitude;
            double cap  = sh.Definition.FuelCapacityLF + sh.Definition.FuelCapacityOx;
            double left = sh.LiquidFuel + sh.Oxidizer;
            double frac = cap > 0.0 ? left / cap : 0.0;

            if (AscentStagingPolicy.ShouldHotStageSuperHeavy(
                    _mecoStaged, sh != null, surfSpeed, _alt, frac))
            {
                MissionManager.Instance?.EnterPhase(MissionPhase.MECO);
                // Dual-thrust window: light Ship while SH is still attached, then separate.
                bridge.BeginHotStageOverlap();
                _mecoStaged = true;
            }
            return;
        }

        // Upper stage(s): drop once the burning stage is nearly dry and a decoupler remains.
        double stageFuel = 0.0;
        foreach (var p in vessel.Parts.CurrentStageParts()) stageFuel += p.LiquidFuel;
        if (stageFuel > 4_000.0) return;

        bool hasDecoupler = false;
        foreach (var p in vessel.Parts.Parts)
            if (p.Definition.Category == PartCategory.Decoupler && p.IsStagingActive) { hasDecoupler = true; break; }
        if (hasDecoupler) bridge.TriggerStaging();
    }

    // ── HUD ───────────────────────────────────────────────────────────────────
    // UX-014: this controller no longer draws its own banner. It publishes the guidance
    // status and HUDController renders it inside the single phase banner.

    /// <summary>Guidance status line for the HUD phase banner, or null when idle.</summary>
    public string? BannerStatus
    {
        get
        {
            if (!_active && !_assist && _phase != Phase.Done) return null;
            if (_assist && !_active)
                return "ASCENT  ·  GRAVITY-TURN ASSIST — PITCH GUIDANCE  ·  THROTTLE [Z]/[X]  ·  "
                    + $"Ap {_apo / 1000:F0} km  Pe {_per / 1000:F0} km  e {_ecc:F3}"
                    + (_fairingReady ? "  ·  " + HudText.Get("RELEASE FAIRING [SPACE]") : "");

            string label = _phase switch
            {
                _ when IsCoastingBetweenStages => HudText.Get("STAGING"),
                Phase.Ignition => "IGNITION — ENGINE START",
                Phase.Ascent => "ASCENT — GRAVITY TURN",
                Phase.Coast => "ASCENT — COAST TO APOAPSIS",
                Phase.Insert => "ASCENT — ORBITAL INSERTION",
                Phase.Done => "ORBIT ACHIEVED",
                _ => "",
            };
            double throttle = SimulationBridge.Instance?.ActiveVessel?.Throttle ?? 0.0;
            string detail = _phase == Phase.Ignition
                ? $"TWR {_twr:F2}  ·  {(HoldDownReleasePolicy.CanRelease(_twr, throttle)
                    ? "▲ LIFTOFF" : "HOLD-DOWN CLAMPED")}"
                : $"Ap {_apo / 1000:F0} km  Pe {_per / 1000:F0} km  e {_ecc:F3}"
                    + (_phase == Phase.Ascent && _q > 15_000
                        ? $"  ·  q {_q / 1000:F0} kPa"
                        : $"  →  {_holdAlt / 1000:F0} km");
            return $"ASCENT AUTO — WASD override / [G] off  ·  {label}  ·  "
                + $"{_bodyName.ToUpperInvariant()}  ·  {detail}";
        }
    }

    private static bool PlayerAttitudeInputHeld() =>
        Input.IsKeyPressed(Key.W) || Input.IsKeyPressed(Key.S) ||
        Input.IsKeyPressed(Key.A) || Input.IsKeyPressed(Key.D) ||
        Input.IsKeyPressed(Key.Q) || Input.IsKeyPressed(Key.E);

    private static Quaterniond ShortestArc(Vector3d from, Vector3d to)
    {
        var f = from.Normalized; var t = to.Normalized;
        double dot = f.Dot(t);
        if (dot > 0.99999) return Quaterniond.Identity;
        if (dot < -0.99999)
        {
            Vector3d ax = System.Math.Abs(f.X) < 0.9 ? f.Cross(Vector3d.Right) : f.Cross(Vector3d.Up);
            return Quaterniond.FromAxisAngle(ax.Normalized, System.Math.PI);
        }
        return Quaterniond.FromAxisAngle(f.Cross(t).Normalized,
            System.Math.Acos(System.Math.Clamp(dot, -1.0, 1.0)));
    }
}
