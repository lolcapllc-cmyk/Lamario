using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// Quick first-person walker for testing weather and physics. It spawns itself when you press Play
/// (no scene setup), moves the existing Main Camera onto itself, and needs no assets.
/// WASD move, mouse look, Shift run, Space jump, Esc release mouse, H help and frame rate.
/// 1-6 weather, [ and ] time of day, L lightning. F1-F5 switch parts of the scene on and off to see what they cost.
/// Delete this file to remove the player.
/// </summary>
[DisallowMultipleComponent]
public sealed class SimplePlayer : MonoBehaviour
{
    const float EyeHeight = 1.68f;
    const float WalkSpeed = 1.9f;       // a brisk human walk; Shift runs
    const float SprintSpeed = 5.6f;
    const float JumpHeight = 0.55f;
    const float Acceleration = 11f;     // how fast feet change speed on the ground (m/s2)
    static readonly Vector3 SpawnXZ = new Vector3(-18f, 0f, -11f);
    static readonly Vector3 SpawnLook = new Vector3(8f, 0f, 0f);

    struct Inputs
    {
        public Vector2 move, look;
        public bool jump, sprint, click, escape, lightning;
        public int preset;   // 1..6, 0 = none
        public int toggle;   // 1..5 = F1..F5, 0 = none
        public bool help;
        public float hour;   // -1 or 1 while [ or ] is held
    }

    CharacterController controller;
    PhysicsContactSource contactSource;
    Camera cam;
    LamarioWeatherDirector weather;
    GameObject grassObject, plantsObject, farForestObject, hillScatterObject;
    Light sun;
    GUIStyle hudStyle;
    float pitch, verticalVelocity, nextWeatherSearch, fps = 60f;
    bool placed, help;
    Vector3 walking;     // horizontal velocity

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Spawn()
    {
        if (FindAnyObjectByType<SimplePlayer>() != null) return;
        var go = new GameObject("Player");
        go.transform.position = new Vector3(SpawnXZ.x, 1f, SpawnXZ.z);   // set before the CharacterController exists
        var cc = go.AddComponent<CharacterController>();
        cc.height = 1.8f;
        cc.radius = 0.35f;
        cc.center = new Vector3(0f, 0.9f, 0f);
        cc.stepOffset = 0.4f;
        cc.slopeLimit = 45f;
        cc.skinWidth = 0.04f;
        cc.minMoveDistance = 0f;   // the default ignores steps under 1 mm: at high frame rates you could not walk at all
        go.AddComponent<PhysicsContactSource>();   // lets the player trample plants, push logs and rocks, and splash water
        go.AddComponent<SimplePlayer>();
    }

    void Awake()
    {
        controller = GetComponent<CharacterController>();
        contactSource = GetComponent<PhysicsContactSource>();
        cam = Camera.main;
        if (cam == null)
        {
            var camObject = new GameObject("Main Camera");
            camObject.tag = "MainCamera";
            cam = camObject.AddComponent<Camera>();
            cam.farClipPlane = 1500f;
        }
        cam.transform.SetParent(transform, false);
        cam.farClipPlane = Mathf.Max(cam.farClipPlane, 6000f);   // the map is huge: nothing may be clipped before the horizon
        cam.transform.localPosition = new Vector3(0f, EyeHeight, 0f);
        cam.transform.localRotation = Quaternion.identity;
        transform.rotation = Quaternion.LookRotation(SpawnLook - SpawnXZ, Vector3.up);
    }

    void Start()
    {
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;
        grassObject = GameObject.Find("GrassField");
        plantsObject = GameObject.Find("Plants");
        farForestObject = GameObject.Find("FarForest");
        hillScatterObject = GameObject.Find("HillScatter");
        sun = RenderSettings.sun;
        Time.maximumDeltaTime = 0.05f;   // at most about 2 physics catch-up steps per frame, so one slow frame cannot snowball
        PlaceOnGround();
    }

    // Done in Start so that all scene colliders exist. The controller is switched off while teleporting.
    void PlaceOnGround()
    {
        float y = 0.3f;
        if (Physics.Raycast(new Vector3(SpawnXZ.x, 400f, SpawnXZ.z), Vector3.down, out RaycastHit hit, 900f, ~0, QueryTriggerInteraction.Ignore))
            y = hit.point.y + 0.3f;
        Teleport(new Vector3(SpawnXZ.x, y, SpawnXZ.z));
        placed = true;
    }

    void Teleport(Vector3 position)
    {
        controller.enabled = false;
        transform.position = position;
        controller.enabled = true;
        verticalVelocity = 0f;
    }

    void OnDestroy()
    {
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }

    static Inputs Read()
    {
        var i = new Inputs();
#if ENABLE_INPUT_SYSTEM
        var k = Keyboard.current;
        var m = Mouse.current;
        if (k != null)
        {
            i.move.x = (k.dKey.isPressed ? 1f : 0f) - (k.aKey.isPressed ? 1f : 0f);
            i.move.y = (k.wKey.isPressed ? 1f : 0f) - (k.sKey.isPressed ? 1f : 0f);
            i.jump = k.spaceKey.wasPressedThisFrame;
            i.sprint = k.leftShiftKey.isPressed;
            i.escape = k.escapeKey.wasPressedThisFrame;
            i.lightning = k.lKey.wasPressedThisFrame;
            i.help = k.hKey.wasPressedThisFrame;
            i.hour = (k.rightBracketKey.isPressed ? 1f : 0f) - (k.leftBracketKey.isPressed ? 1f : 0f);
            if (k.digit1Key.wasPressedThisFrame) i.preset = 1;
            else if (k.digit2Key.wasPressedThisFrame) i.preset = 2;
            else if (k.digit3Key.wasPressedThisFrame) i.preset = 3;
            else if (k.digit4Key.wasPressedThisFrame) i.preset = 4;
            else if (k.digit5Key.wasPressedThisFrame) i.preset = 5;
            else if (k.digit6Key.wasPressedThisFrame) i.preset = 6;
            if (k.f1Key.wasPressedThisFrame) i.toggle = 1;
            else if (k.f2Key.wasPressedThisFrame) i.toggle = 2;
            else if (k.f3Key.wasPressedThisFrame) i.toggle = 3;
            else if (k.f4Key.wasPressedThisFrame) i.toggle = 4;
            else if (k.f5Key.wasPressedThisFrame) i.toggle = 5;
        }
        if (m != null)
        {
            i.look = m.delta.ReadValue() * 0.1f;
            i.click = m.leftButton.wasPressedThisFrame;
        }
#elif ENABLE_LEGACY_INPUT_MANAGER
        i.move.x = (Input.GetKey(KeyCode.D) ? 1f : 0f) - (Input.GetKey(KeyCode.A) ? 1f : 0f);
        i.move.y = (Input.GetKey(KeyCode.W) ? 1f : 0f) - (Input.GetKey(KeyCode.S) ? 1f : 0f);
        i.jump = Input.GetKeyDown(KeyCode.Space);
        i.sprint = Input.GetKey(KeyCode.LeftShift);
        i.escape = Input.GetKeyDown(KeyCode.Escape);
        i.lightning = Input.GetKeyDown(KeyCode.L);
        i.help = Input.GetKeyDown(KeyCode.H);
        i.hour = (Input.GetKey(KeyCode.RightBracket) ? 1f : 0f) - (Input.GetKey(KeyCode.LeftBracket) ? 1f : 0f);
        i.click = Input.GetMouseButtonDown(0);
        i.look = new Vector2(Input.GetAxisRaw("Mouse X"), Input.GetAxisRaw("Mouse Y")) * 2f;
        if (Input.GetKeyDown(KeyCode.Alpha1)) i.preset = 1;
        else if (Input.GetKeyDown(KeyCode.Alpha2)) i.preset = 2;
        else if (Input.GetKeyDown(KeyCode.Alpha3)) i.preset = 3;
        else if (Input.GetKeyDown(KeyCode.Alpha4)) i.preset = 4;
        else if (Input.GetKeyDown(KeyCode.Alpha5)) i.preset = 5;
        else if (Input.GetKeyDown(KeyCode.Alpha6)) i.preset = 6;
        if (Input.GetKeyDown(KeyCode.F1)) i.toggle = 1;
        else if (Input.GetKeyDown(KeyCode.F2)) i.toggle = 2;
        else if (Input.GetKeyDown(KeyCode.F3)) i.toggle = 3;
        else if (Input.GetKeyDown(KeyCode.F4)) i.toggle = 4;
        else if (Input.GetKeyDown(KeyCode.F5)) i.toggle = 5;
#endif
        return i;
    }

    void Update()
    {
        fps = Mathf.Lerp(fps, 1f / Mathf.Max(Time.unscaledDeltaTime, 0.0001f), 0.05f);
        if (!placed) return;
        var input = Read();
        float dt = Mathf.Min(Time.deltaTime, 0.05f);

        if (input.help) help = !help;

        if (input.escape)
        {
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }
        else if (input.click && Cursor.lockState != CursorLockMode.Locked)
        {
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

        if (Cursor.lockState == CursorLockMode.Locked)
        {
            transform.Rotate(0f, input.look.x, 0f, Space.Self);
            pitch = Mathf.Clamp(pitch - input.look.y, -85f, 85f);
        }

        Vector3 direction = transform.right * input.move.x + transform.forward * input.move.y;
        if (direction.sqrMagnitude > 1f) direction.Normalize();
        float speed = input.sprint ? SprintSpeed : WalkSpeed;
        float submersion = contactSource != null ? contactSource.WaterSubmersion : 0f;
        bool inDeepWater = submersion > 0.35f;

        float gravity = Physics.gravity.y;
        if (inDeepWater)
        {
            speed *= Mathf.Lerp(1f, 0.5f, submersion);
            // A body is almost exactly as dense as water: it hangs with the head out and sinks only slowly.
            verticalVelocity += gravity * (1f - submersion * 1.2f) * dt;
            verticalVelocity *= Mathf.Exp(-3.4f * dt);
            if (input.jump || (Keyboard.current != null && Keyboard.current.spaceKey.isPressed))
                verticalVelocity = Mathf.Lerp(verticalVelocity, 1.3f, 1f - Mathf.Exp(-4f * dt));
        }
        else
        {
            if (submersion > 0.05f) speed *= Mathf.Lerp(1f, 0.6f, submersion);
            if (controller.isGrounded)
            {
                if (verticalVelocity < 0f) verticalVelocity = -2f;
                if (input.jump) verticalVelocity = Mathf.Sqrt(JumpHeight * -2f * gravity);
            }
            verticalVelocity += gravity * dt;
        }

        // Feet have to push off: speed builds up and dies away, and in the air there is nothing to push against.
        float grip = controller.isGrounded ? Acceleration : inDeepWater ? 3f : 1.2f;
        walking = Vector3.MoveTowards(walking, direction * speed, grip * dt);
        Vector3 currentDrift = contactSource != null && submersion > 0.05f
            ? new Vector3(contactSource.WaterFlow.x, 0f, contactSource.WaterFlow.y) * Mathf.Clamp01(submersion * 1.3f)
            : Vector3.zero;
        var before = transform.position;
        controller.Move((walking + currentDrift + Vector3.up * verticalVelocity) * dt);
        // Walking into something stops you; it does not store the speed up.
        if (dt > 0f && (controller.collisionFlags & CollisionFlags.Sides) != 0)
        {
            var real = (transform.position - before) / dt - currentDrift; real.y = 0f;
            if (real.sqrMagnitude < walking.sqrMagnitude * 0.6f) walking = Vector3.Lerp(walking, real, 0.5f);
        }

        if (transform.position.y < -150f)   // fell through something: back to the start
            PlaceOnGround();

        HandleWeatherKeys(input);
        HandleToggles(input);
    }

    void LateUpdate()
    {
        if (cam == null) return;
        // Set every frame so nothing else (for example the preview window) can pull the camera away.
        cam.transform.localPosition = new Vector3(0f, EyeHeight, 0f);
        cam.transform.localRotation = Quaternion.Euler(pitch, 0f, 0f);
    }

    void HandleWeatherKeys(Inputs input)
    {
        if (weather == null && Time.time >= nextWeatherSearch)
        {
            nextWeatherSearch = Time.time + 1f;
            weather = FindAnyObjectByType<LamarioWeatherDirector>();
        }
        if (weather == null) return;
        if (input.preset >= 1 && input.preset <= 6)
        {
            weather.automaticWeather = false;
            weather.SetWeather((LamarioWeatherDirector.WeatherPreset)(input.preset - 1), 2f);
        }
        if (input.lightning) weather.StrikeLightning();
        if (input.hour != 0f) weather.SetTimeOfDay(weather.timeOfDay + input.hour * Time.unscaledDeltaTime * 1.5f);
    }

    static void Flip(GameObject target)
    {
        if (target != null) target.SetActive(!target.activeSelf);
    }

    static string State(GameObject target)
    {
        return target == null ? "n/a" : (target.activeSelf ? "on" : "OFF");
    }

    void HandleToggles(Inputs input)
    {
        switch (input.toggle)
        {
            case 1: Flip(grassObject); break;
            case 2:
                if (sun != null) sun.shadows = sun.shadows == LightShadows.None ? LightShadows.Soft : LightShadows.None;
                break;
            case 3: Flip(plantsObject); break;
            case 4: Flip(farForestObject); break;
            case 5: Flip(hillScatterObject); break;
        }
    }

    void OnGUI()
    {
        if (hudStyle == null)
        {
            hudStyle = new GUIStyle(GUI.skin.label) { fontSize = 14 };
            hudStyle.normal.textColor = Color.white;
        }
        if (!help)
        {
            if (Time.timeSinceLevelLoad < 8f) GUI.Label(new Rect(18f, 14f, 390f, 24f), "H  help", hudStyle);
            return;
        }
        GUI.Box(new Rect(10f, 10f, 420f, 190f), GUIContent.none);
        string current = weather != null ? weather.CurrentPreset + "  " + Mathf.FloorToInt(weather.timeOfDay).ToString("00") + ":" + Mathf.FloorToInt(weather.timeOfDay % 1f * 60f).ToString("00") : "no weather rig";
        string shadows = sun == null ? "n/a" : (sun.shadows == LightShadows.None ? "OFF" : "on");
        GUI.Label(new Rect(18f, 14f, 410f, 184f),
            "FPS " + Mathf.RoundToInt(fps) + "      " + current + "\n" +
            "WASD walk   Mouse look   Shift run   Space jump\n" +
            "1 Clear  2 Overcast  3 LightRain  4 HeavyRain\n" +
            "5 Thunderstorm  6 Fog   [ ] time of day   L lightning\n" +
            "Esc free mouse   H hide this\n" +
            "F1 grass " + State(grassObject) + "   F2 shadows " + shadows + "   F3 plants " + State(plantsObject) + "\n" +
            "F4 forest " + State(farForestObject) + "   F5 woodland floor " + State(hillScatterObject), hudStyle);
    }
}
