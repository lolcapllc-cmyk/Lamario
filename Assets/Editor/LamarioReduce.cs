using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// <summary>
/// Takes triangles out of wood without ever opening a hole or losing a stem. Edges are folded onto one of their ends, cheapest first
/// (Garland and Heckbert's error); a fold that would tear the skin, flip it or smear the picture across a seam is refused. A branch can
/// therefore become a three-sided stick but never vanish by itself: whole twigs are left out instead, the thinnest first.
/// </summary>
public static class LamarioReduce
{
    struct Q
    {
        public double a, b, c, d, e, f, g, h, i, j;
        public void Plane(Vector3 n, double w, double s)
        {
            a += s * n.x * n.x; b += s * n.x * n.y; c += s * n.x * n.z; d += s * n.x * w; e += s * n.y * n.y; f += s * n.y * n.z; g += s * n.y * w; h += s * n.z * n.z; i += s * n.z * w; j += s * w * w;
        }
        public void Add(in Q q) { a += q.a; b += q.b; c += q.c; d += q.d; e += q.e; f += q.f; g += q.g; h += q.h; i += q.i; j += q.j; }
        public double At(Vector3 p) { return p.x * (a * p.x + 2 * (b * p.y + c * p.z + d)) + p.y * (e * p.y + 2 * (f * p.z + g)) + p.z * (h * p.z + 2 * i) + j; }
    }
    struct Fold { public double cost; public int u, v, su, sv; }

    public static void Run(ref Vector3[] p, ref Vector3[] n, ref Vector2[] uv, ref int[] t, int target)
    {
        // Corners that share place and picture are one wedge; wedges that share a place are one point.
        var point = new int[p.Length]; var wedge = new int[p.Length];
        var places = new Dictionary<Vector3, int>(); var wedges = new Dictionary<(int, Vector2), int>();
        for (int i = 0; i < p.Length; i++)
        {
            if (!places.TryGetValue(p[i], out point[i])) places[p[i]] = point[i] = places.Count;
            var k = (point[i], uv[i]);
            if (!wedges.TryGetValue(k, out wedge[i])) wedges[k] = wedge[i] = i; else n[wedge[i]] += n[i];
        }
        int np = places.Count; var at = new Vector3[np]; for (int i = 0; i < p.Length; i++) at[point[i]] = p[i];
        var w = new List<int>(t.Length); var seen = new HashSet<(int, int, int)>();
        for (int k = 0; k < t.Length; k += 3)
        {
            int a = point[t[k]], b = point[t[k + 1]], c = point[t[k + 2]];
            if (a == b || b == c || a == c) continue;
            var key = a < b && a < c ? (a, b, c) : b < c ? (b, c, a) : (c, a, b);
            if (seen.Add(key)) { w.Add(wedge[t[k]]); w.Add(wedge[t[k + 1]]); w.Add(wedge[t[k + 2]]); }
        }
        // Where a branch was set into the stem the skin has an opening, hidden only as long as that branch is drawn. Openings are closed first.
        var ways = new HashSet<(int, int)>(); var some = new int[np];
        for (int k = 0; k < w.Count; k += 3) for (int s = 0; s < 3; s++) { ways.Add((point[w[k + s]], point[w[k + (s + 1) % 3]])); some[point[w[k + s]]] = w[k + s]; }
        var next = new Dictionary<int, int>(); foreach (var (x, y) in ways) if (!ways.Contains((y, x))) next[x] = y;
        var loop = new List<int>();
        while (next.Count > 0)
        {
            int first = 0; foreach (var e in next) { first = e.Key; break; }
            loop.Clear(); int x = first; while (next.TryGetValue(x, out int y)) { loop.Add(x); next.Remove(x); x = y; }
            if (x != first || loop.Count < 3 || loop.Count > 200) continue;
            for (int i = 1; i + 1 < loop.Count; i++) { w.Add(some[loop[0]]); w.Add(some[loop[i + 1]]); w.Add(some[loop[i]]); }
        }
        var c3 = w.ToArray(); int nt = c3.Length / 3;

        // Pieces of wood, thickest first; the thinnest are left out when even their simplest form would not fit.
        var root = new int[np]; for (int i = 0; i < np; i++) root[i] = i;
        int Find(int x) { while (root[x] != x) x = root[x] = root[root[x]]; return x; }
        for (int k = 0; k < nt; k++) { root[Find(point[c3[k * 3 + 1]])] = Find(point[c3[k * 3]]); root[Find(point[c3[k * 3 + 2]])] = Find(point[c3[k * 3]]); }
        var pieces = new Dictionary<int, (float area, Bounds box, int count)>();
        for (int k = 0; k < nt; k++)
        {
            Vector3 a = at[point[c3[k * 3]]], b = at[point[c3[k * 3 + 1]]], c = at[point[c3[k * 3 + 2]]]; int r = Find(point[c3[k * 3]]);
            if (!pieces.TryGetValue(r, out var s)) s = (0f, new Bounds(a, Vector3.zero), 0);
            s.area += Vector3.Cross(b - a, c - a).magnitude * 0.5f; s.box.Encapsulate(a); s.box.Encapsulate(b); s.box.Encapsulate(c); s.count++; pieces[r] = s;
        }
        var order = pieces.OrderByDescending(s => s.Value.area / Mathf.Sqrt(Mathf.Max(s.Value.box.size.magnitude, 1e-4f))).Select(s => s.Key).ToList();
        var keep = new HashSet<int>(); double room = target * 0.7;
        foreach (int r in order) { double least = Math.Min(pieces[r].count, Math.Max(14, Math.Sqrt(pieces[r].count) * 1.2)); if (keep.Count > 0 && room < least) break; room -= least; keep.Add(r); }

        var alive = new bool[nt]; int left = 0;
        var fans = new List<int>[np]; for (int i = 0; i < np; i++) fans[i] = new List<int>(8);
        var error = new Q[np]; var edges = new Dictionary<(int, int), int>();
        for (int k = 0; k < nt; k++)
        {
            if (!keep.Contains(Find(point[c3[k * 3]]))) continue;
            alive[k] = true; left++;
            Vector3 a = at[point[c3[k * 3]]], b = at[point[c3[k * 3 + 1]]], c = at[point[c3[k * 3 + 2]]]; var m = Vector3.Cross(b - a, c - a); float area = m.magnitude; if (area > 1e-14f) m /= area;
            for (int s = 0; s < 3; s++)
            {
                int x = point[c3[k * 3 + s]], y = point[c3[k * 3 + (s + 1) % 3]];
                fans[x].Add(k); error[x].Plane(m, -Vector3.Dot(m, a), area + 1e-9);
                var e = (Math.Min(x, y), Math.Max(x, y)); edges.TryGetValue(e, out int c0); edges[e] = c0 + 1;
            }
        }
        foreach (var e in edges)
        {
            if (e.Value != 1) continue;
            var (x, y) = e.Key; int k = fans[x].First(q => fans[y].Contains(q));
            Vector3 a = at[point[c3[k * 3]]], along = at[y] - at[x], m = Vector3.Cross(along, Vector3.Cross(at[point[c3[k * 3 + 1]]] - a, at[point[c3[k * 3 + 2]]] - a)).normalized;
            double s = along.sqrMagnitude * 3; error[x].Plane(m, -Vector3.Dot(m, at[x]), s); error[y].Plane(m, -Vector3.Dot(m, at[x]), s);
        }

        var stamp = new int[np]; var heap = new List<Fold>(edges.Count * 2);
        void Push(Fold f) { heap.Add(f); int i = heap.Count - 1; while (i > 0) { int q = (i - 1) / 2; if (heap[q].cost <= f.cost) break; heap[i] = heap[q]; i = q; } heap[i] = f; }
        Fold Pop()
        {
            var top = heap[0]; var last = heap[heap.Count - 1]; heap.RemoveAt(heap.Count - 1); if (heap.Count == 0) return top;
            int i = 0; for (; ; ) { int c = i * 2 + 1; if (c >= heap.Count) break; if (c + 1 < heap.Count && heap[c + 1].cost < heap[c].cost) c++; if (heap[c].cost >= last.cost) break; heap[i] = heap[c]; i = c; }
            heap[i] = last; return top;
        }
        void Offer(int u, int v) { var q = error[u]; q.Add(error[v]); Push(new Fold { cost = Math.Max(q.At(at[v]), 0) + 1e-9 * (at[u] - at[v]).sqrMagnitude, u = u, v = v, su = stamp[u], sv = stamp[v] }); }
        foreach (var e in edges.Keys) { Offer(e.Item1, e.Item2); Offer(e.Item2, e.Item1); }

        var turned = new Dictionary<int, int>(); var round = new Dictionary<int, int>(); var others = new HashSet<int>(); var again = new HashSet<int>();
        while (left > target && heap.Count > 0)
        {
            var f = Pop(); int u = f.u, v = f.v;
            if (f.su != stamp[u] || f.sv != stamp[v] || fans[u].Count == 0) continue;
            // Which wedge of v each wedge of u becomes, how many faces go, and whether u lies on an open rim.
            turned.Clear(); round.Clear(); others.Clear(); int faces = 0; bool good = true;
            foreach (int k in fans[u])
            {
                int wu = -1, wv = -1;
                for (int s = 0; s < 3; s++) { int x = point[c3[k * 3 + s]]; if (x == u) wu = c3[k * 3 + s]; else { round.TryGetValue(x, out int c); round[x] = c + 1; if (x == v) wv = c3[k * 3 + s]; } }
                if (wv < 0) continue;
                faces++; if (turned.TryGetValue(wu, out int had) && had != wv) good = false; turned[wu] = wv;
            }
            if (!good || faces == 0 || faces > 2) continue;
            bool rim = false; foreach (var r in round) if (r.Value == 1) rim = true;
            if (rim && faces != 1) continue;                                             // an open end may only slide along itself
            foreach (int k in fans[v]) for (int s = 0; s < 3; s++) { int x = point[c3[k * 3 + s]]; if (x != v && round.ContainsKey(x)) others.Add(x); }
            if (others.Count != faces) continue;                                         // would pinch a tube shut
            foreach (int k in fans[u])
            {
                int s = 0; while (point[c3[k * 3 + s]] != u) s++;
                int x = point[c3[k * 3 + (s + 1) % 3]], y = point[c3[k * 3 + (s + 2) % 3]];
                if (x == v || y == v) continue;
                if (!turned.ContainsKey(c3[k * 3 + s])) { good = false; break; }
                Vector3 m0 = Vector3.Cross(at[x] - at[u], at[y] - at[u]), m1 = Vector3.Cross(at[x] - at[v], at[y] - at[v]);
                if (Vector3.Dot(m0, m1) <= 0.25f * m0.magnitude * m1.magnitude) { good = false; break; }
            }
            if (!good) continue;
            foreach (int k in fans[u])
            {
                bool dies = false; int s = -1;
                for (int q = 0; q < 3; q++) { int x = point[c3[k * 3 + q]]; if (x == v) dies = true; else if (x == u) s = q; }
                if (dies) { alive[k] = false; left--; foreach (int x in new[] { point[c3[k * 3]], point[c3[k * 3 + 1]], point[c3[k * 3 + 2]] }) if (x != u) fans[x].Remove(k); }
                else { c3[k * 3 + s] = turned[c3[k * 3 + s]]; fans[v].Add(k); }
            }
            fans[u].Clear(); error[v].Add(error[u]); stamp[u]++; stamp[v]++;
            again.Clear(); foreach (int k in fans[v]) for (int s = 0; s < 3; s++) { int x = point[c3[k * 3 + s]]; if (x != v) again.Add(x); }
            foreach (int x in again) { Offer(v, x); Offer(x, v); }
        }

        var map = new Dictionary<int, int>(); var op = new List<Vector3>(); var on = new List<Vector3>(); var ou = new List<Vector2>(); var ot = new List<int>();
        for (int k = 0; k < nt; k++)
        {
            if (!alive[k]) continue;
            for (int s = 0; s < 3; s++)
            {
                int x = c3[k * 3 + s];
                if (!map.TryGetValue(x, out int id)) { map[x] = id = op.Count; op.Add(p[x]); on.Add(n[x].normalized); ou.Add(uv[x]); }
                ot.Add(id);
            }
        }
        p = op.ToArray(); n = on.ToArray(); uv = ou.ToArray(); t = ot.ToArray();
    }
}
