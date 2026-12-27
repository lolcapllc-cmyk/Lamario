using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// The camera of the photoreal pass: a film-like tone curve (ACES) with nothing graded on top, faint bloom, vignette and grain,
/// and stronger contact shade. Applied by itself once on each machine when the project opens (so nothing has to be run by hand),
/// and again from Tools > Lamario > Apply Photoreal Camera. LamarioLook.Pipeline() writes the same values, so Apply Look keeps them.
/// </summary>
[InitializeOnLoad]
public static class LamarioPhotoreal
{
    const int Version = 1;
    const string Marker = "UserSettings/LamarioPhotorealVersion.txt";

    static LamarioPhotoreal() { EditorApplication.delayCall += AutoApply; }

    static void AutoApply()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || Application.isBatchMode) return;
        int had = 0;
        if (File.Exists(Marker)) int.TryParse(File.ReadAllText(Marker).Trim(), out had);
        if (had >= Version) return;
        if (!Apply()) return;
        Directory.CreateDirectory(Path.GetDirectoryName(Marker));
        File.WriteAllText(Marker, Version.ToString());
    }

    [MenuItem("Tools/Lamario/Apply Photoreal Camera")]
    public static void Menu() { Apply(); }

    public static bool Apply()
    {
        var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>("Assets/Settings/MeadowVolumeProfile.asset");
        if (profile == null) { Debug.LogWarning("LAMARIO: MeadowVolumeProfile not found, photoreal camera not applied"); return false; }
        T Get<T>() where T : VolumeComponent
        {
            if (!profile.TryGet(out T c)) { c = profile.Add<T>(true); AssetDatabase.AddObjectToAsset(c, profile); }
            c.active = true;
            return c;
        }
        Get<Tonemapping>().mode.Override(TonemappingMode.ACES);
        var bloom = Get<Bloom>(); bloom.threshold.Override(1.0f); bloom.intensity.Override(0.12f);
        var grade = Get<ColorAdjustments>(); grade.postExposure.Override(0.9f); grade.contrast.Override(0f); grade.saturation.Override(-6f);
        Get<Vignette>().intensity.Override(0.16f);
        var grain = Get<FilmGrain>(); grain.intensity.Override(0.12f); grain.response.Override(0.8f);
        EditorUtility.SetDirty(profile);

        foreach (var sub in AssetDatabase.LoadAllAssetsAtPath("Assets/Settings/PC_Renderer.asset"))
        {
            if (sub == null || sub.GetType().Name != "ScreenSpaceAmbientOcclusion") continue;
            var s = new SerializedObject(sub);
            Set(s, "m_Settings.Intensity", 1.1f);
            Set(s, "m_Settings.Radius", 0.5f);
            Set(s, "m_Settings.DirectLightingStrength", 0.2f);
            s.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(sub);
        }
        AssetDatabase.SaveAssets();
        Debug.Log("LAMARIO: photoreal camera applied (ACES film curve, no grading, contact shade 1.1)");
        return true;
    }

    static void Set(SerializedObject o, string name, float value)
    {
        var p = o.FindProperty(name);
        if (p == null) { Debug.LogWarning("LAMARIO: missing setting " + name); return; }
        p.floatValue = value;
    }
}
