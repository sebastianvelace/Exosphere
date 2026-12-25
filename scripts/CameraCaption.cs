namespace Exosphere.Game;

using Godot;

/// <summary>Lower-left caption naming the camera after a cut, as a broadcast does. Fades by itself.</summary>
public partial class CameraCaption : Control
{
    private const float HoldSeconds = 2.6f, FadeSeconds = 0.5f;
    private Label _title = null!, _detail = null!;
    private int _seen;
    private double _age = double.PositiveInfinity;

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsPreset(LayoutPreset.BottomLeft);
        var column = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        column.AddThemeConstantOverride("separation", -2);
        var panel = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore };
        panel.AddThemeStyleboxOverride("panel", InterfaceTheme.Shade(InterfaceTheme.ShadeFrom.Left));
        AddChild(panel);
        panel.AddChild(column);
        _title = new Label();
        InterfaceTheme.ApplyDisplay(_title, 28);
        _detail = new Label();
        InterfaceTheme.ApplyBody(_detail, 14);
        foreach (var label in new[] { _title, _detail })
        {
            InterfaceTheme.ShadeText(label);
            column.AddChild(label);
        }
        Modulate = Colors.Transparent;
        _seen = CameraController.Instance?.ViewChanges ?? 0;
    }

    public override void _Process(double delta)
    {
        if (CameraController.Instance is not { } camera) return;
        if (camera.ViewChanges != _seen)
        {
            _seen = camera.ViewChanges;
            _age = 0.0;
            (_title.Text, _detail.Text) = camera.Describe();
        }
        _age += delta;
        float alpha = UserInterfaceSettings.HudDensity == HudDensity.Clean ? 0f
            : Mathf.Clamp((float)(_age / 0.15), 0f, 1f) * Mathf.Clamp((HoldSeconds + FadeSeconds - (float)_age) / FadeSeconds, 0f, 1f);
        Visible = alpha > 0f;
        if (!Visible) return;
        Modulate = new Color(1, 1, 1, alpha);
        // Above the band outside; over the bulkhead in the cabin, clear of its screens.
        var size = GetViewportRect().Size;
        float band = FlightBroadcastHUD.DesignHeight * Mathf.Min(size.X / 1600f, 1f);
        Position = new Vector2(0f, camera.IsCockpitView ? FlightPauseMenu.HudTopInset : size.Y - band - 104f);
    }
}
