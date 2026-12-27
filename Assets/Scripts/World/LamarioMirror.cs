using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// The true mirror image in still water: a second eye as far below the surface as the player's is above it, looking up. What a
/// lake shows is mostly not on the screen (the tops of the trees, their undersides), so it cannot be taken from the picture itself.
/// It only sees when water is in view, and leaves out what a ripple would hide.
/// </summary>
[DefaultExecutionOrder(900)]
public sealed class LamarioMirror : MonoBehaviour
{
    public static Camera Eye { get; private set; }
    public static bool Off;      // for the checks
    const float Above = 0.03f;
    static readonly int TexId = Shader.PropertyToID("_LamMirror"), ViewId = Shader.PropertyToID("_LamMirrorVP"), InfoId = Shader.PropertyToID("_LamMirrorInfo");
    static readonly float[] Steps = { 2f, 4f, 7f, 11f, 17f, 26f, 40f, 60f, 90f, 135f };
    readonly float[] levels = new float[96], weights = new float[96];
    RenderTexture image; float level; bool found, shown; Vector3 lastAt; Quaternion lastTurn = Quaternion.identity;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Begin()
    {
        Eye = null; Off = false; Shader.SetGlobalVector(InfoId, Vector4.zero);
        if (FindAnyObjectByType<LamarioWorldData>() != null) new GameObject("Mirror in the water") { hideFlags = HideFlags.DontSave }.AddComponent<LamarioMirror>();
    }

    void Awake()
    {
        Eye = gameObject.AddComponent<Camera>(); Eye.enabled = false; Eye.cameraType = CameraType.Reflection; Eye.allowMSAA = false; Eye.useOcclusionCulling = false;
        var more = Eye.GetUniversalAdditionalCameraData();
        more.renderPostProcessing = false; more.renderShadows = false; more.requiresColorOption = CameraOverrideOption.Off; more.requiresDepthOption = CameraOverrideOption.Off; more.antialiasing = AntialiasingMode.None;
    }

    // The shading of corners (SSAO) wants the whole scene drawn once more beforehand. In water nobody sees it.
    static readonly System.Collections.Generic.List<ScriptableRendererFeature> asleep = new System.Collections.Generic.List<ScriptableRendererFeature>();
    void OnEnable() { RenderPipelineManager.beginCameraRendering += Before; RenderPipelineManager.endCameraRendering += After; }
    void OnDisable() { RenderPipelineManager.beginCameraRendering -= Before; RenderPipelineManager.endCameraRendering -= After; Wake(); }
    static void Before(ScriptableRenderContext context, Camera cam)
    {
        if (cam != Eye) { Wake(); return; }
        if (UniversalRenderPipeline.asset == null) return;
        foreach (var data in UniversalRenderPipeline.asset.rendererDataList) if (data != null) foreach (var f in data.rendererFeatures) if (f != null && f.isActive) { f.SetActive(false); asleep.Add(f); }
    }
    static void After(ScriptableRenderContext context, Camera cam) { if (cam == Eye) Wake(); }
    static void Wake() { foreach (var f in asleep) if (f != null) f.SetActive(true); asleep.Clear(); }

    void OnDestroy() { Shader.SetGlobalVector(InfoId, Vector4.zero); if (image != null) { image.Release(); Destroy(image); } Eye = null; }

    void LateUpdate()
    {
        var main = Camera.main;
        if (Off || main == null || main == Eye) { Rest(); return; }
        if (!found || Time.frameCount % 4 == 0) found = Look(main);
        var at = main.transform.position;
        if (!found || at.y < level + 0.05f) { Rest(); return; }

        // Every second picture is enough: the shader looks things up where this eye stood when it last looked, so nothing slides.
        bool cut = (at - lastAt).sqrMagnitude > 1f || Quaternion.Angle(main.transform.rotation, lastTurn) > 6f || !shown;
        if (!cut && Time.frameCount % 2 == 0) { Eye.enabled = false; return; }
        lastAt = at; lastTurn = main.transform.rotation; shown = true;

        int w = Mathf.Max(main.pixelWidth * 5 / 8, 64), h = Mathf.Max(main.pixelHeight * 5 / 8, 64);
        if (image == null || image.width != w || image.height != h)
        {
            if (image != null) { Eye.targetTexture = null; image.Release(); Destroy(image); }
            image = new RenderTexture(w, h, 24, RenderTextureFormat.RGB111110Float) { name = "Mirror in the water", useMipMap = true, autoGenerateMips = true, filterMode = FilterMode.Trilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
        }
        Eye.targetTexture = image; Eye.depth = main.depth - 10f; Eye.clearFlags = main.clearFlags; Eye.backgroundColor = main.backgroundColor;
        Eye.fieldOfView = Mathf.Min(main.fieldOfView * 1.06f, 120f); Eye.aspect = main.aspect; Eye.nearClipPlane = 0.1f; Eye.farClipPlane = main.farClipPlane; Eye.cullingMask = main.cullingMask;
        // Turned, not flipped: left and right change places in the picture, which the shader undoes, and no triangle shows its back.
        Vector3 f = main.transform.forward, u = main.transform.up; f.y = -f.y; u.y = -u.y;
        transform.SetPositionAndRotation(new Vector3(at.x, 2f * level - at.y, at.z), Quaternion.LookRotation(f, u));
        Eye.ResetProjectionMatrix();
        var view = Eye.worldToCameraMatrix; var plain = Eye.projectionMatrix;
        Vector3 n = view.MultiplyVector(Vector3.up), p = view.MultiplyPoint(new Vector3(at.x, level + Above, at.z));
        Eye.projectionMatrix = Eye.CalculateObliqueMatrix(new Vector4(n.x, n.y, n.z, -Vector3.Dot(p, n)));
        Eye.enabled = true;
        Shader.SetGlobalTexture(TexId, image); Shader.SetGlobalMatrix(ViewId, plain * view); Shader.SetGlobalVector(InfoId, new Vector4(1f, level, h, 0f));
    }

    void Rest() { Eye.enabled = false; shown = false; Shader.SetGlobalVector(InfoId, Vector4.zero); }

    // Which water fills most of the view, and how high does it stand?
    bool Look(Camera main)
    {
        var at = main.transform.position; var ahead = main.transform.forward; ahead.y = 0f; ahead.Normalize();
        float half = Mathf.Atan(Mathf.Tan(main.fieldOfView * 0.5f * Mathf.Deg2Rad) * main.aspect) * Mathf.Rad2Deg; int kinds = 0;
        for (int a = -4; a <= 4; a++)
        {
            var dir = Quaternion.Euler(0f, half * a / 4f, 0f) * ahead;
            foreach (float d in Steps)
            {
                float x = at.x + dir.x * d, z = at.z + dir.z * d;
                if (!Waterways.Surface(x, z, out float y, out _, out _) || y > at.y - 0.05f || HillTerrain.HeightAt(x, z) > y) continue;
                var seen = main.WorldToViewportPoint(new Vector3(x, y, z)); if (seen.z < 0f || seen.y < -0.05f || seen.y > 1.05f) continue;
                int k = 0; while (k < kinds && Mathf.Abs(levels[k] - y) > 0.25f) k++;
                if (k == kinds) { if (kinds == levels.Length) continue; levels[kinds] = y; weights[kinds++] = 0f; }
                weights[k] += 1f;
            }
        }
        if (kinds == 0) return false;
        int best = 0; for (int k = 1; k < kinds; k++) if (weights[k] > weights[best]) best = k;
        level = found && Mathf.Abs(levels[best] - level) < 0.3f ? Mathf.Lerp(level, levels[best], 0.25f) : levels[best];
        return true;
    }
}
