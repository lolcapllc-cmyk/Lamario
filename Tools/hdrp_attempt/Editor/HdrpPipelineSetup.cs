using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

/// <summary>Creates the HDRP asset and makes it the project's render pipeline at every quality level.</summary>
public static class HdrpPipelineSetup
{
    public const string Folder = "Assets/Settings/HDRP";
    public const string AssetPath = Folder + "/LamarioHDRP.asset";
    public const string FoliageProfilePath = Folder + "/LamarioFoliage.asset";

    [MenuItem("Tools/Lamario/HDRP/1 Set Up Pipeline")]
    public static void Run()
    {
        EnsureFolder(Folder);
        var asset = AssetDatabase.LoadAssetAtPath<HDRenderPipelineAsset>(AssetPath);
        if (asset == null)
        {
            asset = ScriptableObject.CreateInstance<HDRenderPipelineAsset>();
            AssetDatabase.CreateAsset(asset, AssetPath);
        }

        var s = asset.currentPlatformRenderPipelineSettings;
        s.supportedLitShaderMode = RenderPipelineSettings.SupportedLitShaderMode.DeferredOnly;
        s.colorBufferFormat = RenderPipelineSettings.ColorBufferFormat.R16G16B16A16; // sun glitter on water needs the range
        s.supportSSR = true;
        s.supportSSRTransparent = true;
        s.supportSSAO = true;
        s.supportSSGI = true;
        s.supportSubsurfaceScattering = true;
        s.supportVolumetrics = true;
        s.supportVolumetricClouds = true;
        s.supportWater = true;
        s.waterSimulationResolution = WaterSimulationResolution.High256;
        s.supportWaterDecals = true;
        s.supportWaterExclusion = true;
        s.supportDecals = true;
        s.supportMotionVectors = true;
        s.supportDitheringCrossFade = true;
        s.supportLightLayers = false;
        s.supportRayTracing = false;
        s.supportDistortion = false;
        s.supportCustomPass = true;

        var shadows = s.hdShadowInitParams;
        shadows.maxDirectionalShadowMapResolution = 4096;
        shadows.directionalShadowsDepthBits = DepthBits.Depth32;
        shadows.directionalShadowFilteringQuality = HDShadowFilteringQuality.Medium;
        s.hdShadowInitParams = shadows;

        var lights = s.lightLoopSettings;
        lights.skyReflectionSize = SkyResolution.SkyResolution256;
        s.lightLoopSettings = lights;
        asset.currentPlatformRenderPipelineSettings = s;
        EditorUtility.SetDirty(asset);

        GraphicsSettings.defaultRenderPipeline = asset;
        var quality = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/QualitySettings.asset")[0]);
        var levels = quality.FindProperty("m_QualitySettings");
        for (int i = 0; i < levels.arraySize; i++)
        {
            var level = levels.GetArrayElementAtIndex(i);
            level.FindPropertyRelative("customRenderPipeline").objectReferenceValue = asset;
            level.FindPropertyRelative("lodBias").floatValue = 2f;
            level.FindPropertyRelative("anisotropicTextures").intValue = 2;
        }
        quality.ApplyModifiedPropertiesWithoutUndo();

        var foliage = AssetDatabase.LoadAssetAtPath<DiffusionProfileSettings>(FoliageProfilePath);
        if (foliage == null)
        {
            foliage = ScriptableObject.CreateInstance<DiffusionProfileSettings>();
            AssetDatabase.CreateAsset(foliage, FoliageProfilePath);
        }
        foliage.scatteringDistance = new Color(0.62f, 0.70f, 0.22f);
        foliage.transmissionTint = Color.white;
        EditorUtility.SetDirty(foliage);

        AssetDatabase.SaveAssets();
        Debug.Log("LAMARIO: HDRP asset active: " + (GraphicsSettings.currentRenderPipeline != null ? GraphicsSettings.currentRenderPipeline.GetType().Name : "none")
            + ", graphics API " + SystemInfo.graphicsDeviceType);
    }

    public static void RunAndExit()
    {
        try { Run(); EditorApplication.Exit(0); }
        catch (System.Exception e) { Debug.LogException(e); EditorApplication.Exit(1); }
    }

    public static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = Path.GetDirectoryName(path).Replace('\\', '/');
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
    }
}
