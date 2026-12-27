// Photographs a tree for Lamario/TreeFar: pass 0 = colour and coverage, pass 1 = normal and how much sky a spot sees.
Shader "Hidden/Lamario/TreeBake"
{
    Properties { _BaseMap ("", 2D) = "white" {} _BaseColor ("", Color) = (1,1,1,1) _BumpMap ("", 2D) = "bump" {} _Cutoff ("", Float) = 0.4 _Cut ("", Float) = 0 _Middle ("", Vector) = (0,0,0,1) }
    SubShader
    {
        Cull Off ZWrite On ZTest LEqual
        HLSLINCLUDE
        #pragma target 4.5
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
        float _Cutoff, _Cut; float4 _Middle, _Eye, _BaseColor;
        struct A { float4 p : POSITION; float3 n : NORMAL; float2 uv : TEXCOORD0; };
        struct V { float4 p : SV_POSITION; float2 uv : TEXCOORD0; float3 n : TEXCOORD1; float3 w : TEXCOORD2; };
        V Vert(A i) { V o; o.w = TransformObjectToWorld(i.p.xyz); o.p = mul(UNITY_MATRIX_VP, float4(o.w, 1)); o.uv = i.uv; o.n = TransformObjectToWorldNormal(i.n); return o; }
        ENDHLSL
        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment F
            float4 F(V i) : SV_Target { float4 c = SAMPLE_TEXTURE2D_BIAS(_BaseMap, sampler_BaseMap, i.uv, -1); if (_Cut > 0.5) clip(c.a - _Cutoff); return float4(c.rgb * _BaseColor.rgb, 1); }
            ENDHLSL
        }
        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment F
            float4 F(V i, bool front : SV_IsFrontFace) : SV_Target
            {
                float4 c = SAMPLE_TEXTURE2D_BIAS(_BaseMap, sampler_BaseMap, i.uv, -1); if (_Cut > 0.5) clip(c.a - _Cutoff);
                float3 n = normalize(i.n); if (dot(n, _Eye.xyz) < 0) n = -n;
                float3 q = (i.w - _Middle.xyz) / _Middle.w;
                if (_Cut > 0.5) n = normalize(n * 0.6 + normalize(q + float3(0, 0.15, 0)));
                float sky = lerp(0.42, 1.0, smoothstep(0.2, 0.95, length(q))) * lerp(0.7, 1.0, saturate(q.y * 0.5 + 0.5));
                return float4(n * 0.5 + 0.5, _Cut > 0.5 ? sky : 0.6);
            }
            ENDHLSL
        }
    }
}
