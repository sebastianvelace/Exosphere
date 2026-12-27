namespace Exosphere.Game;

using Godot;
using Exosphere.Simulation.Visual;

// Paint, lettering and flags of the historical launchers (metres, part frame).
public partial class VesselRenderer
{
    // Capital height over em size of the engine's default font.
    private const float CapHeightEm = 0.714f;

    private static readonly Color MarkingRed = new(0.58f, 0.09f, 0.06f);

    private static StandardMaterial3D FlagRed => HPaint("flag_red", new Color(0.60f, 0.08f, 0.09f), 0.5f);
    private static StandardMaterial3D FlagWhite => HPaint("flag_white", new Color(0.90f, 0.90f, 0.88f), 0.5f);
    private static StandardMaterial3D FlagBlue => HPaint("flag_blue", new Color(0.06f, 0.09f, 0.24f), 0.5f);

    private static float MeshAngle(double azimuthDeg) => (float)SaturnVExterior.MeshAngleRad(azimuthDeg);

    /// <summary>Frustum shell with dark sectors on a light skin, sharing one edge at every boundary.</summary>
    private static void HPaintedShell(HistMeshKit kit, float bottomRadius, float yBottom,
        float topRadius, float yTop, Material light, Material dark, IReadOnlyList<PaintSector> sectors)
    {
        if (yTop - yBottom < 0.001f) return;
        var profile = Prof(bottomRadius, yBottom, topRadius, yTop);
        void Arc(Material material, double startDeg, double endDeg) =>
            kit[material].Lathe(profile, Mathf.Max(2, Mathf.CeilToInt((endDeg - startDeg) / 3.75)),
                MeshAngle(endDeg), MeshAngle(startDeg));
        for (int k = 0; k < sectors.Count; k++)
        {
            double next = sectors[(k + 1) % sectors.Count].StartDeg + (k + 1 == sectors.Count ? 360.0 : 0.0);
            Arc(dark, sectors[k].StartDeg, sectors[k].EndDeg);
            Arc(light, sectors[k].EndDeg, next);
        }
    }

    /// <summary>Upright letters stacked down the hull, <paramref name="yTopM"/> at the first capital's top.</summary>
    private static void AddStackedMarking(Node3D root, string text, float theta, float radiusM,
        float yTopM, float letterHeightM, float pitchM, float wordGapM, Color color)
    {
        float y = yTopM - letterHeightM * 0.5f;
        foreach (char letter in text)
        {
            if (letter != ' ') AddLetter(root, letter, theta, radiusM, y, letterHeightM, color);
            y -= letter == ' ' ? wordGapM : pitchM;
        }
    }

    /// <summary>Upright word wrapped round the hull, centred on <paramref name="theta"/>.</summary>
    private static void AddWrappedMarking(Node3D root, string text, float theta, float radiusM,
        float yM, float letterHeightM, float pitchM, Color color)
    {
        for (int i = 0; i < text.Length; i++)
            AddLetter(root, text[i], theta - (i - (text.Length - 1) * 0.5f) * pitchM / radiusM, radiusM, yM,
                letterHeightM, color);
    }

    private static void AddLetter(Node3D root, char letter, float theta, float radiusM, float yM,
        float heightM, Color color)
    {
        const int fontSize = 96;
        Vector3 normal = Radial(theta);
        root.AddChild(new Label3D
        {
            Name = $"Letter_{letter}",
            Text = letter.ToString(),
            FontSize = fontSize,
            PixelSize = heightM / CapHeightEm / MetresPerUnit / fontSize,
            Modulate = color,
            OutlineModulate = color,
            OutlineSize = 5,
            DoubleSided = false,
            Shaded = true,
            Position = (normal * (radiusM + 0.02f) + Vector3.Up * yM) / MetresPerUnit,
            Basis = new Basis(Vector3.Up.Cross(normal), Vector3.Up, normal),
        });
    }

    /// <summary>United States flag wrapped on the hull: thirteen stripes and the canton, without stars.</summary>
    private static void HFlag(HistMeshKit kit, float radius, float yTop, float height,
        double centreDeg, double widthDeg)
    {
        void Patch(Material material, float proud, double startDeg, double endDeg, float bottom, float top) =>
            kit[material].Lathe(Prof(radius + proud, bottom, radius + proud, top), 8,
                MeshAngle(endDeg), MeshAngle(startDeg));
        double left = centreDeg - widthDeg * 0.5, right = centreDeg + widthDeg * 0.5;
        float stripe = height / 13f;
        for (int k = 0; k < 13; k++)
            Patch(k % 2 == 0 ? FlagRed : FlagWhite, 0.012f, left, right, yTop - (k + 1) * stripe, yTop - k * stripe);
        Patch(FlagBlue, 0.024f, left, left + widthDeg * 0.4, yTop - 7f * stripe, yTop);
    }
}
