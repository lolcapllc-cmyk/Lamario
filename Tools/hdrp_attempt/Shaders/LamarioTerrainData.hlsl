// The ground: turf, moss, leaf litter, scree, bare rock, river pebbles and mud, laid down where they belong
// (light, slope, distance to water) and interlocked by their real height maps.
// Mesh UV1: x = distance to the waterline (m, negative = under water), y = depth of the water above (m).
#include "Assets/Shaders/HDRP/LamarioCommon.hlsl"

SAMPLER(sampler_LinearRepeatAniso8);

struct LamLayer { float3 color; float height; float2 n; float ao; float smooth; };

// Tiles a texture without a visible repeat: three randomly shifted and turned copies on a hexagonal grid
// (after Heitz & Neyret 2018 and Mikkelsen 2022), the higher copy winning.
LamLayer LamHex(TEXTURE2D_PARAM(ch, s1), TEXTURE2D(nos), float2 uv, float2 dx, float2 dy)
{
    float2 st = uv * 2.4;
    float2 sk = float2(st.x - 0.57735027 * st.y, 1.15470054 * st.y);
    float2 b = floor(sk);
    float3 q = float3(frac(sk), 0.0);
    q.z = 1.0 - q.x - q.y;
    float up = step(0.0, -q.z), sg = up * 2.0 - 1.0;
    float3 w = float3(-q.z * sg, up - q.y * sg, up - q.x * sg);
    float2 id[3] = { b + up, b + float2(up, 1.0 - up), b + float2(1.0 - up, up) };
    LamLayer o = (LamLayer)0;
    float total = 0.0;
    [unroll] for (int k = 0; k < 3; k++)
    {
        float wk = w[k] * w[k];
        [branch] if (wk > 0.004)
        {
            float2 rnd = LamHash2(id[k] + 11.0);
            float s, c;
            sincos(rnd.x * 6.2831853, s, c);
            float2x2 R = float2x2(c, -s, s, c);
            float2 u = mul(R, uv) + rnd.yx * 7.31;
            float2 ux = mul(R, dx), uy = mul(R, dy);
            float4 a = SAMPLE_TEXTURE2D_GRAD(ch, sampler_LinearRepeatAniso8, u, ux, uy);
            float4 m = SAMPLE_TEXTURE2D_GRAD(nos, sampler_LinearRepeatAniso8, u, ux, uy);
            wk = wk * wk * (0.25 + a.a);
            o.color += a.rgb * wk;
            o.height += a.a * wk;
            o.n += mul(m.xy * 2.0 - 1.0, R) * wk;       // turn the slope back (transpose of R)
            o.ao += m.z * wk;
            o.smooth += m.w * wk;
            total += wk;
        }
    }
    float inv = 1.0 / max(total, 1e-5);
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

void GetSurfaceAndBuiltinData(FragInputs input, float3 V, inout PositionInputs posInput, out SurfaceData surfaceData, out BuiltinData builtinData)
{
#if (SHADERPASS == SHADERPASS_SHADOWS) || ((SHADERPASS == SHADERPASS_DEPTH_ONLY || SHADERPASS == SHADERPASS_MOTION_VECTORS) && !defined(WRITE_NORMAL_BUFFER))
    Lit_GetSurfaceAndBuiltinData(input, V, posInput, surfaceData, builtinData);
#else
    float3 p = GetAbsolutePositionWS(input.positionRWS);
    float3 N = normalize(input.tangentToWorld[2]);
    float3 world = LamWorldMap(p.xz);
    float canopy = world.r;

    float n1 = LamFbm(p.xz * 0.018);              // 55 m patches
    float n2 = LamFbm(p.xz * 0.11 + 31.0);        // 9 m patches
    float n3 = LamFbm(p.xz * 0.9 + 7.0);          // 1 m patches
    float edge = input.texCoord1.x + (n2 - 0.5) * 1.1 + (n3 - 0.5) * 0.5;
    float depth = max(0.0, input.texCoord1.y);
    float sea = p.y - (_LamSea + _LamarioTideOffset);
    float slope = 1.0 - N.y;

    // ---- where each ground belongs
    float shore = 1.0 - smoothstep(0.1, 1.5, edge);
    float beach = 1.0 - smoothstep(0.5, 2.6, sea + (n2 - 0.5) * 2.0);
    float wPebble = max(shore, beach * smoothstep(0.35, 0.55, n2 + n3 * 0.25));
    float wMud = max((1.0 - smoothstep(0.6, 3.4, edge)) * smoothstep(0.42, 0.62, n2) * 0.95, beach * 0.9);
    wMud = max(wMud, saturate((depth - 1.6) * 0.5) * 0.8);
    float wLitter = smoothstep(0.22, 0.62, canopy + (n2 - 0.5) * 0.55);
    float wMoss = smoothstep(0.50, 0.70, n2 * 0.55 + n3 * 0.25 + canopy * 0.22 + (1.0 - saturate(edge * 0.08)) * 0.16);
    float wScree = smoothstep(0.13, 0.24, slope + (n2 - 0.5) * 0.12) + smoothstep(0.63, 0.74, n1 * 0.6 + n3 * 0.45) * 0.7 * (1.0 - canopy);
    float wRock = smoothstep(_LamRock.x, _LamRock.y, slope + (n2 - 0.5) * 0.10 + (n3 - 0.5) * 0.06);
    float w[7];
    w[5] = saturate(wPebble) * (1.0 - wRock * 0.8);                                      // pebbles
    w[6] = saturate(wMud) * (1.0 - wRock);                                               // mud
    float land = saturate(1.0 - max(shore, beach)) * (1.0 - wRock);
    w[4] = wRock;                                                                        // rock
    w[3] = saturate(wScree) * land;                                                      // scree
    w[2] = wLitter * land * (1.0 - w[3] * 0.6);                                          // litter
    w[1] = wMoss * land * (1.0 - w[3] * 0.5) * 0.95;                                     // moss
    w[0] = saturate(land * (1.0 - wLitter) * (1.0 - w[3] * 0.85) * (1.0 - wMoss * 0.7)); // turf

    // ---- sample what is present. The stones lean towards the eye (parallax) close up.
    float dist = length(input.positionRWS);
    float2 par = V.xz / max(V.y, 0.35) * saturate(1.0 - dist / 30.0);
    LamLayer L[7];
    [unroll] for (int z = 0; z < 7; z++) L[z] = (LamLayer)0;
    float2 gx = ddx(p.xz), gy = ddy(p.xz);

    #define LAM_LAYER(i, T, scale, depthM) \
        [branch] if (w[i] > 0.01) { \
            float2 uv = p.xz * (scale); float2 ux = gx * (scale), uy = gy * (scale); \
            float hh = SAMPLE_TEXTURE2D_GRAD(_##T##_CH, sampler_LinearRepeatAniso8, uv, ux, uy).a; \
            L[i] = LamHex(TEXTURE2D_ARGS(_##T##_CH, sampler_LinearRepeatAniso8), _##T##_NOS, uv + par * (hh - 0.5) * (depthM) * (scale), ux, uy); }
    LAM_LAYER(0, Turf, 0.42, 0.0)
    LAM_LAYER(1, Moss, 0.65, 0.02)
    LAM_LAYER(2, Litter, 0.48, 0.02)
    LAM_LAYER(3, Scree, 0.31, 0.05)
    LAM_LAYER(5, Pebbles, 0.50, 0.05)
    LAM_LAYER(6, Mud, 0.40, 0.0)

    // Bare rock is projected from the side it faces, at two scales so strata read from afar and grain from close up.
    float3 rockN = N;
    [branch] if (w[4] > 0.01)
    {
        float3 bw = pow(abs(N), 6.0);
        bw /= bw.x + bw.y + bw.z;
        float s = _LamRock.z;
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
    [unroll] for (k = 0; k < 7; k++) { hb[k] = max(0.0, hb[k] - top + 0.16) * step(0.01, w[k]); sum += hb[k]; }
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

    // ---- broad variation, so a hillside is never one colour
    float green = hb[0] + hb[1] * 0.6 + hb[3] * 0.35;
    color *= lerp(0.74, 1.22, n1) * lerp(0.86, 1.12, n2);
    color = lerp(color, color * float3(1.38, 1.10, 0.62), green * smoothstep(0.46, 0.70, n1 * 0.75 + n2 * 0.25) * 0.75);
    color = lerp(color, color * float3(0.80, 1.02, 0.72), green * smoothstep(0.55, 0.35, n1) * 0.5);
    // Silt and algae on the bed of still, deep water.
    color = lerp(color, float3(0.052, 0.050, 0.030), saturate((depth - 0.5) * 0.22) * 0.7);

    // ---- water: waterline, rain and puddles
    float bank = max(1.0 - smoothstep(0.05, 0.75 + n3 * 0.4, edge), 1.0 - smoothstep(0.15, 0.9, sea));
    float shelter = lerp(1.0, 0.6, canopy);
    float porosity = lerp(0.85, 0.35, saturate(rock + hb[5] * 0.8));
    float wet = saturate(max(bank, _LamarioWeatherWetness * shelter * 0.9));
    float flat01 = saturate((N.y - 0.985) * 90.0);
    float hollow = smoothstep(0.52, 0.66, LamFbm(p.xz * 0.16 + 63.0) + (0.5 - height) * 0.10);
    float puddle = smoothstep(0.35, 0.95, _LamarioWeatherWetness) * flat01 * hollow * (1.0 - rock) * saturate(edge * 0.8 - 0.5) * lerp(1.0, 0.4, hb[2]);
    LamWet(color, smoothness, wet, porosity);
    color *= lerp(1.0, 0.55, puddle);
    smoothness = lerp(smoothness, 0.97, puddle);
    ao = lerp(ao, 1.0, puddle);

    float3 n = float3(N.x + nn.x, N.y, N.z + nn.y);
    n = normalize(lerp(normalize(n), rockN, rock));
    float2 rings = puddle > 0.05 && _LamarioWeatherRain > 0.02 ? LamPuddleRings(p.xz, _LamarioWeatherRain, _TimeParameters.x) : 0.0;
    n = normalize(lerp(n, normalize(float3(rings.x, 1.0, rings.y)), puddle * 0.95));

    ZERO_INITIALIZE(SurfaceData, surfaceData);
    surfaceData.materialFeatures = MATERIALFEATUREFLAGS_LIT_STANDARD;
    surfaceData.baseColor = saturate(color);
    surfaceData.normalWS = n;
    surfaceData.geomNormalWS = N;
    surfaceData.tangentWS = Orthonormalize(float3(1.0, 0.0, 0.0), n);
    surfaceData.perceptualSmoothness = GeometricNormalFiltering(saturate(smoothness), n, 0.12, 0.2);
    surfaceData.ambientOcclusion = saturate(ao) * lerp(1.0, 0.55, canopy);
    surfaceData.specularOcclusion = GetSpecularOcclusionFromAmbientOcclusion(ClampNdotV(dot(n, V)), surfaceData.ambientOcclusion,
                                                                            PerceptualSmoothnessToRoughness(surfaceData.perceptualSmoothness));
    surfaceData.ior = 1.0;
    surfaceData.transmittanceColor = 1.0;
    surfaceData.atDistance = 1.0;

    #if defined(DEBUG_DISPLAY)
    ApplyDebugToSurfaceData(input.tangentToWorld, surfaceData);
    #endif
    InitBuiltinData(posInput, 1.0, n, -N, float4(0, 0, 0, 0), float4(0, 0, 0, 0), builtinData);
    PostInitBuiltinData(V, posInput, surfaceData, builtinData);
#endif
}

AttributesMesh ApplyVertexModification(AttributesMesh input, float3 normalWS, inout float3 positionRWS, float3 timeParameters)
{
    return Lit_ApplyVertexModification(input, normalWS, positionRWS, timeParameters);
}
