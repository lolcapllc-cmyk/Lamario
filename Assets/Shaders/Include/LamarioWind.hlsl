#ifndef LAMARIO_WIND_INCLUDED
#define LAMARIO_WIND_INCLUDED
// Needs _Wind in the material. Shared by leaves and bark, so that a leaf never leaves its twig.
// _Wind: x = how far branches swing (m), y = leaf shiver (m), z = how far grass bows (m per m)
// ---- the line the stem follows, per species, from FarForest (bark and leaves alike)
float4x4 _TreeFromPart;
float4 _Stem[12];                     // x, z, radius of the stem at twelve heights
float4 _StemInfo;                     // x = height of the last one (m), y = pictures around the stem
float3 LamStem(float y) { float t = saturate(y / max(_StemInfo.x, 0.1)) * 11.0; int i = min((int)t, 10); return lerp(_Stem[i].xyz, _Stem[i + 1].xyz, t - i); }

// Metres between a point of a tree and the wood that never moves. Measured from the stem itself, wherever it leans or bends:
// measured from the foot, a crooked trunk would count as a branch and swing.
float LamFree(float3 tree, float3 p, float3 pivot)
{
    if (_StemInfo.x < 0.1) return length(p.xz - pivot.xz) - 0.45;
    float3 s = LamStem(max(tree.y, 0.0));
    return length(tree.xz - s.xy) - s.z * 1.6 - min(0.45, _StemInfo.x * 0.05) - 0.10 * max(0.0, tree.y - _StemInfo.x);
}

// free: see LamFree
float3 LamWindOffset(float3 p, float3 n, float3 pivot, float t, float free)
{
    float h = max(0.0, p.y - pivot.y);
    float id = LamHash(floor(pivot.xz * 7.0)) * 6.2831853;
    float3 dir = float3(_LamarioWind.x, 0.0, _LamarioWind.y);
    float3 side = float3(-dir.z, 0.0, dir.x);
    float strength = _LamarioWind.z;
    float gust = LamGust(pivot.xz, t);

    // A grown trunk does not visibly move in anything short of a storm: only branches do, more the further out from the stem.
    float outer = saturate(free * 0.30); outer *= outer * (2.0 - outer);
    float bp = dot(p - pivot, float3(0.45, 0.28, 0.40)) + id;
    float3 o = (dir * (gust * 0.35 + sin(t * 1.5 + bp) * 0.5) + side * sin(t * 1.1 + bp * 1.7) * 0.25 + float3(0, 1, 0) * (sin(t * 1.9 + bp * 1.3) * 0.55 - gust * 0.2)) * _Wind.x * 0.40 * outer * strength * (0.25 + gust);

    // No two trees grew alike: each crown leans to its own light, bulges and thins at heights of its own, and its stem is never quite straight.
    // Slow waves only, so that leaf, twig and branch move together.
    if (_Wind.x > 0.0)
    {
        float3 q = p - pivot; float up = smoothstep(1.2, 8.0, h), id2 = LamHash(floor(pivot.xz * 7.0) + 17.0) * 6.2831853;
        float2 lit = float2(cos(id2), sin(id2)); float far = max(length(q.xz), 1e-3);
        // Only slow curves: a stem has a ring of corners every metre or two, and anything quicker shows them as kinks.
        float bulge = 0.10 * sin(h * 0.21 + id * 3.0) + 0.26 * dot(q.xz / far, lit);
        o.xz += q.xz * bulge * up * saturate(far * 0.35 - 0.15);
        float rise = min(h, 30.0) * 0.05; o.xz += (lit * rise * rise * 0.55 + float2(-lit.y, lit.x) * rise * rise * rise * 0.16 * sin(id * 5.0));
        // Broad and narrow, tall and stunted: the same numbers as its card far away (LamarioTreeFar).
        float2 own = LamHash2(floor(pivot.xz * 9.0) + 5.0) - 0.5; o.xz += q.xz * own.x * 0.46 * up; o.y += h * (own.x + own.y) * 0.24 * saturate(h * 0.4);
        o.y += sin(dot(q.xz, lit) * 0.35 + id) * 0.35 * up * saturate(far * 0.35 - 0.15);
    }

    float lp = dot(p, float3(5.1, 3.7, 4.3));
    o += (n * sin(t * 6.1 + lp) + side * sin(t * 4.7 + lp * 1.31) * 0.6) * _Wind.y * strength * (0.25 + gust) * saturate(h * 2.0) * saturate(free * 4.0 + (_Wind.x > 0.0 ? 0.0 : 9.0));

    float g = _Wind.z * strength * h * saturate(h * 3.0);
    float ripple = LamGust(p.xz * 2.2, t * 1.15);
    float3 go = dir * g * (0.25 + ripple * 1.25 + 0.18 * sin(t * 3.7 + id + p.x * 3.0)) + side * g * 0.25 * sin(t * 2.9 + id * 1.9);
    go.y -= dot(go.xz, go.xz) / max(h, 0.05) * 0.5;
    return o + go;
}

#endif
