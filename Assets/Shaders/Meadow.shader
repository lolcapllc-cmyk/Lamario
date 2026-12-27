// Meadow grass: every blade, stalk, seed head and petal is geometry. See LamarioMeadow.cs for the tiles it is drawn in.
Shader "Lamario/Meadow"
{
    Properties { _Band ("Drawn from, to (m), blend in, blend out (m)", Vector) = (0, 10, 0, 2) _Width ("Blade width", Float) = 1 }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" "Queue" = "Geometry+20" }
        Cull Off
        HLSLINCLUDE
        #pragma target 4.5
        #pragma multi_compile_instancing
        #pragma instancing_options procedural:LamPlace
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
        #include "Assets/Shaders/Include/LamarioCommon.hlsl"
        #include "Assets/Shaders/Include/LamarioMeadow.hlsl"
        CBUFFER_START(UnityPerMaterial)
            float4 _Band; float _Width;
        CBUFFER_END
        struct Attributes
        {
            float3 root  : POSITION;    // x, z in the tile (m), y = height along the plant 0..1
            float3 off   : NORMAL;      // where this corner lies beside the stalk (m): sideways, up, forward
            float4 plant : TEXCOORD0;   // height factor, lean, turn (rad), its own random number
            float2 kind  : TEXCOORD1;   // x: 0 blade, 1 stalk, 2 seed head, 3 white petal, 4 yellow petal, 5 flower heart, 6 dead blade; y = half width at the foot (m)
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };
        struct Varyings
        {
            float4 positionCS : SV_POSITION;
            float3 positionWS : TEXCOORD0;
            float3 normalWS   : TEXCOORD1;
            float3 color      : TEXCOORD2;
            float4 light      : TEXCOORD3;   // sun reaching it, sky reaching it, how much shines through, gloss
        };
        // Tussocks a step wide, and smaller tufts in them.
        float LamTuft(float2 xz) { return LamNoise(xz * 0.9 + 60.0) * 0.55 + LamNoise(xz * 2.4 + 8.0) * 0.45; }
        Varyings Grow(Attributes v)
        {
            Varyings o = (Varyings)0;
            UNITY_SETUP_INSTANCE_ID(v);
            float3 foot = TransformObjectToWorld(float3(v.root.x, 0, v.root.z));
            float2 xz = foot.xz; float t = v.root.y, r = v.plant.w, k = v.kind.x;
            float dist = distance(float3(xz.x, _WorldSpaceCameraPos.y, xz.y), _WorldSpaceCameraPos);
            float2 look = xz + (LamHash2(xz * 7.0) - 0.5) * 1.5 + (float2(LamNoise(xz * 1.3 + 7.0), LamNoise(xz * 1.3 + 71.0)) - 0.5) * 1.6; float tall = LamMeadowTall(look);
            // Rings hand over blade by blade, each at a distance of its own, so there is never a line.
            float jit = r * 0.8 + 0.1;
            float in_ = _Band.x <= 0.0 ? 1.0 : smoothstep(0.0, 0.4, (dist - _Band.x) / _Band.z + 1.0 - jit), out_ = smoothstep(0.0, 0.4, (_Band.y - dist) / _Band.w + 1.0 - jit - 0.4);
            float grow = min(in_, out_) * step(frac(r * 57.31), tall * lerp(9.0, 11.0, saturate(dist * 0.05 - 0.4)) + 0.03);
            bool flower = k > 2.5 && k < 5.5;
            float patch = LamFbm(xz * (k == 4 ? 0.11 : 0.083) + (k == 4 ? 90.0 : 33.0));
            float ripe = LamMeadowRipe(xz);
            if (k > 0.5 && k < 2.5) grow *= step(frac(r * 91.7), saturate(tall * 2.2 - 0.50) * (0.25 + 0.75 * LamNoise(xz * 0.4 + 5.0)));
            if (flower || v.kind.y < 0.0) grow *= step(0.47 + 0.2 * frac(r * 13.7), patch) * step(0.22, tall);      // a flower stalk has a negative width
            if (grow < 0.02 || tall < 0.03) { o.positionCS = float4(2, 2, 2, 1); return o; }      // the whole plant lands on one point outside the picture
            float h = max(tall, 0.17 * smoothstep(0.03, 0.12, tall)) * v.plant.x * grow * lerp(0.26, 1.62, smoothstep(0.22, 0.78, LamNoise(xz * 0.38 + 140.0) * 0.34 + LamNoise(xz * 0.9 + 60.0) * 0.38 + LamNoise(xz * 2.4 + 8.0) * 0.28)) * lerp(0.50, 1.25, frac(r * 43.7));      // tussocks and the gaps between them
            // Heads of seed stand in loose groups; from further off they are few, thin and bowed.
            bool stalk = k > 0.5 && k < 2.5; float afar = saturate(dist * 0.022 - 0.35);
            if (stalk && v.kind.y > 0.0) { if (frac(r * 17.3) < afar * 0.90 || LamNoise(xz * 0.21 + 50.0) < 0.30 + 0.25 * frac(r * 5.9)) { o.positionCS = float4(2, 2, 2, 1); return o; } h *= lerp(1.0, 0.72, afar); }
            if (k > 0.5 && k < 2.5) { if (h < 0.22) { o.positionCS = float4(2, 2, 2, 1); return o; } }      // no stubble of short stalks
            foot.y = LamMeadowHeight(xz) - 0.035 + (dist < 30.0 ? LamHummock(xz) * smoothstep(30.0, 16.5, dist) : 0.0);
            float s, c; sincos(v.plant.z, s, c);
            float3 fwd = float3(c, 0, s), side = float3(-s, 0, c);
            // A blade is a bow: straight at the foot, falling over further up; long ones more.
            float lean = v.plant.y * (0.55 + 0.9 * h) + (stalk ? 0.35 + 0.35 * afar : 0.95 * saturate(dist * 0.075 - 0.35) * lerp(0.4, 1.4, frac(r * 63.1)));      // from further off only the bowed tips are seen, no stubs
            // Here and there rain and deer have laid it flat, a whole patch one way.
            float laid = smoothstep(0.55, 0.68, LamFbm(xz * 0.17 + 140.0) + (r - 0.5) * 0.10) * saturate(tall * 4.0 - 0.6);
            if (laid > 0.0) { float w2 = LamNoise(xz * 0.06 + 9.0) * 12.0 + (r - 0.5) * 1.1; fwd = normalize(lerp(fwd, float3(cos(w2), 0, sin(w2)), laid * 0.85)); side = float3(-fwd.z, 0, fwd.x); }
            lean = min(lean + laid * 0.9, 1.55);
            float a = lean * t, hgt = h * t;
            float3 p = foot + float3(0, 1, 0) * (hgt * (1.0 - 0.28 * a * a)) + fwd * (h * t * a * 0.62);
            float3 up = normalize(float3(0, 1.0 - 0.6 * a * a, 0) + fwd * a * 1.2);
            // Short grass is dense grass: grazed or trodden it spreads, so its blades cover more.
            float wide = abs(v.kind.y) * _Width * lerp(1.55, 1.15, saturate(tall * 3.0 - 0.3)) * lerp(1.0, 1.7, saturate(dist * 0.03 - 0.6) * saturate(1.2 - tall * 3.0));
            wide *= lerp(0.10, 1.0, smoothstep(0.12, 0.95, distance(p, _WorldSpaceCameraPos)));      // a blade right before the eye would be a plank cut off by the lens
            float px = dist * 0.00052;                                       // half of half a pixel: thinner than that only flickers
            wide = max(wide, px * (flower ? 0.0 : 1.0));
            float3 off = v.off; if (k == 2) off *= lerp(1.0, float3(0.45, 0.85, 0.45), afar);
            p += side * (off.x * (flower || k == 2 ? 1.0 : wide)) + up * off.y + fwd * off.z;
            // Wind: waves of it cross the meadow; every stalk trembles by itself.
            float g = LamGust(xz * 1.6, _Time.y * 1.1), wind = _LamarioWind.z;
            float roll = g * g * 1.1 + 0.12 + 0.16 * sin(_Time.y * (2.6 + r * 1.9) + r * 40.0 + xz.x * 0.7) * (0.3 + g);
            float bow = min(wind * roll * 1.15, 0.85) * t * t * h;
            float2 blow = _LamarioWind.xy * bow + float2(-_LamarioWind.y, _LamarioWind.x) * bow * 0.35 * sin(_Time.y * 1.7 + r * 25.0);
            p.xz += blow; p.y -= dot(blow, blow) / max(h * t, 0.05) * 0.5;
            p = LamLean(p, foot.y, 1.0);
            o.positionWS = p;
            float3 n = normalize(cross(side, up)); n = normalize(n + side * (off.x > 0 ? 0.55 : -0.55) * (k == 0 || k == 6)); if (dot(n, _WorldSpaceCameraPos - p) < 0.0) n = -n;
            // A tussock is lit as one body: a bright side, a dark side, and shade in the gap behind it.
            float melt = saturate(dist * 0.055 - 0.12), tuft = LamTuft(xz);
            float3 body = normalize(float3(tuft - LamTuft(xz + float2(0.22, 0)), 0.16, tuft - LamTuft(xz + float2(0, 0.22))) * float3(1.5, 1, 1.5));
            if (!flower) n = normalize(lerp(n, body, 0.35 + 0.55 * melt));
            o.normalWS = n;
            // ---- colour
            float own = frac(r * 23.7), dry = saturate(ripe * 1.15 + (own - 0.62) * 1.5) * lerp(0.35, 1.0, t);
            float3 green = lerp(LAM_LUSH, LAM_GREEN, saturate(ripe * 1.4 + own * 0.5)) * lerp(lerp(0.75, 0.96, melt), lerp(1.3, 1.04, melt), frac(r * 71.3));
            float3 col = lerp(green * lerp(0.75, 1.25, t), LAM_STRAW * lerp(0.6, 1.1, own), saturate(dry * dry * 0.9 + (t - 0.75) * dry));
            if (k == 6) col = LAM_STRAW * lerp(0.45, 1.0, own);
            if (k == 1) col = lerp(green, LAM_STRAW, saturate(0.25 + ripe + t * 0.3)) * 1.05;
            if (k == 2) col = lerp(float3(0.21, 0.16, 0.105), LAM_STRAW * float3(0.66, 0.62, 0.52), saturate(own * 0.7 + ripe * 0.6)) * lerp(1.0, 0.45, LamWorldMap(xz).r);
            if (k == 3) col = float3(0.68, 0.68, 0.63); if (k == 4) col = float3(0.62, 0.42, 0.012); if (k == 5) col = float3(0.50, 0.27, 0.010);
            // Kinds of grass keep to patches of their own: blue-green, yellow, rusty.
            float sort_ = LamFbm(xz * 0.24 + 200.0), dark = LamNoise(xz * 1.7 + 31.0);
            if (!flower) { col *= lerp(float3(0.78, 0.84, 0.72), float3(1.16, 1.12, 0.80), smoothstep(0.32, 0.68, sort_)) * lerp(0.84, 1.14, dark); if (k == 2) col *= lerp(1.0, 0.55, afar);
                // sorrel and last year's dead stems in patches, rusty and grey-brown among the green
                float rust = smoothstep(0.56, 0.70, LamFbm(xz * 0.13 + 320.0) + (own - 0.5) * 0.22), old = smoothstep(0.60, 0.72, LamFbm(xz * 0.31 + 410.0) + (own - 0.5) * 0.35);
                col = lerp(col, dot(col, float3(0.3, 0.55, 0.15)) * float3(2.05, 0.92, 0.42), rust * 0.20 * saturate(t + 0.2)); col = lerp(col, float3(0.158, 0.130, 0.066) * lerp(0.8, 1.15, own), old * 0.26); }
            // A flower smaller than a point of the picture is a tint in the green, not a white dot.
            if (flower) col = lerp(col, float3(0.20, 0.22, 0.10), saturate(dist * 0.055 - 0.35) * 0.85);
            else col = lerp(col, dot(col, float3(0.3, 0.55, 0.15)) * float3(0.86, 1.08, 0.46), saturate(dist * 0.03 - 0.2) * 0.35);
            // Further off neighbouring blades run together: one blade no longer differs much from the next.
            if (!flower) { float3 mass = LamMeadowFar(xz) * 1.12; col = lerp(col, mass * lerp(0.94, 1.06, own), melt * 0.80); float g0 = dot(col, float3(0.3, 0.55, 0.15)); col = max(lerp(g0.xxx, col, 1.02), 0.0) * float3(0.98, 0.95, 0.84); }
            if (!flower) { float gr = dot(col, float3(0.3, 0.55, 0.15)); col = max(lerp(gr.xxx, col, 0.97), 0.0) * float3(0.93, 0.92, 0.84); }
            o.color = col;
            // ---- light, worked out here and not per pixel: a blade is a pixel wide
            float deep = saturate((p.y - foot.y) / max(tall * 0.75, 0.04));
            o.light.y = lerp(lerp(0.22, 0.52, melt), lerp(1.0, 0.88, melt), deep * (0.45 + 0.55 * deep)) * lerp(1.0, lerp(0.58, 1.16, smoothstep(0.28, 0.62, tuft)), 0.35 + 0.65 * melt) * lerp(1.0, 0.62, LamWorldMap(xz).r); if (dist < 60.0) { float by = LamMeadowFoot(xz); by *= by; o.light.y *= lerp(1.0, 0.62, by * by); }
            float sun = 1.0;
            #if !defined(LAM_CASTER)
            float4 sc = TransformWorldToShadowCoord(p + float3(0, 0.05, 0));
            #if defined(_MAIN_LIGHT_SHADOWS) || defined(_MAIN_LIGHT_SHADOWS_CASCADE)
            float fade = GetMainLightShadowFade(p), beyond = lerp(1.0, 0.30, LamWorldMap(xz).r);
            if (sc.z > 0.0 && sc.z < 1.0)
            {
                float2 e = _MainLightShadowmapSize.xy * 1.2; float l = 0;
                l += SAMPLE_TEXTURE2D_SHADOW(_MainLightShadowmapTexture, sampler_LinearClampCompare, sc.xyz + float3(e.x, e.y * .4, 0.0002)); l += SAMPLE_TEXTURE2D_SHADOW(_MainLightShadowmapTexture, sampler_LinearClampCompare, sc.xyz + float3(-e.x, -e.y * .4, 0.0002));
                l += SAMPLE_TEXTURE2D_SHADOW(_MainLightShadowmapTexture, sampler_LinearClampCompare, sc.xyz + float3(-e.x * .4, e.y, 0.0002)); l += SAMPLE_TEXTURE2D_SHADOW(_MainLightShadowmapTexture, sampler_LinearClampCompare, sc.xyz + float3(e.x * .4, -e.y, 0.0002));
                sun = lerp(l * 0.25, beyond, fade);
            }
            else sun = beyond;
            #endif
            sun *= lerp(lerp(0.30, 0.82, melt), 1.0, saturate(deep * 1.25)) * lerp(1.0, lerp(0.50, 1.10, smoothstep(0.28, 0.60, tuft)), 0.3 + 0.7 * melt);                    // blades shade each other
            #endif
            o.light.x = sun; o.light.z = k == 2 ? 0.45 : flower ? 0.6 : lerp(0.95, 0.55, dry); o.light.w = (k == 0) * (1.0 - dry * 0.6);
            o.positionCS = TransformWorldToHClip(p);
            return o;
        }
        ENDHLSL
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            HLSLPROGRAM
            #pragma vertex Grow
            #pragma fragment Shade
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _LIGHT_COOKIES
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            float4 Shade(Varyings i, bool front : SV_IsFrontFace) : SV_Target
            {
                float3 V = GetWorldSpaceNormalizeViewDir(i.positionWS), n = normalize(i.normalWS);
                Light sun = GetMainLight();
                #if defined(_LIGHT_COOKIES)
                sun.color *= SampleMainLightCookie(i.positionWS);
                #endif
                float3 light = sun.color * i.light.x, L = sun.direction;
                float3 c = i.color; float wet = _LamarioWeatherWetness; c *= lerp(1.0, 0.72, wet);
                // A sward is lit as a whole more than blade by blade.
                float3 soft = normalize(n * 0.75 + float3(0, 1, 0));
                float lit = saturate(dot(soft, L)) * 0.8 + saturate(dot(n, L)) * 0.2;
                float3 o = c * light * lit;
                float behind = saturate(-dot(V, L) * 0.5 + 0.5), through = saturate(-dot(n, L)) * 0.65 + 0.35;
                float3 lum = c * float3(1.12, 1.04, 0.62);                    // light that has gone through a leaf is yellower
                o += lum * light * i.light.z * through * behind * behind * 0.85;
                float3 leafy = lerp(1.0, float3(0.72, 0.68, 0.45), LamWorldMap(i.positionWS.xz).r);
                // Contact shade from the screen: the gaps between tussocks, the grass at the foot of a trunk or stone.
                AmbientOcclusionFactor ssao = GetScreenSpaceAmbientOcclusion(GetNormalizedScreenSpaceUV(i.positionCS));
                leafy *= lerp(1.0, ssao.indirectAmbientOcclusion, 0.85); o *= lerp(1.0, ssao.directAmbientOcclusion, 0.5);
                o += c * (SampleSH(soft) * float3(1.10, 1.0, 0.66) * lerp(1.12, 1.0, saturate(L.y * 1.4)) + sun.color * saturate(L.y) * float3(0.060, 0.058, 0.022)) * i.light.y * leafy;      // the sky, and what sunlit blades throw at each other
                float3 H = normalize(L + V); float nh = saturate(dot(normalize(n + float3(0, 0.35, 0)), H)), gloss = lerp(28.0, 90.0, wet);
                o += light * pow(nh, gloss) * (gloss + 8.0) / 25.0 * 0.035 * i.light.w * lerp(1.0, 2.2, wet) * (0.3 + pow(1.0 - saturate(dot(H, V)), 5.0) * 6.0);
                return float4(LamHaze(o, i.positionWS), 1);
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
            #define LAM_CASTER
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
            float3 _LightDirection;
            Varyings Cast(Attributes v) { Varyings o = Grow(v); if (o.positionCS.w == o.positionCS.w) o.positionCS = ApplyShadowClamping(TransformWorldToHClip(ApplyShadowBias(o.positionWS, _LightDirection, _LightDirection))); return o; }
            half4 None(Varyings i) : SV_Target { return 0; }
            ENDHLSL
        }
        // The blades in the depth and normal pictures too: without them screen-space shade, the lens and the haze took every blade
        // for the ground behind it, so grass never darkened the soil it stands in and was blurred as if it were metres away.
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ColorMask R
            HLSLPROGRAM
            #pragma vertex Grow
            #pragma fragment Depth
            half Depth(Varyings i) : SV_Target { return i.positionCS.z; }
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
            half4 Normals(Varyings i) : SV_Target
            {
                float3 n = normalize(i.normalWS);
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
