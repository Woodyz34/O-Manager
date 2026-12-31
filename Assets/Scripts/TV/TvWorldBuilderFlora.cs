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
        public TvShape[] berrySet, heathSet, lichens, lingonSet, crowSet, bogSet, grassSet, meadowSet, turfSet, lawnSet, fernSet, herbSet, mossSet,
                         sedgeSet, fireweedSet, nettleSet, raspberrySet, reedSet, horsetailSet, brackenSet;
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
            TvPlants.Spruce(201, d, 19f, 0.5f, 2.6f, 25, 0.42f), TvPlants.Spruce(202, d, 21f, 0.46f, 2.6f, 27, 0.4f),
            TvPlants.Spruce(203, d, 17f, 0.07f, 3.1f, 34, 0.4f), TvPlants.Spruce(204, d, 20f, 0.56f, 2.4f, 23, 0.45f),
            TvPlants.Spruce(205, d, 18f, 0.36f, 2.7f, 27, 0.42f)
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
            for (int k = 0; k < n; k++) set[k] = TvPlants.Tussock(seed + k, w * (0.85f + 0.3f * k / n), h * (0.85f + 0.3f * ((k * 2) % n) / n), few + 1, lean, tile, low, high);
            return set;
        }
        f.grassSet = Tussocks(551, 3, 0.75f, 0.52f, 0.45f, TvAtlas.Grass, Grey(0.62f), White);
        f.meadowSet = Patches(555, 4, 0.72f, 0.4f, TvAtlas.Meadow, 0.56f, -1, 1f, 0.65f, 1);
        f.turfSet = Patches(565, 3, 0.7f, 0.2f, TvAtlas.Meadow, 0.62f, -1, 1f, 0.72f, 1);
        // A town's mown lawns (2026-12-23): far off only a few short sprigs a patch, the ground's own colour does the rest. The
        // standing pictures of the tall grass, cut low, lay on a lawn like dropped sticks
        f.lawnSet = new TvShape[4];
        for (int k = 0; k < 4; k++) f.lawnSet[k] = LawnPatch(k, 1, 0.72f, 14, 3);
        f.grass = f.grassSet[0];
        f.dry = TvPlants.Tussock(561, 0.65f, 0.5f, few + 1, 0.45f, TvAtlas.Grass, Tint(0.76f, 0.60f, 0.50f), Tint(1f, 0.82f, 0.76f));
        f.shortGrass = f.turfSet[0];
        f.sedge = TvPlants.Tussock(563, 0.75f, 0.6f, few + 2, 0.3f, TvAtlas.Sedge, Grey(0.6f), Tint(0.95f, 0.95f, 0.88f));
        f.flowers = TvPlants.Tussock(564, 0.85f, 0.48f, few + 5, 0.35f, TvAtlas.Flowers, Grey(0.62f), White);
        f.juniper = TvPlants.Juniper(571, q, 1.7f, 0.55f);
        f.fernSet = new[] { TvPlants.Fern(581, q >= 2 ? 7 : 5, 0.8f, q >= 1), TvPlants.Fern(582, q >= 2 ? 8 : 6, 0.65f, q >= 1) };
        f.fern = f.fernSet[0];
        // Taller plants (2026-12-23): fireweed and raspberry on the clear-cuts, reed and sedge in the marsh, bracken and
        // wood horsetail in the forest
        f.sedgeSet = Patches(601, 3, 0.7f, 0.56f, TvAtlas.Sedge, 0.6f, -1, 1f, 0.6f, 2);
        f.fireweedSet = Patches(611, 3, 0.46f, 1.15f, TvAtlas.Fireweed, 0.8f, -1, 1f, 0.6f, -2);
        f.nettleSet = Patches(616, 3, 0.52f, 1f, TvAtlas.Nettle, 0.8f, -1, 1f, 0.6f, -1);
        f.raspberrySet = Patches(621, 3, 0.75f, 0.9f, TvAtlas.Raspberry, 1f, -1, 1f, 0.5f);
        f.reedSet = Patches(631, 3, 0.75f, 1.7f, TvAtlas.Reed, 1.36f, -1, 1f, 0.65f);
        f.horsetailSet = Patches(641, 3, 0.55f, 0.38f, TvAtlas.Horsetail, 0.42f, -1, 1f, 0.7f, 1);
        f.brackenSet = new[] { TvPlants.Bracken(651, 3, 0.85f, q >= 1), TvPlants.Bracken(652, 4, 0.75f, q >= 1) };
        // The small herbs (wood sorrel, may lily, chickweed wintergreen) and the tallest mosses, just over the ground
        f.herbSet = new[] { TvPlants.Herbs(591, 0.5f, q >= 2 ? 3 : 2, TvAtlas.Herbs, 0.36f, 0.06f), TvPlants.Herbs(592, 0.62f, q >= 2 ? 3 : 2, TvAtlas.Herbs, 0.36f, 0.07f) };
        f.mossSet = new[] { TvPlants.Patch(595, 0.5f, 0.085f, sides, TvAtlas.MossFringe, 0.3f, 0, -1, 1f, 0.75f), TvPlants.Patch(596, 0.62f, 0.1f, sides, TvAtlas.MossFringe, 0.3f, 0, -1, 1f, 0.75f) };
        // The same light and colour far off as close by (2026-12-28, Anders: reed far off was pale beige and turned dark green as
        // one came near): each kind's cards, drawn the same size as its 3D plants (TuftClose), came out up to two and a half times
        // too light. These bring the average of what is seen to the same (measured in linear light, red green blue)
        void Match(float red, float green, float blue, params TvShape[] set) { foreach (TvShape s in set) TintBy(s, red, green, blue); }
        Match(0.68f, 0.81f, 0.71f, f.heathSet);
        Match(0.62f, 0.67f, 0.68f, f.lingonSet);
        Match(0.56f, 0.61f, 0.65f, f.crowSet);
        Match(0.6f, 0.66f, 0.6f, f.bogSet);
        Match(0.94f, 0.87f, 0.94f, f.grassSet);
        Match(1.1f, 0.88f, 1.2f, f.meadowSet);
        Match(0.8f, 0.68f, 0.86f, f.turfSet);
        Match(0.56f, 0.54f, 0.38f, f.fernSet);
        Match(0.57f, 0.59f, 0.38f, f.herbSet);
        Match(1.29f, 1.14f, 1.6f, f.mossSet);
        Match(0.6f, 0.65f, 0.19f, f.sedgeSet);
        Match(0.91f, 0.74f, 0.8f, f.fireweedSet);
        Match(0.78f, 0.87f, 0.65f, f.nettleSet);
        Match(0.81f, 0.78f, 0.57f, f.raspberrySet);
        Match(0.43f, 0.42f, 0.38f, f.reedSet);
        Match(0.5f, 0.57f, 0.44f, f.horsetailSet);
        Match(0.51f, 0.5f, 0.33f, f.brackenSet);
        Match(0.74f, 0.66f, 1f, f.dry);
        Match(0.64f, 0.64f, 0.17f, f.sedge);
        Match(0.84f, 0.7f, 0.25f, f.flowers);
        // (2026-12-31: one heath patch is crowberry close by and was pink heather far off, one bog patch the same, and the sedges'
        // three colours were one: a bush that changed its kind as one came near)
        f.heathSet[1] = TvPlants.Patch(512, 0.46f * 0.93f, 0.32f * 1f, sides, TvAtlas.Crowberry, 0.4f, tops, TvAtlas.CrowTop, 0.42f, 0.75f);
        Match(0.4f, 0.41f, 0.26f, f.heathSet[1]);
        f.bogSet[1] = TvPlants.Patch(542, 0.45f, 0.5f * 0.96f, sides + 1, TvAtlas.Crowberry, 0.4f, tops, -1, 1f, 0.75f);
        Match(0.67f, 0.61f, 0.3f, f.bogSet[1]);
        Match(1.1f, 1.1f, 1.2f, f.sedgeSet[0]);
        Match(0.92f, 1.16f, 1.35f, f.sedgeSet[1]);
        Match(1.1f, 0.91f, 0.74f, f.sedgeSet[2]);
        // The young trees of the thickets as copies too (never thinned out with distance)
        f.thicket = new List<TvShape>(f.youngSpruce); f.thicket.AddRange(f.youngLeafy);
        // Reindeer lichen: low springy cushions, never round (2026-11-25, Anders: the flat white rings looked sick)
        f.lichens = new TvShape[LichenSizes.Length];
        for (int k = 0; k < f.lichens.Length; k++) f.lichens[k] = TvUndergrowth.Lichen(691 + k, 1, LichenSizes[k][0], LichenSizes[k][1], LichenSizes[k][2], (int)LichenSizes[k][3] / 2, 0);
        return f;
    }

    // Every corner's colour times this much light (linear)
    static void TintBy(TvShape s, float red, float green, float blue)
    {
        for (int i = 0; i + 2 < s.colors.Length; i += 3)
        {
            s.colors[i] = Lit(s.colors[i], red);
            s.colors[i + 1] = Lit(s.colors[i + 1], green);
            s.colors[i + 2] = Lit(s.colors[i + 2], blue);
        }
        byte Lit(byte c, float by) => (byte)Math.Min(255, (int)(c * Math.Pow(by, 1.0 / 2.2) + 0.5));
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

    // ---- Paths (2026-12-31, Anders with photos of real ones: they all looked the same, and flat): a strip on the ground that
    // wears the atlas's trodden earth, whose edges, needles, stones, ruts and moss the shader works out from the place
    // (TvPath.cginc). Lies on the ground's own path colour (Tracks), a little narrower, so the colour is its soft edge. ----

    // The kinds: their number in the shader, half their width (the shader has the same numbers) and how high they lie, so
    // two that cross never lie in the same plane. False: not a path
    static bool PathLook(WorldLineKind kind, out int look, out float half, out float lift)
    {
        switch (kind)
        {
            case WorldLineKind.SmallPath: look = 0; half = 0.72f; lift = 0.036f; return true;
            case WorldLineKind.Footpath: look = 1; half = 1.2f; lift = 0.042f; return true;
            case WorldLineKind.Track: look = 2; half = 1.7f; lift = 0.048f; return true;
            case WorldLineKind.FaintPath: look = 3; half = 0.52f; lift = 0.031f; return true;
            case WorldLineKind.Ride: look = 4; half = 1.3f; lift = 0.026f; return true;
            default: look = 0; half = lift = 0f; return false;
        }
    }

    // The knobs and hollows of a path: at most 3 cm over it, the same whatever piece they are built in
    float PathRough(float x, float z) => 0.06f * Math.Max(0f, TvRandom.Patches((x + ox) * 0.9f + 3f, (z + oz) * 0.9f + 71f) - 0.42f);

    // Every step of about 0.8 m along the paths, each in the piece its middle is in, so a path runs on across the pieces:
    // its ends and the ground there; broken: where the line stops for a while
    void PathSteps(float[] c, Action<float, float, float, float, int> step, Action broken)
    {
        const float Step = 0.8f;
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
                if (Inside(mx, mz, 1f) && kind != WorldCell.Water && kind != WorldCell.Paved && kind != WorldCell.Building) step(x0, z0, x1, z1, kind);
                else broken();
            }
        }
        broken();
    }

    static bool InWood(int kind) => kind == WorldCell.Forest || kind == WorldCell.LightGreen || kind == WorldCell.Green || kind == WorldCell.DarkGreen;

    void PathStrips()
    {
        if (input.town != null) return;
        foreach (var line in lines)
        {
            if (!PathLook(line.kind, out int look, out float half, out float lift)) continue;
            var xs = new List<float>();
            var zs = new List<float>();
            var b = new TvShapeBuilder(random);
            PathSteps(line.xz, (x0, z0, x1, z1, kind) =>
            {
                if (xs.Count == 0) { xs.Add(x0); zs.Add(z0); }
                xs.Add(x1); zs.Add(z1);
                // Roots across a path in the forest (Medium and up): one now and then, and close together where the big trees'
                // roots lie bare
                if (Q < 2 || line.kind == WorldLineKind.Track || !InWood(kind)) return;
                float mx = (x0 + x1) / 2f, mz = (z0 + z1) / 2f, len = Math.Max(0.01f, (float)Math.Sqrt((x1 - x0) * (x1 - x0) + (z1 - z0) * (z1 - z0)));
                if (chunk) Reseed(mx * 3f, mz * 3f, 31);
                float bare = TvRandom.Patches((mx + ox) * 0.07f + 51f, (mz + oz) * 0.07f + 9f);
                float share = (bare > 0.52f ? 0.62f : 0.12f) * (line.kind == WorldLineKind.Ride ? 0.4f : 1f);
                if (random.Value() < share) Root(mx, mz, (x1 - x0) / len, (z1 - z0) / len, half);
                if (Q >= 3 && bare > 0.52f && random.Value() < share) Root(mx + (x1 - x0) * 0.4f, mz + (z1 - z0) * 0.4f, (x1 - x0) / len, (z1 - z0) / len, half * 0.8f);
            }, () =>
            {
                if (xs.Count >= 2)
                    b.Strip(xs.ToArray(), zs.ToArray(), new float[xs.Count], half, H, TvAtlas.PathGround + look * 0.1f, Grey(1f), lift, Q >= 1 ? PathRough : null);
                xs.Clear(); zs.Clear();
            });
            TvShape shape = b.Done();
            if (shape.positions.Length > 0) pathMesh.Add(shape, 0f, 0f, 0f, 1f, 1f, 1f, 0f);
        }
    }

    // What lies loose on the paths and grows in the middle of them, in the near detail only (as Litter; none on Low, where the
    // shader's own stones and needles are left): sticks, stones that stand up out of the ground, tufts of grass
    void PathLitter()
    {
        if (Q == 0 || input.town != null) return;
        var b = new TvShapeBuilder(random);
        foreach (var line in lines)
        {
            if (!PathLook(line.kind, out int look, out float half, out float lift)) continue;
            float stones = look == 2 ? 0.75f : look == 1 ? 0.62f : look == 0 ? 0.34f : look == 4 ? 0.34f : 0.14f;
            float sticks = look == 4 ? 0.65f : look == 2 ? 0.25f : look == 3 ? 0.25f : 0.45f;
            PathSteps(line.xz, (x0, z0, x1, z1, kind) =>
            {
                float mx = (x0 + x1) / 2f, mz = (z0 + z1) / 2f, len = Math.Max(0.01f, (float)Math.Sqrt((x1 - x0) * (x1 - x0) + (z1 - z0) * (z1 - z0)));
                float dx = (x1 - x0) / len, dz = (z1 - z0) / len;
                if (chunk) Reseed(mx * 3f, mz * 3f, 37);
                float worn = TvRandom.Patches((mx + ox) * 0.09f + 17f, (mz + oz) * 0.09f + 33f);
                for (int k = 0; k < (Q >= 3 ? 3 : Q); k++)
                {
                    if (random.Value() > stones * (0.3f + 1.6f * worn)) continue;
                    float off = Rr(-0.9f, 0.9f) * half, on = Rr(-0.4f, 0.4f), x = mx - dz * off + dx * on, z = mz + dx * off + dz * on;
                    float r = random.Value(), s = 0.035f + 0.15f * r * r * r + (random.Value() < 0.06f ? 0.08f : 0f);
                    if (look != 2) s = Math.Min(s, half * 0.2f);
                    LayRock(Q >= 2 && s > 0.06f ? One(rocks) : One(rocksLow), x, z, s, s * Rr(0.7f, 1f), s * 0.42f - lift, Rr(0f, 6.283f), Rr(0.72f, 1f), litterMesh);
                }
                if (InWood(kind) && random.Value() < sticks)
                {
                    float off = Rr(-1f, 1f) * half;
                    Stick(b, mx - dz * off, mz + dx * off, Rr(0.18f, look == 4 ? 1.1f : 0.65f), Rr(0f, 6.283f), Grey(Rr(0.6f, 0.95f)), lift + 0.012f);
                }
                // The grass between the wheel ruts
                if ((look == 2 || look == 4) && world.tuftRecords != null && worn < 0.62f)
                    for (int k = 0; k < 4; k++)
                    {
                        if (random.Value() > (look == 2 ? 0.7f : 0.55f)) continue;
                        float off = Rr(-0.2f, 0.2f), on = Rr(-0.4f, 0.4f), x = mx - dz * off + dx * on, z = mz + dx * off + dz * on;
                        TvShape shape = One(look == 2 || random.Value() < 0.5f ? flora.turfSet : flora.mossSet);
                        float sx = (H(x + 0.4f, z) - H(x - 0.4f, z)) / 0.8f, sz = (H(x, z + 0.4f) - H(x, z - 0.4f)) / 0.8f;
                        AddTuft(TuftIndex(shape), x, H(x, z) + lift * 0.6f, z, Rr(0.45f, 0.8f), Rr(0f, 6.283f), Rr(0.8f, 1.05f), Math.Max(-1f, Math.Min(1f, sx)), Math.Max(-1f, Math.Min(1f, sz)), Rr(0.6f, 1.1f));
                    }
            }, () => { });
        }
        if (!b.Empty) litterMesh.Add(b.Done(), 0f, 0f, 0f, 1f, 1f, 1f, 0f);
    }

    // A pine root lying across a path: comes out of the ground on one side, arches a little and goes under on the other
    void Root(float x, float z, float dx, float dz, float half)
    {
        float sx = -dz, sz = dx, turn = Rr(-0.9f, 0.9f);
        float ex = sx + dx * turn, ez = sz + dz * turn, l = half + Rr(0.3f, 0.9f), r = 0.02f + 0.045f * random.Value() * random.Value();
        // Wavy, only its back out of the ground, worn thin at both ends where it goes under (2026-12-24: it lay on top like a
        // sawn pole)
        const int Points = 8;
        float wave = Rr(0f, 6.283f), bend = Rr(0.08f, 0.24f) * (random.Value() < 0.5f ? 1f : -1f);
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
        if (random.Value() < 0.4f) Strand(Rr(0.25f, 0.7f), random.Value() < 0.5f ? 0.95f : 0.05f, Rr(0.4f, 0.8f) * (random.Value() < 0.5f ? 1f : -1f), r * 0.45f);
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
    // branches, stones turned up, a tall dead snag now and then, young birches and spruces coming up.
    static bool CutKind(int kind) => kind == WorldCell.RoughOpen || kind == WorldCell.RoughOpenTrees;

    // A stick on the ground of a clear-cut, one end a little up
    void LooseStick(TvShapeBuilder b, float x, float z)
    {
        float a = Rr(0f, 6.283f), l = Rr(0.7f, 2.2f), r = Rr(0.011f, 0.03f), ca = (float)Math.Cos(a) * l * 0.5f, sa = (float)Math.Sin(a) * l * 0.5f, up = Rr(0f, 0.5f) * Rr(0.4f, 1f), bend = Rr(-0.06f, 0.1f) * l;
        if (ClearAt(x + ca, z + sa) < 0.1f || ClearAt(x - ca, z - sa) < 0.1f) return;
        TvColor c = Grey(Rr(0.75f, 1f));
        b.Limb(new[] { x - ca, H(x - ca, z - sa) + r, z - sa, x - sa * bend, H(x, z) + r + up * 0.5f + Rr(0f, 0.06f), z + ca * bend, x + ca, H(x + ca, z + sa) + r + up, z + sa },
               new[] { r, r * 0.8f, r * 0.45f }, 3, random.Value() < 0.25f ? TvAtlas.SpruceBark : TvAtlas.DeadWood, 1f, 0.8f, new[] { c, c, c });
    }

    // ---- Brush piles: branches and tops heaped up all over a clear-cut (2026-12-26, Anders: up to 1.5 m high and some 2 m
    // wide, in different shapes, so one sees at once that it is a clear-cut) ----

    // The same places and the same shapes on every 3D quality, out to where one sees: someone behind one is hidden for all.
    // They are solid: one runs round them
    void BrushPiles()
    {
        const float Step = 10f;
        float first = -R + 4f, last = R - 4f, firstX = first, firstZ = first;
        if (chunk)
        {
            firstX = FirstCell(ox, Step);
            firstZ = FirstCell(oz, Step);
            last = R - CellEdge;
        }
        TvShape[] piles = null;
        for (float gz = firstZ; gz < last; gz += Step)
            for (float gx = firstX; gx < last; gx += Step)
            {
                if (chunk) Reseed(gx + Step * 0.5f, gz + Step * 0.5f, 37);
                // (at least three metres between two of them, always a way through)
                float x = gx + Rr(2.2f, Step - 2.2f), z = gz + Rr(2.2f, Step - 2.2f), chance = random.Value(), yaw = Rr(0f, 6.283f), size = Rr(0.85f, 1.12f), high = Rr(0.85f, 1.08f), tint = Rr(0.82f, 1.05f);
                int which = (int)(random.Value() * PileShapes) % PileShapes;
                if (chance > 0.62f || !Inside(x, z, 0f)) continue;
                byte cell = CellAt(x, z);
                if (!CutKind(Base(cell)) || (cell & WorldCell.Marsh) != 0) continue;
                float sx = (H(x + 1f, z) - H(x - 1f, z)) / 2f, sz = (H(x, z + 1f) - H(x, z - 1f)) / 2f;
                if (sx * sx + sz * sz > 0.35f) continue;                     // (not on a cliff)
                float half = PileSize[which][0] * size, wide = PileSize[which][1] * size, r = wide * 0.86f, off = Math.Max(0f, half * 0.92f - r);
                if (ClearAt(x, z) < half + 0.8f || Blocked(x, z, 0.5f)) continue;
                // (not half out over a path, a marsh or into the trees either)
                bool room = true;
                for (int k = 0; k < 8 && room; k++)
                {
                    float px = x + (float)Math.Cos(k * 0.785f) * (half + 0.4f), pz = z + (float)Math.Sin(k * 0.785f) * (half + 0.4f);
                    byte c = CellAt(px, pz);
                    room = CutKind(Base(c)) && (c & WorldCell.Marsh) == 0 && !NearFlag(px, pz, 1.6f);
                }
                if (!room) continue;
                piles ??= Piles();
                // (with the stones: they are there on every quality and all the way out, which the dead wood is not)
                rockMesh.Add(piles[which], x, H(x, z) - 0.04f, z, size, size * high, size, yaw, tint, slopeX: sx, slopeZ: sz);
                float ca = (float)Math.Cos(yaw), sa = (float)Math.Sin(yaw);
                world.solids.Add(new TvSolid { x = x + ca * off, z = z - sa * off, r = r });
                if (off > 0.2f) world.solids.Add(new TvSolid { x = x - ca * off, z = z + sa * off, r = r });
            }
    }

    // Half the length and the width, the height, and how square they are (2 round, more: corners)
    static readonly float[][] PileSize = { new[] { 1.05f, 1.0f, 1.4f, 2f }, new[] { 1.6f, 0.9f, 1.15f, 2.4f }, new[] { 1.05f, 1.05f, 1.2f, 4f }, new[] { 1.3f, 1.15f, 0.95f, 2.6f }, new[] { 0.95f, 0.85f, 1.5f, 2.2f }, new[] { 1.45f, 1.05f, 1.35f, 3f } };
    static int PileShapes => PileSize.Length;
    static TvShape[] pileShapes;
    static readonly object pileLock = new object();

    static TvShape[] Piles()
    {
        lock (pileLock)
        {
            if (pileShapes != null) return pileShapes;
            var made = new TvShape[PileShapes];
            for (int i = 0; i < made.Length; i++) made[i] = Pile(8800 + i * 17, PileSize[i][0], PileSize[i][1], PileSize[i][2], PileSize[i][3]);
            return pileShapes = made;
        }
    }

    static TvShape Pile(int seed, float a, float c, float high, float square)
    {
        var r = new TvRandom(seed);
        var b = new TvShapeBuilder(r);
        float Between(float lo, float hi) => lo + (hi - lo) * r.Value();
        // The heap's own height at a place
        float Top(float x, float z)
        {
            float rho = (float)Math.Pow(Math.Pow(Math.Abs(x / a), square) + Math.Pow(Math.Abs(z / c), square), 1.0 / square);
            return rho >= 1f ? 0f : high * 0.9f * (float)Math.Pow(1f - rho * rho, 0.55);
        }
        TvColor Wood(float light)
        {
            float pick = r.Value();
            return pick < 0.35f ? Tint(light, light * 0.93f, light * 0.85f) : pick < 0.6f ? Tint(light * 0.88f, light * 0.76f, light * 0.64f) : Grey(light * 0.95f);
        }
        // (the picture of brush is a warm brown: old brush is greyer)
        TvColor Brush(float light) => Tint(light * Between(0.72f, 0.95f), light * 0.9f, light);
        int Bark() { float pick = r.Value(); return pick < 0.22f ? TvAtlas.SpruceBark : pick < 0.8f ? TvAtlas.DeadWood : pick < 0.93f ? TvAtlas.PineBarkHigh : TvAtlas.BirchBark; }

        // The dark inside: brush seen between the sticks, so one does not look straight through
        for (int k = 0; k < 9; k++)
        {
            float az = k * 0.698f + Between(-0.2f, 0.2f), ca = (float)Math.Cos(az), sa = (float)Math.Sin(az), w = (a + c) * 0.5f * Between(0.62f, 0.8f);
            b.Card(ca * a * 0.72f, -0.1f, sa * c * 0.72f, -sa * w, 0f, ca * w, -ca * a * 0.5f, high * 0.95f, -sa * c * 0.5f, ca, 0.6f, sa, TvAtlas.Slash, Brush(0.34f), Brush(0.6f));
        }
        // Brush on the outside, and dry spruce tops with the needles gone brown
        for (int k = 0; k < 22; k++)
        {
            float az = k * 2.39996f, rho = 0.2f + 0.8f * (k + 0.5f) / 22f, x = (float)Math.Cos(az) * a * rho, z = (float)Math.Sin(az) * c * rho, y = Top(x, z);
            float nx = (Top(x - 0.15f, z) - Top(x + 0.15f, z)) / 0.3f, nz = (Top(x, z - 0.15f) - Top(x, z + 0.15f)) / 0.3f, l = (float)Math.Sqrt(nx * nx + 1f + nz * nz);
            nx /= l; nz /= l;
            float ny = 1f / l, turn = Between(0f, 6.283f), tx = (float)Math.Cos(turn), tz = (float)Math.Sin(turn), ty = -(tx * nx + tz * nz) / Math.Max(0.35f, ny), tl = (float)Math.Sqrt(tx * tx + ty * ty + tz * tz);
            tx /= tl; ty /= tl; tz /= tl;
            // (the other way across it: the normal times the first)
            float ux = ny * tz - nz * ty, uy = nz * tx - nx * tz, uz = nx * ty - ny * tx, s = Between(0.42f, 0.66f);
            bool spray = k % 7 == 3;
            TvColor low = spray ? Tint(0.62f, 0.4f, 0.27f) : Brush(Between(0.55f, 0.75f)), top = spray ? Tint(0.85f, 0.56f, 0.38f) : Brush(Between(0.8f, 1f));
            b.Card(x - ux * s + nx * 0.05f, y - uy * s + 0.03f, z - uz * s + nz * 0.05f, tx * s, ty * s, tz * s, ux * 2f * s, uy * 2f * s, uz * 2f * s, nx, ny, nz, spray ? TvAtlas.SpruceSpray : TvAtlas.Slash, low, top);
        }
        // Sticks lying across the heap every way
        for (int k = 0; k < 64; k++)
        {
            float az = k * 2.39996f + Between(-0.3f, 0.3f), rho = (float)Math.Sqrt((k + 0.5f) / 64f) * 1.02f, x = (float)Math.Cos(az) * a * rho, z = (float)Math.Sin(az) * c * rho;
            float turn = Between(0f, 6.283f), len = Between(0.8f, 2f), dx = (float)Math.Cos(turn) * len * 0.5f, dz = (float)Math.Sin(turn) * len * 0.5f, thick = Between(0.012f, 0.036f);
            float y = Top(x, z) * Between(0.86f, 1.08f) + 0.06f, slope = (Top(x + dx * 0.5f, z + dz * 0.5f) - Top(x - dx * 0.5f, z - dz * 0.5f)) * Between(0.5f, 1.1f) + Between(-0.12f, 0.12f);
            TvColor w = Wood(Between(0.7f, 1f));
            b.Limb(new[] { x - dx, Math.Max(-0.02f, y - slope), z - dz, x + dx, Math.Max(-0.02f, y + slope), z + dz }, new[] { thick, thick * 0.5f }, 3, Bark(), 1f, 0.7f, new[] { w, w });
        }
        // Long ones leaning up against it from the ground, some standing out over the top
        for (int k = 0; k < 18; k++)
        {
            float az = k * 0.349f + Between(-0.2f, 0.2f), ca = (float)Math.Cos(az), sa = (float)Math.Sin(az), over = Between(-0.6f, 0.25f), thick = Between(0.014f, 0.036f), side = Between(-0.7f, 0.7f);
            float fx = ca * a * 1.08f, fz = sa * c * 1.08f, tx = -ca * a * over - sa * side, tz = -sa * c * over + ca * side, ty = Math.Min(high * 1.05f, Top(tx, tz) + Between(0.05f, 0.25f));
            TvColor w = Wood(Between(0.75f, 1f));
            b.Limb(new[] { fx, -0.05f, fz, (fx + tx) * 0.5f, ty * 0.56f + Between(0f, 0.08f), (fz + tz) * 0.5f, tx, ty, tz }, new[] { thick, thick * 0.8f, thick * 0.4f }, 3, Bark(), 1f, 0.7f, new[] { w.Shade(0.75f), w, w });
        }
        // A few thick tops and short logs, sawn at one end
        for (int k = 0; k < 5; k++)
        {
            float turn = k * 1.9f + Between(-0.4f, 0.4f), len = Between(1.3f, 2f), dx = (float)Math.Cos(turn) * len * 0.5f, dz = (float)Math.Sin(turn) * len * 0.5f, x = Between(-0.4f, 0.4f) * a, z = Between(-0.4f, 0.4f) * c, thick = Between(0.05f, 0.085f);
            float y = Top(x, z) * Between(0.45f, 0.95f) + 0.05f, slope = Between(-0.22f, 0.22f);
            TvColor w = Grey(Between(0.8f, 1f));
            b.Limb(new[] { x - dx, y - slope, z - dz, x - dx, y - slope, z - dz, x + dx, y + slope, z + dz }, new[] { 0.002f, thick, thick * 0.7f }, 5, k % 2 == 0 ? TvAtlas.SpruceBark : TvAtlas.PineBarkHigh, 1f, 0.8f, new[] { Tint(1f, 0.85f, 0.6f), w, w });
        }
        return b.Done();
    }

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
        BrushPiles();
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
                if (roll < 0.22f)
                {
                    // A stump: sawn flat, some low, some knee-high and wide (2026-12-26, Anders: other heights and sizes); fresh ones pale yellow on top, old ones grey and cracked
                    bool fresh = random.Value() < 0.55f;
                    float big = random.Value(), r = 0.15f + 0.3f * big * big + Rr(0f, 0.06f), h = Rr(0.16f, 0.5f) + (random.Value() < 0.3f ? Rr(0.1f, 0.35f) : 0f);
                    int bark = random.Value() < 0.5f ? TvAtlas.PineBarkLow : TvAtlas.SpruceBark;
                    Stump(x, y, z, r, h, bark, fresh);
                    world.solids.Add(new TvSolid { x = x, z = z, r = r });
                }
                else if (roll < 0.7f)
                {
                    // Slash lying on the ground, a branch or two over it
                    int n = 3 + (int)(random.Value() * 3.5f);
                    for (int k = 0; k < n; k++)
                    {
                        float sx = x + Rr(-1f, 1f), sz = z + Rr(-1f, 1f), size = Rr(0.55f, 1.3f);
                        g.GroundCard(sx, sz, size, size * Rr(0.7f, 1f), Rr(0f, 6.283f), Height, TvAtlas.Slash, Grey(Rr(0.72f, 1f)), 0f, 1f, Rr(0.04f, 0.12f));
                    }
                    // Branches the machine left, across each other, one end up on the next (2026-12-26, Anders: many more sticks)
                    for (int k = 0; k < 5; k++) LooseStick(g, x + Rr(-1.1f, 1.1f), z + Rr(-1.1f, 1.1f));
                    if (random.Value() < 0.12f)
                    {
                        float a = Rr(0f, 6.283f), l = Rr(1f, 3f), r0 = Rr(0.025f, 0.06f);
                        float bx = x + (float)Math.Cos(a) * l, bz = z + (float)Math.Sin(a) * l;
                        if (!Blocked(bx, bz, 0.4f))
                            Log(x, y + r0 + 0.05f, z, bx, H(bx, bz) + r0 * 0.5f, bz, r0, r0 * 0.5f, random.Value() < 0.5f ? TvAtlas.SpruceBark : TvAtlas.DeadWood);
                    }
                }
                else if (roll < 0.76f)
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
                else if (roll < 0.81f)
                {
                    // Stones the machines turned up, half in the ground
                    AddRock(x, z, Rr(0.15f, 0.6f), 0.28f, false);
                }
                else if (roll < 0.85f && Q >= 1)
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
                else if (roll > 0.995f)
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

        // (No rows of scarified soil and no wheel ruts, 2026-11-26, Anders: the brown and light rectangles in rows looked
        // odd, and ruts look like a path that is not on the map)
        if (!g.Empty) woodMesh.Add(g.Done(), 0f, 0f, 0f, 1f, 1f, 1f, 0f);
    }

    // ---- The forest floor's litter: needles, twigs, cones and leaves lying on the ground, and dead sticks ----
    // Only in the near detail (round the TV control, or the pieces right round the runner); none on Low.
    // A dead stick on the ground, round and crooked, a twig or two left on it (2026-12-23; it was a flat picture)
    void Stick(TvShapeBuilder b, float x, float z, float len, float yaw, TvColor c, float lift = 0f)
    {
        float ca = (float)Math.Cos(yaw), sa = (float)Math.Sin(yaw), r = len * Rr(0.010f, 0.017f), off = Rr(-0.09f, 0.09f) * len;
        float ax = x - ca * len * 0.5f, az = z - sa * len * 0.5f, bx = x - sa * off, bz = z + ca * off, ex = x + ca * len * 0.5f, ez = z + sa * len * 0.5f;
        float my = H(bx, bz) + 0.02f + r + lift;
        b.LimbShift = Rr(0f, 1f);
        b.Limb(new[] { ax, H(ax, az) + 0.012f + lift, az, bx, my, bz, ex, H(ex, ez) + Rr(0.01f, 0.06f) + lift, ez }, new[] { r, r * 0.85f, r * 0.35f }, 3, TvAtlas.DeadWood, 1f, 0.6f, new[] { c.Shade(0.85f), c, c });
        int twigs = Q >= 2 ? (int)(random.Value() * 2.6f) : 0;
        for (int k = 0; k < twigs; k++)
        {
            float f = Rr(0.1f, 0.8f), a = yaw + (random.Value() < 0.5f ? -1f : 1f) * Rr(0.5f, 1.1f), l = len * Rr(0.12f, 0.3f), px = bx + (ex - bx) * f, pz = bz + (ez - bz) * f;
            float tx = px + (float)Math.Cos(a) * l, tz = pz + (float)Math.Sin(a) * l;
            b.Limb(new[] { px, my, pz, tx, H(tx, tz) + Rr(0.01f, 0.09f) + lift, tz }, new[] { r * 0.5f, r * 0.2f }, 3, TvAtlas.DeadWood, 1f, 0.6f, new[] { c });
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
                                       f.sedgeSet, f.fireweedSet, f.nettleSet, f.raspberrySet, f.reedSet, f.horsetailSet, f.brackenSet })
            foreach (TvShape s in set) Put(s);
        foreach (TvShape s in new[] { f.dry, f.shortGrass, f.sedge, f.flowers, f.juniper }) Put(s);
        foreach (TvShape s in f.thicket) Put(s);
        foreach (TvShape s in f.lichens) Put(s);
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
    // 2026-12-23, Anders: the undergrowth looked like flat pictures). plain: 0 the closest metres, 1 and 2 the plainer ones after them. A plant without a 3D
    // version (juniper, the young trees) is itself.
    public static TvShape[] TuftClose(int quality, int plain)
    {
        TvShape[] far = TuftShapes(quality);
        int q = Math.Max(0, Math.Min(3, quality));
        lock (floraLock)
        {
            if (closeCache.TryGetValue(plain * 4 + q, out TvShape[] done)) return done;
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
            Set(f.berrySet, 0.52f, 0.36f, (k, r, h) => TvUndergrowth.Bush(501 + k, plain, r, h, Bil, 120, 0.17f, 0.6f, 0.1f, White, "#5f7a35", 70, 0.026f, "#4c7226", "#86a848", "#2f3a5c", 0.007f));
            Set(f.heathSet, 0.46f, 0.31f, (k, r, h) => TvUndergrowth.Bush(511 + k, plain, r, h, k == 1 ? Cro : Hea, 110, 0.17f, 0.45f, 0.15f, k == 1 ? Tint(0.95f, 0.9f, 0.75f) : White, "#5a4632"));
            Set(f.lingonSet, 0.45f, 0.17f, (k, r, h) => TvUndergrowth.Bush(521 + k, plain, r, h, Lin, 120, 0.12f, 0.6f, 0.1f, White, null, 60, 0.02f, "#2c4c20", "#58823a", "#a82a22", 0.0075f));
            Set(f.crowSet, 0.55f, 0.16f, (k, r, h) => TvUndergrowth.Bush(531 + k, plain, r, h, Cro, 130, 0.12f, 0.8f, 0.1f, White));
            Set(f.bogSet, 0.45f, 0.5f, (k, r, h) => TvUndergrowth.Bush(541 + k, plain, r, h, k == 1 ? Cro : Bil, 90, 0.23f, 0.5f, 0.15f, k == 1 ? Tint(1f, 0.92f, 0.7f) : Tint(0.86f, 0.9f, 0.86f), "#6a4a32"));
            Set(f.grassSet, 0.36f, 0.5f, (k, r, h) => TvUndergrowth.Grass(551 + k, plain, r, h, 40, 0.006f, 0.35f, 0.55f, 1.1f, "#5a6e2c", "#9aa850", new[] { TvUndergrowth.Straw }, 0.2f, 0.016f, 26, White));
            Set(f.meadowSet, 0.72f, 0.42f, (k, r, h) => TvUndergrowth.Grass(555 + k, plain, r, h, 45, 0.005f, 1f, 0.3f, 0.8f, "#56702a", "#93ab4c", new[] { TvUndergrowth.Straw, "#cfae32", "#8a5a94" }, 0.25f, 0.014f, 80, White));
            Set(f.turfSet, 0.7f, 0.22f, (k, r, h) => TvUndergrowth.Grass(565 + k, plain, r, h, 30, 0.005f, 1f, 0.4f, 1f, "#546b2a", "#8ba046", null, 0f, 0f, 105, Tint(0.92f, 0.96f, 0.9f)));
            for (int k = 0; k < f.lawnSet.Length; k++) close[f.lawnSet[k]] = LawnPatch(k, plain, 0.72f, plain == 0 ? 230 : 190, plain == 0 ? 110 : 60);
            Set(f.fernSet, 0.72f, 0.5f, (k, r, h) => TvUndergrowth.Fern(581 + k, plain, k == 0 ? 9 : 10, k == 0 ? 0.8f : 0.65f, k == 0 ? 0.24f : 0.2f, 0.95f, 0f, "#3f6a24"));
            Set(f.herbSet, 0.56f, 0.1f, (k, r, h) => TvUndergrowth.Herbs(591 + k, plain, r, h, 60, 36, 0.024f, "#4c7a26", "#83aa46"));
            Set(f.mossSet, 0.56f, 0.05f, (k, r, h) => TvUndergrowth.Moss(595 + k, plain, r, h, k % 3 == 2 ? 2 : 0, 130, 60));
            Set(f.sedgeSet, 0.7f, 0.52f, (k, r, h) => TvUndergrowth.Grass(601 + k, plain, r, h, 45, 0.005f, 1f, 0.2f, 0.55f, "#5c6a2e", "#a09a52", new[] { TvUndergrowth.Cotton, TvUndergrowth.Spike }, 0.25f, 0.02f, 75, k == 1 ? Tint(0.86f, 0.90f, 0.80f) : k == 2 ? Tint(1f, 0.84f, 0.66f) : Tint(0.94f, 0.88f, 0.74f)));
            Set(f.fireweedSet, 0.62f, 1.1f, (k, r, h) => TvUndergrowth.Fireweed(611 + k, plain, r, h, 17));
            Set(f.nettleSet, 0.62f, 0.95f, (k, r, h) => TvUndergrowth.Nettle(616 + k, plain, r, h, 26));
            Set(f.raspberrySet, 0.75f, 0.9f, (k, r, h) => TvUndergrowth.Bush(621 + k, plain, r, h, Ras, 120, 0.29f, 0.75f, 0.05f, Tint(0.84f, 0.77f, 0.76f), "#7a6040", 18, 0.045f, "#42562c", "#687c44", "#b03038", 0.011f));
            Set(f.reedSet, 0.75f, 1.7f, (k, r, h) => TvUndergrowth.Grass(631 + k, plain, r, h, 125, 0.013f, 1f, 0.16f, 0.45f, "#5e6b3a", "#858c58", new[] { TvUndergrowth.Spike }, 0.15f, 0.05f, 30, Tint(0.82f, 0.82f, 0.70f)));
            Set(f.horsetailSet, 0.55f, 0.38f, (k, r, h) => TvUndergrowth.Horsetail(641 + k, plain, r, h, 38, "#54782c", "#93b254"));
            Set(f.brackenSet, 0.8f, 0.8f, (k, r, h) => TvUndergrowth.Fern(651 + k, plain, 8, k == 0 ? 0.75f : 0.65f, k == 0 ? 0.36f : 0.31f, 0.4f, 0.55f, "#4a7226"));
            for (int k = 0; k < f.lichens.Length; k++)
                close[f.lichens[k]] = TvUndergrowth.Lichen(691 + k, plain, LichenSizes[k][0], LichenSizes[k][1], LichenSizes[k][2], (int)LichenSizes[k][3], (int)LichenSizes[k][3]);
            close[f.dry] = TvUndergrowth.Grass(561, plain, 0.34f, 0.46f, 40, 0.006f, 0.35f, 0.6f, 1.2f, "#8a7444", "#c0a86c", new[] { TvUndergrowth.Straw }, 0.2f, 0.016f, 26, Tint(1f, 0.78f, 0.75f));
            close[f.sedge] = TvUndergrowth.Grass(563, plain, 0.38f, 0.56f, 45, 0.006f, 0.35f, 0.5f, 0.9f, "#5a662c", "#a39c56", new[] { TvUndergrowth.Spike }, 0.2f, 0.02f, 30, Tint(1f, 0.9f, 0.7f));
            close[f.flowers] = TvUndergrowth.Grass(564, plain, 0.45f, 0.46f, 60, 0.005f, 0.9f, 0.3f, 0.7f, "#4f7028", "#8ca848", new[] { "#ece9dc", "#ece9dc", "#ece9dc", "#dcb62c", "#dcb62c", "#7d68b0", "#a8648e" }, 0.65f, 0.025f, 45, White);
            done = new TvShape[far.Length];
            for (int i = 0; i < far.Length; i++) done[i] = close.TryGetValue(far[i], out TvShape s) ? s : far[i];
            closeCache[plain * 4 + q] = done;
            return done;
        }
    }

    // A patch of mown lawn: short, even, thick, light down to the foot; in some a few daisies or clover heads
    static TvShape LawnPatch(int k, int plain, float radius, int tufts, int blades) =>
        TvUndergrowth.Grass(661 + k, plain, radius, 0.095f, blades, 0.004f, 1f, 0.45f, 1f, "#5c7434", "#8ea34e", k == 3 && blades > 10 ? new[] { "#ece9dc", "#ece9dc", "#b87a9a" } : null, 0.12f, 0.011f,
                            tufts, new TvColor(208, 218, 196), 0.8f);

    // The cushions of reindeer lichen: half their length and width, their height, how many small pictures lie on them
    static readonly float[][] LichenSizes = { new[] { 0.3f, 0.2f, 0.06f, 26f }, new[] { 0.42f, 0.26f, 0.08f, 46f }, new[] { 0.2f, 0.16f, 0.05f, 14f }, new[] { 0.5f, 0.36f, 0.07f, 70f } };

    static readonly Dictionary<int, TvShape[]> closeCache = new Dictionary<int, TvShape[]>();

    // How far from the runner the 3D plants reach on each quality: the full ones, and the plainer ones after them; from there on the cards
    // (plainest since 2026-12-31: with it the 3D plants go half as far again for as many triangles)
    public static readonly float[] TuftFull = { 0f, 6f, 10f, 17f }, TuftLight = { 9f, 11f, 16f, 28f }, TuftLeast = { 15f, 20f, 27f, 46f };
    // Each turns into the next over this share of its distance, and each plant does it up to this much sooner than the last
    // ones (2026-12-31, Anders: bushes and reed popped up in his face. All of them changed at the same distance, over 2.5 m,
    // a third of a second at a run)
    public const float FullBand = 0.6f, LightBand = 0.6f, LeastBand = 0.5f, TuftEach = 0.35f;
    // The tall plants (reed, raspberry ...) fill more of the picture: they count themselves as this much nearer
    public const float TuftTall = 0.6f;

    public static bool TuftIsTall(int quality, TvShape shape)
    {
        lock (floraLock)
        {
            if (!floraCache.TryGetValue(Math.Max(0, Math.Min(3, quality)), out Flora f)) return false;
            foreach (TvShape[] set in new[] { f.raspberrySet, f.fireweedSet, f.brackenSet, f.nettleSet, f.reedSet }) if (Array.IndexOf(set, shape) >= 0) return true;
            return false;
        }
    }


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

    float TreeIndex(TvShape shape, bool near)
    {
        if (shape == null) return -1f;
        if (shape.tree < 0) TreeShapes(input.quality, near);
        return shape.tree;
    }
}
