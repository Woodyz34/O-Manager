using System;
using System.Collections.Generic;

// Makes a plainer copy of a shape for further away (2026-12-23, Anders: nicer 3D that needs less power): two corners at a
// time are drawn together where it changes the outline the least (quadric error metrics, Garland & Heckbert 1997), until
// the next step would move the surface more than maxError metres. A street lamp of 310 triangles keeps its form with 60,
// a sitting person of 3100 with some hundreds, and nobody sees the difference where RunThings changes over.
// Triangles with a picture (leaves, bark) are left as they are. Plain C#, run on background threads.
public static class TvPlainer
{
    const double SeamWeight = 0.3;      // how much an edge between two colours holds on (1: as a face's outline)

    struct Quadric
    {
        double a, b, c, d, e, f, g, h, i, j;

        public void AddPlane(double nx, double ny, double nz, double w0, double w)
        {
            a += w * nx * nx; b += w * nx * ny; c += w * nx * nz; d += w * nx * w0;
            e += w * ny * ny; f += w * ny * nz; g += w * ny * w0;
            h += w * nz * nz; i += w * nz * w0; j += w * w0 * w0;
        }

        public void Add(in Quadric q)
        {
            a += q.a; b += q.b; c += q.c; d += q.d; e += q.e; f += q.f; g += q.g; h += q.h; i += q.i; j += q.j;
        }

        public double At(double x, double y, double z) =>
            Math.Max(0.0, a * x * x + 2 * b * x * y + 2 * c * x * z + 2 * d * x + e * y * y + 2 * f * y * z + 2 * g * y + h * z * z + 2 * i * z + j);
    }

    // Drawing q into p, and how many times the two had been moved when its cost was worked out
    struct Step
    {
        public double cost;
        public int p, q, stampP, stampQ;

        public bool Before(in Step o) => cost != o.cost ? cost < o.cost : p != o.p ? p < o.p : q < o.q;
    }

    // The cheapest step first
    class Heap
    {
        Step[] a;
        public int Count;

        public Heap(int room) { a = new Step[Math.Max(16, room)]; }

        public void Add(in Step s)
        {
            if (Count == a.Length) Array.Resize(ref a, a.Length * 2);
            int i = Count++;
            while (i > 0)
            {
                int up = (i - 1) >> 1;
                if (!s.Before(a[up])) break;
                a[i] = a[up];
                i = up;
            }
            a[i] = s;
        }

        public Step Take()
        {
            Step top = a[0], s = a[--Count];
            int i = 0;
            while (true)
            {
                int k = 2 * i + 1;
                if (k >= Count) break;
                if (k + 1 < Count && a[k + 1].Before(a[k])) k++;
                if (!a[k].Before(s)) break;
                a[i] = a[k];
                i = k;
            }
            a[i] = s;
            return top;
        }
    }

    // A tree for the far end of the view (2026-12-23): one leaf card of every few, each larger by as much, so the crown
    // covers as much sky with a third of the corners, and the trunk without its branches. leaf: which atlas tiles are cards.
    public static TvShape Thin(TvShape shape, int oneOf, Func<int, bool> leaf)
    {
        int n = shape.positions.Length / 3;
        var root = new int[n];
        for (int i = 0; i < n; i++) root[i] = i;
        int Root(int i) { while (root[i] != i) i = root[i] = root[root[i]]; return i; }
        bool Leaf(int i) => leaf((int)Math.Floor(shape.uvs[i * 3 + 2] + 0.5f));
        int[] t = shape.triangles;
        for (int i = 0; i < t.Length; i += 3)
        {
            root[Root(t[i + 1])] = Root(t[i]);
            root[Root(t[i + 2])] = Root(t[i]);
        }
        // Each part's area; the thickest bark is the trunk
        var area = new float[n];
        float trunk = 0f;
        for (int i = 0; i < t.Length; i += 3)
        {
            int r = Root(t[i]);
            area[r] += Area(shape.positions, t[i], t[i + 1], t[i + 2]);
            if (!Leaf(r) && area[r] > trunk) trunk = area[r];
        }
        var middle = new float[n * 3];
        var corners = new int[n];
        for (int i = 0; i < n; i++)
        {
            int r = Root(i);
            corners[r]++;
            for (int k = 0; k < 3; k++) middle[r * 3 + k] += shape.positions[i * 3 + k];
        }
        // (in the order they were made, which goes round the crown and up it, so the ones left are spread as evenly)
        var stays = new bool[n];
        int seen = 0;
        for (int i = 0; i < n; i++)
        {
            int r = Root(i);
            if (r != i && stays[r]) continue;
            if (corners[r] == 0) continue;
            stays[r] = Leaf(r) ? seen++ % oneOf == oneOf / 2 : area[r] > trunk * 0.2f;
            for (int k = 0; k < 3; k++) middle[r * 3 + k] /= corners[r];
            corners[r] = 0;         // looked at
        }
        float grow = (float)Math.Sqrt(oneOf) * 0.94f;
        var to = new int[n];
        var from = new List<int>();
        for (int i = 0; i < n; i++)
        {
            to[i] = -1;
            if (!stays[Root(i)]) continue;
            to[i] = from.Count;
            from.Add(i);
        }
        var made = new TvShape { positions = new float[from.Count * 3], normals = new float[from.Count * 3], colors = new byte[from.Count * 3], uvs = new float[from.Count * 3] };
        for (int j = 0; j < from.Count; j++)
        {
            int i = from[j], r = Root(i);
            float g = Leaf(r) ? grow : 1f;
            for (int k = 0; k < 3; k++)
            {
                made.positions[j * 3 + k] = middle[r * 3 + k] + (shape.positions[i * 3 + k] - middle[r * 3 + k]) * g;
                made.normals[j * 3 + k] = shape.normals[i * 3 + k];
                made.colors[j * 3 + k] = shape.colors[i * 3 + k];
                made.uvs[j * 3 + k] = shape.uvs[i * 3 + k];
            }
        }
        var tri = new List<int>();
        for (int i = 0; i < t.Length; i += 3)
            if (to[t[i]] >= 0) { tri.Add(to[t[i]]); tri.Add(to[t[i + 1]]); tri.Add(to[t[i + 2]]); }
        made.triangles = tri.ToArray();
        return made;
    }

    static float Area(float[] p, int a, int b, int c)
    {
        float ux = p[b * 3] - p[a * 3], uy = p[b * 3 + 1] - p[a * 3 + 1], uz = p[b * 3 + 2] - p[a * 3 + 2];
        float vx = p[c * 3] - p[a * 3], vy = p[c * 3 + 1] - p[a * 3 + 1], vz = p[c * 3 + 2] - p[a * 3 + 2];
        float x = uy * vz - uz * vy, y = uz * vx - ux * vz, z = ux * vy - uy * vx;
        return (float)Math.Sqrt(x * x + y * y + z * z) * 0.5f;
    }

    // Null when hardly anything can be taken away
    public static TvShape Make(TvShape shape, float maxError)
    {
        int corners = shape.positions.Length / 3, faces = shape.triangles.Length / 3;
        if (faces < 24) return null;
        int[] tri = shape.triangles;

        // The places: corners at the same spot are one
        var places = new Dictionary<(int, int, int), int>(corners);
        var at = new int[corners];
        var px = new List<double>(corners); var py = new List<double>(corners); var pz = new List<double>(corners);
        for (int v = 0; v < corners; v++)
        {
            float x = shape.positions[3 * v], y = shape.positions[3 * v + 1], z = shape.positions[3 * v + 2];
            var key = ((int)Math.Round(x * 2000f), (int)Math.Round(y * 2000f), (int)Math.Round(z * 2000f));
            if (!places.TryGetValue(key, out int p))
            {
                p = px.Count;
                places[key] = p;
                px.Add(x); py.Add(y); pz.Add(z);
            }
            at[v] = p;
        }
        int count = px.Count;
        var spots = new int[tri.Length];
        var alive = new bool[faces];
        var kept = new bool[faces];                    // with a picture: never changed
        var held = new bool[count];                    // its corners stay
        var around = new List<int>[count];
        for (int p = 0; p < count; p++) around[p] = new List<int>(6);
        int left = 0;
        for (int f = 0; f < faces; f++)
        {
            int a = at[tri[3 * f]], b = at[tri[3 * f + 1]], c = at[tri[3 * f + 2]];
            spots[3 * f] = a; spots[3 * f + 1] = b; spots[3 * f + 2] = c;
            if (a == b || b == c || a == c) continue;
            alive[f] = true;
            left++;
            around[a].Add(f); around[b].Add(f); around[c].Add(f);
            if (shape.uvs != null && shape.uvs[3 * tri[3 * f] + 2] > -0.5f)
            {
                kept[f] = true;
                held[a] = held[b] = held[c] = true;
            }
        }
        int before = left;

        // What moving each place costs: its faces' planes, weighed by their size, and the free edges and colour seams
        var cost = new Quadric[count];
        var weight = new double[count];
        var edges = new Dictionary<long, (int first, int uses, bool seam)>(faces * 2);
        for (int f = 0; f < faces; f++)
        {
            if (!alive[f]) continue;
            if (!Normal(f, out double nx, out double ny, out double nz, out double area)) continue;
            double w0 = -(nx * px[spots[3 * f]] + ny * py[spots[3 * f]] + nz * pz[spots[3 * f]]);
            for (int k = 0; k < 3; k++)
            {
                int p = spots[3 * f + k], q = spots[3 * f + (k + 1) % 3];
                cost[p].AddPlane(nx, ny, nz, w0, area);
                weight[p] += area;
                long key = p < q ? ((long)p << 32) | (uint)q : ((long)q << 32) | (uint)p;
                if (edges.TryGetValue(key, out var e)) edges[key] = (e.first, e.uses + 1, e.seam || !SameColor(e.first, f));
                else edges[key] = (f, 1, false);
            }
        }
        foreach (var pair in edges)
        {
            var e = pair.Value;
            if (e.uses == 2 && !e.seam) continue;
            int p = (int)(pair.Key >> 32), q = (int)(pair.Key & 0xffffffff);
            if (!Normal(e.first, out double nx, out double ny, out double nz, out double area)) continue;
            // A wall through the edge, square to the face, holds it in place
            double ex = px[q] - px[p], ey = py[q] - py[p], ez = pz[q] - pz[p];
            double cx = ey * nz - ez * ny, cy = ez * nx - ex * nz, cz = ex * ny - ey * nx, l = Math.Sqrt(cx * cx + cy * cy + cz * cz);
            if (l < 1e-12) continue;
            cx /= l; cy /= l; cz /= l;
            double w = area * (e.uses == 1 ? 1.0 : SeamWeight), w0 = -(cx * px[p] + cy * py[p] + cz * pz[p]);
            cost[p].AddPlane(cx, cy, cz, w0, w);
            cost[q].AddPlane(cx, cy, cz, w0, w);
        }

        // The cheapest edge first; an entry whose ends have changed since is looked at again
        var queue = new Heap(edges.Count * 2);
        var stamp = new int[count];
        foreach (long key in edges.Keys) Offer((int)(key >> 32), (int)(key & 0xffffffff));
        double limit = (double)maxError * maxError;
        while (queue.Count > 0)
        {
            Step best = queue.Take();
            int p = best.p, q = best.q;
            if (stamp[p] != best.stampP || stamp[q] != best.stampQ || around[p].Count == 0 || around[q].Count == 0) continue;
            if (best.cost > limit) break;
            Target(p, q, out double tx, out double ty, out double tz);
            if (Turns(p, q, tx, ty, tz) || Turns(q, p, tx, ty, tz)) continue;
            // q is drawn into p
            px[p] = tx; py[p] = ty; pz[p] = tz;
            cost[p].Add(cost[q]);
            weight[p] += weight[q];
            foreach (int f in around[q])
            {
                if (!alive[f]) continue;
                bool both = false;
                for (int k = 0; k < 3; k++) if (spots[3 * f + k] == p) both = true;
                if (both) { alive[f] = false; left--; continue; }
                for (int k = 0; k < 3; k++) if (spots[3 * f + k] == q) spots[3 * f + k] = p;
                around[p].Add(f);
            }
            around[q].Clear();
            around[p].RemoveAll(f => !alive[f]);
            stamp[p]++;
            stamp[q]++;
            foreach (int f in around[p])
                for (int k = 0; k < 3; k++)
                {
                    int o = spots[3 * f + k];
                    if (o != p) Offer(p, o);
                }
        }
        if (left > before * 0.8f) return null;
        return Done();

        bool SameColor(int f, int g)
        {
            byte[] c = shape.colors;
            int a = 3 * tri[3 * f], b = 3 * tri[3 * g];
            return Math.Abs(c[a] - c[b]) + Math.Abs(c[a + 1] - c[b + 1]) + Math.Abs(c[a + 2] - c[b + 2]) < 40;
        }

        bool Normal(int f, out double nx, out double ny, out double nz, out double area)
        {
            int a = spots[3 * f], b = spots[3 * f + 1], c = spots[3 * f + 2];
            Cross(px[a], py[a], pz[a], px[b], py[b], pz[b], px[c], py[c], pz[c], out nx, out ny, out nz);
            double l = Math.Sqrt(nx * nx + ny * ny + nz * nz);
            area = l * 0.5;
            if (l < 1e-14) return false;
            nx /= l; ny /= l; nz /= l;
            return true;
        }

        // Where the two meet: the better of the ends and the middle. Nobody moves a place that a picture hangs on.
        double Target(int p, int q, out double x, out double y, out double z)
        {
            x = px[p]; y = py[p]; z = pz[p];
            double best = cost[p].At(x, y, z) + cost[q].At(x, y, z);
            if (held[p]) return best;
            double c = cost[p].At(px[q], py[q], pz[q]) + cost[q].At(px[q], py[q], pz[q]);
            if (c < best) { best = c; x = px[q]; y = py[q]; z = pz[q]; }
            double mx = (px[p] + px[q]) / 2, my = (py[p] + py[q]) / 2, mz = (pz[p] + pz[q]) / 2;
            c = cost[p].At(mx, my, mz) + cost[q].At(mx, my, mz);
            if (c < best) { best = c; x = mx; y = my; z = mz; }
            return best;
        }

        void Offer(int p, int q)
        {
            if (held[q]) { if (held[p]) return; int s = p; p = q; q = s; }
            double c = Target(p, q, out _, out _, out _) / Math.Max(1e-12, weight[p] + weight[q]);
            queue.Add(new Step { cost = c, p = p, q = q, stampP = stamp[p], stampQ = stamp[q] });
        }

        // Whether a face round p would be turned over, or become a splinter, when p moves to (x, y, z)
        bool Turns(int p, int other, double x, double y, double z)
        {
            foreach (int f in around[p])
            {
                if (!alive[f]) continue;
                int a = spots[3 * f], b = spots[3 * f + 1], c = spots[3 * f + 2];
                if (a == other || b == other || c == other) continue;
                Cross(px[a], py[a], pz[a], px[b], py[b], pz[b], px[c], py[c], pz[c], out double ax, out double ay, out double az);
                double ox = a == p ? x : px[a], oy = a == p ? y : py[a], oz = a == p ? z : pz[a];
                double qx = b == p ? x : px[b], qy = b == p ? y : py[b], qz = b == p ? z : pz[b];
                double rx = c == p ? x : px[c], ry = c == p ? y : py[c], rz = c == p ? z : pz[c];
                Cross(ox, oy, oz, qx, qy, qz, rx, ry, rz, out double bx, out double by, out double bz);
                double was = Math.Sqrt(ax * ax + ay * ay + az * az), now = Math.Sqrt(bx * bx + by * by + bz * bz);
                if (ax * bx + ay * by + az * bz < 0.2 * was * now) return true;
            }
            return false;
        }

        TvShape Done()
        {
            var known = new Dictionary<(int, int, int), int>();
            var p2 = new List<float>(); var n2 = new List<float>(); var c2 = new List<byte>(); var t2 = new List<int>();
            List<float> u2 = shape.uvs != null ? new List<float>() : null;
            for (int f = 0; f < faces; f++)
            {
                if (!alive[f]) continue;
                bool ok = Normal(f, out double nx, out double ny, out double nz, out _);
                for (int k = 0; k < 3; k++)
                {
                    int v = tri[3 * f + k], p = spots[3 * f + k];
                    float vx = shape.normals[3 * v], vy = shape.normals[3 * v + 1], vz = shape.normals[3 * v + 2];
                    // A corner's own normal while it still fits the face; the builder's faces may be wound either way
                    if (ok && !kept[f])
                    {
                        double d = vx * nx + vy * ny + vz * nz, s = d < 0 ? -1 : 1;
                        if (Math.Abs(d) < 0.55) { vx = (float)(nx * s); vy = (float)(ny * s); vz = (float)(nz * s); }
                    }
                    int normal = ((int)Math.Round(vx * 15f) + 16) << 10 | ((int)Math.Round(vy * 15f) + 16) << 5 | ((int)Math.Round(vz * 15f) + 16);
                    int color = kept[f] ? -1 - v : shape.colors[3 * v] << 16 | shape.colors[3 * v + 1] << 8 | shape.colors[3 * v + 2];
                    if (!known.TryGetValue((p, normal, color), out int to))
                    {
                        to = p2.Count / 3;
                        known[(p, normal, color)] = to;
                        p2.Add((float)px[p]); p2.Add((float)py[p]); p2.Add((float)pz[p]);
                        n2.Add(vx); n2.Add(vy); n2.Add(vz);
                        c2.Add(shape.colors[3 * v]); c2.Add(shape.colors[3 * v + 1]); c2.Add(shape.colors[3 * v + 2]);
                        if (u2 != null) { u2.Add(shape.uvs[3 * v]); u2.Add(shape.uvs[3 * v + 1]); u2.Add(shape.uvs[3 * v + 2]); }
                    }
                    t2.Add(to);
                }
            }
            return new TvShape { positions = p2.ToArray(), normals = n2.ToArray(), colors = c2.ToArray(), triangles = t2.ToArray(), uvs = u2?.ToArray() };
        }
    }

    static void Cross(double ax, double ay, double az, double bx, double by, double bz, double cx, double cy, double cz, out double nx, out double ny, out double nz)
    {
        double ux = bx - ax, uy = by - ay, uz = bz - az, vx = cx - ax, vy = cy - ay, vz = cz - az;
        nx = uy * vz - uz * vy; ny = uz * vx - ux * vz; nz = ux * vy - uy * vx;
    }
}
