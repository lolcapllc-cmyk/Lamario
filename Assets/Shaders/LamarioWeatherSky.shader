// The sky: physically scattered daylight (from the sky view texture), sun, moon, stars and the clouds that
// Hidden/Lamario/Clouds paints onto a dome. Driven by LamarioSky.
Shader "Lamario/WeatherSky"
{
    Properties
    {
        _CloudCoverage ("Cloud coverage", Range(0, 1)) = 0.3
        _Storm ("Storm", Range(0, 1)) = 0
        _LightningFlash ("Lightning flash", Range(0, 1)) = 0
        _SunDirection ("Sun direction", Vector) = (0.3, 0.6, 0.4, 0)
        _SunColor ("Sun light reaching the ground", Color) = (1, 0.95, 0.85, 1)
        _WindOffset ("Cloud drift (m)", Vector) = (0, 0, 0, 0)
        _Daylight ("Daylight", Range(0, 1)) = 1
    }
    SubShader
    {
        Tags { "Queue" = "Background" "RenderType" = "Background" "PreviewType" = "Skybox" }
        Cull Off ZWrite Off
        Pass
        {
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Shaders/Include/LamarioCommon.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _SunDirection, _SunColor, _WindOffset;
                float _CloudCoverage, _Storm, _LightningFlash, _Daylight;
            CBUFFER_END

            struct V { float4 p : SV_POSITION; float3 dir : TEXCOORD0; };
            V Vert(float3 v : POSITION)
            {
                V o;
                o.p = TransformObjectToHClip(v);
                o.dir = v;
                return o;
            }

            float4 Frag(V i) : SV_Target
            {
                float3 dir = normalize(i.dir);
                float3 sky = SAMPLE_TEXTURE2D_LOD(_LamarioSkyView, sampler_LamarioSkyView, LamSkyUV(dir), 0).rgb;
                float3 L = _SunDirection.xyz;
                float mu = dot(dir, L);
                float above = smoothstep(-0.004, 0.004, dir.y);

                // Sun disc (0.53 degrees across, dimmer towards its rim) and the moon opposite it.
                float r = acos(clamp(mu, -1.0, 1.0)) / 0.00465;
                float3 disc = _SunColor.rgb * 260.0 * (r < 1.0 ? pow(max(1.0 - r * r, 0.0), 0.3) : 0.0) * (1.0 - saturate(_CloudCoverage * 1.4 - 0.75));
                disc *= step(length(fwidth(dir)), 0.006);
                float m = acos(clamp(-mu, -1.0, 1.0)) / 0.0060;
                disc += float3(0.85, 0.88, 0.95) * 0.35 * smoothstep(1.0, 0.94, m) * (1.0 - _Daylight) * (0.75 + 0.25 * LamNoise(dir.xy * 900.0));

                float3 cell = floor(dir * 260.0), f = frac(dir * 260.0) - 0.5;
                float h = LamHash(cell.xy + cell.z * 37.0);
                float star = smoothstep(0.9972, 1.0, h) * smoothstep(0.30, 0.02, length(f)) * (1.0 - _Daylight) * (1.0 - _Daylight);
                sky += (disc + star * float3(0.75, 0.85, 1.0) * 0.6) * above;

                float4 c = float4(0, 0, 0, 1);
                if (dir.y > 0.0)
                {
                    float2 uv = dir.xz / (1.0 + dir.y) * 0.5 + 0.5;
                    c = lerp(SAMPLE_TEXTURE2D_LOD(_LamarioCloudsA, sampler_LamarioCloudsA, uv, 0), SAMPLE_TEXTURE2D_LOD(_LamarioCloudsB, sampler_LamarioCloudsA, uv, 0), _LamarioCloudBlend);
                }
                // The air in front of far clouds hides them; they fade into the sky they stand in.
                // Lightning inside the cloud lights it from within, thick parts most, uneven like the cloud itself.
                c.rgb += _LightningFlash * float3(0.9, 1.0, 1.25) * 0.9 * (1.0 - c.a) * (0.35 + 1.3 * LamNoise(dir.xz / (0.25 + abs(dir.y)) * 1.7));
                float3 all = sky * c.a + c.rgb;
                // Not while the sky is photographed for the light it gives (a cube: 90 degrees), and never the sun itself.
                if (abs(abs(UNITY_MATRIX_P._m11) - 1.0) > 0.002) 
                {
                    // Around the sun the sensor does give up: a soft glare without an edge, through thin cloud as well.
                    float3 rest = all - disc * above * c.a; float near_ = saturate(mu);
                    all = LamRoll(rest) + rest * (0.55 * pow(near_, 700.0) + 0.16 * pow(near_, 60.0)) + disc * above * smoothstep(0.02, 0.5, c.a);
                }
                return float4(all, 1.0);
            }
            ENDHLSL
        }
    }
}
