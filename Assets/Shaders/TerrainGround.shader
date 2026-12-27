// Terrain ground for URP. The surface itself is in Include/LamarioGroundPass.hlsl.
Shader "Lamario/TerrainGround"
{
    Properties
    {
        [NoScaleOffset] _Turf_CH ("Turf: colour, height", 2D) = "gray" {}
        [NoScaleOffset] _Turf_NOS ("Turf: normal, occlusion, smoothness", 2D) = "gray" {}
        [NoScaleOffset] _Moss_CH ("Moss: colour, height", 2D) = "gray" {}
        [NoScaleOffset] _Moss_NOS ("Moss: normal, occlusion, smoothness", 2D) = "gray" {}
        [NoScaleOffset] _Litter_CH ("Litter: colour, height", 2D) = "gray" {}
        [NoScaleOffset] _Litter_NOS ("Litter: normal, occlusion, smoothness", 2D) = "gray" {}
        [NoScaleOffset] _Scree_CH ("Scree: colour, height", 2D) = "gray" {}
        [NoScaleOffset] _Scree_NOS ("Scree: normal, occlusion, smoothness", 2D) = "gray" {}
        [NoScaleOffset] _Pebbles_CH ("Pebbles: colour, height", 2D) = "gray" {}
        [NoScaleOffset] _Pebbles_NOS ("Pebbles: normal, occlusion, smoothness", 2D) = "gray" {}
        [NoScaleOffset] _Mud_CH ("Mud: colour, height", 2D) = "gray" {}
        [NoScaleOffset] _Mud_NOS ("Mud: normal, occlusion, smoothness", 2D) = "gray" {}
        [NoScaleOffset] _Rock_CH ("Rock: colour, height", 2D) = "gray" {}
        [NoScaleOffset] _Rock_NOS ("Rock: normal, occlusion, smoothness", 2D) = "gray" {}
        _Rock ("Rock: starts at slope, complete at slope, tiling (1/m)", Vector) = (0.30, 0.42, 0.14, 0)
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" "Queue" = "Geometry+50" }
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Cull Off
            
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
            #include "Assets/Shaders/Include/LamarioGroundPass.hlsl"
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
            #include "Assets/Shaders/Include/LamarioGroundPass.hlsl"
            ENDHLSL
        }
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            Cull Off
            ZWrite On ColorMask R
            HLSLPROGRAM
            #pragma target 4.6
            #pragma require tessellation tessHW
            #pragma vertex LamCornerVert
            #pragma hull LamHull
            #pragma domain LamDomain
            #pragma fragment LamDepthOnly
            #include "Assets/Shaders/Include/LamarioGroundPass.hlsl"
            ENDHLSL
        }
        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }
            Cull Off
            ZWrite On
            HLSLPROGRAM
            #pragma target 4.6
            #pragma require tessellation tessHW
            #pragma vertex LamCornerVert
            #pragma hull LamHull
            #pragma domain LamDomain
            #pragma fragment LamDepthNormals
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            #include "Assets/Shaders/Include/LamarioGroundPass.hlsl"
            ENDHLSL
        }
    }
}
