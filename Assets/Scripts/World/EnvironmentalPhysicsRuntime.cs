using UnityEngine;

/// <summary>Project-level PhysX defaults and one small water-shader update driver.</summary>
public sealed class EnvironmentalPhysicsRuntime : MonoBehaviour
{
    static readonly int WaterImpactCountId = Shader.PropertyToID("_WaterImpactCount");
    static readonly int WaterImpactsId = Shader.PropertyToID("_WaterImpacts");
    readonly Vector4[] impactBuffer = new Vector4[PhysicsInteractionField.MaxWaterImpacts];
    // Objects already examined. Without this every object in the scene was re-named and re-checked once a second.
    readonly System.Collections.Generic.HashSet<Transform> examined = new System.Collections.Generic.HashSet<Transform>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Install()
    {
        Physics.gravity = new Vector3(0f, -9.81f, 0f);
        Physics.defaultSolverIterations = 14;
        Physics.defaultSolverVelocityIterations = 5;
        Physics.defaultMaxDepenetrationVelocity = 12f;
        Physics.defaultContactOffset = 0.01f;

        if (FindAnyObjectByType<EnvironmentalPhysicsRuntime>() != null) return;
        var service = new GameObject("Environmental Physics Runtime");
        service.hideFlags = HideFlags.HideInHierarchy;
        DontDestroyOnLoad(service);
        service.AddComponent<EnvironmentalPhysicsRuntime>();
    }

    void FixedUpdate()
    {
        Camera main = Camera.main;
        var sources = PhysicsContactSource.Active;
        var props = WorldPhysicsProp.Active;
        for (int p = props.Count - 1; p >= 0; p--)
        {
            var prop = props[p];
            if (prop == null) continue;
            if (main != null) prop.ActivateWhenNear(main.transform.position);
            for (int s = 0; s < sources.Count; s++)
                if (sources[s] != null) prop.ActivateWhenNear(sources[s].transform.position);
        }
    }

    void LateUpdate()
    {
        int count = PhysicsInteractionField.CopyRecentWaterImpacts(impactBuffer);
        Shader.SetGlobalInt(WaterImpactCountId, count);
        Shader.SetGlobalVectorArray(WaterImpactsId, impactBuffer);
    }

    void OnEnable()
    {
        UnityEngine.SceneManagement.SceneManager.sceneLoaded += OnSceneLoaded;
    }

    void OnDisable()
    {
        UnityEngine.SceneManagement.SceneManager.sceneLoaded -= OnSceneLoaded;
    }

    void OnSceneLoaded(UnityEngine.SceneManagement.Scene scene, UnityEngine.SceneManagement.LoadSceneMode mode)
    {
        PrepareLoadedSceneProps();
    }

    void Start()
    {
        PrepareLoadedSceneProps();
    }

    void PrepareLoadedSceneProps()
    {
        examined.RemoveWhere(t => t == null);
        var objects = FindObjectsByType<Transform>();
        foreach (var item in objects)
        {
            if (item == null || !item.gameObject.scene.IsValid() || !item.gameObject.scene.isLoaded) continue;
            if (!examined.Add(item)) continue;
            if (item.name.StartsWith("Rock_Stone10", System.StringComparison.OrdinalIgnoreCase))
            {
                item.gameObject.SetActive(false);
                continue;
            }
            string name = item.name.ToLowerInvariant();
            string family = ModelFamily(name);
            if (family.Length == 0) continue;
            bool nestedModelPart = false;
            for (Transform parent = item.parent; parent != null; parent = parent.parent)
                if (ModelFamily(parent.name.ToLowerInvariant()) == family) { nestedModelPart = true; break; }
            if (nestedModelPart) continue;

            // Everything solid collides as the model that is drawn, not as a box, ball or post around it.
            if ((family == "stump" || family == "brick") && !LamarioShapes.Fitted(item.gameObject)) LamarioShapes.Fit(item.gameObject);
            var placed = item.GetComponent<WorldPhysicsProp>();
            if (placed != null && (family == "log" || family == "debris" || family == "rock")) { placed.Fit(); continue; }

            if (family == "log" && item.GetComponent<WorldPhysicsProp>() == null)
                PrepareModel(item.gameObject, EnvironmentalPropKind.WoodLog);
            else if (family == "debris" && item.GetComponent<WorldPhysicsProp>() == null)
                PrepareModel(item.gameObject, EnvironmentalPropKind.Debris);
            else if (family == "rock" && item.GetComponent<WorldPhysicsProp>() == null)
                PrepareModel(item.gameObject, EnvironmentalPropKind.LooseRock);
            else if ((family == "stump" || family == "brick") && item.GetComponentInChildren<Collider>() == null)
                PrepareStaticCollider(item.gameObject);
            else if (family == "tree" && item.GetComponent<Collider>() == null)
                PrepareStaticCollider(item.gameObject, true);
            else if ((family == "fern" || family == "flower" || family == "mushroom" || family == "shrub") &&
                     item.GetComponent<ReactiveVegetation>() == null)
                item.gameObject.AddComponent<ReactiveVegetation>();
        }
    }

    static string ModelFamily(string name)
    {
        int cloneSuffix = name.IndexOf("(clone)", System.StringComparison.Ordinal);
        if (cloneSuffix >= 0) name = name.Substring(0, cloneSuffix).TrimEnd();
        if (name.StartsWith("log_") || name == "log" || name.StartsWith("log (")) return "log";
        if (name.StartsWith("stick_")) return "debris";
        if (name.StartsWith("rock_") || name.StartsWith("rock ") || name == "rock") return "rock";
        if (name.StartsWith("stump_") || name == "stump") return "stump";
        if (name.StartsWith("mossy_brick")) return "brick";
        if (name == "carpinus_tree" || name.EndsWith("_tree")) return "tree";
        if (name.StartsWith("fern_") || name == "fern") return "fern";
        if (name.StartsWith("buttercup")) return "flower";
        if (name.StartsWith("mushroom")) return "mushroom";
        if (name.StartsWith("shrub") || name.StartsWith("bush") || name.Contains("cistus")) return "shrub";
        return "";
    }

    static Bounds LocalBounds(GameObject root)
    {
        bool found = false;
        Bounds bounds = default;
        Matrix4x4 rootInverse = root.transform.worldToLocalMatrix;
        foreach (var filter in root.GetComponentsInChildren<MeshFilter>(true))
        {
            if (filter.sharedMesh == null) continue;
            Bounds mesh = filter.sharedMesh.bounds;
            Matrix4x4 toRoot = rootInverse * filter.transform.localToWorldMatrix;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = mesh.center + Vector3.Scale(mesh.extents,
                    new Vector3((i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f));
                Vector3 point = toRoot.MultiplyPoint3x4(corner);
                if (!found) { bounds = new Bounds(point, Vector3.zero); found = true; }
                else bounds.Encapsulate(point);
            }
        }
        return found ? bounds : new Bounds(Vector3.zero, Vector3.one);
    }

    static void PrepareModel(GameObject root, EnvironmentalPropKind kind)
    {
        Bounds bounds = LocalBounds(root);
        if (root.GetComponentsInChildren<Collider>(true).Length == 0)
        {
            if (kind == EnvironmentalPropKind.WoodLog || kind == EnvironmentalPropKind.Debris)
            {
                Vector3 size = bounds.size;
                int axis = size.x >= size.z ? 0 : 2;
                float cross = Mathf.Min(size.y, axis == 0 ? size.z : size.x);
                var capsule = root.AddComponent<CapsuleCollider>();
                capsule.direction = axis;
                capsule.center = bounds.center;
                capsule.radius = Mathf.Clamp(cross * 0.5f, 0.06f, 2f);
                capsule.height = Mathf.Max(size[axis], capsule.radius * 2f);
            }
            else
            {
                var filter = root.GetComponentInChildren<MeshFilter>();
                WorldPhysicsProp.AddStone(root, bounds, filter != null ? filter.sharedMesh : null,
                    filter != null ? root.transform.worldToLocalMatrix * filter.transform.localToWorldMatrix : Matrix4x4.identity);
            }
        }

        float volume = LamarioShapes.Fit(root);
        var body = root.GetComponent<Rigidbody>();
        if (body == null) body = root.AddComponent<Rigidbody>();
        float mass = WorldPhysicsProp.MassOf(kind, Vector3.Scale(bounds.size, root.transform.lossyScale));
        if (volume > 0f) mass = volume * WorldPhysicsProp.DensityOf(kind);
        body.mass = mass;
        body.interpolation = RigidbodyInterpolation.Interpolate;
        body.collisionDetectionMode = kind == EnvironmentalPropKind.WoodLog || kind == EnvironmentalPropKind.Debris
            ? CollisionDetectionMode.ContinuousDynamic : CollisionDetectionMode.Continuous;
        var prop = root.AddComponent<WorldPhysicsProp>();
        prop.Initialize(kind, mass, false, true);
    }

    static void PrepareStaticCollider(GameObject root, bool tree = false)
    {
        Bounds bounds = LocalBounds(root);
        if (root.GetComponentsInChildren<Collider>(true).Length > 0) return;
        var capsule = root.AddComponent<CapsuleCollider>();
        capsule.direction = 1;
        if (tree)
        {
            capsule.radius = Mathf.Clamp(Mathf.Min(bounds.size.x, bounds.size.z) * 0.045f, 0.22f, 0.65f);
            capsule.height = Mathf.Clamp(bounds.size.y * 0.58f, 2f, 12f);
            capsule.center = new Vector3(bounds.center.x, bounds.min.y + capsule.height * 0.5f, bounds.center.z);
        }
        else
        {
            capsule.center = bounds.center;
            capsule.radius = Mathf.Clamp(Mathf.Min(bounds.size.x, bounds.size.z) * 0.32f, 0.15f, 1.1f);
            capsule.height = Mathf.Max(bounds.size.y, capsule.radius * 2f);
        }
    }
}
