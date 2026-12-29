namespace Exosphere.Game;

using Exosphere.Simulation;
using Exosphere.Simulation.Flight;
using Exosphere.Simulation.Math;
using Godot;

public partial class SimulationBridge
{
    private readonly SimulationFrameClock _frameClock = new();
    private double _frameProcessedSeconds;

    /// <summary>
    /// Simulates what the display has shown since the last call, in whole simulation frames; false
    /// while Flight 14 skips to its entry and the frame has nothing more to place. That exploration
    /// divides time by itself. Above x1000 every vessel coasts on a path that does not depend on
    /// the length of the tick, so one tick covers a slow display's frames.
    /// </summary>
    private bool AdvanceSimulation(double delta)
    {
        _frameProcessedSeconds = 0.0;
        if (Flight14Preview != null) return StepSimulation(delta);
        int frames = _frameClock.Advance(delta);
        if (frames > 0 && Universe.TimeScale > 1000.0)
            return StepSimulation(frames * SimulationFrameClock.FrameSeconds);
        for (int frame = 0; frame < frames; frame++)
            if (!StepSimulation(SimulationFrameClock.FrameSeconds)) return false;
        return true;
    }

    /// <summary>One simulation frame: the warp limit, the physics, the systems and the staging they lead to.</summary>
    private bool StepSimulation(double seconds)
    {
        if (ActiveVessel is { } practiceVessel)
            practiceVessel.InfinitePropellant = UserInterfaceSettings.InfinitePropellant;
        HoldTrainingTargetAttitude();

        var av = ActiveVessel;
        if (av != null && !IsGuidedStarshipExploration) LimitWarp(av);

        // Ownership handoff happens before physics so the systems runtime epoch is the
        // same committed epoch that AdvanceProcessedSimulation will close below.
        if (ControlledVessel is { } controlled)
            SystemsController.Instance?.PrepareForPhysicsTick(controlled, Universe.CurrentTime);

        if (Flight14Preview is { } preview)
        {
            MaxAllowedWarpIndex = 7; // Up to x200, always whole 20 ms full-physics steps.
            if (WarpIndex > MaxAllowedWarpIndex) SetWarpIndex(MaxAllowedWarpIndex);
            if (preview.IsAdvancingToEntry)
            {
                // No threads mutate the live universe. Yield between bounded batches so
                // cancel/menu remain usable, and sample systems for each committed interval.
                var budget = System.Diagnostics.Stopwatch.StartNew();
                double totalProcessed = 0;
                for (int batch = 0; batch < 32 && preview.IsAdvancingToEntry; batch++)
                {
                    _previewProcessedSeconds = preview.AdvanceToEntry();
                    totalProcessed += _previewProcessedSeconds;
                    SystemsController.Instance?.AdvanceProcessedSimulation(_previewProcessedSeconds);
                    if (budget.Elapsed.TotalMilliseconds >= 40) break;
                }
                _previewProcessedSeconds = totalProcessed;
                SyncFlight14Presentation(preview);
                QueueRequiredPlanetPresentation();
                SyncStructuralDebrisRenderers();
                return false; // Systems already consumed each batch; never integrate twice.
            }
            _previewProcessedSeconds = preview.AdvanceFrame(seconds);
            SyncFlight14Presentation(preview);
        }
        else
        {
            Universe.Tick(seconds);
            _frameProcessedSeconds += Universe.LastSchedulerTelemetry.ProcessedSimulationSeconds;
            ArmValidStarbaseReentryCatch();
        }
        // Consumable and blackout systems integrate only the committed simulation
        // interval. This call is deliberately after the scheduler and before ascent/EDL
        // post-processors; render/UI controllers continue to use wall-clock delta.
        SystemsController.Instance?.AdvanceProcessedSimulation(Flight14Preview != null
            ? _previewProcessedSeconds : Universe.LastSchedulerTelemetry.ProcessedSimulationSeconds);
        QueueRequiredPlanetPresentation();
        SyncStructuralDebrisRenderers();

        if (av?.TakePartDueToFallOff() is { } spent)
        {
            DeployPartAsVessel(spent.InstanceId, spent.Definition.Name, Vector3d.Zero);
            GD.Print($"[Sim] {spent.Definition.Name} dropped.");
        }

        // Hot-stage overlap finished in sim time → mechanical separation this frame.
        if (!IsGuidedStarshipExploration && av != null && av.HotStageOverlapCompletedPending)
        {
            av.HotStageOverlapCompletedPending = false;
            TriggerStaging();
            av = ActiveVessel;
        }

        // ── Ignition ramp: spool throttle; release only at commit-to-launch ──────
        if (_ignitionActive && av != null)
        {
            // Avanzar el throttle comandado hacia 1.0 a una tasa controlada
            av.Throttle = System.Math.Min(av.Throttle + IgnitionRampRate * seconds, 1.0);

            if (av.IsGroundHeld)
            {
                var refB2 = Universe.GetDominantBody(av.Position);
                if (refB2 != null && av.TotalMass > 0.0)
                {
                    double twr = av.GetThrustToWeightRatio(refB2);
                    if (HoldDownReleasePolicy.CanRelease(twr, av.Throttle))
                    {
                        av.ReleaseGroundHold();
                        // PRE_LAUNCH → LIFTOFF (manual [Z]); IGNITION → LIFTOFF ([L]/[G]).
                        // BeginFlight alone left countdown/ignition missions stuck in IGNITION
                        // after a WASD soft-disengage, which also kept MISSION CONTROLS up.
                        MissionManager.Instance?.BeginFlight();
                        MissionManager.Instance?.NotifyHoldDownReleased();
                    }
                }
            }
            else
            {
                // Ya en vuelo: ignición completada cuando throttle alcanza 1.0
                if (av.Throttle >= 1.0)
                    _ignitionActive = false;
            }
        }
        BoosterReturnController.Instance?.AdvanceFrame();
        return true;
    }

    private void LimitWarp(Vessel av)
    {
        var refB = Universe.GetDominantBody(av.Position);
        var warpRequirements = Universe.GetWarpPhysicsRequirements(av);
        // An idle residual-thermosphere coast (LEO) or an idle pad hold still needs
        // off-rails integration, but at coast-sized steps it is safe at high warp.
        bool highWarpCoast = warpRequirements.ForceSensitive
            && Universe.AllowsHighWarpCoast(av);
        bool forceSensitive = warpRequirements.ForceSensitive && !highWarpCoast;
        bool boundedEntry = warpRequirements.BoundedEntry && !highWarpCoast;
        bool atmosphericZone = refB.Atmosphere != null
            && av.GetAltitude(refB) <= refB.Atmosphere.MaxAltitude * 1.05;
        var missionPhase = MissionManager.Instance?.Phase;
        bool preparingEntryAttitude = AutopilotController.Instance is { } autopilot
            && autopilot.IsPreparingEntryAttitude
            && av.GetAltitude(refB) <= 300_000.0;
        bool finalEntryApproach = preparingEntryAttitude
            && av.GetAltitude(refB) <= 160_000.0;
        // Real-time remains the player-facing limit through tower clear and EDL. The EDL
        // controller itself now refreshes at deterministic 20 ms simulation boundaries;
        // this limit preserves camera readability and terminal-contact resolution rather
        // than compensating for render-cadence guidance.
        if (finalEntryApproach
            || missionPhase is MissionPhase.COUNTDOWN
            or MissionPhase.IGNITION
            or MissionPhase.LIFTOFF
            or MissionPhase.ENTRY
            or MissionPhase.PEAK_HEATING
            or MissionPhase.AERO_DESCENT
            or MissionPhase.RETRO_BURN
            or MissionPhase.FINAL_DESCENT)
        {
            MaxAllowedWarpIndex = 0;
        }
        else if (preparingEntryAttitude)
        {
            // The pre-entry attitude loop still needs render-frame command refresh,
            // but it can safely use x10 while the ship remains above the atmosphere.
            MaxAllowedWarpIndex = 4;
        }
        else if (av.Throttle > 0.01)
        {
            // Warp IS allowed while thrusting now — the active vessel stays on RK4 with a
            // bounded sub-step (Universe.MaxThrustStep) so the burn is physics-faithful.
            // Cap it: x3 in atmosphere, x10 in vacuum (never on-rails while powered).
            MaxAllowedWarpIndex = atmosphericZone ? 2 : 4; // x3 atmosphere, x10 vacuum
        }
        else
        {
            bool historicalOrbitalCoast =
                ActiveFlightProfileId is
                    MercuryAtlasFlightProfile.Id
                    or Gemini8FlightProfile.Id
                && missionPhase is MissionPhase.ORBIT
                    or MissionPhase.COAST
                && av.GetAltitude(refB) > 120_000.0;
            // A pointing hold also refreshes its command every 20 ms, which costs more.
            int orbitalAttitude = historicalOrbitalCoast ? 6
                : !Universe.IsOrbitalAttitudeControl(av) ? 2
                : Universe.PhysicsStepController!.RequiresFixedCadence(Universe) ? 5 : 6;
            MaxAllowedWarpIndex = forceSensitive ? orbitalAttitude
                : boundedEntry ? 8                         // x1000 bounded coast to entry
                : WarpLevels.Length - 1;
            // An armed burn turns the vehicle ahead of its ignition; no frame may jump over that.
            double untilBurn = System.Math.Min(
                AutopilotController.Instance?.SecondsToControl(Universe) ?? double.PositiveInfinity,
                ManeuverExecutor.Instance?.SecondsToControl(Universe) ?? double.PositiveInfinity);
            if (double.IsFinite(untilBurn) && untilBurn > 0.0)
                MaxAllowedWarpIndex = System.Math.Min(MaxAllowedWarpIndex,
                    System.Math.Max(4, WarpSchedule.IndexFor(untilBurn, WarpLevels)));
        }
        // Clamp current warp index if it now exceeds the allowed maximum
        if (WarpIndex > MaxAllowedWarpIndex)
            SetWarpIndex(MaxAllowedWarpIndex);
    }
}
