// A distant tree: a card showing the photograph of the real model taken from the nearest direction (8 around, 4 up),
// lit by the live sun through its baked normals. Baked by LamarioTrees.
Shader "Lamario/TreeFar"
{
    Properties
    {
        [NoScaleOffset] _BaseMap ("Colour, coverage", 2D) = "white" {}
        [NoScaleOffset] _NormalMap ("Normal, sky visibility", 2D) = "bump" {}
        _Size ("Half size (m), middle height (m)", Vector) = (6, 6, 0, 0)
        _Look ("Variation, saturation, -, brightness", Vector) = (0.45, 0.9, 0, 1)
        _Translucency ("Light through the crown", Color) = (0.10, 0.12, 0.03, 1)
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "TransparentCutout" "Queue" = "AlphaTest" }
        Cull Off
        HLSLINCLUDE
        #pragma target 4.5
        #pragma multi_compile_instancing
        #pragma instancing_options renderinglayer procedural:LamPlace
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Assets/Shaders/Include/LamarioLighting.hlsl"
        TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
        TEXTURE2D(_NormalMap);
        CBUFFER_START(UnityPerMaterial)
            float4 _Size, _Look, _Translucency;
        CBUFFER_END
        struct Attributes { float4 positionOS : POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };
        struct Varyings
        {
            float4 positionCS : SV_POSITION;
            float2 corner : TEXCOORD0;
            float3 positionWS : TEXCOORD1;
            nointerpolation float4 frames : TEXCOORD2;    // column a, column b, row, blend
            nointerpolation float4 pivot : TEXCOORD3;     // xyz, yaw
        };
        Varyings Vert(Attributes v)
        {
            Varyings o = (Varyings)0;
            UNITY_SETUP_INSTANCE_ID(v);
            float3 pivot = float3(UNITY_MATRIX_M._m03, UNITY_MATRIX_M._m13, UNITY_MATRIX_M._m23);
            float3 axis = float3(UNITY_MATRIX_M._m00, UNITY_MATRIX_M._m10, UNITY_MATRIX_M._m20);
            float scale = length(axis);
            float yaw = atan2(-axis.z, axis.x);
            float3 centre = pivot + float3(0, _Size.y * scale, 0);
            float3 d = normalize(_WorldSpaceCameraPos - centre);
            float3 right = normalize(cross(float3(0, 1, 0), d) + float3(1e-5, 0, 0));
            float3 up = cross(d, right);
            float az = (atan2(d.x, d.z) - yaw) / 6.2831853 * 8.0;
            az = frac(az / 8.0) * 8.0;
            o.frames = float4(floor(az), fmod(floor(az) + 1.0, 8.0), clamp(round(asin(saturate(d.y)) * 57.29578 / 22.0), 0.0, 3.0), smoothstep(0.35, 0.65, frac(az)));
            o.corner = v.positionOS.xy;
            // Broad and narrow ones, tall and stunted: nothing on a hillside stands like its neighbour.
            float2 own = LamHash2(floor(pivot.xz * 9.0) + 5.0) - 0.5; float t01 = v.positionOS.y * 0.5 + 0.5, crown = saturate(t01 * 1.6 - 0.35);
            float side = v.positionOS.x * lerp(1.0, 1.0 + own.x * 0.50, crown);
            float tall = (t01 * (1.0 + (own.y + own.x) * 0.26)) * 2.0 - 1.0;
            float3 p = centre + (right * -side + up * tall) * _Size.x * scale;
            o.positionWS = p;
            o.pivot = float4(pivot, yaw);
            o.positionCS = TransformWorldToHClip(p);
            return o;
        }
        float2 Cell(float2 corner, float column, float row)
        {
            float2 uv = clamp(corner * 0.5 + 0.5, 0.004, 0.996);
            return (float2(column, row) + uv) / float2(8.0, 4.0);
        }
        float4 Sample(Varyings i, out float4 normal)
        {
            float2 a = Cell(i.corner, i.frames.x, i.frames.z), b = Cell(i.corner, i.frames.y, i.frames.z);
            float4 ca = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, a), cb = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, b);
            normal = lerp(SAMPLE_TEXTURE2D(_NormalMap, sampler_BaseMap, a), SAMPLE_TEXTURE2D(_NormalMap, sampler_BaseMap, b), i.frames.w);
            return lerp(ca, cb, i.frames.w);
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            AlphaToMask On
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            float4 Frag(Varyings i) : SV_Target
            {
                float4 nm;
                float4 c = Sample(i, nm);
                // The photograph averages thousands of leaves into a smooth skin. Clumps of leaves (about 1 m and 0.4 m across),
                // each with a lit side and a gap of shade behind it, are put back here, and they fray the outline.
                float2 q = i.corner * _Size.x + i.pivot.xz * 3.7 + i.frames.x * 5.3;
                float clump = LamNoise(q * 1.25) * 0.55 + LamNoise(q * 3.1 + 7.0) * 0.45;
                float fine = LamNoise(q * 7.3 + 3.0);
                // Single sprays of leaves, down to what a pixel can still show.
                float px = max(fwidth(q.x), fwidth(q.y)), see1 = saturate(1.6 - px * 14.0), see2 = saturate(1.6 - px * 30.0);
                float spray = lerp(0.5, LamNoise(q * float2(13.0, 17.0) + 5.0), see1), tip = lerp(0.5, LamNoise(q * float2(31.0, 27.0) + 13.0), see2);
                float leaf = saturate(clump * 0.50 + fine * 0.22 + spray * 0.18 + tip * 0.10 + ((spray - 0.5) * 0.35 + (tip - 0.5) * 0.30));
                c.a -= ((1.0 - leaf) * 0.15 + (0.5 - spray) * 0.18 * see1) * lerp(1.0, 0.45, _Size.z) - 0.10 * _Size.z;      // _Size.z = 1: the photograph has its own gaps
                float a = saturate((c.a - 0.36) / max(fwidth(c.a), 1e-3) + 0.5);
                clip(a - 0.01);
                float3 n = nm.xyz * 2.0 - 1.0;
                float s, k; sincos(i.pivot.w, s, k);
                n = normalize(float3(n.x * k + n.z * s, n.y, -n.x * s + n.z * k));
                // Leaves face every way: a crown is not a ball with one dark half, light seeps round and through it.
                float3 sunward = _MainLightPosition.xyz;
                n = normalize(n * 0.62 + float3(0, 0.30, 0) + sunward * 0.22 + (float3(LamNoise(q * 2.3 + 11.0), LamNoise(q * 2.9 + 23.0), LamNoise(q * 2.6 + 31.0)) - 0.5) * 0.7);
                c.rgb *= lerp(0.50, 1.34, smoothstep(0.20, 0.78, leaf));
                float r1 = LamHash(floor(i.pivot.xz * 9.0) + 3.0), r2 = LamHash(floor(i.pivot.xz * 9.0) + 41.0);
                float dry = saturate(_Look.x * (r2 * 0.75 + (LamFbm(i.pivot.xz * 0.035) - 0.5) * 1.6));
                c.rgb *= (1.0 + _Look.x * (r1 - 0.5) * 0.7) * lerp(float3(0.80, 0.95, 0.84), float3(1.20, 1.04, 0.68), dry) * _Look.w;
                c.rgb = lerp(dot(c.rgb, float3(0.2126, 0.7152, 0.0722)).xxx, c.rgb, _Look.y);
                LamSurface m = (LamSurface)0;
                m.color = c.rgb * lerp(0.55, 0.95, nm.a);
                // Beyond the reach of real shadows, neighbours still shade each other: only the tops catch a low sun.
                m.color *= lerp(0.30, 1.0, saturate((i.corner.y * 0.5 + 0.5) * 1.1 - 0.25 + _MainLightPosition.y * 1.7));
                m.color *= lerp(0.80, 0.60, saturate(distance(_WorldSpaceCameraPos, i.pivot.xyz) * 0.004)) * float3(0.99, 1.0, 0.70);      // a wood from afar is mostly the dark between its leaves
                m.normal = n;
                m.flatNormal = n;
                m.canopy = 0.0;
                m.crevice = 0.0;
                m.smoothness = 0.12;
                m.occlusion = nm.a * 0.75;
                m.through = _Translucency.rgb * nm.a * 0.60 * leaf;     // most light is lost inside a whole crown
                m.seep = exp(-(1.0 - abs(i.corner.x)) * _Size.x * 0.45) * smoothstep(0.0, 0.15, _MainLightPosition.y) * 0.22;
                // The card stands where the stem is, in the dark of its own crown. What one sees is the outside, metres nearer, and rough:
                // light and shade fall between the leaves there and never lie on it as on a wall.
                float3 out_ = normalize(_WorldSpaceCameraPos - i.positionWS); float ball = sqrt(saturate(1.0 - i.corner.x * i.corner.x * 2.2));
                float3 rough = float3(LamNoise(q * 1.9 + 51.0), LamNoise(q * 4.3 + 61.0), LamNoise(q * 9.1 + 71.0)) - 0.5;
                float3 at = i.positionWS + out_ * (1.2 + ball * _Size.x * 0.30) + float3(0, 0.8, 0) + rough.xyz * float3(4.5, 3.0, 4.5) + rough.zxy * 2.5;
                return float4(LamShade(m, at, i.positionCS), a);
            }
            ENDHLSL
        }
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ColorMask R
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            half4 Frag(Varyings i) : SV_Target { float4 nm; clip(Sample(i, nm).a - 0.36); return i.positionCS.z; }
            ENDHLSL
        }
        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            half4 Frag(Varyings i) : SV_Target
            {
                float4 nm; clip(Sample(i, nm).a - 0.36);
                float3 n = float3(0, 1, 0);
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
