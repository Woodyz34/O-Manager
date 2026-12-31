using System.Collections.Generic;
using System.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// Route analysis game mode, for learning route choice (e.g. in a club). Nobody picks a runner and nobody runs:
// everyone draws the whole course, stretch after stretch, the way they would run it themselves in a real race.
// When everyone has drawn, the routes are compared leg by leg on the map (RouteCompareView): every drawn route with
// the time a standard runner would need on it, and the computer's fastest route. Played on its own.
//
// The drawing follows the same rules as in a race (ManualPathDrawer): no lines through walls, houses or barriers.
// Each player works out their own routes (the drawn line made into a route with A*, as in a race) and shares a
// simplified copy and the times on their NetworkPlayer, so everyone can draw everyone's routes.
public static class RouteAnalysis
{
    public const float StandardSpeed = 85f;
    public const string RunnerName = "Standard runner";

    public static bool On => ExtraModes.Is(ExtraMode.RouteAnalysis) && RelayRace.Active == null;

    // Instead of the choose-a-runner screen: everyone is ready at once. The standard runner's speed is only used to
    // turn the routes into times.
    public static void Begin(NetworkPlayer local)
    {
        AgentMovement agent = local.agentMovement;
        CardData standard = new CardData(RunnerName, StandardSpeed, 100f, null, null, "", true, null);
        agent.SetRunner(standard);
        local.relayRunnerName = RunnerName;
        if (local.manager != null && local.manager.ChooseRunnerPanel != null)
        {
            local.manager.ChooseRunnerPanel.SetActive(false);
        }
        if (GameModeRuntime.Host.GetComponent<RouteAnalysisWatcher>() == null)
        {
            GameModeRuntime.Host.gameObject.AddComponent<RouteAnalysisWatcher>();
        }
        local.SetHasChoosenRunner();
        // Nobody runs, so the race leaderboard has nothing to show (it also showed through the comparison panel)
        GameObject board = GameObject.Find("LeaderboardPanel");
        if (board != null) board.SetActive(false);
        // (No message at the start: it covered the start control, where the first line is drawn from)
    }

    // Everyone is ready: draw the whole course before anything else happens (the same drawing as a relay leg)
    public static void StartDrawing(AgentMovement agent)
    {
        agent.relaySegments = new List<List<Vector2Int>>();
        ownLines = null;
        // No race clock: it only showed how long the drawing took (2026-12-22, Anders: this is no contest)
        NetworkPlayer np = agent.GetComponent<NetworkPlayer>();
        if (np != null && np.clock != null) np.clock.HideClock();
        agent.manualPathDrawer.BeginRelayLeg();
        agent.startView();
    }

    // The last stretch is drawn: work out the times and share the routes. Each route is the drawn line made into
    // grid cells (A* close to the line, as in a race), then made smooth the way the route choice game does it:
    // straight wherever that is no slower, with rounded corners. That smooth line is what is timed and shown.
    public static void OnCourseDrawn(AgentMovement agent)
    {
        NetworkPlayer np = agent.GetComponent<NetworkPlayer>();
        PathfindingManager manager = agent.pathfindingManager;
        agent.manualPathDrawer.timeToDraw = false;
        agent.canRunNextSegment = false;
        agent.WaitingForAllPlayersToDraw = true; // stops the clock
        if (np == null || manager == null) return;

        List<List<Vector2Int>> legs = agent.relaySegments;
        int count = Mathf.Min(legs.Count, np.analysisLegTimes.Length);
        RouteChoiceGenerator generator = Generator(manager, agent.originalBaseSpeed);
        List<List<Vector2>> lines = new List<List<Vector2>>();
        for (int k = 0; k < count; k++)
        {
            RouteChoice timed = generator.Timed(legs[k], true);
            lines.Add(timed != null ? timed.points : new List<Vector2>());
            // A route over ground nobody can run on is shared with its time made negative, so it can be marked
            int seconds = timed != null ? Mathf.Max(1, Mathf.RoundToInt(timed.seconds)) : 0;
            np.analysisLegTimes.Set(k, timed != null && timed.crossesBlocked ? -seconds : seconds);
        }

        ownLines = lines;

        // The lines, made simpler until they fit in what is shared
        int scale = Scale(manager);
        int cols = manager.speedGrid2D.GetLength(1) * scale;
        float tolerance = 0.15f;
        List<List<Vector2>> simple = null;
        for (int attempt = 0; attempt < 24; attempt++)
        {
            simple = new List<List<Vector2>>();
            int total = 0;
            for (int k = 0; k < count; k++)
            {
                List<Vector2> s = Simplify(lines[k], tolerance);
                simple.Add(s);
                total += s.Count;
            }
            if (total <= np.analysisPoints.Length) break;
            tolerance *= 1.3f;
        }
        int at = 0;
        for (int k = 0; k < count; k++)
        {
            foreach (Vector2 p in simple[k])
            {
                if (at >= np.analysisPoints.Length) break;
                np.analysisPoints.Set(at++, Mathf.RoundToInt(p.y * scale) * cols + Mathf.RoundToInt(p.x * scale));
            }
            np.analysisLegEnds.Set(k, at);
        }
        np.analysisLegCount = count;
        np.analysisDone = true;
    }

    // The local player's own lines, whole: what is shared is made simpler, and could cut a corner of a wall
    static List<List<Vector2>> ownLines;

    // The shared points are grid coordinates in quarter cells (whole cells on a very big grid, so they fit in an int)
    static int Scale(PathfindingManager manager)
    {
        long cells = (long)manager.speedGrid2D.GetLength(0) * manager.speedGrid2D.GetLength(1);
        return cells * 16 < int.MaxValue ? 4 : 1;
    }

    public static bool IsSprint(PathfindingManager manager)
    {
        return CourseLoader.LoadedMap != null ? CourseLoader.LoadedMap.IsSprint : manager.cellSize / MapDefinition.WorldUnitsPerMeter < 5f;
    }

    // The same smoothing and timing as the route choice game, with this runner's speed
    public static RouteChoiceGenerator Generator(PathfindingManager manager, float baseSpeed)
    {
        // Ground nobody can run on (a building, a fence, private land) counts as 100 times slower than open ground
        // when a drawn line goes over it, so going through is never faster than the way round
        return new RouteChoiceGenerator(manager.speedGrid2D, manager.slopeFactors, manager.cellSize,
            baseSpeed * TerrainSpeedModel.RaceSpeedScale, PackRunning.GameSecondsPerSecond, IsSprint(manager)) { BlockedSpeed = 0.01f, Fine = Fine(manager) };
    }

    // Forest maps: the 2 m ground of the loaded map (FineGround), made the first time it is asked for; null on sprint maps
    public static FineGround Fine(PathfindingManager manager)
    {
        if (manager == null || manager.speedGrid2D == null) return null;
        FineGround.Load(CourseLoader.LoadedMap, manager.speedGrid2D, manager.cellSize / MapDefinition.WorldUnitsPerMeter);
        return FineGround.Build(manager.speedGrid2D);
    }

    // A point in grid coordinates (cell centres on whole numbers) on the map
    public static Vector3 GridToWorld(PathfindingManager manager, Vector2 p)
    {
        Vector3 origin = manager.GridToWorldPosition(0, 0);
        return new Vector3(origin.x + p.x * manager.cellSize, origin.y + p.y * manager.cellSize, origin.z);
    }

    // Douglas-Peucker: keeps the corners of a route, drops the cells in between
    public static List<Vector2Int> Simplify(List<Vector2Int> route, float tolerance)
    {
        if (route == null || route.Count <= 2) return route != null ? new List<Vector2Int>(route) : new List<Vector2Int>();
        bool[] keep = new bool[route.Count];
        keep[0] = keep[route.Count - 1] = true;
        Stack<Vector2Int> spans = new Stack<Vector2Int>();
        spans.Push(new Vector2Int(0, route.Count - 1));
        while (spans.Count > 0)
        {
            Vector2Int span = spans.Pop();
            Vector2 a = route[span.x];
            Vector2 b = route[span.y];
            float worst = 0f;
            int index = -1;
            for (int i = span.x + 1; i < span.y; i++)
            {
                float d = DistanceToSegment(route[i], a, b);
                if (d > worst) { worst = d; index = i; }
            }
            if (index >= 0 && worst > tolerance)
            {
                keep[index] = true;
                spans.Push(new Vector2Int(span.x, index));
                spans.Push(new Vector2Int(index, span.y));
            }
        }
        List<Vector2Int> result = new List<Vector2Int>();
        for (int i = 0; i < route.Count; i++) if (keep[i]) result.Add(route[i]);
        return result;
    }

    public static List<Vector2> Simplify(List<Vector2> route, float tolerance)
    {
        if (route == null || route.Count <= 2) return route != null ? new List<Vector2>(route) : new List<Vector2>();
        bool[] keep = new bool[route.Count];
        keep[0] = keep[route.Count - 1] = true;
        Stack<Vector2Int> spans = new Stack<Vector2Int>();
        spans.Push(new Vector2Int(0, route.Count - 1));
        while (spans.Count > 0)
        {
            Vector2Int span = spans.Pop();
            float worst = 0f;
            int index = -1;
            for (int i = span.x + 1; i < span.y; i++)
            {
                float d = DistanceToSegment(route[i], route[span.x], route[span.y]);
                if (d > worst) { worst = d; index = i; }
            }
            if (index >= 0 && worst > tolerance)
            {
                keep[index] = true;
                spans.Push(new Vector2Int(span.x, index));
                spans.Push(new Vector2Int(index, span.y));
            }
        }
        List<Vector2> result = new List<Vector2>();
        for (int i = 0; i < route.Count; i++) if (keep[i]) result.Add(route[i]);
        return result;
    }

    static float DistanceToSegment(Vector2 p, Vector2 a, Vector2 b)
    {
        Vector2 ab = b - a;
        float t = ab.sqrMagnitude > 0f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude) : 0f;
        return Vector2.Distance(p, a + ab * t);
    }

    // Everyone's shared routes, for the comparison
    public static List<RouteEntry> SharedRoutes()
    {
        List<RouteEntry> entries = new List<RouteEntry>();
        PathfindingManager manager = Object.FindObjectOfType<PathfindingManager>();
        if (manager == null || manager.speedGrid2D == null) return entries;
        int scale = Scale(manager);
        int cols = manager.speedGrid2D.GetLength(1) * scale;
        int legs = manager.controlPoints.Count - 1;
        List<Color> used = new List<Color>();
        foreach (NetworkPlayer player in NetworkPlayer.All())
        {
            if (player.Object == null || !player.Object.IsValid || !player.analysisDone) continue;
            RouteEntry entry = new RouteEntry
            {
                label = BearMode.Name(player),
                isLocal = player.Object.HasStateAuthority,
                color = RouteEntry.Distinct(RouteEntry.ColorOf(player, entries.Count), used),
                legs = new List<Vector3>[legs + 1],
                times = new int[legs + 1],
                crosses = new bool[legs + 1],
                estimated = true
            };
            int start = 0;
            for (int k = 0; k < player.analysisLegCount && k < legs; k++)
            {
                int end = player.analysisLegEnds[k];
                List<Vector3> points = new List<Vector3>();
                bool own = entry.isLocal && ownLines != null && k < ownLines.Count;
                if (own) foreach (Vector2 p in ownLines[k]) points.Add(GridToWorld(manager, p));
                for (int i = start; i < end && !own; i++)
                {
                    int packed = player.analysisPoints[i];
                    points.Add(GridToWorld(manager, new Vector2((float)(packed % cols) / scale, (float)(packed / cols) / scale)));
                }
                // Every route starts and ends on the controls
                if (points.Count > 0)
                {
                    points.Insert(0, manager.controlPoints[k].position);
                    points.Add(manager.controlPoints[k + 1].position);
                }
                entry.legs[k + 1] = points;
                int shared = player.analysisLegTimes[k];
                entry.times[k + 1] = Mathf.Abs(shared);
                entry.crosses[k + 1] = shared < 0;
                start = end;
            }
            entries.Add(entry);
        }
        entries.Sort((a, b) => b.isLocal.CompareTo(a.isLocal));
        return entries;
    }

    public static List<string> StillDrawing()
    {
        List<string> names = new List<string>();
        foreach (NetworkPlayer player in NetworkPlayer.All())
        {
            if (!NetworkPlayer.WaitedFor(player) || player.analysisDone) continue;
            names.Add(player.Object.HasStateAuthority ? "you" : BearMode.Name(player));
        }
        return names;
    }
}

// One player's routes, leg by leg (index 1 = start to control 1), with the time on each leg
public class RouteEntry
{
    public string label;
    public bool isLocal;
    public Color color;
    public List<Vector3>[] legs;
    public int[] times;          // seconds, 0 = not known
    public bool[] crosses;       // route analysis: the route goes over ground nobody can run on (null after a race)
    public bool estimated;       // worked out from the route (route analysis), not run

    static readonly Color[] Palette =
    {
        new Color(0.91f, 0.45f, 0.16f), new Color(0.13f, 0.47f, 0.85f), new Color(0.20f, 0.62f, 0.33f),
        new Color(0.80f, 0.16f, 0.30f), new Color(0.55f, 0.30f, 0.75f), new Color(0.10f, 0.65f, 0.70f),
        new Color(0.85f, 0.70f, 0.10f), new Color(0.45f, 0.30f, 0.20f), new Color(0.30f, 0.30f, 0.30f), new Color(0.95f, 0.35f, 0.70f)
    };

    // The player's own colour, as their runner dot on the map
    public static Color ColorOf(NetworkPlayer player, int index)
    {
        BodyHandler body = player.GetComponent<BodyHandler>();
        if (body != null && body.cirkel != null)
        {
            Color own = body.cirkel.material != null ? body.cirkel.material.color : body.cirkel.color;
            own.a = 1f;
            return own;
        }
        return Palette[index % Palette.Length];
    }

    // Two players can have (nearly) the same colour, and a very dark one looks like the computer's route: then the
    // next free colour of the palette is taken, so every route can be told apart. The colour is added to used.
    public static Color Distinct(Color wanted, List<Color> used)
    {
        Color pick = wanted;
        bool dark = wanted.r + wanted.g + wanted.b < 0.6f;
        if (dark || Taken(wanted, used))
        {
            foreach (Color c in Palette)
            {
                if (Taken(c, used)) continue;
                pick = c;
                break;
            }
        }
        used.Add(pick);
        return pick;
    }

    static bool Taken(Color c, List<Color> used)
    {
        foreach (Color u in used)
        {
            float d = Mathf.Abs(c.r - u.r) + Mathf.Abs(c.g - u.g) + Mathf.Abs(c.b - u.b);
            if (d < 0.35f) return true;
        }
        return false;
    }

    public int Total
    {
        get
        {
            int sum = 0;
            for (int k = 1; k < times.Length; k++)
            {
                if (times[k] <= 0) return 0;
                sum += times[k];
            }
            return sum;
        }
    }
}

// Route analysis: while the others are still drawing, says who; when everyone is done, opens the comparison
public class RouteAnalysisWatcher : MonoBehaviour
{
    GameObject waitPanel;
    TextMeshProUGUI waitText;
    RouteCompareView view;
    float next;

    void Update()
    {
        if (Time.unscaledTime < next || view != null) return;
        next = Time.unscaledTime + 0.4f;
        NetworkPlayer local = NetworkPlayer.Local;
        if (local == null || local.Object == null || !local.Object.IsValid || !local.analysisDone) return;
        List<string> drawing = RouteAnalysis.StillDrawing();
        if (drawing.Count == 0)
        {
            OpenComparison();
            return;
        }
        if (waitPanel == null) BuildWaitPanel();
        if (waitText != null) waitText.text = "<b>Your routes are done.</b>\nWaiting for " + string.Join(", ", drawing) + " to finish drawing...";
    }

    void BuildWaitPanel()
    {
        GameObject canvas = GameObject.FindGameObjectWithTag("Canvas");
        if (canvas == null) return;
        Image card = CourseUI.CardPanel("Waiting for the others", canvas.transform);
        waitPanel = card.gameObject;
        CourseUI.Place(card.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0, 40), new Vector2(900, 150));
        waitText = CourseUI.Text("Text", card.transform, "", 26, CourseUI.Ink, FontStyles.Normal, TextAlignmentOptions.TopLeft);
        CourseUI.Place(waitText.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(28, -18), new Vector2(560, 120));
        Button now = CourseUI.Button("Compare now", card.transform, "Compare now", CourseUI.ButtonKind.Primary, OpenComparison, 22);
        CourseUI.Place((RectTransform)now.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-24, 0), new Vector2(290, 60));
    }

    void OpenComparison()
    {
        if (waitPanel != null) Destroy(waitPanel);
        view = RouteCompareView.OpenShared();
    }

    void OnDestroy()
    {
        if (waitPanel != null) Destroy(waitPanel);
    }
}

// Everyone's route on one leg, side by side on the map, with the time on it and the computer's fastest route.
// Leg 0 is the whole course with everyone's total time.
// Opened from the results page after a race (the routes are cut out of the replay recording,
// with the split times), and in route analysis with the routes everyone drew (RouteAnalysis.SharedRoutes).
public class RouteCompareView : MonoBehaviour
{
    List<RouteEntry> entries = new List<RouteEntry>();
    System.Func<List<RouteEntry>> source;   // route analysis: asked again, as late players finish drawing
    System.Action onClose;
    bool shared;
    int leg;

    Camera cam;
    CameraController cameraController;
    Vector3 savedPosition;
    Quaternion savedRotation;
    float savedSize;

    // The points everybody ran between: the start, every control, the finish. In a relay with forks only those all teams have, and
    // between them each took the branch of its own (no computer's route there)
    List<Transform> stops;
    int[] numbers;          // the controls' numbers, a fork counted as one
    bool[] forked;          // the way to this stop had a fork

    readonly List<GameObject> drawn = new List<GameObject>();
    // The lines on the map, to be shown clearly or faded without being made again
    class DrawnLine
    {
        public int who;         // index of the player, -1 the computer
        public int order;       // over its own edge
        public MeshRenderer line;
        public List<Vector3> points;    // null for an edge
    }
    readonly List<DrawnLine> lines = new List<DrawnLine>();
    readonly Dictionary<int, Image> rows = new Dictionary<int, Image>();
    int listHover = -2, mapHover = -2, lit = -3;    // the route under the mouse, in the list and on the map
    RectTransform nameTag;
    GameObject board;       // the leaderboard, hidden meanwhile
    TextMeshProUGUI tagText;
    MaterialPropertyBlock tint;
    GameObject panel;
    TextMeshProUGUI heading;
    RectTransform list;
    Button previous;
    Button next;
    Button back;
    // The computer's fastest route on every leg (index 1 = start to control 1), worked out in the background one leg
    // after the other, and the leg shown when it was last drawn
    RouteChoice[] computer;
    volatile bool stopWorking;
    volatile int computerRun;   // a new run of StartComputer stops the one before
    int computerShown = -1;
    int focus = -2;         // the route shown clearly, the others faded: -2 = all, -1 = the computer's, else a player
    float nextPoll;
    static Material material;

    static readonly HashSet<Renderer> hiddenRunnerRenderers = new HashSet<Renderer>();
    static readonly HashSet<Canvas> hiddenRunnerCanvases = new HashSet<Canvas>();

    PathfindingManager Manager => FindObjectOfType<PathfindingManager>();
    int Legs => stops != null ? stops.Count - 1 : 0;

    // The stops of the course (or relay leg) that was run. race null: every point
    public static List<Transform> StopsOf(IRaceStats race, out int[] numbers, out bool[] forked)
    {
        PathfindingManager manager = FindObjectOfType<PathfindingManager>();
        var all = race != null ? race.Points : manager != null ? manager.controlPoints : null;
        if (all == null) all = new List<Transform>();
        LegRoute route = race?.RunRoute;
        bool parts = route != null && route.commonOrdinal.Count == all.Count;
        var stops = new List<Transform>();
        for (int i = 0; i < all.Count; i++) if (!parts || route.commonOrdinal[i] >= 0) stops.Add(all[i]);
        numbers = new int[stops.Count];
        forked = new bool[stops.Count];
        for (int k = 1; k < stops.Count; k++)
        {
            forked[k] = parts && k < route.segmentBranch.Count && route.segmentBranch[k] >= 0;
            numbers[k] = numbers[k - 1] + (forked[k] ? 2 : 1);
        }
        return stops;
    }

    // After a race: the recorded routes and the split times
    public static RouteCompareView Open(IRaceStats race, List<RelayTrack> tracks, int leg, System.Action onClose, string backLabel = "Back to the results")
    {
        RouteCompareView view = new GameObject("Route choices").AddComponent<RouteCompareView>();
        view.onClose = onClose;
        view.stops = StopsOf(race, out view.numbers, out view.forked);
        view.entries = FromTracks(race, tracks ?? new List<RelayTrack>(), view.stops);
        view.Build(backLabel);
        view.StartComputer();
        view.Show(leg);
        return view;
    }

    // Route analysis: the drawn routes; the host takes everyone back to the lobby from here
    public static RouteCompareView OpenShared()
    {
        RouteCompareView view = new GameObject("Route choices").AddComponent<RouteCompareView>();
        view.shared = true;
        view.stops = StopsOf(null, out view.numbers, out view.forked);
        view.source = RouteAnalysis.SharedRoutes;
        view.entries = view.source();
        view.Build(CompetitionFlow.LocalIsHost() ? CompetitionFlow.BackButtonText : "The host takes everyone back to the lobby");
        view.StartComputer();
        view.Show(0);
        return view;
    }

    void Build(string backLabel)
    {
        NetworkPlayer local = NetworkPlayer.Local;
        cameraController = local != null ? local.GetComponent<CameraController>() : null;
        cam = cameraController != null && cameraController.cam != null ? cameraController.cam : Camera.main;
        if (cameraController != null) cameraController.enabled = false;
        savedPosition = cam.transform.position;
        savedRotation = cam.transform.rotation;
        savedSize = cam.orthographicSize;
        if (material == null) material = new Material(Shader.Find("Sprites/Default"));
        HideRunners(true);

        GameObject canvas = GameObject.FindGameObjectWithTag("Canvas");
        if (canvas == null) return;
        // The race's leaderboard would stick out behind the list
        board = GameObject.Find("LeaderboardPanel");
        if (board != null) board.SetActive(false);
        Image card = CourseUI.CardPanel("Route choices", canvas.transform);
        panel = card.gameObject;
        CourseUI.Place(card.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(24, 0), new Vector2(560, 940));
        heading = CourseUI.Text("Heading", card.transform, "", 34, CourseUI.Ink, FontStyles.Bold);
        CourseUI.Place(heading.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(28, -20), new Vector2(504, 90));

        // Everybody, however many there are
        list = CourseUI.ScrollList("Routes", card.transform, out ScrollRect scroll);
        CourseUI.Stretch((RectTransform)scroll.transform, 28, 36, 116, 246);
        CourseUI.Column(list.gameObject, 6, new RectOffset(0, 0, 0, 0)).childForceExpandHeight = false;
        FastScroll.Add(scroll)?.OnLightCard();
        TextMeshProUGUI note = CourseUI.Text("Note", card.transform, (shared
            ? "Times are what the same standard runner would need on each drawn route, so only the route choice counts."
            : "The runners have different physics, speed and technique, so compare the lines more than the times.")
            + " Point at a route to see whose it is, click a name to keep it. Hold " + RouteChoiceGame.KeyName(RouteChoiceGame.HideKey(0)) + " to hide the routes.", 17, CourseUI.InkMuted);
        CourseUI.Place(note.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(28, 160), new Vector2(504, 76));

        RectTransform buttons = CourseUI.Rect("Buttons", card.transform);
        CourseUI.Place(buttons, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(28, 22), new Vector2(504, 130));
        CourseUI.Column(buttons.gameObject, 10, new RectOffset(0, 0, 0, 0));
        RectTransform arrows = CourseUI.Rect("Arrows", buttons);
        CourseUI.Row(arrows.gameObject, 10, new RectOffset(0, 0, 0, 0)).childForceExpandWidth = true;
        CourseUI.Size(arrows, 56);
        previous = CourseUI.Button("Previous", arrows, "< Previous", CourseUI.ButtonKind.Light, () => Show(leg - 1), 22);
        next = CourseUI.Button("Next", arrows, "Next >", CourseUI.ButtonKind.Light, () => Show(leg + 1), 22);
        back = CourseUI.Button("Back", buttons, backLabel, CourseUI.ButtonKind.Primary, Back, 22);
        CourseUI.Size(back, 56);
        if (shared && !CompetitionFlow.LocalIsHost()) back.interactable = false;

        // Whose route the mouse is on
        Image label = CourseUI.Panel("Route name", canvas.transform, new Color(0.08f, 0.12f, 0.1f, 0.9f));
        label.raycastTarget = false;
        nameTag = label.rectTransform;
        CourseUI.Place(nameTag, new Vector2(0.5f, 0.5f), new Vector2(0f, 0f), Vector2.zero, new Vector2(200f, 42f));
        tagText = CourseUI.Text("Text", nameTag, "", 21, Color.white, FontStyles.Bold, TextAlignmentOptions.Center);
        tagText.enableWordWrapping = false;
        CourseUI.Stretch(tagText.rectTransform);
        label.gameObject.SetActive(false);
    }

    void Back()
    {
        if (shared)
        {
            CompetitionFlow.HostReturnToLobby();
            return;
        }
        Close();
    }

    // ---- The routes after a race, cut out of the replay recording ----

    static List<RouteEntry> FromTracks(IRaceStats race, List<RelayTrack> tracks, List<Transform> points)
    {
        List<RelayTeamResult> results = race.Results(race.RunLeg);
        List<RouteEntry> entries = new List<RouteEntry>();
        int legs = points.Count - 1;
        if (legs <= 0) return entries;
        List<Color> used = new List<Color>();
        foreach (RelayTrack track in tracks)
        {
            RouteEntry entry = new RouteEntry
            {
                label = track.label,
                isLocal = track.isLocal,
                color = RouteEntry.Distinct(track.color, used),
                legs = new List<Vector3>[legs + 1],
                times = new int[legs + 1]
            };
            RelayTeamResult result = ResultFor(results, track);
            int[] ends = LegEnds(track, result, points, legs, out bool[] punched);
            for (int k = 1; k <= legs && k < points.Count; k++)
            {
                List<Vector3> line = new List<Vector3> { points[k - 1].position };
                for (int i = ends[k - 1]; i <= ends[k] && i < track.positions.Count; i++) line.Add(track.positions[i]);
                line.Add(points[k].position);
                entry.legs[k] = line;
                if (punched[k]) { if (result.split != null && k < result.split.Length) entry.times[k] = result.split[k]; }
                else if (result != null && result.hasSplits && k < result.split.Length) entry.times[k] = result.split[k];
            }
            entries.Add(entry);
        }
        return entries;
    }

    // The result (split times) of the runner whose route the track is
    public static RelayTeamResult ResultFor(List<RelayTeamResult> results, RelayTrack track)
    {
        RelayTeamResult result = null;
        foreach (RelayTeamResult r in results)
        {
            if (r.player != null && ((track.look != null && r.player.transform == track.look) || r.team == track.label)) result = r;
        }
        return result;
    }

    // Where in the track each control was reached: ends[k] is the index of the track point at control k (ends[0] = 0,
    // the start), for k = 1..legs. Also used by the replay to show one leg at a time (2026-11-24).
    // Cut at the punches (2026-11-20, Anders: the leg starts when control 2 is punched and ends when control 3
    // is punched, not when the runner passes near it). The split clocks and the track's times are the same
    // race clock when the track is stamped with the runner's own clock; otherwise (a relay leg, a track
    // without split times) the cut is where the runner reached the control.
    public static int[] LegEnds(RelayTrack track, RelayTeamResult result, List<Transform> points, int legs, out bool[] punchedLegs)
    {
        int[] ends = new int[legs + 1];
        punchedLegs = new bool[legs + 1];
        bool byPunch = track.runnerClock && result != null && result.hasSplits && result.clocks != null
                       && track.times.Count == track.positions.Count && track.times.Count > 0;
        int from = 0;
        for (int k = 1; k <= legs; k++)
        {
            if (k >= points.Count) { ends[k] = from; continue; }
            Vector3 control = points[k].position;
            int punched = byPunch && k < result.clocks.Length ? PunchIndex(track, result.clocks[k], from) : -1;
            if (punched >= 0)
            {
                ends[k] = punched;
                punchedLegs[k] = true;
                from = punched;
                continue;
            }
            int hit = -1, closest = from;
            float best = float.MaxValue;
            for (int i = from; i < track.positions.Count; i++)
            {
                float d = Vector2.Distance(track.positions[i], control);
                if (d < best) { best = d; closest = i; }
                if (d <= 0.35f) { hit = i; break; }
            }
            // The runner first comes this close a little before the control and then runs on into it. Cut where
            // it came closest while still near the control, or the last bit into the control would be drawn as
            // the start of the next leg (a hook back towards where the runner came from).
            if (hit >= 0)
            {
                best = Vector2.Distance(track.positions[hit], control);
                for (int i = hit + 1; i < track.positions.Count; i++)
                {
                    float d = Vector2.Distance(track.positions[i], control);
                    if (d > 0.35f) break;
                    if (d < best) { best = d; hit = i; }
                }
            }
            int end = hit >= 0 ? hit : closest;
            ends[k] = end;
            from = end;
        }
        return ends;
    }

    // The last GPS point at or before the punch (clock in game seconds), or -1 when the control was never punched
    static int PunchIndex(RelayTrack track, int clock, int from)
    {
        if (clock <= 0) return -1;
        float at = clock / PackRunning.GameSecondsPerSecond;
        int index = from;
        for (int i = from; i < track.times.Count; i++)
        {
            if (track.times[i] > at + 0.001f) break;
            index = i;
        }
        // The next point if it is closer in time (the clock is in whole seconds)
        if (index + 1 < track.times.Count && track.times[index + 1] - at < at - track.times[index]) index++;
        return index;
    }

    // ---- The computer's routes ----

    // The same fastest route the route choice game finds (a search in a window round each leg), made smooth and timed
    // the same way as the players' routes, with the local runner (in route analysis the standard runner). The search is
    // also run again close to each player's line on open ground: where that comes out faster (a narrow passage, a
    // smoother way), the computer takes it, so the computer's route is always the fastest. Started again when more
    // players' routes come in.
    void StartComputer()
    {
        int run = ++computerRun;
        PathfindingManager manager = Manager;
        AgentMovement agent = NetworkPlayer.Local != null ? NetworkPlayer.Local.agentMovement : null;
        int legs = Legs;
        computer = new RouteChoice[legs + 1];
        bool[] forked = this.forked;
        if (manager == null || manager.speedGrid2D == null || agent == null || legs <= 0) return;
        Vector2Int[] cells = new Vector2Int[legs + 1];
        for (int k = 0; k <= legs; k++) cells[k] = manager.WorldToGridPositionCentered(stops[k].position);
        // After a run in 3D: the time a 2D runner with 100 had taken, whatever runner one has (2026-12-29, Anders). The
        // player runs at that speed too (TerrainSpeedModel), so the times can be compared
        RouteChoiceGenerator generator = RouteAnalysis.Generator(manager, RunSession.Active != null || RunRelayRace.Active != null ? agent.UnscaledBaseSpeed : agent.originalBaseSpeed);

        // Everyone's lines in grid coordinates, leg by leg (not the ones over ground nobody can run on)
        Vector3 origin = manager.GridToWorldPosition(0, 0);
        float cell = manager.cellSize;
        List<List<Vector2>>[] lines = new List<List<Vector2>>[legs + 1];
        // Route analysis: the quickest of the drawn routes, timed as the computer's are. It is the computer's too where the
        // searches find nothing better, or no way at all (a long way round outside their window; 2026-12-31, test races)
        RouteChoice[] drawnBest = new RouteChoice[legs + 1];
        for (int k = 1; k <= legs; k++)
        {
            lines[k] = new List<List<Vector2>>();
            foreach (RouteEntry entry in entries)
            {
                if (entry.legs == null || k >= entry.legs.Length || entry.legs[k] == null || entry.legs[k].Count < 2) continue;
                if (entry.crosses != null && entry.crosses[k]) continue;
                List<Vector2> line = new List<Vector2>();
                foreach (Vector3 p in entry.legs[k]) line.Add(new Vector2((p.x - origin.x) / cell, (p.y - origin.y) / cell));
                lines[k].Add(line);
                int time = entry.estimated && entry.times != null && k < entry.times.Length ? entry.times[k] : 0;
                if (time <= 0 || (drawnBest[k] != null && drawnBest[k].seconds <= time)) continue;
                float metres = 0f;
                for (int i = 1; i < line.Count; i++) metres += Vector2.Distance(line[i - 1], line[i]) * cell / MapDefinition.WorldUnitsPerMeter;
                drawnBest[k] = new RouteChoice { cells = new List<Vector2Int>(), points = line, seconds = time, meters = metres };
            }
        }
        float cellMeters = cell / MapDefinition.WorldUnitsPerMeter;
        int radius = Mathf.Clamp(Mathf.CeilToInt(6f / Mathf.Max(0.1f, cellMeters)), 1, 4);

        RouteChoice[] target = computer;
        Task.Run(() =>
        {
            for (int k = 1; k <= legs && !stopWorking && run == computerRun; k++)
            {
                RouteChoice best = null;
                try
                {
                    if (!forked[k])
                    best = generator.Fastest(cells[k - 1], cells[k]);
                    if (!forked[k]) foreach (List<Vector2> line in lines[k])
                    {
                        if (stopWorking || run != computerRun) break;
                        RouteChoice near = generator.FastestNear(cells[k - 1], cells[k], line, radius, true);
                        if (near != null && !near.crossesBlocked && (best == null || near.seconds < best.seconds)) best = near;
                    }
                }
                catch (System.Exception e)
                {
                    Debug.LogWarning("Route choices: no computer route on leg " + k + ": " + e.Message);
                }
                if (drawnBest[k] != null && (best == null || best.points.Count < 2 || drawnBest[k].seconds < best.seconds - 0.5f)) best = drawnBest[k];
                target[k] = best ?? new RouteChoice { points = new List<Vector2>() };
            }
        });
    }

    RouteChoice Computer(int k) => computer != null && k > 0 && k < computer.Length ? computer[k] : null;

    // The computer's routes of the legs shown are all worked out
    bool ComputerReady()
    {
        if (leg > 0) return Computer(leg) != null;
        for (int k = 1; k <= Legs; k++) if (Computer(k) == null) return false;
        return true;
    }

    int ComputerTime()
    {
        if (leg > 0)
        {
            RouteChoice c = Computer(leg);
            return c != null && c.points.Count > 1 ? SecondsOf(c) : 0;
        }
        int sum = 0;
        for (int k = 1; k <= Legs; k++)
        {
            RouteChoice c = Computer(k);
            if (c == null || c.points.Count < 2) return 0;
            sum += SecondsOf(c);
        }
        return sum;
    }

    static int SecondsOf(RouteChoice c) => Mathf.RoundToInt(c.seconds);

    // ---- Showing a leg ----

    void Show(int k)
    {
        int legs = Legs;
        if (legs <= 0) return;
        if (k != leg) focus = -2;
        leg = Mathf.Clamp(k, 0, legs);
        PathfindingManager manager = Manager;
        int first = leg == 0 ? 1 : leg;
        int last = leg == 0 ? legs : leg;

        // A leg is turned so that the control you leave is at the bottom of the screen and the one you go to at the
        // top, as you hold the map when you run; the whole course is shown north up
        Vector3 origin = stops[first - 1].position;
        Quaternion turn = Quaternion.identity;
        if (leg > 0)
        {
            Vector2 along = stops[leg].position - origin;
            if (along.sqrMagnitude > 0.000001f) turn = Quaternion.Euler(0f, 0f, Mathf.Atan2(along.y, along.x) * Mathf.Rad2Deg - 90f);
        }
        Quaternion back = Quaternion.Inverse(turn);

        // Fit the leg (or the whole course) and everyone's routes on the screen (measured as the camera sees them)
        Bounds bounds = new Bounds(Vector3.zero, Vector3.zero);
        void Add(Vector3 p)
        {
            Vector3 local = back * new Vector3(p.x - origin.x, p.y - origin.y, 0f);
            bounds.Encapsulate(local);
        }
        for (int i = first; i <= last; i++) Add(stops[i].position);
        foreach (RouteEntry entry in entries)
        {
            for (int i = first; i <= last; i++)
            {
                if (entry.legs[i] != null) foreach (Vector3 p in entry.legs[i]) Add(p);
            }
        }
        for (int i = first; i <= last; i++)
        {
            RouteChoice c = Computer(i);
            if (c == null) continue;
            foreach (Vector2 p in c.points) Add(RouteAnalysis.GridToWorld(manager, p));
        }
        // The panel covers the left of the screen, so the leg is shown to the right of it
        float size = Mathf.Max(bounds.extents.y, bounds.extents.x / Mathf.Max(0.1f, cam.aspect * 0.62f)) * 1.25f
            + 40f * MapDefinition.WorldUnitsPerMeter;
        cam.transform.rotation = turn;
        cam.orthographicSize = size;
        float shift = size * cam.aspect * 0.32f;
        Vector3 centre = origin + turn * (bounds.center - new Vector3(shift, 0f, 0f));
        cam.transform.position = new Vector3(centre.x, centre.y, -10f);

        // On the first and last leg the button that leads nowhere is not shown
        previous.interactable = leg > 0;
        next.interactable = leg < legs;
        previous.gameObject.SetActive(leg > 0);
        next.gameObject.SetActive(leg < legs);
        CourseUI.SetButtonText(previous, leg == 1 ? "< Whole course" : "< Leg " + (leg - 1));
        CourseUI.SetButtonText(next, leg == 0 ? "One leg at a time: leg 1 >" : "Leg " + (leg + 1) + " >");
        if (leg == 0)
        {
            heading.text = "Whole course\n<size=60%><color=#5B7563>" + legs + " legs. Then go through them one at a time.</color></size>";
        }
        else
        {
            string fromName = leg - 1 == 0 ? "Start" : "Control " + numbers[leg - 1];
            string toName = leg == legs ? "Finish" : "Control " + numbers[leg];
            float straight = Vector2.Distance(stops[leg - 1].position, stops[leg].position) / MapDefinition.WorldUnitsPerMeter;
            heading.text = "Leg " + leg + " of " + legs + "\n<size=60%><color=#5B7563>" + fromName + " to " + toName + ", " + Mathf.RoundToInt(straight) + " m straight" + (forked[leg] ? ", with a fork" : "") + "</color></size>";
        }
        Redraw();
    }

    // The routes on the map and the list, as far as the computer's routes are worked out
    void Redraw()
    {
        foreach (GameObject go in drawn) if (go != null) Destroy(go);
        drawn.Clear();
        lines.Clear();
        lit = -3;
        PathfindingManager manager = Manager;
        int legs = Legs;
        int first = leg == 0 ? 1 : leg;
        int last = leg == 0 ? legs : leg;
        bool ready = ComputerReady();
        computerShown = ready ? leg : -1;

        // As thick as the route choice game's lines, with a dark edge so they show on every kind of ground
        float width = cam.orthographicSize * (leg == 0 ? 0.008f : 0.011f);
        for (int e = 0; e < entries.Count; e++)
        {
            RouteEntry entry = entries[e];
            Color colour = entry.color;
            colour.a = 1f;
            int order = 50 + 2 * e + (entry.isLocal ? 2 * entries.Count : 0);
            for (int i = first; i <= last; i++)
            {
                List<Vector3> points = entry.legs[i];
                if (points == null || points.Count < 2) continue;
                Add(e, order, Line("Route edge " + entry.label + " leg " + i, points, new Color(0.08f, 0.08f, 0.08f, 0.75f), width * 1.6f, order, width));
                Add(e, order + 1, Line("Route " + entry.label + " leg " + i, points, colour, width, order + 1), points);
            }
        }

        // The computer's route: black with a white edge, wider than the players' lines and under them, so where a
        // player ran the same way it shows as a black band round that player's line
        if (ready)
        {
            const int order = 30;
            for (int i = first; i <= last; i++)
            {
                RouteChoice c = Computer(i);
                if (c == null || c.points.Count < 2) continue;
                List<Vector3> points = new List<Vector3> { stops[i - 1].position };
                foreach (Vector2 p in c.points) points.Add(RouteAnalysis.GridToWorld(manager, p));
                points.Add(stops[i].position);
                Add(-1, order, Line("Computer's route edge leg " + i, points, new Color(1f, 1f, 1f, 0.95f), width * 2.9f, order, width * 1.9f));
                Add(-1, order + 1, Line("Computer's route leg " + i, points, new Color(0.08f, 0.08f, 0.08f, 1f), width * 1.9f, order + 1), points);
            }
        }
        FillList(ready);
        Light();
    }

    void Add(int who, int order, GameObject go, List<Vector3> points = null)
    {
        drawn.Add(go);
        lines.Add(new DrawnLine { who = who, order = order, line = go.GetComponent<MeshRenderer>(), points = points });
    }

    // The route under the mouse, else the one clicked: clear and on top, the others faded
    void Light()
    {
        int who = listHover != -2 ? listHover : mapHover != -2 ? mapHover : focus;
        if (who == lit) return;
        lit = who;
        if (tint == null) tint = new MaterialPropertyBlock();
        foreach (DrawnLine l in lines)
        {
            if (l.line == null) continue;
            bool on = who == l.who;
            tint.SetColor("_Color", new Color(1f, 1f, 1f, who == -2 || on ? 1f : 0.22f));
            l.line.SetPropertyBlock(tint);
            l.line.sortingOrder = l.order + (on ? 1000 : 0);
        }
        foreach (KeyValuePair<int, Image> row in rows) if (row.Value != null) row.Value.color = RowColor(row.Key, row.Key == who);
    }

    Color RowColor(int who, bool on) => on ? new Color(0.13f, 0.30f, 0.20f, 0.26f)
        : who >= 0 && who < entries.Count && entries[who].isLocal ? new Color(0.91f, 0.45f, 0.16f, 0.16f) : new Color(1f, 1f, 1f, 0.5f);

    // Which route the mouse is on, on the map, with the name and the time beside it
    void FindMapHover(bool hidden)
    {
        int hit = -2;
        var events = UnityEngine.EventSystems.EventSystem.current;
        if (!hidden && listHover == -2 && (events == null || !events.IsPointerOverGameObject()))
        {
            Vector2 at = cam.ScreenToWorldPoint(Input.mousePosition);
            float reach = cam.orthographicSize * 2f * 14f / 1080f, best = reach;
            foreach (DrawnLine l in lines)
            {
                if (l.points == null) continue;
                // (a player's line lies on the computer's where they ran the same way: the player first)
                float d = Away(l.points, at) + (l.who < 0 ? reach * 0.35f : 0f);
                if (d < best) { best = d; hit = l.who; }
            }
        }
        mapHover = hit;
        if (nameTag == null) return;
        if (nameTag.gameObject.activeSelf != (hit != -2)) nameTag.gameObject.SetActive(hit != -2);
        if (hit == -2) return;
        int time = hit < 0 ? ComputerTime() : TimeOf(entries[hit]);
        string text = (hit < 0 ? "Computer's route" : entries[hit].label + (entries[hit].isLocal ? " (you)" : "")) + (time > 0 && time < int.MaxValue ? "   " + (hit < 0 || shared ? "~" : "") + RelayStats.Time(time) : "");
        if (tagText.text != text)
        {
            tagText.text = text;
            nameTag.sizeDelta = new Vector2(tagText.GetPreferredValues(text).x + 34f, 42f);
        }
        Canvas canvas = nameTag.GetComponentInParent<Canvas>().rootCanvas;
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle((RectTransform)nameTag.parent, Input.mousePosition, canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera, out Vector2 place)) return;
        // To the left of the mouse near the screen's right edge
        bool left = Input.mousePosition.x > Screen.width * 0.8f;
        nameTag.pivot = new Vector2(left ? 1f : 0f, 0f);
        nameTag.localPosition = place + new Vector2(left ? -14f : 14f, 12f);
    }

    static float Away(List<Vector3> line, Vector2 p)
    {
        float best = float.MaxValue;
        for (int i = 1; i < line.Count; i++)
        {
            Vector2 a = line[i - 1], ab = (Vector2)line[i] - a, ap = p - a;
            float t = ab.sqrMagnitude > 1e-9f ? Mathf.Clamp01(Vector2.Dot(ap, ab) / ab.sqrMagnitude) : 0f;
            best = Mathf.Min(best, (ap - ab * t).sqrMagnitude);
        }
        return Mathf.Sqrt(best);
    }

    void Update()
    {
        // The computer's route is drawn as soon as it is worked out
        if (computerShown != leg && ComputerReady()) Redraw();
        // Route analysis: players who finish drawing later are added
        if (source != null && Time.unscaledTime > nextPoll)
        {
            nextPoll = Time.unscaledTime + 1f;
            // The host may have left, and this player be the host now: then the button has to work
            bool host = CompetitionFlow.LocalIsHost();
            if (back != null && back.interactable != host)
            {
                back.interactable = host;
                CourseUI.SetButtonText(back, host ? CompetitionFlow.BackButtonText : "The host takes everyone back to the lobby");
            }
            List<RouteEntry> fresh = source();
            if (fresh.Count != entries.Count)
            {
                entries = fresh;
                focus = -2;
                StartComputer();
                Show(leg);
            }
        }
        if (KeyBinds.Down(KeyBinds.Act.NextLeg)) Show(leg + 1);
        if (KeyBinds.Down(KeyBinds.Act.PreviousLeg)) Show(leg - 1);
        // Hold the right mouse button (or the other hide key of the route choice game) to see the map without the routes
        bool hide = RouteChoiceGame.HideHeld();
        foreach (GameObject go in drawn)
        {
            if (go != null && go.activeSelf == hide) go.SetActive(!hide);
        }
        FindMapHover(hide);
        if (mapHover != -2 && Input.GetMouseButtonDown(0)) Focus(mapHover);
        Light();
    }

    int TimeOf(RouteEntry entry)
    {
        int t = leg == 0 ? entry.Total : entry.times[leg];
        return t > 0 ? t : int.MaxValue;
    }

    // Click a row or a line to keep that route clear (the others fade); click it again to see all
    void Focus(int index)
    {
        focus = focus == index ? -2 : index;
        Light();
    }

    // The players, fastest first, and the computer's route last
    void FillList(bool ready)
    {
        foreach (Transform child in list) Destroy(child.gameObject);
        rows.Clear();
        listHover = -2;
        List<int> sorted = new List<int>();
        for (int e = 0; e < entries.Count; e++) sorted.Add(e);
        sorted.Sort((x, y) => TimeOf(entries[x]).CompareTo(TimeOf(entries[y])));
        int fastest = sorted.Count > 0 ? TimeOf(entries[sorted[0]]) : int.MaxValue;
        string approx = shared ? "~" : "";

        int place = 0, shownPlace = 0, previousTime = -1;
        foreach (int e in sorted)
        {
            RouteEntry row = entries[e];
            int t = TimeOf(row);
            place++;
            if (t != previousTime) shownPlace = place;
            previousTime = t;
            string time = t < int.MaxValue ? approx + RelayStats.Time(t) : "-";
            string behind = t < int.MaxValue && t > fastest ? "  <color=#C0392B>+" + RelayStats.Time(t - fastest) + "</color>" : "";
            string number = t < int.MaxValue ? shownPlace + ". " : "";
            int index = e;
            bool crosses = false;
            if (row.crosses != null)
            {
                for (int i = leg == 0 ? 1 : leg; i <= (leg == 0 ? Legs : leg) && i < row.crosses.Length; i++) crosses |= row.crosses[i];
            }
            string name = number + "<b>" + row.label + "</b>" + (row.isLocal ? " (you)" : "")
                + (crosses ? "\n<size=75%><color=#C0392B>Goes through ground you may not run on</color></size>" : "");
            AddRow(row.color, name, time + behind, index);
        }

        if (ready)
        {
            int estimate = ComputerTime();
            string text = estimate > 0 ? "~" + RelayStats.Time(estimate) : "-";
            if (estimate > 0 && fastest < int.MaxValue && fastest > estimate)
            {
                text += "  <color=#3F7D54>-" + RelayStats.Time(fastest - estimate) + "</color>";
            }
            if (leg == 0 ? !System.Array.Exists(forked, f => f) : !forked[leg]) AddRow(new Color(0.08f, 0.08f, 0.08f), "<b>Computer's route</b>", text, -1);
        }
        else
        {
            if (leg == 0 || !forked[leg]) AddRow(new Color(0.6f, 0.6f, 0.6f), "<color=#5B7563>Working out the computer's route...</color>", "", -2);
        }
    }

    // who: the player's index, -1 the computer, -2 only a text
    void AddRow(Color color, string name, string time, int who)
    {
        Image row = CourseUI.Panel("Row", list, RowColor(who, false));
        CourseUI.Size(row, 54);
        if (who != -2)
        {
            rows[who] = row;
            row.gameObject.AddComponent<HoverRow>().hover = on =>
            {
                if (on) listHover = who;
                else if (listHover == who) listHover = -2;
            };
            Button button = row.gameObject.AddComponent<Button>();
            button.targetGraphic = row;
            button.onClick.AddListener(() => Focus(who));
        }
        Image swatch = CourseUI.Panel("Colour", row.transform, color);
        CourseUI.Place(swatch.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(12, 0), new Vector2(34, 10));
        swatch.raycastTarget = false;
        TextMeshProUGUI label = CourseUI.Text("Name", row.transform, name, 21, CourseUI.Ink);
        CourseUI.Stretch(label.rectTransform, 58, 200, 4, 4);
        label.alignment = TextAlignmentOptions.MidlineLeft;
        label.enableWordWrapping = false;
        label.raycastTarget = false;
        TextMeshProUGUI value = CourseUI.Text("Time", row.transform, time, 21, CourseUI.Ink, FontStyles.Bold, TextAlignmentOptions.MidlineRight);
        CourseUI.Place(value.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-10, 0), new Vector2(190, 50));
        value.enableWordWrapping = false;
        value.overflowMode = TextOverflowModes.Overflow;
        value.enableAutoSizing = true;
        value.fontSizeMin = 14;
        value.fontSizeMax = 21;
        value.raycastTarget = false;
    }

    // Drawn as a flat mesh (FlatLine), not a LineRenderer: that one narrowed whole pieces to a thin wedge where the
    // route starts and ends at the controls
    // clean: the width of the line an edge belongs to, so both get the same points and lie on top of each other
    GameObject Line(string name, List<Vector3> points, Color color, float width, int order, float clean = 0f)
    {
        return FlatLine.Make(name, points, color, width, order, material, -1.3f, clean);
    }

    // The runners stand on the map; they are hidden so the routes can be seen
    public static void HideRunners(bool hide)
    {
        if (!hide)
        {
            foreach (Renderer r in hiddenRunnerRenderers) if (r != null) r.enabled = true;
            foreach (Canvas c in hiddenRunnerCanvases) if (c != null) c.enabled = true;
            hiddenRunnerRenderers.Clear();
            hiddenRunnerCanvases.Clear();
            return;
        }
        foreach (IPackRunner runner in PackRegistry.All)
        {
            if (!(runner is MonoBehaviour behaviour) || behaviour == null) continue;
            foreach (Renderer r in behaviour.GetComponentsInChildren<Renderer>())
            {
                if (r.enabled) { r.enabled = false; hiddenRunnerRenderers.Add(r); }
            }
            foreach (Canvas c in behaviour.GetComponentsInChildren<Canvas>())
            {
                if (c.enabled) { c.enabled = false; hiddenRunnerCanvases.Add(c); }
            }
        }
    }

    void OnDestroy()
    {
        stopWorking = true;
        HideRunners(false);
        // Closed by a scene change (the host took everyone back to the lobby) rather than by Close()
        if (cameraController != null) cameraController.enabled = true;
        foreach (GameObject go in drawn) if (go != null) Destroy(go);
        if (panel != null) Destroy(panel);
        if (board != null) board.SetActive(true);
        if (nameTag != null) Destroy(nameTag.gameObject);
    }

    // The mouse comes onto a row of the list, or leaves it
    class HoverRow : MonoBehaviour, UnityEngine.EventSystems.IPointerEnterHandler, UnityEngine.EventSystems.IPointerExitHandler
    {
        public System.Action<bool> hover;
        public void OnPointerEnter(UnityEngine.EventSystems.PointerEventData data) => hover?.Invoke(true);
        public void OnPointerExit(UnityEngine.EventSystems.PointerEventData data) => hover?.Invoke(false);
    }

    public void Close()
    {
        cam.transform.position = savedPosition;
        cam.transform.rotation = savedRotation;
        cam.orthographicSize = savedSize;
        if (cameraController != null) cameraController.enabled = true;
        Destroy(gameObject);
        onClose?.Invoke();
    }
}
