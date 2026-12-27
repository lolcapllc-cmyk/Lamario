using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Attach to a future character, vehicle, or moving object to feed contacts into the environment.</summary>
[DisallowMultipleComponent]
public sealed class PhysicsContactSource : MonoBehaviour
{
    [Min(0.05f)] public float footstepDistance = 0.46f;
    [Min(0.05f)] public float footstepRadius = 0.88f;
    [Min(0f)] public float vegetationStrength = 0.9f;
    public bool approximateFootstepsFromMovement = true;

    static readonly List<PhysicsContactSource> active = new List<PhysicsContactSource>(8);
    public static IReadOnlyList<PhysicsContactSource> Active { get { return active; } }
    public bool IsInWater { get; private set; }
    public float WaterSubmersion { get; private set; }
    public Vector2 WaterFlow { get; private set; }
    public event Action<float, Vector2> WaterStateChanged;

    Collider sourceCollider;
    CharacterController controller;
    Vector3 previousPosition;
    Vector3 velocity;
    float walkedDistance;
    float nextTreeRefresh;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetActive() { active.Clear(); }

    void OnEnable()
    {
        if (!active.Contains(this)) active.Add(this);
        sourceCollider = GetComponent<Collider>();
        if (sourceCollider == null) sourceCollider = GetComponentInChildren<Collider>();
        controller = GetComponent<CharacterController>();
        previousPosition = transform.position;
        // Until a model with feet of its own stands here, two are moved for it.
        if (Application.isPlaying && controller != null && GetComponentInChildren<LamarioFoot>() == null && GetComponent<LamarioGait>() == null) gameObject.AddComponent<LamarioGait>();
    }

    void OnDisable()
    {
        active.Remove(this);
        FarForest.RefreshCollisionSources(active);
    }

    void FixedUpdate()
    {
        float dt = Time.fixedDeltaTime;
        Vector3 current = transform.position;
        Vector3 displacement = current - previousPosition;
        velocity = dt > 0f ? displacement / dt : Vector3.zero;
        Vector3 horizontal = Vector3.ProjectOnPlane(displacement, Vector3.up);
        walkedDistance += horizontal.magnitude;

        bool feet = GetComponentInChildren<LamarioFoot>() != null;
        if (feet) walkedDistance = 0f;
        if (!feet && approximateFootstepsFromMovement && horizontal.sqrMagnitude > 0.00001f && walkedDistance >= footstepDistance)
        {
            walkedDistance %= Mathf.Max(footstepDistance, 0.05f);
            PhysicsInteractionField.ReportFootstep(FootPosition(), horizontal.normalized,
                Mathf.Clamp01(horizontal.magnitude / Mathf.Max(dt, 0.001f) / 3.5f) * vegetationStrength, footstepRadius);
        }

        PushWithFeet(horizontal / Mathf.Max(dt, 0.0001f));
        // The body itself parts tall grass, ferns and shrubs.
        LamarioTouch.Mark(FootPosition(), new Vector2(displacement.z, -displacement.x), 0.34f, 0.24f, new Vector2(velocity.x, velocity.z) * 0.3f, Mathf.Clamp01(0.35f + velocity.magnitude * 0.2f), 0f);
        UpdateWater(current);
        if (Time.time >= nextTreeRefresh)
        {
            nextTreeRefresh = Time.time + 0.35f;
            FarForest.RefreshCollisionSources(active);
        }
        previousPosition = current;
    }

    static readonly Collider[] atFeet = new Collider[24];

    // The walker steps over whatever is lower than a knee, so the body never touches it. The feet do: loose things that
    // lie in the way of the next step are kicked along.
    void PushWithFeet(Vector3 pace)
    {
        float speed = pace.magnitude;
        if (speed < 0.8f || speed > 12f) return;              // standing, or set down somewhere else
        Vector3 ahead = pace / speed, foot = FootPosition() + Vector3.up * 0.1f;
        float reach = controller != null ? controller.radius : 0.35f;
        int n = Physics.OverlapSphereNonAlloc(foot + ahead * reach * 0.6f, reach * 0.75f, atFeet, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            var prop = atFeet[i].GetComponentInParent<WorldPhysicsProp>();
            if (prop == null || prop.kind == EnvironmentalPropKind.Static || prop.Body == null || prop.Body.mass > 60f || (prop.Body.mass < 0.6f && LamarioFoot.All.Count > 0)) continue;
            Vector3 point = atFeet[i].ClosestPoint(foot);
            Vector3 toward = prop.Body.worldCenterOfMass - foot; toward.y = 0f;
            if (Vector3.Dot(toward, ahead) < 0.05f) continue;   // already behind, or underfoot
            prop.ApplyImpact(point, pace, 1f);
        }
    }

    Vector3 FootPosition()
    {
        if (controller != null) return new Vector3(controller.bounds.center.x, controller.bounds.min.y + 0.04f, controller.bounds.center.z);
        if (sourceCollider != null) return new Vector3(sourceCollider.bounds.center.x, sourceCollider.bounds.min.y + 0.04f, sourceCollider.bounds.center.z);
        return transform.position;
    }

    void UpdateWater(Vector3 position)
    {
        Bounds bounds = sourceCollider != null ? sourceCollider.bounds : new Bounds(position + Vector3.up, Vector3.one * 1.8f);
        Vector3 foot = FootPosition();
        float level = 0f;
        Vector2 flow = Vector2.zero;
        bool hasWater = Waterways.Edge(foot.x, foot.z) <= 0.12f &&
                        Waterways.Surface(foot.x, foot.z, out level, out flow, out _);
        float bottom = bounds.min.y;
        float top = bounds.max.y;
        float submersion = hasWater ? Mathf.Clamp01((level - bottom) / Mathf.Max(top - bottom, 0.1f)) : 0f;
        bool inWater = hasWater && level >= bottom - 0.03f;
        WaterFlow = hasWater ? flow : Vector2.zero;
        WaterSubmersion = submersion;
        if (inWater != IsInWater)
        {
            IsInWater = inWater;
            if (inWater)
                PhysicsInteractionField.ReportWaterImpact(foot, Mathf.Clamp01(velocity.magnitude / 5f));
            WaterStateChanged?.Invoke(WaterSubmersion, WaterFlow);
        }
    }

    /// <summary>Use when footsteps come from an animation or movement controller with known gait timing.</summary>
    public void SubmitFootstep(Vector3 worldPosition, Vector3 worldDirection, float intensity = 1f)
    {
        PhysicsInteractionField.ReportFootstep(worldPosition, worldDirection, intensity * vegetationStrength, footstepRadius);
    }

    void OnControllerColliderHit(ControllerColliderHit hit)
    {
        float speed = velocity.magnitude;
        if (speed < 0.15f) return;
        var prop = hit.collider.GetComponentInParent<WorldPhysicsProp>();
        if (prop != null)
        {
            // Standing or stepping on top of a prop (contact points downwards) does not push it.
            if (hit.moveDirection.y > -0.3f) prop.ApplyImpact(hit.point, velocity, Mathf.Clamp01(speed / 4f));
        }
        else PhysicsInteractionField.ReportContact(hit.point, velocity, Mathf.Clamp01(speed / 4f), 2f);
    }

    void OnCollisionEnter(Collision collision)
    {
        if (collision.contactCount == 0) return;
        var contact = collision.GetContact(0);
        float speed = collision.relativeVelocity.magnitude;
        if (speed > 0.3f) PhysicsInteractionField.ReportContact(contact.point, -contact.normal, Mathf.Clamp01(speed / 5f));
    }
}
