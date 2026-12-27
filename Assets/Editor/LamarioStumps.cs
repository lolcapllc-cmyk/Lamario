using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>Puts photographed and measured stumps where modelled ones stood, and wild shrubs where clipped garden bushes stood. Places, names and colliders stay.</summary>
public static class LamarioStumps
{
    const string Scene = "Assets/Scenes/GrassScene.unity";

    public static void Run()
    {
        try
        {
            EditorSceneManager.OpenScene(Scene);
            var stumps = LamarioScans.Models("tree_stump_01").Concat(LamarioScans.Models("tree_stump_02")).ToArray();
            var shrubs = LamarioScans.Models("shrub_04");
            foreach (var p in stumps.Concat(shrubs)) Debug.Log("STUMPS model " + p.parts[0].mesh.name + " parts " + p.parts.Length + " v " + p.parts[0].mesh.vertexCount + " " + p.parts[0].mesh.bounds);
            foreach (var m in shrubs.SelectMany(p => p.parts).Select(p => p.material).Distinct()) { m.SetColor("_BaseColor", new Color(0.50f, 0.60f, 0.33f).gamma); EditorUtility.SetDirty(m); }      // a willow, not a silver garden plant
            int a = 0, b = 0;
            foreach (var f in UnityEngine.Object.FindObjectsByType<MeshFilter>(FindObjectsInactive.Include).OrderBy(x => x.transform.position.x))
            {
                if (f.sharedMesh == null) continue;
                string from = AssetDatabase.GetAssetPath(f.sharedMesh);
                if (from.Contains("/Stump_") || from.Contains("/tree_stump_")) Put(f, stumps[a++ % stumps.Length], 0.55f, 0.90f, 0.27f);
                else if (from.Contains("Abelia_grandiflora") || from.Contains("/shrub_04")) Put(f, shrubs[b++ % shrubs.Length], 1.5f, 2.6f, 0.02f);
            }
            Debug.Log("STUMPS replaced " + a + " stumps, " + b + " shrubs");
            EditorSceneManager.SaveScene(UnityEngine.SceneManagement.SceneManager.GetActiveScene()); AssetDatabase.SaveAssets();
        }
        catch (Exception e) { Debug.LogException(e); if (Application.isBatchMode) EditorApplication.Exit(1); }
    }

    static void Put(MeshFilter f, GrassField.Plant plant, float least, float most, float sunk)
    {
        var old = f.GetComponent<Renderer>().bounds; var part = plant.parts[0];
        var at = new Vector3(old.center.x, 0f, old.center.z); at.y = HillTerrain.HeightAt(at.x, at.z);
        float luck = Mathf.Repeat(Mathf.Sin(at.x * 12.9898f + at.z * 78.233f) * 43758.5453f, 1f), scale = Mathf.Lerp(least, most, luck);
        f.sharedMesh = part.mesh;
        f.GetComponent<MeshRenderer>().sharedMaterials = plant.parts.Select(p => p.material).ToArray();
        var t = f.transform; var up = t.parent;
        // A scan is open where it met the ground. All its faces together therefore look away from there: that is up, whichever way the file lies.
        var v = part.mesh.vertices; var tri = part.mesh.GetTriangles(0); var sum = Vector3.zero;
        for (int i = 0; i < tri.Length; i += 3) sum += Vector3.Cross(v[tri[i + 1]] - v[tri[i]], v[tri[i + 2]] - v[tri[i]]);
        var top = Vector3.up; if (sunk > 0.05f) { sum.Normalize(); foreach (var d in new[] { Vector3.up, Vector3.down, Vector3.left, Vector3.right, Vector3.forward, Vector3.back }) if (Vector3.Dot(d, sum) > Vector3.Dot(top, sum)) top = d; }
        t.rotation = Quaternion.Euler(0f, luck * 360f, 0f) * Quaternion.FromToRotation(top, Vector3.up);
        var over = up != null ? up.lossyScale : Vector3.one; t.localScale = new Vector3(scale / over.x, scale / over.y, scale / over.z);
        t.position = at; var stood = f.GetComponent<Renderer>().bounds;
        t.position += new Vector3(at.x - stood.center.x, at.y - stood.min.y - stood.size.y * sunk, at.z - stood.center.z);
        Debug.Log("STUMPS " + part.mesh.name + " at " + at + " up " + top + " " + f.GetComponent<Renderer>().bounds.size + " cast " + f.GetComponent<Renderer>().shadowCastingMode);
        var c = f.GetComponentInParent<CapsuleCollider>();
        if (c != null)
        {
            var ct = c.transform; var ls = ct.lossyScale; float side = Mathf.Max(Mathf.Abs(ls.x), Mathf.Abs(ls.z)); var now = f.GetComponent<Renderer>().bounds;
            if (sunk > 0.05f) { c.direction = 1; c.radius = Mathf.Min(now.size.x, now.size.z) * 0.24f / side; c.height = now.size.y * 1.1f / Mathf.Abs(ls.y); }
            c.center = ct.InverseTransformPoint(new Vector3(at.x, at.y + now.size.y * 0.45f, at.z));
        }
        EditorUtility.SetDirty(f); if (c != null) EditorUtility.SetDirty(c);
    }
}
