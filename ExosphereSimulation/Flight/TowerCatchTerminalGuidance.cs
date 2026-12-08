namespace Exosphere.Simulation.Flight;

using Exosphere.Simulation.Math;

/// <summary>
/// Horizontal guidance that brings the ship over the cradle on the clock of its own descent.
/// A descent decelerating uniformly to rest at the cradle has <c>h = d·T/2</c>, with
/// <c>d</c> the descent speed and <c>T</c> the time left, so the descent itself measures
/// <c>2/T = d/h</c>. A horizontal miss <c>r</c> closed on the same clock at uniform
/// deceleration needs a closing speed <c>r·d/h</c> and a deceleration <c>r·(d/h)²/2</c>: the
/// ship flies a straight line from where it is to the cradle, both channels reaching zero
/// together. That trajectory solves the law exactly with no feedback, so the feedback gain
/// only corrects disturbances and can stay inside the attitude bandwidth of the lit engines,
/// unlike a time-to-go law whose gains grow without bound as <c>T</c> runs out.
/// </summary>
public static class TowerCatchTerminalGuidance
{
    /// <summary>
    /// Uniform deceleration (m/s², upward) that brings the current descent to the terminal
    /// gate: <c>(d² − v_g²) / (2(h − h_g))</c>. Zero once the ship is at or below the gate, or
    /// already slower than the gate speed.
    /// </summary>
    public static double GateDecelerationMps2(TowerCatchBurnDefinition definition, double clearanceM,
        double descentSpeedMps)
    {
        double gate = definition.TerminalProfileClearanceM;
        double gateSpeed = definition.TargetDescentSpeedMps(gate);
        double room = clearanceM - gate;
        if (room <= 0.0 || descentSpeedMps <= gateSpeed) return 0.0;
        return (descentSpeedMps * descentSpeedMps - gateSpeed * gateSpeed) / (2.0 * room);
    }

    /// <summary>
    /// Side deceleration (m/s²) that stops the whole horizontal speed within the distance to
    /// the cradle, |v|²/2d. A ship sliding away from the cradle, or across it, needs at least
    /// this to turn back, so the measure does not drop to zero once the cradle is passed.
    /// </summary>
    public static double StoppingDecelerationMps2(Vector3d offset, Vector3d velocity) =>
        velocity.MagnitudeSquared / (2.0 * System.Math.Max(1.0, offset.Magnitude));

    /// <summary>
    /// Side acceleration (m/s²) that stops a ship closing on the cradle over it: along the
    /// ship–cradle line, <c>margin·v²/(2d)</c> against the closing speed, and across it,
    /// damping at <paramref name="crossGainPerSecond"/>. Returns <paramref name="plan"/> when
    /// the ship is within 5 m, not closing, or when the plan already brakes harder.
    /// </summary>
    public static Vector3d StoppingCommand(Vector3d offset, Vector3d velocity, Vector3d plan,
        double margin, double crossGainPerSecond)
    {
        double distance = offset.Magnitude;
        if (distance <= 5.0) return plan;
        var radial = offset / distance;
        double closing = -velocity.Dot(radial);
        if (closing <= 0.0) return plan;
        var across = velocity + radial * closing;
        var stopping = radial * (margin * closing * closing / (2.0 * distance)) - across * crossGainPerSecond;
        return stopping.Dot(radial) > plan.Dot(radial) ? stopping : plan;
    }

    /// <summary>
    /// Shortest time (s) to bring a horizontal offset and velocity to rest over the cradle with
    /// a bang-bang side acceleration of <paramref name="authorityMps2"/>: the radial channel
    /// stops any motion away, then accelerates and brakes over the distance left (or past it
    /// and back when it is already closing too fast to stop); the cross channel adds the time
    /// to kill its own speed.
    /// </summary>
    public static double LateralTimeS(Vector3d offset, Vector3d velocity, double authorityMps2)
    {
        double a = System.Math.Max(1e-3, authorityMps2);
        double distance = offset.Magnitude;
        var radial = distance > 1e-6 ? offset / distance : Vector3d.Zero;
        double closing = -velocity.Dot(radial);
        double across = (velocity + radial * closing).Magnitude;
        double time;
        if (closing < 0.0)
        {
            double away = -closing;
            time = away / a + 2.0 * System.Math.Sqrt((distance + away * away / (2.0 * a)) / a);
        }
        else
        {
            double stop = closing * closing / (2.0 * a);
            time = stop >= distance
                ? closing / a + 2.0 * System.Math.Sqrt((stop - distance) / a)
                : (-closing + 2.0 * System.Math.Sqrt(0.5 * closing * closing + a * distance)) / a;
        }
        return time + across / a;
    }

    /// <summary>
    /// Time (s) the descent takes to the terminal gate at uniform deceleration from the
    /// current state, <c>2(h − h_g)/(d + v_g)</c>. Zero at or below the gate; infinite when
    /// the ship is not descending onto it. The horizontal miss must be closed by then: below
    /// the gate the ship settles almost vertically onto the pins.
    /// </summary>
    public static double TimeToGateS(TowerCatchBurnDefinition definition, double clearanceM, double descentSpeedMps)
    {
        double gate = definition.TerminalProfileClearanceM;
        double gateSpeed = definition.TargetDescentSpeedMps(gate);
        if (clearanceM <= gate) return 0.0;
        if (descentSpeedMps + gateSpeed <= 0.0) return double.PositiveInfinity;
        return 2.0 * (clearanceM - gate) / (descentSpeedMps + gateSpeed);
    }
}
