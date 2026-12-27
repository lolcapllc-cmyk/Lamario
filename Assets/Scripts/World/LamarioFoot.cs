using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// One foot. Put it on the foot bone of any walking model (heel at the back, +Z = toes): it becomes a solid sole that shoves the
/// stones, sticks and leaves it meets, bends the grass, prints itself into soft ground and reports its steps.
/// Until there is such a model, LamarioGait moves two of these under the walker.
/// </summary>
[DisallowMultipleComponent]
public sealed class LamarioFoot : MonoBehaviour
{
    public float length = 0.29f, width = 0.105f, height = 0.09f;
    [Tooltip("Where the sole is, measured from this bone")] public Vector3 sole = Vector3.zero;

    static readonly List<LamarioFoot> all = new List<LamarioFoot>();
    public static IReadOnlyList<LamarioFoot> All { get { return all; } }

    public Vector3 Velocity { get; private set; }
    public Vector3 Sole { get; private set; }
    public bool Down { get; private set; }

    Rigidbody body;
    PhysicsContactSource source;
    Vector3 last;
    bool begun;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void Reset()
    {
        all.Clear(); soles.Clear(); step = Time.fixedDeltaTime;
        Physics.ContactModifyEvent -= Yield; Physics.ContactModifyEventCCD -= Yield;
        Physics.ContactModifyEvent += Yield; Physics.ContactModifyEventCCD += Yield;
    }
    // A leg pushes with about 420 newtons, not with whatever it takes. Only the soles have contacts that can be changed; called from physics threads.
    static float step = 0.02f;
    static void Yield(PhysicsScene scene, Unity.Collections.NativeArray<ModifiableContactPair> pairs)
    {
        for (int i = 0; i < pairs.Length; i++) { var pair = pairs[i]; int n = pair.contactCount; for (int k = 0; k < n; k++) pair.SetMaxImpulse(k, 420f * step / n); }
    }
    static readonly HashSet<Rigidbody> soles = new HashSet<Rigidbody>();
    /// <summary>Whether this body is the sole of somebody's foot.</summary>
    public static bool IsSole(Rigidbody b) { return b != null && soles.Contains(b); }

    void OnEnable() { all.Add(this); begun = false; }
    void OnDisable() { all.Remove(this); soles.Remove(body); if (body != null) Destroy(body.gameObject); body = null; }

    void Make()
    {
        source = GetComponentInParent<PhysicsContactSource>();
        // A body of its own beside the model, moved by the physics engine: that way it pushes with the speed it really has.
        var go = new GameObject(name + " (sole)") { hideFlags = HideFlags.DontSave, layer = gameObject.layer };
        body = go.AddComponent<Rigidbody>(); soles.Add(body);
        body.isKinematic = true; body.useGravity = false; body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
        var c = go.AddComponent<CapsuleCollider>();
        c.direction = 2; c.radius = width * 0.5f; c.height = length; c.center = new Vector3(0f, width * 0.5f, 0f);
        var top = go.AddComponent<BoxCollider>();
        top.size = new Vector3(width * 0.75f, height, length * 0.5f); top.center = new Vector3(0f, height * 0.5f + 0.02f, -length * 0.18f);
        c.hasModifiableContacts = true; top.hasModifiableContacts = true;
        if (source != null)
            foreach (var own in source.GetComponentsInChildren<Collider>()) { Physics.IgnoreCollision(own, c); Physics.IgnoreCollision(own, top); }
        body.position = last; go.transform.SetPositionAndRotation(last, transform.rotation);
    }

    void FixedUpdate()
    {
        var at = transform.TransformPoint(sole);
        if (!begun || (at - last).sqrMagnitude > 4f) { last = at; begun = true; if (body != null) body.position = at; }
        if (body == null) Make();
        Velocity = (at - last) / Time.fixedDeltaTime; last = at; Sole = at;
        body.MovePosition(at + Vector3.up * 0.004f);
        body.MoveRotation(transform.rotation);

        var toes = transform.forward; var along = new Vector2(toes.x, toes.z);
        float ground = GroundSurface.Sample(at.x, at.z, out _), above = at.y - ground;
        var pace = new Vector2(Velocity.x, Velocity.z);
        bool down = above < 0.035f && Velocity.y < 0.4f;
        if (above < 0.5f)
        {
            float near = Mathf.InverseLerp(0.5f, 0.05f, above);
            var middle = at;
            bool dry = Waterways.Edge(at.x, at.z) > 0.05f;
            LamarioTouch.Mark(middle, along, length * 0.72f, width * 1.15f, pace * 0.35f, 0.95f * near, 0f, Mathf.Clamp01(pace.magnitude * 0.5f));
            if (down && dry) LamarioTouch.Mark(middle, along, length * 0.5f, width * 0.5f, Vector2.zero, 0f, 1f);
        }
        if (down && !Down)
        {
            if (source != null) source.SubmitFootstep(at, new Vector3(pace.x, 0f, pace.y), Mathf.Clamp01(0.35f + pace.magnitude * 0.2f));
            Landed?.Invoke(at, Mathf.Max(0.4f, -Velocity.y));
        }
        Down = down;
    }

    /// <summary>A sole has come down: where, and how hard (m/s). For sounds, dust and splashes.</summary>
    public static event System.Action<Vector3, float> Landed;
}
