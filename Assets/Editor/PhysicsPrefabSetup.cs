using System;
using UnityEditor;
using UnityEngine;

/// <summary>Adds lightweight, shape-appropriate physics to generated environmental prefabs.</summary>
public static class PhysicsPrefabSetup
{
    [MenuItem("Tools/Physics/Prepare Environmental Prefabs")]
    public static void PrepareExistingPrefabs()
    {
        string[] guids = AssetDatabase.FindAssets("t:Prefab", new[]
        {
            "Assets/Forest/Prefabs",
            "Assets/Forest/Pack2/Prefabs"
        });
        int updated = 0;
        foreach (string guid in guids)
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            GameObject root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                Configure(root, root.name);
                PrefabUtility.SaveAsPrefabAsset(root, path);
                updated++;
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }
        AssetDatabase.SaveAssets();
        Debug.Log("Prepared " + updated + " environmental prefabs with collision, rigidbody, or vegetation response.");
    }

    public static void Configure(GameObject root, string assetName)
    {
        if (root == null) return;
        string name = assetName ?? root.name;
        string lower = name.ToLowerInvariant();
        Bounds bounds = LocalBounds(root);
        bool log = lower.StartsWith("log");
        bool debris = lower.StartsWith("stick");
        bool rock = lower.StartsWith("rock") || lower.Contains("stone");
        bool stump = lower.Contains("stump") || lower.Contains("brick") || lower.Contains("rubble");
        bool tree = lower.Contains("tree");
        bool foliage = lower.Contains("fern") || lower.Contains("buttercup") || lower.Contains("mushroom") ||
                       lower.Contains("cistus") || lower.Contains("shrub") || lower.Contains("bush");

        if (log || rock || debris)
        {
            if (root.GetComponent<Collider>() == null)
            {
                if (log || debris) AddLogCollider(root, bounds);
                else AddRockCollider(root, bounds);
            }

            var body = root.GetComponent<Rigidbody>();
            if (body == null) body = root.AddComponent<Rigidbody>();
            body.mass = log ? 14f : debris ? 0.75f : Mathf.Clamp(bounds.size.x * bounds.size.y * bounds.size.z * 180f, 8f, 180f);
            body.interpolation = RigidbodyInterpolation.Interpolate;
            body.collisionDetectionMode = log || debris ? CollisionDetectionMode.ContinuousDynamic : CollisionDetectionMode.Continuous;
            body.solverIterations = 12;
            body.solverVelocityIterations = 4;
            body.maxAngularVelocity = 18f;

            var profile = root.GetComponent<WorldPhysicsProp>();
            if (profile == null) profile = root.AddComponent<WorldPhysicsProp>();
            profile.kind = log ? EnvironmentalPropKind.WoodLog : rock ? EnvironmentalPropKind.LooseRock : EnvironmentalPropKind.Debris;
            profile.mass = body.mass;
        }
        else if (stump || tree)
        {
            if (root.GetComponent<Collider>() == null)
            {
                var capsule = root.AddComponent<CapsuleCollider>();
                if (tree)
                {
                    capsule.radius = Mathf.Clamp(Mathf.Min(bounds.size.x, bounds.size.z) * 0.045f, 0.22f, 0.65f);
                    capsule.height = Mathf.Clamp(bounds.size.y * 0.58f, 2f, 12f);
                    capsule.center = new Vector3(bounds.center.x, bounds.min.y + capsule.height * 0.5f, bounds.center.z);
                }
                else
                {
                    capsule.center = new Vector3(bounds.center.x, bounds.min.y + bounds.size.y * 0.5f, bounds.center.z);
                    capsule.radius = Mathf.Clamp(Mathf.Min(bounds.size.x, bounds.size.z) * 0.34f, 0.15f, 1.25f);
                    capsule.height = Mathf.Max(capsule.radius * 2f, bounds.size.y);
                }
            }
        }

        if (foliage && root.GetComponent<ReactiveVegetation>() == null)
            root.AddComponent<ReactiveVegetation>();
        EditorUtility.SetDirty(root);
    }

    static Bounds LocalBounds(GameObject root)
    {
        bool first = true;
        Bounds bounds = default;
        var inverse = root.transform.worldToLocalMatrix;
        foreach (var filter in root.GetComponentsInChildren<MeshFilter>(true))
        {
            if (filter.sharedMesh == null) continue;
            Bounds mesh = filter.sharedMesh.bounds;
            Matrix4x4 toRoot = inverse * filter.transform.localToWorldMatrix;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = mesh.center + Vector3.Scale(mesh.extents,
                    new Vector3((i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f));
                Vector3 point = toRoot.MultiplyPoint3x4(corner);
                if (first) { bounds = new Bounds(point, Vector3.zero); first = false; }
                else bounds.Encapsulate(point);
            }
        }
        return first ? new Bounds(Vector3.zero, Vector3.one) : bounds;
    }

    static void AddLogCollider(GameObject root, Bounds bounds)
    {
        Vector3 size = bounds.size;
        int axis = size.x >= size.z ? 0 : 2;
        float cross = Mathf.Min(size.y, axis == 0 ? size.z : size.x);
        var capsule = root.AddComponent<CapsuleCollider>();
        capsule.direction = axis;
        capsule.center = bounds.center;
        capsule.radius = Mathf.Clamp(cross * 0.46f, 0.06f, 0.65f);
        capsule.height = Mathf.Max(size[axis], capsule.radius * 2f);
    }

    static void AddRockCollider(GameObject root, Bounds bounds)
    {
        var sphere = root.AddComponent<SphereCollider>();
        sphere.center = bounds.center;
        sphere.radius = Mathf.Max(bounds.extents.x, Mathf.Max(bounds.extents.y, bounds.extents.z)) * 0.88f;
    }
}
