using System;

// What the town's houses hide from the runner (2026-12-30, Anders: "vi ska ju fortfarande bara rendera saker som visas på
// skärmen och det som inte syns behöver vi inte ha koll på"). Until now everything inside the picture was sent to the
// graphics card, also the gardens, cars, trees and whole blocks behind the house in front; the card then found out,
// triangle by triangle, that nothing of it was to be seen.
//
// Seen from above: Rays rays go out from the eyes, and for each it is worked out how steeply one must
// look up to see over the house walls met on the way, within each of some distances (Rings). A thing is hidden when, over its
// whole width, its top lies under that line of sight. Only the walls that turn their outside to the runner count, up to their
// eaves; roofs, passages, bridges, hedges and hills hide nothing here.
//
// The answer must hold for a while as the runner moves on (it is worked out beside the game, and the lists of copies are kept
// some tenths of a second, RunView): each opening between two walls is made wider by what a step of Step metres could bring into sight there.
//
// No Unity in here, so it can be tried outside the game.
public class RunHides
{
    public const int Rays = 2048;
    const int Mask = Rays - 1;
    const float PerRadian = Rays / (2f * (float)Math.PI);
    // m: out to each of these, what the walls so far hide
    static readonly float[] Rings = { 4f, 6f, 9f, 13f, 18f, 25f, 35f, 48f, 66f, 90f, 122f, 165f };
    const float Never = -1e9f;              // nothing hides anything along this ray

    // The answer is good for eyes at most this far from where it was worked out (all round, so the runner may turn as they like)
    public const float Step = 1f, StepUp = 0.4f;

    // A wall: ax, az, bx, bz, its top. Out of the house is to the right of a to b
    public const int WallSize = 5;

    readonly float[][] over = new float[Rings.Length][];    // how steep one must look to see over the walls within the ring
    readonly float[][] open = new float[Rings.Length][];    // the same with the openings made wider
    readonly float[] at = new float[Rays];                  // how far off the wall that hides is (Close)
    readonly float[] cos = new float[Rays], sin = new float[Rays];
    float ex, ey, ez;
    bool any;

    public bool Any => any;                 // false: nothing is hidden

    public RunHides()
    {
        for (int k = 0; k < Rings.Length; k++) { over[k] = new float[Rays]; open[k] = new float[Rays]; }
        for (int i = 0; i < Rays; i++) { cos[i] = (float)Math.Cos((i + 0.5) / PerRadian); sin[i] = (float)Math.Sin((i + 0.5) / PerRadian); }
    }

    public void Begin(float x, float y, float z)
    {
        ex = x; ey = y + StepUp; ez = z;
        foreach (float[] ring in over) Array.Fill(ring, Never);
        any = false;
    }

    // walls: a piece's (WallSize numbers each)
    public void Add(float[] walls)
    {
        float furthest = Rings[Rings.Length - 1];
        for (int w = 0; w + WallSize <= walls.Length; w += WallSize)
        {
            float ax = walls[w] - ex, az = walls[w + 1] - ez, bx = walls[w + 2] - ex, bz = walls[w + 3] - ez;
            // Its inside: the runner is behind it, and it is not drawn from there
            float turn = ax * bz - az * bx;
            if (turn >= 0f) continue;
            float dx = bx - ax, dz = bz - az, len = (float)Math.Sqrt(dx * dx + dz * dz);
            if (len < 0.05f) continue;
            float off = -turn / len;                // how far the runner stands from the wall's line
            if (off < 0.05f || off > furthest) continue;
            // From b to a the angle grows
            float a0 = (float)Math.Atan2(bz, bx), a1 = (float)Math.Atan2(az, ax);
            if (a1 < a0) a1 += 2f * (float)Math.PI;
            int i0 = (int)Math.Ceiling(a0 * PerRadian - 0.5f), i1 = (int)Math.Floor(a1 * PerRadian - 0.5f);
            float nx = -dz / len, nz = dx / len;    // straight from the runner to the wall's line
            if (nx * ax + nz * az < 0f) { nx = -nx; nz = -nz; }
            float up = walls[w + 4] - ey;
            for (int i = i0; i <= i1; i++)
            {
                int r = i & Mask;
                float along = cos[r] * nx + sin[r] * nz;
                if (along < 1e-4f) continue;
                float d = off / along;
                if (d >= furthest) continue;
                int k = 0;
                while (Rings[k] < d) k++;
                // (a step back lowers it, and so does a step forward for one lower than the eyes)
                float steep = up / (up > 0f ? d + Step : Math.Max(0.1f, d - Step));
                if (steep > over[k][r]) over[k][r] = steep;
                any = true;
            }
        }
    }

    // Once all the walls are in
    public void End()
    {
        stamp++;
        if (!any) return;
        Array.Fill(at, 0f);
        for (int k = 0; k < Rings.Length; k++)
        {
            float[] now = over[k], before = k > 0 ? over[k - 1] : null, wide = open[k];
            float from = k > 0 ? Rings[k - 1] : 1f;
            for (int r = 0; r < Rays; r++)
            {
                if (before != null && before[r] >= now[r]) now[r] = before[r];
                else at[r] = from;
            }
            for (int r = 0; r < Rays; r++)
            {
                float least = now[r];
                // (what was hidden nearer by is hidden here too)
                if (k > 0 && open[k - 1][r] >= least) { wide[r] = open[k - 1][r]; continue; }
                if (least > Never)
                {
                    // As far to each side as a step of the runner moves the wall there against what is behind it
                    int side = (int)(Math.Min(1.2f, Step / at[r]) * PerRadian) + 1;
                    for (int m = r - side; m <= r + side; m++)
                    {
                        float v = now[m & Mask];
                        if (v < least) { least = v; if (v == Never) break; }
                    }
                }
                wide[r] = k > 0 ? Math.Max(least, open[k - 1][r]) : least;
            }
        }
    }

    // Whether all of an upright post is hidden: its middle, its top and how far out from the middle it reaches
    public bool Hidden(float x, float high, float z, float r)
    {
        if (!any) return false;
        float dx = x - ex, dz = z - ez, d = (float)Math.Sqrt(dx * dx + dz * dz), near = d - r;
        if (near <= Rings[0]) return false;
        float up = high - ey;
        return Under(up / (up > 0f ? near : d + r), near, (float)Math.Atan2(dz, dx), (float)Math.Asin(Math.Min(1f, r / d)));
    }

    // Everything flatter than steep, from near metres on, over the angles way - half .. way + half
    bool Under(float steep, float near, float way, float half)
    {
        int k = Rings.Length - 1;
        while (k >= 0 && Rings[k] > near) k--;
        if (k < 0) return false;
        float[] ring = open[k];
        int i0 = (int)Math.Floor((way - half) * PerRadian - 0.5f), i1 = (int)Math.Ceiling((way + half) * PerRadian - 0.5f);
        for (int i = i0; i <= i1; i++)
        {
            int r = i & Mask;
            if (ring[r] < steep) return false;
        }
        return true;
    }

    // ---- The parts of the pieces' meshes ----
    // A mesh says how high it reaches in each square of Cell metres it touches (Tops); it is hidden when each of those is. How high
    // is hidden in a square is worked out once for all meshes.

    public const float Cell = 8f;
    const int Field = 64;                   // squares kept each way round the runner (a power of two)
    readonly float[] hidden = new float[Field * Field];
    readonly int[] mark = new int[Field * Field], ofI = new int[Field * Field], ofJ = new int[Field * Field];
    int stamp = 1;

    // The height in square (i, j) (i * Cell .. (i + 1) * Cell along x) under which nothing is seen
    float HiddenIn(int i, int j)
    {
        int at = (j & (Field - 1)) * Field + (i & (Field - 1));
        if (mark[at] == stamp && ofI[at] == i && ofJ[at] == j) return hidden[at];
        mark[at] = stamp; ofI[at] = i; ofJ[at] = j;
        float x0 = i * Cell - ex, x1 = x0 + Cell, z0 = j * Cell - ez, z1 = z0 + Cell;
        float nx = Math.Max(0f, Math.Max(x0, -x1)), nz = Math.Max(0f, Math.Max(z0, -z1)), near = (float)Math.Sqrt(nx * nx + nz * nz);
        int k = Rings.Length - 1;
        while (k >= 0 && Rings[k] > near) k--;
        float height = float.MinValue;
        if (k >= 0)
        {
            float fx = Math.Max(-x0, x1), fz = Math.Max(-z0, z1), far = (float)Math.Sqrt(fx * fx + fz * fz);
            float way = (float)Math.Atan2((z0 + z1) * 0.5f, (x0 + x1) * 0.5f), lo = 0f, hi = 0f;
            for (int c = 0; c < 4; c++)
            {
                float a = (float)Math.Atan2(c < 2 ? z0 : z1, (c & 1) == 0 ? x0 : x1) - way;
                if (a > (float)Math.PI) a -= 2f * (float)Math.PI; else if (a < -(float)Math.PI) a += 2f * (float)Math.PI;
                lo = Math.Min(lo, a); hi = Math.Max(hi, a);
            }
            float least = float.MaxValue;
            float[] ring = open[k];
            int i0 = (int)Math.Floor((way + lo) * PerRadian - 0.5f), i1 = (int)Math.Ceiling((way + hi) * PerRadian - 0.5f);
            for (int a = i0; a <= i1; a++)
            {
                int r = a & Mask;
                if (ring[r] < least) least = ring[r];
            }
            height = least <= Never ? float.MinValue : ey + least * (least > 0f ? near : far);
        }
        hidden[at] = height;
        return height;
    }

    // How high a mesh reaches: squares i0 .. i0 + wide - 1 along x, j0 ... along z (counted from the mesh's own middle, which must
    // lie on the squares' lines); NaN where it has nothing
    public class Tops
    {
        public int i0, j0, wide, deep;
        public float[] top;
    }

    // i, j: the square the mesh's middle is the corner of; y: its height 0
    public bool Hidden(Tops t, int i, int j, float y)
    {
        if (!any || t == null) return false;
        for (int b = 0; b < t.deep; b++)
            for (int a = 0; a < t.wide; a++)
            {
                float top = t.top[b * t.wide + a];
                if (!float.IsNaN(top) && y + top > HiddenIn(i + t.i0 + a, j + t.j0 + b)) return false;
            }
        return true;
    }

    // corner(n) gives the mesh's corners, triangles three by three. Each triangle counts in every square its box touches
    public static Tops Measure(int triangles, Func<int, int> index, Func<int, (float x, float y, float z)> corner, float x0, float z0, float x1, float z1)
    {
        const float Edge = 0.02f;           // (a corner right on a line belongs to the squares on both sides)
        int i0 = (int)Math.Floor((x0 - Edge) / Cell), j0 = (int)Math.Floor((z0 - Edge) / Cell);
        int wide = (int)Math.Floor((x1 + Edge) / Cell) - i0 + 1, deep = (int)Math.Floor((z1 + Edge) / Cell) - j0 + 1;
        if (wide > 32 || deep > 32) return null;
        var t = new Tops { i0 = i0, j0 = j0, wide = wide, deep = deep, top = new float[wide * deep] };
        Array.Fill(t.top, float.NaN);
        for (int k = 0; k < triangles; k++)
        {
            var a = corner(index(k * 3)); var b = corner(index(k * 3 + 1)); var c = corner(index(k * 3 + 2));
            float high = Math.Max(a.y, Math.Max(b.y, c.y));
            int ia = (int)Math.Floor((Math.Min(a.x, Math.Min(b.x, c.x)) - Edge) / Cell) - i0, ib = (int)Math.Floor((Math.Max(a.x, Math.Max(b.x, c.x)) + Edge) / Cell) - i0;
            int ja = (int)Math.Floor((Math.Min(a.z, Math.Min(b.z, c.z)) - Edge) / Cell) - j0, jb = (int)Math.Floor((Math.Max(a.z, Math.Max(b.z, c.z)) + Edge) / Cell) - j0;
            // The bounds are kept as middle and half size, so an outermost corner can fall a hair outside them: without this the
            // whole piece of the world failed to be built (2026-12-31, seen in test races on four maps)
            ia = Math.Max(ia, 0); ib = Math.Min(ib, wide - 1); ja = Math.Max(ja, 0); jb = Math.Min(jb, deep - 1);
            for (int j = ja; j <= jb; j++)
                for (int i = ia; i <= ib; i++)
                {
                    int at = j * wide + i;
                    if (!(t.top[at] >= high)) t.top[at] = high;
                }
        }
        return t;
    }
}
