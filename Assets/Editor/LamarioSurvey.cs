using System;
using System.IO;
using UnityEditor;
using UnityEngine;

// Writes the height of the whole map to a file, to be looked at outside Unity. Changes nothing.
public static class LamarioSurvey
{
    public static void Heights()
    {
        const int n = 2001;
        using var w = new BinaryWriter(File.Create("Logs/heights.f32"));
        using var b = new BinaryWriter(File.Create("Logs/base.f32"));
        using var e = new BinaryWriter(File.Create("Logs/edge.f32"));
        for (int j = 0; j < n; j++) for (int i = 0; i < n; i++)
        {
            float x = i - 1000f, z = j - 1000f;
            w.Write(HillTerrain.HeightAt(x, z)); b.Write(HillTerrain.BaseHeightAt(x, z)); e.Write(Waterways.Edge(x, z));
        }
        using (var l = new BinaryWriter(File.Create("Logs/level.f32"))) using (var f = new BinaryWriter(File.Create("Logs/fresh.f32")))
            for (int j = 0; j < n; j++) for (int i = 0; i < n; i++)
            {
                float x = i - 1000f, z = j - 1000f, edge = Waterways.RiverEdge(x, z);
                foreach (var lake in Waterways.Lakes) if (!lake.sea) edge = Mathf.Min(edge, lake.Edge(x, z));
                float level = 0f;
                if (edge < 2f) Waterways.Surface(x, z, out level, out _, out _);
                l.Write(level); f.Write(edge);
            }
        var t = new System.Text.StringBuilder();
        foreach (var r in Waterways.Rivers) { t.Append(r.name); foreach (var p in r.path) t.Append(FormattableString.Invariant($";{p.x:F2},{p.y:F2},{p.z:F2}")); t.AppendLine(); }
        File.WriteAllText("Logs/rivers.txt", t.ToString());
        Debug.Log("LAMARIO: heights written");
        EditorApplication.Exit(0);
    }
}
