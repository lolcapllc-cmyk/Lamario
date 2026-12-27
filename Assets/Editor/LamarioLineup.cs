using System; using System.IO; using System.Linq; using UnityEditor; using UnityEditor.SceneManagement; using UnityEngine; using UnityEngine.Rendering;
/// <summary>Photographs the foot of every kind of tree at every level of detail, so torn or odd trunks are found before anybody walks past them.</summary>
public static class LamarioLineup
{
    public static void Run()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/GrassScene.unity");
        var kinds = UnityEngine.Object.FindFirstObjectByType<FarForest>(FindObjectsInactive.Include).species;
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        var sun = new GameObject("Sun").AddComponent<Light>(); sun.type = LightType.Directional; sun.intensity = 3f; sun.shadows = LightShadows.None; sun.transform.rotation = Quaternion.Euler(40f, 35f, 0f);
        RenderSettings.sun = sun; RenderSettings.ambientMode = AmbientMode.Flat; RenderSettings.ambientLight = new Color(0.7f, 0.75f, 0.8f);
        var cam = new GameObject("Cam").AddComponent<Camera>(); cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.45f, 0.55f, 0.65f); cam.nearClipPlane = 0.1f;
        const int W = 260, H = 340; string folder = "Logs/Lineup"; Directory.CreateDirectory(folder);
        var rt = new RenderTexture(W * 2, H * 2, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB); cam.targetTexture = rt;
        foreach (var part in new[] { "foot", "stem" })
        {
            int perRow = 4, row = 0; var sheet = new Texture2D(W * 8, H * kinds.Length, TextureFormat.RGB24, false);
            foreach (var kind in kinds)
            {
                for (int l = 0; l < Mathf.Min(perRow, kind.lods.Length); l++)
                {
                    var root = new GameObject(kind.name);
                    foreach (var p in kind.lods[l].parts)
                    {
                        if (part == "foot" && !(p.material.shader.name == "Lamario/Bark")) continue;
                        var g = new GameObject("part"); g.transform.SetParent(root.transform, false);
                        g.transform.localPosition = p.local.GetColumn(3); g.transform.localRotation = p.local.rotation; g.transform.localScale = p.local.lossyScale;
                        g.AddComponent<MeshFilter>().sharedMesh = p.mesh; var r = g.AddComponent<MeshRenderer>();
                        r.sharedMaterials = Enumerable.Range(0, p.mesh.subMeshCount).Select(i => i == p.submesh ? p.material : null).ToArray(); if (p.mesh.subMeshCount > 1 && p.material.shader.name != "Lamario/Bark") r.enabled = false;
                        if (p.barkUV != Vector4.zero && kind.stem != null && kind.stem.Length == 12)
                        {
                            var b = new MaterialPropertyBlock(); b.SetMatrix("_TreeFromPart", p.local); b.SetMatrix("_PartFromTree", p.local.inverse); b.SetVectorArray("_Stem", kind.stem);
                            b.SetVector("_StemInfo", new Vector4(kind.stemTop, kind.barkRound)); b.SetVector("_BranchUV", p.barkUV); r.SetPropertyBlock(b);
                        }
                    }
                    for (int side = 0; side < 2; side++)
                    {
                        bool foot = part == "foot"; float d = foot ? new[] { 4f, 9f, 24f, 60f }[l] : 45f, tall = foot ? 3.2f : 30f;
                        var c = new Vector3(foot ? kind.trunk.x : 0f, foot ? 1.2f : 13f, foot ? kind.trunk.y : 0f); float a = side * 2.0f + 0.5f;
                        cam.transform.position = c + new Vector3(Mathf.Cos(a), 0.12f, Mathf.Sin(a)) * d; cam.transform.LookAt(c); cam.fieldOfView = 2f * Mathf.Atan(tall * 0.5f / d) * Mathf.Rad2Deg;
                        cam.Render();
                        var small = RenderTexture.GetTemporary(W, H, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB); Graphics.Blit(rt, small); RenderTexture.active = small;
                        sheet.ReadPixels(new Rect(0, 0, W, H), (l * 2 + side) * W, (kinds.Length - 1 - row) * H); RenderTexture.active = null; RenderTexture.ReleaseTemporary(small);
                    }
                    UnityEngine.Object.DestroyImmediate(root);
                }
                Debug.Log("LAMARIO: row " + row++ + " " + kind.name + " trunk " + kind.trunk + " tris " + string.Join(" ", kind.lods.Select(x => x.parts.Sum(p => (long)p.mesh.GetIndexCount(p.submesh)) / 3)) + " far " + string.Join(" ", kind.lods.Select(x => x.maxDistance)));
            }
            File.WriteAllBytes(folder + "/" + part + ".jpg", sheet.EncodeToJPG(88));
        }
    }
}
