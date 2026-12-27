using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Turns "what time is it and what is the weather" into light: where the sun stands, what colour it has after crossing the
/// air, how bright the sky is, how far you can see. Sky, haze, water and ambient light all read the same sky texture, so
/// they can never disagree. LamarioWeatherDirector calls Apply every frame; LamarioWorldData calls it once in the editor.
/// </summary>
public static class LamarioSky
{
    public struct State
    {
        public float hour, azimuth;            // time of day (h) and rotation of the whole sky (degrees)
        public float clouds, storm, fog, rain; // 0..1
        public float flash;                    // lightning
        public Vector2 cloudDrift;             // metres
    }

    const float SunOutside = 2.6f;             // light intensity above the atmosphere, in scene units
    public const float SunStep = 0.1f;                // degrees
    const float Latitude = 44f, Declination = 14f;

    static readonly int SkyViewId = Shader.PropertyToID("_LamarioSkyView");
    static readonly int HazeId = Shader.PropertyToID("_LamarioHaze");
    static readonly int DirectionId = Shader.PropertyToID("_SunDirection");
    static readonly int StrengthId = Shader.PropertyToID("_SunStrength");
    static readonly int MoonId = Shader.PropertyToID("_MoonStrength");
    static readonly int OvercastId = Shader.PropertyToID("_Overcast");
    static readonly int BounceId = Shader.PropertyToID("_Bounce");
    static readonly int MieId = Shader.PropertyToID("_Mie");

    const int DomeSize = 2560, Bands = 128;     // a full painting takes this many frames
    static readonly RenderTexture[] dome = new RenderTexture[3];
    static Material painter;
    static int band, front, paintedFrame = -1;
    static float fade = 1f;
    static State painting;
    static Vector4 domeState = new Vector4(float.NaN, 0, 0, 0);
    public static Texture3D CloudNoise;

    static RenderTexture view;
    static Material viewMaterial;
    static Vector4 drawn = new Vector4(float.NaN, 0, 0, 0), lit = new Vector4(float.NaN, 0, 0, 0);
    static float nextAmbient;
    static int again = int.MaxValue;
    static float adaptation = 1f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void Forget() { drawn = lit = domeState = new Vector4(float.NaN, 0, 0, 0); nextAmbient = 0f; again = int.MaxValue; paintedFrame = -1; shownHour = askedHour = float.NaN; nextStep = 0f; Hold = photograph = true; }

    /// <summary>Direction towards the sun: its real path across the sky at latitude 44 in early summer. +Z is north.</summary>
    public static Vector3 SunDirection(float hour, float turn)
    {
        float h = (hour - 12.5f) * 15f * Mathf.Deg2Rad, lat = Latitude * Mathf.Deg2Rad, dec = Declination * Mathf.Deg2Rad;
        float up = Mathf.Sin(lat) * Mathf.Sin(dec) + Mathf.Cos(lat) * Mathf.Cos(dec) * Mathf.Cos(h);
        float north = Mathf.Cos(lat) * Mathf.Sin(dec) - Mathf.Sin(lat) * Mathf.Cos(dec) * Mathf.Cos(h);
        float east = -Mathf.Cos(dec) * Mathf.Sin(h);
        return Quaternion.Euler(0f, turn, 0f) * new Vector3(east, up, north).normalized;
    }

    // The same air as Shaders/Include/LamarioAtmosphere.hlsl.
    static Color Through(float up, float mie)
    {
        const float earth = 6371000f, air = 6451000f, eye = earth + 60f;
        if (up < -0.012f) return Color.black;
        float y = Mathf.Max(up, 0.0005f), x = Mathf.Sqrt(1f - y * y);
        float b = eye * y, length = -b + Mathf.Sqrt(b * b - eye * eye + air * air);
        float r = 0f, m = 0f, o = 0f, last = 0f;
        const int steps = 32;
        for (int i = 1; i <= steps; i++)
        {
            float t = (float)i / steps; t = t * t * length;
            float mid = (t + last) * 0.5f, ds = t - last;
            float px = x * mid, py = eye + y * mid;
            float h = Mathf.Max(0f, Mathf.Sqrt(px * px + py * py) - earth);
            r += Mathf.Exp(-h / 8000f) * ds;
            m += Mathf.Exp(-h / 1200f) * ds;
            o += Mathf.Max(0f, 1f - Mathf.Abs(h - 25000f) / 15000f) * ds;
            last = t;
        }
        float lit = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-0.012f, 0.004f, up));
        return new Color(Mathf.Exp(-(5.802e-6f * r + mie * 1.11f * m + 0.650e-6f * o)),
                         Mathf.Exp(-(13.558e-6f * r + mie * 1.11f * m + 1.881e-6f * o)),
                         Mathf.Exp(-(33.1e-6f * r + mie * 1.11f * m + 0.085e-6f * o))) * lit;
    }

    static float shownHour = float.NaN, askedHour = float.NaN, nextStep;
    public static bool Hold = true;                   // off only in the flicker test, which wants to see every step
    static Vector3 lastEye, lastLook;

    /// <summary>How far the drawn sun is behind the clock, in degrees.</summary>
    public static float Behind(float hour) { return Mathf.Abs(Mathf.DeltaAngle(shownHour * 15f, hour * 15f)); }

    // The step waits until the view itself is moving, when nobody can see it; standing still, the light stands still too.
    // Afterwards it catches up a step at a time, never in one visible jump. An hour set by hand is followed at once.
    static float SunHour(float hour)
    {
        float behind = Mathf.Abs(Mathf.DeltaAngle(shownHour * 15f, hour * 15f));
        bool moving = true;
        var cam = Application.isPlaying ? Camera.main : null;
        if (cam != null)
        {
            Vector3 eye = cam.transform.position, look = cam.transform.forward;
            moving = (eye - lastEye).sqrMagnitude > 1e-4f || (look - lastLook).sqrMagnitude > 1e-5f;
            lastEye = eye; lastLook = look;
        }
        bool byHand = float.IsNaN(askedHour) || Mathf.Abs(Mathf.DeltaAngle(askedHour * 15f, hour * 15f)) > 0.1f;
        askedHour = hour;
        if (float.IsNaN(shownHour) || byHand || behind > 5f || !Hold && behind >= SunStep * 0.99f) shownHour = hour;
        else if (moving && behind >= SunStep && Time.unscaledTime >= nextStep)
        {
            nextStep = Time.unscaledTime + 1f;
            shownHour = Mathf.Repeat(shownHour + Mathf.Sign(Mathf.DeltaAngle(shownHour * 15f, hour * 15f)) * Mathf.Min(behind, 0.25f) / 15f, 24f);
        }
        return shownHour;
    }

    static float Luminance(Color c) { return c.r * 0.2126f + c.g * 0.7152f + c.b * 0.0722f; }

    public static void Apply(State s, Light sun, Light moon, Material sky)
    {
        // The sun moves in steps of a tenth of a degree. Turning it a hair every frame redraws every shadow edge every
        // frame, which looks like crawling; a step this small shifts the shadow of a branch by a centimetre or two, once every six seconds.
        Vector3 direction = SunDirection(SunHour(s.hour), s.azimuth);
        float up = direction.y;
        float mie = Mathf.Lerp(5.5e-6f, 14e-6f, Mathf.Max(s.fog, s.clouds * 0.5f));
        Color through = Through(up, mie);
        float cover = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.50f, 0.88f, s.clouds));      // share of the sky shut by cloud
        float thick = Mathf.Lerp(1f, 0.38f, s.storm) * Mathf.Lerp(1f, 0.75f, s.rain);
        float direct = Mathf.Lerp(1f, 0.05f * thick, cover) * Mathf.Lerp(1f, 0.25f, s.fog);

        // Light arriving on open ground, relative to the sun outside the air; the eye opens up as it falls.
        float twilight = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-0.16f, 0.10f, up));
        float skyGlow = 0.14f * twilight * (0.25f + 0.75f * Mathf.Sqrt(Mathf.Clamp01(up)));
        float ground = Luminance(through) * Mathf.Max(up, 0f);
        float clouded = (ground + skyGlow) * 0.34f * thick;
        float total = Mathf.Lerp(ground * direct + skyGlow, clouded, cover) + 0.0022f;
        float target = Mathf.Clamp(Mathf.Pow(0.62f / total, 0.68f), 0.8f, 26f);
        adaptation = target;
        float strength = SunOutside * adaptation;

        if (sun != null)
        {
            Color c = through * (strength * direct);
            float peak = Mathf.Max(c.maxColorComponent, 1e-5f);
            sun.transform.rotation = Quaternion.LookRotation(-direction, Vector3.up);
            sun.useColorTemperature = false;
            sun.color = (c / peak).gamma;                 // light colours are entered in sRGB
            sun.intensity = peak;
            sun.enabled = peak > 0.012f;
        }
        float moonUp = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.02f, 0.18f, -up));
        float moonlight = 0.42f * moonUp * Mathf.Lerp(1f, 0.08f, cover);
        if (moon != null)
        {
            moon.transform.rotation = Quaternion.LookRotation(direction, Vector3.up);
            moon.color = new Color(0.72f, 0.82f, 1f);
            moon.intensity = moonlight;
            moon.enabled = moonlight > 0.004f && (sun == null || !sun.enabled);
        }
        if (sun != null) RenderSettings.sun = moon != null && moon.enabled ? moon : sun;

        // Visibility: about 32 km on a clear day, 9 km in rain, 180 m in fog.
        float extinction = 1.2e-4f + 3.2e-4f * s.rain * (0.4f + 0.6f * s.storm) + 0.6e-4f * s.clouds + 0.016f * Mathf.Pow(s.fog, 2.2f);
        Shader.SetGlobalVector(HazeId, new Vector4(extinction, Mathf.Lerp(1f / 1400f, 1f / 90f, s.fog), 0f, 0f));

        Color white = Color.Lerp(through, new Color(0.60f, 0.72f, 0.95f) * Luminance(through), 0.35f);
        white = white * Mathf.Max(up, 0f) + new Color(0.75f, 0.9f, 1.25f) * skyGlow;
        Color overcast = white * (strength * 0.34f * thick);
        overcast += new Color(0.72f, 0.82f, 1f) * (moonlight * 0.10f * cover);
        overcast.a = Mathf.Max(cover, Mathf.Clamp01(s.fog * 1.15f));

        var now = new Vector4(up * 60f, (s.clouds + s.fog + s.storm + s.rain) * 40f, s.azimuth + s.hour * 4f, moonlight * 200f);
        DrawView(now, direction, strength, moonlight, mie, overcast, through * (strength * direct * Mathf.Max(up, 0f)) + white * (strength * 0.3f));

        if (sky != null)
        {
            sky.SetVector(DirectionId, direction);
            sky.SetColor("_SunColor", through * (strength * Mathf.Lerp(1f, 0.25f, cover)));
            sky.SetFloat("_CloudCoverage", s.clouds);
            sky.SetFloat("_LightningFlash", s.flash);
            sky.SetFloat("_Daylight", twilight);
        }

        PaintClouds(s, now, direction, through * (strength * Mathf.Lerp(1f, 0.35f, s.storm)));

        // Unity's own fog is only used by shaders that are not ours (rain, props with stock materials).
        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.Exponential;
        RenderSettings.fogDensity = extinction;
        RenderSettings.fogColor = (white * (strength * Mathf.Lerp(0.22f, 0.34f * thick, cover))).gamma;

        RenderSettings.ambientMode = AmbientMode.Skybox;
        if (mirror == null || !Application.isPlaying) RenderSettings.defaultReflectionMode = DefaultReflectionMode.Skybox;
        RenderSettings.ambientIntensity = 1.25f;    // the sky, plus what sunlit ground and leaves throw back into the shade (1.6 lit the
                                                    // shade so much that sun and shadow lay only a stop apart: flat, milky, rendered)
        RenderSettings.reflectionIntensity = 1f;
        // Ambient light and the mirrored sky are photographed from the sky itself, only when it has visibly changed.
        float clock = Time.realtimeSinceStartup;
        // Never during a flash of lightning, and once more when the clouds of the new weather have been painted: the first picture still
        // shows the old ones, and a storm lit by a clear sky is far too bright.
        bool changed = !Same(lit, now), late = Application.isPlaying && Time.frameCount > again;
        if (s.flash < 0.01f && (changed || late) && (clock > nextAmbient || float.IsNaN(lit.x)))
        {
            again = changed ? Time.frameCount + Bands * 2 + 4 : int.MaxValue;
            lit = now;
            nextAmbient = clock + 1.5f;
            DynamicGI.UpdateEnvironment();
            photograph = true;
        }
        if (Application.isPlaying) MirrorSky();
    }

    static RenderTexture mirror, mirrorRaw;
    static bool photograph = true;
    const int MirrorSize = 128, MirrorBlurs = 7;      // Unity reads six blurred copies, from mirror to matt

    // What water and wet stone mirror. Unity only photographs the sky for this when live reflection probes are switched on
    // in the quality settings; here they are off, and everything mirrored Unity's stock blue sky, by night too.
    static void MirrorSky()
    {
        if (viewMaterial == null || view == null || dome[front] == null) return;
        bool lost = false;
        foreach (bool raw in new[] { true, false })
        {
            var cube = raw ? mirrorRaw : mirror;
            if (cube == null)
            {
                cube = new RenderTexture(MirrorSize, MirrorSize, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
                {
                    name = raw ? "Lamario Sky Mirror (sharp)" : "Lamario Sky Mirror", hideFlags = HideFlags.HideAndDontSave,
                    dimension = TextureDimension.Cube, useMipMap = true, autoGenerateMips = false, filterMode = FilterMode.Trilinear
                };
                if (raw) mirrorRaw = cube; else mirror = cube;
            }
            if (!cube.IsCreated()) { cube.Create(); lost = true; }
        }
        if (photograph || lost)
        {
            photograph = false;
            var commands = new CommandBuffer { name = "Lamario Sky Mirror" };
            for (int face = 0; face < 6; face++)
            {
                commands.SetRenderTarget(mirrorRaw, 0, (CubemapFace)face);
                commands.SetGlobalVector("_MirrorFace", new Vector4(face, MirrorSize, 0f, 0f));
                commands.DrawProcedural(Matrix4x4.identity, viewMaterial, 1, MeshTopology.Triangles, 3);
            }
            commands.GenerateMips(mirrorRaw);
            commands.SetGlobalTexture("_LamarioMirrorRaw", mirrorRaw);
            for (int mip = 0; mip < mirror.mipmapCount; mip++)
                for (int face = 0; face < 6; face++)
                {
                    float m = Mathf.Min(mip / (MirrorBlurs - 1f), 1f);          // the inverse of URP's roughness-to-mip curve
                    commands.SetRenderTarget(mirror, mip, (CubemapFace)face);
                    commands.SetGlobalVector("_MirrorFace", new Vector4(face, MirrorSize >> mip, (1.7f - Mathf.Sqrt(2.89f - 2.8f * m)) / 1.4f, MirrorSize));
                    commands.DrawProcedural(Matrix4x4.identity, viewMaterial, 2, MeshTopology.Triangles, 3);
                }
            Graphics.ExecuteCommandBuffer(commands);
            commands.Release();
        }
        RenderSettings.defaultReflectionMode = DefaultReflectionMode.Custom;
        RenderSettings.customReflectionTexture = mirror;
    }

    static bool Same(Vector4 a, Vector4 b)
    {
        return Mathf.Abs(a.x - b.x) < 0.5f && Mathf.Abs(a.y - b.y) < 0.8f && Mathf.Abs(a.z - b.z) < 0.5f && Mathf.Abs(a.w - b.w) < 1f;
    }

    // The clouds are painted a band at a time into a spare dome; when it is complete the sky fades over to it.
    static void PaintClouds(State s, Vector4 now, Vector3 direction, Color sunColor)
    {
        if (CloudNoise == null) return;
        if (Application.isPlaying && paintedFrame == Time.frameCount) return;
        paintedFrame = Time.frameCount;
        if (painter == null)
        {
            var shader = Shader.Find("Hidden/Lamario/Clouds");
            if (shader == null) return;
            painter = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
        }
        bool lost = false;
        for (int i = 0; i < 3; i++)
        {
            if (dome[i] == null)
                dome[i] = new RenderTexture(DomeSize, DomeSize, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
                {
                    name = "Lamario Clouds " + i, hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp
                };
            if (!dome[i].IsCreated()) { dome[i].Create(); lost = true; }
        }
        // A sudden change (first frame, weather switched, hour set by hand) is painted at once.
        bool jump = lost || float.IsNaN(domeState.x) || Mathf.Abs(now.x - domeState.x) > 2.5f || Mathf.Abs(now.y - domeState.y) > 7f;
        if (!Application.isPlaying && !jump) return;
        painter.SetTexture("_CloudNoise", CloudNoise);
        if (jump || band == 0) { painting = s; domeState = now; }
        painter.SetVector(DirectionId, direction);
        painter.SetColor("_SunColor", sunColor);
        painter.SetFloat("_CloudCoverage", painting.clouds);
        painter.SetFloat("_Storm", painting.storm);
        painter.SetFloat("_LightningFlash", 0f);        // painted band by band: a flash would stay in the sky as a white stripe. The sky shader adds it.
        painter.SetVector("_WindOffset", new Vector4(painting.cloudDrift.x, 0f, painting.cloudDrift.y, 0f));
        int next = (front + 1) % 3, spare = (front + 2) % 3;
        if (jump)
        {
            Paint(dome[front], 0f, 1f);
            Graphics.CopyTexture(dome[front], dome[next]);
            band = 0; fade = 1f; photograph = true;
        }
        else
        {
            Paint(dome[spare], band / (float)Bands, (band + 1) / (float)Bands);
            fade = (band + 1) / (float)Bands;
            band++;
            if (band >= Bands) { photograph = true; band = 0; front = next; next = spare; fade = 0f; }
        }
        Shader.SetGlobalTexture("_LamarioCloudsA", dome[front]);
        Shader.SetGlobalTexture("_LamarioCloudsB", dome[next]);
        Shader.SetGlobalFloat("_LamarioCloudBlend", fade >= 1f && jump ? 0f : fade);
    }

    static void Paint(RenderTexture target, float from, float to)
    {
        var commands = new CommandBuffer { name = "Lamario Clouds" };
        commands.SetRenderTarget(target);
        commands.SetGlobalVector("_Band", new Vector4(from, to, 0f, 0f));
        commands.DrawProcedural(Matrix4x4.identity, painter, 0, MeshTopology.Triangles, 6);
        Graphics.ExecuteCommandBuffer(commands);
        commands.Release();
    }

    static void DrawView(Vector4 now, Vector3 direction, float strength, float moonlight, float mie, Color overcast, Color ground)
    {
        if (view != null && view.IsCreated() && Same(drawn, now) && Shader.GetGlobalTexture(SkyViewId) == view) return;
        if (viewMaterial == null)
        {
            var shader = Shader.Find("Hidden/Lamario/SkyView");
            if (shader == null) return;
            viewMaterial = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
        }
        if (view == null)
            view = new RenderTexture(256, 160, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
            {
                name = "Lamario Sky View", hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Bilinear,
                wrapModeU = TextureWrapMode.Repeat, wrapModeV = TextureWrapMode.Clamp
            };
        drawn = now;
        viewMaterial.SetVector(DirectionId, direction);
        viewMaterial.SetVector(StrengthId, Vector4.one * strength);
        viewMaterial.SetVector(MoonId, Vector4.one * (moonlight * 0.6f));
        viewMaterial.SetVector(OvercastId, overcast);
        viewMaterial.SetVector(BounceId, new Vector4(ground.r * 0.09f, ground.g * 0.10f, ground.b * 0.05f, 1f));
        viewMaterial.SetFloat(MieId, mie);
        var commands = new CommandBuffer { name = "Lamario Sky View" };
        commands.SetRenderTarget(view);
        commands.DrawProcedural(Matrix4x4.identity, viewMaterial, 0, MeshTopology.Triangles, 3);
        Graphics.ExecuteCommandBuffer(commands);
        commands.Release();
        Shader.SetGlobalTexture(SkyViewId, view);
    }
}
