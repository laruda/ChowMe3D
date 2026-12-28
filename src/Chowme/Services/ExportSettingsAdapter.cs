using Chowme.Core;

namespace Chowme.Services;

/// <summary>Maps engine export options to and from the saved application settings.</summary>
public static class ExportSettingsAdapter
{
    public static ExportOptions Read(AppSettings settings)
    {
        var values = new ExportOptionValues
        {
            Profile = settings.ExportProfile,
            Axis = settings.ExportAxis,
            Forward = settings.ExportForward,
            Scale = settings.ExportScale,
            Naming = settings.ExportNaming,
            StripBonePrefixes = settings.ExportStripBonePrefixes,
            PruneWeights = settings.ExportPruneWeights,
            ExportTextures = settings.ExportTextures,
            TexturePack = settings.ExportTexturePack,
            FlipNormalGreen = settings.ExportFlipNormalGreen,
            Lods = settings.ExportLods,
            Colliders = settings.ExportColliders,
            SeparateRootMotion = settings.ExportSeparateRootMotion,
            RealTangents = settings.ExportRealTangents,
            UnityEventsScript = settings.ExportUnityEventsScript
        };
        return values.ToOptions();
    }

    public static void Write(AppSettings settings, string profile, ExportOptions options)
    {
        var values = ExportOptionValues.FromOptions(options, profile);
        settings.ExportProfile = values.Profile;
        settings.ExportAxis = values.Axis;
        settings.ExportForward = values.Forward;
        settings.ExportScale = values.Scale;
        settings.ExportNaming = values.Naming;
        settings.ExportStripBonePrefixes = values.StripBonePrefixes;
        settings.ExportPruneWeights = values.PruneWeights;
        settings.ExportTextures = values.ExportTextures;
        settings.ExportTexturePack = values.TexturePack;
        settings.ExportFlipNormalGreen = values.FlipNormalGreen;
        settings.ExportLods = values.Lods;
        settings.ExportColliders = values.Colliders;
        settings.ExportSeparateRootMotion = values.SeparateRootMotion;
        settings.ExportRealTangents = values.RealTangents;
        settings.ExportUnityEventsScript = values.UnityEventsScript;
    }
}
