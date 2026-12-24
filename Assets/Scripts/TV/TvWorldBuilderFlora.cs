using System;
using System.Collections.Generic;
using MapImport;

// The forest's trees and plants with real bark and real needles and leaves (2026-11-25, Anders: "make the 3D world
// as real as it can be"): textured with the forest atlas (TvAtlas), cut out by the shader.
// The shapes themselves are made in TvPlants.cs: pines (old, young, the marsh's crooked ones), spruces, birch, aspen, alder,
// rowan, beech, oak, bushes and the undergrowth. How much detail depends on the 3D quality (TvWorldInput.quality). They
// are made once per quality and shared by every build (they are only read after that).
public partial class TvWorldBuilder
{
    class Flora
    {
        // (each kind's far set has the same trees in the same order as its near set)
        public TvShape[] pineNear, pineFar, pine2Near, pine2Far, spruceNear, spruceFar, birchNear, birchFar, beechNear, beechFar;
        public TvShape[] pineSmall, pineSmallFar, spruceSmall, spruceSmallFar, birchSmall, birchSmallFar;   // half grown, for the trees drawn small
        public TvShape bigTree, bigTreeFar;
        public TvShape[] bushesPlain, bushesFar;     // the same bushes for further away
        public TvShape[] youngSpruce, youngLeafy, bushes;
        public TvShape[] mossPads, berrySet, heathSet, lichens, lingonSet, crowSet, bogSet, grassSet, meadowSet, turfSet, lawnSet, fernSet, herbSet, mossSet,
                         sedgeSet, fireweedSet, raspberrySet, reedSet, horsetailSet, brackenSet;
        public List<TvShape> thicket;
        public TvShape berry, berryNear, heath, heathNear, grass, dry, shortGrass, fern, lingon, sedge, flowers, juniper;
    }

    static readonly Dictionary<int, Flora> floraCache = new Dictionary<int, Flora>();
    static readonly object floraLock = new object();

    // Quality 0..3 from the input
    int Q => Math.Max(0, Math.Min(3, input.quality));

    void MakeFlora()
    {
        Flora f;
        int key = Q;
        lock (floraLock)
        {
            if (!floraCache.TryGetValue(key, out f))
            {
                f = BuildFlora(Q);
                floraCache[key] = f;
            }
        }
        pineNear = f.pineNear;
        pineFar = f.pineFar;
        pine2Near = f.pine2Near;
        pine2Far = f.pine2Far;
        spruceShape = f.spruceNear;
        spruceFar = f.spruceFar;
        birchNear = f.birchNear;
        birchFar = f.birchFar;
        beechNear = f.beechNear;
        beechFar = f.beechFar;
        youngSpruce = f.youngSpruce;
        youngLeafy = f.youngLeafy;
        bushShapes = f.bushes;
        bigTree = f.bigTree;
        bigTreeFar = f.bigTreeFar;
        bushesPlain = f.bushesPlain;
        bushesFar = f.bushesFar;
        flora = f;
        mossPads = f.mossPads;
        lichenShapes = f.lichens;
        berrySet = f.berrySet;
        heathSet = f.heathSet;
        tuftBerry = f.berry;
        tuftBerryNear = f.berryNear;
        tuftHeath = f.heath;
        tuftHeathNear = f.heathNear;
        tuftGrass = f.grass;
        tuftDry = f.dry;
        tuftShort = f.shortGrass;
        tuftFern = f.fern;
        tuftLingon = f.lingon;
        tuftSedge = f.sedge;
        tuftFlowers = f.flowers;
        tuftJuniper = f.juniper;
    }

    Flora flora;
    TvShape tuftLingon, tuftSedge, tuftFlowers, tuftJuniper;
    TvShape[] berrySet, heathSet, lichenShapes;

    // ---- Colours (multiplied with the pictures; white = the picture as painted) ----
    static readonly TvColor White = new TvColor(255, 255, 255);
    static byte B(float v) => (byte)(v <= 0f ? 0 : v >= 1f ? 255 : (int)(v * 255f + 0.5f));
    static TvColor Grey(float v) => new TvColor(B(v), B(v), B(v));
    static TvColor Tint(float r, float g, float b) => new TvColor(B(r), B(g), B(b));

    static Flora BuildFlora(int q)
    {
        var random = new TvRandom(4711 + q);
        var f = new Flora();
        TvColor green = Tint(0.98f, 0.95f, 0.95f);
        TvColor beechBark = Tint(0.95f, 0.95f, 0.93f), oakBark = Tint(0.62f, 0.6f, 0.58f), aspenBark = Tint(0.9f, 0.9f, 0.78f), greyBark = Tint(0.62f, 0.58f, 0.54f);
        TvColor birchLeaf = Tint(1f, 0.92f, 0.95f), aspenLeaf = Tint(0.98f, 0.96f, 0.98f), alderLeaf = Tint(0.83f, 0.85f, 0.82f), oakLeaf = Tint(0.92f, 0.91f, 0.78f), sallowLeaf = Tint(0.98f, 0.94f, 1f),
                rowanLeaf = Tint(1f, 0.93f, 1f);   // (a summer's leaves are olive more than grass green)

        // ---- The trees, the same ones at every distance (TvPlants: the detail only says how many cards a branch gets).
        // Every tree is turned, sized, tinted and mossed its own way where it stands (TvMesh.Add, TreeLife)
        TvShape[] Pines(int d) => new[]
        {
            TvPlants.Pine(101, d, 19f, 0.6f, 3.3f, 15, 1.55f, 0.5f), TvPlants.Pine(102, d, 20f, 0.68f, 2.9f, 13, 1.6f, 0.3f, 0.95f),
            TvPlants.Pine(103, d, 18f, 0.55f, 3.6f, 16, 1.6f, 0.9f, 1.1f), TvPlants.Pine(104, d, 19f, 0.63f, 3f, 14, 1.5f, 0.6f, 0.85f)
        };
        // Younger pines with a deeper crown, and the marsh's small crooked ones (they stand at a third to half their size)
        TvShape[] YoungPines(int d) => new[]
        {
            TvPlants.Pine(111, d, 15f, 0.42f, 2.7f, 17, 1.5f, 0.3f, 0.85f), TvPlants.Pine(112, d, 14f, 0.36f, 2.6f, 18, 1.45f, 0.5f, 0.8f)
        };
        TvShape[] SmallPines(int d) => new[]
        {
            TvPlants.Pine(121, d, 14f, 0.22f, 3.4f, 12, 2.7f, 1.7f, 0.95f), TvPlants.Pine(122, d, 13f, 0.3f, 3.8f, 10, 2.9f, 2.4f, 1.05f)
        };
        // Mostly forest-grown spruces (bare grey trunks, the crown high up), one keeps its branches low (an edge tree)
        TvShape[] Spruces(int d) => new[]
        {
            TvPlants.Spruce(201, d, 19f, 0.42f, 2.6f, 27, 0.42f), TvPlants.Spruce(202, d, 21f, 0.34f, 2.7f, 31, 0.4f),
            TvPlants.Spruce(203, d, 17f, 0.07f, 3.1f, 34, 0.4f), TvPlants.Spruce(204, d, 20f, 0.5f, 2.4f, 25, 0.45f),
            TvPlants.Spruce(205, d, 18f, 0.26f, 2.8f, 30, 0.42f)
        };
        // Young spruces, green to the ground (they stand at a fifth to half their size)
        TvShape[] SmallSpruces(int d) => new[]
        {
            TvPlants.Spruce(211, d, 18f, 0.03f, 4.1f, 21, 0.3f, true), TvPlants.Spruce(212, d, 18f, 0.04f, 3.5f, 22, 0.3f, true)
        };
        TvShape BirchOf(int seed, int d, float h, float crown, float reach) =>
            TvPlants.Light(seed, d, h, crown, reach, 17, 1.5f, true, TvAtlas.BirchLeaves, TvAtlas.BirchBark, White, 0.15f, 0.6f, birchLeaf);
        // Birches and, among them, aspen, alder and (in the pastures) rowan
        TvShape[] Birches(int d) => new[]
        {
            BirchOf(301, d, 15f, 0.36f, 2.5f), BirchOf(302, d, 16f, 0.46f, 2.2f), BirchOf(303, d, 14f, 0.32f, 2.8f), BirchOf(304, d, 16f, 0.4f, 2.4f),
            TvPlants.Light(311, d, 17f, 0.5f, 2.6f, 18, 1.5f, false, TvAtlas.BroadLeaves, TvAtlas.BeechBark, aspenBark, 0.17f, 0.4f, aspenLeaf),
            TvPlants.Light(312, d, 14f, 0.28f, 2.5f, 18, 1.45f, false, TvAtlas.BroadLeaves, TvAtlas.SpruceBark, greyBark, 0.15f, 0.4f, alderLeaf)
        };
        TvShape[] SmallBirches(int d) => new[]
        {
            TvPlants.Light(321, d, 14f, 0.16f, 2.9f, 13, 2.3f, true, TvAtlas.BirchLeaves, TvAtlas.BirchBark, Grey(0.85f), 0.09f, 0.6f, birchLeaf),
            TvPlants.Light(322, d, 13f, 0.2f, 3f, 12, 2.2f, false, TvAtlas.Rowan, TvAtlas.BeechBark, greyBark, 0.09f, 0.7f, Tint(0.93f, 0.88f, 0.94f))
        };
        TvShape[] Beeches(int d) => new[]
        {
            TvPlants.Broad(401, d, 20f, 4.6f, 0.28f, 15, TvAtlas.BeechBark, beechBark, 0.32f, green), TvPlants.Broad(402, d, 19f, 4.2f, 0.34f, 14, TvAtlas.BeechBark, beechBark, 0.3f, green),
            TvPlants.Broad(403, d, 17f, 5f, 0.26f, 15, TvAtlas.PineBarkLow, oakBark, 0.36f, oakLeaf)
        };
        int near = q >= 3 ? 3 : q == 2 ? 2 : 1;
        f.pineNear = Pines(near); f.pineFar = Pines(0);
        f.pine2Near = YoungPines(near); f.pine2Far = YoungPines(0);
        f.pineSmall = SmallPines(Math.Min(near, 2)); f.pineSmallFar = SmallPines(0);
        f.spruceNear = Spruces(near); f.spruceFar = Spruces(0);
        f.spruceSmall = SmallSpruces(near); f.spruceSmallFar = SmallSpruces(0);
        f.birchNear = Birches(near); f.birchFar = Birches(0);
        f.birchSmall = SmallBirches(near); f.birchSmallFar = SmallBirches(0);
        f.beechNear = Beeches(near); f.beechFar = Beeches(0);
        // A distinct big tree: an old oak with dark furrowed bark
        TvShape Oak(int d) => TvPlants.Broad(411, d, 13f, 5.5f, 0.24f, 18, TvAtlas.PineBarkLow, oakBark, 0.42f, oakLeaf);
        f.bigTree = Oak(near); f.bigTreeFar = Oak(0);

        // ---- Young trees and bushes, 2.5 m high (the green areas, and one here and there in the open forest)
        int young = q >= 2 ? 2 : q == 1 ? 1 : 0;
        f.youngSpruce = new[] { TvPlants.Spruce(221, young, 2.5f, 0.02f, 0.7f, 15, 0.3f, true), TvPlants.Spruce(222, young, 2.5f, 0.03f, 0.58f, 16, 0.3f, true),
                                TvPlants.Spruce(223, young, 2.4f, 0.02f, 0.8f, 14, 0.3f, true) };
        f.youngLeafy = new[]
        {
            TvPlants.Light(331, young, 2.5f, 0.2f, 0.55f, 9, 0.62f, true, TvAtlas.BirchLeaves, TvAtlas.BirchBark, Tint(0.7f, 0.6f, 0.55f), 0.016f, 0.12f, birchLeaf),
            TvPlants.Light(332, young, 2.4f, 0.15f, 0.6f, 9, 0.62f, false, TvAtlas.Rowan, TvAtlas.BeechBark, greyBark, 0.016f, 0.15f, rowanLeaf),
            TvPlants.Bush(333, young, 2.1f, 0.9f, TvAtlas.BroadLeaves, sallowLeaf, 0.68f)
        };
        TvShape[] Bushes(int d) => new[] { TvPlants.Bush(341, d, 1.7f, 1f, TvAtlas.BroadLeaves, sallowLeaf, 0.66f), TvPlants.Bush(342, d, 1.8f, 1f, TvAtlas.Rowan, rowanLeaf, 0.7f) };
        f.bushes = Bushes(near); f.bushesPlain = Bushes(1); f.bushesFar = Bushes(0);

        // ---- Undergrowth: patches of low bushes about a metre across, a few of each kind so neighbours differ. The
        // pictures hold whole bushes side by side, so a patch is only a handful of cards
        int sides = 4, tops = 1;       // (seen from 9 m on only: nearer they are 3D plants, TuftClose)
        TvShape[] Patches(int seed, int n, float r, float h, int tile, float unit, int top, float topUnit, float dark, int more = 0)
        {
            var set = new TvShape[n];
            for (int k = 0; k < n; k++) set[k] = TvPlants.Patch(seed + k, r * (0.8f + 0.4f * k / Math.Max(1, n - 1)), h * (0.88f + 0.24f * ((k * 2) % n) / n), sides + more, tile, unit, tops, top, topUnit, dark);
            return set;
        }
        f.berrySet = Patches(501, 5, 0.52f, 0.36f, TvAtlas.Bilberry, 0.5f, TvAtlas.BilberryTop, 0.5f, 0.5f);
        f.berry = f.berryNear = f.berrySet[0];
        f.heathSet = Patches(511, 4, 0.46f, 0.32f, TvAtlas.Heather, 0.4f, TvAtlas.HeatherTop, 0.46f, 0.6f);
        f.heath = f.heathNear = f.heathSet[0];
        // Lingonberry: low, dark and glossy, on drier ground; crowberry in the dry and the wet; marsh tea and bog bilberry
        // in the marsh; juniper in open pine forest and pasture
        f.lingonSet = Patches(521, 3, 0.45f, 0.17f, TvAtlas.Lingonberry, 0.4f, TvAtlas.LingonTop, 0.4f, 0.7f);
        f.crowSet = Patches(531, 3, 0.55f, 0.16f, TvAtlas.Crowberry, 0.4f, TvAtlas.CrowTop, 0.42f, 0.75f);
        f.bogSet = Patches(541, 3, 0.45f, 0.5f, TvAtlas.BogShrub, 0.5f, -1, 1f, 0.6f, 1);
        f.lingon = f.lingonSet[0];
        int few = q == 0 ? 2 : q == 3 ? 4 : 3;
        TvShape[] Tussocks(int seed, int n, float w, float h, float lean, int tile, TvColor low, TvColor high)
        {
            var set = new TvShape[n];
            for (int k = 0; k < n; k++) set[k] = TvPlants.Tussock(seed + k, w * (0.85f + 0.3f * k / n), h * (0.85f + 0.3f * ((k * 2) % n) / n), few, lean, tile, low, high);
            return set;
        }
        f.grassSet = Tussocks(551, 3, 0.6f, 0.52f, 0.45f, TvAtlas.Grass, Grey(0.62f), White);
        f.meadowSet = Patches(555, 4, 0.72f, 0.4f, TvAtlas.Meadow, 0.56f, -1, 1f, 0.65f, 1);
        f.turfSet = Patches(565, 3, 0.7f, 0.2f, TvAtlas.Meadow, 0.62f, -1, 1f, 0.72f, 1);
        // A town's mown lawns (2026-12-23): far off only a few short sprigs a patch, the ground's own colour does the rest. The
        // standing pictures of the tall grass, cut low, lay on a lawn like dropped sticks
        f.lawnSet = new TvShape[4];
        for (int k = 0; k < 4; k++) f.lawnSet[k] = LawnPatch(k, false, 0.72f, 14, 3);
        f.grass = f.grassSet[0];
        f.dry = TvPlants.Tussock(561, 0.55f, 0.5f, few, 0.45f, TvAtlas.Grass, Tint(0.76f, 0.60f, 0.50f), Tint(1f, 0.82f, 0.76f));
        f.shortGrass = f.turfSet[0];
        f.sedge = TvPlants.Tussock(563, 0.6f, 0.6f, few + 1, 0.3f, TvAtlas.Sedge, Grey(0.6f), Tint(0.95f, 0.95f, 0.88f));
        f.flowers = TvPlants.Tussock(564, 0.5f, 0.48f, few, 0.35f, TvAtlas.Flowers, Grey(0.62f), White);
        f.juniper = TvPlants.Juniper(571, q, 1.7f, 0.55f);
        f.fernSet = new[] { TvPlants.Fern(581, q >= 2 ? 7 : 5, 0.8f, q >= 1), TvPlants.Fern(582, q >= 2 ? 8 : 6, 0.65f, q >= 1) };
        f.fern = f.fernSet[0];
        // Taller plants (2026-12-23): fireweed and raspberry on the clear-cuts, reed and sedge in the marsh, bracken and
        // wood horsetail in the forest
        f.sedgeSet = Patches(601, 3, 0.7f, 0.5f, TvAtlas.Sedge, 0.6f, -1, 1f, 0.6f, 1);
        f.fireweedSet = Patches(611, 3, 0.62f, 1.15f, TvAtlas.Fireweed, 0.8f, -1, 1f, 0.6f);
        f.raspberrySet = Patches(621, 3, 0.75f, 0.9f, TvAtlas.Raspberry, 1f, -1, 1f, 0.5f);
        f.reedSet = Patches(631, 3, 0.75f, 1.7f, TvAtlas.Reed, 1.36f, -1, 1f, 0.65f);
        f.horsetailSet = Patches(641, 3, 0.55f, 0.38f, TvAtlas.Horsetail, 0.42f, -1, 1f, 0.7f, 1);
        f.brackenSet = new[] { TvPlants.Bracken(651, 3, 0.85f, q >= 1), TvPlants.Bracken(652, 4, 0.75f, q >= 1) };
        // The small herbs (wood sorrel, may lily, chickweed wintergreen) and the tallest mosses, just over the ground
        f.herbSet = new[] { TvPlants.Herbs(591, 0.5f, q >= 2 ? 3 : 2, TvAtlas.Herbs, 0.36f, 0.06f), TvPlants.Herbs(592, 0.62f, q >= 2 ? 3 : 2, TvAtlas.Herbs, 0.36f, 0.07f) };
        f.mossSet = new[] { TvPlants.Patch(595, 0.5f, 0.085f, sides, TvAtlas.MossFringe, 0.3f, 0, -1, 1f, 0.75f), TvPlants.Patch(596, 0.62f, 0.1f, sides, TvAtlas.MossFringe, 0.3f, 0, -1, 1f, 0.75f) };
        // The young trees of the thickets as copies too (never thinned out with distance)
        f.thicket = new List<TvShape>(f.youngSpruce); f.thicket.AddRange(f.youngLeafy);
        // The small mats of moss shoots on the stones (TvMoss.cs); from some metres off the stone's own moss skin is enough
        f.mossPads = new[] { TvUndergrowth.Moss(681, false, 0.19f, 0.03f, 0, 8, 0), TvUndergrowth.Moss(682, false, 0.17f, 0.03f, 0, 8, 0), TvUndergrowth.Moss(683, false, 0.15f, 0.04f, 0, 7, 0) };
        // Reindeer lichen: low springy cushions, never round (2026-11-25, Anders: the flat white rings looked sick)
        f.lichens = new TvShape[LichenSizes.Length];
        for (int k = 0; k < f.lichens.Length; k++) f.lichens[k] = TvUndergrowth.Lichen(691 + k, false, LichenSizes[k][0], LichenSizes[k][1], LichenSizes[k][2], (int)LichenSizes[k][3] / 2, 0);
        return f;
    }

    // ---- Dead wood: fallen trunks and stumps ----

    // A fallen trunk from a to b (radius r0 at a, r1 at b): grey weathered wood, bark left in patches, a few broken
    // branch stubs, and moss along its top
    void Log(float ax, float ay, float az, float bx, float by, float bz, float r0, float r1, int tile = TvAtlas.DeadWood)
    {
        var b = new TvShapeBuilder(random);
        const int Seg = 6;
        var pts = new float[(Seg + 1) * 3];
        var rad = new float[Seg + 1];
        var shade = new TvColor[Seg + 1];
        for (int k = 0; k <= Seg; k++)
        {
            float t = k / (float)Seg, sag = (float)Math.Sin(t * Math.PI) * 0.06f;
            pts[k * 3] = ax + (bx - ax) * t;
            pts[k * 3 + 1] = ay + (by - ay) * t - sag;
            pts[k * 3 + 2] = az + (bz - az) * t;
            rad[k] = (r0 + (r1 - r0) * t) * (1f + Rr(-0.06f, 0.06f));
            shade[k] = Grey(Rr(0.8f, 1f));
        }
        float length = (float)Math.Sqrt((bx - ax) * (bx - ax) + (by - ay) * (by - ay) + (bz - az) * (bz - az));
        b.Limb(pts, rad, Q >= 2 ? 9 : 6, tile, 2f, 1.2f, shade, 0.15f);
        // (the moss on its top is painted by the shader, TvAtlasLit)
        if (Q >= 1)
        {
            float dx = (bx - ax) / Math.Max(0.01f, length), dz = (bz - az) / Math.Max(0.01f, length);
            // Broken branch stubs
            for (int k = 0; k < (int)(length / 1.5f); k++)
            {
                float t = Rr(0.15f, 0.95f), r = r0 + (r1 - r0) * t, a = Rr(0f, 6.283f);
                float px = ax + (bx - ax) * t, py = ay + (by - ay) * t, pz = az + (bz - az) * t;
                float ox = (float)Math.Cos(a) * dz, oy = (float)Math.Sin(a), oz = -(float)Math.Cos(a) * dx;
                float l = Rr(0.15f, 0.5f);
                b.Limb(new[] { px + ox * r * 0.8f, py + oy * r * 0.8f, pz + oz * r * 0.8f, px + ox * (r + l), py + oy * (r + l), pz + oz * (r + l) },
                       new[] { 0.035f * Math.Min(1f, r0 / 0.15f), 0.012f }, 4, tile, 1f, 0.5f, new[] { Grey(0.75f) });
            }
        }
        woodMesh.Add(b.Done(), 0f, 0f, 0f, 1f, 1f, 1f, 0f);
    }

    // ---- Paths: trodden earth with ragged edges, now and then a pine root across (2026-11-25, Anders: more
    // realistic paths). Lies on the ground's own path colour (Tracks), a little narrower, so the colour is its soft
    // edge. Every step along a line belongs to the piece its middle is in, so a path runs on across the pieces.
    void PathStrips()
    {
        if (input.town != null) return;
        const float Step = 0.8f;
        foreach (var line in lines)
        {
            float half;
            switch (line.kind)
            {
                case WorldLineKind.Track: half = 1.25f; break;
                case WorldLineKind.Footpath: half = 0.8f; break;
                case WorldLineKind.SmallPath: half = 0.6f; break;
                case WorldLineKind.FaintPath: half = 0.42f; break;
                default: continue;
            }
            float[] c = line.xz;
            var xs = new List<float>();
            var zs = new List<float>();
            var vs = new List<float>();
            float along = 0f;
            var b = new TvShapeBuilder(random);
            void Flush()
            {
                if (xs.Count >= 2) b.Strip(xs.ToArray(), zs.ToArray(), vs.ToArray(), half, H, TvAtlas.PathSoil, Grey(0.95f), 0.035f);
                xs.Clear(); zs.Clear(); vs.Clear();
            }
            for (int q = 0; q + 3 < c.Length; q += 2)
            {
                float ax = c[q], az = c[q + 1], bx = c[q + 2], bz = c[q + 3];
                float len = (float)Math.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az));
                int steps = Math.Max(1, (int)Math.Ceiling(len / Step));
                for (int k = 0; k < steps; k++)
                {
                    float t0 = k / (float)steps, t1 = (k + 1) / (float)steps;
                    float x0 = ax + (bx - ax) * t0, z0 = az + (bz - az) * t0, x1 = ax + (bx - ax) * t1, z1 = az + (bz - az) * t1;
                    float mx = (x0 + x1) / 2f, mz = (z0 + z1) / 2f;
                    int kind = Base(CellAt(mx, mz));
                    bool on = Inside(mx, mz, 1f) && kind != WorldCell.Water && kind != WorldCell.Paved && kind != WorldCell.Building;
                    float v0 = along / 2.2f;
                    along += len / steps;
                    if (!on) { Flush(); continue; }
                    if (xs.Count == 0) { xs.Add(x0); zs.Add(z0); vs.Add(v0); }
                    xs.Add(x1); zs.Add(z1); vs.Add(along / 2.2f);
                    // A root across a path in the forest, every few metres (Medium and up)
                    if (Q >= 2 && line.kind != WorldLineKind.Track && (kind == WorldCell.Forest || kind == WorldCell.LightGreen))
                    {
                        if (chunk) Reseed(mx * 3f, mz * 3f, 31);
                        if (random.Value() < 0.07f) Root(mx, mz, (x1 - x0) / (len / steps), (z1 - z0) / (len / steps), half);
                    }
                }
            }
            Flush();
            TvShape shape = b.Done();
            if (shape.positions.Length > 0) pathMesh.Add(shape, 0f, 0f, 0f, 1f, 1f, 1f, 0f);
        }
    }

    // A pine root lying across a path: comes out of the ground on one side, arches a little and goes under on the other
    void Root(float x, float z, float dx, float dz, float half)
    {
        float sx = -dz, sz = dx, turn = Rr(-0.5f, 0.5f);
        float ex = sx + dx * turn, ez = sz + dz * turn, l = half + Rr(0.3f, 0.9f), r = Rr(0.022f, 0.05f);
        // Wavy, only its back out of the ground, worn thin at both ends where it goes under (2026-12-24: it lay on top like a
        // sawn pole)
        const int Points = 8;
        float wave = Rr(0f, 6.283f), bend = Rr(0.06f, 0.14f) * (random.Value() < 0.5f ? 1f : -1f);
        var tints = new[] { Tint(0.36f, 0.40f, 0.42f), Tint(0.50f, 0.56f, 0.60f) };
        var b = new TvShapeBuilder(random);
        void Strand(float from, float to, float side, float thick)
        {
            var pts = new float[Points * 3];
            var wide = new float[Points];
            for (int k = 0; k < Points; k++)
            {
                float t = k / (Points - 1f), at = from + (to - from) * t, off = (at * 2f - 1f) * l;
                float sway = bend * (float)Math.Sin(at * 7f + wave) + Rr(-0.025f, 0.025f) + side * t * t;
                float px = x + ex * off + dx * sway, pz = z + ez * off + dz * sway;
                float up = (float)Math.Sqrt(Math.Sin(Math.Min(1f, side != 0f ? 0.5f + t * 0.5f : t) * Math.PI) + 1e-4f);
                wide[k] = thick * (0.4f + 0.6f * up) * Rr(0.88f, 1.12f);
                pts[k * 3] = px; pts[k * 3 + 1] = H(px, pz) - 0.11f + (0.11f + thick * 0.35f) * Math.Min(1f, up * 1.15f); pts[k * 3 + 2] = pz;
            }
            b.Limb(pts, wide, 5, TvAtlas.PineBarkHigh, 1f, 0.8f, tints);
        }
        Strand(0f, 1f, 0f, r);
        if (random.Value() < 0.7f) Strand(0.45f, random.Value() < 0.5f ? 1.05f : -0.05f, Rr(0.3f, 0.6f) * (random.Value() < 0.5f ? 1f : -1f), r * 0.65f);
        woodMesh.Add(b.Done(), 0f, 0f, 0f, 1f, 1f, 1f, 0f);
    }

    // A stump: sawn flat, the bark on, its roots running out into the ground; an old one grey on top with moss creeping
    // up over it (2026-12-23)
    void Stump(float x, float y, float z, float r, float h, int bark, bool fresh)
    {
        var b = new TvShapeBuilder(random);
        int sides = Q >= 2 ? 9 : 6;
        float around = Math.Max(2f, (float)Math.Round(6.2832f * r / 0.4f));
        b.Limb(new[] { 0f, -0.15f, 0f, 0f, Math.Min(0.08f, h * 0.3f), 0f, 0f, h * 0.6f, 0f, 0f, h, 0f }, new[] { r * 1.5f, r * 1.24f, r * 1.04f, r }, sides,
               bark, around, 0.8f, new[] { Grey(0.55f), Grey(0.68f), Grey(0.84f), Grey(0.9f) });
        b.Disk(0f, h, 0f, r, sides, TvAtlas.StumpTop, fresh ? Tint(1.1f, 1.03f, 0.9f) : Tint(0.62f, 0.62f, 0.58f), r * 1.09f);
        if (Q >= 1)
        {
            int roots = 3 + (int)(random.Value() * 3f);
            float turn = Rr(0f, 6.283f);
            for (int k = 0; k < roots; k++)
            {
                float a = turn + (k + Rr(-0.25f, 0.25f)) * 6.283f / roots, ca = (float)Math.Cos(a), sa = (float)Math.Sin(a), reach = r * Rr(1.9f, 2.7f), bend = r * Rr(-0.5f, 0.5f);
                b.Limb(new[] { ca * r * 0.75f, Math.Min(0.16f, h * 0.6f), sa * r * 0.75f, ca * r * 1.45f, 0.03f, sa * r * 1.45f, ca * reach - sa * bend, -0.1f, sa * reach + ca * bend },
                       new[] { r * 0.34f, r * 0.26f, r * 0.1f }, Q >= 3 ? 5 : 3, bark, 1f, 0.8f, new[] { Grey(0.72f), Grey(0.66f), Grey(0.55f) });
            }
        }
        float yaw = Rr(0f, 6.283f);
        woodMesh.Add(b.Done(), x, y, z, 1f, 1f, 1f, yaw, 1f, Rr(-0.05f, 0.05f), Rr(-0.05f, 0.05f));
    }

    // The root plate of a fallen tree, standing on edge: a ragged cake of earth with the roots spread over it and torn off
    // round it. The trunk lies away from it along (sin yaw, cos yaw)
    void RootPlate(float x, float y, float z, float yaw)
    {
        var b = new TvShapeBuilder(random);
        float r = Rr(1f, 1.35f), mid = 0.62f;
        b.EarthPlate(mid, r, Q >= 2 ? 14 : 9, Q >= 2 ? 4 : 3, TvAtlas.PathSoil, Grey(1f), Grey(1.25f));
        int roots = Q >= 2 ? 15 : Q == 1 ? 10 : 6;
        for (int k = 0; k < roots; k++)
        {
            float a = (k + Rr(-0.35f, 0.35f)) * 6.283f / roots, ca = (float)Math.Cos(a), sa = (float)Math.Sin(a);
            float reach = r * Rr(1f, 1.4f), bend = Rr(-0.3f, 0.3f) * r, thick = Rr(0.022f, 0.06f), back = Rr(-0.25f, 0.2f);
            b.Limb(new[] { ca * r * 0.12f, mid + sa * r * 0.12f, -0.2f * r, ca * r * 0.55f - sa * bend * 0.3f, mid + sa * r * 0.55f + ca * bend * 0.3f, -0.21f * r,
                           ca * r * 0.92f, mid + sa * r * 0.92f, -0.1f * r, ca * reach - sa * bend, mid + sa * reach + ca * bend, back },
                   new[] { thick * 1.5f, thick * 1.1f, thick * 0.7f, 0.008f }, Q >= 2 ? 5 : 3, TvAtlas.DeadWood, 1f, 0.7f, new[] { Tint(0.62f, 0.5f, 0.4f), Tint(0.78f, 0.62f, 0.5f), Tint(0.85f, 0.7f, 0.57f), Tint(0.6f, 0.5f, 0.42f) });
        }
        woodMesh.Add(b.Done(), x, y, z, 1f, 1f, 1f, yaw, 1f, Rr(-0.12f, 0.12f));
    }

    // Stumps of felled trees in a managed forest, now and then a dead standing pine, and dead sticks on the ground
    void Stumps()
    {
        if (input.town != null) return;
        const float Step = 7f;
        float first = -R + 3f, last = R - 3f, firstX = first, firstZ = first;
        if (chunk)
        {
            firstX = FirstCell(ox, Step);
            firstZ = FirstCell(oz, Step);
            last = R - CellEdge;
        }
        for (float gz = firstZ; gz < last; gz += Step)
            for (float gx = firstX; gx < last; gx += Step)
            {
                if (chunk) Reseed(gx + Step * 0.5f, gz + Step * 0.5f, 29);
                float x = gx + Rr(0f, Step), z = gz + Rr(0f, Step);
                int kind = Base(CellAt(x, z));
                if (kind != WorldCell.Forest && kind != WorldCell.LightGreen && kind != WorldCell.OpenTrees) continue;
                float roll = random.Value();
                if (roll > 0.24f || Blocked(x, z, 1.2f)) continue;
                float y = H(x, z);
                if (roll < 0.11f)
                {
                    // A stump: sawn flat, the bark on, sunk a little into the moss
                    float r = Rr(0.16f, 0.3f), h = Rr(0.2f, 0.5f);
                    Stump(x, y, z, r, h, TvAtlas.PineBarkLow, false);
                    world.solids.Add(new TvSolid { x = x, z = z, r = r });
                }
                else if (roll < 0.2f)
                {
                    // A fallen branch or a thin dead trunk lying in the moss: runners step over it
                    float a = Rr(0f, 6.283f), l = Rr(1.6f, 5f), r0 = Rr(0.05f, 0.13f);
                    float bx = x + (float)Math.Cos(a) * l, bz = z + (float)Math.Sin(a) * l;
                    if (Blocked(bx, bz, 0.6f)) continue;
                    // (2026-11-25, Anders asked what the stick with white dots was: a thin branch with spruce bark, whose pale
                    // lichen patches shrank to dots; thin ones are bare grey-brown wood now)
                    Log(x, y + r0 * 0.6f, z, bx, H(bx, bz) + r0 * 0.4f, bz, r0, r0 * 0.55f, r0 > 0.1f && random.Value() < 0.5f ? TvAtlas.SpruceBark : TvAtlas.DeadWood);
                }
                else if (Q >= 1)
                {
                    // A dead pine, still standing: grey bare wood, broken top, a few dead branches
                    var b = new TvShapeBuilder(random);
                    float h = Rr(5f, 11f);
                    float[] pts = { 0f, -0.3f, 0f, Rr(-0.1f, 0.1f), h * 0.5f, Rr(-0.1f, 0.1f), Rr(-0.25f, 0.25f), h, Rr(-0.25f, 0.25f) };
                    b.Limb(pts, new[] { 0.2f, 0.13f, 0.05f }, Q >= 2 ? 8 : 5, TvAtlas.DeadWood, 2f, 1.4f, new[] { Grey(0.75f), Grey(0.9f), Grey(1f) });
                    for (int k = 0; k < 6; k++)
                    {
                        float yy = Rr(h * 0.35f, h * 0.95f), a = Rr(0f, 6.283f), l = Rr(0.4f, 1.4f) * (1.1f - yy / h);
                        float[] line = { 0f, yy, 0f, (float)Math.Cos(a) * l, yy + Rr(-0.2f, 0.3f), (float)Math.Sin(a) * l };
                        b.Limb(line, new[] { 0.04f, 0.01f }, 3, TvAtlas.DeadWood, 1f, 0.5f, new[] { Grey(0.8f) });
                    }
                    woodMesh.Add(b.Done(), x, y, z, 1f, 1f, 1f, Rr(0f, 6.283f));
                    world.solids.Add(new TvSolid { x = x, z = z, r = 0.22f });
                    world.trees++;
                }
            }
    }

    // ---- A clear-cut (hygge), 2026-11-25 after Anders' photos: the ground worked by the big machines ----
    // Stumps (some fresh and pale on top, some old and grey), logging slash lying everywhere and in low heaps, thin
    // branches, stones turned up, a tall dead snag now and then, young birches and spruces coming up, rows of
    // scarified soil (markberedning) and the wheel ruts of the forwarder. The rows and ruts follow one direction per
    // stretch of map, from the map's own position, so they run on from piece to piece.
    static bool CutKind(int kind) => kind == WorldCell.RoughOpen || kind == WorldCell.RoughOpenTrees;

    const bool ScarifiedRows = false;

    void ClearCut()
    {
        if (input.town != null) return;
        const float Step = 2.5f;
        float first = -R + 2f, last = R - 2f, firstX = first, firstZ = first;
        if (chunk)
        {
            firstX = FirstCell(ox, Step);
            firstZ = FirstCell(oz, Step);
            last = R - CellEdge;
        }
        var g = new TvShapeBuilder(random);
        float Height(float x, float z) => H(x, z);
        int found = 0;
        for (float gz = firstZ; gz < last; gz += Step)
            for (float gx = firstX; gx < last; gx += Step)
            {
                if (chunk) Reseed(gx + Step * 0.5f, gz + Step * 0.5f, 31);
                float x = gx + Rr(0f, Step), z = gz + Rr(0f, Step);
                if (!Inside(x, z, 2f)) continue;
                byte cell = CellAt(x, z);
                if (!CutKind(Base(cell)) || (cell & WorldCell.Marsh) != 0) continue;
                found++;
                if (ClearAt(x, z) < 0.8f || Blocked(x, z, 0.5f)) continue;
                float y = H(x, z), roll = random.Value();
                if (roll < 0.2f)
                {
                    // A stump: low, sawn flat; fresh ones pale yellow on top, old ones grey and cracked
                    bool fresh = random.Value() < 0.55f;
                    float r = Rr(0.13f, 0.32f), h = Rr(0.1f, 0.42f);
                    int bark = random.Value() < 0.5f ? TvAtlas.PineBarkLow : TvAtlas.SpruceBark;
                    Stump(x, y, z, r, h, bark, fresh);
                    world.solids.Add(new TvSolid { x = x, z = z, r = r });
                }
                else if (roll < 0.55f)
                {
                    // Slash lying on the ground, a branch or two over it
                    int n = 2 + (int)(random.Value() * 3.5f);
                    for (int k = 0; k < n; k++)
                    {
                        float sx = x + Rr(-1f, 1f), sz = z + Rr(-1f, 1f), size = Rr(0.55f, 1.3f);
                        g.GroundCard(sx, sz, size, size * Rr(0.7f, 1f), Rr(0f, 6.283f), Height, TvAtlas.Slash, Grey(Rr(0.72f, 1f)), 0f, 1f, Rr(0.04f, 0.12f));
                    }
                    if (random.Value() < 0.35f)
                    {
                        float a = Rr(0f, 6.283f), l = Rr(1f, 3f), r0 = Rr(0.025f, 0.06f);
                        float bx = x + (float)Math.Cos(a) * l, bz = z + (float)Math.Sin(a) * l;
                        if (!Blocked(bx, bz, 0.4f))
                            Log(x, y + r0 + 0.05f, z, bx, H(bx, bz) + r0 * 0.5f, bz, r0, r0 * 0.5f, random.Value() < 0.5f ? TvAtlas.SpruceBark : TvAtlas.DeadWood);
                    }
                }
                else if (roll < 0.585f)
                {
                    // A low heap of slash: branches leaning together
                    var b = new TvShapeBuilder(random);
                    float hr = Rr(0.7f, 1.4f), hh = Rr(0.4f, 0.85f);
                    int n = 6 + (int)(random.Value() * 4f);
                    for (int k = 0; k < n; k++)
                    {
                        float a = k * 6.283f / n + Rr(-0.3f, 0.3f), ca = (float)Math.Cos(a), sa = (float)Math.Sin(a), w = hr * Rr(0.6f, 0.9f);
                        b.Card(ca * hr * 0.55f, -0.05f, sa * hr * 0.55f, -sa * w * 0.5f, 0f, ca * w * 0.5f, -ca * hr * 0.6f, hh, -sa * hr * 0.6f,
                               ca, 0.7f, sa, TvAtlas.Slash, Grey(0.5f), Grey(Rr(0.8f, 1f)));
                    }
                    b.Card(-hr * 0.5f, hh * 0.8f, 0f, 0f, 0f, hr * 0.5f, hr, 0f, 0f, 0f, 1f, 0f, TvAtlas.Slash, Grey(0.9f), Grey(0.9f));
                    woodMesh.Add(b.Done(), x, y, z, 1f, 1f, 1f, Rr(0f, 6.283f));
                }
                else if (roll < 0.66f)
                {
                    // Stones the machines turned up, half in the ground
                    AddRock(x, z, Rr(0.15f, 0.6f), 0.28f, false);
                }
                else if (roll < 0.7f && Q >= 1)
                {
                    // Young trees coming up
                    bool leafy = random.Value() < 0.55f;
                    TvShape[] set = leafy ? youngLeafy : youngSpruce;
                    if (set == null) continue;
                    float sc = Rr(0.25f, 0.8f);
                    (chunk ? thicketMesh : treeMeshes[Tile(x, z)]).Add(set[(int)(random.Value() * set.Length) % set.Length], x, y - 0.05f, z,
                        sc * Rr(0.85f, 1.2f), sc, sc * Rr(0.85f, 1.2f), Rr(0f, 6.283f), Rr(0.8f, 1.1f), Rr(-0.05f, 0.05f), Rr(-0.05f, 0.05f));
                    world.trees++;
                }
                else if (roll < 0.705f)
                {
                    // A tall snag: a dead trunk left standing, its top broken off
                    var b = new TvShapeBuilder(random);
                    float h = Rr(2.2f, 6f), r = Rr(0.13f, 0.22f);
                    float[] pts = { 0f, -0.3f, 0f, Rr(-0.06f, 0.06f), h * 0.5f, Rr(-0.06f, 0.06f), Rr(-0.15f, 0.15f), h, Rr(-0.15f, 0.15f) };
                    b.Limb(pts, new[] { r, r * 0.85f, r * 0.6f }, Q >= 2 ? 8 : 5, TvAtlas.DeadWood, 2f, 1.4f, new[] { Grey(0.7f), Grey(0.85f), Grey(0.95f) });
                    woodMesh.Add(b.Done(), x, y, z, 1f, 1f, 1f, Rr(0f, 6.283f));
                    world.solids.Add(new TvSolid { x = x, z = z, r = r });
                }
            }
        if (found == 0) return;

        // Rows of scarified soil and the forwarder's wheel ruts, in global rows over the whole clear-cut
        double bx0 = Math.Floor((ox) / 300f), bz0 = Math.Floor((oz) / 300f);
        float dirA = TvRandom.Patches((float)bx0 * 0.73f + 11f, (float)bz0 * 0.71f + 5f) * 6.283f;
        float dx = (float)Math.Cos(dirA), dz = (float)Math.Sin(dirA);   // along the rows
        float nx = -dz, nz = dx;                                        // across
        float corner = R * 1.42f;
        float uC = ox * nx + oz * nz, vC = ox * dx + oz * dz;           // the piece's centre in row coordinates
        void Strip(float u, float vFrom, float vTo, float step, float chance, float halfW, float len, int salt, TvColor col, float wobble)
        {
            for (float v = (float)Math.Floor((vC + vFrom) / step) * step; v < vC + vTo; v += step)
            {
                float uu = u + wobble * (float)Math.Sin(v * 0.045f + u * 0.37f);
                float gxw = uu * nx + v * dx, gzw = uu * nz + v * dz;    // global (from the anchor)
                float lx = gxw - ox, lz = gzw - oz;
                if (!Inside(lx, lz, 1f)) continue;
                random.Reseed((int)Math.Floor(gxw * 3f), (int)Math.Floor(gzw * 3f), salt);
                if (random.Value() > chance) continue;
                byte cell = CellAt(lx, lz);
                if (!CutKind(Base(cell)) || ClearAt(lx, lz) < 0.6f || Blocked(lx, lz, 0.3f)) continue;
                float yaw = (float)Math.Atan2(dz, dx) + Rr(-0.12f, 0.12f);
                g.GroundCard(lx, lz, len * Rr(0.8f, 1.1f), halfW * Rr(0.8f, 1.2f), yaw, Height, TvAtlas.Soil, col, 0f, 1f, 0.025f);
            }
        }
        // The scarified rows and the wheel ruts are left out since 2026-11-26 (Anders: the brown and light rectangles in
        // rows looked odd, and ruts look like a path that is not on the map)
        if (ScarifiedRows)
        {
            // Scarified rows every 2.4 m, broken
            for (float u = (float)Math.Floor((uC - corner) / 2.4f) * 2.4f; u < uC + corner; u += 2.4f)
                Strip(u, -corner, corner, 1.5f, 0.72f, 0.36f, 0.8f, 41, Grey(0.92f), 0.25f);
            // Wheel ruts: a pair every 24 m, darker and wetter, unbroken
            for (float u = (float)Math.Floor((uC - corner) / 24f) * 24f + 7f; u < uC + corner; u += 24f)
                for (int side = -1; side <= 1; side += 2)
                    Strip(u + side * 0.95f, -corner, corner, 1.2f, 0.95f, 0.26f, 0.7f, 43 + side, Tint(0.62f, 0.58f, 0.55f), 1.4f);
        }
        if (!g.Empty) woodMesh.Add(g.Done(), 0f, 0f, 0f, 1f, 1f, 1f, 0f);
    }

    // ---- The forest floor's litter: needles, twigs, cones and leaves lying on the ground, and dead sticks ----
    // Only in the near detail (round the TV control, or the pieces right round the runner); none on Low.
    // A dead stick on the ground, round and crooked, a twig or two left on it (2026-12-23; it was a flat picture)
    void Stick(TvShapeBuilder b, float x, float z, float len, float yaw, TvColor c)
    {
        float ca = (float)Math.Cos(yaw), sa = (float)Math.Sin(yaw), r = len * Rr(0.010f, 0.017f), off = Rr(-0.09f, 0.09f) * len;
        float ax = x - ca * len * 0.5f, az = z - sa * len * 0.5f, bx = x - sa * off, bz = z + ca * off, ex = x + ca * len * 0.5f, ez = z + sa * len * 0.5f;
        float my = H(bx, bz) + 0.02f + r;
        b.LimbShift = Rr(0f, 1f);
        b.Limb(new[] { ax, H(ax, az) + 0.012f, az, bx, my, bz, ex, H(ex, ez) + Rr(0.01f, 0.06f), ez }, new[] { r, r * 0.85f, r * 0.35f }, 3, TvAtlas.DeadWood, 1f, 0.6f, new[] { c.Shade(0.85f), c, c });
        int twigs = Q >= 2 ? (int)(random.Value() * 2.6f) : 0;
        for (int k = 0; k < twigs; k++)
        {
            float f = Rr(0.1f, 0.8f), a = yaw + (random.Value() < 0.5f ? -1f : 1f) * Rr(0.5f, 1.1f), l = len * Rr(0.12f, 0.3f), px = bx + (ex - bx) * f, pz = bz + (ez - bz) * f;
            float tx = px + (float)Math.Cos(a) * l, tz = pz + (float)Math.Sin(a) * l;
            b.Limb(new[] { px, my, pz, tx, H(tx, tz) + Rr(0.01f, 0.09f), tz }, new[] { r * 0.5f, r * 0.2f }, 3, TvAtlas.DeadWood, 1f, 0.6f, new[] { c });
        }
        b.LimbShift = 0f;
    }

    void Litter()
    {
        if (Q == 0) return;
        const float Reach = 60f;
        float per = Q >= 3 ? 0.85f : Q == 2 ? 0.5f : 0.2f;   // cards per square metre of forest (more, 2026-11-25: everywhere)
        bool spruceWood = look.forest == TerrainLook.Spruce;
        if (spruceWood) per *= 1.6f;   // dead twigs and fallen branches lie thick under spruce (Anders' photos)
        float area = chunk ? (2f * R) * (2f * R) : (float)(Math.PI * Reach * Reach);
        int tries = (int)(area * per);
        var b = new TvShapeBuilder(random);
        float Height(float x, float z) => H(x, z);
        for (int i = 0; i < tries; i++)
        {
            float x, z;
            if (chunk) { x = Rr(-R, R); z = Rr(-R, R); }
            else
            {
                float a = Rr(0f, 6.283f), d = (float)Math.Sqrt(random.Value()) * Reach;
                x = (float)Math.Cos(a) * d;
                z = (float)Math.Sin(a) * d;
            }
            if (!Inside(x, z, 2f)) continue;
            byte cell = CellAt(x, z);
            int kind = Base(cell);
            bool forest = kind == WorldCell.Forest || kind == WorldCell.LightGreen || kind == WorldCell.Green || kind == WorldCell.DarkGreen
                          || kind == WorldCell.OpenTrees || kind == WorldCell.RoughOpenTrees;
            if (!forest || (cell & WorldCell.Marsh) != 0) continue;
            if (ClearAt(x, z) < 0.6f) continue;
            if (input.town != null && TownBare(x, z)) continue;
            float tint = Rr(0.75f, 1.05f);
            TvColor c = Grey(tint);
            // Reindeer lichen in pale cushions where the ground is dry and poor (Anders' photo of a pine heath):
            // the drier patches of the undergrowth (Undergrowth) and lichen or hard ground everywhere
            float patch = TvRandom.Patches((x + ox) * 0.05f + 40f, (z + oz) * 0.05f + 13f);
            bool dry = look.ground == TerrainLook.Lichen || look.ground == TerrainLook.Hard ? patch > 0.5f : patch > 0.6f && patch < 0.72f;
            // (a few in a moss forest, none in a spruce wood or under broad-leaved trees)
            bool heath = look.ground != TerrainLook.Moss && look.ground != TerrainLook.Grass;
            if (dry && random.Value() < (heath ? 0.45f : spruceWood || look.forest == TerrainLook.Beech || look.forest == TerrainLook.Birch ? 0f : 0.16f))
            {
                float s = Rr(0.6f, 1.5f);
                TvShape cushion = lichenShapes != null ? One(lichenShapes) : null;
                // (in the run-yourself world as copies with the undergrowth, RunTufts: only those in the picture are drawn)
                int copy = cushion != null && world.tuftRecords != null ? TuftIndex(cushion) : -1;
                if (copy >= 0)
                {
                    float sx = (H(x + 0.4f, z) - H(x - 0.4f, z)) / 0.8f, sz = (H(x, z + 0.4f) - H(x, z - 0.4f)) / 0.8f;
                    AddTuft(copy, x, H(x, z) - 0.02f, z, s * Rr(0.85f, 1.1f), Rr(0f, 6.283f), Rr(0.75f, 1f), Math.Max(-1f, Math.Min(1f, sx)), Math.Max(-1f, Math.Min(1f, sz)));
                }
                else if (cushion != null)
                    litterMesh.Add(cushion, x, H(x, z) - 0.02f, z,
                                   s, s * Rr(0.7f, 1.2f), s * Rr(0.7f, 1.2f), Rr(0f, 6.283f), Rr(0.75f, 1f));
                continue;
            }
            if (random.Value() < (spruceWood ? 0.38f : 0.22f))
            {
                Stick(b, x, z, Rr(0.35f, 1.1f), Rr(0f, 6.283f), c);
            }
            else
            {
                // Fallen leaves (the picture's lower half), more under broad-leaved trees; ragged edges, so the cards melt
                // into each other and the ground. The needles and cones are in the ground's own picture since 2026-12-23
                // (Docs/floor_tile.py), which costs no triangles
                bool leafWood = look.forest == TerrainLook.Birch || look.forest == TerrainLook.Beech;
                bool leafy = random.Value() < (leafWood ? 0.7f : 0.07f);
                bool broad = look.forest == TerrainLook.Beech ? random.Value() < 0.85f : random.Value() < 0.1f;
                float s = Rr(0.45f, 0.85f);
                float gx = H(x + 0.4f, z) - H(x - 0.4f, z), gz = H(x, z + 0.4f) - H(x, z - 0.4f);
                if (gx * gx + gz * gz > 0.6f) continue;   // (not up a cliff)
                if (leafy) b.GroundCard(x, z, s, s * 0.5f, Rr(0f, 6.283f), Height, TvAtlas.Litter, leafWood ? c.Shade(0.8f) : Tint(0.62f * tint, 0.58f * tint, 0.6f * tint), broad ? 0.5f : 0f, broad ? 1f : 0.5f, 0.02f);
            }
        }
        if (b.Empty) return;
        litterMesh.Add(b.Done(), 0f, 0f, 0f, 1f, 1f, 1f, 0f);
    }
}

// The run-yourself world's trees as copies of ready-made ones (RunTrees, 2026-11-25): the shapes in a fixed order, so a
// piece can say which shape each tree is by a number
public partial class TvWorldBuilder
{
    // The undergrowth's plants for a 3D quality, always in the same order (RunTufts draws them as copies)
    public static TvShape[] TuftShapes(int quality)
    {
        int q = Math.Max(0, Math.Min(3, quality));
        Flora f;
        lock (floraLock)
        {
            if (!floraCache.TryGetValue(q, out f))
            {
                f = BuildFlora(q);
                floraCache[q] = f;
            }
        }
        var list = new List<TvShape>();
        void Put(TvShape s) { if (s != null && !list.Contains(s)) list.Add(s); }
        foreach (TvShape[] set in new[] { f.berrySet, f.heathSet, f.lingonSet, f.crowSet, f.bogSet, f.grassSet, f.meadowSet, f.turfSet, f.lawnSet, f.fernSet, f.herbSet, f.mossSet,
                                       f.sedgeSet, f.fireweedSet, f.raspberrySet, f.reedSet, f.horsetailSet, f.brackenSet })
            foreach (TvShape s in set) Put(s);
        foreach (TvShape s in new[] { f.dry, f.shortGrass, f.sedge, f.flowers, f.juniper }) Put(s);
        foreach (TvShape s in f.thicket) Put(s);
        foreach (TvShape s in f.lichens) Put(s);
        foreach (TvShape s in f.mossPads) Put(s);
        TvShape[] shapes = list.ToArray();
        for (int i = 0; i < shapes.Length; i++) shapes[i].tuft = i;
        return shapes;
    }

    // The young trees of the thickets, drawn as copies like the undergrowth: all of them stay out to its end (the others
    // are thinned out with distance)
    public static bool TuftStays(int quality, TvShape shape)
    {
        lock (floraLock) return floraCache.TryGetValue(Math.Max(0, Math.Min(3, quality)), out Flora f) && f.thicket.Contains(shape);
    }

    // The same plants as TuftShapes, one for one, as they are close to the runner: real leaves and blades (TvUndergrowth;
    // 2026-12-23, Anders: the undergrowth looked like flat pictures). full: the closest metres; else the plainer ones after them. A plant without a 3D
    // version (juniper, the young trees) is itself.
    public static TvShape[] TuftClose(int quality, bool full)
    {
        TvShape[] far = TuftShapes(quality);
        int q = Math.Max(0, Math.Min(3, quality));
        lock (floraLock)
        {
            if (closeCache.TryGetValue(full ? q + 4 : q, out TvShape[] done)) return done;
            Flora f = floraCache[q];
            var close = new Dictionary<TvShape, TvShape>();
            // Radius and height as BuildFlora gives the set's k-th card patch
            void Set(TvShape[] set, float r, float h, Func<int, float, float, TvShape> make)
            {
                int n = set.Length;
                for (int k = 0; k < n; k++) close[set[k]] = make(k, r * (0.8f + 0.4f * k / Math.Max(1, n - 1)), h * (0.88f + 0.24f * ((k * 2) % n) / n));
            }
            const TvUndergrowth.Sprig Bil = TvUndergrowth.Sprig.Bilberry, Lin = TvUndergrowth.Sprig.Lingon, Hea = TvUndergrowth.Sprig.Heather, Cro = TvUndergrowth.Sprig.Crowberry,
                Ras = TvUndergrowth.Sprig.Raspberry;
            Set(f.berrySet, 0.52f, 0.36f, (k, r, h) => TvUndergrowth.Bush(501 + k, full, r, h, Bil, 120, 0.17f, 0.6f, 0.1f, White, "#5f7a35", 70, 0.026f, "#4c7226", "#86a848", "#2f3a5c", 0.007f));
            Set(f.heathSet, 0.46f, 0.31f, (k, r, h) => TvUndergrowth.Bush(511 + k, full, r, h, k == 1 ? Cro : Hea, 110, 0.17f, 0.45f, 0.15f, k == 1 ? Tint(0.95f, 0.9f, 0.75f) : White, "#5a4632"));
            Set(f.lingonSet, 0.45f, 0.17f, (k, r, h) => TvUndergrowth.Bush(521 + k, full, r, h, Lin, 120, 0.12f, 0.6f, 0.1f, White, null, 60, 0.02f, "#2c4c20", "#58823a", "#a82a22", 0.0075f));
            Set(f.crowSet, 0.55f, 0.16f, (k, r, h) => TvUndergrowth.Bush(531 + k, full, r, h, Cro, 130, 0.12f, 0.8f, 0.1f, White));
            Set(f.bogSet, 0.45f, 0.5f, (k, r, h) => TvUndergrowth.Bush(541 + k, full, r, h, k == 1 ? Cro : Bil, 90, 0.23f, 0.5f, 0.15f, k == 1 ? Tint(1f, 0.92f, 0.7f) : Tint(0.86f, 0.9f, 0.86f), "#6a4a32"));
            Set(f.grassSet, 0.36f, 0.5f, (k, r, h) => TvUndergrowth.Grass(551 + k, full, r, h, 40, 0.006f, 0.35f, 0.55f, 1.1f, "#5a6e2c", "#9aa850", new[] { TvUndergrowth.Straw }, 0.2f, 0.016f, 26, White));
            Set(f.meadowSet, 0.72f, 0.42f, (k, r, h) => TvUndergrowth.Grass(555 + k, full, r, h, 45, 0.005f, 1f, 0.3f, 0.8f, "#56702a", "#93ab4c", new[] { TvUndergrowth.Straw, "#cfae32", "#8a5a94" }, 0.25f, 0.014f, 80, White));
            Set(f.turfSet, 0.7f, 0.22f, (k, r, h) => TvUndergrowth.Grass(565 + k, full, r, h, 30, 0.005f, 1f, 0.4f, 1f, "#546b2a", "#8ba046", null, 0f, 0f, 105, Tint(0.92f, 0.96f, 0.9f)));
            for (int k = 0; k < f.lawnSet.Length; k++) close[f.lawnSet[k]] = LawnPatch(k, full, 0.72f, full ? 230 : 190, full ? 110 : 60);
            Set(f.fernSet, 0.72f, 0.5f, (k, r, h) => TvUndergrowth.Fern(581 + k, full, k == 0 ? 9 : 10, k == 0 ? 0.8f : 0.65f, k == 0 ? 0.24f : 0.2f, 0.95f, 0f, "#3f6a24"));
            Set(f.herbSet, 0.56f, 0.1f, (k, r, h) => TvUndergrowth.Herbs(591 + k, full, r, h, 60, 36, 0.024f, "#4c7a26", "#83aa46"));
            Set(f.mossSet, 0.56f, 0.05f, (k, r, h) => TvUndergrowth.Moss(595 + k, full, r, h, k % 3 == 2 ? 2 : 0, 130, 60));
            Set(f.sedgeSet, 0.7f, 0.52f, (k, r, h) => TvUndergrowth.Grass(601 + k, full, r, h, 45, 0.005f, 1f, 0.2f, 0.55f, "#5c6a2e", "#a09a52", new[] { TvUndergrowth.Cotton, TvUndergrowth.Spike }, 0.25f, 0.02f, 75, k == 1 ? Tint(0.86f, 0.90f, 0.80f) : k == 2 ? Tint(1f, 0.84f, 0.66f) : Tint(0.94f, 0.88f, 0.74f)));
            Set(f.fireweedSet, 0.62f, 1.1f, (k, r, h) => TvUndergrowth.Fireweed(611 + k, full, r, h, 17));
            Set(f.raspberrySet, 0.75f, 0.9f, (k, r, h) => TvUndergrowth.Bush(621 + k, full, r, h, Ras, 120, 0.29f, 0.75f, 0.05f, Tint(0.84f, 0.77f, 0.76f), "#7a6040", 18, 0.045f, "#42562c", "#687c44", "#b03038", 0.011f));
            Set(f.reedSet, 0.75f, 1.7f, (k, r, h) => TvUndergrowth.Grass(631 + k, full, r, h, 125, 0.013f, 1f, 0.16f, 0.45f, "#5e6b3a", "#858c58", new[] { TvUndergrowth.Spike }, 0.15f, 0.05f, 30, Tint(0.82f, 0.82f, 0.70f)));
            Set(f.horsetailSet, 0.55f, 0.38f, (k, r, h) => TvUndergrowth.Horsetail(641 + k, full, r, h, 38, "#54782c", "#93b254"));
            Set(f.brackenSet, 0.8f, 0.8f, (k, r, h) => TvUndergrowth.Fern(651 + k, full, 8, k == 0 ? 0.75f : 0.65f, k == 0 ? 0.36f : 0.31f, 0.4f, 0.55f, "#4a7226"));
            for (int k = 0; k < f.lichens.Length; k++)
                close[f.lichens[k]] = TvUndergrowth.Lichen(691 + k, full, LichenSizes[k][0], LichenSizes[k][1], LichenSizes[k][2], (int)LichenSizes[k][3], (int)LichenSizes[k][3]);
            for (int k = 0; k < f.mossPads.Length; k++) close[f.mossPads[k]] = TvUndergrowth.Moss(671 + k, full, 0.19f, 0.03f, k == 2 ? 1 : 0, 24, 14);
            close[f.dry] = TvUndergrowth.Grass(561, full, 0.34f, 0.46f, 40, 0.006f, 0.35f, 0.6f, 1.2f, "#8a7444", "#c0a86c", new[] { TvUndergrowth.Straw }, 0.2f, 0.016f, 26, Tint(1f, 0.78f, 0.75f));
            close[f.sedge] = TvUndergrowth.Grass(563, full, 0.38f, 0.56f, 45, 0.006f, 0.35f, 0.5f, 0.9f, "#5a662c", "#a39c56", new[] { TvUndergrowth.Spike }, 0.2f, 0.02f, 30, Tint(1f, 0.9f, 0.7f));
            close[f.flowers] = TvUndergrowth.Grass(564, full, 0.45f, 0.46f, 60, 0.005f, 0.9f, 0.3f, 0.7f, "#4f7028", "#8ca848", new[] { "#ece9dc", "#ece9dc", "#ece9dc", "#dcb62c", "#dcb62c", "#7d68b0", "#a8648e" }, 0.65f, 0.025f, 45, White);
            done = new TvShape[far.Length];
            for (int i = 0; i < far.Length; i++) done[i] = close.TryGetValue(far[i], out TvShape s) ? s : far[i];
            closeCache[full ? q + 4 : q] = done;
            return done;
        }
    }

    // A patch of mown lawn: short, even, thick, light down to the foot; in some a few daisies or clover heads
    static TvShape LawnPatch(int k, bool full, float radius, int tufts, int blades) =>
        TvUndergrowth.Grass(661 + k, full, radius, 0.095f, blades, 0.004f, 1f, 0.45f, 1f, "#5c7434", "#8ea34e", k == 3 && blades > 10 ? new[] { "#ece9dc", "#ece9dc", "#b87a9a" } : null, 0.12f, 0.011f,
                            tufts, new TvColor(208, 218, 196), 0.8f);

    // The cushions of reindeer lichen: half their length and width, their height, how many small pictures lie on them
    static readonly float[][] LichenSizes = { new[] { 0.3f, 0.2f, 0.06f, 26f }, new[] { 0.42f, 0.26f, 0.08f, 46f }, new[] { 0.2f, 0.16f, 0.05f, 14f }, new[] { 0.5f, 0.36f, 0.07f, 70f } };

    static readonly Dictionary<int, TvShape[]> closeCache = new Dictionary<int, TvShape[]>();

    // How far from the runner the 3D plants reach on each quality: the full ones, and the plainer ones after them; from there on the cards
    public static readonly float[] TuftFull = { 0f, 4f, 5.5f, 9f }, TuftLight = { 7f, 9f, 13f, 20f };
    public const float TuftBand = 2.5f;     // ... and over how many metres one turns into the next

    // A plant's number in TuftShapes, or -1 (then it is made into the mesh as before)
    static int TuftIndex(TvShape shape) => shape.tuft;

    // The full trees (near) or their far copies for a 3D quality, always in the same order: pines, young pines,
    // spruces, birches, broad-leaved, each with its half-grown ones. Far shape i is the same tree as full shape i.
    public static TvShape[] TreeShapes(int quality, bool near)
    {
        int q = Math.Max(0, Math.Min(3, quality));
        Flora f;
        lock (floraLock)
        {
            if (!floraCache.TryGetValue(q, out f))
            {
                f = BuildFlora(q);
                floraCache[q] = f;
            }
        }
        var list = new List<TvShape>();
        foreach (TvShape[] set in near ? new[] { f.pineNear, f.pine2Near, f.pineSmall, f.spruceNear, f.spruceSmall, f.birchNear, f.birchSmall, f.beechNear }
                                       : new[] { f.pineFar, f.pine2Far, f.pineSmallFar, f.spruceFar, f.spruceSmallFar, f.birchFar, f.birchSmallFar, f.beechFar })
            list.AddRange(set);
        list.Add(near ? f.bigTree : f.bigTreeFar);
        TvShape[] shapes = list.ToArray();
        for (int i = 0; i < shapes.Length; i++) shapes[i].tree = i;
        return shapes;
    }

    // The full shape of far shape i (for the pictures of far trees: they are taken of the full trees): the same tree
    public static int NearOf(int quality, int far) => far;

    float TreeIndex(TvShape shape, bool near)
    {
        if (shape == null) return -1f;
        if (shape.tree < 0) TreeShapes(input.quality, near);
        return shape.tree;
    }
}
