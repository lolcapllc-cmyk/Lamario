using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Everything that decides how Lamario looks, in one place: render settings, textures, materials, shadows and the baked map
/// the shaders read. Safe to run again at any time; the world builders (meadow, hills, river, extras) call Materials() when
/// they finish, so rebuilding the world never brings the old look back.
///   Tools > Lamario > Apply Look   or   -executeMethod LamarioLook.Run
/// </summary>
public static class LamarioLook
{
    const string ScenePath = "Assets/Scenes/GrassScene.unity";
    const string CloudPath = "Assets/Weather/CloudNoise.asset";
    const string MapPath = "Assets/Ground/LamarioWorldMap.asset";
    static readonly string[] Layers = { "Turf", "Moss", "Litter", "Scree", "Pebbles", "Mud", "Rock" };
    static readonly string[] Scans = { "Cliff", "Lichen", "BarkMaple", "BarkOak", "BarkOld", "BarkPine", "BarkZelkova", "Leaves", "ForestMud" };
    static readonly StringBuilder log = new StringBuilder();

    [MenuItem("Tools/Lamario/Apply Look")]
    public static void Menu()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        Apply();
    }

    public static void Run()
    {
        Apply();
        EditorApplication.Exit(0);
    }

    /// <summary>Compiles every pass of every Lamario shader and prints what the compiler says.</summary>
    public static void CheckShaders()
    {
        int bad = 0;
        AssetDatabase.Refresh();
        foreach (var guid in AssetDatabase.FindAssets("t:Shader", new[] { "Assets/Shaders" }))
        {
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(AssetDatabase.GUIDToAssetPath(guid));
            var data = ShaderUtil.GetShaderData(shader);
            var pass = data.GetSubshader(0);
            for (int p = 0; p < pass.PassCount; p++)
                foreach (var keywords in new[] { new string[0], new[] { "_ALPHATEST_ON", "_MAIN_LIGHT_SHADOWS_CASCADE", "_SHADOWS_SOFT", "_SHADOWS_SOFT_MEDIUM", "_SCREEN_SPACE_OCCLUSION", "_CLUSTER_LIGHT_LOOP", "_ADDITIONAL_LIGHTS", "INSTANCING_ON", "LOD_FADE_CROSSFADE", "_GBUFFER_NORMALS_OCT" } })
                    foreach (var stage in new[] { UnityEditor.Rendering.ShaderType.Vertex, UnityEditor.Rendering.ShaderType.Hull, UnityEditor.Rendering.ShaderType.Domain, UnityEditor.Rendering.ShaderType.Fragment })
                    {
                        if (!pass.GetPass(p).HasShaderStage(stage)) continue;
                        var known = keywords.Where(k => shader.keywordSpace.keywordNames.Contains(k)).ToArray();
                        if (keywords.Length > 0 && known.Length == 0) continue;
                        var v = pass.GetPass(p).CompileVariant(stage, known, UnityEditor.Rendering.ShaderCompilerPlatform.D3D, BuildTarget.StandaloneWindows64);
                        foreach (var m in v.Messages)
                            if (m.severity == UnityEditor.Rendering.ShaderCompilerMessageSeverity.Error || keywords.Length > 0)
                                Debug.Log("LAMARIO: " + m.severity + " " + shader.name + " / " + pass.GetPass(p).Name + " " + stage + ": " + m.message + " (" + Path.GetFileName(m.file) + ":" + m.line + ")");
                        if (!v.Success) bad++;
                    }
        }
        Debug.Log("LAMARIO: shader check finished, failed variants: " + bad);
        EditorApplication.Exit(bad == 0 ? 0 : 1);
    }

    /// <summary>For the other builders: puts materials, trees and lighting back after they have rebuilt part of the scene.</summary>
    public static void Reapply() { Apply(); }
    /// <summary>Only the picture: render settings, film curve, beams of light.</summary>
    public static void Picture() { log.Clear(); EditorSceneManager.OpenScene(ScenePath); Pipeline(); var world = UnityEngine.Object.FindAnyObjectByType<LamarioWorldData>(); world.openExposure = 1.05f; world.shadeExposure = 1.7f; world.editorHour = 7.2f; var hills = UnityEngine.Object.FindAnyObjectByType<HillScatter>(); foreach (var l in hills.layers) if (Has(l.name, "fern", "nettle", "periwinkle", "celandine", "wood grass", "weeds", "bushes")) l.maxSlope = Mathf.Min(l.maxSlope, 0.68f); EditorUtility.SetDirty(hills); var clock = UnityEngine.Object.FindAnyObjectByType<LamarioWeatherDirector>(); clock.timeOfDay = 7.2f; EditorUtility.SetDirty(clock); EditorUtility.SetDirty(world); EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene()); EditorSceneManager.SaveOpenScenes(); AssetDatabase.SaveAssets(); Debug.Log("LAMARIO: picture set\n" + log); }

    /// <summary>Only the wood of the trees again, after a change to LamarioReduce or LamarioTrees.</summary>
    public static void Rewood()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/GrassScene.unity"); log.Clear();
        var forest = UnityEngine.Object.FindAnyObjectByType<FarForest>(); forest.enabled = false;
        LamarioTrees.Rewood(forest.species, log);
        Trees();
        AssetDatabase.SaveAssets(); EditorSceneManager.MarkSceneDirty(forest.gameObject.scene); EditorSceneManager.SaveScene(forest.gameObject.scene);
        Debug.Log("LAMARIO: trees made again\n" + log);
    }

    static void Apply()
    {
        log.Clear();
        EditorSceneManager.OpenScene(ScenePath);
        Pipeline();
        Textures();
        Materials();
        Clouds();
        FallenLeaves();
        Details();
        Trees();
        Scene();
        Floor();
        Solids();
        Stones();
        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        EditorSceneManager.SaveOpenScenes();
        AssetDatabase.SaveAssets();
        Directory.CreateDirectory("Logs");
        File.WriteAllText("Logs/LookReport.txt", log.ToString());
        Debug.Log("LAMARIO: look applied\n" + log);
    }

    // ------------------------------------------------------------------ render settings

    static void Set(SerializedObject o, string name, object value)
    {
        var p = o.FindProperty(name);
        if (p == null) { log.AppendLine("  missing setting " + name); return; }
        if (value is bool b) p.boolValue = b;
        else if (value is int i) p.intValue = i;
        else p.floatValue = Convert.ToSingle(value);
    }

    static void Pipeline()
    {
        var asset = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>("Assets/Settings/PC_RPAsset.asset");
        var o = new SerializedObject(asset);
        Set(o, "m_RequireDepthTexture", true);
        Set(o, "m_RequireOpaqueTexture", true);
        Set(o, "m_OpaqueDownsampling", 0);
        Set(o, "m_SupportsHDR", true);
        Set(o, "m_MSAA", 4);
        Set(o, "m_MainLightShadowmapResolution", 4096);
        Set(o, "m_ShadowDistance", 170f);
        Set(o, "m_ShadowCascadeCount", 4);
        o.FindProperty("m_Cascade4Split").vector3Value = new Vector3(0.055f, 0.16f, 0.42f);
        Set(o, "m_CascadeBorder", 0.12f);
        Set(o, "m_ShadowDepthBias", 0.6f);
        Set(o, "m_ShadowNormalBias", 0.5f);
        Set(o, "m_SoftShadowsSupported", true);
        Set(o, "m_SoftShadowQuality", 2);
        o.ApplyModifiedPropertiesWithoutUndo();

        foreach (var sub in AssetDatabase.LoadAllAssetsAtPath("Assets/Settings/PC_Renderer.asset"))
        {
            if (sub == null || sub.GetType().Name != "ScreenSpaceAmbientOcclusion") continue;
            var s = new SerializedObject(sub);
            Set(s, "m_Settings.AOMethod", 1);          // a fixed pattern: the default one is reshuffled every frame, which flickers
            Set(s, "m_Settings.Downsample", false);
            Set(s, "m_Settings.Intensity", 1.1f);
            Set(s, "m_Settings.Radius", 0.5f);
            Set(s, "m_Settings.DirectLightingStrength", 0.2f);
            Set(s, "m_Settings.Falloff", 120f);
            s.ApplyModifiedPropertiesWithoutUndo();
        }

        // A camera, not a filter: a neutral film curve, a trace of glare, nothing tinted.
        var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>("Assets/Settings/MeadowVolumeProfile.asset");
        T Get<T>() where T : VolumeComponent
        {
            if (!profile.TryGet(out T c)) { c = profile.Add<T>(true); AssetDatabase.AddObjectToAsset(c, profile); }
            c.active = true;
            return c;
        }
        var tone = Get<Tonemapping>(); tone.mode.Override(TonemappingMode.ACES);      // a film-like toe: shade goes properly dark, as in a photograph
        var bloom = Get<Bloom>(); bloom.threshold.Override(1.0f); bloom.intensity.Override(0.12f); bloom.scatter.Override(0.70f); bloom.clamp.Override(60f); bloom.highQualityFiltering.Override(true);
        // Film and sensors see leaves olive, not emerald; the greens of the scans are calmed as one.
        var curves = Get<ColorCurves>();
        TextureCurve Hue(params Keyframe[] keys) { for (int i = 0; i < keys.Length; i++) { keys[i].inTangent = 0f; keys[i].outTangent = 0f; } return new TextureCurve(keys, 0.5f, true, new Vector2(0f, 1f)); }
        curves.hueVsSat.Override(Hue(new Keyframe(0.05f, 0.42f), new Keyframe(0.17f, 0.42f), new Keyframe(0.30f, 0.35f), new Keyframe(0.42f, 0.38f), new Keyframe(0.52f, 0.48f), new Keyframe(0.62f, 0.46f), new Keyframe(0.80f, 0.5f)));
        curves.hueVsHue.Override(Hue(new Keyframe(0.12f, 0.5f), new Keyframe(0.24f, 0.487f), new Keyframe(0.36f, 0.482f), new Keyframe(0.50f, 0.5f), new Keyframe(0.90f, 0.5f)));
        var renderer = AssetDatabase.LoadAssetAtPath<ScriptableRendererData>("Assets/Settings/PC_Renderer.asset");
        if (!renderer.rendererFeatures.Any(f => f is LamarioShafts))
        {
            var shafts = ScriptableObject.CreateInstance<LamarioShafts>(); shafts.name = "LamarioShafts"; shafts.shader = Find("Hidden/Lamario/Shafts");
            AssetDatabase.AddObjectToAsset(shafts, renderer); AssetDatabase.TryGetGUIDAndLocalFileIdentifier(shafts, out _, out long id);
            var data = new SerializedObject(renderer); var list = data.FindProperty("m_RendererFeatures"); var map = data.FindProperty("m_RendererFeatureMap");
            list.arraySize++; list.GetArrayElementAtIndex(list.arraySize - 1).objectReferenceValue = shafts; map.arraySize++; map.GetArrayElementAtIndex(map.arraySize - 1).longValue = id;
            data.ApplyModifiedPropertiesWithoutUndo(); EditorUtility.SetDirty(renderer);
        }
        var white = Get<WhiteBalance>(); white.temperature.Override(0f); white.tint.Override(0f);
        var grade = Get<ColorAdjustments>(); grade.postExposure.Override(0.9f); grade.contrast.Override(0f); grade.saturation.Override(-6f);      // the film curve gives the contrast; no grading on top grade.colorFilter.Override(Color.white);
        // What every lens and sensor adds: corners a little darker, a breath of grain in the shadows.
        var corner = Get<Vignette>(); corner.intensity.Override(0.16f); corner.smoothness.Override(0.55f); corner.color.Override(Color.black);
        var grain = Get<FilmGrain>(); grain.type.Override(FilmGrainLookup.Thin1); grain.intensity.Override(0.12f); grain.response.Override(0.8f);
        EditorUtility.SetDirty(profile);
    }
    /// <summary>Only the camera: glare, film curve, corners, grain.</summary>
    public static void Camera_() { Pipeline(); AssetDatabase.SaveAssets(); Debug.Log("LAMARIO: camera set"); }

    // ------------------------------------------------------------------ textures

    static void Import(string path, bool colour, bool normal, int size, TextureImporterFormat format, int aniso)
    {
        AssetDatabase.ImportAsset(path);
        var t = AssetImporter.GetAtPath(path) as TextureImporter;
        if (t == null) throw new Exception("missing texture " + path);
        var p = t.GetPlatformTextureSettings("Standalone");
        if (t.sRGBTexture == colour && t.anisoLevel == aniso && p.overridden && p.format == format && p.maxTextureSize == size &&
            (t.textureType == TextureImporterType.NormalMap) == normal) return;
        t.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
        t.sRGBTexture = colour;
        t.alphaSource = TextureImporterAlphaSource.FromInput;
        t.alphaIsTransparency = false;
        t.mipmapEnabled = true;
        t.wrapMode = TextureWrapMode.Repeat;
        t.filterMode = FilterMode.Trilinear;
        t.anisoLevel = aniso;
        t.maxTextureSize = size;
        p.overridden = true; p.format = format; p.maxTextureSize = size;
        t.SetPlatformTextureSettings(p);
        t.SaveAndReimport();
    }

    static void Textures()
    {
        foreach (var layer in Layers.Concat(Scans))
        {
            Import("Assets/Ground/Textures/" + layer + "_CH.png", true, false, 4096, TextureImporterFormat.BC7, 8);
            Import("Assets/Ground/Textures/" + layer + "_NOS.png", false, false, 4096, TextureImporterFormat.BC7, 8);
        }
        Import("Assets/Ground/Textures/Wall_CH.png", true, false, 4096, TextureImporterFormat.BC7, 8);
        Import("Assets/Ground/Textures/Wall_NOS.png", false, false, 4096, TextureImporterFormat.BC7, 8);
        Import("Assets/Water/WaterRipples.png", false, true, 1024, TextureImporterFormat.BC5, 8);
        Import("Assets/Water/WaterFoam.png", false, false, 1024, TextureImporterFormat.BC7, 8);
    }

    // Loose leaves: small patches of about twenty curled leaves each, cut from the sheet of sixteen dried ones.
    static void FallenLeaves()
    {
        const string dir = "Assets/Ground/";
        Import(dir + "Textures/FallenLeaves_Color.png", true, false, 4096, TextureImporterFormat.BC7, 4);
        Import(dir + "Textures/FallenLeaves_Normal.png", false, true, 4096, TextureImporterFormat.BC5, 4);
        var material = AssetDatabase.LoadAssetAtPath<Material>(dir + "FallenLeaves.mat");
        if (material == null) AssetDatabase.CreateAsset(material = new Material(Find("Lamario/Plant")), dir + "FallenLeaves.mat");
        var colour = Load<Texture2D>(dir + "Textures/FallenLeaves_Color.png");
        material.shader = Find("Lamario/Plant");
        material.SetTexture("_BaseMap", colour);
        material.SetTexture("_BumpMap", Load<Texture2D>(dir + "Textures/FallenLeaves_Normal.png"));
        material.SetTexture("_TranslucencyMap", colour);
        material.SetFloat("_Translucency", 0.30f);
        material.SetColor("_BaseColor", Color.white);
        material.SetFloat("_AlphaClip", 1f); material.SetFloat("_AlphaToMask", 1f); material.EnableKeyword("_ALPHATEST_ON");
        material.SetFloat("_Cutoff", 0.45f); material.SetFloat("_Cull", 0f); material.SetFloat("_Smoothness", 0.26f);
        material.SetFloat("_BumpScale", 0.8f); material.SetFloat("_Porosity", 0.6f); material.SetFloat("_Moss", 0f); material.SetFloat("_SoftNormal", 0f);
        material.SetVector("_Wind", Vector4.zero); material.SetVector("_Crown", Vector4.zero);
        material.SetVector("_Look", new Vector4(0.35f, 1f, 0f, 1f));
        material.renderQueue = (int)RenderQueue.AlphaTest;
        material.enableInstancing = true;
        EditorUtility.SetDirty(material);

        var grass = UnityEngine.Object.FindAnyObjectByType<GrassField>();
        if (grass == null) return;
        var random = new System.Random(5);
        float R(float a, float b) { return a + (float)random.NextDouble() * (b - a); }
        var plants = new List<GrassField.Plant>();
        for (int v = 0; v < 6; v++)
        {
            var points = new List<Vector3>(); var uvs = new List<Vector2>(); var triangles = new List<int>();
            const int across = 4, along = 6;
            for (int leaf = 0; leaf < 20; leaf++)
            {
                int cell = random.Next(16), first = points.Count;
                float size = cell >= 11 ? R(0.040f, 0.072f) : R(0.045f, 0.090f);
                float cup = R(-0.25f, 0.75f), bow = R(-0.35f, 0.55f), twist = R(-0.5f, 0.5f);
                var turn = Quaternion.Euler(0f, R(0f, 360f), 0f) * Quaternion.Euler(R(-1f, 1f) * R(0f, 34f), 0f, R(-1f, 1f) * R(0f, 34f));
                float angle = R(0f, 6.2832f), away = 0.36f * Mathf.Sqrt(R(0f, 1f));
                float low = 9f;
                for (int j = 0; j <= along; j++)
                    for (int i = 0; i <= across; i++)
                    {
                        float a = i / (float)across - 0.5f, b = j / (float)along - 0.5f;
                        var p = turn * (new Vector3(a, cup * a * a * 1.6f + bow * b * b + twist * a * b, b) * size);
                        low = Mathf.Min(low, p.y);
                        points.Add(p);
                        uvs.Add(new Vector2((cell % 4 + 0.5f + a * 0.985f) / 4f, 1f - (cell / 4 + 0.5f - b * 0.985f) / 4f));
                    }
                var place = new Vector3(Mathf.Cos(angle) * away, -low + 0.001f + R(0f, 1f) * R(0f, 0.014f), Mathf.Sin(angle) * away);
                for (int k = first; k < points.Count; k++) points[k] += place;
                for (int j = 0; j < along; j++)
                    for (int i = 0; i < across; i++)
                    {
                        int at = first + j * (across + 1) + i;
                        triangles.AddRange(new[] { at, at + across + 1, at + 1, at + 1, at + across + 1, at + across + 2 });
                    }
            }
            string path = dir + "FallenLeaves_" + v + ".asset";
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            bool made = mesh == null;
            if (made) mesh = new Mesh(); else mesh.Clear();
            mesh.name = "FallenLeaves_" + v;
            mesh.SetVertices(points); mesh.SetUVs(0, uvs); mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals(); mesh.RecalculateTangents(); mesh.RecalculateBounds();
            if (made) AssetDatabase.CreateAsset(mesh, path); else EditorUtility.SetDirty(mesh);
            plants.Add(new GrassField.Plant { parts = new[] { new GrassField.Part { mesh = mesh, material = material, local = Matrix4x4.identity } }, width = 0.8f, bendability = 0f });
        }
        SingleLeaves(dir, material, grass.gameObject);
        grass.leaves = plants.ToArray();
        EditorUtility.SetDirty(grass);
        log.AppendLine("fallen leaf patches: " + plants.Count);
    }

    // The same leaves one by one, for LamarioLeaves: one metre long here, sized when they are drawn.
    static void SingleLeaves(string dir, Material brown, GameObject on)
    {
        var random = new System.Random(9);
        float R(float a, float b) { return a + (float)random.NextDouble() * (b - a); }
        const int across = 4, along = 6;
        var shapes = new List<Mesh>();
        for (int cell = 0; cell < 16; cell++)
        {
            var points = new List<Vector3>(); var uvs = new List<Vector2>(); var triangles = new List<int>();
            float cup = R(-0.2f, 0.8f), bow = R(-0.4f, 0.6f), twist = R(-0.5f, 0.5f);
            for (int j = 0; j <= along; j++)
                for (int i = 0; i <= across; i++)
                {
                    float a = i / (float)across - 0.5f, b = j / (float)along - 0.5f;
                    points.Add(new Vector3(a, cup * a * a * 1.6f + bow * b * b + twist * a * b, b));
                    uvs.Add(new Vector2((cell % 4 + 0.5f + a * 0.985f) / 4f, 1f - (cell / 4 + 0.5f - b * 0.985f) / 4f));
                }
            for (int j = 0; j < along; j++)
                for (int i = 0; i < across; i++) { int at = j * (across + 1) + i; triangles.AddRange(new[] { at, at + across + 1, at + 1, at + 1, at + across + 1, at + across + 2 }); }
            string path = dir + "Leaf_" + cell.ToString("00") + ".asset";
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path); bool made = mesh == null;
            if (made) mesh = new Mesh(); else mesh.Clear();
            mesh.name = "Leaf_" + cell.ToString("00"); mesh.SetVertices(points); mesh.SetUVs(0, uvs); mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals(); mesh.RecalculateTangents(); mesh.RecalculateBounds();
            if (made) AssetDatabase.CreateAsset(mesh, path); else EditorUtility.SetDirty(mesh);
            shapes.Add(mesh);
        }
        var coats = new List<Material>();
        foreach (var (name, tint) in new[] { ("Brown", new Color(1f, 1f, 1f)), ("Golden", new Color(1.9f, 1.75f, 0.75f)), ("Green", new Color(0.85f, 1.75f, 0.65f)) })
        {
            string path = dir + "Leaf_" + name + ".mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) AssetDatabase.CreateAsset(m = new Material(brown), path);
            m.shader = brown.shader; m.CopyPropertiesFromMaterial(brown); m.SetColor("_BaseColor", tint);
            m.SetVector("_Look", new Vector4(0f, 1f, 0f, 1f)); m.SetVector("_Wind", Vector4.zero); m.enableInstancing = true;       // no colour by place: they move
            EditorUtility.SetDirty(m); coats.Add(m);
        }
        var c = on.GetComponent<LamarioLeaves>(); if (c == null) c = on.AddComponent<LamarioLeaves>();
        c.shapes = shapes.ToArray(); c.coats = coats.ToArray();
        EditorUtility.SetDirty(on);
    }

    // Billowing noise for the clouds: r = soft cauliflower shapes, gba = finer and finer cells. Tiles in every direction.
    static void Clouds()
    {
        const int n = 96;
        var cloud = AssetDatabase.LoadAssetAtPath<Texture3D>(CloudPath);
        if (cloud == null)
        {
            var channels = new float[4][];
            float Hash(int x, int y, int z, int s)
            {
                unchecked
                {
                    uint h = (uint)(x * 73856093 ^ y * 19349663 ^ z * 83492791 ^ s * 2654435);
                    h ^= h >> 15; h *= 2246822519u; h ^= h >> 13; h *= 3266489917u; h ^= h >> 16;
                    return (h & 0xFFFFFF) / 16777216f;
                }
            }
            int Wrap(int a, int m) { return ((a % m) + m) % m; }
            float Worley(float x, float y, float z, int cells, int seed)
            {
                float px = x * cells, py = y * cells, pz = z * cells, best = 9f;
                int ix = (int)px, iy = (int)py, iz = (int)pz;
                for (int dz = -1; dz <= 1; dz++) for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++)
                {
                    int cx = ix + dx, cy = iy + dy, cz = iz + dz;
                    int wx = Wrap(cx, cells), wy = Wrap(cy, cells), wz = Wrap(cz, cells);
                    float ax = cx + Hash(wx, wy, wz, seed) - px, ay = cy + Hash(wx, wy, wz, seed + 1) - py, az = cz + Hash(wx, wy, wz, seed + 2) - pz;
                    best = Mathf.Min(best, ax * ax + ay * ay + az * az);
                }
                return 1f - Mathf.Min(1f, Mathf.Sqrt(best));
            }
            float Value(float x, float y, float z, int cells, int seed)
            {
                float px = x * cells, py = y * cells, pz = z * cells;
                int ix = (int)px, iy = (int)py, iz = (int)pz;
                float fx = px - ix, fy = py - iy, fz = pz - iz;
                fx = fx * fx * (3f - 2f * fx); fy = fy * fy * (3f - 2f * fy); fz = fz * fz * (3f - 2f * fz);
                float C(int a, int b, int c) { return Hash(Wrap(ix + a, cells), Wrap(iy + b, cells), Wrap(iz + c, cells), seed); }
                return Mathf.Lerp(Mathf.Lerp(Mathf.Lerp(C(0, 0, 0), C(1, 0, 0), fx), Mathf.Lerp(C(0, 1, 0), C(1, 1, 0), fx), fy),
                                  Mathf.Lerp(Mathf.Lerp(C(0, 0, 1), C(1, 0, 1), fx), Mathf.Lerp(C(0, 1, 1), C(1, 1, 1), fx), fy), fz);
            }
            for (int c = 0; c < 4; c++) channels[c] = new float[n * n * n];
            Parallel.For(0, n, k =>
            {
                for (int j = 0; j < n; j++) for (int i = 0; i < n; i++)
                {
                    float x = (i + 0.5f) / n, y = (j + 0.5f) / n, z = (k + 0.5f) / n;
                    float soft = Value(x, y, z, 4, 11) * 0.55f + Value(x, y, z, 8, 12) * 0.28f + Value(x, y, z, 16, 13) * 0.17f;
                    float a = Worley(x, y, z, 4, 21), b = Worley(x, y, z, 8, 31), c = Worley(x, y, z, 16, 41), d = Worley(x, y, z, 30, 51);
                    int at = (k * n + j) * n + i;
                    float cells = a * 0.6f + b * 0.28f + c * 0.12f;
                    channels[0][at] = soft * 0.55f + cells * 0.6f;
                    channels[1][at] = b * 0.65f + c * 0.35f;
                    channels[2][at] = c * 0.65f + d * 0.35f;
                    channels[3][at] = d;
                }
            });
            var pixels = new Color32[n * n * n];
            for (int c = 0; c < 4; c++)
            {
                // Spread every channel evenly over 0..1 so cloud cover answers to its slider predictably.
                var sorted = (float[])channels[c].Clone(); Array.Sort(sorted);
                float lo = sorted[sorted.Length / 100], hi = sorted[sorted.Length - sorted.Length / 100];
                for (int p = 0; p < pixels.Length; p++) pixels[p][c] = (byte)(Mathf.Clamp01((channels[c][p] - lo) / (hi - lo)) * 255f);
            }
            cloud = new Texture3D(n, n, n, TextureFormat.RGBA32, true) { name = "CloudNoise", wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear };
            cloud.SetPixels32(pixels);
            cloud.Apply(true);
            AssetDatabase.CreateAsset(cloud, CloudPath);
        }
        var sky = Load<Material>("Assets/Weather/Materials/LamarioWeatherSky.mat");
        sky.shader = Find("Lamario/WeatherSky");
        EditorUtility.SetDirty(sky);
    }

    // ------------------------------------------------------------------ materials

    static T Load<T>(string path) where T : UnityEngine.Object
    {
        var a = AssetDatabase.LoadAssetAtPath<T>(path);
        if (a == null) throw new Exception("missing " + path);
        return a;
    }

    static Shader Find(string name)
    {
        var s = Shader.Find(name);
        if (s == null || ShaderUtil.ShaderHasError(s)) throw new Exception("shader failed to compile: " + name);
        return s;
    }

    static bool Has(string text, params string[] parts) { return parts.Any(p => text.IndexOf(p, StringComparison.OrdinalIgnoreCase) >= 0); }

    /// <summary>Puts every plant, stone and piece of wood on Lamario/Plant, and the ground and water on their shaders.</summary>
    public static void Materials()
    {
        var plant = Find("Lamario/Plant");
        var moss = Load<Texture2D>("Assets/Ground/Textures/Moss_CH.png");
        int count = 0;
        foreach (var guid in AssetDatabase.FindAssets("t:Material", new[] { "Assets/Forest", "Assets/Grass", "Assets/Meadow" }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null || m.shader == null) continue;
            string shader = m.shader.name;
            if (shader != "Universal Render Pipeline/Lit" && shader != "Lamario/CliffFace" && shader != "Lamario/Plant") continue;
            if (Has(path, "Generated/Ground.mat", "Materials/Ground.mat", "Turf.mat")) continue;
            Plant(m, plant, moss);
            count++;
        }
        log.AppendLine("plant, wood and stone materials: " + count);

        LamarioCliffs.Rock();
        var ground = Find("Lamario/TerrainGround");
        foreach (var path in new[] { "Assets/Forest/Generated/HillGround.mat", "Assets/Forest/Generated/MeadowGround.mat" })
        {
            var m = Load<Material>(path);
            m.shader = ground;
            Prune(m);
            foreach (var layer in Layers)
            {
                m.SetTexture("_" + layer + "_CH", Load<Texture2D>("Assets/Ground/Textures/" + layer + "_CH.png"));
                m.SetTexture("_" + layer + "_NOS", Load<Texture2D>("Assets/Ground/Textures/" + layer + "_NOS.png"));
            }
            m.SetVector("_Rock", new Vector4(0.30f, 0.42f, 0.14f, 0f));
            m.renderQueue = -1;
            EditorUtility.SetDirty(m);
        }

        var water = Load<Material>("Assets/Forest/Generated/Water/StreamWater.mat");
        water.shader = Find("Lamario/StreamWater");
        Prune(water);
        water.SetVector("_Absorb", new Vector4(0.27f, 0.15f, 0.25f, 0f));
        water.SetColor("_Scatter", new Color(0.022f, 0.027f, 0.014f).gamma);
        water.SetFloat("_Murk", 0.16f); water.SetFloat("_Ripple", 1f); water.SetFloat("_Refraction", 0.33f);
        water.SetTexture("_Ripples", Load<Texture2D>("Assets/Water/WaterRipples.png"));
        water.SetTexture("_Foam", Load<Texture2D>("Assets/Water/WaterFoam.png"));
        water.renderQueue = -1;
        EditorUtility.SetDirty(water);
        AssetDatabase.SaveAssets();
    }

    static void Plant(Material m, Shader plant, Texture2D moss)
    {
        string name = m.name;
        // Older setups faked light through leaves by making them glow; the same picture now drives real light from behind.
        Texture through = m.HasProperty("_TranslucencyMap") ? m.GetTexture("_TranslucencyMap") : null;
        if (through == null && m.HasProperty("_EmissionMap")) through = m.GetTexture("_EmissionMap");
        var colour = m.GetTexture("_BaseMap");
        bool gloss = m.HasProperty("_MetallicGlossMap") && m.GetTexture("_MetallicGlossMap") != null;
        bool cut = m.HasProperty("_AlphaClip") && m.GetFloat("_AlphaClip") > 0.5f;

        bool tree = Has(name, "Carpinus", "Alnus", "Acer");
        bool wood = Has(name, "Trunk", "Branch", "_Cap", "Log", "Stump", "Stick") ;
        bool leaf = !Has(name, "Leaf_Trunk", "leaf_Branch", "Broadleaf_Trunk", "Broadleaf_Cap") && Has(name, "Leaf", "Petiole", "Fern", "Buttercup", "Stem", "Flower") && !Has(name, "Autumn_Leaf_5");
        bool grass = Has(name, "Cynodon", "Lolium", "Zoysia", "Digitaria", "Setaria", "Cyperus", "Ammophila", "Ophiopogon");
        bool shrub = Has(name, "Abelia", "Cistus", "Campsis");
        bool stone = Has(name, "Rock", "Cliff", "Brick", "Ammonite", "Sanddollar");

        m.shader = plant;
        m.shaderKeywords = Array.Empty<string>();
        Prune(m);
        m.SetColor("_BaseColor", Color.white);
        m.SetFloat("_AlphaClip", cut ? 1f : 0f);
        m.SetFloat("_AlphaToMask", cut ? 1f : 0f);
        if (cut) m.EnableKeyword("_ALPHATEST_ON");
        m.SetFloat("_Cutoff", 0.4f);
        m.SetFloat("_Cull", cut || leaf ? 0f : 2f);
        m.enableInstancing = true;
        m.doubleSidedGI = true;
        m.renderQueue = (int)(cut ? RenderQueue.AlphaTest : RenderQueue.Geometry);

        Vector4 wind = Vector4.zero, look = new Vector4(0f, 1f, 0f, 1f);
        float translucency = 0f, porosity = 0.6f, mossy = 0f, soft = 0f, smooth = gloss ? 0.6f : 0.15f;
        if (tree) { wind = new Vector4(0.30f, leaf ? 0.018f : 0f, 0f, 0f); look = new Vector4(leaf ? 0.75f : 0.06f, leaf ? 0.80f : 0.42f, 0f, 1f); }
        else if (shrub) { wind = new Vector4(0.9f, leaf ? 0.010f : 0f, 0f, 0f); look = new Vector4(0.35f, 0.9f, 0.5f, 1f); }
        else if (grass) { wind = new Vector4(0f, 0f, 0.55f, 0f); look = new Vector4(0.55f, 0.85f, 0.16f, 1f); soft = 0.45f; }
        else if (leaf) { wind = new Vector4(0f, 0.006f, 0.35f, 0f); look = new Vector4(0.4f, 0.9f, 0.18f, 1f); soft = 0.15f; }
        if (leaf || grass)
        {
            smooth = gloss ? 0.6f : grass ? 0.28f : 0.36f;
            porosity = 0.15f;
            translucency = Has(name, "Petiole", "Stem") ? 0.15f : 0.55f;
            if (Has(name, "Acer") && !Has(name, "C1")) translucency *= 0.3f;       // red leaves let little light through
            if (through == null || through == colour) { through = colour; translucency *= 0.9f; }
        }
        if (wood) { porosity = 0.75f; mossy = Has(name, "Log", "Stump") ? 0.55f : Has(name, "Trunk") && tree ? 0.12f : 0f; smooth = gloss ? 0.5f : 0.14f; }
        if (stone) { porosity = 0.7f; mossy = Has(name, "MossyForest") ? 0.25f : Has(name, "Rock_", "Brick") ? 0.45f : 0f; smooth = gloss ? 0.55f : 0.20f; look.y = 0.9f; }

        if (tree && leaf)
        {
            if (Has(name, "Carpinus")) m.SetVector("_Crown", new Vector4(8.5f, 7f, 7f, 0f));
            else if (Has(name, "Alnus")) m.SetVector("_Crown", new Vector4(7.5f, 3.6f, 6f, 0f));
            else m.SetVector("_Crown", new Vector4(5.2f, 2.9f, 4.2f, 0f));
        }
        else m.SetVector("_Crown", Vector4.zero);
        // Several scans are far brighter than the real thing: fresh-sawn wood turns grey within a year, and grass reflects about a tenth of the light.
        if (tree && Has(name, "Trunk", "Branch")) m.SetColor("_BaseColor", new Color(0.52f, 0.49f, 0.45f).gamma);      // bark in a wood is dark: damp, algae, soot
        else if (Has(name, "_Cap")) m.SetColor("_BaseColor", new Color(0.27f, 0.33f, 0.34f).gamma);
        else if (name == "Log") m.SetColor("_BaseColor", new Color(0.40f, 0.36f, 0.31f).gamma);
        else if (Has(name, "Stump")) m.SetColor("_BaseColor", new Color(0.62f, 0.58f, 0.52f).gamma);
        else if (shrub && leaf) m.SetColor("_BaseColor", new Color(0.66f, 0.68f, 0.46f).gamma);
        else if (Has(name, "Zoysia")) m.SetColor("_BaseColor", new Color(0.44f, 0.50f, 0.42f).gamma);
        else if (Has(name, "Cynodon")) m.SetColor("_BaseColor", new Color(0.56f, 0.62f, 0.54f).gamma);
        else if (grass) m.SetColor("_BaseColor", new Color(0.70f, 0.74f, 0.66f).gamma);
        // The pack's "green" maple leaves are scanned in full autumn. Dyed to a summer green, with the red ones a little faded.
        if (Has(name, "Acer") && Has(name, "Leaf")) m.SetColor("_BaseColor", (Has(name, "C1") ? new Color(0.20f, 0.67f, 0.27f) : new Color(0.40f, 0.60f, 0.50f)).gamma);
        m.SetTexture("_TranslucencyMap", translucency > 0f ? through : null);
        m.SetFloat("_Translucency", translucency);
        m.SetVector("_Wind", wind);
        m.SetVector("_Look", look);
        m.SetFloat("_SoftNormal", soft);
        m.SetFloat("_Porosity", porosity);
        m.SetFloat("_Moss", mossy);
        m.SetTexture("_MossMap", mossy > 0f ? moss : null);
        m.SetFloat("_Smoothness", smooth);
        m.SetFloat("_OcclusionStrength", 1f);
        m.SetFloat("_BumpScale", 1f);
        EditorUtility.SetDirty(m);
    }

    // Drops textures left over from earlier shaders, so they are no longer loaded or shipped.
    static void Prune(Material m)
    {
        var o = new SerializedObject(m);
        var list = o.FindProperty("m_SavedProperties.m_TexEnvs");
        for (int i = list.arraySize - 1; i >= 0; i--)
            if (!m.HasProperty(list.GetArrayElementAtIndex(i).FindPropertyRelative("first").stringValue)) list.DeleteArrayElementAtIndex(i);
        o.ApplyModifiedPropertiesWithoutUndo();
    }

    // ------------------------------------------------------------------ models

    /// <summary>Lets Unity simplify the heavy scanned models by itself as they get smaller on screen.</summary>
    static void Details()
    {
        var paths = new HashSet<string>();
        void Add(Mesh m) { if (m != null) { var p = AssetDatabase.GetAssetPath(m); if (AssetImporter.GetAtPath(p) is ModelImporter) paths.Add(p); } }
        foreach (var f in UnityEngine.Object.FindObjectsByType<MeshFilter>(FindObjectsInactive.Include)) Add(f.sharedMesh);
        var scatter = UnityEngine.Object.FindAnyObjectByType<HillScatter>();
        if (scatter != null) foreach (var l in scatter.layers) foreach (var plant in l.plants) foreach (var part in plant.parts) Add(part.mesh);
        var grass = UnityEngine.Object.FindAnyObjectByType<GrassField>();
        if (grass != null) foreach (var set in new[] { grass.near, grass.mid, grass.far, grass.tall, grass.seeds, grass.distant }) if (set != null) foreach (var plant in set) foreach (var part in plant.parts) Add(part.mesh);
        int changed = 0;
        AssetDatabase.StartAssetEditing();
        try
        {
            foreach (var path in paths)
            {
                if (path.Contains("Carpinus_Tree")) continue;      // drawn by FarForest with its own levels
                var importer = (ModelImporter)AssetImporter.GetAtPath(path);
                bool solid = Has(path, "rock", "stone", "log", "brick", "stump", "stick");      // these collide as their own shape
                if (importer.generateMeshLods && (!solid || importer.isReadable)) continue;
                importer.generateMeshLods = true;
                if (solid) importer.isReadable = true;
                importer.SaveAndReimport();
                changed++;
            }
        }
        finally { AssetDatabase.StopAssetEditing(); }
        log.AppendLine("models with automatic detail levels: " + paths.Count + " (" + changed + " new)");
    }

    static void Trees()
    {
        var forest = UnityEngine.Object.FindAnyObjectByType<FarForest>();
        if (forest == null) { log.AppendLine("no forest in the scene"); return; }
        forest.enabled = false;
        bool built = forest.species.Any(s => s.far != null) && !Environment.GetCommandLineArgs().Contains("-rebuildTrees");
        if (!built) forest.species = LamarioTrees.Build(forest.species, log).ToArray();
        if (!built || Environment.GetCommandLineArgs().Contains("-rebuildTall") || !forest.species.Any(s => s.tall))
            forest.species = forest.species.Where(s => !s.tall).Concat(LamarioTrees.Tall(forest.species.Where(s => !s.tall).ToArray(), log)).ToArray();
        forest.species = LamarioTrees.More(forest.species.ToList(), log).ToArray();
        foreach (var s in forest.species.Where(s => s.tall && !s.name.StartsWith("Fir", StringComparison.Ordinal))) for (int l = 0; l < s.lods.Length; l++) s.lods[l].maxDistance = LamarioTrees.TallDistances[l];
        foreach (var s in forest.species) { s.trunk = LamarioTrees.Trunk(s); log.AppendLine("  trunk " + s.name + ": " + s.trunk.ToString("F2")); }
        foreach (var s in forest.species) log.AppendLine(LamarioTrees.Bark(s));
        forest.spacing = 4.5f;
        forest.drawDistance = 1500f;
        forest.shadowDistance = 150f;

        // The pairs of trees placed by hand in the meadow: same models, now with the same detail levels.
        var placed = new List<Transform>(); var kinds = new List<int>();
        int a = Array.FindIndex(forest.species, s => s.name == "Hornbeam_A"), b = Array.FindIndex(forest.species, s => s.name == "Hornbeam_B");
        foreach (var r in UnityEngine.Object.FindObjectsByType<MeshRenderer>(FindObjectsInactive.Include))
        {
            var f = r.GetComponent<MeshFilter>();
            if (f == null || f.sharedMesh == null || !AssetDatabase.GetAssetPath(f.sharedMesh).Contains("Carpinus_Tree")) continue;
            r.enabled = false;
            EditorUtility.SetDirty(r);
            if (!f.sharedMesh.name.StartsWith("Carpinus", StringComparison.Ordinal)) continue;   // loose discs of fallen leaves
            var foot = r.transform.position;
            float rest = FarForest.Rest(foot.x, foot.z, 0.30f);
            if (foot.y > rest + 0.02f) { foot.y = rest; r.transform.position = foot; EditorUtility.SetDirty(r.transform); }
            placed.Add(r.transform);
            kinds.Add(f.sharedMesh.name.Contains("Broadleaf") ? b : a);
        }
        forest.placed = placed.ToArray();
        forest.placedKind = kinds.ToArray();
        forest.enabled = true;
        EditorUtility.SetDirty(forest);
        log.AppendLine("hand-placed trees with detail levels: " + placed.Count);
    }

    // ------------------------------------------------------------------ woodland floor

    static void Floor()
    {
        var scatter = UnityEngine.Object.FindAnyObjectByType<HillScatter>();
        if (scatter == null) return;
        scatter.enabled = false;
        var layers = scatter.layers.Where(l => l.name != "seedlings" && l.name != "small ferns" && !l.name.StartsWith("scan ", StringComparison.Ordinal)).ToList();
        HillScatter.Layer Find(params string[] parts) { return layers.FirstOrDefault(l => Has(l.name, parts)); }
        HillScatter.Layer Like(HillScatter.Layer from, string name) { var c = JsonUtility.FromJson<HillScatter.Layer>(JsonUtility.ToJson(from)); c.name = name; c.plants = from.plants; return c; }
        foreach (var l in layers)
        {
            // Grass and meadow flowers need sun; ferns, mushrooms and dead wood belong under trees.
            if (Has(l.name, "grass", "flower", "buttercup")) l.shade = -1f;
            else if (Has(l.name, "fern", "mushroom", "stick", "litter", "stump")) l.shade = 1f;
            if (l.name == "fallen logs") l.chance = 0f;      // sawn ends: the scans of real dead trunks lie there instead
            if (Has(l.name, "stick")) { l.spacing = 1.7f; l.chance = 0.55f; l.minScale = Mathf.Min(l.minScale, 0.5f); }
            log.AppendLine("  layer " + l.name + ": spacing " + l.spacing + " chance " + l.chance + " shade " + l.shade + " scale " + l.minScale + "-" + l.maxScale + " " + l.plants.Length + " models: " + string.Join(",", l.plants.Select(p => p.parts[0].mesh.name)));
        }
        var fern = Find("fern");
        if (fern != null)
        {
            fern.spacing = 3.4f; fern.chance = 0.6f; fern.patchy = false;
            var small = Like(fern, "small ferns"); small.spacing = 1.3f; small.chance = 0.8f; small.minScale = fern.minScale * 0.32f; small.maxScale = fern.maxScale * 0.55f; small.drawDistance = 45f; small.shade = 1f; small.patchy = false;
            layers.Add(small);
        }
        // Photographed and measured pieces of real woodland. The name decides what a thing is: logs and sticks are bodies of wood, rocks are
        // bodies of stone, stumps stand fast.
        void Add(string name, float spacing, float chance, float min, float max, float draw, float shade, bool patchy, bool upright, params GrassField.Plant[][] models)
        {
            layers.Add(new HillScatter.Layer { name = "scan " + name, plants = models.SelectMany(m => m).ToArray(), spacing = spacing, chance = chance, minScale = min, maxScale = max, drawDistance = draw,
                maxGround = 60f, maxSlope = upright ? 0.68f : 0.80f, shade = shade, patchy = patchy, upright = upright, dynamicPhysics = name == "sticks", collisionProxies = name == "stumps" });
        }
        Add("fallen logs", 13f, 0.50f, 1.1f, 2.6f, 140f, 0.8f, false, false, LamarioScans.Models("dead_tree_trunk"), LamarioScans.Models("dead_tree_trunk_02"));
        Add("mossy rocks", 12f, 0.40f, 0.30f, 1.25f, 150f, 0.5f, true, false, LamarioScans.Models("rock_moss_set_01"), LamarioScans.Models("rock_moss_set_02"), LamarioScans.Models("boulder_01"));
        Add("stumps", 17f, 0.34f, 0.65f, 1.15f, 130f, 0.8f, false, true, LamarioScans.Models("tree_stump_01"), LamarioScans.Models("tree_stump_02"));
        Add("sticks", 4f, 0.45f, 0.8f, 1.7f, 60f, 1f, false, false, LamarioScans.Models("dry_branches_medium_01"));
        Add("bark litter", 3f, 0.40f, 0.35f, 0.8f, 30f, 1f, true, false, LamarioScans.Models("bark_debris_01"));
        Add("nettles", 1.6f, 0.75f, 3.0f, 5.2f, 60f, 0.3f, true, true, LamarioScans.Models("nettle_plant", "tall", "medium"));
        Add("periwinkle", 1.0f, 0.70f, 0.7f, 1.2f, 40f, 0.9f, true, true, LamarioScans.Models("periwinkle_plant"));
        Add("celandine", 1.0f, 0.65f, 0.8f, 1.4f, 38f, 0.7f, true, true, LamarioScans.Models("celandine_01"));
        Add("wood grass", 0.9f, 0.70f, 0.9f, 1.8f, 45f, 0.5f, true, true, LamarioScans.Models("grass_medium_01", "large", "mid", "tall"), LamarioScans.Models("grass_medium_02"));
        Add("weeds", 1.5f, 0.60f, 0.8f, 1.5f, 38f, -0.8f, true, true, LamarioScans.Models("dandelion_01"), LamarioScans.Models("weed_plant_02"));
        // Ferns: the scanned ones among those already there.
        var fronds = LamarioScans.Models("fern_02");
        foreach (var l in layers.Where(l => l.name == "pack2 ferns" || l.name == "small ferns"))
            l.plants = l.plants.Where(p => !AssetDatabase.GetAssetPath(p.parts[0].mesh).Contains("Scans/")).Concat(fronds).ToArray();
        scatter.layers = layers.ToArray();
        scatter.enabled = true;
        EditorUtility.SetDirty(scatter);
    }

    // ------------------------------------------------------------------ solid shapes and loose stones

    static void Solids()
    {
        var models = new List<Mesh>();
        void Add(Mesh m) { if (m != null && Has(AssetDatabase.GetAssetPath(m), "rock", "stone", "log", "brick", "stump", "stick", "boulder", "trunk", "branches", "debris") && m.isReadable) models.Add(m); }
        foreach (var f in UnityEngine.Object.FindObjectsByType<MeshFilter>(FindObjectsInactive.Include)) Add(f.sharedMesh);
        var scatter = UnityEngine.Object.FindAnyObjectByType<HillScatter>();
        if (scatter != null) foreach (var l in scatter.layers) foreach (var plant in l.plants) foreach (var part in plant.parts) Add(part.mesh);
        var world = UnityEngine.Object.FindAnyObjectByType<LamarioWorldData>();
        world.shapes = LamarioShapeBaker.Bake(models, Environment.GetCommandLineArgs().Contains("-rebuildShapes"), log);
        EditorUtility.SetDirty(world);
    }

    static void Stones()
    {
        var stones = UnityEngine.Object.FindAnyObjectByType<RiverStones>();
        if (stones == null) stones = new GameObject("River Stones").AddComponent<RiverStones>();
        stones.meshes = LamarioStones.Build(Environment.GetCommandLineArgs().Contains("-rebuildStones"));
        stones.roundShapes = LamarioStones.Round; stones.brokenShapes = LamarioStones.Broken;
        Material Make(string name, float broken)
        {
            string path = LamarioStones.Folder + "/" + name + ".mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) { m = new Material(Find("Lamario/Stone")); AssetDatabase.CreateAsset(m, path); }
            m.shader = Find("Lamario/Stone");
            m.SetTexture("_Rock_CH", Load<Texture2D>("Assets/Ground/Textures/" + (broken > 0.5f ? "Cliff" : "Rock") + "_CH.png"));
            m.SetTexture("_Rock_NOS", Load<Texture2D>("Assets/Ground/Textures/" + (broken > 0.5f ? "Cliff" : "Rock") + "_NOS.png"));
            m.SetTexture("_MossMap", Load<Texture2D>("Assets/Ground/Textures/Moss_CH.png"));
            m.SetFloat("_Broken", broken);
            m.enableInstancing = true;
            EditorUtility.SetDirty(m);
            return m;
        }
        stones.round = Make("RoundStone", 0f);
        stones.broken = Make("BrokenStone", 1f);
        EditorUtility.SetDirty(stones);
        log.AppendLine("stone shapes: " + stones.meshes.Length);
    }

    // ------------------------------------------------------------------ scene

    static void Scene()
    {
        Light sun = RenderSettings.sun;
        if (sun == null) sun = UnityEngine.Object.FindObjectsByType<Light>().FirstOrDefault(l => l.type == LightType.Directional);
        if (sun != null)
        {
            sun.shadows = LightShadows.Soft;
            sun.shadowStrength = 1f;
            EditorUtility.SetDirty(sun);
        }

        int casters = 0;
        foreach (var r in UnityEngine.Object.FindObjectsByType<MeshRenderer>(FindObjectsInactive.Include))
        {
            var m = r.sharedMaterial;
            if (m == null || m.shader == null) continue;
            bool water = m.shader.name == "Lamario/StreamWater";
            r.shadowCastingMode = water ? ShadowCastingMode.Off : ShadowCastingMode.On;
            r.receiveShadows = true;
            r.motionVectorGenerationMode = MotionVectorGenerationMode.Camera;
            casters++;
        }
        log.AppendLine("renderers with shadows set: " + casters);

        // The ground is solid everywhere. Only the middle 1.2 km used to be: beyond that you fell through the world.
        int solidGround = 0;
        var land = GameObject.Find("ForestTerrain");
        if (land != null)
            foreach (var f in land.GetComponentsInChildren<MeshFilter>(true))
            {
                var c = f.GetComponent<MeshCollider>();
                if (c == null) { c = f.gameObject.AddComponent<MeshCollider>(); solidGround++; }
                if (c.sharedMesh != f.sharedMesh) c.sharedMesh = f.sharedMesh;
            }
        log.AppendLine("ground colliders added: " + solidGround);

        foreach (var cam in UnityEngine.Object.FindObjectsByType<Camera>(FindObjectsInactive.Include))
        {
            cam.allowMSAA = true;
            cam.farClipPlane = Mathf.Max(cam.farClipPlane, 6000f);
            cam.nearClipPlane = 0.08f;
            var data = cam.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = true;
            data.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            data.dithering = true;
            EditorUtility.SetDirty(cam);
        }

        var world = UnityEngine.Object.FindAnyObjectByType<LamarioWorldData>();
        if (world == null) world = new GameObject("World Data").AddComponent<LamarioWorldData>();
        world.sun = sun;
        world.worldMap = BakeMap();
        world.cloudNoise = AssetDatabase.LoadAssetAtPath<Texture3D>(CloudPath);
        world.openExposure = 1.05f; world.shadeExposure = 1.7f;
        world.builtInShaders = new[] { Find("Hidden/Lamario/SkyView"), Find("Hidden/Lamario/Clouds") };
        EditorUtility.SetDirty(world);

        var weather = UnityEngine.Object.FindAnyObjectByType<LamarioWeatherDirector>();
        if (weather != null)
        {
            weather.skyboxMaterial = Load<Material>("Assets/Weather/Materials/LamarioWeatherSky.mat");
            RenderSettings.skybox = weather.skyboxMaterial;
            weather.fullDaySeconds = 21600f;           // shadows creep, as they do outside, instead of sweeping past
            weather.initialWeather = LamarioWeatherDirector.WeatherPreset.Clear;
            EditorUtility.SetDirty(weather);
        }
        world.Apply();
    }

    [MenuItem("Tools/Lamario/Bake World Map")]
    static void BakeMenu() { BakeMap(); }

    // r = tree cover, g = metres to the waterline, b = height of the nearest water. One texel is about two metres.
    static Texture2D BakeMap()
    {
        const int n = 1024;
        const float size = 2000f, cell = size / n;
        var edge = new float[n * n];
        var level = new float[n * n];
        Waterways.Edge(0f, 0f);                  // builds the rivers once, before the threads start
        var clock = System.Diagnostics.Stopwatch.StartNew();
        for (int j = 0; j < n; j++)
            for (int i = 0; i < n; i++)
            {
                float x = -size * 0.5f + (i + 0.5f) * cell, z = -size * 0.5f + (j + 0.5f) * cell;
                float e = Waterways.Edge(x, z);
                edge[j * n + i] = Mathf.Clamp(e, -60f, 60f);
                level[j * n + i] = e < 0f && Waterways.Surface(x, z, out float y, out _, out _) ? y : float.NaN;
            }
        // Carry the water height a few metres inland, so banks and stones know how high the water beside them stands.
        for (int pass = 0; pass < 6; pass++)
        {
            var next = (float[])level.Clone();
            for (int j = 1; j < n - 1; j++)
                for (int i = 1; i < n - 1; i++)
                {
                    int at = j * n + i;
                    if (!float.IsNaN(level[at])) continue;
                    float sum = 0f; int c = 0;
                    foreach (int d in new[] { -1, 1, -n, n, -n - 1, -n + 1, n - 1, n + 1 })
                        if (!float.IsNaN(level[at + d])) { sum += level[at + d]; c++; }
                    if (c > 0) next[at] = sum / c;
                }
            level = next;
        }

        var cover = new float[n * n];
        int trees = 0;
        void Tree(float x, float z, float radius)
        {
            trees++;
            int r = Mathf.CeilToInt(radius * 1.25f / cell);
            int ci = Mathf.FloorToInt((x + size * 0.5f) / cell), cj = Mathf.FloorToInt((z + size * 0.5f) / cell);
            for (int j = Mathf.Max(0, cj - r); j <= Mathf.Min(n - 1, cj + r); j++)
                for (int i = Mathf.Max(0, ci - r); i <= Mathf.Min(n - 1, ci + r); i++)
                {
                    float d = Mathf.Sqrt((i - ci) * (i - ci) + (j - cj) * (j - cj)) * cell / radius;
                    float c = Mathf.Clamp01((1.25f - d) / 0.9f) * 0.55f;
                    int at = j * n + i;
                    cover[at] = 1f - (1f - cover[at]) * (1f - c);
                }
        }
        var forest = UnityEngine.Object.FindAnyObjectByType<FarForest>();
        if (forest != null) forest.EachTree((p, radius) => Tree(p.x, p.z, radius));
        if (forest != null && forest.placed != null)
            foreach (var t in forest.placed)
            {
                var b = t.GetComponent<MeshRenderer>().bounds;
                Tree(b.center.x, b.center.z, Mathf.Max(b.extents.x, b.extents.z) * 0.85f);
            }

        var pixels = new Color[n * n];
        for (int k = 0; k < pixels.Length; k++) pixels[k] = new Color(cover[k], edge[k], float.IsNaN(level[k]) ? -1000f : level[k], 1f);
        var map = AssetDatabase.LoadAssetAtPath<Texture2D>(MapPath);
        bool made = map == null;
        if (made) map = new Texture2D(n, n, TextureFormat.RGBAHalf, false, true);
        map.name = "LamarioWorldMap";
        map.wrapMode = TextureWrapMode.Clamp;
        map.filterMode = FilterMode.Bilinear;
        map.SetPixels(pixels);
        map.Apply(false);
        if (made) AssetDatabase.CreateAsset(map, MapPath); else EditorUtility.SetDirty(map);
        log.AppendLine("world map: " + trees + " trees, " + clock.Elapsed.TotalSeconds.ToString("F1") + " s");
        return map;
    }
}
