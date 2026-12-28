namespace Chowme.Core;

/// <summary>String codes for export option enums used by settings and UI controls.</summary>
public static class ExportOptionCodec
{
    public const string TextureModeNone = "none";
    public const string TextureModePng = "png";
    public const string TextureModeOrm = "orm";
    public const string TextureModeMetallic = "metallic";

    public static string AxisCode(ExportAxis axis) => axis == ExportAxis.ZUp ? "zup" : "yup";
    public static ExportAxis ParseAxis(string? code) => code == "zup" ? ExportAxis.ZUp : ExportAxis.YUp;

    public static string ForwardCode(ExportForward forward) => forward switch
    {
        ExportForward.PosZ => "posz",
        ExportForward.PosX => "posx",
        _ => "negz"
    };

    public static ExportForward ParseForward(string? code) => code switch
    {
        "posz" => ExportForward.PosZ,
        "posx" => ExportForward.PosX,
        _ => ExportForward.NegZ
    };

    public static string NamingCode(ExportNaming naming) => naming == ExportNaming.Unity ? "unity" : "default";
    public static ExportNaming ParseNaming(string? code) => code == "unity" ? ExportNaming.Unity : ExportNaming.Default;

    public static string TexturePackCode(TexturePackMode pack) => pack switch
    {
        TexturePackMode.Orm => "orm",
        TexturePackMode.MetallicSmoothness => "metallic",
        _ => "none"
    };

    public static TexturePackMode ParseTexturePack(string? code) => code switch
    {
        "orm" => TexturePackMode.Orm,
        "metallic" => TexturePackMode.MetallicSmoothness,
        _ => TexturePackMode.None
    };

    /// <summary>
    /// Combined texture choice: none, png, orm or metallic. A packed mode always writes the PNG textures too.
    /// </summary>
    public static string TextureModeCode(ExportOptions options)
    {
        if (options.TexturePack == TexturePackMode.Orm) return TextureModeOrm;
        if (options.TexturePack == TexturePackMode.MetallicSmoothness) return TextureModeMetallic;
        return options.ExportTextures ? TextureModePng : TextureModeNone;
    }

    public static void ApplyTextureMode(ExportOptions options, string? mode)
    {
        options.ExportTextures = mode == TextureModePng;
        options.TexturePack = mode == TextureModePng || mode == TextureModeNone ? TexturePackMode.None : ParseTexturePack(mode);
    }
}

/// <summary>String form of ExportOptions, matching the fields saved in settings.json.</summary>
public sealed class ExportOptionValues
{
    public string Profile { get; set; } = "Default";
    public string Axis { get; set; } = "yup";
    public string Forward { get; set; } = "negz";
    public double Scale { get; set; } = 1.0;
    public string Naming { get; set; } = "default";
    public bool StripBonePrefixes { get; set; }
    public bool PruneWeights { get; set; }
    public bool ExportTextures { get; set; }
    public string TexturePack { get; set; } = "none";
    public bool FlipNormalGreen { get; set; }
    public int Lods { get; set; }
    public bool Colliders { get; set; }
    public bool SeparateRootMotion { get; set; }
    public bool RealTangents { get; set; }
    public bool UnityEventsScript { get; set; }

    public ExportOptions ToOptions()
    {
        var options = new ExportOptions
        {
            Axis = ExportOptionCodec.ParseAxis(Axis),
            Forward = ExportOptionCodec.ParseForward(Forward),
            Scale = (float)Scale,
            Naming = ExportOptionCodec.ParseNaming(Naming),
            StripBonePrefixes = StripBonePrefixes,
            PruneWeights = PruneWeights,
            ExportTextures = ExportTextures,
            TexturePack = ExportOptionCodec.ParseTexturePack(TexturePack),
            FlipNormalGreen = FlipNormalGreen,
            LodLevels = Lods,
            Colliders = Colliders,
            SeparateRootMotion = SeparateRootMotion,
            RealTangents = RealTangents,
            UnityEventsScript = UnityEventsScript
        };
        options.Normalize();
        return options;
    }

    public static ExportOptionValues FromOptions(ExportOptions? options, string? profile = null)
    {
        options ??= new ExportOptions();
        var o = options.Clone();
        o.Normalize();
        return new ExportOptionValues
        {
            Profile = string.IsNullOrWhiteSpace(profile) ? "Default" : profile.Trim(),
            Axis = ExportOptionCodec.AxisCode(o.Axis),
            Forward = ExportOptionCodec.ForwardCode(o.Forward),
            Scale = o.Scale,
            Naming = ExportOptionCodec.NamingCode(o.Naming),
            StripBonePrefixes = o.StripBonePrefixes,
            PruneWeights = o.PruneWeights,
            ExportTextures = o.ExportTextures,
            TexturePack = ExportOptionCodec.TexturePackCode(o.TexturePack),
            FlipNormalGreen = o.FlipNormalGreen,
            Lods = o.LodLevels,
            Colliders = o.Colliders,
            SeparateRootMotion = o.SeparateRootMotion,
            RealTangents = o.RealTangents,
            UnityEventsScript = o.UnityEventsScript
        };
    }
}
