namespace Exosphere.Game;

using Godot;

public partial class SystemsHUD : Control
{
    private const double RefreshPeriodSeconds = 0.10;
    private static readonly Color NominalBar  = new(0.86f, 0.87f, 0.88f, 1f);
    private static readonly Color YellowBar   = InterfaceTheme.Warning;
    private static readonly Color RedBar      = InterfaceTheme.Alert;
    private static readonly Color LabelDim    = InterfaceTheme.TextOverlay;
    private static readonly Color Accent      = InterfaceTheme.Text;

    private const float PanelWidth = 376f, LineHeight = 18f, Left = 90f, Right = 28f;
    private int _cues;
    private float PanelHeight => 192f + LineHeight * _cues;
    private Font _font = null!;
    private Font _labelFont = null!;
    private StyleBoxTexture _panelStyle = null!;
    private double _refreshAccumulator = double.MaxValue;
    private bool _wasVisible;
    private Control? _orbitPanel;

    public override void _Ready()
    {
        _font = InterfaceTheme.MonoFont;
        _labelFont = InterfaceTheme.LabelFont;
        _panelStyle = InterfaceTheme.Shade(InterfaceTheme.ShadeFrom.Right);
        // Secondary health information sits below the orbit block on the right.
        SetAnchorsPreset(LayoutPreset.TopRight);
        GrowHorizontal = GrowDirection.Begin;
        CustomMinimumSize = new Vector2(PanelWidth, PanelHeight);
        OffsetLeft = -PanelWidth; OffsetTop = 340;
        OffsetRight = 0; OffsetBottom = 340 + PanelHeight;
        MouseFilter = MouseFilterEnum.Ignore;
    }

    public override void _Process(double delta)
    {
        // C3: consumables and comms are reference data, not fly-the-vehicle data — FULL only.
        bool shouldBeVisible = CameraController.Instance?.IsCockpitView != true
            && MapViewController.Instance?.Visible != true
            && UserInterfaceSettings.HudDensity == HudDensity.Full
            && SimulationBridge.Instance?.Flight14Preview?.IsObservingBooster != true;
        if (Visible != shouldBeVisible)
        {
            Visible = shouldBeVisible;
            _refreshAccumulator = double.MaxValue;
        }

        if (!shouldBeVisible)
        {
            _wasVisible = false;
            return;
        }

        _orbitPanel ??= GetTree().Root.FindChild("FlightOrbitPanel", true, false) as Control;
        if (_orbitPanel is { Visible: true })
        {
            // Stack below the live orbit panel; large readouts and event logs change its height.
            StackBelow((GetGlobalTransform().AffineInverse()
                * _orbitPanel.GetGlobalRect().End).Y + Position.Y + 14);
        }
        else if (EDLController.Instance is { IsPresentationActive: true } descent)
            StackBelow(descent.RightColumnBottom + 6);
        else
        {
            CustomMinimumSize = new Vector2(PanelWidth, PanelHeight);
            OffsetTop = 340;
            OffsetBottom = 340 + PanelHeight;
        }

        if (!_wasVisible)
        {
            _wasVisible = true;
            _refreshAccumulator = 0.0;
            QueueRedraw();
            return;
        }

        _refreshAccumulator += System.Math.Max(0.0, delta);
        if (_refreshAccumulator < RefreshPeriodSeconds) return;
        _refreshAccumulator %= RefreshPeriodSeconds;
        QueueRedraw();
    }

    private void StackBelow(float top)
    {
        float bandHeight = FlightBroadcastHUD.DesignHeight * Mathf.Min(GetViewportRect().Size.X / 1600f, 1f);
        float height = Mathf.Clamp(GetViewportRect().Size.Y - bandHeight - top - 12, 170, PanelHeight);
        CustomMinimumSize = new Vector2(PanelWidth, height);
        OffsetTop = top;
        OffsetBottom = top + height;
    }

    public override void _Draw()
    {
        var sys = SystemsController.Instance;
        if (sys == null) return;

        var size = Size;
        DrawStyleBox(_panelStyle, new Rect2(Vector2.Zero, size));

        DrawString(_labelFont, new Vector2(Left, 24), HudText.Get("SYSTEMS"),
            HorizontalAlignment.Left, -1, 17, Accent);
        DrawRect(new Rect2(Left, 31f, size.X - Left - Right, 1f), InterfaceTheme.EdgeStrong);

        float y = 46f;
        // Only the stores this cabin declares; an uncrewed craft has none.
        var cabin = sys.LifeSupport.Stores;
        if (cabin.HasCabin)
        {
            y = DrawBar(Left, y, "O2",   (float)sys.LifeSupport.OxygenFraction,    sys.LifeSupport.OxygenAlert);
            y = DrawBar(Left, y, "CO2",  1.0f - (float)sys.LifeSupport.CO2Fraction, sys.LifeSupport.CO2Alert);
        }
        if (cabin.WaterKg > 0.0) y = DrawBar(Left, y, "H2O", (float)sys.LifeSupport.WaterFraction, false);
        if (cabin.FoodKg > 0.0) y = DrawBar(Left, y, "FOOD", (float)sys.LifeSupport.FoodFraction, false);
        y = DrawBar(Left, y, "PWR",  (float)sys.Power.BatteryFraction,           sys.Power.LowPowerAlert);
        y = DrawBar(Left, y, "TEMP", (float)sys.Thermal.ThermalFraction,         sys.Thermal.HotAlert || sys.Thermal.ColdAlert);
        y = DrawBar(Left, y, "COMM", (float)sys.Comms.SignalStrength,            sys.Comms.LossOfSignalAlert);

        var vessel = SimulationBridge.Instance?.ActiveVessel;
        string mode;
        if (vessel?.StructuralControlLost == true)
            mode = HudText.Get("CONTROL LOST (STRUCT)");
        else if (vessel != null
                 && Exosphere.Simulation.Flight.ControlAuthority.IsDegraded(vessel.ControlAuthorityFactor))
            mode = $"{HudText.Get("CONTROL LIMITED")} {vessel.ControlAuthorityFactor:P0}";
        else if (sys.ControlLimited)
            mode = HudText.Get("CONTROL LIMITED");
        else
            mode = "";
        bool alert = sys.ControlLimited || (vessel?.StructuralControlLost ?? false)
            || (vessel != null && Exosphere.Simulation.Flight.ControlAuthority.IsDegraded(
                vessel.ControlAuthorityFactor));
        if (mode.Length > 0)
        {
            DrawString(_labelFont, new Vector2(Left, y + 10), mode,
                HorizontalAlignment.Left, -1, 14, alert ? RedBar : LabelDim);
            y += LineHeight;
        }

        // Comms / ground-link cue (blackout ≠ control loss; delay is gameplay)
        float delay = (float)sys.Comms.SignalDelaySeconds;
        string linkCue;
        Color linkColor = LabelDim;
        if (sys.Comms.PlasmaBlackout)
        {
            linkCue = $"BLACKOUT {sys.Comms.PlasmaBlackoutSeconds:F0}s";
            linkColor = RedBar;
        }
        else if (!sys.Comms.HasSignal)
        {
            linkCue = "LOS — GROUND UPLINK DEAD";
            linkColor = RedBar;
        }
        else if (sys.GroundDelayActive)
        {
            string delayStr = delay < 1.0f ? $"{delay * 1000:F0} ms" : $"{delay:F1} s";
            linkCue = $"GROUND DELAY Dt {delayStr}";
            linkColor = YellowBar;
        }
        else if (delay > 0.01f)
        {
            string delayStr = delay < 1.0f ? $"{delay * 1000:F0} ms" : $"{delay:F1} s";
            linkCue = $"Dt {delayStr}";
        }
        else
        {
            linkCue = "";
        }

        if (linkCue.Length > 0)
        {
            DrawString(_font, new Vector2(Left, y + 10), linkCue,
                HorizontalAlignment.Left, -1, 12, linkColor);
        }
        _cues = (mode.Length > 0 ? 1 : 0) + (linkCue.Length > 0 ? 1 : 0);
    }

    private float DrawBar(float x, float y, string label, float fraction, bool alert)
    {
        fraction = System.Math.Clamp(fraction, 0f, 1f);
        DrawString(_labelFont, new Vector2(x, y + 7), HudText.Get(label),
            HorizontalAlignment.Left, -1, 14, LabelDim);

        float barX = x + 74;
        float barW = Size.X - barX - Right;
        DrawRect(new Rect2(barX, y, barW, 4), InterfaceTheme.EdgeStrong, true);

        Color barCol = alert ? RedBar : (fraction > 0.4f ? NominalBar : YellowBar);
        DrawRect(new Rect2(barX, y, barW * fraction, 4), barCol, true);

        return y + 19f;
    }
}
