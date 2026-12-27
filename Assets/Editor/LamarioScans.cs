using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Photographed and measured real things (Poly Haven, CC0): cliffs, boulders, dead wood, stumps, undergrowth. Copies what is used
/// from the scan library into Assets/Scans, sets it up for Lamario/Plant and hands out the models.
/// </summary>
public static class LamarioScans
{
    public const string Library = "C:/Users/schum/Lamario_Scans/", Folder = "Assets/Scans/";

    public class Item { public string name, mesh; public Mesh model; public Matrix4x4 local; public Material[] materials; public Bounds bounds; }

    static readonly string[] Cliffs = { "namaqualand_cliff_01", "namaqualand_cliff_02", "rock_face_01", "rock_face_02", "mountainside", "coastal_cliff_02" };
    static readonly string[] Stones = { "boulder_01", "rock_moss_set_01", "rock_moss_set_02" };
    static readonly string[] Wood = { "dead_tree_trunk", "dead_tree_trunk_02", "dry_branches_medium_01", "bark_debris_01", "root_cluster_01", "pine_roots", "tree_stump_01", "tree_stump_02" };
    static readonly string[] Plants = { "fern_02", "moss_01", "nettle_plant", "grass_medium_01", "grass_medium_02", "celandine_01", "dandelion_01", "weed_plant_02", "periwinkle_plant", "shrub_04", "fir_sapling", "pine_sapling_small", "fir_sapling_medium" };
    public static IEnumerable<string> All { get { return Cliffs.Concat(Stones).Concat(Wood).Concat(Plants); } }

    static bool IsPlant(string scan) { return Plants.Contains(scan); }

    static void Set(string path, bool colour, bool normal, int size, bool readable, TextureImporterFormat format)
    {
        var t = (TextureImporter)AssetImporter.GetAtPath(path);
        var p = t.GetPlatformTextureSettings("Standalone");
        if (p.overridden && p.format == format && p.maxTextureSize == size && t.isReadable == readable && t.sRGBTexture == colour) return;
        t.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
        t.sRGBTexture = colour; t.mipmapEnabled = true; t.isReadable = readable; t.maxTextureSize = size; t.anisoLevel = 8; t.filterMode = FilterMode.Trilinear;
        t.alphaSource = TextureImporterAlphaSource.FromInput; t.alphaIsTransparency = false;
        if (path.EndsWith("_Color.png")) { t.mipMapsPreserveCoverage = true; t.alphaTestReferenceValue = 0.4f; }
        p.overridden = true; p.format = format; p.maxTextureSize = size;
        t.SetPlatformTextureSettings(p); t.SaveAndReimport();
    }

    static Texture2D Read(string file)
    {
        if (file.EndsWith(".exr"))
        {
            string temp = Folder + "_reading.exr";
            File.Copy(file, temp, true); AssetDatabase.ImportAsset(temp, ImportAssetOptions.ForceUpdate);
            Set(temp, false, false, 4096, true, TextureImporterFormat.RGBAHalf);
            var copy = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<Texture2D>(temp));
            AssetDatabase.DeleteAsset(temp);
            return copy;
        }
        var t = new Texture2D(2, 2, TextureFormat.RGBA32, false, true); t.LoadImage(File.ReadAllBytes(file)); return t;
    }

    static readonly Dictionary<string, List<Item>> known = new Dictionary<string, List<Item>>();

    public static List<Item> Get(string scan)
    {
        if (known.TryGetValue(scan, out var had)) return had;
        string dir = Folder + scan, from = Library + scan;
        Directory.CreateDirectory(dir);
        string fbx = dir + "/" + scan + ".fbx";
        if (!File.Exists(fbx)) { File.Copy(from + "/" + scan + ".fbx", fbx); AssetDatabase.ImportAsset(fbx); }
        var importer = (ModelImporter)AssetImporter.GetAtPath(fbx);
        if (!importer.isReadable || importer.importAnimation || importer.materialImportMode != ModelImporterMaterialImportMode.ImportStandard)
        {
            importer.isReadable = true; importer.importAnimation = false; importer.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
            importer.importCameras = importer.importLights = false; importer.importNormals = ModelImporterNormals.Import; importer.importTangents = ModelImporterTangents.CalculateMikk;
            importer.indexFormat = ModelImporterIndexFormat.Auto; importer.SaveAndReimport();
        }
        // One set of pictures per material: name_part_diff, _nor_gl, _rough, _alpha.
        var sets = new Dictionary<string, Material>();
        if (Directory.Exists(from + "/textures"))
            foreach (var file in Directory.GetFiles(from + "/textures").Where(f => f.Contains("_diff_")))
            {
                string stem = Path.GetFileName(file); stem = stem.Substring(0, stem.IndexOf("_diff_", StringComparison.Ordinal));
                string Find(string part) { return Directory.GetFiles(from + "/textures", stem + "_" + part + "_?k.*").FirstOrDefault(); }
                if (Find("nor_gl") != null) sets[stem] = Surface(scan, dir, stem, file, Find("nor_gl"), Find("rough"), Find("alpha") ?? Find("opacity"));
            }
        var list = new List<Item>();
        var root = AssetDatabase.LoadAssetAtPath<GameObject>(fbx);
        foreach (var f in root.GetComponentsInChildren<MeshFilter>(true))
        {
            if (f.sharedMesh == null || f.name.IndexOf("LOD", StringComparison.OrdinalIgnoreCase) >= 0 && !f.name.EndsWith("LOD0", StringComparison.OrdinalIgnoreCase)) continue;
            // Some of the files are in centimetres.
            bool small = scan.StartsWith("namaqualand") || scan.StartsWith("rock_face") || scan == "dead_tree_trunk" || scan.StartsWith("root_cluster") || scan.StartsWith("tree_stump");
            var local = Matrix4x4.Scale(Vector3.one * (small ? 100f : 1f)) * root.transform.worldToLocalMatrix * f.transform.localToWorldMatrix;
            var item = new Item { name = scan, mesh = f.name, model = f.sharedMesh, local = local };
            item.materials = f.GetComponent<MeshRenderer>().sharedMaterials.Select(m =>
                sets.OrderByDescending(s => m != null && m.name.IndexOf(s.Key.Substring(Math.Min(scan.Length, s.Key.Length)).Trim('_'), StringComparison.OrdinalIgnoreCase) >= 0 && s.Key.Length > scan.Length ? 2 : s.Key == scan ? 1 : 0).First().Value).ToArray();
            var b = f.sharedMesh.bounds; bool first = true;
            for (int i = 0; i < 8; i++)
            {
                var c = local.MultiplyPoint3x4(b.center + Vector3.Scale(b.extents, new Vector3((i & 1) * 2 - 1, (i & 2) - 1, (i & 4) / 2 - 1)));
                if (first) { item.bounds = new Bounds(c, Vector3.zero); first = false; } else item.bounds.Encapsulate(c);
            }
            list.Add(item);
        }
        return known[scan] = list;
    }

    /// <summary>
    /// The pieces of a scan as models of their own: in metres, standing on their middle, with coarser versions for the distance.
    /// </summary>
    public static GrassField.Plant[] Models(string scan, params string[] only)
    {
        var plants = new List<GrassField.Plant>();
        foreach (var item in Get(scan))
        {
            if (only.Length > 0 && !only.Any(o => item.mesh.Contains(o))) continue;
            var parts = new List<GrassField.Part>();
            for (int s = 0; s < item.model.subMeshCount; s++)
            {
                string path = Folder + scan + "/" + item.mesh.Replace("_LOD0", "") + (item.model.subMeshCount > 1 ? "_" + s : "") + "_Model.asset";
                var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
                if (mesh == null)
                {
                    var v = item.model.vertices; var n = item.model.normals; var uv = item.model.uv; var map = new Dictionary<int, int>();
                    var p = new List<Vector3>(); var q = new List<Vector3>(); var u = new List<Vector2>(); var t = new List<int>();
                    var foot = new Vector3(item.bounds.center.x, IsPlant(scan) ? 0f : item.bounds.min.y, item.bounds.center.z);
                    bool flip = item.local.determinant < 0f; var turn = item.local.inverse.transpose; var tri = item.model.GetTriangles(s);
                    for (int i = 0; i < tri.Length; i++)
                    {
                        int k = flip ? tri[i - i % 3 + 2 - i % 3] : tri[i];
                        if (!map.TryGetValue(k, out int id)) { map[k] = id = p.Count; p.Add(item.local.MultiplyPoint3x4(v[k]) - foot); q.Add(turn.MultiplyVector(n[k]).normalized); u.Add(uv[k]); }
                        t.Add(id);
                    }
                    mesh = new Mesh { indexFormat = p.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
                    mesh.SetVertices(p); mesh.SetNormals(q); mesh.SetUVs(0, u); mesh.SetTriangles(t, 0);
                    mesh.RecalculateTangents(); mesh.RecalculateBounds();
                    if (t.Count > 1500) MeshLodUtility.GenerateMeshLods(mesh, -1);
                    AssetDatabase.CreateAsset(mesh, path);
                }
                parts.Add(new GrassField.Part { mesh = mesh, submesh = 0, material = item.materials[Mathf.Min(s, item.materials.Length - 1)], local = Matrix4x4.identity });
            }
            plants.Add(new GrassField.Plant { parts = parts.ToArray(), bendability = IsPlant(scan) ? 1f : 0f });
        }
        if (plants.Count == 0) throw new Exception("no models in " + scan);
        return plants.ToArray();
    }

    static Material Surface(string scan, string dir, string stem, string diff, string normal, string rough, string alpha)
    {
        bool big = Cliffs.Contains(scan); int size = 4096;      // full scan resolution for everything seen up close: 2048 smeared bark, wood and stone at a metre
        string colour = dir + "/" + stem + (alpha != null || diff.EndsWith(".png") ? "_Color.png" : "_Color.jpg"), bump = dir + "/" + stem + "_Normal" + Path.GetExtension(normal), smooth = dir + "/" + stem + "_Smooth.png";
        bool cut = alpha != null;
        if (!File.Exists(colour))
        {
            if (!cut) File.Copy(diff, colour);
            else
            {
                Texture2D c = Read(diff), a = Read(alpha); var p = c.GetPixels32(); c = new Texture2D(c.width, c.height, TextureFormat.RGBA32, false, true);      // a JPEG has no room for the cut-out
                var q = a.GetPixels32(); int k = a.width / c.width;
                for (int i = 0; i < p.Length; i++) p[i].a = k <= 1 ? q[i].r : q[(i / c.width * k) * a.width + i % c.width * k].r;
                c.SetPixels32(p); File.WriteAllBytes(colour, c.EncodeToPNG());
            }
            AssetDatabase.ImportAsset(colour);
        }
        Set(colour, true, false, size, false, TextureImporterFormat.BC7);
        if (!File.Exists(bump)) { File.Copy(normal, bump); AssetDatabase.ImportAsset(bump); }
        Set(bump, false, true, size, false, TextureImporterFormat.BC5);
        if (!File.Exists(smooth) && rough != null)
        {
            var r = Read(rough); const int n = 1024; var o = new Texture2D(n, n, TextureFormat.RGBA32, false, true); var p = new Color[n * n];
            for (int i = 0; i < p.Length; i++) { float v = 1f - r.GetPixelBilinear((i % n + 0.5f) / n, (i / n + 0.5f) / n).r; p[i] = new Color(v, v, v, v); }
            o.SetPixels(p); File.WriteAllBytes(smooth, o.EncodeToPNG()); AssetDatabase.ImportAsset(smooth);
        }
        if (rough != null) Set(smooth, false, false, 1024, false, TextureImporterFormat.BC7);

        string path = dir + "/" + stem + ".mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        var shader = Shader.Find("Lamario/Plant");
        if (m == null) { m = new Material(shader); AssetDatabase.CreateAsset(m, path); }
        bool plant = IsPlant(scan), stem_ = stem.Contains("branches") || stem.Contains("trunk") || stem.Contains("bark");
        m.shader = shader;
        m.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(colour));
        m.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>(bump));
        m.SetTexture("_MetallicGlossMap", AssetDatabase.LoadAssetAtPath<Texture2D>(smooth));
        m.SetFloat("_Smoothness", plant ? 0.7f : 0.6f);
        m.SetFloat("_AlphaClip", cut ? 1f : 0f); m.SetFloat("_AlphaToMask", cut ? 1f : 0f); m.SetFloat("_Cull", cut ? 0f : 2f);
        if (cut) m.EnableKeyword("_ALPHATEST_ON"); else m.DisableKeyword("_ALPHATEST_ON");
        m.renderQueue = (int)(cut ? RenderQueue.AlphaTest : RenderQueue.Geometry);
        bool leaves = plant && !stem_;
        m.SetTexture("_TranslucencyMap", leaves ? m.GetTexture("_BaseMap") : null);
        m.SetFloat("_Translucency", leaves ? 0.42f : 0f);
        m.SetVector("_Wind", plant ? new Vector4(0f, leaves ? 0.004f : 0f, scan.Contains("sapling") ? 0.05f : 0.22f, 0f) : Vector4.zero);
        m.SetVector("_Look", plant ? new Vector4(0.35f, 0.9f, scan.Contains("sapling") ? 0f : 0.12f, 1f) : new Vector4(0.15f, 0.9f, 0f, 1f));
        m.SetFloat("_SoftNormal", 0f);
        m.SetFloat("_Porosity", leaves ? 0.15f : 0.7f);
        bool mossy = !plant && !big;
        m.SetFloat("_Moss", mossy ? 0.25f : 0f);
        m.SetTexture("_MossMap", mossy ? AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Ground/Textures/Moss_CH.png") : null);
        m.enableInstancing = true; m.doubleSidedGI = true;
        EditorUtility.SetDirty(m);
        return m;
    }

    /// <summary>
    /// The scanned cliffs seen square on, 64 pixels a metre: colour + depth, and surface direction. Tools/landscape/wall.py weaves
    /// them into one large face.
    /// </summary>
    public static void Flatten()
    {
        const int perMetre = 64;
        Directory.CreateDirectory("Logs/Flat");
        var m = new Material(Shader.Find("Hidden/Lamario/ScanBake"));
        var log = new StringBuilder();
        foreach (var scan in Cliffs)
            foreach (var item in Get(scan))
            {
                var b = item.bounds; int w = Mathf.CeilToInt(b.size.x * perMetre), h = Mathf.CeilToInt(b.size.y * perMetre);
                m.SetTexture("_BaseMap", item.materials[0].GetTexture("_BaseMap")); m.SetTexture("_BumpMap", item.materials[0].GetTexture("_BumpMap"));
                // Seen from the front (+z), so x runs to the left; y up. Written by hand, without a camera.
                var p = Matrix4x4.zero; p.m00 = -2f / b.size.x; p.m03 = 2f * b.center.x / b.size.x; p.m11 = 2f / b.size.y; p.m13 = -2f * b.center.y / b.size.y;
                p.m22 = -0.96f / b.size.z; p.m23 = 0.96f * b.center.z / b.size.z + 0f; p.m33 = 1f;
                m.SetMatrix("_ScanVP", GL.GetGPUProjectionMatrix(p, true)); m.SetMatrix("_ScanM", item.local);
                var rt = new RenderTexture(w, h, 32, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear); rt.Create();
                for (int mode = 0; mode < 2; mode++)
                {
                    m.SetFloat("_Mode", mode);
                    var cmd = new CommandBuffer(); cmd.SetRenderTarget(rt); cmd.ClearRenderTarget(true, true, new Color(0, 0, 0, mode == 0 ? -999f : 0f));
                    cmd.DrawMesh(item.model, Matrix4x4.identity, m, 0, 0); Graphics.ExecuteCommandBuffer(cmd);
                    RenderTexture.active = rt; var t = new Texture2D(w, h, TextureFormat.RGBAFloat, false, true); t.ReadPixels(new Rect(0, 0, w, h), 0, 0); t.Apply();
                    File.WriteAllBytes("Logs/Flat/" + scan + (mode == 0 ? "_CD" : "_N") + ".f32", t.GetRawTextureData());
                }
                log.AppendLine(scan + " " + w + " " + h);
            }
        File.WriteAllText("Logs/Flat/list.txt", log.ToString());
        Debug.Log("LAMARIO: flattened\n" + log);
    }

    /// <summary>A sheet with every scan, to choose from. Writes Logs/Audit/scans/*.png and a list of sizes.</summary>
    public static void Gallery()
    {
        var log = new StringBuilder();
        string outDir = "Logs/Audit/scans"; Directory.CreateDirectory(outDir);
        EditorSceneManager.OpenScene("Assets/Scenes/GrassScene.unity");
        var world = UnityEngine.Object.FindAnyObjectByType<LamarioWorldData>(); world.Apply();
        Shader.SetGlobalVector("_LamarioWorldMapST", Vector4.zero);
        var cam = new GameObject("eye").AddComponent<Camera>(); cam.allowMSAA = true; cam.fieldOfView = 30f; cam.nearClipPlane = 0.02f; cam.farClipPlane = 4000f;
        var target = new RenderTexture(960, 640, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
        cam.targetTexture = target;
        int at = 0;
        foreach (var scan in All)
        {
            List<Item> items;
            try { items = Get(scan); } catch (Exception e) { Debug.LogException(e); log.AppendLine(scan + " FAILED " + e.Message); continue; }
            foreach (var i in items) log.AppendLine(scan + " / " + i.mesh + ": size " + i.bounds.size.ToString("F2") + " centre " + i.bounds.center.ToString("F2") + " triangles " + i.model.triangles.Length / 3 + " materials " + string.Join(",", i.materials.Select(m => m.name)));
            var root = new GameObject(scan); float x = 0f; var all = new Bounds(); bool first = true;
            foreach (var i in items)
            {
                var go = new GameObject(i.mesh); go.transform.SetParent(root.transform);
                go.AddComponent<MeshFilter>().sharedMesh = i.model; go.AddComponent<MeshRenderer>().sharedMaterials = i.materials;
                go.transform.rotation = i.local.rotation; go.transform.localScale = i.local.lossyScale;
                go.transform.position = new Vector3(at * 200f, 900f, 0f) + new Vector3(x - i.bounds.min.x, 0f, 0f) + (Vector3)i.local.GetColumn(3); x += i.bounds.size.x * 1.1f;
                var b = go.GetComponent<MeshRenderer>().bounds; if (first) { all = b; first = false; } else all.Encapsulate(b);
            }
            foreach (float side in Cliffs.Contains(scan) ? new[] { 0f, 180f } : new[] { 25f })
            {
                var dir = Quaternion.Euler(12f, side + 180f, 0f) * Vector3.forward; cam.transform.position = all.center - dir * (all.extents.magnitude * 3.6f); cam.transform.LookAt(all.center);
                cam.Render();
                RenderTexture.active = target; var t = new Texture2D(960, 640, TextureFormat.RGB24, false); t.ReadPixels(new Rect(0, 0, 960, 640), 0, 0); t.Apply();
                File.WriteAllBytes(outDir + "/" + at.ToString("00") + "_" + scan + "_" + side + ".jpg", t.EncodeToJPG(90));
            }
            at++;
        }
        AssetDatabase.SaveAssets();
        File.WriteAllText(outDir + "/list.txt", log.ToString());
        Debug.Log("LAMARIO: gallery of " + at + " scans");
    }
}
