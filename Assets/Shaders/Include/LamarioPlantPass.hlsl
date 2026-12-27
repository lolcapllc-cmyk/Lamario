// One vertex and surface function for every pass of Lamario/Plant.
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Assets/Shaders/Include/LamarioLighting.hlsl"
#include "Assets/Shaders/Include/LamarioCommon.hlsl"
#if defined(LOD_FADE_CROSSFADE)
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/LODCrossFade.hlsl"
#endif
#if defined(LAM_SHADOW)
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
float3 _LightDirection, _LightPosition;
#endif

TEXTURE2D(_BaseMap);          SAMPLER(sampler_BaseMap);
TEXTURE2D(_BumpMap);          SAMPLER(sampler_BumpMap);
TEXTURE2D(_MetallicGlossMap);
TEXTURE2D(_OcclusionMap);
TEXTURE2D(_TranslucencyMap);
TEXTURE2D(_MossMap);          SAMPLER(sampler_MossMap);

CBUFFER_START(UnityPerMaterial)
    float4 _BaseMap_ST, _BaseColor, _Wind, _Look, _Crown;
    float _Cutoff, _BumpScale, _Smoothness, _OcclusionStrength, _Translucency, _Porosity, _Moss, _SoftNormal, _Cull, _AlphaClip, _AlphaToMask;
CBUFFER_END

struct Attributes
{
    float4 positionOS : POSITION;
    float3 normalOS   : NORMAL;
    float4 tangentOS  : TANGENT;
    float2 uv         : TEXCOORD0;
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

struct Varyings
{
    float4 positionCS : SV_POSITION;
    float2 uv         : TEXCOORD0;
#if !defined(LAM_SHADOW)
    float3 positionWS : TEXCOORD1;
    float3 normalWS   : TEXCOORD2;
    float4 tangentWS  : TEXCOORD3;
    nointerpolation float3 pivotWS : TEXCOORD4;
#endif
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

float3 LamPivot() { return float3(UNITY_MATRIX_M._m03, UNITY_MATRIX_M._m13, UNITY_MATRIX_M._m23); }

#include "Assets/Shaders/Include/LamarioWind.hlsl"

Varyings Vert(Attributes v)
{
    Varyings o = (Varyings)0;
    UNITY_SETUP_INSTANCE_ID(v);
    UNITY_TRANSFER_INSTANCE_ID(v, o);
    float3 p = TransformObjectToWorld(v.positionOS.xyz);
    float3 n = TransformObjectToWorldNormal(v.normalOS);
    float3 pivot = LamPivot();
    if (_Wind.x + _Wind.y + _Wind.z > 0.0)
    {
        float free = LamFree(mul(_TreeFromPart, float4(v.positionOS.xyz, 1.0)).xyz, p, pivot);
        float3 blown = p + LamWindOffset(p, n, pivot, _Time.y, free);
        // Grass, ferns and shrubs give way to whoever walks through them; of a tree only the leaves within reach.
        p = _Wind.x > 0.0 ? blown + LamBrush(p, pivot) * saturate(free * 1.5) : LamLean(blown, pivot.y, 1.0);
    }
    // A bunch of leaves straight out of a bare trunk belongs to a twig nobody sees: it is left out.
    if (_Crown.y > 0.0 && _Look.z >= 0.0 && p.y - pivot.y < _Crown.x + _Crown.z * 0.2 && distance(p.xz, pivot.xz) < min(1.0 + 0.13 * (p.y - pivot.y), _Crown.y * 0.36) * saturate(2.0 - distance(pivot.xz, _WorldSpaceCameraPos.xz) * 0.08)) { o.positionCS = asfloat(0x7fc00000).xxxx; return o; }
    o.uv = v.uv * _BaseMap_ST.xy + _BaseMap_ST.zw;
#if defined(LAM_SHADOW)
    #if defined(_CASTING_PUNCTUAL_LIGHT_SHADOW)
    float3 l = normalize(_LightPosition - p);
    #else
    float3 l = _LightDirection;
    #endif
    o.positionCS = ApplyShadowClamping(TransformWorldToHClip(ApplyShadowBias(p, _AlphaClip > 0.5 ? l : n, l)));
#else
    o.positionCS = TransformWorldToHClip(p);
    o.positionWS = p;
    o.normalWS = n;
    o.tangentWS = float4(TransformObjectToWorldDir(v.tangentOS.xyz), v.tangentOS.w * GetOddNegativeScale());
    o.pivotWS = pivot;
#endif
    return o;
}

// Cut-out edge, one pixel wide: with alpha-to-coverage it becomes a smooth edge instead of a staircase.
float LamCutout(float2 uv)
{
#if defined(_ALPHATEST_ON)
    float a = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uv).a * _BaseColor.a;
    #if defined(LAM_SHADOW)
    clip(a - _Cutoff);
    return 1.0;
    #else
    float edge = saturate((a - _Cutoff) / max(fwidth(a), 0.0001) + 0.5);
    // Needles thinner than a pixel: what is left of the picture is how much of the pixel they cover, so it is shown as thin as that.
    if (_Look.z < 0.0) edge = lerp(edge, saturate((a - 0.08) * 2.5), saturate((CALCULATE_TEXTURE2D_LOD(_BaseMap, sampler_BaseMap, uv) - 0.7) * 0.7));
    // Leaves of a crown likewise: a bough far away is a lace of leaves and gaps, never one big leaf.
    else if (_Crown.y > 0.0) edge = lerp(edge, saturate((a - 0.05) * 3.0), saturate((CALCULATE_TEXTURE2D_LOD(_BaseMap, sampler_BaseMap, uv) - 1.0) * 0.6));
    a = edge;
    clip(a - 0.004);
    return a;
    #endif
#else
    return 1.0;
#endif
}

#if !defined(LAM_SHADOW)
// Some scanned meshes have broken normals or tangents (zero length) where they were cut off; those would come out black.
float3 LamSafe(float3 v, float3 otherwise)
{
    float l = dot(v, v);
    return l > 1e-4 && l < 1e4 ? v * rsqrt(l) : otherwise;
}

float3 LamNormal(Varyings i, bool front)
{
    float3 t = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, i.uv), _BumpScale);
    float3 n = LamSafe(i.normalWS, LamSafe(cross(ddy(i.positionWS), ddx(i.positionWS)), float3(0, 1, 0)));
    if (_AlphaClip > 0.5 && !front) { n = -n; }
    float3 b = cross(n, i.tangentWS.xyz) * i.tangentWS.w;
    float3 r = LamSafe(t.x * i.tangentWS.xyz + t.y * b + t.z * n, n);
    return LamSafe(lerp(r, float3(0, 1, 0), _SoftNormal), n);
}

void LamForward(Varyings i, bool front : SV_IsFrontFace, out float4 color : SV_Target0)
{
    UNITY_SETUP_INSTANCE_ID(i);
    #ifdef LOD_FADE_CROSSFADE
    LODFadeCrossFade(i.positionCS);
    #endif
    float alpha = LamCutout(i.uv);
    float3 p = i.positionWS, pivot = i.pivotWS;
    float3 n = LamNormal(i, front);
    float3 world = LamWorldMap(p.xz);
    float3 c = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv).rgb * _BaseColor.rgb;
    float3 through = SAMPLE_TEXTURE2D(_TranslucencyMap, sampler_BaseMap, i.uv).rgb * _Translucency;
    float smoothness = SAMPLE_TEXTURE2D(_MetallicGlossMap, sampler_BaseMap, i.uv).a * _Smoothness;
    float ao = lerp(1.0, SAMPLE_TEXTURE2D(_OcclusionMap, sampler_BaseMap, i.uv).g, _OcclusionStrength);

    // No two plants are the same green. _Look: x = variation, y = saturation, z = height that shades itself (m), w = brightness
    float r1 = LamHash(floor(pivot.xz * 9.0) + 3.0), r2 = LamHash(floor(pivot.xz * 9.0) + 41.0);
    float dry = saturate(_Look.x * (r2 * 0.75 + (LamFbm(pivot.xz * 0.035) - 0.5) * 1.6));
    float3 vary = (1.0 + _Look.x * (r1 - 0.5) * 0.7) * lerp(float3(0.80, 0.95, 0.84), float3(1.20, 1.04, 0.68), dry) * _Look.w;
    if (_Crown.y > 0.0 && _AlphaClip > 0.5) vary *= float3(1.03, 1.0, 0.64);      // the scans lean to blue: living leaves send hardly any blue back
    // Leaves of a crown let less and duller light through than a single leaf held to the sun.
    c *= vary; through *= vary * float3(0.74, 0.86, 0.80) * (_Crown.y > 0.0 && _Look.z >= 0.0 ? float3(0.80, 0.70, 0.90) : 1.0);
    c = max(lerp(dot(c, float3(0.2126, 0.7152, 0.0722)).xxx, c, _Look.y), 0.0);
    if (_Crown.y > 0.0 && _Look.z >= 0.0)
    {
        // Within one crown no two sprays are the same green either: some hang in the light and have thickened and darkened, some
        // are young and pale, a few have yellowed or browned. Without this a crown is one flat colour, which reads as a card.
        float cl = LamNoise(p.xz * 1.7 + p.y * 1.3 + pivot.xz * 0.37), hue = LamNoise(p.xz * 0.6 - p.y * 0.9 + 17.0);
        c *= lerp(0.80, 1.14, cl) * lerp(float3(1.05, 1.0, 0.88), float3(0.93, 1.0, 1.07), hue);
        float sick = smoothstep(0.78, 0.92, LamNoise(p.xz * 3.1 + p.y * 2.7 + pivot.zx * 0.21 + 5.0));
        c = lerp(c, dot(c, float3(0.30, 0.59, 0.11)) * float3(1.45, 1.10, 0.42), sick * 0.50);
    }

    if (_Moss > 0.0)
    {
        float damp = saturate(world.r * 0.75 + (1.0 - saturate(world.g * 0.06)) * 0.4);
        float nz = LamFbm(p.xz * 2.7 + p.y * 1.9);
        float m = saturate((saturate(n.y) * 1.15 + nz * 1.2 - 1.55 + _Moss * (0.45 + damp * 0.6)) * 4.0) * step(-0.2, world.g);
        float4 mt = SAMPLE_TEXTURE2D(_MossMap, sampler_MossMap, p.xz * 1.4 + p.y * 0.3);
        c = lerp(c, lerp(dot(mt.rgb, float3(0.3, 0.55, 0.15)).xxx, mt.rgb, 0.72) * float3(0.86, 0.96, 0.90) * lerp(0.42, 0.70, nz), m * saturate(mt.a * 1.6));
        smoothness = lerp(smoothness, 0.12, m);
    }

    float above = p.y - pivot.y;
    if (_Wind.x > 0.0 && _AlphaClip < 0.5)
    {
        // The foot of a trunk: rain splashes soil onto it and moss climbs it, so it grows out of the ground instead of standing on it.
        float foot = saturate(1.0 - above / (0.22 + 0.30 * LamNoise(p.xz * 9.0 + p.y * 5.0)));
        // Some scans have no picture at the very foot, only black: soil covers that completely.
        foot = max(foot * 0.75, saturate(1.2 - above * 0.8) * smoothstep(0.030, 0.008, dot(c, float3(0.3, 0.55, 0.15))));
        c = lerp(c, float3(0.135, 0.100, 0.066) * lerp(0.7, 1.25, LamNoise(p.xz * 40.0 + p.y * 31.0)) * clamp(dot(c, float3(0.3, 0.55, 0.15)) * 6.0, 0.6, 1.4), foot * 0.85);
        ao = lerp(ao, max(ao, 0.7) * 0.85, foot);      // no black collar: soil of the litter's colour, lit like the ground beside it
        // Roots spread, so no part of the foot faces the ground.
        float low = saturate(1.6 - above);
        n = normalize(float3(n.x, lerp(n.y, max(n.y, 0.12), low), n.z));
        ao = max(ao, 0.45 * low);
    }
    if (_Look.z > 0.0) ao *= lerp(0.38, 1.0, saturate(above / _Look.z));
    if (_Crown.y > 0.0)
    {
        // Leaves deep inside a crown see little sky. _Crown: x = height of its middle (m), y = its radius (m), z = half height (m)
        float3 q = (p - pivot - float3(0, _Crown.x, 0)) / _Crown.yzy;
        // The sky grid is metres coarse, so it cannot darken the inside of one crown by itself: real crowns are close to black at their heart.
        float deep = smoothstep(0.20, 1.0, length(q));
        ao *= lerp(_LamSkylightOn > 0.5 ? 0.52 : 0.38, 1.0, deep) * (_LamSkylightOn > 0.5 ? 1.0 : lerp(0.75, 1.0, saturate(q.y * 0.5 + 0.5)));
    }
    if (_LamSkylightOn < 0.5) ao *= lerp(1.0, 0.78, world.r * saturate(1.0 - above * 0.12));

    float wet = _LamarioWeatherWetness * saturate(0.35 + n.y * 0.65) * lerp(1.0, 0.7, world.r);
    float bank = world.g < 3.0 ? 1.0 - smoothstep(world.b + 0.03, world.b + 0.16 + LamNoise(p.xz * 3.1) * 0.10, p.y) : 0.0;
    bank *= 1.0 - _AlphaClip;
    c = lerp(c, c * float3(0.72, 0.78, 0.58), bank * _Porosity);
    LamWet(c, smoothness, saturate(max(wet, bank)), _Porosity);

    LamSurface s = (LamSurface)0;
    s.color = c;
    s.normal = n;
    s.flatNormal = LamSafe(i.normalWS, n);
    s.canopy = world.r * saturate(1.15 - above * 0.09);
    s.crevice = 0.0;
    s.smoothness = LamStableSmoothness(smoothness, n);
    s.occlusion = ao;
    s.through = through * (_Look.z < 0.0 ? 1.0 : 1.7);
    if (_AlphaClip > 0.5 && _Crown.y > 0.0)
    {
        // How many metres of leaves stand between this one and the sun: the way out of an egg-shaped crown. Its outline is uneven.
        float3 L = _MainLightPosition.xyz, q = (p - pivot - float3(0, _Crown.x, 0)) / _Crown.yzy, d = L / _Crown.yzy;
        float A = dot(d, d), B = dot(q, d), C = dot(q, q) - 1.0, D = B * B - A * C;
        float way = D <= 0.0 ? 0.0 : max((-B + sqrt(D)) / A, 0.0);
        s.seep = exp(-way * (_Look.z < 0.0 ? 0.95 : 0.55) * lerp(0.45, 1.6, LamNoise(p.xz * 1.7 + p.y * 1.3))) * saturate(L.y * 10.0 + 0.2) * (_Look.z < 0.0 ? 1.9 : 1.0);
    }
    color = float4(LamShade(s, p, i.positionCS), alpha);
}

void LamDepthNormals(Varyings i, bool front : SV_IsFrontFace, out half4 outNormal : SV_Target0)
{
    UNITY_SETUP_INSTANCE_ID(i);
    #ifdef LOD_FADE_CROSSFADE
    LODFadeCrossFade(i.positionCS);
    #endif
    LamCutout(i.uv);
    float3 n = normalize(i.normalWS) * (front || _AlphaClip < 0.5 ? 1.0 : -1.0);
    #if defined(_GBUFFER_NORMALS_OCT)
    float2 oct = saturate(PackNormalOctQuadEncode(n) * 0.5 + 0.5);
    outNormal = half4(PackFloat2To888(oct), 0.0);
    #else
    outNormal = half4(n, 0.0);
    #endif
}
#endif

half4 LamDepthOnly(Varyings i) : SV_Target
{
    UNITY_SETUP_INSTANCE_ID(i);
    #ifdef LOD_FADE_CROSSFADE
    LODFadeCrossFade(i.positionCS);
    #endif
    LamCutout(i.uv);
    return i.positionCS.z;
}
