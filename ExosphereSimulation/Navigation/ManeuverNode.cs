using Exosphere.Simulation.Math;

namespace Exosphere.Simulation.Navigation;

public enum TransferKind
{
    HeliocentricHohmann,
    LunarLambert,
}

/// <summary>Representa un nodo de maniobra de transferencia calculado.</summary>
public class ManeuverNode
{
    /// <summary>Tiempo de simulación (s) al que iniciar el burn.</summary>
    public double   BurnTime       { get; set; }

    /// <summary>Vector Δv en espacio mundo (m/s).</summary>
    public Vector3d DeltaV         { get; set; }

    /// <summary>Magnitud |Δv| (m/s).</summary>
    public double   DvMagnitude    { get; set; }

    /// <summary>ID del cuerpo destino.</summary>
    public string?  TargetBodyId   { get; set; }

    /// <summary>Tiempo de vuelo hasta la llegada (s).</summary>
    public double   TimeOfFlight   { get; set; }

    /// <summary>Δv del segundo burn (circularización en destino) (m/s).</summary>
    public double   SecondBurnDv   { get; set; }

    /// <summary>Semi-eje mayor de la elipse de transferencia (m).</summary>
    public double   TransferSma    { get; set; }

    /// <summary>Required coplanar target lead angle at departure (rad), [0, 2pi).</summary>
    public double   RequiredPhaseAngle { get; set; }

    /// <summary>Factor de ajuste manual del usuario (±10% por pasos de 5%).</summary>
    public double   DvAdjustFactor { get; set; } = 1.0;

    public string ReferenceBodyId { get; set; } = "sun";
    public TransferKind TransferKind { get; set; }
    public string BurnLabel { get; set; } = "DV1";
    public string ArrivalBurnLabel { get; set; } = "DV2";
    public Vector3d PlannedDeparturePosition { get; set; }
    public Vector3d PlannedPreBurnVelocity { get; set; }
    public double TargetPeriapsisAltitude { get; set; }
    public double PredictedPeriapsisAltitude { get; set; }
    public double BPlaneAimRadius { get; set; }
    public bool ArrivalImpact { get; set; }
}
