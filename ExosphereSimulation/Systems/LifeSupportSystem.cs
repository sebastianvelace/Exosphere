namespace Exosphere.Simulation.Systems;

/// <summary>
/// Crew consumables of one cabin: oxygen, drinking water, food and the lithium hydroxide that holds the
/// carbon dioxide down. Rates per person are those of the NASA baseline values document and the
/// loads come from the parts (<see cref="LifeSupportStores"/>); every constant here has a record in
/// <c>data/provenance/life_support_2026.json</c>. A craft without a cabin, or without crew, uses nothing.
/// </summary>
public class LifeSupportSystem
{
    public const double OxygenKgPerCrewDay = 0.895;
    public const double CO2KgPerCrewDay = 1.085;
    /// <summary>3.217 kg to drink and 0.760 kg in the food.</summary>
    public const double WaterKgPerCrewDay = 3.977;
    public const double FoodKgPerCrewDay = 0.800;

    /// <summary>Gas the suit loop drives through the lithium hydroxide: 35 cu ft/min for three in Apollo.</summary>
    public const double ScrubberFlowM3PerCrewS = 0.0055060;

    /// <summary>Apollo limit, 7.6 mm Hg.</summary>
    public const double CO2AlertPressurePa = 1013.0;
    /// <summary>A few minutes here cost consciousness: 100,000 ppm at sea level.</summary>
    public const double CO2LethalPressurePa = 10_132.5;

    private const double SecondsPerDay = 86_400.0;
    private const double OxygenAlertFraction = 0.2;
    private const double CabinTemperatureK = 293.0;
    private const double CO2MolarMassKg = 0.0440095;
    private const double GasConstant = 8.314462618;

    private const double EcLoadPerCrewActiveKw = 0.45;
    private const double EcLoadStandbyKw       = 0.15;

    private static readonly double CO2MassPerM3Pa = CO2MolarMassKg / (GasConstant * CabinTemperatureK);

    public LifeSupportStores Stores { get; private set; }
    public double OxygenKg { get; private set; }
    /// <summary>Carbon dioxide in the cabin air.</summary>
    public double CO2Kg { get; private set; }
    /// <summary>Carbon dioxide the remaining lithium hydroxide can still absorb.</summary>
    public double Co2SorbentKg { get; private set; }
    public double WaterKg { get; private set; }
    public double FoodKg { get; private set; }

    public bool OxygenAlert { get; private set; }
    public bool CO2Alert { get; private set; }
    public bool CrewAlive { get; private set; } = true;

    /// <summary>
    /// Takes over the vessel's declared loads. Parts that join bring theirs full; stores that leave with a
    /// stage are gone, and what stays aboard is full first (the Apollo surge tank was kept for the entry).
    /// </summary>
    public void SetStores(LifeSupportStores stores)
    {
        if (stores == Stores) return;
        stores.Validate();
        OxygenKg = Carry(OxygenKg, Stores.OxygenKg, stores.OxygenKg);
        WaterKg = Carry(WaterKg, Stores.WaterKg, stores.WaterKg);
        FoodKg = Carry(FoodKg, Stores.FoodKg, stores.FoodKg);
        Co2SorbentKg = Carry(Co2SorbentKg, Stores.Co2SorbentKg, stores.Co2SorbentKg);
        Stores = stores;
        RefreshAlerts();

        static double Carry(double amount, double before, double now) =>
            System.Math.Min(amount + System.Math.Max(0.0, now - before), now);
    }

    public LifeSupportState CaptureState() => new()
    {
        Stores = Stores,
        OxygenKg = OxygenKg,
        CO2Kg = CO2Kg,
        Co2SorbentKg = Co2SorbentKg,
        WaterKg = WaterKg,
        FoodKg = FoodKg,
        CrewAlive = CrewAlive,
    };

    public void RestoreState(LifeSupportState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        state.Validate();
        Stores = state.Stores;
        OxygenKg = state.OxygenKg;
        CO2Kg = state.CO2Kg;
        Co2SorbentKg = state.Co2SorbentKg;
        WaterKg = state.WaterKg;
        FoodKg = state.FoodKg;
        CrewAlive = state.CrewAlive;
        RefreshAlerts();
    }

    public void Reset() => RestoreState(new LifeSupportState());

    public double GetEcLoadKw(int crewCount, SystemsMissionPhase phase)
    {
        if (crewCount <= 0 || !CrewAlive) return 0.0;
        if (phase == SystemsMissionPhase.Idle) return EcLoadStandbyKw;

        double perCrew = EcLoadPerCrewActiveKw * phase switch
        {
            SystemsMissionPhase.HighLoad => 1.2,
            SystemsMissionPhase.Entry => 1.3,
            SystemsMissionPhase.PeakHeating => 1.5,
            _ => 1.0, // Active / cruise
        };
        return perCrew * crewCount;
    }

    public void Tick(double dt, int crewCount, SystemsMissionPhase phase = SystemsMissionPhase.Active)
    {
        if (!Stores.HasCabin || !CrewAlive || crewCount <= 0) return;
        if (phase == SystemsMissionPhase.Idle) return; // on the pad the ground supplies the cabin

        double crewDays = crewCount * dt / SecondsPerDay;
        OxygenKg = System.Math.Max(0.0, OxygenKg - OxygenKgPerCrewDay * crewDays);
        FoodKg = System.Math.Max(0.0, FoodKg - FoodKgPerCrewDay * crewDays);
        WaterKg = System.Math.Clamp(WaterKg - WaterKgPerCrewDay * crewDays
            + Stores.WaterProductionKgPerDay * dt / SecondsPerDay, 0.0, Stores.WaterKg);
        TickCO2(dt, crewCount);

        RefreshAlerts();
        if (IsLethal(Stores, OxygenKg, CO2Kg)) CrewAlive = false;
    }

    /// <summary>
    /// The crew adds CO2 at a constant rate and the scrubber removes the share of the cabin air it
    /// passes, so the concentration settles where both are equal, whatever the crew size. Solved
    /// exactly over the step: time warp must not change it. What the lithium hydroxide can no
    /// longer absorb stays in the cabin.
    /// </summary>
    private void TickCO2(double dt, int crewCount)
    {
        double exhaled = CO2KgPerCrewDay * crewCount * dt / SecondsPerDay;
        double turnover = ScrubberFlowM3PerCrewS * crewCount / Stores.CabinVolumeM3;
        double settled = CO2KgPerCrewDay / SecondsPerDay / ScrubberFlowM3PerCrewS * Stores.CabinVolumeM3;
        double scrubbed = settled + (CO2Kg - settled) * System.Math.Exp(-turnover * dt);
        double absorbed = System.Math.Min(CO2Kg + exhaled - scrubbed, Co2SorbentKg);
        Co2SorbentKg -= absorbed;
        CO2Kg += exhaled - absorbed;
    }

    /// <summary>Carbon dioxide partial pressure in the cabin.</summary>
    public double CO2PressurePa => Stores.HasCabin ? CO2Kg / (Stores.CabinVolumeM3 * CO2MassPerM3Pa) : 0.0;

    /// <summary>True when these amounts no longer keep a crew alive.</summary>
    public static bool IsLethal(LifeSupportStores stores, double oxygenKg, double co2Kg) => stores.HasCabin
        && (oxygenKg <= 0.0 || co2Kg >= CO2LethalPressurePa * CO2MassPerM3Pa * stores.CabinVolumeM3);

    private double CO2AlertKg => CO2AlertPressurePa * CO2MassPerM3Pa * Stores.CabinVolumeM3;

    private void RefreshAlerts()
    {
        OxygenAlert = OxygenKg < Stores.OxygenKg * OxygenAlertFraction;
        CO2Alert = Stores.HasCabin && CO2Kg > CO2AlertKg;
    }

    public double OxygenFraction => Fraction(OxygenKg, Stores.OxygenKg);
    /// <summary>Partial pressure over the alert limit: 1 is the limit.</summary>
    public double CO2Fraction => CO2PressurePa / CO2AlertPressurePa;
    public double WaterFraction => Fraction(WaterKg, Stores.WaterKg);
    public double FoodFraction => Fraction(FoodKg, Stores.FoodKg);

    private static double Fraction(double amount, double capacity) => capacity > 0.0 ? amount / capacity : 0.0;

    /// <summary>
    /// Returns the first time at which an active crew resource reaches an existing alert
    /// threshold. The result is a projection only: it does not mutate the system and it
    /// deliberately uses the same rates as <see cref="Tick"/>. <c>null</c> means that the
    /// selected phase has no consumption.
    /// </summary>
    public double? GetNextAlertDeadlineSeconds(
        int crewCount,
        SystemsMissionPhase phase = SystemsMissionPhase.Active)
    {
        if (!Stores.HasCabin || !CrewAlive || crewCount <= 0 || phase == SystemsMissionPhase.Idle)
            return null;

        double oxygenSeconds = (OxygenKg - Stores.OxygenKg * OxygenAlertFraction)
            / (OxygenKgPerCrewDay * crewCount) * SecondsPerDay;
        // Below the limit the alert comes only once the lithium hydroxide is spent, and by then
        // everything exhaled is either in it or in the cabin.
        double co2Seconds = CO2Alert ? 0.0
            : (CO2AlertKg + Co2SorbentKg - CO2Kg) / (CO2KgPerCrewDay * crewCount) * SecondsPerDay;
        return System.Math.Max(0.0, System.Math.Min(oxygenSeconds, co2Seconds));
    }
}
