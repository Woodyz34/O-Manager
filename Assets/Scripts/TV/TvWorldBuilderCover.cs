using System;
using System.Collections.Generic;
using MapImport;

// What hides a control: the green areas' young trees, and the stands of raspberry, fireweed and bracken. In the run-yourself
// world they are drawn as far as the world is (RunCover), and just as many of them on every graphics level
// (2026-12-23, Anders: a control in a green area was seen from far off, since the green was only made close to the runner,
// and that on Low, with the shortest reach, more than on High; low graphics must not be an advantage).
//
// Near the runner every young tree stands for itself. Further out those of a few square metres are one clump, dark and
// solid inside with twigs round it; where they stand thinly each one is still itself, only plainer. The piece's own build
// makes them, together with its controls, so a control is never there before what hides it.
public partial class TvWorldBuilder
{
    // The shapes a cover record's number means. Near ones first: YoungKinds young trees, each in two levels
    // (CoverNear); then the far ones, the same on every graphics level: the plain young trees, the clumps, the stands
    public const int YoungKinds = 7;    // three spruces, three leafy ones, the juniper
    const int CoverSparse = YoungKinds, CoverClumps = CoverSparse + YoungKinds, CoverStands = CoverClumps + 6;
    public const int CoverKinds = CoverStands + StandKinds;
    public const int StandKinds = 5;    // raspberry, fireweed, bracken, nettles, reed
    public const int FarStands = CoverStands - YoungKinds;      // the stands' first number in CoverFar

    // A far shape (its number in CoverFar) that is only leaves: a leafy clump, a stand
    public static bool CoverIsLeafy(int far) => far >= CoverClumps - YoungKinds + 3;

    static TvShape[] coverFar;
    static readonly object coverLock = new object();

    // The young trees right by the runner, as the graphics level draws them, or (plain) the simplest ones
    public static TvShape[] CoverNear(int quality, bool plain)
    {
        TuftShapes(quality);
        TuftShapes(0);
        var list = new List<TvShape>();
        lock (floraLock)
        {
            Flora f = floraCache[plain ? 0 : Math.Max(0, Math.Min(3, quality))];
            list.AddRange(f.youngSpruce);
            list.AddRange(f.youngLeafy);
            list.Add(f.juniper);
        }
        return list.ToArray();
    }

    // The stands' plants as they are close to the runner (plain 0) and further out (1, 2): the very same plants in the very same
    // places as the far ones (2026-12-31, Anders: reed and some bushes popped up in his face. Near and far they were two sets that
    // stood in different places, so the whole stand was exchanged as one came near)
    public static TvShape[] StandsNear(int quality, int plain)
    {
        TvShape[] close = TuftClose(quality, plain);
        lock (floraLock)
        {
            Flora f = floraCache[Math.Max(0, Math.Min(3, quality))];
            return new[] { close[f.raspberrySet[0].tuft], close[f.fireweedSet[0].tuft], close[f.brackenSet[0].tuft], close[f.nettleSet[0].tuft], close[f.reedSet[0].tuft] };
        }
    }

    // The far shapes, CoverKinds - YoungKinds of them
    public static TvShape[] CoverFar()
    {
        lock (coverLock)
        {
            if (coverFar != null) return coverFar;
            var list = new List<TvShape>();
            foreach (TvShape s in CoverNear(0, true)) list.Add(TvPlainer.Thin(s, 3, TvAtlas.IsPlant));
            for (int k = 0; k < 6; k++) list.Add(CoverClump(k, k < 3));
            lock (floraLock)
            {
                Flora f = floraCache[0];
                list.Add(f.raspberrySet[0]);
                list.Add(f.fireweedSet[0]);
                list.Add(f.brackenSet[0]);
                list.Add(f.nettleSet[0]);
                list.Add(f.reedSet[0]);
            }
            return coverFar = list.ToArray();
        }
    }

    // A clump of young trees, 2.5 m high and nearly 3 m across
    static TvShape CoverClump(int seed, bool spruce)
    {
        var r = new TvRandom(7100 + seed * 31);
        var b = new TvShapeBuilder(r);
        float Between(float lo, float hi) => lo + (hi - lo) * r.Value();
        float turn = Between(0f, 6.283f);
        TvColor dark = spruce ? TvColor.Hex("#26371c") : TvColor.Hex("#3a4c22");
        if (spruce)
            for (int i = 0; i < 3; i++)
            {
                float a = turn + i * 2.094f, off = Between(0.4f, 0.65f), h = Between(1.9f, 2.45f);
                b.Cone(Between(0.75f, 0.95f), h, 0.05f, 5, dark, (float)Math.Cos(a) * off, (float)Math.Sin(a) * off);
            }
        else b.Blob(1f, 1.1f, 1f, 1.1f, 0f, 1.05f, 0f, 0.35f, 0, true, dark);
        int cards = spruce ? 9 : 8;
        for (int i = 0; i < cards; i++)
        {
            float a = turn + i * 6.283f / cards + Between(-0.2f, 0.2f), ca = (float)Math.Cos(a), sa = (float)Math.Sin(a);
            float light = Between(0.8f, 1.02f), low = i % 3 == 0 ? 0.75f : 0f;
            if (spruce)
            {
                // Sprays leaning on the clump's side, pointing out and down as young spruces' branches do
                float from = 0.35f - low * 0.25f, y = Between(1.35f, 1.7f) + low;
                b.Card(ca * from, y, sa * from, -sa * 0.55f, 0f, ca * 0.55f, ca * 0.85f, -1.1f, sa * 0.85f, ca, 0.6f, sa, TvAtlas.SpruceSpray, Grey(light * 0.7f), Grey(light));
            }
            else
            {
                float from = 1.02f - low * 0.55f, y = Between(0.15f, 0.5f) + low * 1.7f;
                b.Card(ca * from, y, sa * from, -sa * 0.7f, 0f, ca * 0.7f, ca * 0.2f, 1.35f, sa * 0.2f, ca, 0.7f, sa, seed % 2 == 0 ? TvAtlas.BirchLeaves : TvAtlas.BroadLeaves,
                       Grey(light * 0.7f), Grey(light));
            }
        }
        return b.Done();
    }

    // ---- A piece's cover: near and far records in world.tuftRecords (TvWorld.TuftRecordSize numbers each) ----

    const float ClumpSize = 2.4f;

    struct ClumpSum { public int count, spruces; public float x, z, high, tint; public List<float[]> each; }

    void Cover()
    {
        Reseed(0f, 0f, 97);
        var clumps = new Dictionary<long, ClumpSum>();
        var order = new List<long>();
        Thickets((x, z, kind, spruce, size, yaw, tint) =>
        {
            int which = (spruce ? 0 : 3) + (int)(random.Value() * 3f) % 3;
            float y = H(x, z) - 0.05f, sx = Rr(-0.04f, 0.04f), sz = Rr(-0.04f, 0.04f);
            AddTuft(which, x, y, z, size, yaw, tint, sx, sz);
            long key = ((long)Math.Floor((x + ox) / ClumpSize) << 32) ^ (uint)(int)Math.Floor((z + oz) / ClumpSize);
            if (!clumps.TryGetValue(key, out ClumpSum c)) { c.each = new List<float[]>(4); order.Add(key); }
            c.count++;
            if (spruce) c.spruces++;
            c.x += x; c.z += z; c.tint += tint;
            c.high = Math.Max(c.high, size);
            c.each.Add(new[] { which, x, y, z, size, yaw, tint });
            clumps[key] = c;
            world.trees++;
        });
        foreach (long key in order)
        {
            ClumpSum c = clumps[key];
            if (c.count < 3)
            {
                foreach (float[] t in c.each) AddTuft(CoverSparse + (int)t[0], t[1], t[2], t[3], t[4], t[5], t[6], 0f, 0f);
                continue;
            }
            // (as wide as its share of the ground, more the closer the young trees stand)
            float x = c.x / c.count, z = c.z / c.count, wide = Math.Min(1.12f, 0.72f + 0.08f * c.count);
            AddTuft(CoverClumps + (c.spruces * 2 >= c.count ? 0 : 3) + (int)(random.Value() * 3f) % 3, x, H(x, z) - 0.05f, z, wide, Rr(0f, 6.283f), c.tint / c.count, 0f, 0f, c.high / wide);
        }
        Junipers((x, z, size, yaw, tint) =>
        {
            float y = H(x, z) - 0.04f;
            AddTuft(YoungKinds - 1, x, y, z, size, yaw, tint, 0f, 0f);
            AddTuft(CoverSparse + YoungKinds - 1, x, y, z, size, yaw, tint, 0f, 0f);
        });
        Stands();
    }

    // Junipers on open ground, some of them higher than a control: the same ones in the same places on every graphics level,
    // several together here and there. place: x, z, size, yaw, tint
    void Junipers(Action<float, float, float, float, float> place)
    {
        if (input.town != null || flora == null) return;
        const float Step = 4f;
        float firstX = FirstCell(ox, Step) - Step, firstZ = FirstCell(oz, Step) - Step;
        for (float gz = firstZ; gz < R; gz += Step)
            for (float gx = firstX; gx < R; gx += Step)
            {
                float mx = gx + ox + Step * 0.5f, mz = gz + oz + Step * 0.5f;
                if (Dice(mx, mz, 71f) > 0.02f + 0.26f * Sm(0.5f, 0.7f, TvRandom.Patches(mx * 0.035f + 21f, mz * 0.035f + 57f))) continue;
                float x = gx + Step * Dice(mx, mz, 72f), z = gz + Step * Dice(mx, mz, 73f);
                if (x < -R || z < -R || x >= R || z >= R) continue;
                byte cell = CellAt(x, z);
                int kind = Base(cell);
                if ((kind != WorldCell.Open && kind != WorldCell.OpenTrees) || (cell & WorldCell.Marsh) != 0 || ClearAt(x, z) < 1.2f || OnCourseBridge(x, z)) continue;
                if (input.suburbs != null && input.suburbs.Has(input.centerE + x, input.centerN + z)) continue;
                float size = Dice(mx, mz, 74f);
                place(x, z, 0.5f + 0.95f * size * size, Dice(mx, mz, 75f) * 6.283f, 0.8f + 0.2f * Dice(mx, mz, 76f));
            }
    }

    // The tall undergrowth where a control's flag can hide in it, the same places as in Undergrowth: these stand there at every
    // distance, and near the runner Undergrowth's own fill in between them, more and more the closer
    void Stands()
    {
        if (input.town != null || flora == null) return;
        const float Step = 1.7f;
        for (float gz = -R; gz < R; gz += Step)
            for (float gx = -R; gx < R; gx += Step)
            {
                float x = gx + Rr(0f, Step), z = gz + Rr(0f, Step), pick = random.Value(), size = Rr(0.95f, 1.3f), yaw = Rr(0f, 6.283f), tint = Rr(0.75f, 0.98f);
                if (!Inside(x, z, 0f)) continue;
                byte cell = CellAt(x, z);
                int kind = Base(cell), shape;
                // Reed by the marshes' pools, seen as far as the world is (2026-12-28, Anders: it came up only close by)
                if ((cell & WorldCell.Marsh) != 0)
                {
                    if (pick > 0.85f || !ReedStand(x, z) || Blocked(x, z, 1f) || PoolLevel(x, z, true, 0f) > -0.012f || InStream(x, z)) continue;
                    Stand(4);
                    continue;
                }
                if (kind == WorldCell.RoughOpen || kind == WorldCell.RoughOpenTrees)
                {
                    float tall = TallStand(x, z);
                    if (tall > Raspberries) shape = 0;
                    else if (NettleStand(x, z)) shape = 3;
                    else if (tall < Fireweeds) shape = 1;
                    else continue;
                    if (pick > (shape == 1 ? 0.3f : 0.6f)) continue;
                }
                else if (kind == WorldCell.Forest && look.forest != TerrainLook.Spruce && BrackenGrows() && Glade(x, z) > 0.66f)
                {
                    if (pick > 0.5f) continue;
                    shape = 2;
                }
                else continue;
                if (Blocked(x, z, 1f)) continue;
                Stand(shape);

                // (along the slope, as the undergrowth's)
                void Stand(int which) => AddTuft(CoverStands + which, x, H(x, z) - 0.02f, z, size, yaw, tint, (H(x + 0.4f, z) - H(x - 0.4f, z)) / 0.8f, (H(x, z + 0.4f) - H(x, z - 0.4f)) / 0.8f);
            }
    }

    // Where the wild raspberry (over Raspberries) and the fireweed (under Fireweeds) stand on a clear-cut, and where the bracken does (over 0.66)
    float TallStand(float x, float z) => TvRandom.Patches((x + ox) * 0.065f + 61f, (z + oz) * 0.065f + 17f);
    const float Raspberries = 0.65f, Fireweeds = 0.27f;       // (0.38 until 2026-12-26, Anders: too much pink)
    bool NettleStand(float x, float z) => TvRandom.Patches((x + ox) * 0.085f + 33f, (z + oz) * 0.085f + 91f) > 0.61f;
    bool ReedStand(float x, float z) => NearPool(x, z) && TvRandom.Patches((x + ox) * 0.06f + 71f, (z + oz) * 0.06f + 45f) > 0.5f;
    float Glade(float x, float z) => TvRandom.Patches((x + ox) * 0.045f + 83f, (z + oz) * 0.045f + 29f);
    bool BrackenGrows() => look.ground != TerrainLook.Lichen && look.ground != TerrainLook.Hard && look.ground != TerrainLook.Stone && look.ground != TerrainLook.Sand && look.ground != TerrainLook.Heather;
}
