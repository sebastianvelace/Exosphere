namespace Exosphere.Game;

using Godot;

/// <summary>Flames of Starship and Super Heavy that lean with the engines that feed them.</summary>
public partial class PlumeSystem
{
    /// <summary>
    /// Turns the flame of one ship engine about its joint. Vacuum engines are 0 to 2 and sea-level engines 3 to 5.
    /// </summary>
    public void TurnShipFlame(int engine, Vector3 axis, Vector3 joint)
    {
        if (engine < _shipUnits.Count) Turn(_shipUnits[engine], axis, joint);
    }

    /// <summary>
    /// Leans the merged flames of the booster: the common column with the mean of all burning engines, the two inner
    /// circles with their own mean. The outer engines are fixed.
    /// </summary>
    public void TurnBoosterFlames(Vector3 column, Vector3 inner, Vector3 middle, Vector3 joint)
    {
        if (_shUnits.Count < 3) return;
        Turn(_shUnits[0], column, joint);
        Turn(_shUnits[1], inner, joint);
        Turn(_shUnits[2], middle, joint);
    }

    private static void Turn(PlumeUnit unit, Vector3 axis, Vector3 joint)
    {
        var turn = new Basis(new Quaternion(Vector3.Up, axis));
        unit.Swivel.Transform = new Transform3D(turn, joint - turn * joint);
    }
}
