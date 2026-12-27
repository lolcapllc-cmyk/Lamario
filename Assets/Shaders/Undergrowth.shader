// Ferns and low leafy plants of the woodland floor. LamarioMeadow.Floor builds them; the maps of the meadow say where they stand.
Shader "Lamario/Undergrowth"
{
    Properties
    {
        [NoScaleOffset] _Leaves ("Leaves (rgb, cut-out)", 2D) = "white" {}
        [NoScaleOffset] _Relief ("Relief (normal x, y, shade)", 2D) = "gray" {}
        _Band ("Drawn from, to (m), blend in, blend out (m)", Vector) = (0, 10, 0, 2)
        _Width ("Leaf size", Float) = 1
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "TransparentCutout" "Queue" = "AlphaTest" }
        Cull Off
        HLSLINCLUDE
        #pragma target 4.5
        #pragma multi_compile_instancing
        #pragma instancing_options procedural:LamPlace
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Assets/Shaders/Include/LamarioLighting.hlsl"
        #include "Assets/Shaders/Include/LamarioCommon.hlsl"
        #include "Assets/Shaders/Include/LamarioMeadow.hlsl"
        TEXTURE2D(_Leaves); SAMPLER(sampler_Leaves); TEXTURE2D(_Relief);
        CBUFFER_START(UnityPerMaterial)
            float4 _Band; float _Width;
        CBUFFER_END
        struct Attributes
        {
            float3 root  : POSITION;    // x, z in the tile (m), y = place along the frond 0..1
            float3 off   : NORMAL;      // sideways, up, forward: metres for leaves, shares of the frond's length for ferns
            float4 face  : TANGENT;     // which way it faces, in the same frame
            float4 plant : TEXCOORD0;   // size, bend of the frond (rad), turn (rad), its own random number
            float2 kind  : TEXCOORD1;   // 7.0 - 7.5 the leafy kinds, 8 fern, 9 last year's frond; y = how steeply a frond rises (rad)
            float2 uv    : TEXCOORD2;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };
        struct Varyings
        {
            float4 positionCS : SV_POSITION;
            float3 positionWS : TEXCOORD0;
            float3 normalWS   : TEXCOORD1;
            float2 uv         : TEXCOORD2;
            nointerpolation float4 tint : TEXCOORD3;   // colour of this plant, how far it shines through
            float2 deep       : TEXCOORD4;             // height above the ground (m), place on the frond
        };
        Varyings Grow(Attributes v)
        {
            Varyings o = (Varyings)0;
            UNITY_SETUP_INSTANCE_ID(v);
            float3 foot = TransformObjectToWorld(float3(v.root.x, 0, v.root.z)); float2 xz = foot.xz; float r = v.plant.w, k = v.kind.x, t = v.root.y;
            float dist = distance(float3(xz.x, _WorldSpaceCameraPos.y, xz.y), _WorldSpaceCameraPos), lush = LamMeadowWood(xz + (LamHash2(xz * 7.0) - 0.5) * 0.5);
            float jit = frac(r * 7.31) * 0.8 + 0.1;
            float grow = min(_Band.x <= 0.0 ? 1.0 : smoothstep(0.0, 0.4, (dist - _Band.x) / _Band.z + 1.0 - jit), smoothstep(0.0, 0.4, (_Band.y - dist) / _Band.w + 1.0 - jit - 0.4));
            bool fern = k > 7.8 && k < 9.5, fallen = k > 9.5; float drift = 0.0;
            if (fallen)
            {
                // Leaves gather under crowns, against trunks and in hollows between tufts; water leaves them in a line along its edge, and a few still float.
                float3 w = LamWorldMap(xz); float low = LamNoise(xz * 1.3 + 27.0) * 0.6 + LamNoise(xz * 4.1 + 6.0) * 0.4, wide = LamFbm(xz * 0.16 + 54.0);
                float under = smoothstep(0.16, 0.62, w.r + (wide - 0.5) * 0.7) * lerp(0.25, 1.0, smoothstep(0.34, 0.62, low)), stem = LamMeadowFoot(xz);
                float line_ = w.g - 0.22 - (LamNoise(xz * 0.7 + 12.0) - 0.5) * 0.9; drift = (1.0 - smoothstep(0.10, 0.42, abs(line_))) * smoothstep(0.36, 0.60, LamNoise(xz * 0.33 + 90.0)) * step(-0.8, w.g);
                float dens = max(max(under, smoothstep(0.25, 0.9, stem) * 0.85), drift * 0.9) * step(-0.55, w.g) * lerp(1.0, 0.25, smoothstep(0.0, -0.3, w.g));
                if (k > 10.5) dens = dens * 0.7 + 0.03 * step(0.3, w.g);
                dens *= lerp(1.0, 0.35, saturate(LamMeadowTall(xz) * 3.0 - 0.6)); grow *= step(frac(r * 57.31), dens); lush = 1.0;
            }
            // Everything keeps company with its own kind: colonies with soft edges, bare litter between them.
            if (fern) grow *= step(0.41 + 0.14 * frac(r * 31.3), LamFbm(xz * 0.085 + 71.0) + (lush - 0.45) * 0.22);
            else if (!fallen) { float sort = round((k - 7.0) * 10.0); grow *= step(0.46 + 0.20 * frac(r * 31.3) - 0.10 * (sort == 0.0), LamFbm(xz * lerp(0.13, 0.22, frac(sort * 0.37)) + sort * 37.0 + 11.0)); }
            if (!fallen) { float3 w = LamWorldMap(xz); grow *= smoothstep(1.1, 2.6, w.g + (LamNoise(xz * 1.7 + 40.0) - 0.5) * 1.6); }      // roots need earth: no plant stands on loose stones
            grow *= step(frac(r * 57.31), lush * 3.0);
            if (grow < 0.02 || lush < 0.05) { o.positionCS = float4(2, 2, 2, 1); return o; }
            float s, c; sincos(v.plant.z, s, c); float3 fwd = float3(c, 0, s), side = float3(-s, 0, c), up = float3(0, 1, 0), p, n; float mound = dist < 30.0 ? LamHummock(xz) * smoothstep(30.0, 16.5, dist) : 0.0, ground = LamMeadowHeight(xz) + mound, high, len = 1.0;
            if (fern)
            {
                // Each plant has a build of its own: broad or narrow, upright or sprawling, leaning to its light, with fronds missing or half grown.
                float2 pa = LamHash2(xz * 13.7 + 2.0), pb = LamHash2(xz * 17.3 + 9.0); float fr = LamHash(float2(v.plant.z * 91.0, r * 53.0));
                v.off.x *= lerp(0.62, 1.38, pa.x) * lerp(0.85, 1.15, fr) * lerp(1.0, smoothstep(0.0, 0.35, t) * 1.15, step(0.55, pb.x)); v.kind.y = clamp(v.kind.y + (pa.y - 0.62) * 0.75 + 0.35 * dot(fwd.xz, normalize(pb - 0.5 + 1e-3)) + (fr - 0.5) * 0.45, 0.12, 1.5);
                v.plant.y = max(v.plant.y * lerp(0.55, 1.5, pb.y) * lerp(0.7, 1.35, frac(fr * 7.7)), 0.25); grow *= frac(fr * 13.3) < 0.16 ? 0.0 : lerp(0.55, 1.12, sqrt(frac(fr * 5.1)));
                if (grow < 0.02) { o.positionCS = float4(2, 2, 2, 1); return o; }
                v.off.y += sin(t * lerp(4.0, 9.0, pa.x) + fr * 20.0) * 0.022 * t; float bow = (frac(fr * 3.3) - 0.5) * 0.42 * t * t; fwd = normalize(fwd + side * bow); side = float3(-fwd.z, 0, fwd.x);
                len = v.plant.x * lerp(0.52, 0.92, lush) * grow * lerp(0.55, 1.35, frac(r * 13.9)) * lerp(0.65, 1.2, LamFbm(xz * 0.31 + 3.0)); float b = v.plant.y, a0 = v.kind.y, a = a0 - b * t;
                p = foot; p.y = ground - 0.01; p += fwd * (0.025 + len * (sin(a0) - sin(a)) / b) + up * (len * (cos(a) - cos(a0)) / b);
                float3 along = fwd * cos(a) + up * sin(a), over = up * cos(a) - fwd * sin(a); // No frond is a flat fan: it twists along its length, its two halves hang by their own weight, and the leaflets lift and sink.
                float r5 = frac(r * 91.7), r6 = frac(r * 37.9), roll = (r5 - 0.5) * 1.5 * t + (r6 - 0.5) * 0.5, sr, cr; sincos(roll, sr, cr); float3 side2 = side * cr + over * sr, over2 = over * cr - side * sr;
                float wide = abs(v.off.x), wave = sin(t * 19.0 + r * 60.0 + sign(v.off.x) * 1.3) * 0.16 + sin(t * 43.0 + r * 90.0) * 0.07, hang = wide * wide * lerp(1.2, 3.4, r6);
                p += (side2 * v.off.x + over2 * (v.off.y + wide * wave - hang)) * len;
                n = normalize(side2 * (v.face.x + sign(v.off.x) * wide * lerp(2.4, 6.8, r6)) + over2 * v.face.y + along * (v.face.z - wide * cos(t * 19.0 + r * 60.0 + sign(v.off.x) * 1.3) * 2.6));
            }
            else { float3 q = v.off * v.plant.x * grow * (fallen ? 1.0 : _Width) * lerp(1.15, 1.0, saturate(LamWorldMap(xz).r * 3.0)) * lerp(0.7, 1.3, frac(r * 13.9)); p = float3(xz.x, ground, xz.y) + side * q.x + up * q.y + fwd * q.z; n = side * v.face.x + up * v.face.y + fwd * v.face.z; }
            // The ground is not level: what reaches out from the foot goes with the slope and never through it.
            float here = LamMeadowHeight(p.xz) + mound; float over_ = p.y - ground; if (fern) over_ = 0.5 * (over_ + 0.03 + sqrt((over_ - 0.03) * (over_ - 0.03) + 0.0016)); p.y = here + over_ + (fern ? (ground - here) * 0.18 * saturate(over_ * 3.0) * step(here, ground) : 0.0);
            high = max(p.y - here, 0.0);
            if (fallen) { float3 w = LamWorldMap(p.xz); if (w.g < 0.35) p.y = max(p.y, w.b + 0.004 + over_ * 0.4); }
            float g = LamGust(xz * 1.6, _Time.y * 1.1), wind = _LamarioWind.z; float3 still = p;
            float w = fern ? t * t * len * 0.30 : fallen ? 0.0 : high * 0.35, beat = sin(_Time.y * (1.5 + r * 1.1) + v.plant.z * 3.0 + t * 1.3), flick = sin(_Time.y * (5.3 + r * 3.0) + dot(p, float3(31, 17, 23)));
            p.xz += _LamarioWind.xy * wind * w * (g * 0.9 + 0.25 + beat * 0.35) + float2(-_LamarioWind.y, _LamarioWind.x) * wind * w * 0.35 * beat; p.y += wind * w * (beat * 0.45 + flick * 0.10) * (0.35 + g);
            p = LamLean(p, here, 1.0);
            o.positionWS = p; o.normalWS = n; o.uv = v.uv; o.deep = float2(high, t);
            // No two plants are the same green; those in the light are yellower, those in deep shade bluer.
            float own = frac(r * 23.7), old = saturate((LamFbm(xz * 0.21 + 5.0) - 0.42) * 2.0) * own; float3 hue = lerp(float3(0.70, 0.92, 0.95), float3(1.55, 1.24, 0.72), saturate(own * 0.8 + (1.0 - LamWorldMap(xz).r) * 0.35)) * lerp(0.55, 1.45, frac(r * 71.3) * frac(r * 71.3));
            if (fern) hue *= lerp(float3(0.62, 0.66, 0.70), float3(1.32, 1.22, 0.92), t);     // the young tip is pale, the old foot dark
            hue *= lerp(0.62, 1.0, saturate(LamWorldMap(xz).r * 3.0));     // grown in full sun a leaf is thick and dark
            if (k < 8.5 && fern) hue = lerp(hue, float3(2.1, 0.95, 0.45), smoothstep(0.35, 0.8, old) * lerp(0.4, 1.0, t));     // some fronds are already turning
            o.tint = float4(hue, k > 8.5 ? 0.15 : 1.0);
            if (fallen)
            {
                // This year's still copper and ochre, last year's grey and dark; what lies wet is nearly black.
                float a = frac(r * 37.7), b = frac(r * 71.3); float3 brown = a < 0.34 ? float3(0.150, 0.074, 0.034) : a < 0.52 ? float3(0.235, 0.150, 0.062) : a < 0.80 ? float3(0.105, 0.070, 0.042) : float3(0.170, 0.138, 0.094);
                if (k > 10.5) brown = lerp(float3(0.075, 0.056, 0.040), float3(0.150, 0.130, 0.105), a);
                float damp = saturate(1.0 - LamWorldMap(xz).g * 1.4); o.tint = float4(brown * lerp(0.95, 1.75, b) * lerp(1.0, 0.82, damp), k > 10.5 ? -2.0 : -1.0); o.deep = float2(0.16, 0.0);
            }
            o.positionCS = TransformWorldToHClip(p);
            return o;
        }
        // Cut-out edge one pixel wide, smoothed by alpha-to-coverage.
        float Cut(float2 uv, bool soft) { float a = SAMPLE_TEXTURE2D(_Leaves, sampler_Leaves, uv).a; if (!soft) { clip(a - 0.4); return 1.0; } a = saturate((a - 0.4) / max(fwidth(a), 0.0001) + 0.5); clip(a - 0.004); return a; }
        ENDHLSL
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            AlphaToMask On
            HLSLPROGRAM
            #pragma vertex Grow
            #pragma fragment Shade
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fragment _ _LIGHT_COOKIES
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            float4 Shade(Varyings i, bool front : SV_IsFrontFace) : SV_Target
            {
                float alpha = Cut(i.uv, true); float3 p = i.positionWS, n = normalize(i.normalWS), world = LamWorldMap(p.xz);
                float3 r = SAMPLE_TEXTURE2D(_Relief, sampler_Leaves, i.uv).rgb;
                float3 c = SAMPLE_TEXTURE2D(_Leaves, sampler_Leaves, i.uv).rgb * i.tint.rgb * (i.deep.y > 0.0 ? 0.60 : 0.66) * lerp(0.45, 1.0, r.z);
                bool dead = i.tint.a < -0.5; if (dead) { float3 pic = SAMPLE_TEXTURE2D(_Leaves, sampler_Leaves, i.uv).rgb; c = i.tint.rgb * (i.tint.a < -1.5 ? 1.0 : clamp(dot(pic, float3(0.3, 0.6, 0.1)) * 9.5, 0.45, 1.7)); }
                // The relief's own axes, from how the picture lies on the leaf.
                float3 dx = ddx(p), dy = ddy(p); float2 ux = ddx(i.uv), uy = ddy(i.uv); float3 a = cross(dy, n), b = cross(n, dx), T = a * ux.x + b * uy.x, B = a * ux.y + b * uy.y; float m = rsqrt(max(max(dot(T, T), dot(B, B)), 1e-20));
                float2 q = r.xy * 2.0 - 1.0; float3 flat_ = n; n = normalize(n * sqrt(saturate(1.0 - dot(q, q))) + (T * q.x + B * q.y) * m * 1.7);
                if (!front) { n = -n; flat_ = -flat_; c = lerp(c, dot(c, float3(0.3, 0.6, 0.1)) * float3(1.0, 1.25, 0.72), 0.45) * 1.15; }           // the underside is paler and duller
                float open = saturate(i.deep.x / 0.30), wet = _LamarioWeatherWetness * saturate(0.4 + n.y * 0.6), smoothness = dead ? 0.22 : front ? 0.42 : 0.18;
                LamWet(c, smoothness, wet, 0.25);
                LamSurface s = (LamSurface)0; s.color = c; s.normal = n; s.flatNormal = flat_; s.canopy = world.r; s.crevice = 0.0; s.smoothness = LamStableSmoothness(smoothness, n);
                s.occlusion = r.z * lerp(0.42, 1.0, open * (2.0 - open)) * (i.deep.y > 0.0 ? lerp(0.62, 1.0, saturate(i.deep.y * 1.7)) : 1.0);
                s.through = c * float3(1.35, 1.25, 0.34) * 0.75 * max(i.tint.a, dead && i.tint.a > -1.5 ? 0.22 : 0.0) * lerp(0.6, 1.0, r.z);
                return float4(LamShade(s, p, i.positionCS), alpha);
            }
            ENDHLSL
        }
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ColorMask 0
            HLSLPROGRAM
            #pragma vertex Cast
            #pragma fragment None
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
            float3 _LightDirection;
            Varyings Cast(Attributes v) { Varyings o = Grow(v); if (o.positionCS.x != 2.0 || o.positionCS.z != 2.0) o.positionCS = ApplyShadowClamping(TransformWorldToHClip(ApplyShadowBias(o.positionWS, _LightDirection, _LightDirection))); return o; }
            half4 None(Varyings i) : SV_Target { Cut(i.uv, false); return 0; }
            ENDHLSL
        }
        // Ferns and herbs in the depth and normal pictures, so the screen-space shade darkens the ground under every frond.
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ColorMask R
            HLSLPROGRAM
            #pragma vertex Grow
            #pragma fragment Depth
            half Depth(Varyings i) : SV_Target { Cut(i.uv, false); return i.positionCS.z; }
            ENDHLSL
        }
        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }
            HLSLPROGRAM
            #pragma vertex Grow
            #pragma fragment Normals
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            half4 Normals(Varyings i, bool front : SV_IsFrontFace) : SV_Target
            {
                Cut(i.uv, false);
                float3 n = normalize(i.normalWS) * (front ? 1.0 : -1.0);
                #if defined(_GBUFFER_NORMALS_OCT)
                float2 oct = saturate(PackNormalOctQuadEncode(n) * 0.5 + 0.5);
                return half4(PackFloat2To888(oct), 0.0);
                #else
                return half4(n, 0.0);
                #endif
            }
            ENDHLSL
        }
    }
}
