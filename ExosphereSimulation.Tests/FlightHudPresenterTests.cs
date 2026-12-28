namespace ExosphereSimulation.Tests;

using Exosphere.Simulation;
using Exosphere.Simulation.Flight;
using Exosphere.Simulation.Construction;
using Exosphere.Simulation.Math;
using Exosphere.Simulation.Parts;
using Exosphere.Simulation.Presentation;
using Xunit;

public sealed class FlightHudPresenterTests
{
    [Theory]
    [InlineData("ASCENT_SH", 300.0, true, FlightAlertSeverity.Advisory)]
    [InlineData("MAX_Q", 300.0, true, FlightAlertSeverity.Advisory)]
    [InlineData("ASCENT_SHIP", 300.0, true, FlightAlertSeverity.Advisory)]
    [InlineData("MAX_Q", -100.0, true, FlightAlertSeverity.Critical)]
    [InlineData("MAX_Q", 300.0, false, FlightAlertSeverity.Critical)]
    [InlineData("COAST", 300.0, true, FlightAlertSeverity.Critical)]
    public void ImpactAlert_DistinguishesPoweredLaunchFromActualDescent(
        string phase, double verticalSpeed, bool powered, FlightAlertSeverity severity)
    {
        var (universe, body, vessel, _) = CreateVehicle();
        var catalog = PartCatalog.LoadFromDirectory(
            Path.Combine(FindRepoRoot().FullName, "data", "parts"));
        var engine = new Part(catalog["starship_engines"], "trajectory-engine");
        engine.ThrottleLevel = powered ? 1.0 : 0.0;
        if (powered)
            for (int i = 0; i < 100; i++) engine.AdvanceEngineRuntime(1.0, 0.02);
        vessel.Parts.SetRoot(engine);
        vessel.Position = body.GetPositionAlongDirection(Vector3d.Right, 8_000.0);
        vessel.Velocity = body.Velocity + new Vector3d(verticalSpeed, 0.0, 300.0);
        var presenter = new FlightHudPresenter();
        var snapshot = presenter.Capture(universe, vessel, phase, FlightHudViewMode.Exterior);
        Assert.True(snapshot.IsImpactTrajectory);
        var alert = Assert.Single(snapshot.Alerts, a => a.Code == "TRAJECTORY");
        Assert.Equal(severity, alert.Severity);

        // An already-latched advisory must escalate immediately when the climb ends.
        vessel.Velocity = body.Velocity + new Vector3d(-100.0, 0.0, 300.0);
        var descending = presenter.Capture(universe, vessel, phase, FlightHudViewMode.Exterior);
        Assert.Equal(FlightAlertSeverity.Critical,
            Assert.Single(descending.Alerts, a => a.Code == "TRAJECTORY").Severity);
    }

    [Fact]
    public void LostVehicleKeepsItsLastReadingsAndShowsNoLoads()
    {
        var (universe, body, vessel, _) = CreateVehicle();
        vessel.Position = body.GetPositionAlongDirection(Vector3d.Right, 40_000.0);
        vessel.Velocity = body.Velocity + new Vector3d(900.0, 0.0, 2_000.0);
        var presenter = new FlightHudPresenter();
        var flying = presenter.Capture(universe, vessel, "ASCENT_SHIP", FlightHudViewMode.Exterior);

        // The wreck keeps falling in the simulation, down through the ground.
        vessel.IsDestroyed = true;
        vessel.Position = body.GetPositionAlongDirection(Vector3d.Right, -348_000.0);
        vessel.Velocity = body.Velocity + new Vector3d(-2_667.0, 0.0, 0.0);
        var lost = presenter.Capture(universe, vessel, "CRASHED", FlightHudViewMode.Exterior);

        Assert.Equal("CRASHED", lost.MissionPhase);
        Assert.Equal(flying.AltitudeM, lost.AltitudeM);
        Assert.Equal(flying.SurfaceSpeedMps, lost.SurfaceSpeedMps);
        Assert.Equal(double.NaN, lost.DynamicPressurePa);
        Assert.Equal(double.NaN, lost.ProperAccelerationG);
        Assert.Empty(lost.Alerts);
    }

    [Theory]
    [InlineData("MECO")]
    [InlineData("SEPARATION")]
    public void CoastBetweenStagesIsNoImpactAlarmWhileItClimbs(string phase)
    {
        var (universe, body, vessel, _) = CreateVehicle();
        vessel.Position = body.GetPositionAlongDirection(Vector3d.Right, 60_000.0);
        vessel.Velocity = body.Velocity + new Vector3d(900.0, 0.0, 2_000.0);
        var climbing = new FlightHudPresenter().Capture(universe, vessel, phase, FlightHudViewMode.Exterior);
        vessel.Velocity = body.Velocity + new Vector3d(-100.0, 0.0, 2_000.0);
        var falling = new FlightHudPresenter().Capture(universe, vessel, phase, FlightHudViewMode.Exterior);

        Assert.Equal(FlightAlertSeverity.Advisory, Assert.Single(climbing.Alerts, a => a.Code == "TRAJECTORY").Severity);
        Assert.Equal(FlightAlertSeverity.Critical, Assert.Single(falling.Alerts, a => a.Code == "TRAJECTORY").Severity);
    }

    [Fact]
    public void ControlledReturnClearsEarlierImpactLatchAndUncontrolledCoastWarnsAgain()
    {
        var (universe, body, vessel, _) = CreateVehicle();
        vessel.Position = body.GetPositionAlongDirection(Vector3d.Right, 8_000.0);
        vessel.Velocity = body.Velocity + new Vector3d(-100.0, 0.0, 300.0);
        var presenter = new FlightHudPresenter();
        var uncontrolled = presenter.Capture(universe, vessel, "COAST", FlightHudViewMode.Exterior);
        Assert.Contains(uncontrolled.Alerts, a => a.Code == "TRAJECTORY");
        var controlled = presenter.Capture(universe, vessel, "AERO_DESCENT", FlightHudViewMode.Exterior);
        Assert.True(controlled.IsImpactTrajectory);
        Assert.DoesNotContain(controlled.Alerts, a => a.Code == "TRAJECTORY");
        var relinquished = presenter.Capture(universe, vessel, "COAST", FlightHudViewMode.Exterior);
        Assert.Contains(relinquished.Alerts, a => a.Code == "TRAJECTORY");
    }

    [Theory]
    [InlineData("ENTRY")]
    [InlineData("PEAK_HEATING")]
    [InlineData("AERO_DESCENT")]
    [InlineData("RETRO_BURN")]
    [InlineData("FINAL_DESCENT")]
    public void ImpactAlert_IsSuppressedDuringControlledDescent(string phase)
    {
        var (universe, body, vessel, _) = CreateVehicle();
        vessel.Position = body.GetPositionAlongDirection(Vector3d.Right, 8_000.0);
        vessel.Velocity = body.Velocity + new Vector3d(-100.0, 0.0, 300.0);

        var snapshot = new FlightHudPresenter().Capture(
            universe, vessel, phase, FlightHudViewMode.Exterior);

        Assert.True(snapshot.IsImpactTrajectory);
        Assert.DoesNotContain(snapshot.Alerts, alert => alert.Code == "TRAJECTORY");
        Assert.Equal(
            phase is "ENTRY" or "PEAK_HEATING" or "AERO_DESCENT"
                ? FlightNavigationMode.Entry
                : FlightNavigationMode.Land,
            snapshot.NavigationMode);
    }

    [Fact]
    public void Capture_ProducesOrbitalSnapshotWithoutUiPhysics()
    {
        var (universe, body, vessel, _) = CreateVehicle();
        vessel.Position = body.GetPositionAlongDirection(Vector3d.Right, 200_000.0);
        vessel.Velocity = body.Velocity
            + new Vector3d(0.0, 0.0, System.Math.Sqrt(body.GM / (vessel.Position - body.Position).Magnitude));

        var snapshot = new FlightHudPresenter().Capture(
            universe,
            vessel,
            "ORBIT",
            FlightHudViewMode.Exterior);

        Assert.Equal(vessel.Id, snapshot.VesselId);
        Assert.Equal(body.Id, snapshot.ReferenceBodyId);
        Assert.InRange(snapshot.AltitudeM, 199_999.0, 200_001.0);
        Assert.NotNull(snapshot.ApoapsisAltitudeM);
        Assert.NotNull(snapshot.PeriapsisAltitudeM);
        Assert.True(double.IsFinite(snapshot.TimeToPeriapsisS));
        var expectedElements = OrbitalElements.FromStateVector(
            vessel.Position - body.Position,
            vessel.Velocity - body.Velocity,
            body.GM,
            body.Id,
            universe.CurrentTime);
        var expectedTimeToPeriapsis = MissionPhaseTrack.ApproximateTimeToPeriapsisSec(
            expectedElements.SemiMajorAxis,
            expectedElements.Eccentricity,
            expectedElements.GetMeanAnomaly(universe.CurrentTime, body.GM),
            body.GM);
        Assert.Equal(expectedTimeToPeriapsis, snapshot.TimeToPeriapsisS, 10);
        var (periapsisRel, _) = MathUtils.OrbitalToInertialStateVector(
            expectedElements.SemiMajorAxis,
            expectedElements.Eccentricity,
            0.0,
            expectedElements.Inclination,
            expectedElements.LongitudeOfAscendingNode,
            expectedElements.ArgumentOfPeriapsis,
            body.GM);
        Assert.Equal(
            body.GetAltitude(body.Position + periapsisRel),
            snapshot.PeriapsisAltitudeM!.Value,
            3);
        double meanSpherePeriapsis = expectedElements.Periapsis - body.Radius;
        Assert.True(
            System.Math.Abs(snapshot.PeriapsisAltitudeM.Value - meanSpherePeriapsis) > 1_000.0,
            "HUD periapsis must be geodetic height, not r − R_mean");
        Assert.False(snapshot.IsImpactTrajectory);
        Assert.Equal(FlightNavigationMode.Orb, snapshot.NavigationMode);
        Assert.All(
            new[]
            {
                snapshot.AltitudeM,
                snapshot.SurfaceSpeedMps,
                snapshot.VerticalSpeedMps,
                snapshot.DynamicPressurePa,
                snapshot.TotalMassKg,
            },
            value => Assert.True(double.IsFinite(value)));
    }

    [Fact]
    public void MapSnapshot_UsesTargetNavigationWhenTargetExists()
    {
        var (universe, _, vessel, _) = CreateVehicle();

        var snapshot = new FlightHudPresenter().Capture(
            universe,
            vessel,
            "COAST",
            FlightHudViewMode.Map,
            hasNavigationTarget: true);

        Assert.Equal(FlightNavigationMode.Tgt, snapshot.NavigationMode);
        Assert.Equal(FlightHudViewMode.Map, snapshot.ViewMode);
    }

    [Fact]
    public void PropellantAlert_HasHysteresisAndAcknowledgement()
    {
        var (universe, _, vessel, tank) = CreateVehicle();
        var presenter = new FlightHudPresenter();
        tank.LiquidFuel = 10.0;

        var triggered = presenter.Capture(
            universe, vessel, "ASCENT_SH", FlightHudViewMode.Exterior);
        var alert = Assert.Single(triggered.Alerts, a => a.Code == "FUEL-LOW");
        Assert.Equal(FlightAlertSeverity.Caution, alert.Severity);
        Assert.False(alert.Acknowledged);
        Assert.NotEmpty(alert.RecommendedAction);

        presenter.AcknowledgeAlert(alert.Code);
        tank.LiquidFuel = 13.0;
        var hysteresis = presenter.Capture(
            universe, vessel, "ASCENT_SH", FlightHudViewMode.Exterior);
        Assert.True(Assert.Single(
            hysteresis.Alerts, a => a.Code == "FUEL-LOW").Acknowledged);

        tank.LiquidFuel = 16.0;
        var cleared = presenter.Capture(
            universe, vessel, "ASCENT_SH", FlightHudViewMode.Exterior);
        Assert.DoesNotContain(cleared.Alerts, a => a.Code == "FUEL-LOW");
    }

    [Theory]
    [InlineData("ASCENT_SHIP", 0.05, true)]
    [InlineData("FINAL_DESCENT", 1.0, false)]
    [InlineData("FINAL_DESCENT", 0.5, false)]
    [InlineData("FINAL_DESCENT", 0.1, true)]
    [InlineData("CAUGHT", 0.0, false)]
    public void LandingReserve_IsMeasuredAgainstTheHeaderTanks(string phase, double headerLoad, bool alerts)
    {
        var (universe, _, vessel, tank) = CreateVehicle();
        // Five percent of the whole load, all of it in the tank the vehicle lands on.
        tank.Definition.HeaderTanks.Add(new HeaderTankDef { Id = "h", Propellant = "liquid_fuel", CapacityKg = 5.0 });
        tank.LiquidFuel = 5.0 * headerLoad;

        var snapshot = new FlightHudPresenter().Capture(universe, vessel, phase, FlightHudViewMode.Exterior);

        Assert.Equal(alerts, snapshot.Alerts.Any(a => a.Code == "FUEL-LOW"));
        if (phase is "FINAL_DESCENT" or "CAUGHT") Assert.Equal(headerLoad, snapshot.LiquidFuelReserve, 9);
    }

    [Fact]
    public void EngineFailure_ProducesActionableEngineOutAlert()
    {
        var root = FindRepoRoot();
        var catalog = PartCatalog.LoadFromDirectory(
            Path.Combine(root.FullName, "data", "parts"));
        var body = CelestialBody.LoadFromJson(
            Path.Combine(root.FullName, "data", "bodies", "earth.json"));
        var engine = new Part(catalog["merlin1d_cluster9_block5"], "alert-octaweb");
        var vessel = new Vessel("alert-vessel")
        {
            Position = body.GetPositionAlongDirection(Vector3d.Right, 1_000.0),
            ReferenceBodyId = body.Id,
        };
        vessel.Parts.SetRoot(engine);
        var universe = new Universe { ActiveVessel = vessel };
        universe.AddBody(body);
        universe.AddVessel(vessel);
        for (int i = 0; i < 100; i++) engine.AdvanceEngineRuntime(1.0, 0.02);
        engine.FailEngine(engine.EngineStates[5].InstanceId, "TURBOPUMP");

        var snapshot = new FlightHudPresenter().Capture(
            universe, vessel, "ASCENT_SH", FlightHudViewMode.Exterior);
        var alert = Assert.Single(snapshot.Alerts, a => a.Code == "ENGINE-OUT");

        Assert.Equal(9, snapshot.NominalEngineCount);
        Assert.Equal(8, snapshot.ActiveEngineCount);
        Assert.Equal(1, snapshot.FailedEngineCount);
        Assert.Equal("TURBOPUMP", snapshot.PrimaryEngineFailureCode);
        Assert.Equal(FlightAlertSeverity.Caution, alert.Severity);
        Assert.Contains("guidance", alert.RecommendedAction, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AggregateEnginePart_PreservesDeclaredClusterCountInHud()
    {
        var root = FindRepoRoot();
        var catalog = PartCatalog.LoadFromDirectory(
            Path.Combine(root.FullName, "data", "parts"));
        var body = CelestialBody.LoadFromJson(
            Path.Combine(root.FullName, "data", "bodies", "earth.json"));
        var engine = new Part(catalog["starship_engines"], "hud-cluster");
        engine.SelectEngineCount(3);
        engine.ThrottleLevel = 1.0;
        for (int i = 0; i < 100; i++)
            engine.AdvanceEngineRuntime(1.0, 0.02);
        var vessel = new Vessel("hud-cluster-vessel")
        {
            Position = body.GetPositionAlongDirection(Vector3d.Right, 1_000.0),
            ReferenceBodyId = body.Id,
        };
        vessel.Parts.SetRoot(engine);
        var universe = new Universe { ActiveVessel = vessel };
        universe.AddBody(body);
        universe.AddVessel(vessel);

        var snapshot = new FlightHudPresenter().Capture(
            universe, vessel, "ASCENT_SH", FlightHudViewMode.Exterior);

        Assert.Equal(6, snapshot.NominalEngineCount);
        Assert.Equal(3, snapshot.ActiveEngineCount);
        Assert.Equal(0, snapshot.FailedEngineCount);
    }

    [Fact]
    public void CrewLoadAlertRequiresActualCrewWhileAccelerationRemainsVisible()
    {
        var (universe, body, vessel, tank) = CreateVehicle();
        tank.Definition.DiameterM = 9.0;
        vessel.Velocity = body.Velocity + new Vector3d(0, 0, 1000);
        var presenter = new FlightHudPresenter();
        FlightHudSnapshot snapshot = null!;
        for (int i = 0; i < 30; i++) snapshot = presenter.Capture(universe, vessel, "BOOSTBACK", FlightHudViewMode.Exterior);
        Assert.True(snapshot.ProperAccelerationG > 6);
        Assert.DoesNotContain(snapshot.Alerts, a => a.Code == "LOAD-G");
        vessel.Crew.Add(new CrewMember { FirstName = "Test", LastName = "Pilot" });
        snapshot = presenter.Capture(universe, vessel, "BOOSTBACK", FlightHudViewMode.Exterior);
        Assert.Contains(snapshot.Alerts, a => a.Code == "LOAD-G" && a.Severity == FlightAlertSeverity.Critical);
    }

    private static (Universe universe, CelestialBody body, Vessel vessel, Part tank)
        CreateVehicle()
    {
        var body = CelestialBody.LoadFromJson(
            Path.Combine(FindRepoRoot().FullName, "data", "bodies", "earth.json"));
        var tank = new Part(new PartDefinition
        {
            Id = "hud-test-tank",
            CategoryStr = "fuel_tank",
            MassDry = 1_000.0,
            FuelCapacityLF = 100.0,
            FuelCapacityOx = 100.0,
        });
        var vessel = new Vessel("hud-test")
        {
            Name = "HUD Test Vehicle",
            ReferenceBodyId = body.Id,
            Position = body.GetPositionAlongDirection(Vector3d.Right, 100.0),
            Velocity = body.Velocity,
        };
        vessel.Parts.SetRoot(tank);

        var universe = new Universe { ActiveVessel = vessel };
        universe.AddBody(body);
        universe.AddVessel(vessel);
        return (universe, body, vessel, tank);
    }

    private static DirectoryInfo FindRepoRoot()
    {
        var directory = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (directory != null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "ExosphereSimulation.sln")))
                return directory;
            directory = directory.Parent;
        }

        throw new InvalidOperationException("Could not locate repository root.");
    }
}
