#ifndef LAMARIO_LAYERS_INCLUDED
#define LAMARIO_LAYERS_INCLUDED
// Scanned surfaces laid out without a visible repeat. Used by the ground, the cliffs and the bark.
SAMPLER(sampler_LinearRepeatAniso8);

struct LamLayer { float3 color; float height; float2 n; float ao; float smooth; };

// Tiles a texture without a visible repeat: three randomly shifted and turned copies on a hexagonal grid
// (after Heitz & Neyret 2018 and Mikkelsen 2022), the higher copy winning.
LamLayer LamHex(TEXTURE2D_PARAM(ch, s1), TEXTURE2D(nos), float2 uv, float2 dx, float2 dy, float crisp)
{
    float2 st = uv * 2.4;
    float2 sk = float2(st.x - 0.57735027 * st.y, 1.15470054 * st.y);
    float2 b = floor(sk);
    float3 q = float3(frac(sk), 0.0);
    q.z = 1.0 - q.x - q.y;
    float up = step(0.0, -q.z), sg = up * 2.0 - 1.0;
    float3 w = float3(-q.z * sg, up - q.y * sg, up - q.x * sg);
    float2 id[3] = { b + up, b + float2(up, 1.0 - up), b + float2(1.0 - up, up) };
    float4 colours[3] = { (float4)0, (float4)0, (float4)0 }, shapes[3] = { (float4)0, (float4)0, (float4)0 };
    float score[3] = { 0, 0, 0 }, best = 0.0;
    int k;
    [unroll] for (k = 0; k < 3; k++)
    {
        [branch] if (w[k] > 0.06)
        {
            float2 rnd = LamHash2(id[k] + 11.0);
            float s, c;
            sincos(rnd.x * 6.2831853, s, c);
            float2x2 R = float2x2(c, -s, s, c);
            float2 u = mul(R, uv) + rnd.yx * 7.31;
            float2 ux = mul(R, dx), uy = mul(R, dy);
            colours[k] = SAMPLE_TEXTURE2D_GRAD(ch, sampler_LinearRepeatAniso8, u, ux, uy);
            float4 m = SAMPLE_TEXTURE2D_GRAD(nos, sampler_LinearRepeatAniso8, u, ux, uy);
            shapes[k] = float4(mul(m.xy * 2.0 - 1.0, R), m.zw);     // turn the slope back (transpose of R)
            score[k] = (w[k] - 0.06) * (0.30 + colours[k].a);
            best = max(best, score[k]);
        }
    }
    // One copy covers the other, as leaves and stones do; mixing them would make both see-through.
    LamLayer o = (LamLayer)0;
    float total = 0.0;
    [unroll] for (k = 0; k < 3; k++)
    {
        float wk = max(0.0, score[k] - best * lerp(0.30, 0.86, crisp));
        o.color += colours[k].rgb * wk; o.height += colours[k].a * wk;
        o.n += shapes[k].xy * wk; o.ao += shapes[k].z * wk; o.smooth += shapes[k].w * wk;
        total += wk;
    }
    float inv = 1.0 / max(total, 1e-6);
    o.color *= inv; o.height *= inv; o.n *= inv; o.ao *= inv; o.smooth *= inv;
    return o;
}

LamLayer LamPlain(TEXTURE2D(ch), TEXTURE2D(nos), float2 uv, float2 dx, float2 dy)
{
    float4 a = SAMPLE_TEXTURE2D_GRAD(ch, sampler_LinearRepeatAniso8, uv, dx, dy);
    float4 m = SAMPLE_TEXTURE2D_GRAD(nos, sampler_LinearRepeatAniso8, uv, dx, dy);
    LamLayer o;
    o.color = a.rgb; o.height = a.a; o.n = m.xy * 2.0 - 1.0; o.ao = m.z; o.smooth = m.w;
    return o;
}

float LamHexHeight(TEXTURE2D(ch), float2 uv, float lod)
{
    float2 st = uv * 2.4;
    float2 sk = float2(st.x - 0.57735027 * st.y, 1.15470054 * st.y);
    float2 b = floor(sk);
    float3 q = float3(frac(sk), 0.0);
    q.z = 1.0 - q.x - q.y;
    float up = step(0.0, -q.z), sg = up * 2.0 - 1.0;
    float3 w = float3(-q.z * sg, up - q.y * sg, up - q.x * sg);
    float2 id[3] = { b + up, b + float2(up, 1.0 - up), b + float2(1.0 - up, up) };
    float h[3] = { 0, 0, 0 }, score[3] = { 0, 0, 0 }, best = 0.0, sum = 0.0, total = 0.0;
    int k;
    [unroll] for (k = 0; k < 3; k++)
        [branch] if (w[k] > 0.06)
        {
            float2 rnd = LamHash2(id[k] + 11.0);
            float s, c;
            sincos(rnd.x * 6.2831853, s, c);
            h[k] = SAMPLE_TEXTURE2D_LOD(ch, sampler_LinearRepeatAniso8, mul(float2x2(c, -s, s, c), uv) + rnd.yx * 7.31, lod).a;
            score[k] = (w[k] - 0.06) * (0.30 + h[k]);
            best = max(best, score[k]);
        }
    [unroll] for (k = 0; k < 3; k++) { float wk = max(0.0, score[k] - best * 0.80); sum += h[k] * wk; total += wk; }
    return sum / max(total, 1e-6);
}

#endif
