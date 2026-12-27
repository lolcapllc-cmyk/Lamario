using System.Collections.Generic;
using UnityEngine;

// Spacing rules shared by the hand-placed meadow cleanup and the hill scatter.
public static class Footprint
{
    public const int Tree = 0, Solid = 1, Bush = 2, Small = 3, Litter = 4;

    public struct Disc
    {
        public Vector2 p;
        public float r;
        public int rank;
    }

    // Long things (logs) become a row of circles; everything else is one circle.
    public static void Add(List<Disc> output, Vector2 centre, Vector2 axis, float halfLong, float halfShort, int rank)
    {
        if (rank == Solid && halfLong > halfShort * 1.6f)
        {
            float r = Mathf.Max(halfShort, 0.05f);
            float run = Mathf.Max(halfLong - r, 0f);
            int n = Mathf.Max(2, Mathf.CeilToInt(2f * run / r) + 1);
            for (int i = 0; i < n; i++)
                output.Add(new Disc { p = centre + axis * Mathf.Lerp(-run, run, i / (n - 1f)), r = r, rank = rank });
            return;
        }
        float share = rank == Solid ? 0.45f : 0.38f;
        output.Add(new Disc { p = centre, r = (halfLong + halfShort) * share, rank = rank });
    }

    static float Needed(Disc a, Disc b)
    {
        if (a.rank > b.rank) { var t = a; a = b; b = t; }
        if (a.rank == Tree && b.rank == Tree) return 3f;
        if (b.rank == Litter) return a.rank <= Solid ? a.r : 0f;
        if (a.rank <= Solid) return b.rank <= Bush ? a.r + b.r : a.r + b.r * 0.3f;
        if (a.rank == Bush) return (a.r + b.r) * (b.rank == Bush ? 0.8f : 0.6f);
        return (a.r + b.r) * 0.5f;
    }

    public static bool Clear(List<Disc> taken, List<Disc> candidate)
    {
        foreach (var c in candidate)
            foreach (var t in taken)
            {
                float need = Needed(c, t);
                if (need > 0f && (c.p - t.p).sqrMagnitude < need * need) return false;
            }
        return true;
    }
}
