namespace Exosphere.Game;

using Godot;
using Exosphere.Simulation;
using Exosphere.Simulation.Flight;
using Exosphere.Simulation.Math;
using Exosphere.Simulation.Navigation;

/// <summary>
/// Flies the burn of a planned <see cref="ManeuverNode"/> (transfers) as a <see cref="ManeuverBurn"/>
/// on the simulation's control clock.
/// </summary>
public partial class ManeuverExecutor : Node
{
    public static ManeuverExecutor? Instance { get; private set; }

    // Flight→flight scene reloads (checkpoint revert) must not leave a freed node behind.
    public override void _ExitTree()
    {
        if (ReferenceEquals(Instance, this)) Instance = null;
    }

    private ManeuverNode? _node;
    private ManeuverBurn? _burn;
    private bool _controlling;
    private bool _restoreSas;

    public bool   IsExecuting => _burn != null;
    public double RemainingDv => _burn == null ? 0.0 : _burn.PlannedDeltaVMps - _burn.GainedDeltaVMps;
    public double TimeToBurn =>
        _burn is null || SimulationBridge.Instance?.Universe is not { } universe
            ? 0.0
            : System.Math.Max(0.0, _burn.IgnitionEpoch - universe.CurrentTime);
    public string BurnLabel => _node?.BurnLabel ?? "BURN";
    public double EstimatedBurnDuration => _burn?.DurationSeconds ?? 0.0;

    public override void _Ready() => Instance = this;

    /// <summary>Arms the burn of <paramref name="node"/>, centred on its epoch.</summary>
    public void ExecuteNode(ManeuverNode node)
    {
        if (SimulationBridge.Instance is not { IsGuidedStarshipExploration: false } bridge
            || bridge.ActiveVessel is not { } vessel
            || node.DeltaV.MagnitudeSquared < 1e-6 || node.DvMagnitude * node.DvAdjustFactor <= 0.0) return;
        _node = node;
        _controlling = false;
        _burn = new ManeuverBurn(node.BurnTime, node.DeltaV.Normalized * (node.DvMagnitude * node.DvAdjustFactor));
        _burn.Plan(vessel, bridge.Universe.GetDominantBody(vessel.Position));
        GD.Print($"[ManeuverExecutor] Executing burn Δv={RemainingDv:F0} m/s for {node.TargetBodyId}; "
            + $"ignition T={_burn.IgnitionEpoch:F1}, duration≈{EstimatedBurnDuration:F1} s");
    }

    /// <summary>Cancels the burn.</summary>
    public void Abort()
    {
        if (!IsExecuting) return;
        End();
        GD.Print("[ManeuverExecutor] Aborted.");
    }

    /// <summary>True while the burn steers the vehicle.</summary>
    public bool RequiresFixedPhysicsCadence(Universe universe) => _burn?.Controls(universe.CurrentTime) == true;

    /// <summary>Seconds to the next command the burn needs, at most one control period.</summary>
    public double NextControlIntervalSeconds => _burn?.NextIntervalSeconds ?? Universe.DeterministicControlPeriodSeconds;

    /// <summary>Simulated time until the burn takes the vehicle; infinite without one, zero while it steers.</summary>
    public double SecondsToControl(Universe universe) => _burn is not { } burn ? double.PositiveInfinity
        : System.Math.Max(0.0, burn.AlignmentEpoch - universe.CurrentTime);

    /// <summary>One control step, before the physics it commands.</summary>
    public void AdvancePhysicsStep(Universe universe)
    {
        if (_burn?.Controls(universe.CurrentTime) != true) return;
        if (SimulationBridge.Instance?.ActiveVessel is not { } vessel) { Abort(); return; }
        if (!_controlling)
        {
            _controlling = true;
            _restoreSas = vessel.SASEnabled;
        }
        _burn.Advance(vessel, universe.GetDominantBody(vessel.Position), universe.Bodies, universe.CurrentTime);
        if (_burn.Missed(universe.CurrentTime)) { Abort(); return; }
        if (_burn.Phase != ManeuverBurnPhase.Complete) return;
        End();
        GD.Print("[ManeuverExecutor] Burn complete.");
    }

    private void End()
    {
        if (_controlling && SimulationBridge.Instance?.ActiveVessel is { } vessel)
        {
            vessel.Throttle = 0.0;
            vessel.PitchYawRoll = Vector3d.Zero;
            vessel.SASEnabled = _restoreSas;
        }
        _node = null;
        _burn = null;
        _controlling = false;
    }
}
