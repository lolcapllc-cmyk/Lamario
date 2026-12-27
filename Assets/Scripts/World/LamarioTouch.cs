using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// What feet and moving things have done to the ground and the plants: a map of 20 m around the walker, two centimetres to a texel,
/// kept on the graphics card. Every plant shader leans its stalks by it and the ground sinks under it.
/// Red/green = which way and how far stalks are bent, blue = how deep the ground is pressed in (0..1), alpha = just swept over.
/// Anything may leave a mark: LamarioTouch.Mark(...).
/// </summary>
[DefaultExecutionOrder(200)]
public sealed class LamarioTouch : MonoBehaviour
{
    public const float Across = 20.48f;
    const int Texels = 1024, Most = 24;

    static readonly List<Vector4> a = new List<Vector4>(64), b = new List<Vector4>(64), c = new List<Vector4>(64);
    static LamarioTouch instance;
    static readonly int MapId = Shader.PropertyToID("_LamarioTouch"), InfoId = Shader.PropertyToID("_LamarioTouchInfo"), BeforeId = Shader.PropertyToID("_Before"), CentreId = Shader.PropertyToID("_Centre"),
        FadeId = Shader.PropertyToID("_Fade"), MarksId = Shader.PropertyToID("_Marks"), AId = Shader.PropertyToID("_MarkA"), BId = Shader.PropertyToID("_MarkB"), CId = Shader.PropertyToID("_MarkC");

    RenderTexture now, before;
    Material material;
    CommandBuffer buffer;
    Vector2 centre;
    readonly Vector4[] sa = new Vector4[Most], sb = new Vector4[Most], sc = new Vector4[Most];

    /// <summary>Marks waiting to be drawn, and marks drawn so far (for the checks).</summary>
    public static int Drawn { get; private set; }
    public static RenderTexture Map { get { return instance != null ? instance.now : null; } }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Begin()
    {
        a.Clear(); b.Clear(); c.Clear(); Drawn = 0;
        if (instance == null) new GameObject("Touch Map") { hideFlags = HideFlags.DontSave }.AddComponent<LamarioTouch>();
    }

    /// <param name="along">long axis of the mark</param>
    /// <param name="bend">0..1: how far stalks are pushed over</param>
    /// <param name="press">0..1: how deep the ground is pressed in, 1 = a full step on soft ground</param>
    public static void Mark(Vector3 at, Vector2 along, float halfLength, float halfWidth, Vector2 moving, float bend, float press, float sweep = 0f)
    {
        if (instance == null || a.Count >= Most * 3) return;
        if ((new Vector2(at.x, at.z) - instance.centre).sqrMagnitude > Across * Across * 0.2f) return;
        along = along.sqrMagnitude > 1e-4f ? along.normalized : Vector2.up;
        moving = Vector2.ClampMagnitude(moving, 1f);
        a.Add(new Vector4(at.x, at.z, Mathf.Max(halfLength, 0.02f), Mathf.Max(halfWidth, 0.02f)));
        b.Add(new Vector4(moving.x, moving.y, bend, press));
        c.Add(new Vector4(along.x, along.y, sweep, 0f));
    }

    void OnEnable()
    {
        instance = this;
        var shader = Resources.Load<Shader>("LamarioTouch");
        if (shader == null) { enabled = false; return; }
        material = new Material(shader) { hideFlags = HideFlags.DontSave };
        now = Create(); before = Create();
        buffer = new CommandBuffer { name = "Touch Map" };
        var clear = RenderTexture.active;
        foreach (var t in new[] { now, before }) { RenderTexture.active = t; GL.Clear(false, true, Color.clear); }
        RenderTexture.active = clear;
        Shader.SetGlobalTexture(MapId, now);
    }

    static RenderTexture Create()
    {
        var t = new RenderTexture(Texels, Texels, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.DontSave, name = "Touch" };
        t.Create();
        return t;
    }

    void OnDisable()
    {
        Shader.SetGlobalVector(InfoId, Vector4.zero);
        if (now != null) { now.Release(); Destroy(now); }
        if (before != null) { before.Release(); Destroy(before); }
        if (material != null) Destroy(material);
        buffer?.Release();
        if (instance == this) instance = null;
    }

    static readonly int BodyId = Shader.PropertyToID("_LamarioBody"), PushId = Shader.PropertyToID("_LamarioBodyPush");
    readonly Vector4[] bodies = new Vector4[4], pushes = new Vector4[4];
    readonly Vector3[] was = new Vector3[4]; readonly Vector2[] lean = new Vector2[4], swing = new Vector2[4];

    // Twigs are carried along by a body and spring back behind it, swinging out once or twice.
    void Bodies(System.Collections.Generic.IReadOnlyList<PhysicsContactSource> sources)
    {
        float dt = Mathf.Min(Time.deltaTime, 0.05f);
        for (int i = 0; i < 4; i++)
        {
            bool here = i < sources.Count && sources[i] != null; bodies[i].w = here ? 1f : 0f;
            if (!here || dt <= 0f) continue;
            var at = sources[i].transform.position; var pace = (at - was[i]) / dt; was[i] = at;
            var want = pace.sqrMagnitude > 400f ? Vector2.zero : Vector2.ClampMagnitude(new Vector2(pace.x, pace.z) * 0.16f, 0.42f);
            for (int s = 0; s < 3; s++) { float h = dt / 3f; swing[i] += ((want - lean[i]) * 55f - swing[i] * 4.2f) * h; lean[i] += swing[i] * h; }
            bodies[i] = new Vector4(at.x, GroundSurface.Sample(at.x, at.z, out _), at.z, 1f); pushes[i] = lean[i];
        }
        Shader.SetGlobalVectorArray(BodyId, bodies); Shader.SetGlobalVectorArray(PushId, pushes);
    }

    void LateUpdate()
    {
        var sources = PhysicsContactSource.Active;
        Bodies(sources);
        Vector3 at = sources.Count > 0 && sources[0] != null ? sources[0].transform.position : Camera.main != null ? Camera.main.transform.position : Vector3.zero;
        // Moves in steps of whole texels, and only when the walker has gone some way.
        var next = centre;
        if ((new Vector2(at.x, at.z) - centre).sqrMagnitude > 1f) next = new Vector2(Mathf.Round(at.x * 4f) * 0.25f, Mathf.Round(at.z * 4f) * 0.25f);
        int left = a.Count, from = 0;
        float dt = Time.deltaTime;
        do
        {
            int n = Mathf.Min(left, Most);
            for (int i = 0; i < n; i++) { sa[i] = a[from + i]; sb[i] = b[from + i]; sc[i] = c[from + i]; }
            from += n; left -= n; Drawn += n;
            (now, before) = (before, now);
            buffer.Clear();
            material.SetTexture(BeforeId, before);
            material.SetVector(CentreId, new Vector4(next.x, next.y, centre.x, centre.y));
            material.SetVector(FadeId, new Vector4(dt, 0.0015f + 0.03f * Shader.GetGlobalFloat("_LamarioWeatherRain"), Across, 0f));
            material.SetInt(MarksId, n);
            material.SetVectorArray(AId, sa); material.SetVectorArray(BId, sb); material.SetVectorArray(CId, sc);
            buffer.SetRenderTarget(now, RenderBufferLoadAction.DontCare, RenderBufferStoreAction.Store);
            buffer.DrawProcedural(Matrix4x4.identity, material, 0, MeshTopology.Triangles, 3);
            Graphics.ExecuteCommandBuffer(buffer);
            centre = next; dt = 0f;
        } while (left > 0);
        a.Clear(); b.Clear(); c.Clear();
        Shader.SetGlobalTexture(MapId, now);
        Shader.SetGlobalVector(InfoId, new Vector4(centre.x, centre.y, 1f / Across, 1f));
    }
}
