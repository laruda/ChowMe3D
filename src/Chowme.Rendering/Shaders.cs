namespace Chowme.Rendering;

/// <summary>HLSL shader sources compiled at runtime by Veldrid's Direct3D 11 backend.</summary>
internal static class Shaders
{
    public const string SceneUniformHlsl = """
        cbuffer SceneCB : register(b0)
        {
            row_major float4x4 ViewProj;
            row_major float4x4 LightViewProj;
            float4 CameraPos;
            float4 KeyDirIntensity;
            float4 KeyColor;
            float4 FillDirIntensity;
            float4 FillColor;
            float4 RimDirIntensity;
            float4 RimColor;
            float4 AmbientSky;
            float4 AmbientGround;
            float4 BackgroundTop;
            float4 BackgroundBottom;
            float4 ShadowParams;
            float4 Adjustments;       // x exposure, y tonemap mode (0 ACES, 1 Reinhard, 2 Neutral), z contrast, w saturation
            float4 CameraRight;       // xyz camera right, w tan(half fov horizontal)
            float4 CameraUp;          // xyz camera up, w tan(half fov vertical)
            float4 CameraForward;     // xyz camera forward
            float4 EnvironmentParams; // x has environment, y rotation radians, z intensity, w background visibility (0..1)
            float4 ShadingParams;     // x shading mode, y outline scale, z environment max mip level
            float4 PostParams;        // x bloom intensity, y bloom threshold, z vignette, w chromatic aberration
            float4 PostParams2;       // x grain, y sharpen, z 1/width, w 1/height
            float4 WireColor;         // rgb wireframe color
            float4 BackgroundImageParams; // x has custom background image, y image aspect, z view aspect, w unused
            float4 OnionParams;      // x silhouette-only ghosts
        };
        """;

    // ------------------------------------------------------------------ PBR

    // Shared by every PBR/Toon/Anime variant. The compile script emits this block as
    // pbr_common.hlsl and each variant includes it with a compile-time CHOWME_* define,
    // so the common code lives in one place and dead branches never reach SPIR-V.
    public const string MaterialCommonHlsl = """

        cbuffer MaterialCB : register(b1)
        {
            float4 BaseColorFactor;
            float4 EmissiveFactorCutoff;
            float4 Params;      // x metallic, y roughness, z normalScale, w occlusionStrength
            float4 Flags;       // hasBase, hasNormal, hasMetalRough, hasOcclusion
            float4 Flags2;      // hasEmissive, doubleSided, alphaMask, unlit
            float4 ToonColorParams; // rgb shadeColor, w shadingShift
            float4 ToonParams;      // x shadingToony, y rimFresnelPower, z rimLift, w rimLightingMix
            float4 ToonRimColor;    // rgb rimColor, w isToon
            float4 ShadingOverride; // x shading mode override (0 PBR, 1 Toon, 2 Anime), y 1 when active
            float4 MapParams;       // x AO scale, y metallic scale, z roughness scale, w custom map flags (1 AO, 2 metallic, 4 roughness, 8 base color, 16 normal)
            float4 MapParams2;      // x base color scale, y normal scale, z normal Y sign (+1 OpenGL, -1 DirectX)
            float4 BaseColorTint;   // rgb custom base color tint
            // Effective shader values resolved on the CPU from the global settings or the
            // object override. There is one copy: no parallel Obj* fields in SceneCB.
            float4 EffTweaks1;      // x toon cutoff, y softness, z shadow, w rim
            float4 EffTweaks2;      // x anime highlight, y rim power, z rim lighting mix, w light color mix
            float4 EffTweaks3;      // x outline width, y emissive boost, z shadow strength, w normal strength
            float4 EffTweaks4;      // x specular scale, y highlight size, z highlight sharpness
            float4 MatRimColor;     // rgb stylized rim color
            float4 MatShadeColor;   // rgb shade tint
            float4 MatHighlightColor; // rgb anime highlight color
            float4 MatOutlineColor; // rgb outline color
            float4 MapParams3;      // x matCap scale
            float4 MatAnimeToggles;
            float4 MatAnimeToggles2;
            float4 MatAnimeToggles3;
            float4 MatAnimeParams1;
            float4 MatAnimeParams2;
            float4 MatAnimeParams3;
            float4 MatAnimeParams4;
            float4 MatAnimeParams5;
            float4 MatAnimeParams6;
            float4 MatAnimeParams7;
            float4 MatAnimeParams8;
            float4 MatAnimeParams9;
            float4 MatAnimeParams10;
            float4 MatAnimeParams11;
            float4 MatAnimeParams12;
            float4 MatAnimeShadowEdgeColor;
            float4 MatAnimeSecondShadeColor;
            float4 MatAnimeSoftGradientColor;
            float4 MatAnimeHairColor;
            float4 MatAnimeEmissiveColor;
            float4 MatAnimeMatCapColor;
            float4 MatAnimePatternColor;
            float4 MatAnimeIndicatorColor;
            float4 MatAnimeUpgradeColor;
            float4 MatPbrParams;    // x parallax enabled, y parallax depth, z min layers, w max layers
        };

        Texture2D BaseColorTex : register(t0);
        Texture2D NormalTex : register(t1);
        Texture2D MetalRoughTex : register(t2);
        Texture2D OcclusionTex : register(t3);
        Texture2D EmissiveTex : register(t4);
        Texture2D ShadowMap : register(t5);
        Texture2D EnvTex : register(t6);
        Texture2D MatCapTex : register(t7);
        Texture2D FaceTex : register(t8);
        Texture2D PatternTex : register(t10);
        Texture2D HeightTex : register(t11);
        SamplerState MatSampler : register(s0);
        SamplerState ShadowSampler : register(s1);
        SamplerState EnvSampler : register(s2);

        // Effective values are already resolved by the CPU into MaterialCB.
        float EffShadowStrength() { return EffTweaks3.z; }
        float EffNormalStrength() { return EffTweaks3.w; }
        float EffSpecularScale() { return EffTweaks4.x; }
        float EffToonCutoff() { return EffTweaks1.x; }
        float EffToonSoftness() { return EffTweaks1.y; }
        float EffToonShadow() { return EffTweaks1.z; }
        float EffToonRim() { return EffTweaks1.w; }
        float EffToonHighlight() { return EffTweaks2.x; }
        float EffToonRimPower() { return EffTweaks2.y; }
        float EffToonRimMix() { return EffTweaks2.z; }
        float EffToonLightMix() { return EffTweaks2.w; }
        float EffEmissiveBoost() { return EffTweaks3.y; }
        float EffToonHighlightSize() { return EffTweaks4.y; }
        float EffToonHighlightSharp() { return EffTweaks4.z; }
        float3 EffRimColor() { return MatRimColor.rgb; }
        float3 EffShadeColor() { return MatShadeColor.rgb; }
        float3 EffHighlightColor() { return MatHighlightColor.rgb; }
        float4 EffAnimeToggles() { return MatAnimeToggles; }
        float4 EffAnimeToggles2() { return MatAnimeToggles2; }
        float4 EffAnimeToggles3() { return MatAnimeToggles3; }
        float4 EffAnimeParams1() { return MatAnimeParams1; }
        float4 EffAnimeParams2() { return MatAnimeParams2; }
        float4 EffAnimeParams3() { return MatAnimeParams3; }
        float4 EffAnimeParams4() { return MatAnimeParams4; }
        float4 EffAnimeParams5() { return MatAnimeParams5; }
        float4 EffAnimeParams6() { return MatAnimeParams6; }
        float4 EffAnimeParams7() { return MatAnimeParams7; }
        float4 EffAnimeParams8() { return MatAnimeParams8; }
        float4 EffAnimeParams9() { return MatAnimeParams9; }
        float4 EffAnimeParams10() { return MatAnimeParams10; }
        float4 EffAnimeParams11() { return MatAnimeParams11; }
        float4 EffAnimeParams12() { return MatAnimeParams12; }
        float3 EffAnimeShadowEdgeColor() { return MatAnimeShadowEdgeColor.rgb; }
        float3 EffAnimeSecondShadeColor() { return MatAnimeSecondShadeColor.rgb; }
        float3 EffAnimeSoftGradientColor() { return MatAnimeSoftGradientColor.rgb; }
        float3 EffAnimeHairColor() { return MatAnimeHairColor.rgb; }
        float3 EffAnimeEmissiveColor() { return MatAnimeEmissiveColor.rgb; }
        float3 EffAnimeMatCapColor() { return MatAnimeMatCapColor.rgb; }
        float3 EffAnimePatternColor() { return MatAnimePatternColor.rgb; }
        float3 EffAnimeIndicatorColor() { return MatAnimeIndicatorColor.rgb; }
        float3 EffAnimeUpgradeColor() { return MatAnimeUpgradeColor.rgb; }
        float4 EffPbrParams() { return MatPbrParams; }

        struct VSInput
        {
            float3 Pos : POSITION;
            float3 Nrm : NORMAL;
            float2 UV : TEXCOORD0;
            float4 Col : COLOR;
        };

        struct VSOut
        {
            float4 Pos : SV_Position;
            float3 WorldPos : TEXCOORD0;
            float3 Normal : TEXCOORD1;
            float2 UV : TEXCOORD2;
            float4 Color : COLOR0;
            float2 ScreenUV : TEXCOORD3;
        };

        VSOut VSMain(VSInput i)
        {
            VSOut o;
            o.WorldPos = i.Pos;
            o.Pos = mul(float4(i.Pos, 1.0), ViewProj);
            o.Normal = i.Nrm;
            o.UV = i.UV;
            o.Color = i.Col;
            o.ScreenUV = o.Pos.xy * PostParams2.zw;
            return o;
        }

        #define PI 3.14159265359

        // Real sRGB transfer functions (IEC 61966-2-1): the old pow(2.2) approximation lifted blacks and made the image look washed out.
        float3 ToLinear(float3 c)
        {
            c = max(c, 0.0);
            float3 lo = c / 12.92;
            float3 hi = pow((c + 0.055) / 1.055, 2.4);
            return lerp(lo, hi, step(0.04045, c));
        }

        float3 ToSrgb(float3 c)
        {
            c = saturate(c);
            float3 lo = c * 12.92;
            float3 hi = 1.055 * pow(c, 1.0 / 2.4) - 0.055;
            return lerp(lo, hi, step(0.0031308, c));
        }

        // ACES filmic (Stephen Hill RRT + ODT fit), input/output display-referred linear sRGB.
        static const float3x3 c_AcesInputMat = {
            { 0.59719, 0.35458, 0.04823 },
            { 0.07600, 0.90834, 0.01566 },
            { 0.02840, 0.13383, 0.83777 }
        };
        static const float3x3 c_AcesOutputMat = {
            {  1.60475, -0.53108, -0.07367 },
            { -0.10208,  1.10813, -0.00605 },
            { -0.00327, -0.07276,  1.07602 }
        };
        float3 AcesRrtAndOdtFit(float3 color)
        {
            const float3 a = color * (color + 0.0245786) - 0.000090537;
            const float3 b = color * (0.983729 * color + 0.4329510) + 0.238081;
            return a / b;
        }
        float3 ACES(float3 color)
        {
            color = mul(c_AcesInputMat, color);
            color = AcesRrtAndOdtFit(color);
            color = mul(c_AcesOutputMat, color);
            return saturate(color);
        }

        // AgX (Troy Sobotka / iolite reference, NVIDIA RTXGI matrices and 6th-order contrast fit).
        static const float3x3 c_AgxInsetMat = {
            { 0.842479062253094,  0.0784335999999992, 0.0792237451477643 },
            { 0.0423282422610123, 0.878468636469772,  0.0791661274605434 },
            { 0.0423756549057051, 0.0784336,          0.879142973793104  }
        };
        static const float3x3 c_AgxOutsetMat = {
            {  1.19687900512017,   -0.0980208811401368, -0.0990297440797205 },
            { -0.0528968517574562,  1.15190312990417,   -0.0989611768448433 },
            { -0.0529716355144438, -0.0980434501171241,  1.15107367264116   }
        };
        float3 AgxDefaultContrastApprox(float3 x)
        {
            const float3 x2 = x * x;
            const float3 x4 = x2 * x2;
            return 15.5 * x4 * x2 - 40.14 * x4 * x + 31.96 * x4 - 6.868 * x2 * x + 0.4298 * x2 + 0.1191 * x - 0.00232;
        }
        float3 AgX(float3 color)
        {
            const float minEv = -12.47393;
            const float maxEv = 4.026069;
            color = mul(c_AgxInsetMat, color);
            color = clamp(log2(max(color, 1e-10)), minEv, maxEv);
            color = (color - minEv) / (maxEv - minEv);
            color = saturate(AgxDefaultContrastApprox(color));
            color = mul(c_AgxOutsetMat, color);
            // AgX yields a 2.2-encoded result; linearize so the sRGB OETF is applied once at the end.
            return pow(saturate(color), 2.2);
        }

        // Extended Reinhard on luminance (white point 4.0): stable hue and saturation.
        float3 Reinhard(float3 color)
        {
            float luminance = max(dot(color, float3(0.2126, 0.7152, 0.0722)), 0.0);
            float scale = (1.0 + luminance / 16.0) / (1.0 + luminance);
            return color * scale;
        }

        // Khronos PBR Neutral tone mapper: keeps base colours accurate while rolling off highlights.
        float3 NeutralTonemap(float3 color)
        {
            const float startCompression = 0.8 - 0.04;
            const float desaturation = 0.15;
            float x = min(color.r, min(color.g, color.b));
            float offset = x < 0.08 ? x - 6.25 * x * x : 0.04;
            color -= offset;
            float peak = max(color.r, max(color.g, color.b));
            if (peak < startCompression) return color;
            float d = 1.0 - startCompression;
            float newPeak = 1.0 - d * d / (peak + d - startCompression);
            color *= newPeak / peak;
            float g = 1.0 - 1.0 / (desaturation * (peak - newPeak) + 1.0);
            return lerp(color, float3(newPeak, newPeak, newPeak), g);
        }

        // Exposure, tone mapping, saturation and contrast in display space.
        float3 ApplyGrade(float3 linearColor)
        {
            float exposure = max(Adjustments.x, 0.01);
            float3 c = max(linearColor, 0.0) * exposure;
            int mode = (int)(Adjustments.y + 0.5);
            if (mode == 1) c = Reinhard(c);
            else if (mode == 2) c = NeutralTonemap(c);
            else if (mode == 3) c = AgX(c);
            else c = ACES(c);
            c = ToSrgb(c);
            float luma = dot(c, float3(0.2126, 0.7152, 0.0722));
            c = lerp(float3(luma, luma, luma), c, max(Adjustments.w, 0.0));
            return saturate((c - 0.5) * max(Adjustments.z, 0.01) + 0.5);
        }

        float3 FresnelSchlick(float cosTheta, float3 F0)
        {
            return F0 + (1.0 - F0) * pow(saturate(1.0 - cosTheta), 5.0);
        }

        float3 FresnelSchlickRoughness(float cosTheta, float3 F0, float roughness)
        {
            return F0 + (max(float3(1.0 - roughness, 1.0 - roughness, 1.0 - roughness), F0) - F0) * pow(saturate(1.0 - cosTheta), 5.0);
        }

        float DistributionGGX(float NdotH, float roughness)
        {
            float a = max(roughness * roughness, 0.002);
            float a2 = a * a;
            float denom = NdotH * NdotH * (a2 - 1.0) + 1.0;
            return a2 / max(PI * denom * denom, 1e-6);
        }

        float GeometrySmith(float NdotV, float NdotL, float roughness)
        {
            float r = roughness + 1.0;
            float k = (r * r) / 8.0;
            float gv = NdotV / (NdotV * (1.0 - k) + k + 1e-5);
            float gl = NdotL / (NdotL * (1.0 - k) + k + 1e-5);
            return gv * gl;
        }

        float3 EvaluateLight(float3 N, float3 V, float3 L, float3 radiance, float3 albedo, float metallic, float roughness, float3 F0)
        {
            float NdotL = saturate(dot(N, L));
            float NdotV = saturate(dot(N, V)) + 1e-5;
            float3 H = normalize(V + L);
            float NdotH = saturate(dot(N, H));
            float HdotV = saturate(dot(H, V));

            float D = DistributionGGX(NdotH, roughness);
            float G = GeometrySmith(NdotV, NdotL, roughness);
            float3 F = FresnelSchlick(HdotV, F0);
            float3 spec = (D * G * F) / max(4.0 * NdotL * NdotV, 1e-4) * max(EffSpecularScale(), 0.0);
            float3 kd = (1.0 - F) * (1.0 - metallic);
            return (kd * albedo / PI + spec) * radiance * NdotL;
        }

        float2 EnvDirectionToUV(float3 dir)
        {
            float rot = EnvironmentParams.y;
            float cs = cos(rot), sn = sin(rot);
            dir.xz = float2(dir.x * cs - dir.z * sn, dir.x * sn + dir.z * cs);
            float u = atan2(dir.x, dir.z) / (2.0 * PI) + 0.5;
            float w = acos(clamp(dir.y, -1.0, 1.0)) / PI;
            return float2(u, w);
        }

        // Samples the HDR environment with the same mapping and rotation as the viewport background.
        float3 SampleEnvironment(float3 dir, float lod)
        {
            return EnvTex.SampleLevel(EnvSampler, EnvDirectionToUV(normalize(dir)), lod).rgb * max(EnvironmentParams.z, 0.0);
        }

        float ComputeShadow(float4 lightSpace, float NdotL)
        {
            if (ShadowParams.x < 0.5) return 1.0;
            float3 proj = lightSpace.xyz / max(lightSpace.w, 1e-5);
            float2 uv = float2(proj.x * 0.5 + 0.5, 0.5 - proj.y * 0.5);
            if (uv.x < 0.0 || uv.x > 1.0 || uv.y < 0.0 || uv.y > 1.0 || proj.z > 1.0) return 1.0;

            float bias = max(ShadowParams.z * 1.5, ShadowParams.z * 3.0 * (1.0 - NdotL));
            float refDepth = proj.z - bias;
            float texel = ShadowParams.y;
            float sum = 0.0;
            for (int x = -1; x <= 1; x++)
            {
                for (int y = -1; y <= 1; y++)
                {
                    float d = ShadowMap.SampleLevel(ShadowSampler, uv + float2(x, y) * texel * 1.15, 0).r;
                    sum += (refDepth <= d) ? 1.0 : 0.0;
                }
            }
            return lerp(1.0, sum / 9.0, EffShadowStrength());
        }

        // ---- Stylized cel shading helpers ----
        float3 AnimeHueShift(float3 color, float hueDeg)
        {
            float s, c;
            sincos(radians(hueDeg), s, c);
            const float3 grey = float3(0.57735, 0.57735, 0.57735);
            float3 shifted = color * c + cross(grey, color) * s + grey * (dot(grey, color) * (1.0 - c));
            return max(shifted, 0.0);
        }

        // MatCap: sample a lit sphere texture with the view-space normal XY (the standard MatCap
        // mapping used by Three.js and toon shaders). The normal points up in +Y, so the texture V
        // is flipped to match images whose top row holds the highlight.
        float3 SampleMatCap(float3 N)
        {
            // View-space normal: x = camera right, y = camera up, z = towards the camera.
            float3 right = normalize(CameraRight.xyz);
            float3 up = normalize(CameraUp.xyz);
            float3 fwd = normalize(CameraForward.xyz);
            float3 nv = float3(dot(N, right), dot(N, up), dot(N, -fwd));
            // MatCap scale zooms the sphere lookup around its centre (1 = full sphere).
            float scale = max(MapParams3.x, 0.05);
            nv.xy /= scale;
            float len = length(nv.xy);
            if (len > 1.0) nv.xy /= len;
            // MatCap rotation: turns the view-space normal around the view axis before the lookup.
            float ang = EffAnimeToggles2().z * 6.2831853;
            float s, c;
            sincos(ang, s, c);
            float2 nxy = float2(nv.x * c - nv.y * s, nv.x * s + nv.y * c);
            // Texture top row is +Y on the sphere, so V is flipped.
            float2 uv = float2(nxy.x, -nxy.y) * 0.5 + 0.5;
            float3 mat = ToLinear(MatCapTex.Sample(MatSampler, saturate(uv)).rgb);
            mat *= max(EffAnimeMatCapColor().rgb, 0.0);
            return AnimeHueShift(mat, EffAnimeParams4().y * 360.0);
        }

        // MatCap is a shading replacement/multiplier, never an additive light: the texture already
        // contains the lighting of the sphere. Mode 0 replaces the cel/PBR shading tinted by the
        // base color; mode 1 (Multiply) keeps the scene shading and multiplies it by the MatCap.
        // The renderer always binds a MatCap texture (a built-in neutral sphere when the material
        // has no custom MatCap map), so the effect works without assigning a map.
        float3 ApplyMatCapColor(float3 color, float3 albedo, float3 N, int mapFlags, float litMask)
        {
            if (EffAnimeToggles2().y < 0.5) return color;
            float intensity = max(EffAnimeParams4().x, 0.0);
            if (intensity < 0.0001) return color;
            float3 mat = SampleMatCap(N);
            // Shadow fade: 0 applies the MatCap only on lit areas, 1 keeps it everywhere.
            float mask = lerp(saturate(litMask), 1.0, saturate(EffAnimeParams4().z));
            float strength = saturate(intensity) * mask;
            if (EffAnimeParams4().w < 0.5)
            {
                float3 matcapLit = mat * max(albedo, 0.0) * max(intensity, 1.0);
                return lerp(color, matcapLit, strength);
            }
            return color * lerp(float3(1.0, 1.0, 1.0), mat * max(intensity, 1.0), strength);
        }

        float AnimeSoftLightChannel(float baseC, float level)
        {
            float dark = 2.0 * baseC * level + baseC * baseC * (1.0 - 2.0 * level);
            float bright = sqrt(max(baseC, 0.0)) * (2.0 * level - 1.0) + 2.0 * baseC * (1.0 - level);
            return lerp(dark, bright, step(0.5, level));
        }

        // ---- Halftone / screentone pattern ----
        // Arithmetic dot, line or cross-hatch cells, with an optional threshold texture.
        // The cell radius follows the tone so the pattern keeps the average darkness of
        // the shadow it replaces. Anti-aliasing and the far fade use the on-screen cell
        // size computed from the camera projection, never screen derivatives.
        void PatternCell(float2 p, int patternType, out float dist, out float fullRadius)
        {
            float2 f = frac(p) - 0.5;
            if (patternType == 0)
            {
                dist = length(f) * 2.0;
                fullRadius = 1.45;
            }
            else if (patternType == 1)
            {
                dist = abs(f.y) * 2.0;
                fullRadius = 1.0;
            }
            else
            {
                dist = min(abs(f.x), abs(f.y)) * 2.0;
                fullRadius = 1.0;
            }
        }

        float PatternRadiusForTone(float tone, int patternType)
        {
            tone = saturate(tone);
            if (patternType == 0)
            {
                float exact = 2.0 * sqrt(tone / 3.14159265);
                float fill = smoothstep(0.6, 1.0, tone);
                return lerp(exact, 1.45, fill);
            }
            if (patternType == 1) return tone;
            return 1.0 - sqrt(1.0 - tone);
        }

        float PatternCoverage(float2 p, int patternType, float tone, float cellsPerPx, float softness, bool useTexture)
        {
            if (useTexture)
            {
                float threshold = PatternTex.Sample(MatSampler, frac(p)).r;
                float edge = max(cellsPerPx * 2.0, 0.02) + softness;
                edge = min(edge, min(tone, 1.0 - tone) * 2.0);
                return saturate((tone - threshold) / max(edge, 1e-4) + 0.5);
            }
            float d, fullRadius;
            PatternCell(p, patternType, d, fullRadius);
            float radius = PatternRadiusForTone(tone, patternType);
            float edgeMath = cellsPerPx * 2.0 + softness;
            edgeMath = min(edgeMath, radius * 2.0);
            return saturate((radius - d) / max(edgeMath, 1e-4) + 0.5);
        }

        float PatternTone(float shade, float rangeStart, float rangeEnd)
        {
            return saturate((saturate(shade) - rangeStart) / max(rangeEnd - rangeStart, 1e-3));
        }

        float2 PatternRotate(float2 p, float angleDeg)
        {
            float s, c;
            sincos(radians(angleDeg), s, c);
            return float2(c * p.x - s * p.y, s * p.x + c * p.y);
        }

        float2 PatternProjectedAnchorUV()
        {
            float4 clip = mul(float4(0.0, 0.0, 0.0, 1.0), ViewProj);
            if (clip.w <= 1e-4) return float2(0.5, 0.5);
            float2 ndc = clip.xy / clip.w;
            return float2(ndc.x * 0.5 + 0.5, 0.5 - ndc.y * 0.5);
        }

        float HalftoneScreen(float2 screenPx, float tone, int patternType, float cells, float refDistance,
                             float scaling, float minPx, float angleDeg, float softness, bool useTexture)
        {
            float width = 1.0 / max(PostParams2.z, 1e-6);
            float height = 1.0 / max(PostParams2.w, 1e-6);
            float2 screenUV = screenPx * PostParams2.zw;
            float2 anchorUV = PatternProjectedAnchorUV();
            float d = distance(float3(0.0, 0.0, 0.0), CameraPos.xyz);
            float m11 = 1.0 / max(CameraUp.w, 1e-3);
            float fovFix = m11 / 1.7320508;
            float ratio = (d / max(refDistance, 0.01)) / max(fovFix, 1e-3);
            float effCells = cells * pow(max(ratio, 1e-3), scaling);
            float2 p = screenUV - anchorUV;
            p.x *= width / max(height, 1.0);
            p = PatternRotate(p * effCells, angleDeg);
            float coverage = PatternCoverage(p, patternType, tone, effCells / max(height, 1.0), softness, useTexture);
            float cellPx = height / max(effCells, 1e-3);
            float fade = saturate((cellPx - minPx * 0.5) / max(minPx * 0.5, 1e-3));
            return lerp(tone, coverage, fade);
        }

        float HalftoneSurface(float3 positionWS, float3 normalWS, float tone, int patternType, float density,
                              float minPx, float angleDeg, float softness, bool useTexture)
        {
            float viewDepth = abs(dot(positionWS - CameraPos.xyz, normalize(CameraForward.xyz)));
            float posPerPx = max(2.0 * viewDepth * max(CameraUp.w, 1e-4) * PostParams2.w, 1e-7);
            float3 w = pow(abs(normalWS), 8.0);
            w /= max(w.x + w.y + w.z, 1e-4);
            float cellsPerPx = density * posPerPx;
            float covX = PatternCoverage(PatternRotate(positionWS.zy, angleDeg) * density, patternType, tone, cellsPerPx, softness, useTexture);
            float covY = PatternCoverage(PatternRotate(positionWS.xz, angleDeg) * density, patternType, tone, cellsPerPx, softness, useTexture);
            float covZ = PatternCoverage(PatternRotate(positionWS.xy, angleDeg) * density, patternType, tone, cellsPerPx, softness, useTexture);
            float coverage = covX * w.x + covY * w.y + covZ * w.z;
            float cellPx = (1.0 / max(density, 1e-3)) / posPerPx;
            float fade = saturate((cellPx - minPx * 0.5) / max(minPx * 0.5, 1e-3));
            return lerp(tone, coverage, fade);
        }

        // Shared Fresnel for the Indicator anime effect.
        float ComputeAnimeFresnel(float3 N, float3 V, float power)
        {
            float dotNV = saturate(dot(N, V));
            return pow(1.0 - dotNV, max(power, 0.1));
        }

        float4 AnimeShade(float3 baseCol, float3 rawBase, float3 N, float3 V, float3 worldPos, float2 uv, float2 screenPx,
                          float metallic, float roughness, float occlusion, int mapFlags)
        {
            float3 Lk = normalize(KeyDirIntensity.xyz);
            float keyAmt = 0.50 + max(KeyDirIntensity.w, 0.0) * 0.12;
            float3 lightColor = lerp(float3(1.0, 1.0, 1.0), KeyColor.rgb, saturate(EffToonLightMix())) * keyAmt;
            float castShadow = ComputeShadow(mul(float4(worldPos, 1.0), LightViewProj), saturate(dot(N, Lk)));
            float rawNdotL = dot(N, Lk);
            float NdotL = saturate(rawNdotL);
            // Terminator softness: the Toon/Anime Softness tweak (EffToonSoftness) is the main
            // control and the Anime shadow softness adds to it. 0 gives a crisp cel edge, 1 a
            // wide smooth gradient across the lit side; the quadratic curve keeps low values
            // subtle and makes the top of the range clearly visible.
            float toonSoft = saturate(EffToonSoftness());
            float animeSoft = saturate(EffAnimeParams1().x);
            float softness = saturate(toonSoft * 0.75 + animeSoft * 0.25);
            float rampSmooth = max(lerp(0.002, 1.25, softness * softness), 1e-4);
            float recShadow = lerp(1.0, castShadow, EffAnimeParams1().z);
            float SwitchFS = NdotL * recShadow + EffToonCutoff();
            float lightRamp01 = saturate(smoothstep(0.0, rampSmooth, SwitchFS));

            bool faceActive = EffAnimeToggles3().x > 0.5 && (mapFlags & 64) != 0;
            float faceSecondShadow = 0.0;
            if (faceActive)
            {
                float2 fuv = (uv + float2(EffAnimeParams10().x, EffAnimeParams10().y) - 0.5) * EffAnimeParams9().z + 0.5;
                if (EffAnimeParams9().w > 0.5) fuv.y = 1.0 - fuv.y;
                float4 ft = FaceTex.Sample(MatSampler, fuv);
                float2 ldir = normalize(Lk.xz + float2(1e-5, 1e-5));
                float faceAngle = dot(float2(0.0, 1.0), -ldir) * 0.5 + 0.5;
                float sideMask = step(0.0, dot(float2(1.0, 0.0), -ldir));
                float mask1 = lerp(step(ft.r, faceAngle), step(ft.g, faceAngle), sideMask);
                float mask2 = lerp(step(ft.b, faceAngle), step(ft.a, faceAngle), sideMask);
                SwitchFS = (1.0 - saturate(mask1)) * recShadow;
                lightRamp01 = saturate(smoothstep(0.0, rampSmooth, SwitchFS));
                faceSecondShadow = mask2 * (1.0 - lightRamp01);
            }

            float shadowStrength = max(EffToonShadow(), 0.0);
            float3 shadowTint = EffShadeColor() * shadowStrength;
            float3 rampShadowColor = shadowTint;
            float deepShadeMask = 0.0;
            if (EffAnimeToggles().y > 0.5)
            {
                float shadowSide = 1.0 - lightRamp01;
                if (faceActive)
                {
                    deepShadeMask = faceSecondShadow;
                }
                else
                {
                    float deepHalf = max(EffAnimeParams2().y, 1e-3) * 0.5;
                    deepShadeMask = (1.0 - smoothstep(-EffAnimeParams2().x - deepHalf, -EffAnimeParams2().x + deepHalf, rawNdotL)) * shadowSide;
                }
                rampShadowColor = lerp(shadowTint, EffAnimeSecondShadeColor().rgb * shadowStrength, deepShadeMask);
            }

            float3 rampLitColor = float3(1.0, 1.0, 1.0);
            if (EffAnimeToggles().z > 0.5)
            {
                float gradEnd = -1.0 + max(2.0 * EffAnimeParams2().w, 1e-3);
                float gradAmt = EffAnimeParams2().z * (1.0 - smoothstep(-1.0, gradEnd, rawNdotL));
                float3 gradTint = lerp(float3(1.0, 1.0, 1.0), EffAnimeSoftGradientColor().rgb, saturate(gradAmt));
                rampLitColor *= gradTint;
                rampShadowColor *= gradTint;
            }

            float3 toonColor = lerp(rampShadowColor, rampLitColor, lightRamp01);
            float3 direct = lerp(toonColor * saturate(lightColor), toonColor * lightColor, lightRamp01);
            float hemi = N.y * 0.5 + 0.5;
            float3 ambient = lerp(AmbientGround.rgb, AmbientSky.rgb, hemi) * AmbientSky.w;
            float3 toonLighting = direct + ambient * toonColor;

            if (EffAnimeToggles().x > 0.5)
            {
                float hump = 4.0 * lightRamp01 * (1.0 - lightRamp01);
                float shapeExp = lerp(6.0, 0.5, saturate(EffAnimeParams12().z));
                float edge = pow(saturate(hump), shapeExp) * saturate(EffAnimeParams12().y);
                toonLighting = lerp(toonLighting, toonLighting * EffAnimeShadowEdgeColor().rgb, edge);
            }

            float3 diffuseBright = baseCol * EffAnimeParams1().y;
            float3 col = diffuseBright * toonLighting;
            col *= lerp(1.0, occlusion, 0.8);

            if (EffAnimeParams3().y > 0.0001)
                col += lightRamp01 * EffAnimeHairColor().rgb * EffAnimeParams3().y * lightColor;


            float em = max(EffEmissiveBoost(), 0.0);
            float3 emissive = EmissiveFactorCutoff.rgb;
            if (Flags2.x > 0.5) emissive *= ToLinear(EmissiveTex.Sample(MatSampler, uv).rgb);
            col += emissive * em;

            // Stylized metal sheen (Metal intensity): brightens the lit side of the cel ramp. It works
            // on every material; metallic surfaces get the full effect, non-metals a lighter version.
            float metalIntensity = max(EffAnimeParams3().x, 0.0);
            if (metalIntensity > 0.0001)
            {
                float metalMask = lerp(0.35, 1.0, saturate(metallic));
                float metalGrad = smoothstep(0.10, 0.90, NdotL);
                float3 metalTint = lerp(float3(1.0, 1.0, 1.0), baseCol, 0.35);
                col += (col * 0.90 + lightColor * metalTint * 0.25) * (metalGrad * metalMask * metalIntensity);
            }

            float specIntensity = max(EffToonHighlight(), 0.0);
            if (specIntensity > 0.0001)
            {
                float3 H = normalize(Lk + V);
                float NdotH = saturate(dot(N, H));
                float specRaw = pow(NdotH, max(EffToonHighlightSharp(), 1.0));
                float specSoft = lerp(0.5, 0.02, 0.7);
                float specThr = lerp(0.85, 0.10, saturate(EffToonHighlightSize()));
                float band = smoothstep(specThr - specSoft, specThr + specSoft, specRaw);
                col += band * EffHighlightColor() * specIntensity * saturate(lightRamp01 * 2.0) * lightColor;
            }

            col = ApplyMatCapColor(col, baseCol, N, mapFlags, lightRamp01);

            if (EffAnimeToggles2().x > 0.5)
            {
                float3 rimBase = EffAnimeParams3().w > 0.5 ? lightColor : EffRimColor();
                float fresRim = 1.0 - saturate(dot(N, V));
                float steps = max(EffToonRimPower(), 1.0);
                float fresStep = floor(fresRim * steps) / steps;
                // Rim band: stepped silhouette plus a soft fresnel falloff so the rim has a
                // visible, readable width instead of a thin line.
                float rimBand = saturate(fresStep + fresRim * 0.35);
                // Rim lighting mix: 0 = rim on the whole silhouette (shadow and lit sides),
                // 1 = rim only on lit areas. The gate blends linearly and also fades with the
                // side light so mid values show a clear, progressive change.
                float mixAmt = saturate(EffToonRimMix());
                float sideLit = smoothstep(-0.10, 0.35, dot(N, Lk));
                float rimGate = lerp(1.0, saturate(lightRamp01) * sideLit, mixAmt);
                float rimMask = rimBand * rimGate;
                col += rimBase * rimMask * max(EffToonRim(), 0.0);
            }

            if (EffAnimeToggles2().w > 0.5 && abs(EffAnimeParams3().z) > 0.0001)
            {
                float lvl = 0.2;
                float3 soft = float3(AnimeSoftLightChannel(col.r, lvl), AnimeSoftLightChannel(col.g, lvl), AnimeSoftLightChannel(col.b, lvl));
                col = lerp(col, soft, EffAnimeParams3().z);
            }

            // Halftone: dots, lines or cross-hatch in the shadow (or the whole surface).
            if (EffAnimeToggles().w > 0.5)
            {
                float4 p5 = EffAnimeParams5();
                float4 p6 = EffAnimeParams6();
                float4 p7 = EffAnimeParams7();
                float4 p8 = EffAnimeParams8();
                int patternType = (int)(p6.x + 0.5);
                int patternApply = (int)(p6.y + 0.5);
                bool patternTexture = p6.z > 0.5 && (mapFlags & 256) != 0;
                bool patternScreen = p6.w > 0.5;
                float luma = dot(baseCol, float3(0.2126, 0.7152, 0.0722));
                float shade;
                if (patternApply == 0) shade = 1.0 - lightRamp01;
                else if (patternApply == 1) shade = EffAnimeToggles().y > 0.5 ? deepShadeMask : (1.0 - lightRamp01);
                else shade = saturate(1.0 - (luma * 0.5 + lightRamp01 * 0.5));
                float tone = PatternTone(shade, p8.x, p8.y);
                float coverage;
                if (patternScreen)
                    coverage = HalftoneScreen(screenPx, tone, patternType, p7.y, p7.z, p7.w, p7.x, p5.y, p5.w, patternTexture);
                else
                    coverage = HalftoneSurface(worldPos, N, tone, patternType, p5.x, p7.x, p5.y, p5.w, patternTexture);
                col = lerp(col, EffAnimePatternColor(), saturate(coverage) * saturate(p5.z));
            }

            if (EffAnimeToggles3().y > 0.5)
            {
                float fres = ComputeAnimeFresnel(N, V, EffAnimeParams10().w);
                col = lerp(col, col + fres * EffAnimeIndicatorColor().rgb, saturate(EffAnimeParams10().z));
            }
            if (EffAnimeToggles3().w > 0.5)
            {
                float3 upBase = max(col, EffAnimeParams12().x.xxx);
                float3 upCol = upBase * EffAnimeUpgradeColor().rgb * EffAnimeParams11().w;
                col = lerp(col, upCol, saturate(EffAnimeParams11().z));
            }
            return float4(col, 1.0);
        }

        // Cel shading used by the Toon mode: two-tone ramp, tinted shadow and rim light.
        float3 StylizedShade(float3 albedo, float3 N, float3 V, float3 worldPos, float2 uv, float anime,
                             float occlusion, float metallic, float roughness, int mapFlags)
        {
            float3 Lk = normalize(KeyDirIntensity.xyz);
            float ndl = dot(N, Lk);
            float castShadow = ComputeShadow(mul(float4(worldPos, 1.0), LightViewProj), saturate(ndl));
            float width = lerp(0.001, 0.65, saturate(EffToonSoftness()));
            float lit = smoothstep(-width, width, ndl + EffToonCutoff());
            float keyAmt = (0.50 + KeyDirIntensity.w * 0.12) * lerp(1.0, castShadow, 0.60);
            lit *= lerp(1.0, castShadow, 0.35);
            float3 lightTint = lerp(float3(1.0, 1.0, 1.0), KeyColor.rgb, saturate(EffToonLightMix()));
            float3 litCol = albedo * (lightTint * keyAmt + AmbientSky.rgb * 0.24);
            float3 shadeTint = lerp(EffShadeColor(), EffShadeColor() * 0.82, anime);
            float3 shadeCol = albedo * shadeTint * (AmbientSky.rgb * 0.70 + AmbientGround.rgb * 0.35 + KeyColor.rgb * 0.06) * max(EffToonShadow(), 0.0);
            float3 col = lerp(shadeCol, litCol, lit);
            // Custom AO / metallic / roughness maps work in Toon too.
            col *= lerp(1.0, occlusion, 0.8);
            col *= lerp(1.0, 1.0 - metallic * 0.20, saturate(1.0 - roughness));
            float fres = pow(saturate(1.0 - saturate(dot(N, V))), max(EffToonRimPower(), 0.1));
            float3 rimTint = lerp(RimColor.rgb, EffRimColor(), anime * 0.9);
            float rimMask = lerp(1.0, lit, saturate(EffToonRimMix()));
            col += rimTint * fres * lerp(0.22, 0.50, anime) * max(EffToonRim(), 0.0) * rimMask;
            col += albedo * KeyColor.rgb * metallic * smoothstep(0.25, 1.0, saturate(dot(N, Lk))) * (1.0 - roughness * 0.6) * 0.35;
            if (anime > 0.5)
            {
                float3 H = normalize(V + Lk);
                float spec = pow(saturate(dot(N, H)), max(EffToonHighlightSharp(), 1.0));
                float threshold = lerp(0.85, 0.10, saturate(EffToonHighlightSize()));
                float band = smoothstep(threshold - 0.015, threshold + 0.015, spec);
                col += EffHighlightColor() * KeyColor.rgb * 0.45 * max(EffToonHighlight(), 0.0) * band * lit;
            }
            float em = max(EffEmissiveBoost(), 0.0);
            float3 emissive = EmissiveFactorCutoff.rgb;
            if (Flags2.x > 0.5) emissive *= ToLinear(EmissiveTex.Sample(MatSampler, uv).rgb);
            col += emissive * em;
            col = ApplyMatCapColor(col, albedo, N, mapFlags, lit);
            return col;
        }

        """;

    // Fragment entry compiled three times with CHOWME_PBR, CHOWME_TOON or CHOWME_ANIME.
    // The old runtime branch on ShadingParams/ShadingOverride is gone from the pixel shader;
    // the Renderer selects the pipeline for the mesh's effective shading mode on the CPU.
    public const string PSHlsl = """
        float4 PSMain(VSOut i) : SV_Target
        {
            int mapFlags = (int)(MapParams.w + 0.5);
            float3 Ngeo = normalize(i.Normal);
            float3 V = normalize(CameraPos.xyz - i.WorldPos);
            float2 uv = i.UV;
            bool doubleSided = Flags2.y > 0.5;
            float3 T = float3(0.0, 0.0, 0.0);
            float3 B = float3(0.0, 0.0, 0.0);
            // Parallax works in every shading mode (PBR, Toon and Anime); unlit materials skip it.
            bool wantsParallax = Flags2.w < 0.5 && (mapFlags & 4096) != 0 && EffPbrParams().x > 0.5;
            if (Flags.y > 0.5 || wantsParallax)
            {
                float3 dp1 = ddx(i.WorldPos);
                float3 dp2 = ddy(i.WorldPos);
                float2 duv1 = ddx(i.UV);
                float2 duv2 = ddy(i.UV);
                float3 dp2perp = cross(dp2, Ngeo);
                float3 dp1perp = cross(Ngeo, dp1);
                T = dp2perp * duv1.x + dp1perp * duv2.x;
                B = dp2perp * duv1.y + dp1perp * duv2.y;
                float invmax = rsqrt(max(dot(T, T), dot(B, B)) + 1e-12);
                T *= invmax;
                B *= invmax;
            }

            // Parallax occlusion mapping (PBR + custom height map): offset UVs before sampling every map.
            if (wantsParallax)
            {
                float4 pp = EffPbrParams();
                float3 viewTS = float3(dot(V, T), dot(V, B), dot(V, Ngeo));
                // Clamp the grazing angle and the total offset so shallow views never jump across
                // the whole height map (those jumps produced the dark patches at small angles).
                float2 slope = viewTS.xy / max(abs(viewTS.z), 0.35);
                float slopeLen = length(slope);
                if (slopeLen > 1.0) slope /= slopeLen;
                // Curvature/texel-density guard: on tightly curved or very dense UV surfaces the
                // offset would swim; fade it out smoothly there instead of producing dark patches.
                float texelSize = max(length(ddx(uv)), length(ddy(uv)));
                float curvatureFade = saturate(1.0 / (1.0 + texelSize * 40.0));
                float facingW = abs(dot(Ngeo, V));
                float numLayers = clamp(lerp(pp.w, pp.z, facingW), 4.0, 128.0);
                float layerDepth = 1.0 / numLayers;
                float depthScale = clamp(max(pp.y, 0.0) * max(MapParams3.y, 0.0), 0.0, 0.25) * curvatureFade;
                float2 deltaUV = slope * depthScale / numLayers;
                float2 currUV = uv;
                float currentLayerDepth = 0.0;
                float currentDepth = 1.0 - HeightTex.Sample(MatSampler, currUV).r;
                int steps = 0;
                while (currentLayerDepth < currentDepth && steps < 128)
                {
                    currUV -= deltaUV;
                    currentDepth = 1.0 - HeightTex.Sample(MatSampler, currUV).r;
                    currentLayerDepth += layerDepth;
                    steps++;
                }
                float2 prevUV = currUV + deltaUV;
                float prevDepth = 1.0 - HeightTex.Sample(MatSampler, prevUV).r;
                float afterDepth = currentDepth - currentLayerDepth;
                float beforeDepth = prevDepth - (currentLayerDepth - layerDepth);
                float weight = saturate(afterDepth / max(afterDepth - beforeDepth, 1e-4));
                uv = lerp(uv, lerp(currUV, prevUV, weight), curvatureFade);
            }

            float4 texBase = float4(1.0, 1.0, 1.0, 1.0);
            if (Flags.x > 0.5)
            {
                texBase = BaseColorTex.Sample(MatSampler, uv);
            }

            // A zero base color factor must not cancel a map or a multiplier: in that case the map/multiplier works alone.
            float3 baseFactor = BaseColorFactor.rgb;
            if (dot(baseFactor, float3(1.0, 1.0, 1.0)) < 0.0001 && (Flags.x > 0.5 || abs(MapParams2.x - 1.0) > 0.0001)) baseFactor = float3(1.0, 1.0, 1.0);
            float4 baseColor = float4(baseFactor, BaseColorFactor.a);
            if (Flags.x > 0.5)
            {
                baseColor.rgb *= ToLinear(texBase.rgb);
                baseColor.a *= texBase.a;
            }
            // Base color multiplier applies even when the mesh has no base color texture.
            baseColor.rgb *= max(MapParams2.x, 0.0);
            // Custom tint multiplies the base color map or the material color.
            baseColor.rgb *= ToLinear(max(BaseColorTint.rgb, 0.0));
            baseColor *= i.Color;

            float alpha = saturate(baseColor.a);
            if (Flags2.z > 0.5 && alpha < EmissiveFactorCutoff.a) discard;

            if (Flags2.w > 0.5)
            {
                // Unlit material
                float3 unlit = ToSrgb(saturate(baseColor.rgb));
                return float4(unlit, alpha);
            }

            float3 N = Ngeo;
            if (doubleSided && dot(N, V) < 0.0) N = -N;

            if (Flags.y > 0.5)
            {
                float3 tn = NormalTex.Sample(MatSampler, uv).xyz * 2.0 - 1.0;
                if (MapParams2.z < 0.0) tn.y = -tn.y;
                float normalScale = Params.z * max(EffNormalStrength(), 0.0) * max(MapParams2.y, 0.0);
                tn.xy *= normalScale;
                tn = normalize(tn);
                N = normalize(tn.x * T + tn.y * B + tn.z * N);
                if (doubleSided && dot(N, V) < 0.0) N = -N;
            }

            // Custom metallic/roughness/AO maps work in every shading mode, not only PBR.
            float4 mrSample = float4(1.0, 1.0, 1.0, 1.0);
            if (Flags.z > 0.5)
            {
                mrSample = MetalRoughTex.Sample(MatSampler, uv);
            }
            // Multipliers scale the material factors/maps too, even without a custom map.
            // When the material factor is 0, a map or a moved multiplier works alone instead of staying at 0.
            float roughScale = max(MapParams.z, 0.0);
            float metalScale = max(MapParams.y, 0.0);
            float metalFactor = Params.x > 0.0001 ? Params.x : ((abs(metalScale - 1.0) > 0.0001 || (mapFlags & 2) != 0) ? 1.0 : 0.0);
            float roughFactor = Params.y > 0.0001 ? Params.y : ((abs(roughScale - 1.0) > 0.0001 || (mapFlags & 4) != 0) ? 1.0 : 0.045);
            float baseRoughness = clamp(roughFactor * roughScale, 0.045, 1.0);
            float baseMetallic = saturate(metalFactor * metalScale);
            float roughness = Flags.z > 0.5 ? clamp(roughFactor * mrSample.g * roughScale, 0.045, 1.0) : baseRoughness;
            float metallic = Flags.z > 0.5 ? saturate(metalFactor * mrSample.b * metalScale) : baseMetallic;
            if ((mapFlags & 4) != 0)
            {
                // Custom roughness map: packed G already stores roughness (smoothness maps are inverted on load).
                roughness = clamp(mrSample.g * roughScale, 0.045, 1.0);
            }
            if ((mapFlags & 1024) != 0) roughness = baseRoughness;
            if ((mapFlags & 2) != 0)
            {
                metallic = saturate(mrSample.b * metalScale);
            }
            if ((mapFlags & 512) != 0) metallic = baseMetallic;
            float occlusion = 1.0;
            if (Flags.w > 0.5)
            {
                float aoSample = OcclusionTex.Sample(MatSampler, uv).r;
                if ((mapFlags & 1) != 0) occlusion = aoSample;
                else occlusion = lerp(1.0, aoSample, Params.w);
            }
            if ((mapFlags & 2048) != 0) occlusion = 1.0;
            occlusion = saturate(occlusion * max(MapParams.x, 0.0));

            #if defined(CHOWME_TOON)
            // Toon variant: two-tone cel shading from the shared StylizedShade helper.
            float3 stylized = StylizedShade(baseColor.rgb, N, V, i.WorldPos, uv, 0.0, occlusion, metallic, roughness, mapFlags);
            return float4(ApplyGrade(stylized), alpha);
            #elif defined(CHOWME_ANIME)
            // Anime variant: full NPR pipeline from the shared AnimeShade helper.
            float4 animeOut = AnimeShade(baseColor.rgb, texBase.rgb, N, V, i.WorldPos, uv, i.Pos.xy, metallic, roughness, occlusion, mapFlags);
            if (animeOut.a < 0.5) discard;
            float outAlpha = saturate(alpha * saturate(EffAnimeParams1().w));
            float3 gradedAnime = ApplyGrade(animeOut.rgb);
            // Stylized emission is added after grading so it stays bright and feeds the bloom pass.
            float emissionIntensity = max(EffAnimeParams12().w, 0.0);
            if (emissionIntensity > 0.0001)
            {
                float3 emissionBase = baseColor.rgb * max(EffAnimeParams1().y, 0.0);
                gradedAnime += emissionBase * EffAnimeEmissiveColor().rgb * emissionIntensity;
            }
            return float4(gradedAnime, outAlpha);
            #else
            // PBR variant: MToon materials keep their approximate two-tone path, the rest uses
            // the metallic/roughness lighting below.
            // Approximate MToon (VRM avatars): two-tone toon shading, shade color, rim light and emissive.
            if (ToonRimColor.w > 0.5)
            {
                float3 Lk = normalize(KeyDirIntensity.xyz);
                float ndl = dot(N, Lk);
                float castShadow = ComputeShadow(mul(float4(i.WorldPos, 1.0), LightViewProj), saturate(ndl));
                float width = lerp(0.45, 0.02, saturate(ToonParams.x));
                float lit = smoothstep(-width, width, ndl + ToonColorParams.w);
                lit *= lerp(1.0, castShadow, 0.55);
                float3 litPart = baseColor.rgb * (KeyColor.rgb * (0.55 + KeyDirIntensity.w * 0.11) + AmbientSky.rgb * 0.18);
                float3 shadePart = baseColor.rgb * ToonColorParams.rgb * (AmbientSky.rgb * 0.55 + KeyColor.rgb * 0.10);
                float3 toonColor = lerp(shadePart, litPart, lit);
                float fres = pow(saturate(1.0 - saturate(dot(N, V))), max(ToonParams.y, 0.1));
                float3 rim = ToonRimColor.rgb * (fres + ToonParams.z) * lerp(1.0, 0.35 + 0.65 * lit, ToonParams.w);
                toonColor += rim;
                float3 toonEmissive = EmissiveFactorCutoff.rgb;
                if (Flags2.x > 0.5) toonEmissive *= ToLinear(EmissiveTex.Sample(MatSampler, uv).rgb);
                toonColor += toonEmissive * max(EffEmissiveBoost(), 0.0);
                return float4(ApplyGrade(toonColor), alpha);
            }

            float3 albedo = baseColor.rgb;
            // A black base color makes a metallic surface almost invisible; when the user assigns a custom
            // metallic map, fall back to a neutral metal tint so the map always has a visible effect.
            if (metallic > 0.001 && (mapFlags & 2) != 0 && max(albedo.r, max(albedo.g, albedo.b)) < 0.02)
            {
                albedo = float3(0.78, 0.78, 0.82);
            }
            float3 F0 = lerp(float3(0.04, 0.04, 0.04), albedo, metallic);
            float NdotV = saturate(dot(N, V)) + 1e-5;

            float3 color = float3(0.0, 0.0, 0.0);

            // Key light with shadowing
            float3 Lkey = normalize(KeyDirIntensity.xyz);
            float shadow = ComputeShadow(mul(float4(i.WorldPos, 1.0), LightViewProj), saturate(dot(N, Lkey)));
            color += EvaluateLight(N, V, Lkey, KeyColor.rgb * KeyDirIntensity.w, albedo, metallic, roughness, F0) * shadow;

            // Fill and rim lights
            float3 Lfill = normalize(FillDirIntensity.xyz);
            color += EvaluateLight(N, V, Lfill, FillColor.rgb * FillDirIntensity.w, albedo, metallic, roughness, F0);
            float3 Lrim = normalize(RimDirIntensity.xyz);
            color += EvaluateLight(N, V, Lrim, RimColor.rgb * RimDirIntensity.w, albedo, metallic, roughness, F0);

            // Hemisphere ambient diffuse, blended with the HDR environment when one is loaded
            float hemi = N.y * 0.5 + 0.5;
            float3 ambient = lerp(AmbientGround.rgb, AmbientSky.rgb, hemi) * AmbientSky.w;
            bool hasEnv = EnvironmentParams.x > 0.5;
            if (hasEnv)
            {
                float3 envDiffuse = SampleEnvironment(N, ShadingParams.z) * 0.50;
                ambient = lerp(ambient, envDiffuse * AmbientSky.w, 0.65);
            }
            color += ambient * albedo * (1.0 - metallic) * occlusion;

            float3 R = reflect(-V, N);
            float3 Fenv = FresnelSchlickRoughness(NdotV, F0, roughness);
            float specOcc = saturate(pow(NdotV + occlusion, exp2(-16.0 * roughness - 1.0)) - 1.0 + occlusion);
            if (hasEnv)
            {
                // HDR environment reflection: sharp on smooth surfaces, blurred through the mip chain on rough ones
                float lod = roughness * roughness * ShadingParams.z;
                float3 envSpec = SampleEnvironment(R, lod);
                color += envSpec * Fenv * specOcc;
            }
            else
            {
                // Procedural studio environment reflection
                float envT = smoothstep(-0.35, 0.65, R.y);
                float3 envColor = lerp(AmbientGround.rgb * 1.25, AmbientSky.rgb * 1.35, envT);
                envColor *= AmbientGround.w;
                float horizon = exp(-abs(R.y) * 3.2) * 0.22;
                envColor += (AmbientSky.rgb + AmbientGround.rgb) * horizon * AmbientGround.w;
                color += envColor * Fenv * specOcc;

                // Soft sun glint in the reflection
                float glint = pow(saturate(dot(R, Lkey)), lerp(120.0, 3.0, roughness)) * (1.0 - roughness * 0.6);
                color += KeyColor.rgb * KeyDirIntensity.w * glint * Fenv * 0.20 * shadow * AmbientGround.w;
            }

            // Emissive (the boost also works in PBR; before it was only applied in Toon/Anime).
            float3 emissive = EmissiveFactorCutoff.rgb;
            if (Flags2.x > 0.5)
            {
                emissive *= ToLinear(EmissiveTex.Sample(MatSampler, uv).rgb);
            }
            color += emissive * max(EffEmissiveBoost(), 0.0);
            // Custom MatCap maps also show in PBR so assigning one always has an effect.
            color = ApplyMatCapColor(color, albedo, N, mapFlags, saturate(dot(N, Lkey)));

            return float4(ApplyGrade(color), alpha);
            #endif
        }
        """;

    // Passes shared by every shading mode (emissive source, wireframe, onion skin).
    public const string PostPassesHlsl = """

        // Emissive source pass: writes what each mesh emits (and the stylized anime emission) so
        // mesh lights and emissive materials feed bloom without adding ghost mesh copies.
        float4 EmissivePS(VSOut i) : SV_Target
        {
            int shadingMode = (int)((ShadingOverride.y > 0.5 ? ShadingOverride.x : ShadingParams.x) + 0.5);
            float2 uv = i.UV;
            // Alpha-masked cutouts must not emit or block light outside their opaque shape.
            if (Flags2.z > 0.5)
            {
                float a = BaseColorFactor.a;
                if (Flags.x > 0.5) a *= BaseColorTex.Sample(MatSampler, uv).a;
                if (a < EmissiveFactorCutoff.a) discard;
            }
            float3 emissive = max(EmissiveFactorCutoff.rgb, 0.0);
            if (Flags2.x > 0.5) emissive *= ToLinear(EmissiveTex.Sample(MatSampler, uv).rgb);
            emissive *= max(EffEmissiveBoost(), 0.0);
            float3 display = ApplyGrade(emissive);
            if (shadingMode > 1)
            {
                float emissionIntensity = max(EffAnimeParams12().w, 0.0);
                if (emissionIntensity > 0.0001)
                {
                    float3 baseColor = BaseColorFactor.rgb;
                    if (Flags.x > 0.5) baseColor *= ToLinear(BaseColorTex.Sample(MatSampler, uv).rgb);
                    baseColor *= max(MapParams2.x, 0.0) * ToLinear(max(BaseColorTint.rgb, 0.0)) * i.Color.rgb;
                    display += baseColor * max(EffAnimeParams1().y, 0.0) * EffAnimeEmissiveColor().rgb * emissionIntensity;
                }
            }
            return float4(display, 1.0);
        }

        float4 WirePS(VSOut i) : SV_Target
        {
            return float4(WireColor.rgb, saturate(WireColor.a));
        }

        // Onion-skin ghost: flat colour and opacity from the material BaseColorFactor.
        // In silhouette mode only a soft contour stays visible so the model is not covered.
        float4 OnionPS(VSOut i) : SV_Target
        {
            float alpha = saturate(BaseColorFactor.a);
            if (OnionParams.x > 0.5)
            {
                float3 v = normalize(CameraPos.xyz - i.WorldPos);
                float ndv = abs(dot(normalize(i.Normal), v));
                float rim = saturate(1.0 - ndv);
                float contour = pow(rim, 2.2);
                if (contour < 0.04) discard;
                alpha *= saturate(contour * 1.8);
            }
            return float4(BaseColorFactor.rgb, alpha);
        }
        """;

    // ------------------------------------------------------------------ Face orientation overlay (blue = front, red = back)

    public const string FaceOrientationHlsl = SceneUniformHlsl + """

        struct VSInput
        {
            float3 Pos : POSITION;
            float3 Nrm : NORMAL;
            float2 UV : TEXCOORD0;
            float4 Col : COLOR;
        };

        struct VSOut
        {
            float4 Pos : SV_Position;
        };

        VSOut VS(VSInput i)
        {
            VSOut o;
            o.Pos = mul(float4(i.Pos, 1.0), ViewProj);
            return o;
        }

        float4 PS(VSOut i, bool isFront : SV_IsFrontFace) : SV_Target
        {
            float3 front = float3(0.10, 0.36, 0.95);
            float3 back = float3(0.95, 0.16, 0.20);
            return float4(isFront ? front : back, 1.0);
        }
        """;

    // ------------------------------------------------------------------ Anime outlines (inverted hull)

    public const string OutlineHlsl = SceneUniformHlsl + """

        cbuffer MaterialCB : register(b1)
        {
            float4 BaseColorFactor;
            float4 EmissiveFactorCutoff;
            float4 Params;
            float4 Flags;
            float4 Flags2;
            float4 ToonColorParams;
            float4 ToonParams;
            float4 ToonRimColor;
            float4 ShadingOverride;
            float4 MapParams;
            float4 MapParams2;
            float4 BaseColorTint;
            float4 EffTweaks1; // x toon cutoff, y softness, z shadow, w rim
            float4 EffTweaks2; // x anime highlight, y rim power, z rim lighting mix, w light color mix
            float4 EffTweaks3; // x outline width, y emissive boost, z shadow strength, w normal strength
            float4 EffTweaks4; // x specular scale, y highlight size, z highlight sharpness
            float4 MatRimColor;
            float4 MatShadeColor;
            float4 MatHighlightColor;
            float4 MatOutlineColor;
            float4 MapParams3;
        };

        struct VSInput
        {
            float3 Pos : POSITION;
            float3 Nrm : NORMAL;
            float2 UV : TEXCOORD0;
            float4 Col : COLOR;
        };

        struct OutlineVSOut
        {
            float4 Pos : SV_Position;
            float3 WorldPos : TEXCOORD0;
            float3 Normal : TEXCOORD1;
        };

        OutlineVSOut OutlineVS(VSInput i)
        {
            OutlineVSOut o;
            float outlineWidth = max(EffTweaks3.x, 0.0);
            float3 n = normalize(i.Nrm);
            // View-angle outline: thicker on silhouettes, thinner on surfaces facing the camera.
            float3 v = normalize(CameraPos.xyz - i.Pos);
            float facing = saturate(abs(dot(n, v)));
            float angleScale = lerp(1.35, 0.72, facing);
            // Per-material outline scale (map override, 1 by default).
            float materialScale = max(MapParams2.w, 0.0);
            float3 p = i.Pos + n * (ShadingParams.y * outlineWidth * angleScale * materialScale);
            o.Pos = mul(float4(p, 1.0), ViewProj);
            o.WorldPos = p;
            o.Normal = n;
            return o;
        }

        float4 OutlinePS(OutlineVSOut i) : SV_Target
        {
            // Keep only the expanded back faces: front faces point toward the camera.
            float3 n = normalize(i.Normal);
            float3 v = normalize(CameraPos.xyz - i.WorldPos);
            if (dot(n, v) > 0.0) discard;
            return float4(MatOutlineColor.rgb, 1.0);
        }
        """;

    // ------------------------------------------------------------------ Shadows

    public const string ShadowHlsl = SceneUniformHlsl + """

        struct VSInput
        {
            float3 Pos : POSITION;
            float3 Nrm : NORMAL;
            float2 UV : TEXCOORD0;
            float4 Col : COLOR;
        };

        float4 ShadowVS(VSInput i) : SV_Position
        {
            return mul(float4(i.Pos, 1.0), LightViewProj);
        }

        float4 ShadowPS() : SV_Target
        {
            return float4(0.0, 0.0, 0.0, 1.0);
        }
        """;

    // ------------------------------------------------------------------ Background

    public const string BackgroundHlsl = SceneUniformHlsl + """

        Texture2D EnvTex : register(t0);
        SamplerState EnvSampler : register(s0);
        Texture2D BgImageTex : register(t1);
        SamplerState BgImageSampler : register(s1);

        struct VSOut
        {
            float4 Pos : SV_Position;
            float2 UV : TEXCOORD0;
        };

        VSOut VS(uint vertexId : SV_VertexID)
        {
            VSOut o;
            float2 p = float2((vertexId << 1) & 2, vertexId & 2);
            o.UV = p;
            o.Pos = float4(p.x * 2.0 - 1.0, 1.0 - p.y * 2.0, 1.0, 1.0);
            return o;
        }

        #define PI 3.14159265359

        float3 ToSrgb(float3 c)
        {
            c = saturate(c);
            float3 lo = c * 12.92;
            float3 hi = 1.055 * pow(c, 1.0 / 2.4) - 0.055;
            return lerp(lo, hi, step(0.0031308, c));
        }

        static const float3x3 c_AcesInputMat = {
            { 0.59719, 0.35458, 0.04823 },
            { 0.07600, 0.90834, 0.01566 },
            { 0.02840, 0.13383, 0.83777 }
        };
        static const float3x3 c_AcesOutputMat = {
            {  1.60475, -0.53108, -0.07367 },
            { -0.10208,  1.10813, -0.00605 },
            { -0.00327, -0.07276,  1.07602 }
        };
        float3 AcesRrtAndOdtFit(float3 color)
        {
            const float3 a = color * (color + 0.0245786) - 0.000090537;
            const float3 b = color * (0.983729 * color + 0.4329510) + 0.238081;
            return a / b;
        }
        float3 ACES(float3 color)
        {
            color = mul(c_AcesInputMat, color);
            color = AcesRrtAndOdtFit(color);
            color = mul(c_AcesOutputMat, color);
            return saturate(color);
        }

        static const float3x3 c_AgxInsetMat = {
            { 0.842479062253094,  0.0784335999999992, 0.0792237451477643 },
            { 0.0423282422610123, 0.878468636469772,  0.0791661274605434 },
            { 0.0423756549057051, 0.0784336,          0.879142973793104  }
        };
        static const float3x3 c_AgxOutsetMat = {
            {  1.19687900512017,   -0.0980208811401368, -0.0990297440797205 },
            { -0.0528968517574562,  1.15190312990417,   -0.0989611768448433 },
            { -0.0529716355144438, -0.0980434501171241,  1.15107367264116   }
        };
        float3 AgxDefaultContrastApprox(float3 x)
        {
            const float3 x2 = x * x;
            const float3 x4 = x2 * x2;
            return 15.5 * x4 * x2 - 40.14 * x4 * x + 31.96 * x4 - 6.868 * x2 * x + 0.4298 * x2 + 0.1191 * x - 0.00232;
        }
        float3 AgX(float3 color)
        {
            const float minEv = -12.47393;
            const float maxEv = 4.026069;
            color = mul(c_AgxInsetMat, color);
            color = clamp(log2(max(color, 1e-10)), minEv, maxEv);
            color = (color - minEv) / (maxEv - minEv);
            color = saturate(AgxDefaultContrastApprox(color));
            color = mul(c_AgxOutsetMat, color);
            return pow(saturate(color), 2.2);
        }

        float3 Reinhard(float3 color)
        {
            float luminance = max(dot(color, float3(0.2126, 0.7152, 0.0722)), 0.0);
            float scale = (1.0 + luminance / 16.0) / (1.0 + luminance);
            return color * scale;
        }

        float3 NeutralTonemap(float3 color)
        {
            const float startCompression = 0.8 - 0.04;
            const float desaturation = 0.15;
            float x = min(color.r, min(color.g, color.b));
            float offset = x < 0.08 ? x - 6.25 * x * x : 0.04;
            color -= offset;
            float peak = max(color.r, max(color.g, color.b));
            if (peak < startCompression) return color;
            float d = 1.0 - startCompression;
            float newPeak = 1.0 - d * d / (peak + d - startCompression);
            color *= newPeak / peak;
            float g = 1.0 - 1.0 / (desaturation * (peak - newPeak) + 1.0);
            return lerp(color, float3(newPeak, newPeak, newPeak), g);
        }

        float3 ApplyGrade(float3 linearColor)
        {
            float exposure = max(Adjustments.x, 0.01);
            float3 c = max(linearColor, 0.0) * exposure;
            int mode = (int)(Adjustments.y + 0.5);
            if (mode == 1) c = Reinhard(c);
            else if (mode == 2) c = NeutralTonemap(c);
            else if (mode == 3) c = AgX(c);
            else c = ACES(c);
            c = ToSrgb(c);
            float luma = dot(c, float3(0.2126, 0.7152, 0.0722));
            c = lerp(float3(luma, luma, luma), c, max(Adjustments.w, 0.0));
            return saturate((c - 0.5) * max(Adjustments.z, 0.01) + 0.5);
        }

        float4 PS(VSOut i) : SV_Target
        {
            float v = smoothstep(0.35, 1.05, length((i.UV - 0.5) * float2(1.05, 1.0)));
            if (BackgroundImageParams.x > 0.5)
            {
                // Custom background image, scaled to cover the viewport without stretching.
                float imgAspect = max(BackgroundImageParams.y, 0.0001);
                float viewAspect = max(BackgroundImageParams.z, 0.0001);
                float2 uv = i.UV;
                if (imgAspect > viewAspect) uv.x = (uv.x - 0.5) * (viewAspect / imgAspect) + 0.5;
                else uv.y = (uv.y - 0.5) * (imgAspect / viewAspect) + 0.5;
                float3 img = BgImageTex.Sample(BgImageSampler, saturate(uv)).rgb;
                img *= 1.0 - 0.18 * v;
                return float4(img, 1.0);
            }
            float t = saturate(i.UV.y);
            float3 c = lerp(BackgroundTop.rgb, BackgroundBottom.rgb, t);
            float2 d = i.UV - float2(0.5, 0.42);
            c += BackgroundTop.rgb * 0.16 * exp(-dot(d, d) * 2.6);
            c *= 1.0 - 0.22 * v;
            float envBgMix = saturate(EnvironmentParams.w);
            if (EnvironmentParams.x > 0.5 && envBgMix > 0.0001)
            {
                // The HDR sky is optional: it blends over the plain background with the visibility slider.
                float2 ndc = float2(i.UV.x * 2.0 - 1.0, 1.0 - i.UV.y * 2.0);
                float3 dir = normalize(CameraForward.xyz + CameraRight.xyz * (ndc.x * CameraRight.w) + CameraUp.xyz * (ndc.y * CameraUp.w));
                float rot = EnvironmentParams.y;
                float cs = cos(rot), sn = sin(rot);
                dir.xz = float2(dir.x * cs - dir.z * sn, dir.x * sn + dir.z * cs);
                float u = atan2(dir.x, dir.z) / (2.0 * PI) + 0.5;
                float w = acos(clamp(dir.y, -1.0, 1.0)) / PI;
                float3 env = EnvTex.Sample(EnvSampler, float2(u, w)).rgb;
                env *= max(EnvironmentParams.z, 0.0);
                float3 envOut = ApplyGrade(env) * (1.0 - 0.16 * v);
                c = lerp(c, envOut, envBgMix);
            }
            return float4(c, 1.0);
        }
        """;

    // ------------------------------------------------------------------ Post-processing

    public const string PostHlsl = SceneUniformHlsl + """

        Texture2D PostTex : register(t0);
        SamplerState PostSampler : register(s0);
        Texture2D FlareTex : register(t1);

        struct VSOut
        {
            float4 Pos : SV_Position;
            float2 UV : TEXCOORD0;
        };

        VSOut VS(uint vertexId : SV_VertexID)
        {
            VSOut o;
            float2 p = float2((vertexId << 1) & 2, vertexId & 2);
            o.UV = p;
            o.Pos = float4(p.x * 2.0 - 1.0, 1.0 - p.y * 2.0, 1.0, 1.0);
            return o;
        }

        float Hash12(float2 p)
        {
            float3 p3 = frac(float3(p.xyx) * 0.1031);
            p3 += dot(p3, p3.yzx + 33.33);
            return frac((p3.x + p3.y) * p3.z);
        }

        float4 PS(VSOut i) : SV_Target
        {
            float2 uv = i.UV;
            float2 texel = PostParams2.zw;

            // Chromatic aberration: split the red and blue channels radially.
            float3 c;
            float ca = PostParams.w;
            if (ca > 0.00001)
            {
                float2 dir = uv - 0.5;
                float3 cr = PostTex.Sample(PostSampler, uv - dir * ca).rgb;
                float3 cg = PostTex.Sample(PostSampler, uv).rgb;
                float3 cb = PostTex.Sample(PostSampler, uv + dir * ca).rgb;
                c = float3(cr.r, cg.g, cb.b);
            }
            else
            {
                c = PostTex.Sample(PostSampler, uv).rgb;
            }

            // Sharpen: unsharp mask from four neighbours.
            if (PostParams2.y > 0.001)
            {
                float3 blur = (PostTex.Sample(PostSampler, uv + float2(texel.x, 0)).rgb
                             + PostTex.Sample(PostSampler, uv - float2(texel.x, 0)).rgb
                             + PostTex.Sample(PostSampler, uv + float2(0, texel.y)).rgb
                             + PostTex.Sample(PostSampler, uv - float2(0, texel.y)).rgb) * 0.25;
                c = saturate(c + (c - blur) * PostParams2.y);
            }

            // Bloom: blur the areas brighter than the threshold with a small gaussian kernel.
            float bloom = PostParams.x;
            if (bloom > 0.001)
            {
                float threshold = max(PostParams.y, 0.001);
                float3 sum = float3(0.0, 0.0, 0.0);
                float wsum = 0.0;
                for (int ix = -2; ix <= 2; ix++)
                {
                    for (int iy = -2; iy <= 2; iy++)
                    {
                        float2 o = float2(ix, iy);
                        float falloff = exp(-dot(o, o) * 0.35);
                        // Two rings: a tight glow and a wider halo so emission blooms into the scene.
                        for (int ring = 0; ring < 2; ring++)
                        {
                            float radius = ring == 0 ? 2.0 : 5.5;
                            float ringWeight = ring == 0 ? 1.0 : 0.75;
                            // Bloom source is the emissive pass (only lights and emissive meshes
                            // emit there), so the threshold filters real emitters and not the whole scene.
                            float3 s = FlareTex.Sample(PostSampler, uv + o * texel * radius).rgb;
                            float br = max(s.r, max(s.g, s.b));
                            float k = saturate((br - threshold) / max(1.0 - threshold, 0.001));
                            float w = falloff * ringWeight;
                            sum += s * k * w;
                            wsum += w;
                        }
                    }
                }
                c += (sum / max(wsum, 0.0001)) * bloom * 1.6;
            }

            // Vignette.
            float vig = PostParams.z;
            if (vig > 0.001)
            {
                float2 d = (uv - 0.5) * float2(1.15, 1.0);
                float v = smoothstep(0.35, 0.95, length(d));
                c *= 1.0 - vig * v;
            }

            // Film grain.
            float grain = PostParams2.x;
            if (grain > 0.001)
            {
                float n = Hash12(uv / max(texel, 0.00001)) - 0.5;
                c += n * grain * 0.35;
            }

            return float4(saturate(c), 1.0);
        }
        """;

    // ------------------------------------------------------------------ Unlit lines / overlays

    public const string OverlayHlsl = SceneUniformHlsl + """

        struct VSInput
        {
            float3 Pos : POSITION;
            float4 Col : COLOR;
        };

        struct VSOut
        {
            float4 Pos : SV_Position;
            float4 Col : COLOR0;
        };

        VSOut VS(VSInput i)
        {
            VSOut o;
            o.Pos = mul(float4(i.Pos, 1.0), ViewProj);
        #ifdef CHOWME_FLIP_CLIP_Y
            // Vulkan view-gizmo variant: the indicator construction expects clip-space Y up.
            o.Pos.y = -o.Pos.y;
        #endif
            o.Col = i.Col;
            return o;
        }

        float4 PS(VSOut i) : SV_Target
        {
            return i.Col;
        }
        """;

    // HLSL sources compiled at runtime by the Direct3D 11 backend. They mirror the
    // exact fragments the compile script turns into SPIR-V includes/variants.
    public static string SharedPassesHlsl => SceneUniformHlsl + MaterialCommonHlsl + PostPassesHlsl;
    public static string PbrVariantHlsl => "#define CHOWME_PBR\n" + SceneUniformHlsl + MaterialCommonHlsl + PSHlsl;
    public static string ToonVariantHlsl => "#define CHOWME_TOON\n" + SceneUniformHlsl + MaterialCommonHlsl + PSHlsl;
    public static string AnimeVariantHlsl => "#define CHOWME_ANIME\n" + SceneUniformHlsl + MaterialCommonHlsl + PSHlsl;
}
