namespace Exosphere.Game;

using Godot;
using Exosphere.Simulation.Flight;

/// <summary>Exploration controls and explicit diagnostic boundary, separate from mission success.</summary>
public partial class Flight14ExplorationHUD : Control
{
    private Label _status = null!;
    private Button _pause = null!;
    private Button _observe = null!;
    private Button _payloadView = null!;
    private Button _entry = null!;
    private VBoxContainer _controls = null!;
    private Control? _phaseBanner;
    private Viewport? _shortcutViewport;
    private bool _previousDisable3D;
    private PanelContainer _statusPanel = null!;
    private ProgressBar _payloadProgress = null!;
    private double _sampleSeconds;
    private int _payloadFocusIndex = -1;
    private EntryAdvancePresentation _advancePresentation = null!;
    private bool IsFlight15 => SimulationBridge.Instance?.ActiveFlightProfileId == Flight15Mission.AscentProfileId;

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        ZIndex = 30;
        _advancePresentation = new EntryAdvancePresentation { Name = "EntryAdvancePresentation" };
        AddChild(_advancePresentation);
        _controls = new VBoxContainer { Name = "ExplorationControls" };
        if (IsFlight15)
        {
            _controls.SetAnchorsPreset(LayoutPreset.TopLeft);
            _controls.OffsetLeft = 0;
            _controls.OffsetRight = 400;
        }
        else
        {
            _controls.SetAnchorsPreset(LayoutPreset.CenterTop);
            _controls.GrowHorizontal = GrowDirection.Both;
            _controls.OffsetLeft = -340;
            _controls.OffsetRight = 340;
        }
        _controls.OffsetTop = 96;
        _controls.AddThemeConstantOverride("separation", 8);
        AddChild(_controls);
        var row = new HBoxContainer
        {
            Alignment = IsFlight15 ? BoxContainer.AlignmentMode.Begin : BoxContainer.AlignmentMode.Center,
        };
        row.AddThemeConstantOverride("separation", 10);
        _status = new Label
        {
            Name = "ExplorationStatus",
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            HorizontalAlignment = IsFlight15 ? HorizontalAlignment.Left : HorizontalAlignment.Center,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
        };
        InterfaceTheme.ApplyLabel(_status, 15);
        InterfaceTheme.ShadeText(_status);
        _statusPanel = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore };
        _statusPanel.AddThemeStyleboxOverride("panel", InterfaceTheme.Shade(
            IsFlight15 ? InterfaceTheme.ShadeFrom.Left : InterfaceTheme.ShadeFrom.Centre));
        var readout = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        readout.AddThemeConstantOverride("separation", 6);
        _statusPanel.AddChild(readout);
        readout.AddChild(_status);
        _payloadProgress = new ProgressBar
        {
            ShowPercentage = false,
            CustomMinimumSize = new Vector2(0, 3),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _payloadProgress.AddThemeStyleboxOverride("background", new StyleBoxFlat { BgColor = InterfaceTheme.EdgeStrong });
        _payloadProgress.AddThemeStyleboxOverride("fill", new StyleBoxFlat { BgColor = new Color(0.47f, 0.78f, 0.96f) });
        readout.AddChild(_payloadProgress);
        _controls.AddChild(_statusPanel);
        if (IsFlight15)
        {
            // Line the buttons up with the text of the column above.
            var inset = new MarginContainer { MouseFilter = MouseFilterEnum.Ignore };
            inset.AddThemeConstantOverride("margin_left", 28);
            inset.AddChild(row);
            _controls.AddChild(inset);
        }
        else _controls.AddChild(row);
        _pause = AddButton(row, HudText.Get("PAUSE"), () =>
        {
            if (SimulationBridge.Instance?.Flight14Preview is { } preview && !preview.IsStopped)
            {
                if (preview.IsAdvancingToEntry) preview.CancelAdvanceToEntry();
                else preview.IsPaused = !preview.IsPaused;
            }
        });
        _observe = AddButton(row, "SUPER HEAVY", () =>
        {
            _payloadFocusIndex = -1;
            if (SimulationBridge.Instance?.Flight14Preview is { } preview
                && preview.ObserveBooster(!preview.IsObservingBooster))
                CameraController.Instance?.EnterShipChaseView();
        });
        _payloadView = AddButton(row, HudText.Get("PAYLOAD VIEW"), CyclePayloadView);
        _payloadView.CustomMinimumSize = new Vector2(124, 34);
        _payloadView.TooltipText = "Cycle the camera through released payloads, then return to Starship.";
        _entry = AddButton(row, "SKIP TO ENTRY", () =>
        {
            if (SimulationBridge.Instance is { Flight14Preview: { } preview } bridge
                && preview.CanAdvanceToEntry)
            {
                // Capture before disabling 3D, while the last flight frame is available.
                _advancePresentation.CaptureBackground();
                if (!preview.BeginAdvanceToEntry()) return;
                bridge.SetWarpIndex(0);
                CameraController.Instance?.EnterShipChaseView();
            }
        });

    }

    public override void _ExitTree() => RestoreWorldView();

    private void RestoreWorldView()
    {
        if (_shortcutViewport != null && GodotObject.IsInstanceValid(_shortcutViewport))
            _shortcutViewport.Disable3D = _previousDisable3D;
        _shortcutViewport = null;
        if (GodotObject.IsInstanceValid(_advancePresentation)) _advancePresentation.HideProgress();
    }

    private static Button AddButton(HBoxContainer row, string text, Action action)
    {
        var button = new Button { Text = text, CustomMinimumSize = new Vector2(80, 34) };
        InterfaceTheme.StyleButton(button, minSize: new Vector2(84, 34), fontSize: 15, paddingX: 14, paddingY: 6);
        button.FocusMode = FocusModeEnum.None;
        button.SizeFlagsHorizontal = SizeFlags.ShrinkEnd;
        button.Pressed += action;
        row.AddChild(button);
        return button;
    }

    private void CyclePayloadView()
    {
        if (SimulationBridge.Instance?.Flight14Preview is not { } preview
            || preview.IsObservingBooster || preview.IsAdvancingToEntry)
            return;

        var releases = preview.Run.PayloadController.Releases;
        if (releases.Count == 0) return;
        if (_payloadFocusIndex + 1 < releases.Count)
        {
            _payloadFocusIndex++;
            CameraController.Instance?.FocusPresentationTarget(
                releases[_payloadFocusIndex].Satellite);
        }
        else
        {
            _payloadFocusIndex = -1;
            CameraController.Instance?.EnterShipChaseView();
        }
    }

    public override void _Process(double delta)
    {
        if (SimulationBridge.Instance?.Flight14Preview is not { } preview) return;
        if (preview.IsAdvancingToEntry && _shortcutViewport == null)
        {
            _shortcutViewport = GetViewport();
            _previousDisable3D = _shortcutViewport.Disable3D;
            _shortcutViewport.Disable3D = true;
        }
        else if (!preview.IsAdvancingToEntry && _shortcutViewport != null) RestoreWorldView();
        _sampleSeconds -= delta;
        if (_sampleSeconds > 0.0) return;
        _sampleSeconds = 0.1;
        bool flight15 = preview.ActiveProfileId == Flight15Mission.AscentProfileId;
        if (_entry.Visible == flight15) _entry.Visible = !flight15;
        if (_observe.Visible == flight15) _observe.Visible = !flight15;
        _phaseBanner ??= GetTree().Root.FindChild("FlightPhaseBanner", true, false) as Control;
        // Work in this canvas's coordinates: global pixels are not local offsets at UI scale.
        var inverse = GetGlobalTransform().AffineInverse();
        float bannerBottom = _phaseBanner is { Visible: true }
            ? (inverse * _phaseBanner.GetGlobalRect().End).Y : 86;
        // Flight 15 stacks in the left column, clear of the loads panel; Flight 14 keeps the centre.
        float controlsTop = flight15 ? HUDController.LeftColumnTop : Mathf.Max(96, bannerBottom + 10);
        if (!Mathf.IsEqualApprox(_controls.OffsetTop, controlsTop)) _controls.OffsetTop = controlsTop;
        // The cabin and the map are their own displays; a held flight still needs its button.
        _controls.Visible = preview.IsPaused || preview.IsAdvancingToEntry
            || UserInterfaceSettings.HudDensity != HudDensity.Clean
                && CameraController.Instance?.IsCockpitView != true
                && MapViewController.Instance?.Visible != true;
        if (preview.IsAdvancingToEntry)
            _advancePresentation.ShowProgress(preview, inverse * _controls.GetGlobalRect().End);
        _pause.Text = preview.IsAdvancingToEntry ? "CANCEL SKIP" : HudText.Get(preview.IsPaused ? "RESUME" : "PAUSE");
        _entry.Disabled = !preview.CanAdvanceToEntry;
        _entry.TooltipText = preview.IsAdvancingToEntry
            ? "Advancing continuously to entry. CANCEL SKIP pauses at the current state."
            : preview.Run.ReturnController?.EntryInterface != null
                ? "The entry interface has already been reached."
                : "Available after all 26 satellites are deployed. Advances physics to entry and pauses; processing time depends on CPU speed.";
        _pause.Disabled = preview.IsStopped || preview.IsObservingBooster && preview.Run.BoosterReturnController is { IsStopped: true };
        _observe.Disabled = preview.IsAdvancingToEntry || preview.Run.BoosterReturnController?.Booster == null
            || !preview.IsObservingBooster && preview.Run.BoosterReturnController.Booster.IsDestroyed;
        _observe.Text = preview.IsObservingBooster ? "STARSHIP" : "SUPER HEAVY";
        int releasedPayloads = preview.Run.PayloadController.Releases.Count;
        _payloadView.Disabled = releasedPayloads == 0 || preview.IsObservingBooster
            || preview.IsAdvancingToEntry;
        _payloadView.Text = _payloadFocusIndex >= 0
            && _payloadFocusIndex < releasedPayloads
                ? $"PAYLOAD {_payloadFocusIndex + 1:00}/{releasedPayloads:00}"
                : HudText.Get("PAYLOAD VIEW");
        if (_payloadFocusIndex >= releasedPayloads) _payloadFocusIndex = -1;
        if (flight15)
        {
            // Nothing to report about the satellites until the ship has reached orbit.
            _payloadView.Visible = releasedPayloads > 0;
            _statusPanel.Visible = releasedPayloads > 0 || preview.IsPaused || preview.BlockReason != null
                || preview.Run.Ship.IsDestroyed || double.IsFinite(preview.Run.Controller.OrbitElapsedSeconds);
        }
        _payloadProgress.MaxValue = preview.Run.PayloadDefinition.Count;
        _payloadProgress.Value = releasedPayloads;
        string state = flight15 && preview.IsTerminal ? UiText.Get("flight15_deployment_complete")
            : preview.IsTerminal ? preview.Run.PoweredReturnController?.Landing?.WaterEntryWitness != null
                ? "WATER RESPONSE OBSERVED · SEALED-HULL ESTIMATE · "
                    + (preview.Run.BoosterReturnController?.FlightTerminationTriggered == true
                        ? "BOOSTER FTS RECORDED" : "BOOSTER RETURN UNRESOLVED")
                : "100 M DIAGNOSTIC COMPLETE · WATER CONTACT PENDING"
            : preview.BlockReason != null ? "PREVIEW STOPPED · " + preview.BlockReason
            : preview.Run.Ship.IsDestroyed ? "VEHICLE LOST · RESTART TO EXPLORE AGAIN"
            : $"{UiText.Get("flight15_payloads")} {releasedPayloads}/{preview.Run.PayloadDefinition.Count}"
                + (preview.IsPaused ? " · " + UiText.Get("flight15_paused") : "");
        if (preview.IsObservingBooster && preview.Run.BoosterReturnController is { } booster)
            state = "SUPER HEAVY · " + (booster.BlockReason ?? booster.Phase.ToString()).ToUpperInvariant()
                + (booster.FlightTerminationTriggered ? " · FTS RECORDED" : "")
                + (preview.IsPaused ? " · PAUSED" : " · [, .] TIME · DRAG / SCROLL CAMERA");
        if (preview.IsAdvancingToEntry)
        {
            var elapsed = TimeSpan.FromSeconds(preview.MissionElapsedSeconds);
            state = $"ADVANCING TO ENTRY · T+ {elapsed:hh\\:mm\\:ss} · CANCEL SKIP TO PAUSE";
        }
        // The band already names Flight 15; the exploration title belongs to the Flight 14 preview.
        string status = flight15 ? state : "FLIGHT 14 / ENGINEERING EXPLORATION\n" + state;
        if (_status.Text != status) _status.Text = status;
    }
}
