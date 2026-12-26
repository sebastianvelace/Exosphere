namespace Exosphere.Game;

using Godot;
using Exosphere.Simulation.Flight;
using System.Linq;
using Exosphere.Simulation.Parts;
using Exosphere.Simulation.Presentation;

/// <summary>Broadcast-style instruments backed by live telemetry and observed events.</summary>
public partial class FlightBroadcastHUD : Control
{
    public const float DesignHeight = 204f;
    /// <summary>Centre of the attitude ball, between the left engine board and the timeline.</summary>
    public const float NavballX = 226f;
    private const float BoardX = 88f, InstrumentY = 96f, TimelineInset = 330f;

    /// <summary>Seconds since the observed liftoff, or null before it.</summary>
    public double? ElapsedSeconds => _launchEpoch is { } epoch && _snapshot is { } s
        ? System.Math.Max(0, s.MissionTimeS - epoch) : null;
    private FlightHudSnapshot? _snapshot;
    private MissionManager? _mission;
    private SimulationBridge? _bridge;
    private readonly HashSet<string> _events = new(StringComparer.Ordinal);
    private IReadOnlyList<FlightEngineBoard> _boards = Array.Empty<FlightEngineBoard>();
    private FlightEngineBoard? _leftBoard, _rightBoard;
    private readonly HashSet<string> _enginePartIds = new(StringComparer.Ordinal);
    private readonly Dictionary<string, EngineHudIndicatorState> _engines = new(StringComparer.Ordinal);
    private readonly List<EngineReadout> _readouts = new();
    private double? _launchEpoch;
    private double _lastTime = double.NaN;
    private double _engineTimer;
    private string _vehicleLabel = "FLIGHT OPERATIONS";
    private bool _starship;
    private (string Label, string Event)[] _milestones = Milestones;
    private static readonly Color Readout = InterfaceTheme.TextOverlay;
    private static readonly Color Track = new(1f, 1f, 1f, 0.24f);
    private static readonly Color Halo = new(0f, 0f, 0f, 0.55f);
    private static readonly GradientTexture2D Shade = new()
    {
        Width = 1, Height = 128, FillFrom = Vector2.Zero, FillTo = Vector2.Down,
        Gradient = new Gradient
        {
            Offsets = [0f, 0.22f, 0.55f, 1f],
            Colors = [new(0.008f, 0.010f, 0.013f, 0f), new(0.008f, 0.010f, 0.013f, 0.34f),
                new(0.008f, 0.010f, 0.013f, 0.74f), new(0.008f, 0.010f, 0.013f, 0.92f)],
        },
    };
    private static readonly Color TimelineAccent = new(0.47f, 0.78f, 0.96f);
    private const int TimelineSegments = 80;
    private readonly Vector2[] _timelinePath = new Vector2[TimelineSegments + 1];
    private Vector2[] _timelineProgress = Array.Empty<Vector2>();
    private float _timelineLeft = float.NaN;
    private float _timelineRight = float.NaN;
    private float _timelineReached = float.NaN;
    private static readonly (string Label, string Event)[] Milestones =
    {
        ("LIFTOFF", "LIFTOFF"), ("MAX Q", "MAX_Q"), ("STAGE SEP", "SEPARATION"),
        ("ORBIT", "ORBIT"), ("ENTRY", "ENTRY"), ("LANDING", "LANDED"),
    };

    private static readonly (string Label, string Event)[] AscentAndDeploymentMilestones =
    [
        ("LIFTOFF", "LIFTOFF"), ("STAGE SEP", "SEPARATION"), ("ORBIT", "ORBIT"), ("DEPLOY", "PAYLOAD"),
    ];
    private static readonly (string Label, string Event)[] Flight14ShipMilestones =
    [
        ("LIFTOFF", "LIFTOFF"), ("STAGE SEP", "SEPARATION"), ("ORBIT", "ORBIT"),
        ("DEPLOY", "PAYLOAD"), ("ENTRY", "ENTRY"), ("FLIP", "RETRO_BURN"), ("WATER", "WATER_ENTRY"),
    ];
    private static readonly (string Label, string Event)[] Flight14BoosterMilestones =
    [
        ("LIFTOFF", "LIFTOFF"), ("STAGE SEP", "SEPARATION"), ("BOOSTBACK", "BOOSTER_BOOSTBACK"),
        ("COAST", "BOOSTER_COAST"), ("LANDING", "BOOSTER_LANDING"), ("WATER", "BOOSTER_WATER"),
    ];
    private static readonly (string Label, string Event)[] CatchMilestones =
    [
        ("ENTRY", "ENTRY"), ("DESCENT", "AERO_DESCENT"), ("FLIP", "RETRO_BURN"), ("CATCH", "CAUGHT"),
    ];

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsAndOffsetsPreset(LayoutPreset.BottomWide);
        GrowVertical = GrowDirection.Begin;
        OffsetTop = -DesignHeight;
        OffsetBottom = 0;
        ZIndex = 20;
    }

    public void UpdateFromSnapshot(FlightHudSnapshot snapshot, double delta)
    {
        var bridge = SimulationBridge.Instance;
        if (bridge == null) return;
        if (_bridge != bridge)
        {
            if (IsInstanceValid(_bridge)) _bridge!.SimulationLoaded -= ResetFlight;
            _bridge = bridge;
            _bridge.SimulationLoaded += ResetFlight;
        }
        if (_mission != MissionManager.Instance)
        {
            if (IsInstanceValid(_mission)) _mission!.PhaseChanged -= ObservePhase;
            _mission = MissionManager.Instance;
            if (_mission != null) _mission.PhaseChanged += ObservePhase;
        }
        bool rewound = double.IsFinite(_lastTime) && snapshot.MissionTimeS < _lastTime - 0.01;
        if (_snapshot == null || rewound || _snapshot.VesselId != snapshot.VesselId)
        {
            _events.Clear();
            _launchEpoch = null;
            _enginePartIds.Clear();
            _engines.Clear();
            _boards = Array.Empty<FlightEngineBoard>();
            _milestones = Milestones;
            _leftBoard = _rightBoard = null;
            _vehicleLabel = snapshot.VesselName.ToUpperInvariant();
            var vessel = bridge.ActiveVessel;
            _starship = vessel?.Parts.Parts.Any(p => p.Definition.IsStarshipFamily) == true;
            if (vessel != null)
            {
                _boards = FlightEngineBoards.Build(vessel.Parts);
                foreach (var board in _boards)
                    foreach (var engine in board.Engines) _enginePartIds.Add(engine.PartId);
                bool suborbital = bridge.ActiveFlightProfileId.Contains("suborbital", StringComparison.Ordinal)
                    || vessel.Parts.Parts.Any(p => p.Definition.EngineModelId.StartsWith("redstone-", StringComparison.Ordinal));
                bool separation = vessel.Parts.Parts.Any(p => p.Definition.Category == PartCategory.Decoupler);
                _milestones = Milestones.Where(m => separation || m.Event != "SEPARATION")
                    .Select(m => suborbital && m.Event == "ORBIT" ? ("COAST", "COAST") : m).ToArray();
            }
        }
        if (bridge.ActiveFlightProfileId == Flight15Mission.CatchProfileId)
        {
            _vehicleLabel = HudText.Get("STARSHIP FLIGHT 15 / ENTRY & CATCH");
            _milestones = CatchMilestones;
            _events.Add("ENTRY");
        }
        if (bridge.Flight14Preview is { } preview)
        {
            bool flight15 = preview.ActiveProfileId == Flight15Mission.AscentProfileId;
            _vehicleLabel = HudText.Get(flight15 ? "STARSHIP FLIGHT 15"
                : preview.IsObservingBooster ? "SUPER HEAVY / FLIGHT 14 EXPLORATION" : "STARSHIP FLIGHT 14 / EXPLORATION");
            if (double.IsFinite(preview.Run.Controller.LiftoffEpoch))
            {
                _launchEpoch = preview.Run.Controller.LiftoffEpoch;
                _events.Add("LIFTOFF");
            }
            if (preview.Run.Controller.DetachedBooster != null) _events.Add("SEPARATION");
            if (double.IsFinite(preview.Run.Controller.OrbitElapsedSeconds)) _events.Add("ORBIT");
            _milestones = flight15 ? AscentAndDeploymentMilestones : Flight14ShipMilestones;
            if (preview.Run.PoweredReturnController?.Landing?.WaterEntryWitness != null) _events.Add("WATER_ENTRY");
            if (flight15 ? preview.Run.PayloadController.Phase == Flight14PayloadPhase.Complete
                : preview.Run.PayloadController.Releases.Count > 0) _events.Add("PAYLOAD");
            if (preview.IsObservingBooster && preview.Run.BoosterReturnController is { } booster)
            {
                _milestones = Flight14BoosterMilestones;
                foreach (var witness in booster.Events)
                    _events.Add(witness.Phase switch
                    {
                        Exosphere.Simulation.Flight.Flight14BoosterReturnPhase.Boostback => "BOOSTER_BOOSTBACK",
                        Exosphere.Simulation.Flight.Flight14BoosterReturnPhase.Coast => "BOOSTER_COAST",
                        Exosphere.Simulation.Flight.Flight14BoosterReturnPhase.Landing => "BOOSTER_LANDING",
                        Exosphere.Simulation.Flight.Flight14BoosterReturnPhase.WaterEntry => "BOOSTER_WATER",
                        _ => "SEPARATION",
                    });
            }
        }
        _snapshot = snapshot;
        _lastTime = snapshot.MissionTimeS;
        RecordPhase(snapshot.MissionPhase);
        _engineTimer += delta;
        if (_engineTimer >= 0.1 || _engines.Count == 0)
        {
            _engineTimer = 0;
            _engines.Clear();
            if (bridge.ActiveVessel is { } active)
            {
                if (_starship)
                {
                    _leftBoard = _boards.FirstOrDefault(b => b.Label == "SUPER HEAVY");
                    _rightBoard = _boards.FirstOrDefault(b => b.Label == "STARSHIP");
                }
                else (_leftBoard, _rightBoard) = FlightEngineBoards.Select(_boards, active.Parts);
            }
            // Stable engine IDs follow the detached booster as well as the ship.
            // Never substitute commanded throttle for delivered chamber pressure.
            foreach (var vessel in bridge.Universe.Vessels)
            {
                if (!vessel.Parts.Parts.Any(p => _enginePartIds.Contains(p.InstanceId))) continue;
                // A spent stage that has come down is out of the flight, not an engine failure.
                bool spent = vessel.IsDestroyed && vessel != bridge.ActiveVessel;
                foreach (var part in vessel.Parts.Parts.Where(p => _enginePartIds.Contains(p.InstanceId)))
                {
                    if (part.HasEngineRuntime)
                        foreach (var state in part.EngineStates)
                            _engines[state.InstanceId] = !spent && (part.IsBroken || vessel.IsDestroyed
                                || state.FailureCode != null || state.State == Exosphere.Simulation.Propulsion.EngineLifecycleState.Failed)
                                ? EngineHudIndicatorState.Failed : EngineHudIndicatorState.Off;
                    else if (part.IsBroken || vessel.IsDestroyed)
                        _engines[part.InstanceId] = spent
                            ? EngineHudIndicatorState.Off : EngineHudIndicatorState.Failed;
                }
                vessel.FillEngineReadouts(bridge.Universe.GetDominantBody(vessel.Position), _readouts);
                foreach (var row in _readouts)
                    _engines[row.InstanceId] = spent ? EngineHudIndicatorState.Off : vessel.IsDestroyed
                        ? EngineHudIndicatorState.Failed : EngineHudPresentation.Classify(row);
            }
        }
        QueueRedraw();
    }

    private void ObservePhase(string phase)
    {
        // Reached markers require actual observed events, not an enum rank or
        // the elapsed time in a planned broadcast timeline.
        if (phase == "LIFTOFF" && !_launchEpoch.HasValue)
            _launchEpoch = SimulationBridge.Instance?.Universe.CurrentTime;
        RecordPhase(phase);
    }

    private void RecordPhase(string phase)
    {
        // A loaded current phase is visible evidence, but has no launch epoch.
        if (phase == "CAUGHT") _events.Add("LANDED");
        _events.Add(phase);
    }

    public override void _ExitTree()
    {
        if (IsInstanceValid(_mission)) _mission!.PhaseChanged -= ObservePhase;
        if (IsInstanceValid(_bridge)) _bridge!.SimulationLoaded -= ResetFlight;
    }

    private void ResetFlight() => _snapshot = null;

    public override void _Draw()
    {
        if (_snapshot is not { } s) return;
        if (Size.X <= 0) return;
        float scale = Mathf.Min(Size.X / 1600f, 1f);
        float width = Size.X / scale;
        DrawSetTransform(Vector2.Zero, 0, Vector2.One * scale);
        // The picture sinks into the instruments; there is no slab edge across the frame.
        DrawTextureRect(Shade, new Rect2(0, -36, width, DesignHeight + 36), false);
        DrawEngineBoard(new Vector2(BoardX, InstrumentY), _leftBoard);
        DrawTimeline(TimelineInset, width - TimelineInset);
        string prefix = _launchEpoch.HasValue ? "T+" : "SIM";
        string clock = $"{prefix} {Clock(ElapsedSeconds ?? s.MissionTimeS)}";
        if (_mission?.IsCountingDown == true) clock = $"T− {Clock(_mission.CountdownTimer)}";
        else if (s.MissionPhase == "PRE_LAUNCH") clock = "T− HOLD";
        Text(clock, new Vector2(width * 0.5f, 112), 38, Colors.White, mono: true);
        Text(_vehicleLabel, new Vector2(width * 0.5f, 134), 15, Readout, maxWidth: width - 2 * TimelineInset);
        DrawReadouts(s, TimelineInset, width - TimelineInset);
        DrawGauge(new Vector2(width - NavballX, InstrumentY), HudText.Get("SPEED"), $"{s.SurfaceSpeedMps * 3.6:0}", "km/h",
            (float)System.Math.Clamp(s.SurfaceSpeedMps / 8000.0, 0, 1));
        if (_rightBoard != null) DrawEngineBoard(new Vector2(width - BoardX, InstrumentY), _rightBoard);
        else DrawGauge(new Vector2(width - BoardX, InstrumentY), HudText.Get("ALTITUDE"), $"{s.AltitudeM / 1000:0.0}", "km",
            (float)System.Math.Clamp(s.AltitudeM / 200000.0, 0, 1));
    }

    /// <summary>
    /// One row of labelled numbers. The diagnostics layout already lists vertical speed and the
    /// orbit in its side panels, so the band repeats neither there.
    /// </summary>
    private void DrawReadouts(FlightHudSnapshot s, float left, float right)
    {
        _cells.Clear();
        _cells.Add(("ALTITUDE", Distance(s.AltitudeM), Colors.White));
        bool full = UserInterfaceSettings.HudDensity == HudDensity.Full;
        if (!full) _cells.Add(("VERTICAL SPEED", $"{s.VerticalSpeedMps:+0;−0;0} m/s", Colors.White));
        _cells.Add(("THROTTLE", $"{s.Throttle * 100:0}%", Colors.White));
        _cells.Add(("THRUST / WEIGHT", $"{s.ThrustToWeightRatio:0.00}", Colors.White));
        if (!full)
        {
            _cells.Add(("APOAPSIS", Distance(s.ApoapsisAltitudeM), Colors.White));
            _cells.Add(("PERIAPSIS", s.IsImpactTrajectory ? "—" : Distance(s.PeriapsisAltitudeM), Colors.White));
        }
        float step = Mathf.Min((right - left) / _cells.Count, 180f);
        float x = (left + right - step * (_cells.Count - 1)) * 0.5f;
        foreach (var (label, value, color) in _cells)
        {
            Text(HudText.Get(label), new Vector2(x, 163), 13, Readout);
            Text(value, new Vector2(x, 187), 21, color, mono: true);
            x += step;
        }
    }

    private readonly List<(string Label, string Value, Color Color)> _cells = new();

    private void DrawTimeline(float left, float right)
    {
        if (right <= left) return;
        Vector2 Point(float t) => new(Mathf.Lerp(left, right, t), 46 + 24 * Mathf.Pow(2 * t - 1, 2));
        int lastReached = -1;
        for (int i = 0; i < _milestones.Length; i++)
            if (_events.Contains(_milestones[i].Event)) lastReached = i;
        float reachedT = lastReached < 0 ? -1 : (lastReached + 0.5f) / _milestones.Length;
        bool resized = left != _timelineLeft || right != _timelineRight;
        if (resized)
        {
            _timelineLeft = left;
            _timelineRight = right;
            for (int i = 0; i <= TimelineSegments; i++) _timelinePath[i] = Point(i / (float)TimelineSegments);
        }
        if (resized || reachedT != _timelineReached)
        {
            _timelineReached = reachedT;
            int segmentsReached = Mathf.CeilToInt(Mathf.Max(0, reachedT) * TimelineSegments);
            int pointCount = segmentsReached == 0 ? 0 : segmentsReached + 1;
            if (_timelineProgress.Length != pointCount) Array.Resize(ref _timelineProgress, pointCount);
            if (pointCount > 0)
            {
                Array.Copy(_timelinePath, _timelineProgress, segmentsReached);
                _timelineProgress[^1] = Point(reachedT);
            }
        }
        DrawPolyline(_timelinePath, Track, 1.8f, true);
        if (_timelineProgress.Length >= 2)
            DrawPolyline(_timelineProgress, TimelineAccent, 2.2f, true);
        for (int i = 0; i < _milestones.Length; i++)
        {
            var milestone = _milestones[i];
            var point = Point((i + 0.5f) / _milestones.Length);
            bool reached = _events.Contains(milestone.Event);
            DrawCircle(point, 5f, new Color(0.03f, 0.035f, 0.04f));
            DrawArc(point, 5f, 0, Mathf.Tau, 24, reached ? TimelineAccent : Readout, 1.6f, true);
            if (reached) DrawCircle(point, 2.4f, TimelineAccent);
            Text(HudText.Get(milestone.Label), point + new Vector2(0, -14), 14, reached ? Colors.White : Readout);
        }
    }

    // The menu verification reads the same chamber-pressure indicators as the display.
    public int RunningShipEngines() => RunningCount(_rightBoard);

    private int RunningCount(FlightEngineBoard? board) =>
        board?.Engines.Count(dot => _engines.GetValueOrDefault(dot.Id) == EngineHudIndicatorState.Running) ?? 0;

    private void DrawEngineBoard(Vector2 centre, FlightEngineBoard? board)
    {
        // A vehicle with a single stage has nothing to show on the booster's side.
        if (board == null && _boards.Count > 0) return;
        var dots = board?.Engines ?? Array.Empty<FlightEngineDot>();
        int on = RunningCount(board);
        DrawArc(centre, 55, Mathf.DegToRad(150), Mathf.DegToRad(390), 72, Track, 2.8f, true);
        if (dots.Count > 0 && on > 0)
            DrawArc(centre, 55, Mathf.DegToRad(150), Mathf.DegToRad(150 + 240f * on / dots.Count), 72, Colors.White, 2.8f, true);
        double extent = dots.Count == 0 ? 0 : dots.Max(d => System.Math.Sqrt(d.X * d.X + d.Z * d.Z));
        double nozzleMax = dots.Count == 0 ? 1 : dots.Max(d => d.NozzleRadius);
        float maxRadius = dots.Count > 16 ? 4 : dots.Count > 6 ? 7 : 11;
        // Neighbouring nozzles must stay apart as separate lights.
        for (int i = 0; i < dots.Count && extent > 1e-9; i++)
            for (int j = i + 1; j < dots.Count; j++)
                maxRadius = Mathf.Min(maxRadius, 0.46f * 36f * (float)(System.Math.Sqrt(
                    (dots[i].X - dots[j].X) * (dots[i].X - dots[j].X)
                    + (dots[i].Z - dots[j].Z) * (dots[i].Z - dots[j].Z)) / extent));
        maxRadius = Mathf.Max(maxRadius, 3.5f);
        foreach (var dot in dots)
        {
            var point = extent > 1e-9
                ? new Vector2((float)(dot.X / extent), (float)(dot.Z / extent)) * 36 : Vector2.Zero;
            float radius = Mathf.Clamp((float)(maxRadius * dot.NozzleRadius / nozzleMax), 3.5f, maxRadius);
            DrawEngine(centre + point, dot.Id, radius);
        }
        Text(HudText.Get(board?.Label ?? "NO ENGINES"), centre + new Vector2(0, 74), 14, Readout);
        if (dots.Count > 0)
            Text($"{on}/{dots.Count}", centre + new Vector2(0, 93), 15, on > 0 ? Colors.White : Readout, mono: true);
    }

    /// <summary>Read-only instrument identities for real-scene validation and diagnostics.</summary>
    public Godot.Collections.Dictionary GetInstrumentState() => new()
    {
        ["vessel_id"] = _snapshot?.VesselId ?? "",
        ["left_label"] = _leftBoard?.Label ?? "NO ENGINES",
        ["right_label"] = _rightBoard?.Label ?? "ALTITUDE",
        ["left_ids"] = (_leftBoard?.Engines.Select(e => e.Id) ?? Array.Empty<string>()).ToArray(),
        ["right_ids"] = (_rightBoard?.Engines.Select(e => e.Id) ?? Array.Empty<string>()).ToArray(),
        ["stage_count"] = _boards.Count,
        ["commanded_throttle"] = _snapshot?.Throttle ?? 0,
    };

    private void DrawEngine(Vector2 point, string id, float radius)
    {
        Color color = _engines.GetValueOrDefault(id) switch
        {
            EngineHudIndicatorState.Running => Colors.White,
            EngineHudIndicatorState.Starting => InterfaceTheme.Warning,
            EngineHudIndicatorState.Failed => InterfaceTheme.Alert,
            _ => Track,
        };
        DrawCircle(point, radius, color);
    }

    private void DrawGauge(Vector2 centre, string caption, string value, string unit, float fraction)
    {
        float start = Mathf.DegToRad(150), end = Mathf.DegToRad(390);
        DrawArc(centre, 55, start, end, 72, Track, 3, true);
        if (fraction > 0.004f)
            DrawArc(centre, 55, start, Mathf.Lerp(start, end, fraction), 72, Colors.White, 3, true);
        Text(caption, centre + new Vector2(0, 74), 14, Readout);
        Text(value, centre + new Vector2(0, 10), value.Length > 5 ? 25 : 29, Colors.White, mono: true);
        Text(unit, centre + new Vector2(0, 32), 14, Readout, mono: true);
    }

    private void Text(string text, Vector2 centre, int size, Color color, bool mono = false, float maxWidth = -1)
    {
        var font = mono ? InterfaceTheme.MonoFont : InterfaceTheme.LabelFont;
        if (maxWidth > 0)
            while (text.Length > 3 && font.GetStringSize(text, fontSize: size).X > maxWidth)
                text = text[..^2] + "…";
        float width = font.GetStringSize(text, fontSize: size).X;
        var origin = centre - new Vector2(width * 0.5f, 0);
        DrawStringOutline(font, origin, text, fontSize: size, size: 3, modulate: Halo);
        DrawString(font, origin, text, fontSize: size, modulate: color);
    }

    private static string Clock(double seconds)
    {
        int t = (int)System.Math.Max(0, seconds);
        return $"{t / 3600:00}:{t / 60 % 60:00}:{t % 60:00}";
    }
    private static string Distance(double? value) => value is { } v && double.IsFinite(v)
        ? System.Math.Abs(v) >= 1e6 ? $"{v / 1000:N0} km" : $"{v / 1000:0.0} km" : "—";
}
