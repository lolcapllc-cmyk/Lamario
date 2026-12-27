// The cliffs. The surface itself is in Include/LamarioCliffPass.hlsl; the meshes come from Tools/landscape/rock.py.
Shader "Lamario/Cliff"
{
    Properties
    {
        [NoScaleOffset] _Cliff_CH ("Cliff _CH", 2D) = "gray" {}
        [NoScaleOffset] _Cliff_NOS ("Cliff _NOS", 2D) = "gray" {}
        [NoScaleOffset] _Wall_CH ("Wall _CH", 2D) = "gray" {}
        [NoScaleOffset] _Wall_NOS ("Wall _NOS", 2D) = "gray" {}
        [NoScaleOffset] _Lichen_CH ("Lichen _CH", 2D) = "gray" {}
        [NoScaleOffset] _Lichen_NOS ("Lichen _NOS", 2D) = "gray" {}
        [NoScaleOffset] _Turf_CH ("Turf _CH", 2D) = "gray" {}
        [NoScaleOffset] _Turf_NOS ("Turf _NOS", 2D) = "gray" {}
        [NoScaleOffset] _Moss_CH ("Moss _CH", 2D) = "gray" {}
        [NoScaleOffset] _Moss_NOS ("Moss _NOS", 2D) = "gray" {}
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" "Queue" = "Geometry+40" }
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            
            HLSLPROGRAM
            #pragma target 4.6
            #pragma require tessellation tessHW
            #pragma vertex LamCornerVert
            #pragma hull LamHull
            #pragma domain LamDomain
            #pragma fragment LamForward
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_ATLAS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fragment _ _LIGHT_COOKIES
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #include "Assets/Shaders/Include/LamarioCliffPass.hlsl"
            ENDHLSL
        }
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On ColorMask 0
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment LamDepthOnly
            #define LAM_SHADOW
            #include "Assets/Shaders/Include/LamarioCliffPass.hlsl"
            ENDHLSL
        }
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On ColorMask R
            HLSLPROGRAM
            #pragma target 4.6
            #pragma require tessellation tessHW
            #pragma vertex LamCornerVert
            #pragma hull LamHull
            #pragma domain LamDomain
            #pragma fragment LamDepthOnly
            #include "Assets/Shaders/Include/LamarioCliffPass.hlsl"
            ENDHLSL
        }
        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }
            ZWrite On
            HLSLPROGRAM
            #pragma target 4.6
            #pragma require tessellation tessHW
            #pragma vertex LamCornerVert
            #pragma hull LamHull
            #pragma domain LamDomain
            #pragma fragment LamDepthNormals
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            #include "Assets/Shaders/Include/LamarioCliffPass.hlsl"
            ENDHLSL
        }
    }
}
