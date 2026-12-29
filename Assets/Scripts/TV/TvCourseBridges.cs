using System;
using System.Collections.Generic;
using MapImport;

// The bridges a course setter draws in the course builder, in the 3D world (2026-12-28, Anders: "när man gör en egen bro
// när man gör banan ... så finns den inte i 3d"). What is built depends on what the bridge crosses and how wide it is:
//  - a stream, a ditch, a marsh or a little water: a footbridge of a few planks on the ground, without railings ("spång");
//  - a pond or a river: a wooden bridge with handrails, on posts down in the water;
//  - a lake or a wide river: a solid bridge, broad, with a steel railing, on concrete piers;
//  - nothing wet (a fence, a wall, a cliff): a wooden walkway with handrails, and the fence has an opening for it.
// The deck is built where the bridge crosses something, with a metre or two of land at either end; a line drawn far out
// over dry land is only a way there. An end left out in the water is led on to the shore. Worked out from the map and the
// course alone, so every piece of the world and every player gets the same. Plain C#.
public static class TvCourseBridges
{
    public const float PlankWater = 5f;      // metres of open water a plank footbridge reaches over
    public const float WoodWater = 20f;      // ... and a wooden bridge; wider than this it is a solid one

    const float Step = 0.5f;
    const float SplitDry = 10f;              // dry land longer than this between two crossings (an island): two bridges

    // The bridges' lines (e0, n0, e1, n1, ... in the map's metres), as drawn, with ends in the water led on to land
    public static List<float[]> Ways(WorldLayer layer, bool sprint, List<float[]> drawn)
    {
        var ways = new List<float[]>();
        if (drawn == null || layer == null) return ways;
        float reach = sprint ? 6f : 20f;
        foreach (float[] xy in drawn)
        {
            if (xy == null || xy.Length < 4) continue;
            var c = new List<float>(xy);
            float end = Ashore(layer, c[c.Count - 4], c[c.Count - 3], c[c.Count - 2], c[c.Count - 1], reach);
            if (end > 0f) Lead(c, c.Count - 4, c.Count - 2, end);
            float start = Ashore(layer, c[2], c[3], c[0], c[1], reach);
            if (start > 0f) Lead(c, 2, 0, start);
            ways.Add(c.ToArray());
        }
        return ways;
    }

    static void Lead(List<float> c, int from, int to, float metres)
    {
        float dx = c[to] - c[from], dz = c[to + 1] - c[from + 1], l = (float)Math.Sqrt(dx * dx + dz * dz);
        c[to] += dx / l * metres;
        c[to + 1] += dz / l * metres;
    }

    // How far beyond its end (from a on to b) a bridge has to go to have a metre and a half of land under it; 0 when it
    // has that already, or when there is no land within reach
    static float Ashore(WorldLayer layer, float ax, float az, float bx, float bz, float reach)
    {
        float dx = bx - ax, dz = bz - az, l = (float)Math.Sqrt(dx * dx + dz * dz);
        if (l < 0.01f) return 0f;
        dx /= l; dz /= l;
        float dry = 0f;
        for (float s = -Math.Min(1.5f, l); s <= reach; s += 0.25f)
        {
            dry = Water(layer, bx + dx * s, bz + dz * s) ? 0f : dry + 0.25f;
            if (dry >= 1.5f) return Math.Max(0f, s);
        }
        return 0f;
    }

    static bool Water(WorldLayer layer, float e, float n) => (layer.At(e, n) & WorldCell.BaseMask) == WorldCell.Water;

    // The decks to build. known: the map's own bridges, which already stand there
    public static List<TvBridges.Span> Make(WorldLayer layer, bool sprint, List<float[]> drawn, List<float[]> known)
    {
        var spans = new List<TvBridges.Span>();
        foreach (float[] way in Ways(layer, sprint, drawn)) Decks(layer, way, known, spans);
        return spans;
    }

    // From the map and its town (or null: a forest map)
    public static List<TvBridges.Span> Make(WorldLayer layer, TvTown town, List<float[]> drawn)
    {
        if (layer == null || drawn == null || drawn.Count == 0) return new List<TvBridges.Span>();
        var known = new List<float[]>();
        if (town != null) known.AddRange(town.bridges);
        else foreach (TvBridges.Span s in TvBridges.Forest(layer)) known.Add(s.xy);
        return Make(layer, town != null, drawn, known);
    }

    static void Decks(WorldLayer layer, float[] c, List<float[]> known, List<TvBridges.Span> spans)
    {
        int n = c.Length / 2;
        var along = new float[n];
        for (int i = 1; i < n; i++) along[i] = along[i - 1] + Length(c[2 * i] - c[2 * i - 2], c[2 * i + 1] - c[2 * i - 1]);
        float total = along[n - 1];
        if (total < 0.5f) return;
        int count = Math.Max(2, (int)Math.Ceiling(total / Step) + 1);
        // What each half metre of it crosses: 1 something wet, 2 open water, 4 something in the way on dry land
        var what = new byte[count];
        void Mark(float s, float half, byte bit)
        {
            int a = Math.Max(0, (int)Math.Floor((s - half) / total * (count - 1))), b = Math.Min(count - 1, (int)Math.Ceiling((s + half) / total * (count - 1)));
            for (int k = a; k <= b; k++) what[k] |= bit;
        }
        for (int k = 0; k < count; k++)
        {
            At(c, along, total * k / (count - 1), out float x, out float z);
            byte cell = layer.At(x, z);
            int ground = cell & WorldCell.BaseMask;
            if (ground == WorldCell.Water) what[k] |= 3;
            else if ((cell & WorldCell.Marsh) != 0) what[k] |= 1;
            else if (ground == WorldCell.Impassable) what[k] |= 4;
        }
        foreach (WorldLine l in layer.lines)
        {
            float half;
            byte bit = 1;
            switch (l.kind)
            {
                case WorldLineKind.Stream: half = 1.4f; break;
                case WorldLineKind.SmallStream: half = 0.9f; break;
                case WorldLineKind.Ditch: half = 0.7f; break;
                case WorldLineKind.NarrowMarsh: half = 1.3f; break;
                case WorldLineKind.Fence: case WorldLineKind.HighFence: case WorldLineKind.Wall: case WorldLineKind.HighWall:
                case WorldLineKind.Hedge: half = 0.5f; bit = 4; break;
                case WorldLineKind.Cliff: case WorldLineKind.SmallCliff: half = 4f; bit = 4; break;
                default: continue;
            }
            if (l.xy == null) continue;
            for (int i = 0; i + 1 < n; i++)
            {
                float ax = c[2 * i], az = c[2 * i + 1], bx = c[2 * i + 2], bz = c[2 * i + 3];
                if (l.maxE < Math.Min(ax, bx) || l.minE > Math.Max(ax, bx) || l.maxN < Math.Min(az, bz) || l.minN > Math.Max(az, bz)) continue;
                for (int q = 0; q + 3 < l.xy.Length; q += 2)
                    if (Cross(ax, az, bx, bz, l.xy[q], l.xy[q + 1], l.xy[q + 2], l.xy[q + 3], out float t)) Mark(along[i] + t * (along[i + 1] - along[i]), half, bit);
            }
        }
        // A bridge over water is no bridge over the fence or the edge drawn along its shore
        bool any = false, wet = false;
        foreach (byte w in what) { any |= w != 0; wet |= (w & 1) != 0; }
        float ds = total / (count - 1);
        if (!any) { Deck(c, along, 0f, total, 0f, false, known, spans); return; }
        for (int k = 0; k < count;)
        {
            if (what[k] == 0) { k++; continue; }
            // On until the dry land after it is longer than SplitDry
            int last = k;
            for (int j = k; j < count && (j - last) * ds <= SplitDry; j++) if (what[j] != 0) last = j;
            float water = 0f, run = 0f;
            bool isWet = false;
            for (int j = k; j <= last; j++)
            {
                run = (what[j] & 2) != 0 ? run + ds : 0f;
                water = Math.Max(water, run);
                isWet |= (what[j] & 1) != 0;
            }
            float land = water > WoodWater ? 3f : 2f;
            Deck(c, along, Math.Max(0f, k * ds - land), Math.Min(total, last * ds + land), water, isWet, known, spans);
            k = last + 1;
        }
    }

    // The deck from s0 to s1 along the bridge. water: the widest open water it crosses
    static void Deck(float[] c, float[] along, float s0, float s1, float water, bool wet, List<float[]> known, List<TvBridges.Span> spans)
    {
        if (s1 - s0 < 1f) return;
        // The map's own bridge stands here already
        int on = 0, asked = 0;
        for (float s = s0; s <= s1; s += 1f, asked++)
        {
            At(c, along, s, out float x, out float z);
            if (TvBridges.OnLine(known, x, z, 2.5f)) on++;
        }
        if (on * 5 >= asked * 3) return;
        var xy = new List<float>();
        void Add(float x, float z)
        {
            int k = xy.Count;
            if (k >= 2 && Length(x - xy[k - 2], z - xy[k - 1]) < 0.3f) return;
            xy.Add(x); xy.Add(z);
        }
        At(c, along, s0, out float px, out float pz);
        Add(px, pz);
        for (int i = 1; i + 1 < along.Length; i++) if (along[i] > s0 + 0.3f && along[i] < s1 - 0.3f) Add(c[2 * i], c[2 * i + 1]);
        At(c, along, s1, out px, out pz);
        Add(px, pz);
        if (xy.Count < 4) return;
        int flags = TvBridges.Course | TvBridges.Wood;
        float width = 2f;
        if (water > WoodWater) { flags = TvBridges.Course | TvBridges.Solid; width = 3.2f; }
        else if (wet && water <= PlankWater) { flags |= TvBridges.Plank; width = 1.2f; }
        if (water > 0f) flags |= TvBridges.OverWater;
        spans.Add(new TvBridges.Span { xy = xy.ToArray(), width = width, flags = flags });
    }

    static void At(float[] c, float[] along, float s, out float x, out float z)
    {
        int i = 0;
        while (i + 2 < along.Length && along[i + 1] < s) i++;
        float l = along[i + 1] - along[i], t = l < 1e-4f ? 0f : Math.Max(0f, Math.Min(1f, (s - along[i]) / l));
        x = c[2 * i] + (c[2 * i + 2] - c[2 * i]) * t;
        z = c[2 * i + 1] + (c[2 * i + 3] - c[2 * i + 1]) * t;
    }

    static float Length(float x, float z) => (float)Math.Sqrt(x * x + z * z);

    static bool Cross(float ax, float ay, float bx, float by, float cx, float cy, float dx, float dy, out float t)
    {
        t = 0f;
        float rx = bx - ax, ry = by - ay, sx = dx - cx, sy = dy - cy, den = rx * sy - ry * sx;
        if (Math.Abs(den) < 1e-6f) return false;
        t = ((cx - ax) * sy - (cy - ay) * sx) / den;
        float u = ((cx - ax) * ry - (cy - ay) * rx) / den;
        return t >= 0f && t <= 1f && u >= 0f && u <= 1f;
    }

    // A line of the map (in any metres) without the parts within reach of the decks: a fence has an opening where a bridge
    // goes through it. The line itself when it is clear of them all.
    public static List<float[]> Without(float[] xy, List<(float[] line, float reach)> decks)
    {
        var whole = new List<float[]> { xy };
        if (decks == null || decks.Count == 0) return whole;
        bool near = false;
        foreach (var d in decks)
            for (int q = 0; q + 3 < xy.Length && !near; q += 2)
                for (int i = 0; i + 3 < d.line.Length && !near; i += 2)
                    near = Math.Min(xy[q], xy[q + 2]) < Math.Max(d.line[i], d.line[i + 2]) + d.reach && Math.Max(xy[q], xy[q + 2]) > Math.Min(d.line[i], d.line[i + 2]) - d.reach
                        && Math.Min(xy[q + 1], xy[q + 3]) < Math.Max(d.line[i + 1], d.line[i + 3]) + d.reach && Math.Max(xy[q + 1], xy[q + 3]) > Math.Min(d.line[i + 1], d.line[i + 3]) - d.reach;
        if (!near) return whole;
        var parts = new List<float[]>();
        var part = new List<float>();
        bool cut = false;
        void End() { if (part.Count >= 4) parts.Add(part.ToArray()); part = new List<float>(); }
        for (int q = 0; q + 3 < xy.Length; q += 2)
        {
            float ax = xy[q], az = xy[q + 1], bx = xy[q + 2], bz = xy[q + 3];
            int steps = Math.Max(1, (int)Math.Ceiling(Length(bx - ax, bz - az) / 0.2f));
            for (int k = 0; k <= steps; k++)
            {
                float x = ax + (bx - ax) * k / steps, z = az + (bz - az) * k / steps;
                bool inside = false;
                foreach (var d in decks) if (TvBridges.OnLine(d.line, x, z, d.reach)) { inside = true; break; }
                if (inside)
                {
                    if (!cut && k > 0) { part.Add(x); part.Add(z); }
                    if (!cut) End();
                    cut = true;
                    continue;
                }
                // (its corners, and where an opening ends)
                if (cut || k == 0 && part.Count == 0 || k == steps) { part.Add(x); part.Add(z); }
                cut = false;
            }
        }
        End();
        return parts;
    }
}
