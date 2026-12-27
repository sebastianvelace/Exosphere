using Exosphere.Simulation.Data;
using Exosphere.Simulation.Visual;

namespace Exosphere.Simulation.Tests;

/// <summary>The drawn flight effects hold exactly the numbers their records vouch for.</summary>
public class FlightEffectsProvenanceTests
{
    public static TheoryData<string, string, double> CodeConstants() => new()
    {
        { "capsule-shock-layer", "standOffPerDiameter", CapsuleShock.StandOffPerDiameter },
        { "surface-dust", "onsetHeightM", SurfaceDust.OnsetHeightM },
        { "surface-dust", "referenceThrustN", SurfaceDust.ReferenceThrustN },
        { "surface-dust", "sheetAngleDeg", SurfaceDust.SheetAngleDeg },
        { "surface-dust", "grainSpeedMps", SurfaceDust.GrainSpeedMps },
    };

    [Theory]
    [MemberData(nameof(CodeConstants))]
    public void CodeConstantMatchesItsProvenanceRecord(string dataId, string field, double codeValue)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !Directory.Exists(Path.Combine(root.FullName, "data", "provenance"))) root = root.Parent;
        var record = DataProvenanceRegistry.LoadFromDirectory(Path.Combine(root!.FullName, "data", "provenance"))
            .Require(dataId, field);
        Assert.Equal(codeValue, record.Value);
    }
}
