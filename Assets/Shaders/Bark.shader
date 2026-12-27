// The bark of every tree. See Include/LamarioBarkPass.hlsl.
Shader "Lamario/Bark"
{
    Properties
    {
        [NoScaleOffset] _Bark_CH ("Bark: colour, height", 2D) = "gray" {}
        [NoScaleOffset] _Bark_NOS ("Bark: normal, occlusion, smoothness", 2D) = "gray" {}
        [NoScaleOffset] _Moss_CH ("Moss: colour, height", 2D) = "gray" {}
        [NoScaleOffset] _Moss_NOS ("Moss: normal, occlusion, smoothness", 2D) = "gray" {}
        _Wind ("Wind: sway (m at 10 m)", Vector) = (0.3, 0, 0, 0)
        _Tile ("Scan width, height (m), relief (m), share of trees with moss", Vector) = (1, 1, 0.02, 0.6)
        _Tint ("Tint", Vector) = (1, 1, 1, 1)
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" "Queue" = "Geometry+5" }
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            
            HLSLPROGRAM
            #pragma target 4.6
            #pragma require tessellation tessHW
            #pragma multi_compile_instancing
            #pragma instancing_options renderinglayer procedural:LamPlace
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
            #include "Assets/Shaders/Include/LamarioBarkPass.hlsl"
            ENDHLSL
        }
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On ColorMask 0
            HLSLPROGRAM
            #pragma target 4.5
            #pragma multi_compile_instancing
            #pragma instancing_options renderinglayer procedural:LamPlace
            #pragma vertex Vert
            #pragma fragment LamDepthOnly
            #define LAM_SHADOW
            #include "Assets/Shaders/Include/LamarioBarkPass.hlsl"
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
            #pragma multi_compile_instancing
            #pragma instancing_options renderinglayer procedural:LamPlace
            #pragma vertex LamCornerVert
            #pragma hull LamHull
            #pragma domain LamDomain
            #pragma fragment LamDepthOnly
            #include "Assets/Shaders/Include/LamarioBarkPass.hlsl"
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
            #pragma multi_compile_instancing
            #pragma instancing_options renderinglayer procedural:LamPlace
            #pragma vertex LamCornerVert
            #pragma hull LamHull
            #pragma domain LamDomain
            #pragma fragment LamDepthNormals
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            #include "Assets/Shaders/Include/LamarioBarkPass.hlsl"
            ENDHLSL
        }
    }
}
