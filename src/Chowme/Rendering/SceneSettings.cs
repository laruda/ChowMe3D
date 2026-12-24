using System.Numerics;
using Chowme.Core;

namespace Chowme.Rendering;

/// <summary>Mutable lighting/environment state shared by the UI and the renderer.</summary>
public sealed class SceneSettings
{
    // Key (main) light
    public float KeyIntensity { get; set; } = 3.1f;
    public float KeyAzimuthDeg { get; set; } = -36f;
    public float KeyElevationDeg { get; set; } = 42f;
    public Vector3 KeyColor { get; set; } = new(1.00f, 0.93f, 0.82f);

    // Fill and rim lights
    public float FillIntensity { get; set; } = 0.55f;
    public Vector3 FillColor { get; set; } = new(0.50f, 0.64f, 1.00f);
    public float RimIntensity { get; set; } = 1.05f;
    public Vector3 RimColor { get; set; } = new(1.00f, 0.52f, 0.30f);

    // Environment
    public float AmbientIntensity { get; set; } = 0.85f;
    public float EnvironmentIntensity { get; set; } = 0.90f;
    public float Exposure { get; set; } = 1.05f;
    public Vector3 AmbientSky { get; set; } = new(0.34f, 0.42f, 0.68f);
    public Vector3 AmbientGround { get; set; } = new(0.11f, 0.095f, 0.105f);
    public Vector3 BackgroundTop { get; set; } = new(0.105f, 0.135f, 0.215f);
    public Vector3 BackgroundBottom { get; set; } = new(0.022f, 0.030f, 0.058f);

    public string PresetId { get; set; } = "studio";
    public string EnginePreset { get; set; } = "none";

    // HDR environment and tone mapping
    public EnvironmentMap? Environment { get; set; }
    public float EnvironmentRotationDeg { get; set; }
    public string Tonemap { get; set; } = "aces"; // "aces", "reinhard", "neutral", "agx"
    public float Contrast { get; set; } = 1.0f;
    public float Saturation { get; set; } = 1.0f;

    // Shading: "pbr", "toon" or "anime" (toon shading with outlines)
    public string Shading { get; set; } = "pbr";

    // Shader tweaks (Toon / Anime shading and Anime outlines)
    public float ToonCutoff { get; set; }            // light cutoff shift (-0.5 .. 0.5)
    public float ToonSoftness { get; set; } = 0.5f;  // edge softness (0 hard, 1 soft)
    public float ToonShadow { get; set; } = 1.0f;    // shadow brightness multiplier
    public float ToonRim { get; set; } = 0.2f;       // rim light multiplier
    public float OutlineWidth { get; set; } = 0.08f; // outline width (0 hides outlines)
    public Vector3 OutlineColor { get; set; } = new(0.025f, 0.025f, 0.035f);
    public float ToonHighlight { get; set; } = 0f;   // anime highlight band multiplier
    public Vector3 ToonShadeColor { get; set; } = new(0.52f, 0.56f, 0.70f); // toon/anime shade tint
    public Vector3 ToonRimColor { get; set; } = new(1.00f, 0.96f, 0.90f); // stylized rim light color
    public float ToonRimPower { get; set; } = 4.0f;          // rim fresnel falloff
    public float ToonRimLightingMix { get; set; } = 1.0f;    // 0 rim everywhere, 1 rim only in lit areas
    public Vector3 ToonHighlightColor { get; set; } = new(1.00f, 0.98f, 0.92f); // anime specular band color
    public float ToonHighlightSize { get; set; } = 0.5f;     // anime specular band size (0 small .. 1 wide)
    public float ToonHighlightSharpness { get; set; } = 48f; // anime specular exponent
    public float ToonLightMix { get; set; } = 1.0f;          // how much the key light color tints lit areas
    public float EmissiveBoost { get; set; } = 1.0f;         // emissive multiplier for stylized shading

    // PBR shader tweaks
    public float ShadowStrength { get; set; } = 0.86f; // cast shadow strength (0..1)
    public float NormalStrength { get; set; } = 1.0f;  // normal map strength multiplier
    public float SpecularScale { get; set; } = 1.0f;   // PBR specular multiplier

    // Post-processing
    public float BloomIntensity { get; set; }
    public float BloomThreshold { get; set; } = 0.75f;
    public float Vignette { get; set; }
    public float ChromaticAberration { get; set; }
    public float Grain { get; set; }
    public float Sharpen { get; set; }

    public void ResetShaderTweaks()
    {
        ToonCutoff = 0f;
        ToonSoftness = 0.5f;
        ToonShadow = 1.0f;
        ToonRim = 0.2f;
        OutlineWidth = 0.08f;
        OutlineColor = new Vector3(0.025f, 0.025f, 0.035f);
        ToonHighlight = 0f;
        ToonShadeColor = new Vector3(0.52f, 0.56f, 0.70f);
        ToonRimColor = new Vector3(1.00f, 0.96f, 0.90f);
        ToonRimPower = 4.0f;
        ToonRimLightingMix = 1.0f;
        ToonHighlightColor = new Vector3(1.00f, 0.98f, 0.92f);
        ToonHighlightSize = 0.5f;
        ToonHighlightSharpness = 48f;
        ToonLightMix = 1.0f;
        EmissiveBoost = 1.0f;
        ShadowStrength = 0.86f;
        NormalStrength = 1.0f;
        SpecularScale = 1.0f;
    }

    /// <summary>Restores only the three lights (studio defaults). Environment, grading and background stay intact.</summary>
    public void ResetLights()
    {
        PresetId = "studio";
        EnginePreset = "none";
        KeyColor = new Vector3(1.00f, 0.93f, 0.82f);
        KeyIntensity = 3.1f;
        KeyAzimuthDeg = -36f;
        KeyElevationDeg = 42f;
        FillColor = new Vector3(0.50f, 0.64f, 1.00f);
        FillIntensity = 0.55f;
        RimColor = new Vector3(1.00f, 0.52f, 0.30f);
        RimIntensity = 1.05f;
    }

    /// <summary>Restores only the environment section: ambient, background and HDR environment. Grading lives in post-processing.</summary>
    public void ResetEnvironment()
    {
        Environment = null;
        EnvironmentIntensity = 0.90f;
        EnvironmentRotationDeg = 0f;
        AmbientIntensity = 0.85f;
        AmbientSky = new Vector3(0.34f, 0.42f, 0.68f);
        AmbientGround = new Vector3(0.11f, 0.095f, 0.105f);
        BackgroundTop = new Vector3(0.105f, 0.135f, 0.215f);
        BackgroundBottom = new Vector3(0.022f, 0.030f, 0.058f);
    }

    public void ResetPostProcessing()
    {
        Tonemap = "aces";
        Exposure = 1.05f;
        Contrast = 1.0f;
        Saturation = 1.0f;
        BloomIntensity = 0f;
        BloomThreshold = 0.75f;
        Vignette = 0f;
        ChromaticAberration = 0f;
        Grain = 0f;
        Sharpen = 0f;
    }

    // Measurement ruler style
    public Vector3 RulerColor { get; set; } = new(1.0f, 1.0f, 1.0f);
    public string RulerStyle { get; set; } = "ticks"; // "ticks", "line", "dashed"

    public int TonemapMode => Tonemap switch { "reinhard" => 1, "neutral" => 2, "agx" => 3, _ => 0 };
    public int ShadingMode => Shading switch { "toon" => 1, "anime" => 2, _ => 0 };
    public float EnvironmentRotationRad => EnvironmentRotationDeg * MathF.PI / 180f;

    // View helpers
    public bool ShowGrid { get; set; } = true;
    public bool Wireframe { get; set; }
    /// <summary>Wireframe line colour (white by default).</summary>
    public Vector3 WireColor { get; set; } = Vector3.One;
    /// <summary>Wireframe line opacity (0..1, 0.9 by default).</summary>
    public float WireOpacity { get; set; } = 0.9f;
    /// <summary>Face Orientation overlay: front faces blue, back faces red (Blender style).</summary>
    public bool FaceOrientation { get; set; }
    /// <summary>Forces double-sided rendering for every material when true (default).</summary>
    public bool DoubleSided { get; set; } = true;
    /// <summary>Maximum animation update rate in frames per second.</summary>
    public int AnimationFpsCap { get; set; } = 60;
    public bool Shadows { get; set; } = true;
    public bool InvertCamera { get; set; } = false;
    public bool ShowViewGizmo { get; set; } = true;
    public bool ShowRuler { get; set; } = true;

    public void ApplyPreset(string id)
    {
        PresetId = id;
        EnginePreset = "none";
        Tonemap = "aces";
        Contrast = 1.0f;
        Saturation = 1.0f;
        switch (id)
        {
            case "sunset":
                KeyColor = new Vector3(1.00f, 0.63f, 0.36f);
                KeyIntensity = 3.3f;
                KeyAzimuthDeg = -52f;
                KeyElevationDeg = 24f;
                FillColor = new Vector3(0.48f, 0.45f, 1.00f);
                FillIntensity = 0.55f;
                RimColor = new Vector3(1.00f, 0.36f, 0.30f);
                RimIntensity = 1.15f;
                AmbientSky = new Vector3(0.56f, 0.34f, 0.38f);
                AmbientGround = new Vector3(0.16f, 0.085f, 0.12f);
                BackgroundTop = new Vector3(0.24f, 0.105f, 0.15f);
                BackgroundBottom = new Vector3(0.055f, 0.032f, 0.085f);
                AmbientIntensity = 0.85f;
                EnvironmentIntensity = 0.85f;
                Exposure = 1.08f;
                break;
            case "ocean":
                KeyColor = new Vector3(0.82f, 0.96f, 1.00f);
                KeyIntensity = 2.9f;
                KeyAzimuthDeg = 32f;
                KeyElevationDeg = 48f;
                FillColor = new Vector3(0.25f, 0.85f, 0.80f);
                FillIntensity = 0.65f;
                RimColor = new Vector3(0.45f, 0.62f, 1.00f);
                RimIntensity = 1.2f;
                AmbientSky = new Vector3(0.22f, 0.46f, 0.58f);
                AmbientGround = new Vector3(0.055f, 0.115f, 0.145f);
                BackgroundTop = new Vector3(0.055f, 0.17f, 0.225f);
                BackgroundBottom = new Vector3(0.012f, 0.036f, 0.060f);
                AmbientIntensity = 0.95f;
                EnvironmentIntensity = 1.0f;
                Exposure = 1.05f;
                break;
            case "night":
                KeyColor = new Vector3(0.66f, 0.78f, 1.00f);
                KeyIntensity = 2.8f;
                KeyAzimuthDeg = -58f;
                KeyElevationDeg = 52f;
                FillColor = new Vector3(0.40f, 0.30f, 0.95f);
                FillIntensity = 0.6f;
                RimColor = new Vector3(0.25f, 0.95f, 0.82f);
                RimIntensity = 1.35f;
                AmbientSky = new Vector3(0.17f, 0.23f, 0.46f);
                AmbientGround = new Vector3(0.045f, 0.045f, 0.09f);
                BackgroundTop = new Vector3(0.055f, 0.07f, 0.155f);
                BackgroundBottom = new Vector3(0.010f, 0.013f, 0.032f);
                AmbientIntensity = 0.85f;
                EnvironmentIntensity = 0.9f;
                Exposure = 1.12f;
                break;
            default:
                PresetId = "studio";
                KeyColor = new Vector3(1.00f, 0.93f, 0.82f);
                KeyIntensity = 3.1f;
                KeyAzimuthDeg = -36f;
                KeyElevationDeg = 42f;
                FillColor = new Vector3(0.50f, 0.64f, 1.00f);
                FillIntensity = 0.55f;
                RimColor = new Vector3(1.00f, 0.52f, 0.30f);
                RimIntensity = 1.05f;
                AmbientSky = new Vector3(0.34f, 0.42f, 0.68f);
                AmbientGround = new Vector3(0.11f, 0.095f, 0.105f);
                BackgroundTop = new Vector3(0.105f, 0.135f, 0.215f);
                BackgroundBottom = new Vector3(0.022f, 0.030f, 0.058f);
                AmbientIntensity = 0.85f;
                EnvironmentIntensity = 0.90f;
                Exposure = 1.05f;
                break;
        }
    }

    /// <summary>Applies an engine look preset (Unity, Unreal or Godot): lights, exposure, tone mapping and grading.</summary>
    public void ApplyEnginePreset(string id)
    {
        switch (id)
        {
            case "unity":
                PresetId = "unity";
                EnginePreset = "unity";
                Tonemap = "aces";
                Exposure = 1.00f;
                Contrast = 1.00f;
                Saturation = 1.00f;
                KeyColor = new Vector3(1.00f, 0.96f, 0.90f);
                KeyIntensity = 3.0f;
                KeyAzimuthDeg = -35f;
                KeyElevationDeg = 42f;
                FillColor = new Vector3(0.55f, 0.67f, 1.00f);
                FillIntensity = 0.55f;
                RimColor = new Vector3(1.00f, 0.78f, 0.55f);
                RimIntensity = 1.0f;
                AmbientSky = new Vector3(0.36f, 0.43f, 0.66f);
                AmbientGround = new Vector3(0.12f, 0.10f, 0.11f);
                BackgroundTop = new Vector3(0.115f, 0.14f, 0.22f);
                BackgroundBottom = new Vector3(0.025f, 0.032f, 0.06f);
                AmbientIntensity = 0.85f;
                EnvironmentIntensity = 0.90f;
                break;
            case "unreal":
                PresetId = "unreal";
                EnginePreset = "unreal";
                Tonemap = "aces";
                Exposure = 1.15f;
                Contrast = 1.06f;
                Saturation = 0.96f;
                KeyColor = new Vector3(1.00f, 0.94f, 0.84f);
                KeyIntensity = 3.4f;
                KeyAzimuthDeg = -42f;
                KeyElevationDeg = 38f;
                FillColor = new Vector3(0.45f, 0.60f, 1.00f);
                FillIntensity = 0.50f;
                RimColor = new Vector3(1.00f, 0.50f, 0.28f);
                RimIntensity = 1.30f;
                AmbientSky = new Vector3(0.30f, 0.38f, 0.62f);
                AmbientGround = new Vector3(0.095f, 0.085f, 0.10f);
                BackgroundTop = new Vector3(0.09f, 0.11f, 0.185f);
                BackgroundBottom = new Vector3(0.018f, 0.024f, 0.045f);
                AmbientIntensity = 0.80f;
                EnvironmentIntensity = 0.95f;
                break;
            case "godot":
                PresetId = "godot";
                EnginePreset = "godot";
                Tonemap = "reinhard";
                Exposure = 1.00f;
                Contrast = 0.97f;
                Saturation = 1.06f;
                KeyColor = new Vector3(0.96f, 0.97f, 1.00f);
                KeyIntensity = 3.0f;
                KeyAzimuthDeg = -30f;
                KeyElevationDeg = 45f;
                FillColor = new Vector3(0.48f, 0.78f, 0.92f);
                FillIntensity = 0.60f;
                RimColor = new Vector3(0.62f, 0.52f, 1.00f);
                RimIntensity = 1.10f;
                AmbientSky = new Vector3(0.30f, 0.44f, 0.62f);
                AmbientGround = new Vector3(0.10f, 0.105f, 0.12f);
                BackgroundTop = new Vector3(0.10f, 0.15f, 0.24f);
                BackgroundBottom = new Vector3(0.03f, 0.045f, 0.075f);
                AmbientIntensity = 0.90f;
                EnvironmentIntensity = 0.90f;
                break;
            default:
                EnginePreset = "none";
                break;
        }
    }

    public void ResetColorsOnly()
    {
        string keepPreset = PresetId;
        ApplyPreset(keepPreset);
    }
}
