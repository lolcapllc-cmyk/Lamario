#ifndef LAMARIO_MEADOW_INCLUDED
#define LAMARIO_MEADOW_INCLUDED
// What the grass and the ground under it both need to know. Include after LamarioCommon.hlsl.
TEXTURE2D(_LamMeadowTall);          // how tall grass grows here, 0..1 m, half a metre
TEXTURE2D(_LamMeadowWood);
TEXTURE2D(_LamMeadowFoot);          // nearness to a trunk: 1 at the bark, 0 three metres away
TEXTURE2D(_LamMeadowHump);          // mounds and little steps, 0..25 cm (LamarioMeadowBake)

float LamMeadowTall(float2 xz) { return _LamMeadowInfo.x < 0.5 ? 0.0 : SAMPLE_TEXTURE2D_LOD(_LamMeadowTall, sampler_LinearClamp, xz / 2000.0 + 0.5, 0).r; }
float LamMeadowWood(float2 xz) { return _LamMeadowInfo.x < 0.5 ? 0.0 : SAMPLE_TEXTURE2D_LOD(_LamMeadowWood, sampler_LinearClamp, xz / 2000.0 + 0.5, 0).r; }

float LamMeadowFootAt(float2 xz) { return SAMPLE_TEXTURE2D_LOD(_LamMeadowFoot, sampler_LinearClamp, xz / 2000.0 + 0.5, 0).r; }
// Wind and slope drag what falls from a tree about: a ragged patch with tongues and gaps, tight only against the bark.
float LamMeadowFoot(float2 xz)
{
    if (_LamMeadowInfo.x < 0.5) return 0.0;
    float2 w = float2(LamNoise(xz * 0.55 + 17.0), LamNoise(xz * 0.55 + 83.0)) - 0.5, w2 = float2(LamNoise(xz * 1.9 + 5.0), LamNoise(xz * 1.9 + 44.0)) - 0.5;
    float f = LamMeadowFootAt(xz); return lerp(LamMeadowFootAt(xz + w * 3.4 + w2 * 1.3) * lerp(0.55, 1.0, LamNoise(xz * 0.8 + 61.0)), f, smoothstep(0.70, 0.93, f));
}

// Old grassland is never smooth: tussock mounds, mole hills, and on slopes the little steps that creeping soil and sheep make.
// Metres above the smooth land, never below it (so nothing that lies there ever floats). Ground and grass both use this.
float LamHummock(float2 xz) { return _LamMeadowInfo.x < 0.5 ? 0.0 : SAMPLE_TEXTURE2D_LOD(_LamMeadowHump, sampler_LinearClamp, xz / 2000.0 + 0.5, 0).r * 0.25; }

// How ripe the meadow is at a place: lush in hollows and by the water, straw on dry knolls. 0..1
float LamMeadowRipe(float2 xz)
{
    float a = LamFbm(xz * 0.017 + 4.0), b = LamFbm(xz * 0.13 + 19.0);
    float damp = 1.0 - saturate(LamWorldMap(xz).g * 0.045);
    return saturate((a - 0.5) * 2.1 + (b - 0.5) * 1.3 + 0.30 - damp * 0.30 - 0.14);
}
static const float3 LAM_LUSH = float3(0.044, 0.094, 0.015), LAM_GREEN = float3(0.070, 0.120, 0.022), LAM_STRAW = float3(0.300, 0.232, 0.118);
// The meadow seen from so far off that single blades melt together.
float3 LamMeadowFar(float2 xz) { float r = LamMeadowRipe(xz); return lerp(lerp(LAM_LUSH, LAM_GREEN, saturate(r * 2.0)), LAM_STRAW, 0.04 + 0.28 * r * r) * 0.80; }
#endif
