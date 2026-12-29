namespace Exosphere.Simulation.Presentation;

using Exosphere.Simulation.Parts;
using Exosphere.Simulation.Propulsion;

public enum FlightEventKind { Ignition, CenterCutoff, PartialCutoff, Cutoff, Separation, Jettison, MaxQ }

/// <summary>Something the vehicle did, at the simulation time it did it. The subject names the stage or the item dropped.</summary>
public sealed record FlightEvent(FlightEventKind Kind, string Subject, double TimeS);

/// <summary>
/// Reads the events of a flight from the vehicle: engines that light and stop, parts that leave and the peak of
/// dynamic pressure. It follows no clock and no mission phase, and it never writes to the vehicle.
/// </summary>
public sealed class FlightEventObserver
{
    /// <summary>Fall from the peak that confirms it. Dynamic pressure is flat there: a thousandth takes about a second.</summary>
    private const double PeakConfirmation = 0.999;
    private const double LeastPeakPa = 1_000.0;

    private sealed class Stage(string name)
    {
        public readonly string Name = name;
        public int Burning, Before, MostBurning, Failed, FailedBefore;
        public bool CenterBurning, CenterBefore, Attached;
    }

    private readonly List<FlightEvent> _events = [];
    private readonly Dictionary<string, Stage> _stageOf = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (string Callout, bool Engine, double Height)> _attached = new(StringComparer.Ordinal);
    private readonly HashSet<string> _present = new(StringComparer.Ordinal);
    private readonly List<Stage> _stages = [];
    private double _lastTime = double.NaN, _peakPa, _peakTime;
    private bool _peakAnnounced, _peakPossible;

    /// <summary>Oldest first. The peak of dynamic pressure is replaced if a later one exceeds it.</summary>
    public IReadOnlyList<FlightEvent> Events => _events;

    /// <summary>Stage at the bottom of the stack that still has engines, and whether it burns.</summary>
    public string CurrentStage { get; private set; } = "";
    public bool CurrentStageBurning { get; private set; }

    /// <summary>True between the peak of dynamic pressure and the moment half of it is gone.</summary>
    public bool AtMaxQ { get; private set; }

    public void Observe(Vessel vessel, CelestialBody body, double time)
    {
        bool known = false;
        _present.Clear();
        foreach (var part in vessel.Parts.Parts)
        {
            _present.Add(part.InstanceId);
            known |= _attached.ContainsKey(part.InstanceId);
        }
        if (!known || time < _lastTime)
        {
            Follow(vessel);
            if (time < _lastTime) _events.Clear();
        }
        else if (_present.Count != _attached.Count)
        {
            if (_present.Count < _attached.Count) Separated(time);
            Remember(vessel);
        }
        _lastTime = time;
        ObserveEngines(vessel, time);
        ObservePeak(vessel, body, time);
    }

    /// <summary>Starts on another vehicle: what it is doing already is not an event.</summary>
    private void Follow(Vessel vessel)
    {
        _stageOf.Clear();
        _stages.Clear();
        _attached.Clear();
        _peakPa = 0.0;
        _peakAnnounced = AtMaxQ = false;
        _peakPossible = true;
        foreach (var board in FlightEngineBoards.Build(vessel.Parts))
        foreach (var engine in board.Engines)
        {
            if (_stageOf.ContainsKey(engine.PartId)) continue;
            string callout = vessel.Parts.Parts.First(p => p.InstanceId == engine.PartId).Definition.CalloutName;
            string name = callout.Length > 0 ? callout : board.Label;
            var stage = _stages.Find(s => s.Name == name);
            if (stage == null) _stages.Add(stage = new Stage(name));
            _stageOf[engine.PartId] = stage;
        }
        Remember(vessel);
        CountBurning(vessel);
        foreach (var stage in _stages) stage.MostBurning = stage.Burning;
    }

    private void Remember(Vessel vessel)
    {
        _attached.Clear();
        foreach (var (part, position) in vessel.Parts.ComputePartLocalPositions())
            _attached[part.InstanceId] = (part.Definition.CalloutName,
                part.Definition.Category == PartCategory.Engine, position.Y);
    }

    /// <summary>What left takes the name of its highest named part: the ring under a spacecraft, the engines of a stage.</summary>
    private void Separated(double time)
    {
        string name = "";
        double height = double.NegativeInfinity;
        bool engines = false;
        foreach (var (id, part) in _attached)
        {
            if (_present.Contains(id)) continue;
            engines |= part.Engine;
            if (part.Callout.Length == 0 && _stageOf.TryGetValue(id, out var stage) && height == double.NegativeInfinity)
                name = stage.Name;
            if (part.Callout.Length == 0 || part.Height <= height) continue;
            (name, height) = (part.Callout, part.Height);
        }
        if (name.Length > 0)
            _events.Add(new(engines ? FlightEventKind.Separation : FlightEventKind.Jettison, name, time));
    }

    private void ObserveEngines(Vessel vessel, double time)
    {
        foreach (var stage in _stages)
            (stage.Before, stage.CenterBefore, stage.FailedBefore) = (stage.Burning, stage.CenterBurning, stage.Failed);
        CountBurning(vessel);
        foreach (var stage in _stages)
        {
            if (stage.Burning > stage.Before)
            {
                if (stage.Before == 0)
                {
                    stage.MostBurning = 0;
                    Add(FlightEventKind.Ignition, stage, time);
                }
                stage.MostBurning = System.Math.Max(stage.MostBurning, stage.Burning);
            }
            else if (stage.Burning < stage.Before && stage.Attached)
            {
                if (stage.Burning == 0) Add(FlightEventKind.Cutoff, stage, time);
                else if (stage.Failed > stage.FailedBefore) continue; // An alarm, not a planned cutoff.
                else if (stage.CenterBefore && !stage.CenterBurning && stage.Burning == stage.Before - 1)
                    Add(FlightEventKind.CenterCutoff, stage, time);
                else if (2 * stage.Burning < stage.MostBurning && 2 * stage.Before >= stage.MostBurning)
                    Add(FlightEventKind.PartialCutoff, stage, time);
            }
        }
    }

    private void Add(FlightEventKind kind, Stage stage, double time) => _events.Add(new(kind, stage.Name, time));

    private void CountBurning(Vessel vessel)
    {
        foreach (var stage in _stages)
        {
            stage.Burning = stage.Failed = 0;
            stage.CenterBurning = stage.Attached = false;
        }
        double lowest = double.PositiveInfinity;
        Stage? current = null;
        foreach (var part in vessel.Parts.Parts)
        {
            if (!_stageOf.TryGetValue(part.InstanceId, out var stage)) continue;
            stage.Attached = true;
            if (_attached[part.InstanceId].Height < lowest) (current, lowest) = (stage, _attached[part.InstanceId].Height);
            var states = part.EngineStates;
            if (states.Count == 0)
            {
                if (part.ThrottleLevel > EngineHudPresentation.DeliveredThrottleThreshold && !part.FuelDepleted) stage.Burning++;
                continue;
            }
            var mounts = part.Definition.ResolvedEngineCluster?.Engines;
            for (int i = 0; i < states.Count; i++)
            {
                if (states[i].FailureCode != null || states[i].State == EngineLifecycleState.Failed) stage.Failed++;
                else if (states[i].State is EngineLifecycleState.Ignition or EngineLifecycleState.Ramp
                    || states[i].State == EngineLifecycleState.Running
                        && states[i].ActualThrottle > EngineHudPresentation.DeliveredThrottleThreshold)
                {
                    stage.Burning++;
                    if (mounts != null && states.Count > 4 && i < mounts.Count)
                        stage.CenterBurning |= System.Math.Abs(mounts[i].Position.X) + System.Math.Abs(mounts[i].Position.Z) < 0.01;
                }
            }
        }
        CurrentStage = current?.Name ?? "";
        CurrentStageBurning = current?.Burning > 0;
    }

    private void ObservePeak(Vessel vessel, CelestialBody body, double time)
    {
        double pressure = vessel.GetDynamicPressure(body);
        bool climbing = vessel.GetSurfaceVelocity(body).Dot(vessel.Position - body.Position) > 0.0;
        if (_peakPossible && climbing && pressure > _peakPa) (_peakPa, _peakTime) = (pressure, time);
        if (_peakPa < LeastPeakPa) return;
        // Wind or a throttle change can start a second, higher peak: the flight has only one maximum.
        if (_peakAnnounced && _peakTime > _events.FindLast(e => e.Kind == FlightEventKind.MaxQ)!.TimeS)
        {
            _events.RemoveAll(e => e.Kind == FlightEventKind.MaxQ);
            _peakAnnounced = AtMaxQ = false;
        }
        if (!_peakAnnounced && pressure < _peakPa * PeakConfirmation)
        {
            _events.Add(new(FlightEventKind.MaxQ, "", _peakTime));
            _peakAnnounced = AtMaxQ = true;
        }
        if (_peakAnnounced && pressure < 0.5 * _peakPa) _peakPossible = AtMaxQ = false;
    }
}
