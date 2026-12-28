using System;
using System.Collections.Generic;
using MapImport;
using UnityEngine;

// The walls, fences, hedges and outlines of a sprint map as they are drawn, for the route choice lines (2026-12-22,
// Anders on ML test: the lines cut across stairs and over the end of a wall). The searches run from cell to cell (2 m),
// and GridSteps only says which of those steps cross a wall, so a line between two cell middles could be drawn over a
// wall's end or along the inside of a wall. Here are the walls themselves, so a line can be kept beside them.
//
// Only what the grid does not let anybody over: where a step across a line is allowed (an opening, a tunnel, a fence that
// can be climbed), the line is no wall there. Read from the map's world layer when its grid is loaded (Tunnels.Apply), and
// found by the grid's size, as GridSteps. Coordinates: cell (x, y) spans x .. x + 1.
public class WallLines
{
    readonly int rows, cols;
    // The wall pieces that touch a cell: walls[from[cell] .. from[cell + 1]), a cell being y * cols + x
    readonly int[] from;
    readonly Vector4[] walls;

    const float PieceCells = 0.5f;      // the walls are kept in pieces at most this long
    public int Count { get; private set; }

    // pieces: the wall pieces, a list for each line of the map
    WallLines(int rows, int cols, List<Vector4>[] pieces)
    {
        this.rows = rows;
        this.cols = cols;
        from = new int[rows * cols + 1];
        foreach (List<Vector4> line in pieces)
        {
            if (line == null) continue;
            Count += line.Count;
            foreach (Vector4 w in line)
            {
                Touched(w, out int x0, out int x1, out int y0, out int y1);
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++) from[y * cols + x + 1]++;
            }
        }
        for (int i = 1; i < from.Length; i++) from[i] += from[i - 1];
        walls = new Vector4[from[from.Length - 1]];
        // Filled from the back, so each cell keeps its pieces in the map's order and from ends up where it began
        for (int l = pieces.Length - 1; l >= 0; l--)
        {
            List<Vector4> line = pieces[l];
            if (line == null) continue;
            for (int k = line.Count - 1; k >= 0; k--)
            {
                Vector4 w = line[k];
                Touched(w, out int x0, out int x1, out int y0, out int y1);
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++) walls[--from[y * cols + x + 1]] = w;
            }
        }
        // (each cell's end has become its start: one step down puts them back in place)
        System.Array.Copy(from, 1, from, 0, from.Length - 1);
        from[from.Length - 1] = walls.Length;
    }

    void Touched(Vector4 w, out int x0, out int x1, out int y0, out int y1)
    {
        x0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(w.x, w.z)));
        x1 = Mathf.Min(cols - 1, Mathf.FloorToInt(Mathf.Max(w.x, w.z)));
        y0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(w.y, w.w)));
        y1 = Mathf.Min(rows - 1, Mathf.FloorToInt(Mathf.Max(w.y, w.w)));
    }

    static readonly List<WallLines> known = new List<WallLines>();

    public static WallLines For(int rows, int cols)
    {
        lock (known)
        {
            foreach (WallLines w in known) if (w.rows == rows && w.cols == cols) return w;
        }
        return null;
    }

    static void Set(int rows, int cols, WallLines walls)
    {
        lock (known)
        {
            known.RemoveAll(w => w.rows == rows && w.cols == cols);
            if (walls != null) known.Add(walls);
        }
    }

    // The world layer of a sprint map whose walls are lines (GridSteps), else null
    public static WorldLayer Layer(MapDefinition map, float[,] speed)
    {
        Set(speed.GetLength(0), speed.GetLength(1), null);
        if (map == null || map.gridSize >= 4f || GridSteps.For(speed) == null) return null;
        if (string.IsNullOrEmpty(map.linesPath) || !map.linesPath.EndsWith("lines")) return null;
        return LayerOf(map.linesPath.Substring(0, map.linesPath.Length - 5));
    }

    static string layerRoot;
    static WorldLayer layerRead;

    // The world layer in a map package (root is its folder, ending in '/'); null when there is none. The grid's rules ask
    // for it five times while a race loads: it is unpacked the first time. Only to be read, not changed. The last map's is
    // kept until ForgetLayer (when its grid is ready). Main thread.
    public static WorldLayer LayerOf(string root)
    {
        if (string.IsNullOrEmpty(root)) return null;
        if (layerRoot == root) return layerRead;
        layerRead = null;
        layerRoot = root;
        try
        {
            byte[] bytes = MapPackages.LoadBytes(root + "world", ".bytes");
            if (bytes != null) layerRead = WorldLayer.FromBytes(bytes);
        }
        catch (Exception e)
        {
            Debug.LogWarning("WallLines: " + e.Message);
        }
        return layerRead;
    }

    public static void ForgetLayer()
    {
        layerRoot = null;
        layerRead = null;
    }

    // Map metres to cells: minx and miny are the middle of the first cell
    static Vector2 Cell(MapDefinition map, float[] xy, int i) =>
        new Vector2((float)((xy[i] - (double)map.minx) / map.gridSize + 0.5), (float)((xy[i + 1] - (double)map.miny) / map.gridSize + 0.5));

    public static bool Impassable(WorldLineKind kind) =>
        kind == WorldLineKind.HighWall || kind == WorldLineKind.HighFence || kind == WorldLineKind.Hedge || kind == WorldLineKind.Barrier;

    // Stairs open the walls they go through (StepWalls). Where a line of the stairs only touches a wall in a corner, at
    // the end of both, nothing goes through: the import still opened the wall 1.5 m on from there, and routes ran through
    // it beside the stairs. Those steps are closed again, and the ones over a divider. Returns the number of places.
    public static int CloseCorners(MapDefinition map, WorldLayer layer, List<Vector2[]> flights, float[,] speed)
    {
        GridSteps steps = GridSteps.For(speed);
        if (layer == null || steps == null) return 0;
        float metre = 1f / map.gridSize, end = StepWalls.CornerMeters * metre, reach = Mathf.Max(2.5f * metre, 0.75f) + 0.1f;
        // Everything that goes over or through walls
        var ways = new List<WorldLine>();
        foreach (WorldLine l in layer.lines) if (l.kind == WorldLineKind.Stairs || l.kind == WorldLineKind.Bridge) ways.Add(l);
        if (ways.Count == 0) return 0;
        int corners = 0;
        foreach (WorldLine divider in Dividers(map, layer, flights))
        {
            corners++;
            for (int i = 0; i + 3 < divider.xy.Length; i += 2) steps.BlockAcross(Cell(map, divider.xy, i), Cell(map, divider.xy, i + 2));
        }
        // Where each wall meets them: every wall against every way, at the same time (nothing is changed yet)
        var walls = new List<WorldLine>();
        foreach (WorldLine l in layer.lines) if (Impassable(l.kind)) walls.Add(l);
        var touched = new List<Vector2>[walls.Count];
        var passed = new List<Vector2>[walls.Count];
        System.Threading.Tasks.Parallel.For(0, walls.Count, w =>
        {
            WorldLine wall = walls[w];
            var touching = new List<Vector2>();
            var through = new List<Vector2>();
            foreach (WorldLine way in ways)
            {
                if (way.minE > wall.maxE || way.maxE < wall.minE || way.minN > wall.maxN || way.maxN < wall.minN) continue;
                for (int i = 0; i + 3 < wall.xy.Length; i += 2)
                    for (int j = 0; j + 3 < way.xy.Length; j += 2)
                    {
                        Vector2 a = Cell(map, wall.xy, i), b = Cell(map, wall.xy, i + 2), c = Cell(map, way.xy, j), d = Cell(map, way.xy, j + 2);
                        if (!Cross(a, b, c, d, out Vector2 p)) continue;
                        bool corner = way.kind == WorldLineKind.Stairs && AtEnd(map, wall, p, end) && AtEnd(map, way, p, end);
                        (corner ? touching : through).Add(p);
                    }
            }
            touched[w] = touching;
            passed[w] = through;
        });
        for (int w = 0; w < walls.Count; w++)
        {
            WorldLine wall = walls[w];
            List<Vector2> touching = touched[w], through = passed[w];
            foreach (Vector2 p in touching)
            {
                corners++;
                for (int i = 0; i + 3 < wall.xy.Length; i += 2)
                {
                    Vector2 a = Cell(map, wall.xy, i), b = Cell(map, wall.xy, i + 2);
                    int pieces = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(a, b) / 0.25f));
                    for (int k = 0; k < pieces; k++)
                    {
                        Vector2 p0 = Vector2.Lerp(a, b, (float)k / pieces), p1 = Vector2.Lerp(a, b, (k + 1f) / pieces), mid = (p0 + p1) / 2f;
                        if (Vector2.Distance(mid, p) > reach) continue;
                        bool open = false;
                        foreach (Vector2 q in through) if (Vector2.Distance(mid, q) <= reach) { open = true; break; }
                        if (!open) steps.BlockAcross(p0, p1);
                    }
                }
            }
        }
        return corners;
    }

    // The line between two flights of stairs side by side (stairs that turn back at a landing): the edge of the stairs,
    // drawn as thick as a wall, and nobody climbs over it from one flight to the other. flights: the map's stairs drawn
    // with steps (map metres)
    static List<WorldLine> Dividers(MapDefinition map, WorldLayer layer, List<Vector2[]> flights)
    {
        var found = new List<WorldLine>();
        foreach (WorldLine l in layer.lines)
        {
            if (l.kind != WorldLineKind.Stairs || l.xy.Length < 4) continue;
            Vector2 a = new Vector2(l.xy[0], l.xy[1]), b = new Vector2(l.xy[l.xy.Length - 2], l.xy[l.xy.Length - 1]);
            float length = Vector2.Distance(a, b);
            if (length < 2f) continue;
            Vector2 along = (b - a) / length;
            bool left = false, right = false, itself = false;
            foreach (Vector2[] flight in flights)
            {
                Vector2 c = flight[0], d = flight[flight.Length - 1], cd = d - c, mid = (c + d) / 2f;
                if (mid.x < l.minE - FlightMeters || mid.x > l.maxE + FlightMeters || mid.y < l.minN - FlightMeters || mid.y > l.maxN + FlightMeters) continue;
                mid -= a;
                if (Vector2.Distance(a, c) < 0.1f && Vector2.Distance(b, d) < 0.1f) { itself = true; break; }
                float off = along.x * mid.y - along.y * mid.x, at = Vector2.Dot(mid, along);
                if (Mathf.Abs(off) > FlightMeters || Mathf.Abs(off) < 0.5f || at < 0f || at > length) continue;
                if (cd.magnitude < 1f || Mathf.Abs(Vector2.Dot(cd.normalized, along)) < 0.95f) continue;
                if (off > 0f) left = true; else right = true;
            }
            if (left && right && !itself) found.Add(l);
        }
        return found;
    }
    const float FlightMeters = 2.5f;

    static bool AtEnd(MapDefinition map, WorldLine line, Vector2 p, float within) =>
        Vector2.Distance(p, Cell(map, line.xy, 0)) <= within || Vector2.Distance(p, Cell(map, line.xy, line.xy.Length - 2)) <= within;

    // The walls of the grid as it is now (after the tunnels and bridges have been opened)
    public static void Make(MapDefinition map, WorldLayer layer, List<Vector2[]> flights, float[,] speed)
    {
        GridSteps steps = GridSteps.For(speed);
        if (layer == null || steps == null) return;
        int rows = speed.GetLength(0), cols = speed.GetLength(1);
        var outlines = new List<float[]>();
        foreach (WorldLine line in layer.lines)
            if (Impassable(line.kind) || line.kind == WorldLineKind.Cliff) outlines.Add(line.xy);
        foreach (WorldLine divider in Dividers(map, layer, flights)) outlines.Add(divider.xy);
        foreach (WorldArea area in layer.areas) outlines.Add(area.xy);
        // Which pieces nobody steps over is most of the work, and needs nothing of the other lines: at the same time.
        var kept = new List<Vector4>[outlines.Count];
        System.Threading.Tasks.Parallel.For(0, outlines.Count, i => kept[i] = Pieces(map, outlines[i], steps, speed));
        Set(rows, cols, new WallLines(rows, cols, kept));
    }

    // The pieces of a line that no allowed step crosses (from x, y to z, w), or null
    static List<Vector4> Pieces(MapDefinition map, float[] xy, GridSteps steps, float[,] speed)
    {
        List<Vector4> kept = null;
        for (int i = 0; i + 3 < xy.Length; i += 2)
        {
            Vector2 a = Cell(map, xy, i), b = Cell(map, xy, i + 2);
            int pieces = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(a, b) / PieceCells));
            for (int k = 0; k < pieces; k++)
            {
                Vector2 p = Vector2.Lerp(a, b, (float)k / pieces), q = Vector2.Lerp(a, b, (k + 1f) / pieces);
                if (steps.AnyStepAcross(p, q, speed)) continue;
                (kept ?? (kept = new List<Vector4>())).Add(new Vector4(p.x, p.y, q.x, q.y));
            }
        }
        return kept;
    }

    // The course setter's own bridges (from x, y to z, w): a wall under one is no wall there (ForbiddenAreas.OpenBridges)
    List<Vector4> bridges = new List<Vector4>();
    public void SetBridges(List<Vector4> lines) => bridges = lines;

    bool UnderBridge(Vector2 at)
    {
        foreach (Vector4 b in bridges)
        {
            Vector2 a = new Vector2(b.x, b.y), ab = new Vector2(b.z, b.w) - a;
            Vector2 q = a + ab * Mathf.Clamp01(Vector2.Dot(at - a, ab) / Mathf.Max(1e-9f, ab.sqrMagnitude));
            if ((at - q).sqrMagnitude < 1f) return true;
        }
        return false;
    }

    // Whether the straight line from a to b crosses a wall
    public bool Crosses(Vector2 a, Vector2 b)
    {
        int x = Mathf.FloorToInt(a.x), y = Mathf.FloorToInt(a.y), ex = Mathf.FloorToInt(b.x), ey = Mathf.FloorToInt(b.y);
        Vector2 ab = b - a;
        int sx = ab.x > 0f ? 1 : -1, sy = ab.y > 0f ? 1 : -1;
        float dx = Mathf.Abs(ab.x) < 1e-6f ? float.MaxValue : 1f / Mathf.Abs(ab.x), dy = Mathf.Abs(ab.y) < 1e-6f ? float.MaxValue : 1f / Mathf.Abs(ab.y);
        float tx = Mathf.Abs(ab.x) < 1e-6f ? float.MaxValue : (sx > 0 ? x + 1 - a.x : a.x - x) * dx;
        float ty = Mathf.Abs(ab.y) < 1e-6f ? float.MaxValue : (sy > 0 ? y + 1 - a.y : a.y - y) * dy;
        for (int guard = 0; guard < 4096; guard++)
        {
            if (x >= 0 && y >= 0 && x < cols && y < rows)
                for (int i = from[y * cols + x], end = from[y * cols + x + 1]; i < end; i++)
                {
                    Vector4 w = walls[i];
                    if (Cross(a, b, new Vector2(w.x, w.y), new Vector2(w.z, w.w), out Vector2 at) && !UnderBridge(at)) return true;
                }
            if (x == ex && y == ey) return false;
            if (tx > 1f && ty > 1f) return false;
            if (tx < ty) { x += sx; tx += dx; }
            else { y += sy; ty += dy; }
        }
        return false;
    }

    // The nearest point on a wall within reach (at most 1 cell); false when there is none
    public bool Nearest(Vector2 p, float reach, out Vector2 at)
    {
        at = p;
        float best = reach * reach;
        bool any = false;
        for (int y = Mathf.FloorToInt(p.y - reach); y <= Mathf.FloorToInt(p.y + reach); y++)
            for (int x = Mathf.FloorToInt(p.x - reach); x <= Mathf.FloorToInt(p.x + reach); x++)
            {
                if (x < 0 || y < 0 || x >= cols || y >= rows) continue;
                for (int i = from[y * cols + x], end = from[y * cols + x + 1]; i < end; i++)
                {
                    Vector4 w = walls[i];
                    Vector2 a = new Vector2(w.x, w.y), ab = new Vector2(w.z, w.w) - a;
                    Vector2 q = a + ab * Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(1e-9f, ab.sqrMagnitude));
                    float d = (p - q).sqrMagnitude;
                    if (d >= best || UnderBridge(q)) continue;
                    best = d;
                    at = q;
                    any = true;
                }
            }
        return any;
    }

    // Whether the lines a-b and c-d cross (or touch), and where
    public static bool Cross(Vector2 a, Vector2 b, Vector2 c, Vector2 d, out Vector2 at)
    {
        at = a;
        float rx = b.x - a.x, ry = b.y - a.y, sx = d.x - c.x, sy = d.y - c.y;
        float det = rx * sy - ry * sx;
        if (Mathf.Abs(det) < 1e-9f) return false;
        float t = ((c.x - a.x) * sy - (c.y - a.y) * sx) / det, u = ((c.x - a.x) * ry - (c.y - a.y) * rx) / det;
        if (t < 0f || t > 1f || u < 0f || u > 1f) return false;
        at = new Vector2(a.x + rx * t, a.y + ry * t);
        return true;
    }
}
