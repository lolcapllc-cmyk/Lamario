// River stones, cobbles and broken rock: real bodies (see LamarioStones), each with its own mineral, grain and veins.
Shader "Lamario/Stone"
{
    Properties
    {
        [NoScaleOffset] _Rock_CH ("Grain: colour, height", 2D) = "gray" {}
        [NoScaleOffset] _Rock_NOS ("Grain: normal, occlusion, smoothness", 2D) = "gray" {}
        [NoScaleOffset] _MossMap ("Moss colour, height", 2D) = "black" {}
        _Broken ("0 = worn by water, 1 = broken by frost", Range(0, 1)) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" "Queue" = "Geometry" }
        HLSLINCLUDE
        #pragma target 4.5
        #pragma multi_compile_instancing
        #pragma instancing_options renderinglayer procedural:LamPlace
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Assets/Shaders/Include/LamarioLighting.hlsl"
        TEXTURE2D(_Rock_CH); SAMPLER(sampler_Rock_CH);
        TEXTURE2D(_Rock_NOS);
        TEXTURE2D(_MossMap); SAMPLER(sampler_MossMap);
        CBUFFER_START(UnityPerMaterial)
            float _Broken;
        CBUFFER_END
        float _StoneRange;          // metres: a stone has shrunk to nothing here, so none ever pops in or out
        float3 _LightDirection;

        struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; UNITY_VERTEX_INPUT_INSTANCE_ID };
        struct Varyings
        {
            float4 positionCS : SV_POSITION;
            float3 positionWS : TEXCOORD0;
            float3 normalWS   : TEXCOORD1;
            float3 metres     : TEXCOORD2;      // place on the stone itself, in metres
            float3 onStone    : TEXCOORD3;      // direction out of its middle, in its own frame
            nointerpolation float4 id : TEXCOORD4;   // xy = random, zw = where it stands
        };

        Varyings Vert(Attributes v)
        {
            Varyings o = (Varyings)0;
            UNITY_SETUP_INSTANCE_ID(v);
            float4x4 m = UNITY_MATRIX_M;
            float3 pivot = float3(m._m03, m._m13, m._m23);
            float3 scale = float3(length(m._m00_m10_m20), length(m._m01_m11_m21), length(m._m02_m12_m22));
            float3 p = TransformObjectToWorld(v.positionOS.xyz);
            if (_StoneRange > 0.0) p = lerp(pivot - float3(0, scale.y * 0.3, 0), p, smoothstep(_StoneRange, _StoneRange * 0.78, distance(pivot, _WorldSpaceCameraPos)));
            float3 n = TransformObjectToWorldNormal(v.normalOS);
            o.positionCS = TransformWorldToHClip(p);
            o.positionWS = p;
            o.normalWS = n;
            o.metres = v.positionOS.xyz * scale;
            o.onStone = v.positionOS.xyz;
            o.id = float4(LamHash2(floor(scale.xz * 9173.0) + floor(scale.y * 7919.0)), pivot.xz);     // follows the stone when it is moved
            return o;
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_ATLAS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fragment _ _LIGHT_COOKIES
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP

            // Average colours of the stones in the photographed gravel (linear), so both lie together without a seam, plus slate and quartz.
            static const float3 Mineral[10] = {
                float3(0.300, 0.222, 0.135), float3(0.420, 0.372, 0.310), float3(0.180, 0.142, 0.100), float3(0.230, 0.180, 0.120), float3(0.118, 0.092, 0.066),
                float3(0.250, 0.215, 0.170), float3(0.310, 0.268, 0.215), float3(0.200, 0.192, 0.180), float3(0.110, 0.116, 0.120), float3(0.205, 0.108, 0.078) };

            float4 Frag(Varyings i) : SV_Target
            {
                float3 p = i.positionWS, N = normalize(i.normalWS);
                float3 world = LamWorldMap(p.xz);
                float r1 = i.id.x, r2 = i.id.y, r3 = frac(r1 * 37.7 + r2 * 11.3), r4 = frac(r1 * 91.1 + r2 * 53.9);
                float3 base = Mineral[min((int)(r1 * r1 * 3.0 + r2 * 7.0), 9)] * lerp(0.72, 1.18, r3);
                base = lerp(base, float3(0.098, 0.092, 0.080) * lerp(0.65, 1.25, r3) * lerp(1.0, float3(1.06, 1.0, 0.90), r2), _Broken * 0.9);

                // Grain, projected onto the three sides of the stone.
                float3 on = normalize(i.onStone);
                float3 bw = pow(abs(on), 4.0); bw /= bw.x + bw.y + bw.z;
                float s = lerp(3.1, 1.3, _Broken);
                float3 q = i.metres * s + float3(r1, r2, r3) * 17.0;
                float4 a = SAMPLE_TEXTURE2D(_Rock_CH, sampler_Rock_CH, q.zy) * bw.x + SAMPLE_TEXTURE2D(_Rock_CH, sampler_Rock_CH, q.xz) * bw.y + SAMPLE_TEXTURE2D(_Rock_CH, sampler_Rock_CH, q.xy) * bw.z;
                float4 g = SAMPLE_TEXTURE2D(_Rock_NOS, sampler_Rock_CH, q.zy) * bw.x + SAMPLE_TEXTURE2D(_Rock_NOS, sampler_Rock_CH, q.xz) * bw.y + SAMPLE_TEXTURE2D(_Rock_NOS, sampler_Rock_CH, q.xy) * bw.z;
                float lum = dot(a.rgb, float3(0.3, 0.55, 0.15));
                // Noise laid on from three sides like the pictures: slanted through the stone it would smear into brush strokes.
                #define LAM_SPOTS(k) (LamNoise((k).zy) * bw.x + LamNoise((k).xz) * bw.y + LamNoise((k).xy) * bw.z)
                float speck = LAM_SPOTS(q * 60.0) * 0.6 + LAM_SPOTS(q * 130.0 + 9.0) * 0.4;
                float3 c = base * lerp(1.0, clamp(lum / lerp(0.22, 0.105, _Broken), 0.45, lerp(1.7, 1.35, _Broken)), lerp(0.55, 0.85, _Broken)) * lerp(0.80, 1.20, speck);
                // Crystals and pits: what makes a stone look like stone from arm's length.
                float grainy = LAM_SPOTS(q * 210.0 + 3.0), pits = LAM_SPOTS(q * 38.0 + r3 * 50.0);
                float close = saturate(1.4 - distance(p, _WorldSpaceCameraPos) * 0.35);
                c *= lerp(1.0, lerp(0.62, 1.42, grainy), close * lerp(0.35, 0.8, r2));
                c *= lerp(1.0, smoothstep(0.10, 0.30, pits) * 0.5 + 0.5, 0.8);
                // Bands of sediment in some stones, a vein of quartz in a few.
                float3 dirBand = normalize(float3(r2 - 0.5, 1.2, r3 - 0.5));
                float along = dot(i.onStone, dirBand) + (LamNoise(i.onStone.xz * 5.0 + r1 * 40.0) - 0.5) * 0.10;
                if (r4 < 0.30) c *= lerp(0.72, 1.18, smoothstep(0.3, 0.7, LamNoise(float2(along * lerp(14.0, 34.0, r1), r3 * 90.0))));
                if (r4 > 0.86) c = lerp(c, float3(0.52, 0.49, 0.44), smoothstep(0.007, 0.002, abs(along - (r2 - 0.5) * 0.24)) * 0.60 * smoothstep(0.30, 0.60, LamNoise(q.xz * 7.0 + q.y * 5.0)));
                float smoothness = lerp(0.27, 0.14, _Broken) + g.w * 0.12;

                // Lichen and moss on stones that stay above the water and out of the sun; brown algae on those that lie in it.
                float under = world.b + _LamarioTideOffset * step(world.b, -41.0) - p.y;
                float dryLand = saturate(-under * 4.0 - 0.4) * step(-900.0, world.b) + step(world.b, -900.0);
                float nz = LamFbm(p.xz * 3.3 + p.y * 2.7);
                float moss = saturate((N.y * 1.1 + nz * 1.3 - 1.62 + world.r * 0.60 + _Broken * 0.22) * 4.0) * dryLand * step(lerp(0.45, 0.18, _Broken), frac(r3 + r2));
                float4 mt = SAMPLE_TEXTURE2D(_MossMap, sampler_MossMap, p.xz * 1.6 + p.y * 0.4);
                c = lerp(c, mt.rgb * 0.62, moss * saturate(mt.a * 1.6));
                float lichen = smoothstep(0.52, 0.80, LAM_SPOTS(q * 9.0 + 31.0) * 0.55 + LAM_SPOTS(q * 41.0 + 5.0) * 0.45) * dryLand * (1.0 - moss) * step(0.6, r4) * 0.45;
                c = lerp(c, float3(0.30, 0.31, 0.24), lichen);
                float inWater = saturate(under * 6.0) * step(-900.0, world.b);
                c = lerp(c, c * float3(0.78, 0.80, 0.56), inWater * saturate(N.y + 0.3) * lerp(0.3, 1.0, nz));
                c = lerp(c, float3(0.052, 0.050, 0.030), saturate((under - 0.5) * 0.22) * 0.7);
                smoothness = lerp(smoothness, 0.12, moss);

                float wetLine = step(-900.0, world.b) * (1.0 - smoothstep(0.02, 0.10 + LamNoise(p.xz * 3.1) * 0.08, -under));
                float wet = saturate(max(wetLine, _LamarioWeatherWetness * saturate(0.4 + N.y * 0.6) * lerp(1.0, 0.7, world.r)));
                LamWet(c, smoothness, wet, 0.42);

                float3 bump = float3(0, g.y * 2.0 - 1.0, g.x * 2.0 - 1.0) * bw.x + float3(g.x * 2.0 - 1.0, 0, g.y * 2.0 - 1.0) * bw.y + float3(g.x * 2.0 - 1.0, g.y * 2.0 - 1.0, 0) * bw.z;
                float3 n = normalize(N + bump * lerp(0.42, 0.75, _Broken));

                LamSurface o = (LamSurface)0;
                o.color = saturate(c);
                o.normal = n;
                o.flatNormal = N;
                o.canopy = world.r;
                o.crevice = 0.0;
                o.smoothness = LamStableSmoothness(saturate(smoothness), n);
                // The underside of a stone sees its neighbours, not the sky.
                o.occlusion = lerp(0.30, 1.0, smoothstep(-0.55, 0.45, N.y)) * lerp(0.75, 1.0, g.z) * lerp(1.0, 0.75, world.r);
                o.through = 0.0;
                return float4(LamShade(o, p, i.positionCS), 1.0);
            }
            ENDHLSL
        }
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ColorMask 0
            HLSLPROGRAM
            #define LAM_SHADOW
            #pragma vertex VertShadow
            #pragma fragment Nothing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
            float4 VertShadow(Attributes v) : SV_POSITION
            {
                Varyings o = Vert(v);
                return ApplyShadowClamping(TransformWorldToHClip(ApplyShadowBias(o.positionWS, normalize(o.normalWS), _LightDirection)));
            }
            half4 Nothing() : SV_Target { return 0; }
            ENDHLSL
        }
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ColorMask R
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Depth
            half4 Depth(Varyings i) : SV_Target { return i.positionCS.z; }
            ENDHLSL
        }
        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Normals
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            half4 Normals(Varyings i) : SV_Target
            {
                float3 n = normalize(i.normalWS);
                #if defined(_GBUFFER_NORMALS_OCT)
                return half4(PackFloat2To888(saturate(PackNormalOctQuadEncode(n) * 0.5 + 0.5)), 0.0);
                #else
                return half4(n, 0.0);
                #endif
            }
            ENDHLSL
        }
    }
}
