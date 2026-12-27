#ifndef LAMARIO_LIGHTING_INCLUDED
#define LAMARIO_LIGHTING_INCLUDED
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
#include "Assets/Shaders/Include/LamarioCommon.hlsl"

struct LamSurface
{
    float3 color;
    float3 normal;
    float3 flatNormal;      // of the surface itself, without its texture
    float  smoothness;
    float  occlusion;       // of light from the sky
    float  canopy;          // how much of the sky is hidden by leaves, 0..1
    float  crevice;         // 1 = small gaps in the texture also hide the sun
    float3 through;         // light that shines through from behind (leaves)
    float  seep;            // share of the sun that works its way through the crown to this leaf, passed on from leaf to leaf
};

// ---- skylight ------------------------------------------------------------------------------------------------------------
// Under trees the light of the sky comes through gaps, from whichever side they are on. LamarioSkylight.cs followed it through every crown.
TEXTURE3D(_LamSkylight); TEXTURE2D(_LamSkylightGround); float _LamSkylightOn;

// x = share of the whole sky that is seen, yzw = towards the open side
float4 LamSky(float3 p)
{
    if (_LamSkylightOn < 0.5) return float4(0.5, 0.0, 0.75, 0.0);
    float2 uv = p.xz / 2000.0 + 0.5; float h = max(p.y - SAMPLE_TEXTURE2D_LOD(_LamSkylightGround, sampler_LinearClamp, uv, 0).r, 0.0);
    float4 s = SAMPLE_TEXTURE3D_LOD(_LamSkylight, sampler_LinearClamp, float3(uv.x, sqrt(h / 48.0), uv.y), 0);
    return lerp(float4(s.x * s.x * 0.5, s.yzw * 2.0 - 1.0), float4(0.5, 0.0, 0.75, 0.0), saturate(h / 12.0 - 4.0));
}

// Light from the sky on a surface that faces n: from the gaps, thrown back by the ground, and a green rest that seeps through the leaves.
float3 LamSkyLight(float4 sky, float3 n)
{
    float whole = 0.5 + 0.5 * n.y, open = clamp(sky.x + dot(sky.yzw, n) * 0.6667, 0.0, 1.0);
    float3 above = SampleSH(normalize(sky.yzw + n * 0.35 + float3(0.0, 0.05, 0.0)));
    // Sunlit grass and leaves all round throw warm green light back up into the shade.
    above += _MainLightColor.rgb * saturate(_MainLightPosition.y) * float3(0.052, 0.050, 0.018) * (1.0 - 0.6 * n.y);
    // While the sun is low the open sky does more of the lighting than people remember: shade out of doors is never black.
    above *= lerp(1.0, lerp(1.12, 1.0, saturate(_MainLightPosition.y * 1.4)), smoothstep(0.25, 0.46, sky.x));
    return above * open + SampleSH(float3(0, -1, 0)) * (1.0 - whole) * min(sky.x * 2.0, 1.0) 
        // Sun and sky that struck the leaves overhead and were passed on from leaf to leaf: mostly yellow-green gets through.
        + (SampleSH(float3(0, 1, 0)) + _MainLightColor.rgb * saturate(_MainLightPosition.y) * 0.32) * saturate(whole * 0.8 + 0.2 - open) * float3(0.150, 0.160, 0.066);
}

// ---- sunlight ------------------------------------------------------------------------------------------------------------
// The sun is a disc half a degree wide, so a shadow is sharp next to the thing that casts it and soft further away: a stem
// draws a line, a leaf 15 m up only a dim round spot. The distance to the caster is read from the shadow map (blocker
// search), then the shadow is averaged over the width the sun's disc has at that distance. The sample pattern is fixed, so nothing flickers.

float LamCascadeShadow(int c, float3 p, float3 n, float3 L)
{
    float4x4 m = _MainLightWorldToShadow[c];
    float3 s = mul(m, float4(p, 1.0)).xyz;
    float2 perMetre = float2(length(m[0].xyz), length(m[1].xyz));      // shadow map uv per metre
    float depth = dot(m[2].xyz, L);                                    // shadow map depth per metre towards the sun
    if (s.z <= 0.0 || s.z >= 1.0) return 1.0;

    // Depth of the surface itself around the point, so that a wide filter does not make a slope shade itself.
    float3 U = m[0].xyz / perMetre.x, W = m[1].xyz / perMetre.y;
    float nl = dot(n, L);
    float2 tilt = -float2(dot(n, U), dot(n, W)) / (nl < 0.0 ? min(nl, -0.3) : max(nl, 0.3));
    tilt = clamp(tilt, -2.0, 2.0);
    float texel = _MainLightShadowmapSize.x / perMetre.x;              // metres
    float margin = depth * (0.006 + texel * 0.6);

    // 1. how far away is what stands before the sun?
    const float widest = 0.10;                                         // metres: the blur 21 m below a branch
    float found = 0.0, sum = 0.0;
    [unroll] for (int i = 0; i < 14; i++)
    {
        float r = sqrt((i + 0.5) / 14.0), a = i * 2.3999632;
        float2 o = float2(cos(a), sin(a)) * r * max(widest, texel);
        float z = SAMPLE_TEXTURE2D_LOD(_MainLightShadowmapTexture, sampler_PointClamp, s.xy + o * perMetre, 0).r;
        float here = s.z + dot(o, tilt) * depth;
        float gap = (z - here) / depth;
        #if UNITY_REVERSED_Z
        bool before = z > here + margin;
        bool beyond = z > 0.9999;                                      // casters outside the map are flattened onto its edge
        #else
        bool before = z < here + margin;
        bool beyond = z < 0.0001;
        #endif
        if (before) { found += 1.0; sum += beyond ? max(gap, 14.0) : gap; }
    }
    if (found < 0.5) return 1.0;
    float radius = clamp(sum / found * 0.00465, texel * 0.9, max(widest, texel * 1.1));

    // 2. average over that width
    float light = 0.0;
    [unroll] for (int k = 0; k < 26; k++)
    {
        float r = sqrt((k + 0.5) / 26.0), a = k * 2.3999632 + 0.7;
        float2 o = float2(cos(a), sin(a)) * r * radius;
        float here = s.z + dot(o, tilt) * depth + margin;
        light += SAMPLE_TEXTURE2D_SHADOW(_MainLightShadowmapTexture, sampler_LinearClampCompare, float3(s.xy + o * perMetre, here));
    }
    return light / 26.0;
}

float LamSunShadow(float3 p, float3 n, float3 L, float canopy)
{
#if defined(MAIN_LIGHT_CALCULATE_SHADOWS)
    float far01 = GetMainLightShadowFade(p);
    float beyond = lerp(1.0, 0.30, canopy);                            // past the shadow map: woods still shade their own floor
    if (far01 >= 1.0) return beyond;
    float4 centre[4] = { _CascadeShadowSplitSpheres0, _CascadeShadowSplitSpheres1, _CascadeShadowSplitSpheres2, _CascadeShadowSplitSpheres3 };
    int c = 4;
    float room = 0.0, size = 1.0;
    [unroll] for (int i = 3; i >= 0; i--)
    {
        float radius = sqrt(_CascadeShadowSplitSphereRadii[i]);
        float inside = radius - 0.2 - distance(p, centre[i].xyz);
        if (inside > 0.0) { c = i; room = inside; size = radius; }
    }
    if (c > 3) return beyond;
    float light = LamCascadeShadow(c, p, n, L);
    float mix = saturate(1.0 - room / (size * 0.12));                  // hand over to the next map gradually, no visible border
    [branch] if (mix > 0.0 && c < 3) light = lerp(light, LamCascadeShadow(c + 1, p, n, L), mix);
    return lerp(1.0, lerp(light, beyond, far01), _MainLightShadowParams.x);
#else
    return 1.0;
#endif
}

// Nothing outdoors has one colour: every hand's breadth has aged, dried, bleached or grown over differently. Three sizes of patches:
// a stride, a hand, a thumb. Kept gentle: scanned colour is already real colour, and strong noise on top of it read as speckle,
// the commonest sign of a rendered picture. The thumb-sized patches are only seen up close.
float3 LamAged(float3 c, float3 p)
{
    float d = distance(p, _WorldSpaceCameraPos);
    float near = saturate(1.6 - d * 0.32), mid = saturate(2.2 - d * 0.045);
    float2 a = p.xz * 0.47 + p.y * float2(0.31, -0.27), b = p.xz * 2.9 + p.y * float2(1.7, -2.1), e = p.xz * 15.0 + p.y * float2(11.0, -9.0);
    float dry = (LamNoise(a) - 0.5) * 0.55 + (LamNoise(b + 7.0) - 0.5) * 0.40 * mid + (LamNoise(e + 3.0) - 0.5) * 0.30 * near;
    float pale = (LamNoise(a * 1.7 + 19.0) - 0.5) * 0.36 + (LamNoise(b * 1.3 + 31.0) - 0.5) * 0.30 * mid + (LamNoise(e * 0.8 + 13.0) - 0.5) * 0.22 * near;
    c *= exp2(dry * float3(0.30, 0.05, -0.38) + pale * 0.55);
    float grey = dot(c, float3(0.2126, 0.7152, 0.0722));
    return max(lerp(grey.xxx, c, 1.0 + 0.12 * dry - 0.10 * pale), 0.0);
}

float3 LamShade(LamSurface s, float3 positionWS, float4 positionCS)
{
    float3 before = s.color; s.color = min(LamAged(s.color, positionWS), 0.92); s.through *= clamp(s.color / max(before, 1e-3), 0.3, 2.5);
    InputData inputData = (InputData)0;
    inputData.positionWS = positionWS;
    inputData.normalWS = s.normal;
    inputData.viewDirectionWS = GetWorldSpaceNormalizeViewDir(positionWS);
    inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(positionCS);
    inputData.shadowMask = half4(1, 1, 1, 1);

    SurfaceData m = (SurfaceData)0;
    m.albedo = s.color;
    m.specular = 0.04;
    m.smoothness = s.smoothness;
    m.occlusion = s.occlusion;
    m.normalTS = half3(0, 0, 1);
    m.alpha = 1.0;
    BRDFData brdf;
    InitializeBRDFData(m, brdf);
    AmbientOcclusionFactor ao = CreateAmbientOcclusionFactor(inputData, m);
    // The screen-space effect can reach pure black in a corner. Outdoors light always bounces in from somewhere, but far less than
    // the old floor allowed: photographs of woods keep deep, nearly black pockets under roots, stones and inside crowns.
    ao.indirectAmbientOcclusion = max(ao.indirectAmbientOcclusion, 0.22 * s.occlusion);
    ao.directAmbientOcclusion = max(ao.directAmbientOcclusion, 0.72);
    float3 V = inputData.viewDirectionWS;

    Light sun = GetMainLight();
    #if defined(_LIGHT_COOKIES)
    sun.color *= SampleMainLightCookie(positionWS);
    #endif
    float3 sunlight = sun.color * sun.distanceAttenuation;
    [branch] if (dot(sunlight, 1.0) > 1e-4) sunlight *= LamSunShadow(positionWS, s.flatNormal, sun.direction, s.canopy);

    float4 sky = LamSky(positionWS + s.flatNormal * 0.6);
    // The shine of the sky needs an open view of it: none reaches the bottom of a gap, little comes through a crown.
    BRDFData sheen = brdf;
    float3 mirror = reflect(-V, s.normal);
    float view = s.occlusion * saturate((sky.x + dot(sky.yzw, mirror)) * 1.3);
    // A film of water reflects like glass: wet bark, leaves and stones shine even where only patches of sky look in.
    view = lerp(view, max(view, 0.75 * saturate(s.occlusion * 1.6)), _LamarioWeatherWetness * smoothstep(0.45, 0.80, s.smoothness));
    sheen.specular *= view;
    sheen.grazingTerm *= view;
    float3 c = GlobalIllumination(sheen, LamSkyLight(sky, s.normal), ao.indirectAmbientOcclusion, positionWS, s.normal, V);

    // Direct sun; a gap between leaves or stones is only lit when the sun stands above it (Chan 2018).
    float nl = saturate(dot(s.normal, sun.direction));
    float gaps = saturate(nl + 2.0 * s.occlusion * s.occlusion - 1.0);
    float open = lerp(1.0, gaps, s.crevice);
    // Against the sun the simple shine model runs wild on matt things (leaves, litter, earth: chalk white). Their own roughness hides most of it.
    float half_ = saturate(dot(sun.direction, SafeNormalize(sun.direction + V)));
    brdf.specular *= lerp(saturate(0.06 + half_ * half_ * 1.3), 1.0, smoothstep(0.35, 0.75, s.smoothness)) * lerp(0.4, 1.0, s.occlusion);
    c += LightingPhysicallyBased(brdf, sunlight * open * ao.directAmbientOcclusion, sun.direction, 1.0, s.normal, V);

    #if defined(_ADDITIONAL_LIGHTS)
    uint pixelLightCount = GetAdditionalLightsCount();
    #if USE_CLUSTER_LIGHT_LOOP
    [loop] for (uint lightIndex = 0; lightIndex < min(URP_FP_DIRECTIONAL_LIGHTS_COUNT, MAX_VISIBLE_LIGHTS); lightIndex++)
    {
        CLUSTER_LIGHT_LOOP_SUBTRACTIVE_LIGHT_CHECK
        c += LightingPhysicallyBased(brdf, GetAdditionalLight(lightIndex, inputData, inputData.shadowMask, ao), s.normal, V);
    }
    #endif
    LIGHT_LOOP_BEGIN(pixelLightCount)
        c += LightingPhysicallyBased(brdf, GetAdditionalLight(lightIndex, inputData, inputData.shadowMask, ao), s.normal, V);
    LIGHT_LOOP_END
    #endif

    if (dot(s.through, 1.0) > 0.0)
    {
        float back = saturate(dot(-s.normal, sun.direction) * 0.85 + 0.15);
        float glare = pow(saturate(dot(-V, sun.direction)), 6.0) * 0.55;
        c += s.through * sunlight * (back + glare * (0.3 + back));
        // A crown against the sun is no cardboard: its rim glows, and the glow dies away towards the middle.
        [branch] if (s.seep > 0.004)
        {
            float to = saturate(dot(-V, sun.direction)); float free = saturate((sky.x + dot(sky.yzw, sun.direction) * 0.6667) * 2.2);
            c += (s.through * 0.26 + s.color * float3(0.36, 0.42, 0.19)) * sun.color * sun.distanceAttenuation * s.seep * lerp(0.30, 1.0, free) * (0.16 + 0.50 * to * to + 1.1 * pow(to, 12.0)) * lerp(0.55, 1.0, back);
        }
        c += s.through * (LamSkyLight(sky, -s.normal) + LamSkyLight(sky, normalize(sky.yzw + 1e-3))) * s.occlusion * 0.75;
    }
    return LamHaze(c, positionWS);
}
#endif
