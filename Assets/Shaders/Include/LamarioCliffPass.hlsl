// Solid rock. The mesh carries the beds, joints and overhangs; close to the eye the scanned height raises every grain of it.
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Assets/Shaders/Include/LamarioLighting.hlsl"
#include "Assets/Shaders/Include/LamarioLayers.hlsl"
#if defined(LAM_SHADOW)
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
float3 _LightDirection;
#endif
TEXTURE2D(_Cliff_CH); TEXTURE2D(_Cliff_NOS);
TEXTURE2D(_Wall_CH); TEXTURE2D(_Wall_NOS);
TEXTURE2D(_Lichen_CH); TEXTURE2D(_Lichen_NOS);
TEXTURE2D(_Moss_CH); TEXTURE2D(_Moss_NOS);
TEXTURE2D(_Turf_CH); TEXTURE2D(_Turf_NOS);

struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; float4 on : TEXCOORD1; };   // uv: x = open sky 0..1, y = metres from the cliff's rim; on: where on the scanned wall (xy = moved along and up, zw = the way the slope faces)
struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; float3 normalWS : TEXCOORD1; float2 uv : TEXCOORD2; float4 on : TEXCOORD3; };

static const float CliffScale = 0.36, LichenScale = 0.31, CliffRelief = 0.07, WallRelief = 0.40, CliffNear = 34.0;

Varyings LamProject(float3 p, float3 n, float2 uv, float4 on)
{
    Varyings o;
    o.positionWS = p; o.normalWS = n; o.uv = uv; o.on = on;
    #if defined(LAM_SHADOW)
    o.positionCS = ApplyShadowClamping(TransformWorldToHClip(ApplyShadowBias(p - n * 0.06, n, _LightDirection)));
    #else
    o.positionCS = TransformWorldToHClip(p);
    #endif
    return o;
}

Varyings Vert(Attributes v) { return LamProject(TransformObjectToWorld(v.positionOS.xyz), TransformObjectToWorldNormal(v.normalOS), v.uv, v.on); }

float3 LamSides(float3 N) { float3 b = pow(abs(N), 5.0); b = max(b - 0.04, 0.0); return b / max(b.x + b.y + b.z, 1e-4); }

// The two sides (of four) from which the scanned wall is laid on here, the same as in rock.py. t = unit vector along the wall.
void LamWallSides(float3 p, float4 on, out float3 uvA, out float3 uvB, out float2 tA, out float2 tB)
{
    float a = fmod(atan2(on.w, on.z) / 0.7853981634 + 8.0, 4.0), k = floor(a), f = saturate((a - k - 0.5) * 3.2 + 0.5);
    f = f * f * (3.0 - 2.0 * f);
    float k2 = fmod(k + 1.0, 4.0);
    sincos(k * 0.7853981634, tA.x, tA.y); sincos(k2 * 0.7853981634, tB.x, tB.y); tA.x = -tA.x; tB.x = -tB.x;
    float2 size = 1.0 / float2(64.0, 32.0);
    uvA = float3((float2(dot(tA, p.xz) + 17.3 * k, p.y) + on.xy) * size, 1.0 - f);
    uvB = float3((float2(dot(tB, p.xz) + 17.3 * k2, p.y) + on.xy) * size, f);
}

// Where the surface is seen from the side the scan was taken. Tops of ledges and flanks of clefts would draw it out into streaks:
// those carry the small scan alone, which is laid on from every side.
float LamWallHold(float3 N, float4 on)
{
    float2 f = on.zw / max(length(on.zw), 1e-3);
    return smoothstep(0.62, 0.86, abs(dot(N.xz, f)));
}

float LamCliffHeight(float3 p, float3 N, float lod)
{
    float3 b = LamSides(N), q = p * CliffScale;
    float h = 0.0;
    [branch] if (b.x > 0.02) h += LamHexHeight(_Cliff_CH, q.zy, lod) * b.x;
    [branch] if (b.y > 0.02) h += LamHexHeight(_Cliff_CH, q.xz, lod) * b.y;
    [branch] if (b.z > 0.02) h += LamHexHeight(_Cliff_CH, q.xy, lod) * b.z;
    return h;
}

struct LamPatch { float edge[3] : SV_TessFactor; float inside : SV_InsideTessFactor; };
struct LamCorner { float3 positionWS : INTERNALTESSPOS; float3 normalWS : NORMAL; float2 uv : TEXCOORD0; float4 on : TEXCOORD1; };

LamCorner LamCornerVert(Attributes v)
{
    LamCorner o;
    o.positionWS = TransformObjectToWorld(v.positionOS.xyz); o.normalWS = TransformObjectToWorldNormal(v.normalOS); o.uv = v.uv; o.on = v.on;
    return o;
}

float LamSpacing(float dist) { return max(0.022, dist * 0.0058); }

float LamSplit(float3 a, float3 b)
{
    float3 ab = b - a;
    float d = distance(_WorldSpaceCameraPos, a + ab * saturate(dot(_WorldSpaceCameraPos - a, ab) / max(dot(ab, ab), 1e-6)));
    return d > CliffNear ? 1.0 : clamp(length(ab) / LamSpacing(d), 1.0, 40.0);
}

LamPatch LamSplits(InputPatch<LamCorner, 3> c)
{
    LamPatch o;
    float3 mid = (c[0].positionWS + c[1].positionWS + c[2].positionWS) / 3.0;
    float reach = max(distance(mid, c[0].positionWS), max(distance(mid, c[1].positionWS), distance(mid, c[2].positionWS))) + 0.2;
    float4 k = TransformWorldToHClip(mid);
    float2 margin = reach * 1.5 * float2(abs(UNITY_MATRIX_P._m00), abs(UNITY_MATRIX_P._m11));
    bool seen = k.w > -reach && abs(k.x) < k.w + margin.x + reach && abs(k.y) < k.w + margin.y + reach;
    // Its back is never seen: rock is solid.
    float3 n = c[0].normalWS + c[1].normalWS + c[2].normalWS;
    seen = seen && dot(normalize(n), normalize(_WorldSpaceCameraPos - mid)) > -0.45;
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
    float2 uv = c[0].uv * b.x + c[1].uv * b.y + c[2].uv * b.z;
    float3 at = p;
    float dist = distance(p, _WorldSpaceCameraPos), near = smoothstep(CliffNear, CliffNear * 0.55, dist);
    if (near > 0.0) p += n * ((LamCliffHeight(p, n, max(0.0, log2(LamSpacing(dist) * 0.5 * 2048.0 * CliffScale))) - 0.55) * CliffRelief * near);
    float4 on = c[0].on * b.x + c[1].on * b.y + c[2].on * b.z;
    [branch] if (near > 0.0)
    {
        float3 uA, uB; float2 tA, tB; LamWallSides(at, on, uA, uB, tA, tB);
        float l = max(0.0, log2(LamSpacing(dist) * 32.0)), w = 0.0;
        if (uA.z > 0.01) w += SAMPLE_TEXTURE2D_LOD(_Wall_CH, sampler_LinearRepeatAniso8, uA.xy, l).a * uA.z;
        if (uB.z > 0.01) w += SAMPLE_TEXTURE2D_LOD(_Wall_CH, sampler_LinearRepeatAniso8, uB.xy, l).a * uB.z;
        p += n * ((w - 0.5) * WallRelief * near * LamWallHold(n, on));
    }
    return LamProject(p, n, uv, on);
}

#if !defined(LAM_SHADOW)
// One scanned surface laid on from the side the rock faces.
LamLayer LamFace(TEXTURE2D(ch), TEXTURE2D(nos), float3 p, float3 dx, float3 dy, float3 N, float3 b, float scale, float crisp, out float3 tilt)
{
    LamLayer o = (LamLayer)0;
    tilt = 0.0;
    float3 q = p * scale, qx = dx * scale, qy = dy * scale;
    [branch] if (b.x > 0.02) { LamLayer s = LamHex(TEXTURE2D_ARGS(ch, sampler_LinearRepeatAniso8), nos, q.zy, qx.zy, qy.zy, crisp);
        o.color += s.color * b.x; o.height += s.height * b.x; o.ao += s.ao * b.x; o.smooth += s.smooth * b.x; tilt += float3(0, s.n.y, s.n.x) * b.x; }
    [branch] if (b.y > 0.02) { LamLayer s = LamHex(TEXTURE2D_ARGS(ch, sampler_LinearRepeatAniso8), nos, q.xz, qx.xz, qy.xz, crisp);
        o.color += s.color * b.y; o.height += s.height * b.y; o.ao += s.ao * b.y; o.smooth += s.smooth * b.y; tilt += float3(s.n.x, 0, s.n.y) * b.y; }
    [branch] if (b.z > 0.02) { LamLayer s = LamHex(TEXTURE2D_ARGS(ch, sampler_LinearRepeatAniso8), nos, q.xy, qx.xy, qy.xy, crisp);
        o.color += s.color * b.z; o.height += s.height * b.z; o.ao += s.ao * b.z; o.smooth += s.smooth * b.z; tilt += float3(s.n.x, s.n.y, 0) * b.z; }
    return o;
}

float4 LamForward(Varyings i) : SV_Target
{
    float3 p = i.positionWS, N = normalize(i.normalWS);
    float3 world = LamWorldMap(p.xz);
    float dist = distance(p, _WorldSpaceCameraPos);
    float crisp = 1.0 - smoothstep(14.0, 80.0, dist);
    float3 dx = ddx(p), dy = ddy(p), tilt, tilt2, tilt3;
    // Which side a scan is laid on from follows the shape that is really there, not the smooth normal of the coarse mesh: under
    // overhangs and on lips the two differ, and the picture was drawn out into curtains.
    float3 Ng = cross(dy, dx); Ng *= (dot(Ng, _WorldSpaceCameraPos - p) < 0.0 ? -1.0 : 1.0) / max(length(Ng), 1e-12);
    float3 Nb = normalize(N + Ng * (4.0 * (1.0 - smoothstep(CliffNear * 0.55, CliffNear * 1.6, dist))) + 1e-5), b = LamSides(Nb);

    LamLayer rock = LamFace(_Cliff_CH, _Cliff_NOS, p, dx, dy, N, b, CliffScale, crisp, tilt);
    // Scanned cliffs, the same that gave the mesh its shape: 64 pixels a metre, with the grain of the first scan on top.
    float3 uA, uB; float2 tA, tB; LamWallSides(p, i.on, uA, uB, tA, tB);
    float2 size = 1.0 / float2(64.0, 32.0);
    float4 wallC = 0.0, wallN = 0.0; tilt2 = 0.0;
    [branch] if (uA.z > 0.01)
    {
        float2 gx = float2(dot(tA, dx.xz), dx.y) * size, gy = float2(dot(tA, dy.xz), dy.y) * size;
        float4 k = SAMPLE_TEXTURE2D_GRAD(_Wall_NOS, sampler_LinearRepeatAniso8, uA.xy, gx, gy); float2 t = k.xy * 2.0 - 1.0; t /= max(sqrt(saturate(1.0 - dot(t, t))), 0.35);
        wallC += SAMPLE_TEXTURE2D_GRAD(_Wall_CH, sampler_LinearRepeatAniso8, uA.xy, gx, gy) * uA.z; wallN += k * uA.z; tilt2 += float3(tA.x * t.x, t.y, tA.y * t.x) * uA.z;
    }
    [branch] if (uB.z > 0.01)
    {
        float2 gx = float2(dot(tB, dx.xz), dx.y) * size, gy = float2(dot(tB, dy.xz), dy.y) * size;
        float4 k = SAMPLE_TEXTURE2D_GRAD(_Wall_NOS, sampler_LinearRepeatAniso8, uB.xy, gx, gy); float2 t = k.xy * 2.0 - 1.0; t /= max(sqrt(saturate(1.0 - dot(t, t))), 0.35);
        wallC += SAMPLE_TEXTURE2D_GRAD(_Wall_CH, sampler_LinearRepeatAniso8, uB.xy, gx, gy) * uB.z; wallN += k * uB.z; tilt2 += float3(tB.x * t.x, t.y, tB.y * t.x) * uB.z;
    }
    // The scanned wall has a point every centimetre and a half. Within arm's reach that is a blur, so there it only gives the
    // broad colour, and the small scan, ten times as sharp, gives everything finer.
    float close = 1.0 - smoothstep(1.2, 7.0, dist);
    float side = LamWallHold(Nb, i.on);
    float3 grain = rock.color / max(dot(rock.color, float3(0.3, 0.55, 0.15)), 0.02);
    float bright = dot(rock.color, float3(0.3, 0.55, 0.15)) / 0.125;
    float3 c = lerp(rock.color * 0.9, wallC.rgb * lerp(1.0, clamp(bright, 0.45, 1.8), lerp(0.62, 1.0, close) * crisp) * lerp(1.0, grain, lerp(0.15, 0.6, close)), side * lerp(1.0, 0.72, close));
    float ao = lerp(rock.ao, wallN.b * lerp(1.0, rock.ao, lerp(0.7, 1.0, close) * crisp), side), smoothness = lerp(rock.smooth * 0.55, wallN.a, 0.5 * side);
    tilt2 *= side * lerp(1.0, 0.6, close); tilt *= lerp(1.0, lerp(0.65, 1.15, close), side);

    // Beds of slightly different stone, dipping and folded like the mesh.
    float bed = p.y + i.on.y;
    float thick = LamNoise(float2(bed * 0.33, 7.3));
    c *= lerp(float3(0.88, 0.86, 0.85), float3(1.14, 1.10, 1.03), thick);
    float n2 = LamFbm(p.xz * 0.13 + p.y * 0.09), n3 = LamFbm(float2(p.x + p.z, p.y * 1.3 + p.x * 0.2) * 1.1);

    // Rain washes soot-black and pale streaks down the faces, in lines that stay where the water runs.
    float across = (uA.z > 0.5 ? uA.x : uB.x) * 64.0;                 // along the wall, the same however the surface bends
    float streak = LamFbm(float2(across * 0.9 + n2 * 2.0, p.y * 0.045 + 3.0)), fine = LamNoise(float2(across * 5.5, p.y * 0.22));
    float wall = saturate(1.0 - abs(Nb.y) * 1.3);
    c *= lerp(1.0, lerp(0.55, 1.08, smoothstep(0.30, 0.60, streak + (fine - 0.5) * 0.16)), wall * 0.85);

    // Lichen where sun and rain reach it; moss and soil on ledges and in the damp.
    LamLayer lichen = LamFace(_Lichen_CH, _Lichen_NOS, p, dx, dy, N, b, LichenScale, crisp, tilt3);
    float open = saturate(i.uv.x);
    float damp = saturate(world.r * 0.6 + (1.0 - saturate(world.g * 0.05)) * 0.4 + saturate(N.z) * 0.35);       // shade, water, the north side
    float wl = smoothstep(0.50, 0.68, n2 * 0.7 + n3 * 0.35 + damp * 0.10 + (lichen.height - rock.height) * 0.12) * smoothstep(0.30, 0.55, open) * smoothstep(-0.55, 0.05, N.y + (n3 - 0.5) * 0.3) * 0.95;      // it needs light: none on undersides
    c = lerp(c, lichen.color * lerp(0.75, 1.1, thick), wl); ao = lerp(ao, lichen.ao, wl); tilt = lerp(tilt, tilt3, wl); smoothness = lerp(smoothness, lichen.smooth * 0.5, wl);
    float ledge = (N.y * 1.1 - 0.93) * 2.2 + (n3 - 0.5) * 1.1 + (0.5 - rock.height) * 1.3 + damp * 0.35 + (n2 - 0.5) * 1.2;
    ledge = saturate(ledge * 3.0) * smoothstep(0.55, 0.72, N.y) * step(-41.0 + n2 * 2.0, p.y);
    [branch] if (ledge > 0.01)
    {
        // Earth gathers in the hollows, moss at its edge, thin turf where there is enough of it.
        LamLayer m = LamHex(TEXTURE2D_ARGS(_Moss_CH, sampler_LinearRepeatAniso8), _Moss_NOS, p.xz * 0.65, dx.xz * 0.65, dy.xz * 0.65, crisp);
        LamLayer t = LamHex(TEXTURE2D_ARGS(_Turf_CH, sampler_LinearRepeatAniso8), _Turf_NOS, p.xz * 0.42, dx.xz * 0.42, dy.xz * 0.42, crisp);
        float turf = saturate((ledge - 0.75) * 4.0 + (t.height - m.height));
        c = lerp(c, lerp(m.color * float3(0.72, 0.74, 0.62), t.color * 0.9, turf), ledge); ao = lerp(ao, lerp(m.ao, t.ao, turf), ledge);
        smoothness = lerp(smoothness, 0.1, ledge); tilt = lerp(tilt, float3(m.n.x, 0, m.n.y), ledge);
    }

    // Water: spray and tide at the foot of sea cliffs, waterlines, seeps under the ledges, rain.
    float sea = p.y - (-42.0 + _LamarioTideOffset);
    float splash = 1.0 - smoothstep(0.5, 2.2 + n3 * 1.6, sea);
    c = lerp(c, c * float3(0.42, 0.45, 0.36), splash * step(world.b, 900.0) * 0.8);
    c = lerp(c, float3(0.030, 0.036, 0.016), saturate(1.0 - abs(sea - 0.35) * 1.6) * 0.6 * n3);                 // weed line
    float seep = smoothstep(0.62, 0.74, LamFbm(float2(across * 0.35 + 40.0, p.y * 0.02))) * wall * saturate(open * 1.4 - 0.2);
    float rain = _LamarioWeatherWetness * saturate(0.55 + N.y * 0.9) * lerp(1.0, 0.7, world.r);
    // In rain the water gathers into threads that run down the face.
    float runs = _LamarioWeatherRain * wall * smoothstep(0.55, 0.78, LamNoise(float2(across * 3.1 + n2 * 3.0, p.y * 0.35 + _Time.y * 1.1)) * 0.6 + LamNoise(float2(across * 7.0, p.y * 0.8 + _Time.y * 2.3)) * 0.4);
    float wet = saturate(max(max(splash, seep * 0.8), max(rain, runs)));
    LamWet(c, smoothness, wet, lerp(0.45, 0.8, ledge));
    smoothness = lerp(smoothness, 0.93, runs * 0.8);

    float3 n = normalize(N + tilt * lerp(1.0, 0.55, runs) + tilt2 * (1.0 - 0.6 * wl) * (1.0 - 0.8 * ledge));
    LamSurface s = (LamSurface)0;
    s.color = saturate(c);
    s.normal = n;
    s.flatNormal = N;
    s.canopy = world.r * saturate(open + 0.2);
    s.crevice = 0.75 * saturate(1.3 - dist / 60.0);
    s.smoothness = LamStableSmoothness(saturate(smoothness), n);
    s.occlusion = saturate(ao) * lerp(0.32, 1.0, open) * lerp(1.0, 0.75, world.r);
    s.through = 0.0;
    return float4(LamShade(s, p, i.positionCS), 1.0);
}

half4 LamDepthNormals(Varyings i) : SV_Target
{
    float3 n = normalize(i.normalWS);
    #if defined(_GBUFFER_NORMALS_OCT)
    return half4(PackFloat2To888(saturate(PackNormalOctQuadEncode(n) * 0.5 + 0.5)), 0.0);
    #else
    return half4(n, 0.0);
    #endif
}
#endif
half4 LamDepthOnly(Varyings i) : SV_Target { return i.positionCS.z; }
