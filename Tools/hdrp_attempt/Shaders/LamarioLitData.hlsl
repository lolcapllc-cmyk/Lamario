// Everything in the world that is not ground, water or sky: plants, trees, wood, stones, cliffs.
// HDRP/Lit does the material; this adds wind, weather, per-plant variation, moss and waterline staining.
#include "Assets/Shaders/HDRP/LamarioCommon.hlsl"

float3 LamPivot() { return GetAbsolutePositionWS(TransformObjectToWorld(float3(0.0, 0.0, 0.0))); }

AttributesMesh ApplyVertexModification(AttributesMesh input, float3 normalWS, inout float3 positionRWS, float3 timeParameters)
{
    input = Lit_ApplyVertexModification(input, normalWS, positionRWS, timeParameters);
    if (_LamWind.x + _LamWind.y + _LamWind.z <= 0.0) return input;

    float t = timeParameters.x;
    float3 p = GetAbsolutePositionWS(positionRWS);
    float3 pivot = LamPivot();
    float h = max(0.0, p.y - pivot.y);
    float id = LamHash(floor(pivot.xz * 7.0)) * 6.2831853;
    float3 dir = float3(_LamarioWind.x, 0.0, _LamarioWind.y);
    float3 side = float3(-dir.z, 0.0, dir.x);
    float strength = _LamarioWind.z;
    float gust = LamGust(pivot.xz, t);

    // Whole plant: leans with the gust and rocks at its own slow rhythm. x = metres of sway at 10 m height.
    float bend = _LamWind.x * strength * pow(h * 0.1, 1.6);
    float rock = sin(t * 1.15 + id) * 0.6 + sin(t * 0.73 + id * 1.7) * 0.4;
    float3 o = dir * bend * (gust * 1.1 + 0.35 + rock * 0.35) + side * bend * sin(t * 0.91 + id * 2.3) * 0.28;

    // Branches: outer parts move more and out of step with each other.
    float out01 = saturate(length(p.xz - pivot.xz) * 0.25);
    float bphase = dot(p - pivot, float3(0.9, 0.55, 0.8)) + id;
    o += (dir * sin(t * 1.9 + bphase) * 0.6 + float3(0, 1, 0) * sin(t * 2.3 + bphase * 1.3) * 0.4)
         * _LamWind.x * 0.16 * out01 * strength * (0.4 + gust);

    // Leaves shiver; y = metres.
    float lphase = dot(p, float3(5.1, 3.7, 4.3));
    o += (normalWS * sin(t * 6.1 + lphase) + side * sin(t * 4.7 + lphase * 1.31) * 0.6)
         * _LamWind.y * strength * (0.25 + gust);

    // Grass: every blade bows from its root; z = metres of travel per metre of height, squared along the blade.
    float g = _LamWind.z * strength * h * saturate(h * 3.0);
    float ripple = LamGust(p.xz * 2.2, t * 1.15);
    float3 go = dir * g * (0.25 + ripple * 1.25 + 0.18 * sin(t * 3.7 + id + p.x * 3.0)) + side * g * 0.25 * sin(t * 2.9 + id * 1.9);
    go.y -= dot(go.xz, go.xz) / max(h, 0.05) * 0.5;
    positionRWS += o + go;
    return input;
}

void GetSurfaceAndBuiltinData(FragInputs input, float3 V, inout PositionInputs posInput, out SurfaceData surfaceData, out BuiltinData builtinData)
{
    Lit_GetSurfaceAndBuiltinData(input, V, posInput, surfaceData, builtinData);

#if (SHADERPASS != SHADERPASS_SHADOWS) && !((SHADERPASS == SHADERPASS_DEPTH_ONLY || SHADERPASS == SHADERPASS_MOTION_VECTORS) && !defined(WRITE_NORMAL_BUFFER))
    float3 p = GetAbsolutePositionWS(input.positionRWS);
    float3 pivot = LamPivot();
    float3 n = surfaceData.normalWS;
    float up = saturate(n.y);
    float3 world = LamWorldMap(p.xz);

    // No two plants are the same green: some lusher, some yellower, some dry.
    float r1 = LamHash(floor(pivot.xz * 9.0) + 3.0), r2 = LamHash(floor(pivot.xz * 9.0) + 41.0);
    float patch = LamFbm(pivot.xz * 0.035);
    float v = _LamVar.x;
    float3 c = surfaceData.baseColor;
    c *= 1.0 + v * (r1 - 0.5) * 0.7;
    c = lerp(c, c * float3(1.32, 1.06, 0.62), saturate(v * (r2 * 0.75 + (patch - 0.5) * 1.6)));
    float lum = dot(c, float3(0.2126, 0.7152, 0.0722));
    c = lerp(lum.xxx, c, _LamVar.y);

    // Moss settles on top of stones and fallen wood, thicker in shade and beside water.
    if (_LamVar.z > 0.0)
    {
        float damp = saturate(world.r * 0.75 + (1.0 - saturate(world.g * 0.06)) * 0.4);
        float nz = LamFbm(p.xz * 2.7 + p.y * 1.9);
        float m = saturate((up * 1.15 + nz * 1.2 - 1.55 + _LamVar.z * (0.45 + damp * 0.6)) * 4.0) * step(0.0, world.g + 0.2);
        float4 mco = SAMPLE_TEXTURE2D(_LamMoss, s_linear_repeat_sampler, p.xz * 1.4 + p.y * 0.3);
        c = lerp(c, mco.rgb * lerp(0.55, 0.85, nz), m * saturate(mco.a * 1.6));
        surfaceData.perceptualSmoothness = lerp(surfaceData.perceptualSmoothness, 0.12, m);
    }

    // Shade inside a plant: the foot of a tuft and the heart of a crown see little sky. w = height (m) of the plant that shades itself.
    float hAbove = p.y - pivot.y;
    float ao = surfaceData.ambientOcclusion;
    if (_LamVar.w > 0.0) ao *= lerp(0.42, 1.0, saturate(hAbove / _LamVar.w));
    ao *= lerp(1.0, 0.6, world.r * saturate(1.0 - hAbove * 0.12));

    // Rain reaches what faces the sky; stones in the river are dark up to the splash line and slimy below it.
    float wet = _LamarioWeatherWetness * saturate(0.35 + up * 0.75) * lerp(1.0, 0.7, world.r);
    float splash = LamNoise(p.xz * 3.1) * 0.10;
    float line01 = world.g < 3.0 ? 1.0 - smoothstep(world.b + 0.03, world.b + 0.16 + splash, p.y) : 0.0;
    c = lerp(c, c * float3(0.72, 0.78, 0.58), line01 * _LamPorosity);
    float smoothness = surfaceData.perceptualSmoothness;
    LamWet(c, smoothness, saturate(max(wet, line01)), _LamPorosity);

    surfaceData.baseColor = c;
    surfaceData.perceptualSmoothness = smoothness;
    surfaceData.ambientOcclusion = ao;
#endif
}
