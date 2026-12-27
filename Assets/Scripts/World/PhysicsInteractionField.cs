using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Shared, short-lived contact impulses used to bend instanced vegetation and disturb water.
/// Character and AI code can submit the same contacts through this API.
/// </summary>
public static class PhysicsInteractionField
{
    public struct Impulse
    {
        public Vector3 position;
        public Vector2 direction;
        public float radius;
        public float strength;
        public float time;
        public bool footstep;
    }

    public const int MaxWaterImpacts = 16;
    const int MaxImpulses = 64;
    const float ImpulseLifetime = 2.6f;
    static readonly List<Impulse> impulses = new List<Impulse>(MaxImpulses);
    static readonly Vector4[] waterImpacts = new Vector4[MaxWaterImpacts];
    static int waterImpactWrite;
    static int waterImpactCount;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void Reset()
    {
        impulses.Clear();
        prunedAt = -1f;
        Array.Clear(waterImpacts, 0, waterImpacts.Length);
        waterImpactWrite = 0;
        waterImpactCount = 0;
    }

    public static void ReportFootstep(Vector3 position, Vector3 travelDirection, float strength = 1f, float radius = 0.9f)
    {
        Vector2 direction = new Vector2(travelDirection.x, travelDirection.z);
        if (direction.sqrMagnitude > 0.0001f) direction.Normalize();
        AddImpulse(position, direction, radius, strength, true);
    }

    public static void ReportContact(Vector3 position, Vector3 direction, float strength = 1f, float radius = 1.5f)
    {
        Vector2 horizontal = new Vector2(direction.x, direction.z);
        if (horizontal.sqrMagnitude > 0.0001f) horizontal.Normalize();
        AddImpulse(position, horizontal, radius, strength, false);
    }

    static void AddImpulse(Vector3 position, Vector2 direction, float radius, float strength, bool footstep)
    {
        if (strength <= 0.001f || radius <= 0.02f) return;
        Prune();
        if (impulses.Count >= MaxImpulses) impulses.RemoveAt(0);
        impulses.Add(new Impulse
        {
            position = position,
            direction = direction,
            radius = Mathf.Clamp(radius, 0.05f, 8f),
            strength = Mathf.Clamp01(strength),
            time = Time.time,
            footstep = footstep
        });
    }

    public static void ReportWaterImpact(Vector3 position, float strength = 1f)
    {
        float energy = Mathf.Clamp01(strength);
        if (energy < 0.03f) return;
        waterImpacts[waterImpactWrite] = new Vector4(position.x, position.z, Time.time, energy);
        waterImpactWrite = (waterImpactWrite + 1) % MaxWaterImpacts;
        waterImpactCount = Mathf.Min(waterImpactCount + 1, MaxWaterImpacts);
    }

    public static bool Affects(Bounds bounds, float margin = 0f)
    {
        Prune();
        foreach (var impulse in impulses)
        {
            float reach = impulse.radius + margin;
            Vector3 closest = bounds.ClosestPoint(impulse.position);
            if (Mathf.Abs(closest.y - impulse.position.y) < 3.5f &&
                (new Vector2(closest.x - impulse.position.x, closest.z - impulse.position.z)).sqrMagnitude < reach * reach)
                return true;
        }
        return false;
    }

    /// <summary>Returns a bounded lean vector; Y is negative for flattening toward the ground.</summary>
    public static Vector3 EvaluateBend(Vector3 position, float flexibility = 1f)
    {
        Prune();
        Vector3 bend = Vector3.zero;
        foreach (var impulse in impulses)
        {
            float vertical = Mathf.Clamp01(1f - Mathf.Abs(position.y - impulse.position.y) / 3.5f);
            if (vertical <= 0f) continue;
            Vector2 offset = new Vector2(position.x - impulse.position.x, position.z - impulse.position.z);
            if (offset.sqrMagnitude >= impulse.radius * impulse.radius) continue;   // cheap test before the square root
            float distance = offset.magnitude;
            if (distance >= impulse.radius) continue;

            float edge = 1f - distance / impulse.radius;
            float falloff = edge * edge * (3f - 2f * edge);
            float decay = Mathf.Exp(-(Time.time - impulse.time) / (impulse.footstep ? 0.62f : 0.8f));
            float amount = falloff * decay * vertical * impulse.strength * flexibility;
            Vector2 radial = distance > 0.001f ? offset / distance : impulse.direction;
            Vector2 direction = impulse.footstep
                ? (impulse.direction * 0.72f + radial * 0.42f)
                : (impulse.direction.sqrMagnitude > 0.1f ? impulse.direction * 0.35f + radial * 0.8f : radial);
            if (direction.sqrMagnitude > 1f) direction.Normalize();
            bend.x += direction.x * amount * (impulse.footstep ? 0.7f : 0.9f);
            bend.z += direction.y * amount * (impulse.footstep ? 0.7f : 0.9f);
            bend.y -= amount * (impulse.footstep ? 0.22f : 0.12f);
        }

        float horizontal = new Vector2(bend.x, bend.z).magnitude;
        if (horizontal > 0.85f)
        {
            float scale = 0.85f / horizontal;
            bend.x *= scale;
            bend.z *= scale;
        }
        bend.y = Mathf.Clamp(bend.y, -0.5f, 0f);
        return bend;
    }

    internal static int CopyRecentWaterImpacts(Vector4[] destination)
    {
        Prune();
        int count = 0;
        int first = (waterImpactWrite - waterImpactCount + MaxWaterImpacts) % MaxWaterImpacts;
        for (int i = 0; i < waterImpactCount; i++)
        {
            Vector4 impact = waterImpacts[(first + i) % MaxWaterImpacts];
            if (Time.time - impact.z > 5f) continue;
            destination[count++] = impact;
        }
        for (int i = count; i < destination.Length; i++) destination[i] = Vector4.zero;
        return count;
    }

    static float prunedAt = -1f;

    static void Prune()
    {
        // Called for every grass tuft being bent; nothing new can expire until time moves on.
        if (Time.time == prunedAt) return;
        prunedAt = Time.time;
        float cutoff = Time.time - ImpulseLifetime;
        for (int i = impulses.Count - 1; i >= 0; i--)
            if (impulses[i].time < cutoff) impulses.RemoveAt(i);
    }
}
