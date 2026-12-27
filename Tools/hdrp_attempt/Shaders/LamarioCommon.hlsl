#ifndef LAMARIO_COMMON_INCLUDED
#define LAMARIO_COMMON_INCLUDED

// Set by LamarioWeatherDirector.
float4 _LamarioWind;               // xy = direction, z = strength 0..1 (1 = gale), w = gust speed (m/s)
float  _LamarioWeatherWetness;     // 0 dry .. 1 soaked
float  _LamarioWeatherRain;        // 0 none .. 1 cloudburst
float  _LamarioTideOffset;

// Set by LamarioWorldMap: one texel is about a metre of the 2 km world.
// r = canopy cover 0..1, g = distance to the waterline (m, negative = under water), b = height of that water (m)
TEXTURE2D(_LamarioWorldMap);
float4 _LamarioWorldMapST;         // xz world metres -> uv: uv = xz * xy + zw (all zero until the map exists)

float LamHash(float2 p)
{
    float3 q = frac(float3(p.xyx) * 0.1031);
    q += dot(q, q.yzx + 33.33);
    return frac((q.x + q.y) * q.z);
}

float2 LamHash2(float2 p)
{
    float3 q = frac(float3(p.xyx) * float3(0.1031, 0.1030, 0.0973));
    q += dot(q, q.yzx + 33.33);
    return frac((q.xx + q.yz) * q.zy);
}

float LamNoise(float2 p)
{
    float2 i = floor(p), f = frac(p);
    float2 u = f * f * f * (f * (f * 6.0 - 15.0) + 10.0);
    return lerp(lerp(LamHash(i), LamHash(i + float2(1, 0)), u.x),
                lerp(LamHash(i + float2(0, 1)), LamHash(i + float2(1, 1)), u.x), u.y);
}

float LamFbm(float2 p)
{
    float s = LamNoise(p) * 0.5333;
    p = float2(p.x * 0.8 - p.y * 0.6, p.x * 0.6 + p.y * 0.8) * 2.03 + 17.1;
    s += LamNoise(p) * 0.2667;
    p = float2(p.x * 0.8 - p.y * 0.6, p.x * 0.6 + p.y * 0.8) * 2.01 + 5.7;
    s += LamNoise(p) * 0.1333;
    p = p * 2.02 + 9.2;
    return s + LamNoise(p) * 0.0667;
}

float3 LamWorldMap(float2 xz)
{
    if (_LamarioWorldMapST.x == 0.0) return float3(0.0, 1000.0, -1000.0);
    return SAMPLE_TEXTURE2D_LOD(_LamarioWorldMap, s_linear_clamp_sampler, xz * _LamarioWorldMapST.xy + _LamarioWorldMapST.zw, 0).rgb;
}

// Strength of the gust passing over a point: slow fronts rolling downwind with smaller eddies on them. 0..1
float LamGust(float2 xz, float t)
{
    float2 d = _LamarioWind.xy;
    float along = dot(xz, d) - t * _LamarioWind.w;
    float across = dot(xz, float2(-d.y, d.x));
    float front = sin(along * 0.045 + sin(across * 0.021) * 1.7) * 0.5 + 0.5;
    float eddy = sin(along * 0.19 + across * 0.11 + sin(across * 0.07) * 2.0) * 0.5 + 0.5;
    return saturate(front * 0.7 + eddy * 0.3);
}

// Water on a surface: it fills the pores (darker, richer colour) and lies on top (smoother).
void LamWet(inout float3 baseColor, inout float smoothness, float wet, float porosity)
{
    float lum = dot(baseColor, float3(0.2126, 0.7152, 0.0722));
    float3 soaked = lerp(lum.xxx, baseColor, 1.18) * lerp(1.0, 0.45, porosity);
    baseColor = lerp(baseColor, max(soaked, 0.0), wet);
    smoothness = lerp(smoothness, max(smoothness, lerp(0.86, 0.66, porosity)), wet);
}
#endif
