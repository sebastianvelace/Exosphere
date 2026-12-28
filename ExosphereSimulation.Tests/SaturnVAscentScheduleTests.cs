namespace ExosphereSimulation.Tests;

using Exosphere.Simulation;
using Exosphere.Simulation.Construction;
using Exosphere.Simulation.Data;
using Exosphere.Simulation.Flight;
using Exosphere.Simulation.Math;
using Exosphere.Simulation.Parts;
using Exosphere.Simulation.Persistence;

public sealed class SaturnVAscentScheduleTests
{
    [Theory]
    [InlineData(0.0, 40_000.0)]
    [InlineData(40_000.0, 0.0)]
    public void ExhaustedConstituentCutsOffEvenAboveTheAggregateResidual(double fuel, double oxidizer)
    {
        var vessel = Tank(fuel, oxidizer);

        Assert.True(SaturnVAscentSchedule.SicPropellantKg(vessel)
            > SaturnVAscentSchedule.As506.SicCutoffResidualKg);
        Assert.True(SaturnVAscentSchedule.As506.IsSicCutoff(vessel, 160.0));
    }

    [Fact]
    public void FundedHeaderFeedKeepsTheBurnAvailableAfterMainTanksEmpty()
    {
        var vessel = Tank(0.0, 0.0, headerFuel: 10_000.0, headerOxidizer: 30_000.0);

        Assert.False(SaturnVAscentSchedule.As506.IsSicCutoff(vessel, 160.0));
    }

    [Fact]
    public void NonemptyStoresRetainTheResidualAndClockPolicies()
    {
        Assert.False(SaturnVAscentSchedule.As506.IsSicCutoff(Tank(25_000, 25_000), 160.0));
        Assert.True(SaturnVAscentSchedule.As506.IsSicCutoff(Tank(10_000, 20_000), 160.0));
        Assert.True(SaturnVAscentSchedule.As506.IsSicCutoff(Tank(25_000, 25_000),
            SaturnVAscentSchedule.As506.SicOutboardCutoffSeconds + 15.0));
    }

    private static readonly SaturnVAscentSchedule ClockOnly = SaturnVAscentSchedule.As503 with { SicCutoffResidualKg = 0.0 };

    [Fact]
    public void ClockOnlyScheduleKeepsItsExistingCutoff()
    {
        var empty = Tank(0, 0);
        Assert.False(ClockOnly.IsSicCutoff(empty, 20.0));
        Assert.True(ClockOnly.IsSicCutoff(empty,
            SaturnVAscentSchedule.As503.SicOutboardCutoffSeconds));
    }

    [Fact]
    public void AShortFuelledAs506StagesAfterFeedExhaustionWithoutWaitingForTheGuard()
    {
        double exhaustion = double.NaN, separation = double.NaN;
        bool drained = false;
        var schedule = SaturnVAscentSchedule.As506;
        SaturnVAscentFlight.Fly(variantFile: "apollo11_saturn5_as506_1969.json",
            untilElapsedSeconds: 180.0, afterTick: (vessel, elapsed, _) =>
            {
                var tank = vessel.Parts.Parts.SingleOrDefault(p => p.Definition.HasVehicleRole("sic_tank"));
                if (tank == null)
                {
                    if (double.IsNaN(separation)) separation = elapsed;
                    return;
                }
                // At its published loads and mixture ratio AS-506 reaches its residual with both propellants
                // aboard; 25 t less fuel strands the oxidizer.
                if (!drained) tank.LiquidFuel -= 25_000.0;
                drained = true;
                if (double.IsNaN(exhaustion) && tank.LiquidFuel + tank.HeaderLiquidFuel == 0.0)
                {
                    exhaustion = elapsed;
                    // Reproduces the trapped residual rather than an ordinary threshold cutoff.
                    Assert.True(SaturnVAscentSchedule.SicPropellantKg(vessel) > schedule.SicCutoffResidualKg);
                }
            });

        Assert.True(double.IsFinite(exhaustion));
        Assert.InRange(separation - exhaustion, schedule.SicSeparationDelaySeconds,
            schedule.SicSeparationDelaySeconds + 0.04);
    }

    [Fact]
    public void TheArmsLetGoAtTheirFlownTimeAndNeverWithoutThrust()
    {
        foreach (var schedule in new[] { SaturnVAscentSchedule.As503, SaturnVAscentSchedule.As506 })
        {
            // SP-4029: ignition command 6.6 and 6.4 s before range zero, all arms released 0.3 s after it.
            double hold = schedule.HoldDownReleaseRangeTimeSeconds - schedule.IgnitionRangeTimeSeconds;
            Assert.InRange(hold, 6.6, 6.9);
            Assert.False(schedule.IsHoldDownReleaseDue(hold - 0.05, 1.2, 1.0));
            Assert.True(schedule.IsHoldDownReleaseDue(hold, 1.2, 1.0));
            Assert.False(schedule.IsHoldDownReleaseDue(hold + 5.0, 0.9, 1.0));
        }
    }

    [Theory]
    [InlineData("apollo8_saturn5_as503_1968.json", 4.5, 0.762)]
    [InlineData("apollo11_saturn5_as506_1969.json", 4.34, 0.764)]
    public void TheSiiMixtureStepLowersItsThrustAndSurvivesASave(string variant, double ratio, double thrustFraction)
    {
        var root = SaturnVAscentFlight.DataDirectory();
        var catalog = PartCatalog.LoadFromDirectory(Path.Combine(root, "parts"));
        var vessel = VehicleVariantDefinition.LoadFromJson(Path.Combine(root, "vehicles", variant))
            .Build(catalog).ToVessel("Saturn V", "saturn-v");
        var schedule = variant.Contains("as506", StringComparison.Ordinal) ? SaturnVAscentSchedule.As506 : SaturnVAscentSchedule.As503;
        static Part Sii(Vessel v) => v.Parts.Parts.Single(p => p.Definition.HasVehicleRole("sii_engine_cluster"));

        schedule.OperateSiiEngines(vessel, schedule.SiiMixtureShiftSeconds - 0.01);
        Assert.Equal(5.5, Sii(vessel).MixtureRatio);
        double high = Sii(vessel).GetFullThrottleThrustMagnitude();
        schedule.OperateSiiEngines(vessel, schedule.SiiMixtureShiftSeconds);
        Assert.Equal(ratio, Sii(vessel).MixtureRatio);
        Assert.Equal(thrustFraction, Sii(vessel).GetFullThrottleThrustMagnitude() / high, 9);

        var universe = Universe.LoadFromDataDirectory(root);
        vessel.Position = universe.GetBody("earth")!.Position + new Vector3d(7e6, 0.0, 0.0);
        vessel.ReferenceBodyId = "earth";
        universe.AddVessel(vessel);
        universe.ActiveVessel = vessel;
        var restored = Universe.LoadFromDataDirectory(root);
        SaveGameV2Codec.Restore(restored, SaveGameV2Json.DeserializeOrMigrate(
            SaveGameV2Json.Serialize(SaveGameV2Codec.Capture(universe))), catalog);
        Assert.Equal(ratio, Sii(restored.ActiveVessel!).MixtureRatio);
        restored = Universe.LoadFromDataDirectory(root);
        MissionSaveSerializer.Restore(restored, MissionSaveSerializer.Capture(universe), catalog.Parts);
        Assert.Equal(ratio, Sii(restored.ActiveVessel!).MixtureRatio);
    }

    private static Vessel Tank(double fuel, double oxidizer, double headerFuel = 0.0, double headerOxidizer = 0.0)
    {
        var vessel = new Vessel();
        vessel.Parts.SetRoot(new Part(new PartDefinition
        {
            Id = "sic-feed", VehicleRole = "sic_tank", MassDry = 1.0,
            FuelCapacityLF = fuel, FuelCapacityOx = oxidizer,
            HeaderTanks =
            [
                new() { Id = "fuel-line", Propellant = "liquid_fuel", CapacityKg = headerFuel },
                new() { Id = "oxidizer-line", Propellant = "oxidizer", CapacityKg = headerOxidizer },
            ],
        }));
        return vessel;
    }
}
