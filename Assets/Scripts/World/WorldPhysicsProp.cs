using System.Collections.Generic;
using UnityEngine;

public enum EnvironmentalPropKind
{
    WoodLog,
    LooseRock,
    Debris,
    Static
}

/// <summary>Physical response for movable environmental models.</summary>
[DisallowMultipleComponent]
public sealed class WorldPhysicsProp : MonoBehaviour
{
    public EnvironmentalPropKind kind = EnvironmentalPropKind.WoodLog;
    [Tooltip("Keep instanced scatter props kinematic until a player, camera, or contact source approaches.")]
    public bool activateNearContactSource;
    [Min(1f)] public float activationRadius = 55f;
    [Min(0f)] public float mass = 14f;
    [Min(0f)] public float maximumAngularSpeed = 40f;

    // Kilograms per cubic metre: everything about weight and floating follows from these.
    public const float WaterDensity = 1000f, WoodDensity = 680f, StoneDensity = 2550f;
    public static float DensityOf(EnvironmentalPropKind kind) { return kind == EnvironmentalPropKind.LooseRock || kind == EnvironmentalPropKind.Static ? StoneDensity : WoodDensity; }

    /// <summary>Weight of a model from the box around it. Logs fill about 60% of their box, boulders about half.</summary>
    public static float MassOf(EnvironmentalPropKind kind, Vector3 size)
    {
        float fill = kind == EnvironmentalPropKind.LooseRock ? 0.50f : kind == EnvironmentalPropKind.Debris ? 0.25f : 0.60f;
        return Mathf.Clamp(size.x * size.y * size.z * fill * DensityOf(kind), 0.05f, 6000f);
    }

    Rigidbody body;
    Collider[] colliders;
    Collider mainCollider;
    bool activated;
    bool configured;
    bool movedNow, contactedNow;
    /// <summary>Goes up whenever some prop is touched, moved or put back, so that whoever draws them need not ask each one every frame.</summary>
    internal static int Changes;
    bool moved { get { return movedNow; } set { if (movedNow != value) { movedNow = value; Changes++; } } }
    bool contacted { get { return contactedNow; } set { if (contactedNow != value) { contactedNow = value; Changes++; } } }
    Vector3 initialPosition;
    Quaternion initialRotation;
    static readonly List<WorldPhysicsProp> active = new List<WorldPhysicsProp>(128);
    static PhysicsMaterial woodMaterial;
    static PhysicsMaterial stoneMaterial;

    internal static IReadOnlyList<WorldPhysicsProp> Active { get { return active; } }

    // Placed rocks (the river dressing) stay exactly where they were authored, with no physics cost, until something
    // actually pushes them. Hundreds of simulated rocks kept awake by the river current were a large CPU load.
    bool RestsUntilStruck
    {
        get { return Application.isPlaying && kind != EnvironmentalPropKind.Static; }
    }
    public Rigidbody Body { get { return body != null ? body : body = GetComponent<Rigidbody>(); } }
    internal bool HasPersistentState { get { return contacted || moved; } }
    internal bool HasMoved { get { return moved; } }
    internal Bounds PhysicsBounds
    {
        get
        {
            if (mainCollider == null) mainCollider = GetComponentInChildren<Collider>();
            return mainCollider != null ? mainCollider.bounds : new Bounds(transform.position, Vector3.one);
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetActive() { active.Clear(); }

    void OnEnable()
    {
        if (!active.Contains(this)) active.Add(this);
        initialPosition = transform.position;
        initialRotation = transform.rotation;
        ConfigureExisting();
    }

    void OnDisable()
    {
        active.Remove(this);
    }

    void OnValidate()
    {
        if (activationRadius < 1f) activationRadius = 1f;
        if (mass < 0.05f) mass = 0.05f;
    }

    void ConfigureExisting()
    {
        if (configured) return;
        body = GetComponent<Rigidbody>();
        colliders = GetComponentsInChildren<Collider>(true);
        mainCollider = GetComponentInChildren<Collider>(true);
        if (body != null)
        {
            body.mass = Mathf.Max(0.05f, mass);
            body.interpolation = RigidbodyInterpolation.Interpolate;
            body.collisionDetectionMode = kind == EnvironmentalPropKind.WoodLog || kind == EnvironmentalPropKind.Debris
                ? CollisionDetectionMode.ContinuousDynamic : CollisionDetectionMode.Continuous;
            // Things turn as fast as they roll. (Spin used to be capped at half a turn a second and damped away at once, so
            // logs and stones slid about like curling stones.) What slows them is the ground: see FixedUpdate.
            body.maxAngularVelocity = Mathf.Max(maximumAngularSpeed, 40f);
            body.angularDamping = 0.05f;
            body.linearDamping = 0.01f;
            body.solverIterations = 12;
            body.solverVelocityIterations = 4;
            if (!activated && (activateNearContactSource || RestsUntilStruck))
            {
                body.isKinematic = true;
                body.useGravity = false;
                if (RestsUntilStruck) body.interpolation = RigidbodyInterpolation.None;
            }
            else if (!body.isKinematic) activated = true;
        }

        PhysicsMaterial surface = MaterialFor(kind);
        foreach (var collider in colliders)
            if (collider != null && !collider.isTrigger) collider.sharedMaterial = surface;

        if (Application.isPlaying && body != null && kind != EnvironmentalPropKind.Static && !(RestsUntilStruck && !activated))
            ConfigureBuoyancy();
        configured = true;
    }

    void ConfigureBuoyancy()
    {
        var buoyancy = GetComponent<WaterBuoyancy>();
        if (buoyancy == null) buoyancy = gameObject.AddComponent<WaterBuoyancy>();
        buoyancy.buoyancy = WaterDensity / DensityOf(kind);   // Archimedes: wood floats two thirds under, stone sinks
        buoyancy.waterDrag = kind == EnvironmentalPropKind.WoodLog ? 2.4f : 1.1f;
    }

    static PhysicsMaterial MaterialFor(EnvironmentalPropKind profile)
    {
        if (profile == EnvironmentalPropKind.WoodLog || profile == EnvironmentalPropKind.Debris)
        {
            if (woodMaterial == null)
                woodMaterial = new PhysicsMaterial("Environmental Wood")
                {
                    staticFriction = 0.78f,
                    dynamicFriction = 0.62f,
                    bounciness = 0.04f,
                    frictionCombine = PhysicsMaterialCombine.Average,
                    bounceCombine = PhysicsMaterialCombine.Minimum
                };
            return woodMaterial;
        }

        if (stoneMaterial == null)
            stoneMaterial = new PhysicsMaterial("Environmental Stone")
            {
                staticFriction = 0.86f,
                dynamicFriction = 0.72f,
                bounciness = 0.015f,
                frictionCombine = PhysicsMaterialCombine.Average,
                bounceCombine = PhysicsMaterialCombine.Minimum
            };
        return stoneMaterial;
    }

    public void Initialize(EnvironmentalPropKind profile, float objectMass, bool proximityActivated, bool startDynamic)
    {
        kind = profile;
        mass = Mathf.Max(0.05f, objectMass);
        activateNearContactSource = proximityActivated;
        activated = !RestsUntilStruck && (startDynamic || !proximityActivated);
        configured = false;
        ConfigureExisting();
        if (body == null) return;
        body.isKinematic = !activated;
        body.useGravity = activated;
        if (activated) body.WakeUp();
    }

    internal void ActivateSimulation()
    {
        if (activated || body == null) return;
        activated = true;
        body.isKinematic = false;
        body.useGravity = true;
        body.interpolation = RigidbodyInterpolation.Interpolate;
        // It lay partly in the ground, or against its neighbour: let it work itself free instead of popping out.
        body.maxDepenetrationVelocity = 0.35f;
        freed = Time.time;
        body.WakeUp();
        ConfigureBuoyancy();
    }

    internal void ActivateWhenNear(Vector3 position)
    {
        if (!RestsUntilStruck && activateNearContactSource && !activated &&
            (transform.position - position).sqrMagnitude <= activationRadius * activationRadius)
            ActivateSimulation();
    }

    float freed;
    float pushedAt = -1f, pushSpeed, pushStrength;
    Vector3 pushPoint, pushDirection;
    int touching;                  // physics steps since it last lay on something

    void FixedUpdate()
    {
        if (!activated || body == null || body.isKinematic) return;
        if (!moved)
            moved = (transform.position - initialPosition).sqrMagnitude > 0.0009f ||
                    Quaternion.Angle(transform.rotation, initialRotation) > 1.5f;
        if (freed >= 0f && Time.time - freed > 1.2f) { freed = -1f; body.maxDepenetrationVelocity = 3f; }

        // To the physics engine a sole cannot be stopped: a stone caught between it and the ground shot away like a cherry stone.
        // A leg gives way. What it can pass on is a good kick for a pebble and a shove at walking pace for a block.
        if (kicked && !body.isKinematic)
        {
            float most = Mathf.Lerp(4.5f, 1.4f, Mathf.InverseLerp(0.5f, 20f, body.mass)); var v = body.linearVelocity; float flat = new Vector2(v.x, v.z).magnitude;
            if (flat > most) { v.x *= most / flat; v.z *= most / flat; }
            v.y = Mathf.Min(v.y, most * 0.5f); body.linearVelocity = v;
            body.angularVelocity = Vector3.ClampMagnitude(body.angularVelocity, most / Mathf.Max(Radius, 0.03f));
        }
        kicked = false;

        // Someone leans on it: a real force, at the place they touch. Whether it slides, tips or rolls follows from its shape.
        if (pushedAt >= 0f && Time.time - pushedAt < 0.09f)
        {
            float along = Vector3.Dot(body.GetPointVelocity(pushPoint), pushDirection);
            if (along < pushSpeed)
                body.AddForceAtPosition(pushDirection * Mathf.Min(PushForce * pushStrength, body.mass * (pushSpeed - along) * 0.5f / Time.fixedDeltaTime), pushPoint);
        }

        // Soft ground gives way under a rolling thing and takes its energy: about 5% of its weight on turf, 3% for hard stone.
        if (touching++ < 3 && !body.IsSleeping())
        {
            float spin = body.angularVelocity.magnitude;
            if (spin > 0.01f)
            {
                float loss = (kind == EnvironmentalPropKind.LooseRock ? 0.03f : 0.05f) * 9.81f / Mathf.Max(Radius, 0.02f);
                body.AddTorque(-body.angularVelocity / spin * Mathf.Min(loss, spin / Time.fixedDeltaTime), ForceMode.Acceleration);
            }
        }
    }

    bool kicked;
    void OnCollisionStay(Collision collision) { touching = 0; if (LamarioFoot.IsSole(collision.rigidbody)) kicked = true; }
    void OnCollisionExit(Collision collision) { if (LamarioFoot.IsSole(collision.rigidbody)) kicked = true; }

    float radius;
    float Radius
    {
        get
        {
            if (radius <= 0f) { var e = PhysicsBounds.extents; radius = Mathf.Min(e.x, Mathf.Min(e.y, e.z)); }
            return radius;
        }
    }

    // What one person brings to bear with body weight and legs, in newtons. More than this and the thing stays where it is.
    const float PushForce = 420f;
    // Anything heavier lies too deep in the ground to be rolled out of its bed by hand.
    const float HeaviestPush = 160f;

    public void ApplyImpact(Vector3 point, Vector3 sourceVelocity, float strength = 1f)
    {
        if (body == null) return;
        // Only the sideways part of the walker's motion counts: stepping onto something must not shove it.
        Vector3 push = new Vector3(sourceVelocity.x, 0f, sourceVelocity.z);
        float speed = push.magnitude;
        if (speed < 0.3f) return;
        if (body.mass > HeaviestPush) return;     // nobody shoves a boulder or a fallen trunk by walking into it
        ActivateSimulation();
        if (body.isKinematic) return;
        contacted = true;
        pushDirection = push / speed;
        pushSpeed = Mathf.Min(speed, 3.5f);
        pushStrength = Mathf.Clamp01(strength + 0.35f);
        pushPoint = point;
        pushedAt = Time.time;
        body.WakeUp();
        PhysicsInteractionField.ReportContact(point, sourceVelocity, Mathf.Clamp01(strength), 2.5f);
    }

    void OnCollisionEnter(Collision collision)
    {
        if (LamarioFoot.IsSole(collision.rigidbody)) kicked = true;
        if (collision.contactCount == 0) return;
        ContactPoint contact = collision.GetContact(0);
        float speed = collision.relativeVelocity.magnitude;
        // Something resting is set free when it is hit hard enough to shift it.
        if (!activated && RestsUntilStruck && collision.rigidbody != null && !collision.rigidbody.isKinematic &&
            collision.rigidbody.mass * speed > body.mass * 0.25f) ActivateSimulation();
        if (speed > 0.3f)
        {
            contacted = true;
            PhysicsInteractionField.ReportContact(contact.point, -contact.normal,
                Mathf.Clamp01(speed / 6f), Mathf.Clamp(0.8f + speed * 0.16f, 0.8f, 3f));
        }
    }

    /// <summary>
    /// A scattered log, stone or stump that collides as the model it is drawn with and weighs what its volume says.
    /// Null when no shape was made for it.
    /// </summary>
    public static WorldPhysicsProp CreateFitted(string name, Transform parent, Matrix4x4 rootMatrix, GrassField.Plant plant, EnvironmentalPropKind kind)
    {
        bool known = false;
        foreach (var part in plant.parts) if (part != null && LamarioShapes.Of(part.mesh) != null) known = true;
        if (!known) return null;
        var go = CreateProxyRoot(name, parent, rootMatrix);
        float volume = 0f;
        foreach (var part in plant.parts) if (part != null) volume += LamarioShapes.Add(go, part.mesh, part.local);
        if (kind != EnvironmentalPropKind.Static) go.AddComponent<Rigidbody>();
        var prop = go.AddComponent<WorldPhysicsProp>();
        prop.Initialize(kind, volume * DensityOf(kind), kind != EnvironmentalPropKind.Static, false);
        return prop;
    }

    /// <summary>One of the loose stones of RiverStones.</summary>
    public static WorldPhysicsProp CreateStone(Transform parent, Matrix4x4 matrix, Mesh hull, float volume)
    {
        var go = CreateProxyRoot("Loose Stone", parent, matrix);
        var c = go.AddComponent<MeshCollider>();
        c.convex = true;
        c.sharedMesh = hull;
        go.AddComponent<Rigidbody>();
        var prop = go.AddComponent<WorldPhysicsProp>();
        prop.Initialize(EnvironmentalPropKind.LooseRock, volume * StoneDensity, true, false);
        return prop;
    }

    /// <summary>Gives a hand-placed model its own shape and weight instead of the box or ball it came with.</summary>
    public void Fit()
    {
        float volume = LamarioShapes.Fitted(gameObject) ? LamarioShapes.VolumeOf(gameObject) : LamarioShapes.Fit(gameObject);
        if (volume <= 0f) return;
        mass = Mathf.Clamp(volume * DensityOf(kind), 0.05f, 60000f);
        radius = 0f;
        configured = false;
        ConfigureExisting();
        if (body != null) { body.ResetCenterOfMass(); body.ResetInertiaTensor(); }
    }

    /// <summary>Creates an invisible, batched-render-compatible collider body for a GPU-instanced fallen log.</summary>
    public static WorldPhysicsProp CreateLogProxy(Transform parent, Matrix4x4 rootMatrix, Bounds localBounds)
    {
        var go = new GameObject("Fallen Log Physics");
        go.transform.SetParent(parent, true);
        go.transform.SetPositionAndRotation(rootMatrix.MultiplyPoint3x4(Vector3.zero), rootMatrix.rotation);
        Vector3 scale = rootMatrix.lossyScale;
        Vector3 parentScale = parent != null ? parent.lossyScale : Vector3.one;
        go.transform.localScale = new Vector3(scale.x / Mathf.Max(parentScale.x, 0.0001f),
                                              scale.y / Mathf.Max(parentScale.y, 0.0001f),
                                              scale.z / Mathf.Max(parentScale.z, 0.0001f));

        Vector3 size = localBounds.size;
        // A box that matches the log's real bounds. The old capsule was capped at 0.65 m radius, so on thick logs the
        // visible wood stuck out past the collider and sank through the ground and through the player.
        var box = go.AddComponent<BoxCollider>();
        box.center = localBounds.center;
        box.size = size;

        var rigidbody = go.AddComponent<Rigidbody>();
        var prop = go.AddComponent<WorldPhysicsProp>();
        prop.activationRadius = 55f;
        prop.Initialize(EnvironmentalPropKind.WoodLog, MassOf(EnvironmentalPropKind.WoodLog, Vector3.Scale(size, scale)), true, false);
        return prop;
    }

    /// <summary>A loose stone. With a readable mesh it collides as its own convex shape, otherwise as a box a little inside it.</summary>
    public static WorldPhysicsProp CreateRockProxy(Transform parent, Matrix4x4 rootMatrix, Bounds localBounds, Mesh shape = null, Matrix4x4? shapeLocal = null)
    {
        var go = CreateProxyRoot("Loose Rock Physics", parent, rootMatrix);
        AddStone(go, localBounds, shape, shapeLocal ?? Matrix4x4.identity);
        go.AddComponent<Rigidbody>();
        var prop = go.AddComponent<WorldPhysicsProp>();
        prop.activationRadius = 55f;
        prop.Initialize(EnvironmentalPropKind.LooseRock, MassOf(EnvironmentalPropKind.LooseRock, Vector3.Scale(localBounds.size, rootMatrix.lossyScale)), true, false);
        return prop;
    }

    /// <summary>Gives a stone a collider that fits it. The old spheres were as wide as its longest side.</summary>
    public static void AddStone(GameObject go, Bounds localBounds, Mesh shape, Matrix4x4 shapeLocal)
    {
        if (shape != null && shape.isReadable)
        {
            var holder = go;
            if (!shapeLocal.isIdentity)
            {
                holder = new GameObject("Shape");
                holder.transform.SetParent(go.transform, false);
                holder.transform.localPosition = shapeLocal.GetColumn(3);
                holder.transform.localRotation = shapeLocal.rotation;
                holder.transform.localScale = shapeLocal.lossyScale;
            }
            var hull = holder.AddComponent<MeshCollider>();
            hull.convex = true;
            hull.sharedMesh = shape;
            return;
        }
        var box = go.AddComponent<BoxCollider>();
        box.center = localBounds.center;
        box.size = localBounds.size * 0.86f;
    }

    public static WorldPhysicsProp CreateStaticProxy(Transform parent, Matrix4x4 rootMatrix, Bounds localBounds)
    {
        var go = CreateProxyRoot("Environmental Collider", parent, rootMatrix);
        var capsule = go.AddComponent<CapsuleCollider>();
        capsule.direction = 1;
        capsule.center = new Vector3(localBounds.center.x, localBounds.center.y, localBounds.center.z);
        capsule.radius = Mathf.Clamp(Mathf.Min(localBounds.size.x, localBounds.size.z) * 0.32f, 0.15f, 1.1f);
        capsule.height = Mathf.Max(localBounds.size.y, capsule.radius * 2f);
        var prop = go.AddComponent<WorldPhysicsProp>();
        prop.Initialize(EnvironmentalPropKind.Static, 1f, false, false);
        return prop;
    }

    static GameObject CreateProxyRoot(string name, Transform parent, Matrix4x4 rootMatrix)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, true);
        go.transform.SetPositionAndRotation(rootMatrix.MultiplyPoint3x4(Vector3.zero), rootMatrix.rotation);
        Vector3 scale = rootMatrix.lossyScale;
        Vector3 parentScale = parent != null ? parent.lossyScale : Vector3.one;
        go.transform.localScale = new Vector3(scale.x / Mathf.Max(parentScale.x, 0.0001f),
                                              scale.y / Mathf.Max(parentScale.y, 0.0001f),
                                              scale.z / Mathf.Max(parentScale.z, 0.0001f));
        return go;
    }
}
