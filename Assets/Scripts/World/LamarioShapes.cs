using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The solid shape of every log, stone, stump and brick: a handful of convex hulls cut from the model itself, and its true
/// volume. Made by LamarioShapeBaker (part of Tools > Lamario > Apply Look). A box or ball around a model let feet hang in
/// the air beside it and kept logs from rolling.
/// </summary>
public sealed class LamarioShapes : ScriptableObject
{
    [Serializable]
    public class Shape
    {
        public Mesh mesh;          // the model that is drawn
        public Mesh[] hulls;       // together they fill it
        public float volume;       // cubic metres at scale 1, in the model's own units
        public float unit = 1f;    // the hulls are kept about a metre long; this brings them back to the model's units
    }

    public Shape[] shapes = Array.Empty<Shape>();
    Dictionary<Mesh, Shape> byMesh;

    public static LamarioShapes Current { get; set; }

    public static Shape Of(Mesh mesh)
    {
        if (Current == null || mesh == null) return null;
        if (Current.byMesh == null)
        {
            Current.byMesh = new Dictionary<Mesh, Shape>();
            foreach (var s in Current.shapes) if (s.mesh != null && s.hulls != null && s.hulls.Length > 0) Current.byMesh[s.mesh] = s;
        }
        return Current.byMesh.TryGetValue(mesh, out var shape) ? shape : null;
    }

    public void Changed() { byMesh = null; }

    public const string Holder = "Solid Shape";

    /// <summary>Gives an object the hulls of one of its models. Returns its volume in cubic metres, 0 when none is known.</summary>
    public static float Add(GameObject root, Mesh mesh, Matrix4x4 local)
    {
        var shape = Of(mesh);
        if (shape == null) return 0f;
        var holder = new GameObject(Holder) { layer = root.layer };
        holder.transform.SetParent(root.transform, false);
        holder.transform.localPosition = local.GetColumn(3);
        holder.transform.localRotation = local.rotation;
        holder.transform.localScale = local.lossyScale * shape.unit;
        foreach (var hull in shape.hulls)
        {
            var c = holder.AddComponent<MeshCollider>();
            c.convex = true;
            c.sharedMesh = hull;
        }
        var s = holder.transform.lossyScale / shape.unit;
        return shape.volume * Mathf.Abs(s.x * s.y * s.z);
    }

    /// <summary>Swaps the boxes, balls and capsules around a placed model for its own shape. Returns its volume.</summary>
    public static float Fit(GameObject root)
    {
        float volume = 0f;
        var old = root.GetComponentsInChildren<Collider>(true);
        foreach (var filter in root.GetComponentsInChildren<MeshFilter>(true))
            volume += Add(root, filter.sharedMesh, root.transform.worldToLocalMatrix * filter.transform.localToWorldMatrix);
        if (volume <= 0f) return 0f;
        foreach (var c in old)
            if (!c.isTrigger) { if (Application.isPlaying) { c.enabled = false; Destroy(c); } else DestroyImmediate(c, true); }
        return volume;
    }

    public static bool Fitted(GameObject root) { return root.transform.Find(Holder) != null; }

    /// <summary>The volume of an object that already has its shape.</summary>
    public static float VolumeOf(GameObject root)
    {
        float volume = 0f;
        foreach (var filter in root.GetComponentsInChildren<MeshFilter>(true))
        {
            var shape = Of(filter.sharedMesh);
            var s = filter.transform.lossyScale;
            if (shape != null) volume += shape.volume * Mathf.Abs(s.x * s.y * s.z);
        }
        return volume;
    }
}
