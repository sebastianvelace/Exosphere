namespace Exosphere.Game;

using Godot;

/// <summary>
/// HUD overlay that displays the current time-warp level and the allowed maximum.
/// Press <c>[.]</c> to increase warp and <c>[,]</c> to decrease warp.
/// Added to the scene automatically by <see cref="SimulationBridge._Ready"/>.
/// </summary>
public partial class WarpController : Control
{
    private Font _font = null!;
    private const float PanelWidth = 430f;
    private StyleBoxTexture _panelStyle = null!;

    public override void _Ready()
    {
        _font = InterfaceTheme.MonoFont;
        _panelStyle = InterfaceTheme.Shade(InterfaceTheme.ShadeFrom.Left);
        SetAnchorsPreset(LayoutPreset.TopLeft);
        CustomMinimumSize = new Vector2(PanelWidth, 32f);
        OffsetLeft   = 0;
        OffsetTop    = 10;
        OffsetRight  = PanelWidth;
        OffsetBottom = 42;
        MouseFilter  = MouseFilterEnum.Ignore;
    }

    public override void _UnhandledInput(InputEvent ev)
    {
        if (ev is InputEventKey { Pressed: true, Echo: false } key)
        {
            var bridge = SimulationBridge.Instance;
            if (bridge == null || bridge.Flight14Preview is { IsAdvancingToEntry: true }) return;

            bool handled = false;
            if (key.Keycode == Key.Period)
            {
                bridge.SetWarpIndex(bridge.WarpIndex + 1);
                handled = true;
            }
            else if (key.Keycode == Key.Comma)
            {
                bridge.SetWarpIndex(bridge.WarpIndex - 1);
                handled = true;
            }

            if (handled)
                GetViewport().SetInputAsHandled();
        }
    }

    public override void _Draw()
    {
        var bridge = SimulationBridge.Instance;
        if (bridge == null || _font == null) return;

        double currentRate = SimulationBridge.WarpLevels[bridge.WarpIndex];
        double maxRate     = SimulationBridge.WarpLevels[bridge.MaxAllowedWarpIndex];

        bool advancing = bridge.Flight14Preview is { IsAdvancingToEntry: true };
        string solarPhase = HudText.Get(SunController.SolarPhase switch
        {
            "CIVIL_TWILIGHT" => "CIVIL",
            "NAUTICAL_TWILIGHT" => "NAUTICAL",
            "ASTRONOMICAL_TWILIGHT" => "ASTRO",
            _ => SunController.SolarPhase,
        });
        var universe = bridge.Universe;
        bool showClamp = bridge.WarpClampReason != null
            && universe != null
            && universe.CurrentTime < bridge.WarpClampReasonUntil;
        CustomMinimumSize = new Vector2(PanelWidth, showClamp ? 50f : 32f);
        OffsetBottom = OffsetTop + CustomMinimumSize.Y;

        DrawStyleBox(_panelStyle, new Rect2(Vector2.Zero, CustomMinimumSize));
        float x = 28f;
        x = Item(x, HudText.Get("TIME"), advancing ? "→" : $"×{currentRate:G}",
            bridge.WarpIndex > 0 ? InterfaceTheme.Warning : InterfaceTheme.Text);
        x = Item(x, HudText.Get("SUN"), double.IsFinite(SunController.SolarElevationDegrees)
            ? $"{SunController.SolarElevationDegrees:+0;−0;0}° {solarPhase}" : "—", InterfaceTheme.Text);
        Item(x, "MAX", $"×{maxRate:G}", InterfaceTheme.Text);
        if (showClamp)
            DrawString(_font, new Vector2(28, 40), bridge.WarpClampReason, HorizontalAlignment.Left, -1, 12,
                InterfaceTheme.Warning);
    }

    private float Item(float x, string label, string value, Color color)
    {
        var caption = InterfaceTheme.LabelFont;
        DrawString(caption, new Vector2(x, 21), label, HorizontalAlignment.Left, -1, 13, InterfaceTheme.TextOverlay);
        x += caption.GetStringSize(label, fontSize: 13).X + 6f;
        DrawString(_font, new Vector2(x, 21), value, HorizontalAlignment.Left, -1, 13, color);
        return x + _font.GetStringSize(value, fontSize: 13).X + 18f;
    }

    public override void _Process(double delta)
    {
        bool viewAllows = CameraController.Instance?.IsCockpitView != true
            && MapViewController.Instance?.Visible != true;
        Visible = viewAllows && DensityAllows();
        if (Visible) QueueRedraw();
    }

    /// <summary>
    /// C3 density gate. FULL always shows the box; MINIMAL only when the clock is not
    /// running at real time (or a clamp is being explained), so the one datum this widget
    /// owns still appears exactly when it matters; CLEAN never.
    /// </summary>
    private static bool DensityAllows()
    {
        var bridge = SimulationBridge.Instance;
        return UserInterfaceSettings.HudDensity switch
        {
            HudDensity.Full => true,
            HudDensity.Clean => false,
            _ => bridge != null
                && (bridge.Flight14Preview is { IsAdvancingToEntry: true }
                    || bridge.WarpIndex > 0
                    || bridge.WarpClampReason != null
                        && bridge.Universe is { } universe
                        && universe.CurrentTime < bridge.WarpClampReasonUntil),
        };
    }
}
