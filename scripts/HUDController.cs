namespace Exosphere.Game;

using Godot;
using System.Linq;
using Exosphere.Simulation.Flight;
using Exosphere.Simulation.Math;
using Exosphere.Simulation.Presentation;
using Exosphere.Simulation.Systems;

// ── Flight HUD (flight-test display) ─────────────────────────────────────────
// Flat near-black blocks, hairline rules, condensed labels and monospaced numbers.
// A big centred bottom telemetry band (SPEED / ALTITUDE / T+), a milestone countdown,
// a left "loads & trajectory" panel and a right "stages & Δv + event log" panel.
// Attitude cluster (engines — navball — data strip) is spawned as children here.
// Colour is status only: white nominal, amber caution, red warning.
// All physics-derived values arrive through FlightHudSnapshot.
public partial class HUDController : Control
{
    private const double PresentationRefreshPeriodSeconds = 1.0 / 30.0;
    public static FlightHudSnapshot? LatestSnapshot { get; private set; }

    /// <summary>First free y in the left column, below whichever readouts are showing there.</summary>
    public static float LeftColumnTop { get; private set; } = FlightPauseMenu.HudTopInset + 6;

    // ── Palette ─────────────────────────────────────────────────────────────
    private static readonly Color LabelDim    = InterfaceTheme.TextOverlay;
    private static readonly Color ValueBright = InterfaceTheme.Text;
    private static readonly Color Accent      = InterfaceTheme.Text;
    private static readonly Color GaugeTrack  = InterfaceTheme.Track;
    // Propellant bars differ by brightness, not by hue: the gauge is a quantity, not a state.
    private static readonly Color FuelCol     = new(0.70f, 0.72f, 0.74f, 1f);
    private static readonly Color OxCol       = new(0.94f, 0.95f, 0.96f, 1f);
    private static readonly Color FuelLowCol  = InterfaceTheme.Alert;
    private static readonly Color WarnCol     = InterfaceTheme.Warning;

    // ── Left panel: loads & trajectory ──────────────────────────────────────
    // ALTITUDE deliberately absent: the bottom telemetry band is the single authoritative
    // altitude readout for the exterior view (C2 dedupe).
    private Label _vspeedValue = null!;
    private Label _gValue     = null!;
    private Label _qValue     = null!;
    private Label _pitchValue = null!;
    private Label _hdgValue   = null!;
    private Label _downrangeValue = null!;
    private Label _maxqFlag    = null!;

    // ── Right panel: stages, Δv, propellant, event log ──────────────────────
    private Label _apValue   = null!;
    private Label _peValue   = null!;
    private Label _suborbitalWarn = null!;   // aviso de trayectoria de impacto / impact-trajectory warning
    private Label _massValue = null!;
    private Label _dvValue   = null!;
    // TIME WARP deliberately absent: the standalone WarpController box owns it (C2 dedupe).
    private ColorRect _lfFill = null!;
    private ColorRect _oxFill = null!;
    private Label _lfValue = null!;
    private Label _oxValue = null!;
    private float _lfTrackW, _oxTrackW;
    private Label _eventLog = null!;
    private VBoxContainer _eventRoot = null!;

    // ── Bottom-centre big telemetry band ────────────────────────────────────
    private Label _bigSpeed = null!;
    private Label _bigAlt   = null!;
    private Label _bigTime  = null!;

    // ── Phase banner / progress / countdown ─────────────────────────────────
    private Label _phaseLabel  = null!;
    private HBoxContainer _navRow = null!;
    private HBoxContainer _phaseTrack = null!;
    private bool _edlCueShown;
    private readonly System.Collections.Generic.List<ColorRect> _phaseDots = new();
    private Label _countdownLabel = null!;
    private Label _countdownMilestone = null!;
    private bool _countdownRequestedVisible;
    private Label _guidanceLabel = null!;
    private Label _boosterLabel = null!;
    private Label _densityToast = null!;
    private double _densityToastTimer;
    private Label _alertLabel = null!;
    private Label _alertAction = null!;
    private PanelContainer _alertRoot = null!;
    private bool _hasRenderedAlert;
    private readonly System.Collections.Generic.Dictionary<FlightNavigationMode, Label> _navLabels = new();

    private Control _leftRoot = null!;
    private Control _rightRoot = null!;
    private Control _phaseRoot = null!;
    private Control _bottomRoot = null!;
    private Control _timeRoot = null!;
    private EngineGridHUD _engineGrid = null!;
    private AttitudeNavball _navball = null!;
    private AttitudeDataStrip _attitudeStrip = null!;
    private FlightBroadcastHUD _broadcast = null!;

    // ── Launch path callout ────────────────────────────────────────────────
    private Label _launchPathLabel = null!;

    // ── Presentation state ─────────────────────────────────────────────────
    private readonly FlightHudPresenter _presenter = new();
    private FlightHudSnapshot? _snapshot;
    private MissionPhase _lastPhase = MissionPhase.PRE_LAUNCH;
    private bool     _maxqSeen;
    private bool     _pastEntryInterface;   // latch: RETRO_BURN after ENTRY → landing slot
    private readonly System.Collections.Generic.List<(double Time, string Text)> _events = new();
    private double _presentationAccumulator = double.MaxValue;
    private FlightNavigationMode? _lastRenderedNavigationMode;
    private MissionPhase? _lastPhaseTrackPhase;
    private bool _lastPhaseTrackAfterEntry;
    private FlightHudViewMode? _lastAppliedViewMode;
    private HudDensity? _lastAppliedHudDensity;

    /// <summary>Dot track mirrors <see cref="MissionPhaseTrack.Sequence"/> (includes COAST + RETRO_BURN).</summary>
    private static readonly MissionPhase[] PhaseSequence =
        MissionPhaseTrack.Sequence.Select(System.Enum.Parse<MissionPhase>).ToArray();

    public static HUDController? Instance { get; private set; }

    public override void _Ready()
    {
        Instance = this;
        BuildLeftPanel();
        BuildRightPanel();
        BuildPhaseBanner();
        BuildBottomBand();
        BuildCountdown();
        BuildDensityToast();

        // Attitude cluster: navball owns CenterBottom; engines/strip are children
        // with local Position so they cannot vanish from a zero-size HBox layout.
        BuildAttitudeCluster();
        _broadcast = new FlightBroadcastHUD { Name = "FlightBroadcastHUD" };
        AddChild(_broadcast);
        _objectives = new MissionObjectivesPanel { Name = "MissionObjectives" };
        AddChild(_objectives);
        _moonIndicator = new MoonIndicator { Name = "MoonIndicator" };
        AddChild(_moonIndicator);
        _targetIndicator = new TargetIndicator { Name = "TargetIndicator" };
        AddChild(_targetIndicator);
        AddChild(new SasModeController { Name = "SasModeController" });
        _landingAid = new LandingAidIndicator { Name = "LandingAidIndicator" };
        AddChild(_landingAid);
        _trainingPanel = new TrainingPanel { Name = "TrainingPanel" };
        AddChild(_trainingPanel);
        _controlHints = new ControlHintBar { Name = "ControlHintBar" };
        AddChild(_controlHints);
        AddChild(new CameraCaption { Name = "CameraCaption" });
    }

    private void BuildAttitudeCluster()
    {
        _navball = new AttitudeNavball { Name = "Navball" };
        _navball.ZIndex = 30;
        AddChild(_navball);
        // The fixed heading tape ends at y=194. Reserve two independent text
        // rows below it; the original 202 px height drew target pitch on the tape.
        _navball.CustomMinimumSize = new Vector2(184f, 232f);
        _navball.Size = _navball.CustomMinimumSize;

        _engineGrid = new EngineGridHUD { Name = "EngineGridHUD" };
        _attitudeStrip = new AttitudeDataStrip { Name = "AttitudeDataStrip" };
        // Parent to the navball so the trio moves as one instrument.
        _navball.AddChild(_engineGrid);
        _navball.AddChild(_attitudeStrip);

        // Local coords: navball origin is its top-left. Place boards beside the disc.
        const float gap = 10f;
        float navW = 2f * 78f + 28f; // matches AttitudeNavball.Radius
        _engineGrid.Position = new Vector2(-(EngineGridHUD.BoardWidth + gap), 8f);
        _attitudeStrip.Position = new Vector2(navW + gap, 8f);
        _engineGrid.Size = new Vector2(EngineGridHUD.BoardWidth, EngineGridHUD.BoardHeightCompact);
        // Long failure values (RESTART LIMIT) must not run through the FAIL caption. The
        // strip owns its own height: the entry block only fits outside Clean density.
        _attitudeStrip.Size = new Vector2(176f, AttitudeDataStrip.BoardHeight);
        _attitudeStrip.ApplyDensityLayout(force: true);
    }

    private void BuildDensityToast()
    {
        var center = new CenterContainer();
        center.SetAnchorsPreset(LayoutPreset.CenterTop);
        center.GrowHorizontal = GrowDirection.Both;
        center.OffsetTop = 132;
        center.MouseFilter = MouseFilterEnum.Ignore;
        AddChild(center);

        _densityToast = new Label { Text = "" };
        _densityToast.HorizontalAlignment = HorizontalAlignment.Center;
        InterfaceTheme.ApplyMono(_densityToast, 12);
        _densityToast.AddThemeColorOverride("font_color", InterfaceTheme.Text);
        _densityToast.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.9f));
        _densityToast.AddThemeConstantOverride("outline_size", 5);
        center.AddChild(_densityToast);
        _densityToastRoot = center;
        center.Visible = false;
    }

    private CenterContainer _densityToastRoot = null!;
    private MissionObjectivesPanel _objectives = null!;
    private MoonIndicator _moonIndicator = null!;
    private TargetIndicator _targetIndicator = null!;
    private LandingAidIndicator _landingAid = null!;
    private TrainingPanel _trainingPanel = null!;
    private ControlHintBar _controlHints = null!;

    public override void _ExitTree()
    {
        LatestSnapshot = null;
        if (ReferenceEquals(Instance, this)) Instance = null;
    }

    // ── Panel construction ──────────────────────────────────────────────────

    private void BuildLeftPanel()
    {
        var panel = MakePanel();
        panel.Name = "FlightLoadsPanel";
        _leftRoot = panel;
        panel.AddThemeStyleboxOverride("panel", InterfaceTheme.Shade(InterfaceTheme.ShadeFrom.Left));
        panel.OffsetLeft = 0; panel.OffsetTop = FlightPauseMenu.HudTopInset + 6;
        AddChild(panel);

        var vbox = new VBoxContainer();
        vbox.AddThemeConstantOverride("separation", 6);
        panel.AddChild(vbox);

        vbox.AddChild(MakeHeader("FLIGHT"));
        _vspeedValue    = AddRow(vbox, "VERT SPEED", "—");
        _gValue         = AddRow(vbox, "G-FORCE", "—");
        _qValue         = AddRow(vbox, "DYN PRESS q", "—");
        _pitchValue     = AddRow(vbox, "FLIGHT PITCH", "—");
        _hdgValue       = AddRow(vbox, "HEADING", "—");
        _downrangeValue = AddRow(vbox, "DOWNRANGE", "—");

        _maxqFlag = new Label { Text = "" };
        InterfaceTheme.ApplyLabel(_maxqFlag, 13);
        _maxqFlag.AddThemeColorOverride("font_color", WarnCol);
        _maxqFlag.Visible = false;
        vbox.AddChild(_maxqFlag);
    }

    private void BuildRightPanel()
    {
        var panel = MakePanel();
        panel.Name = "FlightOrbitPanel";
        _rightRoot = panel;
        panel.AddThemeStyleboxOverride("panel", InterfaceTheme.Shade(InterfaceTheme.ShadeFrom.Right));
        panel.SetAnchorsPreset(LayoutPreset.TopRight);
        panel.GrowHorizontal = GrowDirection.Begin;
        panel.OffsetRight = 0; panel.OffsetTop = FlightPauseMenu.HudTopInset + 6;
        AddChild(panel);

        var vbox = new VBoxContainer();
        vbox.AddThemeConstantOverride("separation", 6);
        panel.AddChild(vbox);

        vbox.AddChild(MakeHeader("ORBIT / VEHICLE"));
        _massValue = AddRow(vbox, "MASS", "—");
        _dvValue   = AddRow(vbox, "STAGE Δv", "—");
        _apValue   = AddRow(vbox, "APOAPSIS", "—", valueFontSize: 22);
        _peValue   = AddRow(vbox, "PERIAPSIS", "—", valueFontSize: 22);
        _apValue.Name = "ApoapsisValue";
        _peValue.Name = "PeriapsisValue";

        // Aviso de trayectoria suborbital: parte del bloque de órbita (en el VBox), por lo
        // que nunca solapa otros paneles. Vacío salvo cuando la periapsis cae bajo superficie.
        // Suborbital-trajectory warning: part of the orbit block (inside the VBox), so it never
        // overlaps other panels. Empty unless periapsis falls below the surface.
        _suborbitalWarn = new Label { Text = "" };
        InterfaceTheme.ApplyLabel(_suborbitalWarn, 12);
        _suborbitalWarn.AddThemeColorOverride("font_color", FuelLowCol);
        _suborbitalWarn.Visible = false;
        _suborbitalWarn.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _suborbitalWarn.CustomMinimumSize = new Vector2(246, 0);
        vbox.AddChild(_suborbitalWarn);

        (_lfFill, _lfValue, _lfTrackW) = AddGauge(vbox, "LIQUID FUEL", FuelCol);
        (_oxFill, _oxValue, _oxTrackW) = AddGauge(vbox, "OXIDIZER", OxCol);

        // Empty until something has happened.
        _eventRoot = new VBoxContainer { Visible = false };
        _eventRoot.AddThemeConstantOverride("separation", 6);
        vbox.AddChild(new Control { CustomMinimumSize = new Vector2(0, 4) });
        vbox.AddChild(_eventRoot);
        _eventRoot.AddChild(MakeHeader("EVENT LOG"));
        _eventLog = new Label { Text = "" };
        InterfaceTheme.ApplyMono(_eventLog, 13);
        InterfaceTheme.ShadeText(_eventLog);
        _eventLog.AddThemeColorOverride("font_color", LabelDim);
        _eventRoot.AddChild(_eventLog);
    }

    private void BuildPhaseBanner()
    {
        var center = new PanelContainer();
        _phaseRoot = center;
        center.Name = "FlightPhaseBanner";
        center.SetAnchorsPreset(LayoutPreset.CenterTop);
        center.GrowHorizontal = GrowDirection.Both;
        center.OffsetLeft = -340;
        center.OffsetTop = 10;
        center.OffsetRight = 340;
        center.AddThemeStyleboxOverride("panel", InterfaceTheme.Shade(
            InterfaceTheme.ShadeFrom.Centre, 0.70f, 90, 90, 10));
        center.MouseFilter = MouseFilterEnum.Ignore;
        AddChild(center);

        var vbox = new VBoxContainer();
        vbox.Alignment = BoxContainer.AlignmentMode.Center;
        vbox.AddThemeConstantOverride("separation", 6);
        center.AddChild(vbox);

        // The phase title owns its own row. Alerts are deliberately mounted below in
        // AlertLane so a critical alert can never share a line with the phase title.
        var phaseTitle = new VBoxContainer { Name = "PhaseTitle" };
        phaseTitle.AddThemeConstantOverride("separation", 2);
        vbox.AddChild(phaseTitle);

        _phaseLabel = new Label { Text = "PRE-LAUNCH", Name = "PhaseTitleLabel" };
        _phaseLabel.HorizontalAlignment = HorizontalAlignment.Center;
        InterfaceTheme.ApplyLabel(_phaseLabel, 27);
        _phaseLabel.AddThemeColorOverride("font_color", PhaseColor(MissionPhase.PRE_LAUNCH));
        InterfaceTheme.ShadeText(_phaseLabel);
        phaseTitle.AddChild(_phaseLabel);

        _launchPathLabel = new Label { Text = "" };
        _launchPathLabel.HorizontalAlignment = HorizontalAlignment.Center;
        InterfaceTheme.ApplyLabel(_launchPathLabel, 15);
        InterfaceTheme.ShadeText(_launchPathLabel);
        _launchPathLabel.AddThemeColorOverride("font_color", LabelDim);
        _launchPathLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _launchPathLabel.CustomMinimumSize = new Vector2(580, 0);
        vbox.AddChild(_launchPathLabel);

        // UX-014: the one place ascent-guidance and EDL status may speak. AscentController
        // and EDLController no longer draw banners of their own; they publish here.
        _guidanceLabel = new Label { Text = "" };
        _guidanceLabel.HorizontalAlignment = HorizontalAlignment.Center;
        InterfaceTheme.ApplyBody(_guidanceLabel, 14);
        InterfaceTheme.ShadeText(_guidanceLabel);
        _guidanceLabel.AddThemeColorOverride("font_color", LabelDim);
        _guidanceLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _guidanceLabel.CustomMinimumSize = new Vector2(580, 0);
        vbox.AddChild(_guidanceLabel);

        // R12: booster return is a parallel vehicle — keep Ship mission phase intact
        // and publish Super Heavy status on its own line under Ship guidance.
        _boosterLabel = new Label { Text = "" };
        _boosterLabel.HorizontalAlignment = HorizontalAlignment.Center;
        InterfaceTheme.ApplyBody(_boosterLabel, 14);
        InterfaceTheme.ShadeText(_boosterLabel);
        _boosterLabel.AddThemeColorOverride("font_color", InterfaceTheme.Warning);
        _boosterLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _boosterLabel.CustomMinimumSize = new Vector2(580, 0);
        vbox.AddChild(_boosterLabel);

        var nav = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        nav.AddThemeConstantOverride("separation", 12);
        vbox.AddChild(nav);
        _navRow = nav;
        foreach (FlightNavigationMode mode in System.Enum.GetValues<FlightNavigationMode>())
        {
            var label = new Label { Text = mode.ToString().ToUpperInvariant() };
            label.AddThemeColorOverride("font_color", InterfaceTheme.TextMuted);
            InterfaceTheme.ApplyLabel(label, 13);
            nav.AddChild(label);
            _navLabels[mode] = label;
        }

        // AlertLane is a separate visual region from PhaseTitle. It has exactly two
        // rows: a compact severity/title summary and a detail/action row. Keeping each
        // row to one visible line prevents critical text from pushing the flight phase
        // title onto the same line or expanding the banner unpredictably.
        _alertRoot = new PanelContainer
        {
            Name = "AlertLane",
            CustomMinimumSize = new Vector2(580, 0),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Visible = false,
        };
        _alertRoot.AddThemeStyleboxOverride("panel", new StyleBoxEmpty { ContentMarginTop = 2 });
        var alertBox = new VBoxContainer { Name = "AlertRows" };
        alertBox.AddThemeConstantOverride("separation", 2);
        _alertRoot.AddChild(alertBox);

        _alertLabel = new Label
        {
            Name = "AlertSummary",
            Text = "",
            HorizontalAlignment = HorizontalAlignment.Center,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            MaxLinesVisible = 1,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimWordEllipsis,
        };
        InterfaceTheme.ApplyLabel(_alertLabel, 17);
        InterfaceTheme.ShadeText(_alertLabel);
        alertBox.AddChild(_alertLabel);

        _alertAction = new Label
        {
            Name = "AlertDetail",
            Text = "",
            HorizontalAlignment = HorizontalAlignment.Center,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            MaxLinesVisible = 2,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimWordEllipsis,
        };
        InterfaceTheme.ApplyBody(_alertAction, 13);
        InterfaceTheme.ShadeText(_alertAction);
        _alertAction.AddThemeColorOverride("font_color", LabelDim);
        alertBox.AddChild(_alertAction);
        vbox.AddChild(_alertRoot);

        _phaseTrack = new HBoxContainer();
        _phaseTrack.Alignment = BoxContainer.AlignmentMode.Center;
        _phaseTrack.AddThemeConstantOverride("separation", 4);
        vbox.AddChild(_phaseTrack);
        foreach (var _ in PhaseSequence)
        {
            var dot = new ColorRect
            {
                CustomMinimumSize = new Vector2(18, 2),
                Color = GaugeTrack,
            };
            _phaseDots.Add(dot);
            _phaseTrack.AddChild(dot);
        }
    }

    // Big centred bottom telemetry band: SPEED · ALTITUDE · T+.
    private void BuildBottomBand()
    {
        // SPEED y ALTITUDE flanquean el navball (centro-abajo, ~190 px de ancho): un hueco
        // central amplio deja la esfera entre ambos sin solaparse. El reloj T+ se coloca
        // como etiqueta independiente justo ENCIMA del navball para no quedar tapado.
        // SPEED and ALTITUDE flank the centre-bottom navball (~190 px wide) with a wide gap;
        // the T+ clock is a separate label ABOVE the navball so the disc never covers it.
        var center = new CenterContainer();
        _bottomRoot = center;
        center.SetAnchorsPreset(LayoutPreset.BottomWide);
        center.GrowVertical = GrowDirection.Begin;
        center.OffsetBottom = -32;
        center.MouseFilter = MouseFilterEnum.Ignore;
        AddChild(center);

        var hbox = new HBoxContainer();
        hbox.AddThemeConstantOverride("separation", 260);
        hbox.Alignment = BoxContainer.AlignmentMode.Center;
        center.AddChild(hbox);

        _bigSpeed = AddBigStat(hbox, "SURFACE SPEED", "0", "KM/H · VERT — 0 M/S");
        _bigAlt   = AddBigStat(hbox, "ALTITUDE", "0.0", "KM");

        // T+ clock — centred, above the navball disc.
        var timeCenter = new CenterContainer();
        _timeRoot = timeCenter;
        timeCenter.SetAnchorsPreset(LayoutPreset.BottomWide);
        timeCenter.GrowVertical = GrowDirection.Begin;
        timeCenter.OffsetBottom = -220;
        timeCenter.MouseFilter = MouseFilterEnum.Ignore;
        AddChild(timeCenter);

        var timeBox = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        timeCenter.AddChild(timeBox);
        _bigTime = AddBigStat(timeBox, "T+", "00:00:00", "");
    }

    private Label AddBigStat(HBoxContainer parent, string caption, string value, string unit)
    {
        var vbox = new VBoxContainer();
        vbox.Alignment = BoxContainer.AlignmentMode.Center;
        vbox.AddThemeConstantOverride("separation", 0);

        var cap = new Label { Text = caption };
        cap.HorizontalAlignment = HorizontalAlignment.Center;
        InterfaceTheme.ApplyLabel(cap, 13);
        cap.AddThemeColorOverride("font_color", LabelDim);
        cap.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.8f));
        cap.AddThemeConstantOverride("outline_size", 4);
        vbox.AddChild(cap);

        // The band carries no panel, so the outline is what keeps a quiet white number
        // readable over a bright horizon. Digits are monospaced so the value cannot
        // wobble as it counts.
        var val = new Label { Text = value };
        val.HorizontalAlignment = HorizontalAlignment.Center;
        InterfaceTheme.ApplyMono(val, 34);
        val.AddThemeColorOverride("font_color", ValueBright);
        val.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.85f));
        val.AddThemeConstantOverride("outline_size", 6);
        vbox.AddChild(val);

        if (unit.Length > 0)
        {
            var u = new Label { Text = unit };
            u.HorizontalAlignment = HorizontalAlignment.Center;
            InterfaceTheme.ApplyLabel(u, 12);
            u.AddThemeColorOverride("font_color", LabelDim);
            u.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.8f));
            u.AddThemeConstantOverride("outline_size", 3);
            vbox.AddChild(u);
        }
        parent.AddChild(vbox);
        return val;
    }

    private void BuildCountdown()
    {
        var center = new CenterContainer();
        center.SetAnchorsPreset(LayoutPreset.Center);
        center.OffsetTop = -178;
        center.MouseFilter = MouseFilterEnum.Ignore;
        AddChild(center);

        var vbox = new VBoxContainer();
        vbox.Alignment = BoxContainer.AlignmentMode.Center;
        vbox.AddThemeConstantOverride("separation", 2);
        center.AddChild(vbox);

        _countdownLabel = new Label { Text = "" };
        _countdownLabel.HorizontalAlignment = HorizontalAlignment.Center;
        InterfaceTheme.ApplyMono(_countdownLabel, 44);
        _countdownLabel.AddThemeColorOverride("font_color", WarnCol);
        _countdownLabel.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.9f));
        _countdownLabel.AddThemeConstantOverride("outline_size", 7);
        vbox.AddChild(_countdownLabel);

        _countdownMilestone = new Label { Text = "" };
        _countdownMilestone.HorizontalAlignment = HorizontalAlignment.Center;
        InterfaceTheme.ApplyLabel(_countdownMilestone, 15);
        _countdownMilestone.AddThemeColorOverride("font_color", LabelDim);
        _countdownMilestone.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.85f));
        _countdownMilestone.AddThemeConstantOverride("outline_size", 6);
        vbox.AddChild(_countdownMilestone);

        center.Visible = false;
        _countdownRoot = center;
    }
    private CenterContainer _countdownRoot = null!;

    private void OnReentryDemoPressed()
    {
        if (SimulationBridge.Instance?.IsGuidedStarshipExploration == true) return;
        if (SimulationBridge.Instance?.BeginReentryDemonstration() != true) return;
        PushToast("REENTRY DEMO");
    }

    // ── Widget factories ────────────────────────────────────────────────────

    private static PanelContainer MakePanel()
    {
        var sb = InterfaceTheme.PanelStyle(0.88f, 14, 11);
        var panel = new PanelContainer();
        panel.AddThemeStyleboxOverride("panel", sb);
        panel.CustomMinimumSize = new Vector2(278, 0);
        panel.MouseFilter = MouseFilterEnum.Ignore;
        return panel;
    }

    /// <summary>Block heading: condensed caps over a hairline rule, no accent colour.</summary>
    private static Control MakeHeader(string text)
    {
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 3);

        var lbl = new Label { Text = HudText.Get(text) };
        InterfaceTheme.ApplyLabel(lbl, 17);
        InterfaceTheme.ShadeText(lbl);
        lbl.AddThemeColorOverride("font_color", ValueBright);
        box.AddChild(lbl);
        box.AddChild(new ColorRect
        {
            Color = InterfaceTheme.EdgeStrong,
            CustomMinimumSize = new Vector2(0, 1),
            MouseFilter = MouseFilterEnum.Ignore,
        });
        return box;
    }

    private static Label AddRow(VBoxContainer parent, string caption, string initial, int valueFontSize = 15)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 8);

        var cap = new Label { Text = HudText.Get(caption) };
        InterfaceTheme.ApplyLabel(cap, 14);
        InterfaceTheme.ShadeText(cap);
        cap.AddThemeColorOverride("font_color", LabelDim);
        cap.CustomMinimumSize = new Vector2(118, 0);
        row.AddChild(cap);

        // Numeric readouts are monospaced so a changing digit never shifts the column.
        var val = new Label { Text = initial };
        InterfaceTheme.ApplyMono(val, valueFontSize);
        InterfaceTheme.ShadeText(val);
        val.AddThemeColorOverride("font_color", ValueBright);
        val.HorizontalAlignment = HorizontalAlignment.Right;
        val.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        row.AddChild(val);

        parent.AddChild(row);
        return val;
    }

    private static (ColorRect fill, Label value, float trackWidth) AddGauge(
        VBoxContainer parent, string caption, Color fillColor)
    {
        const float TrackW = 246f, TrackH = 4f;
        var value = AddRow(parent, caption, "0 t");

        var track = new ColorRect
        {
            CustomMinimumSize = new Vector2(TrackW, TrackH),
            Color = GaugeTrack,
        };
        track.MouseFilter = MouseFilterEnum.Ignore;

        var fill = new ColorRect
        {
            Color = fillColor,
            Size = new Vector2(0, TrackH),
            Position = Vector2.Zero,
        };
        fill.MouseFilter = MouseFilterEnum.Ignore;
        track.AddChild(fill);

        parent.AddChild(track);
        return (fill, value, TrackW);
    }

    // ── Per-frame update ────────────────────────────────────────────────────

    public override void _Process(double delta)
    {
        var bridge   = SimulationBridge.Instance;
        var vessel   = bridge?.ActiveVessel;
        var universe = bridge?.Universe;
        var mission  = MissionManager.Instance;
        if (bridge == null || vessel == null || universe == null) return;

        if (!bridge.IsGuidedStarshipExploration)
        {
            // ── Attitude / throttle ─────────────────────────────────────────────
            // Crewed craft fly an onboard FCS: stick writes the vessel directly and
            // must not be gated by ground LOS/blackout. An uncrewed craft is flown from
            // the ground through GroundCommandRelay (light-time + link drop).
            double pitchIn = 0, yawIn = 0, rollIn = 0;
            if (Input.IsKeyPressed(Key.W)) pitchIn += 1.0;
            if (Input.IsKeyPressed(Key.S)) pitchIn -= 1.0;
            if (Input.IsKeyPressed(Key.A)) yawIn   -= 1.0;
            if (Input.IsKeyPressed(Key.D)) yawIn   += 1.0;
            if (Input.IsKeyPressed(Key.Q)) rollIn  -= 1.0;
            if (Input.IsKeyPressed(Key.E)) rollIn  += 1.0;
            var stick = new Vector3d(pitchIn, yawIn, rollIn);

            bool groundUplink = SystemsController.Instance is { } systems
                && PilotCommandRouting.UsesGroundUplink(systems.CrewInControl, vessel.StructuralControlLost);

            // Onboard (crewed) or structural dead-stick (Vessel.Tick zeros authority): local write.
            // Unmanned only: ground relay. An idle stick does not overwrite an engaged
            // autopilot's command, which it refreshes on its own control clock.
            bool pilotHasInput = stick.MagnitudeSquared > 0.0;
            if (pilotHasInput || !bridge.IsAttitudeAutopilotEngaged())
            {
                if (groundUplink)
                    SystemsController.Instance!.SubmitGroundAttitude(stick);
                else
                    vessel.PitchYawRoll = stick;
            }

            // ── Hold-throttle (despegue manual) ─────────────────────────────────
            // [Z] mantenida: en tierra arranca la ignición (suelta el clamp al commit);
            // ya en vuelo, sube el throttle de forma progresiva. [X] mantenida lo baja.
            // Hold [Z]: on the pad starts ignition (releases hold-down at commit-to-launch);
            // already flying, spools the throttle up. Hold [X] spools it down.
            if (Input.IsPhysicalKeyPressed(Key.Z))
            {
                if (vessel.IsGroundHeld || bridge.IsIgnitionActive) bridge.Ignite();
                else if (groundUplink)
                    SystemsController.Instance!.SubmitGroundThrottleDelta(0.5 * delta);
                else
                    bridge.ThrottleUp(delta);
            }
            else if (Input.IsPhysicalKeyPressed(Key.X))
            {
                if (groundUplink)
                    SystemsController.Instance!.SubmitGroundThrottleDelta(-0.5 * delta);
                else
                    bridge.ThrottleDown(delta);
            }

            // ── Translation RCS (rendezvous and docking) ────────────────────────
            // Arrows move along the nose (up/down) and sideways (left/right); Page Up/Down
            // move along the body's third axis. Mission Control owns the command while flying.
            if (HistoricalFlightProfileController.Instance?.IsEngaged != true)
            {
                double fore = 0, lateral = 0, normal = 0;
                if (Input.IsKeyPressed(Key.Up)) fore += 1.0;
                if (Input.IsKeyPressed(Key.Down)) fore -= 1.0;
                if (Input.IsKeyPressed(Key.Right)) lateral += 1.0;
                if (Input.IsKeyPressed(Key.Left)) lateral -= 1.0;
                if (Input.IsKeyPressed(Key.Pageup)) normal += 1.0;
                if (Input.IsKeyPressed(Key.Pagedown)) normal -= 1.0;
                // Shift: fine control at 20 % thrust for the last metres (KSP's fine controls).
                double fine = Input.IsKeyPressed(Key.Shift) ? 0.2 : 1.0;
                vessel.TranslationCommand = SystemsController.Instance?.RefusesCommands == true
                    ? Vector3d.Zero
                    : new Vector3d(lateral, fore, normal) * fine;
            }

        }

        // Toast expiry remains wall-clock driven even while the heavy presentation
        // snapshot is cadence-limited below.
        UpdateDensityToast(delta);

        var viewMode = MapViewController.Instance?.Visible == true
            ? FlightHudViewMode.Map
            : CameraController.Instance?.IsCockpitView == true
                ? FlightHudViewMode.Cockpit
                : FlightHudViewMode.Exterior;
        string phaseName = (mission?.Phase ?? MissionPhase.PRE_LAUNCH).ToString();
        if (bridge.Flight14Preview is { IsObservingBooster: true } focusedBooster)
            phaseName = focusedBooster.Run.BoosterReturnController?.Phase switch
            {
                Exosphere.Simulation.Flight.Flight14BoosterReturnPhase.Flip or Exosphere.Simulation.Flight.Flight14BoosterReturnPhase.Boostback => "ASCENT_SH",
                Exosphere.Simulation.Flight.Flight14BoosterReturnPhase.Coast => "AERO_DESCENT",
                Exosphere.Simulation.Flight.Flight14BoosterReturnPhase.Landing => "RETRO_BURN",
                Exosphere.Simulation.Flight.Flight14BoosterReturnPhase.WaterEntry or Exosphere.Simulation.Flight.Flight14BoosterReturnPhase.ContactObserved => "LANDED",
                _ => "COAST",
            };
        bool hasNavigationTarget = MapViewController.Instance?.HasNavigationTarget == true;
        bool presentationBoundaryChanged = _snapshot == null
            || _snapshot.VesselId != vessel.Id
            || _snapshot.MissionPhase != phaseName
            || _snapshot.ViewMode != viewMode;
        _presentationAccumulator += System.Math.Max(0.0, delta);
        if (!presentationBoundaryChanged
            && _presentationAccumulator < PresentationRefreshPeriodSeconds)
            return;
        _presentationAccumulator %= PresentationRefreshPeriodSeconds;

        _snapshot = bridge.Flight14Preview is { IsObservingBooster: true } retiredPreview
            && retiredPreview.Run.BoosterReturnController is { FlightTerminationTriggered: true } retiredController
            ? _presenter.CaptureRetiredBooster(retiredController, retiredPreview.Run.Earth.Id,
                retiredPreview.Run.Controller.LiftoffEpoch, universe.TimeScale, viewMode)
            : _presenter.Capture(
            universe,
            vessel,
            phaseName,
            viewMode,
            hasNavigationTarget);
        var snapshot = _snapshot;
        LatestSnapshot = snapshot;

        _vspeedValue.Text = $"{snapshot.VerticalSpeedMps:+0.0;-0.0} m/s";
        _gValue.Text = double.IsFinite(snapshot.ProperAccelerationG) ? $"{snapshot.ProperAccelerationG:F2} g" : "—";
        _gValue.AddThemeColorOverride(
            "font_color", snapshot.ProperAccelerationG > 4.0 ? WarnCol : ValueBright);
        _qValue.Text = double.IsFinite(snapshot.DynamicPressurePa) ? $"{snapshot.DynamicPressurePa / 1000.0:F1} kPa" : "—";
        _pitchValue.Text = snapshot.SurfaceSpeedMps > 0.5 && double.IsFinite(snapshot.FlightPathAngleDeg)
            ? $"{snapshot.FlightPathAngleDeg:F0}°"
            : "—";
        _hdgValue.Text = snapshot.SurfaceSpeedMps > 0.5 && double.IsFinite(snapshot.HeadingDeg)
            ? $"{snapshot.HeadingDeg:F0}°"
            : "—";
        _downrangeValue.Text = snapshot.HasDownrangeReference
            ? FormatDistance(snapshot.DownrangeM)
            : "—";

        if (mission?.Phase == MissionPhase.MAX_Q)
        {
            _maxqFlag.Text = "MAX-Q";
            _maxqFlag.AddThemeColorOverride("font_color", WarnCol);
            _maxqSeen = true;
        }
        else if (_maxqSeen)
        {
            // A milestone the vehicle has cleared: the one place a pale green belongs.
            _maxqFlag.Text = HudText.Get("MAX-Q PASSED");
            _maxqFlag.AddThemeColorOverride("font_color", InterfaceTheme.Success);
        }
        else _maxqFlag.Text = "";
        _maxqFlag.Visible = _maxqFlag.Text.Length > 0;

        _massValue.Text = $"{snapshot.TotalMassKg / 1000.0:F1} t";
        _dvValue.Text = snapshot.StageDeltaVMps > 0.0
            ? $"{snapshot.StageDeltaVMps:N0} m/s"
            : "—";
        _apValue.Text = snapshot.ApoapsisAltitudeM is { } apoapsis
            ? FormatDistance(apoapsis)
            : "—";
        var trajectoryAlert = snapshot.Alerts.FirstOrDefault(a => a.Code == "TRAJECTORY");
        bool expectedArc = trajectoryAlert is not { Severity: not FlightAlertSeverity.Advisory };
        if (snapshot.IsImpactTrajectory)
        {
            // Every launch flies a suborbital arc until insertion; only a falling one is an alarm.
            _peValue.Text = HudText.Get(expectedArc ? "SUBORBITAL" : "IMPACT");
            _peValue.AddThemeColorOverride("font_color", expectedArc ? ValueBright : FuelLowCol);
        }
        else
        {
            _peValue.Text = snapshot.PeriapsisAltitudeM is { } periapsis
                ? FormatDistance(periapsis)
                : "—";
            _peValue.AddThemeColorOverride("font_color", ValueBright);
        }
        _suborbitalWarn.Text = trajectoryAlert != null && !expectedArc
            ? HudText.Get("SUBORBITAL / IMPACT TRAJECTORY")
            : "";
        _suborbitalWarn.Visible = _suborbitalWarn.Text.Length > 0;

        double peAlt = snapshot.PeriapsisAltitudeM ?? double.NaN;
        var refBody = universe.GetDominantBody(vessel.Position);
        double atmoMax = refBody.Atmosphere?.MaxAltitude ?? double.NaN;

        _lfValue.Text = $"{snapshot.LiquidFuelKg / 1000.0:F1} t";
        _oxValue.Text = $"{snapshot.OxidizerKg / 1000.0:F1} t";
        _lfFill.Size = new Vector2(
            _lfTrackW * (float)System.Math.Clamp(snapshot.LiquidFuelFraction, 0, 1), 4);
        _oxFill.Size = new Vector2(
            _oxTrackW * (float)System.Math.Clamp(snapshot.OxidizerFraction, 0, 1), 4);
        _lfFill.Color = snapshot.LiquidFuelFraction < 0.12 ? FuelLowCol : FuelCol;
        _oxFill.Color = snapshot.OxidizerFraction < 0.12 ? FuelLowCol : OxCol;

        _bigSpeed.Text = $"{snapshot.SurfaceSpeedMps * 3.6:N0}";
        string verticalDirection = snapshot.VerticalSpeedMps switch
        {
            > 0.05 => "↑",
            < -0.05 => "↓",
            _ => "—",
        };
        ((Label)_bigSpeed.GetParent().GetChild(2)).Text =
            $"KM/H · VERT {verticalDirection} {System.Math.Abs(snapshot.VerticalSpeedMps):N0} M/S";
        _bigAlt.Text = snapshot.AltitudeM >= 1000
            ? $"{snapshot.AltitudeM / 1000.0:F1}"
            : $"{snapshot.AltitudeM:F0}";
        ((Label)_bigAlt.GetParent().GetChild(2)).Text =
            snapshot.AltitudeM >= 1000 ? "KM" : "M";
        _bigTime.Text = FormatClock(snapshot.MissionTimeS);
        _broadcast.UpdateFromSnapshot(snapshot, PresentationRefreshPeriodSeconds);
        RenderNavigationAndAlerts(snapshot);

        if (mission != null)
        {
            UpdateEntryInterfaceLatch(mission.Phase);
            _phaseLabel.Text = SimulationBridge.Instance?.Flight14Preview?.Run.PoweredReturnController?.Landing?.Phase
                is Exosphere.Simulation.Flight.Flight14LandingPhase.WaterEntry or Exosphere.Simulation.Flight.Flight14LandingPhase.SplashdownReached
                ? HudText.Get("WATER ENTRY / ESTIMATE") : FormatPhase(mission);
            _phaseLabel.AddThemeColorOverride("font_color", PhaseColor(mission.Phase));
            UpdatePhaseTrack(mission.Phase);
            UpdateEventLog(mission, universe);
            UpdateCountdown(mission);
            UpdateLaunchPathCallout(mission, bridge, snapshot);
            UpdateDeorbitEdlCue(mission, peAlt, atmoMax, snapshot.TimeToPeriapsisS);
            UpdateControlAuthorityCue(vessel, mission);
        }
        UpdateGuidanceLine();
        if (bridge.Flight14Preview is { IsObservingBooster: true } boosterPreview)
        {
            _phaseLabel.Text = "SUPER HEAVY / " + (boosterPreview.Run.BoosterReturnController is { } observed
                ? HudText.BoosterPhase(observed) : boosterPreview.ObservedPhase.ToUpperInvariant());
            _launchPathLabel.Text = HudText.Get("GULF SPLASHDOWN / ENGINEERING ESTIMATE");
        }
        UpdateBoosterLine();
        _attitudeStrip.UpdateFromSnapshot(snapshot);
        ApplyViewMode(snapshot.ViewMode);
        LeftColumnTop = EDLController.Instance is { IsPresentationActive: true } descent
            ? descent.LeftColumnBottom + 10
            : _leftRoot.Visible
            ? _leftRoot.Position.Y + _leftRoot.Size.Y + 10 : FlightPauseMenu.HudTopInset + 6;
        _objectives.OffsetTop = _trainingPanel.OffsetTop = LeftColumnTop;
    }

    /// <summary>
    /// UX-014 consolidation: the ascent autopilot and the EDL controller used to draw their
    /// own full-screen banners at 21.5% and 16% of viewport height. They now publish a status
    /// line and this is the only place it is rendered. Descent outranks ascent.
    /// Ownership cue: MANUAL / ASCENT / EDL / HISTORICAL.
    /// </summary>
    private void UpdateGuidanceLine()
    {
        if (SimulationBridge.Instance?.Flight14Preview is { } preview)
        {
            _guidanceLabel.Text = preview.IsObservingBooster
                ? HudText.Get("SUPER HEAVY RETURN · AUTOMATIC · ESTIMATED GUIDANCE")
                : preview.ActiveProfileId == Flight15Mission.AscentProfileId
                    ? UiText.Get("flight15_automatic")
                    : HudText.Get("FLIGHT 14 EXPLORATION · AUTOMATIC · ESTIMATED GUIDANCE");
            return;
        }
        if (EDLController.Instance?.BannerStatus is { Length: > 0 } edl)
        {
            // EDL replaces the large reference sidebars. Keep reserve and aero-load
            // safety data visible alongside the dedicated thermal/load instruments.
            _guidanceLabel.Text = _snapshot is { } data
                ? $"{edl}  ·  {HudText.Get("LANDING RESERVE")} {100.0 * System.Math.Min(data.LiquidFuelReserve, data.OxidizerReserve):F0}%"
                    + $"  ·  q {_qValue.Text}"
                : edl;
            return;
        }

        if (AscentController.Instance?.BannerStatus is { Length: > 0 } ascent)
        {
            _guidanceLabel.Text = ascent;
            return;
        }

        if (HistoricalFlightProfileController.Instance?.IsEngaged == true)
        {
            _guidanceLabel.Text = HudText.Get("HISTORICAL") + RadioCue();
            return;
        }

        _guidanceLabel.Text = HudText.Get("MANUAL") + RadioCue();
    }

    /// <summary>Why the ground, or everybody, has lost the vehicle; empty in ordinary flight.</summary>
    private static string RadioCue()
    {
        if (SystemsController.Instance is not { } systems) return "";
        string cue = systems.ControlLimited ? "CONTROL LIMITED"
            : systems.RefusesCommands ? "NO RADIO CONTACT, COMMANDS CANNOT REACH THE CRAFT"
            : !systems.Comms.HasSignal ? "NO RADIO CONTACT, ONBOARD CONTROL CONTINUES"
            : "";
        if (cue.Length > 0) return $"  ·  {HudText.Get(cue)}";
        return systems.GroundDelayActive
            ? $"  ·  {HudText.Get("COMMAND DELAY")} {systems.Comms.SignalDelaySeconds:F1} s"
            : "";
    }

    private void UpdateBoosterLine()
    {
        string? line = BoosterReturnController.Instance?.StatusLine;
        if (SimulationBridge.Instance?.Flight14Preview?.Run.BoosterReturnController is { Booster: not null } booster)
            line = "SUPER HEAVY · " + HudText.BoosterPhase(booster);
        _boosterLabel.Text = string.IsNullOrEmpty(line) ? "" : line!;
    }

    private void UpdateDensityToast(double delta)
    {
        if (_densityToastTimer <= 0.0) return;
        _densityToastTimer -= delta;
        if (_densityToastTimer <= 0.0) _densityToastRoot.Visible = false;
    }

    private void CycleHudDensity()
    {
        var density = UserInterfaceSettings.CycleHudDensity();
        _densityToast.Text = $"HUD  {UiText.Get($"hud_{density.ToString().ToLowerInvariant()}")}   [F3]";
        _densityToastRoot.Visible = true;
        _densityToastTimer = 2.0;
        _lastAppliedHudDensity = null;
        _presentationAccumulator = double.MaxValue;
        ApplyBandScale(density == HudDensity.Full);
    }

    private void RenderNavigationAndAlerts(FlightHudSnapshot snapshot)
    {
        if (_lastRenderedNavigationMode != snapshot.NavigationMode)
        {
            foreach (var (mode, label) in _navLabels)
            {
                bool active = mode == snapshot.NavigationMode;
                label.AddThemeColorOverride("font_color", active ? ValueBright : InterfaceTheme.TextMuted);
            }
            _lastRenderedNavigationMode = snapshot.NavigationMode;
        }

        // The suborbital arc of a launch is reported beside the periapsis, not as an alert.
        var alert = snapshot.Alerts.FirstOrDefault(a => a.Severity != FlightAlertSeverity.Advisory);
        if (alert == null)
        {
            _hasRenderedAlert = false;
            _alertLabel.Text = "";
            _alertAction.Text = "";
            return;
        }

        _hasRenderedAlert = true;
        string acknowledgement = "  " + HudText.Get(alert.Acknowledged ? "ACK" : "F2\u00A0ACK");
        _alertLabel.Text =
            $"{HudText.Get(alert.Severity.ToString().ToUpperInvariant())}  {HudText.Get(alert.Title)}";
        _alertLabel.AddThemeColorOverride(
            "font_color",
            alert.Severity == FlightAlertSeverity.Critical ? FuelLowCol
                : alert.Severity == FlightAlertSeverity.Advisory ? ValueBright : WarnCol);
        _alertAction.Text =
            $"{alert.Value} / {HudText.Get("LIMIT")} {alert.Limit}  ·  {HudText.Get("ACTION:")} {HudText.Get(alert.RecommendedAction)}{acknowledgement}";
    }

    /// <summary>
    /// Composes the camera-derived view mode with the player's HUD density (C3).
    /// View mode still decides what makes sense to draw at all (map/cockpit); density
    /// decides how much of the exterior HUD is worth the screen space.
    /// </summary>
    private void ApplyViewMode(FlightHudViewMode viewMode)
    {
        var density = UserInterfaceSettings.HudDensity;
        bool exterior = viewMode == FlightHudViewMode.Exterior;
        bool cockpit = viewMode == FlightHudViewMode.Cockpit;
        bool full = density == HudDensity.Full;
        bool clean = density == HudDensity.Clean;
        // The cabin has its own displays; the banner joins them only to carry an alert.
        bool banner = (exterior || cockpit && _hasRenderedAlert) && !clean;
        bool criticalOnly = clean && (exterior || cockpit) && HasCriticalAlert();

        // Alert state can change without a view-mode/density transition. Keep this before
        // the layout cache early-return so new alerts appear and cleared alerts disappear.
        _alertRoot.Visible = _hasRenderedAlert && (banner || criticalOnly);

        // Refresh content visibility and geometry even when only camera mode, EDL
        // state, viewport size or alert content changes (not the density setting).
        _phaseRoot.Visible = banner || criticalOnly;
        _launchPathLabel.Visible = banner && _launchPathLabel.Text.Length > 0;
        _guidanceLabel.Visible = banner && _guidanceLabel.Text.Length > 0;
        _boosterLabel.Visible = banner && _boosterLabel.Text.Length > 0;
        _phaseRoot.Size = new Vector2(_phaseRoot.Size.X, 0f);
        bool edlActive = EDLController.Instance?.BannerStatus != null;
        // Automatic flights leave no reference frame to choose.
        _navRow.Visible = banner && full && !edlActive
            && SimulationBridge.Instance?.IsGuidedStarshipExploration != true;
        _leftRoot.Visible = exterior && full && !edlActive;
        _rightRoot.Visible = exterior && full && !edlActive;
        Vector2 viewportSize = GetViewportRect().Size;
        float instrumentScale = Mathf.Clamp(
            Mathf.Min(viewportSize.X / 1600f, viewportSize.Y / 900f), 0.65f, 1f);
        _navball.PivotOffset = _navball.Size * 0.5f;
        _navball.Scale = Vector2.One * instrumentScale;
        float bottom = clean ? -16f : full ? -120f : -90f;
        _navball.SetClusterBottomOffset(
            bottom + _navball.Size.Y * (1f - instrumentScale) * 0.5f);
        bool sideCluster = exterior && (edlActive
            || CameraController.Instance?.Mode == CameraMode.Pad
            || viewportSize.X < 1400f || viewportSize.Y < 800f);
        // Reserve a central sightline to the vehicle. Include the engine panel's
        // left extent instead of measuring only the navball's centre.
        float clusterOffset = sideCluster
            ? (24f + 222f * instrumentScale) - viewportSize.X * 0.5f : 0f;
        _navball.SetClusterHorizontalOffset(clusterOffset);
        // Centered navball needs the clock above its full height; side placement
        // leaves the clock in the open central lane.
        _timeRoot.OffsetBottom = sideCluster ? -220f : -330f;
        _timeRoot.OffsetLeft = sideCluster ? GetViewportRect().Size.X * 0.5f : 0f;
        bool broadcast = exterior && !clean;
        _broadcast.Visible = broadcast;
        if (broadcast)
        {
            float broadcastScale = Mathf.Min(viewportSize.X / 1600f, 1f);
            _broadcast.OffsetTop = -FlightBroadcastHUD.DesignHeight * broadcastScale;
            _navball.Compact = true;
            _navball.Scale = Vector2.One * (0.66f * broadcastScale);
            _navball.SetClusterHorizontalOffset(FlightBroadcastHUD.NavballX * broadcastScale - viewportSize.X * 0.5f);
            _navball.SetClusterBottomOffset(-10f * broadcastScale
                + _navball.Size.Y * (1f - 0.66f * broadcastScale) * 0.5f);
        }

        if (_lastAppliedViewMode == viewMode && _lastAppliedHudDensity == density)
            return;
        _lastAppliedViewMode = viewMode;
        _lastAppliedHudDensity = density;

        // Secondary reference panels (loads/trajectory, orbit/vehicle, event log) are the
        // first thing to go: everything they carry is diagnostic, not fly-the-vehicle data.
        _bottomRoot.Visible = false;
        _timeRoot.Visible = false;
        ApplyBandScale(full);

        _phaseRoot.Visible = banner || criticalOnly;
        _phaseLabel.Visible = banner;
        _launchPathLabel.Visible = banner && _launchPathLabel.Text.Length > 0;
        _guidanceLabel.Visible = banner && _guidanceLabel.Text.Length > 0;
        _boosterLabel.Visible = banner && _boosterLabel.Text.Length > 0;
        // The broadcast timeline already shows progress outside.
        _phaseTrack.Visible = banner && exterior && !broadcast;
        // Keep mission state separate from presentation filtering. Using `&=` here
        // made the visibility one-way: once cockpit/clean hid the countdown, a later
        // return to exterior could not show it again until the node was rebuilt.
        _countdownRoot.Visible = _countdownRequestedVisible
            && (exterior || cockpit) && !clean;

        // The navball survives Clean; engine/telemetry data belongs to the broadcast band.
        bool cluster = exterior;
        bool instruments = exterior && !clean;
        _objectives.DensityAllowed = instruments;
        _moonIndicator.DensityAllowed = instruments;
        _targetIndicator.DensityAllowed = instruments;
        _landingAid.DensityAllowed = instruments;
        _trainingPanel.DensityAllowed = instruments;
        _controlHints.DensityAllowed = instruments;
        _navball.Visible = cluster;
        _navball.ProcessMode = cluster
            ? ProcessModeEnum.Inherit
            : ProcessModeEnum.Disabled;
        _engineGrid.Visible = false;
        _attitudeStrip.Visible = false;
        _engineGrid.ApplyDensityLayout();
        _attitudeStrip.ApplyDensityLayout();
    }

    private bool HasCriticalAlert() =>
        _snapshot?.Alerts.Any(a => a.Severity == FlightAlertSeverity.Critical) == true;

    /// <summary>Legacy metric labels retained for auxiliary layouts.</summary>
    private void ApplyBandScale(bool full)
    {
        if (_bandScaleFull == full) return;
        _bandScaleFull = full;
        foreach (var value in new[] { _bigSpeed, _bigAlt, _bigTime })
        {
            var box = value.GetParent();
            value.AddThemeFontSizeOverride("font_size", full ? 34 : 23);
            for (int i = 0; i < box.GetChildCount(); i++)
            {
                if (box.GetChild(i) is Label label && label != value)
                    label.AddThemeFontSizeOverride("font_size", full ? 13 : 10);
            }
        }
    }

    private bool _bandScaleFull = true;

    /// <summary>
    /// Banner-level control-loss / degraded cue after structural breakup (overrides deorbit line).
    /// </summary>
    private void UpdateControlAuthorityCue(
        Exosphere.Simulation.Vessel vessel, MissionManager mission)
    {
        bool onPad = mission.Phase is MissionPhase.PRE_LAUNCH
            or MissionPhase.COUNTDOWN or MissionPhase.IGNITION;
        if (onPad) return;

        double auth = vessel.ControlAuthorityFactor;
        if (vessel.StructuralControlLost)
        {
            _launchPathLabel.Text = "CONTROL LOST — STRUCTURAL";
            _launchPathLabel.AddThemeColorOverride("font_color", FuelLowCol);
            return;
        }

        if (Exosphere.Simulation.Flight.ControlAuthority.IsDegraded(auth))
        {
            _launchPathLabel.Text = auth <= Exosphere.Simulation.Flight.ControlAuthority.FlapsOnly + 0.01
                ? "CONTROL DEGRADED — FLAPS ONLY"
                : "CONTROL DEGRADED";
            _launchPathLabel.AddThemeColorOverride("font_color", WarnCol);
        }
    }

    private void UpdateEntryInterfaceLatch(MissionPhase phase)
    {
        if (phase is MissionPhase.PRE_LAUNCH or MissionPhase.ORBIT
            or MissionPhase.COUNTDOWN or MissionPhase.IGNITION)
        {
            _pastEntryInterface = false;
            return;
        }

        if (phase is MissionPhase.ENTRY or MissionPhase.PEAK_HEATING
            or MissionPhase.AERO_DESCENT or MissionPhase.FINAL_DESCENT
            or MissionPhase.LANDED or MissionPhase.CAUGHT)
        {
            _pastEntryInterface = true;
        }
    }

    /// <summary>
    /// C3 actionable cue under the phase title for COAST / RETRO_BURN / ORBIT-with-Pe-in-atmo.
    /// Skipped while pad callouts own <see cref="_launchPathLabel"/>. THERMAL stays on EDL overlay.
    /// </summary>
    private void UpdateDeorbitEdlCue(
        MissionManager mission,
        double peAltitudeM,
        double atmosphereMaxAltitudeM,
        double timeToPeriapsisSec)
    {
        bool onPad = mission.Phase is MissionPhase.PRE_LAUNCH
            or MissionPhase.COUNTDOWN or MissionPhase.IGNITION;
        if (onPad)
            return; // UpdateLaunchPathCallout owns the secondary line on the pad.

        bool peInAtmo = MissionPhaseTrack.PeriapsisInAtmosphere(
            peAltitudeM, atmosphereMaxAltitudeM);
        string? cue = MissionPhaseTrack.FormatActionableCue(
            mission.Phase.ToString(),
            peInAtmo,
            timeToPeriapsisSec,
            afterEntryInterface: _pastEntryInterface);

        if (cue == null)
        {
            // Clear only when we previously wrote a deorbit/EDL cue (don't blank pad leftovers
            // after liftoff — those are already cleared by UpdateLaunchPathCallout).
            if (_edlCueShown) _launchPathLabel.Text = "";
            _edlCueShown = false;
            return;
        }

        _edlCueShown = true;
        _launchPathLabel.Text = HudText.EntryCue(cue);
        _launchPathLabel.AddThemeColorOverride("font_color",
            mission.Phase is MissionPhase.RETRO_BURN or MissionPhase.ENTRY
                ? WarnCol
                : Accent);
    }

    private void UpdateLaunchPathCallout(
        MissionManager mission,
        SimulationBridge bridge,
        FlightHudSnapshot snapshot)
    {
        bool onPad = mission.Phase is MissionPhase.PRE_LAUNCH
            or MissionPhase.COUNTDOWN or MissionPhase.IGNITION;
        if (!onPad)
        {
            _launchPathLabel.Text = "";
            return;
        }

        if (mission.IsHoldingForLaunchWindow)
        {
            var span = TimeSpan.FromSeconds(System.Math.Max(0.0,
                mission.LaunchWindowCountdownStart - bridge.Universe.CurrentTime));
            _launchPathLabel.Text = $"LAUNCH WINDOW HOLD / count resumes in {(int)span.TotalHours:00}:{span.Minutes:00}:{span.Seconds:00}";
            _launchPathLabel.AddThemeColorOverride("font_color", LabelDim);
            return;
        }

        if (mission.Phase == MissionPhase.PRE_LAUNCH)
        {
            _launchPathLabel.Text = "AUTO SEQUENCE [L]  ·  MANUAL STARTUP [hold Z]";
            _launchPathLabel.AddThemeColorOverride("font_color", LabelDim);
            return;
        }

        if (bridge.IsIgnitionActive && !mission.IsCountingDown)
        {
            double twr = snapshot.ThrustToWeightRatio;
            double gate = HoldDownReleasePolicy.MinThrustToWeight;
            _launchPathLabel.Text = twr <= gate
                ? $"MANUAL STARTUP / HOLD (TWR {twr:F2} < {gate:F2})"
                : "MANUAL STARTUP / RELEASING CLAMPS";
            _launchPathLabel.AddThemeColorOverride("font_color", WarnCol);
            return;
        }

        if (mission.IsCountingDown)
        {
            double twr = snapshot.ThrustToWeightRatio;
            double gate = HoldDownReleasePolicy.MinThrustToWeight;
            if (mission.Phase == MissionPhase.IGNITION
                && snapshot.IsGroundHeld
                && twr <= gate)
            {
                _launchPathLabel.Text = mission.CountdownTimer <= 0.0
                    ? $"AUTO SEQUENCE / HOLD (TWR {twr:F2} < {gate:F2})"
                    : "AUTO SEQUENCE / ENGINE START";
                _launchPathLabel.AddThemeColorOverride("font_color", WarnCol);
            }
            else if (mission.Phase == MissionPhase.COUNTDOWN)
            {
                int secs = (int)System.Math.Ceiling(mission.CountdownTimer);
                _launchPathLabel.Text = $"AUTO SEQUENCE / T- {secs:00}";
                _launchPathLabel.AddThemeColorOverride("font_color", LabelDim);
            }
            else
            {
                _launchPathLabel.Text = "AUTO SEQUENCE / ENGINE START";
                _launchPathLabel.AddThemeColorOverride("font_color", WarnCol);
            }
        }
    }

    private void UpdateCountdown(MissionManager mission)
    {
        bool show = mission.Phase is MissionPhase.COUNTDOWN or MissionPhase.IGNITION;
        _countdownRequestedVisible = show;
        if (!show) { _countdownRoot.Visible = false; return; }

        // ApplyViewMode will apply the current cockpit/density policy after the
        // mission text is refreshed; the requested state must survive that filter.
        _countdownRoot.Visible = true;
        double t = mission.CountdownTimer;
        int secs = (int)System.Math.Ceiling(t);

        if (secs <= 0)
        {
            // The hold-downs keep the vehicle until the thrust is there.
            _countdownLabel.Text = "IGNITION";
            _countdownLabel.AddThemeColorOverride("font_color", ValueBright);
            _countdownMilestone.Text = "HOLD-DOWN UNTIL FULL THRUST";
        }
        else
        {
            _countdownLabel.Text = $"T- {secs:00}";
            _countdownLabel.AddThemeColorOverride("font_color", WarnCol);
            // SpaceX-style milestone callouts down the count.
            _countdownMilestone.Text = mission.Phase == MissionPhase.IGNITION ? "ENGINE IGNITION" : secs switch
            {
                > 7 => "STARTUP / GO FOR LAUNCH",
                > 4 => "ENGINE CHILL",
                > 2 => "IGNITION SEQUENCE START",
                _   => "ENGINE IGNITION",
            };
        }
    }

    private void UpdateEventLog(MissionManager mission, Exosphere.Simulation.Universe universe)
    {
        var phase = mission.Phase;
        if (phase != _lastPhase)
        {
            // Engines, stages and air loads come from the vehicle; a phase adds only what they do not show.
            string? ev = phase switch
            {
                MissionPhase.LIFTOFF     => "LIFTOFF",
                // A guided flight can be first seen already climbing.
                MissionPhase.ASCENT_SH when _events.Count == 0 => "LIFTOFF",
                MissionPhase.ORBIT       => "ORBIT",
                MissionPhase.COAST       => "COAST",
                MissionPhase.ENTRY       => "ENTRY INTERFACE",
                MissionPhase.PEAK_HEATING => "PEAK HEATING",
                MissionPhase.AERO_DESCENT => "AERO DESCENT",
                MissionPhase.RETRO_BURN  => "RETRO BURN",
                MissionPhase.FINAL_DESCENT => "FINAL DESCENT",
                MissionPhase.LANDED      => "TOUCHDOWN",
                MissionPhase.CAUGHT      => "CAUGHT",
                MissionPhase.CRASHED     => "VEHICLE LOST",
                _ => null,
            };
            // The mission clock starts at liftoff, however late the log first saw the climb.
            if (ev != null)
                _events.Add((ev == "LIFTOFF" ? _broadcast.LaunchEpoch ?? universe.CurrentTime : universe.CurrentTime, HudText.Get(ev)));
            _lastPhase = phase;
        }

        var flown = mission.FlightEvents.Events;
        double? zero = _broadcast.LaunchEpoch
            ?? (mission.IsCountingDown ? universe.CurrentTime + mission.CountdownTimer : null);
        var state = (_events.Count, flown.Count, flown.Count > 0 ? flown[^1] : null, zero.HasValue, _broadcast.LaunchEpoch.HasValue);
        if (state == _writtenLog) return;
        _writtenLog = state;
        _eventRoot.Visible = _events.Count + flown.Count > 0;
        _eventLog.Text = string.Join("\n", _events.Concat(flown.Select(e => (e.TimeS, HudText.Event(e))))
            .OrderByDescending(e => e.Item1).Take(5)
            .Select(e => zero is { } start ? $"{FormatClock(e.Item1 - start)}  {e.Item2}" : e.Item2));
    }

    private (int, int, FlightEvent?, bool, bool) _writtenLog;

    private void UpdatePhaseTrack(MissionPhase current)
    {
        bool afterEntryInterface = _pastEntryInterface && current == MissionPhase.RETRO_BURN;
        if (_lastPhaseTrackPhase == current
            && _lastPhaseTrackAfterEntry == afterEntryInterface)
            return;

        int currentIdx = MissionPhaseTrack.IndexOf(
            current.ToString(),
            afterEntryInterface: afterEntryInterface);
        for (int i = 0; i < _phaseDots.Count; i++)
        {
            if (currentIdx < 0)        _phaseDots[i].Color = GaugeTrack;
            else if (i < currentIdx)   _phaseDots[i].Color = new Color(Accent, 0.45f);
            else if (i == currentIdx)  _phaseDots[i].Color = PhaseColor(current);
            else                       _phaseDots[i].Color = GaugeTrack;
        }
        _lastPhaseTrackPhase = current;
        _lastPhaseTrackAfterEntry = afterEntryInterface;
    }

    /// <summary>
    /// The keys that command the craft. Without a crew aboard they travel by radio, so out of contact
    /// they stop here; whatever was already loaded goes on.
    /// </summary>
    public override void _Input(InputEvent @event)
    {
        if (SystemsController.Instance is not { RefusesCommands: true }
            || @event is not InputEventKey { Pressed: true, Echo: false } key) return;
        bool command = key.Keycode is Key.Space or Key.T or Key.Y or Key.G or Key.H or Key.P
            || key.Keycode is Key.Enter or Key.KpEnter && MapViewController.Instance?.Visible == true;
        if (!command) return;
        PushToast(HudText.Get("NO RADIO CONTACT, COMMAND NOT SENT"));
        GetViewport().SetInputAsHandled();
    }

    // ── Keyboard input ──────────────────────────────────────────────────────
    public override void _UnhandledInput(InputEvent @event)
    {
        var bridge = SimulationBridge.Instance;
        if (bridge == null) return;
        var viewport = GetViewport();
        if (viewport == null) return;

        if (@event is InputEventKey key && key.Pressed && !key.Echo)
        {
            if (bridge.IsGuidedStarshipExploration && key.Keycode is
                (Key.Space or Key.T or Key.L or Key.O or Key.R or Key.V or Key.F5 or Key.F9))
            {
                viewport.SetInputAsHandled();
                return;
            }
            switch (key.Keycode)
            {
                // [Z]/[X] son hold-throttle: se sondean en _Process (mantener para
                // encender/acelerar / bajar). Aquí solo van las acciones de pulsación única.
                // [Z]/[X] are hold-throttle, polled in _Process; only one-shot actions here.
                case Key.Space:
                    bridge.StageOrReleaseFairing();
                    break;
                case Key.T:
                    bridge.SetSAS(!(bridge.ActiveVessel?.SASEnabled ?? true));
                    break;
                case Key.P:
                    if (bridge.ActiveVessel is { HasParachutes: true } chuteVessel)
                    {
                        chuteVessel.ParachutesArmed = !chuteVessel.ParachutesArmed;
                        PushToast(chuteVessel.ParachutesArmed
                            ? "PARACHUTES ARMED" : "PARACHUTES DISARMED");
                    }
                    else
                    {
                        PushToast("NO PARACHUTES");
                    }
                    viewport.SetInputAsHandled();
                    break;
                case Key.L:
                    MissionManager.Instance?.StartCountdown();
                    break;
                case Key.K:
                    if (HistoricalFlightProfileController.Instance is { } missionControl)
                        PushToast(missionControl.ToggleMissionControl()
                            ? "MISSION CONTROL FLYING · [K] TO TAKE BACK"
                            : "YOU HAVE CONTROL");
                    viewport.SetInputAsHandled();
                    break;
                case Key.O:
                    bridge.JumpToOrbit();
                    break;
                case Key.R:
                    OnReentryDemoPressed();
                    viewport.SetInputAsHandled();
                    break;
                case Key.V:
                    GetTree().ChangeSceneToFile("res://scenes/construction/Construction.tscn");
                    viewport.SetInputAsHandled();
                    break;
                // [,] / [.] time warp is handled by WarpController alone (C2 dedupe):
                // both handlers used to fire, stepping the warp index twice per press.
                case Key.F3:
                    CycleHudDensity();
                    viewport.SetInputAsHandled();
                    break;
                case Key.F2:
                    if (_snapshot?.Alerts.FirstOrDefault(a => !a.Acknowledged) is { } alert)
                        _presenter.AcknowledgeAlert(alert.Code);
                    viewport.SetInputAsHandled();
                    break;
                case Key.F5:
                    SaveSystem.SaveGame("quicksave");
                    PushToast("QUICKSAVE");
                    viewport.SetInputAsHandled();
                    break;
                case Key.F6:
                    if (!MissionCheckpoints.Revert(GetTree())) PushToast("NO CHECKPOINT");
                    viewport.SetInputAsHandled();
                    break;
                case Key.F9:
                    if (SaveSystem.QuickLoad(GetTree()))
                        PushToast("QUICKLOAD");
                    else
                        PushToast("NO QUICKSAVE");
                    viewport.SetInputAsHandled();
                    break;
            }
        }
    }

    public void PushToast(string message)
    {
        GD.Print($"[HUD] {message}");
        if (SimulationBridge.Instance is { } bridge) _events.Add((bridge.Universe.CurrentTime, message));
    }

    // ── Formatting helpers ──────────────────────────────────────────────────

    private static string FormatPhase(MissionManager mission)
    {
        var events = mission.FlightEvents;
        return mission.Phase switch
        {
            MissionPhase.PRE_LAUNCH  => HudText.Get("PRE-LAUNCH"),
            MissionPhase.ASCENT_SH   => HudText.During("ASCENT", events.CurrentStage),
            MissionPhase.ASCENT_SHIP => events.CurrentStageBurning
                ? HudText.During("ASCENT", events.CurrentStage) : HudText.Get("COAST"),
            MissionPhase.MAX_Q       => "MAX-Q",
            MissionPhase.MECO        => HudText.During("CUTOFF", events.CurrentStage),
            _ => HudText.Get(mission.Phase.ToString().Replace("_", " ")),
        };
    }

    private static Color PhaseColor(MissionPhase phase) => phase switch
    {
        MissionPhase.COUNTDOWN or MissionPhase.IGNITION => WarnCol,
        MissionPhase.MAX_Q or MissionPhase.PEAK_HEATING or MissionPhase.CRASHED => FuelLowCol,
        MissionPhase.LANDED or MissionPhase.CAUGHT => InterfaceTheme.Success,
        _ => ValueBright,
    };

    private static string FormatDistance(double meters)
    {
        if (System.Math.Abs(meters) >= 1e9)  return $"{meters / 1e9:F3} Gm";
        if (System.Math.Abs(meters) >= 1e6)  return $"{meters / 1000.0:N0} km";
        if (System.Math.Abs(meters) >= 1000) return $"{meters / 1000.0:F1} km";
        return $"{meters:F0} m";
    }

    private static string FormatClock(double seconds)
    {
        if (seconds < 0) return $"−{FormatClock(-seconds)}";
        int h = (int)(seconds % 86400 / 3600);
        int m = (int)(seconds % 3600 / 60);
        int s = (int)(seconds % 60);
        return $"{h:00}:{m:00}:{s:00}";
    }
}
