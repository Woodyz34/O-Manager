using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using MapImport;

// Builds the 3D world round one TV control from what the map says is there: the heights of the map's grid, and the
// world layer the map import saved (what grows in every 2 m cell, and the stones, knolls, cliffs, paths, streams,
// walls and power lines). The player's "Terrain look" (MapImport.TerrainLook) decides what the ground is made of,
// which trees grow and how much undergrowth there is.
// Plain C# without Unity, so it runs on a background thread (it takes a second or two) and can be tested outside
// the game. The result is a list of TvMesh; TvWorldView turns them into Unity meshes.
// Everything is in metres from the control: x east, y up (0 = the ground at the control), z north.

// The heights of a map's grid (grid.bytes of a map package)
public class TvHeights
{
    public float cell, minx, miny;      // minx, miny: the centre of cell (0, 0), in the game's map coordinates
    public int rows, cols;
    public float[] h;                   // rows * cols, row 0 at the south; null = no heights
    public TvHeights land;              // a town's: the land as the contours give it, before its streets were evened
                                        // out (RunTownLevels); under a bridge it is the ground far below the deck
    public List<TvLanding> landings;    // a town's: the short walled ways by its stairs, each with its own height (RunLandings)

    public static TvHeights Read(byte[] grid)
    {
        try
        {
            if (grid == null || grid.Length < 36 || BitConverter.ToInt32(grid, 0) != 0x4452474F || BitConverter.ToInt32(grid, 4) != 2) return null;
            var t = new TvHeights
            {
                minx = BitConverter.ToSingle(grid, 8),
                miny = BitConverter.ToSingle(grid, 12),
                cell = BitConverter.ToSingle(grid, 24),
                rows = BitConverter.ToInt32(grid, 28),
                cols = BitConverter.ToInt32(grid, 32)
            };
            long count = (long)t.rows * t.cols;
            if (t.rows <= 0 || t.cols <= 0 || t.cell <= 0f || count > 40000000) return null;
            int at = 36 + (int)count * 4;
            if (grid.Length < at + 1 + count * 4 || grid[at] == 0) return t;   // no heights: flat
            t.h = new float[count];
            Buffer.BlockCopy(grid, at + 1, t.h, 0, (int)count * 4);
            return t;
        }
        catch (Exception)
        {
            return null;
        }
    }

    float Cell(int r, int c)
    {
        r = r < 0 ? 0 : r >= rows ? rows - 1 : r;
        c = c < 0 ? 0 : c >= cols ? cols - 1 : c;
        return h[r * cols + c];
    }

    static float Cubic(float a, float b, float c, float d, float t, float cell)
    {
        float round = b + 0.5f * t * (c - a + t * (2f * a - 5f * b + 4f * c - d + t * (3f * (b - c) + d - a)));
        // By a drop (a wall, a bridge's edge) the round curve swings past the heights on both sides of it: a ridge a metre
        // high along the street's edge, up to 1.5 m (2026-12-12, Anders on the Carignano bridge: "taggar i asfalten ... 1
        // meter högre än resten"). There each side keeps its own slope up to the drop and never passes its own height
        float ab = b - a, bc = c - b, cd = d - c, most = Math.Max(Math.Abs(ab), Math.Max(Math.Abs(bc), Math.Abs(cd))) / cell;
        if (most <= 0.6f) return round;
        float mb = ab * bc <= 0f ? 0f : 2f * ab * bc / (ab + bc), mc = bc * cd <= 0f ? 0f : 2f * bc * cd / (bc + cd);
        float t2 = t * t, t3 = t2 * t;
        float kept = (2f * t3 - 3f * t2 + 1f) * b + (t3 - 2f * t2 + t) * mb + (3f * t2 - 2f * t3) * c + (t3 - t2) * mc;
        float w = Math.Min(1f, (most - 0.6f) / 0.4f);
        return round + (kept - round) * w;
    }

    // Smooth between the cells (Catmull-Rom), so a 10 m grid gives round hills and not facets
    public float At(double e, double n)
    {
        if (h == null) return 0f;
        double x = (e - minx) / cell, y = (n - miny) / cell;
        int i = (int)Math.Floor(x), j = (int)Math.Floor(y);
        float fx = (float)(x - i), fy = (float)(y - j);
        float r0 = Cubic(Cell(j - 1, i - 1), Cell(j - 1, i), Cell(j - 1, i + 1), Cell(j - 1, i + 2), fx, cell);
        float r1 = Cubic(Cell(j, i - 1), Cell(j, i), Cell(j, i + 1), Cell(j, i + 2), fx, cell);
        float r2 = Cubic(Cell(j + 1, i - 1), Cell(j + 1, i), Cell(j + 1, i + 1), Cell(j + 1, i + 2), fx, cell);
        float r3 = Cubic(Cell(j + 2, i - 1), Cell(j + 2, i), Cell(j + 2, i + 1), Cell(j + 2, i + 2), fx, cell);
        return Cubic(r0, r1, r2, r3, fy, cell);
    }

    // The ramp or deck drawn as a plane (RunTownFloors) that a point is on, or null; and the height there by it
    public TvLanding Sloping(double e, double n)
    {
        if (landings == null) return null;
        foreach (TvLanding l in landings) if (l.climb != null && l.At(e, n)) return l;
        return null;
    }
    public float StreetAt(double e, double n) => Sloping(e, n) is TvLanding l ? l.LevelAt(e, n) : At(e, n);
}

public class TvWorldInput
{
    public WorldLayer layer;
    public TvHeights heights;           // null = flat
    public TerrainLook look;
    public double centerE, centerN;     // the control, in the game's map coordinates (metres)
    public float radius = 110f;         // the world is a square of 2 x radius
    public int seed = 1;
    public float camDirX, camDirZ;      // where the TV camera should stand, as a direction from the control (0, 0 = anywhere)
    public bool start;                  // the start of a leg and not a control: no flag and no punching unit
    public float legDirX, legDirZ;      // at the start: the way the first leg goes (0, 0 = not known)

    // ---- The run-yourself game mode (RunYourself/RunWorld.cs): the whole map, built as square pieces round the
    // runner. A piece has no TV camera and no control of its own, and fits its neighbours without a seam: the noise
    // patterns start at the same place (anchor) for every piece, y = 0 is the same height everywhere (baseHeight),
    // every tree, stone and tuft belongs to exactly one piece, and a piece is built the same on every computer.
    public bool chunk;                  // radius = half the side of the piece
    public bool chunkDetail;            // only the near detail of a piece: undergrowth and the young trees of thickets
    public float baseHeight;            // the map height that is y = 0
    public double anchorE, anchorN;     // where the noise patterns start
    public List<float> flags;           // the course's controls in this piece: x, z (metres from its centre) for each
    public List<bool> flagsOnRoof;      // for each of them: on the road over a tunnel, not down in it
    public TvFlagSearch flagSearch;     // only to find where a control's flag is seen (TvWorldBuilderFlags), or null
    public List<TvSolid> baseSolids;    // chunkDetail: the stones and trunks the piece itself has (nothing grows in them)
    public float undergrowthShare = 1f; // chunkDetail: how much undergrowth (the player's 3D quality)
    public List<TvBridges.Span> courseBridges;     // the bridges the course setter drew (TvCourseBridges), or null
    public TvTown town;                 // a sprint map in the run-yourself game mode: build it as a town (TvWorldBuilderTown.cs)
    public TvSuburbs suburbs;           // a forest map in the run-yourself game mode: its built-up areas, or null (TvSuburbs.cs)
    public TvPassable passable;         // the town: the 2D race's grid; no house stands where it lets a runner through
    public bool townRich = true;        // chunkDetail in a town: the houses in full detail (not on the Low 3D quality)
    // A piece far from the runner (2026-11-25): only the cheap far copy of its trees is made. The full trees are by far
    // the most of a piece (about 250 000 corners on High) and were made, kept and handed to the graphics card for every
    // piece in sight, though only drawn within a hundred metres; RunWorld builds the piece again for them when the
    // runner comes near. The trees stand in the same places either way (every square draws its own numbers).
    public bool skipNearTrees;
    // The run-yourself world draws the trees as copies of a few ready-made ones (RunTrees, 2026-11-25): a piece then
    // makes no tree meshes at all, only a list of where each tree stands (TvWorld.treeRecords)
    public bool treeRecords;
    // The run-yourself undergrowth as copies too (RunTufts, 2026-11-26, Anders chose it): the detail build makes no
    // undergrowth mesh, only a list of where each plant stands (TvWorld.tuftRecords)
    public bool tuftRecords;
    // The green areas' young trees with the piece itself and not with its detail, as copies near and far (RunCover,
    // TvWorldBuilderCover.cs): the base build lists them in TvWorld.tuftRecords, the detail build leaves them out
    public bool cover;
    // And a town's street things (lamps, benches, cars, bicycles, street trees ...) as copies (RunThings, 2026-11-26,
    // Anders: the sprint lagged now and then, the copies worked so well in the forest): the base build makes no
    // "Town things" mesh, only a list of where each thing stands (TvWorld.thingRecords)
    public bool thingRecords;
    // How detailed the trees, the undergrowth and the forest floor are made (RunSettings.Quality): 0 Low, 1 Medium,
    // 2 High, 3 Ultra. The TV controls use High.
    public int quality = 2;
    // Winter (run-yourself Snow, 2026-12-17, Anders): every X (man-made object) is a Christmas sleigh with reindeer
    public bool snow;
    public bool reflectors;             // three rings of reflector tape on the controls' stands (Night-O; never by day)
}

// Something a runner cannot run through: a stone, a tree trunk, a pole
public struct TvSolid
{
    public float x, z, r;
    // Stands in a built wall that has its own block (TvWorld.blocks): for the people and the TV cameras, which only look at
    // solids. The run-yourself runner is kept off by the block, which knows how high it reaches
    public bool walled;
}

public class TvWorld
{
    public float radius;
    // A piece of the run-yourself world (TvWorldInput.chunk): where the flag of each control in it stands, x, z as in
    // TvWorldInput.flags (beside a stone or a knoll top, clear of it)
    public readonly List<float> flagSpots = new List<float>();
    public int size;                    // corners per side of the ground: 2 * radius + 1, one per metre
    public float[] ground;              // size * size heights, [j * size + i], i east and j north
    public bool[] paved;                // size * size: the corners drawn as asphalt or paving (null: none), for the runner's
                                        // feet: it runs and sounds on asphalt wherever asphalt is drawn (RunWorld.PavedAt)
    public bool[] beach;                // size * size: the corners of bare beach (null: none here), for the footprints (RunWorld.BeachAt)
    public float[] lake;                // size * size: the lakes' surface at each corner (NaN: none; null: no lake here): a
                                        // runner never steps out where it is deep (RunWorld.InLake)
    public readonly List<TvMesh> meshes = new List<TvMesh>();
    public readonly List<TvSolid> solids = new List<TvSolid>();
    // A town's people (RunYourself/RunPeople.cs animates them): x, z, yaw, kind, look, walk length for each
    public readonly List<float> people = new List<float>();
    // Fallen trunks, stone walls and fences a runner jumps over rather than going round: ax, az, bx, bz, height for each
    public readonly List<float> logs = new List<float>();

    // The outside walls of a town's houses (run yourself): ax, az, bx, bz for each; the runner keeps its reach from them
    public readonly List<float> walls = new List<float>();
    // How low and high each of them stands (foot, top), or NaN where that is not known (it stands on the ground there)
    public readonly List<float> wallLevels = new List<float>();

    // A town's street lamps: x, y, z of each one's glass, where its light comes from at night (Night-O, NightLight)
    public readonly List<float> lamps = new List<float>();

    // The windows that are lit at night and the house walls that stop their light (TvWindowLight.Size and WallSize numbers each)
    public readonly List<float> windows = new List<float>(), windowWalls = new List<float>();

    // TvWorldInput.treeRecords: the trees, RecordSize numbers each: the full shape (TreeShapes(quality, true)), the far
    // shape (TreeShapes(quality, false)), x, y, z, scale across, scale up, yaw, tint, tilt x, tilt z
    public const int RecordSize = 11;
    public readonly List<float> treeRecords = new List<float>();

    // TvWorldInput.tuftRecords: the undergrowth, TuftRecordSize numbers each: the shape (TuftShapes(quality)), x, y, z,
    // scale, yaw, tint, the ground's slope along x and z. null when not asked for. A pooled list: give it back (TvMesh.GiveFloats) when read.
    public const int TuftRecordSize = 10;
    public List<float> tuftRecords;

    // TvWorldInput.thingRecords: a town's street things, ThingRecordSize numbers each: the shape (TvWorldBuilder.
    // CopyShape), x, y, z, scale x, y, z, yaw. null when not asked for. A pooled list: give it back when read.
    public const int ThingRecordSize = 8;
    public List<float> thingRecords;

    // A town's tunnels near the piece (run yourself: in the tunnel or up on its roof, two levels): ax, az, ux, uz,
    // length, half width, floor height at the start and at the end, roof over the floor, under a deck (1) or not, the
    // roof's rise for each metre across to the left; 11 for each
    public readonly List<float> tunnels = new List<float>();
    // A town's underpass halls near the piece (TvWorldBuilderHalls): floor height, rise to the roof's top, then the
    // outline x, z, ... closed
    public readonly List<float[]> halls = new List<float[]>();
    // Bridge decks over open space near the piece (TvWorldBuilder.ExportDecks): the run-yourself world's upper level there
    public readonly List<float[]> decks = new List<float[]>();

    // The tops of the rock cliffs as triangles (x, y, z three times each): the ground a runner stands on there, over
    // the ground's own step hidden under the rock (run yourself, 2026-11-26)
    public readonly List<float> caps = new List<float>();

    // The height of a cliff's rock top here, if there is one
    public bool CapAt(float x, float z, out float y) => TopAt(caps, x, z, out y);

    // Even places and straight stairs built exactly (RunTownFloors.Plates, Steps), as triangles too: their height is the
    // ground's there, whatever the ground's squares across their edges have
    public readonly List<float> plates = new List<float>();
    public bool PlateAt(float x, float z, out float y) => TopAt(plates, x, z, out y);

    static bool TopAt(List<float> t, float x, float z, out float y)
    {
        y = float.MinValue;
        bool found = false;
        for (int i = 0; i + 8 < t.Count; i += 9)
        {
            float ax = t[i], az = t[i + 2], bx = t[i + 3], bz = t[i + 5], cx = t[i + 6], cz = t[i + 8];
            if ((x < ax && x < bx && x < cx) || (x > ax && x > bx && x > cx) || (z < az && z < bz && z < cz) || (z > az && z > bz && z > cz)) continue;
            float d = (bz - cz) * (ax - cx) + (cx - bx) * (az - cz);
            if (Math.Abs(d) < 1e-8f) continue;
            float u = ((bz - cz) * (x - cx) + (cx - bx) * (z - cz)) / d;
            float v = ((cz - az) * (x - cx) + (ax - cx) * (z - cz)) / d;
            float w = 1f - u - v;
            if (u < -1e-4f || v < -1e-4f || w < -1e-4f) continue;
            float h = u * t[i + 1] + v * t[i + 4] + w * t[i + 7];
            if (h > y) y = h;
            found = true;
        }
        return found;
    }

    public void AddWall(float ax, float az, float bx, float bz, float foot = float.NaN, float top = float.NaN)
    {
        walls.Add(ax); walls.Add(az); walls.Add(bx); walls.Add(bz);
        wallLevels.Add(foot); wallLevels.Add(top);
    }

    // The houses' outside walls as what hides the things behind them (RunHides): ax, az, bx, bz, foot, top; out of the house is
    // to the right of a to b. Only walls drawn whole from foot to top; the caller leaves out the ones one sees under (Screens)
    readonly List<float> screens = new List<float>();

    public void AddScreen(float ax, float az, float bx, float bz, float foot, float top)
    {
        screens.Add(ax); screens.Add(az); screens.Add(bx); screens.Add(bz); screens.Add(foot); screens.Add(top);
    }

    // The walls that reach down into the ground all along, as RunHides reads them (ox, oy, oz: where this piece's middle is).
    // One over a tunnel's or a hall's way, on a deck or over a cut bank is left out: one may see in under it
    public float[] Screens(float ox, float oy, float oz)
    {
        var kept = new List<float>(screens.Count);
        for (int i = 0; i + 5 < screens.Count; i += 6)
        {
            float ax = screens[i], az = screens[i + 1], dx = screens[i + 2] - ax, dz = screens[i + 3] - az, foot = screens[i + 4];
            float len = (float)Math.Sqrt(dx * dx + dz * dz);
            if (len < 0.05f) continue;
            float nx = dz / len, nz = -dx / len;
            int steps = Math.Max(1, (int)Math.Ceiling(len));
            bool whole = true;
            for (int k = 0; k <= steps && whole; k++)
                for (int side = -1; side <= 1 && whole; side++)
                {
                    float x = ax + dx * k / steps + nx * 0.6f * side, z = az + dz * k / steps + nz * 0.6f * side;
                    // (a house in this piece may reach out of it, where its ground is not known here)
                    bool here = Math.Abs(x) <= radius && Math.Abs(z) <= radius;
                    whole = !OverWay(x, z) && (!here || HeightAt(x, z) >= foot);
                }
            if (!whole) continue;
            kept.Add(ax + ox); kept.Add(az + oz); kept.Add(ax + dx + ox); kept.Add(az + dz + oz); kept.Add(screens[i + 5] + oy);
        }
        return kept.ToArray();
    }

    // Numbers for each tunnel in the list above (RunWorld.Tunnel reads them)
    const int TunnelSize = 16;

    // Over (or right beside) a tunnel or an underpass hall
    bool OverWay(float x, float z)
    {
        const float Beside = 1.5f, Ends = 4f;       // (a mouth may stand at a slant)
        for (int i = 0; i + TunnelSize <= tunnels.Count; i += TunnelSize)
        {
            float px = x - tunnels[i], pz = z - tunnels[i + 1], ux = tunnels[i + 2], uz = tunnels[i + 3], along = px * ux + pz * uz;
            if (along > -Ends && along < tunnels[i + 4] + Ends && Math.Abs(px * uz - pz * ux) < tunnels[i + 5] + Beside) return true;
        }
        foreach (float[] h in halls)
        {
            // floor, middle x, z, roof there, then the outline's points and the roof at each
            int end = 4 + (h.Length - 4) / 3 * 2;
            bool inside = false;
            for (int i = 4, j = end - 2; i + 1 < end; j = i, i += 2)
                if (h[i + 1] > z != h[j + 1] > z && x < h[i] + (z - h[i + 1]) / (h[j + 1] - h[i + 1]) * (h[j] - h[i])) inside = !inside;
            if (inside) return true;
        }
        return false;
    }

    // Everything built as a straight thick wall (run yourself): ax, az, bx, bz, half its thickness, its foot at a and b, its
    // top at a and b, for each. As the mesh stands, so nobody runs through a wall that is seen nor is stopped by one that
    // ends under the feet (2026-12-23, Anders on ML test at 2891,1511: the walls and piers under the bridge could be run
    // through; "springa igenom dem precis på toppen där ... men alla murar och sånt där nere ska vara fasta")
    public readonly List<float> blocks = new List<float>();
    public const int BlockSize = 9;

    public void AddBlock(float ax, float az, float bx, float bz, float half, float footA, float footB, float topA, float topB)
    {
        blocks.Add(ax); blocks.Add(az); blocks.Add(bx); blocks.Add(bz); blocks.Add(half);
        blocks.Add(footA); blocks.Add(footB); blocks.Add(topA); blocks.Add(topB);
    }

    public void AddHurdle(float ax, float az, float bx, float bz, float height)
    {
        logs.Add(ax); logs.Add(az); logs.Add(bx); logs.Add(bz); logs.Add(height);
    }
    // The control flag's stand and the punching unit on top of it
    public float flagX, flagZ, unitX, unitY, unitZ;
    public bool hasUnit = true;         // false at the start of a leg: nothing to punch
    // Where the TV camera stands: a spot about 9 m from the control with a free view of it (trees keep off it)
    public float camX, camZ;
    public int trees, rocks, tufts;
    public long vertices, triangles;

    // 0 away from every hurdle, rising to 1 right over one: how far into the jump a runner here is; height: how high it is
    public float Hurdle(float x, float z, out float height)
    {
        float best = 1f;
        height = 0f;
        for (int i = 0; i + 4 < logs.Count; i += 5)
        {
            float ax = logs[i], az = logs[i + 1], dx = logs[i + 2] - ax, dz = logs[i + 3] - az, l2 = dx * dx + dz * dz;
            float t = l2 > 1e-6f ? ((x - ax) * dx + (z - az) * dz) / l2 : 0f;
            if (t < -0.05f || t > 1.05f) continue;
            t = t < 0f ? 0f : t > 1f ? 1f : t;
            float h = logs[i + 4];
            float ex = ax + dx * t - x, ez = az + dz * t - z, d = (float)Math.Sqrt(ex * ex + ez * ez) / (0.75f + h * 0.4f);
            if (d < best) { best = d; height = h; }
        }
        return best >= 1f ? 0f : (float)Math.Sin((1f - best) * Math.PI / 2);
    }

    public float HeightAt(float x, float z)
    {
        float fx = x + radius, fz = z + radius;
        fx = fx < 0f ? 0f : fx > size - 1.001f ? size - 1.001f : fx;
        fz = fz < 0f ? 0f : fz > size - 1.001f ? size - 1.001f : fz;
        int i = (int)fx, j = (int)fz;
        float u = fx - i, v = fz - j;
        float a = ground[j * size + i], b = ground[j * size + i + 1], c = ground[(j + 1) * size + i], d = ground[(j + 1) * size + i + 1];
        if (halls.Count > 0 && HallSide(x, z, i - radius, j - radius, u, v, a, b, c, d, out float h)) return h;
        // By a tunnel's wall the ground is cut straight along it (TvWorldBuilder.WallMid): the floor inside, the street
        // outside; only the corners on the point's own side count
        if (tunnels.Count > 0 && Math.Max(Math.Max(a, b), Math.Max(c, d)) - Math.Min(Math.Min(a, b), Math.Min(c, d)) > 0.8f)
        {
            bool me = InTunnel(x, z), sa = !OverWall(x, z, me, i - radius, j - radius), sb = !OverWall(x, z, me, i + 1 - radius, j - radius),
                 sc = !OverWall(x, z, me, i - radius, j + 1 - radius), sd = !OverWall(x, z, me, i + 1 - radius, j + 1 - radius);
            if (!(sa && sb && sc && sd) && (sa || sb || sc || sd))
            {
                float wa = sa ? (1f - u) * (1f - v) + 1e-4f : 0f, wb = sb ? u * (1f - v) + 1e-4f : 0f, wc = sc ? (1f - u) * v + 1e-4f : 0f, wd = sd ? u * v + 1e-4f : 0f;
                return (wa * a + wb * b + wc * c + wd * d) / (wa + wb + wc + wd);
            }
        }
        return a + (b - a) * u + (c - a) * v + (a - b - c + d) * u * v;
    }

    // Whether a tunnel's side wall stands between a point (inside: it is in a tunnel) and another just beside it. Out through
    // a mouth there is none: the ground runs on there (Bergen 4111,1305: a step of 3 m in the mouth)
    bool OverWall(float x, float z, bool inside, float ox, float oz)
    {
        if (InTunnel(ox, oz) == inside) return false;
        List<float> t = tunnels;
        for (int i = 0; i + 15 < t.Count; i += 16)
        {
            if (t[i + 9] > 0.5f) continue;
            float wall = t[i + 5] + TvWorldBuilder.WallMid;
            float dx = x - t[i], dz = z - t[i + 1], left = -dx * t[i + 3] + dz * t[i + 2], ex = ox - t[i], ez = oz - t[i + 1], oleft = -ex * t[i + 3] + ez * t[i + 2];
            if (Math.Abs(left) > wall == Math.Abs(oleft) > wall) continue;
            float side = (Math.Abs(left) > wall ? left : oleft) > 0f ? wall : -wall, share = (side - left) / (oleft - left);
            float along = TvWorldBuilder.AlongSlant(dx * t[i + 2] + dz * t[i + 3], left, t[i + 4], t[i + 13], t[i + 14], t[i + 15]);
            along += (TvWorldBuilder.AlongSlant(ex * t[i + 2] + ez * t[i + 3], oleft, t[i + 4], t[i + 13], t[i + 14], t[i + 15]) - along) * share;
            if (along >= 0f && along <= t[i + 4]) return true;
        }
        return false;
    }

    // Inside a tunnel, up to the middle of its walls (not a passage under a deck: its floor is read on its own)
    bool InTunnel(float x, float z)
    {
        List<float> t = tunnels;
        for (int i = 0; i + 15 < t.Count; i += 16)
        {
            if (t[i + 9] > 0.5f) continue;
            float dx = x - t[i], dz = z - t[i + 1], left = -dx * t[i + 3] + dz * t[i + 2];
            if (Math.Abs(left) > t[i + 5] + TvWorldBuilder.WallMid) continue;
            float along = TvWorldBuilder.AlongSlant(dx * t[i + 2] + dz * t[i + 3], left, t[i + 4], t[i + 13], t[i + 14], t[i + 15]);
            if (along >= 0f && along <= t[i + 4]) return true;
        }
        return false;
    }

    // Beside an underpass hall's outline the ground is cut straight along it (TvWorldBuilderSteps): the floor inside,
    // the street outside. The 1 m grid mixed the two over the square the outline crosses, so a runner on the street
    // beside the hall sank 2 m into a trench along it (2026-12-08, Bergen: 7.1-8.2 against the street's 9.5). Only
    // the corners on the point's own side count.
    bool HallSide(float x, float z, float x0, float z0, float u, float v, float a, float b, float c, float d, out float h)
    {
        h = 0f;
        foreach (float[] hall in halls)
        {
            int n = (hall.Length - 4) / 3;
            bool near = false;
            for (int q = 0; q < n && !near; q++) near = Math.Abs(hall[4 + 2 * q] - x) < 60f && Math.Abs(hall[5 + 2 * q] - z) < 60f;
            if (!near) continue;
            bool me = InHall(hall, n, x, z);
            bool ia = InHall(hall, n, x0, z0), ib = InHall(hall, n, x0 + 1f, z0), ic = InHall(hall, n, x0, z0 + 1f), id = InHall(hall, n, x0 + 1f, z0 + 1f);
            if (ia == me && ib == me && ic == me && id == me) continue;
            // At an entrance the ground outside is its way down, near the floor: the grid as it is (its ramp)
            float low = hall[0] + 1.5f;
            if (!me && ((!ia && a < low) || (!ib && b < low) || (!ic && c < low) || (!id && d < low))) return false;
            float wa = (1f - u) * (1f - v), wb = u * (1f - v), wc = (1f - u) * v, wd = u * v, sum = 0f, s = 0f;
            if (ia == me) { sum += wa; s += wa * a; }
            if (ib == me) { sum += wb; s += wb * b; }
            if (ic == me) { sum += wc; s += wc * c; }
            if (id == me) { sum += wd; s += wd * d; }
            if (sum > 1e-4f) { h = s / sum; return true; }
            // (No corner on this side, a sliver of the outline in the square: as the grid has it)
            return false;
        }
        return false;
    }

    static bool InHall(float[] hall, int n, float x, float z)
    {
        bool inside = false;
        int end = 4 + 2 * n;
        for (int i = 4, j = end - 2; i + 1 < end; j = i, i += 2)
        {
            float xi = hall[i], zi = hall[i + 1], xj = hall[j], zj = hall[j + 1];
            if ((zi > z) != (zj > z) && x < (xj - xi) * (z - zi) / (zj - zi) + xi) inside = !inside;
        }
        return inside;
    }

    // Moves a point out of the stones and trunks, so a runner goes round them. reach: the runner's own half width.
    public void PushOut(ref float x, ref float z, float reach)
    {
        for (int pass = 0; pass < 2; pass++)
        {
            for (int i = 0; i < solids.Count; i++)
            {
                TvSolid s = solids[i];
                float dx = x - s.x, dz = z - s.z, r = s.r + reach;
                if (dx > r || dx < -r || dz > r || dz < -r) continue;
                float d2 = dx * dx + dz * dz;
                if (d2 >= r * r) continue;
                float d = (float)Math.Sqrt(d2);
                if (d < 0.001f) { x += r; continue; }
                // Soft at the edge, so the runner swerves and does not jump
                float push = r - d;
                x += dx / d * push;
                z += dz / d * push;
            }
        }
    }
}

public partial class TvWorldBuilder
{
    readonly TvWorldInput input;
    readonly WorldLayer layer;
    readonly TerrainLook look;
    readonly TvRandom random;
    readonly TvWorld world = new TvWorld();
    readonly int R, N;
    readonly float cE, cN;              // the control within the layer, as floats near the origin of the layer
    float[] F;                          // ground heights
    float[] rock;                       // how much bare rock shows (cliff faces)
    float[] trackBlend;                 // how much of a path or road shows
    TvColor[] trackColor;
    float[] clear;                      // metres to the nearest path, road, wall or stream edge (large = none near)
    float[] trod, hollow;               // the same to the trodden lines alone, and to the others (power lines, fences, rides)
    float[] water;                      // how much stream water shows
    float[] bog;                        // how wet a narrow marsh strip makes the ground
    float[] soil;                       // bare earth (banks, ditches)
    float baseHeight;

    const int TreeTiles = 4;
    // Tiles the finished world is cut into for drawing: 10 x 10 of 22 m
    const int DrawTiles = 10;
    TvMesh groundMesh, rockMesh, thingMesh, wireMesh;
    // The cliff faces: drawn with the ground's grain (named "Ground ..."), so they look like the rock of the ground
    // round them, not like smooth grey slabs (2026-11-19, Anders)
    TvMesh cliffMesh;
    // The small stones of the run-yourself world, shown only out to the near distance (further out they are a few dots,
    // but still cost all their corners); otherwise the same mesh as the big ones
    TvMesh pebbleMesh;
    TvMesh[] treeMeshes, tuftMeshes;
    TvMesh litterMesh;                  // needles, twigs and cones lying on the forest floor (TvWorldBuilderFlora.Litter)
    TvMesh woodMesh;                    // fallen trunks and stumps with weathered wood and bark (TvWorldBuilderFlora)
    TvMesh pathMesh;                    // the trodden earth of the paths (TvWorldBuilderFlora.PathStrips)
    // A piece of the run-yourself world: the trees as they are drawn far away, and the young trees of the thickets
    TvMesh treeFarMesh, thicketMesh;
    readonly bool chunk;
    readonly float ox, oz;              // the piece's centre from the map's middle: added to x, z wherever a noise pattern is read

    public TvWorldBuilder(TvWorldInput input)
    {
        this.input = input;
        layer = input.layer;
        look = (input.look ?? new TerrainLook()).Safe();
        random = new TvRandom(input.seed * 7919 + (int)(input.centerE * 3.0) + (int)(input.centerN * 5.0) * 31);
        chunk = input.chunk;
        R = chunk ? Math.Max(4, Math.Min(160, (int)input.radius)) : Math.Max(40, Math.Min(160, (int)input.radius));
        N = 2 * R + 1;
        cE = (float)input.centerE;
        cN = (float)input.centerN;
        if (chunk)
        {
            // From the middle of the map and not from the start (anchor): counted from the start, every race on every map
            // began among the very same trees, stones and heather (2026-12-23). Whole metres, like the anchor
            ox = (float)(input.centerE - Math.Floor(layer.minE + layer.cols * layer.cell * 0.5));
            oz = (float)(input.centerN - Math.Floor(layer.minN + layer.rows * layer.cell * 0.5));
        }
    }

    public static TvWorld Build(TvWorldInput input)
    {
        return new TvWorldBuilder(input).Build();
    }

    // ---- Small helpers ----

    static float Sm(float a, float b, float x) => TvShapeBuilder.Smooth(a, b, x);
    static float Lerp(float a, float b, float t) => a + (b - a) * t;
    float Rr(float a, float b) => random.Range(a, b);
    // A piece of the run-yourself world keeps whatever stands on its own square (the margin is for the TV's edge)
    // A fence, wall or hedge passes within reach of (x, z) (the piece's own metres)
    bool BlockingLineNear(float x, float z, float reach)
    {
        if (lines == null) return false;
        foreach (var line in lines)
        {
            switch (line.kind)
            {
                case WorldLineKind.Wall: case WorldLineKind.HighWall: case WorldLineKind.Fence: case WorldLineKind.HighFence:
                case WorldLineKind.Hedge: case WorldLineKind.Barrier: break;
                default: continue;
            }
            float[] c = line.xz;
            for (int q = 0; q + 3 < c.Length; q += 2)
            {
                if (Math.Min(c[q], c[q + 2]) > x + reach || Math.Max(c[q], c[q + 2]) < x - reach
                    || Math.Min(c[q + 1], c[q + 3]) > z + reach || Math.Max(c[q + 1], c[q + 3]) < z - reach) continue;
                if (DistSeg(x, z, c[q], c[q + 1], c[q + 2], c[q + 3], out _, out _) < reach) return true;
            }
        }
        return false;
    }

    // A piece decides on the map's own place rounded to 1/64 m, so a thing on the line between two pieces is built by
    // exactly one of them: not by both (two houses in each other, each its own colour) nor by none (2026-12-17)
    bool Inside(float x, float z, float margin) => chunk ? Own(x, ox) && Own(z, oz)
        : x > -R + margin && x < R - margin && z > -R + margin && z < R - margin;
    bool Own(float v, float o)
    {
        double at = Math.Round(((double)v + o) * 64.0), lo = Math.Round(((double)o - R) * 64.0), hi = Math.Round(((double)o + R) * 64.0);
        return at >= lo && at < hi;
    }

    // Run-yourself pieces: the same numbers for the same place on the map, whatever piece it is built in
    void Reseed(float x, float z, int salt)
    {
        random.Reseed((int)Math.Floor(x + ox), (int)Math.Floor(z + oz), salt);
    }

    // The first line of a map-wide grid of cells that starts in this piece. A line on the border itself belongs to the piece
    // past it, a centimetre's slack for the rounding of floats: without it both pieces planted that row, or neither
    // (2026-12-23: a row of 2.2 m cells meets a border now and then)
    const float CellEdge = 0.01f;
    float FirstCell(float o, float step) => (float)(Math.Ceiling(((double)o - R - CellEdge) / step) * step - o);

    byte CellAt(float x, float z) => layer.At(input.centerE + x, input.centerN + z);
    static int Base(byte cell) => cell & WorldCell.BaseMask;

    // The ground kind at a point of a town with smooth edges (2026-11-23, Anders: the paved ways and the lake shores
    // were the staircase of the 2 m cells; they should be smooth like the map's lines). The 4 x 4 cells round the
    // point vote with cubic B-spline weights of their middles, and the kind with the most weight wins: a staircase
    // becomes a smooth slanted edge and a corner is rounded, while a way one cell wide still keeps its cell
    // (2/3 of the weight across it). Houses keep their own cells (their walls stand on them).
    readonly float[] voteWeight = new float[16], voteX = new float[4], voteZ = new float[4];
    readonly byte[] voteCells = new byte[16];

    byte SmoothCell(float x, float z)
    {
        byte own = CellAt(x, z);
        if (Base(own) == WorldCell.Building) return own;
        double fe = (input.centerE + x - layer.minE) / layer.cell - 0.5, fn = (input.centerN + z - layer.minN) / layer.cell - 0.5;
        int i0 = (int)Math.Floor(fe), j0 = (int)Math.Floor(fn);
        if (hedgeCells == null) HedgeCell(i0, j0);
        // Away from every edge all sixteen are of one kind, and that is it
        byte[] cells = voteCells;
        int ownKind = Base(own);
        bool same = true;
        for (int dj = 0; dj < 4; dj++)
            for (int di = 0; di < 4; di++)
            {
                byte c = layer.Cell(i0 + di - 1, j0 + dj - 1);
                cells[dj * 4 + di] = c;
                int kind = Base(c);
                if (kind != ownKind && !(kind == WorldCell.Building && ownKind == WorldCell.Paved)) same = false;
            }
        if (same) return own;
        float tx = (float)(fe - i0), tz = (float)(fn - j0);
        Span4(tx, out float x0, out float x1, out float x2, out float x3);
        Span4(tz, out float z0, out float z1, out float z2, out float z3);
        float[] wx = voteX, wz = voteZ;
        wx[0] = x0; wx[1] = x1; wx[2] = x2; wx[3] = x3;
        wz[0] = z0; wz[1] = z1; wz[2] = z2; wz[3] = z3;
        Array.Clear(voteWeight, 0, 16);
        for (int dj = 0; dj < 4; dj++)
            for (int di = 0; di < 4; di++)
            {
                byte c = cells[dj * 4 + di];
                int kind = Base(c) == WorldCell.Building ? WorldCell.Paved : Base(c);
                // A cell green only from a hedge drawn through it has no say: the hedge stands on the ground round it
                // (2026-11-24, Anders: patches of grass stuck out from a hedge onto the asphalt)
                if (HedgeCell(i0 + di - 1, j0 + dj - 1) && kind != WorldCell.Paved && kind != WorldCell.Water) { cells[dj * 4 + di] = 0xFF; continue; }
                voteWeight[kind] += wx[di] * wz[dj];
            }
        int best = ownKind;
        for (int k = 0; k < 16; k++)
            if (voteWeight[k] > voteWeight[best] + 1e-4f) best = k;
        if (best == ownKind) return own;
        // The flags (marsh, stones) of the nearest cell of the winning kind
        int pick = -1;
        float near = float.MaxValue;
        for (int q = 0; q < 16; q++)
        {
            if (cells[q] == 0xFF) continue;
            int kind = Base(cells[q]) == WorldCell.Building ? WorldCell.Paved : Base(cells[q]);
            if (kind != best) continue;
            float dx = (q % 4) - 1 - tx, dz = (q / 4) - 1 - tz, d = dx * dx + dz * dz;
            if (d < near) { near = d; pick = q; }
        }
        return (byte)((cells[pick] & ~WorldCell.BaseMask) | best);
    }

    HashSet<long> hedgeCells;

    // A 2 m cell of the map a hedge line runs through (in a town)
    bool HedgeCell(int i, int j)
    {
        if (input.town == null || lines == null) return false;
        if (hedgeCells == null)
        {
            hedgeCells = new HashSet<long>();
            foreach (var line in lines)
            {
                if (line.kind != WorldLineKind.Hedge) continue;
                float[] c = line.xz;
                for (int q = 0; q + 3 < c.Length; q += 2)
                {
                    float dx = c[q + 2] - c[q], dz = c[q + 3] - c[q + 1], len = (float)Math.Sqrt(dx * dx + dz * dz);
                    for (float t = 0f; t <= len; t += 0.4f)
                    {
                        float f = len > 0f ? t / len : 0f;
                        double e = input.centerE + c[q] + dx * f, n = input.centerN + c[q + 1] + dz * f;
                        for (int a = -1; a <= 1; a++)
                            for (int b = -1; b <= 1; b++)
                            {
                                // The cells whose middle is within 1.3 m of the hedge's line
                                int ci = (int)Math.Floor((e - layer.minE) / layer.cell) + a, cj = (int)Math.Floor((n - layer.minN) / layer.cell) + b;
                                double mx = layer.minE + (ci + 0.5) * layer.cell - e, mz = layer.minN + (cj + 0.5) * layer.cell - n;
                                if (mx * mx + mz * mz <= 1.3 * 1.3) hedgeCells.Add(((long)ci << 32) ^ (uint)cj);
                            }
                    }
                }
            }
        }
        return hedgeCells.Count > 0 && hedgeCells.Contains(((long)i << 32) ^ (uint)j);
    }

    // Uniform cubic B-spline weights of the four cells round a point t (0..1) past the second one's middle
    static void Span4(float t, out float w0, out float w1, out float w2, out float w3)
    {
        float t2 = t * t, t3 = t2 * t;
        w0 = (1f - t) * (1f - t) * (1f - t) / 6f;
        w1 = (3f * t3 - 6f * t2 + 4f) / 6f;
        w2 = (-3f * t3 + 3f * t2 + 3f * t + 1f) / 6f;
        w3 = t3 / 6f;
    }

    float BaseHeight(float x, float z) => input.heights != null ? input.heights.At(input.centerE + x, input.centerN + z) : 0f;
    // The land under a bridge: the contours' own heights, not the street's over them
    float LandHeight(float x, float z) => input.heights?.land != null ? input.heights.land.At(input.centerE + x, input.centerN + z) - baseHeight : Plain(x, z);

    // Distance from (px, pz) to the stretch a-b, and the nearest point on it
    static float DistSeg(float px, float pz, float ax, float az, float bx, float bz, out float qx, out float qz)
    {
        float dx = bx - ax, dz = bz - az, l = dx * dx + dz * dz;
        float t = l > 0f ? ((px - ax) * dx + (pz - az) * dz) / l : 0f;
        t = t < 0f ? 0f : t > 1f ? 1f : t;
        qx = ax + dx * t;
        qz = az + dz * t;
        return (float)Math.Sqrt((px - qx) * (px - qx) + (pz - qz) * (pz - qz));
    }

    // Every corner of the ground within reach of the stretch a-b
    void ForNear(float ax, float az, float bx, float bz, float reach, Action<int, float, float, float> each)
    {
        int i0 = Math.Max(0, (int)Math.Floor(Math.Min(ax, bx) - reach) + R), i1 = Math.Min(N - 1, (int)Math.Ceiling(Math.Max(ax, bx) + reach) + R);
        int j0 = Math.Max(0, (int)Math.Floor(Math.Min(az, bz) - reach) + R), j1 = Math.Min(N - 1, (int)Math.Ceiling(Math.Max(az, bz) + reach) + R);
        for (int j = j0; j <= j1; j++)
        {
            for (int i = i0; i <= i1; i++)
            {
                float d = DistSeg(i - R, j - R, ax, az, bx, bz, out float qx, out float qz);
                if (d <= reach) each(j * N + i, d, qx, qz);
            }
        }
    }

    // The lines of the map that come near the world, as points in the world's own metres
    List<(WorldLineKind kind, float[] xz)> NearLines(float margin)
    {
        var list = new List<(WorldLineKind, float[])>();
        float lo = -R - margin, hi = R + margin;
        stepEnds.Clear();
        tagSides.Clear();
        Dictionary<WorldLine, (float before, float after)> chains = null;
        foreach (WorldLine line in layer.lines)
        {
            if (line.xy == null || line.xy.Length < 4) continue;
            if (line.maxE - cE < lo || line.minE - cE > hi || line.maxN - cN < lo || line.minN - cN > hi) continue;
            var xz = new float[line.xy.Length];
            for (int i = 0; i + 1 < xz.Length; i += 2)
            {
                xz[i] = (float)(line.xy[i] - input.centerE);
                xz[i + 1] = (float)(line.xy[i + 1] - input.centerN);
            }
            list.Add((line.kind, xz));
            if (line.tags != 0 && line.kind != WorldLineKind.Bridge) tagSides[xz] = line.tags * TagTrust(layer, input.heights);
            if (IsStepLine(line.kind))
            {
                if (chains == null) chains = CliffChains(layer);
                if (chains.TryGetValue(line, out var ends)) stepEnds[xz] = ends;
            }
        }
        OpenForCourseBridges(list);
        return list;
    }

    // The low side of the cliffs and earth banks whose symbol draws tags (WorldLine.tags): +1 right, -1 left
    readonly Dictionary<float[], int> tagSides = new Dictionary<float[], int>();
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<WorldLayer, object> tagTrust =
        new System.Runtime.CompilerServices.ConditionalWeakTable<WorldLayer, object>();

    // Whether a map's cliff tags point down (+1), or its symbols' tags came out on the other side than drawn (-1: an
    // unusual symbol set; the tags are then turned round for the whole map), from the high cliffs whose low side the
    // map's heights show clearly. Once per map.
    static int TagTrust(WorldLayer layer, TvHeights heights)
    {
        if (heights == null) return 1;
        lock (tagTrust)
        {
            if (tagTrust.TryGetValue(layer, out object known)) return (int)known;
            int agree = 0, disagree = 0;
            foreach (WorldLine line in layer.lines)
            {
                if (line.tags == 0 || line.kind != WorldLineKind.Cliff || line.xy == null) continue;
                double vote = 0, total = 0;
                float[] c = line.xy;
                for (int q = 0; q + 3 < c.Length; q += 2)
                {
                    double sx = c[q + 2] - c[q], sz = c[q + 3] - c[q + 1], l = Math.Sqrt(sx * sx + sz * sz);
                    if (l < 1e-4) continue;
                    double rx = sz / l, rz = -sx / l, px = (c[q] + c[q + 2]) / 2.0, pz = (c[q + 1] + c[q + 3]) / 2.0;
                    vote += l * (heights.At(px - rx * 6, pz - rz * 6) - heights.At(px + rx * 6, pz + rz * 6));
                    total += l;
                }
                if (total < 3 || Math.Abs(vote) < 0.6 * total) continue;
                if ((vote > 0) == (line.tags > 0)) agree++; else disagree++;
            }
            int trust = disagree >= 5 && disagree > agree * 2 ? -1 : 1;
            tagTrust.Add(layer, trust);
            return trust;
        }
    }

    List<(WorldPointKind kind, float x, float z, float angle)> NearPoints(float margin)
    {
        var list = new List<(WorldPointKind, float, float, float)>();
        foreach (WorldPoint p in layer.points)
        {
            float x = (float)(p.e - input.centerE), z = (float)(p.n - input.centerN);
            if (x < -R - margin || x > R + margin || z < -R - margin || z > R + margin) continue;
            list.Add((p.kind, x, z, p.angle));
        }
        return list;
    }

    // ---- The build ----

    List<(WorldLineKind kind, float[] xz)> lines;
    List<(WorldPointKind kind, float x, float z, float angle)> points;
    // A rock cliff's line and which side is the low one: +1 right of the line as drawn, -1 left
    readonly List<(float side, float[] xz)> cliffs = new List<(float, float[])>();

    TvWorld Build()
    {
        world.radius = R;
        world.size = N;
        lines = NearLines(12f);
        points = NearPoints(6f);
        ClearTunnels();
        F = new float[N * N];
        rock = new float[N * N];
        trackBlend = new float[N * N];
        trackColor = new TvColor[N * N];
        asphaltCorner = null;
        asphaltLevel = null;
        roadLevel = null;
        waterTop = null;
        stepSegs = null;
        pavedCorner = null;
        roofTops.Clear();
        paveLevel = null;
        pavedSide = null;
        eDist = eLvl = wLvl = pDist = pLvl = null;
        eId = null;
        eCell = null;
        gKind = null;
        clear = new float[N * N];
        trod = new float[N * N];
        hollow = new float[N * N];
        water = new float[N * N];
        bog = new float[N * N];
        soil = new float[N * N];
        for (int i = 0; i < clear.Length; i++) clear[i] = trod[i] = hollow[i] = 99f;

        groundMesh = new TvMesh { name = "Ground", castShadows = false };
        pebbleMesh = rockMesh = new TvMesh { name = "Rocks" };
        cliffMesh = new TvMesh { name = "Ground cliffs" };
        thingMesh = new TvMesh { name = "Things" };
        woodMesh = new TvMesh { name = "Dead wood" };
        pathMesh = new TvMesh { name = "Paths", castShadows = false };
        wireMesh = new TvMesh { name = "Wires", castShadows = false };
        waterMesh = new TvMesh { name = "Water", castShadows = false };
        litterMesh = new TvMesh { name = "Litter", castShadows = false };
        treeMeshes = new TvMesh[TreeTiles * TreeTiles];
        tuftMeshes = new TvMesh[TreeTiles * TreeTiles];
        for (int i = 0; i < treeMeshes.Length; i++)
        {
            treeMeshes[i] = new TvMesh { name = "Trees " + i };
            tuftMeshes[i] = new TvMesh { name = "Undergrowth " + i, castShadows = false };
        }

        if (chunk)
        {
            BuildPiece();
            return world;
        }

        MakeShapes();
        Heights();
        Tracks();
        Ground();
        Waters();
        ShoreStones();
        Stones();
        Structures();
        ForestHouses();
        if (input.town != null) TownStreets();
        else ForestBridges();
        Railways();
        ControlFlag();
        CameraSpot();
        Trees();
        Stumps();
        ClearCut();
        PathStrips();
        Undergrowth();
        Litter();
        PathLitter();

        world.ground = F;
        // Everything in small tiles, so only what the TV camera looks at is drawn (see TvMesh.SplitIntoTiles)
        world.meshes.AddRange(TvMesh.SplitIntoTiles(new List<TvMesh> { groundMesh }, "Ground", false, R, DrawTiles));
        world.meshes.AddRange(TvMesh.SplitIntoTiles(new List<TvMesh> { rockMesh }, "Rocks", true, R, DrawTiles));
        world.meshes.AddRange(TvMesh.SplitIntoTiles(new List<TvMesh> { cliffMesh }, "Ground cliffs", true, R, DrawTiles));
        world.meshes.AddRange(TvMesh.SplitIntoTiles(new List<TvMesh> { thingMesh }, "Things", true, R, DrawTiles));
        world.meshes.AddRange(TvMesh.SplitIntoTiles(new List<TvMesh> { woodMesh }, "Dead wood", true, R, DrawTiles));
        world.meshes.AddRange(TvMesh.SplitIntoTiles(new List<TvMesh> { pathMesh }, "Paths", false, R, DrawTiles));
        world.meshes.AddRange(TvMesh.SplitIntoTiles(new List<TvMesh> { waterMesh }, "Water", false, R, DrawTiles));
        world.meshes.AddRange(TvMesh.SplitIntoTiles(new List<TvMesh> { wireMesh }, "Wires", false, R, DrawTiles));
        world.meshes.AddRange(TvMesh.SplitIntoTiles(new List<TvMesh>(treeMeshes), "Trees", true, R, DrawTiles));
        world.meshes.AddRange(TvMesh.SplitIntoTiles(new List<TvMesh>(tuftMeshes), "Undergrowth", false, R, DrawTiles));
        world.meshes.AddRange(TvMesh.SplitIntoTiles(new List<TvMesh> { litterMesh }, "Litter", false, R, DrawTiles));
        LitWindows();
        if (cabinMesh != null) world.meshes.AddRange(TvMesh.SplitIntoTiles(new List<TvMesh> { cabinMesh }, "Town cabins", true, R, DrawTiles));
        if (townMesh != null)
        {
            // A sprint map's town (TV controls on sprint maps, 2026-11-20)
            world.meshes.AddRange(TvMesh.SplitIntoTiles(new List<TvMesh> { townMesh }, "Town houses", true, R, DrawTiles));
            world.meshes.AddRange(TvMesh.SplitIntoTiles(new List<TvMesh> { townThingMesh }, "Town things", true, R, DrawTiles));
            world.meshes.AddRange(TvMesh.SplitIntoTiles(new List<TvMesh> { townBuiltMesh }, "Town bridges", true, R, DrawTiles));
            HedgeEndsDone();
            if (yardMesh != null) world.meshes.AddRange(TvMesh.SplitIntoTiles(new List<TvMesh> { yardMesh }, "Town gardens", true, R, DrawTiles));
            if (hallRoofMesh != null) world.meshes.AddRange(TvMesh.SplitIntoTiles(new List<TvMesh> { hallRoofMesh }, "Ground paved", false, R, DrawTiles));
            if (lidMesh != null) world.meshes.AddRange(TvMesh.SplitIntoTiles(new List<TvMesh> { lidMesh }, "Ground", false, R, DrawTiles));
        }
        else if (townBuiltMesh != null)
            world.meshes.AddRange(TvMesh.SplitIntoTiles(new List<TvMesh> { townBuiltMesh }, "Bridges", true, R, DrawTiles));
        foreach (TvMesh m in world.meshes)
        {
            world.vertices += m.VertexCount;
            world.triangles += m.triangles.Count / 3;
        }
        return world;
    }

    // ---- A piece of the run-yourself world ----

    // The whole piece is one tile, drawn or not as a whole (RunWorld decides by its distance from the runner).
    // The base build has everything but the near detail, plus a cheaper copy of the ground and the trees for far away;
    // the detail build (chunkDetail) is only the undergrowth and the young trees of the thickets, made when the runner
    // comes near and thrown away when they leave.
    void BuildPiece()
    {
        world.radius = R;
        world.size = N;
        // The control and the TV camera are far away, so nothing is kept clear for them
        world.flagX = world.flagZ = world.camX = world.camZ = 1e6f;
        world.hasUnit = false;
        lines = NearLines(14f);
        points = NearPoints(12f);
        ClearTunnels();
        F = new float[N * N];
        rock = new float[N * N];
        trackBlend = new float[N * N];
        trackColor = new TvColor[N * N];
        asphaltCorner = null;
        asphaltLevel = null;
        roadLevel = null;
        waterTop = null;
        stepSegs = null;
        pavedCorner = null;
        roofTops.Clear();
        paveLevel = null;
        pavedSide = null;
        eDist = eLvl = wLvl = pDist = pLvl = null;
        eId = null;
        eCell = null;
        gKind = null;
        clear = new float[N * N];
        trod = new float[N * N];
        hollow = new float[N * N];
        water = new float[N * N];
        bog = new float[N * N];
        soil = new float[N * N];
        for (int i = 0; i < clear.Length; i++) clear[i] = trod[i] = hollow[i] = 99f;
        groundMesh = new TvMesh(true) { name = "Ground", castShadows = false, group = TvMesh.Near };
        rockMesh = new TvMesh(true) { name = "Rocks" };
        cliffMesh = new TvMesh(true) { name = "Ground cliffs" };
        thingMesh = new TvMesh(true) { name = "Things" };
        // (on Low the near distance is only 30 m, so there they stay all the way out)
        bool small = input.quality >= 1;
        pebbleMesh = small ? new TvMesh(true) { name = "Small stones", group = TvMesh.Near } : rockMesh;
        woodMesh = new TvMesh(true) { name = "Dead wood", group = small ? TvMesh.Near : TvMesh.Always };
        pathMesh = new TvMesh(true) { name = "Paths", castShadows = false };
        wireMesh = new TvMesh(true) { name = "Wires", castShadows = false };
        waterMesh = new TvMesh(true) { name = "Water", castShadows = false };
        treeMeshes = new[] { new TvMesh(true, true) { name = "Trees", group = TvMesh.Near } };
        treeFarMesh = new TvMesh(true) { name = "Trees far", castShadows = false, group = TvMesh.Far };
        tuftMeshes = new[] { new TvMesh(true, true) { name = "Undergrowth", castShadows = false, ranks = TvMesh.PooledFloats(true) } };
        thicketMesh = new TvMesh(true, true) { name = "Thickets" };
        litterMesh = new TvMesh(true, true) { name = "Litter", castShadows = false };

        MakeShapes();
        Heights();
        Tracks();
        world.ground = F;
        if (tunnelPlans != null)
            foreach (TunnelPlan tp in tunnelPlans)
            {
                // (under a bridge deck the roof is not the floor plus one height: RunWorld reads only the roof, floor + rise)
                // (the last two: 0 at a mouth; at a bend, where the tunnel goes on in its next stretch, 1 + how much of its
                // floor and roof is level there)
                world.tunnels.AddRange(tp.viaduct
                    ? new[] { tp.ax, tp.az, tp.ux, tp.uz, tp.len, tp.half, tp.roofA - TunnelRoof, tp.roofB - TunnelRoof, TunnelRoof, tp.onStreet ? -2f : 0f, tp.tilt, tp.joinA ? 1f : 0f, tp.joinB ? 1f : 0f }
                    : new[] { tp.ax, tp.az, tp.ux, tp.uz, tp.len, tp.half, tp.fa, tp.fb, tp.rise, tp.deck != null ? 1f : tp.hill ? -1f : 0f, 0f, tp.joinA ? 1f + tp.FlatA : 0f, tp.joinB ? 1f + tp.FlatB : 0f });
                // (its mouths' slant: RunWorld counts along it between them, AlongSlant)
                world.tunnels.Add(tp.skewA); world.tunnels.Add(tp.skewB); world.tunnels.Add(tp.skewReach);
            }
        ExportHalls();
        ExportDecks();
        if (input.chunkDetail)
        {
            if (input.tuftRecords) world.tuftRecords = TvMesh.PooledFloats(true);
            if (input.baseSolids != null) world.solids.AddRange(input.baseSolids);
            int thicketSolids = world.solids.Count;
            if (!input.cover) Thickets();
            OpenPassages(thicketSolids, world.solids.Count);
            Undergrowth();
            Litter();
            PathLitter();
            Keep(tuftMeshes[0]);
            Keep(thicketMesh);
            Keep(litterMesh);
            // A town's houses in full detail, right round the runner
            if (input.town != null && input.townRich)
            {
                Buildings();
                Keep(townMesh);
            }
            return;
        }
        if (input.thingRecords && (input.town != null || input.suburbs != null)) world.thingRecords = TvMesh.PooledFloats(true);
        Ground();
        Waters();
        ShoreStones();
        Stones();
        int lineSolids = world.solids.Count;
        Structures();
        OpenPassages(lineSolids, world.solids.Count);
        ForestHouses();
        if (input.town != null) TownStreets();
        else ForestBridges();
        InSuburb(() => { Buildings(); TownStreets(); });
        Railways();
        Flags();
        int treeSolids = world.solids.Count;
        Trees();
        Stumps();
        ClearCut();
        PathStrips();
        OpenPassages(treeSolids, world.solids.Count);
        // The ground and the water cut exactly along the map's lines (TvWorldBuilderSteps)
        cutLevel = new Dictionary<int, float>();
        GatherSteps();
        CutSteps(groundMesh, false);
        CutSteps(waterMesh, true);
        if (input.town != null && !input.snow && waterTop != null && Array.Exists(waterTop, v => !float.IsNaN(v))) world.lake = waterTop;
        if (pavedCorner != null) KeepTown();
        // The street on an underpass hall's roof (TvWorldBuilderHalls.RoofTop)
        Keep(hallRoofMesh);
        Keep(lidMesh);
        LitWindows();
        CutGroundEdges();
        if (input.town == null && pavedCorner == null) KeepTown();
        BogOfCuts();
        Keep(groundMesh);
        Keep(GroundFar());
        Keep(waterMesh);
        Keep(rockMesh);
        if (pebbleMesh != rockMesh) Keep(pebbleMesh);
        Keep(cliffMesh);
        Keep(thingMesh);
        Keep(cabinMesh);
        Keep(woodMesh);
        Keep(pathMesh);
        Keep(wireMesh);
        Keep(treeMeshes[0]);
        Keep(treeFarMesh);
        // Last, so nothing else of the piece changes by it
        if (input.cover)
        {
            world.tuftRecords = TvMesh.PooledFloats(true);
            Cover();
        }
        if (input.flagSearch != null) FindFlag(input.flagSearch, treeSolids);
    }

    // A run-yourself sprint: the runner is kept to the 2D race's grid and lines (RunTerrain), so the trunks, walls and
    // fences built from the map must not close what the 2D game leaves open (2026-11-20, Anders: stuck in a passage
    // between a wall and a green). Their solids on a cell the grid lets a runner through are dropped (index range).
    void OpenPassages(int from, int to)
    {
        if (input.passable == null || !input.passable.sprint || to <= from) return;
        int kept = from;
        for (int i = from; i < to; i++)
        {
            TvSolid s = world.solids[i];
            if (input.passable.NoHouse(input.centerE + s.x, input.centerN + s.z)) continue;
            world.solids[kept++] = s;
        }
        world.solids.RemoveRange(kept, to - kept);
    }

    // What shines out at night (TvWindowLight), before the houses' meshes are cut up
    void LitWindows()
    {
        TvWindowLight.Find(townMesh, world.windows, world.windowWalls);
        TvWindowLight.Find(cabinMesh, world.windows, world.windowWalls);
    }

    void Keep(TvMesh m)
    {
        if (m == null || m.VertexCount == 0) return;
        world.meshes.Add(m);
        world.vertices += m.VertexCount;
        world.triangles += m.triangles.Count / 3;
    }

    // The ground far away: every fourth corner, with a short skirt hanging down at the edge, so the small steps
    // against a finer neighbour never show the sky through
    TvMesh GroundFar()
    {
        const int Step = 4;
        var m = new TvMesh { name = "Ground far", castShadows = false, group = TvMesh.Far };
        int n = (N - 1) / Step + 1;
        List<float> p = groundMesh.positions, nm = groundMesh.normals;
        List<byte> c = groundMesh.colors;
        for (int j = 0; j < n; j++)
        {
            for (int i = 0; i < n; i++)
            {
                int k = Math.Min(N - 1, j * Step) * N + Math.Min(N - 1, i * Step);
                m.Vertex(p[k * 3], p[k * 3 + 1], p[k * 3 + 2], nm[k * 3], nm[k * 3 + 1], nm[k * 3 + 2], new TvColor(c[k * 3], c[k * 3 + 1], c[k * 3 + 2]));
            }
        }
        for (int j = 0; j < n - 1; j++)
        {
            for (int i = 0; i < n - 1; i++)
            {
                int a = j * n + i;
                m.triangles.Add(a); m.triangles.Add(a + n); m.triangles.Add(a + 1);
                m.triangles.Add(a + 1); m.triangles.Add(a + n); m.triangles.Add(a + n + 1);
            }
        }
        // The skirt: the edge again, 0.6 m lower, joined to the edge facing out
        void Skirt(int a, int b, bool flip)
        {
            int a2 = m.Vertex(m.positions[a * 3], m.positions[a * 3 + 1] - 0.6f, m.positions[a * 3 + 2], 0f, 1f, 0f,
                new TvColor(m.colors[a * 3], m.colors[a * 3 + 1], m.colors[a * 3 + 2]));
            int b2 = m.Vertex(m.positions[b * 3], m.positions[b * 3 + 1] - 0.6f, m.positions[b * 3 + 2], 0f, 1f, 0f,
                new TvColor(m.colors[b * 3], m.colors[b * 3 + 1], m.colors[b * 3 + 2]));
            if (flip) { m.triangles.Add(a); m.triangles.Add(b); m.triangles.Add(a2); m.triangles.Add(b); m.triangles.Add(b2); m.triangles.Add(a2); }
            else { m.triangles.Add(a); m.triangles.Add(a2); m.triangles.Add(b); m.triangles.Add(b); m.triangles.Add(a2); m.triangles.Add(b2); }
        }
        for (int i = 0; i < n - 1; i++)
        {
            Skirt(i, i + 1, true);                                   // south edge
            Skirt((n - 1) * n + i, (n - 1) * n + i + 1, false);      // north edge
            Skirt(i * n, (i + 1) * n, false);                        // west edge
            Skirt(i * n + n - 1, (i + 1) * n + n - 1, true);         // east edge
        }
        return m;
    }

    // The flag of every control of the course in the piece, beside the feature it marks, as at a TV control
    void Flags()
    {
        if (input.flags == null) return;
        for (int f = 0; f + 1 < input.flags.Count; f += 2)
        {
            float fx = input.flags[f], fz = input.flags[f + 1];
            float px = fx, pz = fz;
            for (int pass = 0; pass < 3; pass++)
            {
                foreach (TvSolid s in world.solids)
                {
                    float dx = px - s.x, dz = pz - s.z, d = (float)Math.Sqrt(dx * dx + dz * dz), need = s.r + 0.45f;
                    if (d >= need) continue;
                    if (d < 0.05f) { dx = 0.6f; dz = -0.8f; d = 1f; }
                    px = s.x + dx / d * need;
                    pz = s.z + dz / d * need;
                }
            }
            world.flagSpots.Add(px);
            world.flagSpots.Add(pz);
            Reseed(fx, fz, 91);
            // On the road over a tunnel it stood down in the tunnel, though the 2D race has the control on the road
            bool onRoof = input.flagsOnRoof != null && f / 2 < input.flagsOnRoof.Count && input.flagsOnRoof[f / 2] && InTunnel(px, pz, 0f) != null;
            thingMesh.Add(FlagShape(random, input.reflectors), px, onRoof ? DeckAt(px, pz) : H(px, pz), pz, 1f, 1f, 1f, Rr(0f, 6.283f));
            // (a solid stands on the ground, in the tunnel: nothing in the way there)
            if (!onRoof) world.solids.Add(new TvSolid { x = px, z = pz, r = 0.12f });
        }
    }

    // The stand with the punching unit on top and the orange and white flag under it; it stands at 0, 0
    // reflectors: at Night-O three rings of reflector tape on the stand, none on the flag (2026-12-31, Anders chose them before
    // the white of the flag). Their colour only tells the shader what they are (TvIsTape in TvNight.cginc), so never by day
    public static TvShape FlagShape(TvRandom random, bool reflectors = false)
    {
        TvColor white = TvColor.Hex("#f4f2ea"), orange = TvColor.Hex("#f26a1b");
        var b = new TvShapeBuilder(random);
        float side = 0.3f, r = side / (float)Math.Sqrt(3.0);
        for (int i = 0; i < 3; i++)
        {
            float t0 = i * 2.094395f, t1 = t0 + 2.094395f;
            float x0 = (float)Math.Cos(t0) * r, z0 = (float)Math.Sin(t0) * r, x1 = (float)Math.Cos(t1) * r, z1 = (float)Math.Sin(t1) * r;
            // Each face: white above the diagonal, orange under it; both sides of the cloth
            b.Triangle(x0, 0.85f, z0, x1, 0.85f, z1, x0, 0.55f, z0, 0f, 0.7f, 0f, white);
            b.Triangle(x1, 0.85f, z1, x1, 0.55f, z1, x0, 0.55f, z0, 0f, 0.7f, 0f, orange);
            b.Triangle(x0 * 0.98f, 0.85f, z0 * 0.98f, x1 * 0.98f, 0.85f, z1 * 0.98f, x0 * 0.98f, 0.55f, z0 * 0.98f, x0 + x1, 0.7f, z0 + z1, white);
            b.Triangle(x1 * 0.98f, 0.85f, z1 * 0.98f, x1 * 0.98f, 0.55f, z1 * 0.98f, x0 * 0.98f, 0.55f, z0 * 0.98f, x0 + x1, 0.7f, z0 + z1, orange);
        }
        b.Tube(0.018f, 0.018f, 1.0f, 0f, 6, TvColor.Hex("#d8d8d2"));
        b.Box(-0.05f, 0.985f, -0.075f, 0.05f, 1.055f, 0.075f, TvColor.Hex("#c8281e"));
        for (int i = 0; reflectors && i < 3; i++) b.Tube(0.026f, 0.026f, 0.07f, 0.15f + i * 0.13f, 8, TvColor.Hex("#b08fd6"));
        return b.Done();
    }

    // ---- Heights: the map's heights, cliffs as steps, knolls and pits, a little roughness ----

    void Heights()
    {
        baseHeight = chunk ? input.baseHeight : BaseHeight(0f, 0f);
        for (int j = 0; j < N; j++)
        {
            for (int i = 0; i < N; i++)
            {
                float x = i - R, z = j - R;
                F[j * N + i] = Plain(x, z);
            }
        }
        FlattenAsphalt();

        foreach (var p in points)
        {
            switch (p.kind)
            {
                case WorldPointKind.Knoll: Bump(p.x, p.z, 1.6f, 9f); break;   // clear to see (Anders, 2026-11-19)
                case WorldPointKind.LongKnoll:
                {
                    float a = p.angle * 0.0174533f, dx = (float)Math.Cos(a) * 2.2f, dz = (float)Math.Sin(a) * 2.2f;
                    Bump(p.x - dx, p.z - dz, 0.9f, 8f);
                    Bump(p.x, p.z, 1.2f, 8f);
                    Bump(p.x + dx, p.z + dz, 0.9f, 8f);
                    break;
                }
                case WorldPointKind.Depression: Bump(p.x, p.z, -0.8f, 9f); break;
                case WorldPointKind.Pit: Bump(p.x, p.z, -1.0f, 4f); break;
                case WorldPointKind.RockyPit: Bump(p.x, p.z, -1.1f, 5f); break;
                case WorldPointKind.WaterHole: Bump(p.x, p.z, -0.5f, 5f); break;
            }
        }

        cliffStep = new float[N * N];
        streams.Clear();
        foreach (var line in lines)
        {
            float[] c = line.xz;
            switch (line.kind)
            {
                // As high as the ground makes them, but never lower than this (2026-11-20, Anders: an impassable
                // cliff was a decimetre high where the contours showed no drop)
                // ... and at most this high in the middle where the ground drops more; the rest of that drop stays
                // a slope below the face (2026-11-24, Anders: 2-6 m in the middle, gentler at the ends)
                // (2026-11-24 again, Anders: a bit higher, at least about 2.6 m, and up to 15 m for the big cliffs
                // of e.g. Czechia; small cliffs at least 1.2 m)
                case WorldLineKind.Cliff: Cliff(c, 2.8f, 15f, true); break;
                case WorldLineKind.SmallCliff: Cliff(c, 1.2f, 2.2f, true); break;
                case WorldLineKind.EarthBank: Cliff(c, 0.6f, 1.8f, false); break;
                case WorldLineKind.EarthWall: Groove(c, 0.6f, 1.6f, 0.5f, false); break;
                case WorldLineKind.Gully: Groove(c, -0.9f, 2.6f, 0.5f, false); break;
                // Every stream and water channel has some water in it, more in some places and less in others
                // (2026-11-26, Anders: the small ones were only dug out; something blue in all of them)
                case WorldLineKind.Ditch: Groove(c, -0.45f, 1.3f, 0.6f, true, 0.55f); Stream(c, -0.45f, 1.3f, 0.55f); break;
                case WorldLineKind.SmallStream: Groove(c, -0.4f, 1.5f, 0.3f, true, 0.7f); Stream(c, -0.4f, 1.5f, 0.7f); break;
                case WorldLineKind.Stream: Groove(c, -0.6f, 2.6f, 0.3f, true, 1.2f); Stream(c, -0.6f, 2.6f, 1.2f); break;
                case WorldLineKind.NarrowMarsh:
                    // A narrow marsh: a shallow wet strip with pools here and there
                    Groove(c, -0.12f, 1.6f, 0f, false);
                    for (int q = 0; q + 3 < c.Length; q += 2)
                        ForNear(c[q], c[q + 1], c[q + 2], c[q + 3], 2.5f, (k, d, qx, qz) => bog[k] = Math.Max(bog[k], 1f - Sm(0.6f, 1.8f, d)));
                    break;
            }
        }

        for (int k = 0; k < F.Length; k++) F[k] += cliffStep[k];
        cliffStep = null;

        // Lakes and ponds lie a little lower than their shores: lowered by how far inside the water's edge a corner
        // is, so the shore where the ground meets the water follows the map's bank line
        TownLines();
        EdgeField();
        LakeLevels();
        ShoreField();
        if (input.town != null) PoolGround();
        for (int j = 0; j < N; j++)
        {
            for (int i = 0; i < N; i++)
            {
                int k = j * N + i;
                byte cell = input.town != null ? SmoothCell(i - R, j - R) : CellAt(i - R, j - R);
                float lake = lakeLevel[k];
                // Only the water's side of the edge is lowered: the land keeps its height right up to the edge line,
                // where the ground is cut (2026-11-25, Anders: the land dipped in jagged teeth at the water; the
                // corners up to half a metre on the land side were lowered under the surface too). Without a lake
                // level (a pond with no level found) the old half metre on the land side still slopes it in.
                float inside = Math.Max(0f, Math.Min(1f, float.IsNaN(lake) ? wLvl[k] + 0.5f : wLvl[k] + 0.05f));
                // Winter (run-yourself Snow, 2026-12-17, Anders chose it): the lake is frozen and can be run on; the
                // ground is the ice, at the lake's surface, and no water is drawn (Waters)
                if (input.snow && !float.IsNaN(lake) && wLvl[k] > -0.05f)
                {
                    F[k] = lake + 0.02f;
                    continue;
                }
                if (inside > 0f)
                {
                    F[k] -= 0.45f * inside + (quay != null ? 0.9f * quay[k] : 0f);
                    // Under the lake's one flat surface everywhere inside its edge
                    if (!float.IsNaN(lake))
                    {
                        F[k] = Math.Min(F[k], lake - 0.12f - 0.5f * inside);
                        // A natural shore shelves gently under the surface, not a 1 m drop in jagged teeth at the
                        // edge (2026-11-25, Anders); by a quay wall the water stays deep
                        // (from the waterline itself since 2026-12-30: no step there, TvWorldBuilderShore)
                        if (SoftShore(k)) F[k] = lake + BeachHeight(Math.Max(0f, wLvl[k]));
                        else if (quay == null || quay[k] < 0.05f) F[k] = Math.Max(F[k], lake - 0.15f - 0.3f * Math.Max(0f, wLvl[k]));
                    }
                }
                // The bank just outside the edge stays above the surface (the lake never spills onto the land)
                // (2026-11-25, Anders: the open land by the water dipped below the surface in jagged teeth and small
                // lakes: the map's heights by the shore lie lower than the water's own, so all the land near a lake
                // is kept above it, easing off only far from the edge)
                else if (!float.IsNaN(lake))
                {
                    if (F[k] < lake + 0.15f) F[k] = lake + 0.15f;
                    if (quayTop != null && quayTop[k] > F[k] && quayTop[k] < F[k] + (wLvl[k] > -1f ? 5f : 1.5f)) F[k] = quayTop[k];
                    // A natural bank (not a street's quay) eases down to the water over its last 2.5 m, soft and
                    // even, instead of a step (2026-11-25, Anders: "mjukt, härligt, gå ner till vattnet")
                    if (wLvl[k] > -2.5f && (quay == null || quay[k] < 0.05f) && Base(cell) != WorldCell.Paved && Base(cell) != WorldCell.Building
                        && (input.town == null || PavedWeight(i - R, j - R) < 0.02f))
                    {
                        float near = lake + 0.15f;
                        F[k] = Math.Min(F[k], near + (F[k] - near) * Sm(0f, 2.5f, -wLvl[k]));
                    }
                    // (a park path right by the shore: only its outermost metre and a half slopes)
                    else if (softShore != null && softShore[k] && wLvl[k] > -1.6f && Base(cell) != WorldCell.Building)
                    {
                        float near = lake + 0.15f;
                        F[k] = Math.Min(F[k], near + (F[k] - near) * Sm(0f, 1.6f, -wLvl[k]));
                    }
                    // ... and its last metre goes on down to the surface itself, for the waves to run up on
                    if (wLvl[k] > -EdgeReach && SoftShore(k) && Base(cell) != WorldCell.Paved && Base(cell) != WorldCell.Building && (input.town == null || PavedWeight(i - R, j - R) < 0.02f))
                        F[k] -= Math.Max(0f, 0.15f - (BeachHeight(wLvl[k])));
                }
                // Pools in a marsh are hollows with water in them
                // (their banks slope in over a metre or so) and hummocks of bog moss between them
                else if (Base(cell) != WorldCell.Water) F[k] += BogGround(i - R, j - R, (cell & WorldCell.Marsh) != 0, bog[k]);
            }
        }
        // The town's bridges, tunnels and stairs; on a forest map its footbridges (TvBridges)
        TownHeights();
        // The bank of a street raised over a tunnel never runs out into the water beside it (2026-12-23, Anders on Tranås by
        // the north roundabout: "vatten höjs också typ"): the lake's bed stays under its surface
        // (and none of what a bridge raises beside itself: small mounds of earth stood in the pond, 2026-12-24)
        if (input.town != null)
            for (int k = 0; k < F.Length; k++)
            {
                if (!(wLvl[k] > 0.01f) || float.IsNaN(lakeLevel[k]) || F[k] < lakeLevel[k] - 0.1f) continue;
                float x = k % N - R, z = k / N - R;
                if (OnTunnelWay(x, z) || !float.IsNaN(BridgeDeckAt(x, z)) || InTunnel(x, z, 0f) != null) continue;
                F[k] = lakeLevel[k] - 0.15f - 0.3f * Math.Min(2f, wLvl[k]);
            }
        // Shallow water that the 2D race wades is no deeper here either: a control in it could not be reached (2026-12-31,
        // seen in a test race in Oslo; RunWorld.InLake stops a runner where it is deeper than 0.3 m)
        if (input.town != null && input.passable != null)
            for (int k = 0; k < F.Length; k++)
            {
                if (!(wLvl[k] > 0f) || float.IsNaN(lakeLevel[k]) || F[k] >= lakeLevel[k] - WadeDepth) continue;
                float x = k % N - R, z = k / N - R;
                if (!input.passable.Wades(input.centerE + x, input.centerN + z, 1.5) || OnTunnelWay(x, z) || !float.IsNaN(BridgeDeckAt(x, z)) || InTunnel(x, z, 0f) != null) continue;
                F[k] = lakeLevel[k] - WadeDepth;
            }
    }

    const float WadeDepth = 0.22f;

    // One flat surface for a lake (2026-11-25, Anders: the water rose in an L-shaped bulge a metre or two out from a
    // quay and a bridge, where the ground was dug deeper by the wall). The surface at a corner is the lowest of the
    // map's own heights (no digging, no bridges) on the water cells within 12 m, a little lower: it changes only slowly along a river,
    // and every piece gets the same, as it comes from the map alone. NaN: no water near.
    float[] lakeLevel;
    public const float LakeDrop = 0.35f;       // the surface under the lowest map height of the water round about

    void LakeLevels()
    {
        lakeLevel = new float[N * N];
        for (int k = 0; k < lakeLevel.Length; k++) lakeLevel[k] = float.NaN;
        const float Reach = 12f;
        double c = layer.cell;
        int i0 = (int)Math.Floor((input.centerE - R - Reach - layer.minE) / c), i1 = (int)Math.Floor((input.centerE + R + Reach - layer.minE) / c);
        int j0 = (int)Math.Floor((input.centerN - R - Reach - layer.minN) / c), j1 = (int)Math.Floor((input.centerN + R + Reach - layer.minN) / c);
        int ci = i1 - i0 + 1, cj = j1 - j0 + 1;
        var cellH = new float[ci * cj];
        bool any = false;
        for (int j = 0; j < cj; j++)
            for (int i = 0; i < ci; i++)
            {
                double e = layer.minE + (i0 + i + 0.5) * c, n = layer.minN + (j0 + j + 0.5) * c;
                bool wet = Base(layer.At(e, n)) == WorldCell.Water;
                cellH[j * ci + i] = wet ? (input.heights != null ? input.heights.At(e, n) : 0f) - baseHeight : float.NaN;
                any |= wet;
            }
        if (!any) return;
        // The lowest along each row first (within 12 m across), then down the columns, inside the circle's square
        int r = (int)Math.Ceiling(Reach / c);
        var rowMin = new float[ci * cj];
        for (int j = 0; j < cj; j++)
            for (int i = 0; i < ci; i++)
            {
                float m = float.NaN;
                for (int d = -r; d <= r; d++)
                {
                    int ii = i + d;
                    if (ii < 0 || ii >= ci) continue;
                    float v = cellH[j * ci + ii];
                    if (!float.IsNaN(v) && (float.IsNaN(m) || v < m)) m = v;
                }
                rowMin[j * ci + i] = m;
            }
        for (int k = 0; k < N * N; k++)
        {
            if (wLvl[k] < -3f) continue;
            double e = input.centerE + (k % N - R), n = input.centerN + (k / N - R);
            int i = (int)Math.Floor((e - layer.minE) / c) - i0, j = (int)Math.Floor((n - layer.minN) / c) - j0;
            float m = float.NaN;
            for (int d = -r; d <= r; d++)
            {
                int jj = j + d;
                if (jj < 0 || jj >= cj || i < 0 || i >= ci) continue;
                float v = rowMin[jj * ci + i];
                if (!float.IsNaN(v) && (float.IsNaN(m) || v < m)) m = v;
            }
            if (!float.IsNaN(m)) lakeLevel[k] = m - LakeDrop;
        }
    }

    // The lake's surface at a point from the map alone (as LakeLevels): the lowest map height of the water cells
    // within reach metres, minus the same LakeDrop; NaN when no water is that near
    float LakeLevelAt(float x, float z, float reach)
    {
        double c = layer.cell, e0 = input.centerE + x, n0 = input.centerN + z;
        int r = (int)Math.Ceiling(reach / c);
        int ic = (int)Math.Floor((e0 - layer.minE) / c), jc = (int)Math.Floor((n0 - layer.minN) / c);
        float m = float.NaN;
        for (int dj = -r; dj <= r; dj++)
            for (int di = -r; di <= r; di++)
            {
                double e = layer.minE + (ic + di + 0.5) * c, n = layer.minN + (jc + dj + 0.5) * c;
                if (Base(layer.At(e, n)) != WorldCell.Water) continue;
                float h = (input.heights != null ? input.heights.At(e, n) : 0f) - baseHeight;
                if (float.IsNaN(m) || h < m) m = h;
            }
        if (float.IsNaN(m)) return m;
        // The lake's own level round about, as its surface is drawn
        float wide = float.NaN;
        int R2 = (int)Math.Ceiling(12f / c);
        for (int dj = -R2; dj <= R2; dj++)
            for (int di = -R2; di <= R2; di++)
            {
                double e = layer.minE + (ic + di + 0.5) * c, n = layer.minN + (jc + dj + 0.5) * c;
                if (Base(layer.At(e, n)) != WorldCell.Water) continue;
                float h = (input.heights != null ? input.heights.At(e, n) : 0f) - baseHeight;
                if (float.IsNaN(wide) || h < wide) wide = h;
            }
        return wide - LakeDrop;
    }

    // ---- Asphalt is level (2026-12-17, Anders: "asfalten ska vara platt"): small knolls and hollows on streets and
    // tarmac roads are taken away, a real slope stays an even slope, with no steps. Each asphalt corner gets the height
    // of the plane that fits the asphalt round it (6 m), moved by the middle of how far the corners lie from that plane,
    // so a bump in a few of them counts for nothing (the height most of the ground there has). The map's own heights
    // only, the same in every piece (no seams), and no knoll, pit or ditch is added on asphalt afterwards (Bump, Groove).
    // Cliff steps, tunnels, bridges and stairs come later and keep their own heights.
    bool[] flat;                        // the ground corners on asphalt (Heights), null: none

    void FlattenAsphalt()
    {
        flat = null;
        const int Reach = 6;
        int M = N + 2 * Reach;
        var on = new bool[M * M];
        bool any = false;
        if (input.town != null)
        {
            for (int j = 0; j < M; j++)
                for (int i = 0; i < M; i++)
                    if (Base(CellAt(i - Reach - R, j - Reach - R)) == WorldCell.Paved) { on[j * M + i] = true; any = true; }
        }
        else if (lines != null)
        {
            // A forest map's tarmac roads
            foreach (var line in lines)
            {
                float half = line.kind == WorldLineKind.WideRoad ? 3f : line.kind == WorldLineKind.Road ? 2.2f : 0f;
                if (half <= 0f) continue;
                float[] c = line.xz;
                for (int q = 0; q + 3 < c.Length; q += 2)
                {
                    int i0 = Math.Max(0, (int)Math.Floor(Math.Min(c[q], c[q + 2]) - half) + R + Reach), i1 = Math.Min(M - 1, (int)Math.Ceiling(Math.Max(c[q], c[q + 2]) + half) + R + Reach);
                    int j0 = Math.Max(0, (int)Math.Floor(Math.Min(c[q + 1], c[q + 3]) - half) + R + Reach), j1 = Math.Min(M - 1, (int)Math.Ceiling(Math.Max(c[q + 1], c[q + 3]) + half) + R + Reach);
                    for (int j = j0; j <= j1; j++)
                        for (int i = i0; i <= i1; i++)
                        {
                            if (on[j * M + i]) continue;
                            if (DistSeg(i - Reach - R, j - Reach - R, c[q], c[q + 1], c[q + 2], c[q + 3], out _, out _) <= half) { on[j * M + i] = true; any = true; }
                        }
                }
            }
        }
        if (!any) return;
        // The map's own heights round the piece (without the roughness: the same as Plain on asphalt, near enough)
        var plain = new float[M * M];
        for (int j = 0; j < M; j++)
            for (int i = 0; i < M; i++)
                if (on[j * M + i]) plain[j * M + i] = Plain(i - Reach - R, j - Reach - R);
        flat = new bool[N * N];
        const int Most = (2 * Reach + 1) * (2 * Reach + 1);
        float[] dx = new float[Most], dz = new float[Most], hy = new float[Most], res = new float[Most];
        for (int j = 0; j < N; j++)
            for (int i = 0; i < N; i++)
            {
                int ek = (j + Reach) * M + i + Reach;
                if (!on[ek]) continue;
                flat[j * N + i] = true;
                int n = 0;
                double sx = 0, sz = 0, sy = 0, sxx = 0, szz = 0, sxz = 0, sxy = 0, szy = 0;
                for (int b = -Reach; b <= Reach; b++)
                    for (int a = -Reach; a <= Reach; a++)
                    {
                        if (a * a + b * b > Reach * Reach) continue;
                        int nk = ek + b * M + a;
                        if (!on[nk]) continue;
                        float y = plain[nk];
                        // Paving on another level (a street under a bridge, the square below a wall) is not this
                        // surface (2026-12-18, Anders: two 1 m grooves along the ML test bridge, fitted to the street below)
                        if (Math.Abs(y - plain[ek]) > 1.5f) continue;
                        dx[n] = a; dz[n] = b; hy[n++] = y;
                        sx += a; sz += b; sy += y; sxx += a * a; szz += b * b; sxz += a * b; sxy += a * y; szy += b * y;
                    }
                if (n < 8) continue;
                // Least squares: y = c0 + c1 a + c2 b, centred on the corner
                double mx = sx / n, mz = sz / n, my = sy / n;
                double cxx = sxx / n - mx * mx, czz = szz / n - mz * mz, cxz = sxz / n - mx * mz, cxy = sxy / n - mx * my, czy = szy / n - mz * my;
                double det = cxx * czz - cxz * cxz;
                double c1 = 0, c2 = 0;
                if (det > 1e-6) { c1 = (cxy * czz - czy * cxz) / det; c2 = (czy * cxx - cxy * cxz) / det; }
                double c0 = my - c1 * mx - c2 * mz;
                for (int q = 0; q < n; q++) res[q] = (float)(hy[q] - (c0 + c1 * dx[q] + c2 * dz[q]));
                float level = (float)c0 + Smallest(res, n, n / 2);
                float now = plain[ek];
                // Only small knolls and hollows: a bigger difference is something real the map draws
                float change = Math.Max(-1.2f, Math.Min(1.2f, level - now));
                F[j * N + i] += change;
            }
    }

    // The k-th smallest of the first n numbers (they are moved about): the middle one without sorting them all
    static float Smallest(float[] v, int n, int k)
    {
        int lo = 0, hi = n - 1;
        while (lo < hi)
        {
            float pivot = v[(lo + hi) >> 1];
            int i = lo, j = hi;
            while (i <= j)
            {
                while (v[i] < pivot) i++;
                while (v[j] > pivot) j--;
                if (i <= j) { float t = v[i]; v[i++] = v[j]; v[j--] = t; }
            }
            if (k <= j) hi = j;
            else if (k >= i) lo = i;
            else break;
        }
        return v[k];
    }

    // The map's heights with a little roughness, before knolls, cliffs and ditches
    float Plain(float x, float z) => BaseHeight(x, z) - baseHeight + (TvRandom.Patches((x + ox) * 0.35f + 31f, (z + oz) * 0.35f + 17f) - 0.5f) * 0.22f
                                     * (input.town != null && Smooth(CellAt(x, z)) ? 0.12f : 1f);
    // Streets, squares and houses of a town are smooth
    static bool Smooth(byte cell) { int b = cell & WorldCell.BaseMask; return b == WorldCell.Paved || b == WorldCell.Building; }

    void Bump(float x, float z, float height, float spread)
    {
        float reach = (float)Math.Sqrt(spread) * 3.2f;
        // No knoll or pit on asphalt (FlattenAsphalt)
        ForNear(x, z, x, z, reach, (k, d, qx, qz) => { if (flat == null || !flat[k]) F[k] += height * (float)Math.Exp(-d * d / spread); });
    }

    // A ridge (amount > 0) or a groove along a line; wet: with water at the bottom
    void Groove(float[] c, float amount, float width, float earth, bool wet, float waterWidth = 0f)
    {
        var done = new Dictionary<int, float>();
        for (int q = 0; q + 3 < c.Length; q += 2)
        {
            ForNear(c[q], c[q + 1], c[q + 2], c[q + 3], width + 1f, (k, d, qx, qz) =>
            {
                if (!done.TryGetValue(k, out float best) || d < best) done[k] = d;
            });
        }
        foreach (var pair in done)
        {
            float d = pair.Value, shape = 1f - Sm(0f, width, d);
            if (flat == null || !flat[pair.Key]) F[pair.Key] += amount * shape;   // the asphalt stays level (FlattenAsphalt)
            soil[pair.Key] = Math.Max(soil[pair.Key], shape * earth);
            if (wet)
            {
                // Wider and narrower along the line, the same on every computer (by where it is on the map)
                float px = pair.Key % N - R + ox, pz = pair.Key / N - R + oz;
                float w = waterWidth * (0.7f + 0.6f * TvRandom.Noise(px * 0.07f + 13.1f, pz * 0.07f - 5.3f));
                water[pair.Key] = Math.Max(water[pair.Key], 1f - Sm(w * 0.5f, w + 0.5f, d));
            }
            clear[pair.Key] = Math.Min(clear[pair.Key], d - width * 0.5f);
        }
    }

    // A cliff is a step in the ground: the side the ground falls towards drops, and the face shows bare rock.
    // minDrop and maxDrop: how high the face is in the middle of the cliff, whatever the ground says; towards the
    // ends it is lower (2026-11-24, Anders: cliffs stuck up a little too high and made small pits; a cliff should be
    // its full height, 2-6 m, in the middle and gentler at its ends, and fit the contours as a person would see it)
    void Cliff(float[] c, float minDrop, float maxDrop, bool rocky)
    {
        // Which side is low, from the map's heights 5 m either side of the whole line (2026-11-20, Anders: a cliff
        // faced the wrong way; it was decided by the slope at the line's middle alone, and one direction for the
        // whole line turned a curved cliff's other end round). Level ground: the right side, as the map draws it.
        float vote = 0f, total = 0f;
        for (int q = 0; q + 3 < c.Length; q += 2)
        {
            float sx = c[q + 2] - c[q], sz = c[q + 3] - c[q + 1], l = (float)Math.Sqrt(sx * sx + sz * sz);
            if (l < 1e-4f) continue;
            float rx = sz / l, rz = -sx / l, px = (c[q] + c[q + 2]) / 2f, pz = (c[q + 1] + c[q + 3]) / 2f;
            vote += l * (BaseHeight(px - rx * 5f, pz - rz * 5f) - BaseHeight(px + rx * 5f, pz + rz * 5f));
            total += l;
        }
        if (total < 1e-3f) return;
        float lowSide = vote < -0.02f * total ? -1f : 1f;
        // The map's own tags say which side is low, whatever the heights say (2026-11-28, Anders: big cliffs with tags
        // show exactly which side is down)
        if (tagSides.TryGetValue(c, out int tagged)) lowSide = tagged;
        if (rocky) cliffs.Add((lowSide, c));

        // How far along the line each corner is
        int corners = c.Length / 2;
        var along = new float[corners];
        for (int p = 1; p < corners; p++)
        {
            float sx = c[p * 2] - c[p * 2 - 2], sz = c[p * 2 + 1] - c[p * 2 - 1];
            along[p] = along[p - 1] + (float)Math.Sqrt(sx * sx + sz * sz);
        }
        float length = along[corners - 1];
        // The cliff may go on in another piece of line drawn end to end with this one: it tapers only at its real ends
        stepEnds.TryGetValue(c, out var more);
        float whole = length + more.before + more.after;
        float endLength = Math.Max(1.5f, Math.Min(6f, whole * 0.35f));

        // Stations every metre or so along the line: the ground's height a few metres above the edge and down at the
        // foot, evened out along the line, so the cliff's height changes smoothly along it and one odd spot in the
        // map's heights (a hollow or a knoll by the foot) does not make a pit or a bump at the cliff
        const float Reach = 6f, TopReach = 3f, Up = 0.65f, LiftBack = 4f;
        int stations = Math.Max(2, (int)Math.Ceiling(length / 1f) + 1);
        float gap = length / (stations - 1);
        var top = new float[stations];
        var foot = new float[stations];
        for (int t = 0; t < stations; t++)
        {
            float s = t * gap;
            PointOn(c, along, s, out float px, out float pz);
            PointOn(c, along, Math.Max(0f, s - 0.75f), out float bx, out float bz);
            PointOn(c, along, Math.Min(length, s + 0.75f), out float fx, out float fz);
            float sx = fx - bx, sz = fz - bz, l = (float)Math.Sqrt(sx * sx + sz * sz);
            if (l < 1e-5f) { sx = c[2] - c[0]; sz = c[3] - c[1]; l = Math.Max(1e-5f, (float)Math.Sqrt(sx * sx + sz * sz)); }
            float nx = sz / l * lowSide, nz = -sx / l * lowSide;
            top[t] = (BaseHeight(px - nx * (TopReach - 0.5f), pz - nz * (TopReach - 0.5f)) + BaseHeight(px - nx * (TopReach + 0.5f), pz - nz * (TopReach + 0.5f))) * 0.5f;
            foot[t] = (BaseHeight(px + nx * (Reach - 1f), pz + nz * (Reach - 1f)) + BaseHeight(px + nx * (Reach + 0.5f), pz + nz * (Reach + 0.5f))) * 0.5f;
        }
        EvenOut(top, 3);
        EvenOut(foot, 3);
        // The face's height at each station: what the ground drops there, held between the least and the most height,
        // and lower towards the cliff's ends (a third of it at the very end)
        var step = new float[stations];
        var drop = new float[stations];
        for (int t = 0; t < stations; t++)
        {
            float s = t * gap;
            float toEnd = Math.Min(s + more.before, length - s + more.after);
            float taper = 0.35f + 0.65f * Sm(0f, endLength, toEnd);
            drop[t] = Math.Max(0f, top[t] - foot[t]);
            step[t] = Math.Max(minDrop, Math.Min(maxDrop, drop[t])) * taper;
        }
        if (rocky)
        {
            var edge = new CliffEdge { gap = gap, top = new float[stations], foot = new float[stations] };
            for (int t = 0; t < stations; t++)
            {
                edge.top[t] = top[t] + Math.Max(0f, step[t] - drop[t]) * Up - baseHeight;
                edge.foot[t] = edge.top[t] - step[t];
            }
            cliffEdges[c] = edge;
        }

        var best = new Dictionary<int, (float d, float side, float s, float nx, float nz)>();
        for (int q = 0; q + 3 < c.Length; q += 2)
        {
            float ax = c[q], az = c[q + 1], bx = c[q + 2], bz = c[q + 3];
            float nx = bz - az, nz = -(bx - ax), nl = (float)Math.Sqrt(nx * nx + nz * nz);
            if (nl < 1e-6f) continue;
            nx *= lowSide / nl;
            nz *= lowSide / nl;
            float s0 = along[q / 2];
            ForNear(ax, az, bx, bz, 13f, (k, d, qx, qz) =>
            {
                if (best.TryGetValue(k, out var known) && known.d <= d) return;
                float px = k % N - R, pz = k / N - R;
                float s = s0 + (float)Math.Sqrt((qx - ax) * (qx - ax) + (qz - az) * (qz - az));
                best[k] = (d, (px - qx) * nx + (pz - qz) * nz, s, nx, nz);
            });
        }
        // The map's heights already have the cliff's height as a slope across it (the contours bunch up there). The
        // slope is gathered into a step: the ground just above is kept at the height a few metres above the edge, and
        // the ground below starts at the face's foot and runs on down to the height a few metres out. Where the
        // ground drops more than the face is high, the rest stays a slope below it; where it drops less, the rest is
        // made up, a little more by lifting the ground above the edge (a cliff stands up and is seen from afar,
        // 2026-11-21) than by lowering the foot, and both go back to the map's height gently, so there is no lip on
        // top and no pit at the foot.
        foreach (var pair in best)
        {
            float d = pair.Value.d, side = pair.Value.side;
            if (d > 12f) continue;
            float at = Math.Max(0f, Math.Min(stations - 1.001f, pair.Value.s / gap));
            int t0 = (int)at;
            float f = at - t0;
            float high = Lerp(top[t0], top[t0 + 1], f), height = Lerp(step[t0], step[t0 + 1], f), fall = Lerp(drop[t0], drop[t0 + 1], f);
            float extra = Math.Max(0f, height - fall);
            float lift = extra * Up;
            float bottom = high + lift - height, low = high - fall;
            // A rock cliff drops at once (a vertical face is built on it, CliffFaces); an earth bank slopes
            // The ground's own step (a slope a metre wide, as the ground has a corner every metre) lies just above the
            // line, behind the face, which stands on the line itself (CliffFaces). So far back that a square of ground with
            // one corner up there never reaches out through the face, slantwise either (2026-12-23: sheets of ground
            // with plants on them stood against the rock); the rock top covers the step (CliffBack)
            float down = rocky ? Sm(-1.75f, -1.25f, side) : Sm(-0.5f, 0.9f, side);
            int k = pair.Key;
            float here = BaseHeight(k % N - R, k / N - R);
            // Past the ends of the line the step fades out, so a cliff does not wrap round its own end
            float beyond = (float)Math.Sqrt(Math.Max(0f, d * d - side * side));
            float ends = 1f - Sm(0.5f, 3f, beyond);
            // Above the edge only the strip next to it is made level; below, the slope from the foot of the face
            float aboveWeight = 1f - Sm(TopReach - 1.5f, TopReach + 1f, d);
            float belowWeight = 1f - Sm(Reach - 1.5f, Reach + 1f, d);
            float below = bottom + (low - bottom) * Sm(0.4f, Reach, side);
            float delta = (1f - down) * (high - here) * aboveWeight + down * (below - here) * belowWeight;
            // The lifted top slopes back gently into the hillside, so it is a shoulder and not a lip on the edge
            if (lift > 0f) delta += lift * (1f - down) * (1f - Sm(0.5f, 3.5f + lift * LiftBack, -side));
            AddCliffStep(k, delta * ends);
            float face = Sm(-0.8f, 0.2f, side) * (1f - Sm(1.3f, 2.6f, d)) * (height > 0.6f ? 1f : height / 0.6f);
            if (rocky && d < 4.5f) (byCliff ??= new bool[N * N])[k] = true;
            if (rocky) rock[k] = Math.Max(rock[k], face);
            else soil[k] = Math.Max(soil[k], face * 0.8f);
        }
    }

    // Two cliffs side by side or end to end must not both lower (or lift) the same ground, or it sinks into a pit:
    // of two changes the same way the larger one is kept; opposite ones add up
    float[] cliffStep;
    bool[] byCliff;                     // the ground's corners beside a rock cliff's step

    // How high the ground is above and at the foot of each rock cliff, along its line, as Cliff makes it. For the face where
    // that ground lies in the next piece of the world, whose steps this one doesn't have (2026-12-23: along the edges between
    // the pieces the face stopped metres above the ground, with the ground's own step and its plants showing under it)
    class CliffEdge
    {
        public float gap;
        public float[] top, foot;
        public float At(float[] of, float s)
        {
            float at = Math.Max(0f, Math.Min(of.Length - 1.001f, s / gap));
            int t = (int)at;
            return of[t] + (of[t + 1] - of[t]) * (at - t);
        }
    }
    readonly Dictionary<float[], CliffEdge> cliffEdges = new Dictionary<float[], CliffEdge>();
    void AddCliffStep(int k, float v)
    {
        float o = cliffStep[k];
        if (o == 0f || (o < 0f) != (v < 0f)) cliffStep[k] = o + v;
        else if (Math.Abs(v) > Math.Abs(o)) cliffStep[k] = v;
    }

    // The point the distance s along a line (along: how far along it each corner is)
    static void PointOn(float[] c, float[] along, float s, out float x, out float z)
    {
        int p = 1;
        while (p < along.Length - 1 && along[p] < s) p++;
        float l = along[p] - along[p - 1], f = l > 1e-5f ? Math.Max(0f, Math.Min(1f, (s - along[p - 1]) / l)) : 0f;
        x = Lerp(c[p * 2 - 2], c[p * 2], f);
        z = Lerp(c[p * 2 - 1], c[p * 2 + 1], f);
    }

    // Evens out a row of values: the mean of each value and its neighbours up to reach away, twice over
    static void EvenOut(float[] v, int reach)
    {
        var copy = new float[v.Length];
        for (int pass = 0; pass < 2; pass++)
        {
            Array.Copy(v, copy, v.Length);
            for (int i = 0; i < v.Length; i++)
            {
                float sum = 0f;
                int count = 0;
                for (int j = Math.Max(0, i - reach); j <= Math.Min(v.Length - 1, i + reach); j++) { sum += copy[j]; count++; }
                v[i] = sum / count;
            }
        }
    }

    // ---- Cliffs drawn in pieces: the lines of a cliff (or a small cliff, or an earth bank) drawn end to end are one
    // cliff, so it gets lower only at its real ends. For every such line: how far the cliff goes on past its first
    // corner (before) and past its last (after). Worked out once for the whole map, so every piece of the
    // run-yourself world sees the same cliff.

    // The step lines near this world and how far each goes on past its ends (by the line's points, set in NearLines)
    readonly Dictionary<float[], (float before, float after)> stepEnds = new Dictionary<float[], (float before, float after)>();

    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<WorldLayer, Dictionary<WorldLine, (float before, float after)>> cliffChains
        = new System.Runtime.CompilerServices.ConditionalWeakTable<WorldLayer, Dictionary<WorldLine, (float before, float after)>>();

    static bool IsStepLine(WorldLineKind k) => k == WorldLineKind.Cliff || k == WorldLineKind.SmallCliff || k == WorldLineKind.EarthBank;

    static Dictionary<WorldLine, (float before, float after)> CliffChains(WorldLayer layer)
    {
        lock (cliffChains)
        {
            if (cliffChains.TryGetValue(layer, out var known)) return known;
            var made = MakeCliffChains(layer);
            cliffChains.Add(layer, made);
            return made;
        }
    }

    static Dictionary<WorldLine, (float before, float after)> MakeCliffChains(WorldLayer layer)
    {
        var result = new Dictionary<WorldLine, (float before, float after)>();
        var steps = new List<WorldLine>();
        foreach (WorldLine line in layer.lines)
            if (IsStepLine(line.kind) && line.xy != null && line.xy.Length >= 4) steps.Add(line);
        int n = steps.Count;
        var length = new float[n];
        // Line ends in 1 m squares: end e is line e / 2, its first corner when e is even, its last when odd
        var squares = new Dictionary<long, List<int>>();
        float EndX(int e) { float[] xy = steps[e / 2].xy; return (e & 1) == 0 ? xy[0] : xy[xy.Length - 2]; }
        float EndZ(int e) { float[] xy = steps[e / 2].xy; return (e & 1) == 0 ? xy[1] : xy[xy.Length - 1]; }
        long Square(float x, float z) => ((long)Math.Floor(x) << 32) ^ (long)(uint)(int)Math.Floor(z);
        for (int i = 0; i < n; i++)
        {
            float[] xy = steps[i].xy;
            for (int p = 2; p + 1 < xy.Length; p += 2)
                length[i] += (float)Math.Sqrt((xy[p] - xy[p - 2]) * (xy[p] - xy[p - 2]) + (xy[p + 1] - xy[p - 1]) * (xy[p + 1] - xy[p - 1]));
            for (int e = i * 2; e <= i * 2 + 1; e++)
            {
                long key = Square(EndX(e), EndZ(e));
                if (!squares.TryGetValue(key, out var list)) squares[key] = list = new List<int>();
                list.Add(e);
            }
        }
        // Each end's nearest end of another line of the same kind, within a metre
        const float Join = 1f;
        var next = new int[n * 2];
        for (int e = 0; e < n * 2; e++)
        {
            next[e] = -1;
            float x = EndX(e), z = EndZ(e), bestD = Join * Join;
            int fx = (int)Math.Floor(x), fz = (int)Math.Floor(z);
            for (int dz = -1; dz <= 1; dz++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (!squares.TryGetValue(((long)(fx + dx) << 32) ^ (long)(uint)(fz + dz), out var list)) continue;
                    foreach (int o in list)
                    {
                        if (o / 2 == e / 2 || steps[o / 2].kind != steps[e / 2].kind) continue;
                        float ddx = EndX(o) - x, ddz = EndZ(o) - z, dd = ddx * ddx + ddz * ddz;
                        if (dd <= bestD) { bestD = dd; next[e] = o; }
                    }
                }
            }
        }
        // How far the cliff goes on past an end: along the joined lines, far enough for the taper (20 m)
        float Past(int e)
        {
            float sum = 0f;
            var seen = new HashSet<int> { e / 2 };
            int at = e;
            while (sum < 20f)
            {
                int o = next[at];
                if (o < 0 || !seen.Add(o / 2)) break;
                sum += length[o / 2];
                at = o ^ 1;   // on out from the joined line's other end
            }
            return sum;
        }
        for (int i = 0; i < n; i++) result[steps[i]] = (Past(i * 2), Past(i * 2 + 1));
        return result;
    }

    // ---- Paths and roads: a colour on the ground, and no trees on them ----

    static readonly TvColor Earth = TvColor.Hex("#8c7250"), Asphalt = TvColor.Hex("#6f6e6c"),
        PathEarth = TvColor.Hex("#6b573f"), Ballast = TvColor.Hex("#7f7a73");

    // Half the width of each line Tracks laid out, with its points (ClearAt)
    readonly List<(float half, float[] xz)> laid = new List<(float, float[])>();

    void Tracks()
    {
        laid.Clear();
        sunkAny = tunnelPlans != null && tunnelPlans.Exists(p => p.sunk);
        foreach (var line in lines)
        {
            float half, strength;
            TvColor color;
            switch (line.kind)
            {
                // Roads are tarmac (2026-11-20, Anders: a narrow asphalt road looked like a path in the forest)
                case WorldLineKind.WideRoad: half = 2.6f; strength = 1f; color = Asphalt; break;
                case WorldLineKind.Road: half = 1.9f; strength = 1f; color = Asphalt; break;
                // Paths a little wider and clearer than in real life (2026-11-19, Anders: hard to find; the ground
                // has one corner per metre, so a narrow path barely showed)
                case WorldLineKind.Track: half = 1.7f; strength = 1f; color = PathEarth; break;
                case WorldLineKind.Footpath: half = 1.2f; strength = 1f; color = PathEarth; break;
                case WorldLineKind.SmallPath: half = 0.85f; strength = 0.95f; color = PathEarth; break;
                case WorldLineKind.FaintPath: half = 0.6f; strength = 0.75f; color = PathEarth; break;
                case WorldLineKind.Ride: half = 1.35f; strength = 0.6f; color = PathEarth; break;
                case WorldLineKind.Railway: half = 2.2f; strength = 1f; color = Ballast; break;
                // Tram rails in the street: tarmac, the rails flush in it (TvWorldBuilderSunk.Railways)
                case WorldLineKind.Tram: half = 1.5f; strength = 1f; color = Asphalt; break;
                case WorldLineKind.Wall: case WorldLineKind.RuinedWall: case WorldLineKind.HighWall:
                case WorldLineKind.Fence: case WorldLineKind.RuinedFence: case WorldLineKind.HighFence:
                    half = 0.3f; strength = 0f; color = Earth; break;
                case WorldLineKind.PowerLine: case WorldLineKind.MajorPowerLine:
                    half = line.kind == WorldLineKind.MajorPowerLine ? 9f : 4f; strength = 0f; color = Earth; break;
                default: continue;
            }
            float[] c = line.xz;
            laid.Add((half, c));
            bool tarmac = line.kind == WorldLineKind.WideRoad || line.kind == WorldLineKind.Road || line.kind == WorldLineKind.Tram;
            bool rail = line.kind == WorldLineKind.Railway;
            for (int q = 0; q + 3 < c.Length; q += 2)
            {
                // The railway or road over a sunk tunnel is on its deck, not on the floor under it (TvWorldBuilderSunk)
                float sx = c[q + 2] - c[q], sz = c[q + 3] - c[q + 1];
                ForNear(c[q], c[q + 1], c[q + 2], c[q + 3], half + 3f, (k, d, qx, qz) =>
                {
                    if (sunkAny && OverSunk(k % N - R, k / N - R, rail, sx, sz)) return;
                    clear[k] = Math.Min(clear[k], d - half);
                    // Undergrowth stands under a power line, by a fence and (low) on a ride too: it asks for the trodden ones only
                    if (strength > 0.5f) trod[k] = Math.Min(trod[k], d - half);
                    else { hollow[k] = Math.Min(hollow[k], d - half); if (strength > 0f) trod[k] = Math.Min(trod[k], Math.Max(0.3f, d - half)); }
                    if (tarmac) AsphaltAt(k, half - d);
                    if (strength <= 0f) return;
                    float blend = (1f - Sm(half * 0.45f, half + 0.35f, d)) * strength;
                    if (blend > trackBlend[k])
                    {
                        trackBlend[k] = blend;
                        trackColor[k] = color;
                    }
                });
            }
        }
        if (input.town != null) TownPathTracks();
    }

    // A town's paths and paved ways drawn as lines (2026-11-23, Anders: the paved path to the Tranås bridge was the
    // zigzag of the 2 m cells, and nothing kept trees off it): a straight strip along the line, asphalt when paved,
    // earth when not, kept clear of trees and stones. Paved areas of the map are already paved.
    void TownPathTracks()
    {
        TownLines();
        // (a garden's own path: only kept clear, it is drawn over the lawn, PlotPaths)
        if (gardenPaths != null)
            foreach (var (c, w, _) in gardenPaths)
                ForNear(c[0], c[1], c[2], c[3], w / 2f + 2f, (k, d, qx, qz) => { clear[k] = Math.Min(clear[k], d - w / 2f); if (w > 2.2f) trod[k] = Math.Min(trod[k], d - w / 2f); });
        if (gardenPatios != null)
            foreach (TvPlots.Patio t in gardenPatios)
            {
                float px = (float)(t.e - input.centerE), pz = (float)(t.n - input.centerN), half = t.wide / 2f;
                ForNear(px, pz, px + t.ue * t.deep, pz + t.un * t.deep, half + 1.5f, (k, d, qx, qz) => { clear[k] = Math.Min(clear[k], d - half); trod[k] = Math.Min(trod[k], d - half); });
            }
        foreach (var (c, w, paved) in townPaths)
        {
            // A street as wide as the map draws it (2026-12-23: one of 8 m was 6 m wide)
            float half = Math.Max(0.6f, Math.Min(paved ? 8f : 3f, w / 2f));
            for (int q = 0; q + 3 < c.Length; q += 2)
            {
                ForNear(c[q], c[q + 1], c[q + 2], c[q + 3], half + 2f, (k, d, qx, qz) =>
                {
                    clear[k] = Math.Min(clear[k], d - half);
                    int b = Base(CellAt(k % N - R, k / N - R));
                    // A paved path is asphalt all along its line, its own paved cells too (2026-11-23, Anders: grass
                    // broke a paved path where its cells' smooth share was low)
                    if (paved && b != WorldCell.Building && b != WorldCell.Water)
                    {
                        AsphaltAt(k, half - d);
                        return;
                    }
                    if (b == WorldCell.Paved || b == WorldCell.Building || b == WorldCell.Water) return;
                    trod[k] = Math.Min(trod[k], d - half);   // (grass grew all over the earth paths, 2026-12-26, Anders)
                    float blend = 1f - Sm(half * 0.6f, half + 0.3f, d);
                    if (blend > trackBlend[k])
                    {
                        trackBlend[k] = blend;
                        trackColor[k] = Earth;
                    }
                });
            }
        }
    }

    float ClearAt(float x, float z)
    {
        int i = (int)Math.Round(x) + R, j = (int)Math.Round(z) + R;
        if (i >= 0 && j >= 0 && i < N && j < N) return clear[j * N + i];
        // A tree planted just past the piece's border (2026-12-31: one stood in the middle of a path here and there, always at
        // a border: nothing was known out there): straight from the lines
        float room = 99f;
        foreach (var (half, c) in laid)
            for (int q = 0; q + 3 < c.Length; q += 2)
                room = Math.Min(room, DistSeg(x, z, c[q], c[q + 1], c[q + 2], c[q + 3], out _, out _) - half);
        return room;
    }

    // ---- The ground mesh, coloured by what the map says is there ----

    struct GroundLook
    {
        public TvColor a, b, c;      // the main colour, patches of a second, and a third in smaller spots
    }

    GroundLook ForestFloor()
    {
        switch (look.ground)
        {
            case TerrainLook.Heather: return new GroundLook { a = TvColor.Hex("#5f5e3c"), b = TvColor.Hex("#74566a"), c = TvColor.Hex("#6a5a3a") };
            case TerrainLook.Grass: return new GroundLook { a = TvColor.Hex("#7f9448"), b = TvColor.Hex("#9aa556"), c = TvColor.Hex("#6f8440") };
            case TerrainLook.Hard: return new GroundLook { a = TvColor.Hex("#6a5a3a"), b = TvColor.Hex("#75683f"), c = TvColor.Hex("#5d6a3a") };
            case TerrainLook.Sand: return new GroundLook { a = TvColor.Hex("#b9a577"), b = TvColor.Hex("#a8946a"), c = TvColor.Hex("#8f8a5a") };
            case TerrainLook.Stone: return new GroundLook { a = TvColor.Hex("#9c9b8d"), b = TvColor.Hex("#86934f"), c = TvColor.Hex("#b0b09c") };
            case TerrainLook.Lichen: return new GroundLook { a = TvColor.Hex("#a9ad97"), b = TvColor.Hex("#8b8f73"), c = TvColor.Hex("#6a5a3a") };
            default: return new GroundLook { a = TvColor.Hex("#4d5f35"), b = TvColor.Hex("#627039"), c = TvColor.Hex("#5b5d38") };
        }
    }

    // (open ground in a town: grass a little longer and drier than a garden's, 2026-12-23)
    static readonly TvColor TownGrass = TvColor.Hex("#6d7b41");
    static readonly TvColor Open = TvColor.Hex("#86884a"), OpenGreen = TvColor.Hex("#6f8a42"), Rough = TvColor.Hex("#5c5a36"),
        RoughGreen = TvColor.Hex("#566437"), LightGreen = TvColor.Hex("#48642f"), MidGreen = TvColor.Hex("#3a5428"), DarkGreen = TvColor.Hex("#2f4722"),
        Field = TvColor.Hex("#b8a85a"), Field2 = TvColor.Hex("#a39a50"), Water = TvColor.Hex("#4c6a7c"), WaterDeep = TvColor.Hex("#3c5566"),
        Rock = TvColor.Hex("#a3a39f"), RockDark = TvColor.Hex("#8d8d89"), LichenRock = TvColor.Hex("#b9bba6"), SandColor = TvColor.Hex("#c2ad7c"),
        Paved = TvColor.Hex("#8a8782"), Plot = TvColor.Hex("#8f9a4e"), MarshColor = TvColor.Hex("#6f7440"), Wet = TvColor.Hex("#4a4a2e"),
        Soil = TvColor.Hex("#6b563c"),
        SteepEarth = TvColor.Hex("#5b5436");   // a steep bank with no rock on the map: earth, needles and moss

    // How far inside a tarmac road a ground corner is (metres, below 0 outside), for the road's smooth edge
    float[] asphaltLevel;

    void AsphaltAt(int k, float level)
    {
        if (asphaltCorner == null)
        {
            asphaltCorner = new bool[N * N];
            asphaltLevel = new float[N * N];
            for (int i = 0; i < asphaltLevel.Length; i++) asphaltLevel[i] = -9f;
        }
        if (level > asphaltLevel[k]) asphaltLevel[k] = level;
        if (level >= 0f) asphaltCorner[k] = true;
    }

    bool[] asphaltCorner;               // the ground corners on a tarmac road (Tracks), kept with the paved ground
    static readonly TvColor Lawn = TvColor.Hex("#5c7038"), LawnLight = TvColor.Hex("#74854c");

    // What lies beside a garden's cells where the map's straight edge leaves them out of the garden: the nearest cell
    // round about that is no garden (a street, a lawn), else open land
    byte NotGardenNear(float x, float z)
    {
        for (float d = 1.5f; d <= 4.6f; d += 1.5f)
            for (int a = 0; a < 8; a++)
            {
                float ang = a * 0.785398f;
                byte c = CellAt(x + (float)Math.Cos(ang) * d, z + (float)Math.Sin(ang) * d);
                int b = Base(c);
                if (b != WorldCell.Plot && b != WorldCell.Building && b != WorldCell.Water) return c;
            }
        return WorldCell.Open;
    }


    // ---- The map's edge lines (TvEdges): the ground follows them up close ----

    float[] paveLevel;                  // how far inside the paving each ground corner is (metres; below 0 outside)

    float[] eDist, eLvl;                // the nearest edge line round each corner: distance, and signed (+ on its left)
    int[] eId;                          // which line (-1: none within reach)
    byte[] eCell;                       // the ground on the corner's side of it
    float[] wLvl;
    float[] quay;                       // 0..1: near a quay wall on its water side (EdgeField)                       // how far inside the water each corner is (metres; below 0 on land)
    float[] pDist, pLvl;                // the nearest edge line with paving on one side only: distance, + on the paved side
    const float EdgeReach = 1.6f;
    byte[] gKind;                       // a town: the ground kind each corner got (houses as paving)

    static int Kind2(byte cell) { int b = cell & WorldCell.BaseMask; return b == WorldCell.Building ? WorldCell.Paved : b; }

    // The ground kind of a point for the edge lines' sides (houses as paving)
    byte SideCell(float x, float z) => input.town != null ? SmoothCell(x, z) : CellAt(x, z);

    // The share of cells of one kind round a point, with the same cubic B-spline weights as SmoothCell
    float KindWeight(float x, float z, int kind)
    {
        // (most pieces have no water, and many no paving: nothing to weigh)
        if (Math.Abs(x) <= R + 4f && Math.Abs(z) <= R + 4f && !KindsHere()[kind]) return 0f;
        double fe = (input.centerE + x - layer.minE) / layer.cell - 0.5, fn = (input.centerN + z - layer.minN) / layer.cell - 0.5;
        int i0 = (int)Math.Floor(fe), j0 = (int)Math.Floor(fn);
        Span4((float)(fe - i0), out float x0, out float x1, out float x2, out float x3);
        Span4((float)(fn - j0), out float z0, out float z1, out float z2, out float z3);
        float w = 0f;
        for (int dj = 0; dj < 4; dj++)
        {
            float wz = dj == 0 ? z0 : dj == 1 ? z1 : dj == 2 ? z2 : z3;
            for (int di = 0; di < 4; di++)
            {
                int b = Kind2(layer.Cell(i0 + di - 1, j0 + dj - 1));
                if (b == kind) w += (di == 0 ? x0 : di == 1 ? x1 : di == 2 ? x2 : x3) * wz;
            }
        }
        return w;
    }

    bool[] kindsHere;

    // The kinds (Kind2) of the piece's cells and those round it that its edge corners weigh (KindWeight)
    bool[] KindsHere()
    {
        if (kindsHere != null) return kindsHere;
        var here = new bool[WorldCell.BaseMask + 1];
        double reach = R + 4.0 + 3.0 * layer.cell;
        int c0 = (int)Math.Floor((input.centerE - reach - layer.minE) / layer.cell), c1 = (int)Math.Ceiling((input.centerE + reach - layer.minE) / layer.cell);
        int r0 = (int)Math.Floor((input.centerN - reach - layer.minN) / layer.cell), r1 = (int)Math.Ceiling((input.centerN + reach - layer.minN) / layer.cell);
        for (int r = r0; r <= r1; r++)
            for (int c = c0; c <= c1; c++) here[Kind2(layer.Cell(c, r))] = true;
        return kindsHere = here;
    }

    float PavedWeight(float x, float z) => KindWeight(x, z, WorldCell.Paved);

    // For every ground corner: the nearest edge line and the ground on its side, and the water's and paving's levels.
    // A stretch of line is used where its two sides (1.3 m off its middle) differ; a stretch with the same ground on
    // both sides (a step inside a square, a boundary the cells do not show) is left out.
    bool[] softShore;                   // a town's corners whose nearest water's edge is a shore that slopes in, not a quay (null: no town)
    bool[] noPaving;                    // corners of a paved strip too narrow to be a path between a soft shore and the grass (null: none)
    float[] quayTop;                    // the street's height held out to its quay (NaN: no quay near), null: none

    void EdgeField()
    {
        int n = N * N;
        eDist = new float[n]; eLvl = new float[n]; eId = new int[n]; eCell = new byte[n];
        pDist = new float[n]; pLvl = new float[n]; wLvl = new float[n]; quay = new float[n];
        var wDist = new float[n];
        quayTop = null;
        noPaving = null;
        softShore = input.town != null ? new bool[n] : null;
        for (int k = 0; k < n; k++) { eDist[k] = pDist[k] = wDist[k] = 99f; eId[k] = -1; }
        TvEdges edges = TvEdges.Of(layer);
        if (edges != null)
        {
            float lo = -R - 3f, hi = R + 3f;
            for (int li = 0; li < edges.lines.Count; li++)
            {
                float[] b = edges.bounds[li];
                if (b[2] - cE < lo || b[0] - cE > hi || b[3] - cN < lo || b[1] - cN > hi) continue;
                float[] xy = edges.lines[li];
                for (int q = 0; q + 3 < xy.Length; q += 2)
                {
                    float ax = (float)(xy[q] - input.centerE), az = (float)(xy[q + 1] - input.centerN);
                    float bx = (float)(xy[q + 2] - input.centerE), bz = (float)(xy[q + 3] - input.centerN);
                    if (Math.Max(ax, bx) < lo || Math.Min(ax, bx) > hi || Math.Max(az, bz) < lo || Math.Min(az, bz) > hi) continue;
                    float sx = bx - ax, sz = bz - az, sl = (float)Math.Sqrt(sx * sx + sz * sz);
                    if (sl < 0.05f) continue;
                    float nx = -sz / sl, nz = sx / sl, mx = (ax + bx) / 2f, mz = (az + bz) / 2f;
                    byte left = SideCell(mx + nx * 1.3f, mz + nz * 1.3f), right = SideCell(mx - nx * 1.3f, mz - nz * 1.3f);
                    int kl = Kind2(left), kr = Kind2(right);
                    if (kl == kr) continue;
                    // A house's cell keeps the house (its walls stand there): the side takes the paving round it
                    if (Base(left) == WorldCell.Building) left = (byte)((left & ~WorldCell.BaseMask) | WorldCell.Paved);
                    if (Base(right) == WorldCell.Building) right = (byte)((right & ~WorldCell.BaseMask) | WorldCell.Paved);
                    bool water = kl == WorldCell.Water || kr == WorldCell.Water, paved = kl == WorldCell.Paved || kr == WorldCell.Paved;
                    float wSide = kl == WorldCell.Water ? 1f : -1f, pSide = kl == WorldCell.Paved ? 1f : -1f;
                    int id = li;
                    bool soft = water && input.town != null && !QuayAlong(mx, mz, nx, nz, wSide, true);
                    if (soft && Base(SideCell(mx - nx * wSide * 1.3f, mz - nz * wSide * 1.3f)) == WorldCell.Paved)
                    {
                        // (a strip of paving a cell wide along the water: jagged leavings of it beside the shore's grass, 2026-12-23)
                        int inland = Base(SideCell(mx - nx * wSide * 3.4f, mz - nz * wSide * 3.4f));
                        if (inland != WorldCell.Paved && inland != WorldCell.Building && inland != WorldCell.Water)
                            ForNear(ax, az, bx, bz, 3.4f, (k, d, qx, qz) =>
                            {
                                if (((k % N - R - qx) * nx + (k / N - R - qz) * nz) * wSide > 0f) return;
                                if (noPaving == null) noPaving = new bool[n];
                                noPaving[k] = true;
                            });
                    }
                    ForNear(ax, az, bx, bz, EdgeReach, (k, d, qx, qz) =>
                    {
                        float vx = k % N - R, vz = k / N - R;
                        float side = (vx - qx) * nx + (vz - qz) * nz >= 0f ? 1f : -1f;
                        float dd = Math.Max(d, 0.02f);
                        if (d < eDist[k])
                        {
                            eDist[k] = d; eLvl[k] = side * dd; eId[k] = id; eCell[k] = side > 0f ? left : right;
                        }
                        if (water && d < wDist[k]) { wDist[k] = d; wLvl[k] = side * wSide * dd; if (softShore != null) softShore[k] = soft; }
                        if (paved && d < pDist[k]) { pDist[k] = d; pLvl[k] = side * pSide * dd; }
                    });
                }
            }
        }
        // In a town a wall or fence with water on one side is the water's edge (2026-11-24, Anders: a street along a
        // quay wall sloped down into the water before the wall, with water and stones on the street)
        if (input.town != null && lines != null)
        {
            foreach (var line in lines)
            {
                switch (line.kind)
                {
                    case WorldLineKind.Barrier: case WorldLineKind.Wall: case WorldLineKind.HighWall: case WorldLineKind.HighFence:
                    // (an ordinary fence too, along a street's quay: the ground is cut there (GatherSteps) but was not held up
                    // to the street, holes along the edge, 2026-12-29, Anders on Bergen by 2758,2230)
                    case WorldLineKind.Fence:
                        break;
                    default:
                        continue;
                }
                float[] c = line.xz;
                for (int q = 0; q + 3 < c.Length; q += 2)
                {
                    float ax = c[q], az = c[q + 1], bx = c[q + 2], bz = c[q + 3];
                    if (Math.Max(ax, bx) < -R - 3f || Math.Min(ax, bx) > R + 3f || Math.Max(az, bz) < -R - 3f || Math.Min(az, bz) > R + 3f) continue;
                    float sx = bx - ax, sz = bz - az, sl = (float)Math.Sqrt(sx * sx + sz * sz);
                    if (sl < 0.05f) continue;
                    float nx = -sz / sl, nz = sx / sl, mx = (ax + bx) / 2f, mz = (az + bz) / 2f;
                    bool wl = Base(SideCell(mx + nx * 1.6f, mz + nz * 1.6f)) == WorldCell.Water, wr = Base(SideCell(mx - nx * 1.6f, mz - nz * 1.6f)) == WorldCell.Water;
                    if (wl == wr) continue;
                    float wSide = wl ? 1f : -1f;
                    // Deep water only by a street's quay wall; by a wall or barrier along grass the shore shelves
                    // gently (2026-11-25, Anders: the grass by the water fell in 1 m jagged teeth)
                    bool street = QuayAlong(mx, mz, nx, nz, wSide, line.kind == WorldLineKind.Barrier);
                    if (!street && line.kind == WorldLineKind.Fence) continue;
                    ForNear(ax, az, bx, bz, 4f, (k, d, qx, qz) =>
                    {
                        float vx = k % N - R, vz = k / N - R;
                        float side = (vx - qx) * nx + (vz - qz) * nz >= 0f ? 1f : -1f;
                        // Its water side only where the map has water: a fence running on past the water's end (at a
                        // bridge's ends) made blue sunken boxes on the land beside it (2026-11-25, Anders)
                        // (by a street's quay the map may have a metre of land outside its fence: no land there, if there is water
                        // straight out from it; it hung down from the street as grey flaps, 2026-12-23)
                        bool dry = side * wSide > 0f && KindWeight(vx, vz, WorldCell.Water) < 0.25f
                                   && !(street && Base(SideCell(qx + nx * wSide * 1.6f, qz + nz * wSide * 1.6f)) == WorldCell.Water);
                        // (the street right up to its fence is street, though the map's bank line lies a little inside it)
                        if (street && side * wSide < 0f && d < 2f && wLvl[k] > 0f && Math.Abs((vx - qx) * nx + (vz - qz) * nz) > d * 0.98f) { wDist[k] = Math.Min(wDist[k], d); wLvl[k] = -Math.Max(d, 0.02f); softShore[k] = false; }
                        else if (!dry && d < EdgeReach && d < wDist[k]) { wDist[k] = d; wLvl[k] = side * wSide * Math.Max(d, 0.02f); softShore[k] = !street; }
                        // The street stays level out to its quay: the map's heights fall towards the water already on its last
                        // metres (2026-12-23, Anders: "helt platta"); held at the height 3 m in from the edge
                        if (street && side * wSide < 0f && d < 3f && Base(SideCell(qx - nx * wSide * 3f, qz - nz * wSide * 3f)) == WorldCell.Paved)
                        {
                            float held = Plain(qx - nx * wSide * 3f, qz - nz * wSide * 3f);
                            if (quayTop == null) { quayTop = new float[n]; for (int m = 0; m < n; m++) quayTop[m] = float.NaN; }
                            if (!(quayTop[k] >= held)) quayTop[k] = held;
                        }
                        // The water by a quay wall is deep: its surface lies well below the street
                        if (side * wSide > 0f && street) quay[k] = Math.Max(quay[k], 1f - Sm(2.5f, 4f, d));
                    });
                }
            }
        }
        for (int k = 0; k < n; k++)
        {
            float x = k % N - R, z = k / N - R;
            if (wDist[k] >= EdgeReach) wLvl[k] = (KindWeight(x, z, WorldCell.Water) - 0.5f) * 2.5f;
            // (past the end of a bank line, or round a sharp bend of it, its side says nothing: no water in the middle of the
            // land there; a lone sunk corner stood as a wedge of earth before a quay, 2026-12-23)
            else if (input.town != null && wLvl[k] > 0.3f && KindWeight(x, z, WorldCell.Water) < 0.1f) wLvl[k] = -wLvl[k];
            if (BridgeWater(x, z)) wLvl[k] = Math.Max(wLvl[k], 1f);
        }
        // A lone dry corner out in a town's water, round a bend of the bank's line, goes with the four round it: it stood up
        // as a small pyramid of earth in the pond (2026-12-24, Tranås 1656,2638). (Its neighbours are not lone, so the order
        // does not matter; along a piece's edge it stays, as the piece beside sees it)
        if (input.town != null)
            for (int j = 1; j < N - 1; j++)
                for (int i = 1; i < N - 1; i++)
                {
                    int k = j * N + i;
                    if (wLvl[k] < 0f && wLvl[k - 1] > 0f && wLvl[k + 1] > 0f && wLvl[k - N] > 0f && wLvl[k + N] > 0f)
                        wLvl[k] = (wLvl[k - 1] + wLvl[k + 1] + wLvl[k - N] + wLvl[k + N]) / 4f;
                }
    }

    // The ground near a point that is not of one kind (a corner the exact edge leaves outside the water or paving)
    byte NotKindNear(float x, float z, int kind)
    {
        for (float d = 1f; d <= 4.1f; d += 1.5f)
            for (int a = 0; a < 8; a++)
            {
                float ang = a * 0.785398f;
                byte c = CellAt(x + (float)Math.Cos(ang) * d, z + (float)Math.Sin(ang) * d);
                int b = Base(c);
                if (b != kind && b != WorldCell.Building && b != WorldCell.Water && !(kind == WorldCell.Paved && b == WorldCell.Paved)) return c;
            }
        return WorldCell.Open;
    }

    // The ground cut along the edge lines: a triangle whose three corners have the same line nearest and lie on both
    // sides of it is split there, each part with its own side's colour, so the edge is the map's line and not a blend
    // across the 1 m squares. Up close only (the near ground); the far ground keeps its corners.
    void CutGroundEdges()
    {
        if (eId == null || groundMesh == null) return;
        var t = groundMesh.triangles;
        var kept = new List<int>(t.Count + 64);
        int baseCount = N * N;
        var poly = new List<int>(5);
        for (int q = 0; q + 2 < t.Count; q += 3)
        {
            int v0 = t[q], v1 = t[q + 1], v2 = t[q + 2];
            if (v0 >= baseCount || v1 >= baseCount || v2 >= baseCount) { kept.Add(v0); kept.Add(v1); kept.Add(v2); continue; }
            bool cut = eId[v0] >= 0 && eId[v0] == eId[v1] && eId[v0] == eId[v2]
                       && !((eLvl[v0] >= 0f) == (eLvl[v1] >= 0f) && (eLvl[v0] >= 0f) == (eLvl[v2] >= 0f));
            int[] vs = { v0, v1, v2 };
            float[] lv = { eLvl[v0], eLvl[v1], eLvl[v2] };
            if (!cut && gKind != null)
            {
                // A town's ground with no edge line here: two kinds meet in the triangle, cut where their smooth
                // shares of the cells round are equal, so the edge runs smooth and not as the 1 m squares
                int ka = gKind[v0], kb = gKind[v1] != ka ? gKind[v1] : gKind[v2];
                if (ka != kb && (gKind[v2] == ka || gKind[v2] == kb) && ka != WorldCell.Paved && kb != WorldCell.Paved)
                {
                    for (int m = 0; m < 3; m++)
                    {
                        int v = vs[m];
                        float x = v % N - R, z = v / N - R;
                        float d = KindWeight(x, z, ka) - KindWeight(x, z, kb);
                        lv[m] = gKind[v] == ka ? Math.Max(d, 0.01f) : Math.Min(d, -0.01f);
                    }
                    cut = true;
                }
            }
            if (!cut) { kept.Add(v0); kept.Add(v1); kept.Add(v2); continue; }
            for (int side = 0; side < 2; side++)
            {
                bool plus = side == 0;
                poly.Clear();
                for (int e = 0; e < 3; e++)
                {
                    int a = vs[e], b = vs[(e + 1) % 3];
                    float la = lv[e], lb = lv[(e + 1) % 3];
                    if ((la >= 0f) == plus) poly.Add(a);
                    if ((la >= 0f) != (lb >= 0f))
                    {
                        float tt = Math.Max(0.02f, Math.Min(0.98f, la / (la - lb)));
                        poly.Add(CopyVertex(groundMesh, a, groundMesh, b, (la >= 0f) == plus ? a : b, tt));
                    }
                }
                for (int m = 1; m + 1 < poly.Count; m++) { kept.Add(poly[0]); kept.Add(poly[m]); kept.Add(poly[m + 1]); }
            }
        }
        t.Clear();
        t.AddRange(kept);
    }

    void Ground()
    {
        GroundLook floor = ForestFloor();
        TvColor KindColour(int kind, float f, float f2, float ax, float az)
        {
            switch (kind)
            {
                case WorldCell.Open: case WorldCell.OpenTrees: return input.town != null ? TownGrass.Lerp(LawnLight, f) : Open.Lerp(OpenGreen, f);
                case WorldCell.RoughOpen: case WorldCell.RoughOpenTrees: return Rough.Lerp(RoughGreen, f);
                case WorldCell.LightGreen: return LightGreen.Lerp(floor.a, f * 0.5f);
                case WorldCell.Green: return MidGreen;
                case WorldCell.DarkGreen: case WorldCell.Impassable: return DarkGreen;
                case WorldCell.Cultivated: return Field.Lerp(Field2, Sm(0.4f, 0.6f, TvRandom.Noise(ax * 0.05f, az * 0.6f)));
                case WorldCell.Water: return input.snow ? Water.Lerp(WaterDeep, f) : LakeBed.Lerp(LakeBedStone, f2 * 0.6f);
                case WorldCell.BareRock: return Rock.Lerp(LichenRock, f2 * 0.6f);
                case WorldCell.Sand: return SandColor.Shade(0.94f + f2 * 0.1f);
                case WorldCell.Paved: case WorldCell.Building: return (input.town == null ? Paved : TownPaved(ax, az)).Shade(0.95f + f2 * 0.08f);
                // A garden: in a town a mown lawn (2026-11-23)
                case WorldCell.Plot: return input.town != null ? Lawn.Lerp(LawnLight, f) : Plot.Lerp(OpenGreen, f);
                default: return floor.a.Lerp(floor.b, Sm(0.35f, 0.7f, f)).Lerp(floor.c, Sm(0.55f, 0.8f, TvRandom.Noise(ax * 0.2f + 40f, az * 0.2f)) * 0.7f);
            }
        }
        if (input.town != null || asphaltCorner != null)
        {
            pavedCorner = new bool[N * N];
            paveLevel = new float[N * N];
        }
        gKind = input.town != null ? new byte[N * N] : null;
        if (AnyBog()) groundMesh.ranks = chunk ? TvMesh.PooledFloats() : new List<float>();
        for (int j = 0; j < N; j++)
        {
            for (int i = 0; i < N; i++)
            {
                int k = j * N + i;
                float x = i - R, z = j - R;
                // The 2 m cells' edges are made ragged, so the ground does not show squares
                float ax = x + ox, az = z + oz;
                float ragged = input.town != null ? 0.9f : 3f;    // a town's edges are straight
                byte cell = input.town != null ? SmoothCell(x, z)
                    : CellAt(x + (TvRandom.Noise(ax * 0.4f, az * 0.4f) - 0.5f) * ragged, z + (TvRandom.Noise(ax * 0.4f + 9f, az * 0.4f) - 0.5f) * ragged);
                // Near an edge line of the map: the ground of the line's side the corner is on
                if (eId != null && eId[k] >= 0 && Base(cell) != WorldCell.Building) cell = eCell[k];
                // Under a bridge: the ground of its two sides, the one fading into the other across it (UnderDeck)
                bool underDeck = false;
                byte fadeTo = 0;
                float fade = 0f;
                if (input.town != null && Base(cell) != WorldCell.Building && UnderDeck(x, z, F[k], out byte sideA, out byte sideB, out float across))
                {
                    underDeck = true;
                    // (paving on one side only: it reaches the middle, a straight edge; a sidewalk is no colour to fade)
                    if ((Base(sideA) == WorldCell.Paved) != (Base(sideB) == WorldCell.Paved)) cell = across < 0.5f ? sideA : sideB;
                    else
                    {
                        cell = sideA;
                        if (sideB != sideA) { fadeTo = sideB; fade = Sm(0.1f, 0.9f, across); }
                    }
                }
                int kind = Base(cell);
                // Water where the corner is inside the water's edge (the map's bank line where near; a bridge made
                // from a path over water: water round its deck, not the zigzag land strip of the cells)
                if (wLvl != null)
                {
                    if (wLvl[k] >= 0f && kind != WorldCell.Building) { kind = WorldCell.Water; cell = WorldCell.Water; }
                    else if (wLvl[k] < 0f && kind == WorldCell.Water) { cell = NotKindNear(x, z, WorldCell.Water); kind = Base(cell); }
                }
                else if (kind != WorldCell.Water && BridgeWater(x, z)) { kind = WorldCell.Water; cell = WorldCell.Water; }
                // A garden as the map draws it, straight, not the zigzag of its cells (2026-11-23, Anders)
                if (input.town != null && input.town.gardens != null && kind != WorldCell.Water && kind != WorldCell.Building)
                {
                    double ge = input.centerE + x, gn = input.centerN + z;
                    if (input.town.gardens.Near(ge, gn, 2.2f))
                    {
                        bool inGarden = input.town.gardens.Inside(ge, gn, WorldAreaKind.Garden);
                        if (inGarden && kind != WorldCell.Plot) { kind = WorldCell.Plot; cell = WorldCell.Plot; }
                        else if (!inGarden && kind == WorldCell.Plot) { cell = NotGardenNear(x, z); kind = Base(cell); }
                    }
                }
                float f = TvRandom.Patches(ax * 0.12f, az * 0.12f), f2 = TvRandom.Noise(ax * 0.9f, az * 0.9f);
                TvColor c = KindColour(kind, f, f2, ax, az);
                bool hard = kind == WorldCell.Water || kind == WorldCell.BareRock || kind == WorldCell.Paved || kind == WorldCell.Building;
                if ((kind == WorldCell.Paved || kind == WorldCell.Building) && pavedCorner != null) pavedCorner[k] = true;
                if (fade > 0f) c = c.Lerp(KindColour(Base(fadeTo), f, f2, ax, az), fade);
                if (asphaltCorner != null && asphaltCorner[k] && kind != WorldCell.Water)
                {
                    // A tarmac road: grey asphalt on the asphalt grain, whatever the ground is around it
                    c = Asphalt.Shade(0.95f + f2 * 0.08f);
                    hard = true;
                    pavedCorner[k] = true;
                }
                if (paveLevel != null)
                {
                    // How far inside the paving the corner is: the paved ground is cut along where this is 0, so its
                    // edge runs smooth between the corners, not as the 1 m squares (2026-11-23, Anders: the paths
                    // still zigzagged). The map's own edge lines of paved areas give the edge exactly.
                    float level;
                    if (Base(CellAt(x, z)) == WorldCell.Building && kind == WorldCell.Building) level = 9f;
                    else if (kind == WorldCell.Water) level = -9f;
                    else
                    {
                        // A little more paving than half (a narrow paved strip drawn slanting has under half its cells'
                        // weight in its middle: the grass showed through, 2026-11-23); the cell's own kind as well
                        level = (PavedWeight(x, z) - 0.42f) * 2.5f;
                        if (level < 0.02f && (kind == WorldCell.Paved || kind == WorldCell.Building)) level = 0.02f;
                        if (pDist != null && pDist[k] < EdgeReach) level = pLvl[k];
                        if (kind == WorldCell.Plot) level = Math.Min(level, -0.3f);
                        if (asphaltLevel != null) level = Math.Max(level, asphaltLevel[k]);
                    }
                    // The road over a tunnel and its causeway: paved right across, up to its walls (2026-11-24, Anders)
                    if (roadLevel != null && roadLevel[k] >= 0f) level = Math.Max(level, roadLevel[k]);
                    // (under a bridge: paved only where its sides are)
                    if (underDeck) level = Base(cell) == WorldCell.Paved ? Math.Max(level, 0.3f) : Math.Min(level, -0.3f);
                    // (a path right by a soft shore ends in a strip of grass and earth a metre wide, not in the water)
                    if (softShore != null && softShore[k] && wLvl[k] > -EdgeReach && wLvl[k] < 0f && !underDeck && kind != WorldCell.Building) level = Math.Min(level, -wLvl[k] - 1.1f);
                    if (noPaving != null && noPaving[k] && !underDeck && kind != WorldCell.Building) level = Math.Min(level, -0.5f);
                    paveLevel[k] = level;
                    if (level >= 0f && !pavedCorner[k])
                    {
                        c = (input.town == null ? Asphalt : TownPaved(ax, az)).Shade(0.95f + f2 * 0.08f);
                        hard = true;
                        pavedCorner[k] = true;
                    }
                    else if (level < 0f && pavedCorner[k])
                    {
                        cell = NotKindNear(x, z, WorldCell.Paved);
                        kind = Base(cell);
                        c = kind == WorldCell.Plot ? Lawn.Lerp(LawnLight, f) : kind == WorldCell.RoughOpen || kind == WorldCell.RoughOpenTrees ? Rough.Lerp(RoughGreen, f)
                            : kind == WorldCell.Open || kind == WorldCell.OpenTrees ? TownGrass.Lerp(LawnLight, f)
                            : floor.a.Lerp(floor.b, Sm(0.35f, 0.7f, f));
                        hard = false;
                        pavedCorner[k] = false;
                    }
                }
                if (!hard)
                {
                    if ((cell & WorldCell.Marsh) != 0) c = c.Lerp(MarshColor, 0.85f).Lerp(Wet, Sm(0.62f, 0.8f, f2) * 0.8f);
                    if (bog[k] > 0f) c = c.Lerp(MarshColor, bog[k] * 0.85f).Lerp(Wet, bog[k] * Sm(0.5f, 0.75f, f2) * 0.8f);
                    if ((cell & (WorldCell.Stony | WorldCell.Boulders)) != 0) c = c.Lerp(Rock, 0.25f + f2 * 0.3f);
                    if (soil[k] > 0f) c = c.Lerp(Soil, soil[k]);
                    if (trackBlend[k] > 0f) c = c.Lerp(trackColor[k], trackBlend[k]);
                    if (water[k] > 0f) c = c.Lerp(StreamBed, water[k]);
                    c = BeachColour(LakeBank(c, k, f2), k, f, f2);
                    // A frozen lake (Snow): the water's colour, which the snow shader draws as ice with drifts
                    if (input.snow && lakeLevel != null && !float.IsNaN(lakeLevel[k]) && wLvl[k] > -0.05f) c = Water;
                }
                else if (kind == WorldCell.Water) c = BeachColour(c, k, f, f2);
                if (gKind != null) gKind[k] = (byte)(pavedCorner != null && pavedCorner[k] ? WorldCell.Paved : Kind2(cell));
                // Steep ground and cliff faces show the rock
                float sx = F[k + (i < N - 1 ? 1 : 0)] - F[k - (i > 0 ? 1 : 0)], sz = F[k + (j < N - 1 ? N : 0)] - F[k - (j > 0 ? N : 0)];
                if (input.town != null || (byCliff != null && byCliff[k]))
                {
                    // In a town the ground is cut into steps along its walls, quays and the road over a tunnel
                    // (CutSteps): each side is level up to the step, so its slope is the gentler of the two ways
                    // (else the corners next to a step lay tilted and dark, a zigzag along it; 2026-11-24)
                    // The same above and below a rock cliff (2026-12-23: dark teeth along the rock top's back edge)
                    float fx0 = i > 0 ? F[k] - F[k - 1] : 0f, fx1 = i < N - 1 ? F[k + 1] - F[k] : 0f;
                    float fz0 = j > 0 ? F[k] - F[k - N] : 0f, fz1 = j < N - 1 ? F[k + N] - F[k] : 0f;
                    sx = 2f * (fx0 * fx1 <= 0f && i > 0 && i < N - 1 ? 0f : Math.Abs(fx0) < Math.Abs(fx1) && i > 0 ? fx0 : fx1);
                    sz = 2f * (fz0 * fz1 <= 0f && j > 0 && j < N - 1 ? 0f : Math.Abs(fz0) < Math.Abs(fz1) && j > 0 ? fz0 : fz1);
                }
                if (chunk && input.town != null)
                {
                    // At a piece's edge: from the map's own heights on both sides of it, the gentler of the two ways as above.
                    // Both pieces know those, so the light has no seam (2026-12-24: a straight shade line in the asphalt
                    // where one piece had the street's height and the other only the map's)
                    float Gentle(float before, float here, float after)
                    {
                        float a = here - before, b = after - here;
                        return a * b <= 0f ? 0f : 2f * (Math.Abs(a) < Math.Abs(b) ? a : b);
                    }
                    if (i == 0 || i == N - 1) sx = Gentle(Plain(x - 1f, z), Plain(x, z), Plain(x + 1f, z));
                    if (j == 0 || j == N - 1) sz = Gentle(Plain(x, z - 1f), Plain(x, z), Plain(x, z + 1f));
                }
                else if (chunk)
                {
                    // At a piece's edge the slope is taken over the edge too, so the light has no seam
                    if (i == 0 || i == N - 1) sx = (i < N - 1 ? F[k + 1] : Over(x + 1f, z)) - (i > 0 ? F[k - 1] : Over(x - 1f, z));
                    if (j == 0 || j == N - 1) sz = (j < N - 1 ? F[k + N] : Over(x, z + 1f)) - (j > 0 ? F[k - N] : Over(x, z - 1f));
                }
                float slope = (float)Math.Sqrt(sx * sx + sz * sz) / 2f;
                if (kind != WorldCell.Water)
                {
                    // Steep ground shows bare rock only where the map has rock: a cliff beside it, bare rock, stony ground or
                    // boulders (and in a town). Elsewhere a steep slope is a bank of earth and moss (2027-01-01, Anders on
                    // Delsjön at 4999,4653: two contours 3 m apart by the lake looked like a long cliff the map does not have)
                    float steepness = Sm(0.75f, 1.3f, slope);
                    bool rocky = input.town != null || kind == WorldCell.BareRock || (cell & (WorldCell.Stony | WorldCell.Boulders)) != 0
                                 || rock[k] > 0f || (byCliff != null && byCliff[k]);
                    c = rocky ? c.Lerp(RockDark, Math.Max(rock[k] * 0.95f, steepness))
                              : c.Lerp(RockDark, rock[k] * 0.95f).Lerp(SteepEarth, steepness * 0.7f);
                }
                // (a town's streets keep nearly one shade: the light and dark waves looked like stains, 2026-12-22)
                c = c.Shade(input.town != null && pavedCorner != null && pavedCorner[k] ? 0.95f + f2 * 0.06f : 0.86f + f2 * 0.24f);

                float nx = -sx / 2f, nz = -sz / 2f, nl = (float)Math.Sqrt(nx * nx + 1f + nz * nz);
                // Under a bridge's deck the ground is drawn well below it (the runner still walks on F, the deck's
                // height): else the ground at the deck's height showed through the deck as a zigzag strip
                // (2026-11-23, Anders on the Tranås bridge)
                float gy = F[k];
                if (ByCourseBridge(k)) gy = CourseLand(k);
                else if (UnderBridgeDeck(x, z) && !OnTunnelWay(x, z) && !RoadOverDeck(x, z)) gy = float.IsNaN(lakeLevel[k]) ? gy - 1.6f : Math.Min(gy - 1.6f, lakeLevel[k] - (wLvl[k] > 0f ? DeckBed : 0.6f));
                // (its last metre and a half too where that is over the water: the bed there stood up beside the deck as a
                // pointed wedge, 2026-12-23, Anders on Tranås by 1588,2099: "någon spetsig formation som stack upp")
                else if (wLvl[k] > 0f && !float.IsNaN(lakeLevel[k]) && gy > lakeLevel[k] && !float.IsNaN(BridgeDeckAt(x, z)) && !OnTunnelWay(x, z) && !RoadOverDeck(x, z)) gy = lakeLevel[k] - 0.4f;
                groundMesh.Vertex(x, gy, z, nx / nl, 1f / nl, nz / nl, c);
                if (groundMesh.ranks != null) groundMesh.ranks[groundMesh.ranks.Count - 1] = hard ? 1f : 1f - BogShare(k, cell);
            }
        }
        // What the runner's feet stand on, as drawn (2026-12-17, Anders: on some maps the runner on asphalt sounded
        // and ran as in the forest: the 2 m cells there were no paving, but the asphalt drawn on them was)
        if (pavedCorner != null) world.paved = (bool[])pavedCorner.Clone();
        world.beach = BeachCorners();
        for (int j = 0; j < N - 1; j++)
        {
            for (int i = 0; i < N - 1; i++)
            {
                int a = j * N + i;
                groundMesh.triangles.Add(a); groundMesh.triangles.Add(a + N); groundMesh.triangles.Add(a + 1);
                groundMesh.triangles.Add(a + 1); groundMesh.triangles.Add(a + N); groundMesh.triangles.Add(a + N + 1);
            }
        }
    }

    // A fence post's foot in a town: on the high side where the fence stands on a step (a quay, the road over a
    // causeway), not down the slope of the ground's 1 m squares beside it (2026-11-24, Anders: the fence on the bridge
    // leaned down towards the lake)
    float PostH(float x, float z)
    {
        float h = H(x, z);
        if (input.town == null) return h;
        float best = h;
        for (int a = 0; a < 8; a++)
        {
            float ang = a * 0.785398f;
            best = Math.Max(best, H(x + (float)Math.Cos(ang) * 0.6f, z + (float)Math.Sin(ang) * 0.6f));
        }
        return best - h > 0.25f ? best : h;
    }

    // The ground just over the edge, for the slope at it (grey rock showed along pieces' edges by lakes, 2026-12-23)
    float Over(float x, float z) => H(x, z);

    float H(float x, float z)
    {
        // Beyond a piece's edge: the map's own heights (a wire or a wall reaching over to the next piece)
        if (chunk && (x < -R || x > R || z < -R || z > R))
        {
            if (input.town != null) return BesideStairs(x, z, BaseHeight(x, z) - baseHeight);
            // ... and what this piece's edge there is above or below them (a lake's shore, a knoll), less and less over 10 m:
            // a path along the edge by a lake stood up like a torn curtain where it went over (2026-12-23)
            float ex = Math.Max(-R, Math.Min(R, x)), ez = Math.Max(-R, Math.Min(R, z)), off = Math.Max(Math.Abs(x - ex), Math.Abs(z - ez));
            return Plain(x, z) + (off >= 10f ? 0f : (H(ex, ez) - Plain(ex, ez)) * (1f - off * 0.1f));
        }
        float fx = x + R, fz = z + R;
        fx = fx < 0f ? 0f : fx > N - 1.001f ? N - 1.001f : fx;
        fz = fz < 0f ? 0f : fz > N - 1.001f ? N - 1.001f : fz;
        int i = (int)fx, j = (int)fz;
        float u = fx - i, v = fz - j;
        float a = F[j * N + i], b = F[j * N + i + 1], c = F[(j + 1) * N + i], d = F[(j + 1) * N + i + 1];
        return a + (b - a) * u + (c - a) * v + (a - b - c + d) * u * v;
    }

    // ---- The low-poly shapes everything is put together from ----

    TvShape[] rocks, rocksLow, boulders, bushShapes, youngSpruce, youngLeafy;
    TvShape[] bushesPlain, bushesFar;
    TvShape bigTree, bigTreeFar, poolShape;
    TvShape[] pineNear, pineFar, pine2Near, pine2Far, spruceShape, spruceFar, birchNear, birchFar, beechNear, beechFar;
    TvShape tuftBerry, tuftHeath, tuftGrass, tuftDry, tuftShort, tuftFern, tuftBerryNear, tuftHeathNear;

    // The stones, roots, logs and pools. Made once and shared: every piece used to make its own, and low-poly trees and plants
    // nobody saw any more besides, a fifth of the whole time it took to build a piece of forest (2026-12-23). StoneSets
    // different sets, so stones near each other are still never the same ones.
    class StoneSet
    {
        public TvShape[] rocks, rocksLow, boulders;
        public TvShape poolShape;
    }

    const int StoneSets = 8;
    static readonly ConcurrentDictionary<int, Lazy<StoneSet>> stoneSets = new ConcurrentDictionary<int, Lazy<StoneSet>>();

    void MakeShapes()
    {
        // moss on top where the ground is mossy
        int moss = look.ground == TerrainLook.Moss ? 2 : look.ground == TerrainLook.Stone || look.ground == TerrainLook.Lichen || look.ground == TerrainLook.Sand ? 0 : 1;
        int set = (int)(random.Value() * StoneSets) % StoneSets;
        bool round = input.quality >= 1;
        StoneSet s = stoneSets.GetOrAdd((set * 3 + moss) * 2 + (round ? 1 : 0), key => new Lazy<StoneSet>(() => MakeStones(set, moss == 2 ? 0.5f : moss == 0 ? 0.18f : 0.4f, round))).Value;
        rocks = s.rocks;
        rocksLow = s.rocksLow;
        boulders = s.boulders;
        poolShape = s.poolShape;
        // The trees, bushes and undergrowth with bark, needles and leaves (TvWorldBuilderFlora.cs)
        MakeFlora();
    }

    // round: the big boulders with more faces (not on Low)
    static StoneSet MakeStones(int set, float mossy, bool round)
    {
        var made = new StoneSet();
        var random = new TvRandom(9001 + set * 131);
        // Rocks: granite broken by flat planes, moss on top where the ground is mossy, pale lichen spots
        TvColor granite = TvColor.Hex("#8a8a85"), granite2 = TvColor.Hex("#7f7f7a"), mossG = TvColor.Hex("#667a3a");
        TvShape RockShape(float sx, float sy, float sz, float oy, int detail, int cuts, TvColor c)
        {
            var b = new TvShapeBuilder(random);
            b.Rock(sx, sy, sz, oy, detail, cuts, 0.3f, c, mossG, mossy, 0.12f, -0.35f, true);
            return b.Done();
        }
        // Every stone its own (2026-11-25, Anders): rounded and angular, flat slabs and tall blocks, split ones; each
        // gets its own colour and moss where it lies (StoneLife)
        made.rocks = new[]
        {
            RockShape(1f, 0.75f, 1f, 0.3f, 1, 7, granite), RockShape(1.15f, 0.6f, 0.85f, 0.24f, 1, 8, granite2),
            RockShape(0.9f, 0.85f, 1f, 0.33f, 1, 6, granite2), RockShape(1.2f, 0.5f, 0.95f, 0.2f, 1, 8, granite),
            RockShape(1.35f, 0.42f, 1.05f, 0.16f, 1, 5, granite), RockShape(0.8f, 1.05f, 0.85f, 0.42f, 1, 10, granite2),
            RockShape(1.1f, 0.7f, 0.75f, 0.27f, 1, 12, granite), RockShape(1f, 0.62f, 1.1f, 0.25f, 1, 3, granite2)
        };
        // The big boulders rounder (2026-12-22)
        if (round)
        {
            TvShape Boulder(float sx, float sy, float sz, float oy, int cuts, TvColor c)
            {
                var b = new TvShapeBuilder(random);
                b.Rock(sx, sy, sz, oy, 1, cuts, 0.3f, c, mossG, mossy, 0.12f, -0.35f, true, true);
                return b.Done();
            }
            made.boulders = new[]
            {
                Boulder(1f, 0.75f, 1f, 0.3f, 6, granite), Boulder(1.15f, 0.62f, 0.85f, 0.24f, 8, granite2),
                Boulder(0.9f, 0.88f, 1f, 0.33f, 5, granite2), Boulder(1.2f, 0.55f, 0.95f, 0.2f, 7, granite),
                Boulder(0.85f, 1.02f, 0.9f, 0.4f, 9, granite2), Boulder(1.1f, 0.7f, 0.8f, 0.27f, 4, granite)
            };
        }
        else made.boulders = made.rocks;
        made.rocksLow = new[] { RockShape(1f, 0.7f, 1f, 0.28f, 0, 3, granite), RockShape(1.1f, 0.55f, 0.9f, 0.22f, 0, 3, granite2), RockShape(0.95f, 0.8f, 1f, 0.3f, 0, 3, granite) };
        var s = new TvShapeBuilder(random);
        s.Blob(1f, 1f, 0.06f, 1f, 0f, 0.02f, 0f, 0.15f, 1, false, TvColor.Hex("#3f5a6c"));
        made.poolShape = s.Done();
        return made;
    }

    // ---- Stones, boulder clusters, stony ground, cairns: exactly where the map has them ----

    const float StoneGrowth = 0.22f;    // how much further out from its middle a loose stone reaches than it did before 2026-12-31 (m)

    void AddRock(float x, float z, float s, float sink, bool solid, float tint = -1f)
    {
        if (!Inside(x, z, 1.5f)) return;
        // No very small stones (2026-11-28, Anders): the smallest are lifted to 0.3-0.38
        if (s < 0.38f) s = Math.Max(s, Rr(0.3f, 0.38f));
        // All of them larger (2026-12-31, Anders), the small ones most: the smallest 1.05 m wide and not 0.6, the largest a
        // little. Not out over a path that they lay beside before
        // (nor a loose one, which nothing steps round, over a control's flag)
        if (solid || !NearFlag(x, z, 2.2f)) s = Math.Max(s, Math.Min(s + (solid ? 0.35f : StoneGrowth), ClearAt(x, z) - 0.1f));
        if (InTunnel(x, z, 0.6f + s * 0.5f) != null || OnCourseDeck(x, z, s * 0.9f, null)) return;
        // No loose stones on a town's streets or in its water (2026-11-24, Anders: stones on the street by a quay)
        if (!solid && input.town != null)
        {
            int b = Base(CellAt(x, z));
            if (b == WorldCell.Paved || b == WorldCell.Water || b == WorldCell.Building) return;
        }
        LayRock(RockFor(x, z, s), x, z, s, s * Rr(0.85f, 1.15f), sink * s, Rr(0f, 6.283f), tint < 0f ? Rr(0.9f, 1.08f) : tint, !solid && s < 0.6f + StoneGrowth ? pebbleMesh : rockMesh);
        world.rocks++;
        if (solid) world.solids.Add(new TvSolid { x = x, z = z, r = s * 0.95f });
    }

    // A stone laid on the ground (2026-11-28, Anders: flat stones lay level on hillsides, one side in the air and the
    // ground seen under them): its bottom follows the slope round it, and it sits as low as the ground under its edge
    // goes, less where the ground bulges (a knoll's top) so it does not sink out of sight
    void LayRock(TvShape shape, float x, float z, float s, float sy, float sink, float yaw, float tint, TvMesh into)
    {
        float r = Math.Max(0.3f, s * 0.9f);
        float hc = H(x, z), he = H(x + r, z), hw = H(x - r, z), hn = H(x, z + r), hs = H(x, z - r);
        float gx = (he - hw) / (2f * r), gz = (hn - hs) / (2f * r);
        // A steep slope: the stone leans with it only so far (a stone does not lie on a cliff's face)
        float g = (float)Math.Sqrt(gx * gx + gz * gz);
        if (g > 0.7f) { gx *= 0.7f / g; gz *= 0.7f / g; }
        // Below the plane through the middle where the ground under the stone's edge dips under it (a hollow)
        float dip = 0f;
        dip = Math.Max(dip, hc + gx * r - he);
        dip = Math.Max(dip, hc - gx * r - hw);
        dip = Math.Max(dip, hc + gz * r - hn);
        dip = Math.Max(dip, hc - gz * r - hs);
        float foot = hc - sink - Math.Min(dip, s * 0.5f);
        into.Add(shape, x, foot, z, s, sy, s, yaw, tint, slopeX: gx, slopeZ: gz);
    }

    // Small or far stones get the plain shape: nobody sees the extra facets
    TvShape RockFor(float x, float z, float size)
    {
        bool near = chunk ? size > 0.5f + StoneGrowth : size > 0.3f && x * x + z * z < 60f * 60f;
        if (near && size > 0.9f + StoneGrowth) return boulders[(int)(random.Value() * boulders.Length) % boulders.Length];
        return near ? rocks[(int)(random.Value() * rocks.Length) % rocks.Length] : rocksLow[(int)(random.Value() * rocksLow.Length) % rocksLow.Length];
    }

    void Stones()
    {
        foreach (var p in points)
        {
            float x = p.x, z = p.z;
            switch (p.kind)
            {
                case WorldPointKind.Boulder: AddRock(x, z, random.Value() < 0.25f ? Rr(1.6f, 2.2f) : Rr(1.05f, 1.6f), 0.2f, true); break;
                case WorldPointKind.LargeBoulder: AddRock(x, z, Rr(2.3f, 3.6f), 0.18f, true); break;
                case WorldPointKind.BoulderCluster:
                {
                    int count = 4 + (int)(random.Value() * 3f);
                    for (int i = 0; i < count; i++)
                    {
                        float a = Rr(0f, 6.283f), d = Rr(0.3f, 2.4f);
                        AddRock(x + (float)Math.Cos(a) * d, z + (float)Math.Sin(a) * d, Rr(0.45f, 1.05f), 0.08f, false);
                    }
                    world.solids.Add(new TvSolid { x = x, z = z, r = 2.2f });
                    break;
                }
                case WorldPointKind.BoulderField:
                {
                    int count = 3 + (int)(random.Value() * 3f);
                    for (int i = 0; i < count; i++)
                    {
                        float a = Rr(0f, 6.283f), d = Rr(0f, 2.8f);
                        AddRock(x + (float)Math.Cos(a) * d, z + (float)Math.Sin(a) * d, Rr(0.3f, 0.8f), 0.1f, false);
                    }
                    break;
                }
                case WorldPointKind.StonyGround:
                    for (int i = 0; i < 6; i++)
                    {
                        float a = Rr(0f, 6.283f), d = Rr(0f, 3.2f);
                        AddRock(x + (float)Math.Cos(a) * d, z + (float)Math.Sin(a) * d, Rr(0.14f, 0.42f), 0.1f, false);
                    }
                    break;
                case WorldPointKind.Cairn:
                    for (int i = 0; i < 7; i++)
                    {
                        float a = Rr(0f, 6.283f), d = Rr(0f, 0.7f) * (1f - i * 0.1f);
                        float rx = x + (float)Math.Cos(a) * d, rz = z + (float)Math.Sin(a) * d, s = Rr(0.25f, 0.4f);
                        if (Inside(rx, rz, 1.5f)) rockMesh.Add(RockFor(rx, rz, s), rx, H(rx, rz) + i * 0.07f - 0.05f, rz, s, s, s, Rr(0f, 6.283f), Rr(0.9f, 1.05f));
                    }
                    world.solids.Add(new TvSolid { x = x, z = z, r = 1.0f });
                    break;
                case WorldPointKind.RockyPit:
                    for (int i = 0; i < 6; i++)
                    {
                        float a = i * 1.05f + Rr(0f, 0.5f);
                        AddRock(x + (float)Math.Cos(a) * 1.9f, z + (float)Math.Sin(a) * 1.9f, Rr(0.3f, 0.6f), 0.1f, false);
                    }
                    break;
            }
        }

        // Boulder fields and stony ground drawn as areas
        float edge = chunk ? 0f : 2f;   // a run-yourself piece reaches its own edge
        for (float gz = -R + edge; gz < R - edge; gz += 2f)
        {
            for (float gx = -R + edge; gx < R - edge; gx += 2f)
            {
                byte cell = CellAt(gx + 1f, gz + 1f);
                if ((cell & WorldCell.Boulders) != 0)
                {
                    if (random.Value() < 0.55f) AddRock(gx + Rr(0f, 2f), gz + Rr(0f, 2f), Rr(0.35f, 1.1f), 0.1f, false);
                }
                else if ((cell & WorldCell.Stony) != 0)
                {
                    int count = (int)(random.Value() * 3f);
                    for (int i = 0; i < count; i++) AddRock(gx + Rr(0f, 2f), gz + Rr(0f, 2f), Rr(0.12f, 0.4f), 0.1f, false);
                }
            }
        }

        // Loose rock at the foot of every cliff
        foreach (var cliff in cliffs)
        {
            float[] c = cliff.xz;
            for (int q = 0; q + 3 < c.Length; q += 2)
            {
                float len = (float)Math.Sqrt((c[q + 2] - c[q]) * (c[q + 2] - c[q]) + (c[q + 3] - c[q + 1]) * (c[q + 3] - c[q + 1]));
                if (len < 1e-4f) continue;
                // Out on the low side of this stretch of the line
                float lx = cliff.side * (c[q + 3] - c[q + 1]) / len, lz = -cliff.side * (c[q + 2] - c[q]) / len;
                for (float t = 0f; t < len; t += 1.3f)
                {
                    float f = t / len, d = Rr(1.4f, 3.4f);
                    AddRock(Lerp(c[q], c[q + 2], f) + lx * d, Lerp(c[q + 1], c[q + 3], f) + lz * d, Rr(0.2f, 0.6f), 0.08f, false, Rr(0.8f, 1f));
                }
            }
        }
        CliffFaces();
    }

    // A rock cliff stands straight up (2026-11-19, Anders: a cliff is a wall, not a slope): a rough vertical face along
    // the line with a rock top on it, one solid block of rock. The ground has a corner only every metre, so its own
    // drop is a slope a metre wide: that slope lies just above the line (Cliff), the face stands on the line in front
    // of it and the top covers it back to the ground above (2026-11-24, Anders: a thin sheet stuck up above the
    // ground behind it). The face is one unbroken strip along the whole line, bent at the corners, and is drawn from
    // both sides, so there is no gap to see through at a corner or from inside (2026-11-24, Anders: gaps in the
    // cliffs, and the face stood out on the low side, so a runner put their head into the rock before being stopped:
    // the runner is stopped 0.45 m from the line, RunTerrain.Blocked).
    const float MossyTop = TvAtlas.Granite + 0.24f;   // (the fraction: how much moss grows on it, TvAtlasLit)
    const float CliffBack = 2.9f;    // how far in over the ground the rock top goes
    void CliffFaces()
    {
        const float Out = 0.12f, Back = CliffBack, Gap = 0.7f;
        const int Rows = 4;   // the face in bands, each bulging a little its own way, so it is not one flat slab
        foreach (var cliff in cliffs)
        {
            float[] c = cliff.xz;
            stepEnds.TryGetValue(c, out var more);
            int corners = c.Length / 2;
            var along = new float[corners];
            for (int p = 1; p < corners; p++)
            {
                float sx = c[p * 2] - c[p * 2 - 2], sz = c[p * 2 + 1] - c[p * 2 - 1];
                along[p] = along[p - 1] + (float)Math.Sqrt(sx * sx + sz * sz);
            }
            float length = along[corners - 1];
            if (length < 0.05f) continue;
            // Columns at the same places along the line in every piece of the world, so pieces meet without a gap
            int count = Math.Max(1, (int)Math.Ceiling(length / Gap));
            float gap = length / count;
            int lastColumn = -1, lastFace = -1, lastTop = -1;
            for (int i = 0; i < count; i++)
            {
                PointOn(c, along, (i + 0.5f) * gap, out float mx0, out float mz0);
                if (!Inside(mx0, mz0, chunk ? 0f : 2f)) continue;
                int faceA, topA;
                if (lastColumn == i) { faceA = lastFace; topA = lastTop; }
                else Column(c, along, length, i * gap, cliff.side, more, out faceA, out topA);
                Column(c, along, length, (i + 1) * gap, cliff.side, more, out int faceB, out int topB);
                // Both windings: seen from outside or from inside the rock, it is closed
                for (int r = 0; r < Rows; r++) Quad(cliffMesh, faceA + r, faceA + r + 1, faceB + r, faceB + r + 1);
                for (int r = 0; r < 2; r++) Quad(cliffMesh, topA + r, topA + r + 1, topB + r, topB + r + 1);
                lastColumn = i + 1;
                lastFace = faceB;
                lastTop = topB;
            }
            // The rock top as solid ground for the runner (2026-11-26, Anders on Fossum: from above you could walk
            // onto the top of a cliff and sink through it into the ground's step behind the face). A little past the
            // piece too, so the top is solid right up to the piece's edge.
            for (int i = 0; i < count; i++)
            {
                PointOn(c, along, (i + 0.5f) * gap, out float mx0, out float mz0);
                if (mx0 < -R - 4f || mx0 > R + 4f || mz0 < -R - 4f || mz0 > R + 4f) continue;
                CapColumn(c, along, length, i * gap, cliff.side, more, out float[] a);
                CapColumn(c, along, length, (i + 1) * gap, cliff.side, more, out float[] b);
                CapTriangle(a, 0, b, 0, a, 1);
                CapTriangle(b, 0, b, 1, a, 1);
                CapTriangle(a, 1, b, 1, a, 2);
                CapTriangle(b, 1, b, 2, a, 2);
            }
        }

        // The ground's height above and below the cliff: this piece's own, and past its edge what the cliff makes there
        bool Here(float x, float z) => !chunk || (x >= -R && x <= R && z >= -R && z <= R);
        float Above(float[] c, float s, float x, float z) => Here(x, z) || !cliffEdges.TryGetValue(c, out CliffEdge e) ? H(x, z) : e.At(e.top, s);
        float Below(float[] c, float s, float x, float z) => Here(x, z) || !cliffEdges.TryGetValue(c, out CliffEdge e) ? H(x, z) : e.At(e.foot, s);

        void CapTriangle(float[] p, int i, float[] q, int j, float[] r, int k)
        {
            List<float> caps = world.caps;
            caps.Add(p[i * 3]); caps.Add(p[i * 3 + 1]); caps.Add(p[i * 3 + 2]);
            caps.Add(q[j * 3]); caps.Add(q[j * 3 + 1]); caps.Add(q[j * 3 + 2]);
            caps.Add(r[k * 3]); caps.Add(r[k * 3 + 1]); caps.Add(r[k * 3 + 2]);
        }

        // The front, middle and back of the rock top at the distance s along the line (x, y, z each), as Column
        // builds it
        void CapColumn(float[] c, float[] along, float length, float s, float side, (float before, float after) more, out float[] points)
        {
            ColumnBase(c, along, length, s, side, more, out float px, out float pz, out float nx, out float nz, out float fx, out float fz, out float top);
            float mx = px - nx * 1.3f, mz = pz - nz * 1.3f, kx = px - nx * Back, kz = pz - nz * Back;
            points = new[] { fx, top, fz, mx, Math.Max(top, Above(c, s, mx, mz) + 0.06f), mz, kx, Above(c, s, kx, kz) - 0.04f, kz };
        }

        void ColumnBase(float[] c, float[] along, float length, float s, float side, (float before, float after) more,
                        out float px, out float pz, out float nx, out float nz, out float fx, out float fz, out float top)
        {
            PointOn(c, along, s, out px, out pz);
            PointOn(c, along, Math.Max(0f, s - 0.75f), out float bx, out float bz);
            PointOn(c, along, Math.Min(length, s + 0.75f), out float fx0, out float fz0);
            float sx = fx0 - bx, sz = fz0 - bz, l = (float)Math.Sqrt(sx * sx + sz * sz);
            if (l < 1e-5f) { sx = c[2] - c[0]; sz = c[3] - c[1]; l = Math.Max(1e-5f, (float)Math.Sqrt(sx * sx + sz * sz)); }
            // The low side, as the drop was made
            nx = side * sz / l; nz = -side * sx / l;
            float jag = (TvRandom.Noise((px + ox) * 1.7f, (pz + oz) * 1.7f) - 0.5f) * 0.16f;
            fx = px + nx * (Out + jag); fz = pz + nz * (Out + jag);
            // The top: level with the ground above the step (a little over it, so the ground does not show through)
            top = Math.Max(Above(c, s, px - nx * 2.6f, pz - nz * 2.6f), Above(c, s, px - nx * CliffBack, pz - nz * CliffBack)) + 0.1f;
            // At the cliff's own ends the face sinks into the ground where it stands
            float toEnd = Math.Min(more.before > 0f ? 9f : s, more.after > 0f ? 9f : length - s);
            top = Lerp(Below(c, s, fx, fz) - 0.05f, top, Sm(0f, 1.2f, toEnd));
        }

        // One column of the face (Rows + 1 corners from the top down) and of the top (3 corners from the front back),
        // the distance s along the line
        void Column(float[] c, float[] along, float length, float s, float side, (float before, float after) more, out int face, out int topFirst)
        {
            ColumnBase(c, along, length, s, side, more, out float px, out float pz, out float nx, out float nz, out float fx, out float fz, out float top);
            // The foot: in the ground below
            float foot = Below(c, s, px + nx * 0.8f, pz + nz * 0.8f) - 0.4f;
            // A low cliff: the face reaches further into the ground below, never up above the top
            if (top < foot + 0.5f) foot = top - 0.5f;
            float lean = (TvRandom.Noise((px + ox) * 0.9f + 7f, (pz + oz) * 0.9f) - 0.5f) * 0.3f;
            face = -1;
            for (int r = 0; r <= Rows; r++)
            {
                float h = r / (float)Rows;                       // 0 top .. 1 foot
                float y = top + (foot - top) * h;
                float bulge = r == 0 || r == Rows ? 0f : (TvRandom.Noise((px + ox) * 1.1f + r * 3.1f, (pz + oz) * 1.1f + y * 0.9f) - 0.5f) * 0.16f;
                float out0 = 0.06f * h + bulge;
                // Grey granite in patches, lichen-pale near the top, darker and damp at the foot
                float patch = TvRandom.Noise((px + ox) * 0.45f + y * 0.6f, (pz + oz) * 0.45f - y * 0.4f);
                TvColor col = Rock.Lerp(RockDark, Math.Max(0f, Math.Min(1f, patch * 1.3f - 0.15f)));
                if (h < 0.3f) col = col.Lerp(LichenRock, (0.3f - h) * 1.6f * TvRandom.Noise((px + ox) * 0.8f, (pz + oz) * 0.8f + 11f));
                if (h > 0.75f) col = col.Lerp(RockDark, (h - 0.75f) * 2.4f);
                int v = cliffMesh.Vertex(fx + nx * out0, y, fz + nz * out0, nx + lean * nz + bulge * 0.8f * nx, 0.15f - bulge * 0.3f, nz - lean * nx + bulge * 0.8f * nz, RockTint(col));
                // The cliff rock picture (2026-11-25): layers, wet streaks, moss in the cracks, laid along the line
                CliffUv(v, s / 3.6f, y / 3.6f, TvAtlas.CliffRock);
                if (r == 0) face = v;
            }
            // The rock top: from the face's top edge back over the ground's step to the ground above
            float mx = px - nx * 1.3f, mz = pz - nz * 1.3f, kx = px - nx * Back, kz = pz - nz * Back;
            float lichen = TvRandom.Noise((px + ox) * 0.6f + 3f, (pz + oz) * 0.6f);
            TvColor capCol = Rock.Lerp(LichenRock, 0.3f * lichen);
            topFirst = cliffMesh.Vertex(fx, top, fz, 0f, 1f, 0f, RockTint(capCol));
            CliffUv(topFirst, s / 2f, 0f, MossyTop);
            CliffUv(cliffMesh.Vertex(mx, Math.Max(top, Above(c, s, mx, mz) + 0.06f), mz, 0f, 1f, 0f, RockTint(capCol)), s / 2f, 1.3f / 2f, MossyTop);
            CliffUv(cliffMesh.Vertex(kx, Above(c, s, kx, kz) - 0.04f, kz, 0f, 1f, 0f, RockTint(capCol.Lerp(Rock, 0.3f))), s / 2f, Back / 2f, MossyTop);
        }
    }

    // The cliff's colours are tints over the rock picture: the plain grey made lighter, the patches kept
    static TvColor RockTint(TvColor c) => c.Shade(1.45f);

    void CliffUv(int vertex, float u, float v, float tile)
    {
        cliffMesh.PadUvs(vertex);
        cliffMesh.uvs.Add(u); cliffMesh.uvs.Add(v); cliffMesh.uvs.Add(tile);
    }

    // A four-cornered piece (a, b one edge; c, d the next, b and d the far corners) drawn from both sides
    static void Quad(TvMesh mesh, int a, int b, int c, int d)
    {
        var t = mesh.triangles;
        t.Add(a); t.Add(b); t.Add(c); t.Add(c); t.Add(b); t.Add(d);
        t.Add(a); t.Add(c); t.Add(b); t.Add(c); t.Add(d); t.Add(b);
    }

    // ---- Walls, fences, power lines, towers, buildings, fallen trees, springs ----

    // A straight bar from a to b with a round cross-section (a wire, a rail, a fallen trunk, a pole)
    static void Bar(TvMesh mesh, float ax, float ay, float az, float bx, float by, float bz, float r0, float r1, int sides, TvColor color)
    {
        float dx = bx - ax, dy = by - ay, dz = bz - az, len = (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
        if (len < 1e-5f) return;
        dx /= len; dy /= len; dz /= len;
        // Two directions across the bar
        float ux, uy, uz;
        if (Math.Abs(dy) < 0.9f) { ux = dz; uy = 0f; uz = -dx; }
        else { ux = 1f; uy = 0f; uz = 0f; }
        float ul = (float)Math.Sqrt(ux * ux + uy * uy + uz * uz);
        ux /= ul; uy /= ul; uz /= ul;
        float vx = dy * uz - dz * uy, vy = dz * ux - dx * uz, vz = dx * uy - dy * ux;
        int first = mesh.VertexCount;
        for (int i = 0; i <= sides; i++)
        {
            float a = i / (float)sides * 6.2831853f, ca = (float)Math.Cos(a), sa = (float)Math.Sin(a);
            float nx = ux * ca + vx * sa, ny = uy * ca + vy * sa, nz = uz * ca + vz * sa;
            mesh.Vertex(ax + nx * r0, ay + ny * r0, az + nz * r0, nx, ny, nz, color);
            mesh.Vertex(bx + nx * r1, by + ny * r1, bz + nz * r1, nx, ny, nz, color);
        }
        // Which way round the ring runs decides which side faces out
        float wx = uy * vz - uz * vy, wy = uz * vx - ux * vz, wz = ux * vy - uy * vx;
        bool flip = wx * dx + wy * dy + wz * dz > 0f;
        for (int i = 0; i < sides; i++)
        {
            int a = first + i * 2, b = a + 1, q = a + 2, d = a + 3;
            if (flip)
            {
                mesh.triangles.Add(a); mesh.triangles.Add(q); mesh.triangles.Add(b);
                mesh.triangles.Add(q); mesh.triangles.Add(d); mesh.triangles.Add(b);
            }
            else
            {
                mesh.triangles.Add(a); mesh.triangles.Add(b); mesh.triangles.Add(q);
                mesh.triangles.Add(q); mesh.triangles.Add(b); mesh.triangles.Add(d);
            }
        }
    }

    TvShape Box(float w, float h, float d, TvColor color, float y = 0f)
    {
        var b = new TvShapeBuilder(random);
        b.Box(-w / 2f, y, -d / 2f, w / 2f, y + h, d / 2f, color);
        return b.Done();
    }

    // Walks along a line in steps and calls each(x, z, direction, step length)
    void Along(float[] c, float step, Action<float, float, float, float> each)
    {
        for (int q = 0; q + 3 < c.Length; q += 2)
        {
            float ax = c[q], az = c[q + 1], bx = c[q + 2], bz = c[q + 3];
            float len = (float)Math.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az));
            if (len < 0.05f) continue;
            int pieces = Math.Max(1, (int)Math.Round(len / step));
            float yaw = (float)Math.Atan2(bz - az, bx - ax);
            for (int i = 0; i < pieces; i++)
            {
                float f = (i + 0.5f) / pieces;
                float x = Lerp(ax, bx, f), z = Lerp(az, bz, f);
                if (Inside(x, z, 1.5f)) each(x, z, yaw, len / pieces);
            }
        }
    }

    // Like Along, but a post at both ends of the line and at every bend (2026-11-20, Anders: a fence stopped short of
    // the house wall; the posts stood half a step in from the ends)
    // own: the post is this piece's to build; the posts just over the edge come too (own false), so the rails reach
    // across to the next piece's first post
    void AlongPosts(float[] c, float step, Action<float, float, bool> each)
    {
        for (int q = 0; q + 3 < c.Length; q += 2)
        {
            float ax = c[q], az = c[q + 1], bx = c[q + 2], bz = c[q + 3];
            float len = (float)Math.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az));
            if (len < 0.05f) continue;
            int pieces = Math.Max(1, (int)Math.Round(len / step));
            for (int i = q == 0 ? 0 : 1; i <= pieces; i++)
            {
                float f = i / (float)pieces;
                float x = Lerp(ax, bx, f), z = Lerp(az, bz, f);
                bool own = Inside(x, z, 1.5f);
                if (own || (chunk && x >= -R - 4f && x < R + 4f && z >= -R - 4f && z < R + 4f)) each(x, z, own);
            }
        }
    }

    // A fence that ends by a house reaches right to its wall: an end within 1.5 m of a house is carried on into it
    float[] ToHouse(float[] c)
    {
        if (input.town == null || c.Length < 4) return c;
        float[] r = null;
        for (int end = 0; end < 2; end++)
        {
            int a = end == 0 ? 0 : c.Length - 2, b = end == 0 ? 2 : c.Length - 4;
            float dx = c[a] - c[b], dz = c[a + 1] - c[b + 1], len = (float)Math.Sqrt(dx * dx + dz * dz);
            if (len < 0.05f) continue;
            dx /= len; dz /= len;
            for (float s = 0f; s <= 1.5f; s += 0.25f)
            {
                if (Base(CellAt(c[a] + dx * s, c[a + 1] + dz * s)) != WorldCell.Building) continue;
                // Well into the house (a stepped corner of the map is cut straight, so the wall may stand back from
                // the cells), but never out of the other side of it
                float into = s + 1.6f;
                while (into > s + 0.3f && Base(CellAt(c[a] + dx * into, c[a + 1] + dz * into)) != WorldCell.Building) into -= 0.25f;
                if (r == null) r = (float[])c.Clone();
                r[a] = c[a] + dx * into;
                r[a + 1] = c[a + 1] + dz * into;
                break;
            }
        }
        return r ?? c;
    }

    // ---- High walls: one even top along a wall (2026-12-04, Anders: "om man har murar bredvid varandra längs en
    // linje så vill jag att alla har liknande höjd ... inte tandmönster") ----
    // Each 1.2 m piece's top was worked out on its own: a free-standing wall 1.8 m over the ground, a wall holding a
    // drop of half a metre or more 0.35 m over its high side. Along a wall whose drop came and went round half a metre
    // the pieces jumped between the two, and the railing came and went with the drop. Now the walls that carry on one
    // another along a line (ends within 0.6 m, turning less than 35 degrees) are one wall: the top goes smoothly from
    // 1.8 m over the ground where nothing drops to 0.35 m over the high side where it drops a metre and a half
    // (top = high side + max(0.35, 1.8 - drop)), averaged over the group's pieces within 2.5 m, and the railing is on all
    // of it or none.
    Dictionary<float[], (float[] lo, float[] top, bool rail)> wallPlan;

    Dictionary<float[], (float[] lo, float[] top, bool rail)> PlanWalls()
    {
        var plan = new Dictionary<float[], (float[] lo, float[] top, bool rail)>();
        var walls = new List<float[]>();
        foreach (var line in lines) if (line.kind == WorldLineKind.HighWall && line.xz.Length >= 4) walls.Add(line.xz);
        int n = walls.Count;
        // End directions, pointing out of the line at each end
        (float x, float z, float dx, float dz) End(float[] c, bool last)
        {
            int a = last ? c.Length - 2 : 0, b = last ? c.Length - 4 : 2;
            float dx = c[a] - c[b], dz = c[a + 1] - c[b + 1], l = (float)Math.Sqrt(dx * dx + dz * dz);
            return l < 1e-4f ? (c[a], c[a + 1], 0f, 0f) : (c[a], c[a + 1], dx / l, dz / l);
        }
        var group = new int[n];
        for (int i = 0; i < n; i++) group[i] = i;
        int Root(int i) { while (group[i] != i) i = group[i] = group[group[i]]; return i; }
        for (int i = 0; i < n; i++)
            for (int j = i + 1; j < n; j++)
                foreach (bool ei in new[] { false, true })
                    foreach (bool ej in new[] { false, true })
                    {
                        var p = End(walls[i], ei);
                        var q = End(walls[j], ej);
                        if ((p.x - q.x) * (p.x - q.x) + (p.z - q.z) * (p.z - q.z) > 0.36f) continue;
                        // Carrying on: the two ends point at each other
                        if (-(p.dx * q.dx + p.dz * q.dz) < 0.82f) continue;
                        group[Root(i)] = Root(j);
                    }
        var pieces = new List<(int wall, float x, float z, float lo, float raw, float hi, float drop)>();
        var counts = new int[n];
        for (int w = 0; w < n; w++)
        {
            float[] c = walls[w];
            for (int q = 0; q + 3 < c.Length; q += 2)
            {
                float ax = c[q], az = c[q + 1], bx = c[q + 2], bz = c[q + 3];
                float seg = (float)Math.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az));
                if (seg < 0.05f) continue;
                int count = Math.Max(1, (int)Math.Round(seg / 1.2f));
                float yaw = (float)Math.Atan2(bz - az, bx - ax);
                float wnx = (float)Math.Sin(yaw), wnz = -(float)Math.Cos(yaw);
                for (int i = 0; i < count; i++)
                {
                    float f = (i + 0.5f) / count;
                    float x = Lerp(ax, bx, f), z = Lerp(az, bz, f);
                    // Each side's ground a little out from the wall (the ground is cut along it, CutSteps)
                    float g0 = Math.Max(H(x + wnx * 0.8f, z + wnz * 0.8f), H(x + wnx * 1.5f, z + wnz * 1.5f)),
                          g1 = Math.Max(H(x - wnx * 0.8f, z - wnz * 0.8f), H(x - wnx * 1.5f, z - wnz * 1.5f));
                    float lo = Math.Min(Math.Min(g0, g1), H(x, z)), hi = Math.Max(g0, g1);
                    float drop = hi - lo;
                    pieces.Add((w, x, z, lo, hi + Math.Max(0.35f, 1.8f - drop), hi, drop));
                    counts[w]++;
                }
            }
        }
        // Smooth along each group, railing for the group
        var railOf = new Dictionary<int, bool>();
        for (int k = 0; k < pieces.Count; k++)
        {
            int g = Root(pieces[k].wall);
            if (input.town != null && pieces[k].drop >= 1f) railOf[g] = true;
        }
        var byGroup = new Dictionary<int, List<int>>();
        for (int k = 0; k < pieces.Count; k++)
        {
            int g = Root(pieces[k].wall);
            if (!byGroup.TryGetValue(g, out var list)) byGroup[g] = list = new List<int>();
            list.Add(k);
        }
        var top = new float[pieces.Count];
        foreach (var kv in byGroup)
        {
            List<int> list = kv.Value;
            foreach (int k in list)
            {
                float sum = 0f, wsum = 0f;
                foreach (int o in list)
                {
                    float dx = pieces[o].x - pieces[k].x, dz = pieces[o].z - pieces[k].z, d = (float)Math.Sqrt(dx * dx + dz * dz);
                    if (d > 2.5f) continue;
                    float wt = 1f - d / 3f;
                    sum += pieces[o].raw * wt;
                    wsum += wt;
                }
                top[k] = Math.Max(sum / Math.Max(1e-4f, wsum), pieces[k].hi + 0.2f);
            }
        }
        int at = 0;
        for (int w = 0; w < n; w++)
        {
            var lo = new float[counts[w]];
            var tp = new float[counts[w]];
            for (int i = 0; i < counts[w]; i++, at++) { lo[i] = pieces[at].lo; tp[i] = top[at]; }
            plan[walls[w]] = (lo, tp, railOf.ContainsKey(Root(w)));
        }
        return plan;
    }

    void Structures()
    {
        wallPlan = null;
        TvColor stone = TvColor.Hex("#7e7b74"), wood = TvColor.Hex("#6a5a48"), pole = TvColor.Hex("#4e4033"), wire = TvColor.Hex("#2b2b2b"),
            steel = TvColor.Hex("#8c9094"), house = TvColor.Hex("#b4472f"), roof = TvColor.Hex("#3f3b38");
        TvColor grey = TvColor.Hex("#857d70"), wireC = TvColor.Hex("#9a9a94");
        TvShape wallPiece = Box(1f, 1f, 0.55f, stone), wallCap = Box(1f, 0.14f, 0.68f, TvColor.Hex("#6c6a64"));
        // In a town the walls are of real stone: the town atlas's pictures, with the gardens' mesh (2026-12-22)
        TvMesh wallMesh = thingMesh;
        if (input.town != null)
        {
            EnsureTownMeshes();
            wallMesh = yardMesh;
            wallPiece = Box(1f, 1f, 0.55f, WallStone);
            wallCap = Box(1f, 0.14f, 0.68f, WallStone);
        }

        foreach (var line in lines)
        {
            float[] c = line.xz;
            switch (line.kind)
            {
                case WorldLineKind.Hedge:
                {
                    // An impassable hedge (ISSprOM 410.1): a dense, clipped green wall about 1.8 m high
                    TvShape hedge = Box(1f, 1f, 0.9f, TvColor.Hex("#2f5a2a"));
                    bool leafy = input.town != null;
                    Along(c, 1f, (x, z, yaw, len) =>
                    {
                        float bx = (float)Math.Cos(yaw) * len / 2f, bz = (float)Math.Sin(yaw) * len / 2f;
                        WayBlock(x - bx, H(x - bx, z - bz), z - bz, x + bx, H(x + bx, z + bz), z + bz, 0.45f, 1.75f);
                        // A town's hedge has leaves, a ragged edge and a waving top (TvTownLit, 2026-12-22)
                        if (leafy)
                        {
                            float ux = (float)Math.Cos(yaw) * (len / 2f + 0.02f), uz = (float)Math.Sin(yaw) * (len / 2f + 0.02f);
                            HedgeRun(x - ux, z - uz, x + ux, z + uz, 0.95f, 1.75f, HedgeA);
                            Rr(0f, 1f); Rr(0f, 1f); Rr(0f, 1f);   // (as many draws as before: what comes after keeps its place)
                        }
                        else thingMesh.Add(hedge, x, H(x, z) - 0.1f, z, len + 0.1f, Rr(1.7f, 1.95f), Rr(0.95f, 1.1f), -yaw, Rr(0.9f, 1.05f));
                        // The run-yourself runner is kept off it by the line itself (RunTerrain.Hits), square at its
                        // ends as the map draws it; round solids here closed the gaps beside its ends (2026-11-27)
                        if (input.passable == null) world.solids.Add(new TvSolid { x = x, z = z, r = 0.6f });
                    });
                    break;
                }
                case WorldLineKind.Stairs:
                {
                    // Stairs outside a town (a town draws its own from the map's lines): a stone step every 0.35 m, each
                    // level at the ground's height there, so they climb with the hill
                    if (input.town != null) break;
                    TvShape step = Box(1f, 1f, 1f, TvColor.Hex("#9a968e")), cheek = Box(1f, 1f, 0.25f, TvColor.Hex("#7e7b74"));
                    Along(c, 0.35f, (x, z, yaw, len) =>
                    {
                        float y = H(x, z) + 0.06f;
                        thingMesh.Add(step, x, y - 0.5f, z, len + 0.02f, 0.5f, 1.6f, -yaw);
                        float sx = (float)Math.Sin(yaw), cz = (float)Math.Cos(yaw);
                        foreach (float s in new[] { -0.92f, 0.92f })
                            thingMesh.Add(cheek, x - sx * s, y - 0.5f, z + cz * s, len + 0.02f, 0.75f, 1f, -yaw);
                    });
                    break;
                }
                case WorldLineKind.HighWall:
                {
                    // The pieces' tops and railings planned for the whole wall, and the walls that carry it on along
                    // the same line, together (WallPlan): no saw-tooth of high and low pieces (2026-12-04, Anders)
                    if (wallPlan == null) wallPlan = PlanWalls();
                    if (!wallPlan.TryGetValue(c, out var plan)) break;
                    // A tall wall (a bridge's side, a terrace's) is one smooth, even face from end to end, not stones
                    // of a little different depth and height side by side (2026-12-18, Anders: "en plan slät mur")
                    bool smooth = false;
                    for (int k = 0; k < plan.top.Length; k++) if (plan.top[k] - plan.lo[k] > 2.5f) { smooth = true; break; }
                    var run = new List<float[]>();
                    float TopAt(int k) => plan.top[Math.Max(0, Math.Min(plan.top.Length - 1, k))];
                    float LoAt(int k) => plan.lo[Math.Max(0, Math.Min(plan.lo.Length - 1, k))];
                    void Flush() { if (run.Count >= 2 && !smooth && input.town != null) CappedWall(run, 0.275f, 0.34f, TvTownAtlas.Granite, TvTownAtlas.Concrete); else if (run.Count >= 2) WallRun(wallMesh, run, 0.34f, input.town != null ? WallStone : stone, TvTownAtlas.Granite); run = new List<float[]>(); }
                    int idx = 0;
                    for (int q = 0; q + 3 < c.Length; q += 2)
                    {
                        float ax = c[q], az = c[q + 1], bx = c[q + 2], bz = c[q + 3];
                        float seg = (float)Math.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az));
                        if (seg < 0.05f) continue;
                        int pieces = Math.Max(1, (int)Math.Round(seg / 1.2f));
                        float yaw = (float)Math.Atan2(bz - az, bx - ax), len = seg / pieces;
                        for (int i = 0; i < pieces; i++, idx++)
                        {
                            float f = (i + 0.5f) / pieces;
                            float x = Lerp(ax, bx, f), z = Lerp(az, bz, f);
                            if (!Inside(x, z, 1.5f)) { Flush(); continue; }
                            // (a gap where a flight of stairs goes through it: the map's way on, and the wall is solid now)
                            if (input.town != null && StairsThrough(x, z, (bx - ax) / seg, (bz - az) / seg)) { Flush(); continue; }
                            float lo = plan.lo[idx], top = plan.top[idx];
                            float tall = Math.Max(0.5f, top - (lo - 0.1f));
                            if (smooth || input.town != null)
                            {
                                // From where this piece starts to where it ends, each end shared with the piece beside it
                                float f0 = (float)i / pieces, f1 = (float)(i + 1) / pieces;
                                if (run.Count == 0)
                                    run.Add(new[] { Lerp(ax, bx, f0), Lerp(az, bz, f0), (TopAt(idx - 1) + top) / 2f, Math.Min(LoAt(idx - 1), lo) - 0.1f });
                                run.Add(new[] { Lerp(ax, bx, f1), Lerp(az, bz, f1), (TopAt(idx + 1) + top) / 2f, Math.Min(LoAt(idx + 1), lo) - 0.1f });
                            }
                            if (!smooth)
                            {
                                float tone = Rr(0.94f, 1.04f);      // (drawn for in a town too: what comes after keeps its place)
                                // (the mesh copy turns its x axis to (cos, -sin) of the angle given, so the angle goes in negated)
                                if (input.town == null)
                                {
                                    wallMesh.Add(wallPiece, x, lo - 0.1f, z, len + 0.05f, tall, 1f, -yaw, tone);
                                    wallMesh.Add(wallCap, x, top - 0.02f, z, len + 0.05f, 1f, 1f, -yaw, 1f);
                                }
                                float bx2 = (float)Math.Cos(yaw) * len / 2f, bz2 = (float)Math.Sin(yaw) * len / 2f;
                                world.AddBlock(x - bx2, z - bz2, x + bx2, z + bz2, 0.34f, lo - 0.1f, lo - 0.1f, top + 0.12f, top + 0.12f);
                            }
                            // A railing on a town's wall that holds a drop of a metre or more (2026-12-03, Anders: "så fort
                            // det blir liksom en liten höjd ... är det orimligt att det inte är några staket"), and then
                            // on all of that wall (2026-12-04: "om du har staket på någon del ha det på alla delar också")
                            if (plan.rail)
                            {
                                float ax2 = (float)Math.Cos(yaw), az2 = (float)Math.Sin(yaw), half = (len + 0.05f) / 2f;
                                TvColor rail = TvColor.Hex("#2a2b2d");
                                float t0 = idx > 0 && i > 0 ? (plan.top[idx - 1] + top) / 2f : top, t1 = idx + 1 < plan.top.Length && i + 1 < pieces ? (plan.top[idx + 1] + top) / 2f : top;
                                // (nobody climbs through it either)
                                world.AddBlock(x - ax2 * half, z - az2 * half, x + ax2 * half, z + az2 * half, 0.04f, t0, t1, t0 + 1.1f, t1 + 1.1f);
                                Bar(thingMesh, x, top + 0.1f, z, x, top + 1.1f, z, 0.035f, 0.03f, 4, rail);
                                foreach (float up in new[] { 0.55f, 1.08f })
                                    Bar(thingMesh, x - ax2 * half, t0 + up, z - az2 * half, x + ax2 * half, t1 + up, z + az2 * half, 0.025f, 0.025f, 4, rail);
                            }
                            // Run-yourself: the line itself keeps the runner off (RunTerrain.Hits)
                            if (input.passable == null) world.solids.Add(new TvSolid { x = x, z = z, r = 0.55f });
                        }
                    }
                    Flush();
                    break;
                }
                case WorldLineKind.Wall:
                case WorldLineKind.RuinedWall:
                {
                    // A Swedish stone wall: field stones piled in two or three rows, mossy on top. A ruined one is one low row with gaps.
                    bool ruined = line.kind == WorldLineKind.RuinedWall;
                    // A town's low wall (ISSprOM 513) is built: a neat stone wall of even height with a cap, standing
                    // on the lower side's ground, not a heap of field stones on the asphalt (2026-12-06; before, the
                    // ground cut up to a step along most of them buried the heap)
                    if (input.town != null && !ruined)
                    {
                        // One wall following the ground from end to end (2026-12-23: boxes of 1.2 m side by side, a step up
                        // or down between each two on a slope, and twice the triangles)
                        var low = new List<float[]>();
                        float lastX = float.NaN, lastZ = 0f;
                        // (a little past the piece's edge: the ground there as it is at the edge. The map's own heights there know
                        // nothing of how the ground is laid by the wall, and its top went up in a spike; 2027-01-01)
                        float ByEdge(float gx, float gz)
                        {
                            float ex = Math.Max(-R, Math.Min(R, gx)), ez = Math.Max(-R, Math.Min(R, gz));
                            if (!chunk || ex == gx && ez == gz || Math.Abs(gx - ex) + Math.Abs(gz - ez) > 1.5f) return H(gx, gz);
                            return BesideStairs(gx, gz, H(ex, ez));
                        }
                        void EndLow() { CappedWall(low, 0.206f, 0.255f, TvTownAtlas.Rubble, TvTownAtlas.Granite); low = new List<float[]>(); }
                        Along(c, 1.2f, (x, z, yaw, len) =>
                        {
                            float wux = (float)Math.Cos(yaw), wuz = (float)Math.Sin(yaw), wnx = wuz, wnz = -wux;
                            float[] At(float s)
                            {
                                float px = x + wux * s, pz = z + wuz * s;
                                float g0 = ByEdge(px + wnx * 0.6f, pz + wnz * 0.6f), g1 = ByEdge(px - wnx * 0.6f, pz - wnz * 0.6f);
                                return new[] { px, pz, Math.Max(g0, g1) + 0.6f, Math.Min(Math.Min(g0, g1), H(px, pz)) - 0.1f };
                            }
                            float[] from = At(-len / 2f);
                            if (float.IsNaN(lastX) || Math.Abs(from[0] - lastX) > 0.05f || Math.Abs(from[1] - lastZ) > 0.05f) { EndLow(); low.Add(from); }
                            // (at a bend the higher of what the two stretches give)
                            else if (low.Count > 0) { float[] b = low[low.Count - 1]; b[2] = Math.Max(b[2], from[2]); b[3] = Math.Min(b[3], from[3]); }
                            float[] to = At(len / 2f);
                            low.Add(to);
                            lastX = to[0]; lastZ = to[1];
                            Rr(0f, 1f);         // (as many draws as before)
                        });
                        EndLow();
                        for (int q = 0; q + 3 < c.Length; q += 2) world.AddHurdle(c[q], c[q + 1], c[q + 2], c[q + 3], 0.8f);
                        break;
                    }
                    Along(c, 0.48f, (x, z, yaw, len) =>
                    {
                        if (ruined && random.Value() < 0.35f) return;
                        float dx = (float)Math.Cos(yaw), dz = (float)Math.Sin(yaw), side = ruined ? 0.35f : 0.12f;
                        float bx = x + (-dz) * Rr(-side, side), bz = z + dx * Rr(-side, side), s0 = ruined ? Rr(0.22f, 0.36f) : Rr(0.34f, 0.44f);
                        float y0 = H(bx, bz);
                        rockMesh.Add(RockFor(bx, bz, s0), bx, y0 - 0.12f, bz, s0, s0 * Rr(0.8f, 1.1f), s0, Rr(0f, 6.283f), Rr(0.88f, 1.08f));
                        world.rocks++;
                        if (!ruined)
                        {
                            float s1 = Rr(0.26f, 0.35f), off = Rr(-0.2f, 0.2f);
                            float tx = x + dx * off, tz = z + dz * off;
                            rockMesh.Add(RockFor(tx, tz, s1), tx, y0 + s0 * 0.55f, tz, s1, s1 * Rr(0.75f, 1f), s1, Rr(0f, 6.283f), Rr(0.88f, 1.1f));
                            if (random.Value() < 0.45f)
                            {
                                float s2 = Rr(0.16f, 0.24f);
                                rockMesh.Add(RockFor(x, z, s2), x + dx * Rr(-0.15f, 0.15f), y0 + s0 * 0.55f + s1 * 0.6f, z + dz * Rr(-0.15f, 0.15f), s2, s2, s2, Rr(0f, 6.283f), Rr(0.9f, 1.1f));
                            }
                            world.rocks += 2;
                        }
                    });
                    // Runners jump a stone wall rather than going round it
                    for (int q = 0; q + 3 < c.Length; q += 2) world.AddHurdle(c[q], c[q + 1], c[q + 2], c[q + 3], ruined ? 0.4f : 0.8f);
                    break;
                }
                case WorldLineKind.Fence:
                case WorldLineKind.RuinedFence:
                {
                    // Weathered grey posts with two split rails; a ruined fence leans, misses posts and has a rail left here and there
                    bool ruined = line.kind == WorldLineKind.RuinedFence;
                    float lastX = float.NaN, lastY = 0f, lastZ = 0f;
                    AlongPosts(ToHouse(c), 2.4f, (x, z, own) =>
                    {
                        float y = PostH(x, z);
                        // A post over the piece's edge is the next piece's: only where the rail to the first post here starts
                        if (!own) { lastX = ruined ? float.NaN : x; lastY = y; lastZ = z; return; }
                        if (ruined && random.Value() < 0.3f) { lastX = float.NaN; return; }
                        float lean = ruined ? Rr(0.05f, 0.4f) : Rr(0f, 0.04f), la = Rr(0f, 6.283f);
                        float topX = x + (float)Math.Cos(la) * lean, topZ = z + (float)Math.Sin(la) * lean;
                        Bar(thingMesh, x, y - 0.15f, z, topX, y + 1.15f, topZ, 0.06f, 0.05f, 5, grey.Shade(Rr(0.85f, 1.1f)));
                        if (!float.IsNaN(lastX) && (!ruined || random.Value() < 0.3f) && (x - lastX) * (x - lastX) + (z - lastZ) * (z - lastZ) < 16f)
                        {
                            float sag = ruined ? Rr(0.2f, 0.6f) : 0f;
                            foreach (float up in ruined ? new[] { 0.5f } : new[] { 0.48f, 0.98f })
                                Bar(thingMesh, lastX, lastY + up, lastZ, x, y + up - sag, z, 0.04f, 0.035f, 4, grey.Shade(Rr(0.9f, 1.1f)));
                            if (!ruined) WayBlock(lastX, lastY, lastZ, x, y, z, 0.05f, 1.1f);
                        }
                        lastX = x; lastY = y; lastZ = z;
                    });
                    for (int q = 0; q + 3 < c.Length; q += 2) world.AddHurdle(c[q], c[q + 1], c[q + 2], c[q + 3], ruined ? 0.6f : 1f);
                    break;
                }
                case WorldLineKind.HighFence:
                {
                    // A game fence: tall wooden posts with wire mesh; the mesh is only drawn where it can be seen
                    float lastX = float.NaN, lastY = 0f, lastZ = 0f;
                    AlongPosts(ToHouse(c), 3f, (x, z, own) =>
                    {
                        float y = PostH(x, z);
                        if (!own) { lastX = x; lastY = y; lastZ = z; return; }
                        Bar(thingMesh, x, y - 0.2f, z, x, y + 2.1f, z, 0.07f, 0.06f, 5, grey.Shade(Rr(0.85f, 1.05f)));
                        if (!float.IsNaN(lastX) && (x - lastX) * (x - lastX) + (z - lastZ) * (z - lastZ) < 25f)
                        {
                            WayBlock(lastX, lastY, lastZ, x, y, z, 0.05f, 2.1f);
                            bool near = chunk || x * x + z * z < 55f * 55f;
                            foreach (float up in near ? new[] { 0.1f, 0.35f, 0.65f, 1f, 1.4f, 1.95f } : new[] { 0.1f, 1f, 1.95f })
                                Bar(wireMesh, lastX, lastY + up, lastZ, x, y + up, z, 0.008f, 0.008f, 3, wireC);
                            if (near)
                                for (float f = 0.15f; f < 1f; f += 0.15f)
                                {
                                    float wx = Lerp(lastX, x, f), wz = Lerp(lastZ, z, f), wy = Lerp(lastY, y, f);
                                    Bar(wireMesh, wx, wy + 0.1f, wz, wx, wy + 1.95f, wz, 0.007f, 0.007f, 3, wireC);
                                }
                        }
                        lastX = x; lastY = y; lastZ = z;
                    });
                    break;
                }
                case WorldLineKind.Log:
                    for (int q = 0; q + 3 < c.Length; q += 2)
                    {
                        float ax = c[q], az = c[q + 1], bx = c[q + 2], bz = c[q + 3];
                        if (chunk ? !Inside((ax + bx) / 2f, (az + bz) / 2f, 0f) : !Inside(ax, az, 2f) || !Inside(bx, bz, 2f)) continue;
                        Log(ax, H(ax, az) + 0.2f, az, bx, H(bx, bz) + 0.2f, bz, 0.19f, 0.13f);
                        // Runners jump over a fallen trunk, so it is not a solid to go round
                        world.AddHurdle(ax, az, bx, bz, 0.4f);
                    }
                    break;
                case WorldLineKind.PowerLine:
                case WorldLineKind.MajorPowerLine:
                {
                    bool major = line.kind == WorldLineKind.MajorPowerLine;
                    float top = major ? 19f : 11f, spread = major ? 4.5f : 2.8f;
                    // The poles stand where the map picture has its bars (PowerPoles), the wires hang from pole to pole
                    List<(double x, double y, double angle)> poles = MapImport.PowerPoles.Along(Array.ConvertAll(c, v => (double)v));
                    int count = poles.Count;
                    c = new float[count * 2];
                    for (int i = 0; i < count; i++) { c[i * 2] = (float)poles[i].x; c[i * 2 + 1] = (float)poles[i].y; }
                    // A run-yourself piece takes every pole's height from the map's own heights, its own poles' too: a wire
                    // reaches over several pieces, and each must hang it from the same two heights, or it breaks at
                    // the pieces' edges on a hillside (2026-12-23)
                    float Top(int i) => (chunk ? BaseHeight(c[i * 2], c[i * 2 + 1]) - baseHeight
                        : H(Math.Max(-R, Math.Min(R, c[i * 2])), Math.Max(-R, Math.Min(R, c[i * 2 + 1])))) + top;
                    for (int i = 0; i < count; i++)
                    {
                        float x = c[i * 2], z = c[i * 2 + 1];
                        if (!Inside(x, z, 4f)) continue;
                        float px = -(float)Math.Sin(poles[i].angle), pz = (float)Math.Cos(poles[i].angle), y = H(x, z), high = Top(i);
                        foreach (float side in new[] { -1f, 1f })
                        {
                            float sx = x + px * spread * 0.57f * side, sz = z + pz * spread * 0.57f * side;
                            Bar(thingMesh, sx, y - 0.3f, sz, sx, high + 0.5f, sz, major ? 0.24f : 0.17f, major ? 0.17f : 0.13f, 6, major ? steel : pole);
                            world.solids.Add(new TvSolid { x = sx, z = sz, r = 0.35f });
                        }
                        Bar(thingMesh, x - px * spread * 1.15f, high - 0.3f, z - pz * spread * 1.15f, x + px * spread * 1.15f, high - 0.3f, z + pz * spread * 1.15f,
                            0.09f, 0.09f, 4, major ? steel : pole);
                    }
                    for (int i = 0; i + 1 < count; i++)
                    {
                        float ax = c[i * 2], az = c[i * 2 + 1], bx = c[i * 2 + 2], bz = c[i * 2 + 3];
                        float dx = bx - ax, dz = bz - az, l = (float)Math.Sqrt(dx * dx + dz * dz);
                        if (l < 0.5f) continue;
                        float px = -dz / l, pz = dx / l, ya = Top(i), yb = Top(i + 1);
                        foreach (float s in new[] { -spread, 0f, spread })
                        {
                            const int Parts = 12;
                            float lx = 0f, ly = 0f, lz = 0f;
                            for (int t = 0; t <= Parts; t++)
                            {
                                float f = t / (float)Parts;
                                float x = Lerp(ax, bx, f) + px * s, z = Lerp(az, bz, f) + pz * s, y = Lerp(ya, yb, f) - 4f * f * (1f - f) * l * 0.03f - 0.3f;
                                if (t > 0 && (Inside(x, z, -30f) || Inside(lx, lz, -30f))) Bar(wireMesh, lx, ly, lz, x, y, z, 0.025f, 0.025f, 3, wire);
                                lx = x; ly = y; lz = z;
                            }
                        }
                    }
                    break;
                }
            }
        }

        foreach (var p in points)
        {
            float x = p.x, z = p.z;
            if (!Inside(x, z, 3f)) continue;
            float y = H(x, z);
            switch (p.kind)
            {
                case WorldPointKind.Tower:
                {
                    // A radio mast, or one of the lights round a sports ground (TvMast). It was a hunting tower of 5 m until 2026-12-31
                    if (TvMast.Floodlight(layer, input.centerE + x, input.centerN + z, out float me, out float mn))
                    {
                        float dx = (float)(me - input.centerE) - x, dz = (float)(mn - input.centerN) - z;
                        thingMesh.Add(TvMast.LightShape(), x, y, z, 1f, 1f, 1f, (float)Math.Atan2(dx, dz));
                        world.solids.Add(new TvSolid { x = x, z = z, r = 0.45f });
                        break;
                    }
                    // (the run-yourself world draws its masts itself, as they are seen from far beyond the pieces: RunWorldMasts)
                    if (!chunk) thingMesh.Add(TvMast.Shape(0), x, y, z, 1f, 1f, 1f, TvMast.Yaw(input.centerE + x, input.centerN + z));
                    world.solids.Add(new TvSolid { x = x, z = z, r = TvMast.Solid });
                    break;
                }
                case WorldPointKind.SmallTower:
                {
                    // A hunting stand: four slanting legs, a ladder, and an open seat with a rail round it
                    float top = 2.4f, w = 0.6f, yaw = Rr(0f, 6.283f);
                    float ca = (float)Math.Cos(yaw), sa = (float)Math.Sin(yaw);
                    (float, float) At(float lx, float lz) => (x + lx * ca + lz * sa, z - lx * sa + lz * ca);
                    foreach (float sx in new[] { -1f, 1f })
                        foreach (float sz in new[] { -1f, 1f })
                        {
                            var (fx, fz) = At(sx * w * 1.45f, sz * w * 1.45f);
                            var (tx, tz) = At(sx * w * 0.95f, sz * w * 0.95f);
                            Bar(thingMesh, fx, H(fx, fz) - 0.2f, fz, tx, y + top, tz, 0.07f, 0.06f, 5, wood);
                        }
                    // Cross braces
                    foreach (float sz in new[] { -1f, 1f })
                    {
                        var (ax, az) = At(-w * 1.3f, sz * w * 1.3f);
                        var (bx, bz) = At(w * 1.05f, sz * w * 1.05f);
                        Bar(thingMesh, ax, y + top * 0.25f, az, bx, y + top * 0.8f, bz, 0.035f, 0.035f, 4, wood);
                    }
                    // The ladder up the front
                    foreach (float lx in new[] { -0.22f, 0.22f })
                    {
                        var (fx, fz) = At(lx, w * 1.0f + top * 0.32f);
                        var (tx, tz) = At(lx, w * 1.0f);
                        Bar(thingMesh, fx, H(fx, fz) - 0.1f, fz, tx, y + top + 0.1f, tz, 0.035f, 0.035f, 4, wood);
                    }
                    for (float r = 0.35f; r < top; r += 0.35f)
                    {
                        float f = r / top, lz = w * 1.0f + top * 0.32f * (1f - f);
                        var (ax, az) = At(-0.22f, lz);
                        var (bx, bz) = At(0.22f, lz);
                        Bar(thingMesh, ax, y + r, az, bx, y + r, bz, 0.025f, 0.025f, 3, wood);
                    }
                    var t = new TvShapeBuilder(random);
                    TvColor plank = wood.Shade(1.12f);
                    t.Box(-w - 0.1f, -0.08f, -w - 0.1f, w + 0.1f, 0.04f, w + 0.1f, plank.Shade(0.85f));   // the floor
                    t.Box(-w, 0.5f, -w, w, 0.58f, w, plank);    // the seat rail
                    t.Box(-0.35f, 0.35f, -w + 0.05f, 0.35f, 0.42f, -w + 0.4f, plank);   // the seat
                    foreach (float sx in new[] { -1f, 1f })
                        foreach (float sz in new[] { -1f, 1f })
                            t.Box(sx * w - 0.04f, 0f, sz * w - 0.04f, sx * w + 0.04f, 0.58f, sz * w + 0.04f, plank);
                    thingMesh.Add(t.Done(), x, y + top, z, 1f, 1f, 1f, yaw);
                    world.solids.Add(new TvSolid { x = x, z = z, r = 1.3f });
                    break;
                }
                case WorldPointKind.SmallBuilding:
                {
                    // A small building of the forest (a hut, a shed, a shelter), turned as the map draws it
                    // (2026-11-26, Anders on Fossum: the map's small buildings were missing)
                    float hl = Rr(1.8f, 2.4f), hw = Rr(1.4f, 1.8f);
                    Hut(x, z, hl, hw, -p.angle * 0.0174533f);
                    break;
                }
                case WorldPointKind.SmallRuin:
                {
                    // What is left of a small house: a low square of stones, overgrown
                    var t = new TvShapeBuilder(random);
                    float hl = Rr(1.6f, 2.2f), hw = Rr(1.3f, 1.7f);
                    foreach (float sz in new[] { -1f, 1f })
                        t.Box(-hl, -0.3f, sz * hw - 0.25f, hl, Rr(0.3f, 0.7f), sz * hw + 0.25f, stone);
                    foreach (float sx in new[] { -1f, 1f })
                        t.Box(sx * hl - 0.25f, -0.3f, -hw, sx * hl + 0.25f, Rr(0.3f, 0.7f), hw, stone.Shade(0.9f));
                    thingMesh.Add(t.Done(), x, y, z, 1f, 1f, 1f, Rr(0f, 6.283f));
                    break;
                }
                case WorldPointKind.FodderRack:
                {
                    // A fodder rack: a slatted hay box on two legs under a small pitched roof
                    var t = new TvShapeBuilder(random);
                    foreach (float sx in new[] { -1f, 1f })
                        t.Box(sx * 0.7f - 0.05f, -0.1f, -0.05f, sx * 0.7f + 0.05f, 1.45f, 0.05f, wood);
                    t.Box(-0.7f, 0.55f, -0.3f, 0.7f, 0.65f, 0.3f, wood);
                    for (float sx = -0.6f; sx <= 0.61f; sx += 0.2f)
                        t.Box(sx - 0.02f, 0.65f, -0.32f, sx + 0.02f, 1.15f, 0.32f, wood.Shade(1.1f));
                    t.Box(-0.6f, 0.68f, -0.28f, 0.6f, 0.95f, 0.28f, TvColor.Hex("#a59a5c"));   // hay
                    Roof(t, 0.75f, 0.45f, 1.4f, 1.7f, 0.15f, roof);
                    thingMesh.Add(t.Done(), x, y, z, 1f, 1f, 1f, Rr(0f, 6.283f));
                    world.solids.Add(new TvSolid { x = x, z = z, r = 1f });
                    break;
                }
                case WorldPointKind.BigTree:
                {
                    float sy = Rr(0.95f, 1.15f), yaw = Rr(0f, 6.283f), tint = Rr(0.9f, 1.08f);
                    // (a copy like the other trees where those are, 2026-12-23: a town has many on its lawns, and each was
                    // whole at every distance and gone past the near one)
                    if (chunk && input.treeRecords) AddTree(bigTree, bigTreeFar, x, y - 0.15f, z, 1f, sy, yaw, tint, 0f, 0f);
                    else treeMeshes[Tile(x, z)].Add(bigTree, x, y - 0.15f, z, 1f, sy, 1f, yaw, tint);
                    world.solids.Add(new TvSolid { x = x, z = z, r = 0.75f });
                    world.trees++;
                    break;
                }
                case WorldPointKind.Bush:
                {
                    float s = Rr(0.9f, 1.4f);
                    int kind = random.Value() < 0.5f ? 0 : 1;
                    float sy = s * Rr(0.85f, 1.1f), yaw = Rr(0f, 6.283f), tint = Rr(0.85f, 1.1f);
                    if (world.thingRecords != null) TownThing(TownBush(kind), x, y - 0.1f, z, s, sy, s, yaw);
                    else treeMeshes[Tile(x, z)].Add(bushShapes[kind], x, y - 0.1f, z, s, sy, s, yaw, tint);
                    world.solids.Add(new TvSolid { x = x, z = z, r = 0.8f * s });
                    break;
                }
                case WorldPointKind.Spring: thingMesh.Add(poolShape, x, y + 0.02f, z, 0.7f, 1f, 0.7f, 0f); break;
                case WorldPointKind.Well:
                    Bar(thingMesh, x, y - 0.1f, z, x, y + 0.5f, z, 0.6f, 0.6f, 8, stone);
                    thingMesh.Add(poolShape, x, y + 0.42f, z, 0.55f, 1f, 0.55f, 0f);
                    world.solids.Add(new TvSolid { x = x, z = z, r = 0.7f });
                    break;
                case WorldPointKind.WaterHole: thingMesh.Add(poolShape, x, y + 0.12f, z, 1.5f, 1f, 1.5f, 0f); break;
                case WorldPointKind.Feature:
                case WorldPointKind.ManMade:
                    OddThing(x, y, z);
                    break;
                case WorldPointKind.RootStock:
                {
                    // The root plate of a fallen tree, standing on edge
                    float yaw = Rr(0f, 6.283f);
                    RootPlate(x, y, z, yaw);
                    // The trunk lies away from the plate
                    float tx = (float)Math.Sin(yaw), tz = (float)Math.Cos(yaw);
                    Log(x + tx * 0.3f, y + 0.55f, z + tz * 0.3f, x + tx * 7f, H(x + tx * 7f, z + tz * 7f) + 0.2f, z + tz * 7f, 0.2f, 0.12f);
                    world.AddHurdle(x + tx * 1.2f, z + tz * 1.2f, x + tx * 7f, z + tz * 7f, 0.4f);
                    world.solids.Add(new TvSolid { x = x, z = z, r = 0.9f });
                    break;
                }
            }
        }

        Buildings();
    }

    // ---- Houses: every group of building cells on the map becomes one house with walls, windows and a roof ----

    void Buildings()
    {
        // A piece looks a little past its edge, so a house across the edge is one house, built by the piece its middle is in
        // (a town looks further: its blocks are cut into houses, and each piece must cut a block the same way)
        int reach = chunk ? R + (input.town != null ? 90 : 40) : R;
        double e0 = Math.Floor((input.centerE - reach - layer.minE) / layer.cell), n0 = Math.Floor((input.centerN - reach - layer.minN) / layer.cell);
        int cells = (int)(2 * reach / layer.cell) + 2;
        if (chunk && input.town != null)
        {
            // Every block a house of this piece can belong to, whole (2026-11-24, Anders: a big house was see-through
            // now and then). A block longer than the piece's look was cut into houses differently by each piece that
            // saw a part of it, so the wall a house left to its neighbour was missing where the neighbour, built by
            // another piece, stood elsewhere. The window now holds all of every block that reaches into the piece.
            double i0 = e0, j0 = n0, i1 = e0 + cells, j1 = n0 + cells;
            double pi0 = Math.Floor((input.centerE - R - 2 - layer.minE) / layer.cell), pi1 = Math.Floor((input.centerE + R + 2 - layer.minE) / layer.cell);
            double pj0 = Math.Floor((input.centerN - R - 2 - layer.minN) / layer.cell), pj1 = Math.Floor((input.centerN + R + 2 - layer.minN) / layer.cell);
            foreach (int[] bb in TownBlocks())
            {
                if (bb[2] < pi0 || bb[0] > pi1 || bb[3] < pj0 || bb[1] > pj1) continue;
                i0 = Math.Min(i0, bb[0] - 1); j0 = Math.Min(j0, bb[1] - 1); i1 = Math.Max(i1, bb[2] + 2); j1 = Math.Max(j1, bb[3] + 2);
            }
            e0 = i0;
            n0 = j0;
            cells = (int)Math.Max(i1 - i0, j1 - j0) + 1;
        }
        var isHouse = new bool[cells * cells];
        if (input.town != null) TownLines();
        // A town: no house where the 2D race lets a runner through, except over a passage through a house (a tunnel).
        // Only a sprint map's 2 m grid says that: a forest map's 10 m cells let a runner through most houses of its
        // built-up areas, and those were left out (2027-01-01: on Delsjön 400 of 5500 houses were flat ground in 3D)
        bool Open(float x, float z) => input.passable != null && input.passable.sprint && input.passable.NoHouse(input.centerE + x, input.centerN + z)
                                       && !(input.town != null && TownLineDist(x, z, 2) < 1.8f);
        float CellX(int i) => (float)(layer.minE + (e0 + i + 0.5) * layer.cell - input.centerE);
        float CellZ(int j) => (float)(layer.minN + (n0 + j + 0.5) * layer.cell - input.centerN);
        // The map's own house outlines, where it has them (2026-12-16, Anders on Oslo: houses grew into the narrow
        // lanes between them, and two houses stood inside each other): each house cell belongs to the house it lies in,
        // a cell in a lane between two houses is no house, and two houses with a lane between them are never one block
        TvMapHouses mapHouses = MapHouses();
        var label = mapHouses != null ? new int[cells * cells] : null;
        for (int j = 0; j < cells; j++)
            for (int i = 0; i < cells; i++)
            {
                int k = j * cells + i;
                bool building = Base(layer.At(input.centerE + CellX(i), input.centerN + CellZ(j))) == WorldCell.Building;
                // A forest map's built-up areas get the towns' houses, in a round of their own (InSuburb)
                if (building && input.suburbs != null)
                {
                    int whose = mapHouses != null ? mapHouses.Label(input.centerE + CellX(i), input.centerN + CellZ(j), layer.cell * 0.75f) : -1;
                    if ((whose >= 0 ? TownBuilt(mapHouses, whose) : input.suburbs.Has(input.centerE + CellX(i), input.centerN + CellZ(j))) != suburbPass) building = false;
                }
                // A house there whose cells are something else: out of bounds or thick green drawn over it (Kjesberget, a hall
                // of 400 m2). The cottages stand on the outline alone, and so must a house of its own shape
                if (!building && suburbPass && mapHouses != null)
                {
                    int whose = mapHouses.At(input.centerE + CellX(i), input.centerN + CellZ(j));
                    building = whose >= 0 && TownBuilt(mapHouses, whose);
                }
                // A tunnel through a house that the map draws over the house as its own area (2026-12-17, Anders on the
                // ML test map: grey and white stripes over a tunnel, inside the house's outline, are still the house,
                // with the tunnel under it; the street was on top, and runners ran over it): the house over the passage
                if (!building && input.town != null && mapHouses != null
                    && mapHouses.At(input.centerE + CellX(i), input.centerN + CellZ(j)) >= 0 && UnderTunnelLine(CellX(i), CellZ(j)))
                    building = true;
                isHouse[k] = building
                             && (chunk || Inside(CellX(i), CellZ(j), 2f))
                             && !Open(CellX(i), CellZ(j));
                if (label == null) continue;
                label[k] = -1;
                if (!isHouse[k]) continue;
                double e = input.centerE + CellX(i), n = input.centerN + CellZ(j);
                // A cell whose middle is in a lane: the houses on either side stand on their own outlines, the lane open
                if (input.town != null && mapHouses.InLane(e, n, layer.cell * 0.9f) && !(TownLineDist(CellX(i), CellZ(j), 2) < 1.8f)) { isHouse[k] = false; continue; }
                // A cell whose middle is outside every house, with a fence, wall or hedge close by: the gap between the
                // house and the fence (2026-12-17, Anders at Tranås: a clear 1.5 m way between a fence and a house could
                // only be run with a shoulder on the fence; the house's 2 m cell built its wall a metre into the gap)
                if (input.town != null && mapHouses.At(e, n) < 0 && BlockingLineNear(CellX(i), CellZ(j), layer.cell * 0.9f)
                    && !(TownLineDist(CellX(i), CellZ(j), 2) < 1.8f)) { isHouse[k] = false; continue; }
                label[k] = mapHouses.Label(e, n, layer.cell * 0.75f);
                // A forest map builds a house to the shape of each building it draws as an area (ForestHouses): its
                // cells build no second house inside it (two houses inside each other)
                if (input.town == null && mapHouses.ForestBuilt(label[k], 25f)) isHouse[k] = false;
            }
        loneCells.Clear();
        mapBuilt.Clear();
        if (input.town != null && mapHouses != null) LoneHouses(mapHouses, isHouse, label, cells, e0, n0);
        // Two cells of different houses join only where the houses meet (a terraced row), not across a lane
        bool Joins(int a, int b)
        {
            if (label == null) return true;
            int la = label[a], lb = label[b];
            if (la == lb || la < 0 || lb < 0) return true;
            double e = input.centerE + (CellX(a % cells) + CellX(b % cells)) * 0.5, n = input.centerN + (CellZ(a / cells) + CellZ(b / cells)) * 0.5;
            return mapHouses.Touching(la, lb, e, n);
        }

        var seen = new bool[cells * cells];
        var group = new List<int>();
        var todo = new Stack<int>();
        for (int start = 0; start < isHouse.Length; start++)
        {
            if (!isHouse[start] || seen[start]) continue;
            group.Clear();
            todo.Push(start);
            seen[start] = true;
            while (todo.Count > 0)
            {
                int k = todo.Pop();
                group.Add(k);
                int ci = k % cells, cj = k / cells;
                for (int d = 0; d < 4; d++)
                {
                    int ni = ci + (d == 0 ? 1 : d == 1 ? -1 : 0), nj = cj + (d == 2 ? 1 : d == 3 ? -1 : 0);
                    if (ni < 0 || nj < 0 || ni >= cells || nj >= cells) continue;
                    int nk = nj * cells + ni;
                    if (isHouse[nk] && !seen[nk] && Joins(k, nk)) { seen[nk] = true; todo.Push(nk); }
                }
            }
            if (chunk && input.town == null)
            {
                float mx = 0f, mz = 0f;
                foreach (int k in group) { mx += CellX(k % cells); mz += CellZ(k / cells); }
                if (!BuiltHere(mx / group.Count, mz / group.Count)) continue;
            }
            if (input.town != null) TownBlock(group, cells, CellX, CellZ, e0, n0);
            else House(group, cells, CellX, CellZ);
        }
    }

    // The town's blocks of joined house cells (as Buildings joins them), each as its cells' box: min col, min row,
    // max col, max row of the world layer. Worked out once for the whole map.
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<TvTown, Tuple<TvPassable, List<int[]>>> blockBoxes =
        new System.Runtime.CompilerServices.ConditionalWeakTable<TvTown, Tuple<TvPassable, List<int[]>>>();

    List<int[]> TownBlocks()
    {
        TvTown town = input.town;
        lock (blockBoxes)
        {
            if (blockBoxes.TryGetValue(town, out var known) && known.Item1 == input.passable) return known.Item2;
        }
        int C = layer.cols, Rw = layer.rows;
        var house = new bool[C * Rw];
        for (int j = 0; j < Rw; j++)
            for (int i = 0; i < C; i++)
            {
                double e = layer.minE + (i + 0.5) * layer.cell, n = layer.minN + (j + 0.5) * layer.cell;
                if ((layer.At(e, n) & WorldCell.BaseMask) != WorldCell.Building) continue;
                if (input.passable != null && input.passable.sprint && input.passable.NoHouse(e, n) && !NearTunnel(town, e, n, 1.8)) continue;
                house[j * C + i] = true;
            }
        var boxes = new List<int[]>();
        var seen = new bool[C * Rw];
        var todo = new Stack<int>();
        for (int s = 0; s < house.Length; s++)
        {
            if (!house[s] || seen[s]) continue;
            int[] bb = { s % C, s / C, s % C, s / C };
            seen[s] = true;
            todo.Push(s);
            while (todo.Count > 0)
            {
                int k = todo.Pop(), ci = k % C, cj = k / C;
                bb[0] = Math.Min(bb[0], ci); bb[1] = Math.Min(bb[1], cj); bb[2] = Math.Max(bb[2], ci); bb[3] = Math.Max(bb[3], cj);
                for (int d = 0; d < 4; d++)
                {
                    int ni = ci + (d == 0 ? 1 : d == 1 ? -1 : 0), nj = cj + (d == 2 ? 1 : d == 3 ? -1 : 0);
                    if (ni < 0 || nj < 0 || ni >= C || nj >= Rw) continue;
                    int nk = nj * C + ni;
                    if (house[nk] && !seen[nk]) { seen[nk] = true; todo.Push(nk); }
                }
            }
            boxes.Add(bb);
        }
        lock (blockBoxes)
        {
            blockBoxes.Remove(town);
            blockBoxes.Add(town, Tuple.Create(input.passable, boxes));
        }
        return boxes;
    }

    static bool NearTunnel(TvTown town, double e, double n, double reach)
    {
        foreach (float[] c in town.tunnels)
            for (int q = 0; q + 3 < c.Length; q += 2)
            {
                double sx = c[q + 2] - c[q], sz = c[q + 3] - c[q + 1], l2 = sx * sx + sz * sz;
                double t = l2 < 1e-6 ? 0 : Math.Max(0, Math.Min(1, ((e - c[q]) * sx + (n - c[q + 1]) * sz) / l2));
                double dx = c[q] + sx * t - e, dz = c[q + 1] + sz * t - n;
                if (dx * dx + dz * dz < reach * reach) return true;
            }
        return false;
    }

    // A pitched roof along x: two thick slabs meeting at the ridge, reaching out over the walls by over
    // A red forest house: plank walls on a stone plinth, a door and a window, white corners, a pitched roof. hl, hw: half
    // its length and width; yaw: which way its length goes. Solid: the runner keeps off its walls.
    // (drawn by TvForestHouses.Cottage)
    void Hut(float x, float z, float hl, float hw, float yaw)
    {
        float cos = (float)Math.Cos(yaw), sin = (float)Math.Sin(yaw);
        // The corners as the mesh puts them (TvMesh.Add: x' = x cos + z sin, z' = -x sin + z cos)
        float CornerX(float lx, float lz) => x + lx * cos + lz * sin;
        float CornerZ(float lx, float lz) => z - lx * sin + lz * cos;
        // Standing level on the highest corner, the plinth down to the lowest
        float hi = float.MinValue, lo = float.MaxValue;
        foreach (float sx in new[] { -1f, 0f, 1f })
            foreach (float sz in new[] { -1f, 0f, 1f })
            {
                float h = StandH(CornerX(sx * hl, sz * hw), CornerZ(sx * hl, sz * hw));
                hi = Math.Max(hi, h);
                lo = Math.Min(lo, h);
            }
        float y = hi + 0.05f, foot = lo - y - 0.3f;
        // A bigger house stands taller
        Cottage(x, z, cos, -sin, hl, hw, y, foot + y, hw > 3f ? 2.8f : 2.25f, 0f);
        // The walls (the runner keeps its reach from them), and a solid in the middle for the people and the trees
        float ax = CornerX(-hl, -hw), az = CornerZ(-hl, -hw), bx = CornerX(hl, -hw), bz = CornerZ(hl, -hw);
        float cx = CornerX(hl, hw), cz = CornerZ(hl, hw), dx = CornerX(-hl, hw), dz = CornerZ(-hl, hw);
        world.AddWall(ax, az, bx, bz);
        world.AddWall(bx, bz, cx, cz);
        world.AddWall(cx, cz, dx, dz);
        world.AddWall(dx, dz, ax, az);
        world.solids.Add(new TvSolid { x = x, z = z, r = Math.Min(hl, hw) + 0.3f });
    }

    // The buildings a forest map draws as areas (2026-11-26, Anders on Fossum: of two buildings beside each other
    // only the one drawn as a point stood in 3D): a house to the shape of each, the smallest rectangle round its
    // outline. Built by the piece its middle is in.
    // (TvMapHouses.OwnShape for the area itself)
    bool OwnShape(WorldArea a)
    {
        TvMapHouses mh = MapHouses();
        if (mh == null) return false;
        for (int r = 0; r < mh.Count; r++) if (ReferenceEquals(mh.Outline(r), a.xy)) return mh.OwnShape(r);
        return false;
    }

    void ForestHouses()
    {
        if (input.town != null || layer.areas == null) return;
        foreach (WorldArea a in layer.areas)
        {
            if (a.kind != WorldAreaKind.House || a.hole || a.xy == null || a.xy.Length < 6) continue;
            float cxE = (a.minE + a.maxE) * 0.5f, cxN = (a.minN + a.maxN) * 0.5f;
            if (Math.Abs(cxE - input.centerE) > R + 60f || Math.Abs(cxN - input.centerN) > R + 60f) continue;
            if (input.suburbs != null && (input.suburbs.Has(cxE, cxN) || OwnShape(a))) continue;     // a town's house there (InSuburb)
            float[] xy = a.xy;
            int n = xy.Length / 2;
            // The smallest rectangle round the outline: one of its sides lies along a side of the outline
            float best = float.MaxValue, ux = 1f, uz = 0f, u0 = 0f, u1 = 0f, v0 = 0f, v1 = 0f;
            for (int i = 0; i < n; i++)
            {
                int j = (i + 1) % n;
                float ex = xy[j * 2] - xy[i * 2], ez = xy[j * 2 + 1] - xy[i * 2 + 1], l = (float)Math.Sqrt(ex * ex + ez * ez);
                if (l < 0.2f) continue;
                ex /= l; ez /= l;
                float lu = float.MaxValue, hu = float.MinValue, lv = float.MaxValue, hv = float.MinValue;
                for (int k = 0; k < n; k++)
                {
                    float px = xy[k * 2] - cxE, pz = xy[k * 2 + 1] - cxN;
                    float pu = px * ex + pz * ez, pv = -px * ez + pz * ex;
                    lu = Math.Min(lu, pu); hu = Math.Max(hu, pu);
                    lv = Math.Min(lv, pv); hv = Math.Max(hv, pv);
                }
                float area = (hu - lu) * (hv - lv);
                if (area < best - 1e-3f) { best = area; ux = ex; uz = ez; u0 = lu; u1 = hu; v0 = lv; v1 = hv; }
            }
            if (best == float.MaxValue) continue;
            float mu = (u0 + u1) * 0.5f, mv = (v0 + v1) * 0.5f;
            float x = (float)(cxE + mu * ux - mv * uz - input.centerE), z = (float)(cxN + mu * uz + mv * ux - input.centerN);
            if (!BuiltHere(x, z)) continue;
            float hl = Math.Max(0.7f, (u1 - u0) * 0.5f), hw = Math.Max(0.7f, (v1 - v0) * 0.5f);
            // The length along the longer side
            if (hw > hl) { float s = hl; hl = hw; hw = s; float ox2 = ux; ux = -uz; uz = ox2; }
            // Very big buildings stay as the map has them (blocked paving): a forest map's barns and halls are rare
            if (hl > 25f) continue;
            Reseed(x, z, 97);
            Hut(x, z, hl, hw, (float)Math.Atan2(-uz, ux));
        }
    }

    static void Roof(TvShapeBuilder b, float hl, float hw, float eaves, float ridge, float over, TvColor color)
    {
        float pitch = (ridge - eaves) / Math.Max(0.01f, hw);
        foreach (float side in new[] { -1f, 1f })
        {
            float x0 = -hl - over, x1 = hl + over, ze = side * (hw + over), yr = ridge + 0.05f, ye = eaves - over * pitch;
            const float T = 0.14f;
            float[] q =
            {
                x0, ye, ze, x1, ye, ze, x1, yr, 0f, x0, yr, 0f,
                x0, ye + T, ze, x1, ye + T, ze, x1, yr + T, 0f, x0, yr + T, 0f
            };
            float mx = 0f, my = 0f, mz = 0f;
            for (int i = 0; i < 24; i += 3) { mx += q[i]; my += q[i + 1]; mz += q[i + 2]; }
            mx /= 8f; my /= 8f; mz /= 8f;
            void F(int a, int c, int e, int d)
            {
                b.Triangle(q[a * 3], q[a * 3 + 1], q[a * 3 + 2], q[c * 3], q[c * 3 + 1], q[c * 3 + 2], q[e * 3], q[e * 3 + 1], q[e * 3 + 2], mx, my, mz, color);
                b.Triangle(q[a * 3], q[a * 3 + 1], q[a * 3 + 2], q[e * 3], q[e * 3 + 1], q[e * 3 + 2], q[d * 3], q[d * 3 + 1], q[d * 3 + 2], mx, my, mz, color);
            }
            F(4, 5, 6, 7); F(0, 1, 2, 3); F(0, 1, 5, 4); F(2, 3, 7, 6); F(0, 3, 7, 4); F(1, 2, 6, 5);
        }
    }

    void House(List<int> group, int cells, Func<int, float> cellX, Func<int, float> cellZ)
    {
        float c = layer.cell;
        // Which way the house lies: the long axis of its cells
        float mx = 0f, mz = 0f;
        foreach (int k in group) { mx += cellX(k % cells); mz += cellZ(k / cells); }
        mx /= group.Count; mz /= group.Count;
        float sxx = 0f, szz = 0f, sxz = 0f;
        foreach (int k in group)
        {
            float dx = cellX(k % cells) - mx, dz = cellZ(k / cells) - mz;
            sxx += dx * dx; szz += dz * dz; sxz += dx * dz;
        }
        float angle = 0.5f * (float)Math.Atan2(2f * sxz, sxx - szz);
        // A house drawn as a square of cells lies along the grid
        if (Math.Abs(sxx - szz) < 0.15f * (sxx + szz) && Math.Abs(sxz) < 0.15f * (sxx + szz)) angle = 0f;
        float ux = (float)Math.Cos(angle), uz = (float)Math.Sin(angle);
        float u0 = float.MaxValue, u1 = float.MinValue, v0 = float.MaxValue, v1 = float.MinValue;
        foreach (int k in group)
        {
            float dx = cellX(k % cells) - mx, dz = cellZ(k / cells) - mz;
            float u = dx * ux + dz * uz, v = -dx * uz + dz * ux;
            float half = c * 0.5f * (Math.Abs(ux) + Math.Abs(uz));
            u0 = Math.Min(u0, u - half); u1 = Math.Max(u1, u + half);
            v0 = Math.Min(v0, v - half); v1 = Math.Max(v1, v + half);
        }
        // Cells round a slanted outline stick out a little: pull the rectangle in to the area the cells cover
        float area = group.Count * c * c, len = u1 - u0, wid = v1 - v0;
        float fill = area / Math.Max(1f, len * wid);
        if (fill < 0.92f)
        {
            float shrink = (float)Math.Sqrt(Math.Max(0.55f, fill));
            float cu = (u0 + u1) / 2f, cv = (v0 + v1) / 2f;
            len *= shrink; wid *= shrink;
            u0 = cu - len / 2f; u1 = cu + len / 2f; v0 = cv - wid / 2f; v1 = cv + wid / 2f;
        }
        float cx = mx + ux * (u0 + u1) / 2f - uz * (v0 + v1) / 2f, cz = mz + uz * (u0 + u1) / 2f + ux * (v0 + v1) / 2f;
        len = Math.Max(len, 3f); wid = Math.Max(wid, 2.6f);
        foreach (int k in group) world.solids.Add(new TvSolid { x = cellX(k % cells), z = cellZ(k / cells), r = c * 0.75f });

        // A shape that is far from a rectangle (an L, a farm with wings) keeps its cells, with one roof each
        if (fill < 0.55f)
        {
            TvColor w = TvColor.Hex("#8f3426"), r = TvColor.Hex("#3a3634");
            foreach (int k in group)
            {
                float x = cellX(k % cells), z = cellZ(k / cells), y = StandH(x, z);
                thingMesh.Add(Box(c + 0.02f, 3.2f, c + 0.02f, w), x, y - 0.6f, z, 1f, 1f, 1f, 0f);
                thingMesh.Add(Box(c + 0.3f, 0.22f, c + 0.3f, r), x, y + 2.6f, z, 1f, 1f, 1f, 0f);
            }
            return;
        }

        float big = len * wid;
        bool shed = big > 260f || len > 24f;
        float hl = len / 2f, hw = wid / 2f;
        float lowest = float.MaxValue, highest = float.MinValue;
        foreach (float su in new[] { -1f, 0f, 1f })
            foreach (float sv in new[] { -1f, 0f, 1f })
            {
                float x = cx + ux * su * hl - uz * sv * hw, z = cz + uz * su * hl + ux * sv * hw, y = StandH(x, z);
                lowest = Math.Min(lowest, y); highest = Math.Max(highest, y);
            }
        // The plinth takes up the slope
        Cottage(cx, cz, ux, uz, hl, hw, highest + 0.1f, lowest - 0.25f, shed ? 4.2f : 2.6f, shed ? 0.35f : 0f);
    }

    // ---- The control: a stand with the punching unit on top and the flag under it ----

    void ControlFlag()
    {
        // The control point is the feature itself (a stone, a knoll top); the flag stands beside it, clear of the stone
        float fx = 0f, fz = 0f;
        for (int pass = 0; pass < 3; pass++)
        {
            foreach (TvSolid s in world.solids)
            {
                float dx = fx - s.x, dz = fz - s.z, d = (float)Math.Sqrt(dx * dx + dz * dz), need = s.r + 0.45f;
                if (d >= need) continue;
                if (d < 0.05f) { dx = 0.6f; dz = -0.8f; d = 1f; }
                fx = s.x + dx / d * need;
                fz = s.z + dz / d * need;
            }
        }
        if (!input.start) SeenFlag(ref fx, ref fz);
        float y = H(fx, fz);
        world.flagX = fx;
        world.flagZ = fz;
        world.unitX = fx;
        world.unitY = y + 1.02f;
        world.unitZ = fz;
        world.hasUnit = !input.start;
        if (input.start) return;

        thingMesh.Add(FlagShape(random), fx, y, fz, 1f, 1f, 1f, Rr(0f, 6.283f));
    }

    // ---- The TV camera's spot: the direction with the fewest stones and walls between it and the control ----

    void CameraSpot()
    {
        float bestScore = float.MaxValue, bx = 9f, bz = -9f;
        float y0 = H(world.flagX, world.flagZ);
        bool wish = input.camDirX != 0f || input.camDirZ != 0f;
        // At the start the camera may stand further off, up on a rise or a stone, looking down the first leg
        bool start = input.start && (input.legDirX != 0f || input.legDirZ != 0f);
        int rings = start ? 3 : 2;
        for (int k = 0; k < 24 * rings; k++)
        {
            float a = (k / rings) / 24f * 6.2831853f, dx = (float)Math.Cos(a), dz = (float)Math.Sin(a);
            float far = start ? 10f + 4f * (k % rings) : k % 2 == 0 ? 10f : 13f;
            float x = world.flagX + dx * far, z = world.flagZ + dz * far;
            float score = far > 10f ? 0.5f : 0f;
            // The side the course asks for: where the runners come in and go out in front of the camera
            if (wish) score += (1f - (dx * input.camDirX + dz * input.camDirZ)) * 14f;
            foreach (TvSolid s in world.solids)
            {
                float d = DistSeg(s.x, s.z, world.flagX, world.flagZ, x, z, out _, out _);
                if (d < s.r + 0.6f) score += 10f;
            }
            // A spot a little above the control sees it best; a spot in a hollow or on water does not
            float dy = H(x, z) - y0;
            if (start)
            {
                // The higher the better, and a clear view 40 m down the first leg
                score -= Math.Min(dy, 3f) * 1.5f;
                float tx = world.flagX + input.legDirX * 40f, tz = world.flagZ + input.legDirZ * 40f;
                foreach (TvSolid s in world.solids)
                    if (DistSeg(s.x, s.z, x, z, tx, tz, out _, out _) < s.r + 0.8f) score += 1.5f;
                // Ground in the way: the line of sight dips under a hill
                for (float f = 0.2f; f < 1f; f += 0.2f)
                {
                    float sx = Lerp(x, tx, f), sz = Lerp(z, tz, f), sight = Lerp(H(x, z) + 1.6f, H(tx, tz) + 1f, f);
                    if (H(sx, sz) > sight) score += 4f;
                }
                // A stone or a knoll right there to stand on
                foreach (var p in points)
                    if ((p.kind == WorldPointKind.Boulder || p.kind == WorldPointKind.LargeBoulder || p.kind == WorldPointKind.Knoll)
                        && (p.x - x) * (p.x - x) + (p.z - z) * (p.z - z) < 9f) { score -= 3f; break; }
            }
            else score += Math.Abs(dy - 1f) * 2f;
            int kind = Base(CellAt(x, z));
            if (kind == WorldCell.Water || kind == WorldCell.Building) score += 50f;
            if (ClearAt(x, z) < 0.5f) score += 2f;
            // The sun stands in the south-east (TvWorldView); a camera on that side has the light behind it
            score += (dx * 0.55f - dz * 0.5f) > 0f ? 0f : 1.5f;
            if (score < bestScore)
            {
                bestScore = score;
                bx = x;
                bz = z;
            }
        }
        world.camX = bx;
        world.camZ = bz;
    }

    // ---- Trees: the kind follows the terrain look, how dense they stand follows the map ----

    int Tile(float x, float z)
    {
        if (chunk) return 0;   // a run-yourself piece is one tile
        int i = Math.Max(0, Math.Min(TreeTiles - 1, (int)((x + R) / (2f * R) * TreeTiles)));
        int j = Math.Max(0, Math.Min(TreeTiles - 1, (int)((z + R) / (2f * R) * TreeTiles)));
        return j * TreeTiles + i;
    }

    bool Blocked(float x, float z, float gap)
    {
        if (!chunk && x * x + z * z < 9f) return true;                        // the control stands free
        float dx = x - world.flagX, dz = z - world.flagZ;
        if (dx * dx + dz * dz < 6f) return true;
        // Nothing between the TV camera and the control
        if (DistSeg(x, z, world.camX, world.camZ, world.flagX, world.flagZ, out _, out _) < 1.8f) return true;
        dx = x - world.camX;
        dz = z - world.camZ;
        if (dx * dx + dz * dz < 12f) return true;
        if (ClearAt(x, z) < gap || OnCourseBridge(x, z)) return true;
        foreach (TvSolid s in world.solids)
        {
            float sx = x - s.x, sz = z - s.z, r = s.r + 0.8f;
            if (sx * sx + sz * sz < r * r) return true;
        }
        return false;
    }

    enum Tree { Pine, Pine2, Spruce, Birch, Beech }

    Tree ForestTree()
    {
        float r = random.Value();
        switch (look.forest)
        {
            case TerrainLook.Pine: return r < 0.55f ? Tree.Pine : r < 0.95f ? Tree.Pine2 : Tree.Birch;
            case TerrainLook.Spruce: return r < 0.8f ? Tree.Spruce : r < 0.9f ? Tree.Pine : Tree.Birch;
            case TerrainLook.Birch: return r < 0.8f ? Tree.Birch : r < 0.9f ? Tree.Pine2 : Tree.Spruce;
            case TerrainLook.Beech: return r < 0.75f ? Tree.Beech : r < 0.87f ? Tree.Birch : Tree.Spruce;
            default: return r < 0.48f ? Tree.Pine : r < 0.74f ? Tree.Pine2 : r < 0.93f ? Tree.Spruce : Tree.Birch;
        }
    }

    // The young, dense forest of the green areas
    Tree ThicketTree(bool dense)
    {
        bool leafy = look.forest == TerrainLook.Birch || look.forest == TerrainLook.Beech;
        if (leafy) return random.Value() < 0.8f ? Tree.Birch : Tree.Spruce;
        if (look.forest == TerrainLook.Pine && !dense) return random.Value() < 0.6f ? Tree.Pine2 : Tree.Birch;
        return dense || random.Value() < 0.8f ? Tree.Spruce : Tree.Birch;
    }

    // A paved corner of the ground (asphalt, paving, a road drawn as a line) within reach of the point
    bool PavedNear(float x, float z, float reach)
    {
        if (pavedCorner == null) return false;
        int i0 = Math.Max(0, (int)Math.Floor(x - reach + R)), i1 = Math.Min(N - 1, (int)Math.Ceiling(x + reach + R));
        int j0 = Math.Max(0, (int)Math.Floor(z - reach + R)), j1 = Math.Min(N - 1, (int)Math.Ceiling(z + reach + R));
        float r2 = reach * reach;
        for (int j = j0; j <= j1; j++)
        {
            for (int i = i0; i <= i1; i++)
            {
                if (!pavedCorner[j * N + i]) continue;
                float dx = i - R - x, dz = j - R - z;
                if (dx * dx + dz * dz <= r2) return true;
            }
        }
        return false;
    }

    void Trees()
    {
        const float Step = 2.2f;
        bool beech = look.forest == TerrainLook.Beech;
        // Bare ground carries fewer trees
        float thin = look.ground == TerrainLook.Stone ? 0.55f : look.ground == TerrainLook.Sand || look.ground == TerrainLook.Lichen ? 0.8f : 1f;
        // A run-yourself piece: the squares of the steps lie the same way on the whole map, a square belongs to the
        // piece its corner is in, and each square draws its own numbers, so a tree is the same in every build
        float first = -R + 3f, last = R - 3f;
        float firstX = first, firstZ = first;
        if (chunk)
        {
            firstX = FirstCell(ox, Step);
            firstZ = FirstCell(oz, Step);
            last = R - CellEdge;
        }
        for (float gz = firstZ; gz < last; gz += Step)
        {
            for (float gx = firstX; gx < last; gx += Step)
            {
                if (chunk) Reseed(gx + Step * 0.5f, gz + Step * 0.5f, 17);
                float x = gx + Rr(0f, Step), z = gz + Rr(0f, Step);
                byte cell = CellAt(x, z);
                int kind = Base(cell);
                bool marsh = (cell & WorldCell.Marsh) != 0;
                float clump = TvRandom.Patches((x + ox) * 0.05f + 7f, (z + oz) * 0.05f + 3f), p, s;
                Tree tree;
                switch (kind)
                {
                    case WorldCell.Forest:
                        p = (input.town == null ? 0.23f : 0.2f) * (0.55f + clump) * thin;
                        tree = ForestTree();
                        s = Rr(0.8f, 1.22f);
                        if (tree == Tree.Beech) p *= 0.5f;
                        if (marsh)
                        {
                            p *= 0.45f;
                            tree = random.Value() < 0.7f ? Tree.Pine2 : Tree.Birch;
                            s = Rr(0.3f, 0.55f);
                        }
                        break;
                    case WorldCell.LightGreen: p = 0.42f; tree = ThicketTree(false); s = Rr(0.28f, 0.62f); break;
                    case WorldCell.Green: p = 0.8f; tree = ThicketTree(true); s = Rr(0.2f, 0.45f); break;
                    case WorldCell.DarkGreen: case WorldCell.Impassable: p = 0.95f; tree = ThicketTree(true); s = Rr(0.18f, 0.4f); break;
                    case WorldCell.OpenTrees:
                    case WorldCell.RoughOpenTrees:
                        p = 0.035f;
                        tree = beech ? Tree.Birch : random.Value() < 0.5f ? Tree.Birch : Tree.Pine2;
                        s = Rr(0.4f, 0.75f);
                        break;
                    case WorldCell.Open:
                        p = 0.004f;
                        tree = random.Value() < 0.5f ? Tree.Birch : Tree.Pine2;
                        s = Rr(0.35f, 0.7f);
                        break;
                    case WorldCell.RoughOpen:
                    {
                        // A clear-cut: a few full-grown trees left standing for the birds (2026-11-25, Anders' photos),
                        // tall thin pines, spruces and birches, often two or three together
                        p = 0.01f * (0.3f + 1.7f * clump);
                        float r = random.Value();
                        tree = r < 0.45f ? Tree.Pine : r < 0.7f ? Tree.Spruce : Tree.Birch;
                        s = Rr(0.85f, 1.15f);
                        break;
                    }
                    case WorldCell.Plot: p = 0.012f; tree = Tree.Birch; s = Rr(0.5f, 0.9f); break;
                    case WorldCell.BareRock: p = 0.012f; tree = Tree.Pine2; s = Rr(0.3f, 0.5f); break;
                    default: continue;
                }
                // Young spruces and pines coming up between the old trees (Anders' photos of pine forest)
                if (kind == WorldCell.Forest && !marsh && input.town == null && youngSpruce != null && random.Value() < 0.05f)
                {
                    float yx = x + Rr(-0.8f, 0.8f), yz = z + Rr(-0.8f, 0.8f);
                    if (!Blocked(yx, yz, 0.6f) && !PavedNear(yx, yz, 0.8f) && (townLines == null || townLines.Count == 0 || !BridgeWater(yx, yz)))
                    {
                        float yh = Rr(0.6f, 2.8f) / 2.5f;
                        float ya = Rr(0f, 6.283f), yt = Rr(0.8f, 1.1f), yl = Rr(-0.04f, 0.04f), yk = Rr(-0.04f, 0.04f);
                        if (chunk && input.treeRecords && flora != null)
                        {
                            // (a copy like the other trees, cheaper with distance: 18 m high in its own metres)
                            int which = (int)(random.Value() * flora.spruceSmall.Length) % flora.spruceSmall.Length;
                            float ys = yh * 2.5f / 18f;
                            foreach (float v in new[] { TreeIndex(flora.spruceSmall[which], true), TreeIndex(flora.spruceSmallFar[which], false), yx, H(yx, yz) - 0.05f, yz, ys, ys, ya, yt, yl, yk })
                                world.treeRecords.Add(v);
                        }
                        else (chunk ? thicketMesh : treeMeshes[Tile(yx, yz)]).Add(youngSpruce[(int)(random.Value() * youngSpruce.Length) % youngSpruce.Length],
                            yx, H(yx, yz) - 0.05f, yz, yh, yh, yh, ya, yt, yl, yk);
                        world.trees++;
                    }
                }
                if (random.Value() > p || Blocked(x, z, 1.3f)) continue;
                // Not out in a marsh's open water, only along it
                if (marsh && PoolLevel(x, z, true, 0f) > -0.03f) continue;
                // Never on asphalt or paving as the ground is drawn (2026-12-17, Anders: trees grew on an asphalt path)
                if (PavedNear(x, z, 1.2f)) continue;
                // A town: no crown in a house, a canopy, a bridge or a street thing (the crown reaches about 2 m)
                if (input.town != null && (TownKeepOut(x, z, 1.2f + 1.6f * s) || !Free(x, z, 1.2f + 1.4f * s))) continue;
                // A forest map: not on its footbridges, nor in the water round one (TvBridges)
                if (townLines != null && townLines.Count > 0 && (BridgeWater(x, z) || (input.town == null && TownLineDist(x, z, 1) < 2.5f))) continue;

                bool near = chunk || x * x + z * z < 70f * 70f;
                float pickAt = random.Value();
                // The trees that stand small (green areas, marshes, pastures) are half-grown ones, not shrunken old trees
                TvShape[] nearSet, farSet;
                float trunk;
                bool small = s < 0.62f && flora != null;
                switch (tree)
                {
                    case Tree.Pine: nearSet = pineNear; farSet = pineFar; trunk = 0.3f; break;
                    case Tree.Pine2: nearSet = small ? flora.pineSmall : pine2Near; farSet = small ? flora.pineSmallFar : pine2Far; trunk = 0.28f; break;
                    case Tree.Spruce: nearSet = small ? flora.spruceSmall : spruceShape; farSet = small ? flora.spruceSmallFar : spruceFar; trunk = 0.45f; break;   // the low branches are in the way too
                    case Tree.Birch: nearSet = small ? flora.birchSmall : birchNear; farSet = small ? flora.birchSmallFar : birchFar; trunk = 0.22f; break;
                    default: nearSet = beechNear; farSet = beechFar; trunk = 0.42f; break;
                }
                TvShape Pick(TvShape[] set) => set == null ? null : set[Math.Min(set.Length - 1, (int)(pickAt * set.Length))];
                TvShape far = Pick(farSet), shape = near ? Pick(nearSet) : far;
                float y = H(x, z) - 0.15f, sy = s * Rr(0.9f, 1.12f), yaw = Rr(0f, 6.283f), tint = Rr(0.82f, 1.12f), tx = Rr(-0.03f, 0.03f), tz = Rr(-0.03f, 0.03f);
                // Every third tree of a forest has been outgrown by the others: as high, but slender, with a narrow crown
                // (2026-12-30, Anders' photos: many thin trunks between the thick ones). They take less room to run past too
                if (kind == WorldCell.Forest && !marsh && input.town == null && random.Value() < 0.34f)
                {
                    float slim = Rr(0.55f, 0.75f);
                    s *= slim;
                    trunk *= slim;
                }
                if (chunk && input.treeRecords)
                {
                    AddTree(shape, far, x, y, z, s, sy, yaw, tint, tx, tz);
                }
                else
                {
                    if (!(chunk && input.skipNearTrees)) treeMeshes[Tile(x, z)].Add(shape, x, y, z, s, sy, s, yaw, tint, tx, tz);
                    // A piece of the run-yourself world: the same tree, cheaper, for when it is far from the runner
                    if (chunk) treeFarMesh.Add(far, x, y, z, s, sy, s, yaw, tint, tx, tz);
                }
                world.trees++;
                world.solids.Add(new TvSolid { x = x, z = z, r = Math.Max(0.18f, trunk * (0.5f + s * 0.5f)) });
            }
        }

        if (!chunk) Thickets();
    }

    // A tree as a copy (RunTrees)
    void AddTree(TvShape shape, TvShape far, float x, float y, float z, float s, float sy, float yaw, float tint, float tx, float tz)
    {
        List<float> rec = world.treeRecords;
        rec.Add(TreeIndex(shape, true)); rec.Add(TreeIndex(far, false));
        rec.Add(x); rec.Add(y); rec.Add(z);
        rec.Add(s); rec.Add(sy); rec.Add(yaw); rec.Add(tint);
        rec.Add(tx); rec.Add(tz);
    }

    // Thickets near the camera: green areas packed with young trees, as hard to see through as they are to run through.
    // A run-yourself piece has them over the whole piece, in its near detail.
    // place: takes each young tree instead of it being put into a mesh here (Cover): x, z, the ground, spruce or leafy, size, yaw, tint
    void Thickets(Action<float, float, int, bool, float, float, float> place = null)
    {
        const float Near = 75f, Fine = 0.95f;
        TvMesh target = chunk ? thicketMesh : null;
        float from = chunk ? -R : -Near, to = chunk ? R : Near;
        for (float gz = from; gz < to; gz += Fine)
        {
            for (float gx = from; gx < to; gx += Fine)
            {
                float x = gx + Rr(-0.4f, 0.4f), z = gz + Rr(-0.4f, 0.4f);
                if ((!chunk && x * x + z * z > Near * Near) || !Inside(x, z, 2f)) continue;
                int kind = Base(CellAt(x, z));
                float p, h;
                switch (kind)
                {
                    case WorldCell.LightGreen: p = 0.22f; h = Rr(1.2f, 2.6f); break;
                    case WorldCell.Green: p = 0.55f; h = Rr(1.4f, 2.8f); break;
                    case WorldCell.DarkGreen: p = 0.85f; h = Rr(1.6f, 3.2f); break;
                    case WorldCell.Impassable: p = 1f; h = Rr(2f, 3.4f); break;
                    default: continue;
                }
                if (random.Value() > p || Blocked(x, z, 0.8f)) continue;
                if (input.town != null && (TownKeepOut(x, z, 0.9f) || TownBare(x, z))) continue;
                if (townLines != null && townLines.Count > 0 && (BridgeWater(x, z) || (input.town == null && TownLineDist(x, z, 1) < 1.8f))) continue;
                bool spruce = ThicketTree(kind != WorldCell.LightGreen) != Tree.Birch;
                TvShape[] set = spruce ? youngSpruce : youngLeafy;
                float sc = h / 2.5f;
                if (place != null) { place(x, z, kind, spruce, sc * Rr(0.92f, 1.1f), Rr(0f, 6.283f), Rr(0.8f, 1.1f)); continue; }
                TvShape shape = set[(int)(random.Value() * set.Length) % set.Length];
                // In the run-yourself world as copies with the undergrowth (RunTufts): a green area was the dearest thing
                // to draw in the forest, a mesh of its own for every square (2026-12-23)
                int copy = chunk && world.tuftRecords != null ? TuftIndex(shape) : -1;
                if (copy >= 0) { AddTuft(copy, x, H(x, z) - 0.05f, z, sc * Rr(0.92f, 1.1f), Rr(0f, 6.283f), Rr(0.8f, 1.1f), Rr(-0.04f, 0.04f), Rr(-0.04f, 0.04f)); world.trees++; continue; }
                (target ?? treeMeshes[Tile(x, z)]).Add(shape, x, H(x, z) - 0.05f, z,
                    sc * Rr(0.85f, 1.2f), sc, sc * Rr(0.85f, 1.2f), Rr(0f, 6.283f), Rr(0.8f, 1.1f), Rr(-0.04f, 0.04f), Rr(-0.04f, 0.04f));
                world.trees++;
            }
        }
    }

    // ---- Undergrowth: what covers the ground between the trees ----

    // Plants on a square metre at each quality: round a TV control, and in a run-yourself piece before the player's own
    // share (undergrowthShare). A patch is about a metre across
    static readonly float[] UndergrowthTv = { 2.2f, 2.2f, 2.4f, 2.8f }, UndergrowthRun = { 8.6f, 5.9f, 3.7f, 3.5f };

    // Something grows on every metre, low here and high there (2026-12-23, Anders: no bare spots): a plant in each square of
    // a fine grid, a little out of step, instead of plants thrown out by chance. The slider makes it higher everywhere, still uneven.
    void Undergrowth()
    {
        const float Reach = 75f;
        // How much grows: the player's slider, and the kind of ground
        float more = look.undergrowth, amount = (more - 0.5f) * 0.8f;
        switch (look.ground)
        {
            case TerrainLook.Heather: amount += 0.12f; break;
            case TerrainLook.Grass: amount += 0.16f; break;
            case TerrainLook.Hard: amount -= 0.12f; break;
            case TerrainLook.Sand: amount -= 0.16f; break;
            case TerrainLook.Stone: amount -= 0.1f; break;
            case TerrainLook.Lichen: amount -= 0.14f; break;
        }
        if (look.forest == TerrainLook.Beech) amount -= 0.12f;
        float side = chunk ? R : Reach, each = chunk ? UndergrowthRun[Q] * Math.Max(0f, input.undergrowthShare) : UndergrowthTv[Q];
        if (each < 0.01f) return;
        if (!input.cover)
            Junipers((x, z, size, yaw, tint) =>
            {
                if (world.tuftRecords != null) AddTuft(TuftIndex(tuftJuniper), x, H(x, z) - 0.04f, z, size, yaw, tint, 0f, 0f);
                else tuftMeshes[Tile(x, z)].Add(tuftJuniper, x, H(x, z) - 0.04f, z, size, size, size, yaw, tint);
            });
        int across = Math.Max(1, (int)Math.Ceiling(2f * side * (float)Math.Sqrt(each)));
        float step = 2f * side / across;
        // (fewer plants on the lighter qualities, so each a little wider)
        float wide = Math.Max(1f, Math.Min(1.3f, step / 0.72f));
        for (int i = 0; i < across * across; i++)
        {
            float x = -side + (i % across + 0.5f + Rr(-0.46f, 0.46f)) * step, z = -side + (i / across + 0.5f + Rr(-0.46f, 0.46f)) * step;
            if (!chunk && x * x + z * z > Reach * Reach) continue;
            if (!Inside(x, z, 2f)) continue;
            byte cell = CellAt(x, z);
            int kind = Base(cell);
            // (a town's street ends where its edge is drawn, not where the map's square cells do: else a strip of the lawn
            // along it stayed bare)
            if (input.town != null && kind == WorldCell.Paved && PavedSide(x, z) < -0.05f) kind = WorldCell.Open;
            if (kind == WorldCell.Water || kind == WorldCell.BareRock || kind == WorldCell.Paved || kind == WorldCell.Building
                || kind == WorldCell.Sand || kind == WorldCell.Cultivated) continue;
            // Right up to a path's edge, only low there
            float verge = Verge(x, z);
            // (a lawn grows right up to its street: there the paving itself says where it ends, below, not the middle line of a
            // path the map draws in it; only where that is trodden earth the grass stays off)
            if (input.town != null && verge < 1.3f && (kind == WorldCell.Open || kind == WorldCell.OpenTrees || kind == WorldCell.Plot))
            {
                int ti = (int)Math.Floor(x) + R, tj = (int)Math.Floor(z) + R;
                if (ti >= 0 && tj >= 0 && ti + 1 < N && tj + 1 < N)
                {
                    int tk = tj * N + ti;
                    if (Math.Max(Math.Max(trackBlend[tk], trackBlend[tk + 1]), Math.Max(trackBlend[tk + N], trackBlend[tk + N + 1])) < 0.05f) verge = 1.3f;
                }
            }
            // (nothing on the path or road itself, on any map, 2026-12-26, Anders)
            if (verge < 0f) continue;
            if (input.town != null && (TownBare(x, z, 0.05f) || OnGardenPath(x, z, 0.06f))) continue;
            float cx = x - world.camX, cz = z - world.camZ;
            if (cx * cx + cz * cz < 6.25f) continue;   // nothing in front of the TV camera's lens
            int gi = (int)Math.Round(x) + R, gj = (int)Math.Round(z) + R;
            float strip = gi >= 0 && gj >= 0 && gi < N && gj < N ? bog[gj * N + gi] : 0f;
            if (PoolLevel(x, z, (cell & WorldCell.Marsh) != 0, strip) > -0.012f) continue;   // open water
            if (InStream(x, z) || OnBeach(x, z)) continue;
            bool marsh = (cell & WorldCell.Marsh) != 0 || strip > 0.4f, open = kind == WorldCell.Open || kind == WorldCell.OpenTrees || kind == WorldCell.Plot;
            bool roughOpen = kind == WorldCell.RoughOpen || kind == WorldCell.RoughOpenTrees;
            float rough = TvRandom.Patches((x + ox) * 0.07f + 20f, (z + oz) * 0.07f + 11f) + amount + ((cell & WorldCell.Undergrowth) != 0 ? 0.3f : 0f);
            TvShape shape;
            float s, tint;
            bool lawn = false;
            bool under = false;            // thin above: something low under it too
            // How high it stands here: slow swells of some metres and smaller ones in them
            float level = 0.6f * TvRandom.Patches((x + ox) * 0.11f + 51f, (z + oz) * 0.11f + 23f) + 0.4f * TvRandom.Patches((x + ox) * 0.45f + 7f, (z + oz) * 0.45f + 37f);
            float high = (0.5f + 0.95f * Sm(0.25f, 0.75f, level)) * (0.72f + 0.6f * more);
            if (open || marsh)
            {
                float r = random.Value(), damp = TvRandom.Patches((x + ox) * 0.12f + 3f, (z + oz) * 0.12f + 27f);
                // The marsh: sedge and cotton grass in the wet, heather, crowberry, marsh tea and bog bilberry on the drier
                // hummocks between; the open: grass with flowers here and there
                // (reed in stands of its own along the open water, 2026-12-23)
                if (marsh && ReedStand(x, z)) shape = r < 0.7f ? One(flora.reedSet) : One(flora.sedgeSet);
                else if (marsh) shape = damp < 0.48f ? (r < 0.6f ? One(flora.sedgeSet) : r < 0.85f ? tuftSedge : One(flora.grassSet)) : r < 0.3f ? One(flora.heathSet) : r < 0.55f ? One(flora.bogSet) : r < 0.75f ? One(flora.crowSet) : tuftSedge;
                else
                {
                    // (flowers in drifts, and low and tall grass each where it thrives; hardly one flower was to be seen in an even green)
                    float drift = TvRandom.Patches((x + ox) * 0.13f + 91f, (z + oz) * 0.13f + 38f), flowers = 0.05f + 0.45f * Sm(0.47f, 0.62f, drift);
                    float low = damp < 0.45f ? 0.62f : 0.3f;
                    shape = r < flowers ? tuftFlowers : (r - flowers) / (1f - flowers) < low ? One(flora.turfSet)
                          : (r - flowers) / (1f - flowers) < 0.88f ? One(flora.meadowSet) : One(flora.grassSet);
                }
                // A town's lawns: short grass (a forest map's built-up areas too)
                if (open && !marsh && (input.town != null || input.suburbs != null && input.suburbs.Has(input.centerE + x, input.centerN + z))) { lawn = true; shape = One(flora.lawnSet); }
                s = Rr(0.75f, 1.35f);
                tint = Rr(0.8f, 1.1f);
                // (a marsh is not one yellow field: greener and darker stands and paler ones, some metres across)
                if (marsh) tint = Rr(0.86f, 1.02f) * (0.76f + 0.4f * TvRandom.Patches((x + ox) * 0.19f + 83f, (z + oz) * 0.19f + 12f));
                else if (!lawn) tint = Rr(0.88f, 1.04f) * (0.82f + 0.3f * TvRandom.Patches((x + ox) * 0.08f + 17f, (z + oz) * 0.08f + 73f));
                if (lawn) { s = Rr(0.95f, 1.1f); if (input.town != null) s = Math.Min(s, Math.Max(0.2f, (0.1f - PavedSide(x, z)) / 0.75f)); tint = Rr(0.94f, 1.04f); high = Rr(0.85f, 1.15f) * (0.8f + 0.4f * more); }
                if (shape == tuftFlowers && !lawn) { s = Rr(0.95f, 1.35f); high = Math.Max(high, 0.95f); tint = Rr(0.92f, 1.06f); }   // (above the grass)
            }
            else if (roughOpen)
            {
                // A clear-cut (2026-11-25, Anders' photos): grass, much of it dry, between the slash and stumps
                // (ClearCut), some heather, bilberry and lingonberry left from the forest, now and then fireweed
                // (each kind in stands of its own some metres across, thinning out into the next: every tussock its own colour
                // looked like a field of coloured balls from afar, 2026-12-24)
                // (thin in places, so the slash on the ground shows, and nothing up against a stump or a pile: they were hard to
                // see, 2026-12-26, Anders)
                if (random.Value() < 0.7f * Sm(0.56f, 0.44f, TvRandom.Patches((x + ox) * 0.17f + 13f, (z + oz) * 0.17f + 57f)) || AtSolid(x, z, 0.45f)) continue;
                float r = random.Value(), wet = TvRandom.Patches((x + ox) * 0.09f + 31f, (z + oz) * 0.09f + 2f);
                float stand = TvRandom.Patches((x + ox) * 0.21f + 64f, (z + oz) * 0.21f + 9f) + Rr(-0.09f, 0.09f);
                bool dry = stand > 0.57f, bushes = stand < 0.43f;
                shape = wet > 0.5f ? (dry ? (r < 0.75f ? tuftDry : One(flora.meadowSet)) : r < 0.35f ? One(flora.grassSet) : r < 0.88f ? One(flora.meadowSet) : r < 0.94f ? tuftFlowers : One(flora.berrySet))
                      : dry ? (r < 0.62f ? tuftDry : r < 0.85f ? One(flora.turfSet) : One(flora.heathSet))
                      : bushes ? (wet > 0.36f ? (r < 0.8f ? One(flora.berrySet) : One(flora.lingonSet)) : r < 0.3f ? One(flora.heathSet) : r < 0.65f ? tuftDry : One(flora.lingonSet))
                      : r < 0.4f ? One(flora.meadowSet) : r < 0.7f ? One(flora.turfSet) : r < 0.85f ? One(flora.grassSet) : One(flora.berrySet);
                // Thickets of wild raspberry, stinging nettles and a few stands of fireweed, each in its own places (2026-12-23)
                float tall = TallStand(x, z);
                bool standing = true;
                if (tall > Raspberries && r > 0.5f) shape = One(flora.raspberrySet);
                else if (tall <= Raspberries && NettleStand(x, z) && r > 0.35f) shape = One(flora.nettleSet);
                else if (tall < Fireweeds && r > 0.7f) shape = One(flora.fireweedSet);
                else standing = false;
                if (!standing) high *= 0.8f;
                s = Rr(0.7f, 1.25f);
                tint = Rr(0.72f, 0.98f);
            }
            else
            {
                // The forest's floor. Plants grow in patches (2026-11-25, Anders: the mix of everything everywhere looked
                // chaotic): a slow noise says which kinds a place has, a slower one its light, so a carpet of bilberry is
                // one calm colour that shifts from place to place. Where no bushes grow the moss still has its tall
                // shoots, a few herbs and single lingonberry sprigs (2026-12-23: the ground was bare between the bushes)
                float patch = TvRandom.Patches((x + ox) * 0.05f + 40f, (z + oz) * 0.05f + 13f);
                float light = TvRandom.Patches((x + ox) * 0.15f + 5f, (z + oz) * 0.15f + 9f);
                float thick = TvRandom.Patches((x + ox) * 0.32f + 3f, (z + oz) * 0.32f + 8f);
                bool spruceWood = look.forest == TerrainLook.Spruce, leafWood = look.forest == TerrainLook.Beech || look.forest == TerrainLook.Birch;
                bool bushes = rough > 0.36f && random.Value() < Sm(0.36f, 0.56f, rough) && random.Value() < 0.15f + Sm(0.28f, 0.62f, thick);
                if (spruceWood && random.Value() < 0.6f) bushes = false;       // a spruce forest's floor is mostly moss
                if (look.forest == TerrainLook.Beech && random.Value() < 0.5f) bushes = false;
                float r = random.Value();
                s = Rr(0.8f, 1.25f);
                tint = 0.78f + 0.3f * light;
                bool dry = look.ground == TerrainLook.Lichen || look.ground == TerrainLook.Hard || look.ground == TerrainLook.Stone || look.ground == TerrainLook.Sand;
                if (!bushes)
                {
                    if (look.ground == TerrainLook.Grass) shape = r < 0.6f ? One(flora.turfSet) : One(flora.herbSet);
                    else if (leafWood) shape = r < 0.6f ? One(flora.herbSet) : r < 0.85f ? One(flora.turfSet) : One(flora.mossSet);
                    // (a lichen heath: a carpet of it, the sprigs standing in it)
                    else if (look.ground == TerrainLook.Lichen && lichenShapes != null && r < 0.62f) { shape = One(lichenShapes); tint *= 0.92f; }
                    else if (dry) shape = r < 0.5f ? One(flora.lingonSet) : r < 0.8f ? One(flora.crowSet) : One(flora.turfSet);
                    else shape = r < 0.66f ? One(flora.mossSet) : r < 0.76f && patch > 0.45f ? One(flora.herbSet) : r < 0.86f ? One(flora.lingonSet) : r < 0.93f ? One(flora.turfSet) : One(flora.mossSet);
                }
                else
                {
                    TvShape[] berry = flora.berrySet, heath = flora.heathSet, lingon = flora.lingonSet, crow = flora.crowSet, grass = flora.grassSet, fern = flora.fernSet, herb = flora.herbSet;
                    switch (look.ground)
                    {
                        case TerrainLook.Heather: shape = patch < 0.6f ? (r < 0.72f ? One(heath) : r < 0.88f ? One(lingon) : One(crow)) : (r < 0.7f ? One(berry) : One(heath)); break;
                        case TerrainLook.Grass:
                            shape = patch < 0.6f ? (r < 0.5f ? One(flora.meadowSet) : r < 0.85f ? One(grass) : r < 0.93f ? One(fern) : tuftFlowers) : (r < 0.45f ? One(fern) : One(flora.meadowSet));
                            s *= 1.15f; break;
                        case TerrainLook.Hard: shape = patch < 0.55f ? (r < 0.6f ? One(lingon) : r < 0.85f ? One(berry) : One(crow)) : (r < 0.5f ? One(crow) : r < 0.8f ? One(lingon) : tuftDry); break;
                        case TerrainLook.Sand: shape = r < 0.4f ? tuftDry : r < 0.75f ? One(heath) : One(crow); break;
                        case TerrainLook.Stone: shape = r < 0.4f ? One(flora.turfSet) : r < 0.7f ? One(lingon) : One(crow); s *= 0.85f; break;
                        case TerrainLook.Lichen: shape = patch < 0.5f ? (r < 0.5f ? One(heath) : r < 0.8f ? One(crow) : One(lingon)) : (r < 0.6f ? One(lingon) : One(berry)); s *= 0.85f; break;
                        // Moss forest: mostly bilberry; drier patches of lingonberry, crowberry and heather, ferns, herbs
                        // and thin grass where it is moist
                        default:
                            shape = patch < 0.52f ? (r < 0.86f ? One(berry) : r < 0.94f ? One(lingon) : One(grass))
                                  : patch < 0.61f ? (r < 0.55f ? One(lingon) : r < 0.72f ? One(crow) : r < 0.88f ? One(berry) : One(heath))
                                  : patch < 0.66f ? (r < 0.5f ? One(heath) : r < 0.75f ? One(crow) : One(lingon))
                                  : (r < 0.3f ? One(fern) : r < 0.55f ? One(berry) : r < 0.8f ? One(herb) : One(grass));
                            break;
                    }
                    if (leafWood && look.ground == TerrainLook.Moss && random.Value() < 0.6f) shape = r < 0.35f ? One(fern) : r < 0.75f ? One(herb) : One(flora.meadowSet);
                    if (spruceWood) tint *= 0.92f;
                }
                // Bracken stands high in its own glades, wood horsetail like a green mist where the spruces are damp (2026-12-23)
                if (!dry && look.ground != TerrainLook.Heather)
                {
                    float glade = Glade(x, z);
                    if (glade > 0.66f && !spruceWood && random.Value() < 0.4f) { shape = One(flora.brackenSet); s = Rr(0.75f, 1.15f); }
                    else if (glade < (spruceWood ? 0.32f : 0.27f) && random.Value() < 0.28f) { shape = One(flora.horsetailSet); s = Rr(0.8f, 1.2f); under = true; }
                }
            }
            // Every patch its own shade and size
            tint *= Rr(0.86f, 1.06f);
            float yaw = Rr(0f, 6.283f);
            // ... and a couple of small ones more there, for the small ones cover less
            if (verge < 1.3f && world.tuftRecords != null)
                for (int k = 0; k < (verge < 0.9f ? 4 : 2); k++)
                {
                    float ex = x + Rr(-0.5f, 0.5f) * step, ez = z + Rr(-0.5f, 0.5f) * step;
                    if (Verge(ex, ez) < 0f || !Inside(ex, ez, 2f)) continue;
                    TvShape low = lawn ? One(flora.lawnSet) : open || marsh || random.Value() < 0.4f ? One(flora.turfSet) : random.Value() < 0.6f ? One(flora.mossSet) : One(flora.herbSet);
                    float es = OffThePath(low, ex, ez, Rr(0.5f, 0.75f));
                    if (es <= 0f) continue;
                    AddTuft(TuftIndex(low), ex, H(ex, ez) - 0.02f, ez, es,
                            Rr(0f, 6.283f), tint * Rr(0.9f, 1.05f), (H(ex + 0.4f, ez) - H(ex - 0.4f, ez)) / 0.8f, (H(ex, ez + 0.4f) - H(ex, ez - 0.4f)) / 0.8f, Rr(0.6f, 0.9f));
                }
            if (under && verge > 1f && world.tuftRecords != null)
                AddTuft(TuftIndex(One(flora.mossSet)), x, H(x, z) - 0.02f, z, 1.1f, yaw + 2f, tint, (H(x + 0.4f, z) - H(x - 0.4f, z)) / 0.8f, (H(x, z + 0.4f) - H(x, z - 0.4f)) / 0.8f);
            // At a path's edge small and low, whatever grows there
            if (verge < 0.75f)
            {
                if (shape != tuftDry) shape = lawn ? One(flora.lawnSet) : roughOpen || open ? One(flora.turfSet) : random.Value() < 0.5f ? One(flora.mossSet) : random.Value() < 0.5f ? One(flora.lingonSet) : One(flora.turfSet);
                s = 0.5f + 0.4f * Math.Max(0f, verge);
                high = Math.Min(high, 0.9f);
            }
            else s *= wide;
            s = OffThePath(shape, x, z, s);
            if (s <= 0f) continue;
            int copy = world.tuftRecords != null ? TuftIndex(shape) : -1;
            if (copy >= 0)
            {
                // Along the slope: the patches are a metre across, so on a hillside a level one would stick out of the ground
                float sx = (H(x + 0.4f, z) - H(x - 0.4f, z)) / 0.8f, sz = (H(x, z + 0.4f) - H(x, z - 0.4f)) / 0.8f;
                if (sx * sx + sz * sz > TooSteep) continue;
                AddTuft(copy, x, H(x, z) - 0.02f, z, s, yaw, tint, Math.Max(-1f, Math.Min(1f, sx)), Math.Max(-1f, Math.Min(1f, sz)), high);
            }
            else if (!OnPaving(x, z, 0.25f * s)) tuftMeshes[Tile(x, z)].Add(shape, x, H(x, z) - 0.02f, z, s, s * high, s, yaw, tint);
            world.tufts++;
        }
    }

    // ClearAt without the lines the undergrowth does not mind (Tracks)
    float TrodAt(int x, int z)
    {
        int i = x + R, j = z + R;
        if (i < 0 || j < 0 || i >= N || j >= N) return 3f;
        int k = j * N + i;
        return Math.Min(3f, clear[k] < hollow[k] ? clear[k] : trod[k]);
    }

    // How far a place is from the nearest path's edge, evenly between the metres of the ground (ClearAt goes by whole ones); at most 3
    float Verge(float x, float z)
    {
        int i = (int)Math.Floor(x), j = (int)Math.Floor(z);
        float fx = x - i, fz = z - j;
        float a = TrodAt(i, j), b = TrodAt(i + 1, j), c = TrodAt(i, j + 1), d = TrodAt(i + 1, j + 1);
        return (a + (b - a) * fx) * (1f - fz) + (c + (d - c) * fx) * fz;
    }

    // Within a couple of metres of a marsh's open water (PoolLevel)
    bool NearPool(float x, float z)
    {
        x += ox;
        z += oz;
        return TvRandom.Patches(x * 0.13f + 11f, z * 0.13f - 4f) > 0.52f;
    }

    // One of a kind's shapes
    TvShape One(TvShape[] set) => set[Math.Min(set.Length - 1, (int)(random.Value() * set.Length))];

    // How big a plant may be here without its leaves lying out over a path, a road or paving (at most size; 0: no room for it)
    float OffThePath(TvShape shape, float x, float z, float size)
    {
        float room = Verge(x, z);
        if (input.town != null || asphaltLevel != null) room = Math.Min(room, -PavedSide(x, z));
        if (room < 0f) return 0f;
        float most = (room + 0.12f) / shape.Reach;
        return most >= size ? size : most < 0.15f ? 0f : most;
    }

    // Whether something solid (a stump, a stone, a pile) stands within gap metres
    bool AtSolid(float x, float z, float gap)
    {
        foreach (TvSolid s in world.solids)
        {
            float dx = x - s.x, dz = z - s.z, r = s.r + gap;
            if (dx * dx + dz * dz < r * r) return true;
        }
        return false;
    }

    // Whether a place lies on drawn paving, or nearer its edge than reach metres
    bool OnPaving(float x, float z, float reach) => (input.town != null || asphaltLevel != null) && PavedSide(x, z) > -reach;

    // A plant as a copy (RunTufts): its shape's number, where it stands, its size, turn and shade, the ground's slope, and how
    // high it is for its size
    const float TooSteep = 2.6f;    // the slope squared (58 degrees)
    void AddTuft(int shape, float x, float y, float z, float s, float yaw, float tint, float slopeX, float slopeZ, float high = 1f)
    {
        // (nothing on a wall: a plant bent along a cliff's step was drawn out into long rags up the rock, 2026-12-23)
        if (slopeX * slopeX + slopeZ * slopeZ > TooSteep) return;
        // (nor out over paving, on any map)
        if (OnPaving(x, z, 0.25f * s)) return;
        List<float> rec = world.tuftRecords;
        rec.Add(shape); rec.Add(x); rec.Add(y); rec.Add(z); rec.Add(s); rec.Add(yaw); rec.Add(tint); rec.Add(slopeX); rec.Add(slopeZ); rec.Add(high);
    }
}
