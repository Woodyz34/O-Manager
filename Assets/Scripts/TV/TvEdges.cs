using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using MapImport;

// The map's own edge lines of areas: lake and river banks, vegetation and other area boundaries, the edges of paved
// areas (2026-11-23, Anders: "follow the real lines, as for the fences and the garden outlines, for every kind of
// ground and object, so it all fits up close"). The world layer has only 2 m cells for areas; near one of these lines
// the 3D ground takes the kind of the line's side it is on, and the ground, the paving and the water are cut along
// the line. Read from the map's lines.json once per map (kept with its world layer).
public class TvEdges
{
    public readonly List<float[]> lines = new List<float[]>();     // e0, n0, e1, n1, ... in the game's map metres
    public readonly List<float[]> bounds = new List<float[]>();    // minE, minN, maxE, maxN of each line

    static readonly ConditionalWeakTable<WorldLayer, TvEdges> all = new ConditionalWeakTable<WorldLayer, TvEdges>();

    public static TvEdges Of(WorldLayer layer)
    {
        if (layer == null) return null;
        return all.TryGetValue(layer, out TvEdges e) ? e : null;
    }

    // Reads the edge lines of a map's lines.json and keeps them with its world layer (once)
    public static void Attach(WorldLayer layer, byte[] linesJson)
    {
        if (layer == null || linesJson == null || linesJson.Length == 0 || Of(layer) != null) return;
        TvEdges e;
        try { e = Read(linesJson); }
        catch (Exception) { return; }
        try { all.Add(layer, e); }
        catch (ArgumentException) { }
    }

    public static bool IsEdge(string name)
    {
        string n = name.ToLowerInvariant();
        int code = 0;
        if (n.Length >= 3) int.TryParse(n.Substring(0, 3), NumberStyles.Integer, CultureInfo.InvariantCulture, out code);
        bool edgeWord = n.Contains("kontur") || n.Contains("edge") || n.Contains("kant") || n.Contains("bank") || n.Contains("sidlinje")
                        || n.Contains("outline") || n.Contains("shore") || n.Contains("strand");
        // Water: the bank of a lake, pond or wide river (not a stream drawn as one line)
        if (code == 301 || code == 302)
            return edgeWord || n.Contains("sjö") || n.Contains("lake") || n.Contains("pond") || n.Contains("damm")
                   || !(n.Contains("vattendrag") || n.Contains("watercourse") || n.Contains("stream"));
        // Area boundaries: exact boundary, vegetation boundary, cultivated land boundary
        if (code == 415 || code == 416 || code == 404) return true;
        // Edges of paved areas
        if ((code == 501 || code == 523) && edgeWord && !n.Contains("footprint")) return true;
        return false;
    }

    static TvEdges Read(byte[] json)
    {
        var e = new TvEdges();
        MapFeatures features = MapFeatures.Of(json);
        var edge = new bool[features.LayerCount];
        for (int i = 0; i < edge.Length; i++) edge[i] = IsEdge(features.LayerName(i));
        for (int f = 0; f < features.Count; f++)
        {
            if (!edge[features.LayerIndex(f)]) continue;
            for (int p = features.FirstPart(f); p < features.PartEnd(f); p++)
            {
                float[] xy = features.Floats(p);
                if (xy.Length < 4) continue;
                float a = float.MaxValue, b = float.MaxValue, c = float.MinValue, d = float.MinValue;
                for (int i = 0; i + 1 < xy.Length; i += 2)
                {
                    a = Math.Min(a, xy[i]); b = Math.Min(b, xy[i + 1]); c = Math.Max(c, xy[i]); d = Math.Max(d, xy[i + 1]);
                }
                e.lines.Add(xy);
                e.bounds.Add(new[] { a, b, c, d });
            }
        }
        return e;
    }
}
