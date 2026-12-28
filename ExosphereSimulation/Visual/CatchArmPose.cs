namespace Exosphere.Simulation.Visual;

/// <summary>
/// Pose of the drawn catch arms of Starbase Pad 2. Both arms turn about one tower column. The physics
/// (<see cref="Physics.CatchArmRails"/>) already lets the rails close onto the hull wherever it hangs
/// between the open arms; this gives the swing that puts the drawn rails there. Angles are in the
/// horizontal plane, zero along the arms and positive towards the right-hand arm.
/// </summary>
public static class CatchArmPose
{
    /// <summary>Direction of both rails in the packed model.</summary>
    public const double ModelRailAngleRad = 15.08 * System.Math.PI / 180.0;
    /// <summary>Inner edge of each catch pad to the line through the hinge along the rail, in the model (m).</summary>
    public const double LeftInnerEdgeM = 3.61, RightInnerEdgeM = 3.66;
    /// <summary>Top of the catch pads above the hinge origin of the model (m).</summary>
    public const double PadTopAboveHingeM = 0.15;
    /// <summary>Centre of the catch pads along the rail from the hinge, in the model (m).</summary>
    public const double ModelPadStationM = 19.0;
    /// <summary>Gap left between a closed pad and the hull (m).</summary>
    public const double ClosedGapM = 0.05;
    /// <summary>
    /// The arms close while the pins come down from the first height to the second one over the rails (m). They
    /// start once the aft flaps, whose tops are 19 m below the pins of the V3 ship, have gone through.
    /// </summary>
    public const double CloseStartM = 19.0, CloseEndM = 3.0;

    /// <summary>
    /// Rail direction that leaves the inner edge of an arm at <paramref name="clearanceM"/> from a vehicle axis
    /// <paramref name="alongM"/> out from the hinge and <paramref name="acrossM"/> to the right.
    /// </summary>
    public static double RailAngle(bool left, double alongM, double acrossM, double clearanceM)
    {
        double distance = System.Math.Max(1e-3, System.Math.Sqrt(alongM * alongM + acrossM * acrossM));
        double offset = left ? LeftInnerEdgeM - clearanceM : clearanceM - RightInnerEdgeM;
        return System.Math.Atan2(acrossM, alongM) + System.Math.Asin(System.Math.Clamp(offset / distance, -1.0, 1.0));
    }

    /// <summary>Distance from the vehicle axis to the inner edge of an arm at a rail direction (m).</summary>
    public static double Clearance(bool left, double alongM, double acrossM, double railAngleRad)
    {
        double right = -alongM * System.Math.Sin(railAngleRad) + acrossM * System.Math.Cos(railAngleRad);
        return left ? right + LeftInnerEdgeM : RightInnerEdgeM - right;
    }

    /// <summary>
    /// Clearance to draw (m): open until the pins are near the rails, on the hull once they reach them.
    /// </summary>
    public static double ClearanceFor(double pinHeightAboveRailM, double openHalfGapM, double hullRadiusM)
    {
        double closed = hullRadiusM + ClosedGapM;
        double t = System.Math.Clamp((pinHeightAboveRailM - CloseEndM) / (CloseStartM - CloseEndM), 0.0, 1.0);
        return closed + (openHalfGapM - closed) * t * t * (3.0 - 2.0 * t);
    }
}
