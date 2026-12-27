// Keeps the map of what has been touched: see LamarioTouch.cs.
Shader "Hidden/Lamario/Touch"
{
    SubShader
    {
        Pass
        {
            ZTest Always ZWrite Off Cull Off
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_Before);
            float4 _Centre;              // xz now, xz before
            float4 _Fade;                // x = time step (s), y = how fast prints wash out (1/s), z = metres across
            int _Marks;
            float4 _MarkA[24], _MarkB[24], _MarkC[24];     // A: x, z, half length, half width; B: way it moves (xz), bend, print; C: long axis (xz), sweep
            struct V { float4 p : SV_POSITION; float2 uv : TEXCOORD0; };
            V Vert(uint id : SV_VertexID)
            {
                V o; o.uv = float2((id << 1) & 2, id & 2); o.p = float4(o.uv * 2.0 - 1.0, 0, 1);
                #if UNITY_UV_STARTS_AT_TOP
                o.p.y = -o.p.y;
                #endif
                return o;
            }
            float2 Place(float2 uv, float2 centre) { float2 w = uv * _Fade.z; return w + round((centre - w) / _Fade.z) * _Fade.z; }
            float4 Frag(V i) : SV_Target
            {
                float4 s = LOAD_TEXTURE2D(_Before, uint2(i.p.xy));
                float2 at = Place(i.uv, _Centre.xy);
                if (any(abs(at - Place(i.uv, _Centre.zw)) > 0.5)) s = 0.0;                  // this spot of the map now stands for new ground
                // Pressed stalks spring back quickly at first, then rise slowly: a trail stays for a while.
                float b = length(s.xy);
                s.xy *= exp(-_Fade.x * (0.012 + 0.75 * smoothstep(0.30, 0.95, b)));
                s.z *= exp(-_Fade.x * _Fade.y);
                s.w *= exp(-_Fade.x * 3.0);
                [loop] for (int k = 0; k < _Marks; k++)
                {
                    float4 a = _MarkA[k], m = _MarkB[k], c = _MarkC[k];
                    float2 d = at - a.xy;
                    float2 q = float2(dot(d, c.xy) / a.z, dot(d, float2(-c.y, c.x)) / a.w);
                    float r = length(q);
                    if (r > 1.6) continue;
                    float inside = 1.0 - smoothstep(0.55, 1.45, r);
                    float2 away = normalize(d + 1e-4) * 0.35 + m.xy * 1.6;
                    float2 push = away * (m.z * inside / max(length(away), 0.6));
                    if (length(push) > length(s.xy) * 0.75) s.xy = lerp(s.xy, push, saturate(inside * 1.5));
                    // A sole presses the ground down and heaps up a little rim.
                    float sole = 1.0 - smoothstep(0.86, 1.08, r), rim = saturate(1.0 - abs(r - 1.22) * 5.0) * 0.28;
                    s.z = max(s.z * (1.0 - rim), sole * m.w) - (s.z < 0.05 ? rim * m.w : 0.0);
                    s.w = max(s.w, inside * c.z);
                }
                return s;
            }
            ENDHLSL
        }
    }
}
