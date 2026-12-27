// Editor only: turns a scan into flat maps (LamarioScans.Flatten).
Shader "Hidden/Lamario/ScanBake"
{
    Properties { _BaseMap ("", 2D) = "white" {} _BumpMap ("", 2D) = "bump" {} _Mode ("", Float) = 0 }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        Cull Off
        Pass
        {
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap); TEXTURE2D(_BumpMap); SAMPLER(sampler_BumpMap);
            float _Mode; float4x4 _ScanVP, _ScanM;
            struct A { float4 p : POSITION; float3 n : NORMAL; float4 t : TANGENT; float2 uv : TEXCOORD0; };
            struct V { float4 p : SV_POSITION; float3 w : TEXCOORD0; float3 n : TEXCOORD1; float4 t : TEXCOORD2; float2 uv : TEXCOORD3; };
            V Vert(A i)
            {
                V o; o.w = mul(_ScanM, float4(i.p.xyz, 1)).xyz; o.p = mul(_ScanVP, float4(o.w, 1));
                o.n = normalize(mul((float3x3)_ScanM, i.n)); o.t = float4(normalize(mul((float3x3)_ScanM, i.t.xyz)), i.t.w); o.uv = i.uv; return o;
            }
            float4 Frag(V i) : SV_Target
            {
                if (_Mode < 0.5) return float4(SAMPLE_TEXTURE2D_LOD(_BaseMap, sampler_BaseMap, i.uv, 0).rgb, i.w.z);
                float3 t = UnpackNormal(SAMPLE_TEXTURE2D_LOD(_BumpMap, sampler_BumpMap, i.uv, 0));
                float3 n = normalize(i.n), b = cross(n, i.t.xyz) * i.t.w;
                return float4(normalize(t.x * i.t.xyz + t.y * b + t.z * n), 1);
            }
            ENDHLSL
        }
    }
}
