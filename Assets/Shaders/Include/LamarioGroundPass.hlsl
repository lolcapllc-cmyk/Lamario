// The ground: turf, moss, leaf litter, scree, bare rock, river pebbles and mud, laid down where they belong
// (shade, slope, distance to water) and interlocked by their real height maps.
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Assets/Shaders/Include/LamarioLighting.hlsl"
#include "Assets/Shaders/Include/LamarioCommon.hlsl"
#if defined(LAM_SHADOW)
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
float3 _LightDirection;
#endif

#include "Assets/Shaders/Include/LamarioLayers.hlsl"
#include "Assets/Shaders/Include/LamarioMeadow.hlsl"
TEXTURE2D(_Turf_CH); TEXTURE2D(_Turf_NOS);
TEXTURE2D(_Moss_CH); TEXTURE2D(_Moss_NOS);
TEXTURE2D(_Litter_CH); TEXTURE2D(_Litter_NOS);
TEXTURE2D(_Scree_CH); TEXTURE2D(_Scree_NOS);
TEXTURE2D(_Pebbles_CH); TEXTURE2D(_Pebbles_NOS);
TEXTURE2D(_Mud_CH); TEXTURE2D(_Mud_NOS);
TEXTURE2D(_Rock_CH); TEXTURE2D(_Rock_NOS);

CBUFFER_START(UnityPerMaterial)
    float4 _Rock;       // slope where rock starts, slope where it is complete, tiling (1/m)
CBUFFER_END

struct Attributes
{
    float4 positionOS : POSITION;
    float3 normalOS   : NORMAL;
    float3 water      : TEXCOORD1;   // x = distance to the waterline (m, negative = under water), y = depth of water above (m), z = distance to the nearest cliff (m)
};
struct Varyings
{
    float4 positionCS : SV_POSITION;
    float3 positionWS : TEXCOORD0;
    float3 normalWS   : TEXCOORD1;
    float3 water      : TEXCOORD2;
    float3 face       : TEXCOORD3;   // how the bank runs underneath its stones and tufts
};

float2 LamPuddleRings(float2 xz, float rain, float t)
{
    float2 tilt = 0.0;
    [unroll] for (int k = 0; k < 2; k++)
    {
        float2 g = xz * (5.0 + k * 2.3) + k * 13.7;
        float2 cell = floor(g), f = frac(g) - 0.5;
        float clock = t * 1.4 + LamHash(cell) * 7.0;
        float2 r = LamHash2(cell + floor(clock) * 3.1);
        float2 d = f - (r - 0.5) * 0.5;
        float len = max(length(d), 1e-3), ph = frac(clock);
        float ring = sin((len - ph * 0.45) * 60.0) * exp(-abs(len - ph * 0.45) * 28.0) * (1.0 - ph);
        tilt += d / len * ring * step(1.0 - rain, LamHash(cell + floor(clock)));
    }
    return tilt * 0.16;
}


Varyings LamProject(float3 positionWS, float3 normalWS, float3 water, float3 face)
{
    Varyings o;
    o.face = face;
    o.positionWS = positionWS;
    o.normalWS = normalWS;
    o.water = water;
    #if defined(LAM_SHADOW)
    // The ground that throws shadows lies just below the hollows of the one that is seen, so it never darkens them by mistake.
    positionWS.y -= 0.08;
    o.positionCS = ApplyShadowClamping(TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, _LightDirection)));
    #else
    o.positionCS = TransformWorldToHClip(positionWS);
    #endif
    return o;
}

Varyings Vert(Attributes v)
{
    return LamProject(TransformObjectToWorld(v.positionOS.xyz), TransformObjectToWorldNormal(v.normalOS), v.water, TransformObjectToWorldNormal(v.normalOS));
}

// Which ground lies here, before its height decides the borders: turf, moss, litter, scree, rock, pebbles, mud.
struct LamPlace { float w[7]; float n1, n2, n3, edge, depth, sea; };

LamPlace LamWhere(float3 p, float3 N, float3 water, float canopy)
{
    LamPlace o;
    float n1 = LamFbm(p.xz * 0.018);              // 55 m patches
    float n2 = LamFbm(p.xz * 0.11 + 31.0);        // 9 m patches
    float n3 = LamFbm(p.xz * 0.9 + 7.0);          // 1 m patches
    float edge = water.x + (n2 - 0.5) * 1.1 + (n3 - 0.5) * 0.5;
    float depth = max(0.0, water.y);
    float sea = p.y - (-42.0 + _LamarioTideOffset);
    float slope = 1.0 - N.y;
    // ---- where each ground belongs
    float bar = water.x > -4.0 && water.x < 9.0 ? LamBeach(p.xz) : 0.0;
    float shore = 1.0 - smoothstep(-0.7, 1.9, water.x - bar + (n3 - 0.5) * 2.2 + (LamNoise(p.xz * 3.1 + 8.0) - 0.5) * 0.9);
    float beach = 1.0 - smoothstep(0.5, 2.6, sea + (n2 - 0.5) * 2.0);
    float wPebble = max(shore, beach * smoothstep(0.35, 0.55, n2 + n3 * 0.25));
    float wMud = max((1.0 - smoothstep(0.6, 3.4, edge)) * smoothstep(0.42, 0.62, n2) * 0.95, beach * 0.9);
    wMud = max(wMud, smoothstep(0.7, -0.1, water.x + (n3 - 0.5) * 0.8) * smoothstep(0.6, -0.5, bar));      // where turf breaks off into the water its earth shows
    wMud = max(wMud, saturate((depth - 1.6) * 0.5) * 0.8);
    // Silt and sand settle between the stones of a bank, in tongues; there the stones lie half buried.
    float silt = smoothstep(0.34, 0.62, LamNoise(p.xz * 0.62 + 19.0) * 0.5 + n3 * 0.3 + LamNoise(p.xz * 2.7 + 50.0) * 0.2) * saturate(wPebble) * smoothstep(-2.5, 0.0, water.x); wPebble *= 1.0 - 0.60 * silt; wMud = max(wMud, silt * 0.78);
    float wLitter = smoothstep(0.26, 0.62, canopy + (n2 - 0.5) * 0.7 + (n3 - 0.5) * 0.35) * 0.95;
    // Leaves and needles wash up between the stones, under trees most.
    wLitter = max(wLitter, saturate(wPebble) * smoothstep(0.50, 0.66, LamNoise(p.xz * 1.1 + 77.0) * 0.6 + n3 * 0.4) * smoothstep(0.15, 0.9, water.x) * lerp(0.30, 0.85, saturate(canopy * 2.5)));
    // Under a tree in the open lies what it has dropped.
    float foot = LamMeadowFoot(p.xz); wLitter = max(wLitter, smoothstep(0.34, 0.92, foot + (n3 - 0.5) * 0.8 + (n2 - 0.5) * 0.4) * 0.80);
    // Worn places: earth shows between the tufts of a meadow, in scraps, never as a sheet.
    wMud = max(wMud, smoothstep(0.62, 0.74, n3 * 0.62 + n2 * 0.38 + 0.03) * (1.0 - canopy) * 0.8);
    float wMoss = (1.0 - wLitter * 0.45) * smoothstep(0.53, 0.72, n2 * 0.55 + n3 * 0.25 + canopy * 0.22 + (1.0 - saturate(edge * 0.08)) * 0.16);
    float wScree = smoothstep(0.22, 0.36, slope + (n2 - 0.5) * 0.20 + (n3 - 0.5) * 0.10) + smoothstep(0.68, 0.80, n1 * 0.6 + n3 * 0.45) * 0.5 * (1.0 - canopy);
    // Under a cliff lies what has fallen from it.
    wScree = max(wScree, smoothstep(9.0, 2.5, water.z + (n2 - 0.5) * 9.0 + (n3 - 0.5) * 5.0));
    float wRock = smoothstep(_Rock.x, _Rock.y, slope + (n2 - 0.5) * 0.10 + (n3 - 0.5) * 0.06);
    o.w[5] = saturate(wPebble) * (1.0 - wRock * 0.8);                                      // pebbles
    o.w[6] = saturate(wMud) * (1.0 - wRock);                                               // mud
    float land = saturate(1.0 - max(shore, beach)) * (1.0 - wRock);
    o.w[4] = wRock;                                                                        // rock
    o.w[3] = saturate(wScree) * land;                                                      // scree
    o.w[2] = wLitter * land * (1.0 - o.w[3] * 0.6);                                          // litter
    o.w[1] = wMoss * land * (1.0 - o.w[3] * 0.5) * 0.95;                                     // moss
    o.w[0] = saturate(land * (1.0 - wLitter) * (1.0 - o.w[3] * 0.85) * (1.0 - wMoss * 0.7)); // turf

    o.n1 = n1; o.n2 = n2; o.n3 = n3; o.edge = edge; o.depth = depth; o.sea = sea;
    return o;
}

// On a bank a picture laid on from above would stretch like taffy. There it is laid on along the bank itself: on one of sixteen
// planes (eight directions, two slopes), the nearest one, and across a narrow border the next one, stone by stone.
struct LamBank { float3 T, B, T2, B2; float next; };

void LamPlane(float sector, float dip, out float3 T, out float3 B)
{
    float s, c, sd, cd; sincos(sector * 0.78539816, s, c); sincos(dip, sd, cd);
    T = float3(-s, 0.0, c); B = float3(c * cd, -sd, s * cd);
}

LamBank LamAlong(float3 N, float n3)
{
    LamBank k;
    float at = atan2(N.z, N.x) / 0.78539816 + (n3 - 0.5) * 0.35, near = round(at), off = at - near;
    float over = N.y + (n3 - 0.5) * 0.08 - 0.55, dip = over > 0.0 ? 0.66 : 1.22;         // 38 or 70 degrees
    // Whichever border is closer, the one to the next direction or the one to the other slope, is the one that is blended.
    float turn = 0.5 * smoothstep(0.34, 0.5, abs(off)), tip = 0.5 * smoothstep(0.07, 0.0, abs(over));
    LamPlane(near, dip, k.T, k.B);
    if (tip > turn) LamPlane(near, 1.88 - dip, k.T2, k.B2); else LamPlane(near + sign(off), dip, k.T2, k.B2);
    k.next = max(turn, tip);
    return k;
}

float LamSteep(float up, float n3) { return smoothstep(0.93, 0.82, up + (n3 - 0.5) * 0.06); }

float LamCover(float a, float b, float t)      // the higher of two copies wins
{
    a = (1.0 - t) * (0.3 + a); b = t * (0.3 + b); float m = max(a, b) * 0.8; a = max(0.0, a - m); b = max(0.0, b - m);
    return b / max(a + b, 1e-5);
}

LamLayer LamMix(LamLayer a, LamLayer b, float t)
{
    a.color = lerp(a.color, b.color, t); a.height = lerp(a.height, b.height, t); a.n = lerp(a.n, b.n, t); a.ao = lerp(a.ao, b.ao, t); a.smooth = lerp(a.smooth, b.smooth, t);
    return a;
}

LamLayer LamOnBank(TEXTURE2D(ch), TEXTURE2D(nos), LamBank k, float3 p, float3 dx, float3 dy, float scale, float crisp)
{
    LamLayer a = LamHex(TEXTURE2D_ARGS(ch, sampler_LinearRepeatAniso8), nos, float2(dot(p, k.T), dot(p, k.B)) * scale + 3.7, float2(dot(dx, k.T), dot(dx, k.B)) * scale, float2(dot(dy, k.T), dot(dy, k.B)) * scale, crisp);
    a.n = k.T.xz * a.n.x + k.B.xz * a.n.y;
    [branch] if (k.next > 0.01)
    {
        LamLayer b = LamHex(TEXTURE2D_ARGS(ch, sampler_LinearRepeatAniso8), nos, float2(dot(p, k.T2), dot(p, k.B2)) * scale + 3.7, float2(dot(dx, k.T2), dot(dx, k.B2)) * scale, float2(dot(dy, k.T2), dot(dy, k.B2)) * scale, crisp);
        b.n = k.T2.xz * b.n.x + k.B2.xz * b.n.y;
        a = LamMix(a, b, LamCover(a.height, b.height, k.next));
    }
    return a;
}

float LamBankHeight(TEXTURE2D(ch), LamBank k, float3 p, float steep, float scale, float lod)
{
    float h = 0.5;
    [branch] if (steep < 0.99) h = LamHexHeight(ch, p.xz * scale, lod);
    [branch] if (steep > 0.01)
    {
        float s = LamHexHeight(ch, float2(dot(p, k.T), dot(p, k.B)) * scale + 3.7, lod);
        [branch] if (k.next > 0.01) { float s2 = LamHexHeight(ch, float2(dot(p, k.T2), dot(p, k.B2)) * scale + 3.7, lod); s = lerp(s, s2, LamCover(s, s2, k.next)); }
        h = lerp(h, s, LamCover(h, s, steep));
    }
    return h;
}

// ---- real relief: close to the eye the ground is split finely and every point of it raised by the scanned height of what
// lies there, so stones, leaves and tufts stand up out of it instead of being painted on. --------------------------------

static const float LamReliefEnd = 30.0;           // metres from the eye
static const float LamAmount[7] = { 0.050, 0.060, 0.040, 0.075, 0.14, 0.060, 0.020 };       // metres from lowest to highest

float3 LamRelief(float3 p, float3 N, float3 water, float spacing)
{
    float dist = distance(p, _WorldSpaceCameraPos);
    float near = smoothstep(LamReliefEnd, LamReliefEnd * 0.55, dist);
    if (near <= 0.0) return p;
    LamPlace o = LamWhere(p, N, water, LamWorldMap(p.xz).r);
    float lod = max(0.0, log2(spacing * 0.5 * 2048.0 * 0.5));          // texels between two corners, for a picture 2 m wide
    float steep = LamSteep(N.y - 0.05 * (1.0 - N.y) - 0.015, o.n3); LamBank bank = LamAlong(N, o.n3);
    float h[7] = { 0, 0, 0, 0, 0, 0, 0 }, hb[7], top = 0.0, sum = 0.0, lift = 0.0;
    [branch] if (o.w[0] > 0.01) h[0] = LamBankHeight(_Turf_CH, bank, p, steep, 0.42, lod);
    [branch] if (o.w[1] > 0.01) h[1] = LamBankHeight(_Moss_CH, bank, p, steep, 0.65, lod);
    [branch] if (o.w[2] > 0.01) h[2] = LamBankHeight(_Litter_CH, bank, p, steep, 0.48, lod);
    [branch] if (o.w[3] > 0.01) h[3] = LamBankHeight(_Scree_CH, bank, p, steep, 0.31, lod);
    [branch] if (o.w[5] > 0.01) h[5] = LamBankHeight(_Pebbles_CH, bank, p, steep, 0.50, lod);
    [branch] if (o.w[6] > 0.01) h[6] = LamBankHeight(_Mud_CH, bank, p, steep, 0.40, lod);
    [branch] if (o.w[4] > 0.01)
    {
        float3 bw = pow(abs(N), 6.0);
        bw /= bw.x + bw.y + bw.z;
        float3 q = p * _Rock.z;
        h[4] = SAMPLE_TEXTURE2D_LOD(_Rock_CH, sampler_LinearRepeatAniso8, q.zy, lod).a * bw.x + SAMPLE_TEXTURE2D_LOD(_Rock_CH, sampler_LinearRepeatAniso8, q.xz, lod).a * bw.y
             + SAMPLE_TEXTURE2D_LOD(_Rock_CH, sampler_LinearRepeatAniso8, q.xy, lod).a * bw.z;
    }
    int k;
    [unroll] for (k = 0; k < 7; k++) { hb[k] = o.w[k] > 0.01 ? o.w[k] + h[k] * 0.55 * saturate(o.w[k] * 4.0) : 0.0; top = max(top, hb[k]); }
    [unroll] for (k = 0; k < 7; k++) { hb[k] = max(0.0, hb[k] - top + 0.14) * step(0.01, o.w[k]); sum += hb[k]; }
    float level = smoothstep(0.35, 0.62, N.y);
    [unroll] for (k = 0; k < 7; k++) if (k != 4) lift += hb[k] / max(sum, 1e-4) * (h[k] - 0.5) * LamAmount[k] * level;
    float rock = hb[4] / max(sum, 1e-4) * (h[4] - 0.5) * LamAmount[4];
    // Humps and hollows a step wide: no real ground is as even as a coarse terrain mesh.
    float land = saturate(water.x * 0.7) * level;
    lift += ((LamNoise(p.xz * 1.7) - 0.5) * 0.045 + (LamNoise(p.xz * 4.3 + 9.0) - 0.5) * 0.022) * land;
    lift += LamHummock(p.xz) * level;
    // Feet sink into what is soft: mud most, then moss, litter and turf; gravel hardly, rock not at all.
    float soft = (o.w[0] * 0.022 + o.w[1] * 0.045 + o.w[2] * 0.030 + o.w[3] * 0.008 + o.w[5] * 0.012 + o.w[6] * 0.055) / max(o.w[0] + o.w[1] + o.w[2] + o.w[3] + o.w[4] + o.w[5] + o.w[6], 0.2);
    lift -= LamTouch(p.xz).b * soft * (1.0 + 0.5 * _LamarioWeatherWetness);
    p.y += lift * near;
    return p + N * (rock * near);
}

struct LamPatch { float edge[3] : SV_TessFactor; float inside : SV_InsideTessFactor; };
struct LamCorner { float3 positionWS : INTERNALTESSPOS; float3 normalWS : NORMAL; float3 water : TEXCOORD0; };

LamCorner LamCornerVert(Attributes v)
{
    LamCorner o;
    o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
    o.normalWS = TransformObjectToWorldNormal(v.normalOS);
    o.water = v.water;
    return o;
}

float LamSpacing(float dist) { return max(0.022, dist * 0.0052); }     // metres between corners: about 6 pixels

float LamSplit(float3 a, float3 b)
{
    // Measured at the nearest point of the edge, so a long edge that starts at the feet is split finely too.
    float3 ab = b - a;
    float t = saturate(dot(_WorldSpaceCameraPos - a, ab) / max(dot(ab, ab), 1e-6));
    float d = distance(_WorldSpaceCameraPos, a + ab * t);
    if (d > LamReliefEnd) return 1.0;
    return clamp(length(ab) / LamSpacing(d), 1.0, 63.0);
}

LamPatch LamSplits(InputPatch<LamCorner, 3> c)
{
    LamPatch o;
    float3 lo = min(c[0].positionWS, min(c[1].positionWS, c[2].positionWS)) - 0.2, hi = max(c[0].positionWS, max(c[1].positionWS, c[2].positionWS)) + 0.2;
    bool seen = true;
    // A piece entirely outside one side of the picture is not split (nor drawn).
    float4 k[8];
    [unroll] for (int i = 0; i < 8; i++) k[i] = TransformWorldToHClip(float3(i & 1 ? hi.x : lo.x, i & 2 ? hi.y : lo.y, i & 4 ? hi.z : lo.z));
    bool4 out4 = true; bool behind = true;
    [unroll] for (int j = 0; j < 8; j++) { out4 = out4 && bool4(k[j].x < -k[j].w, k[j].x > k[j].w, k[j].y < -k[j].w, k[j].y > k[j].w); behind = behind && k[j].w < 0.0; }
    seen = !any(out4) && !behind;
    o.edge[0] = seen ? LamSplit(c[1].positionWS, c[2].positionWS) : 0.0;
    o.edge[1] = seen ? LamSplit(c[2].positionWS, c[0].positionWS) : 0.0;
    o.edge[2] = seen ? LamSplit(c[0].positionWS, c[1].positionWS) : 0.0;
    o.inside = seen ? max(o.edge[0], max(o.edge[1], o.edge[2])) : 0.0;
    return o;
}

[domain("tri")] [partitioning("fractional_odd")] [outputtopology("triangle_cw")] [outputcontrolpoints(3)] [patchconstantfunc("LamSplits")]
LamCorner LamHull(InputPatch<LamCorner, 3> c, uint id : SV_OutputControlPointID) { return c[id]; }

[domain("tri")]
Varyings LamDomain(LamPatch f, OutputPatch<LamCorner, 3> c, float3 b : SV_DomainLocation)
{
    float3 p = c[0].positionWS * b.x + c[1].positionWS * b.y + c[2].positionWS * b.z;
    float3 n = normalize(c[0].normalWS * b.x + c[1].normalWS * b.y + c[2].normalWS * b.z);
    float3 water = c[0].water * b.x + c[1].water * b.y + c[2].water * b.z;
    return LamProject(LamRelief(p, n, water, LamSpacing(distance(p, _WorldSpaceCameraPos))), n, water,
        normalize(cross(c[1].positionWS - c[0].positionWS, c[2].positionWS - c[0].positionWS)));
}

void LamGround(Varyings i, out LamSurface surface)
{
    float3 p = i.positionWS;
    float3 N = normalize(i.normalWS);
    float3 V = GetWorldSpaceNormalizeViewDir(p);
    float canopy = LamWorldMap(p.xz).r;

    LamPlace here = LamWhere(p, N, i.water, canopy);
    float n1 = here.n1, n2 = here.n2, n3 = here.n3, edge = here.edge, depth = here.depth, sea = here.sea;
    float w[7] = here.w;

    // ---- sample what is present
    float dist = distance(p, _WorldSpaceCameraPos);
    float crisp = 1.0 - smoothstep(12.0, 70.0, dist);     // from afar single leaves and stones melt together, so their borders do too
    LamLayer L[7];
    LamLayer Side[7];
    [unroll] for (int z = 0; z < 7; z++) { L[z] = (LamLayer)0; Side[z] = (LamLayer)0; }
    float2 gx = ddx(p.xz), gy = ddy(p.xz);

    // On a steep bank a picture laid on from above would stretch like taffy: there it is laid on from the side.
    // The border between the two wanders with the noise and is decided by height, like every other border here.
    float3 pdx = ddx(p), pdy = ddy(p);
    float3 face = i.face;              // how the bank really runs; the shading normal is smoothed over the edge
    float steep = LamSteep(N.y - 0.05 * (1.0 - N.y) - 0.015, n3);      // from the smooth normal: the triangles' own would leave straight seams
    LamBank along = LamAlong(N, n3);

    #define LAM_LAYER(i, T, scale, hard) \
        [branch] if (w[i] > 0.01 && steep > 0.01) { Side[i] = LamOnBank(_##T##_CH, _##T##_NOS, along, p, pdx, pdy, scale, hard); } \
        [branch] if (w[i] > 0.01 && steep < 0.99) { \
            float2 uv = p.xz * (scale); float2 ux = gx * (scale), uy = gy * (scale); \
            L[i] = LamHex(TEXTURE2D_ARGS(_##T##_CH, sampler_LinearRepeatAniso8), _##T##_NOS, uv, ux, uy, hard); }
    LAM_LAYER(0, Turf, 0.42, crisp)
    LAM_LAYER(1, Moss, 0.65, crisp)
    LAM_LAYER(2, Litter, 0.48, crisp)
    LAM_LAYER(3, Scree, 0.31, crisp)
    LAM_LAYER(5, Pebbles, 0.50, crisp * lerp(0.55, 1.0, saturate(dist * 0.6 - 0.3)))
    // Silt is flat: no copy of it stands above another, so its copies run into one another instead (a sharp border would be a straight cut).
    LAM_LAYER(6, Mud, 0.40, 0.0)

    [branch] if (steep > 0.01)
    {
        [unroll] for (int q = 0; q < 7; q++)
        {
            L[q] = LamMix(L[q], Side[q], LamCover(L[q].height, Side[q].height, steep));
        }
    }

    // Living turf: the scan was taken in winter, with grey dead roots showing.
    float turfLum = dot(L[0].color, float3(0.3, 0.55, 0.15));
    L[0].color = max(lerp(turfLum.xxx, L[0].color, 1.12), 0.0) * float3(1.02, 1.0, 0.80);
    L[1].color *= float3(0.62, 0.66, 0.66);

    // Weathered stone: greyer and darker than fresh gravel, with lichen in patches.
    L[3].color = lerp(L[3].color, dot(L[3].color, float3(0.3, 0.55, 0.15)) * float3(1.0, 0.98, 0.90), 0.5) * lerp(0.42, 0.68, n2);
    L[3].color /= 1.0 + 2.2 * dot(L[3].color, float3(0.3, 0.55, 0.15));      // no chalk among the stones

    // Bare rock is projected from the side it faces, at two scales so strata read from afar and grain from close up.
    float3 rockN = N;
    [branch] if (w[4] > 0.01)
    {
        float3 bw = pow(abs(N), 6.0);
        bw /= bw.x + bw.y + bw.z;
        float s = _Rock.z;
        float3 q = p * s;
        float3 qx = ddx(q), qy = ddy(q);
        LamLayer X = LamPlain(_Rock_CH, _Rock_NOS, q.zy, qx.zy, qy.zy);
        LamLayer Y = LamPlain(_Rock_CH, _Rock_NOS, q.xz, qx.xz, qy.xz);
        LamLayer Z = LamPlain(_Rock_CH, _Rock_NOS, q.xy, qx.xy, qy.xy);
        LamLayer X2 = LamPlain(_Rock_CH, _Rock_NOS, q.zy * 0.23 + 0.37, qx.zy * 0.23, qy.zy * 0.23);
        LamLayer Z2 = LamPlain(_Rock_CH, _Rock_NOS, q.xy * 0.23 + 0.61, qx.xy * 0.23, qy.xy * 0.23);
        L[4].color = X.color * bw.x + Y.color * bw.y + Z.color * bw.z;
        float3 big = X2.color * (bw.x + bw.y * 0.5) + Z2.color * (bw.z + bw.y * 0.5);
        L[4].color = lerp(L[4].color, sqrt(max(L[4].color * big, 0.0)), 0.55);
        L[4].height = X.height * bw.x + Y.height * bw.y + Z.height * bw.z;
        L[4].ao = (X.ao * bw.x + Y.ao * bw.y + Z.ao * bw.z) * lerp(1.0, X2.ao * (bw.x + bw.y * 0.5) + Z2.ao * (bw.z + bw.y * 0.5), 0.6);
        L[4].smooth = X.smooth * bw.x + Y.smooth * bw.y + Z.smooth * bw.z;
        float3 g = float3(0, X.n.y + X2.n.y, X.n.x + X2.n.x) * bw.x + float3(Y.n.x, 0, Y.n.y) * bw.y + float3(Z.n.x + Z2.n.x, Z.n.y + Z2.n.y, 0) * bw.z;
        // Within reach the picture, 7 m wide, is out of detail: cracks and grain of the same stone at a quarter of the size take over.
        float close = 1.0 - smoothstep(4.0, 18.0, dist);
        [branch] if (close > 0.01)
        {
            float3 r = q * 4.3 + 0.19, rx = qx * 4.3, ry = qy * 4.3;
            LamLayer D = LamPlain(_Rock_CH, _Rock_NOS, r.xy, rx.xy, ry.xy); float3 dg = float3(D.n.x, D.n.y, 0);
            if (bw.x > bw.z && bw.x > bw.y) { D = LamPlain(_Rock_CH, _Rock_NOS, r.zy, rx.zy, ry.zy); dg = float3(0, D.n.y, D.n.x); }
            else if (bw.y > bw.z) { D = LamPlain(_Rock_CH, _Rock_NOS, r.xz, rx.xz, ry.xz); dg = float3(D.n.x, 0, D.n.y); }
            float grain = dot(D.color, float3(0.33, 0.45, 0.22)) / max(dot(big, float3(0.33, 0.45, 0.22)), 0.02);
            L[4].color *= lerp(1.0, clamp(grain, 0.45, 1.9), close * 0.8);
            L[4].ao *= lerp(1.0, D.ao, close); g += dg * 1.1 * close;
        }
        rockN = normalize(N + g * 0.85);
        // Sandstone weathers grey with dark water streaks and green on the ledges.
        float streak = LamFbm(float2(dot(p.xz, float2(0.7, 0.7)) * 0.55, p.y * 0.06));
        float grey = dot(L[4].color, float3(0.33, 0.45, 0.22));
        L[4].color = lerp(L[4].color, grey * float3(1.02, 1.0, 0.94), 0.45 + 0.25 * n2);
        L[4].color *= lerp(0.58, 1.08, smoothstep(0.30, 0.62, streak));
        L[4].color = lerp(L[4].color, float3(0.075, 0.095, 0.030), smoothstep(0.55, 0.85, N.y + n3 * 0.35) * 0.55);
    }

    // ---- interlock by height: pebbles stand out of the mud, stones out of the turf
    float top = 0.0;
    int k;
    float hb[7];
    [unroll] for (k = 0; k < 7; k++) { hb[k] = w[k] > 0.01 ? w[k] + L[k].height * 0.55 * saturate(w[k] * 4.0) : 0.0; top = max(top, hb[k]); }
    float sum = 0.0;
    [unroll] for (k = 0; k < 7; k++) { hb[k] = max(0.0, hb[k] - top + lerp(0.60, 0.09, crisp)) * step(0.01, w[k]); sum += hb[k]; }
    float3 color = 0.0;
    float2 nn = 0.0;
    float ao = 0.0, smoothness = 0.0, height = 0.0;
    sum = max(sum, 1e-4);
    [unroll] for (k = 0; k < 7; k++)
    {
        float b = hb[k] / sum;
        color += L[k].color * b;
        ao += L[k].ao * b;
        smoothness += L[k].smooth * b;
        height += L[k].height * b;
        if (k != 4) nn += L[k].n * b;
        hb[k] = b;
    }
    float rock = hb[4];
    // Some drifts of leaves are older and paler than others, but they stay brown.
    color = lerp(color, dot(color, float3(0.3, 0.55, 0.15)) * float3(1.12, 1.0, 0.76), hb[2] * lerp(0.05, 0.55, n2)) * lerp(1.0, 0.58, hb[2]);

    // From afar the floor of a wood is seedlings, ferns and shadow as much as leaves.
    // The colonies of ferns and herbs go on where the plants themselves are no longer drawn (same noise as Undergrowth.shader).
    float beyond = smoothstep(14.0, 85.0, dist), lushness = LamMeadowWood(p.xz), colony = smoothstep(0.34, 0.50, LamFbm(p.xz * 0.085 + 71.0) + (lushness - 0.45) * 0.22 + (n3 - 0.5) * 0.25);
    color = lerp(color, float3(0.052, 0.046, 0.024) * lerp(0.55, 1.5, n3), hb[2] * max(1.0 - crisp, beyond) * 0.70);
    color = lerp(color, float3(0.046, 0.074, 0.022) * lerp(0.45, 1.55, saturate(n3 * 0.6 + LamNoise(p.xz * 2.7) * 0.5)), saturate(hb[2] + hb[1] * 0.5) * beyond * saturate(lushness * 2.5) * lerp(0.38, 0.92, colony));

    // Stones out of the water are dull with dust; those that lie in it wear a brown-green film, thicker the longer they are covered.
    float stony = hb[5], dryland = smoothstep(0.35, 1.3, edge), gray = dot(color, float3(0.3, 0.55, 0.15));
    color = lerp(color, lerp(gray.xxx, color, 0.55) * float3(1.02, 0.98, 0.90) * 0.86, stony * dryland); smoothness *= lerp(1.0, 0.45, stony * dryland);
    float film = smoothstep(0.03, 0.30, depth + (n3 - 0.5) * 0.12) * lerp(0.35, 0.95, LamNoise(p.xz * 5.3 + 2.0)); color = lerp(color, float3(0.088, 0.078, 0.036) * (0.35 + gray * 4.2), film * 0.62 * saturate(stony + hb[6] * 0.5));

    // ---- broad variation, so a hillside is never one colour
    float green = hb[0] + hb[1] * 0.6 + hb[3] * 0.35;
    color *= lerp(0.74, 1.22, n1) * lerp(0.86, 1.12, n2);
    color = lerp(color, color * float3(1.02, 1.04, 0.80), green * smoothstep(0.46, 0.70, n1 * 0.75 + n2 * 0.25) * 0.6);
    color = lerp(color, color * float3(0.80, 1.02, 0.72), green * smoothstep(0.55, 0.35, n1) * 0.5);
    // Seen from afar grass is not a flat coat of paint: tufts and hollows a hand to a stride wide stay visible as light and dark.
    color *= 1.0 + green * (1.0 - crisp) * ((n3 - 0.5) * 1.1 + (LamNoise(p.xz * 3.1) - 0.5) * 0.7 + (n2 - 0.5) * 0.6);
    // Where the meadow stands the ground between its roots is thatch in deep shade; from afar it has the meadow's own colour.
    float sward = saturate(LamMeadowTall(p.xz) * lerp(7.0, 11.0, saturate(dist * 0.05 - 0.4))) * saturate(hb[0] + hb[1] + hb[3] + hb[2] * 0.4);
    float3 hay = LamMeadowFar(p.xz) * (1.0 + ((n3 - 0.5) * 0.7 + (LamNoise(p.xz * 3.1) - 0.5) * 0.7 + (n2 - 0.5) * 0.35));
    // the same patches of kinds, rust and dead stems as the blades have (Meadow.shader)
    hay *= lerp(float3(0.78, 0.84, 0.72), float3(1.16, 1.12, 0.80), smoothstep(0.32, 0.68, LamFbm(p.xz * 0.24 + 200.0))) * lerp(0.72, 1.20, LamNoise(p.xz * 1.7 + 31.0));
    hay = lerp(hay, dot(hay, float3(0.3, 0.55, 0.15)) * float3(1.55, 0.96, 0.52), lerp(0.24, 0.08, smoothstep(30.0, 120.0, dist)) * smoothstep(0.50, 0.76, LamFbm(p.xz * 0.13 + 320.0)));
    // Far off the kinds run into one another: an old pasture is one dull green-brown, broken by tufts, not by coloured patches.
    hay = lerp(hay, dot(hay, float3(0.3, 0.55, 0.15)) * float3(0.86, 1.10, 0.46), 0.62 * smoothstep(35.0, 130.0, dist)) * lerp(1.0, 0.86, smoothstep(35.0, 130.0, dist));
    float off = smoothstep(3.0, 30.0, dist);
    // Last year's grass lies between the tussocks, matted, straw and grey-brown, with moss where it stays damp.
    float grainy = dot(color, float3(0.3, 0.55, 0.15)), matted = smoothstep(0.34, 0.60, LamNoise(p.xz * 1.9 + 3.0) * 0.6 + n3 * 0.4) * 0.80;
    float3 thatch = float3(0.112, 0.096, 0.052) * lerp(0.55, 1.45, saturate(grainy * 7.0)) * lerp(0.75, 1.2, LamNoise(p.xz * 0.7 + 40.0));
    color = lerp(color, lerp(lerp(lerp(color * float3(0.95, 0.86, 0.70), LamMeadowFar(p.xz) * 0.8, 0.35), thatch, matted), hay, off), sward * lerp(0.8, 0.95, off));
    ao *= lerp(1.0, 0.82, sward * (1.0 - off));
    // Silt and algae on the bed of still, deep water.
    color = lerp(color, float3(0.052, 0.050, 0.030), saturate((depth - 0.5) * 0.22) * 0.7);

    // Bend down to a stone and there is more to see, not less: grains, pits and cracks below the size of the scan's pixels.
    float bent = saturate(1.6 - dist * 0.55) * saturate(stony + rock);
    [branch] if (bent > 0.01)
    {
        float3 q = p * 5.3, qa = ddx(q), qb = ddy(q); float3 bw = pow(abs(N), 4.0); bw /= bw.x + bw.y + bw.z;
        #define LAM_GRAIN(k, o) (SAMPLE_TEXTURE2D_GRAD(_Rock_CH, sampler_LinearRepeatAniso8, q.xz * k + o, qa.xz * k, qb.xz * k).rgb * bw.y + SAMPLE_TEXTURE2D_GRAD(_Rock_CH, sampler_LinearRepeatAniso8, q.zy * k + o, qa.zy * k, qb.zy * k).rgb * bw.x + SAMPLE_TEXTURE2D_GRAD(_Rock_CH, sampler_LinearRepeatAniso8, q.xy * k + o, qa.xy * k, qb.xy * k).rgb * bw.z)
        const float3 lum3 = float3(0.3, 0.55, 0.15); float g1 = dot(LAM_GRAIN(1.0, 0.0), lum3), g2 = dot(LAM_GRAIN(3.7, 0.31), lum3);
        float fine = clamp(g1 / 0.20, 0.6, 1.5) * clamp(g2 / 0.20, 0.55, 1.6);
        color *= lerp(1.0, clamp(fine, 0.45, 1.8), bent * 0.8); smoothness *= lerp(1.0, 0.7, bent);
        float3 dpx = ddx(p), dpy = ddy(p); float gx = ddx(g2 + g1), gy = ddy(g2 + g1); float2 up2 = dpx.xz * gx / max(dot(dpx, dpx), 1e-8) + dpy.xz * gy / max(dot(dpy, dpy), 1e-8); nn -= clamp(up2 * 0.006, -0.5, 0.5) * bent;
    }

    // ---- water: waterline, rain and puddles
    float bank = max(1.0 - smoothstep(0.05, 0.75 + n3 * 0.4, edge), 1.0 - smoothstep(0.15, 0.9, sea));
    float shelter = lerp(1.0, 0.6, canopy);
    float porosity = lerp(0.85, 0.35, saturate(rock + hb[5] * 0.8));
    float wet = saturate(max(bank, _LamarioWeatherWetness * shelter * 0.9));
    float flat01 = saturate((N.y - 0.985) * 90.0);
    float hollow = smoothstep(0.52, 0.66, LamFbm(p.xz * 0.16 + 63.0) + (0.5 - height) * 0.10);
    float puddle = smoothstep(0.35, 0.95, _LamarioWeatherWetness) * flat01 * hollow * (1.0 - rock) * saturate(edge * 0.8 - 0.5) * lerp(1.0, 0.4, hb[2]);
    LamWet(color, smoothness, wet, porosity);
    smoothness = lerp(smoothness, min(smoothness, 0.50), (1.0 - hb[5]) * (1.0 - rock) * (1.0 - puddle));      // wet earth is dull between its puddles, no mirror
    color *= lerp(1.0, 0.55, puddle);
    smoothness = lerp(smoothness, 0.97, puddle);
    ao = lerp(ao, 1.0, puddle);

    // Footprints: their walls catch the light, their floor is packed and darker.
    [branch] if (_LamarioTouchInfo.w > 0.5 && dist < 12.0)
    {
        float soft = hb[0] * 0.022 + hb[1] * 0.045 + hb[2] * 0.030 + hb[3] * 0.008 + hb[5] * 0.012 + hb[6] * 0.055;
        const float e = 0.018;
        float pr = LamTouch(p.xz).b;
        float2 dig = float2(LamTouch(p.xz + float2(e, 0)).b - LamTouch(p.xz - float2(e, 0)).b, LamTouch(p.xz + float2(0, e)).b - LamTouch(p.xz - float2(0, e)).b);
        nn = nn * (1.0 - 0.45 * saturate(pr)) + dig * (soft / (2.0 * e) * 0.8);
        color *= 1.0 - 0.28 * saturate(pr) * saturate(soft * 30.0);
    }
    // The mounds and steps of the meadow, also where the mesh is too coarse to carry them.
    [branch] if (dist < 260.0)
    {
        float e = max(0.30, dist * 0.004), h0 = LamHummock(p.xz); float2 up = float2(LamHummock(p.xz + float2(e, 0)) - h0, LamHummock(p.xz + float2(0, e)) - h0) / e;
        nn -= up * lerp(0.9, 1.7, saturate(dist * 0.016 - 0.3)) * smoothstep(260.0, 120.0, dist); ao *= lerp(1.0, saturate(0.62 + h0 * 4.0), 0.8 * smoothstep(0.0, 0.05, h0));
    }
    // Where a stem stands in the ground light hardly gets in.
    float tight = LamMeadowFoot(p.xz); tight *= tight; tight *= tight; ao *= lerp(1.0, 0.70, tight); color *= lerp(1.0, 0.90, tight * tight);      // a hint only: the screen-space shade now gives the real contact, and a painted dark disc round each trunk read as a black collar
    float3 n = float3(N.x + nn.x, N.y, N.z + nn.y);
    n = normalize(lerp(normalize(n), rockN, rock));
    float2 rings = puddle > 0.05 && _LamarioWeatherRain > 0.02 ? LamPuddleRings(p.xz, _LamarioWeatherRain, _Time.y) : 0.0;
    n = normalize(lerp(n, normalize(float3(rings.x, 1.0, rings.y)), puddle * 0.95));


    surface.seep = 0.0;
    surface.color = saturate(color);
    surface.normal = n;
    surface.flatNormal = N;
    surface.canopy = canopy;
    surface.crevice = (1.0 - puddle) * saturate(1.3 - dist / 40.0);
    surface.smoothness = LamStableSmoothness(saturate(smoothness), n);
    surface.occlusion = saturate(ao) * (_LamSkylightOn > 0.5 ? 1.0 : lerp(1.0, 0.75, canopy));
    surface.through = 0.0;
}

float4 LamForward(Varyings i, bool front : SV_IsFrontFace) : SV_Target
{
    LamSurface s = (LamSurface)0;
    LamGround(i, s);
    if (!front) { s.color = float3(0.030, 0.024, 0.017); s.occlusion = 0.15; s.smoothness = 0.05; }      // earth, seen from under an overhang
    return float4(LamShade(s, i.positionWS, i.positionCS), 1.0);
}

half4 LamDepthOnly(Varyings i) : SV_Target { return i.positionCS.z; }

half4 LamDepthNormals(Varyings i) : SV_Target
{
    float3 n = normalize(i.normalWS);
    #if defined(_GBUFFER_NORMALS_OCT)
    return half4(PackFloat2To888(saturate(PackNormalOctQuadEncode(n) * 0.5 + 0.5)), 0.0);
    #else
    return half4(n, 0.0);
    #endif
}
