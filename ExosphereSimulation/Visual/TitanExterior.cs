namespace Exosphere.Simulation.Visual;

/// <summary>
/// Paint of the Gemini VIII launcher, Titan II GLV-8. Render only.
///
/// Heights are metres above the LR87 nozzle exit plane, the datum of the stacked parts. They were read
/// on NASA S66-24465 with a camera fitted to the nozzle exits and the 27.5 m joint with the spacecraft
/// adapter; the fit puts the stage joint at 19.2 m, the published 63 ft of stage I. The parts carry
/// that joint 1.23 m higher, at the top of the LR91 engine, so everything above the stage I tank is
/// drawn <see cref="StageTwoRaiseM"/> above the height in the photograph. Azimuths are degrees around
/// the vehicle seen from outside, positive to the right, with the umbilical tower at 0 and the
/// photograph taken from 270. Sources and uncertainty: data/provenance/historical_exteriors_2026.json.
/// </summary>
public static class TitanExterior
{
    /// <summary>Lower edge of the aft skirt. The LR87 hangs below it on an open truss.</summary>
    public const double SkirtBottomM = 3.07;
    public const double LowerBarBottomM = 4.05;
    public const double LowerRingBottomM = 7.25;
    public const double LowerRingTopM = 8.70;

    /// <summary>White paint below, bare aluminium above.</summary>
    public const double WhiteTopM = 11.73;

    public const double StageTwoRaiseM = 1.23;
    public const double HoleCentreM = 18.31 + StageTwoRaiseM;
    public const double VentBottomM = 18.43 + StageTwoRaiseM;
    public const double UpperBarBottomM = 19.31 + StageTwoRaiseM;
    public const double UpperRingBottomM = 21.25 + StageTwoRaiseM;
    public const double UpperRingTopM = 21.55 + StageTwoRaiseM;
    public const double UpperSerialM = 22.09 + StageTwoRaiseM;

    public const double LowerSerialM = 3.60;
    public const double SerialAzimuthDeg = 290.0;
    public const double SerialLetterM = 0.25;

    public const double NameTopM = 17.40;
    public const double NameAzimuthDeg = 200.0;
    public const double NameLetterM = 0.50;
    public const double NamePitchM = 0.61;

    public const int HoleCount = 24;
    public const double HoleRadiusM = 0.12;

    /// <summary>Black bars, at the same azimuths on both stages.</summary>
    public static IReadOnlyList<PaintSector> Bars { get; } =
        [new(-22.5, 22.5), new(67.5, 112.5), new(157.5, 202.5), new(247.5, 292.5)];

    /// <summary>Openings for the LR91 exhaust: four slots between ribs under each white panel.</summary>
    public static IReadOnlyList<PaintSector> Vents { get; } =
        [.. from panel in Enumerable.Range(0, 4)
            from slot in Enumerable.Range(0, 4)
            let start = 45.0 + 90.0 * panel - 26.25 + 13.5 * slot
            select new PaintSector(start, start + 12.0)];
}
