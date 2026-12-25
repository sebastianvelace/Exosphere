namespace Exosphere.Game;

using Godot;
using Exosphere.Simulation.Presentation;

/// <summary>
/// Drives the three cockpit display screens (Screen0 centre / Screen1 left / Screen2 right,
/// created by <see cref="CockpitRenderer"/>) with live telemetry. Each screen is a SubViewport
/// rendering a 2D dashboard, wired onto the screen mesh as an unshaded emissive texture.
/// </summary>
public partial class CockpitInstruments : Node
{
    private readonly SubViewport[] _vp   = new SubViewport[3];
    private readonly ScreenPanel[] _pan  = new ScreenPanel[3];
    private const double CockpitRefreshHz = 30.0;
    private const double CockpitRefreshPeriod = 1.0 / CockpitRefreshHz;
    private bool _wired;
    private const double WireRetryPeriodSeconds = 0.5;
    private double _wireRetrySeconds;
    private bool _cockpitRenderingActive;
    private double _refreshAccumulator;

    public override void _Ready()
    {
        for (int i = 0; i < 3; i++)
        {
            var vp = new SubViewport
            {
                Size = new Vector2I(512, 512),
                RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled,
                TransparentBg = false,
            };
            var p = new ScreenPanel { Which = i };
            p.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            p.CustomMinimumSize = new Vector2(512, 512);
            vp.AddChild(p);
            AddChild(vp);
            _vp[i] = vp; _pan[i] = p;
        }

        // The screen textures remain allocated and wired while the cockpit is hidden,
        // but their render targets do not need a frame every tick. Cockpit presentation
        // is refreshed at 30 Hz with UpdateMode.Once; physics and HUD snapshots continue
        // at their normal cadence.
        SetViewportUpdateMode(active: false);
        GD.Print("PERF_COCKPIT stage=created viewports=3 size=512x512 update=disabled refreshHz=30");
    }

    public override void _Process(double delta)
    {
        bool cockpitActive = CameraController.Instance?.IsCockpitView == true;
        if (cockpitActive != _cockpitRenderingActive)
        {
            _cockpitRenderingActive = cockpitActive;
            SetViewportUpdateMode(cockpitActive);
            GD.Print($"PERF_COCKPIT stage=update_mode cockpit={cockpitActive.ToString().ToLowerInvariant()} " +
                     $"viewports=3 mode={(cockpitActive ? "once" : "disabled")} refreshHz=30");
        }

        if (_cockpitRenderingActive)
        {
            _refreshAccumulator += delta;
            if (_refreshAccumulator >= CockpitRefreshPeriod)
            {
                _refreshAccumulator %= CockpitRefreshPeriod;
                for (int i = 0; i < 3; i++)
                {
                    _pan[i].QueueRedraw();
                    _vp[i].RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
                }
            }
        }

        if (_wired) return;
        // The screens belong to the cockpit mesh, which may not exist (exterior-only craft);
        // retry the recursive tree search at a slow cadence, not every frame.
        _wireRetrySeconds -= delta;
        if (_wireRetrySeconds > 0.0) return;
        _wireRetrySeconds = WireRetryPeriodSeconds;

        bool all = true;
        for (int i = 0; i < 3; i++)
        {
            if (GetTree().Root.FindChild($"Screen{i}", true, false) is not MeshInstance3D screen) { all = false; continue; }
            var tex = _vp[i].GetTexture();
            var mat = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                AlbedoTexture = tex,
                EmissionEnabled = true,
                EmissionTexture = tex,
                EmissionEnergyMultiplier = 1.15f,
                TextureFilter = BaseMaterial3D.TextureFilterEnum.Linear,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled,
                DisableReceiveShadows = true,
                NoDepthTest = true,
            };
            screen.SetSurfaceOverrideMaterial(0, mat);
        }
        if (all) _wired = true;
    }

    private void SetViewportUpdateMode(bool active)
    {
        var mode = SubViewport.UpdateMode.Disabled;
        _refreshAccumulator = active ? CockpitRefreshPeriod : 0.0;
        for (int i = 0; i < _vp.Length; i++)
            if (_vp[i] != null)
                _vp[i].RenderTargetUpdateMode = mode;
    }
}

/// <summary>
/// One cockpit screen's 2D content (Which: 0 primary flight, 1 orbit, 2 propulsion and entry). Same
/// tokens as the exterior HUD: flat near-black, hairline rules, condensed labels, monospaced numbers.
/// Drawn on a 768×512 page, the shape of the display; the square render target stretches back to it.
/// </summary>
public partial class ScreenPanel : Control
{
    public int Which;

    private const float PageWidth = 768f, PageHeight = 512f;
    private static readonly Vector2 PageScale = new(512f / PageWidth, 1f);
    private static readonly Color Bg    = new(0.012f, 0.013f, 0.016f);
    private static readonly Color Rule  = InterfaceTheme.Edge;
    private static readonly Color White = InterfaceTheme.Text;
    private static readonly Color Dim   = InterfaceTheme.TextMuted;
    private static readonly Color Amber = InterfaceTheme.Warning;
    private static readonly Color Alert = InterfaceTheme.Alert;
    private static readonly Color Path  = new(0.47f, 0.78f, 0.96f);
    // The one instrument where blue over brown is the reading itself.
    private static readonly Color Sky    = new(0.10f, 0.27f, 0.46f);
    private static readonly Color Ground = new(0.25f, 0.17f, 0.10f);
    private Font _font = null!;
    private Font _labelFont = null!;

    public override void _Ready()
    {
        _font = InterfaceTheme.MonoFont;
        _labelFont = InterfaceTheme.LabelFont;
    }

    public override void _Draw()
    {
        DrawSetTransform(Vector2.Zero, 0f, PageScale);
        DrawRect(new Rect2(0, 0, PageWidth, PageHeight), Bg);
        var snapshot = HUDController.LatestSnapshot;
        if (snapshot == null)
        {
            Text(PageWidth / 2f, 264, HudText.Get("NO SIGNAL"), Dim, 30, HorizontalAlignment.Center);
            return;
        }
        switch (Which)
        {
            case 0: DrawPrimary(snapshot); break;
            case 1: DrawOrbit(snapshot); break;
            default: DrawPropulsion(snapshot); break;
        }
    }

    private void DrawPrimary(FlightHudSnapshot s)
    {
        var centre = new Vector2(PageWidth / 2f, 212f);
        DrawAttitude(centre, 164f, s);
        Label(28, 118, "SPEED");
        Text(28, 178, $"{s.SurfaceSpeedMps * 3.6:N0}", White, 50);
        Label(28, 210, "KM/H");
        Label(28, 282, "MACH");
        Text(28, 324, Number(s.MachNumber, s.MachNumber >= 10.0 ? "F1" : "F2"), White, 34);
        float right = PageWidth - 28f;
        bool high = s.AltitudeM >= 1000.0;
        Label(right, 118, "ALTITUDE", HorizontalAlignment.Right);
        Text(right, 178, high ? $"{s.AltitudeM / 1000.0:N1}" : $"{s.AltitudeM:N0}", White, 50, HorizontalAlignment.Right);
        Label(right, 210, high ? "KM" : "M", HorizontalAlignment.Right);
        Label(right, 282, "VERTICAL M/S", HorizontalAlignment.Right);
        Text(right, 324, $"{s.VerticalSpeedMps:+0;−0;0}", White, 34, HorizontalAlignment.Right);

        DrawRect(new Rect2(28, 404, PageWidth - 56, 1), Rule);
        Column(28, "PITCH", Degrees(s.VehiclePitchDeg, true), White);
        Column(214, "HEADING", Degrees(s.HeadingDeg, false), White);
        Column(400, "AOA", Degrees(s.AngleOfAttackDeg, false), White);
        Column(586, "LOAD", Number(s.ProperAccelerationG, "F2") + " g", s.ProperAccelerationG > 4.0 ? Amber : White);
    }

    private void Column(float x, string label, string value, Color color)
    {
        Label(x, 440, label);
        Text(x, 482, value, color, 32);
    }

    /// <summary>Horizon seen past a fixed nose mark: pitch slides the ladder and bank turns it.</summary>
    private void DrawAttitude(Vector2 centre, float radius, FlightHudSnapshot s)
    {
        double pitch = s.VehiclePitchDeg;
        DrawCircle(centre, radius, Sky);
        if (!double.IsFinite(pitch))
        {
            DrawCircle(centre, radius, InterfaceTheme.Track);
            Text(centre.X, centre.Y + 8, HudText.Get("NO ATTITUDE"), Dim, 22, HorizontalAlignment.Center);
            return;
        }
        float bank = double.IsFinite(s.AerodynamicBankDeg) ? Mathf.DegToRad((float)-s.AerodynamicBankDeg) : 0f;
        var along = new Vector2(Mathf.Cos(bank), Mathf.Sin(bank));
        var down = new Vector2(-along.Y, along.X);
        const float perDegree = 3.4f;
        float drop = Mathf.Clamp((float)pitch * perDegree, -radius, radius);
        // Ground: the part of the disc below the horizon chord.
        if (drop < radius - 0.5f)
        {
            var segment = new Vector2[41];
            float half = Mathf.Acos(Mathf.Clamp(drop / radius, -1f, 1f));
            for (int i = 0; i < segment.Length; i++)
            {
                float a = Mathf.Lerp(-half, half, i / (float)(segment.Length - 1));
                segment[i] = centre + (down * Mathf.Cos(a) + along * Mathf.Sin(a)) * radius;
            }
            DrawColoredPolygon(segment, Ground);
        }
        for (int mark = -90; mark <= 90; mark += 10)
        {
            float offset = ((float)pitch - mark) * perDegree;
            if (Mathf.Abs(offset) > radius * 0.86f) continue;
            float limit = Mathf.Sqrt(radius * radius - offset * offset);
            float half = mark == 0 ? limit : Mathf.Min(limit, mark % 30 == 0 ? 54f : 28f);
            var at = centre + down * offset;
            DrawLine(at - along * half, at + along * half, new Color(1, 1, 1, mark == 0 ? 0.95f : 0.55f),
                mark == 0 ? 2.5f : 1.5f, true);
            if (mark != 0 && mark % 30 == 0)
                Text(at.X + along.X * (half + 24f), at.Y + along.Y * (half + 24f) + 6f, $"{mark}",
                    new Color(1, 1, 1, 0.75f), 16, HorizontalAlignment.Center);
        }
        DrawArc(centre, radius, 0, Mathf.Tau, 72, InterfaceTheme.EdgeStrong, 2f, true);
        foreach (float side in new[] { -1f, 1f })
            DrawPolyline([centre + new Vector2(side * 66, 0), centre + new Vector2(side * 26, 0),
                centre + new Vector2(side * 26, 12)], Amber, 4f, true);
        DrawCircle(centre, 4f, Amber);
    }

    private void DrawOrbit(FlightHudSnapshot s)
    {
        double bodyRadius = SimulationBridge.Instance?.Universe.GetBody(s.ReferenceBodyId)?.Radius ?? 6_371_000.0;
        var centre = new Vector2(240, 238);
        const float bodyPixels = 128f;
        DrawCircle(centre, bodyPixels, new Color(0.055f, 0.085f, 0.115f));
        DrawArc(centre, bodyPixels, 0, Mathf.Tau, 96, new Color(0.30f, 0.45f, 0.58f), 2f, true);
        if (s.ApoapsisAltitudeM is { } apoapsis && s.PeriapsisAltitudeM is { } periapsis
            && double.IsFinite(apoapsis) && double.IsFinite(periapsis))
        {
            // Heights above the surface are drawn ten times larger than the globe under them.
            const double lift = 10.0;
            double ra = bodyRadius + System.Math.Clamp(apoapsis * lift, -0.9 * bodyRadius, 0.68 * bodyRadius);
            double rp = bodyRadius + System.Math.Clamp(periapsis * lift, -0.9 * bodyRadius, 0.68 * bodyRadius);
            double scale = bodyPixels / bodyRadius, a = 0.5 * (ra + rp), e = (ra - rp) / (ra + rp);
            Vector2? previous = null;
            for (int i = 0; i <= 120; i++)
            {
                double nu = i * System.Math.Tau / 120.0;
                double r = a * (1.0 - e * e) / (1.0 + e * System.Math.Cos(nu));
                var point = centre + new Vector2((float)(System.Math.Sin(nu) * r * scale), (float)(System.Math.Cos(nu) * r * scale));
                if (previous is { } last && r > bodyRadius * 0.995) DrawLine(last, point, Path, 2.5f, true);
                previous = point;
            }
        }
        Label(28, 48, "ORBIT");
        Label(28, 484, "HEIGHT ×10");
        const float x = 492f;
        Row(x, 72, "APOAPSIS", Height(s.ApoapsisAltitudeM), White);
        Row(x, 158, "PERIAPSIS", s.IsImpactTrajectory ? "SUBORBITAL" : Height(s.PeriapsisAltitudeM),
            s.IsImpactTrajectory ? Amber : White);
        Row(x, 244, "TO PERIAPSIS", !s.IsImpactTrajectory && double.IsFinite(s.TimeToPeriapsisS)
            ? $"{(int)s.TimeToPeriapsisS / 60}:{(int)s.TimeToPeriapsisS % 60:00}" : "—", White);
        Row(x, 330, "DOWNRANGE", s.HasDownrangeReference ? Height(s.DownrangeM) : "—", White);
        Row(x, 416, "STAGE ΔV", double.IsFinite(s.StageDeltaVMps) ? $"{s.StageDeltaVMps:N0} m/s" : "—", White);
    }

    private void DrawPropulsion(FlightHudSnapshot s)
    {
        var dial = new Vector2(170, 176);
        const float start = 0.75f * Mathf.Pi, sweep = 1.5f * Mathf.Pi;
        DrawArc(dial, 112, start, start + sweep, 64, InterfaceTheme.Track, 14f, true);
        if (s.Throttle > 0.005)
            DrawArc(dial, 112, start, start + sweep * (float)System.Math.Clamp(s.Throttle, 0.0, 1.0), 64, White, 14f, true);
        Text(dial.X, dial.Y + 16, $"{s.Throttle * 100:0}", White, 58, HorizontalAlignment.Center);
        Label(dial.X, dial.Y + 52, "THROTTLE %", HorizontalAlignment.Center);
        Label(dial.X, dial.Y + 116, $"{s.ActiveEngineCount}/{s.NominalEngineCount} {HudText.Get("ENGINES")}", HorizontalAlignment.Center,
            s.FailedEngineCount > 0 ? Alert : Dim);
        Row(346, 72, "THRUST", $"{s.CurrentThrustN / 1000.0:N0} kN", White);
        Row(346, 158, "THRUST / WEIGHT", Number(s.ThrustToWeightRatio, "N2"), White);
        Tank(346, 244, "FUEL", s.LiquidFuelFraction, s.LiquidFuelKg);
        Tank(346, 306, "OXIDIZER", s.OxidizerFraction, s.OxidizerKg);
        DrawRect(new Rect2(28, 384, PageWidth - 56, 1), Rule);
        Column(28, "DYNAMIC PRESSURE", Number(s.DynamicPressurePa / 1000.0, "N1") + " kPa",
            s.DynamicPressurePa > 28_000 ? Amber : White);
        Column(400, "HEAT FLUX", HeatFlux(s.StagnationHeatFluxWPerM2), s.StagnationHeatFluxWPerM2 > 4e5 ? Amber : White);
    }

    private void Row(float x, float y, string label, string value, Color color)
    {
        Label(x, y, label);
        Text(x, y + 38, value, color, 32);
    }

    private void Tank(float x, float y, string label, double fraction, double mass)
    {
        float width = PageWidth - 28f - x;
        Label(x, y, label);
        Text(x + width, y, $"{mass / 1000.0:N0} t", White, 22, HorizontalAlignment.Right);
        DrawRect(new Rect2(x, y + 12, width, 10), InterfaceTheme.Track);
        if (double.IsFinite(fraction))
            DrawRect(new Rect2(x, y + 12, width * (float)System.Math.Clamp(fraction, 0.0, 1.0), 10), fraction < 0.08 ? Amber : White);
    }

    private static string Height(double? metres) => metres is not { } m || !double.IsFinite(m) ? "—"
        : System.Math.Abs(m) >= 1e7 ? $"{m / 1e6:N1} Mm" : System.Math.Abs(m) >= 1000.0 ? $"{m / 1000.0:N1} km" : $"{m:N0} m";

    private static string Number(double value, string format) =>
        double.IsFinite(value) ? value.ToString(format) : "—";

    private static string Degrees(double degrees, bool signed) => !double.IsFinite(degrees) ? "—"
        : signed ? $"{degrees:+0;−0;0}°" : $"{degrees:F0}°";

    private static string HeatFlux(double wattsPerSquareMetre) => !double.IsFinite(wattsPerSquareMetre) ? "—"
        : wattsPerSquareMetre >= 1e6 ? $"{wattsPerSquareMetre / 1e6:F2} MW/m²" : $"{wattsPerSquareMetre / 1000.0:F0} kW/m²";

    private void Label(float x, float y, string s, HorizontalAlignment align = HorizontalAlignment.Left, Color? color = null) =>
        Write(_labelFont, x, y, HudText.Get(s), color ?? Dim, 21, align);

    private void Text(float x, float y, string s, Color c, int size, HorizontalAlignment align = HorizontalAlignment.Left) =>
        Write(_font, x, y, s, c, size, align);

    private void Write(Font font, float x, float y, string s, Color c, int size, HorizontalAlignment align)
    {
        float width = align == HorizontalAlignment.Left ? 0f : font.GetStringSize(s, fontSize: size).X;
        x -= align == HorizontalAlignment.Right ? width : width * 0.5f;
        DrawString(font, new Vector2(x, y), s, HorizontalAlignment.Left, -1, size, c);
    }
}
