namespace Exosphere.Simulation;

/// <summary>
/// Divides the time a display shows into whole simulation frames of 1/60 s. Engine starts, actuators
/// and guidance act at the end of an integration step, so a flight whose steps are cut by the
/// display's frames depends on the display: a Falcon 9 reached T+480 s 1.7 km and 9 m/s apart at 30
/// and at 60 frames per second. The simulation therefore always runs the frames it is qualified at.
/// </summary>
public sealed class SimulationFrameClock
{
    public const double FrameSeconds = 1.0 / 60.0;

    // Shown and not simulated yet (positive), or simulated ahead of the display (negative).
    private double _owedSeconds;

    /// <summary>
    /// Whole frames to simulate for <paramref name="displaySeconds"/> more on screen. The simulation
    /// stays within half a frame of the display, so a screen near 60 Hz gets one frame each time.
    /// </summary>
    public int Advance(double displaySeconds)
    {
        if (!double.IsFinite(displaySeconds) || displaySeconds <= 0.0) return 0;
        _owedSeconds += displaySeconds;
        int frames = (int)System.Math.Floor(_owedSeconds / FrameSeconds + 0.5);
        _owedSeconds -= frames * FrameSeconds;
        return frames;
    }
}
