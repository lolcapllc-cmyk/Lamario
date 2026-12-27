// Draws the clear sky into a small texture; the sky, the haze and the water all read it, so they always agree.
Shader "Hidden/Lamario/SkyView"
{
    SubShader
    {
        HLSLINCLUDE
        #pragma target 4.5
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        float4 _MirrorFace;      // face, size, roughness, size of the sharp one
        float4 FullScreen(uint id : SV_VertexID) : SV_POSITION { return float4(float2((id << 1) & 2, id & 2) * 2.0 - 1.0, 0.0, 1.0); }
        float3 FaceDirection(float2 pixel)
        {
            float2 q = pixel / _MirrorFace.y * 2.0 - 1.0;      // x to the right, y downwards
            int f = (int)_MirrorFace.x;
            return normalize(f == 0 ? float3(1, -q.y, -q.x) : f == 1 ? float3(-1, -q.y, q.x) : f == 2 ? float3(q.x, 1, q.y)
                           : f == 3 ? float3(q.x, -1, -q.y) : f == 4 ? float3(q.x, -q.y, 1) : float3(-q.x, -q.y, -1));
        }
        ENDHLSL
        Pass
        {
            ZTest Always ZWrite Off Cull Off
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Shaders/Include/LamarioAtmosphere.hlsl"
            float4 _SunDirection, _SunStrength, _MoonStrength, _Overcast, _Bounce;   // Overcast: rgb colour, a amount
            float _Mie;
            struct V { float4 p : SV_POSITION; float2 uv : TEXCOORD0; };
            V Vert(uint id : SV_VertexID)
            {
                V o; o.uv = float2((id << 1) & 2, id & 2);
                o.p = float4(o.uv * 2.0 - 1.0, 0.0, 1.0);
                #if UNITY_UV_STARTS_AT_TOP
                o.p.y = -o.p.y;
                #endif
                return o;
            }
            float4 Frag(V i) : SV_Target
            {
                float s = i.uv.y * 2.0 - 1.0;
                float el = sign(s) * s * s * 1.5707963, az = (i.uv.x - 0.5) * 6.2831853;
                float3 dir = float3(sin(az) * cos(el), sin(el), cos(az) * cos(el));
                float3 up = float3(dir.x, abs(dir.y), dir.z);
                float3 sky = LamSky(up, _SunDirection.xyz, _Mie, 60.0, 24) * _SunStrength.rgb;
                sky += LamSky(up, -_SunDirection.xyz, _Mie, 60.0, 10) * _MoonStrength.rgb;
                sky += float3(0.0012, 0.0017, 0.0028);                                    // starlight and airglow
                // An overcast sky is brightest overhead, three times the horizon (CIE overcast).
                sky = lerp(sky, _Overcast.rgb * (1.0 + 2.0 * up.y) * 0.4286, _Overcast.a);
                // Below the horizon: light coming back off the ground, for the ambient probe only.
                sky = lerp(sky, _Bounce.rgb, smoothstep(0.0, -0.06, dir.y));
                return float4(sky, 1.0);
            }
            ENDHLSL
        }


        Pass   // 1: sky and clouds onto one face of a cube, without the sun's disc (the lights draw their own glitter)
        {
            ZTest Always ZWrite Off Cull Off
            HLSLPROGRAM
            #pragma vertex FullScreen
            #pragma fragment Frag
            #include "Assets/Shaders/Include/LamarioCommon.hlsl"
            float4 Frag(float4 p : SV_POSITION) : SV_Target
            {
                float3 sum = 0.0;
                for (int k = 0; k < 16; k++)      // the dome is far finer than the cube
                {
                    float3 dir = FaceDirection(p.xy - 0.5 + (float2(k % 4, k / 4) + 0.5) / 4.0);
                    float3 sky = SAMPLE_TEXTURE2D_LOD(_LamarioSkyView, sampler_LamarioSkyView, LamSkyUV(dir), 0).rgb;
                    float4 c = float4(0, 0, 0, 1);
                    if (dir.y > 0.0)
                    {
                        float2 uv = dir.xz / (1.0 + dir.y) * 0.5 + 0.5;
                        c = lerp(SAMPLE_TEXTURE2D_LOD(_LamarioCloudsA, sampler_LamarioCloudsA, uv, 0), SAMPLE_TEXTURE2D_LOD(_LamarioCloudsB, sampler_LamarioCloudsA, uv, 0), _LamarioCloudBlend);
                    }
                    sum += sky * c.a + c.rgb;
                }
                return float4(sum / 16.0, 1.0);
            }
            ENDHLSL
        }

        Pass   // 2: the same seen in a rougher surface (GGX, view along the normal)
        {
            ZTest Always ZWrite Off Cull Off
            HLSLPROGRAM
            #pragma vertex FullScreen
            #pragma fragment Frag
            TEXTURECUBE(_LamarioMirrorRaw); SAMPLER(sampler_LamarioMirrorRaw);
            float4 Frag(float4 p : SV_POSITION) : SV_Target
            {
                float3 N = FaceDirection(p.xy);
                if (_MirrorFace.z < 0.01) return float4(SAMPLE_TEXTURECUBE_LOD(_LamarioMirrorRaw, sampler_LamarioMirrorRaw, N, 0).rgb, 1.0);
                float a = _MirrorFace.z * _MirrorFace.z, a2 = a * a, weight = 0.0;
                float3 T = normalize(cross(abs(N.y) < 0.9 ? float3(0, 1, 0) : float3(1, 0, 0), N)), B = cross(N, T), sum = 0.0;
                const int Count = 96;
                for (int k = 0; k < Count; k++)
                {
                    float u = (k + 0.5) / Count, phi = k * 2.3999632;
                    float c2 = (1.0 - u) / (1.0 + (a2 - 1.0) * u), c = sqrt(c2), s = sqrt(1.0 - c2);
                    float3 H = T * (cos(phi) * s) + B * (sin(phi) * s) + N * c, L = 2.0 * c * H - N;
                    float NoL = dot(N, L);
                    if (NoL <= 0.0) continue;
                    float d = c2 * (a2 - 1.0) + 1.0, pdf = a2 / (3.14159265 * d * d) * 0.25;
                    float lod = 0.5 * log2(max(6.0 * _MirrorFace.w * _MirrorFace.w / (Count * pdf * 12.5663706), 1.0)) + 0.5;
                    sum += SAMPLE_TEXTURECUBE_LOD(_LamarioMirrorRaw, sampler_LamarioMirrorRaw, L, lod).rgb * NoL;
                    weight += NoL;
                }
                return float4(sum / max(weight, 1e-4), 1.0);
            }
            ENDHLSL
        }
    }
}
