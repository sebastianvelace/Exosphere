namespace Exosphere.Simulation.Acoustics;

using Exosphere.Simulation.Parts;

/// <summary>The plume of the engines that burn now, as a source of sound.</summary>
/// <param name="SoundPowerW">Power it would radiate in sea-level air.</param>
/// <param name="ExhaustSpeedMps">Thrust-weighted effective exhaust speed.</param>
/// <param name="EffectiveDiameterM">One nozzle with the exit area of all of them.</param>
public readonly record struct EngineExhaust(double ThrustN, double SoundPowerW, double ExhaustSpeedMps,
    double EffectiveDiameterM)
{
    /// <summary>Reads the delivered thrust and flow of every engine of the firing stage.</summary>
    public static EngineExhaust Sample(PartGraph parts, double ambientPressurePa)
    {
        double thrust = 0.0, power = 0.0, weightedSpeed = 0.0, squaredDiameters = 0.0;
        foreach (var part in parts.ActiveEngineList)
        {
            if (!part.HasEngineRuntime)
            {
                Add(part.GetThrustMagnitude(ambientPressurePa), part.GetMassFlow(ambientPressurePa), null);
                continue;
            }
            for (int i = 0; i < part.EngineStates.Count; i++)
            {
                var sample = part.GetEngineInstancePerformance(i, ambientPressurePa);
                Add(sample.ThrustN, sample.MassFlowKgS, part.ResolveEngineModel(part.EngineStates[i]));
            }
        }
        return new EngineExhaust(thrust, power, thrust > 0.0 ? weightedSpeed / thrust : 0.0,
            System.Math.Sqrt(squaredDiameters));

        void Add(double engineThrust, double massFlow, Propulsion.EngineModelDefinition? model)
        {
            if (engineThrust <= 0.0 || massFlow <= 0.0) return;
            double speed = engineThrust / massFlow;
            thrust += engineThrust;
            weightedSpeed += engineThrust * speed;
            double diameter = model?.BellExitDiameterM ?? LaunchAcoustics.TypicalExitDiameterM(engineThrust);
            squaredDiameters += diameter * diameter;
            power += LaunchAcoustics.SoundPowerW(engineThrust, speed,
                model?.AcousticEfficiency ?? LaunchAcoustics.DefaultAcousticEfficiency);
        }
    }
}
