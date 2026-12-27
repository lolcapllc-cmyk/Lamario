using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Hands the baked map of the world (tree cover, distance to water, water height) to the shaders, and lights the scene view
/// while the game is not running. The map is made by Tools > Lamario > Bake World Map.
/// </summary>
[ExecuteAlways]
[DefaultExecutionOrder(-200)]
public sealed class LamarioWorldData : MonoBehaviour
{
    public Texture2D worldMap;
    public Texture3D cloudNoise;
    public Texture3D skylight;             // how much of the sky each place sees and from which side (Tools > Lamario > Bake Light Under Trees)
    public Texture2D skylightGround;       // the height of the ground its layers follow
    [HideInInspector] public Shader[] builtInShaders;     // only here so that a built game includes them
    public LamarioShapes shapes;           // what logs, stones and stumps collide as
    public float mapSize = 2000f;          // metres covered, centred on the origin
    [Range(0f, 24f)] public float editorHour = 15.5f;
    public Light sun;
    [Header("Eyes getting used to the shade of the forest")]
    public float openExposure = 0.35f;     // stops, in the open
    public float shadeExposure = 1.9f;    // stops, under closed canopy

    static readonly int MapId = Shader.PropertyToID("_LamarioWorldMap");
    static readonly int MapScaleId = Shader.PropertyToID("_LamarioWorldMapST");
    static readonly int WindId = Shader.PropertyToID("_LamarioWind");

    static float[] cover;
    static int coverSize;
    static float coverMetres;
    static Texture2D coverOf;

    /// <summary>How much of the sky the trees hide above a point, 0..1. The same map the shaders read.</summary>
    public static float Cover(float x, float z)
    {
        if (cover == null) return 0f;
        float u = Mathf.Clamp((x / coverMetres + 0.5f) * coverSize - 0.5f, 0f, coverSize - 1.001f);
        float v = Mathf.Clamp((z / coverMetres + 0.5f) * coverSize - 0.5f, 0f, coverSize - 1.001f);
        int i = (int)u, j = (int)v, at = j * coverSize + i;
        return Mathf.Lerp(Mathf.Lerp(cover[at], cover[at + 1], u - i), Mathf.Lerp(cover[at + coverSize], cover[at + coverSize + 1], u - i), v - j);
    }

    void ReadCover()
    {
        if (worldMap == null || !worldMap.isReadable || (coverOf == worldMap && cover != null)) return;
        var pixels = worldMap.GetPixels();
        var fresh = new float[pixels.Length];
        for (int i = 0; i < pixels.Length; i++) fresh[i] = pixels[i].r;
        cover = fresh; coverSize = worldMap.width; coverMetres = mapSize; coverOf = worldMap;
    }

    void OnEnable() { cover = null; LamarioShapes.Current = shapes; Apply(); }
    void OnValidate() { if (isActiveAndEnabled) Apply(); }

    void OnDisable()
    {
        Shader.SetGlobalVector(MapScaleId, Vector4.zero);
        Shader.SetGlobalFloat(EyeShadeId, 0f); Shader.SetGlobalFloat("_LamExposure", 0f);
    }

    public void Apply()
    {
        LamarioSky.CloudNoise = cloudNoise;
        ReadCover();
        if (worldMap != null)
        {
            Shader.SetGlobalTexture(MapId, worldMap);
            Shader.SetGlobalVector(MapScaleId, new Vector4(1f / mapSize, 1f / mapSize, 0.5f, 0.5f));
        }
        Shader.SetGlobalFloat("_LamSkylightOn", skylight != null && skylightGround != null ? 1f : 0f);
        if (skylight != null && skylightGround != null) { Shader.SetGlobalTexture("_LamSkylight", skylight); Shader.SetGlobalTexture("_LamSkylightGround", skylightGround); }
        if (Application.isPlaying) return;
        Shader.SetGlobalVector(WindId, new Vector4(0.8f, 0.6f, 0.15f, 4f));
        LamarioSky.Apply(new LamarioSky.State { hour = editorHour, clouds = 0.28f }, sun, null, RenderSettings.skybox);
    }

    ColorAdjustments adjust;
    VolumeProfile profile;
    float exposure = float.NaN, eyeShade;
    static readonly int CloudId = Shader.PropertyToID("_LamarioCloudShadow");
    static readonly int EyeShadeId = Shader.PropertyToID("_LamarioEyeShade");
    Vector3 lastEye;

    // A camera set for sunlight shows a forest as black. Eyes and cameras open up within a few seconds; so does this.
    void LateUpdate()
    {
        if (!Application.isPlaying || worldMap == null || !worldMap.isReadable) return;
        var cam = Camera.main;
        if (cam == null) return;
        if (adjust == null)
        {
            var holder = new GameObject("Eye Adaptation") { hideFlags = HideFlags.DontSave };
            holder.transform.SetParent(transform, false);
            var volume = holder.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = 100f;
            volume.sharedProfile = profile = ScriptableObject.CreateInstance<VolumeProfile>();
            adjust = profile.Add<ColorAdjustments>();
            adjust.postExposure.overrideState = true;
        }
        var p = cam.transform.position;
        // Average over the surroundings, so single trees in a meadow do not make the picture pump.
        float shade = 0f;
        for (int i = 0; i < 9; i++)
            shade += worldMap.GetPixelBilinear((p.x + (i % 3 - 1) * 9f) / mapSize + 0.5f, (p.z + (i / 3 - 1) * 9f) / mapSize + 0.5f).r / 9f;
        float above = p.y - HillTerrain.HeightAt(p.x, p.z);
        shade = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.35f, 0.9f, shade)) * Mathf.InverseLerp(16f, 6f, above);
        float target = Mathf.Lerp(openExposure, shadeExposure, shade);
        if (skylight != null && skylight.isReadable)
        {
            // How light is it really, here and in the direction one looks? The darker, the further the eye opens, but never quite all the way.
            float sum = 0f; Vector3 look = cam.transform.forward; look.y = 0f; look = look.normalized;
            for (int i = 0; i < 12; i++)
            {
                Vector3 q = p + Quaternion.Euler(0f, (i % 3 - 1) * 28f, 0f) * look * (i / 3 * 7f);
                float h = Mathf.Max(1f, q.y - HillTerrain.HeightAt(q.x, q.z)), a = h > 48f ? 1f : skylight.GetPixelBilinear(q.x / 2000f + 0.5f, Mathf.Sqrt(h / 48f), q.z / 2000f + 0.5f).r;
                sum += a * a / 12f;
            }
            target = openExposure + Mathf.Min(shadeExposure, 0.74f * Mathf.Log(1f / Mathf.Max(sum, 0.03f), 2f));
        }
        // Under thick cloud a camera opens up as well. At night it must stay dark.
        var sun = RenderSettings.sun; float day = sun != null ? Mathf.InverseLerp(0.02f, 0.25f, -sun.transform.forward.y) : 1f;
        target += Mathf.Min(Mathf.InverseLerp(0.10f, 0.24f, Shader.GetGlobalFloat(CloudId)) * 0.28f + Mathf.InverseLerp(0.24f, 0.48f, Shader.GetGlobalFloat(CloudId)) * 0.17f, 0.45f) * day;
        bool moved = (p - lastEye).sqrMagnitude > 225f;     // a jump, not a walk: no slow change
        lastEye = p;
        Shader.SetGlobalFloat(EyeShadeId, eyeShade = float.IsNaN(exposure) || moved ? shade : Mathf.Lerp(eyeShade, shade, 1f - Mathf.Exp(-Time.deltaTime * 0.7f)));
        exposure = float.IsNaN(exposure) || moved ? target : Mathf.Lerp(exposure, target, 1f - Mathf.Exp(-Time.deltaTime * 0.7f));
        adjust.postExposure.value = exposure; Shader.SetGlobalFloat("_LamExposure", Mathf.Pow(2f, exposure));
    }

    void OnDestroy() { if (profile != null) Destroy(profile); }

#if UNITY_EDITOR
    void Update()
    {
        // Render textures are lost when the editor reloads or the graphics device resets.
        if (!Application.isPlaying) Apply();
    }
#endif
}
