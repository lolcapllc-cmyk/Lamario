Shader "Lamario/RainParticle"
{
    Properties
    {
        _MainTex ("Particle Texture", 2D) = "white" {}
        _BaseColor ("Tint", Color) = (0.85, 0.91, 0.98, 0.55)
        _LightingInfluence ("Lighting Influence", Range(0, 1)) = 0.88
        _Backscatter ("Sun/Lightning Backscatter", Range(0, 2)) = 0.65
        _SoftParticles ("Soft Particle Depth Fade", Range(0.01, 2.0)) = 0.45
        _NearCameraFade ("Near Camera Fade (m)", Range(0, 3)) = 0.65
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "RenderType" = "Transparent"
            "Queue" = "Transparent+10"
            "IgnoreProjector" = "True"
            "PreviewType" = "Plane"
        }

        Pass
        {
            Name "Forward"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);
            float _LamarioLightningFlash;

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                float4 _BaseColor;
                float _LightingInfluence;
                float _Backscatter;
                float _SoftParticles;
                float _NearCameraFade;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float4 color      : COLOR;
                float2 uv         : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                float4 color      : COLOR;
                float3 positionWS : TEXCOORD1;
                float eyeDepth    : TEXCOORD2;
                float fog         : TEXCOORD3;
            };

            Varyings Vert(Attributes v)
            {
                Varyings o;
                VertexPositionInputs pos = GetVertexPositionInputs(v.positionOS.xyz);
                o.positionCS = pos.positionCS;
                o.positionWS = pos.positionWS;
                o.uv = TRANSFORM_TEX(v.uv, _MainTex);
                o.color = v.color;
                o.eyeDepth = -pos.positionVS.z;
                o.fog = ComputeFogFactor(pos.positionCS.z);
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                half4 tex = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv);
                half alpha = tex.a * _BaseColor.a * i.color.a;
                if (alpha <= 0.002h) discard;

                // Soft camera-lens fade so drops never pop right in front of the player's eyes.
                float nearFade = _NearCameraFade > 0.001 ? smoothstep(1.0, 1.0 + _NearCameraFade * 5.0, i.eyeDepth) : 1.0;

                // Soft scene depth fade so streaks/splashes don't intersect terrain/props harshly.
                float2 screenUV = GetNormalizedScreenSpaceUV(i.positionCS);
                float sceneDepth = LinearEyeDepth(SampleSceneDepth(screenUV), _ZBufferParams);
                float depthFade = saturate((sceneDepth - i.eyeDepth) / max(_SoftParticles, 0.01));

                alpha *= nearFade * depthFade;
                if (alpha <= 0.002h) discard;

                // Physically-inspired water droplet illumination: ambient sky + main light + forward scatter + lightning.
                Light mainLight = GetMainLight();
                float3 viewDir = normalize(GetCameraPositionWS() - i.positionWS);
                float3 ambient = SampleSH(float3(0.0, 1.0, 0.0));
                float forwardScatter = pow(saturate(dot(viewDir, -mainLight.direction)), 4.0);
                float3 lit = ambient * 0.85 + mainLight.color * (0.28 + forwardScatter * _Backscatter);
                lit = lerp(dot(lit, float3(0.3, 0.55, 0.15)).xxx, lit, 0.2);        // water has no colour of its own
                lit += _LamarioLightningFlash * float3(0.75, 0.85, 1.0) * 1.4;

                float3 baseTint = tex.rgb * _BaseColor.rgb * i.color.rgb;
                baseTint = lerp(dot(baseTint, float3(0.3, 0.55, 0.15)).xxx, baseTint, 0.12);     // three pale blues multiplied made ink
                float3 finalColor = baseTint * lerp(float3(1.0, 1.0, 1.0), lit, _LightingInfluence);
                finalColor = MixFog(finalColor, i.fog);
                return half4(finalColor, alpha);
            }
            ENDHLSL
        }
    }
}
