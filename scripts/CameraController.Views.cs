namespace Exosphere.Game;

using Godot;
using Exosphere.Simulation;
using Exosphere.Simulation.Flight;
using Exosphere.Simulation.Visual;

/// <summary>What the player is looking through.</summary>
public enum CameraView { Chase, Ground, Onboard, Cockpit }

/// <summary>
/// Broadcast views: a tracking camera on the ground beside the launch site, a camera on the hull and
/// an automatic director that cuts between them. They only read the flight.
/// </summary>
public partial class CameraController
{
    private const float GroundOffsetM = 1_900f;
    private const float GroundFill = 0.34f;
    private const float OnboardFov = 72f;
    private const float OnboardNear = 0.05f;
    // Bearings from the pad that keep the tower beside the vehicle instead of in front of it.
    private static readonly float[] GroundBearings = { 18f, 42f, 138f, 162f, 205f, 222f, 318f, 338f };

    public CameraView View { get; private set; } = CameraView.Chase;
    /// <summary>True while the view is chosen for the player.</summary>
    public bool DirectorActive { get; private set; }
    /// <summary>Counts cuts and view changes, for the on-screen caption.</summary>
    public int ViewChanges { get; private set; }

    private float _groundBearing, _groundZoom = 1f, _groundFov, _mountAngle;
    private Vector3 _groundAim;
    private bool _cut, _viewFresh = true, _mountHasBooster, _directorOffered;
    private double _shotSeconds, _stagingSeconds = double.PositiveInfinity, _operatorTime;

    private void SetView(CameraView view)
    {
        if (view != View) ViewChanges++;
        View = view;
        _viewFresh = true;
        _shotSeconds = 0.0;
        _hasSmoothedFrame = false;
        _cut = true;
        _cockpit = view == CameraView.Cockpit;
        // Everything outside the cabin is an exterior camera for the rest of the game.
        if (Mode == CameraMode.Cockpit || view is CameraView.Ground or CameraView.Onboard)
            Mode = CameraMode.Chase;
    }

    /// <summary>Capture harnesses and payload views own the chase camera outright.</summary>
    private void TakeChase()
    {
        DirectorActive = false;
        SetView(CameraView.Chase);
    }

    /// <summary>[C]: chase, ground, hull, cabin, director.</summary>
    private void CycleView()
    {
        if (DirectorActive)
        {
            DirectorActive = false;
            ViewChanges++;
            FrameChase();
            return;
        }
        switch (View)
        {
            case CameraView.Chase when GroundRangeM() is { } range && BroadcastCamera.GroundShotAvailable(range):
                SetView(CameraView.Ground);
                break;
            case CameraView.Chase or CameraView.Ground:
                SetView(CameraView.Onboard);
                break;
            case CameraView.Onboard:
                SetView(CameraView.Cockpit);
                break;
            default:
                FrameChase();
                DirectorActive = true;
                ViewChanges++;
                break;
        }
    }

    /// <summary>Name and one line about the current view, in the player's language.</summary>
    public (string Title, string Detail) Describe()
    {
        bool es = UserInterfaceSettings.Language == InterfaceLanguage.Spanish;
        string T(string english, string spanish) => es ? spanish : english;
        string auto = DirectorActive
            ? T("Automatic direction. C takes the camera", "Dirección automática. C toma la cámara") : "";
        return View switch
        {
            CameraView.Ground => (T("Ground camera", "Cámara en tierra"), DirectorActive ? auto
                : T("Beside the launch site. Drag to move, scroll to zoom",
                    "Junto a la plataforma. Arrastra para moverla, rueda para el zoom")),
            CameraView.Onboard => (T("Hull camera", "Cámara en el casco"), DirectorActive ? auto
                : T("Looking down the vehicle. Drag to look around", "Mira hacia los motores. Arrastra para mirar")),
            CameraView.Cockpit => (T("Cabin", "Cabina"), T("Drag to look around", "Arrastra para mirar")),
            _ => (T("Chase camera", "Cámara de seguimiento"), DirectorActive ? auto
                : T("Drag to orbit, scroll to zoom", "Arrastra para girar, rueda para el zoom")),
        };
    }

    private void FrameChase()
    {
        SetView(CameraView.Chase);
        _externalLookAtY = null;
        _externalTargetOffsetMetres = null;
        _presentationTargetVessel = null;
        _presentationTargetNode = null;
        _presentationDistanceTarget = null;
        _externalFov = _gameplayFov;
        _yaw = 28f;
        _pitch = 10f;
        _allowCloseExternalFrame = false;
        var vessel = SimulationBridge.Instance?.ActiveVessel;
        _distance = vessel == null ? 80f : 1.35f * (float)VehicleCameraFraming.MinimumOrbitDistance(
            vessel.VehicleLength, vessel.MaximumDiameter, _externalFov);
    }

    private void SettleCut()
    {
        _cut = false;
        if (_floatingOrigin == null || !IsInstanceValid(_floatingOrigin))
            _floatingOrigin = GetTree().Root.FindChild("FloatingOrigin", true, false) as FloatingOrigin;
        _floatingOrigin?.FollowCameraCut();
    }

    private double? GroundRangeM() =>
        LaunchPadController.Instance is { } pad && IsInstanceValid(pad)
            && SimulationBridge.Instance?.ActiveVessel is { } vessel && vessel.ReferenceBodyId == "earth"
            ? pad.GlobalPosition.Length() * (double)MetresPerRenderUnit : null;

    private void UpdateDirector(double delta, SimulationBridge? bridge, bool staged)
    {
        _shotSeconds += System.Math.Max(0.0, delta);
        _stagingSeconds = staged ? 0.0 : _stagingSeconds + System.Math.Max(0.0, delta);
        if (bridge?.ActiveVessel is not { } vessel) return;
        // Flights the player watches rather than flies open with the director.
        if (!_directorOffered)
        {
            _directorOffered = true;
            DirectorActive = VisualPreset == null && !_cameraUserAdjusted && View == CameraView.Chase
                && (bridge.IsGuidedStarshipExploration
                    || bridge.ActiveFlightProfileId == Flight15Mission.CatchProfileId);
        }
        if (!DirectorActive || _liftoffWideHold || View == CameraView.Cockpit) return;
        var body = bridge.Universe.GetDominantBody(vessel.Position);
        if (body == null) return;
        var up = (vessel.Position - body.Position).Normalized;
        var current = View switch
        {
            CameraView.Ground => BroadcastShot.Ground,
            CameraView.Onboard => BroadcastShot.Onboard,
            _ => BroadcastShot.Chase,
        };
        var next = BroadcastCamera.Direct(current, _shotSeconds, new BroadcastSituation(
            vessel.GetAltitude(body), vessel.GetSurfaceVelocity(body).Dot(up),
            GroundRangeM() ?? double.PositiveInfinity, _stagingSeconds,
            bridge.Flight14Preview?.Run.PayloadController.Phase == Flight14PayloadPhase.Deploying));
        if (next == current) return;
        if (next == BroadcastShot.Chase) FrameChase();
        else SetView(next == BroadcastShot.Ground ? CameraView.Ground : CameraView.Onboard);
    }

    /// <summary>Drives the ground and hull cameras. False hands the frame to the chase camera.</summary>
    private bool DriveBroadcastView(double delta, SimulationBridge? bridge, Camera3D camera)
    {
        if (View == CameraView.Chase || bridge?.ActiveVessel is not { } vessel) return false;
        if (View == CameraView.Onboard)
        {
            DriveOnboard(delta, bridge, vessel, camera);
            return true;
        }
        if (GroundRangeM() is { } range && BroadcastCamera.GroundShotAvailable(range))
        {
            DriveGround(delta, bridge, vessel, camera);
            return true;
        }
        FrameChase();
        return false;
    }

    private void DriveGround(double delta, SimulationBridge bridge, Vessel vessel, Camera3D camera)
    {
        var site = LaunchPadController.Instance!.GlobalTransform;
        if (_viewFresh)
        {
            _groundZoom = 1f;
            _groundBearing = PickGroundBearing(site.Basis.Inverse() * SunDirection(bridge, vessel));
        }
        float bearing = Mathf.DegToRad(_groundBearing);
        float height = Mathf.Lerp(14f, 260f, Mathf.Clamp(_pitch / 89f, 0f, 1f) * (DirectorActive ? 0f : 1f));
        Vector3 eye = site * (new Vector3(Mathf.Sin(bearing) * GroundOffsetM, height,
            Mathf.Cos(bearing) * GroundOffsetM) / MetresPerRenderUnit);
        // Aim a little below the middle of the vehicle, so the flame belongs to the picture.
        float length = (float)(vessel.VehicleLength / MetresPerRenderUnit);
        bool lit = vessel.Throttle > 0.02 && vessel.HasActiveEngineParts;
        Vector3 target = ToGQuat(vessel.Orientation) * (Vector3.Up * length * (lit ? 0.28f : 0.45f));
        Vector3 toTarget = target - eye;
        float range = toTarget.Length();
        Vector3 aim = toTarget / range;
        // Hold some of the length in reserve end on, so the plume still fits.
        double apparent = System.Math.Max(0.45 * vessel.VehicleLength, BroadcastCamera.ApparentLengthM(
            vessel.VehicleLength, vessel.MaximumDiameter, (ToGQuat(vessel.Orientation) * Vector3.Up).Dot(aim)));
        float fov = (float)BroadcastCamera.TelephotoFov(range * MetresPerRenderUnit, apparent,
            GroundFill * _groundZoom);
        if (_viewFresh)
        {
            _groundAim = aim;
            _groundFov = fov;
            _viewFresh = false;
        }
        // An operator follows the vehicle a moment late and never quite steadily.
        _groundAim = _groundAim.Lerp(aim, (float)CameraSmoothing.Blend(delta, 9.0)).Normalized();
        _groundFov = Mathf.Lerp(_groundFov, fov, (float)CameraSmoothing.Blend(delta, 2.5));
        _operatorTime += System.Math.Max(0.0, delta);
        float sway = UserInterfaceSettings.ReducedMotion ? 0f : Mathf.DegToRad(_groundFov) * 0.010f;
        camera.Near = (float)VehicleCameraFraming.ExternalNearPlane(range, _externalNear);
        camera.GlobalPosition = eye;
        camera.LookAt(eye + _groundAim, site.Basis.Y);
        camera.RotateObjectLocal(Vector3.Right, sway * Wander(0.9f, 1.7f, 11f));
        camera.RotateObjectLocal(Vector3.Up, sway * Wander(0.7f, 1.9f, 37f));
        camera.Fov = _groundFov;
    }

    private float Wander(float slow, float fast, float phase) =>
        (float)(0.7 * CameraSmoothing.Oscillator(_operatorTime, slow, phase)
            + 0.3 * CameraSmoothing.Oscillator(_operatorTime, fast * 2.0, phase * 1.7));

    private static float PickGroundBearing(Vector3 localSun)
    {
        float best = GroundBearings[0], bestScore = float.NegativeInfinity;
        foreach (float bearing in GroundBearings)
        {
            var side = new Vector2(Mathf.Sin(Mathf.DegToRad(bearing)), Mathf.Cos(Mathf.DegToRad(bearing)));
            // The lit side of the vehicle, preferably from inland (west of the pad).
            float score = side.Dot(new Vector2(localSun.X, localSun.Z).Normalized()) - 0.35f * side.X;
            if (score <= bestScore) continue;
            best = bearing;
            bestScore = score;
        }
        return best;
    }

    private void DriveOnboard(double delta, SimulationBridge bridge, Vessel vessel, Camera3D camera)
    {
        bool starship = vessel.Parts.Parts.Any(p => p.Definition.IsStarshipFamily);
        bool booster = starship && vessel.Parts.Parts.Any(p =>
            p.Definition.IsStarshipFamily && p.Definition.HasVehicleRole("booster"));
        var attitude = ToGQuat(vessel.Orientation);
        Vector3 axis = attitude * Vector3.Up;
        if (_viewFresh || booster != _mountHasBooster)
        {
            _mountAngle = PickMountAngle(bridge, vessel, attitude, starship, booster);
            _mountHasBooster = booster;
            _viewFresh = false;
            _lookYaw = _lookPitch = 0f;
        }
        float length = (float)(vessel.VehicleLength / MetresPerRenderUnit);
        float radius = (float)(vessel.MaximumDiameter / (2.0 * MetresPerRenderUnit));
        float station = booster ? Mathf.Min(26.2f, length * 0.9f) : starship ? length * 0.80f : length * 0.72f;
        Vector3 radial = attitude * new Vector3(Mathf.Cos(_mountAngle), 0f, Mathf.Sin(_mountAngle));
        Vector3 eye = axis * station + radial * (radius + Mathf.Max(0.16f, radius * 0.42f));
        if (!_dragging)
        {
            float k = (float)CameraSmoothing.Blend(delta, 1.5);
            _lookYaw = Mathf.Lerp(_lookYaw, 0f, k);
            _lookPitch = Mathf.Lerp(_lookPitch, 0f, k);
        }
        // Down the hull towards the engines, tilted out enough to hold the horizon.
        Vector3 right = (-axis).Cross(radial).Normalized();
        Vector3 look = (-axis).Rotated(right, Mathf.DegToRad(8f + _lookPitch))
            .Rotated(radial, Mathf.DegToRad(_lookYaw));
        camera.Near = OnboardNear;
        camera.GlobalPosition = eye;
        camera.LookAt(eye + look, radial);
        _shake.Update(delta, vessel, bridge.Universe, 60f);
        camera.Translate(_shake.PositionOffset * 0.05f);
        camera.RotateObjectLocal(Vector3.Right, _shake.RotationOffset.X * 3f);
        camera.RotateObjectLocal(Vector3.Up, _shake.RotationOffset.Y * 3f);
        camera.RotateObjectLocal(Vector3.Forward, _shake.RotationOffset.Z * 3f);
        camera.Fov = OnboardFov;
    }

    /// <summary>
    /// The mount with the horizon the right way up once the vehicle has pitched over, and the
    /// sunlit one while it still climbs. Ship keeps its aft flap in the picture.
    /// </summary>
    private static float PickMountAngle(SimulationBridge bridge, Vessel vessel, Quaternion attitude,
        bool starship, bool booster)
    {
        var body = bridge.Universe.GetDominantBody(vessel.Position);
        Vector3 up = body == null ? Vector3.Up : ToG((vessel.Position - body.Position).Normalized);
        Vector3 sun = SunDirection(bridge, vessel);
        float upright = Mathf.Abs((attitude * Vector3.Up).Dot(up));
        float[] degrees = starship && !booster ? [118f, 242f] : [45f, 90f, 210f, 330f];
        float best = degrees[0], bestScore = float.NegativeInfinity;
        foreach (float angle in degrees)
        {
            float a = Mathf.DegToRad(angle);
            Vector3 radial = attitude * new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
            float score = radial.Dot(up) * 2f * (1f - upright) + radial.Dot(sun) * 0.6f;
            if (score <= bestScore) continue;
            best = angle;
            bestScore = score;
        }
        return Mathf.DegToRad(best);
    }

    private static Vector3 SunDirection(SimulationBridge bridge, Vessel vessel)
    {
        var body = bridge.Universe.GetDominantBody(vessel.Position);
        var sun = bridge.Universe.GetBody("sun");
        if (body == null || sun == null) return Vector3.Up;
        var physical = (sun.Position - vessel.Position).Normalized;
        return ToG(SunController.Instance?.GetVisualSunDirection(body, vessel.Position, physical) ?? physical);
    }
}
