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
            float4 EnvironmentParams; // x has environment, y rotation radians, z intensity
            float4 ShadingParams;     // x shading mode (0 PBR, 1 Toon, 2 Anime), y outline width, z environment max mip level
            float4 ToonTweaks;        // x light cutoff shift, y softness (0..1), z shadow brightness, w rim strength
            float4 OutlineColor;      // rgb outline color
            float4 ShaderTweaks2;     // x anime highlight, y unused, z normal strength, w specular scale
            float4 ToonShadeColor;    // rgb toon/anime shade tint
            float4 PostParams;        // x bloom intensity, y bloom threshold, z vignette, w chromatic aberration
            float4 PostParams2;       // x grain, y sharpen, z 1/width, w 1/height
            float4 ToonTweaks2;       // x rim fresnel power, y rim lighting mix, z highlight size, w highlight sharpness
            float4 StyledRimColor;    // rgb stylized rim color
            float4 ToonHighlightColor;// rgb anime highlight color
            float4 ToonTweaks3;       // x light color mix, y emissive boost
            float4 WireColor;         // rgb wireframe color
            float4 BackgroundImageParams; // x has custom background image, y image aspect, z view aspect, w unused
        };
        """;

    // ------------------------------------------------------------------ PBR

    public const string PbrHlsl = SceneUniformHlsl + """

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
            float4 ObjTweaks1;      // x toon cutoff, y softness, z shadow, w rim
            float4 ObjTweaks2;      // x anime highlight, y rim power, z rim lighting mix, w light color mix
            float4 ObjTweaks3;      // x outline width, y emissive boost, z shadow strength, w normal strength
            float4 ObjTweaks4;      // x specular scale, y highlight size, z highlight sharpness, w 1 when override active
            float4 ObjRimColor;     // rgb stylized rim color
            float4 ObjShadeColor;   // rgb shade tint
            float4 ObjHighlightColor; // rgb anime highlight color
            float4 ObjOutlineColor; // rgb outline color
        };

        Texture2D BaseColorTex : register(t0);
        Texture2D NormalTex : register(t1);
        Texture2D MetalRoughTex : register(t2);
        Texture2D OcclusionTex : register(t3);
        Texture2D EmissiveTex : register(t4);
        Texture2D ShadowMap : register(t5);
        Texture2D EnvTex : register(t6);
        SamplerState MatSampler : register(s0);
        SamplerState ShadowSampler : register(s1);
        SamplerState EnvSampler : register(s2);

        // Per-object shader override: when ObjTweaks4.w is 1 the object ignores the global shader values.
        bool ObjOverride() { return ObjTweaks4.w > 0.5; }
        float EffShadowStrength() { return ObjOverride() ? ObjTweaks3.z : ShadowParams.w; }
        float EffNormalStrength() { return ObjOverride() ? ObjTweaks3.w : ShaderTweaks2.z; }
        float EffSpecularScale() { return ObjOverride() ? ObjTweaks4.x : ShaderTweaks2.w; }
        float EffToonCutoff() { return ObjOverride() ? ObjTweaks1.x : ToonTweaks.x; }
        float EffToonSoftness() { return ObjOverride() ? ObjTweaks1.y : ToonTweaks.y; }
        float EffToonShadow() { return ObjOverride() ? ObjTweaks1.z : ToonTweaks.z; }
        float EffToonRim() { return ObjOverride() ? ObjTweaks1.w : ToonTweaks.w; }
        float EffToonHighlight() { return ObjOverride() ? ObjTweaks2.x : ShaderTweaks2.x; }
        float EffToonRimPower() { return ObjOverride() ? ObjTweaks2.y : ToonTweaks2.x; }
        float EffToonRimMix() { return ObjOverride() ? ObjTweaks2.z : ToonTweaks2.y; }
        float EffToonLightMix() { return ObjOverride() ? ObjTweaks2.w : ToonTweaks3.x; }
        float EffEmissiveBoost() { return ObjOverride() ? ObjTweaks3.y : ToonTweaks3.y; }
        float EffToonHighlightSize() { return ObjOverride() ? ObjTweaks4.y : ToonTweaks2.z; }
        float EffToonHighlightSharp() { return ObjOverride() ? ObjTweaks4.z : ToonTweaks2.w; }
        float3 EffRimColor() { return ObjOverride() ? ObjRimColor.rgb : StyledRimColor.rgb; }
        float3 EffShadeColor() { return ObjOverride() ? ObjShadeColor.rgb : ToonShadeColor.rgb; }
        float3 EffHighlightColor() { return ObjOverride() ? ObjHighlightColor.rgb : ToonHighlightColor.rgb; }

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
        };

        VSOut VSMain(VSInput i)
        {
            VSOut o;
            o.WorldPos = i.Pos;
            o.Pos = mul(float4(i.Pos, 1.0), ViewProj);
            o.Normal = i.Nrm;
            o.UV = i.UV;
            o.Color = i.Col;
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
                    float d = ShadowMap.Sample(ShadowSampler, uv + float2(x, y) * texel * 1.15).r;
                    sum += (refDepth <= d) ? 1.0 : 0.0;
                }
            }
            return lerp(1.0, sum / 9.0, EffShadowStrength());
        }

        // Cel shading used by the Toon and Anime modes: two-tone ramp, tinted shadow and rim light.
        float3 StylizedShade(float3 albedo, float3 N, float3 V, float3 worldPos, float2 uv, float anime)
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
            float fres = pow(saturate(1.0 - saturate(dot(N, V))), max(EffToonRimPower(), 0.1));
            float3 rimTint = lerp(RimColor.rgb, EffRimColor(), anime * 0.9);
            float rimMask = lerp(1.0, lit, saturate(EffToonRimMix()));
            col += rimTint * fres * lerp(0.22, 0.50, anime) * max(EffToonRim(), 0.0) * rimMask;
            if (anime > 0.5)
            {
                // Anime specular highlight band: size moves the threshold, sharpness controls the tightness.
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
            return col;
        }

        float4 PSMain(VSOut i) : SV_Target
        {
            int mapFlags = (int)(MapParams.w + 0.5);
            float4 texBase = float4(1.0, 1.0, 1.0, 1.0);
            if (Flags.x > 0.5)
            {
                texBase = BaseColorTex.Sample(MatSampler, i.UV);
            }

            float4 baseColor = BaseColorFactor;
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

            float3 V = normalize(CameraPos.xyz - i.WorldPos);
            float3 N = normalize(i.Normal);
            bool doubleSided = Flags2.y > 0.5;
            if (doubleSided && dot(N, V) < 0.0) N = -N;

            if (Flags.y > 0.5)
            {
                float3 tn = NormalTex.Sample(MatSampler, i.UV).xyz * 2.0 - 1.0;
                if (MapParams2.z < 0.0) tn.y = -tn.y;
                float normalScale = Params.z * max(EffNormalStrength(), 0.0) * max(MapParams2.y, 0.0);
                tn.xy *= normalScale;
                tn = normalize(tn);

                float3 dp1 = ddx(i.WorldPos);
                float3 dp2 = ddy(i.WorldPos);
                float2 duv1 = ddx(i.UV);
                float2 duv2 = ddy(i.UV);
                float3 dp2perp = cross(dp2, N);
                float3 dp1perp = cross(N, dp1);
                float3 T = dp2perp * duv1.x + dp1perp * duv2.x;
                float3 B = dp2perp * duv1.y + dp1perp * duv2.y;
                float invmax = rsqrt(max(dot(T, T), dot(B, B)) + 1e-12);
                T *= invmax;
                B *= invmax;
                N = normalize(tn.x * T + tn.y * B + tn.z * N);
                if (doubleSided && dot(N, V) < 0.0) N = -N;
            }

            // Per-object shading override (Model tab) or the global shading mode (Scene tab).
            int shadingMode = (int)((ShadingOverride.y > 0.5 ? ShadingOverride.x : ShadingParams.x) + 0.5);
            if (shadingMode > 0)
            {
                float3 stylized = StylizedShade(baseColor.rgb, N, V, i.WorldPos, i.UV, shadingMode > 1 ? 1.0 : 0.0);
                return float4(ApplyGrade(stylized), alpha);
            }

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
                if (Flags2.x > 0.5) toonEmissive *= ToLinear(EmissiveTex.Sample(MatSampler, i.UV).rgb);
                toonColor += toonEmissive;
                return float4(ApplyGrade(toonColor), alpha);
            }

            float4 mrSample = float4(1.0, 1.0, 1.0, 1.0);
            if (Flags.z > 0.5)
            {
                mrSample = MetalRoughTex.Sample(MatSampler, i.UV);
            }
            // Multipliers scale the material factors/maps too, even without a custom map.
            float roughness = clamp(Params.y * mrSample.g * max(MapParams.z, 0.0), 0.045, 1.0);
            float metallic = saturate(Params.x * mrSample.b * max(MapParams.y, 0.0));

            if ((mapFlags & 4) != 0)
            {
                // Custom roughness map: packed G already stores roughness (smoothness maps are inverted on load).
                roughness = clamp(mrSample.g * max(MapParams.z, 0.0), 0.045, 1.0);
            }
            if ((mapFlags & 2) != 0)
            {
                metallic = saturate(mrSample.b * max(MapParams.y, 0.0));
            }

            float occlusion = 1.0;
            if (Flags.w > 0.5)
            {
                float aoSample = OcclusionTex.Sample(MatSampler, i.UV).r;
                if ((mapFlags & 1) != 0) occlusion = aoSample;
                else occlusion = lerp(1.0, aoSample, Params.w);
            }
            occlusion = saturate(occlusion * max(MapParams.x, 0.0));

            float3 albedo = baseColor.rgb;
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

            // Emissive
            float3 emissive = EmissiveFactorCutoff.rgb;
            if (Flags2.x > 0.5)
            {
                emissive *= ToLinear(EmissiveTex.Sample(MatSampler, i.UV).rgb);
            }
            color += emissive;

            return float4(ApplyGrade(color), alpha);
        }

        float4 WirePS(VSOut i) : SV_Target
        {
            return float4(WireColor.rgb, saturate(WireColor.a));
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
            float4 ObjTweaks1;
            float4 ObjTweaks2;
            float4 ObjTweaks3; // x outline width, y emissive boost, z shadow strength, w normal strength
            float4 ObjTweaks4; // x specular scale, y highlight size, z highlight sharpness, w 1 when override active
            float4 ObjRimColor;
            float4 ObjShadeColor;
            float4 ObjHighlightColor;
            float4 ObjOutlineColor;
        };

        struct VSInput
        {
            float3 Pos : POSITION;
            float3 Nrm : NORMAL;
            float2 UV : TEXCOORD0;
            float4 Col : COLOR;
        };

        float4 OutlineVS(VSInput i) : SV_Position
        {
            bool objOverride = ObjTweaks4.w > 0.5;
            float outlineWidth = max(objOverride ? ObjTweaks3.x : ShadingParams.w, 0.0);
            float3 p = i.Pos + normalize(i.Nrm) * (ShadingParams.y * outlineWidth);
            return mul(float4(p, 1.0), ViewProj);
        }

        float4 OutlinePS() : SV_Target
        {
            float3 c = ObjTweaks4.w > 0.5 ? ObjOutlineColor.rgb : OutlineColor.rgb;
            return float4(c, 1.0);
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
            if (EnvironmentParams.x > 0.5)
            {
                // Reconstruct the world-space view ray and sample the equirectangular environment.
                float2 ndc = float2(i.UV.x * 2.0 - 1.0, 1.0 - i.UV.y * 2.0);
                float3 dir = normalize(CameraForward.xyz + CameraRight.xyz * (ndc.x * CameraRight.w) + CameraUp.xyz * (ndc.y * CameraUp.w));
                float rot = EnvironmentParams.y;
                float cs = cos(rot), sn = sin(rot);
                dir.xz = float2(dir.x * cs - dir.z * sn, dir.x * sn + dir.z * cs);
                float u = atan2(dir.x, dir.z) / (2.0 * PI) + 0.5;
                float w = acos(clamp(dir.y, -1.0, 1.0)) / PI;
                float3 env = EnvTex.Sample(EnvSampler, float2(u, w)).rgb;
                env *= max(EnvironmentParams.z, 0.0);
                float3 cOut = ApplyGrade(env);
                cOut *= 1.0 - 0.16 * v;
                return float4(cOut, 1.0);
            }
            float t = saturate(i.UV.y);
            float3 c = lerp(BackgroundTop.rgb, BackgroundBottom.rgb, t);
            float2 d = i.UV - float2(0.5, 0.42);
            c += BackgroundTop.rgb * 0.16 * exp(-dot(d, d) * 2.6);
            c *= 1.0 - 0.22 * v;
            return float4(c, 1.0);
        }
        """;

    // ------------------------------------------------------------------ Post-processing

    public const string PostHlsl = SceneUniformHlsl + """

        Texture2D PostTex : register(t0);
        SamplerState PostSampler : register(s0);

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
                        float3 s = PostTex.Sample(PostSampler, uv + o * texel * 2.5).rgb;
                        float br = max(s.r, max(s.g, s.b));
                        float k = saturate((br - threshold) / max(1.0 - threshold, 0.001));
                        float w = exp(-dot(o, o) * 0.35);
                        sum += s * k * w;
                        wsum += w;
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
            o.Col = i.Col;
            return o;
        }

        float4 PS(VSOut i) : SV_Target
        {
            return i.Col;
        }
        """;
}
