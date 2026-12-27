using System.Collections.Generic; using System.IO; using System.Linq; using System.Text; using UnityEditor; using UnityEditor.SceneManagement; using UnityEngine; using UnityEngine.Rendering.Universal;
/// <summary>Close-up portraits of every plant the ground is dressed with, and how finely each is modelled: Logs/Plants/*.png, plants.txt.</summary>
public static class LamarioPlantSheet
{
    public static void Run()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/GrassScene.unity"); Directory.CreateDirectory("Logs/Plants"); foreach (var f in Directory.GetFiles("Logs/Plants")) File.Delete(f);
        var list = new List<(string, GrassField.Plant)>(); var hill = Object.FindAnyObjectByType<HillScatter>(FindObjectsInactive.Include); var grass = Object.FindAnyObjectByType<GrassField>(FindObjectsInactive.Include);
        foreach (var l in hill.layers) for (int i = 0; i < l.plants.Length; i++) list.Add((l.name + " " + i, l.plants[i]));
        void Add(string n, GrassField.Plant[] p) { if (p != null) for (int i = 0; i < p.Length; i++) list.Add(("grass " + n + " " + i, p[i])); }
        Add("near", grass.near); Add("mid", grass.mid); Add("tall", grass.tall); Add("seeds", grass.seeds); Add("distant", grass.distant); Add("far", grass.far);
        foreach (var root in EditorSceneManager.GetActiveScene().GetRootGameObjects()) if (root.GetComponentInChildren<Light>() == null) root.SetActive(false);
        var cam = new GameObject("c").AddComponent<Camera>(); cam.fieldOfView = 25; cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(.35f, .33f, .30f); cam.nearClipPlane = .02f; cam.allowMSAA = true;
        var rt = new RenderTexture(480, 420, 24) { antiAliasing = 4 }; cam.targetTexture = rt; var tex = new Texture2D(480, 420, TextureFormat.RGB24, false); var text = new StringBuilder(); var seen = new HashSet<string>(); int k = 0;
        foreach (var (name, plant) in list)
        {
            if (plant?.parts == null || plant.parts.Length == 0 || plant.parts[0].mesh == null) { text.AppendLine(name + " MISSING"); continue; }
            string id = string.Join("|", plant.parts.Select(p => AssetDatabase.GetAssetPath(p.mesh) + p.mesh.name)); if (!seen.Add(id)) { text.AppendLine(name + " same mesh as before"); continue; }
            var go = new GameObject("p"); var b = new Bounds(); bool first = true; long tri = 0;
            foreach (var part in plant.parts)
            {
                if (part.mesh == null || part.material == null) continue; var c = new GameObject("q"); c.transform.SetParent(go.transform); c.AddComponent<MeshFilter>().sharedMesh = part.mesh; var mr = c.AddComponent<MeshRenderer>();
                var mats = new Material[part.mesh.subMeshCount]; for (int i = 0; i < mats.Length; i++) mats[i] = part.material; mr.sharedMaterials = mats; c.transform.localPosition = part.local.GetColumn(3); c.transform.localRotation = part.local.rotation; c.transform.localScale = part.local.lossyScale; mr.forceMeshLod = 0;
                tri += (part.mesh.lodCount > 1 ? part.mesh.GetLod(part.submesh, 0).indexCount : part.mesh.GetIndexCount(part.submesh)) / 3; if (first) { b = mr.bounds; first = false; } else b.Encapsulate(mr.bounds);
            }
            var m0 = plant.parts[0].material; text.AppendLine($"{k:000} {name}: {plant.parts[0].mesh.name} tris {tri} lods {plant.parts[0].mesh.lodCount} size {b.size:F2} mat {m0.name} map {(m0.HasProperty("_BaseMap") && m0.GetTexture("_BaseMap") ? m0.GetTexture("_BaseMap").name + " " + m0.GetTexture("_BaseMap").width : "NONE")} clip {(m0.HasProperty("_AlphaClip") ? m0.GetFloat("_AlphaClip") : -1)}");
            var dir = new Vector3(.35f, -.55f, .75f).normalized; cam.transform.position = b.center - dir * (b.extents.magnitude * 3.6f + .05f); cam.transform.rotation = Quaternion.LookRotation(dir); cam.Render();
            RenderTexture.active = rt; tex.ReadPixels(new Rect(0, 0, 480, 420), 0, 0); File.WriteAllBytes($"Logs/Plants/{k:000}.png", tex.EncodeToPNG()); Object.DestroyImmediate(go); k++;
        }
        File.WriteAllText("Logs/Plants/plants.txt", text.ToString()); Debug.Log("LAMARIO: sheet of " + k);
    }
}
