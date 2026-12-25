namespace Exosphere.Game;

using Godot;
using Exosphere.Simulation.Math;

// ── Navball / attitude indicator (T7) ───────────────────────────────────────
// A bottom-centre artificial-horizon disc giving manual-flight feedback: pitch
// ladder + roll, a heading tape, and prograde/retrograde/radial markers plus the
// nose/heading reticle. Drawn self-contained (Control + _Draw); instantiated as a
// child of HUDController. Reads ONLY public getters and derives the local frame in
// the HUD layer, so it does not depend on the data-only NavBallController node.
//
// Local reference frame at the vessel (right-handed, body-relative):
//   up    = radial-out (away from the reference body centre)
//   north = component of the body spin axis perpendicular to up
//   east  = north × up
// Attitude is expressed by projecting the vessel nose into this frame.
public partial class AttitudeNavball : Control
{
    private const double RefreshPeriodSeconds = 1.0 / 30.0;
    // Flat instrument ball: two tones and a white horizon, no gloss and no gradient.
    private static readonly Color PanelBg     = InterfaceTheme.PanelDeep;
    private static readonly Color PanelBorder = InterfaceTheme.EdgeStrong;
    private static readonly Color SkyCol      = new(0.13f, 0.29f, 0.47f, 1f);
    private static readonly Color GroundCol   = new(0.24f, 0.17f, 0.11f, 1f);
    private static readonly Color HorizonCol  = InterfaceTheme.Text;
    private static readonly Color HorizonOutline = new(0f, 0f, 0f, 0.72f);
    private static readonly Color LadderCol   = new(0.80f, 0.81f, 0.83f, 0.52f);
    private static readonly Color LadderNear  = new(0.92f, 0.93f, 0.94f, 0.78f);
    private static readonly Color Reticle     = InterfaceTheme.Text;
    private static readonly Color ProgradeCol = InterfaceTheme.Text;
    private static readonly Color RetroCol    = new(0.60f, 0.62f, 0.64f, 1f);
    private static readonly Color RadialCol   = new(0.74f, 0.76f, 0.78f, 1f);
    private static readonly Color LabelDim    = InterfaceTheme.TextMuted;
    private static readonly Color ValueBright = InterfaceTheme.Text;

    private const float Radius = 78f;

    private Font _font = null!;

    // Cached attitude state (computed in _Process, drawn in _Draw).
    private bool   _valid;
    private double _pitchDeg;     // nose elevation above local horizon
    private double _headingDeg;   // compass heading 0..360 (0 = north)
    private double _rollDeg;      // bank angle, +right-wing-down
    private Vector2 _prograde;    // marker offsets in disc space (px), or NaN if behind
    private Vector2 _retrograde;
    private Vector2 _radialOut;
    private bool   _progradeVisible;
    private bool   _radialVisible;
    private Vector2 _normal, _antiNormal, _target, _held;
    private bool   _normalVisible, _antiNormalVisible, _targetVisible, _heldVisible;
    private string _sasLabel = "";
    private bool   _orbitalFrame;
    private static readonly Color NormalCol = new(0.80f, 0.58f, 0.98f, 1f);
    private static readonly Color TargetCol = new(0.98f, 0.45f, 0.82f, 1f);
    private static readonly Color HeldCol   = InterfaceTheme.Warning;
    private double _speed;
    /// <summary>True when HDG is surface-track (velocity), not nose compass.</summary>
    private bool   _headingIsTrack;

    // ── Pitch director (gravity-turn guidance) ────────────────────────────────
    // Guía de actitud para el piloto manual: pitch objetivo que cae de ~90° (vertical en
    // plataforma) a ~0° (horizontal) conforme sube, imitando un gravity turn. Sólo visible
    // durante el ascenso atmosférico. The director suggests a pitch that eases from ~90°
    // (vertical on the pad) to ~0° (horizontal) with altitude, mimicking a gravity turn.
    private bool   _directorVisible;
    private double _targetPitchDeg;
    private double _refreshAccumulator = double.MaxValue;
    private static readonly Color DirectorCol = InterfaceTheme.Warning;

    public override void _Ready()
    {
        _font = InterfaceTheme.MonoFont;
        // Self-anchored CenterBottom; engines + data strip are children with local Position.
        SetAnchorsPreset(LayoutPreset.CenterBottom);
        GrowHorizontal = GrowDirection.Both;
        GrowVertical = GrowDirection.Begin;
        float width = 2 * Radius + 28;
        float height = 2 * Radius + 46;
        CustomMinimumSize = new Vector2(width, height);
        Size = new Vector2(width, height);
        OffsetLeft = -width * 0.5f;
        OffsetRight = width * 0.5f;
        OffsetBottom = -108f;
        OffsetTop = OffsetBottom - height;
        MouseFilter = MouseFilterEnum.Ignore;
        ClipContents = false; // children (engines/strip) sit outside the disc bounds
    }

    /// <summary>Raise/lower the whole attitude cluster above the money band.</summary>
    public void SetClusterBottomOffset(float bottom)
    {
        float height = CustomMinimumSize.Y > 0f ? CustomMinimumSize.Y : (2 * Radius + 46);
        OffsetBottom = bottom;
        OffsetTop = bottom - height;
    }

    /// <summary>Move the complete attitude cluster horizontally for exterior compositions.</summary>
    public void SetClusterHorizontalOffset(float centerOffset)
    {
        float width = CustomMinimumSize.X > 0f ? CustomMinimumSize.X : (2 * Radius + 28);
        OffsetLeft = centerOffset - width * 0.5f;
        OffsetRight = centerOffset + width * 0.5f;
    }

    public override void _Process(double delta)
    {
        _refreshAccumulator += System.Math.Max(0.0, delta);

        var bridge = SimulationBridge.Instance;
        var vessel = bridge?.ActiveVessel;
        var universe = bridge?.Universe;
        if (vessel == null || universe == null || vessel.IsDestroyed)
        {
            if (_valid)
            {
                _valid = false;
                QueueRedraw();
            }
            return;
        }

        if (_refreshAccumulator < RefreshPeriodSeconds) return;
        double refreshDelta = _refreshAccumulator;
        _refreshAccumulator = 0.0;

        var body = universe.GetDominantBody(vessel.Position);

        // ── Local navigation frame at the vessel ──────────────────────────────
        var up = (vessel.Position - body.Position).Normalized;          // radial out
        var spinAxis = body.RotationAxis;                               // the real pole, as the presenter uses
        var north = (spinAxis - up * spinAxis.Dot(up));
        north = north.MagnitudeSquared > 1e-9 ? north.Normalized
                                              : AnyPerpendicular(up);
        var east = north.Cross(up).Normalized;

        // Vessel nose: the +Y axis of the stack points "up" the rocket (see spawn).
        var nose = vessel.Orientation.Rotate(new Vector3d(0, 1, 0)).Normalized;
        var noseRight = vessel.Orientation.Rotate(new Vector3d(1, 0, 0)).Normalized;

        // Pitch: elevation of the nose above the local horizon.
        double sinPitch = System.Math.Clamp(nose.Dot(up), -1.0, 1.0);
        _pitchDeg = System.Math.Asin(sinPitch) * Rad2Deg;

        // Heading: when moving fast enough, use surface velocity projected to horizon
        // (avoids jumps when nose is nearly vertical); otherwise fall back to nose direction.
        var surfVelForHdg = vessel.GetSurfaceVelocity(body);
        double speedForHdg = surfVelForHdg.Magnitude;
        _headingIsTrack = speedForHdg > 5.0;
        var hdgDir = _headingIsTrack
            ? (surfVelForHdg - up * surfVelForHdg.Dot(up))   // surface track on horizon
            : (nose - up * nose.Dot(up));                      // nose compass (fallback)
        if (hdgDir.MagnitudeSquared > 1e-9)
        {
            hdgDir = hdgDir.Normalized;
            double rawHdg = (System.Math.Atan2(hdgDir.Dot(east), hdgDir.Dot(north)) * Rad2Deg + 360.0) % 360.0;
            // Low-pass filter to smooth out numerical jumps; handle 0/360 wrap-around.
            double diff = rawHdg - _headingDeg;
            if (diff > 180) diff -= 360;
            if (diff < -180) diff += 360;
            _headingDeg = (_headingDeg + diff * System.Math.Min(refreshDelta * 8.0, 1.0) + 360.0) % 360.0;
        }

        // Roll: bank of the wings about the nose axis, measured against local up.
        var rightInHoriz = noseRight - nose * noseRight.Dot(nose);
        if (rightInHoriz.MagnitudeSquared > 1e-9)
        {
            rightInHoriz = rightInHoriz.Normalized;
            var levelRight = nose.Cross(up).Normalized;       // wings-level reference
            double cosR = System.Math.Clamp(rightInHoriz.Dot(levelRight), -1.0, 1.0);
            double sinR = rightInHoriz.Dot(up);               // +ve → right wing down
            _rollDeg = System.Math.Atan2(sinR, cosR) * Rad2Deg;
        }

        // ── Velocity markers: surface-relative in the atmosphere, orbital above it
        // (the same switch the SAS hold modes use) ────────────────────────────
        var surfVel = vessel.GetSurfaceVelocity(body);
        _speed = surfVel.Magnitude;
        _orbitalFrame = !Exosphere.Simulation.Flight.SasHold.UsesSurfaceFrame(vessel, body);
        var frameVel = _orbitalFrame ? vessel.Velocity - body.Velocity : surfVel;
        var prograde = frameVel.Magnitude > 0.1 ? frameVel.Normalized : nose;
        var orbitNormal = up.Cross(vessel.Velocity - body.Velocity);
        if (orbitNormal.MagnitudeSquared > 1e-9)
        {
            orbitNormal = orbitNormal.Normalized;
            (_normal, _normalVisible) = ProjectMarker(orbitNormal, nose, noseRight, up);
            (_antiNormal, _antiNormalVisible) = ProjectMarker(-orbitNormal, nose, noseRight, up);
        }
        else _normalVisible = _antiNormalVisible = false;
        var dockingTarget = Exosphere.Simulation.Flight.DockingTargeting.FindNearest(universe, vessel);
        _targetVisible = false;
        if (dockingTarget is { } tgt)
            (_target, _targetVisible) = ProjectMarker(tgt.LineOfSight, nose, noseRight, up);
        var sas = SasModeController.Instance;
        _heldVisible = false;
        _sasLabel = "";
        if (vessel.SASEnabled && sas != null)
        {
            _sasLabel = "SAS " + SasModeController.Label(sas.Mode,
                UserInterfaceSettings.Language == InterfaceLanguage.Spanish);
            if (sas.HeldDirection is { } held)
                (_held, _heldVisible) = ProjectMarker(held, nose, noseRight, up);
        }

        (_prograde, _progradeVisible)   = ProjectMarker(prograde, nose, noseRight, up);
        (_retrograde, _)                = ProjectMarker(-prograde, nose, noseRight, up);
        (_radialOut, _radialVisible)    = ProjectMarker(up, nose, noseRight, up);

        // ── Director de pitch / gravity turn ──────────────────────────────────
        // Perfil simple vs altitud: kick-over corto a 90°, luego cae cuadráticamente hasta
        // ~0° en TurnTopAlt (≈70 km, fin de la atmósfera densa). Es una GUÍA, no autopiloto.
        // Simple altitude profile: short vertical hold at 90°, then a quadratic fall to ~0°
        // by TurnTopAlt (~70 km, top of the dense atmosphere). Guidance only, not autopilot.
        double alt = vessel.GetAltitude(body);
        const double KickAlt    = 1_000.0;    // mantener vertical hasta aquí
        const double TurnTopAlt = 70_000.0;   // pitch objetivo ≈ 0° al alcanzar esta altitud
        double f = System.Math.Clamp((alt - KickAlt) / (TurnTopAlt - KickAlt), 0.0, 1.0);
        _targetPitchDeg = 90.0 * (1.0 - f) * (1.0 - f);   // 90° → 0°, curva suave
        // Sólo mostrar la guía mientras subes por la atmósfera (no en órbita ni reentrada).
        // Only show guidance while climbing through the atmosphere (not in orbit or re-entry).
        var mission = MissionManager.Instance;
        bool ascending = mission?.Phase is MissionPhase.LIFTOFF or MissionPhase.ASCENT_SH
                          or MissionPhase.MAX_Q or MissionPhase.MECO or MissionPhase.SEPARATION
                          or MissionPhase.ASCENT_SHIP;
        _directorVisible = ascending && alt < TurnTopAlt;

        _valid = true;
        QueueRedraw();
    }

    // Projects a world direction onto the navball disc as seen from the nose.
    // The disc plane is spanned by the nose-right axis (screen X) and the nose-up
    // (= up component perpendicular to nose) axis (screen -Y). A marker is "visible"
    // when it points into the forward hemisphere (dot(dir, nose) > 0).
    private (Vector2 offset, bool front) ProjectMarker(
        Vector3d dir, Vector3d nose, Vector3d noseRight, Vector3d up)
    {
        var screenUp = (up - nose * up.Dot(nose));
        screenUp = screenUp.MagnitudeSquared > 1e-9 ? screenUp.Normalized
                                                     : noseRight.Cross(nose).Normalized;
        var screenRight = noseRight - nose * noseRight.Dot(nose);
        screenRight = screenRight.MagnitudeSquared > 1e-9 ? screenRight.Normalized
                                                          : nose.Cross(screenUp).Normalized;

        double fwd = dir.Dot(nose);
        double x = dir.Dot(screenRight);
        double y = dir.Dot(screenUp);
        // Scale so a 90° offset sits near the rim.
        float px = (float)(x) * (Radius - 12f);
        float py = (float)(-y) * (Radius - 12f);
        return (new Vector2(px, py), fwd > 0.0);
    }

    public override void _Draw()
    {
        var center = new Vector2(Size.X * 0.5f, Radius + 8f);

        // Outer bezel.
        DrawCircle(center, Radius + 6f, PanelBg);
        DrawArc(center, Radius + 6f, 0, Mathf.Tau, 48, PanelBorder, 1.2f, true);

        if (!_valid)
        {
            DrawArc(center, Radius, 0, Mathf.Tau, 48, LabelDim, 1f, true);
            return;
        }

        // ── Attitude ball: sky/ground split + pitch ladder, rolled & pitched ──
        float pitchPx = (float)(_pitchDeg / 90.0) * Radius;     // horizon vertical shift
        float roll = (float)(_rollDeg * Mathf.Pi / 180.0);
        DrawAttitudeBall(center, pitchPx, roll);

        // Fixed aircraft reticle (nose marker) — always centre.
        DrawReticle(center);

        // Roll pointer at top of bezel.
        DrawRollPointer(center, roll);

        // Pitch director (gravity-turn target) — drawn on the ladder before the velocity
        // markers so the prograde/nose cues stay on top.
        if (_directorVisible) DrawPitchDirector(center, pitchPx, roll);

        // Velocity / radial markers.
        if (_progradeVisible) DrawProgradeMarker(center + RotateOffset(_prograde, roll), ProgradeCol, true);
        else                  DrawProgradeMarker(center + RotateOffset(_retrograde, roll), RetroCol, false);
        if (_radialVisible)   DrawRadialMarker(center + RotateOffset(_radialOut, roll));
        if (_normalVisible)     DrawNormalMarker(center + RotateOffset(_normal, roll), true);
        if (_antiNormalVisible) DrawNormalMarker(center + RotateOffset(_antiNormal, roll), false);
        if (_targetVisible)     DrawTargetMarker(center + RotateOffset(_target, roll));
        if (_heldVisible)       DrawHeldMarker(center + RotateOffset(_held, roll));

        // Heading tape under the ball + numeric attitude line.
        if (Compact) return;
        DrawHeadingTape(new Vector2(center.X, center.Y + Radius + 14f));
        DrawAttitudeText();
    }

    private void DrawAttitudeBall(Vector2 c, float pitchPx, float roll)
    {
        // Sky and ground are built as polygons CLIPPED to the disc, so the ball is always a
        // clean circle (no square corners). Sky = full disc; ground = the circular segment
        // below the horizon. Godot's immediate _Draw has no clip region, so we clip by hand.
        var dir = new Vector2(Mathf.Sin(roll), -Mathf.Cos(roll)); // "up" on the ball
        var rightv = new Vector2(dir.Y, -dir.X);

        // Horizon line is the chord at signed distance pitchPx (along dir) from the centre.
        float pp = Mathf.Clamp(pitchPx, -Radius, Radius);
        var horizonMid = c - dir * pp;
        float half = Mathf.Sqrt(Mathf.Max(0f, Radius * Radius - pp * pp));
        var i1 = horizonMid - rightv * half;   // chord endpoints on the circle
        var i2 = horizonMid + rightv * half;

        // Base disc = sky. One flat tone: a shaded sphere reads as decoration, and the
        // information here is the horizon line and the ladder, not the material.
        DrawCircle(c, Radius, SkyCol);

        // Ground = circular segment below the horizon, walked around the rim with the chord
        // intersections inserted at the two crossings (perfect clip, handles any roll/pitch).
        var grd = new System.Collections.Generic.List<Vector2>();
        const int N = 48;
        Vector2 prev = c + new Vector2(Radius, 0f);
        bool prevG = (prev - horizonMid).Dot(dir) < 0f;
        for (int i = 1; i <= N; i++)
        {
            float a = i / (float)N * Mathf.Tau;
            var p = c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * Radius;
            bool pG = (p - horizonMid).Dot(dir) < 0f;
            if (prevG) grd.Add(prev);
            if (pG != prevG)
            {
                var mid = (prev + p) * 0.5f;
                grd.Add((i1 - mid).LengthSquared() <= (i2 - mid).LengthSquared() ? i1 : i2);
            }
            prev = p; prevG = pG;
        }
        // Only fill when the ground segment has real area. Near-vertical pitch collapses the
        // chord and leaves near-collinear points → invalid triangulation; skip it then.
        if (grd.Count >= 3 && half > 1.0f && PolygonArea(grd) > 2.0f)
            DrawColoredPolygon(grd.ToArray(), GroundCol);

        // Bezel + horizon chord with dark outline for contrast on either hemisphere.
        DrawArc(c, Radius, 0, Mathf.Tau, 64, PanelBorder, 1.4f, true);
        if (half > 0.5f)
        {
            DrawLine(i1, i2, HorizonOutline, 3.2f, true);
            DrawLine(i1, i2, HorizonCol, 1.7f, true);
        }

        // Pitch ladder: dense near the horizon (±10/20), then 30/45/60.
        int[] ladder = { -60, -45, -30, -20, -10, 10, 20, 30, 45, 60 };
        foreach (int deg in ladder)
        {
            float off = (float)(deg / 90.0) * Radius;
            var lineMid = horizonMid + dir * off;
            bool near = System.Math.Abs(deg) <= 20;
            float halfLen = near ? 22f : (System.Math.Abs(deg) % 30 == 0 ? 26f : 14f);
            if ((lineMid - c).Length() > Radius - 6f) continue;
            DrawLine(lineMid - rightv * halfLen, lineMid + rightv * halfLen,
                near ? LadderNear : LadderCol, near ? 1.35f : 1.1f, true);
        }
    }

    private void DrawReticle(Vector2 c)
    {
        DrawLine(c + new Vector2(-22, 0), c + new Vector2(-8, 0), Reticle, 2.2f, true);
        DrawLine(c + new Vector2(8, 0),   c + new Vector2(22, 0), Reticle, 2.2f, true);
        DrawLine(c + new Vector2(0, -8),  c + new Vector2(0, -2), Reticle, 2.2f, true);
        DrawCircle(c, 2.4f, Reticle);
    }

    private void DrawRollPointer(Vector2 c, float roll)
    {
        // Bank-angle scale arc at the top; denser ticks near wings-level.
        for (int deg = -60; deg <= 60; deg += 15)
        {
            float a = -Mathf.Pi / 2f + deg * Mathf.Pi / 180f;
            var p = c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * (Radius + 1.5f);
            float tickR = deg == 0 ? 2.4f : (deg % 30 == 0 ? 1.8f : 1.2f);
            DrawCircle(p, tickR, deg == 0 ? Reticle : LabelDim);
        }
        // Moving roll indicator — larger, outlined apex toward centre.
        var radial = new Vector2(Mathf.Sin(roll), -Mathf.Cos(roll));
        var across = new Vector2(radial.Y, -radial.X);
        var top  = c + radial * (Radius + 1f);
        var tl   = top + across * 7f;
        var tr   = top - across * 7f;
        var apex = top - radial * 12f;
        DrawColoredPolygon(new[] { tl, tr, apex }, HorizonOutline);
        DrawColoredPolygon(new[] {
            tl - across * 1.2f, tr + across * 1.2f, apex + radial * 1.5f
        }, Reticle);
    }

    private void DrawProgradeMarker(Vector2 p, Color col, bool prograde)
    {
        DrawArc(p, 6f, 0, Mathf.Tau, 16, col, 1.6f, true);
        DrawLine(p + new Vector2(-9, 0), p + new Vector2(-6, 0), col, 1.6f, true);
        DrawLine(p + new Vector2(6, 0),  p + new Vector2(9, 0),  col, 1.6f, true);
        DrawLine(p + new Vector2(0, -9), p + new Vector2(0, -6), col, 1.6f, true);
        DrawCircle(p, 1.4f, col);
        if (!prograde)
            DrawLine(p + new Vector2(0, 6), p + new Vector2(0, 9), col, 1.6f, true);
    }

    /// <summary>Orbit normal: a triangle pointing up (normal) or down (anti-normal).</summary>
    private void DrawNormalMarker(Vector2 p, bool normal)
    {
        float s = normal ? -1f : 1f;
        DrawPolyline(new[] { p + new Vector2(0, 7f * s), p + new Vector2(-6f, -4f * s),
            p + new Vector2(6f, -4f * s), p + new Vector2(0, 7f * s) }, NormalCol, 1.5f, true);
    }

    private void DrawTargetMarker(Vector2 p)
    {
        DrawArc(p, 7f, 0, Mathf.Tau, 16, TargetCol, 1.6f, true);
        DrawCircle(p, 2f, TargetCol);
    }

    /// <summary>Where the SAS hold mode is pointing the nose.</summary>
    private void DrawHeldMarker(Vector2 p)
    {
        DrawPolyline(new[] { p + new Vector2(0, -9), p + new Vector2(9, 0), p + new Vector2(0, 9),
            p + new Vector2(-9, 0), p + new Vector2(0, -9) }, HeldCol, 1.8f, true);
    }

    private void DrawRadialMarker(Vector2 p)
    {
        DrawArc(p, 4.5f, 0, Mathf.Tau, 12, RadialCol, 1.4f, true);
        DrawCircle(p, 1.2f, RadialCol);
    }

    // Director de pitch: una barra ámbar con dos cuñas en la posición del pitch objetivo
    // sobre la escalera (se mueve con horizonte y roll igual que los ticks). Llevar la
    // retícula (morro) hasta la barra ejecuta el gravity turn sugerido.
    // Pitch director: an amber bar with two chevrons at the target pitch on the ladder
    // (moves with horizon and roll like the ticks). Flying the nose reticle onto the bar
    // executes the suggested gravity turn.
    private void DrawPitchDirector(Vector2 c, float pitchPx, float roll)
    {
        var dir    = new Vector2(Mathf.Sin(roll), -Mathf.Cos(roll));   // "up" on the ball
        var rightv = new Vector2(dir.Y, -dir.X);
        float pp = Mathf.Clamp(pitchPx, -Radius, Radius);
        var horizonMid = c - dir * pp;

        float off = (float)(_targetPitchDeg / 90.0) * Radius;
        var p = horizonMid + dir * off;
        if ((p - c).Length() > Radius - 4f) return;   // fuera del disco / off the disc

        const float halfLen = 22f, gap = 7f;
        DrawLine(p - rightv * halfLen, p - rightv * gap, DirectorCol, 2.2f, true);
        DrawLine(p + rightv * gap, p + rightv * halfLen, DirectorCol, 2.2f, true);
        // Cuñas que apuntan hacia la barra (señal de "vuela el morro aquí").
        DrawLine(p - rightv * gap, p - rightv * gap - dir * 5f, DirectorCol, 2.2f, true);
        DrawLine(p + rightv * gap, p + rightv * gap - dir * 5f, DirectorCol, 2.2f, true);
    }

    private void DrawHeadingTape(Vector2 top)
    {
        float w = Radius * 2f;
        var rect = new Rect2(top.X - w / 2f, top.Y, w, 16f);
        DrawRect(rect, InterfaceTheme.PanelDeep, true);
        DrawRect(rect, PanelBorder, false, 1f);

        // Tick every 30°, centred on current heading.
        float pxPerDeg = w / 120f;     // show ±60° window
        for (int d = -60; d <= 60; d += 30)
        {
            double tickHdg = _headingDeg + d;
            float x = top.X + d * pxPerDeg;
            string lbl = CompassLabel(((tickHdg % 360) + 360) % 360);
            var sz = _font.GetStringSize(lbl, HorizontalAlignment.Center, -1, 11);
            DrawString(_font, new Vector2(x - sz.X / 2f, top.Y + 12f), lbl,
                HorizontalAlignment.Left, -1, 11, LabelDim);
        }
        // Centre pointer.
        DrawLine(new Vector2(top.X, top.Y), new Vector2(top.X, top.Y + 16f), Reticle, 1.4f, true);
    }

    /// <summary>
    /// Set while the ball sits scaled down in the broadcast band, where its tape and captions
    /// would land below a readable size. The HUD panels carry those numbers.
    /// </summary>
    public bool Compact { get; set; }

    private void DrawAttitudeText()
    {
        // TRK = surface track when moving; HDG = nose compass on the pad / hover.
        string hdgTag = _headingIsTrack ? "TRK" : "HDG";
        string line = $"PCH {_pitchDeg,4:F0}°   {hdgTag} {_headingDeg,3:F0}°   RLL {_rollDeg,4:F0}°";
        var sz = _font.GetStringSize(line, HorizontalAlignment.Center, -1, 11);
        DrawString(_font, new Vector2(Size.X / 2f - sz.X / 2f, Size.Y - 4f), line,
            HorizontalAlignment.Left, -1, 11, ValueBright);

        // SAS hold mode and velocity frame, above the ball.
        if (_sasLabel.Length > 0)
        {
            string sasLine = _sasLabel + (_orbitalFrame ? "  · ORB" : "  · SRF");
            var ssz = _font.GetStringSize(sasLine, HorizontalAlignment.Center, -1, 11);
            DrawString(_font, new Vector2(Size.X / 2f - ssz.X / 2f, 0f), sasLine,
                HorizontalAlignment.Left, -1, 11, HeldCol);
        }

        // Pitch objetivo del director, justo encima de la línea de actitud (sólo en ascenso).
        // Director target pitch, just above the attitude line (ascent only).
        if (_directorVisible)
        {
            string tgt = $"TARGET PITCH {_targetPitchDeg,3:F0}°";
            var tsz = _font.GetStringSize(tgt, HorizontalAlignment.Center, -1, 11);
            DrawString(_font, new Vector2(Size.X / 2f - tsz.X / 2f, Size.Y - 17f), tgt,
                HorizontalAlignment.Left, -1, 11, DirectorCol);
        }
    }

    // Shoelace area (absolute) — used to reject degenerate ground polygons.
    private static float PolygonArea(System.Collections.Generic.List<Vector2> pts)
    {
        float a = 0f;
        for (int i = 0, n = pts.Count; i < n; i++)
        {
            var p = pts[i];
            var q = pts[(i + 1) % n];
            a += p.X * q.Y - q.X * p.Y;
        }
        return Mathf.Abs(a) * 0.5f;
    }

    // Markers are computed in the un-rolled disc frame; rotate them with the ball.
    private static Vector2 RotateOffset(Vector2 v, float roll)
    {
        float cs = Mathf.Cos(roll), sn = Mathf.Sin(roll);
        return new Vector2(v.X * cs - v.Y * sn, v.X * sn + v.Y * cs);
    }

    private static string CompassLabel(double hdg)
    {
        int h = (int)System.Math.Round(hdg / 30.0) * 30 % 360;
        return h switch
        {
            0   => "N", 90  => "E", 180 => "S", 270 => "W",
            _   => $"{h:000}",
        };
    }

    private static Vector3d AnyPerpendicular(Vector3d v)
    {
        var t = System.Math.Abs(v.X) < 0.9 ? new Vector3d(1, 0, 0) : new Vector3d(0, 0, 1);
        return v.Cross(t).Normalized;
    }

    private const double Rad2Deg = 180.0 / System.Math.PI;
}
