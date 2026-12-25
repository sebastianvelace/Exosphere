namespace Exosphere.Game;

using Godot;
using Exosphere.Simulation;
using Exosphere.Simulation.Flight;
using Exosphere.Simulation.Math;
using Exosphere.Simulation.Visual;

public enum CameraMode { Chase, Pad, Cockpit }

public partial class CameraController : Node3D
{
    public static CameraController? Instance { get; private set; }

    // Flight→flight scene reloads (checkpoint revert) must not leave a freed node behind.
    public override void _ExitTree()
    {
        if (ReferenceEquals(Instance, this)) Instance = null;
    }

    public CameraMode Mode { get; set; } = CameraMode.Pad;

    /// <summary>True while the first-person cockpit camera is active ([C] cycle).</summary>
    public bool IsCockpitView => _cockpit;

    /// <summary>Last deterministic visual preset applied by a capture harness, if any.</summary>
    public string? VisualPreset { get; private set; }
    public float PresentationYawDegrees => _yaw;
    public float PresentationPitchDegrees => _pitch;
    public float PresentationDistance => _distance;
    public float PresentationFov => _externalFov;
    public bool Flight14PayloadAutoTracking { get; private set; }
    public bool Flight14PayloadCloserFraming { get; private set; }
    public float Flight14PayloadFocusOffsetMetres =>
        _flight14PayloadFocusOffset.Length() * MetresPerRenderUnit;
    public float ShakePositionMagnitude => _shake.PositionOffset.Length();
    public float ShakeRotationDegrees => Mathf.RadToDeg(_shake.RotationOffset.Length());
    public float ShakePeakPositionStepPerSecond => _shake.PeakPositionStepPerSecond;
    public float ShakePeakRotationStepDegreesPerSecond => _shake.PeakRotationStepDegreesPerSecond;
    public float ShakePeakFovStepPerSecond => _shake.PeakFovStepPerSecond;

    /// <summary>The production chase/pad/cockpit camera, not an incidental viewport camera.</summary>
    public Camera3D? PresentationCamera => _camera;

    /// <summary>Switch to first-person cockpit (used by debug/visual harnesses).</summary>
    public void EnterCockpitView()
    {
        DirectorActive = false;
        SetView(CameraView.Cockpit);
        Mode = CameraMode.Cockpit;
        _externalLookAtY = null;
    }

    /// <summary>Return to an exterior chase view and frame the standalone Ship.</summary>
    public void EnterShipChaseView()
    {
        SetView(CameraView.Chase);
        Mode = CameraMode.Chase;
        _presentationDistanceTarget = null;
        _externalLookAtY = null;
        _externalTargetOffsetMetres = null;
        _presentationTargetVessel = null;
        _presentationTargetNode = null;
        _allowCloseExternalFrame = false;
        _yaw = 28f;
        _pitch = 10f;
        // Frame the active geometry instead of assuming a 50 m Starship. Keep the
        // exterior beauty distance close enough to read hull detail and engine layout;
        // the former 2.5x length multiplier left an orbital Starship as a sub-pixel
        // silhouette even though the chase camera itself was correctly positioned.
        double lengthM = SimulationBridge.Instance?.ActiveVessel?.VehicleLength
            ?? 50.0;
        _distance = Mathf.Clamp(
            (float)(lengthM / 2.8 * 1.7),
            10f,
            36f);
    }

    /// <summary>Set a deterministic external chase frame for visual acceptance scenes.</summary>
    public void SetExternalChaseFrame(float yaw, float pitch, float distance,
        float? lookAtY = null, bool allowCloseup = false,
        Vector3d? targetOffsetMetres = null)
    {
        TakeChase();
        Mode = CameraMode.Chase;
        _presentationDistanceTarget = null;
        _externalLookAtY = lookAtY;
        _externalTargetOffsetMetres = targetOffsetMetres;
        _presentationTargetVessel = null;
        _presentationTargetNode = null;
        _allowCloseExternalFrame = allowCloseup;
        _yaw = yaw;
        _pitch = Mathf.Clamp(pitch, -89f, 89f);
        _distance = Mathf.Clamp(distance, MinDistance, MaxDistance);
    }

    /// <summary>Focus an existing vessel in the exterior camera without changing its state.</summary>
    public void FocusPresentationTarget(Vessel target, float distance = 10f)
    {
        TakeChase();
        Mode = CameraMode.Chase;
        _presentationDistanceTarget = null;
        _externalLookAtY = null;
        _externalTargetOffsetMetres = null;
        _presentationTargetVessel = target;
        var floatingOrigin = GetTree().Root.FindChild(
            "FloatingOrigin", true, false) as FloatingOrigin;
        _presentationTargetNode = floatingOrigin?.GetVesselNode(target.Id);
        _allowCloseExternalFrame = true;
        _distance = Mathf.Clamp(distance, MinDistance, MaxDistance);
        // Payloads are represented as flat packs in the vessel's local XZ plane;
        // start above that face while leaving yaw/pitch available for manual orbiting.
        _yaw = 35f;
        _pitch = 55f;
    }

    /// <summary>
    /// Applies a named, reviewable camera composition for visual acceptance captures.
    /// These presets only set presentation state; they do not change tracking physics.
    /// </summary>
    public bool TryApplyVisualPreset(string preset)
    {
        string normalized = (preset ?? string.Empty).Trim().ToLowerInvariant();
        switch (normalized)
        {
            case "pad_side":
                SetExternalPadFrame(30f, 8f, 95f);
                break;
            case "tower_side":
                SetExternalPadFrame(180f, 4f, 75f);
                break;
            case "tracking":
                SetExternalPadFrame(28f, 12f, 95f);
                break;
            case "orbit_beauty":
                SetExternalChaseFrame(0f, 45f, 400_000f);
                break;
            case "edl_side":
                SetExternalChaseFrame(0f, 12f, EdlPresentationDistance);
                break;
            case "liftoff_wide":
                // Low-angle liftoff, about 1.3 km out: keep the stack against
                // the sky, with the lateral deluge banks below it. The modest
                // upward pitch and grade clamp keep it above the pad before release.
                // Gameplay chase distances are unchanged.
                SetExternalChaseFrame(32f, -2f, 460f, lookAtY: -16f);
                _externalFov = 28f;
                break;
            default:
                return false;
        }

        VisualPreset = normalized;
        return true;
    }

    /// <summary>
    /// Pulls out to the aerial liftoff frame once the stack is off the pad,
    /// then hands the camera back to chase above 450 m. A capture preset,
    /// or any orbit/zoom/cycle from the player, keeps ownership.
    /// </summary>
    private void HoldLiftoffWide(SimulationBridge? bridge)
    {
        // Input before the beat starts is the pad camera. Only an orbit or
        // zoom during the aerial shot itself cancels it.
        if (_cameraUserAdjusted && _liftoffWideHold)
        {
            _liftoffWideHold = false;
            _liftoffWideArmed = false;
            return;
        }
        _cameraUserAdjusted = false;
        if (VisualPreset != null || View != CameraView.Chase || bridge?.ActiveVessel is not { } vessel)
            return;
        bool director = DirectorActive;

        var body = bridge.Universe.GetDominantBody(vessel.Position);
        if (body == null)
            return;

        double altitude = vessel.GetAltitude(body);
        bool lit = vessel.Throttle > 0.02 && vessel.HasActiveEngineParts;
        if (!_liftoffWideHold && _liftoffWideArmed && lit && altitude is > 40.0 and < 250.0)
        {
            // Elevated oblique tracking view: keep the full vehicle readable while
            // revealing Starbase around the exhaust in the early liftoff beat.
            SetExternalChaseFrame(32f, 20f, 185f, lookAtY: -8f);
            DirectorActive = director;
            _externalFov = 28f;
            _liftoffWideHold = true;
            return;
        }
        if (_liftoffWideHold && altitude > 450.0)
        {
            _liftoffWideHold = false;
            _liftoffWideArmed = false;
            SetExternalChaseFrame(28f, 10f, 95f);
            DirectorActive = director;
            _externalFov = _gameplayFov;
        }
    }

    private void SetExternalPadFrame(float yaw, float pitch, float distance)
    {
        TakeChase();
        Mode = CameraMode.Pad;
        _presentationDistanceTarget = null;
        _externalLookAtY = null;
        _externalTargetOffsetMetres = null;
        _presentationTargetVessel = null;
        _presentationTargetNode = null;
        _yaw = yaw;
        _pitch = Mathf.Clamp(pitch, -89f, 89f);
        _distance = Mathf.Clamp(distance, MinDistance, MaxDistance);
    }

    // ── Chase / orbit state ───────────────────────────────────────────────
    private float _yaw      = 25f;
    private float _pitch    = 12f;
    private float _distance = 80f;   // full stack is ~43 units tall; 80 gives a nice frame
    private float? _presentationDistanceTarget;
    private float? _externalLookAtY;
    private Vector3d? _externalTargetOffsetMetres;
    private Vessel? _presentationTargetVessel;
    private Node3D? _presentationTargetNode;
    private FloatingOrigin? _floatingOrigin;
    private bool _allowCloseExternalFrame;
    private Vector3 _flight14PayloadFocusOffset;
    private int _flight14PayloadYawReleaseCount;

    // Event changes (Pad -> Chase, staging, and the return from EDL presentation) update
    // the requested frame below. Keep the rendered frame in local vessel coordinates and
    // ease it before applying the floating-origin surface frame; this removes camera pops
    // without taking ownership of the player's yaw/pitch/zoom controls after presentation.
    // Continuous tracking should be within roughly two frames. Event changes still
    // ease because the target frame itself changes over several frames at the pad/chase
    // threshold; 0.42 s made ordinary ascent feel like the camera was dragging behind.
    private const float CameraFrameTransitionSeconds = 0.14f;
    private Vector3 _smoothedFramePosition;
    private Vector3 _smoothedFrameTarget;
    private bool _hasSmoothedFrame;

    [Export] public float OrbitSensitivity { get; set; } = 0.3f;
    [Export] public float ZoomSensitivity  { get; set; } = 1.2f;
    [Export] public float MinDistance      { get; set; } = 5f;
    [Export] public float MaxDistance      { get; set; } = 400_000f;  // pull back into space to see the whole planet

    private bool _dragging;

    // ── First-person cockpit (IVA) state ──────────────────────────────────────
    private bool       _cockpit;            // [C] cycles through the views
    private double     _lastT = -1.0;
    private Vector3    _gOffset, _gTarget;  // eye push from G-force (render units)
    private float      _lookYaw, _lookPitch;
    // Smoothed vessel orientation — prevents raw sim jitter reaching the cockpit camera.
    private Quaternion _smoothedOrientation = Quaternion.Identity;
    private readonly CameraOrientationSmoother _cockpitOrientation = new();
    private Exosphere.Simulation.Vessel? _cockpitVessel;

    // ── Force-feel shake (cosmetic; driven by vessel state) ───────────────────
    private readonly CameraShake _shake = new();
    private bool _baseFovCaptured;
    private bool _trackedVehicleInitialized;
    private bool _trackedHadBooster;
    // A 50-degree lens keeps the vehicle's proportions; the frame distance follows from it.
    private const float GameplayFov = 50f;
    private float _externalFov = GameplayFov;
    private float _gameplayFov = GameplayFov;
    private float _externalNear = 0.5f;
    // One aerial beat during liftoff, then back to chase. A drag or zoom
    // cancels it. Capture presets own the camera themselves.
    private bool _liftoffWideArmed = true;
    private bool _liftoffWideHold;
    private bool _cameraUserAdjusted;
    private Camera3D? _camera;
    private Node3D? _cockpitRenderer;
    private Node3D? _exteriorRenderer;
    private double _presentationLookupCooldown;
    private const double PresentationLookupRetrySeconds = 0.25;
    private const float CockpitFov = 60f;
    private const float BandClearance = 0.10f;
    private const float CockpitNear = 0.04f;
    // After staging, keep the automatic chase camera on the outward hemisphere so
    // the active body's limb remains in front of the camera. The player can still
    // orbit freely afterwards; this only prevents a sun-facing pitch from hiding
    // the planet during the deterministic transition into orbit.
    private const float MinimumOrbitPlanetPitchDeg = 45f;
    // EDL is a presentation-critical exterior shot: at the old 38-unit staging frame the
    // separated Ship occupied only a small fraction of the 1920px capture during entry.
    // This bound is applied only while the EDL overlay is active and eases through the same
    // frame interpolation as staging; it does not alter vessel state or player zoom input.
    private const float EdlPresentationDistance = 28f;
    private const float MetresPerRenderUnit = 2.8f;

    public override void _Ready()
    {
        Instance = this;
        ResolvePresentationNodes();
        if (_camera is { } camera)
        {
            camera.Fov = GameplayFov;
            _externalFov = GameplayFov;
            _gameplayFov = GameplayFov;
            _externalNear = camera.Near;
        }
    }

    public override void _Input(InputEvent @event)
    {
        if (@event is InputEventMouseButton mb)
        {
            if (mb.ButtonIndex == MouseButton.Right)
                _dragging = mb.Pressed;

            if (mb.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown && View != CameraView.Chase)
            {
                if (View == CameraView.Ground)
                {
                    DirectorActive = false;
                    _groundZoom = Mathf.Clamp(_groundZoom
                        * (mb.ButtonIndex == MouseButton.WheelUp ? ZoomSensitivity : 1f / ZoomSensitivity), 0.15f, 6f);
                }
                return;
            }
            if (mb.ButtonIndex == MouseButton.WheelUp)
            {
                DirectorActive = false;
                _cameraUserAdjusted = true;
                _presentationDistanceTarget = null;
                _distance = Mathf.Clamp(_distance / ZoomSensitivity, MinDistance, MaxDistance);
            }
            if (mb.ButtonIndex == MouseButton.WheelDown)
            {
                DirectorActive = false;
                _cameraUserAdjusted = true;
                _presentationDistanceTarget = null;
                _distance = Mathf.Clamp(_distance * ZoomSensitivity, MinDistance, MaxDistance);
            }
        }

        if (@event is InputEventMouseMotion mm && _dragging)
        {
            DirectorActive = false;
            if (View == CameraView.Ground)
            {
                _groundBearing = Mathf.PosMod(_groundBearing - mm.Relative.X * OrbitSensitivity, 360f);
                _pitch = Mathf.Clamp(_pitch + mm.Relative.Y * OrbitSensitivity, 0f, 89f);
            }
            else if (View != CameraView.Chase)
            {
                // Free-look from the seat or the hull mount, clamped.
                _lookYaw   = Mathf.Clamp(_lookYaw   - mm.Relative.X * 0.25f, -70f, 70f);
                _lookPitch = Mathf.Clamp(_lookPitch - mm.Relative.Y * 0.25f, -70f, 70f);
            }
            else
            {
                _cameraUserAdjusted = true;
                _presentationDistanceTarget = null;
                _yaw   -= mm.Relative.X * OrbitSensitivity;
                _pitch -= mm.Relative.Y * OrbitSensitivity;
                _pitch  = Mathf.Clamp(_pitch, -89f, 89f);
            }
        }

        if (@event is InputEventKey { Pressed: true, Echo: false, Keycode: Key.C })
        {
            _cameraUserAdjusted = true;
            CycleView();
        }
    }

    public override void _Process(double delta)
    {
        Drive(delta);
        if (_cut) SettleCut();
    }

    private void Drive(double delta)
    {
        ResolvePresentationNodes(delta);
        if (_cockpit)
        {
            Mode = CameraMode.Cockpit;
            DriveCockpit(delta);
            return;
        }
        _cockpitOrientation.Reset();
        _cockpitVessel = null;
        SetCockpitVisible(false);

        // Auto-switch to Chase mode once the opening tower shot has converged
        // exactly on the vehicle-focused frame.
        var bridge = SimulationBridge.Instance;
        if (_presentationTargetVessel is { } presentationTarget
            && (presentationTarget.IsDestroyed
                || bridge?.Universe.Vessels.Contains(presentationTarget) != true))
        {
            // A focused payload that burned up or left the universe has no renderer to
            // follow; return to the normal chase frame instead of searching every frame.
            _presentationTargetVessel = null;
            _presentationTargetNode = null;
        }
        if (_presentationTargetVessel != null
            && (_presentationTargetNode == null
                || !GodotObject.IsInstanceValid(_presentationTargetNode)))
        {
            if (_floatingOrigin == null || !GodotObject.IsInstanceValid(_floatingOrigin))
                _floatingOrigin = GetTree().Root.FindChild(
                    "FloatingOrigin", true, false) as FloatingOrigin;
            _presentationTargetNode = _floatingOrigin?.GetVesselNode(
                _presentationTargetVessel.Id);
        }
        bool staged = false;
        if (bridge?.ActiveVessel != null)
        {
            var body = bridge.Universe.GetDominantBody(bridge.ActiveVessel.Position);
            bool hasBooster = bridge.ActiveVessel.Parts.Parts.Any(
                p => p.Definition.IsStarshipFamily
                    && p.Definition.HasVehicleRole("booster"));
            staged = _trackedVehicleInitialized && _trackedHadBooster && !hasBooster;
            if (_trackedVehicleInitialized && _trackedHadBooster && !hasBooster
                && _distance is > 50f and < 110f)
            {
                _presentationDistanceTarget = 38f;
                // Start the separated-stage view from the illuminated quarter.
                // The user can still orbit freely afterwards.
                var sun = bridge.Universe.GetBody("sun");
                if (sun != null)
                {
                    var physicalDirection = (sun.Position - bridge.ActiveVessel.Position).Normalized;
                    var visualDirection = SunController.Instance != null
                        ? SunController.Instance.GetVisualSunDirection(
                            body, bridge.ActiveVessel.Position, physicalDirection)
                        : physicalDirection;
                    var localSun = BuildSurfaceFrame(body, bridge.ActiveVessel.Position).Inverse()
                        * ToG(visualDirection);
                    _yaw = Mathf.RadToDeg(Mathf.Atan2(localSun.X, localSun.Z));
                    _pitch = Mathf.Clamp(
                        Mathf.RadToDeg(Mathf.Asin(localSun.Y)),
                        MinimumOrbitPlanetPitchDeg, 65f);
                }
            }
            _trackedHadBooster = hasBooster;
            _trackedVehicleInitialized = true;
        }

        UpdateDirector(delta, bridge, staged);
        HoldLiftoffWide(bridge);

        var camera = _camera;
        if (camera == null) return;
        if (DriveBroadcastView(delta, bridge, camera)) return;
        camera.Near = _externalNear;
        _shake.BaseFov = _externalFov;

        float yawRad   = Mathf.DegToRad(_yaw);
        float pitchRad = Mathf.DegToRad(_pitch);

        // The active vessel is at the render origin (FloatingOrigin); the ground sits at
        // -alt/2.8 render units below it. Begin with a tower-context shot, then crane and
        // zoom onto the vehicle after tower clear. The pure framing curve reaches the
        // exact chase frame before Mode changes, so there is no threshold pop.
        double trackAlt = 0.0;
        Basis surfaceFrame = Basis.Identity;
        Vector3 renderUp = Vector3.Up;
        float vehicleHeight = 43f;
        Vector3 localVesselCenter = Vector3.Up * (vehicleHeight * 0.5f);
        VehicleCameraFraming.EarlyFlightCameraFrame earlyFlightFrame = default;
        if (bridge?.ActiveVessel is { } tv)
        {
            var trackingBody = bridge.Universe.GetDominantBody(tv.Position);
            trackAlt = tv.GetAltitude(trackingBody);
            surfaceFrame = BuildSurfaceFrame(trackingBody, tv.Position);
            renderUp = surfaceFrame.Y;
            vehicleHeight = (float)(tv.VehicleLength / 2.8);
            Vector3 vesselCenter = ToGQuat(tv.Orientation)
                * (Vector3.Up * (vehicleHeight * 0.5f));
            localVesselCenter = surfaceFrame.Inverse() * vesselCenter;
            earlyFlightFrame = VehicleCameraFraming.EarlyFlightFrame(
                vehicleHeight, -(trackAlt / 2.8));

            if (Mode == CameraMode.Pad && earlyFlightFrame.VehicleFocus >= 1.0)
            {
                _presentationDistanceTarget = (float)earlyFlightFrame.CameraDistance;
                Mode = CameraMode.Chase;
            }
        }

        Vector3 targetCamPos;
        Vector3 targetLookTarget;
        if (Mode == CameraMode.Pad && bridge?.ActiveVessel != null)
        {
            float groundY = -(float)(trackAlt / 2.8);
            float focus = (float)earlyFlightFrame.VehicleFocus;
            float dist = (float)earlyFlightFrame.CameraDistance;
            Vector3 contextTarget = new(0f, (groundY + vehicleHeight) * 0.5f, 0f);
            targetLookTarget = contextTarget.Lerp(localVesselCenter, focus);

            Vector3 contextOffset = new(
                dist * Mathf.Sin(yawRad),
                0f,
                dist * Mathf.Cos(yawRad));
            Vector3 vehicleOffset = new(
                dist * Mathf.Cos(pitchRad) * Mathf.Sin(yawRad),
                dist * Mathf.Sin(pitchRad),
                dist * Mathf.Cos(pitchRad) * Mathf.Cos(yawRad));
            targetCamPos = targetLookTarget + contextOffset.Lerp(vehicleOffset, focus);
        }
        else
        {
            // Pad/chase orbit framing.
            var active = bridge?.ActiveVessel;
            float lookAtY = _externalLookAtY ?? (Mode == CameraMode.Pad ? 22f : 0f);
            float requestedDistance = _presentationDistanceTarget ?? _distance;
            if (EDLController.Instance?.IsPresentationActive == true
                && Mode == CameraMode.Chase && !DirectorActive)
                requestedDistance = Mathf.Min(requestedDistance, EdlPresentationDistance);
            float effectiveDistance = requestedDistance;
            Vector3 vesselCenter = Vector3.Zero;
            if (Mode == CameraMode.Chase && active != null)
            {
                if (!_allowCloseExternalFrame)
                    effectiveDistance = Mathf.Max(effectiveDistance, (float)
                        VehicleCameraFraming.MinimumOrbitDistance(
                            active.VehicleLength, active.MaximumDiameter, _externalFov));
                vesselCenter = ToGQuat(active.Orientation)
                    * (Vector3.Up * (float)(active.VehicleLength / (2.0 * 2.8)));
            }
            targetCamPos = new Vector3(
                effectiveDistance * Mathf.Cos(pitchRad) * Mathf.Sin(yawRad),
                effectiveDistance * Mathf.Sin(pitchRad) + lookAtY,
                effectiveDistance * Mathf.Cos(pitchRad) * Mathf.Cos(yawRad));
            targetLookTarget = new Vector3(0f, lookAtY, 0f);
            if (Mode == CameraMode.Chase)
            {
                Vector3 localChaseCenter = surfaceFrame.Inverse() * vesselCenter;
                targetCamPos += localChaseCenter;
                // Preserve an externally authored ground/site target. Previously this
                // assignment replaced the target with the vessel center, so a far-field
                // fixture could move the camera down but still look back at the ship.
                targetLookTarget += localChaseCenter;
                if (_liftoffWideHold || VisualPreset == "liftoff_wide")
                    targetCamPos.Y = Mathf.Max(targetCamPos.Y, -(float)(trackAlt / 2.8) + 3f);
            }
        }

        Vector3 payloadFocusOffset = GetFlight14PayloadFocusOffset(
            bridge, bridge?.ActiveVessel, surfaceFrame);
        if (_presentationTargetNode is { } targetNode
            && GodotObject.IsInstanceValid(targetNode))
        {
            payloadFocusOffset = Vector3.Zero;
            Flight14PayloadAutoTracking = false;
            Flight14PayloadCloserFraming = false;
        }
        if (_externalTargetOffsetMetres is { } externalOffsetMetres)
        {
            Vector3 externalOffset = surfaceFrame.Inverse()
                * ToG(externalOffsetMetres / MetresPerRenderUnit);
            targetCamPos += externalOffset;
            targetLookTarget += externalOffset;
        }
        targetCamPos += payloadFocusOffset;
        targetLookTarget += payloadFocusOffset;
        Flight14PayloadCloserFraming = Flight14PayloadAutoTracking;
        if (Flight14PayloadCloserFraming)
        {
            // Keep both released proxies legible in the carrier shot without changing
            // their scale or state; manual camera input still disables this framing.
            targetCamPos = targetLookTarget
                + (targetCamPos - targetLookTarget) * 0.78f;
        }

        if (!_hasSmoothedFrame)
        {
            _smoothedFramePosition = targetCamPos;
            _smoothedFrameTarget = targetLookTarget;
            _hasSmoothedFrame = true;
        }
        else
        {
            float blend = CameraFrameBlend(delta);
            _smoothedFramePosition = _smoothedFramePosition.Lerp(targetCamPos, blend);
            _smoothedFrameTarget = _smoothedFrameTarget.Lerp(targetLookTarget, blend);
        }

        // Keep an orbiting landing camera above the opted-in mean sea surface, including
        // its eased position. Pitch/zoom remain player-owned; this only prevents underwater views.
        if (bridge?.ActiveVessel is { WaterContact: not null } wetShip
            && bridge.Flight14Preview != null && trackAlt < 1500)
            _smoothedFramePosition.Y = Mathf.Max(_smoothedFramePosition.Y, -(float)(trackAlt/2.8)+1.5f);

        // The presets above are authored in local launch coordinates. Rotate them into the
        // vessel's geodetic frame so screen-up follows radial up instead of inertial +Y.
        Vector3 lookTarget;
        if (_presentationTargetNode is { } focusedNode
            && GodotObject.IsInstanceValid(focusedNode))
        {
            // Use the rendered vessel node as the authoritative presentation anchor. This
            // avoids small inertial/floating-origin frame differences placing a nearby
            // satellite behind the camera when the vehicle itself is the active vessel.
            Vector3 cameraLocalDirection = new(
                Mathf.Cos(pitchRad) * Mathf.Sin(yawRad),
                Mathf.Sin(pitchRad),
                Mathf.Cos(pitchRad) * Mathf.Cos(yawRad));
            float illuminatedFaceSign = 1f;
            if (_presentationTargetVessel is { } focusedVessel
                && SimulationBridge.Instance is { } simulation)
            {
                var body = simulation.Universe.GetDominantBody(focusedVessel.Position);
                var sun = simulation.Universe.GetBody("sun");
                if (body != null && sun != null)
                {
                    Vector3d physicalSunDirection =
                        (sun.Position - focusedVessel.Position).Normalized;
                    Vector3d visualSunDirection = SunController.Instance?.GetVisualSunDirection(
                        body, focusedVessel.Position, physicalSunDirection)
                        ?? physicalSunDirection;
                    Vector3 renderSunDirection = ToG(visualSunDirection).Normalized();
                    if (focusedNode.GlobalBasis.Y.Dot(renderSunDirection) < 0f)
                        illuminatedFaceSign = -1f;
                }
            }
            cameraLocalDirection.Y *= illuminatedFaceSign;
            Vector3 viewDirection = (focusedNode.GlobalBasis * cameraLocalDirection).Normalized();
            if (Mathf.Abs(viewDirection.Dot(renderUp)) > 0.94f)
            {
                cameraLocalDirection.X += 0.5f;
                cameraLocalDirection.Y *= 0.9f;
                cameraLocalDirection = cameraLocalDirection.Normalized();
                viewDirection = (focusedNode.GlobalBasis * cameraLocalDirection).Normalized();
            }
            camera.GlobalPosition = focusedNode.GlobalPosition + viewDirection * _distance;
            lookTarget = focusedNode.GlobalPosition;
        }
        else
        {
            camera.Position = surfaceFrame * _smoothedFramePosition;
            lookTarget = surfaceFrame * _smoothedFrameTarget;
            // The instrument band covers the bottom of the frame: seat the vehicle above it.
            if (VisualPreset == null)
                lookTarget -= renderUp * (camera.GlobalPosition.DistanceTo(lookTarget)
                    * BandClearance * Mathf.Tan(Mathf.DegToRad(_externalFov) * 0.5f));
        }
        camera.Near = (float)VehicleCameraFraming.ExternalNearPlane(
            camera.GlobalPosition.DistanceTo(lookTarget), _externalNear);
        camera.LookAt(lookTarget, renderUp);

        // ── Force-feel shake — applied AFTER LookAt so the orbit framing is intact.
        // Drives off the active vessel's throttle/engine activity (rumble), dynamic
        // pressure q = ½ρv² (Max-Q buffet) and g-force (subtle FOV kick). Amplitudes
        // scale DOWN with orbit distance so zooming out stays calm.
        if (!_baseFovCaptured)
        {
            _shake.BaseFov = camera.Fov;
            _baseFovCaptured = true;
        }

        _shake.Update(delta, bridge?.ActiveVessel, bridge?.Universe,
            camera.Position.DistanceTo(lookTarget));

        // Translate in camera-local space so the jitter tracks the current view.
        camera.Translate(_shake.PositionOffset);

        // Add a small rotational perturbation on top of the LookAt orientation.
        var rot = _shake.RotationOffset;
        camera.RotateObjectLocal(Vector3.Right,   rot.X);  // pitch
        camera.RotateObjectLocal(Vector3.Up,      rot.Y);  // yaw
        camera.RotateObjectLocal(Vector3.Forward, rot.Z);  // roll

        camera.Fov = _shake.Fov;
    }

    // ── First-person cockpit camera ───────────────────────────────────────────
    private Vector3 GetFlight14PayloadFocusOffset(
        SimulationBridge? bridge, Vessel? activeVessel, Basis surfaceFrame)
    {
        Flight14PayloadAutoTracking = false;
        Flight14PayloadCloserFraming = false;
        _flight14PayloadFocusOffset = Vector3.Zero;
        if (_cameraUserAdjusted
            || bridge?.Flight14Preview is not { IsObservingBooster: false } preview
            || activeVessel == null
            || preview.Run.PayloadController.Phase != Flight14PayloadPhase.Deploying)
        {
            _flight14PayloadYawReleaseCount = 0;
            return Vector3.Zero;
        }

        var releases = preview.Run.PayloadController.Releases;
        if (releases.Count == 0)
        {
            _flight14PayloadYawReleaseCount = 0;
            return Vector3.Zero;
        }

        // Keep the carrier and two newest released vehicles in the same frame.
        // Their physical states and Kepler coast remain untouched.
        int firstRelease = System.Math.Max(0, releases.Count - 2);
        Vector3d focusOffsetMetres = Vector3d.Zero;
        Vector3d releaseAxis = Vector3d.Zero;
        int includedSatellites = 0;
        for (int index = firstRelease; index < releases.Count; index++)
        {
            var satellitePosition = releases[index].Satellite.Position;
            focusOffsetMetres += satellitePosition - activeVessel.Position;
            includedSatellites++;
            if (index == releases.Count - 1 && index > firstRelease)
                releaseAxis = satellitePosition - releases[index - 1].Satellite.Position;
        }

        // Include Ship in the centroid so the target remains between the carrier
        // and payloads instead of framing the released satellites alone.
        focusOffsetMetres /= includedSatellites + 1;
        _flight14PayloadFocusOffset = surfaceFrame.Inverse()
            * ToG(focusOffsetMetres / MetresPerRenderUnit);
        Flight14PayloadAutoTracking = true;

        if (releases.Count >= 2 && releases.Count != _flight14PayloadYawReleaseCount)
        {
            Vector3 localAxis = surfaceFrame.Inverse() * ToG(releaseAxis);
            Vector2 horizontalAxis = new(localAxis.X, localAxis.Z);
            if (horizontalAxis.LengthSquared() > 1e-8f)
            {
                // View the along-track interval broadside to separate the flat-pack
                // silhouettes that otherwise stack behind Ship in the chase view.
                _yaw = Mathf.RadToDeg(Mathf.Atan2(
                    horizontalAxis.Y, -horizontalAxis.X));
            }
            _flight14PayloadYawReleaseCount = releases.Count;
        }

        return _flight14PayloadFocusOffset;
    }

    private void DriveCockpit(double delta)
    {
        var camera = _camera;
        var bridge = SimulationBridge.Instance;
        var v = bridge?.ActiveVessel;
        SetCockpitVisible(true);
        if (camera == null || bridge == null || v == null) return;

        // Smooth vessel orientation to absorb high-freq sim jitter. Rate 8/s: fast enough
        // to track real pitch-overs, slow enough to kill single-frame noise spikes.
        if (!ReferenceEquals(_cockpitVessel, v))
        {
            _cockpitOrientation.Reset();
            _cockpitVessel = v;
            _gOffset = _gTarget = Vector3.Zero;
            _lastT = -1.0;
        }
        _smoothedOrientation = ToGQuat(_cockpitOrientation.Update(v.Orientation, delta));

        // The vessel renders at the origin. The authored cockpit sits at y=36 for the full
        // 121 m stack, but standalone Starship is rebuilt with its engines at y≈0 and nose at
        // y≈18. Move both interior and eye down by the 25.36-unit separation-plane shift
        // (36 → 10.64) after staging; otherwise the astronaut
        // camera floats ~50 m above the separated Ship.
        bool hasSuperHeavy = v.Parts.Parts.Any(
            p => p.Definition.IsStarshipFamily && p.Definition.HasVehicleRole("booster"));
        bool isStarship = v.Parts.Parts.Any(p =>
            p.Definition.IsStarshipFamily
            && (p.Definition.HasVehicleRole("command")
                || p.Definition.HasVehicleRole("ship_engines")));
        float eyeLocalY = hasSuperHeavy ? CockpitRenderer.AuthoredEyeY
            : isStarship ? 10.64f
            : Mathf.Max(1.2f, (float)(v.VehicleLength / 2.8 * 0.72));
        float cockpitLocalOffsetY = eyeLocalY - CockpitRenderer.AuthoredEyeY;

        if (_cockpitRenderer is { } ckn)
        {
            ckn.Position   = _smoothedOrientation * new Vector3(0f, cockpitLocalOffsetY, 0f);
            ckn.Quaternion = _smoothedOrientation;
        }

        // Derive eye/fwd/up from the SMOOTHED orientation, not the raw sim value.
        // The cockpit mesh is oriented with _smoothedOrientation above; using raw
        // vessel orientation for the eye can put the camera through the dash during
        // abrupt state jumps such as debug orbit -> reentry captures.
        Vector3 eye = _smoothedOrientation * new Vector3(
            0f, eyeLocalY, CockpitRenderer.AuthoredEyeZ);
        Vector3 fwd = (_smoothedOrientation * Vector3.Up).Normalized();
        Vector3 up  = (_smoothedOrientation * Vector3.Forward).Normalized();

        // G-force: push the eye OPPOSITE the net acceleration (into the seat under thrust).
        var uni = bridge.Universe;
        if (uni != null)
        {
            double t = uni.CurrentTime;
            if (_lastT > 0 && t - _lastT > 1e-4)
            {
                var body = uni.GetDominantBody(v.Position);
                var properAccel = v.GetProperAcceleration(body);
                Vector3 target = -ToG(properAccel) / 9.80665f * 0.004f;
                float m = target.Length();
                if (m > 0.015f) target *= 0.015f / m;
                _gTarget = target;
            }
            _lastT = t;
        }
        _gOffset = _gOffset.Lerp(_gTarget, (float)CameraSmoothing.Blend(delta, 6.0));

        // Free-look (recenters when not dragging).
        if (!_dragging)
        {
            float k = (float)CameraSmoothing.Blend(delta, 3.0);
            _lookYaw   = Mathf.Lerp(_lookYaw,   0f, k);
            _lookPitch = Mathf.Lerp(_lookPitch, 0f, k);
        }
        Vector3 right = fwd.Cross(up).Normalized();
        // Rest the gaze slightly down toward the console without letting the
        // dashboard dominate the windshield view.
        Vector3 look  = fwd.Rotated(right, Mathf.DegToRad(-14f + _lookPitch)).Rotated(up, Mathf.DegToRad(_lookYaw));

        camera.Near = CockpitNear;
        camera.Position = eye + _gOffset;
        camera.LookAt(eye + _gOffset + look, up);

        // Interior vibration — reduced multiplier (×0.6 vs old ×1.8) so ascent stays readable.
        // CameraShake also caps rotational throw to ~0.23° (see CameraShake.CockpitRotCap).
        if (!_baseFovCaptured) { _shake.BaseFov = camera.Fov; _baseFovCaptured = true; }
        _shake.Update(delta, v, uni, 40f);
        camera.Translate(_shake.CockpitPositionOffset);
        var rot = _shake.CockpitRotationOffset;
        camera.RotateObjectLocal(Vector3.Right,   rot.X);
        camera.RotateObjectLocal(Vector3.Up,      rot.Y);
        camera.RotateObjectLocal(Vector3.Forward, rot.Z);
        camera.Fov = CockpitFov; // stable IVA optics; no exterior wide-angle distortion
    }

    private void SetCockpitVisible(bool vis)
    {
        if (_cockpitRenderer is { } cockpit
            && GodotObject.IsInstanceValid(cockpit)
            && cockpit.Visible != vis)
            cockpit.Visible = vis;
        // Hide the rocket exterior while inside the cockpit (restore it otherwise).
        if (_exteriorRenderer is { } exterior
            && GodotObject.IsInstanceValid(exterior)
            && exterior.Visible == vis)
            exterior.Visible = !vis;
    }

    /// <summary>
    /// Resolves presentation nodes once they exist and reuses them on subsequent frames.
    /// SimulationBridge creates the active renderer after this controller's _Ready(), so
    /// the lookup remains lazy until dynamic nodes are present. The old StarshipRenderer
    /// name is retained for temporary visual harness compatibility; production uses
    /// ActiveVesselRenderer.
    /// </summary>
    private void ResolvePresentationNodes(double delta = 0.0)
    {
        bool cachedFallback = _exteriorRenderer != null
            && GodotObject.IsInstanceValid(_exteriorRenderer)
            && _exteriorRenderer.Name == "StarshipRenderer";
        bool needsLookup = _camera == null
            || !GodotObject.IsInstanceValid(_camera)
            || _cockpitRenderer == null
            || !GodotObject.IsInstanceValid(_cockpitRenderer)
            || _exteriorRenderer == null
            || !GodotObject.IsInstanceValid(_exteriorRenderer)
            || cachedFallback;
        if (!needsLookup) return;

        if (delta > 0.0)
        {
            _presentationLookupCooldown -= System.Math.Max(0.0, delta);
            if (_presentationLookupCooldown > 0.0) return;
        }

        if (_camera == null || !GodotObject.IsInstanceValid(_camera))
            _camera = GetNodeOrNull<Camera3D>("Camera3D");

        var root = GetTree().Root;
        if (_cockpitRenderer == null || !GodotObject.IsInstanceValid(_cockpitRenderer))
            _cockpitRenderer = root.FindChild("CockpitRenderer", true, false) as Node3D;

        if (_exteriorRenderer == null
            || !GodotObject.IsInstanceValid(_exteriorRenderer)
            || cachedFallback)
        {
            _exteriorRenderer = root.FindChild("ActiveVesselRenderer", true, false) as Node3D
                ?? (cachedFallback
                    ? _exteriorRenderer
                    : root.FindChild("StarshipRenderer", true, false) as Node3D);
        }

        // ActiveVesselRenderer and CockpitRenderer are created lazily by
        // SimulationBridge. Retry while a dynamic scene is incomplete, but never
        // turn a missing-node startup state or legacy harness fallback into a
        // full scene-tree walk on every render frame.
        _presentationLookupCooldown = PresentationLookupRetrySeconds;
    }

    private static Vector3 ToG(Vector3d v) => new((float)v.X, (float)v.Y, (float)v.Z);
    private static Quaternion ToGQuat(Quaterniond q) => new((float)q.X, (float)q.Y, (float)q.Z, (float)q.W);

    private static float CameraFrameBlend(double delta)
        => (float)CameraSmoothing.Blend(delta, 1.0 / CameraFrameTransitionSeconds);

    private static Basis BuildSurfaceFrame(Exosphere.Simulation.CelestialBody body, Vector3d position)
    {
        Vector3d up = (position - body.Position).Normalized;
        Vector3d east = body.GetEastDirection(position);
        if (east.MagnitudeSquared < 1e-12)
        {
            Vector3d reference = System.Math.Abs(up.X) < 0.9
                ? Vector3d.Right : Vector3d.Forward;
            east = reference.Cross(up).Normalized;
        }
        Vector3d south = east.Cross(up).Normalized;
        return new Basis(ToG(east), ToG(up), ToG(south));
    }
}
