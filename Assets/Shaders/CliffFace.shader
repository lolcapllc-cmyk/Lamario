Shader "Lamario/CliffFace"
{
    Properties
    {
        _CliffMap ("World Rock Albedo", 2D) = "gray" {}
        _CliffNormal ("World Rock Normal", 2D) = "bump" {}
        _CliffScale ("World Tiling (1/m)", Float) = 0.12
        _Smoothness ("Dry Smoothness", Range(0, 1)) = 0.12
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" "Queue" = "Geometry" }
        Cull Off

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            ZWrite On

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile _ EVALUATE_SH_MIXED EVALUATE_SH_VERTEX
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_CliffMap);    SAMPLER(sampler_CliffMap);
            TEXTURE2D(_CliffNormal); SAMPLER(sampler_CliffNormal);
            float _LamarioWeatherWetness;

            CBUFFER_START(UnityPerMaterial)
                float _CliffScale;
                float _Smoothness;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float fog : TEXCOORD2;
                DECLARE_LIGHTMAP_OR_SH(staticLightmapUV, vertexSH, 3);
            };

            Varyings Vert(Attributes v)
            {
                Varyings o;
                VertexPositionInputs pos = GetVertexPositionInputs(v.positionOS.xyz);
                o.positionWS = pos.positionWS;
                o.positionCS = pos.positionCS;
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.fog = ComputeFogFactor(pos.positionCS.z);
                OUTPUT_SH(o.normalWS, o.vertexSH);
                return o;
            }

            float4 Frag(Varyings i, FRONT_FACE_TYPE face : FRONT_FACE_SEMANTIC) : SV_Target
            {
                float3 n = normalize(i.normalWS);
                n *= IS_FRONT_VFACE(face, 1.0, -1.0);
                float3 blend = pow(abs(n), 4.0);
                blend /= max(blend.x + blend.y + blend.z, 0.0001);

                float2 uvX = i.positionWS.zy * _CliffScale;
                float2 uvY = i.positionWS.xz * _CliffScale;
                float2 uvZ = i.positionWS.xy * _CliffScale;
                float3 rockX = SAMPLE_TEXTURE2D(_CliffMap, sampler_CliffMap, uvX).rgb;
                float3 rockY = SAMPLE_TEXTURE2D(_CliffMap, sampler_CliffMap, uvY).rgb;
                float3 rockZ = SAMPLE_TEXTURE2D(_CliffMap, sampler_CliffMap, uvZ).rgb;
                float3 albedo = rockX * blend.x + rockY * blend.y + rockZ * blend.z;

                // Reorient each tangent-space normal into its world-space projection, then whiteout
                // blend it with the geometric normal. This is the same axis-aware method used by
                // Unity's generated Triplanar normal code; blending tangent normals directly makes
                // whole faces go dark or point in the wrong direction.
                float3 nx = UnpackNormalScale(SAMPLE_TEXTURE2D(_CliffNormal, sampler_CliffNormal, uvX), 0.72);
                float3 ny = UnpackNormalScale(SAMPLE_TEXTURE2D(_CliffNormal, sampler_CliffNormal, uvY), 0.72);
                float3 nz = UnpackNormalScale(SAMPLE_TEXTURE2D(_CliffNormal, sampler_CliffNormal, uvZ), 0.72);
                nx = float3(nx.xy + n.zy, abs(nx.z) * n.x);
                ny = float3(ny.xy + n.xz, abs(ny.z) * n.y);
                nz = float3(nz.xy + n.xy, abs(nz.z) * n.z);
                float3 normalWS = normalize(nx.zyx * blend.x + ny.xzy * blend.y + nz.xyz * blend.z);

                float wetness = saturate(_LamarioWeatherWetness);
                albedo *= lerp(1.0, 0.70, wetness);
                float3 viewWS = GetWorldSpaceNormalizeViewDir(i.positionWS);
                InputData inputData = (InputData)0;
                inputData.positionWS = i.positionWS;
                inputData.normalWS = normalWS;
                inputData.viewDirectionWS = viewWS;
                inputData.shadowCoord = TransformWorldToShadowCoord(i.positionWS);
                inputData.fogCoord = i.fog;
                inputData.bakedGI = SAMPLE_GI(i.staticLightmapUV, i.vertexSH, normalWS);
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(i.positionCS);

                SurfaceData surfaceData = (SurfaceData)0;
                surfaceData.albedo = albedo;
                surfaceData.metallic = 0.0;
                surfaceData.specular = half3(0.04, 0.04, 0.04);
                surfaceData.smoothness = lerp(_Smoothness, 0.68, wetness);
                surfaceData.occlusion = 1.0;
                surfaceData.alpha = 1.0;
                half4 color = UniversalFragmentPBR(inputData, surfaceData);
                color.rgb = MixFog(color.rgb, i.fog);
                return color;
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull Off

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex ShadowVert
            #pragma fragment ShadowFrag
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;
            struct ShadowAttributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; };
            struct ShadowVaryings { float4 positionCS : SV_POSITION; };
            ShadowVaryings ShadowVert(ShadowAttributes v)
            {
                ShadowVaryings o;
                float3 posWS = TransformObjectToWorld(v.positionOS.xyz);
                float3 nrmWS = TransformObjectToWorldNormal(v.normalOS);
                #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                    float3 lightDir = normalize(_LightPosition - posWS);
                #else
                    float3 lightDir = _LightDirection;
                #endif
                o.positionCS = TransformWorldToHClip(ApplyShadowBias(posWS, nrmWS, lightDir));
                #if UNITY_REVERSED_Z
                    o.positionCS.z = min(o.positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #else
                    o.positionCS.z = max(o.positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #endif
                return o;
            }
            half4 ShadowFrag(ShadowVaryings i) : SV_Target { return 0; }
            ENDHLSL
        }
    }
}
