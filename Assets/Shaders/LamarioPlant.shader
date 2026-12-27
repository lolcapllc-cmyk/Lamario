// Everything solid that is not the ground: trees, grass, flowers, wood, stones, cliffs.
// Real scanned textures, light shining through leaves, wind, rain, moss and waterline staining.
Shader "Lamario/Plant"
{
    Properties
    {
        [MainTexture] _BaseMap ("Colour (a = cut-out)", 2D) = "white" {}
        [MainColor] _BaseColor ("Tint", Color) = (1, 1, 1, 1)
        _Cutoff ("Cut-out threshold", Range(0, 1)) = 0.4
        [Normal] _BumpMap ("Normal", 2D) = "bump" {}
        _BumpScale ("Normal strength", Float) = 1
        _MetallicGlossMap ("Smoothness (a)", 2D) = "white" {}
        _Smoothness ("Smoothness", Range(0, 1)) = 0.3
        _OcclusionMap ("Occlusion (g)", 2D) = "white" {}
        _OcclusionStrength ("Occlusion strength", Range(0, 1)) = 1
        _TranslucencyMap ("Light through the leaf", 2D) = "black" {}
        _Translucency ("Light through strength", Range(0, 2)) = 0
        _Wind ("Wind: sway (m at 10 m), shiver (m), grass bow", Vector) = (0, 0, 0, 0)
        _Look ("Variation, saturation, self shade height (m), brightness", Vector) = (0, 1, 0, 1)
        _Crown ("Tree crown: middle height, radius, half height (m)", Vector) = (0, 0, 0, 0)
        _SoftNormal ("Normal towards the sky", Range(0, 1)) = 0
        _Porosity ("How much rain darkens it", Range(0, 1)) = 0.6
        _Moss ("Moss", Range(0, 1)) = 0
        _MossMap ("Moss colour, height", 2D) = "black" {}
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull", Float) = 2
        [Toggle(_ALPHATEST_ON)] _AlphaClip ("Cut-out", Float) = 0
        [HideInInspector] _AlphaToMask ("Alpha to coverage", Float) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" "Queue" = "Geometry" }
        Cull [_Cull]

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            AlphaToMask [_AlphaToMask]
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment LamForward
            #pragma shader_feature_local _ALPHATEST_ON
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_ATLAS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fragment _ _LIGHT_COOKIES
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile _ LOD_FADE_CROSSFADE
            #pragma multi_compile_instancing
            #pragma instancing_options renderinglayer procedural:LamPlace
            #include "Assets/Shaders/Include/LamarioPlantPass.hlsl"
            ENDHLSL
        }
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On ZTest LEqual ColorMask 0
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment LamDepthOnly
            #pragma shader_feature_local _ALPHATEST_ON
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #pragma multi_compile _ LOD_FADE_CROSSFADE
            #pragma multi_compile_instancing
            #pragma instancing_options renderinglayer procedural:LamPlace
            #define LAM_SHADOW
            #include "Assets/Shaders/Include/LamarioPlantPass.hlsl"
            ENDHLSL
        }
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On ColorMask R
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment LamDepthOnly
            #pragma shader_feature_local _ALPHATEST_ON
            #pragma multi_compile _ LOD_FADE_CROSSFADE
            #pragma multi_compile_instancing
            #pragma instancing_options renderinglayer procedural:LamPlace
            #include "Assets/Shaders/Include/LamarioPlantPass.hlsl"
            ENDHLSL
        }
        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }
            ZWrite On
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment LamDepthNormals
            #pragma shader_feature_local _ALPHATEST_ON
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            #pragma multi_compile _ LOD_FADE_CROSSFADE
            #pragma multi_compile_instancing
            #pragma instancing_options renderinglayer procedural:LamPlace
            #include "Assets/Shaders/Include/LamarioPlantPass.hlsl"
            ENDHLSL
        }
    }
}
