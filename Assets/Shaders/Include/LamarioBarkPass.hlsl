// Bark with real depth. The scan is wrapped around the stem (FarForest passes the line the stem follows) and close to the eye
// every ridge and furrow of it is raised; branches carry the same bark by their own picture coordinates.
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Assets/Shaders/Include/LamarioLighting.hlsl"
#include "Assets/Shaders/Include/LamarioLayers.hlsl"
#include "Assets/Shaders/Include/LamarioMeadow.hlsl"
#if defined(LAM_SHADOW)
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
float3 _LightDirection;
#endif
TEXTURE2D(_Bark_CH); TEXTURE2D(_Bark_NOS);
TEXTURE2D(_Moss_CH); TEXTURE2D(_Moss_NOS);
CBUFFER_START(UnityPerMaterial)
    float4 _Wind, _Tile, _Tint;       // _Tile: width and height of the scan (m), depth of its relief (m), share of trees with moss
CBUFFER_END
// ---- per species and mesh, from FarForest
float4x4 _PartFromTree;
float4 _BranchUV;                     // xy = scan per picture unit along and around, z = 1: the picture runs along u

#include "Assets/Shaders/Include/LamarioWind.hlsl"
static const float BarkNear = 15.0;

struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float4 tangentOS : TANGENT; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
struct LamCorner
{
    float3 positionWS : INTERNALTESSPOS;
    float3 normalWS   : NORMAL;
    float3 tree       : TEXCOORD0;    // place on the tree in its own metres
    float4 tangentWS  : TEXCOORD1;
    float3 aroundWS   : TEXCOORD2;    // direction around the stem
    float3 upWS       : TEXCOORD3;
    float4 uv         : TEXCOORD4;    // xy = branch picture, zw = where the tree stands
};
struct Varyings
{
    float4 positionCS : SV_POSITION;
    float3 positionWS : TEXCOORD5;
    float3 normalWS   : NORMAL;
    float3 tree       : TEXCOORD0;
    float4 tangentWS  : TEXCOORD1;
    float3 aroundWS   : TEXCOORD2;
    float3 upWS       : TEXCOORD3;
    float4 uv         : TEXCOORD4;
};


// 1 on the stem, 0 on branches; and the picture coordinates around it
float LamOnStem(float3 q, float2 id, out float2 uv)
{
    id = round(id);
    float3 s = LamStem(max(q.y, 0.0));
    float2 d = q.xz - s.xy;
    float r = length(d);
    uv = float2(atan2(d.y, d.x) * 0.15915494 * _StemInfo.y + LamHash(id * 3.7) * 7.0, q.y / _Tile.y + LamHash(id * 5.3 + 2.0) * 9.0);
    return smoothstep(2.3, 1.6, r / max(s.z, 0.02)) * smoothstep(_StemInfo.x, _StemInfo.x * 0.85, q.y) * step(0.03, s.z);
}

// The stem's own skin faces away from its axis. What faces elsewhere is a limb or its stub, and wears its own bark (the spreading foot excepted).
float LamSkin(float3 N, float3 around, float3 up, float y) { float3 o = cross(up, around); return lerp(smoothstep(0.50, 0.80, abs(dot(N, o)) * rsqrt(max(dot(o, o), 1e-6))), 1.0, smoothstep(1.7, 1.0, y)); }

// The scan repeats every metre or so, and the same knot over and over gives it away: two shifted copies take turns up the stem.
float2 LamOther(float2 uv) { return float2(uv.x + 0.37, uv.y * 0.93 + 0.41); }
float LamTurns(float2 uv, float2 id, float ha, float hb) { return smoothstep(0.42, 0.58, LamNoise(float2(uv.x * 2.0, uv.y * 1.3) + round(id) * 0.13) + (hb - ha) * 0.25); }

// How far the foot of a stem reaches out beyond its radius, in radii: a swelling all round, and four to seven roots of unequal strength.
float LamFlare(float ang, float y, float rad, float id)
{
    float n = 5.0 + floor(frac(id * 3.71) * 4.0), bent = ang + 0.35 * sin(ang + id) + 0.22 * sin(ang * 2.0 + id * 1.7);
    float own = 0.55 + 0.45 * sin(round((bent * n + id) / 6.2832) * 2.4 + id * 5.0), rib = (0.5 + 0.5 * cos(bent * n + id)) * own;
    return (0.18 + 0.26 * rib) * exp(-y / (0.12 + rad * 2.1)) + 0.60 * rib * exp(-y / (0.06 + rad * 0.8));      // folds of one trunk, never separate legs
}
// Roots grew into the ground that is there: up to knee height the foot of a tree takes the shape of the land, and roots that reach out lie down on it.
float3 LamRoots(float3 p, float3 tree, inout float3 n)
{
    float stands = normalize(mul((float3x3)UNITY_MATRIX_M, mul((float3x3)_PartFromTree, float3(0, 1, 0)))).y; if (stands < 0.6) return p;      // it fell
    if (_StemInfo.x > 0.1)
    {
        // A stem widens into its roots: in ribs, not as a cone.
        float3 st = LamStem(max(tree.y, 0.0)); float2 d = tree.xz - st.xy; float r = length(d); float3 out3 = mul((float3x3)UNITY_MATRIX_M, mul((float3x3)_PartFromTree, float3(d.x, 0, d.y)));
        float id = LamHash(floor(float2(UNITY_MATRIX_M._m03, UNITY_MATRIX_M._m23) * 7.0)) * 6.28, ang = r > 1e-3 ? atan2(d.y, d.x) : 0.0;
        float y0 = max(tree.y, 0.0), on = step(r, st.z * 2.6) * step(0.03, st.z) * step(y0, 3.0);
        [branch] if (on > 0.0 && r > 1e-3)
        {
            float f = LamFlare(ang, y0, st.z, id), da = (LamFlare(ang + 0.12, y0, st.z, id) - LamFlare(ang - 0.12, y0, st.z, id)) / 0.24, dy = (LamFlare(ang, y0 + 0.06, st.z, id) - f) / 0.06;
            float scale = st.z / r; p += out3 * (f * scale);
            // the light has to see the ribs too
            float3 o3 = normalize(out3), a3 = normalize(mul((float3x3)UNITY_MATRIX_M, mul((float3x3)_PartFromTree, float3(-d.y, 0, d.x))));
            n = normalize(n - a3 * (da / (1.0 + f)) * 0.8 - float3(0, 1, 0) * clamp(dy * st.z, -2.0, 0.0) * 0.8 * saturate(dot(n, o3) + 0.4));
        }
    }
    float low = 1.0 - smoothstep(0.15, 1.15, tree.y);
    if (low <= 0.0 || _LamMeadowInfo.x < 0.5 || _StemInfo.x < 0.1) return p;
    float3 s = LamStem(0.0); float out_ = saturate((length(tree.xz - s.xy) - s.z * 1.7) / max(s.z * 2.5, 0.12));
    float size = length(mul((float3x3)UNITY_MATRIX_M, mul((float3x3)_PartFromTree, float3(0, 1, 0))));
    float y = LamMeadowHeight(p.xz) - 0.04 + tree.y * size * (1.0 - 0.60 * out_) - 0.02 * out_;
    if (abs(y - p.y) < 3.0) p.y = lerp(p.y, y, low);
    return p;
}

LamCorner LamCornerVert(Attributes v)
{
    LamCorner o;
    UNITY_SETUP_INSTANCE_ID(v);
    float3 pivot = float3(UNITY_MATRIX_M._m03, UNITY_MATRIX_M._m13, UNITY_MATRIX_M._m23);
    float3 p = TransformObjectToWorld(v.positionOS.xyz), n = TransformObjectToWorldNormal(v.normalOS);
    o.tree = mul(_TreeFromPart, float4(v.positionOS.xyz, 1.0)).xyz;
    p = LamRoots(p, o.tree, n);
    float3 still = p;
    float free = LamFree(o.tree, still, pivot);
    if (_Wind.x > 0.0) p += LamWindOffset(p, n, pivot, _Time.y, free);
    p += LamBrush(still, pivot) * saturate(free * 1.5);
    o.positionWS = p; o.normalWS = n;
    o.tangentWS = float4(TransformObjectToWorldDir(v.tangentOS.xyz), v.tangentOS.w * GetOddNegativeScale());
    float2 d = o.tree.xz - LamStem(max(o.tree.y, 0.0)).xy;
    float3 around = float3(-d.y, 0.0, d.x);
    o.aroundWS = TransformObjectToWorldDir(mul((float3x3)_PartFromTree, around / max(length(d), 1e-4)));
    o.upWS = TransformObjectToWorldDir(mul((float3x3)_PartFromTree, float3(0, 1, 0)));
    float2 uv = _BranchUV.z > 0.5 ? v.uv.yx : v.uv.xy;
    o.uv = float4(uv * _BranchUV.xy, floor(pivot.xz * 7.0));
    return o;
}

Varyings LamProject(LamCorner c, float3 p)
{
    Varyings o;
    o.positionWS = p; o.normalWS = c.normalWS; o.tree = c.tree; o.tangentWS = c.tangentWS; o.aroundWS = c.aroundWS; o.upWS = c.upWS; o.uv = c.uv;
    #if defined(LAM_SHADOW)
    o.positionCS = ApplyShadowClamping(TransformWorldToHClip(ApplyShadowBias(p, c.normalWS, _LightDirection)));
    #else
    o.positionCS = TransformWorldToHClip(p);
    #endif
    return o;
}
Varyings Vert(Attributes v) { LamCorner c = LamCornerVert(v); return LamProject(c, c.positionWS); }

struct LamPatch { float edge[3] : SV_TessFactor; float inside : SV_InsideTessFactor; };
float LamSpacing(float dist) { return max(0.006, dist * 0.0042); }
float LamSplit(LamCorner a, LamCorner b)
{
    float2 unused;
    float on = max(LamOnStem(a.tree, a.uv.zw, unused), LamOnStem(b.tree, b.uv.zw, unused));
    float3 ab = b.positionWS - a.positionWS;
    float d = distance(_WorldSpaceCameraPos, a.positionWS + ab * saturate(dot(_WorldSpaceCameraPos - a.positionWS, ab) / max(dot(ab, ab), 1e-6)));
    return d > BarkNear || on < 0.01 ? 1.0 : clamp(length(ab) / LamSpacing(d), 1.0, 60.0);
}
LamPatch LamSplits(InputPatch<LamCorner, 3> c)
{
    LamPatch o;
    float3 mid = (c[0].positionWS + c[1].positionWS + c[2].positionWS) / 3.0;
    float reach = max(distance(mid, c[0].positionWS), max(distance(mid, c[1].positionWS), distance(mid, c[2].positionWS))) + 0.06;
    float4 k = TransformWorldToHClip(mid);
    float2 margin = reach * 1.5 * float2(abs(UNITY_MATRIX_P._m00), abs(UNITY_MATRIX_P._m11));
    bool seen = k.w > -reach && abs(k.x) < k.w + margin.x + reach && abs(k.y) < k.w + margin.y + reach;
    float3 V = normalize(_WorldSpaceCameraPos - mid);
    seen = seen && max(dot(c[0].normalWS, V), max(dot(c[1].normalWS, V), dot(c[2].normalWS, V))) > -0.6;
    o.edge[0] = seen ? LamSplit(c[1], c[2]) : 0.0;
    o.edge[1] = seen ? LamSplit(c[2], c[0]) : 0.0;
    o.edge[2] = seen ? LamSplit(c[0], c[1]) : 0.0;
    o.inside = seen ? max(o.edge[0], max(o.edge[1], o.edge[2])) : 0.0;
    return o;
}
[domain("tri")] [partitioning("fractional_odd")] [outputtopology("triangle_cw")] [outputcontrolpoints(3)] [patchconstantfunc("LamSplits")]
LamCorner LamHull(InputPatch<LamCorner, 3> c, uint id : SV_OutputControlPointID) { return c[id]; }

[domain("tri")]
Varyings LamDomain(LamPatch f, OutputPatch<LamCorner, 3> c, float3 at : SV_DomainLocation)
{
    LamCorner o;
    #define LAM_MIX(field) o.field = c[0].field * at[0] + c[1].field * at[1] + c[2].field * at[2]
    LAM_MIX(positionWS); LAM_MIX(normalWS); LAM_MIX(tree); LAM_MIX(tangentWS); LAM_MIX(aroundWS); LAM_MIX(upWS); LAM_MIX(uv);
    o.uv.zw = c[0].uv.zw; o.tangentWS.w = c[0].tangentWS.w;
    o.normalWS = normalize(o.normalWS);
    float3 p = o.positionWS;
    float dist = distance(p, _WorldSpaceCameraPos), near = smoothstep(BarkNear, BarkNear * 0.55, dist);
    [branch] if (near > 0.0)
    {
        float2 uv;
        float on = LamOnStem(o.tree, o.uv.zw, uv) * LamSkin(o.normalWS, o.aroundWS, o.upWS, o.tree.y);
        // Twigs that leave the stem are not swollen by its ridges and burls.
        float3 mid = LamStem(max(o.tree.y, 0.0)); on *= max(smoothstep(1.7, 1.0, o.tree.y), smoothstep(1.55, 1.2, length(o.tree.xz - mid.xy) / max(mid.z, 0.02)));
        float lod = max(0.0, log2(LamSpacing(dist) * 0.5 * 2048.0 / _Tile.x));
        if (on > 0.0)
        {
            // Only the ridges stand out. The broad swells of the scan would bend the outline of the whole stem.
            float2 u2 = LamOther(uv);
            float ha = SAMPLE_TEXTURE2D_LOD(_Bark_CH, sampler_LinearRepeatAniso8, uv, lod).a, hb = SAMPLE_TEXTURE2D_LOD(_Bark_CH, sampler_LinearRepeatAniso8, u2, lod).a;
            float la = SAMPLE_TEXTURE2D_LOD(_Bark_CH, sampler_LinearRepeatAniso8, uv, 7.0).a, lb = SAMPLE_TEXTURE2D_LOD(_Bark_CH, sampler_LinearRepeatAniso8, u2, 7.0).a;
            p += o.normalWS * (lerp(ha - la, hb - lb, LamTurns(uv, o.uv.zw, ha, hb)) * _Tile.z * on * near * saturate(LamStem(max(o.tree.y, 0.0)).z * 5.0));
            // Burls and healed limbs: no stem is a turned pole.
            float3 st = LamStem(max(o.tree.y, 0.0)); float2 d = (o.tree.xz - st.xy) / max(st.z, 0.02); float k = o.tree.y * 0.9 + o.uv.z * 0.13;
            p += o.normalWS * (st.z * 0.13 * smoothstep(0.55, 0.80, (LamNoise(float2(d.x * 1.1 + o.uv.z * 0.13, k)) * 0.5 + LamNoise(float2(d.y * 1.1 + o.uv.w * 0.17, k + 31.0)) * 0.5)) * on * near);
        }
    }
    return LamProject(o, p);
}

#if !defined(LAM_SHADOW)
float3 LamSafe(float3 v, float3 otherwise) { float l = dot(v, v); return l > 1e-6 && l < 1e6 ? v * rsqrt(l) : otherwise; }

float4 LamForward(Varyings i) : SV_Target
{
    float3 p = i.positionWS, N = LamSafe(i.normalWS, float3(0, 1, 0));
    float2 id = round(i.uv.zw), su;      // exact: the smallest difference between pixels would scramble the hashes below
    float on = LamOnStem(i.tree, id, su) * smoothstep(0.86, 0.60, abs(dot(N, normalize(i.aroundWS + 1e-5)))) * LamSkin(N, i.aroundWS, i.upWS, i.tree.y);       // a limb leaving the stem wears its own bark
    float2 sx = ddx(su), sy = ddy(su), bx = ddx(i.uv.xy), by = ddy(i.uv.xy);
    sx.x -= round(sx.x / _StemInfo.y) * _StemInfo.y; sy.x -= round(sy.x / _StemInfo.y) * _StemInfo.y;      // where the picture closes behind the stem
    LamLayer a = LamPlain(_Bark_CH, _Bark_NOS, su, sx, sy), a2 = LamPlain(_Bark_CH, _Bark_NOS, LamOther(su), sx * float2(1.0, 0.93), sy * float2(1.0, 0.93)), b = LamPlain(_Bark_CH, _Bark_NOS, i.uv.xy + id * 0.37, bx, by);
    float turns = LamTurns(su, id, a.height, a2.height);
    a.color = lerp(a.color, a2.color, turns); a.n = lerp(a.n, a2.n, turns); a.height = lerp(a.height, a2.height, turns); a.ao = lerp(a.ao, a2.ao, turns); a.smooth = lerp(a.smooth, a2.smooth, turns);
    // The broad stains of the scan come back with every copy and wind round a thick stem like the stripes of a barber's pole: levelled out.
    float3 stain = lerp(SAMPLE_TEXTURE2D_LOD(_Bark_CH, sampler_LinearRepeatAniso8, su, 8.0).rgb, SAMPLE_TEXTURE2D_LOD(_Bark_CH, sampler_LinearRepeatAniso8, LamOther(su), 8.0).rgb, turns), even = SAMPLE_TEXTURE2D_LOD(_Bark_CH, sampler_LinearRepeatAniso8, su, 12.0).rgb;
    a.color *= lerp(1.0, clamp(even / max(stain, 0.01), 0.5, 2.0), 0.9);
    float3 T = LamSafe(i.aroundWS - N * dot(N, i.aroundWS), float3(1, 0, 0)), U = LamSafe(i.upWS - N * dot(N, i.upWS), float3(0, 1, 0));
    float3 bt = LamSafe(i.tangentWS.xyz, T), bb = cross(N, bt) * i.tangentWS.w;
    if (_BranchUV.z > 0.5) { float3 k = bt; bt = bb; bb = k; }
    float3 na = T * a.n.x + U * a.n.y, nb = bt * b.n.x + bb * b.n.y;
    float w = smoothstep(0.3, 0.7, on + (a.height - b.height) * 0.2);
    float3 c = lerp(b.color, a.color, w), tilt = lerp(nb, na, w);
    float height = lerp(b.height, a.height, w), ao = lerp(b.ao, a.ao, w), smoothness = lerp(b.smooth, a.smooth, w) * 0.7;
    float3 world = LamWorldMap(p.xz);
    float y = i.tree.y, lies = 0.0; if (_StemInfo.x > 0.1) { lies = step(normalize(i.upWS).y, 0.6); if (lies > 0.5) y = max(p.y - LamMeadowHeight(p.xz), 0.0) + 0.35; }

    // No two trees have the same bark: darker or paler, warmer or greyer; the same tree changes from side to side.
    float r1 = LamHash(id + 3.0), r2 = LamHash(id + 41.0), r3 = LamHash(id + 77.0);
    c *= _Tint.rgb * lerp(0.62, 1.25, r1);
    c = lerp(c, dot(c, float3(0.3, 0.55, 0.15)) * float3(1.0, 0.97, 0.90), lerp(0.40, 0.88, r2));
    c *= lerp(0.80, 1.14, LamNoise(p.xy * float2(1.9, 0.8) + r3 * 20.0) * 0.5 + LamNoise(p.zy * float2(1.9, 0.8) + r1 * 20.0) * 0.5);
    ao *= lerp(0.45, 1.0, smoothstep(0.10, 0.55, height));                               // furrows are deep: little light gets in

    // Green algae and moss climb the damp side from the ground up. Which side that is hardly changes within a wood.
    float damp = saturate(world.r * 0.55 + (1.0 - saturate(world.g * 0.04)) * 0.5);
    float side = dot(N, normalize(float3(-0.35, 0.0, 0.94))) * 0.5 + 0.5;
    float n1 = LamFbm(p.xy * 2.1) * 0.5 + LamFbm(p.zy * 2.1 + 17.0) * 0.5      /* height added to both ground axes would draw a screw thread round the stem */, climb = saturate(1.0 - y / lerp(0.4, 5.0, r2 * r2 * damp + 0.1));
    float algae = saturate(side * 1.2 - 0.3 + n1 * 0.5 - 0.3) * damp * lerp(0.2, 0.8, r3) * saturate(1.2 - y * 0.08);
    c = lerp(c, dot(c, float3(0.3, 0.55, 0.15)) * float3(0.92, 1.12, 0.50), algae * 0.7);
    float moss = step(r3, _Tile.w) * saturate((climb * 0.85 + side * 0.45 + n1 * 0.7 + (height - 0.5) * 0.95 - 1.20 + saturate(N.y) * 0.5) * 7.0) * saturate(damp + 0.35);
    if (lies > 0.5) moss = saturate((smoothstep(-0.25, 0.75, N.y) * 1.25 + (LamFbm(p.xz * 0.9 + p.y) - 0.5) * 2.6 + (n1 - 0.5) * 1.2 + (height - 0.5) * 0.5 - 0.35) * 3.0) * smoothstep(0.2, 0.9, i.tree.y) * saturate(damp + 0.45);
    [branch] if (moss > 0.01)
    {
        float2 mu = on > 0.5 ? float2(su.x * _Tile.x, su.y * _Tile.y) * 0.9 : p.xz * 0.9 + p.y * 0.5;
        LamLayer m = LamPlain(_Moss_CH, _Moss_NOS, mu, (on > 0.5 ? sx * _Tile.xy : ddx(p.xz)) * 0.9, (on > 0.5 ? sy * _Tile.xy : ddy(p.xz)) * 0.9);
        c = lerp(c, m.color * float3(0.42, 0.50, 0.30) * lerp(0.7, 1.2, n1), moss); smoothness = lerp(smoothness, 0.08, moss);
        tilt = lerp(tilt, T * m.n.x + U * m.n.y, moss); ao = lerp(ao, m.ao, moss * 0.6);
    }
    // Rain splashes soil up the foot.
    float foot = saturate(1.0 - y / (0.16 + 0.30 * LamNoise(p.xz * 9.0 + p.y * 5.0)));
    // Soil the colour of the litter around it, not a flat near-black, and the bark's own grain still shows through: a uniform dark band
    // round every foot was the most obvious sign of a rendered picture (black collars).
    c = lerp(c, float3(0.135, 0.100, 0.066) * lerp(0.7, 1.25, LamNoise(p.xz * 40.0 + p.y * 31.0)) * clamp(dot(c, float3(0.3, 0.55, 0.15)) * 6.0, 0.6, 1.4), foot * 0.6);
    if (lies > 0.5) { float soil = smoothstep(0.62, 0.30, i.tree.y + (n1 - 0.5) * 0.3); c = lerp(c, float3(0.085, 0.060, 0.037) * lerp(0.5, 1.5, LamNoise(p.xz * 23.0 + p.y * 19.0)) * lerp(0.6, 1.4, LamNoise(p.xz * 170.0 + p.y * 140.0)) * clamp(dot(c, float3(0.3, 0.55, 0.15)) * 9.0, 0.45, 1.5) * lerp(0.7, 1.2, n1), soil * 0.75); }
    float low = saturate(1.6 - y);
    N = normalize(float3(N.x, lerp(N.y, max(N.y, 0.12), low), N.z));

    // Rain: the crown gathers it and leads it down the stem. It darkens the bark, fills the furrows and runs down them in threads.
    float rain = _LamarioWeatherWetness;
    float2 drop = float2(su.x * _Tile.x, y);
    float path = LamNoise(float2(drop.x * 7.0 + r1 * 30.0, y * 0.35 + 3.0)) * 0.6 + LamNoise(float2(drop.x * 19.0, y * 0.9)) * 0.4;
    float soaked = saturate(rain * 1.6 - 0.35 * (1.0 - path) - saturate(-N.y) * 0.5);
    float thread = smoothstep(0.52, 0.72, path + (0.5 - height) * 0.45) * saturate(_LamarioWeatherRain * 1.6) * (1.0 - moss * 0.8);
    float pulse = 0.55 + 0.45 * LamNoise(float2(drop.x * 13.0, y * 3.2 + _Time.y * (2.2 + r2)));
    LamWet(c, smoothness, soaked, lerp(0.62, 0.85, moss));
    smoothness = lerp(smoothness, lerp(0.70, 0.90, saturate(1.2 - height)), soaked * (1.0 - moss * 0.75));
    smoothness = lerp(smoothness, 0.95, thread * pulse);
    float2 film = float2(LamNoise(float2(drop.x * 34.0, y * 5.0 + _Time.y * 2.7)) - 0.5, LamNoise(float2(drop.x * 34.0 + 9.0, y * 5.0 + _Time.y * 2.7)) - 0.5);
    float bank = world.g < 3.0 ? 1.0 - smoothstep(world.b + 0.03, world.b + 0.20, p.y) : 0.0;
    LamWet(c, smoothness, bank, 0.7);

    float3 n = LamSafe(N * 1.0 + tilt * lerp(1.6, 0.7, thread) + (T * film.x + U * film.y) * thread * 0.35, N);
    LamSurface s = (LamSurface)0;
    s.color = saturate(c);
    s.normal = n;
    s.flatNormal = N;
    s.canopy = world.r * saturate(1.15 - y * 0.09);
    s.crevice = 0.5 * w;
    s.smoothness = LamStableSmoothness(saturate(smoothness), n);
    s.occlusion = max(saturate(ao) * lerp(1.0, 0.78, world.r * saturate(1.0 - y * 0.12)), 0.35 * low) * lerp(0.72, 1.0, saturate(y * 2.4));      // it stands in the ground, where less light gets in (screen-space shade adds the contact)
    s.through = 0.0;
    float3 lit = LamShade(s, p, i.positionCS);
    // The water itself: a smooth skin over the ridges, thicker than the grain below it, that mirrors the sky wherever it is wet.
    float skin = saturate(soaked * (1.0 - moss * 0.85) * smoothstep(0.25, 0.65, height) * lerp(0.45, 1.0, smoothstep(0.35, 0.65, path)) + thread * pulse);
    [branch] if (skin > 0.01)
    {
        float3 V = GetWorldSpaceNormalizeViewDir(p), wn = LamSafe(N + tilt * 0.9 + (T * film.x + U * film.y) * (0.25 + 0.4 * thread), N), R = reflect(-V, wn);
        float f = 0.15 + 0.85 * pow(1.0 - saturate(dot(wn, V)), 3.5);
        float3 sky = GlossyEnvironmentReflection(half3(R.x, abs(R.y) * 0.8 + 0.2, R.z), p, 0.22h, 1.0h, GetNormalizedScreenSpaceUV(i.positionCS));
        Light sun = GetMainLight();
        float glint = pow(saturate(dot(wn, normalize(V + sun.direction))), 260.0) * 14.0 * LamSunShadow(p, N, sun.direction, s.canopy);
        lit += (sky * lerp(1.0, 0.65, s.canopy) * smoothstep(-0.35, 0.55, R.y) * saturate(ao * 1.6) * 2.2 + sun.color * glint) * f * skin;
    }
    return float4(lit, 1.0);
}
half4 LamDepthNormals(Varyings i) : SV_Target
{
    float3 n = LamSafe(i.normalWS, float3(0, 1, 0));
    #if defined(_GBUFFER_NORMALS_OCT)
    return half4(PackFloat2To888(saturate(PackNormalOctQuadEncode(n) * 0.5 + 0.5)), 0.0);
    #else
    return half4(n, 0.0);
    #endif
}
#endif
half4 LamDepthOnly(Varyings i) : SV_Target { return i.positionCS.z; }
