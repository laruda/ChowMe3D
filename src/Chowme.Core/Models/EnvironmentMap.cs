using System.Numerics;

namespace Chowme.Core;

/// <summary>
/// Decoded high dynamic range environment image (equirectangular). Values are linear RGBA floats;
/// row 0 is the top of the image (+Y direction in the background shader).
/// </summary>
public sealed class EnvironmentMap
{
    public string FilePath { get; set; } = "";
    public string FileName { get; set; } = "";
    public string FormatName { get; set; } = "";
    public int Width { get; set; }
    public int Height { get; set; }
    public float[] Rgba { get; set; } = Array.Empty<float>();

    /// <summary>Average linear color of the upper and lower halves, used to tint ambient lighting.</summary>
    public Vector3 AverageSky { get; set; }
    public Vector3 AverageGround { get; set; }
}
