using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

/// <summary>
/// Player-independent atmosphere, precipitation, ground wetness, lightning, audio, wind and ocean tide.
/// Character code can drive it with SetWeather, SetTimeOfDay and StrikeLightning without owning weather simulation.
/// </summary>
[DefaultExecutionOrder(-100)]
[DisallowMultipleComponent]
public sealed class LamarioWeatherDirector : MonoBehaviour
{
    public enum WeatherPreset { Clear, Overcast, LightRain, HeavyRain, Thunderstorm, Fog }

    [Serializable]
    struct WeatherState
    {
        public float clouds, rain, storm, fog, wind;
        public WeatherState(float clouds, float rain, float storm, float fog, float wind)
        { this.clouds = clouds; this.rain = rain; this.storm = storm; this.fog = fog; this.wind = wind; }

        public static WeatherState Lerp(WeatherState a, WeatherState b, float t)
        {
            return new WeatherState(Mathf.Lerp(a.clouds, b.clouds, t), Mathf.Lerp(a.rain, b.rain, t),
                Mathf.Lerp(a.storm, b.storm, t), Mathf.Lerp(a.fog, b.fog, t), Mathf.Lerp(a.wind, b.wind, t));
        }
    }

    [Header("Weather")]
    public WeatherPreset initialWeather = WeatherPreset.LightRain;
    public bool automaticWeather = true;
    [Min(0.1f)] public float weatherTransitionSeconds = 35f;
    [Min(30f)] public float weatherHoldMinSeconds = 90f;
    [Min(60f)] public float weatherHoldMaxSeconds = 240f;

    [Header("Day and night")]
    [Range(0f, 24f)] public float timeOfDay = 15.5f;
    public bool runDayNightCycle = true;
    [Min(120f)] public float fullDaySeconds = 21600f;     // six hours; [ and ] move the clock by hand
    public float sunAzimuthDegrees = 205f;

    [Header("Tide")]
    public bool runTides = true;
    [Range(0f, 2f)] public float tideRangeMetres = 0.65f;
    [Min(60f)] public float tideCycleSeconds = 930f;

    [Header("Sky and audio")]
    public Material skyboxMaterial;
    public Texture2D rainStreakTexture;
    public Texture2D rainSplashTexture;
    public Texture2D rainRippleTexture;
    public AudioClip rainLoop;
    public AudioClip windLoop;
    public AudioClip thunder;
    public UnityEvent onWeatherChanged = new UnityEvent();
    public UnityEvent onLightningStrike = new UnityEvent();

    public static float CurrentTideOffset { get; private set; }
    public static Vector3 CurrentWind { get; private set; }
    public WeatherPreset CurrentPreset { get; private set; }
    public float Wetness { get { return wetness; } }

    static readonly int WetnessId = Shader.PropertyToID("_LamarioWeatherWetness");
    static readonly int RainId = Shader.PropertyToID("_LamarioWeatherRain");
    static readonly int LightningFlashId = Shader.PropertyToID("_LamarioLightningFlash");
    static readonly int CloudShadowId = Shader.PropertyToID("_LamarioCloudShadow");
    static readonly int WindId = Shader.PropertyToID("_LamarioWind");
    static readonly int TideId = Shader.PropertyToID("_LamarioTideOffset");
    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int SmoothnessId = Shader.PropertyToID("_Smoothness");
    static readonly int MainTexId = Shader.PropertyToID("_MainTex");
    static readonly int LightingInfluenceId = Shader.PropertyToID("_LightingInfluence");
    static readonly int BackscatterId = Shader.PropertyToID("_Backscatter");
    static readonly int SoftParticlesId = Shader.PropertyToID("_SoftParticles");
    static readonly int NearCameraFadeId = Shader.PropertyToID("_NearCameraFade");

    struct WetTarget
    {
        public Renderer renderer;
        public int materialIndex;
        public Color color;
        public float smoothness;
        public bool hasColor, hasSmoothness;
        public MaterialPropertyBlock block;
    }

    readonly List<WetTarget> wetTargets = new List<WetTarget>(512);
    readonly List<ParticleCollisionEvent> collisionEvents = new List<ParticleCollisionEvent>(128);
    WeatherState current, from, target;
    WeatherPreset targetPreset;
    float transitionStarted, transitionDuration, nextWeatherChange;
    float wetness, appliedWetness = -1f, nextCameraSearch, nextWetTargetSearch;
    float nextLightning, lightningUntil, boltUntil, lightningFlash;
    float elapsedWeatherTime;
    Vector2 cloudDrift = new Vector2(3100f, 1700f);
    int splashBudget;
    LamarioDrips drips;
    Camera weatherCamera;
    Light sun, moon, lightningLight;
    WindZone windZone;
    Material runtimeSkybox, rainMaterial, splashMaterial, mistMaterial, rippleMaterial, lightningMaterial, previousSkybox;
    Texture2D fallbackRainTex, fallbackSplashTex, fallbackRippleTex;
    ParticleSystem rainParticles, splashParticles, mistParticles, rippleParticles;
    LineRenderer lightningBolt;
    readonly Gradient boltGradient = new Gradient();
    readonly GradientColorKey[] boltColorKeys =
    {
        new GradientColorKey(Color.white, 0f),
        new GradientColorKey(new Color(0.55f, 0.72f, 1f), 1f)
    };
    readonly GradientAlphaKey[] boltAlphaKeys = new GradientAlphaKey[2];
    AudioSource rainAudioSource, windAudioSource;
    AudioClip fallbackRain, fallbackWind, fallbackThunder;
    Vector3 strikePosition;
    bool initialized, ownsSkybox;

    static WeatherState For(WeatherPreset preset)
    {
        switch (preset)
        {
            case WeatherPreset.Overcast: return new WeatherState(0.76f, 0f, 0.12f, 0.12f, 3.2f);
            case WeatherPreset.LightRain: return new WeatherState(0.78f, 0.28f, 0.10f, 0.10f, 4.2f);
            case WeatherPreset.HeavyRain: return new WeatherState(0.94f, 0.82f, 0.42f, 0.22f, 8.0f);
            case WeatherPreset.Thunderstorm: return new WeatherState(1f, 1f, 1f, 0.30f, 13.0f);
            case WeatherPreset.Fog: return new WeatherState(0.68f, 0f, 0.06f, 1f, 1.4f);
            default: return new WeatherState(0.20f, 0f, 0f, 0f, 1.8f);
        }
    }

    void Awake()
    {
        if (initialized) return;
        initialized = true;
        CurrentPreset = initialWeather;
        targetPreset = initialWeather;
        current = For(initialWeather);
        from = target = current;
        transitionStarted = Time.time;
        transitionDuration = 0.01f;
        nextWeatherChange = Time.time + UnityEngine.Random.Range(weatherHoldMinSeconds, weatherHoldMaxSeconds);
        nextLightning = Time.time + UnityEngine.Random.Range(5f, 12f);
        elapsedWeatherTime = Time.time;

        EnsureLighting();
        EnsureSkybox();
        EnsurePrecipitation();
        // Audio is disabled project-wide for now: no rain, wind or thunder sources are created.
        EnsureWind();
        RefreshWetTargets();
        ApplyAtmosphere(0f);
    }

    void OnEnable()
    {
        CurrentTideOffset = 0f;
    }

    void OnDestroy()
    {
        if (runtimeSkybox != null && RenderSettings.skybox == runtimeSkybox)
            RenderSettings.skybox = previousSkybox != null ? previousSkybox : skyboxMaterial;
        if (ownsSkybox && runtimeSkybox != null) Destroy(runtimeSkybox);
        if (rainMaterial != null) Destroy(rainMaterial);
        if (splashMaterial != null) Destroy(splashMaterial);
        if (mistMaterial != null) Destroy(mistMaterial);
        if (rippleMaterial != null) Destroy(rippleMaterial);
        if (lightningMaterial != null) Destroy(lightningMaterial);
        if (fallbackRainTex != null) Destroy(fallbackRainTex);
        if (fallbackSplashTex != null) Destroy(fallbackSplashTex);
        if (fallbackRippleTex != null) Destroy(fallbackRippleTex);
        if (fallbackRain != null) Destroy(fallbackRain);
        if (fallbackWind != null) Destroy(fallbackWind);
        if (fallbackThunder != null) Destroy(fallbackThunder);
        if (CurrentTideOffset != 0f)
        {
            CurrentTideOffset = 0f;
            Shader.SetGlobalFloat(TideId, 0f);
        }
        Shader.SetGlobalFloat(WetnessId, 0f);
        Shader.SetGlobalFloat(RainId, 0f);
        Shader.SetGlobalFloat(LightningFlashId, 0f);
        Shader.SetGlobalFloat(CloudShadowId, 0f);
    }

    void Update()
    {
        if (!initialized) return;
        float dt = Mathf.Min(Time.deltaTime, 0.1f);
        elapsedWeatherTime += dt;
        if (runDayNightCycle && fullDaySeconds > 0f)
            timeOfDay = Mathf.Repeat(timeOfDay + dt * 24f / fullDaySeconds, 24f);

        float t = transitionDuration <= 0.01f ? 1f : Mathf.SmoothStep(0f, 1f, (Time.time - transitionStarted) / transitionDuration);
        current = WeatherState.Lerp(from, target, t);
        if (automaticWeather && Time.time >= nextWeatherChange) ChooseNextWeather();

        float wetTarget = Mathf.Clamp01(wetness + current.rain * 0.035f * dt - (0.002f + (1f - current.rain) * 0.006f) * dt);
        wetness = Mathf.MoveTowards(wetness, wetTarget, dt * 0.05f);
        CurrentWind = WindDirection() * current.wind;
        CurrentTideOffset = runTides
            ? tideRangeMetres * (Mathf.Sin(elapsedWeatherTime * Mathf.PI * 2f / Mathf.Max(tideCycleSeconds, 60f)) +
                                 0.14f * Mathf.Sin(elapsedWeatherTime * Mathf.PI * 4f / Mathf.Max(tideCycleSeconds, 60f) + 0.8f))
            : 0f;

        UpdateCameraAndRain();
        if (drips != null) drips.Tick(wetness, current.rain, dt);
        UpdateLightning(dt);
        ApplyAtmosphere(dt);
        ApplyAudio();

        if (wetness > 0.02f && wetTargets.Count == 0 || Time.time >= nextWetTargetSearch)
        {
            nextWetTargetSearch = Time.time + 45f;
            RefreshWetTargets();
        }
        ApplyWetnessToMaterials();
    }

    void LateUpdate() { splashBudget = 0; }

    public void SetWeather(WeatherPreset preset, float transitionSeconds = -1f)
    {
        if (!initialized) Awake();
        CurrentPreset = preset;
        targetPreset = preset;
        from = current;
        target = For(preset);
        transitionStarted = Time.time;
        transitionDuration = transitionSeconds < 0f ? weatherTransitionSeconds : Mathf.Max(0.01f, transitionSeconds);
        nextWeatherChange = Time.time + UnityEngine.Random.Range(weatherHoldMinSeconds, weatherHoldMaxSeconds);
        onWeatherChanged?.Invoke();
    }

    public void SetTimeOfDay(float hour)
    {
        timeOfDay = Mathf.Repeat(hour, 24f);
        ApplyAtmosphere(0f);
    }

    public void StrikeLightning()
    {
        if (!initialized) Awake();
        CreateLightningStrike();
    }

    void ChooseNextWeather()
    {
        WeatherPreset[] choices = { WeatherPreset.Clear, WeatherPreset.Overcast, WeatherPreset.LightRain,
            WeatherPreset.HeavyRain, WeatherPreset.Thunderstorm, WeatherPreset.Fog };
        WeatherPreset choice = CurrentPreset;
        for (int i = 0; i < 4 && choice == CurrentPreset; i++) choice = choices[UnityEngine.Random.Range(0, choices.Length)];
        SetWeather(choice, weatherTransitionSeconds);
    }

    void EnsureLighting()
    {
        sun = RenderSettings.sun;
        if (sun == null)
        {
            foreach (var light in FindObjectsByType<Light>())
                if (light.type == LightType.Directional) { sun = light; break; }
        }
        if (sun == null)
        {
            var go = new GameObject("Lamario Sun");
            go.transform.SetParent(transform, false);
            sun = go.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.shadows = LightShadows.Soft;
            RenderSettings.sun = sun;
        }

        var moonObject = new GameObject("Lamario Moon Light");
        moonObject.transform.SetParent(transform, false);
        moon = moonObject.AddComponent<Light>();
        moon.type = LightType.Directional;
        moon.color = new Color(0.48f, 0.60f, 0.88f);
        moon.intensity = 0.08f;
        moon.shadows = LightShadows.Soft;
        moon.enabled = false;

        var strikeObject = new GameObject("Lamario Lightning Light");
        strikeObject.transform.SetParent(transform, false);
        lightningLight = strikeObject.AddComponent<Light>();
        lightningLight.type = LightType.Point;
        lightningLight.color = new Color(0.66f, 0.78f, 1f);
        lightningLight.range = 240f;
        lightningLight.intensity = 0f;
        lightningLight.shadows = LightShadows.None;
        lightningLight.renderMode = LightRenderMode.ForcePixel;
    }

    void EnsureSkybox()
    {
        previousSkybox = RenderSettings.skybox;
        Shader shader = Shader.Find("Lamario/WeatherSky");
        if (skyboxMaterial == null && shader == null)
        {
            Debug.LogError("Lamario weather sky shader is missing; the scene skybox was left unchanged.", this);
            return;
        }
        runtimeSkybox = skyboxMaterial != null
            ? new Material(skyboxMaterial) { name = "Lamario Weather Sky (Runtime)" }
            : new Material(shader) { name = "Lamario Weather Sky (Runtime)" };
        ownsSkybox = true;
        RenderSettings.skybox = runtimeSkybox;
    }

    void EnsurePrecipitation()
    {
        EnsureWeatherTextures();

        var rainObject = new GameObject("Rain Field");
        rainObject.transform.SetParent(transform, false);
        rainParticles = rainObject.AddComponent<ParticleSystem>();
        ConfigureRain(rainParticles);
        var relay = rainObject.AddComponent<LamarioRainCollision>();
        relay.owner = this;

        var splashObject = new GameObject("Rain Splashes");
        splashObject.transform.SetParent(transform, false);
        splashParticles = splashObject.AddComponent<ParticleSystem>();
        ConfigureSplashes(splashParticles);

        var mistObject = new GameObject("Rain Mist");
        mistObject.transform.SetParent(transform, false);
        mistParticles = mistObject.AddComponent<ParticleSystem>();
        ConfigureMist(mistParticles);

        var rippleObject = new GameObject("Rain Ripples");
        rippleObject.transform.SetParent(transform, false);
        rippleParticles = rippleObject.AddComponent<ParticleSystem>();
        ConfigureRipples(rippleParticles);

        rainMaterial = CreateRainMaterial(rainStreakTexture != null ? rainStreakTexture : fallbackRainTex,
            new Color(0.84f, 0.90f, 0.98f, 0.80f), 0.90f, 0.85f, 0.35f, 0.70f);
        splashMaterial = CreateRainMaterial(rainSplashTexture != null ? rainSplashTexture : fallbackSplashTex,
            new Color(0.86f, 0.92f, 0.98f, 0.36f), 0.85f, 0.45f, 0.20f, 0.35f);
        mistMaterial = CreateRainMaterial(rainSplashTexture != null ? rainSplashTexture : fallbackSplashTex,
            new Color(0.76f, 0.83f, 0.90f, 0.08f), 0.95f, 0.30f, 1.50f, 2.20f);
        rippleMaterial = CreateRainMaterial(rainRippleTexture != null ? rainRippleTexture : fallbackRippleTex,
            new Color(0.82f, 0.90f, 0.98f, 0.28f), 0.85f, 0.40f, 0.12f, 0.30f);

        var rainRenderer = rainParticles.GetComponent<ParticleSystemRenderer>();
        rainRenderer.material = rainMaterial;
        rainRenderer.renderMode = ParticleSystemRenderMode.Stretch;
        rainRenderer.lengthScale = 0.9f;
        rainRenderer.velocityScale = 0.045f;
        rainRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

        var splashRenderer = splashParticles.GetComponent<ParticleSystemRenderer>();
        splashRenderer.material = splashMaterial;
        splashRenderer.renderMode = ParticleSystemRenderMode.Billboard;
        splashRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

        var mistRenderer = mistParticles.GetComponent<ParticleSystemRenderer>();
        mistRenderer.material = mistMaterial;
        mistRenderer.renderMode = ParticleSystemRenderMode.Billboard;
        mistRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

        var rippleRenderer = rippleParticles.GetComponent<ParticleSystemRenderer>();
        rippleRenderer.material = rippleMaterial;
        rippleRenderer.renderMode = ParticleSystemRenderMode.HorizontalBillboard;
        rippleRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

        gameObject.AddComponent<LamarioDrips>().Begin(LamarioDrips.Make(transform, rainMaterial), splashParticles, rippleParticles);
        drips = GetComponent<LamarioDrips>();

        rainParticles.Play(true);
        splashParticles.Play(true);
        mistParticles.Play(true);
        rippleParticles.Play(true);
    }

    void EnsureWeatherTextures()
    {
#if UNITY_EDITOR
        if (rainStreakTexture == null)
            rainStreakTexture = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Weather/Textures/RainStreak.png");
        if (rainSplashTexture == null)
            rainSplashTexture = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Weather/Textures/RainSplash.png");
        if (rainRippleTexture == null)
            rainRippleTexture = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Weather/Textures/RainRipple.png");
#endif
        if (rainStreakTexture == null) fallbackRainTex = CreateFallbackStreakTexture();
        if (rainSplashTexture == null) fallbackSplashTex = CreateFallbackSplashTexture();
        if (rainRippleTexture == null) fallbackRippleTex = CreateFallbackRippleTexture();
    }

    static Texture2D CreateFallbackStreakTexture()
    {
        const int w = 32, h = 128;
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, true)
        {
            name = "Lamario Fallback Rain Streak",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear
        };
        var pixels = new Color[w * h];
        for (int y = 0; y < h; y++)
        {
            float v = y / (float)(h - 1);
            float halfW = v < 0.82f ? 0.10f + 0.25f * Mathf.Pow(v / 0.82f, 1.3f) : 0.35f * Mathf.Pow(Mathf.Max(0f, (1f - v) / 0.18f), 0.55f);
            float vAlpha = v < 0.82f ? Mathf.Pow(v / 0.82f, 1.3f) : Mathf.Pow(Mathf.Max(0f, (1f - v) / 0.18f), 0.7f);
            for (int x = 0; x < w; x++)
            {
                float u = Mathf.Abs((x / (float)(w - 1)) * 2f - 1f) / Mathf.Max(halfW, 0.001f);
                if (u >= 1f) continue;
                float profile = Mathf.Pow(1f - u * u, 2.2f);
                float core = Mathf.Exp(-u * u * 5.5f) * 0.5f;
                float a = Mathf.Clamp01((profile * 0.65f + core * 0.55f) * vAlpha);
                pixels[y * w + x] = new Color(0.88f, 0.93f, 1f, a);
            }
        }
        tex.SetPixels(pixels);
        tex.Apply(true, true);
        return tex;
    }

    static Texture2D CreateFallbackSplashTexture()
    {
        const int s = 64;
        var tex = new Texture2D(s, s, TextureFormat.RGBA32, true)
        {
            name = "Lamario Fallback Rain Splash",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear
        };
        var pixels = new Color[s * s];
        for (int y = 0; y < s; y++)
        {
            float ny = (y / (float)(s - 1)) * 2f - 1f;
            for (int x = 0; x < s; x++)
            {
                float nx = (x / (float)(s - 1)) * 2f - 1f;
                float r = Mathf.Sqrt(nx * nx + ny * ny);
                if (r >= 1f) continue;
                float mist = Mathf.Exp(-r * r * 5.5f) * 0.55f;
                float ring = Mathf.Exp(-Mathf.Pow((r - 0.55f) / 0.18f, 2f)) * 0.30f;
                float a = Mathf.Clamp01((mist + ring) * (1f - r * r * r));
                pixels[y * s + x] = new Color(0.90f, 0.94f, 1f, a);
            }
        }
        tex.SetPixels(pixels);
        tex.Apply(true, true);
        return tex;
    }

    static Texture2D CreateFallbackRippleTexture()
    {
        const int s = 64;
        var tex = new Texture2D(s, s, TextureFormat.RGBA32, true)
        {
            name = "Lamario Fallback Rain Ripple",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear
        };
        var pixels = new Color[s * s];
        for (int y = 0; y < s; y++)
        {
            float ny = (y / (float)(s - 1)) * 2f - 1f;
            for (int x = 0; x < s; x++)
            {
                float nx = (x / (float)(s - 1)) * 2f - 1f;
                float r = Mathf.Sqrt(nx * nx + ny * ny);
                if (r >= 1f) continue;
                float ring = Mathf.Exp(-Mathf.Pow((r - 0.72f) / 0.10f, 2f)) * 0.85f;
                float a = Mathf.Clamp01(ring * (1f - r * r * r * r));
                pixels[y * s + x] = new Color(0.88f, 0.94f, 1f, a);
            }
        }
        tex.SetPixels(pixels);
        tex.Apply(true, true);
        return tex;
    }

    static void ConfigureRain(ParticleSystem system)
    {
        var main = system.main;
        main.playOnAwake = false;
        main.loop = true;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 7000;
        main.startLifetime = new ParticleSystem.MinMaxCurve(1.1f, 1.8f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(11.5f, 15.5f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.018f, 0.032f);
        main.startColor = new Color(0.88f, 0.92f, 0.97f, 0.72f);
        main.gravityModifier = 0.25f;
        main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;

        var emission = system.emission;
        emission.rateOverTime = 0f;
        var shape = system.shape;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.scale = new Vector3(32f, 32f, 1f);
        shape.rotation = new Vector3(90f, 0f, 0f);
        shape.position = new Vector3(0f, 16f, 0f);

        var velocity = system.velocityOverLifetime;
        velocity.enabled = true;
        velocity.space = ParticleSystemSimulationSpace.World;
        velocity.x = 0f;
        velocity.z = 0f;

        var collision = system.collision;
        collision.enabled = true;
        collision.type = ParticleSystemCollisionType.World;
        collision.mode = ParticleSystemCollisionMode.Collision3D;
        collision.quality = ParticleSystemCollisionQuality.Low;
        collision.collidesWith = ~0;
        collision.maxCollisionShapes = 24;
        collision.sendCollisionMessages = true;
        collision.bounce = 0f;
        collision.dampen = 0f;
        collision.lifetimeLoss = 1f;
        collision.radiusScale = 0.02f;
        collision.enableDynamicColliders = false;
    }

    static void ConfigureSplashes(ParticleSystem system)
    {
        var main = system.main;
        main.playOnAwake = false;
        main.loop = true;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 1800;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.14f, 0.28f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.35f, 1.35f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.06f, 0.14f);
        main.startColor = new Color(0.84f, 0.90f, 0.97f, 0.45f);
        main.gravityModifier = 0.95f;
        var emission = system.emission;
        emission.rateOverTime = 0f;
        var shape = system.shape;
        shape.enabled = false;

        var sizeOverLife = system.sizeOverLifetime;
        sizeOverLife.enabled = true;
        sizeOverLife.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.45f, 1f, 1.25f));

        var colorOverLife = system.colorOverLifetime;
        colorOverLife.enabled = true;
        var grad = new Gradient();
        grad.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0.85f, 0f), new GradientAlphaKey(0f, 1f) }
        );
        colorOverLife.color = grad;
    }

    static void ConfigureMist(ParticleSystem system)
    {
        var main = system.main;
        main.playOnAwake = false;
        main.loop = true;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 160;
        main.startLifetime = new ParticleSystem.MinMaxCurve(2.2f, 3.8f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.4f, 1.2f);
        main.startSize = new ParticleSystem.MinMaxCurve(4.5f, 9.0f);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.startColor = new Color(0.78f, 0.84f, 0.90f, 0.18f);
        main.gravityModifier = 0.02f;
        main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;

        var emission = system.emission;
        emission.rateOverTime = 0f;
        var shape = system.shape;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.scale = new Vector3(44f, 44f, 1f);
        shape.rotation = new Vector3(90f, 0f, 0f);
        shape.position = new Vector3(0f, 6f, 0f);

        var velocity = system.velocityOverLifetime;
        velocity.enabled = true;
        velocity.space = ParticleSystemSimulationSpace.World;

        var colorOverLife = system.colorOverLifetime;
        colorOverLife.enabled = true;
        var grad = new Gradient();
        grad.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.3f), new GradientAlphaKey(0f, 1f) }
        );
        colorOverLife.color = grad;
    }

    static void ConfigureRipples(ParticleSystem system)
    {
        var main = system.main;
        main.playOnAwake = false;
        main.loop = true;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 900;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.28f, 0.48f);
        main.startSpeed = 0f;
        main.startSize = new ParticleSystem.MinMaxCurve(0.16f, 0.30f);
        main.startColor = new Color(0.84f, 0.91f, 0.98f, 0.42f);
        main.gravityModifier = 0f;

        var emission = system.emission;
        emission.rateOverTime = 0f;
        var shape = system.shape;
        shape.enabled = false;

        var sizeOverLife = system.sizeOverLifetime;
        sizeOverLife.enabled = true;
        sizeOverLife.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.25f, 1f, 1.35f));

        var colorOverLife = system.colorOverLifetime;
        colorOverLife.enabled = true;
        var grad = new Gradient();
        grad.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0.8f, 0f), new GradientAlphaKey(0f, 1f) }
        );
        colorOverLife.color = grad;
    }

    Material CreateRainMaterial(Texture2D texture, Color tint, float lightingInfluence, float backscatter, float softParticles, float nearFade)
    {
        Shader shader = Shader.Find("Lamario/RainParticle");
        if (shader == null) shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (shader == null) shader = Shader.Find("Particles/Standard Unlit");
        if (shader == null) return null;
        var material = new Material(shader) { name = "Lamario Weather Particles (Runtime)" };
        if (texture != null && material.HasProperty(MainTexId)) material.SetTexture(MainTexId, texture);
        if (material.HasProperty(BaseColorId)) material.SetColor(BaseColorId, tint);
        if (material.HasProperty(LightingInfluenceId)) material.SetFloat(LightingInfluenceId, lightingInfluence);
        if (material.HasProperty(BackscatterId)) material.SetFloat(BackscatterId, backscatter);
        if (material.HasProperty(SoftParticlesId)) material.SetFloat(SoftParticlesId, softParticles);
        if (material.HasProperty(NearCameraFadeId)) material.SetFloat(NearCameraFadeId, nearFade);
        if (material.HasProperty("_Surface")) material.SetFloat("_Surface", 1f);
        material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent + 10;
        return material;
    }

    void EnsureAudio()
    {
        rainAudioSource = gameObject.AddComponent<AudioSource>();
        rainAudioSource.loop = true;
        rainAudioSource.playOnAwake = false;
        rainAudioSource.spatialBlend = 0f;
        rainAudioSource.volume = 0f;
        rainAudioSource.clip = rainLoop != null ? rainLoop : (fallbackRain = CreateNoiseLoop("Lamario Rain Bed", true));
        rainAudioSource.Play();

        windAudioSource = gameObject.AddComponent<AudioSource>();
        windAudioSource.loop = true;
        windAudioSource.playOnAwake = false;
        windAudioSource.spatialBlend = 0f;
        windAudioSource.volume = 0f;
        windAudioSource.clip = windLoop != null ? windLoop : (fallbackWind = CreateNoiseLoop("Lamario Wind Bed", false));
        windAudioSource.Play();

        if (thunder == null) fallbackThunder = CreateThunder();
    }

    static AudioClip CreateNoiseLoop(string name, bool rain)
    {
        const int sampleRate = 22050;
        const int sampleCount = sampleRate * 4;
        var samples = new float[sampleCount];
        var random = new System.Random(rain ? 4127 : 9011);
        float low = 0f;
        for (int i = 0; i < samples.Length; i++)
        {
            float noise = (float)(random.NextDouble() * 2.0 - 1.0);
            low += (noise - low) * (rain ? 0.065f : 0.0035f);
            float value = rain ? noise * 0.30f + (noise - low) * 0.38f : low * 1.15f;
            if (rain && random.NextDouble() < 0.0016) value += (float)(random.NextDouble() * 0.65);
            samples[i] = Mathf.Clamp(value, -0.9f, 0.9f);
        }
        const int crossfade = 512;
        for (int i = 0; i < crossfade; i++)
        {
            float t = i / (float)crossfade;
            float blend = Mathf.Lerp(samples[sampleCount - crossfade + i], samples[i], t);
            samples[i] = blend;
            samples[sampleCount - crossfade + i] = blend;
        }
        var clip = AudioClip.Create(name, sampleCount, 1, sampleRate, false);
        clip.SetData(samples, 0);
        return clip;
    }

    static AudioClip CreateThunder()
    {
        const int rate = 22050;
        const int length = rate * 6;
        var data = new float[length];
        var random = new System.Random(27531);
        float low = 0f, mid = 0f;
        for (int i = 0; i < length; i++)
        {
            float t = i / (float)rate;
            float noise = (float)(random.NextDouble() * 2.0 - 1.0);
            low += (noise - low) * 0.0027f;
            mid += (noise - mid) * 0.046f;
            float crack = noise - mid;
            float envelope = Mathf.Exp(-t * 0.62f) * (0.52f + 0.48f * Mathf.Exp(-Mathf.Abs(t - 0.32f) * 7f));
            float roll = 0.62f * low + 0.30f * mid + 0.08f * crack * Mathf.Exp(-t * 8f);
            data[i] = Mathf.Clamp(roll * envelope * 2.2f, -0.92f, 0.92f);
        }
        var clip = AudioClip.Create("Lamario Procedural Thunder", length, 1, rate, false);
        clip.SetData(data, 0);
        return clip;
    }

    void EnsureWind()
    {
        windZone = FindAnyObjectByType<WindZone>();
        if (windZone == null)
        {
            var go = new GameObject("Lamario Weather Wind");
            go.transform.SetParent(transform, false);
            windZone = go.AddComponent<WindZone>();
        }
        windZone.mode = WindZoneMode.Directional;
        windZone.windMain = 1.8f;
        windZone.windTurbulence = 0.35f;
        windZone.windPulseMagnitude = 0.25f;
        windZone.windPulseFrequency = 0.10f;
    }

    void EnsureLightningBolt()
    {
        if (lightningBolt != null) return;
        var go = new GameObject("Lamario Lightning Bolt");
        go.transform.SetParent(transform, false);
        lightningBolt = go.AddComponent<LineRenderer>();
        lightningBolt.useWorldSpace = true;
        lightningBolt.alignment = LineAlignment.View;
        lightningBolt.positionCount = 0;
        lightningBolt.widthMultiplier = 0.35f;
        lightningBolt.numCapVertices = 2;
        lightningBolt.numCornerVertices = 2;
        lightningBolt.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        if (lightningMaterial == null)
        {
            Shader s = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (s == null) s = Shader.Find("Particles/Standard Unlit");
            if (s != null)
            {
                lightningMaterial = new Material(s) { name = "Lamario Lightning Bolt (Runtime)" };
                if (lightningMaterial.HasProperty(BaseColorId)) lightningMaterial.SetColor(BaseColorId, new Color(0.85f, 0.92f, 1f, 1f));
                if (lightningMaterial.HasProperty("_Surface")) lightningMaterial.SetFloat("_Surface", 1f);
                lightningMaterial.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent + 15;
            }
        }
        if (lightningMaterial != null) lightningBolt.material = lightningMaterial;
        lightningBolt.enabled = false;
    }

    void UpdateCameraAndRain()
    {
        if (Time.time >= nextCameraSearch || weatherCamera == null)
        {
            nextCameraSearch = Time.time + 1f;
            weatherCamera = Camera.main;
        }
        if (weatherCamera == null || rainParticles == null) return;
        Vector3 cameraPosition = weatherCamera.transform.position;
        rainParticles.transform.position = cameraPosition;
        if (splashParticles != null && Vector3.SqrMagnitude(splashParticles.transform.position - cameraPosition) > 64f)
            splashParticles.transform.position = cameraPosition;
        if (rippleParticles != null && Vector3.SqrMagnitude(rippleParticles.transform.position - cameraPosition) > 64f)
            rippleParticles.transform.position = cameraPosition;
        var emission = rainParticles.emission;
        emission.rateOverTime = current.rain * 4200f;
        var velocity = rainParticles.velocityOverLifetime;
        Vector3 wind = CurrentWind;
        velocity.x = wind.x * 0.42f;
        velocity.z = wind.z * 0.42f;

        if (mistParticles != null)
        {
            mistParticles.transform.position = cameraPosition;
            var mistEmission = mistParticles.emission;
            mistEmission.rateOverTime = Mathf.Max(0f, current.rain - 0.35f) * 32f;
            var mistVel = mistParticles.velocityOverLifetime;
            mistVel.x = wind.x * 0.35f;
            mistVel.z = wind.z * 0.35f;
        }
    }

    void ApplyAtmosphere(float dt)
    {
        float flash = 0f;
        if (Time.time < lightningUntil)
        {
            // A real strike flickers: a sharp first flash, a bright return stroke a moment later, then a dim afterglow.
            float age = 0.45f - (lightningUntil - Time.time);
            flash = Mathf.Max(Mathf.Exp(-age * 16f), 0.85f * Mathf.Exp(-Mathf.Abs(age - 0.14f) * 32f), 0.18f * Mathf.Exp(-age * 5f));
        }
        if (lightningBolt != null)
        {
            float boltAlpha = Time.time < boltUntil ? Mathf.Clamp01((boltUntil - Time.time) / 0.16f) : 0f;
            lightningBolt.enabled = boltAlpha > 0f;
            if (lightningBolt.enabled)
            {
                boltAlphaKeys[0] = new GradientAlphaKey(boltAlpha, 0f);
                boltAlphaKeys[1] = new GradientAlphaKey(0f, 1f);
                boltGradient.SetKeys(boltColorKeys, boltAlphaKeys);
                lightningBolt.colorGradient = boltGradient;
            }
        }
        if (lightningLight != null)
        {
            lightningLight.transform.position = strikePosition;
            lightningLight.intensity = flash * 14f;
        }

        Shader.SetGlobalFloat(WetnessId, wetness);
        Shader.SetGlobalFloat(RainId, current.rain);
        Shader.SetGlobalFloat(LightningFlashId, flash);
        Shader.SetGlobalFloat(CloudShadowId, current.clouds * (0.20f + current.storm * 0.28f));
        Shader.SetGlobalFloat(TideId, CurrentTideOffset);
        if (windZone != null)
        {
            windZone.transform.rotation = Quaternion.LookRotation(WindDirection(), Vector3.up);
            windZone.windMain = current.wind;
            windZone.windTurbulence = 0.25f + current.storm * 1.6f;
            windZone.windPulseMagnitude = 0.18f + current.storm * 0.75f;
            windZone.windPulseFrequency = 0.10f + current.storm * 0.32f;
        }
        Vector3 blow = WindDirection();
        // Clouds travel with the wind aloft, which is several times faster than at the ground.
        cloudDrift -= new Vector2(blow.x, blow.z) * (4f + current.wind * 2.2f) * dt;
        Shader.SetGlobalVector(WindId, new Vector4(blow.x, blow.z, Mathf.Clamp01(current.wind / 14f), 3f + current.wind * 0.9f));
        LamarioSky.Apply(new LamarioSky.State
        {
            hour = timeOfDay, azimuth = sunAzimuthDegrees - 205f, clouds = current.clouds, storm = current.storm,
            fog = current.fog, rain = current.rain, flash = flash, cloudDrift = cloudDrift
        }, sun, moon, runtimeSkybox);
    }

    void ApplyAudio()
    {
        if (rainAudioSource != null) rainAudioSource.volume = Mathf.Clamp01(current.rain * 0.52f);
        if (windAudioSource != null) windAudioSource.volume = Mathf.Clamp01(current.wind / 14f * 0.30f);
    }

    void UpdateLightning(float dt)
    {
        if (current.storm < 0.4f) return;
        if (Time.time >= nextLightning)
        {
            float interval = Mathf.Lerp(23f, 8f, current.storm);
            nextLightning = Time.time + UnityEngine.Random.Range(interval * 0.55f, interval * 1.6f);
            CreateLightningStrike();
        }
    }

    void CreateLightningStrike()
    {
        if (weatherCamera == null) weatherCamera = Camera.main;
        Vector3 around = weatherCamera != null ? weatherCamera.transform.position : transform.position;
        float x = around.x + UnityEngine.Random.Range(-145f, 145f);
        float z = around.z + UnityEngine.Random.Range(-145f, 145f);
        float ground = HillTerrain.HeightAt(x, z);
        Vector3 end = new Vector3(x, ground, z);
        if (Physics.Raycast(new Vector3(x, ground + 500f, z), Vector3.down, out RaycastHit hit, 900f, ~0, QueryTriggerInteraction.Ignore))
            end = hit.point;
        strikePosition = end;
        lightningUntil = Time.time + 0.45f;
        boltUntil = Time.time + 0.22f;
        if (lightningBolt == null) EnsureLightningBolt();
        if (lightningBolt != null)
        {
            const int points = 32;
            var path = new Vector3[points];
            Vector3 start = end + Vector3.up * UnityEngine.Random.Range(75f, 145f);
            Vector2 drift = UnityEngine.Random.insideUnitCircle * 7f;
            for (int i = 0; i < points; i++)
            {
                float t = i / (float)(points - 1);
                Vector2 jitter = i == 0 || i == points - 1 ? Vector2.zero : UnityEngine.Random.insideUnitCircle * (1.5f + t * 3.5f);
                Vector2 offset = drift * t + jitter;
                path[i] = Vector3.Lerp(start, end, t) + new Vector3(offset.x, 0f, offset.y);
            }
            lightningBolt.positionCount = points;
            lightningBolt.SetPositions(path);
        }
        if (lightningLight != null) lightningLight.transform.position = end;
        onLightningStrike?.Invoke();
        // Thunder removed: no audio is played.
    }

    IEnumerator PlayThunderAfter(AudioClip clip, Vector3 position, float delay, float volume)
    {
        if (delay > 0f) yield return new WaitForSeconds(delay);
        if (clip != null) AudioSource.PlayClipAtPoint(clip, position, volume);
    }

    void RefreshWetTargets()
    {
        wetTargets.Clear();
        foreach (Renderer renderer in FindObjectsByType<Renderer>())
        {
            if (renderer == null || !renderer.enabled || renderer.gameObject == gameObject) continue;
            if (renderer is ParticleSystemRenderer || renderer is LineRenderer) continue;
            var materials = renderer.sharedMaterials;
            for (int i = 0; i < materials.Length; i++)
            {
                var material = materials[i];
                if (material == null) continue;
                // Custom Lamario shaders read _LamarioWeatherWetness globally; attaching a MaterialPropertyBlock
                // to them is redundant and breaks SRP Batcher batching.
                if (material.shader != null && material.shader.name.StartsWith("Lamario/", StringComparison.Ordinal)) continue;
                bool hasColor = material.HasProperty(BaseColorId);
                bool hasSmoothness = material.HasProperty(SmoothnessId);
                if (!hasColor && !hasSmoothness) continue;
                wetTargets.Add(new WetTarget
                {
                    renderer = renderer,
                    materialIndex = i,
                    color = hasColor ? material.GetColor(BaseColorId) : Color.white,
                    smoothness = hasSmoothness ? material.GetFloat(SmoothnessId) : 0f,
                    hasColor = hasColor,
                    hasSmoothness = hasSmoothness,
                    block = new MaterialPropertyBlock()
                });
            }
        }
        appliedWetness = -1f;
    }

    void ApplyWetnessToMaterials()
    {
        if (Mathf.Abs(appliedWetness - wetness) < 0.03f) return;
        appliedWetness = wetness;
        bool clearBlock = wetness < 0.01f;
        for (int i = 0; i < wetTargets.Count; i++)
        {
            var target = wetTargets[i];
            if (target.renderer == null) continue;
            if (clearBlock)
            {
                // Clearing the property block when dry restores SRP Batcher batching.
                target.renderer.SetPropertyBlock(null, target.materialIndex);
                continue;
            }
            target.renderer.GetPropertyBlock(target.block, target.materialIndex);
            if (target.hasColor)
            {
                Color c = target.color;
                float darken = 1f - wetness * 0.13f;
                c.r *= darken; c.g *= darken; c.b *= darken;
                target.block.SetColor(BaseColorId, c);
            }
            if (target.hasSmoothness)
                target.block.SetFloat(SmoothnessId, Mathf.Lerp(target.smoothness, Mathf.Max(target.smoothness, 0.64f), wetness));
            target.renderer.SetPropertyBlock(target.block, target.materialIndex);
        }
    }

    public void HandleRainCollision(ParticleSystem source, GameObject other)
    {
        if (splashParticles == null || source == null || other == null || splashBudget >= 90) return;
        collisionEvents.Clear();
        int count = source.GetCollisionEvents(other, collisionEvents);
        for (int i = 0; i < count && splashBudget < 90; i++)
        {
            var hit = collisionEvents[i];
            var emit = new ParticleSystem.EmitParams
            {
                position = hit.intersection + hit.normal * 0.02f,
                velocity = hit.normal * UnityEngine.Random.Range(0.4f, 1.35f) + CurrentWind * 0.06f,
                startLifetime = UnityEngine.Random.Range(0.14f, 0.26f),
                startSize = UnityEngine.Random.Range(0.06f, 0.14f),
                startColor = new Color(0.84f, 0.90f, 0.97f, 0.45f)
            };
            splashParticles.Emit(emit, 1);

            if (rippleParticles != null && (wetness > 0.15f || Waterways.Edge(hit.intersection.x, hit.intersection.z) <= 0.1f) && hit.normal.y > 0.85f)
            {
                var rippleEmit = new ParticleSystem.EmitParams
                {
                    position = hit.intersection + Vector3.up * 0.025f,
                    velocity = Vector3.zero,
                    startLifetime = UnityEngine.Random.Range(0.26f, 0.42f),
                    startSize = UnityEngine.Random.Range(0.16f, 0.28f),
                    startColor = new Color(0.84f, 0.91f, 0.98f, 0.36f)
                };
                rippleParticles.Emit(rippleEmit, 1);
            }

            splashBudget++;

            if (Waterways.Edge(hit.intersection.x, hit.intersection.z) <= 0f &&
                Waterways.Surface(hit.intersection.x, hit.intersection.z, out float level, out _, out _))
                PhysicsInteractionField.ReportWaterImpact(new Vector3(hit.intersection.x, level, hit.intersection.z), 0.12f);
        }
    }

    Vector3 WindDirection()
    {
        float angle = (sunAzimuthDegrees + 72f) * Mathf.Deg2Rad;
        return new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)).normalized;
    }
}

[DisallowMultipleComponent]
public sealed class LamarioRainCollision : MonoBehaviour
{
    [NonSerialized] public LamarioWeatherDirector owner;
    ParticleSystem system;

    void Awake() { system = GetComponent<ParticleSystem>(); }
    void OnParticleCollision(GameObject other)
    {
        if (owner != null) owner.HandleRainCollision(system, other);
    }
}
