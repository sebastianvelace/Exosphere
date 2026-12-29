namespace ExosphereSimulation.Tests;

using Exosphere.Simulation;
using Exosphere.Simulation.Construction;
using Exosphere.Simulation.Flight;
using Exosphere.Simulation.Math;
using Xunit;

/// <summary>Columbia and Eagle as they left the S-IVB: fully loaded, nose to nose, engine against the motion.</summary>
internal static class Apollo11Stack
{
    public static (Vessel Csm, Vessel Lm) AddTo(Universe universe, CelestialBody reference, Vector3d position,
        Vector3d velocity, bool dock = true)
    {
        string data = SaturnVAscentFlight.DataDirectory();
        var catalog = PartCatalog.LoadFromDirectory(Path.Combine(data, "parts"));
        var csm = VehicleVariantDefinition.LoadFromJson(Path.Combine(data, "vehicles",
            "apollo11_saturn5_as506_1969.json")).Build(catalog).ToVessel("Columbia", "csm107");
        var les = csm.Parts.Parts.Single(p => p.Definition.HasVehicleRole("launch_escape_system"));
        Assert.NotNull(csm.DeployPayload(les.InstanceId, "LES"));
        for (int stage = 0; stage < 3; stage++) Assert.NotNull(csm.Stage());
        var lm = VehicleVariantDefinition.LoadFromJson(Path.Combine(data, "vehicles",
            "apollo11_lm5_eagle_1969.json")).Build(catalog).ToVessel("Eagle", Apollo11FlightProfile.EagleVesselId);
        csm.Position = lm.Position = position;
        csm.Velocity = lm.Velocity = velocity;
        csm.Orientation = Quaterniond.FromTo(Vector3d.Up, -(velocity - reference.Velocity).Normalized);
        lm.Orientation = csm.Orientation * Quaterniond.FromAxisAngle(Vector3d.Right, System.Math.PI);
        csm.ReferenceBodyId = lm.ReferenceBodyId = reference.Id;
        universe.AddVessel(csm);
        universe.AddVessel(lm);
        universe.SetActiveVessel(csm.Id);
        var csmPort = csm.Parts.Parts.Single(p => p.Definition.IsDockingPort);
        var lmPort = lm.Parts.Parts.Single(p => p.Definition.IsDockingPort);
        Assert.True(Universe.TryGetDockingFrame(csm, csmPort, out var probe, out _, out _));
        Assert.True(Universe.TryGetDockingFrame(lm, lmPort, out var drogue, out _, out _));
        lm.Position += probe - drogue;
        if (!dock) return (csm, lm);
        var docking = universe.TryDock(csm.Id, csmPort.InstanceId, lm.Id, lmPort.InstanceId,
            Apollo11FlightProfile.DockingConnectionId);
        Assert.True(docking.Succeeded, $"Fixture docking failed: {docking.Failure}");
        return (csm, lm);
    }
}
