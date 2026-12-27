using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Water that drips from wet trees, in the rain and for a good while after it: drops gather on real leaves and twigs of the trees
/// around, fall as fast as drops do, and splash where they land.
/// </summary>
public sealed class LamarioDrips : MonoBehaviour
{
    ParticleSystem drops, splashes, rings;
    readonly List<FarForest.Standing> trees = new List<FarForest.Standing>();
    struct Fall { public float when; public Vector3 where; public bool water; }
    readonly List<Fall> falls = new List<Fall>(512);
    float nextTrees, owed;
    public int Landed { get; private set; }

    public void Begin(ParticleSystem drops, ParticleSystem splashes, ParticleSystem rings) { this.drops = drops; this.splashes = splashes; this.rings = rings; }

    /// <summary>A system for the drops themselves, drawn like the rain.</summary>
    public static ParticleSystem Make(Transform parent, Material material)
    {
        var go = new GameObject("Drips"); go.transform.SetParent(parent, false);
        var system = go.AddComponent<ParticleSystem>();
        var main = system.main; main.playOnAwake = false; main.loop = true; main.simulationSpace = ParticleSystemSimulationSpace.World; main.maxParticles = 1500; main.gravityModifier = 1f; main.startSpeed = 0f;
        main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
        var emission = system.emission; emission.rateOverTime = 0f;
        var shape = system.shape; shape.enabled = false;
        // Drops that fall out of trees reach six to eight metres a second and no more.
        var limit = system.limitVelocityOverLifetime; limit.enabled = true; limit.limit = 7.5f; limit.dampen = 0.2f;
        var r = go.GetComponent<ParticleSystemRenderer>();
        r.material = material; r.renderMode = ParticleSystemRenderMode.Stretch; r.lengthScale = 1.3f; r.velocityScale = 0.012f; r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        system.Play(true);
        return system;
    }

    public void Tick(float wetness, float rain, float dt)
    {
        if (drops == null) return;
        var cam = Camera.main; if (cam == null) return;
        var eye = cam.transform.position;
        for (int i = falls.Count - 1; i >= 0; i--)
        {
            if (Time.time < falls[i].when) continue;
            var f = falls[i]; falls[i] = falls[falls.Count - 1]; falls.RemoveAt(falls.Count - 1);
            Land(f);
        }
        if (Time.time >= nextTrees) { nextTrees = Time.time + 1f; trees.Clear(); FarForest.Near(eye, 16f, trees); }
        if (trees.Count == 0) return;
        float load = Mathf.Max(rain, Mathf.InverseLerp(0.30f, 0.9f, wetness) * 0.45f);
        if (load <= 0.02f) return;
        LamarioLeaves.Wind(eye, 8f, out float gust);          // a gust shakes the crowns empty
        owed += trees.Count * load * Mathf.Lerp(22f, 60f, gust) * dt;
        owed = Mathf.Min(owed, 40f);
        while (owed >= 1f)
        {
            owed -= 1f;
            var tree = trees[Random.Range(0, trees.Count)];
            if (tree.leaves == null || tree.leaves.Length == 0 || falls.Count > 1100) continue;
            var at = tree.root.MultiplyPoint3x4(tree.leaves[Random.Range(0, tree.leaves.Length)]);
            if ((new Vector2(at.x - eye.x, at.z - eye.z)).sqrMagnitude > 12f * 12f) continue;
            float ground = GroundSurface.Sample(at.x, at.z, out _); bool water = false;
            if (Waterways.Edge(at.x, at.z) < 0f && Waterways.Surface(at.x, at.z, out float level, out _, out _)) { ground = level; water = true; }
            // Only the last stretch is worth drawing for drops from high up.
            float drop = at.y - ground, start = Mathf.Min(drop, Random.Range(2.5f, 9f));
            if (drop < 0.4f) continue;
            float speed = drop > start + 0.5f ? Mathf.Min(7f, Mathf.Sqrt(2f * 9.81f * (drop - start))) : 0f;
            float time = 0f, y = start, v = speed;
            while (y > 0f && time < 4f) { v = Mathf.Min(7.5f, v + 9.81f * 0.02f); y -= v * 0.02f; time += 0.02f; }
            var wind = LamarioLeaves.Wind(at, 2f, out _) * 0.12f;
            drops.Emit(new ParticleSystem.EmitParams { position = new Vector3(at.x, ground + start, at.z), velocity = Vector3.down * speed + wind, startLifetime = time, startSize = Random.Range(0.010f, 0.019f), startColor = new Color(0.94f, 0.95f, 0.96f, 0.95f) }, 1);
            falls.Add(new Fall { when = Time.time + time, where = new Vector3(at.x + wind.x * time, ground, at.z + wind.z * time), water = water });
        }
    }

    void Land(Fall f)
    {
        Landed++;
        for (int i = 0; i < 3; i++)
            splashes?.Emit(new ParticleSystem.EmitParams { position = f.where + Vector3.up * 0.015f, velocity = new Vector3(Random.Range(-0.7f, 0.7f), Random.Range(0.6f, 1.6f), Random.Range(-0.7f, 0.7f)), startLifetime = Random.Range(0.12f, 0.24f), startSize = Random.Range(0.012f, 0.045f), startColor = new Color(0.86f, 0.92f, 0.98f, 0.6f) }, 1);
        if (!f.water) return;
        rings?.Emit(new ParticleSystem.EmitParams { position = f.where + Vector3.up * 0.02f, startLifetime = Random.Range(0.4f, 0.7f), startSize = Random.Range(0.20f, 0.42f), startColor = new Color(0.84f, 0.91f, 0.98f, 0.4f) }, 1);
        PhysicsInteractionField.ReportWaterImpact(f.where, 0.10f);
    }
}
