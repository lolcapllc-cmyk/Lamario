using UnityEngine;

/// <summary>Hydrostatic buoyancy, fluid drag, angular damping and river-current coupling for a rigidbody.</summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Rigidbody))]
public sealed class WaterBuoyancy : MonoBehaviour
{
    [Tooltip("Density of water divided by the density of this object: above 1 it floats.")]
    [Range(0.2f, 3f)] public float buoyancy = 1.47f;
    [Min(0f)] public float waterDrag = 2.2f;
    [Min(0f)] public float angularWaterDrag = 1.4f;
    [Min(0.05f)] public float probeRadius = 0.28f;
    public float currentInfluence = 1f;

    static readonly Vector3[] sampleOffsets =
    {
        new Vector3(0f, 0f, 0f), new Vector3(-0.55f, 0f, -0.55f),
        new Vector3(0.55f, 0f, -0.55f), new Vector3(-0.55f, 0f, 0.55f),
        new Vector3(0.55f, 0f, 0.55f)
    };

    Rigidbody body;
    Collider[] colliders;
    bool wasSubmerged;
    // Distance to water is looked up a few times a second, not every physics step. Props far from water do nothing else.
    float nextWaterCheck;
    bool nearWater;
    const float NearWaterDistance = 6f;

    void Awake()
    {
        body = GetComponent<Rigidbody>();
        colliders = GetComponentsInChildren<Collider>();
    }

    void FixedUpdate()
    {
        if (body == null || body.isKinematic) return;
        if (Time.time >= nextWaterCheck)
        {
            Vector3 here = body.worldCenterOfMass;
            nearWater = Waterways.Edge(here.x, here.z) < NearWaterDistance;
            nextWaterCheck = Time.time + (nearWater ? 0.1f : 0.3f) + Random.value * 0.1f;
        }
        if (!nearWater) return;
        if (body.IsSleeping())
        {
            Vector3 centre = body.worldCenterOfMass;
            if (Waterways.Edge(centre.x, centre.z) > 0.1f ||
                !Waterways.Surface(centre.x, centre.z, out _, out Vector2 stillFlow, out _) || stillFlow.sqrMagnitude < 0.04f)
                return;
            body.WakeUp();
        }
        Bounds bounds = LocalBounds();
        float totalSubmersion = 0f;
        float largestImpact = 0f;
        Vector3 impactPoint = transform.TransformPoint(bounds.center);
        Vector3 size = bounds.extents;
        int samples = sampleOffsets.Length;
        // Half the object's height as it lies now, whichever way up it is.
        Vector3 across = Vector3.Scale(size, transform.lossyScale);
        float halfHeight = Mathf.Max(0.03f, Mathf.Abs(transform.right.y) * across.x + Mathf.Abs(transform.up.y) * across.y + Mathf.Abs(transform.forward.y) * across.z);

        for (int i = 0; i < samples; i++)
        {
            Vector3 localPoint = bounds.center + Vector3.Scale(sampleOffsets[i], new Vector3(size.x, 0f, size.z));
            Vector3 point = transform.TransformPoint(localPoint);
            if (Waterways.Edge(point.x, point.z) > probeRadius) continue;
            if (!Waterways.Surface(point.x, point.z, out float level, out Vector2 flow, out _)) continue;
            float submerged = Mathf.Clamp01((level - point.y) / (2f * halfHeight) + 0.5f);     // share of the object's height under water
            if (submerged <= 0f) continue;

            totalSubmersion += submerged / samples;
            Vector3 current = new Vector3(flow.x, 0f, flow.y) * currentInfluence;
            Vector3 relativeVelocity = body.GetPointVelocity(point) - current;
            Vector3 upForce = -Physics.gravity * (buoyancy * submerged / samples);
            Vector3 dragForce = -relativeVelocity * (waterDrag * submerged / samples);
            body.AddForceAtPosition(upForce + dragForce, point, ForceMode.Acceleration);

            float speed = relativeVelocity.magnitude;
            if (speed > largestImpact) { largestImpact = speed; impactPoint = point; }
        }

        if (totalSubmersion > 0f)
            body.AddTorque(-body.angularVelocity * angularWaterDrag * totalSubmersion, ForceMode.Acceleration);

        bool submergedNow = totalSubmersion > 0.08f;
        if (submergedNow && !wasSubmerged && largestImpact > 0.55f)
            PhysicsInteractionField.ReportWaterImpact(impactPoint, Mathf.Clamp01(largestImpact / 5f));
        wasSubmerged = submergedNow;
    }

    Bounds LocalBounds()
    {
        if (colliders == null || colliders.Length == 0) return new Bounds(Vector3.zero, Vector3.one * 0.5f);
        Bounds bounds = default;
        bool found = false;
        foreach (var col in colliders)
        {
            if (col == null || !col.enabled || col.isTrigger) continue;
            Bounds local;
            if (col is BoxCollider box) local = new Bounds(box.center, box.size);
            else if (col is SphereCollider sphere) local = new Bounds(sphere.center, Vector3.one * (sphere.radius * 2f));
            else if (col is MeshCollider mesh && mesh.sharedMesh != null && mesh.transform == transform) local = mesh.sharedMesh.bounds;
            else if (col is CapsuleCollider cap)
            {
                Vector3 sz = Vector3.one * (cap.radius * 2f);
                sz[cap.direction] = Mathf.Max(cap.height, cap.radius * 2f);
                local = new Bounds(cap.center, sz);
            }
            else
            {
                Vector3 c = transform.InverseTransformPoint(col.bounds.center);
                Vector3 s = transform.lossyScale;
                local = new Bounds(c, new Vector3(col.bounds.size.x / Mathf.Max(s.x, 1e-3f), col.bounds.size.y / Mathf.Max(s.y, 1e-3f), col.bounds.size.z / Mathf.Max(s.z, 1e-3f)));
            }
            if (!found) { bounds = local; found = true; }
            else bounds.Encapsulate(local);
        }
        return found ? bounds : new Bounds(Vector3.zero, Vector3.one * 0.5f);
    }
}
