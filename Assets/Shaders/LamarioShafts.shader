// Sunlight made visible by the air: beams between crowns, light lying in the mist over water. Marched at half size through the sun's own shadow map.
Shader "Hidden/Lamario/Shafts"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        ZWrite Off ZTest Always Cull Off
        HLSLINCLUDE
        #pragma target 4.5
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
        #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
        #include "Assets/Shaders/Include/LamarioCommon.hlsl"
        #include "Assets/Shaders/Include/LamarioMeadow.hlsl"
        float4 _LamShaftTexel;
        float Eye(float2 uv) { return LinearEyeDepth(SampleSceneDepth(uv), _ZBufferParams); }
        ENDHLSL
        Pass
        {
            Name "March"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fragment _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            float4 Frag(Varyings i) : SV_Target
            {
                float2 uv = i.texcoord; float raw = SampleSceneDepth(uv);
                float3 end = ComputeWorldSpacePosition(uv, raw, UNITY_MATRIX_I_VP), eye = _WorldSpaceCameraPos, v = end - eye;
                float full = length(v); float3 dir = v / max(full, 1e-3); float len = min(full, 85.0);
                Light sun = GetMainLight(); float mu = dot(dir, sun.direction);
                const float g = 0.62; float phase = (1.0 - g * g) / (4.0 * PI * pow(max(1.0 + g * g - 2.0 * g * mu, 1e-3), 1.5)) + 0.004;
                float low = saturate(1.0 - sun.direction.y * 1.5);
                const int N = 26; float dither = frac(52.9829189 * frac(dot(i.positionCS.xy, float2(0.06711056, 0.00583715))));
                float sum = 0.0, thick = 0.0, last = 0.0;
                for (int k = 0; k < N; k++)
                {
                    float f = (k + dither) / N, t = len * f * (0.35 + 0.65 * f), ds = len * (0.35 + 1.3 * f) / N; float3 p = eye + dir * t;
                    float3 map = LamWorldMap(p.xz); float above = max(p.y - (_LamMeadowInfo.x > 0.5 ? LamMeadowHeight(p.xz) : p.y), 0.0);
                    // Air under leaves is moist and full of pollen; mist hangs low, thickest by the water and when the sun is low.
                    float dens = 0.0005 + 0.0026 * map.r * exp(-above * 0.05) + (0.0030 * low + 0.0040 * _LamarioWeatherWetness) * exp(-above * 0.22) * lerp(0.35, 1.0, saturate(1.0 - map.g * 0.03));
                    dens *= LamDrift(p) * 0.85;
                    float4 sc = TransformWorldToShadowCoord(p); float s = 1.0;
                    #if defined(_MAIN_LIGHT_SHADOWS) || defined(_MAIN_LIGHT_SHADOWS_CASCADE)
                    s = sc.z <= 0.0 || sc.z >= 1.0 ? 1.0 - map.r * 0.93 : _MainLightShadowmapTexture.SampleCmpLevelZero(sampler_LinearClampCompare, sc.xy, sc.z);
                    #endif
                    thick += dens * ds; sum += s * dens * ds * exp(-thick);
                }
                float3 o = sun.color * sun.distanceAttenuation * phase * sum * 1.45 * saturate(sun.direction.y * 12.0 + 0.3) * lerp(1.0, float3(1.0, 0.93, 0.80), 0.7);
                return float4(LamRoll(o), 1);
            }
            ENDHLSL
        }
        Pass
        {
            Name "Smooth"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            float4 Frag(Varyings i) : SV_Target
            {
                float2 uv = i.texcoord; float d = Eye(uv), w = 0.0; float3 c = 0.0;
                [unroll] for (int k = -4; k <= 4; k++) { float2 q = uv + _LamShaftTexel.xy * k; float a = exp(-k * k * 0.09) * exp(-abs(Eye(q) - d) / (0.06 * d + 0.05)); c += SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_LinearClamp, q, 0).rgb * a; w += a; }
                return float4(c / max(w, 1e-4), 1);
            }
            ENDHLSL
        }
        Pass
        {
            Name "Add"
            Blend One One
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            float4 Frag(Varyings i) : SV_Target
            {
                float2 uv = i.texcoord; float d = Eye(uv), w = 1e-4; float3 c = 0.0;
                [unroll] for (int k = 0; k < 4; k++) { float2 q = uv + (float2(k & 1, k >> 1) - 0.5) * _LamShaftTexel.zw; float a = 1e-3 + exp(-abs(Eye(q) - d) / (0.05 * d + 0.03)); c += SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_LinearClamp, q, 0).rgb * a; w += a; }
                return float4(c / w, 0);
            }
            ENDHLSL
        }
        Pass
        {
            // No lens draws a needle at sixty metres as sharply as one at five: glass, air and sensor each spread a point a little.
            Name "Lens"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            float4 Frag(Varyings i) : SV_Target
            {
                float2 uv = i.texcoord, px = _LamShaftTexel.zw; float d = Eye(uv), wide = lerp(0.42, 0.74, smoothstep(7.0, 70.0, d)) + 0.35 * smoothstep(1.1, 0.35, d);
                wide *= max(1.0 / (px.y * 1080.0), 0.6); wide = min(wide, 1.4);
                // Real glass also bends red and blue a hair apart towards the corners (lateral colour): about a pixel at the edge, none in the middle.
                float2 e = uv - 0.5, ca = e * dot(e, e) * 4.0 * px;
                float3 c = 0.0; float w = 0.0;
                [unroll] for (int y = -1; y <= 1; y++) [unroll] for (int x = -1; x <= 1; x++)
                {
                    float a = exp(-(x * x + y * y) / (2.0 * wide * wide)); float2 q = uv + px * float2(x, y);
                    float3 s3 = float3(SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_LinearClamp, q + ca, 0).r, SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_PointClamp, q, 0).g, SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_LinearClamp, q - ca, 0).b);
                    c += min(s3, 60.0) * a; w += a;
                }
                return float4(c / w, 1);
            }
            ENDHLSL
        }
    }
}
