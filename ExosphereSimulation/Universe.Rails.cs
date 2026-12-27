namespace Exosphere.Simulation;

using Exosphere.Simulation.Integrators;
using Exosphere.Simulation.Math;

public partial class Universe
{
    private CoastField? _coastField;

    /// <summary>The gravity every coast integrates; rebuilt when a body or one of its models changes.</summary>
    private CoastField CurrentCoastField()
    {
        if (_coastField?.Describes(_bodies, Environment.Ephemeris) != true)
            _coastField = new CoastField(_bodies, Environment.Ephemeris);
        return _coastField;
    }

    private void TickRails(double dt)
    {
        Environment.Ephemeris.PropagateAll(_bodies, CurrentTime + dt);
        foreach (var vessel in _vessels)
        {
            if (IsDockedSecondary(vessel))
            {
                _tickDockedSecondarySkips++;
                continue;
            }
            if (vessel.IsDestroyed)
            {
                RecordWorkload(VesselPhysicsWorkload.Destroyed);
                AdvanceAnchoredWreck(vessel, dt);
                continue;
            }
            if (vessel.IsSurfaceSettled)
            {
                if (HasWakeCommand(vessel))
                {
                    vessel.IsSurfaceSettled = false;
                    vessel.SurfaceSettledDuration = 0.0;
                }
                else
                {
                    RecordWorkload(VesselPhysicsWorkload.SurfaceSettled);
                    var body = ResolveSurfaceBody(vessel);
                    AdvanceSurfaceAnchor(vessel, body, dt);
                    vessel.Tick(dt, body);
                    continue;
                }
            }
            RecordWorkload(VesselPhysicsWorkload.OnRails);
            PropagateVesselOnRails(vessel, dt);
        }
        ApplyDockingConstraints();
    }

    /// <summary>
    /// How much of <paramref name="limit"/> (s) every vessel can coast before one of them enters
    /// the altitudes where drag, heating or contact act; zero when one is already there. A high
    /// warp then flies that part with the mixed scheduler instead of stepping over a perigee.
    /// </summary>
    private double CoastBeforeForces(double limit)
    {
        foreach (var vessel in _vessels)
        {
            if (IsDockedSecondary(vessel) || vessel.IsDestroyed || vessel.IsSurfaceSettled) continue;
            if (RequiresOffRailsPhysics(vessel)) return 0.0;
            var (position, velocity) = CenterOfMassState(vessel);
            if (CoastOf(vessel, CurrentTime, position, velocity) is not { } coast) continue;
            coast.ExtendTo(CurrentTime + limit);
            double entry = coast.ForceEnvelopeEntry(CurrentTime, CurrentTime + limit) - CurrentTime;
            // Already below that altitude without a force to integrate: keep coasting in short steps.
            limit = System.Math.Min(limit, System.Math.Max(entry, MaxCoastStep));
        }
        return limit;
    }

    // ── Vessel on-rails propagation ───────────────────────────────────────

    private void PropagateVesselOnRails(Vessel vessel, double dt) =>
        PropagateVesselOnRails(vessel, CurrentTime, CurrentTime + dt);

    /// <summary>
    /// Force-free coast. The path in <see cref="Vessel.Coast"/> belongs to the centre of mass,
    /// the only point of a rigid body in free fall; the datum is rebuilt from the coasted
    /// attitude at the end (it carries ω×r and the gravity gradient over its offset, neither of
    /// which a point mass can represent).
    /// </summary>
    private void PropagateVesselOnRails(
        Vessel vessel,
        double startTime,
        double targetTime)
    {
        if (targetTime - startTime <= 1e-12)
            return;
        var coastMass = CoastingMassProperties(vessel);
        var (position, velocity) = CenterOfMassState(vessel);
        if (CoastOf(vessel, startTime, position, velocity) is not { } coast)
            return;
        coast.ForgetBefore(startTime);
        coast.ExtendTo(targetTime);
        double endTime = System.Math.Min(targetTime, coast.Impact);

        // Attitude and settled liquids advance in bounded slices along the path.
        for (double sampleTime = startTime; endTime - sampleTime > 1e-9;)
        {
            _tickRailsSlices++;
            double slice = System.Math.Min(endTime - sampleTime, MaxCoastStep);
            if (coastMass is { } mass)
                AdvanceCoastingAttitude(vessel, mass, coast, sampleTime, slice);
            else
                vessel.AdvanceCoastingAttitude(slice);
            sampleTime += slice;
        }

        var reference = CommitCoastState(vessel, coast, endTime);
        if (coast.Impact <= targetTime)
        {
            var (referencePosition, referenceVelocity) = BodyStateAt(reference, endTime);
            ResolveOnRailsImpact(vessel, reference, referencePosition, referenceVelocity);
        }
    }

    /// <summary>
    /// The coast a vessel is on: the path already integrated while <see cref="Vessel.OrbitalState"/>
    /// is still the conic that path published, otherwise a new one from <paramref name="time"/>,
    /// out of an orbital state assigned from outside or of the given centre-of-mass state. Null
    /// when the vessel has no finite state or refers to a body this universe does not have.
    /// </summary>
    /// <remarks>
    /// The global bodies already sit at the end of the tick while the vessel's state belongs to
    /// <paramref name="time"/>, so every body state here is evaluated at that instant: using the
    /// end-of-tick position would bias the start by body velocity × dt, tens of thousands of
    /// kilometres at high warp.
    /// </remarks>
    private CoastTrajectory? CoastOf(Vessel vessel, double time, Vector3d position, Vector3d velocity)
    {
        var field = CurrentCoastField();
        var conic = vessel.OrbitalState;
        if (vessel.Coast is { } current && ReferenceEquals(current.Published, conic)
            && ReferenceEquals(current.Field, field) && current.Start <= time && time <= current.Impact)
            return current;

        if (conic != null)
        {
            if (GetBody(conic.ReferenceBodyId) is not { } parent) return null;
            if (CoastTrajectory.IsUsable(conic))
            {
                var (parentPosition, parentVelocity) = BodyStateAt(parent, time);
                var (relativePosition, relativeVelocity) = conic.GetStateAtTime(time, parent.GM);
                position = parentPosition + relativePosition;
                velocity = parentVelocity + relativeVelocity;
                if (ReferenceEquals(GetDominantBodyAt(position, time), parent))
                    return vessel.Coast = new CoastTrajectory(field, field.IndexOf(parent),
                        relativePosition, relativeVelocity, time, conic);
            }
        }
        if (!IsFinitePosition(position) || !IsFinitePosition(velocity)) return null;

        var reference = GetDominantBodyAt(position, time);
        var (referencePosition, referenceVelocity) = BodyStateAt(reference, time);
        vessel.Coast = new CoastTrajectory(field, field.IndexOf(reference),
            position - referencePosition, velocity - referenceVelocity, time);
        vessel.OrbitalState = vessel.Coast.Published;
        vessel.ReferenceBodyId = reference.Id;
        return vessel.Coast;
    }

    private (Vector3d Position, Vector3d Velocity) CenterOfMassState(Vessel vessel)
    {
        var centerBody = CoastingMassProperties(vessel)?.CenterOfMassBody ?? vessel.CenterOfMassOffsetLocal;
        var offset = vessel.Orientation.Rotate(centerBody);
        return (vessel.Position + offset,
            vessel.Velocity + vessel.AngularVelocity.Cross(offset) + SloshMeanVelocityCorrection(vessel));
    }

    private Physics.RigidBodyMassProperties? CoastingMassProperties(Vessel vessel) =>
        Coupled6DofIntegrationEnabled && vessel.Parts.TryGetMassProperties(out var own)
            ? DockedCompositeMassProperties(vessel, vessel.SloshStates.Count == 0 ? own : vessel.GetMassProperties()) : null;

    /// <summary>Euler/tidal attitude along the integrated centre-of-mass path.</summary>
    private void AdvanceCoastingAttitude(Vessel vessel, Physics.RigidBodyMassProperties mass,
        CoastTrajectory coast, double startTime, double dt)
    {
        if (PropellantSloshEnabled && HasSloshTanks(vessel))
        {
            AdvanceCoastingSlosh(vessel, coast, startTime, dt);
            return;
        }
        Vector3d TidalTorque(Quaterniond orientation, double epoch)
        {
            if (!GravityGradientEnabled) return Vector3d.Zero;
            Span<TidalSource> sources = stackalloc TidalSource[_bodies.Count];
            var worldToBody = orientation.Inverse();
            var torque = Vector3d.Zero;
            foreach (var source in sources[..coast.TidalSources(epoch, sources)])
                torque += Physics.GravityGradient.ComputeTorqueBody(source.GM,
                    worldToBody.Rotate(source.Separation), mass.InertiaBody);
            return torque;
        }
        var result = CoastingAttitudeIntegrator.Advance(vessel.Orientation,
            vessel.Orientation.Inverse().Rotate(vessel.AngularVelocity), mass, startTime, dt, TidalTorque);
        vessel.Orientation = result.Orientation;
        vessel.AngularVelocity = result.Orientation.Rotate(result.AngularVelocityBody);
    }

    // ── Deferred rails ────────────────────────────────────────────────────

    /// <summary>
    /// Restores the last committed state of a deferred vessel. During a skipped deadline the
    /// public state is projected to the current epoch for rendering and navigation, while the
    /// anchor keeps the epoch, attitude and liquids of the last full rails step; the path itself
    /// covers both. A wake-up restores that state before running the full rails propagator, so
    /// the attitude is integrated once over the whole interval.
    /// </summary>
    private bool RestoreDeferredRailStateAtTime(Vessel vessel, double time)
    {
        if (vessel.OrbitalState is null) return false;
        var (position, velocity) = CenterOfMassState(vessel);
        if (CoastOf(vessel, time, position, velocity) is not { } coast) return false;
        coast.ExtendTo(time);
        if (_deferredRailAnchors.TryGetValue(vessel.Id, out var anchor))
            RestoreRailAnchor(vessel, anchor);
        CommitCoastState(vessel, coast, time);
        return true;
    }

    /// <summary>
    /// Projects a deferred coast and attitude to the current public epoch without moving its
    /// anchor. Accepted only while the vessel stays above the surface and in the same sphere of
    /// influence; otherwise the caller must materialize the vessel immediately.
    /// </summary>
    private bool ProjectDeferredRailsVesselToTime(Vessel vessel, double targetTime)
    {
        if (vessel.OrbitalState is not { IsRadial: false } orbit) return false;
        bool anchored = _deferredRailAnchors.TryGetValue(vessel.Id, out var anchor);
        var (position, velocity) = CenterOfMassState(vessel);
        if (CoastOf(vessel, anchored ? anchor.Time : CurrentTime, position, velocity) is not { } coast) return false;
        coast.ExtendTo(targetTime);
        if (coast.Impact <= targetTime
            || coast.Field.Body(coast.StateAt(targetTime).Reference).Id != orbit.ReferenceBodyId)
            return false;

        if (anchored)
        {
            RestoreRailAnchor(vessel, anchor);
            double attitudeInterval = targetTime - anchor.Time;
            if (attitudeInterval > 0)
            {
                if (CoastingMassProperties(vessel) is { } mass)
                    AdvanceCoastingAttitude(vessel, mass, coast, anchor.Time, attitudeInterval);
                else
                    vessel.AdvanceCoastingAttitude(attitudeInterval);
            }
        }
        CommitCoastState(vessel, coast, targetTime);
        return true;
    }

    /// <summary>
    /// Writes the public state of a coasting vessel at an instant of its path: the datum about
    /// the centre of mass, its reference body and the conic osculating there.
    /// </summary>
    private CelestialBody CommitCoastState(Vessel vessel, CoastTrajectory coast, double time)
    {
        var (referenceIndex, relativePosition, relativeVelocity) = coast.StateAt(time);
        var reference = coast.Field.Body(referenceIndex);
        var (referencePosition, referenceVelocity) = BodyStateAt(reference, time);
        vessel.ReferenceBodyId = reference.Id;
        vessel.OrbitalState = coast.Publish(time);
        SetDatumFromCenterOfMass(vessel, referencePosition + relativePosition, referenceVelocity + relativeVelocity);
        return reference;
    }

    /// <summary>
    /// A save is a new coast epoch: the continued world and a restored one must take the next
    /// step from the same published conic, attitude and settled liquids, not from a path that
    /// only this process remembers.
    /// </summary>
    internal void SynchronizeCoastSaveSnapshot()
    {
        foreach (var vessel in _vessels)
        {
            if (IsDockedSecondary(vessel)) continue;
            CatchUpDeferredRailVessel(vessel, CurrentTime);
            _deferredRailAnchors.Remove(vessel.Id);
            _nextDeferredRailDeadline.Remove(vessel.Id);
            vessel.Coast = null;
        }
    }

    /// <summary>
    /// Resolves a certain surface impact for an on-rails vessel: marks it destroyed,
    /// records the surface-relative impact speed, clamps the wreck to the surface for the
    /// renderer, and drops it off rails. The vessel reenters and is destroyed — it never
    /// bounces back to orbit or tunnels through the body (R16 user decision).
    /// </summary>
    /// <remarks>
    /// <paramref name="refPos"/>/<paramref name="refVel"/> are the reference body's inertial
    /// state AT THE IMPACT INSTANT (the bodies are globally frozen at the tick end, so under
    /// warp the body has moved tens of thousands of km since the impact). They are used for the
    /// impact-relative speed and the radial direction, so the wreck is clamped on the correct
    /// side of the body (using the body's stale end-of-tick position for the direction could
    /// put it on the far side at high warp). The surface clamp itself uses the body's current
    /// position, since that is where the body renders this frame.
    /// </remarks>
    private void ResolveOnRailsImpact(
        Vessel vessel, CelestialBody reference, Vector3d refPos, Vector3d refVel)
    {
        var    relP0       = vessel.Position - refPos;
        var    relV0       = vessel.Velocity - refVel;
        double impactSpeed = relV0.Magnitude; // conservative: full orbital speed

        vessel.IsDestroyed      = true;
        vessel.DestructionCause = VesselDestructionCause.GroundImpact;
        vessel.CrashImpactSpeed = impactSpeed;
        vessel.CrashSimPosition = vessel.Position;

        // Clamp to the body's current surface for the renderer, along the true impact direction.
        var dir = relP0.Magnitude > 0.0 ? relP0.Normalized : Vector3d.Up;
        AnchorToSurface(vessel, reference, dir, 0.5);
    }
}
