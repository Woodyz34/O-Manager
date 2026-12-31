using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;
using MapImport;

// The whole map in 3D for the run-yourself game mode, built round the runner as they run.
//
// The map is cut into squares of 64 m ("pieces"). Only the pieces within the view distance of the player's 3D quality
// (RunSettings) exist; they are built on background threads by the TV controls' world builder (TvWorldBuilder, in
// its piece mode, so they fit together without seams and look the same on every computer), handed to the graphics
// card a few at a time so the game never stops for it, and thrown away when the runner has left them behind. The fog
// hides the edge.
// To keep weak computers going:
//  - every piece is a handful of meshes, so the graphics card skips every piece outside the picture;
//  - a piece close to the runner draws its full trees and its ground at 1 m; further away a cheaper copy of the same
//    trees and the ground at 4 m (TvMesh.Near / Far);
//  - the trees are copies of a few ready-made ones drawn by the graphics card (RunTrees, 2026-11-25): the full trees
//    close by, plainer shapes further out, and beyond that a picture of each tree on a card. Only on a computer that
//    can't draw copies are tree meshes made per piece, as below:
//  - the full trees are only made for the pieces near the runner (2026-11-25, Anders: big maps lagged): a piece
//    further out is built with the far copy alone, built again for its full trees when the runner comes within
//    reach, and they are thrown away when the runner has gone on;
//  - the undergrowth and the young trees of thickets (by far the most triangles) are only made for the pieces right
//    round the runner, and thrown away again when the runner moves on;
//  - shadows only close by, and none on Low.
public partial class RunWorld : MonoBehaviour
{
    public const float PieceSize = 64f;
    const int Half = 32;
    // The 3D world lies far below the 2D map of the competition scene, so neither camera sees the other's things
    public static readonly Vector3 Origin = new Vector3(0f, -2000f, 0f);
    static readonly Color Sky = new Color32(0xc7, 0xd6, 0xda, 255);

    public RunTerrain terrain;
    public TvWorldData.Data data;
    TvPassable passable;                // the 2D race's grid: no house where it is open (a town)
    CourseData course;                  // its out-of-bounds areas and barriers are put up as taped fences
    public double anchorE, anchorN;     // the map point at Origin
    public float baseHeight;            // the map height at Origin
    RunSettings.Look look;
    AnisotropicFiltering savedAniso;
    bool anisoSaved;

    Material plainMaterial, groundMaterial, pavedMaterial, atlasMaterial, townMaterial, waterMaterial;
    int quality;                        // RunSettings.Level when the race started, 0..3
    RunPeople people;
    public RunPeople People => people;   // the town's people (sprint maps), or null
    Light sun;
    float savedShadowDistance;
    int savedCascades;
    ShadowQuality savedShadows;
    ShadowResolution savedResolution;
    ShadowProjection savedProjection;

    // The flags of the course: the controls in order, then the finish. Where each stands is known once its piece is built.
    List<CoursePoint> flagPoints = new List<CoursePoint>();
    double[] flagE, flagN;
    bool[] flagOnRoof;                  // on the road over a tunnel (OnRoof)

    class Piece
    {
        public int ix, iz;
        public double ce, cn;               // the centre on the map
        public GameObject root;
        public readonly List<Renderer> near = new List<Renderer>(), far = new List<Renderer>();
        public readonly List<Mesh> meshes = new List<Mesh>();
        public readonly List<Renderer> casters = new List<Renderer>();      // what throws a shadow into the standing map (RunShade)
        public TvWorld world;
        public float[] screens;             // its house walls, for what they hide (RunHides)
        public float[] solids;              // x, z, r for each, in metres from Origin
        public float[] walls;               // the houses' walls and everything built like a wall (TakeWalls), in metres from Origin
        public float wallMinX, wallMinZ, wallMaxX, wallMaxZ;    // the box they lie in
        public List<int> flags;             // which flags stand in it, in the order given to the builder
        public bool ready, building, gone;
        public int failures;                // builds that went wrong; after MaxFailures the piece is left as it is
        public GameObject detail;
        public readonly List<Mesh> detailMeshes = new List<Mesh>();
        public bool detailBuilding;
        // A forest piece's undergrowth comes in four 32 m squares (2026-11-26, Anders chose it): each is a Piece of its
        // own for its detail and its cross-fade (parent: the 64 m piece it belongs to); a town's stays whole (its houses)
        public Piece[] quads;
        public Piece parent;
        public RunTufts.Set tuftSet;        // the undergrowth's plants as copies (RunTufts), with the detail
        public RunCover.Set coverSet;       // the green areas' young trees, near and far (RunCover), with the base
        public RunThings.Set thingSet;      // a town's street things as copies (RunThings), with the base
        public Vector3[] lamps;             // a town's street lamps: where each one's glass hangs (in this object's space)
        public float dist;
        public float seen;                  // the distance its detail goes by: dist, less for what a zoomed in view looks at (ZoomSees)
        public bool zoomIn;
        public float onCourse = -1f;        // how far the piece is from the course's legs (-1: not worked out yet)
        public bool nearOn;
        public readonly List<Renderer> lean = new List<Renderer>();   // a town's leaner houses, hidden under the full ones
        public bool leanHidden, peopleOn;
        // The full trees: made with the piece when it was close, else by a build of their own when the runner comes near
        public bool treesNear, treesBuilding, treesOwn;
        public readonly List<Renderer> farTrees = new List<Renderer>();   // the far copy, drawn until the full trees are there
        public readonly List<Renderer> treeRenderers = new List<Renderer>();
        public readonly List<Mesh> treeMeshes = new List<Mesh>();
        // RunTrees: where the piece's trees stand, and whether the whole piece is past the near distance (far shapes)
        public RunTrees.Set treeSet;
        public bool treesFar;
        public float minY, maxY;
        public bool hidden;                 // wholly behind a hill from the runner's eyes (Hidden): not drawn at all
        // A cross-fade between two levels of detail going on (FadeTime): what comes, what goes, what then to do
        public float fadeStart = -1f;
        public readonly List<Renderer> fadeIn = new List<Renderer>(), fadeOut = new List<Renderer>();
        public Action fadeDone;
    }

    class Done
    {
        public Piece piece;
        public bool detail, trees;
        public TvWorld world;
        public List<TvWorldView.MeshArrays> arrays;
        public RunTrees.Set treeSet;
        public RunTufts.Set tuftSet;
        public RunThings.Set thingSet;
        public RunCover.Set coverSet;
        public float[] screens;
        public int made;            // how many of arrays have their mesh made (HandOver, one at a time)
    }

    readonly Dictionary<long, Piece> pieces = new Dictionary<long, Piece>();
    readonly ConcurrentQueue<Done> finished = new ConcurrentQueue<Done>();
    readonly Queue<Done> uploading = new Queue<Done>();
    int jobs;
    // Two builds at once while loading (fast start); in the race only one on Ultra: its pieces make the most garbage,
    // and one at a time keeps the memory clean-up small (2026-11-26, Anders chose it)
    // Behind the loading page nothing else runs: as many as the computer has cores to spare for (2026-12-12, Anders: the
    // game must start fast, everything heavy done before)
    static readonly int LoadingJobs = Math.Max(2, Math.Min(6, Environment.ProcessorCount - 2));
    int MaxJobs => Loading ? LoadingJobs : rebuilding || quality < (int)RunSettings.Quality.Ultra || LongView ? 2 : 1;
    // A view past 600 m (2026-12-28) has up to 750 pieces, and seven new a second come into it while running: a computer with cores to spare
    // builds two far pieces at once
    bool LongView => look.view > 600f && Environment.ProcessorCount >= 8;

    // ---- Which piece is built next (2026-11-26, Anders: build what is right round me and where the course goes; the
    // pieces far away can wait and come slowly, a little now and then) ----
    List<CoursePoint> courseLine = new List<CoursePoint>();   // the start, the controls and the finish
    const float CourseCorridor = 90f;    // a piece this close to a leg counts as on the course
    const float FarCalm = 0.35f;         // seconds between two far pieces started while running (fewer with a longer view: more pieces come into it)
    float lastFarStart = -10f;

    float CourseDistance(Piece p)
    {
        if (p.onCourse >= 0f) return p.onCourse;
        double best = double.MaxValue;
        for (int i = 0; i + 1 < courseLine.Count; i++)
        {
            double ax = courseLine[i].e, az = courseLine[i].n, bx = courseLine[i + 1].e, bz = courseLine[i + 1].n;
            double dx = bx - ax, dz = bz - az, l2 = dx * dx + dz * dz;
            double t = l2 > 1e-6 ? Math.Max(0.0, Math.Min(1.0, ((p.ce - ax) * dx + (p.cn - az) * dz) / l2)) : 0.0;
            double qx = p.ce - (ax + dx * t), qz = p.cn - (az + dz * t);
            best = Math.Min(best, Math.Sqrt(qx * qx + qz * qz));
        }
        p.onCourse = courseLine.Count < 2 ? 1e6f : (float)Math.Max(0.0, best - Half);
        return p.onCourse;
    }

    // How soon a piece is wanted: its distance, less on the course's legs
    float Want(Piece p) => CourseDistance(p) < CourseCorridor ? p.dist * 0.6f : p.dist;

    // Close enough that it must come at once (else it waits its turn, one at a time)
    bool Urgent(Piece p) => Loading || Want(p) < look.near + PieceSize;
    float nextPlan;
    double playerE, playerN;
    bool hasPlayer;

    // A piece that can't be built is tried this many times, not for ever: it kept a core busy the whole race, and the
    // loading card waited for a piece that would never come. The ground there is then the map's own heights.
    const int MaxFailures = 3;

    // While the race loads, more time per frame goes to handing meshes over
    public bool Loading;

    static long Key(int ix, int iz) => ((long)ix << 32) ^ (uint)iz;

    // ---- Setting up ----

    public static RunWorld Create(TvWorldData.Data data, RunTerrain terrain, CoursePoint start, List<CoursePoint> flags, TvPassable passable = null, CourseData course = null)
    {
        RunWorld world = new GameObject("Run world").AddComponent<RunWorld>();
        world.data = data;
        world.passable = passable;
        world.course = course;
        world.terrain = terrain;
        world.courseBridges = course != null ? TvCourseBridges.Make(data.layer, data.town, ForbiddenAreas.BridgeLines(course.forbidden)) : null;
        // Whole metres, so every computer cuts the map the same way
        world.anchorE = Math.Floor(start.e);
        world.anchorN = Math.Floor(start.n);
        world.baseHeight = Mathf.Round(terrain.MapHeight(world.anchorE, world.anchorN));
        world.flagPoints = new List<CoursePoint>(flags);
        world.courseLine = new List<CoursePoint>(flags.Count + 1) { start };
        world.courseLine.AddRange(flags);
        world.flagE = new double[flags.Count];
        world.flagN = new double[flags.Count];
        world.flagOnRoof = new bool[flags.Count];
        for (int i = 0; i < flags.Count; i++)
        {
            world.flagE[i] = flags[i].e;
            world.flagN[i] = flags[i].n;
            world.flagOnRoof[i] = world.OnRoof(flags[i].e, flags[i].n);
        }
        world.Make();
        world.BuildTape();
        return world;
    }

    // ---- The course's out-of-bounds areas and barriers: taped fences (2026-11-20, Anders) ----
    // Red and white tape on thin posts round every out-of-bounds area and along every uncrossable boundary, as at a
    // real sprint race, so they are seen; the runner is kept out by the 2D race's grid (TvPassable, RunTerrain).

    // The tape is built piece by piece as each piece is ready, on its built ground: up on a bridge's deck or a
    // tunnel's roof where the street runs over (GroundY upper), not at the map's raw height, which lies down in the
    // valley under a bridge or inside a tunnel (2026-12-11, Anders on ML test at 2868,1509: the tape lay in the tunnel,
    // and up on the bridge it was hidden in the ground). Each stripe and post goes with the piece its middle lies in.
    struct TapeBit
    {
        public double e0, n0, e1, n1;       // a stripe from e0, n0 to e1, n1; a post: e0, n0 only
        public bool post, red;
        public bool course;                 // the course's own (closed on both levels); the map's out of bounds only on top
    }

    // The bridges the course setter drew (TvCourseBridges)
    List<TvBridges.Span> courseBridges;

    readonly Dictionary<long, List<TapeBit>> tapeBits = new Dictionary<long, List<TapeBit>>();

    bool courseTape;

    void AddTapeBit(TapeBit bit)
    {
        bit.course = courseTape;
        double e = bit.post ? bit.e0 : (bit.e0 + bit.e1) / 2.0, n = bit.post ? bit.n0 : (bit.n0 + bit.n1) / 2.0;
        // No tape across a bridge of the course: the way over it is open
        if (courseBridges != null)
            foreach (TvBridges.Span b in courseBridges) if (TvBridges.OnLine(b.xy, (float)e, (float)n, b.width / 2f + 0.3f)) return;
        long key = Key((int)Math.Floor((e - anchorE) / PieceSize), (int)Math.Floor((n - anchorN) / PieceSize));
        if (!tapeBits.TryGetValue(key, out List<TapeBit> list)) tapeBits[key] = list = new List<TapeBit>();
        list.Add(bit);
    }

    void BuildTape()
    {
        // One taped line through the points (closed: back to the first)
        void TapeLine(List<(double e, double n)> pts, bool closed)
        {
            int count = pts.Count, sides = closed ? count : count - 1;
            for (int s = 0; s < sides; s++)
            {
                var a = pts[s];
                var b = pts[(s + 1) % count];
                double de = b.e - a.e, dn = b.n - a.n, length = Math.Sqrt(de * de + dn * dn);
                if (length < 0.05) continue;
                // Posts about every 3 m; the tape in stripes of 0.5 m, red and white
                int posts = Math.Max(1, (int)Math.Ceiling(length / 3.0));
                for (int p = 0; p < posts; p++) AddTapeBit(new TapeBit { e0 = a.e + de * p / posts, n0 = a.n + dn * p / posts, post = true });
                int stripes = Math.Max(1, (int)Math.Round(length / 0.5));
                for (int k = 0; k < stripes; k++)
                    AddTapeBit(new TapeBit
                    {
                        e0 = a.e + de * k / stripes, n0 = a.n + dn * k / stripes, e1 = a.e + de * (k + 1) / stripes, n1 = a.n + dn * (k + 1) / stripes,
                        red = k % 2 == 0
                    });
                if (!closed || s == sides - 1) AddTapeBit(new TapeBit { e0 = b.e, n0 = b.n, post = true });
            }
        }

        if (course != null && course.forbidden != null)
        {
            foreach (ForbiddenArea area in course.forbidden)
            {
                if (area == null || !area.IsValid || area.bridge) continue;
                var pts = new List<(double e, double n)>(area.corners.Count);
                foreach (CoursePoint q in area.corners) pts.Add((q.e, q.n));
                courseTape = true;
                TapeLine(pts, !area.line);
                courseTape = false;
            }
        }

        // The map's own out-of-bounds areas (the purple hatching printed on the map, a map maker's forbidden area) near
        // the course (2026-11-20, Anders: they were invisible walls), along the straight lines the map draws them with.
        // Gardens (olive green) get no tape since 2026-11-23: hedges, walls and fences show where they start (Anders:
        // "snyggare om man kan göra det bara naturligt"; TvWorldBuilderYards). A map built before 2026-11-23 keeps no
        // outlines: its gardens and out-of-bounds cells all get the garden edges then.
        TvGardens outlines = data != null && data.town != null ? data.town.gardens : null;
        if (outlines != null)
        {
            double minE = anchorE, maxE = anchorE, minN = anchorN, maxN = anchorN;
            for (int i = 0; i < flagE.Length; i++)
            {
                minE = Math.Min(minE, flagE[i]); maxE = Math.Max(maxE, flagE[i]);
                minN = Math.Min(minN, flagN[i]); maxN = Math.Max(maxN, flagN[i]);
            }
            const double Margin = 400.0;   // a runner may run far off the course (2026-12-05)
            foreach (float[] ring in outlines.Outlines(minE - Margin, minN - Margin, maxE + Margin, maxN + Margin, MapImport.WorldAreaKind.OutOfBounds))
            {
                var pts = new List<(double e, double n)>(ring.Length / 2);
                for (int i = 0; i + 3 < ring.Length; i += 2) pts.Add((ring[i], ring[i + 1]));   // the last point is the first again
                if (pts.Count >= 3) TapeLine(pts, true);
            }
        }
    }

    // The tape of one piece, once its ground is built: a mesh under the piece's root, dropped with it
    void TapePiece(Piece p)
    {
        if (!tapeBits.TryGetValue(Key(p.ix, p.iz), out List<TapeBit> bits) || bits.Count == 0) return;
        var v = new List<Vector3>();
        var nrm = new List<Vector3>();
        var col = new List<Color32>();
        var tri = new List<int>();
        Color32 red = new Color32(214, 38, 32, 255), white = new Color32(246, 244, 238, 255), post = new Color32(70, 74, 70, 255);
        Vector3 at = ToScene(p.ce, p.cn, 0f);
        // The built ground, on the upper level; kept inside this piece (its neighbour may not be built yet)
        double lo = 0.05, hi = PieceSize - 0.05, e0p = p.ce - PieceSize / 2.0, n0p = p.cn - PieceSize / 2.0;
        bool upper = true;
        float Y(double e, double n) => GroundY(Math.Max(e0p + lo, Math.Min(e0p + hi, e)), Math.Max(n0p + lo, Math.Min(n0p + hi, n)), upper);
        // The course's tape also down in a tunnel or under a bridge: a barrier closes both levels, as in 2D (RunTerrain.Blocked)
        bool Below(double e, double n)
        {
            if (!Tunnel(e, n).inside) return false;
            upper = true;
            float top = Y(e, n);
            upper = false;
            bool below = top - Y(e, n) > 1.8f;
            upper = true;
            return below;
        }
        Vector3 Local(double e, double n, float y) => ToScene(e, n, y) - at;

        void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color32 colour)
        {
            Vector3 normal = Vector3.Cross(b - a, d - a).normalized;
            // Both sides
            for (int side = 0; side < 2; side++)
            {
                int k = v.Count;
                v.Add(a); v.Add(b); v.Add(c); v.Add(d);
                Vector3 nn = side == 0 ? normal : -normal;
                for (int q = 0; q < 4; q++) { nrm.Add(nn); col.Add(colour); }
                if (side == 0) { tri.Add(k); tri.Add(k + 1); tri.Add(k + 2); tri.Add(k); tri.Add(k + 2); tri.Add(k + 3); }
                else { tri.Add(k); tri.Add(k + 2); tri.Add(k + 1); tri.Add(k); tri.Add(k + 3); tri.Add(k + 2); }
            }
        }

        for (int level = 0; level < 2; level++)
        foreach (TapeBit bit in bits)
        {
            upper = true;
            if (level == 1)
            {
                if (!bit.course || !Below(bit.e0, bit.n0) || (!bit.post && !Below(bit.e1, bit.n1))) continue;
                upper = false;
            }
            if (bit.post)
            {
                float y = Y(bit.e0, bit.n0);
                const float W = 0.035f, Top = 1.05f;
                Vector3 c = Local(bit.e0, bit.n0, 0f);
                Vector3 low = new Vector3(0f, y - 0.4f, 0f), high = new Vector3(0f, y + Top, 0f);
                Vector3[] corner = { new Vector3(-W, 0, -W), new Vector3(W, 0, -W), new Vector3(W, 0, W), new Vector3(-W, 0, W) };
                for (int s = 0; s < 4; s++)
                {
                    Vector3 a = corner[s], b = corner[(s + 1) % 4];
                    int k = v.Count;
                    v.Add(c + a + low); v.Add(c + b + low); v.Add(c + b + high); v.Add(c + a + high);
                    Vector3 nn = Vector3.Cross(b - a, Vector3.up).normalized;
                    for (int q = 0; q < 4; q++) { nrm.Add(-nn); col.Add(post); }
                    tri.Add(k); tri.Add(k + 2); tri.Add(k + 1); tri.Add(k); tri.Add(k + 3); tri.Add(k + 2);
                }
                continue;
            }
            float y0 = Y(bit.e0, bit.n0), y1 = Y(bit.e1, bit.n1);
            foreach (float h in new[] { 0.95f, 0.55f })
            {
                Vector3 p0 = Local(bit.e0, bit.n0, y0 + h), p1 = Local(bit.e1, bit.n1, y1 + h);
                Quad(p0, p1, p1 + Vector3.up * 0.07f, p0 + Vector3.up * 0.07f, bit.red ? red : white);
            }
        }
        if (v.Count == 0) return;
        var mesh = new Mesh { name = "Out of bounds tape" };
        if (v.Count > 65000) mesh.indexFormat = IndexFormat.UInt32;
        mesh.SetVertices(v);
        mesh.SetNormals(nrm);
        mesh.SetColors(col);
        mesh.SetTriangles(tri, 0);
        mesh.RecalculateBounds();
        p.meshes.Add(mesh);
        var go = new GameObject("Out of bounds tape");
        go.transform.SetParent(p.root.transform, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = go.AddComponent<MeshRenderer>();
        r.sharedMaterial = plainMaterial;
        r.shadowCastingMode = ShadowCastingMode.Off;
        r.receiveShadows = look.shadows > 0;
        r.lightProbeUsage = LightProbeUsage.Off;
        r.reflectionProbeUsage = ReflectionProbeUsage.Off;
        // Drawn with the piece's near things, and not while the piece is hidden behind a hill
        r.forceRenderingOff = p.hidden;
        p.near.Add(r);
        r.enabled = p.nearOn;
    }

    // The memory cleaning (GC) gets more time each frame while running, so it keeps up with the building of the world
    // and does not have to stop the whole game for a long cleaning now and then (2026-11-26: 20-480 ms stops)
    ulong savedGcSlice;
    bool gcSliceSaved;

    void Make()
    {
        if (UnityEngine.Scripting.GarbageCollector.isIncremental)
        {
            savedGcSlice = UnityEngine.Scripting.GarbageCollector.incrementalTimeSliceNanoseconds;
            gcSliceSaved = true;
            UnityEngine.Scripting.GarbageCollector.incrementalTimeSliceNanoseconds = 6000000;
        }
        look = RunSettings.Current;
        quality = (int)RunSettings.Level;
        night = ExtraModes.Night;
        if (night) Camera.onPreCull += NightBeforeDraw;
        plainMaterial = TvWorldView.NewObjectMaterial();
        // The forest floor's moss and needles on the ground; only a hint of it on a town's lawns
        groundMaterial = TvWorldView.NewGroundMaterial(data.town != null ? 0.35f : 1f);
        // Bark, needles, leaves, undergrowth and litter (TvAtlasLit); no wind on Low
        atlasMaterial = TvWorldView.NewAtlasMaterial();
        atlasMaterial.SetFloat("_Wind", quality == 0 ? 0f : 1f);
        // How sharp the trees and stones are up close (2026-11-25, Anders: clear steps between the levels): Low has no
        // relief and no grain, Medium relief out to 15 m, High the sharp bark and relief to 30 m, Ultra to 50 m
        TvWorldView.SharpBark(atlasMaterial, quality >= 2);
        atlasMaterial.SetFloat("_BumpFar", look.reliefFar);
        groundMaterial.SetFloat("_ReliefFar", look.reliefFar);
        groundMaterial.SetFloat("_Lawn", data.town != null ? 1f : 0f);
        surfaceGrain = atlasMaterial.GetFloat("_Surface");
        if (quality == 0) atlasMaterial.SetFloat("_Surface", 0f);
        if (data.town != null)
        {
            // A town's streets and squares: asphalt, or cobbles in the old stone town
            pavedMaterial = TvWorldView.NewMaterial(Color.white);
            pavedMaterial.renderQueue = TvWorldView.AfterPlants;
            bool cobbles = data.town.style == TvCityShapes.Style.OldStone;
            pavedMaterial.SetTexture("_DetailTex", cobbles ? RunPeople.Cobbles() : RunPeople.Asphalt());
            pavedMaterial.SetFloat("_Detail", cobbles ? 0f : 0.75f);
            // Pavements along the houses, kerbs, patches, manholes; setts in the old town (2026-12-22)
            TvWorldView.TownPaving(pavedMaterial, cobbles);
            people = gameObject.AddComponent<RunPeople>();
            people.Behind = PersonBehind;
            people.Init(look.shadows > 0, ExtraModes.Snow);
        }
        else
        {
            // The forest's tarmac roads (2026-11-20)
            pavedMaterial = TvWorldView.NewMaterial(Color.white);
            pavedMaterial.renderQueue = TvWorldView.AfterPlants;
            pavedMaterial.SetTexture("_DetailTex", RunPeople.Asphalt());
            pavedMaterial.SetFloat("_Detail", 0.75f);
            if (data.suburbs != null)
            {
                // Its built-up areas as a sprint town: pavements along the houses, and people (2026-12-23). No manhole covers
                // out on the forest roads (_Paving over 1.1)
                TvWorldView.TownPaving(pavedMaterial, false);
                pavedMaterial.SetFloat("_Paving", 1.25f);
                people = gameObject.AddComponent<RunPeople>();
                people.Behind = PersonBehind;
                people.Init(look.shadows > 0, ExtraModes.Snow);
            }
        }
        // The houses' own shader, in towns and for the cottages of the forest (2026-12-23); no relief and no rooms behind the
        // panes on Low
        townMaterial = TvWorldView.NewTownMaterial();
        // The water: lakes, running streams, bog pools (2026-12-23); the finest ripples not on Low
        waterMaterial = TvWorldView.NewWaterMaterial();
        waterMaterial.SetFloat("_Fine", quality == 0 ? 0f : 1f);
        townMaterial.SetFloat("_BumpFar", look.reliefFar);
        SetFogs();
        // Snow (2026-12-17): the ground white, the streets with thinner snow trodden in (TvVertexLit _Snow)
        if (ExtraModes.Snow)
        {
            groundMaterial.SetFloat("_Snow", 1f);
            if (pavedMaterial != null) pavedMaterial.SetFloat("_Snow", 0.55f);
            // and on everything that faces up: roofs, stones, cliffs, walls' tops, cars; the trees' needles snowy, the
            // leafy trees bare and the green undergrowth under the snow (TvAtlasLit _Snow; 2026-12-17, Anders)
            plainMaterial.SetFloat("_Snow", 0.9f);
            atlasMaterial.SetFloat("_Snow", 1f);
            if (townMaterial != null) townMaterial.SetFloat("_Snow", 1f);
            waterMaterial.SetFloat("_Snow", 1f);
        }

        // The sun in the south-east, as at the TV controls
        sun = new GameObject("Run sun").AddComponent<Light>();
        sun.transform.SetParent(transform, false);
        sun.type = LightType.Directional;
        sun.color = new Color32(0xff, 0xf1, 0xd6, 255);
        sun.intensity = 3f;
        sun.shadows = SunShadows;
        sun.shadowStrength = 0.9f;
        sun.shadowBias = 0.05f;
        sun.shadowNormalBias = 0.4f;
        sun.transform.rotation = Quaternion.LookRotation(-new Vector3(55f, 70f, -48f).normalized);

        savedShadowDistance = QualitySettings.shadowDistance;
        savedShadows = QualitySettings.shadows;
        savedCascades = QualitySettings.shadowCascades;
        savedResolution = QualitySettings.shadowResolution;
        savedProjection = QualitySettings.shadowProjection;
        QualitySettings.shadowDistance = ShadowReach;
        QualitySettings.shadows = look.shadows == 0 ? ShadowQuality.Disable : look.shadows == 1 ? ShadowQuality.HardOnly : ShadowQuality.All;
        QualitySettings.shadowProjection = ShadowProjection.StableFit;
        if (night)
        {
            savedPixelLights = QualitySettings.pixelLightCount;
            QualitySettings.pixelLightCount = 1 + OtherLampLights;
        }
        // Low: the pictures (bark, needles, ground) at half size, which weak graphics chips read far quicker
        // (2026-11-26, Anders: Low must run smoothly on a weak laptop, even if it looks plainer)
        savedMipLimit = QualitySettings.globalTextureMipmapLimit;
        if (quality <= (int)RunSettings.Quality.Low) QualitySettings.globalTextureMipmapLimit = Math.Max(1, savedMipLimit);

        MakeShade();
        MakeSky();
        MakeMotes();
        MakeTrees();
        MakeMasts();
        savedAniso = QualitySettings.anisotropicFiltering;
        anisoSaved = true;
        SlantedTextures();
    }

    // Forced on, every texture got 9 to 16 looks for each dot, leaves and needles too, the dearest thing there is for graphics
    // built into the processor; 4 look the same here (2026-12-23)
    void SlantedTextures()
    {
        QualitySettings.anisotropicFiltering = look.aniso;
        Texture.SetGlobalAnisotropicFilteringLimits(look.anisoMost, look.anisoMost);
    }

    // The sun's shadow map with a quarter of the dots, while the graphics card is behind (RunSmooth)
    bool plainShadows;
    public bool PlainShadows
    {
        get => plainShadows;
        set
        {
            if (plainShadows == value) return;
            plainShadows = value;
            SunShadowMap(sun, shade == null && look.shadows >= 2 && !plainShadows);
        }
    }

    // ---- The shadows of what stands still (RunShade, 2026-12-23) ----
    // Null at night (the moon throws none, the headlamps' are Unity's own), on Low, and on a computer that can't: then every
    // shadow is Unity's own, drawn anew for each picture.
    RunShade shade;
    public bool StandingShade => shade != null;

    // Ultra's second, coarser map (2026-12-28)
    RunShade farShade;

    void MakeShade()
    {
        if (night || look.shadows == 0)
        {
            shade?.Destroy();
            shade = null;
        }
        else
        {
            shade ??= RunShade.Create(atlasMaterial, townMaterial, sun);
            shade?.SetUp(look.standingReach, look.shadows >= 2 ? 4096 : 2048, look.fine);
        }
        if (shade != null && look.fine)
        {
            farShade ??= shade.Further(atlasMaterial, townMaterial);
            farShade.SetUp(look.farShadows, 4096);
        }
        else
        {
            farShade?.Destroy();
            farShade = null;
        }
        // Unity's own map then holds only the people, and those only close by
        SunShadowMap(sun, (shade == null || look.fine) && look.shadows >= 2 && !plainShadows);
        QualitySettings.shadowDistance = ShadowReach;
        if (people != null) people.Throwing = shade != null;
    }

    // ---- The sky (RunSky, 2026-12-28) ----
    // From Medium up; null: one plain colour
    RunSky sky;

    void MakeSky()
    {
        if (look.sky == 0)
        {
            sky?.Destroy();
            sky = null;
            RunSky.Undress(viewCamera);
            return;
        }
        sky ??= RunSky.Create(sun.transform.forward, night, ExtraModes.Snow);
        sky?.SetUp(look.sky >= 3 ? 2048 : 1024, look.sky >= 2);
    }

    public RunPrints prints;    // the runners' footprints (RunSessionPrints; null: none yet)
    RunMotes motes;     // what floats in the sun between the trees (High, Ultra)

    void MakeMotes()
    {
        int many = night || ExtraModes.Snow ? 0 : RunMotes.For(quality, data != null && data.town != null);
        if (many == 0)
        {
            motes?.Destroy();
            motes = null;
            return;
        }
        motes ??= RunMotes.Create();
        motes?.SetUp(many);
    }

    // The runner's camera, or the one that draws the first pictures behind the loading page, with the sky behind the world
    public void Dress(Camera c)
    {
        if (c != null) sky?.Dress(c);
    }

    // Whether the finished picture is to be worked on (RunFine); and whether it is: then the water is drawn after the picture has
    // been copied, among the see-through things, or it would not be in time for its own reflections
    public bool WantsFine => look.fine;

    public bool FineWater
    {
        set
        {
            if (waterMaterial != null && fineWater != value) waterMaterial.renderQueue = value ? 2600 : TvWorldView.AfterGround;
            fineWater = value;
        }
    }
    bool fineWater;

    RunFoot foot;       // the ground darker close to what stands on it

    void DrawFoot()
    {
        if (foot == null) foot = new RunFoot();
        foot.Step(ToScene(anchorE, anchorN, 0f));
        var at = new Vector2((float)(playerE - anchorE), (float)(playerN - anchorN));
        long what = 17;
        foreach (Piece p in pieces.Values)
            if (p.ready && p.dist < TvFoot.Half + 6f) what = what * 31 + p.ix * 7919L + p.iz;
        if (!foot.Wants(at, what)) return;
        var solids = new List<float[]>();
        var walls = new List<float[]>();
        foreach (Piece p in pieces.Values)
        {
            if (!p.ready || p.dist >= TvFoot.Half + 6f) continue;
            if (p.solids != null) solids.Add(p.solids);
            if (p.walls != null) walls.Add(p.walls);
        }
        foot.Begin(at, what, solids, walls, WallSize);
    }

    // A new map when the runner has come some way or something else stands there now, a part of it in each frame
    void DrawShade()
    {
        if (shade == null || trees == null || (Loading && !rebuilding)) return;
        DrawShade(shade);
        if (farShade != null) DrawShade(farShade);
        if (zoomShade != null && zoomSince > 0f) DrawShade(zoomShade);
    }

    void DrawShade(RunShade shade)
    {
        Vector3 at = viewCamera != null ? viewCamera.transform.position : ToScene(playerE, playerN, HillY(playerE, playerN) + 1.7f);
        float reach = shade.Reach * 1.5f + 40f;
        long what = 17;
        foreach (Piece p in pieces.Values)
        {
            if (!p.ready || p.dist > reach) continue;
            what = what * 31 + p.ix * 7919L + p.iz;
            foreach (Renderer r in p.casters) if (r != null && r.enabled) what = what * 31 + r.GetInstanceID();
        }
        if (shade.Wants(at, what))
        {
            shade.Begin(at, what);
            Matrix4x4 toWorld = transform.localToWorldMatrix;
            bool moved = !toWorld.isIdentity;
            trees.ClearShade();
            things?.ClearShade();
            foreach (Piece p in pieces.Values)
            {
                if (!p.ready || p.dist > reach) continue;
                if (p.treeSet != null) trees.Shade(p.treeSet, shade, at, toWorld, moved);
                if (p.thingSet != null && things != null) things.Shade(p.thingSet, shade, toWorld, moved);
                if (p.coverSet != null && cover != null && quality >= (int)RunSettings.Quality.High) cover.Shade(p.coverSet, shade, at, toWorld, moved);
                p.casters.RemoveAll(r => r == null);
                foreach (Renderer r in p.casters)
                {
                    if (!r.enabled) continue;
                    Bounds b = r.bounds;
                    if (!shade.Holds(b.center, b.extents.magnitude)) continue;
                    var filter = r.GetComponent<MeshFilter>();
                    if (filter == null) continue;
                    Material m = r.sharedMaterial;
                    shade.One(filter.sharedMesh, r.transform.localToWorldMatrix, m == townMaterial ? 2 : m == atlasMaterial ? 1 : 0);
                }
            }
            ShadeMasts(shade, reach);
            trees.GiveShade(shade);
            things?.GiveShade(shade);
            cover?.GiveShade(shade);
        }
        shade.Step(false);
    }

    float surfaceGrain = 1f;

    void MakeTrees()
    {
        // The trees as copies of a few (null: this computer can't, the pieces make tree meshes)
        trees?.Destroy();
        trees = RunTrees.Create(quality, atlasMaterial, look.shadows > 0);
        if (trees != null) trees.standing = shade != null;
        else if (shade != null)
        {
            // (trees that are not copies throw their shadows Unity's way)
            shade.Destroy();
            shade = null;
            farShade?.Destroy();
            farShade = null;
            SunShadowMap(sun, look.shadows >= 2 && !plainShadows);
            QualitySettings.shadowDistance = ShadowReach;
        }
        tufts?.Destroy();
        tufts = RunTufts.Create(quality, atlasMaterial);
        cover?.Destroy();
        cover = RunCover.Create(quality, atlasMaterial);
        things?.Destroy();
        things = data.town != null || data.suburbs != null ? RunThings.Create(atlasMaterial, look.shadows > 0) : null;
        if (things != null) things.standing = shade != null;
        if (trees != null)
        {
            ReachTrees();
            Debug.Log("RunWorld: trees drawn as copies");
        }
    }

    // ---- Zoomed in (2026-12-29, Anders: as sharp as the computer can when one zooms in, neither slower nor faster than without) ----
    // A picture z times as narrow shows a wedge of the world 1/z as wide. Every level of detail then goes sqrt(z) times as far
    // out: the wedge holds as many trees, tufts, houses and shadows as the whole picture did. What is made for it (undergrowth, the
    // full houses) is made by the same calm queue as while running, only within the wedge, and comes into sight outwards.
    const float PlainFov = 62f;
    float zoomFar = 1f, zoomStep = 1f;      // how much further out; the same in steps of an eighth
    float tuftReach, tuftClear;             // where the undergrowth ends now, and how far out all of it has been made
    float zoomSince;                        // how long it has been zoomed in (below 0: not)
    Vector2 zoomWay;                        // which way it looks, and half the picture's width as an angle
    float zoomHalf;

    void EaseZoom()
    {
        float want = 1f;
        if (viewCamera != null && viewCamera.isActiveAndEnabled)
        {
            float high = Mathf.Tan(viewCamera.fieldOfView * 0.5f * Mathf.Deg2Rad), z = Mathf.Tan(PlainFov * 0.5f * Mathf.Deg2Rad) / Mathf.Max(0.01f, high);
            if (z > 1.04f) want = Mathf.Sqrt(Mathf.Min(z, 6f));
            Vector3 way = transform.InverseTransformDirection(viewCamera.transform.forward);
            zoomWay = new Vector2(way.x, way.z).normalized;
            zoomHalf = Mathf.Atan(high * viewCamera.aspect) * Mathf.Rad2Deg;
        }
        zoomSince = want > 1f ? Mathf.Max(0f, zoomSince) + Time.unscaledDeltaTime : -1f;
        if (want != zoomFar)
        {
            zoomFar = want;
            if (trees != null) TreesZoom();
        }
        if (cover != null) cover.Further = zoomFar;
        float step = Mathf.Max(1f, Mathf.Floor(zoomFar * 8f + 0.01f) / 8f);
        if (step != zoomStep)
        {
            zoomStep = step;
            if (things != null) things.Further = step;
            // The bark's, the walls' and the ground's relief
            atlasMaterial.SetFloat("_BumpFar", look.reliefFar * step);
            groundMaterial.SetFloat("_ReliefFar", look.reliefFar * step);
            if (townMaterial != null) townMaterial.SetFloat("_BumpFar", look.reliefFar * step);
            trees?.SyncMaterials();
        }
        // The undergrowth as far out as it has been made in the wedge, spreading outwards
        float plain = Mathf.Max(8f, look.detail - 2f), to = zoomFar > 1f ? Mathf.Clamp(tuftClear, plain, plain * zoomFar) : plain;
        tuftReach = tuftReach < plain ? plain : Mathf.MoveTowards(tuftReach, to, Time.unscaledDeltaTime * (to > tuftReach ? 45f : 160f));
        ZoomShade();
    }

    // How far out a piece counts as (see above). turned a little away it goes on being near, so looking about makes nothing anew
    float SeenFrom(Piece p, float half)
    {
        if (zoomFar <= 1f)
        {
            p.zoomIn = false;
            return p.dist;
        }
        float x = (float)(p.ce - playerE), z = (float)(p.cn - playerN), d = Mathf.Sqrt(x * x + z * z), r = half * 1.42f;
        float off = d <= r ? 0f : Mathf.Max(0f, Vector2.Angle(zoomWay, new Vector2(x, z)) - Mathf.Asin(r / d) * Mathf.Rad2Deg);
        p.zoomIn = off < zoomHalf + (p.zoomIn ? 18f : 3f);
        return p.zoomIn ? p.dist / zoomFar : p.dist;
    }

    // Shadows further out: a second map for as long as it is zoomed in (Ultra has one always). Its first drawing is spread over some
    // tenths of a second, and the shadows then come outwards
    RunShade zoomShade;
    float zoomShadeReach;

    void ZoomShade()
    {
        bool wanted = zoomSince > 0.3f && zoomFar > 1.2f && shade != null && farShade == null && !night;
        if (wanted && zoomShade == null)
        {
            zoomShade = shade.Further(atlasMaterial, townMaterial);
            zoomShade.Calm = true;
            zoomShade.SetUp(Mathf.Min(look.standingReach * 2.3f, look.view), look.shadows >= 2 ? 4096 : 2048);
            zoomShadeReach = 0f;
        }
        if (zoomShade == null) return;
        if (shade == null || farShade != null || (!wanted && zoomShadeReach <= look.standingReach * 0.8f && zoomSince < 0f && Time.unscaledTime > zoomShadeUntil))
        {
            zoomShade.Destroy();
            zoomShade = null;
            return;
        }
        if (wanted) zoomShadeUntil = Time.unscaledTime + 6f;
        float to = wanted && zoomShade.Has ? look.standingReach * zoomFar : 0f;
        float from = look.standingReach * 0.7f;
        if (to > 0f) zoomShadeReach = Mathf.MoveTowards(Mathf.Max(from, zoomShadeReach), to, Time.unscaledDeltaTime * 60f);
        else if (zoomSince < 0f)
        {
            // Zoomed out: in again to where the nearer map holds
            zoomShadeReach = Mathf.MoveTowards(zoomShadeReach, 0f, Time.unscaledDeltaTime * 250f);
            if (zoomShadeReach < from) zoomShadeReach = 0f;
        }
        zoomShade.ShowTo(zoomShadeReach);
    }

    float zoomShadeUntil;

    // How far each level of the trees goes, by the graphics level and the view distance
    void ReachTrees()
    {
        // The finest trees only right round the runner; shadows only as far as they are drawn (RunTrees)
        // 2026-11-26: the finest trees to 20 m on Ultra, 15 m on High (Anders: Ultra need not have full detail at 20 m) (on Low and Medium the trees are one level
        // out to the near distance anyway); the trees' shadows only to 50 m (70 on Ultra)
        trees.shadowReach = Mathf.Min(look.shadowDistance + 4f, quality >= (int)RunSettings.Quality.High ? 70f : 50f);
        // The changes between the levels are gradual over a stretch: longest on Ultra (2026-11-26, Anders: start
        // a little earlier and take a longer stretch)
        trees.fullBand = quality >= (int)RunSettings.Quality.High ? 14f : 10f;
        trees.nearBand = quality >= (int)RunSettings.Quality.High ? 35f : quality >= 1 ? 15f : 10f;
        trees.fullReach = quality >= (int)RunSettings.Quality.High ? look.fullTrees
            : Mathf.Min(look.near, look.shadows > 0 ? trees.shadowReach : look.near);
        // The plainer trees out to 70 m on High, 100 on Ultra (2026-12-23: were 96 and 130; pictures of both compared, no
        // difference to be seen since each tree is the same one at every level), the plainest where a tree is some
        // hundred dots high
        trees.nearReach = Mathf.Min(look.near, quality >= (int)RunSettings.Quality.High ? look.plainerTrees : 70f);
        trees.distantReach = quality >= (int)RunSettings.Quality.High ? look.plainestTrees : 110f;
        // On Low the full trees reach 20 m past the near distance, so the change to the plain far shapes (which lack
        // the side sprays and thin branches) comes where the fog has begun, not right in front of the runner
        // (2026-11-26, Anders: on Low some branches were half see-through at first and then came)
        if (quality <= (int)RunSettings.Quality.Low)
        {
            trees.nearReach = look.near + 20f;
            trees.nearBand = 15f;
        }
        // Fewer far trees further out (2026-11-26, Anders: 8 000-10 000 far trees on Ultra): all of them up to
        // 40 % of the view, a third of them at 90 %, each fading out on its share of the pixels
        // (2026-12-23: as many on every graphics level, and none taken away within 130 m: on Low they thinned out from 60 m,
        // which let a control be seen through the forest earlier than on High)
        trees.farThinStart = Mathf.Max(130f, look.view * 0.4f);
        trees.farThinEnd = Mathf.Max(trees.farThinStart + 60f, look.view * 0.9f);
        trees.farThinShare = 0.33f;
        trees.SyncMaterials();
        plainTrees = new float[] { trees.fullReach, trees.nearReach, trees.distantReach, trees.farThinStart, trees.farThinEnd };
        TreesZoom();
    }

    float[] plainTrees;

    void TreesZoom()
    {
        if (plainTrees == null) return;
        trees.fullReach = plainTrees[0] * zoomFar;
        trees.nearReach = plainTrees[1] * zoomFar;
        trees.distantReach = plainTrees[2] * zoomFar;
        trees.farThinStart = plainTrees[3] * zoomFar;
        trees.farThinEnd = plainTrees[4] * zoomFar;
    }

    // ---- A new graphics level in the middle of a race (2026-11-26, Anders: changing it did nothing until the next
    // race; it should count at once) ----
    // Everything that depends on the level is set again and the pieces are built anew round the runner, nearest
    // first and quickly (as while loading); until a piece is ready the ground is the map's own heights.

    bool rebuilding;
    float nextLevelCheck;

    public void ChangeQuality()
    {
        int q = (int)RunSettings.Level;
        if (q == quality) return;
        quality = q;
        look = RunSettings.Current;
        zoomStep = 1f;      // (EaseZoom sets the relief again)
        atlasMaterial.SetFloat("_Wind", quality == 0 ? 0f : 1f);
        TvWorldView.SharpBark(atlasMaterial, quality >= 2);
        atlasMaterial.SetFloat("_BumpFar", look.reliefFar);
        groundMaterial.SetFloat("_ReliefFar", look.reliefFar);
        atlasMaterial.SetFloat("_Surface", quality == 0 ? 0f : surfaceGrain);
        if (townMaterial != null) townMaterial.SetFloat("_BumpFar", look.reliefFar);
        if (waterMaterial != null) waterMaterial.SetFloat("_Fine", quality == 0 ? 0f : 1f);
        SetFogs();
        if (sun != null) sun.shadows = SunShadows;
        QualitySettings.shadowDistance = ShadowReach;
        if (night)
        {
            QualitySettings.pixelLightCount = 1 + OtherLampLights;
            foreach (Light l in lampLights) if (l != null) SetUpLamp(l);
        }
        QualitySettings.shadows = look.shadows == 0 ? ShadowQuality.Disable : look.shadows == 1 ? ShadowQuality.HardOnly : ShadowQuality.All;
        MakeShade();
        MakeSky();
        MakeMotes();
        if (savedMipLimit >= 0) QualitySettings.globalTextureMipmapLimit = quality <= (int)RunSettings.Quality.Low ? Math.Max(1, savedMipLimit) : savedMipLimit;
        SlantedTextures();
        if (people != null) people.Init(look.shadows > 0, ExtraModes.Snow);
        if (viewCamera != null)
        {
            viewCamera.farClipPlane = look.view + 20f;
            viewCamera.allowMSAA = look.msaa > 1;
        }
        MakeTrees();
        MastsAgain();
        foreach (Piece p in pieces.Values) Drop(p);
        pieces.Clear();
        hiddenPieces.Clear();
        rebuilding = true;
        Loading = true;
        nextPlan = 0f;
        Debug.Log("RunWorld: graphics changed to " + RunSettings.QualityName((RunSettings.Quality)quality) + " during the race");
    }

    // Only the view distance changed: the pieces that are there stay, the fog and what is thinned out far off go by the
    // new one, and Plan builds the pieces further out or drops them
    float lastWantedView = -1f;

    void ChangeView()
    {
        look = RunSettings.Current;
        SetFogs();
        if (viewCamera != null) viewCamera.farClipPlane = look.view + 20f;
        if (trees != null) ReachTrees();
        MakeShade();   // (the shadows reach no further than the view)
        nextPlan = 0f;
    }

    void SetFogs()
    {
        foreach (Material m in new[] { plainMaterial, groundMaterial, pavedMaterial, atlasMaterial, townMaterial, waterMaterial })
        {
            if (m == null) continue;
            // The fog thickens towards the view distance, where the world ends
            m.SetFloat("_FogStart", look.view * 0.3f);
            m.SetFloat("_FogEnd", look.view * 0.96f);
        }
        if (people != null) people.SetFog(look.view * 0.3f, look.view * 0.96f);
        // (a town's streets have clearer air than the forest)
        Shader.SetGlobalVector(MistId, new Vector4(data != null && data.town != null ? 0.16f : 0.42f, 75f, 14f, 0f));
        // The end of the map lies in fog: it thickens over the last EdgeFog metres inside the edge the player drew at the
        // import (or the map's rectangle), so the ground is never seen to stop against the sky (2026-12-31, Anders)
        if (data?.layer != null && MakeEdgeFog(data.layer))
            Shader.SetGlobalVector(EdgeFogId, new Vector4(EdgeFog, 15f, 70f, 1f));
        else Shader.SetGlobalVector(EdgeFogId, Vector4.zero);
        // (and a town's streets are light enough already; the forest's shade is lifted to what it is in photos, less over snow, which
        // would lose its shadows)
        Shader.SetGlobalFloat(WoodLightId, data != null && data.town != null ? 0f : ExtraModes.Snow ? WoodLight * 0.3f : WoodLight);
    }

    public static readonly int MistId = Shader.PropertyToID("_TvMist");
    static readonly int EdgeId = Shader.PropertyToID("_TvEdge"), EdgeFogId = Shader.PropertyToID("_TvEdgeFog"), EdgeTexId = Shader.PropertyToID("_TvEdgeTex");
    const float EdgeFog = 150f;         // m inside the map's edge where the fog starts to thicken
    Texture2D edgeTex;

    // How far inside the map's edge each place lies, as a small picture over the map (8 m or more a pixel), made once
    bool MakeEdgeFog(MapImport.WorldLayer layer)
    {
        double minE = layer.minE, minN = layer.minN, maxE = layer.minE + layer.cols * layer.cell, maxN = layer.minN + layer.rows * layer.cell;
        if (edgeTex == null)
        {
            float px = (float)Math.Max(8.0, Math.Max(maxE - minE, maxN - minN) / 512.0);
            int w = Math.Max(2, (int)Math.Ceiling((maxE - minE) / px)), h = Math.Max(2, (int)Math.Ceiling((maxN - minN) / px));
            byte[] inside = EdgeFogPicture(layer.edge, minE, minN, maxE, maxN, w, h, px, EdgeFog);
            edgeTex = new Texture2D(w, h, TextureFormat.R8, false, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = "Map edge fog" };
            edgeTex.LoadRawTextureData(inside);
            edgeTex.Apply(false, true);
        }
        Vector3 lo = ToScene(minE, minN, 0f), hi = ToScene(maxE, maxN, 0f);
        Shader.SetGlobalVector(EdgeId, new Vector4(lo.x, lo.z, hi.x, hi.z));
        Shader.SetGlobalTexture(EdgeTexId, edgeTex);
        return true;
    }

    // For each pixel (rows from the south): 255 when it lies reach metres or more inside both the map's rectangle and the
    // drawn edge (edge: e, n pairs, closed; null = the rectangle only), down to 0 at the edge and outside
    public static byte[] EdgeFogPicture(float[] edge, double minE, double minN, double maxE, double maxN, int w, int h, float px, float reach)
    {
        var result = new byte[w * h];
        int corners = edge != null && edge.Length >= 6 ? edge.Length / 2 : 0;
        for (int j = 0; j < h; j++)
        {
            double n = minN + (j + 0.5) * px;
            for (int i = 0; i < w; i++)
            {
                double e = minE + (i + 0.5) * px;
                double d = Math.Min(Math.Min(e - minE, maxE - e), Math.Min(n - minN, maxN - n));
                if (corners > 0 && d > 0)
                {
                    bool inside = false;
                    double best = double.MaxValue;
                    for (int a = 0, b = corners - 1; a < corners; b = a++)
                    {
                        double ax = edge[a * 2], ay = edge[a * 2 + 1], bx = edge[b * 2], by = edge[b * 2 + 1];
                        if ((ay > n) != (by > n) && e < (bx - ax) * (n - ay) / (by - ay) + ax) inside = !inside;
                        double dx = bx - ax, dy = by - ay, len = dx * dx + dy * dy;
                        double t = len > 0 ? Math.Max(0, Math.Min(1, ((e - ax) * dx + (n - ay) * dy) / len)) : 0;
                        double qx = ax + t * dx - e, qy = ay + t * dy - n;
                        best = Math.Min(best, qx * qx + qy * qy);
                    }
                    d = inside ? Math.Min(d, Math.Sqrt(best)) : 0;
                }
                result[j * w + i] = (byte)Math.Round(255 * Math.Max(0.0, Math.Min(1.0, d / reach)));
            }
        }
        return result;
    }
    const float WoodLight = 0.85f;      // how much more light in the forest's shade by day than the sky alone (TvNight.cginc)
    static readonly int WoodLightId = Shader.PropertyToID("_TvWoodLight");

    // The sky behind the world: nearly black in a night race (Night-O)
    public static Color SkyColor => ExtraModes.Night ? NightLight.Sky : Sky;

    // ---- Night-O (2026-12-06) ----
    // At night the sun is only a faint moon (TvNight.cginc) without shadows. The light comes from the headlamps: the
    // player's own and those of the nearest runners in a mass start are real spot lights that throw shadows (2026-12-06,
    // Anders: the headlamp's light should make shadows, the others' lamps too), drawn in the shaders' own lamp pass;
    // any further runners' lamps are summed in the shaders and the street lamps looked up there (NightLight), without shadows.
    bool night;
    LightShadows SunShadows => night || look.shadows == 0 ? LightShadows.None : look.shadows == 1 ? LightShadows.Hard : LightShadows.Soft;
    // The headlamps' shadows reach a little further than the sun's on Medium (the lamp lights 40-60 m)
    // (with RunShade Unity's own shadows are only the people's)
    float ShadowReach => night && look.shadows > 0 ? Mathf.Max(look.shadowDistance, 50f) : shade != null ? Mathf.Min(look.shadowDistance, look.fine ? 55f : PeopleShadows) : look.shadowDistance;
    const float PeopleShadows = 30f;
    // One shadow map for the whole shadow distance, read straight by the shaders (TvShadow.cginc, 2026-12-22): 4 cm a dot
    // out to 60 m on High, where the two cascades had 5 cm close by and 14 cm further out. Every tree is drawn once
    // into it, not once for every cascade.
    public static void SunShadowMap(Light sun, bool sharp)
    {
        QualitySettings.shadowCascades = 1;
        QualitySettings.shadowResolution = sharp ? ShadowResolution.VeryHigh : ShadowResolution.High;
        if (sun != null) sun.shadowCustomResolution = sharp ? 4096 : 2048;
    }

    // How far round the eyes lamps count, and how many the shaders sum (fewer on Low and Medium)
    const float NightLightReach = 120f;
    int NightLightCount => quality <= (int)RunSettings.Quality.Low ? 6 : quality == (int)RunSettings.Quality.Medium ? 10 : NightLight.MaxLights;
    // How many other runners' lamps are real lights with shadows (each one draws the world near it once more)
    int OtherLampLights => quality <= (int)RunSettings.Quality.Low ? 1 : quality == (int)RunSettings.Quality.Medium ? 2 : quality == (int)RunSettings.Quality.High ? 3 : 5;
    int savedPixelLights = -1;
    // [0] the player's own lamp, then the others'
    readonly List<Light> lampLights = new List<Light>();
    readonly List<TvStickFigure> lampFigures = new List<TvStickFigure>();
    static readonly Comparison<TvStickFigure> NearerLamp = (a, b) => a.lampDistance.CompareTo(b.lampDistance);

    // The player's own lamp now (2026-12-28, RunSessionLamp sets them every frame): what light it is (the lantern's match
    // while it is lit), how strong (0: out), and where it is and shines, seen from the eyes
    public LampKind ownLight = LampKind.Race;
    public float ownLevel = 1f;
    public Vector3 ownLightAt = HeadlampAt, ownLightWay = Vector3.forward;
    public static readonly Vector3 HeadlampAt = new Vector3(0f, 0.12f, 0.08f);

    // The light of a lamp with a beam: how strong, wide and far (NightLamps). A flame's light has no shadows and is only
    // summed in the shaders
    static void Shine(Light l, LampKind kind, Vector3 at, Quaternion turn)
    {
        NightLamps.Spec s = NightLamps.Of(kind);
        l.range = s.reach;
        l.spotAngle = s.angle;
        l.color = s.color;
        // (the project's lights count their intensity before the step to linear light, GraphicsSettings' m_LightsUseLinearIntensity
        // 0: given 2, the ground and the stones got 4.6 while the trees and the undergrowth, summed in the shaders, got 2)
        l.intensity = Mathf.Pow(s.strength, 1f / 2.2f);
        l.transform.SetPositionAndRotation(at, turn);
        l.enabled = true;
    }

    void SetUpLamp(Light l)
    {
        l.type = LightType.Spot;
        l.shadows = look.shadows == 0 ? LightShadows.None : look.shadows <= 1 ? LightShadows.Hard : LightShadows.Soft;
        l.shadowStrength = 1f;
        // (2026-12-18, Anders: a crackle of light and dark on the people's faces and hands at the edge of the beam: the
        // shadow of a surface on itself where the light comes in at a slant; pushed off more)
        l.shadowBias = 0.08f;
        l.shadowNormalBias = 0.9f;
        l.shadowNearPlane = 0.25f;
        l.shadowResolution = look.shadows >= 3 ? LightShadowResolution.High : LightShadowResolution.Medium;
        // never the hands holding the map (they are lit as by day) nor the tree pictures being taken
        l.cullingMask = ~((1 << RunMap.HandLayer) | (1 << 29));
        l.renderMode = LightRenderMode.ForcePixel;
    }

    Light Lamp(int i)
    {
        while (lampLights.Count <= i)
        {
            var go = new GameObject(lampLights.Count == 0 ? "Own headlamp" : "Headlamp " + lampLights.Count);
            go.transform.SetParent(transform, false);
            Light l = go.AddComponent<Light>();
            SetUpLamp(l);
            lampLights.Add(l);
        }
        return lampLights[i];
    }

    // Just before the runner's eyes draw, so the lamps sit exactly where the heads are this frame
    void NightBeforeDraw(Camera c)
    {
        if (!night || c == null || c != viewCamera) return;
        Transform eyes = c.transform;
        Vector3 around = eyes.position;
        NightLight.Begin(around, NightLightReach, NightLightCount);
        // The own lamp: a headlamp sits a little above and in front of the eyes (so its shadows just show), tilted down
        // (also summed in the shaders, for the instanced trees and undergrowth the lamp pass does not reach)
        Light own = Lamp(0);
        NightLamps.Spec spec = NightLamps.Of(ownLight);
        bool beam = spec.Beam && ownLevel > 0f;
        Vector3 from = eyes.TransformPoint(ownLightAt);
        Quaternion way = Quaternion.AngleAxis(spec.tilt, eyes.right) * Quaternion.LookRotation(eyes.TransformDirection(ownLightWay), eyes.up);
        NightLight.OwnLamp(ownLight, from, way * Vector3.forward, ownLevel, beam);
        if (beam) Shine(own, ownLight, from, way);
        else own.enabled = false;
        // Night is always handed to the shaders at the end, also if something below goes wrong: an error here once
        // left the whole world lit by day in the second race of a lobby (2026-12-08, Anders)
        try
        {
            // The town's street lamps, as far as one sees (NightLight.StreetLamps: made again now and then)
            if (NightLight.StreetOld(this, lampVersion, around, look.view))
            {
                streetLamps.Clear();
                foreach (Piece p in pieces.Values)
                    if (p.lamps != null) foreach (Vector3 lamp in p.lamps) streetLamps.Add(transform.TransformPoint(lamp));
                NightLight.StreetLamps(this, lampVersion, around, look.view, streetLamps);
                LampDots(around);
            }
            // What falls out through the lit windows (WindowLights: made again now and then)
            windowLights ??= new WindowLights();
            windowLights.Show(windowVersion, transform.InverseTransformPoint(around), transform.position, gatherWindows ??= GatherWindows);
            // The other runners: the nearest get real lamps with shadows, the rest are summed in the shaders.
            // Figures left over from an earlier race (their objects went with that scene) are dropped first.
            TvStickFigure.PruneLit();
            lampFigures.Clear();
            foreach (TvStickFigure f in TvStickFigure.Lit)
            {
                Transform root = f.Root;
                if (root == null || !root.IsChildOf(transform) || !root.gameObject.activeInHierarchy) continue;
                f.lampDistance = (f.LampPosition - around).sqrMagnitude;
                lampFigures.Add(f);
                f.FaceGlow(around);
            }
            lampFigures.Sort(NearerLamp);
            int real = 0;
            for (int i = 0; i < lampFigures.Count; i++)
            {
                TvStickFigure f = lampFigures[i];
                if (real < OtherLampLights && NightLamps.Of(f.Lamp).Beam)
                {
                    Shine(Lamp(++real), f.Shines, f.LampPosition, Quaternion.LookRotation(f.LampForward, Vector3.up));
                    NightLight.AddLamp(f.Shines, f.LampPosition, f.LampForward, true);
                }
                else NightLight.AddLamp(f.Shines, f.LampPosition, f.LampForward);
            }
            for (int i = real + 1; i < lampLights.Count; i++) lampLights[i].enabled = false;
        }
        catch (Exception e)
        {
            if (!nightErrorLogged) Debug.LogWarning("RunWorld: night lights: " + e.Message);
            nightErrorLogged = true;
        }
        finally
        {
            NightLight.End();
        }
    }
    // The posts themselves are drawn no further than the other street things: beyond that each lamp is a small dot of
    // light, so a lit street is seen to its end. One mesh of quads turned to the runner, made with the lamps' map.
    GameObject lampDots;
    Mesh lampDotMesh;
    readonly List<Vector3> dotCorners = new List<Vector3>();
    readonly List<Vector2> dotUvs = new List<Vector2>();
    readonly List<Color32> dotColors = new List<Color32>();
    readonly List<int> dotTriangles = new List<int>();

    void LampDots(Vector3 around)
    {
        if (lampDots == null)
        {
            lampDots = new GameObject("Street lamps far off");
            lampDots.transform.SetParent(transform, false);
            lampDotMesh = new Mesh { name = "Street lamps far off", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            lampDots.AddComponent<MeshFilter>().sharedMesh = lampDotMesh;
            var r = lampDots.AddComponent<MeshRenderer>();
            r.sharedMaterial = NightLight.GlowMaterial();
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
        }
        dotCorners.Clear(); dotUvs.Clear(); dotColors.Clear(); dotTriangles.Clear();
        foreach (Vector3 l in streetLamps)
        {
            Vector3 to = l - around;
            float d = to.magnitude;
            if (d < 30f || d > look.view) continue;
            Vector3 side = Vector3.Cross(Vector3.up, to).normalized, up = Vector3.Cross(to, side).normalized;
            float size = 0.22f + d * 0.0035f;
            // (none close by, where the lantern's own glass shines; dimmer far off)
            float strength = Mathf.Clamp01((d - 30f) / 30f) * Mathf.Lerp(0.85f, 0.35f, d / look.view);
            var colour = new Color32(255, 214, 150, (byte)(strength * 255f));
            int n = dotCorners.Count;
            for (int k = 0; k < 4; k++)
            {
                float a = k == 0 || k == 3 ? -1f : 1f, b = k < 2 ? -1f : 1f;
                dotCorners.Add(transform.InverseTransformPoint(l + (side * a + up * b) * size));
                dotUvs.Add(new Vector2(a * 0.5f + 0.5f, b * 0.5f + 0.5f));
                dotColors.Add(colour);
            }
            dotTriangles.Add(n); dotTriangles.Add(n + 2); dotTriangles.Add(n + 1);
            dotTriangles.Add(n); dotTriangles.Add(n + 3); dotTriangles.Add(n + 2);
        }
        lampDotMesh.Clear();
        lampDotMesh.SetVertices(dotCorners);
        lampDotMesh.SetUVs(0, dotUvs);
        lampDotMesh.SetColors(dotColors);
        lampDotMesh.SetTriangles(dotTriangles, 0);
    }
    bool nightErrorLogged;
    // The light out of the lit windows round the runner; the version goes up when a piece with houses comes or goes
    WindowLights windowLights;
    int windowVersion;
    Action<List<float>, List<float>> gatherWindows;

    void GatherWindows(List<float> windows, List<float> walls)
    {
        foreach (Piece p in pieces.Values)
        {
            if (p.world == null || p.world.windowWalls.Count == 0) continue;
            Vector3 at = ToScene(p.ce, p.cn, 0f);
            List<float> w = p.world.windows, b = p.world.windowWalls;
            for (int i = 0; i + TvWindowLight.Size <= w.Count; i += TvWindowLight.Size)
            {
                windows.Add(w[i] + at.x); windows.Add(w[i + 1] + at.y); windows.Add(w[i + 2] + at.z);
                for (int k = 3; k < TvWindowLight.Size; k++) windows.Add(w[i + k]);
            }
            for (int i = 0; i + TvWindowLight.WallSize <= b.Count; i += TvWindowLight.WallSize)
            {
                walls.Add(b[i] + at.x); walls.Add(b[i + 1] + at.z); walls.Add(b[i + 2] + at.x); walls.Add(b[i + 3] + at.z);
                walls.Add(b[i + 4] + at.y); walls.Add(b[i + 5] + at.y);
            }
        }
    }

    int lampVersion;                                            // goes up when a piece's street lamps come or go
    readonly List<Vector3> streetLamps = new List<Vector3>();
    public float ViewDistance => look.view;
    public int Msaa => look.msaa;

    void OnDestroy()
    {
        if (night)
        {
            Camera.onPreCull -= NightBeforeDraw;
            NightLight.Off();
            windowLights?.Destroy();
            if (lampDotMesh != null) Destroy(lampDotMesh);
            if (savedPixelLights >= 0) QualitySettings.pixelLightCount = savedPixelLights;
        }
        if (gcSliceSaved) UnityEngine.Scripting.GarbageCollector.incrementalTimeSliceNanoseconds = savedGcSlice;
        Shader.SetGlobalVector(ThinId, Vector4.zero);
        Shader.SetGlobalVector(MistId, Vector4.zero);
        Shader.SetGlobalVector(EdgeFogId, Vector4.zero);
        if (edgeTex != null) Destroy(edgeTex);
        Shader.SetGlobalFloat(WoodLightId, 0f);
        zoomShade?.Destroy();
        farShade?.Destroy();
        farShade = null;
        shade?.Destroy();
        shade = null;
        RunSky.Undress(viewCamera);
        sky?.Destroy();
        sky = null;
        motes?.Destroy();
        motes = null;
        prints?.Destroy();
        prints = null;
        foot?.Destroy();
        foot = null;
        probe?.Dispose();
        probe = null;
        QualitySettings.shadowDistance = savedShadowDistance;
        if (savedMipLimit >= 0) QualitySettings.globalTextureMipmapLimit = savedMipLimit;
        QualitySettings.shadows = savedShadows;
        QualitySettings.shadowCascades = savedCascades;
        QualitySettings.shadowResolution = savedResolution;
        QualitySettings.shadowProjection = savedProjection;
        if (anisoSaved)
        {
            QualitySettings.anisotropicFiltering = savedAniso;
            Texture.SetGlobalAnisotropicFilteringLimits(-1, -1);
        }
        if (people != null) people.Closing();
        DropMasts();
        foreach (Piece p in pieces.Values) Drop(p);
        pieces.Clear();
        if (plainMaterial != null) Destroy(plainMaterial);
        if (groundMaterial != null) Destroy(groundMaterial);
        if (pavedMaterial != null) Destroy(pavedMaterial);
        if (atlasMaterial != null) Destroy(atlasMaterial);
        if (townMaterial != null) Destroy(townMaterial);
        if (waterMaterial != null) Destroy(waterMaterial);
        trees?.Destroy();
        tufts?.Destroy();
        cover?.Destroy();
        things?.Destroy();
    }

    // ---- Map points and the scene ----

    public Vector3 ToScene(double e, double n, float y) => Origin + new Vector3((float)(e - anchorE), y, (float)(n - anchorN));

    public void FromScene(Vector3 p, out double e, out double n)
    {
        e = anchorE + (p.x - Origin.x);
        n = anchorN + (p.z - Origin.z);
    }

    // The height of the ground (y above the base height), with the bumps, ditches and cliffs of the piece when it is built
    public float GroundY(double e, double n)
    {
        int ix = (int)Math.Floor((e - anchorE) / PieceSize), iz = (int)Math.Floor((n - anchorN) / PieceSize);
        if (pieces.TryGetValue(Key(ix, iz), out Piece p) && p.world != null)
        {
            float x = (float)(e - p.ce), z = (float)(n - p.cn);
            float g = p.world.HeightAt(x, z);
            // On a cliff's rock top: its top is the ground, not the step hidden under it (2026-11-26, Anders on Fossum)
            if (p.world.caps.Count > 0 && p.world.CapAt(x, z, out float cap) && cap > g) g = cap;
            // Beside a tunnel, over its walls: the top of its slab (the ground under it rises behind the walls)
            if (p.world.tunnels.Count > 0)
            {
                TunnelSpot s = Tunnel(e, n);
                if (s.slab) return Mathf.Max(g, s.roof);
                // In a deck's passage: its floor, flat right across to its walls (the ground grid sloped up the last
                // metre, and a runner walked up into the wall, 2026-12-04)
                if (s.deck && s.inside && !s.edge) return s.floor;
            }
            return g;
        }
        return terrain.MapHeight(e, n) - baseHeight;
    }

    // Asphalt or paving drawn at the place (TvWorld.paved: the nearest ground corner of its piece)
    public bool PavedAt(double e, double n)
    {
        int ix = (int)Math.Floor((e - anchorE) / PieceSize), iz = (int)Math.Floor((n - anchorN) / PieceSize);
        if (!pieces.TryGetValue(Key(ix, iz), out Piece p) || p.world == null || p.world.paved == null) return false;
        int size = p.world.size, r = (int)p.world.radius;
        int i = (int)Math.Round(e - p.ce) + r, j = (int)Math.Round(n - p.cn) + r;
        if (i < 0 || j < 0 || i >= size || j >= size) return false;
        return p.world.paved[j * size + i];
    }

    // On the bare sand and gravel of a lake's beach (TvWorld.beach: the nearest ground corner of its piece)
    public bool BeachAt(double e, double n)
    {
        int ix = (int)Math.Floor((e - anchorE) / PieceSize), iz = (int)Math.Floor((n - anchorN) / PieceSize);
        if (!pieces.TryGetValue(Key(ix, iz), out Piece p) || p.world == null || p.world.beach == null) return false;
        int size = p.world.size, r = (int)p.world.radius;
        int i = (int)Math.Round(e - p.ce) + r, j = (int)Math.Round(n - p.cn) + r;
        return i >= 0 && j >= 0 && i < size && j < size && p.world.beach[j * size + i];
    }

    // Out in a town's lake, where the ground lies well under its surface (TvWorld.lake). Beside a bridge the 2D grid's 2 m
    // cells are open a little way out from the deck, and a runner stood in the water there (2026-12-23, Anders)
    public bool InLake(double e, double n)
    {
        int ix = (int)Math.Floor((e - anchorE) / PieceSize), iz = (int)Math.Floor((n - anchorN) / PieceSize);
        if (!pieces.TryGetValue(Key(ix, iz), out Piece p) || p.world == null || p.world.lake == null) return false;
        float x = (float)(e - p.ce), z = (float)(n - p.cn);
        int size = p.world.size, r = (int)p.world.radius;
        int i = (int)Math.Round(x) + r, j = (int)Math.Round(z) + r;
        if (i < 0 || j < 0 || i >= size || j >= size) return false;
        float top = p.world.lake[j * size + i];
        return !float.IsNaN(top) && p.world.HeightAt(x, z) < top - 0.3f && !Tunnel(e, n).inside;
    }

    // The height of the ground on a level: over a tunnel (upper), the top of its roof, where the road goes over
    public float GroundY(double e, double n, bool upper)
    {
        if (upper)
        {
            TunnelSpot s = Tunnel(e, n);
            if (s.inside) return Mathf.Max(s.roof, GroundY(e, n));
        }
        return GroundY(e, n);
    }

    // Where a point is to a tunnel of the town (TvWorld.tunnels): inside it (under its roof), between its mouths (on
    // the road over it, or in it), and the height of its roof's top there
    public struct TunnelSpot
    {
        public bool inside, between, slab;     // slab: over the tunnel's wall, beside its inside
        public bool deck;                      // a passage under a deck (TvTown.Deck): the deck round it is real ground
        public bool edge;                      // beside a deck's passage, over its wall: only the roof's level is there
        public float floor;                    // a deck's passage: the height of its floor there
        public float roof;
        public float under;                    // the top of the slab itself (the roof may be the street or the land over it)
        // The tunnel the runner is inside (inside only): its mouth A in map metres, direction, length and half width
        public double ae, an;
        public float ux, uz, len, half;
        public float skewA, skewB, skewReach;  // its mouths' slant (TvWorldBuilder.AlongSlant)
        public bool bendA, bendB;              // a stretch of a bent tunnel: it goes on round a bend there, no mouth
        public bool hall;                      // in an underpass hall: off its floor only through an entrance's way

    }

    const float DeckBand = 2.4f;

    // The ground over a tunnel's roof: through a hill the land, however high; under a street the town's own street, drawn
    // just over the roof laid straight under it (TvWorldBuilder.StreetTop)
    float OverRoof(float roof, bool street, double e, double n)
    {
        float land = terrain.MapHeight(e, n) - baseHeight;
        return Mathf.Max(roof, street ? Mathf.Min(roof + TvWorldBuilder.StreetOver, land) : land);
    }

    public TunnelSpot Tunnel(double e, double n)
    {
        var s = new TunnelSpot();
        int ix = (int)Math.Floor((e - anchorE) / PieceSize), iz = (int)Math.Floor((n - anchorN) / PieceSize);
        if (!pieces.TryGetValue(Key(ix, iz), out Piece p) || p.world == null) return s;
        List<float> t = p.world.tunnels;
        float x = (float)(e - p.ce), z = (float)(n - p.cn);
        // In an underpass hall (TvWorldBuilderHalls): its floor or the street over its roof
        float[] hall = null;
        foreach (float[] h in p.world.halls)
            if (InRing(h, x, z)) { hall = h; break; }
        // On a bridge's deck over open space: its top the one upper level from edge to edge, end to end, whichever of
        // the openings under it a point lies over (2026-12-18, Anders on ML test: invisible walls on the bridge)
        if (hall == null)
            foreach (float[] d in p.world.decks)
                if (OnDeck(d, x, z, out float top))
                {
                    s.inside = true;
                    s.between = true;
                    s.roof = s.under = top;
                    return s;
                }
        for (int i = 0; i + 15 < t.Count; i += 16)
        {
            float dx = x - t[i], dz = z - t[i + 1], along = dx * t[i + 2] + dz * t[i + 3], left = -dx * t[i + 3] + dz * t[i + 2], across = Mathf.Abs(left);
            float len = t[i + 4], half = t[i + 5];
            // Between its mouths as they stand, at a slant where the map draws them so
            along = TvWorldBuilder.AlongSlant(along, left, len, t[i + 13], t[i + 14], t[i + 15]);
            // Under a deck only the passage itself has two levels: the deck beside it is the ground, no invisible strip
            // between the mouths nor a slab over its walls (2026-12-04, Anders at Ängaryd: hard to get on and off the
            // deck, "ta bort den osynliga vägen")
            bool deck = t[i + 9] > 0.5f;
            // The roof's level reaches over the passage's walls to where the deck's ground is at its height (the ground
            // between is a slope on the 1 m grid; it stopped the runner between the ramp and the roof, 2026-12-04)
            if (along < 0f || along > len || across > half + (deck ? DeckBand : 45f)) continue;
            s.deck = deck;
            if (deck)
            {
                s.inside = true;
                s.edge = across > half + 0.1f;
                s.floor = Mathf.Lerp(t[i + 6], t[i + 7], along / Mathf.Max(0.1f, len));
                s.roof = s.under = s.floor + t[i + 8];
                return s;
            }
            s.between = true;
            float flatA = Mathf.Max(0f, t[i + 11] - 1f), flatB = Mathf.Max(0f, t[i + 12] - 1f), share = Mathf.Clamp01((along - flatA) / Mathf.Max(0.1f, len - flatA - flatB));
            if (across <= half + 0.1f)
            {
                s.inside = true;
                s.slab = false;     // (over the wall of another one, or of its own next stretch)
                s.bendA = t[i + 11] > 0.5f; s.bendB = t[i + 12] > 0.5f;
                s.ae = p.ce + t[i]; s.an = p.cn + t[i + 1]; s.ux = t[i + 2]; s.uz = t[i + 3]; s.len = len; s.half = half;
                s.skewA = t[i + 13]; s.skewB = t[i + 14]; s.skewReach = t[i + 15];
                s.roof = Mathf.Lerp(t[i + 6], t[i + 7], share) + t[i + 8] + t[i + 10] * left;
                s.under = s.roof;
                // (through a hill: the land over it)
                if (t[i + 9] < -0.5f) s.roof = OverRoof(s.roof, t[i + 9] < -1.5f, e, n);
                return s;
            }
            if (!deck && hall == null && across <= half + 1.9f)
            {
                s.slab = true;
                s.roof = Mathf.Lerp(t[i + 6], t[i + 7], share) + t[i + 8] + t[i + 10] * Mathf.Clamp(left, -half - 1.6f, half + 1.6f);
                if (t[i + 9] < -0.5f) s.roof = OverRoof(s.roof, t[i + 9] < -1.5f, e, n);
            }
        }
        if (hall != null)
        {
            s.inside = true;
            s.between = true;
            s.hall = true;
            s.slab = false;
            s.roof = s.under = HallTop(hall, x, z);
        }
        return s;
    }

    // The highest the eye may be in a tunnel, a hall or under a bridge at a point: a little under its ceiling (the slab is 0.69 m).
    // Where the ground under a bridge climbs up to it the camera was inside the concrete and saw it from within (2026-12-23,
    // Anders on ML test at 2889,1519: "kan se insidan liksom. Det vill jag inte heller man ska kunna göra med kameran")
    public float EyeUnder(double e, double n)
    {
        TunnelSpot s = Tunnel(e, n);
        return s.inside && !s.edge ? s.under - 0.69f - 0.22f : float.MaxValue;
    }

    // On a bridge deck (TvWorldBuilder.ExportDecks), and the deck's top there
    static bool OnDeck(float[] d, float x, float z, out float top)
    {
        top = 0f;
        float dx = x - d[0], dz = z - d[1], s = dx * d[2] + dz * d[3], across = dx * d[4] + dz * d[5];
        int knots = (d.Length - 10) / 3;
        if (knots < 2 || s < d[10] || s > d[10 + 3 * (knots - 1)]) return false;
        for (int i = 0; i + 1 < knots; i++)
        {
            int a = 10 + 3 * i, b = a + 3;
            if (s > d[b]) continue;
            float f = d[b] - d[a] > 1e-3f ? (s - d[a]) / (d[b] - d[a]) : 0f;
            float lo = d[a + 1] + (d[b + 1] - d[a + 1]) * f, hi = d[a + 2] + (d[b + 2] - d[a + 2]) * f;
            if (across < lo || across > hi) return false;
            top = d[8] + (d[9] - d[8]) * Mathf.Clamp01((s - d[6]) / Mathf.Max(0.5f, d[7] - d[6]));
            return true;
        }
        return false;
    }

    // A hall (TvWorldBuilderHalls.ExportHalls): floor, middle x, z, roof top there, outline x, z, ... (n points,
    // closed), roof top at each outline point
    static int HallPoints(float[] h) => (h.Length - 4) / 3;

    // Inside a hall's outline
    static bool InRing(float[] h, float x, float z)
    {
        bool inside = false;
        int end = 4 + 2 * HallPoints(h);
        for (int i = 4, j = end - 2; i + 1 < end; j = i, i += 2)
        {
            float xi = h[i], zi = h[i + 1], xj = h[j], zj = h[j + 1];
            if ((zi > z) != (zj > z) && x < (xj - xi) * (z - zi) / (zj - zi) + xi) inside = !inside;
        }
        return inside;
    }

    // The top of a hall's roof (the street over it) at a point inside it
    static float HallTop(float[] h, float x, float z)
    {
        int n = HallPoints(h);
        var ring = new float[2 * n];
        var tops = new float[n];
        Array.Copy(h, 4, ring, 0, 2 * n);
        Array.Copy(h, 4 + 2 * n, tops, 0, n);
        return TvWorldBuilder.RingTop(ring, tops, h[3], x, z);
    }

    // Moves a point out of the trunks, stones, houses and poles of the pieces round it
    // feet: the height the runner stands at, if known: by a tunnel or under a bridge's deck only what stands on that
    // level keeps the runner off (2026-12-18, Anders on ML test: running straight over the bridge it jerked left and
    // right over each opening; the posts along the openings' sides on the ground 11 m under it pushed it aside)
    // Everything built keeps the runner off by its own foot and top (TvWorld.blocks), not by which level the ground there is
    // thought to be: solid all the way up, free only over its top (2026-12-23, Anders on ML test at 2900,1509). Returns how
    // deep in a wall the point still lies afterwards (a corner too narrow to stand in); 0: free of them all.
    public float PushOut(ref double e, ref double n, float reach, float feet = float.NaN)
    {
        float x = (float)(e - anchorE), z = (float)(n - anchorN);
        int ix = (int)Math.Floor(x / PieceSize), iz = (int)Math.Floor(z / PieceSize);
        float deep = 0f;
        for (int pass = 0; pass < 3; pass++)
        {
            bool moved = false;
            // A house is built by the piece its middle is in, so a long one reaches two pieces away
            for (int dz = -2; dz <= 2; dz++)
            {
                for (int dx = -2; dx <= 2; dx++)
                {
                    if (!pieces.TryGetValue(Key(ix + dx, iz + dz), out Piece p) || p.walls == null) continue;
                    if (x < p.wallMinX - 1f || x > p.wallMaxX + 1f || z < p.wallMinZ - 1f || z > p.wallMaxZ + 1f) continue;
                    float[] w = p.walls;
                    for (int i = 0; i + WallSize <= w.Length; i += WallSize)
                    {
                        if (!WallPush(w, i, x, z, reach, feet, out float px, out float pz, out float depth)) continue;
                        // (the last time round it only looks: is the runner free of them all now?)
                        if (pass == 2) { deep = Mathf.Max(deep, depth); continue; }
                        x += px;
                        z += pz;
                        moved = true;
                    }
                }
            }
            for (int dz = -1; dz <= 1 && pass < 2; dz++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (!pieces.TryGetValue(Key(ix + dx, iz + dz), out Piece p) || p.solids == null) continue;
                    float[] s = p.solids;
                    for (int i = 0; i + 2 < s.Length; i += 3)
                    {
                        float ox = x - s[i], oz = z - s[i + 1], r = s[i + 2] + reach;
                        if (ox > r || ox < -r || oz > r || oz < -r) continue;
                        float d2 = ox * ox + oz * oz;
                        if (d2 >= r * r) continue;
                        if (OtherLevel(s[i], s[i + 1], feet)) continue;
                        moved = true;
                        float d = Mathf.Sqrt(d2);
                        if (d < 0.001f) { x += r; continue; }
                        x += ox / d * (r - d);
                        z += oz / d * (r - d);
                    }
                }
            }
            if (!moved) break;
        }
        e = anchorE + x;
        n = anchorN + z;
        return deep;
    }

    // A piece's walls for PushOut, WallSize numbers each: ax, az, bx, bz, half its thickness, how far off its face the runner
    // keeps besides its reach, foot at a and b, top at a and b (foot NaN: not known, it stands on the ground there)
    const int WallSize = 10;

    // Whether the step from a to b goes right through a wall. PushOut keeps the runner off them, but where two walls meet
    // or stand close, the one could push the runner through the other and into a house, from where there is no way out
    // (2026-12-31, on Delsjön outside Unity). Out of a house one may always go: its wall (half 0) has the inside on its left.
    public bool IntoWall(double ae, double an, double be, double bn, float feet)
    {
        float x0 = (float)(ae - anchorE), z0 = (float)(an - anchorN), x1 = (float)(be - anchorE), z1 = (float)(bn - anchorN);
        int ix = (int)Math.Floor(x0 / PieceSize), iz = (int)Math.Floor(z0 / PieceSize);
        for (int dz = -2; dz <= 2; dz++)
        {
            for (int dx = -2; dx <= 2; dx++)
            {
                if (!pieces.TryGetValue(Key(ix + dx, iz + dz), out Piece p) || p.walls == null) continue;
                if (x0 < p.wallMinX - 1f || x0 > p.wallMaxX + 1f || z0 < p.wallMinZ - 1f || z0 > p.wallMaxZ + 1f) continue;
                float[] w = p.walls;
                for (int i = 0; i + WallSize <= w.Length; i += WallSize)
                {
                    float ax = w[i], az = w[i + 1], sx = w[i + 2] - ax, sz = w[i + 3] - az;
                    float from = sx * (z0 - az) - sz * (x0 - ax), to = sx * (z1 - az) - sz * (x1 - ax);
                    if (from * to >= 0f || (w[i + 4] < 1e-3f && from > 0f)) continue;
                    float a = (x1 - x0) * (az - z0) - (z1 - z0) * (ax - x0), b = (x1 - x0) * (az + sz - z0) - (z1 - z0) * (ax + sx - x0);
                    if (a * b >= 0f) continue;
                    // (only what stands at the runner's height)
                    if (WallPush(w, i, x0, z0, 1f, feet, out _, out _, out _)) return true;
                }
            }
        }
        return false;
    }

    // How high a runner steps up on a wall's top without being stopped by it, and how high the head is
    const float StepUp = 0.45f, HeadHeight = 1.8f;

    // Whether the runner at (x, z) stands too close to wall i of w, and the shortest way out of it. depth: how far in under
    // the reach it is
    bool WallPush(float[] w, int i, float x, float z, float reach, float feet, out float px, out float pz, out float depth)
    {
        px = pz = depth = 0f;
        float ax = w[i], az = w[i + 1], bx = w[i + 2], bz = w[i + 3], half = w[i + 4], keep = reach + w[i + 5], far = half + keep;
        if (x < Mathf.Min(ax, bx) - far || x > Mathf.Max(ax, bx) + far
            || z < Mathf.Min(az, bz) - far || z > Mathf.Max(az, bz) + far) return false;
        float sx = bx - ax, sz = bz - az, len = Mathf.Sqrt(sx * sx + sz * sz);
        if (len < 1e-4f) return false;
        sx /= len; sz /= len;
        // Along the wall and out from it (left of a to b)
        float along = (x - ax) * sx + (z - az) * sz, off = -(x - ax) * sz + (z - az) * sx;
        float t = Mathf.Clamp(along, 0f, len), o = Mathf.Clamp(off, -half, half);
        float da = along - t, dof = off - o, d2 = da * da + dof * dof;
        if (d2 >= keep * keep) return false;
        if (float.IsNaN(w[i + 6]))
        {
            if (OtherLevel(ax + sx * t, az + sz * t, feet)) return false;
        }
        else if (!float.IsNaN(feet))
        {
            float f = t / len, foot = w[i + 6] + (w[i + 7] - w[i + 6]) * f, top = w[i + 8] + (w[i + 9] - w[i + 8]) * f;
            if (top <= feet + StepUp || foot >= feet + HeadHeight) return false;
        }
        float ga, go;     // the way out, along and off the wall
        if (d2 > 1e-6f)
        {
            float d = Mathf.Sqrt(d2);
            depth = keep - d;
            ga = da / d * depth;
            go = dof / d * depth;
        }
        else
        {
            // In the wall itself: out by its nearest face (a house's wall, half 0, turns left round the house: right of it)
            float side = half - Mathf.Abs(off), end = Mathf.Min(along, len - along);
            ga = go = 0f;
            if (half < 1e-3f || side <= end) { depth = side + keep; go = half < 1e-3f || off < 0f ? -depth : depth; }
            else { depth = end + keep; ga = along < len / 2f ? -depth : depth; }
        }
        px = sx * ga - sz * go;
        pz = sz * ga + sx * go;
        return true;
    }

    // A built piece's walls and blocks as PushOut reads them, in metres from the anchor, and the box they lie in
    static void TakeWalls(Piece p, float ox, float oz)
    {
        List<float> walls = p.world.walls, levels = p.world.wallLevels, blocks = p.world.blocks;
        int houses = walls.Count / 4, built = blocks.Count / TvWorld.BlockSize;
        var w = new float[(houses + built) * WallSize];
        p.wallMinX = p.wallMinZ = float.MaxValue;
        p.wallMaxX = p.wallMaxZ = float.MinValue;
        for (int k = 0; k < houses + built; k++)
        {
            int i = k * WallSize, a = k * 4, b = (k - houses) * TvWorld.BlockSize;
            bool house = k < houses;
            for (int q = 0; q < 4; q++) w[i + q] = (house ? walls[a + q] : blocks[b + q]) + (q % 2 == 0 ? ox : oz);
            w[i + 4] = house ? 0f : blocks[b + 4];
            // (a house's plinth stands out from its wall)
            w[i + 5] = house ? 0.15f : -0.03f;
            for (int q = 0; q < 4; q++) w[i + 6 + q] = house ? levels[k * 2 + q / 2] : blocks[b + 5 + q];
            float half = w[i + 4];
            p.wallMinX = Mathf.Min(p.wallMinX, Mathf.Min(w[i], w[i + 2]) - half);
            p.wallMaxX = Mathf.Max(p.wallMaxX, Mathf.Max(w[i], w[i + 2]) + half);
            p.wallMinZ = Mathf.Min(p.wallMinZ, Mathf.Min(w[i + 1], w[i + 3]) - half);
            p.wallMaxZ = Mathf.Max(p.wallMaxZ, Mathf.Max(w[i + 1], w[i + 3]) + half);
        }
        p.walls = w;
    }

    // A thing at (x, z) (metres from the anchor) on another level than feet: by a tunnel or under a deck, standing on the
    // ground there while the runner is up on the roof (or the other way round)
    bool OtherLevel(float x, float z, float feet)
    {
        if (float.IsNaN(feet)) return false;
        double e = anchorE + x, n = anchorN + z;
        TunnelSpot t = Tunnel(e, n);
        if (!t.inside) return false;
        return Mathf.Abs(GroundY(e, n) - feet) > 2f;
    }

    // Where the flag of a control (or the finish, last) stands; until its piece is built, the course's own point
    public void Flag(int index, out double e, out double n)
    {
        e = flagE[index];
        n = flagN[index];
    }

    public int FlagCount => flagE.Length;

    // The height of the ground the flag stands on: on the road over a tunnel, or down in it
    public float FlagY(int index) => GroundY(flagE[index], flagN[index], flagOnRoof[index]);

    // Where a tunnel goes under a road, the 2D race has a start or a control on the road, and only what lies where the
    // road cannot be run on down in the tunnel. The 3D world put all of them in the tunnel (2026-12-30).
    public bool OnRoof(double e, double n) => passable != null && passable.RoadOver(e, n) && !terrain.RoofClosed(e, n);

    // ---- Building round the runner ----

    public void SetPlayer(double e, double n)
    {
        playerE = e;
        playerN = n;
        hasPlayer = true;
        if (people != null) people.SetPlayer(ToScene(e, n, 0f));
    }

    // Share of the pieces within reach that are built and handed over (for the loading bar)
    // full (the start): the undergrowth round the runner is there too and has finished fading in, so nothing comes
    // into sight once the race is shown
    public float Ready(double e, double n, float reach, bool full = false)
    {
        int total = 0, ready = 0;
        foreach (Piece p in pieces.Values)
        {
            float d = Distance(p, e, n);
            if (d > reach) continue;
            total++;
            if (!p.ready)
            {
                if (p.failures >= MaxFailures) ready++;
                continue;
            }
            if (full && d <= look.detail && !DetailDone(p, e, n)) continue;
            ready++;
        }
        return total == 0 ? 0f : ready / (float)total;
    }

    // The undergrowth round (e, n) in this piece is there and has faded in
    bool DetailDone(Piece p, double e, double n)
    {
        Piece[] parts = DetailParts(p);
        if (parts == null) return p.failures >= MaxFailures || (p.detail != null && p.fadeStart < 0f);
        foreach (Piece q in parts)
            if (Distance(q, e, n) <= look.detail && q.failures < MaxFailures && (q.detail == null || q.fadeStart >= 0f)) return false;
        return true;
    }

    float Distance(Piece p, double e, double n)
    {
        double half = p.parent != null ? QuadHalf : Half;
        double dx = Math.Max(0, Math.Abs(e - p.ce) - half), dz = Math.Max(0, Math.Abs(n - p.cn) - half);
        return (float)Math.Sqrt(dx * dx + dz * dz);
    }

    // ---- The undergrowth in 32 m squares ----
    // Smaller builds make less garbage at once (fewer and shorter memory clean-ups), and only the squares within the
    // undergrowth's reach are built, not the whole 64 m piece (2026-11-26, Anders: more undergrowth some day)

    const int QuadHalf = Half / 2;

    // The pieces whose undergrowth is built: the four squares of a forest piece, a town piece itself
    Piece[] DetailParts(Piece p)
    {
        if (data.town != null) return null;
        if (p.quads == null)
        {
            p.quads = new Piece[4];
            for (int k = 0; k < 4; k++)
            {
                double qe = p.ce + (k % 2 == 0 ? -QuadHalf : QuadHalf), qn = p.cn + (k < 2 ? -QuadHalf : QuadHalf);
                p.quads[k] = new Piece { ix = p.ix, iz = p.iz, ce = qe, cn = qn, parent = p, ready = true };
            }
        }
        return p.quads;
    }

    // Whether a piece (or one of its squares) is still the one wanted where it stands
    bool Current(Piece p)
    {
        Piece owner = p.parent ?? p;
        return pieces.TryGetValue(Key(owner.ix, owner.iz), out Piece now) && now == owner && !p.gone && !owner.gone;
    }

    void Update()
    {
        if (!hasPlayer) return;
        // A new graphics level chosen in the Esc menu counts at once
        if (Time.unscaledTime >= nextLevelCheck)
        {
            nextLevelCheck = Time.unscaledTime + 0.5f;
            float wanted = RunSettings.ViewDistance;
            if ((int)RunSettings.Level != quality) ChangeQuality();
            // (once the slider has stood still for half a second)
            else if (wanted != look.view && wanted == lastWantedView) ChangeView();
            lastWantedView = wanted;
        }
        // After a change of graphics: quick building until the pieces round the runner are there again
        if (rebuilding && Ready(playerE, playerN, Mathf.Min(look.view, 90f)) >= 1f)
        {
            rebuilding = false;
            Loading = false;
        }
        long t0 = perf.ElapsedTicks;
        EaseZoom();
        if (Time.unscaledTime >= nextPlan)
        {
            nextPlan = Time.unscaledTime + 0.15f;
            Plan();
            double toMs = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            planParts = (perf.ElapsedTicks - t0) * toMs >= 10.0
                ? " [hills " + (planHide * toMs).ToString("0.0") + ", tiers and people " + (planOther * toMs).ToString("0.0") + ", dropping " + (planDrop * toMs).ToString("0.0") + "]"
                : null;
        }
        else planParts = null;
        long t1 = perf.ElapsedTicks;
        while (finished.TryDequeue(out Done done)) uploading.Enqueue(done);
        // (not on top of a heavy planning: the two together were a stutter of their own, 2026-12-23)
        if (Loading || rebuilding || (t1 - t0) * 1000 < System.Diagnostics.Stopwatch.Frequency * 3) HandOver();
        long t2 = perf.ElapsedTicks;
        Reveal();
        LookBehind();
        DrawTrees();
        DrawTufts();
        DrawCover();
        DrawThings();
        ShowMasts();
        DrawShade();
        sky?.Step();
        motes?.Draw(viewCamera);
        if (prints != null && sun != null) prints.Draw(viewCamera, -sun.transform.forward, quality > 0);
        Dress(viewCamera);
        DrawFoot();
        Fades();
        long t3 = perf.ElapsedTicks;
        RunPerf.Add(RunPerf.Part.World, t3 - t0);
        // The frame time Unity gives now is the frame before's, so that frame's own parts go with it
        Watch(lastPlanTicks, lastHandTicks, lastTreeTicks);
        lastPlanParts = planParts;
        lastPlanTicks = t1 - t0;
        lastHandTicks = t2 - t1;
        lastTreeTicks = t3 - t2;
    }

    long lastPlanTicks, lastHandTicks, lastTreeTicks;
    string lastPlanParts;

    // ---- What a slow frame was spent on, in the log (2026-11-25, Anders: big maps lagged; the log says why) ----
    // A frame over 50 ms is written as "RunPerf: ..." (at most every 2 s): the whole frame, this world's own parts of
    // it (planning, handing meshes to the graphics card, the trees), whether the memory was cleaned up (GC), and how
    // many pieces there are. Seen in the Editor's console or the player's log file.

    readonly System.Diagnostics.Stopwatch perf = System.Diagnostics.Stopwatch.StartNew();
    int lastGc = -1;
    float nextPerfLog;
    double worstFrame, worstPlan, worstHand, worstTrees;
    int slowFrames;
    int savedMipLimit = -1;
    RunPerf probe;   // the rest of the frame: Unity's own profiler markers (RunPerf.cs)

    // How the race runs as a whole, every 15 s: the slow frames above say nothing about the rest (2026-12-23)
    double sumFrame, sumMain, sumGraphics;
    int countFrame, countMain, countGraphics, countSlow;
    float nextAverage;

    void Average(double frame)
    {
        if (Loading || frame > 250.0) return;
        sumFrame += frame;
        countFrame++;
        if (frame > 25.0) countSlow++;
        if (probe.LastMainMs > 0.0) { sumMain += probe.LastMainMs; countMain++; }
        if (probe.LastGraphicsMs > 0.0) { sumGraphics += probe.LastGraphicsMs; countGraphics++; }
        if (Time.unscaledTime < nextAverage || countFrame < 60) return;
        nextAverage = Time.unscaledTime + 15f;
        Debug.Log("RunPerf average: " + (1000.0 * countFrame / sumFrame).ToString("0") + " FPS, " + (sumFrame / countFrame).ToString("0.0") + " ms a frame, "
                  + (100.0 * countSlow / countFrame).ToString("0") + " % of the frames over 25 ms; processor "
                  + (countMain > 0 ? (sumMain / countMain).ToString("0.0") : "?") + " ms, graphics card "
                  + (countGraphics > 0 ? (sumGraphics / countGraphics).ToString("0.0") : "?") + " ms; picture " + Screen.width + " x " + Screen.height
                  + " at " + RunSmooth.State + ", quality " + RunSettings.QualityName((RunSettings.Quality)quality) + ", view " + look.view.ToString("0") + " m");
        sumFrame = sumMain = sumGraphics = 0.0;
        countFrame = countMain = countGraphics = countSlow = 0;
    }

    void Watch(long plan, long hand, long tree)
    {
        double ms = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        double frame = Time.unscaledDeltaTime * 1000.0;
        int gc = GC.CollectionCount(0);
        bool cleaned = lastGc >= 0 && gc != lastGc;
        lastGc = gc;
        bool slow = !Loading && frame >= 50.0;
        if (probe == null) probe = new RunPerf();
        probe.Frame(frame, slow);
        Average(frame);
        if (!slow) return;
        slowFrames++;
        if (frame > worstFrame) { worstFrame = frame; worstPlan = plan * ms; worstPlanParts = lastPlanParts; worstHand = hand * ms; worstTrees = tree * ms; }
        if (Time.unscaledTime < nextPerfLog) return;
        nextPerfLog = Time.unscaledTime + 2f;
        int ready = 0;
        foreach (Piece p in pieces.Values) if (p.ready) ready++;
        Debug.Log("RunPerf: " + slowFrames + " slow frames, worst " + worstFrame.ToString("0") + " ms (plan " + worstPlan.ToString("0.0") + worstPlanParts
                  + ", meshes to the graphics card " + worstHand.ToString("0.0") + ", trees " + worstTrees.ToString("0.0") + " ms)"
                  + (cleaned ? ", memory cleaned (GC) this frame" : "") + "; pieces " + ready + "/" + pieces.Count
                  + ", waiting " + uploading.Count + ", jobs " + jobs + ", trees as " + (trees != null ? "copies (" + trees.Stats + ")" : "meshes")
                  + (things != null ? ", town things as copies " + things.Drawn : "")
                  + (shade != null ? ", standing shadows " + shade.Stats : "")
                  + ", quality " + RunSettings.QualityName((RunSettings.Quality)quality)
                  + (slowMesh != null ? ", slowest mesh: " + slowMesh : "")
                  + "\nRunPerf whole frame: " + probe.TakeWorst());
        slowFrames = 0;
        worstFrame = 0;
        slowMesh = null;
        slowMeshMs = 0;
    }

    // What the planning's time went on (the RunPerf line, when the planning was slow): the hill test, the tiers and
    // people of the pieces, the dropping of pieces left behind
    long planHide, planOther, planDrop;
    string planParts, worstPlanParts;

    void Plan()
    {
        planHide = planOther = planDrop = 0;
        float view = look.view;
        int ix0 = (int)Math.Floor((playerE - view - anchorE) / PieceSize), ix1 = (int)Math.Floor((playerE + view - anchorE) / PieceSize);
        int iz0 = (int)Math.Floor((playerN - view - anchorN) / PieceSize), iz1 = (int)Math.Floor((playerN + view - anchorN) / PieceSize);
        for (int iz = iz0; iz <= iz1; iz++)
        {
            for (int ix = ix0; ix <= ix1; ix++)
            {
                long key = Key(ix, iz);
                if (pieces.ContainsKey(key)) continue;
                var p = new Piece { ix = ix, iz = iz, ce = anchorE + (ix + 0.5) * PieceSize, cn = anchorN + (iz + 0.5) * PieceSize };
                if (Distance(p, playerE, playerN) > view) continue;
                // Pieces wholly off the map are never built
                if (!terrain.OnMap(p.ce - Half + 1, p.cn - Half + 1) && !terrain.OnMap(p.ce + Half - 1, p.cn + Half - 1)
                    && !terrain.OnMap(p.ce - Half + 1, p.cn + Half - 1) && !terrain.OnMap(p.ce + Half - 1, p.cn - Half + 1)) continue;
                pieces[key] = p;
            }
        }

        var drop = new List<long>();
        Piece nextBase = null, nextDetail = null, nextTrees = null;
        // (the undergrowth made for a zoomed in view goes a few squares at a time, so zooming out is even)
        int dropDetail = 3;
        float clear = 1e6f;
        foreach (var pair in pieces)
        {
            Piece p = pair.Value;
            p.dist = Distance(p, playerE, playerN);
            p.seen = SeenFrom(p, Half);
            if (p.dist > view + 40f)
            {
                drop.Add(pair.Key);
                continue;
            }
            if (!p.ready && !p.building && p.failures < MaxFailures && (nextBase == null || Want(p) < Want(nextBase))) nextBase = p;
            Piece[] parts = p.ready ? DetailParts(p) : null;
            if (parts == null)
            {
                if (p.ready && p.detail == null && !p.detailBuilding && p.failures < MaxFailures && p.seen <= look.detail && (nextDetail == null || p.dist < nextDetail.dist)) nextDetail = p;
                if (p.detail == null && p.failures < MaxFailures && p.seen <= look.detail) clear = Mathf.Min(clear, p.dist);
                if (p.detail != null && p.seen > look.detail + 16f && dropDetail-- > 0) DropDetail(p, true);
            }
            else if (p.seen <= look.detail + 16f || p.quads[0].detail != null || p.quads[1].detail != null || p.quads[2].detail != null || p.quads[3].detail != null)
            {
                foreach (Piece q in parts)
                {
                    q.dist = Distance(q, playerE, playerN);
                    q.seen = SeenFrom(q, QuadHalf);
                    if (q.detail == null && !q.detailBuilding && q.failures < MaxFailures && q.seen <= look.detail && (nextDetail == null || q.dist < nextDetail.dist)) nextDetail = q;
                    if (q.detail == null && q.failures < MaxFailures && q.seen <= look.detail) clear = Mathf.Min(clear, q.dist);
                    if (q.detail != null && q.seen > look.detail + 16f && dropDetail-- > 0) DropDetail(q, true);
                }
            }
            if (p.ready && !p.treesNear && !p.treesBuilding && p.failures < MaxFailures && p.dist <= TreesReach && (nextTrees == null || p.dist < nextTrees.dist)) nextTrees = p;
            if (p.treesOwn && p.dist > TreesReach + 60f) DropTrees(p);
            if (p.ready && p.treeSet != null) p.treesFar = p.dist >= look.near;
            long h0 = perf.ElapsedTicks;
            if (p.ready && !p.hidden && p.root != null && Hidden(p)) Hide(p, true);
            long h1 = perf.ElapsedTicks;
            planHide += h1 - h0;
            if (p.ready)
            {
                bool nearOn = p.seen < look.near;
                if (nearOn != p.nearOn)
                {
                    p.nearOn = nearOn;
                    ShowTier(p, true);
                }
                // A town's people walk and watch only round the runner
                if (people != null)
                {
                    bool want = p.dist < look.near + 30f && p.world != null && p.world.people.Count > 0;
                    if (want != p.peopleOn)
                    {
                        p.peopleOn = want;
                        if (want) people.Spawn(pair.Key, p.root.transform, p.world);
                        else people.Despawn(pair.Key);
                    }
                }
            }
            planOther += perf.ElapsedTicks - h1;
        }
        tuftClear = clear;
        long d0 = perf.ElapsedTicks;
        foreach (long key in drop)
        {
            Drop(pieces[key]);
            pieces.Remove(key);
        }
        planDrop += perf.ElapsedTicks - d0;

        // The nearest piece first; a piece right round the runner before any undergrowth
        while (jobs < MaxJobs && (nextBase != null || nextDetail != null || nextTrees != null))
        {
            // The full trees close by come before the ground far away, then the undergrowth
            if (nextTrees != null && (nextBase == null || nextTrees.dist <= nextBase.dist + 60f))
            {
                StartTrees(nextTrees);
                nextTrees = null;
            }
            else if (nextBase != null && (nextDetail == null || nextBase.dist <= nextDetail.dist + 40f))
            {
                // A far piece only when nothing else is being built, and not more often than every FarCalm seconds:
                // less garbage at once, so the memory clean-up does not stop the game
                if (!Urgent(nextBase))
                {
                    if (jobs > (LongView ? 1 : 0) || Time.unscaledTime - lastFarStart < Mathf.Min(FarCalm, 110f / look.view))
                    {
                        nextBase = null;
                        continue;
                    }
                    lastFarStart = Time.unscaledTime;
                }
                StartBase(nextBase);
                nextBase = NextUnbuilt();
            }
            else if (nextDetail != null)
            {
                StartDetail(nextDetail);
                nextDetail = null;
            }
            else break;
        }
    }

    // ---- The trees as copies (RunTrees) ----

    RunTrees trees;
    RunTufts tufts;
    RunCover cover;
    RunThings things;
    // The runner's eyes (RunSession sets it): pieces with far trees outside its picture are not drawn
    public Camera viewCamera;

    readonly RunView treeView = new RunView(), thingView = new RunView(), tuftView = new RunView(), coverView = new RunView();

    static bool TreesShown(Piece p) => p.ready && !p.hidden && p.treeSet != null;

    // (zoomed in: as much further out as the undergrowth goes)
    float TuftsFurther => Mathf.Max(1f, tuftReach / Mathf.Max(8f, look.detail - 2f));
    Vector4 Thinning => new Vector4(look.detail * 0.4f * TuftsFurther, look.detail * 0.85f * TuftsFurther, 0.33f, 1f);
    static readonly int ThinId = Shader.PropertyToID("_TvThin"), ThinCenterId = Shader.PropertyToID("_TvLodCenter");

    void DrawTrees()
    {
        // The undergrowth thins out with distance (2026-11-26, Anders chose it for Ultra's lag): all of it up to 40 % of
        // its reach, a third of it from 85 % on, each tuft fading out on its share of the pixels (TvAtlasLit)
        Vector3 runnerAt = transform.TransformPoint(ToScene(playerE, playerN, 0f));
        Shader.SetGlobalVector(ThinCenterId, new Vector4(runnerAt.x, runnerAt.z, 0f, 0f));
        Shader.SetGlobalVector(ThinId, Thinning);
        if (trees == null) return;
        // The same lists as in the last frame while the camera is nearly where it was and no piece's trees have changed
        long mark = 17 + lookWalls;
        foreach (Piece p in pieces.Values)
            if (TreesShown(p)) mark = mark * 31 + (p.ix * 7919L + p.iz) * 4 + (p.treesFar ? 1 : 0);
        if (!treeView.Same(viewCamera, mark))
        {
            trees.Clear();
            treeView.Set(viewCamera, mark, transform, sun != null ? sun.transform.forward : Vector3.down, CopiesHide);
            Matrix4x4 toWorld = transform.localToWorldMatrix;
            bool moved = !toWorld.isIdentity;
            Vector3 me = ToScene(playerE, playerN, 0f);
            foreach (Piece p in pieces.Values)
            {
                if (!TreesShown(p)) continue;
                // A piece outside the picture whose trees are all beyond the shadows: nothing of it is seen
                Vector3 c = ToScene(p.ce, p.cn, 0f);
                if ((p.treesFar || p.dist > trees.shadowReach) && !treeView.Sees(c.x, c.y + p.minY - 5f, c.y + p.maxY + 35f, c.z, PieceSize * 0.71f + 8f)) continue;
                // (a piece only just past the near distance looks at each tree: the runner may have come closer since)
                trees.Add(p.treeSet, p.treesFar && p.dist > trees.nearReach + 12f, me.x, me.z, toWorld, moved, treeView);
            }
        }
        Vector3 at = transform.TransformPoint(ToScene(playerE, playerN, 0f));
        trees.Draw(new Bounds(at, new Vector3(look.view * 2f + 200f, 4000f, look.view * 2f + 200f)));
    }

    // The undergrowth's plants as copies (RunTufts): each built square whose box is in the picture

    void DrawTufts()
    {
        if (tufts == null) return;
        // They fade out over the last 12 m of the undergrowth's reach, so a square coming or going never pops
        float reach = Mathf.Max(8f, tuftReach);
        tufts.Further = TuftsFurther;
        long mark = 17 + (long)(reach * 2f) + lookWalls * 1009L;
        foreach (Piece p in pieces.Values)
        {
            if (!p.ready || p.hidden) continue;
            if (p.quads == null) Count(p);
            else foreach (Piece q in p.quads) Count(q);
        }
        if (!tuftView.Same(viewCamera, mark))
        {
            tufts.Clear();
            tuftView.Set(viewCamera, mark, transform, Vector3.down, CopiesHide);
            Matrix4x4 toWorld = transform.localToWorldMatrix;
            bool moved = !toWorld.isIdentity;
            Vector3 me = ToScene(playerE, playerN, 0f);
            foreach (Piece p in pieces.Values)
            {
                if (!p.ready || p.hidden) continue;
                if (p.quads == null) AddTufts(p, p);
                else foreach (Piece q in p.quads) AddTufts(q, p);
            }

            void AddTufts(Piece q, Piece owner)
            {
                if (q.tuftSet == null || q.detail == null) return;
                // (minY and maxY are the ground's own heights, counted from the world's floor c.y, 6000 m down: without it
                // every square was outside the picture and no undergrowth was drawn, 2026-12-23)
                Vector3 c = ToScene(q.ce, q.cn, 0f);
                if (!tuftView.Sees(c.x, c.y + owner.minY - 3f, c.y + owner.maxY + 3f, c.z, (q.parent != null ? QuadHalf : Half) * 1.42f + 2f)) return;
                tufts.Add(q.tuftSet, toWorld, moved, tuftView, me.x, me.z, reach, Thinning);
            }
        }
        Vector3 at = transform.TransformPoint(ToScene(playerE, playerN, 0f));
        tufts.Draw(new Bounds(at, new Vector3(reach * 2f + 100f, 4000f, reach * 2f + 100f)), reach, 12f);

        void Count(Piece q)
        {
            if (q.tuftSet != null && q.detail != null) mark = mark * 31 + q.tuftSet.GetHashCode();
        }
    }

    // The green areas' young trees (RunCover), as far as the world is drawn
    void DrawCover()
    {
        if (cover == null) return;
        long mark = 17 + lookWalls;
        foreach (Piece p in pieces.Values)
            if (p.ready && !p.hidden && p.coverSet != null) mark = mark * 31 + p.coverSet.GetHashCode();
        if (!coverView.Same(viewCamera, mark))
        {
            cover.Clear();
            coverView.Set(viewCamera, mark, transform, Vector3.down, CopiesHide);
            Matrix4x4 toWorld = transform.localToWorldMatrix;
            bool moved = !toWorld.isIdentity;
            Vector3 me = ToScene(playerE, playerN, 0f);
            foreach (Piece p in pieces.Values)
                if (p.ready && !p.hidden && p.coverSet != null) cover.Add(p.coverSet, toWorld, moved, coverView, me.x, me.z, look.view);
        }
        Vector3 at = transform.TransformPoint(ToScene(playerE, playerN, 0f));
        cover.Draw(new Bounds(at, new Vector3(look.view * 2f + 200f, 4000f, look.view * 2f + 200f)));
    }

    // A town's street things as copies (RunThings): each piece in reach whose box is in the picture. They reach a
    // little past the near distance and fade out over the last 12 m, each by its own distance (no piece pops).
    float ThingsReach => (look.near + 24f) * zoomStep;

    void DrawThings()
    {
        if (things == null) return;
        float reach = ThingsReach;
        things.Further = zoomStep;
        long mark = 17 + (long)reach + lookWalls * 1009L;
        foreach (Piece p in pieces.Values)
            if (p.ready && !p.hidden && p.thingSet != null && p.dist <= reach) mark = mark * 31 + p.ix * 7919L + p.iz;
        if (!thingView.Same(viewCamera, mark))
        {
            things.Clear();
            thingView.Set(viewCamera, mark, transform, sun != null ? sun.transform.forward : Vector3.down, CopiesHide);
            Matrix4x4 toWorld = transform.localToWorldMatrix;
            bool moved = !toWorld.isIdentity;
            Vector3 me = ToScene(playerE, playerN, 0f);
            float shadowReach = night || look.shadows == 0 ? 0f : look.shadowDistance;
            foreach (Piece p in pieces.Values)
                if (p.ready && !p.hidden && p.thingSet != null && p.dist <= reach)
                    things.Add(p.thingSet, toWorld, moved, thingView, me.x, me.z, reach, shadowReach);
        }
        Vector3 at = transform.TransformPoint(ToScene(playerE, playerN, 0f));
        things.Draw(new Bounds(at, new Vector3(reach * 2f + 100f, 4000f, reach * 2f + 100f)), reach, 12f);
    }

    // How close the runner comes before a piece gets its full trees (a little before they are drawn)
    float TreesReach => look.near + 24f;

    // Which of a piece's meshes are drawn: the full ones close by, the far copies further out (and the far trees as long
    // as the full ones aren't made yet)
    // smooth: the change cross-fades (FadeTime) instead of popping
    void ShowTier(Piece p, bool smooth = false)
    {
        EndFade(p);
        bool nearOn = p.nearOn;
        foreach (Renderer r in p.near) if (r != null) Show(p, r, nearOn && !(p.leanHidden && p.lean.Contains(r)), smooth);
        foreach (Renderer r in p.far) if (r != null) Show(p, r, !nearOn || (!p.treesNear && p.farTrees.Contains(r)), smooth);
        if (smooth) StartFade(p, null);
    }

    void Show(Piece p, Renderer r, bool on, bool smooth)
    {
        if (!smooth) r.enabled = on;
        else if (on && !r.enabled) p.fadeIn.Add(r);
        else if (!on && r.enabled) p.fadeOut.Add(r);
    }

    // ---- Pieces behind hills (2026-11-26, Anders: "don't draw what can't be seen") ----
    // A piece far enough out is not drawn at all when the hill tops between it and the runner's eyes hide even the
    // tops of its tallest trees and houses at nine points over it. What is hidden in part (the foot of a slope behind
    // a knoll, the tree trunks with their tops showing) is still drawn: the graphics card leaves out its hidden
    // pixels itself (the depth test). A hidden piece is looked at again every frame, so it shows the moment its top
    // comes into sight over the crest.

    const float HideFrom = 64f;              // closer pieces are always drawn
    readonly List<Piece> hiddenPieces = new List<Piece>();
    readonly List<Renderer> hideList = new List<Renderer>();

    void Hide(Piece p, bool hide)
    {
        p.hidden = hide;
        // Only not drawn: switching the whole piece off and on (SetActive) took every renderer out of Unity's lists and
        // put it back, the likely cause of a 36 ms frame on Fossum (2026-11-26)
        if (p.root != null)
        {
            p.root.GetComponentsInChildren(true, hideList);
            foreach (Renderer r in hideList) r.forceRenderingOff = hide;
            hideList.Clear();
            if (!hide) KeepBehind(p);
        }
        if (hide) { if (!hiddenPieces.Contains(p)) hiddenPieces.Add(p); }
        else hiddenPieces.Remove(p);
    }

    void Reveal()
    {
        for (int i = hiddenPieces.Count - 1; i >= 0; i--)
        {
            Piece p = hiddenPieces[i];
            if (p.gone || p.root == null || !Hidden(p)) Hide(p, false);
        }
    }

    bool Hidden(Piece p)
    {
        if (p.dist < HideFrom || p.world == null) return false;
        // The eyes, a little high (the head bobs, the runner jumps)
        float eye = HillY(playerE, playerN) + 2.8f;
        float top = p.maxY + (data.town != null || data.suburbs != null ? 45f : 32f);
        for (int a = -1; a <= 1; a++)
        {
            for (int b = -1; b <= 1; b++)
            {
                double te = p.ce + a * (Half - 1.0), tn = p.cn + b * (Half - 1.0);
                if (!Blocked(eye, te, tn, top)) return false;
            }
        }
        return true;
    }

    // The bare ground's height for the hill test: no cliff tops, stairs or tunnel roofs (GroundY looks through all of
    // a town piece's caps and tunnels for every point: with some thousand points a check that was most of a 63 ms
    // frame in Tranås, 2026-11-26)
    float HillY(double e, double n)
    {
        int ix = (int)Math.Floor((e - anchorE) / PieceSize), iz = (int)Math.Floor((n - anchorN) / PieceSize);
        if (pieces.TryGetValue(Key(ix, iz), out Piece p) && p.world != null)
            return p.world.HeightAt((float)(e - p.ce), (float)(n - p.cn));
        return terrain.MapHeight(e, n) - baseHeight;
    }

    // Whether the ground rises above the line from the eyes to (te, tn) at height top somewhere between them
    bool Blocked(float eye, double te, double tn, float top)
    {
        double de = te - playerE, dn = tn - playerN;
        double len = Math.Sqrt(de * de + dn * dn);
        if (len < 20.0) return false;
        int steps = Mathf.Clamp((int)(len / 6.0), 4, 60);
        for (int i = 1; i < steps; i++)
        {
            double f = (double)i / steps;
            float ground = HillY(playerE + de * f, playerN + dn * f) - 0.5f;
            if (ground > eye + (top - eye) * (float)f) return true;
        }
        return false;
    }

    // ---- Cross-fades between the levels of detail (2026-11-26, Anders: no sharp changes, no houses popping up) ----
    // For FadeTime both levels are drawn, each on its own share of the pixels (the _Fade dither in TvAtlasLit and
    // TvVertexLit), the coming one more and more; then the going one is switched off. Games call it a dithered
    // LOD cross-fade.

    const float FadeTime = 0.8f;
    readonly List<Piece> fading = new List<Piece>();
    MaterialPropertyBlock fadeBlock;

    void StartFade(Piece p, Action done)
    {
        if (p.fadeIn.Count == 0 && p.fadeOut.Count == 0)
        {
            done?.Invoke();
            return;
        }
        p.fadeStart = Time.unscaledTime;
        p.fadeDone = done;
        foreach (Renderer r in p.fadeIn) if (r != null) r.enabled = true;
        SetFade(p, 0f);
        if (!fading.Contains(p)) fading.Add(p);
    }

    void SetFade(Piece p, float t)
    {
        if (fadeBlock == null) fadeBlock = new MaterialPropertyBlock();
        fadeBlock.SetFloat(FadeId, t);
        foreach (Renderer r in p.fadeIn) if (r != null) r.SetPropertyBlock(fadeBlock);
        fadeBlock.SetFloat(FadeId, -1f - t);
        foreach (Renderer r in p.fadeOut) if (r != null) r.SetPropertyBlock(fadeBlock);
    }

    static readonly int FadeId = Shader.PropertyToID("_Fade");

    // Finishes a piece's cross-fade at once: what came stays, what went is switched off
    void EndFade(Piece p)
    {
        if (p.fadeStart < 0f) return;
        foreach (Renderer r in p.fadeIn) if (r != null) r.SetPropertyBlock(null);
        foreach (Renderer r in p.fadeOut)
        {
            if (r == null) continue;
            r.SetPropertyBlock(null);
            r.enabled = false;
        }
        p.fadeIn.Clear();
        p.fadeOut.Clear();
        p.fadeStart = -1f;
        fading.Remove(p);
        Action done = p.fadeDone;
        p.fadeDone = null;
        done?.Invoke();
    }

    void Fades()
    {
        for (int i = fading.Count - 1; i >= 0; i--)
        {
            Piece p = fading[i];
            float t = (Time.unscaledTime - p.fadeStart) / FadeTime;
            if (t >= 1f) EndFade(p);
            else SetFade(p, t);
        }
    }

    Piece NextUnbuilt()
    {
        Piece best = null;
        foreach (Piece p in pieces.Values)
            if (!p.ready && !p.building && p.failures < MaxFailures && (best == null || Want(p) < Want(best))) best = p;
        return best;
    }

    TvWorldInput Input(Piece p)
    {
        return new TvWorldInput
        {
            layer = data.layer,
            heights = data.heights,
            look = data.look,
            chunk = true,
            radius = Half,
            centerE = p.ce,
            centerN = p.cn,
            anchorE = anchorE,
            anchorN = anchorN,
            baseHeight = baseHeight,
            seed = 1,
            town = data.town,
            courseBridges = courseBridges,
            suburbs = data.suburbs,
            passable = passable,
            // The houses in full detail only on the High and Ultra 3D qualities; the others draw the leaner ones close by too
            townRich = quality >= (int)RunSettings.Quality.High,
            quality = quality,
            snow = ExtraModes.Snow,
            reflectors = ExtraModes.Reflectors
        };
    }

    void StartBase(Piece p)
    {
        p.building = true;
        TvWorldInput input = Input(p);
        input.skipNearTrees = p.dist > TreesReach;
        input.treeRecords = trees != null;
        RunTrees copies = trees;
        RunThings thingCopies = things;
        input.thingRecords = thingCopies != null;
        RunCover coverCopies = cover;
        input.cover = coverCopies != null;
        Vector3 offset = ToScene(p.ce, p.cn, 0f);
        bool houses = Houses;
        // The flags that stand in this piece
        input.flags = new List<float>();
        input.flagsOnRoof = new List<bool>();
        p.flags = new List<int>();
        for (int i = 0; i < flagPoints.Count; i++)
        {
            double x = flagPoints[i].e - p.ce, z = flagPoints[i].n - p.cn;
            if (x < -Half || x >= Half || z < -Half || z >= Half) continue;
            input.flags.Add((float)x);
            input.flags.Add((float)z);
            input.flagsOnRoof.Add(flagOnRoof[i]);
            p.flags.Add(i);
        }
        jobs++;
        Task.Run(() =>
        {
            var done = new Done { piece = p };
            try
            {
                done.world = TvWorldBuilder.Build(input);
                if (copies != null) done.treeSet = copies.Prepare(done.world.treeRecords, offset);
                if (thingCopies != null) done.thingSet = thingCopies.Prepare(done.world.thingRecords, offset);
                done.world.thingRecords = null;
                if (coverCopies != null) done.coverSet = coverCopies.Prepare(done.world.tuftRecords, offset);
                done.world.tuftRecords = null;
                if (houses) done.screens = done.world.Screens(offset.x, offset.y, offset.z);
                done.arrays = Parts(done.world.meshes, false, houses, Half, input.town != null);
                done.world.meshes.Clear();
            }
            catch (Exception e)
            {
                Debug.LogError("RunWorld: could not build the piece at " + p.ce.ToString("0") + ", " + p.cn.ToString("0") + ": " + e);
            }
            finished.Enqueue(done);
        });
    }

    void StartDetail(Piece p)
    {
        p.detailBuilding = true;
        TvWorldInput input = Input(p);
        input.chunkDetail = true;
        Piece owner = p.parent ?? p;
        input.baseSolids = owner.world.solids;
        int radius = Half;
        if (p.parent != null)
        {
            // A square: its own centre and size, and the piece's stones and trunks moved to that centre (the ones near it)
            radius = QuadHalf;
            input.radius = QuadHalf;
            float sx = (float)(owner.ce - p.ce), sz = (float)(owner.cn - p.cn);
            var near = new List<TvSolid>();
            foreach (TvSolid t in owner.world.solids)
            {
                float x = t.x + sx, z = t.z + sz;
                if (Math.Abs(x) > QuadHalf + t.r + 2f || Math.Abs(z) > QuadHalf + t.r + 2f) continue;
                near.Add(new TvSolid { x = x, z = z, r = t.r });
            }
            input.baseSolids = near;
        }
        input.undergrowthShare = look.undergrowth;
        RunTufts copies = tufts;
        input.tuftRecords = copies != null;
        input.cover = cover != null;
        Vector3 offset = ToScene(p.ce, p.cn, 0f);
        bool houses = Houses;
        jobs++;
        Task.Run(() =>
        {
            var done = new Done { piece = p, detail = true };
            try
            {
                TvWorld w = TvWorldBuilder.Build(input);
                if (copies != null) done.tuftSet = copies.Prepare(w.tuftRecords, offset);
                done.arrays = Parts(w.meshes, true, houses, radius);
            }
            catch (Exception e)
            {
                Debug.LogError("RunWorld: could not build the undergrowth at " + p.ce.ToString("0") + ", " + p.cn.ToString("0") + ": " + e);
            }
            finished.Enqueue(done);
        });
    }

    // The full trees of a piece that was built far away: the piece is built again (the same trees in the same places)
    // and only its full trees are kept
    void StartTrees(Piece p)
    {
        p.treesBuilding = true;
        TvWorldInput input = Input(p);
        input.flags = new List<float>();
        input.flagsOnRoof = new List<bool>();
        for (int i = 0; i < flagPoints.Count; i++)
        {
            double x = flagPoints[i].e - p.ce, z = flagPoints[i].n - p.cn;
            if (x < -Half || x >= Half || z < -Half || z >= Half) continue;
            input.flags.Add((float)x);
            input.flags.Add((float)z);
            input.flagsOnRoof.Add(flagOnRoof[i]);
        }
        jobs++;
        Task.Run(() =>
        {
            var done = new Done { piece = p, trees = true };
            try
            {
                TvWorld w = TvWorldBuilder.Build(input);
                w.meshes.RemoveAll(m => !IsFullTrees(m.name, m.group));
                done.arrays = Parts(w.meshes, false, false);
            }
            catch (Exception e)
            {
                Debug.LogError("RunWorld: could not build the trees at " + p.ce.ToString("0") + ", " + p.cn.ToString("0") + ": " + e);
            }
            finished.Enqueue(done);
        });
    }

    // A piece's meshes as the graphics card gets them, in parts of at most MaxCorners corners so none stops the game
    // when it is handed over (2026-11-26, Anders on Fossum Ultra: a piece's undergrowth of 1-1.5 million corners cost
    // 100-200 ms). The undergrowth, thickets and litter are also cut into 16 m squares, so the graphics card skips the
    // squares behind the runner and beside the picture.
    const int MaxCorners = 48000;

    static List<TvWorldView.MeshArrays> Parts(List<TvMesh> meshes, bool detail, bool houses, int radius = Half, bool town = false)
    {
        var list = new List<TvWorldView.MeshArrays>(meshes.Count);
        for (int i = 0; i < meshes.Count; i++)
        {
            TvMesh m = meshes[i];
            if (m == null) continue;
            // Meshes drawn with the same material at the same distances, with or without shadows alike, become one
            // (stones and cliffs, small stones and dead wood, wires and water): each mesh is a call of its own to the
            // graphics card, several hundred in a picture
            if (Joinable(m) && m.VertexCount < MaxCorners / 2)
                for (int k = i + 1; k < meshes.Count; k++)
                {
                    TvMesh o = meshes[k];
                    if (o == null || !Joinable(o) || o.group != m.group || o.castShadows != m.castShadows || o.Textured != m.Textured
                        || TvWorldView.IsTownName(o.name) != TvWorldView.IsTownName(m.name)      // (the town's own shader and corners)
                        || m.VertexCount + o.VertexCount > MaxCorners) continue;
                    m.Append(o);
                    o.Recycle();
                    meshes[k] = null;
                }
            bool cut = detail && m.name != "Town houses full";
            // In a town in four, so that what stands behind the houses can be left out bit by bit (RunHides, 2026-12-30: with
            // the hidden parts gone there are no more calls to the graphics card than before, and two thirds of the triangles go)
            bool four = town && !detail && m.group != TvMesh.Far && m.triangles.Count >= 1800;
            TvMeshOrder.Reorder(m);
            // the undergrowth in 16 m squares, whatever size the build
            list.AddRange(TvWorldView.MeshArrays.Split(m, radius, cut ? Math.Max(1, radius / 8) : four ? 2 : 1, MaxCorners));
            m.Recycle();
        }
        // How high each reaches, for what the houses hide (RunHides)
        if (houses) foreach (TvWorldView.MeshArrays a in list) a.Measure();
        return list;
    }

    // Not the meshes that are told apart by their name later (AddMesh, MakeBase, MakeDetail)
    static bool Joinable(TvMesh m) => m.name != "Trees" && m.name != "Trees far" && m.name != "Town houses" && m.name != "Town houses full"
        && !m.name.StartsWith("Undergrowth", StringComparison.Ordinal) && (m.Textured || !m.name.StartsWith("Ground", StringComparison.Ordinal));

    static bool IsFullTrees(string name, int group) => group == TvMesh.Near && name == "Trees";

    void MakeTrees(Piece p, List<TvWorldView.MeshArrays> arrays)
    {
        if (p.root == null || p.treesNear || p.dist > TreesReach + 60f) return;
        foreach (TvWorldView.MeshArrays m in arrays)
        {
            Renderer r = AddMesh(p.root.transform, m, p.treeMeshes, p);
            p.near.Add(r);
            p.treeRenderers.Add(r);
        }
        p.treesNear = true;
        p.treesOwn = true;
        ShowTier(p, true);
        if (Loading) EndFade(p);
    }

    void DropTrees(Piece p)
    {
        foreach (Renderer r in p.treeRenderers)
        {
            p.near.Remove(r);
            if (r != null) Destroy(r.gameObject);
        }
        p.treeRenderers.Clear();
        foreach (Mesh m in p.treeMeshes) if (m != null) Destroy(m);
        p.treeMeshes.Clear();
        p.treesNear = false;
        p.treesOwn = false;
        ShowTier(p, true);
    }

    // Meshes go to the graphics card a few at a time: about 4 ms a frame while running, more while loading
    void HandOver()
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        int budget = Loading ? 40 : 4;
        while (uploading.Count > 0 && watch.ElapsedMilliseconds < budget)
        {
            // One mesh at a time (2026-11-26, Anders on Fossum: one piece's meshes all at once cost 60-170 ms): a
            // piece is only put together once all its meshes are made, and the time is checked after each
            Done next = uploading.Peek();
            Piece np = next.piece;
            bool wanted = Current(np);
            if (wanted && next.arrays != null && next.made < next.arrays.Count)
            {
                TvWorldView.MeshArrays a = next.arrays[next.made++];
                long m0 = perf.ElapsedTicks;
                a.mesh = TvWorldView.ToMesh(a);
                a.Release();
                a.mesh.UploadMeshData(true);
                NoteMesh(a, perf.ElapsedTicks - m0);
                continue;
            }
            Done done = uploading.Dequeue();
            jobs--;
            Piece p = done.piece;
            if (done.detail) p.detailBuilding = false;
            else if (done.trees) p.treesBuilding = false;
            else p.building = false;
            bool kept = Current(p);
            if (kept && done.arrays == null) p.failures++;
            if (!kept || done.arrays == null)
            {
                // Left behind while it was being built, or it failed: built again if it is needed after all
                if (done.arrays != null) foreach (TvWorldView.MeshArrays a in done.arrays) { a.Release(); if (a.mesh != null) { Destroy(a.mesh); a.mesh = null; } }
                continue;
            }
            if (done.detail) MakeDetail(p, done.arrays, done.tuftSet);
            else if (done.trees) MakeTrees(p, done.arrays);
            else MakeBase(p, done);
            // Meshes made ahead that were not used after all (the runner moved on meanwhile)
            foreach (TvWorldView.MeshArrays a in done.arrays) { a.Release(); if (a.mesh != null) { Destroy(a.mesh); a.mesh = null; } }
            // One piece put together a frame is enough while running
            if (!Loading) break;
        }
    }

    GameObject Root(Piece p, string name)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        go.transform.position = ToScene(p.ce, p.cn, 0f);
        return go;
    }

    // The slowest single mesh since the last RunPerf line: which, how big, how long
    string slowMesh;
    double slowMeshMs;

    void NoteMesh(TvWorldView.MeshArrays a, long ticks)
    {
        double ms = ticks * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        if (ms <= slowMeshMs) return;
        slowMeshMs = ms;
        slowMesh = a.name + " " + a.count.ToString("N0") + " corners " + ms.ToString("0.0") + " ms";
    }

    Renderer AddMesh(Transform parent, TvWorldView.MeshArrays source, List<Mesh> keep, Piece owner)
    {
        Mesh mesh = source.mesh;
        source.mesh = null;
        if (mesh == null)
        {
            long m0 = perf.ElapsedTicks;
            mesh = TvWorldView.ToMesh(source);
            source.Release();
            mesh.UploadMeshData(true);
            NoteMesh(source, perf.ElapsedTicks - m0);
        }
        keep.Add(mesh);
        var go = new GameObject(source.name);
        go.transform.SetParent(parent, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = go.AddComponent<MeshRenderer>();
        // Winter: the undergrowth under the snow, on computers that draw it as meshes too
        if (ExtraModes.Snow && source.name.StartsWith("Undergrowth", StringComparison.Ordinal)) r.enabled = false;
        r.sharedMaterial = townMaterial != null && TvWorldView.IsTown(source) ? townMaterial
            : source.HasUvs ? atlasMaterial
            : source.name == "Ground paved" && pavedMaterial != null ? pavedMaterial
            : source.name.StartsWith("Ground", StringComparison.Ordinal) ? groundMaterial
            : TvWorldView.IsWater(source) ? waterMaterial : plainMaterial;
        bool throws = source.castShadows && look.shadows > 0;
        r.shadowCastingMode = throws && shade == null ? ShadowCastingMode.On : ShadowCastingMode.Off;
        if (throws && shade != null) owner?.casters.Add(r);
        r.receiveShadows = look.shadows > 0;
        r.lightProbeUsage = LightProbeUsage.Off;
        r.reflectionProbeUsage = ReflectionProbeUsage.Off;
        r.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
        r.allowOcclusionWhenDynamic = false;
        if (owner != null) NotePart(owner, r, source.tops, transform.InverseTransformPoint(parent.position));
        return r;
    }

    void MakeBase(Piece p, Done done)
    {
        p.world = done.world;
        p.root = Root(p, "Piece " + p.ix + "," + p.iz);
        p.nearOn = p.dist < look.near;
        foreach (TvWorldView.MeshArrays m in done.arrays)
        {
            Renderer r = AddMesh(p.root.transform, m, p.meshes, p);
            if (m.group == TvMesh.Near) p.near.Add(r);
            if (IsFullTrees(m.name, m.group)) p.treesNear = true;
            if (m.name == "Town houses") p.lean.Add(r);
            else if (m.group == TvMesh.Far)
            {
                p.far.Add(r);
                if (m.name == "Trees far") p.farTrees.Add(r);
            }
        }
        p.screens = done.screens;
        wallsNew |= p.screens != null && p.screens.Length > 0;
        ShowTier(p);
        p.thingSet = things != null ? done.thingSet : null;
        p.coverSet = cover != null ? done.coverSet : null;
        if (p.world.windowWalls.Count > 0) windowVersion++;
        // The street lamps, for the night's light
        List<float> lampList = p.world.lamps;
        if (lampList.Count >= 3)
        {
            Vector3 at = ToScene(p.ce, p.cn, 0f);
            p.lamps = new Vector3[lampList.Count / 3];
            lampVersion++;
            for (int i = 0; i < p.lamps.Length; i++) p.lamps[i] = at + new Vector3(lampList[i * 3], lampList[i * 3 + 1], lampList[i * 3 + 2]);
        }
        // The trees as copies (RunTrees): nothing more to make for them
        float lo = float.MaxValue, hi = float.MinValue;
        if (p.world.ground != null) foreach (float g in p.world.ground) { if (g < lo) lo = g; if (g > hi) hi = g; }
        p.minY = lo <= hi ? lo : 0f;
        p.maxY = lo <= hi ? hi : 0f;
        if (trees != null && done.treeSet != null)
        {
            p.treeSet = done.treeSet;
            p.treesNear = true;
            p.treesFar = p.dist >= look.near;
        }
        // The solids, in metres from Origin
        List<TvSolid> list = p.world.solids;
        float ox = (float)(p.ce - anchorE), oz = (float)(p.cn - anchorN);
        var free = new List<float>(list.Count * 3);
        foreach (TvSolid t in list)
        {
            if (t.walled) continue;     // (its wall's block keeps the runner off, TakeWalls)
            free.Add(t.x + ox);
            free.Add(t.z + oz);
            free.Add(t.r);
        }
        p.solids = free.ToArray();
        TakeWalls(p, ox, oz);
        // Where the flags really stand (beside the stone or knoll they mark)
        for (int i = 0; i < p.flags.Count && i * 2 + 1 < p.world.flagSpots.Count; i++)
        {
            flagE[p.flags[i]] = p.ce + p.world.flagSpots[i * 2];
            flagN[p.flags[i]] = p.cn + p.world.flagSpots[i * 2 + 1];
        }
        p.ready = true;
        TapePiece(p);
    }

    void MakeDetail(Piece p, List<TvWorldView.MeshArrays> arrays, RunTufts.Set tuftSet = null)
    {
        Piece owner = p.parent ?? p;
        if (owner.root == null) return;
        if (p.seen > look.detail + 16f) return;   // the runner has moved on meanwhile
        EndFade(p);
        p.detail = new GameObject("Detail");
        p.tuftSet = tufts != null ? tuftSet : null;
        p.detail.transform.SetParent(owner.root.transform, false);
        if (p.parent != null) p.detail.transform.localPosition = new Vector3((float)(p.ce - owner.ce), 0f, (float)(p.cn - owner.cn));
        foreach (TvWorldView.MeshArrays m in arrays)
        {
            Renderer added = AddMesh(p.detail.transform, m, p.detailMeshes, p.parent ?? p);
            // (switched off by AddMesh: the undergrowth under the snow stays off)
            if (!added.enabled) continue;
            added.enabled = false;
            p.fadeIn.Add(added);
            // The full houses stand where the leaner ones were
            if (m.name == "Town houses full")
            {
                p.leanHidden = true;
                foreach (Renderer r in p.lean) if (r != null && r.enabled) p.fadeOut.Add(r);
            }
        }
        // The undergrowth and the full houses fade in, the leaner houses out (at once while loading: nobody sees it)
        StartFade(p, null);
        if (Loading) EndFade(p);
    }

    // smooth: the detail fades out (and the leaner houses in) before it is thrown away
    void DropDetail(Piece p, bool smooth = false)
    {
        EndFade(p);
        GameObject old = p.detail;
        p.tuftSet = null;   // the copies fade out by distance (RunTufts), nothing more to do for them
        var oldMeshes = new List<Mesh>(p.detailMeshes);
        p.detailMeshes.Clear();
        p.detail = null;
        Action throwAway = () =>
        {
            foreach (Mesh m in oldMeshes) if (m != null) Destroy(m);
            if (old != null) Destroy(old);
        };
        bool leanBack = p.leanHidden;
        p.leanHidden = false;
        if (!smooth || old == null)
        {
            if (leanBack) foreach (Renderer r in p.lean) if (r != null) r.enabled = p.nearOn;
            throwAway();
            return;
        }
        foreach (Renderer r in old.GetComponentsInChildren<Renderer>()) if (r.enabled) p.fadeOut.Add(r);
        if (leanBack && p.nearOn) foreach (Renderer r in p.lean) if (r != null && !r.enabled) p.fadeIn.Add(r);
        StartFade(p, throwAway);
    }

    void Drop(Piece p)
    {
        p.gone = true;
        EndFade(p);
        partsNew = true;
        wallsNew |= p.screens != null && p.screens.Length > 0;
        hiddenPieces.Remove(p);
        p.hidden = false;
        if (p.peopleOn && people != null) people.Despawn(Key(p.ix, p.iz));
        p.peopleOn = false;
        DropDetail(p);
        if (p.quads != null)
            foreach (Piece q in p.quads)
            {
                q.gone = true;
                EndFade(q);
                DropDetail(q);
            }
        p.quads = null;
        foreach (Mesh m in p.treeMeshes) if (m != null) Destroy(m);
        p.treeMeshes.Clear();
        p.treeRenderers.Clear();
        p.treesNear = p.treesOwn = false;
        p.farTrees.Clear();
        p.treeSet = null;
        p.thingSet = null;
        if (p.world != null && p.world.windowWalls.Count > 0) windowVersion++;
        if (p.lamps != null) lampVersion++;
        p.lamps = null;
        p.lean.Clear();
        foreach (Mesh m in p.meshes) if (m != null) Destroy(m);
        p.meshes.Clear();
        if (p.root != null) Destroy(p.root);
        p.root = null;
        p.world = null;
        p.solids = null;
        p.walls = null;
        p.ready = false;
    }
}
