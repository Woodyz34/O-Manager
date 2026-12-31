using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;

public class ManualPathDrawer : MonoBehaviour
{
    [HideInInspector]
    public Transform ThisControll;
    [HideInInspector]
    public Transform targetControl; // nästa kontroll i världen
    private LineRenderer line;
    private AgentMovement agent;
    private List<Vector2Int> gridPath = new List<Vector2Int>();
    [HideInInspector]
    public PathfindingManager manager;
    public bool isDrawing = false;
    public bool timeToDraw = false;
    private bool canDraw = true;
    public float distans;

    private List<Vector3> smoothPath = new List<Vector3>();
    public float minPointDistance = 0.1f; // hur ofta nya punkter läggs till

    // Relays: the whole leg is drawn before the start, one stretch after the other. The finished stretches stay on the map.
    [HideInInspector] public bool relayMode = false;
    private int relayStretch = 0;
    private readonly List<GameObject> keptLines = new List<GameObject>();


    public void Awake()
    {
        DrawSounds.Prepare();
        line = GetComponent<LineRenderer>();
        agent = GetComponent<AgentMovement>();
        SceneManager.sceneLoaded += OnSceneLoaded;

        if (ActiveScene.Name == "Lobby")
        {
            return;
        }

        StartCoroutine(WaitForPathfindingManager());
        if (line == null)
        {
            Debug.LogError("AgentPrefab saknar Line komponent!");
            return;
        }
    }

    private void OnDestroy()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        if (eraserRing != null) Destroy(eraserRing.gameObject);
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        // The lobby's shop, My Runners and course builder are loaded on top of the lobby (LobbyVisit); not a new race
        if (mode == LoadSceneMode.Additive) return;
        // The object can be destroyed by another scene-loaded handler earlier in the same call (e.g. when the
        // network session shuts down as the scene changes); Unity then still calls this handler
        if (this == null)
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            return;
        }
        if (scene.name == "Lobby") return;

        if (manager == null)
        {
            StartCoroutine(WaitForPathfindingManager());
        }
    }

    private IEnumerator WaitForPathfindingManager()
    {
        // Vänta tills PathfindingManager dyker upp i scenen
        while (manager == null)
        {
            if(ActiveScene.Name == "Lobby")
            {
                break;
            }
            manager = FindObjectOfType<PathfindingManager>();
            yield return null; // vänta en frame
        }

        Debug.Log("PathfindingManager hittad! Fortsätter initiering...");
        InitializeAfterManagerFound();
    }
    private void InitializeAfterManagerFound()
    {
        // In the lobby (or a manager without a course yet) there is nothing to draw from (2026-11-20: an error on the
        // way back to the lobby)
        if (manager == null || manager.controlPoints == null || manager.controlPoints.Count < 2 || line == null) return;
        ThisControll = manager.controlPoints[0]; // startpunkten
        targetControl = manager.controlPoints[1]; // första kontrollen
        line.positionCount = 0;
    }

    void Update()
    {
        if(ThisControll == null)
        {
            return;
        }
        if (ActiveScene.Name == "Lobby")
        {
            return;
        }
        if (!agent.Object.HasStateAuthority)
        {
            return;
        }
        if (!timeToDraw && erasing) SetErasing(false);
        if (timeToDraw)
        {
            Vector3 worldPos = Camera.main.ScreenToWorldPoint(Input.mousePosition);
            worldPos.z = -1;
            // Kolla om musen är över UI
            bool overUI = IsPointerOverTaggedCanvas() || EscMenu.IsOpen; // no drawing behind the Esc menu
            // Let go of the button anywhere, also over a button or the chat: the line is not being drawn any more.
            // (It used to count only over the map, and the next click anywhere then drew a straight line to it.)
            if (!Input.GetMouseButton(0)) isDrawing = false;
            // Placing a bear or moving a control takes the clicks on the map instead
            if (GameModeTools.TakesMouse)
            {
                ShowEraserRing(worldPos, false);
                return;
            }
            // The eraser: the left button rubs the line out from the first point under the circle to the end
            if (erasing)
            {
                isDrawing = false;
                ShowEraserRing(worldPos, !overUI && canDraw);
                if (!overUI && canDraw && Input.GetMouseButton(0)) EraseAt(worldPos);
                return;
            }
            if (!overUI && canDraw) // Endast rita om vi inte trycker på UI
            {
                float grab = Mathf.Max(manager.cellSize * 3f, 0.12f);   // at least 12 m, so the start is easy to hit
                if (Input.GetMouseButtonDown(0))
                {
                    // A line that was stopped (it could not get past something) is carried on from its end
                    if (smoothPath.Count > 0 && Vector3.Distance(worldPos, smoothPath[smoothPath.Count - 1]) < grab)
                    {
                        isDrawing = true;
                    }
                    else if (Vector3.Distance(worldPos, ThisControll.position) < grab)
                    {
                        isDrawing = true;
                        ClearLine();
                    }
                    else if (Time.unscaledTime > nextStartHint)
                    {
                        // A click somewhere else did nothing before; now it says where the line can be started
                        nextStartHint = Time.unscaledTime + 4f;
                        UIToast.ShowSide(smoothPath.Count > 1
                            ? "Carry on from the end of your line, or start again at the control."
                            : "Start drawing at the control you are at.", 3f);
                    }
                }
                if (isDrawing && Input.GetMouseButton(0))
                {
                    DrawSounds.Drawing();
                    // Sprint maps have 2 m cells, so points are kept at least once a cell there
                    if (smoothPath.Count == 0 ||
                        Vector3.Distance(smoothPath[smoothPath.Count - 1], worldPos) > Mathf.Min(minPointDistance, manager.cellSize))
                    {
                        if (!AddPoint(worldPos)) return;   // stopped where the line can not get on
                    }

                    // Check reach target
                    if (ReachedTarget(worldPos))
                    {
                        Debug.Log("har ritat färdigt");
                        // A tick at the control, so it is clear the stretch is drawn
                        if (line != null) DrawnMark.Show(targetControl.position, line.sharedMaterial, line.sortingOrder + 2, CircleRadiusWorld);
                        DrawSounds.Done();
                        isDrawing = false;
                        timeToDraw = false;
                        OnPathFinished();
                        ClearLine();   // the next stretch starts from its own control
                    }
                }
            }
        }
    }

    // Kept between frames: this runs every frame while the player draws, and new ones each time made garbage
    static readonly List<RaycastResult> uiHits = new List<RaycastResult>();
    static PointerEventData uiPointer;
    static EventSystem uiPointerSystem;

    public bool IsPointerOverTaggedCanvas(string tag = "Canvas")
    {
        if (EventSystem.current == null) return false;
        // PointerEventData för nuvarande musposition
        if (uiPointer == null || uiPointerSystem != EventSystem.current)
        {
            uiPointerSystem = EventSystem.current;
            uiPointer = new PointerEventData(uiPointerSystem);
        }
        PointerEventData eventData = uiPointer;
        eventData.position = Input.mousePosition;

        // Samla alla UI-element under musen
        List<RaycastResult> results = uiHits;
        results.Clear();
        EventSystem.current.RaycastAll(eventData, results);

        // Kolla om något av de träffade objekten tillhör en Canvas med rätt tag
        foreach (RaycastResult result in results)
        {
            Canvas parentCanvas = result.gameObject.GetComponentInParent<Canvas>();
            if (parentCanvas != null && parentCanvas.CompareTag(tag))
            {
                return true; // Vi klickade på ett UI-element på en Canvas med rätt tag
            }
        }

        return false; // Ingen träff på rätt Canvas
    }

    // Starts drawing a new relay leg from the start (the leg's points are already in manager.controlPoints)
    public void BeginRelayLeg()
    {
        FitLineWidth();
        relayMode = true;
        relayStretch = 0;
        ForgetCarriedLevel();
        ClearKeptLines();
        gridPath.Clear();
        cellSide.Clear();
        cellNode.Clear();
        cellNodeId.Clear();
        cellWay.Clear();
        smoothPath.Clear();
        if (line != null) line.positionCount = 0;
        isDrawing = false;
        ThisControll = manager.controlPoints[0];
        targetControl = manager.controlPoints[1];
        timeToDraw = true;
    }

    // The Monday relay (MondayRelay): the time to draw is up. Every stretch not drawn yet is "drawn" as a straight line
    // from control to control (run on the compass, round what can't be crossed), and the leg is handed in as if drawn.
    public void DrawRestStraight()
    {
        if (!relayMode || manager == null) return;
        for (int guard = 0; guard < 200 && relayMode && timeToDraw && ThisControll != null && targetControl != null; guard++)
        {
            isDrawing = false;
            ClearLine();
            Vector2Int from = WorldToGrid(ThisControll.position);
            Vector2Int to = WorldToGrid(targetControl.position);
            int steps = Mathf.Max(1, Mathf.Max(Mathf.Abs(to.x - from.x), Mathf.Abs(to.y - from.y)));
            for (int i = 0; i <= steps; i++)
            {
                Vector2Int cell = new Vector2Int(Mathf.RoundToInt(Mathf.Lerp(from.x, to.x, i / (float)steps)), Mathf.RoundToInt(Mathf.Lerp(from.y, to.y, i / (float)steps)));
                if (gridPath.Count > 0 && gridPath[gridPath.Count - 1] == cell) continue;
                gridPath.Add(cell);
                smoothPath.Add(manager.GridToWorldPosition(cell.y, cell.x));
            }
            if (smoothPath.Count < 2) smoothPath.Add(targetControl.position);
            int stretchBefore = relayStretch;
            timeToDraw = false;
            OnPathFinished();
            ClearLine();
            if (relayStretch == stretchBefore) break;   // nothing was handed in: don't loop for ever
        }
    }

    public void ClearKeptLines()
    {
        foreach (GameObject kept in keptLines)
        {
            if (kept != null) Destroy(kept);
        }
        keptLines.Clear();
    }

    // Leaves a copy of the stretch just drawn on the map, so the whole leg can be seen while drawing the rest
    void KeepLine()
    {
        if (line == null || smoothPath.Count < 2) return;
        GameObject copy = new GameObject("Drawn stretch " + (relayStretch + 1));
        LineRenderer kept = copy.AddComponent<LineRenderer>();
        kept.sharedMaterial = line.sharedMaterial;
        kept.widthMultiplier = line.widthMultiplier;
        kept.widthCurve = line.widthCurve;
        kept.colorGradient = line.colorGradient;
        kept.numCapVertices = line.numCapVertices;
        kept.numCornerVertices = line.numCornerVertices;
        kept.sortingLayerID = line.sortingLayerID;
        kept.sortingOrder = line.sortingOrder;
        kept.useWorldSpace = true;
        kept.positionCount = smoothPath.Count;
        kept.SetPositions(smoothPath.ToArray());
        keptLines.Add(copy);
    }

    void OnPathFinished()
    {
        if (smoothPath.Count < 2)
        {
            Debug.LogWarning("För kort path ritad.");
            timeToDraw = true; // draw the stretch again
            return;
        }

        // The level the line got to the control on (in a tunnel or an underpass hall, or on the street over it): the
        // next stretch starts from this control on the same level
        int endLevel = cellLevel.Count > 0 ? LevelAt(Mathf.Min(gridPath.Count, cellLevel.Count) - 1) : -1;
        routeStartLevel = -1;

        // The runner follows the drawn line; where it crossed ground nobody can run on (a building, private land,
        // a lake ...) it takes the way round that was found while drawing. The same in every game mode, route analysis
        // too (2026-12-22, Anders: there lines could be drawn straight through walls, and got a time of many minutes).
        var route = new List<Vector2Int>();
        for (int i = 0; i < gridPath.Count; i++)
        {
            if (!OpenAt(i)) continue;
            route.Add(NodeAt(i));
            if (i < cellWay.Count && cellWay[i] != null) route.AddRange(cellWay[i]);
        }
        foreach (List<Vector2Int> d in detours) route.AddRange(d);
        const int corridor = 1;
        // The line may start or end a few metres from the control on closed ground (inside a building or a plot);
        // the route then starts and ends at the first and last open cells of the line, or no route is found
        Vector2Int first = gridPath[0], last = gridPath[gridPath.Count - 1];
        foreach (Vector2Int c in gridPath) if (Passable(c)) { first = c; break; }
        for (int i = gridPath.Count - 1; i >= 0; i--) if (OpenAt(i)) { last = NodeAt(i); break; }
        // The runner stands at the control it starts from and must get to the control it goes to: a line that
        // starts or ends on the other side of a fence or a wall next to the control (a few metres from it) is
        // joined to the control's own side the way round, so nobody punches through a fence.
        int firstIndex = gridPath.IndexOf(first);
        int lineStart = firstIndex >= 0 ? LevelAt(firstIndex) : -1;
        boxStartLevel = LineStartLevel(WorldToGrid(ThisControll.position));
        first = JoinToControl(ThisControll, first, route, true);
        if (first != gridPath[Mathf.Max(0, firstIndex)]) lineStart = LineStartLevel(first);
        routeStartLevel = lineStart;
        boxStartLevel = LevelAt(gridPath.Count - 1);
        last = JoinToControl(targetControl, last, route, false);
        carriedAt = targetControl;
        carriedLevel = endLevel;
        List<Vector2Int> corridorPath = CorridorPath(route, first, last, corridor);
        if ((corridorPath == null || corridorPath.Count == 0) && CrossesBlocked(gridPath))
        {
            corridorPath = FindOptimizedPathInCorridor(gridPath, CorrectionCells);
        }
        // Forest maps: the best way through the same corridor in 2 m cells, along the exact paths and forest edges
        // (FineRoute; 2026-12-20). The pen does not snap to the paths: a line drawn close to one gets it anyway.
        else if (corridorPath != null && corridorPath.Count > 1)
        {
            HashSet<Vector2Int> around = CorridorCells(route, corridor);
            around.UnionWith(corridorPath);
            corridorPath = FineRoute.Refine(manager, corridorPath, around);
        }
        if (corridorPath != null && corridorPath.Count > 0)
        {
            // Keep the route that will be run on the map (relays keep the drawn stretches)
            smoothPath.Clear();
            smoothPath.AddRange(manager.SpotsAlong(corridorPath));
        }
        if (relayMode)
        {
            if (corridorPath == null || corridorPath.Count == 0)
            {
                corridorPath = FindOptimizedPathInCorridor(gridPath, 10);
            }
            // No route near the line at all (straight over a lake): the way round, so the runner never stands still
            if (corridorPath == null || corridorPath.Count == 0)
            {
                corridorPath = WayRound(gridPath[0], gridPath[gridPath.Count - 1]);
            }
            agent.relaySegments.Add(corridorPath);
            // Route analysis: the stretches drawn before are not left on the map (they were in the way while drawing
            // the next one); the routes are seen again in the comparison
            if (!RouteAnalysis.On || RelayRace.Active != null) KeepLine();
            // The next stretch starts from scratch
            gridPath.Clear();
            cellSide.Clear();
            cellNode.Clear();
            cellNodeId.Clear();
        cellNodeId.Clear();
            cellWay.Clear();
            smoothPath.Clear();
            relayStretch++;
            if (RelayRace.Active != null)
            {
                RelayRace.Active.OnStretchDrawn(relayStretch);
            }
            if (relayStretch < manager.controlPoints.Count - 1)
            {
                // On to the next stretch
                ThisControll = manager.controlPoints[relayStretch];
                targetControl = manager.controlPoints[relayStretch + 1];
                timeToDraw = true;
                agent.CamController.FocusOnSegment(
                    agent.WorldToGridPositionCentered(ThisControll.position),
                    agent.WorldToGridPositionCentered(targetControl.position));
                return;
            }
            // Route analysis: the whole course is drawn; nobody runs, the routes are compared instead
            if (RouteAnalysis.On && RelayRace.Active == null)
            {
                ClearKeptLines();
                relayMode = false;
                RouteAnalysis.OnCourseDrawn(agent);
                return;
            }
            // The whole leg is drawn: the runner starts on the first stretch when every team is ready.
            // The drawn lines are taken off the map again.
            ClearKeptLines();
            agent.Initialize(new List<Vector2Int>(agent.relaySegments[0]));
            if (!agent.Object.HasInputAuthority)
            {
                return;
            }
            agent.WaitingForAllPlayersToDraw = true;
            GetComponent<NetworkPlayer>().RPC_SetHasDrawn();
            return;
        }
        if (!agent.Object.HasInputAuthority)
        {
            return;
        }
        agent.WaitingForAllPlayersToDraw = true;
        GetComponent<NetworkPlayer>().RPC_SetHasDrawn();

        // Om vi hittade en bättre path i korridoren -> använd den
        if (corridorPath != null && corridorPath.Count > 0)
        {
            agent.Initialize(corridorPath);
        }
        else
        {
            corridorPath = FindOptimizedPathInCorridor(gridPath, 10);
            Debug.Log("Ingen optimerad path hittades, använder ritad path.");
            if (corridorPath == null || corridorPath.Count == 0)
            {
                // The line goes over ground nobody can run on (straight over a lake), so there is no route near it.
                // Without a route the runner stood still for good; it takes the way round instead.
                corridorPath = WayRound(gridPath[0], gridPath[gridPath.Count - 1]);
            }
            agent.Initialize(corridorPath);
        }

    }

    // The cell the runner stands on at a control (beside it when the control itself is on closed ground). When the
    // line's end is not that cell, the way between them (round a fence if there is one) is added to the route cells and
    // the control's cell is returned; otherwise the line's end stays.
    Vector2Int JoinToControl(Transform control, Vector2Int lineEnd, List<Vector2Int> route, bool atStart)
    {
        if (control == null) return lineEnd;
        Vector2Int at = CourseValidator.RunCell(manager.speedGrid2D, WorldToGrid(control.position));
        if (at.x < 0 || at == lineEnd || !Passable(lineEnd)) return lineEnd;
        // (the line's end on the level it was drawn on, not the one under or over it)
        if (atStart && gridPath.IndexOf(lineEnd) >= 0) boxGoalLevel = LevelAt(gridPath.IndexOf(lineEnd));
        List<Vector2Int> way = atStart ? SearchInBox(at, lineEnd, CorrectionCells, null) : SearchInBox(lineEnd, at, CorrectionCells, null);
        if (way == null || way.Count == 0) return lineEnd;
        route.AddRange(way);
        return at;
    }

    // ---- Lines over ground nobody can run on ----
    // While the line is drawn, each piece that goes over ground nobody can run on (a building, a fence, a lake ...)
    // is checked as soon as the line is out on the other side: when there is a way round within 100 m of it, the
    // runner takes that way, without a word. Otherwise the line stops just before the piece, and the player carries on
    // drawing from the end of the line (a piece longer than 200 m stops it at once).

    const float CorrectionMeters = 100f;

    // How many cells 100 m is (10 cells on a forest map, 50 on a sprint map)
    int CorrectionCells => Mathf.Max(1, Mathf.CeilToInt(CorrectionMeters * MapDefinition.WorldUnitsPerMeter / manager.cellSize));

    readonly List<int> cellPoint = new List<int>();                    // for each cell of gridPath: the smoothPath point that added it
    readonly List<List<Vector2Int>> detours = new List<List<Vector2Int>>();
    readonly List<int> detourFrom = new List<int>();                  // the gridPath index each detour starts at
    int blockedFrom = -1;                                             // gridPath index of the last good cell before a closed piece

    bool Passable(Vector2Int c) => manager.speedGrid2D[c.y, c.x] > 0.01f;

    bool CrossesBlocked(List<Vector2Int> cells)
    {
        for (int i = 0; i < cells.Count; i++)
        {
            if (!Passable(cells[i]) || (cells == gridPath && SideAt(i) != 0)) return true;
        }
        return false;
    }

    // ---- Walls as lines (GridSteps, maps imported since 2026-12-02) ----
    // A wall, a fence or the edge of a house no longer closes cells: the step from one cell to the next that crosses it
    // is blocked. The line keeps count for each of its cells: 1 = drawn over a wall and no short way round found yet,
    // 0 = fine. A cell after a wall counts as closed ground, like a house cell did: the line is stopped a few metres
    // beyond the wall, unless there is a short way round from the last good cell (the end of a short wall, the corner
    // of a house, or a slip over a fence and back while drawing along it), which the runner then takes.
    // (2026-12-03, Anders' test: it used to flip back to 0 at the next wall, so a line straight through a house, in
    // over one edge and out over the other, was fine, and a line that crossed an odd number of garden edges stayed
    // "over the wall" on the open road beyond and was stopped there for no reason.)
    readonly List<int> cellSide = new List<int>();

    GridSteps Steps => manager != null && manager.speedGrid2D != null ? GridSteps.For(manager.speedGrid2D) : null;

    int SideAt(int i) => i >= 0 && i < cellSide.Count ? cellSide[i] : 0;

    // A cell of the line the runner can run on, on the side the line started
    bool OpenAt(int i) => Passable(NodeAt(i)) && SideAt(i) == 0;

    // Narrow passages (2026-12-10, Anders on Bergen: "två murar längs en väg ... man kan inte rita igenom där, för det är
    // för smalt"): a 2 m cell of a passage two or three metres wide often has its runner spot on the far side of one of
    // the walls, or none (its middle is in the house beside it). A line drawn in the passage but a little off its middle
    // went through such cells, was "over the wall" and stopped a few metres on, although it never crossed a wall.
    // Now each drawn cell has the spot the runner is at for it (its node): the cell's own spot when the step to it from
    // the last node crosses no wall, else the nearest spot beside it that is a few steps from the last node without
    // crossing a wall and close to where the line is drawn. Only when there is none is the line over the wall.
    readonly List<Vector2Int> cellNode = new List<Vector2Int>();
    // The node itself (GridSteps: a cell's own spot = y * cols + x, or the spot of a piece of a cell cut by walls)
    readonly List<int> cellNodeId = new List<int>();
    readonly List<List<Vector2Int>> cellWay = new List<List<Vector2Int>>();   // the steps from the last node, when more than one

    Vector2Int NodeAt(int i) => i >= 0 && i < cellNode.Count ? cellNode[i] : gridPath[i];

    // How far from the drawn line a spot may be: 2.5 m on a sprint map, 7.5 m on a forest map's 10 m cells
    float NodeReach => Sprint ? 0.025f : manager.cellSize * 0.75f;
    const int NodeSteps = 3;

    // The side of the cell just added; drawnAt = where the line is in it
    void WallSide(Vector3 drawnAt)
    {
        int index = gridPath.Count - 1;
        if (cellSide.Count > index) cellSide.RemoveRange(index, cellSide.Count - index);
        while (cellSide.Count < index) cellSide.Add(0);
        if (cellNode.Count > index) cellNode.RemoveRange(index, cellNode.Count - index);
        while (cellNode.Count < index) cellNode.Add(gridPath[cellNode.Count]);
        if (cellNodeId.Count > index) cellNodeId.RemoveRange(index, cellNodeId.Count - index);
        while (cellNodeId.Count < index) cellNodeId.Add(CellNode(cellNode[cellNodeId.Count]));
        if (cellWay.Count > index) cellWay.RemoveRange(index, cellWay.Count - index);
        while (cellWay.Count < index) cellWay.Add(null);
        int side = 0;
        Vector2Int g = gridPath[index], node = g;
        List<Vector2Int> way = null;
        GridSteps steps = Steps;
        int nodeId = CellNode(g);
        if (steps != null)
        {
            // In a cell a wall cuts into pieces: the piece the line is drawn in (2026-12-10)
            int exact = DrawnNode(g, drawnAt, steps);
            if (index == 0) nodeId = exact;
            else
            {
                side = cellSide[index - 1];
                if (side != 0)
                {
                    if (steps.Blocked(gridPath[index - 1], g)) side = 1;
                }
                else
                {
                    int from = cellNodeId[index - 1];
                    bool direct = exact == from || (NodeOpen(exact, steps) && NodeStep(from, exact, steps));
                    if (direct) nodeId = exact;
                    else if (NearNode(from, g, exact, drawnAt, steps, out int near, out way)) nodeId = near;
                    else if (OtherSpots(index, g, exact, drawnAt, steps, out near, out way)) nodeId = near;
                    else if (Passable(g) || steps.Blocked(gridPath[index - 1], g)) side = 1;
                }
            }
            node = steps.CellPos(nodeId);
        }
        cellSide.Add(side);
        cellNode.Add(node);
        cellNodeId.Add(nodeId);
        cellWay.Add(way != null && way.Count > 2 ? way : null);
    }

    // A step a runner can take: no wall across it, not past the corner of closed ground, not near a tunnel or a bridge
    // (their levels are checked by LevelStep on the drawn cells)
    bool StepOk(Vector2Int a, Vector2Int b, GridSteps steps)
    {
        if (steps.Blocked(a, b)) return false;
        if (a.x != b.x && a.y != b.y && (!Passable(new Vector2Int(a.x, b.y)) || !Passable(new Vector2Int(b.x, a.y)))) return false;
        return true;
    }

    // The node of a cell (its own spot)
    int CellNode(Vector2Int c) => c.y * manager.speedGrid2D.GetLength(1) + c.x;

    // A point of the world in cells (cell (x, y) spans x .. x + 1)
    Vector2 InCells(Vector3 world)
    {
        int rows = manager.speedGrid2D.GetLength(0), cols = manager.speedGrid2D.GetLength(1);
        return new Vector2((world.x + cols * manager.cellSize / 2f) / manager.cellSize, (world.y + rows * manager.cellSize / 2f) / manager.cellSize);
    }

    // The node the drawn point is at: in a cell a wall cuts into pieces, the spot of the piece the point is in (maps
    // imported since 2026-12-10), else the cell's own
    int DrawnNode(Vector2Int g, Vector3 drawnAt, GridSteps steps)
    {
        if (steps == null || !steps.HasPieces) return CellNode(g);
        TwoLevels levels = Levels;
        if (levels != null && levels.IsWay(g.x, g.y)) return CellNode(g);
        Vector2 at = InCells(drawnAt);
        int node = steps.NodeAtPoint(at.x, at.y);
        return node >= 0 && steps.CellPos(node) == g ? node : CellNode(g);
    }

    bool NodeOpen(int node, GridSteps steps) => Passable(steps.CellPos(node)) && (!steps.IsExtra(node) || steps.ExtraSpeed(node) > 0.01f);

    // A step a runner can take between two nodes: StepOk between cells' own spots, else a link of a piece's spot
    bool NodeStep(int a, int b, GridSteps steps)
    {
        if (!steps.IsExtra(a) && !steps.IsExtra(b))
        {
            Vector2Int ca = steps.CellPos(a), cb = steps.CellPos(b);
            return Mathf.Abs(ca.x - cb.x) <= 1 && Mathf.Abs(ca.y - cb.y) <= 1 && ca != cb && StepOk(ca, cb, steps);
        }
        return steps.Linked(a, b);
    }

    // The spots of the last cells may have been picked on the wrong side of a wall, where two walls run close together and
    // the line goes aslant between them: each cell got the nearest spot, and a few cells on that side was a dead end. The
    // line was stopped there, even along the runner's own best way (2026-12-31, test races on Bergen). So, before the line
    // counts as over the wall, the way is looked for again from the spot two to eight cells back, through the drawn cells
    // and those beside them.
    const int SpotsBack = 8;
    bool OtherSpots(int index, Vector2Int g, int exact, Vector3 drawnAt, GridSteps steps, out int near, out List<Vector2Int> way)
    {
        near = exact;
        way = null;
        if (blockedFrom >= 0) return false;
        for (int back = 2; back <= SpotsBack && index - back >= Mathf.Max(0, firstOpen); back++)
        {
            int at = index - back;
            for (int d = 0; d < detours.Count; d++) if (detourFrom[d] >= at || DetourEnds(d) > at) return false;
            if (cellSide[at] != 0) return false;
            if (!NearNode(cellNodeId[at], g, exact, drawnAt, steps, out near, out way, NodeSteps + back, at)) continue;
            for (int i = at + 1; i < index; i++)
            {
                cellNodeId[i] = cellNodeId[at];
                cellNode[i] = cellNode[at];
                cellWay[i] = null;
            }
            return true;
        }
        near = exact;
        way = null;
        return false;
    }

    // Is a cell one of the drawn ones from a few before index from on, or beside one?
    bool BesideDrawn(Vector2Int c, int from)
    {
        for (int i = Mathf.Max(0, from - NodeSteps); i < gridPath.Count; i++)
            if (Mathf.Abs(gridPath[i].x - c.x) <= 1 && Mathf.Abs(gridPath[i].y - c.y) <= 1) return true;
        return false;
    }

    // The node for g: the drawn point's own (exact) when a few steps from 'from' reach it without crossing a wall,
    // else the spot nearest drawnAt, in g or a cell beside it, within NodeReach of the drawn line and a few steps from
    // 'from' (a small search over the nodes that crosses no wall). way: the cells of those steps.
    bool NearNode(int from, Vector2Int g, int exact, Vector3 drawnAt, GridSteps steps, out int best, out List<Vector2Int> way,
                  int most = NodeSteps, int along = -1)
    {
        best = exact;
        way = null;
        TwoLevels levels = Levels;
        Vector2Int fromCell = steps.CellPos(from);
        if (levels != null && (levels.IsWay(fromCell.x, fromCell.y) || levels.IsWay(g.x, g.y))) return false;
        if (Mathf.Abs(fromCell.x - g.x) > most + 1 || Mathf.Abs(fromCell.y - g.y) > most + 1) return false;
        int rows = manager.speedGrid2D.GetLength(0), cols = manager.speedGrid2D.GetLength(1);
        var parent = new Dictionary<int, int>();
        var depth = new Dictionary<int, int>();
        var queue = new Queue<int>();
        parent[from] = from;
        depth[from] = 0;
        queue.Enqueue(from);
        float bestD = NodeReach;
        bool found = false, exactFound = false;
        var next = new List<int>();
        while (queue.Count > 0)
        {
            int c = queue.Dequeue();
            Vector2Int cc = steps.CellPos(c);
            if (c == exact) exactFound = true;
            if (!exactFound && Mathf.Abs(cc.x - g.x) <= 1 && Mathf.Abs(cc.y - g.y) <= 1)
            {
                float d = Vector2.Distance(manager.NodeToWorldPosition(steps, c), drawnAt);
                if (d < bestD || (found && cc == g && d <= bestD + 1e-5f)) { bestD = d; best = c; found = true; }
            }
            if (depth[c] >= most) continue;
            next.Clear();
            if (steps.IsExtra(c))
            {
                steps.ExtraLinks(c, out int[] to, out int i0, out int i1);
                for (int i = i0; i < i1; i++) next.Add(to[i]);
            }
            else
            {
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        if (dx == 0 && dy == 0) continue;
                        Vector2Int n = new Vector2Int(cc.x + dx, cc.y + dy);
                        if (n.x < 0 || n.y < 0 || n.x >= cols || n.y >= rows || !Passable(n) || !StepOk(cc, n, steps)) continue;
                        next.Add(n.y * cols + n.x);
                    }
                next.AddRange(steps.ExtrasBeside(c));
            }
            foreach (int n in next)
            {
                if (parent.ContainsKey(n) || !NodeOpen(n, steps)) continue;
                Vector2Int nc = steps.CellPos(n);
                if (levels != null && levels.IsWay(nc.x, nc.y)) continue;
                if (along >= 0 && !BesideDrawn(nc, along)) continue;
                parent[n] = c;
                depth[n] = depth[c] + 1;
                queue.Enqueue(n);
            }
        }
        if (exactFound) { best = exact; found = true; }
        if (!found) return false;
        way = new List<Vector2Int>();
        for (int c = best; ; c = parent[c])
        {
            way.Add(steps.CellPos(c));
            if (c == from) break;
        }
        way.Reverse();
        return true;
    }

    // The line is on the far side of a wall at cell g (the last of gridPath): when the way round from the last good
    // cell is short, the runner takes it and the line goes on from here as if on the right side
    bool WayRoundWall(int from, Vector2Int g)
    {
        if (from < 0) return false;
        bool strict = Sprint;
        int closedCells = gridPath.Count - 2 - from;
        boxStartLevel = LevelAt(from);
        boxStartNode = NodeIdAt(from);
        boxGoalLevel = LevelAt(gridPath.Count - 1);   // round to the level the line goes on from here on
        List<Vector2Int> way = SearchInBox(NodeAt(from), g, strict ? SprintDetourMargin : CorrectionCells, null);
        if (way == null || way.Count == 0) return false;
        if (strict && way.Count > closedCells + 2 + SprintExtraDetourCells) return false;
        // Forest maps too only take a way round that is not much longer than the line (2026-12-03: a line straight
        // across a block of gardens was sent round the whole block)
        if (!strict && way.Count > closedCells + 2 + ForestExtraDetourCells) return false;
        detours.Add(way);
        detourFrom.Add(from);
        blockedFrom = -1;
        cellSide[cellSide.Count - 1] = 0;
        cellNode[cellNode.Count - 1] = g;
        cellNodeId[cellNodeId.Count - 1] = CellNode(g);
        return true;
    }

    // The drawn line as wide as the prefab makes it on forest maps, thinner on sprint maps in every game mode (in scale
    // with the smaller controls there), and a bit thinner in route analysis, so it does not cover what you want to see
    float normalLineWidth = -1f;

    bool Sprint => CourseLoader.LoadedMap != null ? CourseLoader.LoadedMap.IsSprint
        : manager != null && manager.cellSize / MapDefinition.WorldUnitsPerMeter < 5f;

    void FitLineWidth()
    {
        if (line == null) return;
        if (normalLineWidth < 0f) normalLineWidth = line.widthMultiplier;
        bool sprint = Sprint;
        float share = sprint ? CourseRenderer.SprintSize : (RouteAnalysis.On && RelayRace.Active == null ? 0.6f : 1f);
        line.widthMultiplier = normalLineWidth * share;
    }

    void ClearLine()
    {
        FitLineWidth();
        gridPath.Clear();
        cellSide.Clear();
        cellNode.Clear();
        cellNodeId.Clear();
        cellWay.Clear();
        cellLevel.Clear();
        smoothPath.Clear();
        cellPoint.Clear();
        detours.Clear();
        detourFrom.Clear();
        blockedFrom = -1;
        firstOpen = -1;
        fenceLine = -1;
        if (line != null) line.positionCount = 0;
    }

    // Adds a drawn point and the cells up to it. Returns false when the line was stopped.
    bool AddPoint(Vector3 point)
    {
        smoothPath.Add(point);
        line.positionCount = smoothPath.Count;
        line.SetPosition(smoothPath.Count - 1, point);
        int pointIndex = smoothPath.Count - 1;
        Vector3 from = pointIndex == 0 ? point : smoothPath[pointIndex - 1];
        if (pointIndex > 0 && !CheckFences(from, point, pointIndex)) return false;
        int steps = Mathf.Max(1, Mathf.CeilToInt(Vector3.Distance(from, point) / (manager.cellSize * 0.5f)));
        Vector3 before = OnCourseBridge(from);
        for (int s = pointIndex == 0 ? 0 : 1; s <= steps; s++)
        {
            Vector3 to = OnCourseBridge(Vector3.Lerp(from, point, s / (float)steps));
            // (on or off a bridge it may be a little further than half a cell: every cell on the way there)
            int parts = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(before, to) / (manager.cellSize * 0.5f) - 0.01f));
            for (int part = 1; part <= parts; part++)
                if (!AddAt(Vector3.Lerp(before, to, part / (float)parts), pointIndex)) return false;
            before = to;
        }
        return true;
    }

    // A place on a bridge the course setter drew is on its middle line, where its open cells are: the line may be drawn
    // anywhere between the bridge's two purple lines (2026-12-28; a line two metres off the middle was over the water, and
    // was stopped after a few metres). Any other place is as it is drawn.
    Vector3 OnCourseBridge(Vector3 at)
    {
        MapDefinition map = CourseLoader.LoadedMap;
        if (map == null || ForbiddenAreas.CompetitionBridges.Count == 0) return at;
        float best = ForbiddenAreaRenderer.BridgeHalfMeters(map.IsSprint) * MapDefinition.WorldUnitsPerMeter;
        Vector3 found = at;
        foreach (float[] b in ForbiddenAreas.CompetitionBridges)
            for (int i = 0; i + 3 < b.Length; i += 2)
            {
                Vector2 a = map.ToWorld(new CoursePoint(b[i], b[i + 1])), ab = (Vector2)map.ToWorld(new CoursePoint(b[i + 2], b[i + 3])) - a;
                float t = Vector2.Dot((Vector2)at - a, ab) / Mathf.Max(1e-9f, ab.sqrMagnitude);
                if ((t < 0f && i == 0) || (t > 1f && i + 4 >= b.Length)) continue;      // beyond its ends
                Vector2 q = a + ab * Mathf.Clamp01(t);
                float d = Vector2.Distance(at, q);
                if (d > best) continue;
                best = d;
                found = new Vector3(q.x, q.y, at.z);
            }
        return found;
    }

    // The cells the line goes through to a place at most half a cell on. False when the line was stopped.
    bool AddAt(Vector3 at, int pointIndex)
    {
        Vector2Int g = WorldToGrid(at);
        if (gridPath.Count > 0 && gridPath[gridPath.Count - 1] == g) return true;
        // A diagonal step goes through a cell beside it too: otherwise the line could slip between two closed
        // cells that only touch at a corner (a fence across the grid)
        if (gridPath.Count > 0)
        {
            Vector2Int last = gridPath[gridPath.Count - 1];
            if (last.x != g.x && last.y != g.y && !AddCell(Corner(last, g), pointIndex, at)) return false;
        }
        return AddCell(g, pointIndex, at);
    }

    // The cell a diagonal step of the line goes through beside it: the one a runner could step through on the levels
    // (elsewhere the same one as before). Before it was always the same one, and at a tunnel's mouth that could be the corner of the road above it, so a line drawn
    // diagonally into a tunnel along the runner's own way was stopped as a turn between the levels (2026-12-10).
    Vector2Int Corner(Vector2Int last, Vector2Int g)
    {
        Vector2Int a = new Vector2Int(last.x, g.y), b = new Vector2Int(g.x, last.y);
        int score(Vector2Int c)
        {
            int sc = 0;
            TwoLevels levels = Levels;
            int level = LevelAt(gridPath.Count - 1);
            if (levels != null && level >= 0)
            {
                // (and on the level a runner stepping straight across would be on)
                if (!levels.Step(last.x, last.y, level, c.x, c.y, out int mid) || !levels.Step(c.x, c.y, mid, g.x, g.y, out int end)) sc += 8;
                else if (levels.Step(last.x, last.y, level, g.x, g.y, out int straight) && end != straight) sc += 4;
            }
            return sc;
        }
        return score(b) < score(a) ? b : a;
    }

    // Sprint maps are strict: the line may only touch closed ground (a corner of a house, the edge of a wall) for this
    // many cells, and only when the way round is just as short; anything more (crossing a fence, a purple barrier, a
    // house) stops the line. Forest maps take the way round within 100 m without a word.
    const int SprintMaxClosedCells = 2;
    const int SprintDetourMargin = 4;
    const int SprintExtraDetourCells = 4;
    // A cell of ground the runner could run on but on the far side of a wall counts half on a sprint map: a line drawn
    // along a fence may slip over it for a few metres (5 cells) before it is stopped (2026-12-03, Anders)
    const float FarSideWeight = 0.5f;
    // Forest maps: how far the line may go over closed ground (gardens, houses, the far side of a wall) before it is
    // stopped, and how much longer than the line the way round may be (2026-12-03: 200 m and any way round within 100 m
    // let a line cut across several gardens with houses; a bit over the edge of the green is fine)
    const float ForestMaxClosedMeters = 60f;
    const int ForestExtraDetourCells = 4;

    // Gardens (olive green) and houses are half as strict (2026-11-16: the line stopped at the corner of a tiny house or
    // a bit of garden); fences, walls, cliffs and purple barriers stay as strict as before. Quarter weight since the
    // user's test the same day (twice as far over gardens and houses again).
    const float SoftCellWeight = 0.25f;

    bool SoftCell(Vector2Int c)
    {
        MapDefinition map = CourseLoader.LoadedMap;
        if (map == null || manager == null || manager.speedGrid2D == null) return false;
        string gridName = manager.jsonFileName ?? "";
        if (gridName.EndsWith(".json")) gridName = gridName.Substring(0, gridName.Length - 5);
        if (gridName != map.gridName) return false;
        int rows = manager.speedGrid2D.GetLength(0), cols = manager.speedGrid2D.GetLength(1);
        // With walls as lines (2026-12-03, Anders): a house says no at once, as it did on the old grid; only gardens
        // are soft. Before, a small house was all soft cells beside open ground, so a line went straight through it.
        if (Steps != null && SoftGround.KindAt(map, c.x, c.y, rows, cols) == MapImport.GroundKind.Building) return false;
        return SoftGround.IsSoft(map, c, rows, cols, ForbiddenAreas.CompetitionCells);
    }

    // Narrow passages on sprint maps (2026-11-19, test night): a passage two or three metres wide between a fence and
    // a house was very hard to draw in, the line slipped a cell onto the closed ground beside it and stopped. Closed
    // cells right beside ground the runner can run on (within EdgeCells) now count very little, so the line may run
    // a little beside a passage. The grid is not changed: the runner still runs in the passage itself (the detour),
    // and a line that cuts across a fence or a garden is still stopped, because the way round through the real
    // passage must be about as long as the drawn line (the tooLong check in AddCell).
    const int EdgeCells = 2;
    const float EdgeCellWeight = 0.1f;

    bool BesideOpen(Vector2Int c)
    {
        float[,] grid = manager.speedGrid2D;
        int rows = grid.GetLength(0), cols = grid.GetLength(1);
        // With walls as lines the narrow passages are open ground themselves: only the cell right at the edge is
        // forgiven (a corner cut), not two cells into a house
        int edgeCells = Steps != null ? 1 : EdgeCells;
        for (int dy = -edgeCells; dy <= edgeCells; dy++)
        {
            int y = c.y + dy;
            if (y < 0 || y >= rows) continue;
            for (int dx = -edgeCells; dx <= edgeCells; dx++)
            {
                int x = c.x + dx;
                if (x >= 0 && x < cols && grid[y, x] > 0.01f) return true;
            }
        }
        return false;
    }

    // How much closed ground the line has crossed since blockedFrom: soft cells count half, cells right beside open
    // ground (a sprint passage) very little
    float ClosedWeight(int upTo, out int softCells)
    {
        float weight = 0f;
        softCells = 0;
        bool sprint = Sprint;
        for (int i = blockedFrom + 1; i <= upTo && i < gridPath.Count; i++)
        {
            if (OpenAt(i)) continue;
            // On the far side of a wall: as hard as a fence was
            if (Passable(gridPath[i])) { weight += sprint ? FarSideWeight : 1f; continue; }
            bool soft = SoftCell(gridPath[i]);
            if (soft) softCells++;
            if (sprint && BesideOpen(gridPath[i])) weight += EdgeCellWeight;
            else if (soft) weight += sprint ? SoftCellWeight : 1f;
            else weight += 1f;
        }
        // The way round may be a little longer for each soft cell, but no more than before the edge rule (when the
        // line stopped after 8 soft cells), so a long line along a garden can not cut across it
        softCells = Mathf.Min(softCells, Mathf.RoundToInt(SprintMaxClosedCells / SoftCellWeight));
        return weight;
    }

    int firstOpen = -1;   // gridPath index of the first cell the runner can run on (-1: the line is still on closed ground)

    // Closed ground right at the control the line goes to: the control may stand by a wall, the line ends in it anyway
    // (2026-11-16: anywhere inside the control's circle. On a sprint map the circle is 11 m round, and a line drawn into
    // it past the corner of a house was stopped 4-5 cells from the middle, so the control could not be taken.)
    bool AtTarget(Vector2Int g)
    {
        if (targetControl == null) return false;
        Vector2Int t = WorldToGrid(targetControl.position);
        float reach = Mathf.Max(CourseValidator.PunchReachCells + 1, CircleRadiusWorld / manager.cellSize);
        return (g - t).sqrMagnitude <= reach * reach;
    }

    // The radius of the control circles as drawn on this map
    float CircleRadiusWorld => CourseRenderer.DefaultControlRadiusMeters * MapDefinition.WorldUnitsPerMeter * CourseRenderer.SizeFor(CourseLoader.LoadedMap);

    // The line has got to the control: within half the circle (at least a cell) of its middle
    bool ReachedTarget(Vector3 worldPos)
    {
        return Vector3.Distance(worldPos, targetControl.position) < Mathf.Max(manager.cellSize, CircleRadiusWorld * 0.5f);
    }

    // Adds one cell of the drawn line and checks closed ground. Returns false when the line was stopped.
    bool AddCell(Vector2Int g, int pointIndex, Vector3 drawnAt)
    {
        {
            gridPath.Add(g);
            cellPoint.Add(pointIndex);
            if (!LevelStep())
            {
                if (RoundLevelCorner(g, pointIndex, drawnAt, out bool drawnOn)) return drawnOn;
                blockedFrom = gridPath.Count - 2;
                StopLine("You can't turn between the tunnel and the road above it (or a bridge and what is under it). Go straight through, or round.");
                return false;
            }
            WallSide(drawnAt);
            bool open = OpenAt(gridPath.Count - 1);
            // The line may start on closed ground (the control stands by a house or a fence): nothing is checked until
            // it is out on ground the runner can run on. (Before, a start two cells inside a house stopped the line
            // over and over, so it could not be drawn at all.)
            if (firstOpen < 0)
            {
                if (open) firstOpen = gridPath.Count - 1;
                return true;
            }
            bool strict = Sprint;
            // Over a wall, onto ground the runner could run on: round the wall if that is short
            if (!open && Passable(g) && WayRoundWall(blockedFrom >= 0 ? blockedFrom : gridPath.Count - 2, g)) return true;
            if (!open && blockedFrom < 0)
            {
                blockedFrom = gridPath.Count - 2;   // the last good cell
            }
            else if (!open && blockedFrom >= 0 && !AtTarget(g) &&
                     (strict ? ClosedWeight(gridPath.Count - 1, out _) > SprintMaxClosedCells
                             : ClosedWeight(gridPath.Count - 1, out _) * manager.cellSize > ForestMaxClosedMeters * MapDefinition.WorldUnitsPerMeter))
            {
                StopLine();
                return false;
            }
            else if (open && blockedFrom >= 0)
            {
                int closedCells = gridPath.Count - 2 - blockedFrom;
                ClosedWeight(gridPath.Count - 2, out int softCells);
                boxStartLevel = LevelAt(blockedFrom);
                boxStartNode = NodeIdAt(blockedFrom);
                boxGoalLevel = LevelAt(gridPath.Count - 1);
                List<Vector2Int> way = SearchInBox(NodeAt(blockedFrom), g, strict ? SprintDetourMargin + 2 * softCells : CorrectionCells, null);
                bool tooLong = way != null && (strict ? way.Count > closedCells + 2 + SprintExtraDetourCells + 3 * softCells
                                                      : way.Count > closedCells + 2 + 2 * ForestExtraDetourCells);
                if (way == null || way.Count == 0 || tooLong)
                {
                    StopLine();
                    return false;
                }
                detours.Add(way);
                detourFrom.Add(blockedFrom);
                blockedFrom = -1;
            }
        }
        return true;
    }

    // ---- Fences (FenceLines) ----
    // Forest maps (2026-11-30): a line that clearly crosses a fence and carries on beyond it is stopped at once, with
    // a message. The grid alone let some of these through (a road beside the fence opens the fence's cells) and quietly
    // sent others round through a gap up to 100 m away, so zigzags over a fence were accepted in some places and not
    // in others. Checked against the fence lines themselves, not the cells:
    //  - a slip over the fence while drawing along it is fine: the line must get more than FenceFarMeters from the
    //    fence, or run more than FenceAlongMeters on the wrong side, before it is stopped;
    //  - gates, crossing points, tunnels, bridges (the course's own too), paths through and the ends of a fence are not checked
    //    (FenceLines.NearOpening), nor the fence right at the control the line starts from or goes to;
    //  - walls, cliffs, gardens, paved ground and sprint maps are not touched: the grid checks them as before.
    const float FenceFarMeters = 10f;
    const float FenceAlongMeters = 50f;

    int fenceLine = -1;        // the fence the line is over on the wrong side of (-1: none)
    int fenceSide;             // the side of that fence the line came from
    Vector2 fenceA, fenceB;    // the piece of the fence it went over
    float fenceAlong;          // and how far along the fence that was (metres)
    int fenceKeep;             // smoothPath points to keep when the line is stopped (the point before the crossing)
    float fenceBeyond;         // metres drawn on the wrong side
    readonly List<FenceLines.Hit> fenceHits = new List<FenceLines.Hit>();

    FenceLines.Fences CurrentFences()
    {
        if (manager == null || manager.speedGrid2D == null) return null;
        MapDefinition map = CourseLoader.LoadedMap;
        if (map == null || map.IsSprint) return null;
        // Only when the grid on the screen is this map's own (as SoftCell)
        string gridName = manager.jsonFileName ?? "";
        if (gridName.EndsWith(".json")) gridName = gridName.Substring(0, gridName.Length - 5);
        if (gridName != map.gridName) return null;
        return FenceLines.For(map);
    }

    // Close to the control the line starts from or goes to: the control may stand by a fence
    bool NearControl(MapDefinition map, FenceLines.Fences fences, Vector2 at)
    {
        float reach = Mathf.Max(15f, 0.5f * CircleRadiusWorld / MapDefinition.WorldUnitsPerMeter);
        foreach (Transform control in new[] { ThisControll, targetControl })
        {
            if (control == null) continue;
            if (Vector2.Distance(at, fences.Local(map.FromWorld(control.position))) <= reach) return true;
        }
        return false;
    }

    // Checks the drawn piece from-to (to is smoothPath[pointIndex]). Returns false when the line was stopped.
    bool CheckFences(Vector3 from, Vector3 to, int pointIndex)
    {
        FenceLines.Fences fences;
        try
        {
            fences = CurrentFences();
        }
        catch (System.Exception e)
        {
            Debug.LogWarning("Fence check skipped: " + e.Message);
            return true;
        }
        if (fences == null) return true;
        MapDefinition map = CourseLoader.LoadedMap;
        Vector2 p0 = fences.Local(map.FromWorld(from)), p1 = fences.Local(map.FromWorld(to));
        float length = Vector2.Distance(p0, p1);
        fences.Crossings(p0, p1, fenceHits);
        float lastT = 0f;
        foreach (FenceLines.Hit hit in fenceHits)
        {
            if (fences.NearOpening(hit.at) || fences.OnBridge(ForbiddenAreas.CompetitionBridges, hit.at, FenceLines.BridgeReach) || NearControl(map, fences, hit.at)) continue;
            Vector2[] f = fences.lines[hit.line];
            if (fenceLine < 0)
            {
                // Over a fence: wait and see whether the line comes back (a slip) or carries on
                fenceLine = hit.line;
                fenceA = f[hit.piece];
                fenceB = f[hit.piece + 1];
                fenceSide = FenceLines.Side(fenceA, fenceB, p0);
                fenceAlong = fences.Along(hit.line, hit.piece, hit.at);
                fenceKeep = pointIndex;
                fenceBeyond = 0f;
                lastT = hit.t;
                continue;
            }
            // Already on the wrong side of a fence: back over to the side it came from, or over one more fence
            fenceBeyond += (hit.t - lastT) * length;
            lastT = hit.t;
            Vector2 after = Vector2.Lerp(p0, p1, Mathf.Min(1f, hit.t + 0.3f / Mathf.Max(length, 0.001f)));
            if (BackOverFence(fences, after, hit))
            {
                fenceLine = -1;   // back again
                continue;
            }
            StopAtFence();
            return false;
        }
        if (fenceLine >= 0)
        {
            fenceBeyond += (1f - lastT) * length;
            float far = fences.Distance(fenceLine, p1, out _);
            if (far > 0.5f && BackOverFence(fences, p1, null))
            {
                fenceLine = -1;   // round the end of the fence and back on its own side
            }
            else if (far > FenceFarMeters || fenceBeyond > FenceAlongMeters)
            {
                StopAtFence();
                return false;
            }
        }
        return true;
    }

    // p (just over the fence at hit, or the end of the line when hit is null) is back on the side the line came from.
    // Over the same fence: by the piece it went over now, and only near where it went over first (a fence drawn
    // round a narrow strip is crossed twice the same way on the way right through it). Over another fence, or
    // round the end of it: by the piece it went over first (not just over a second fence beside the first) and by
    // the nearest piece.
    bool BackOverFence(FenceLines.Fences fences, Vector2 p, FenceLines.Hit? hit)
    {
        if (hit.HasValue && hit.Value.line == fenceLine)
        {
            FenceLines.Hit h = hit.Value;
            if (fences.AlongGap(h.line, fences.Along(h.line, h.piece, h.at), fenceAlong) > fenceBeyond + 2f * FenceFarMeters) return false;
            Vector2[] f = fences.lines[h.line];
            return FenceLines.Side(f[h.piece], f[h.piece + 1], p) == fenceSide;
        }
        Vector2 ab = fenceB - fenceA;
        float l = ab.magnitude;
        if (l > 1e-4f && ((ab.x * (p.y - fenceA.y) - ab.y * (p.x - fenceA.x)) / l) * fenceSide < -3f) return false;
        fences.Distance(fenceLine, p, out int side);
        return side == fenceSide;
    }

    void StopAtFence()
    {
        int keepPoints = Mathf.Clamp(fenceKeep, 1, smoothPath.Count);
        fenceLine = -1;
        var removed = smoothPath.GetRange(keepPoints - 1, smoothPath.Count - keepPoints + 1);
        FlashLine(removed, new Color(0.85f, 0.15f, 0.1f), 1.2f);
        TrimTo(keepPoints);
        isDrawing = false;
        UIToast.ShowSide("You can't cross the fence here. Carry on drawing from the end of your line, round it or through a gate.", 4f);
    }

    // Tunnels and bridges (TwoLevels): the level of each drawn cell, 0 on the ground, 1 in a tunnel or on a bridge
    readonly List<int> cellLevel = new List<int>();

    TwoLevels Levels => manager != null && manager.speedGrid2D != null
        ? TwoLevels.For(manager.speedGrid2D.GetLength(0), manager.speedGrid2D.GetLength(1)) : null;

    // The level of the cell just added; false when the step to it changes level where nobody can (a turn from the
    // tunnel up onto the road)
    bool LevelStep()
    {
        int index = gridPath.Count - 1;
        if (cellLevel.Count > index) cellLevel.RemoveRange(index, cellLevel.Count - index);
        TwoLevels levels = Levels;
        if (levels == null)
        {
            while (cellLevel.Count <= index) cellLevel.Add(0);
            return true;
        }
        while (cellLevel.Count < index)
        {
            int i = cellLevel.Count;
            if (i == 0) cellLevel.Add(LineStartLevel(gridPath[0]));
            else
            {
                levels.Step(gridPath[i - 1].x, gridPath[i - 1].y, cellLevel[i - 1], gridPath[i].x, gridPath[i].y, out int l);
                cellLevel.Add(l);
            }
        }
        Vector2Int g = gridPath[index];
        if (index == 0)
        {
            cellLevel.Add(LineStartLevel(g));
            return true;
        }
        Vector2Int p = gridPath[index - 1];
        bool ok = levels.Step(p.x, p.y, cellLevel[index - 1], g.x, g.y, out int level);
        cellLevel.Add(ok ? level : cellLevel[index - 1]);
        return ok;
    }

    // The pen cut a corner at a tunnel's mouth, a bridge's end or a tag line: the cell it slipped into does not lead on,
    // but one or two cells beside it the runner can get there on the levels as they are. Then the line goes that way.
    // Before, it was stopped there however carefully it was drawn, even along the runner's own fastest way (2026-12-30,
    // test races on Bergen, ML test and Stavanger).
    const int CornerSteps = 6;       // cells round at most
    const int CornerBack = 6;        // from this many drawn cells back
    bool roundingCorner;
    static readonly Vector2Int[] cornerDirs =
    {
        new Vector2Int(1, 0), new Vector2Int(-1, 0), new Vector2Int(0, 1), new Vector2Int(0, -1),
        new Vector2Int(1, 1), new Vector2Int(1, -1), new Vector2Int(-1, 1), new Vector2Int(-1, -1)
    };

    // True when there is such a way (or one was tried): the cells are drawn, drawnOn says whether the line goes on
    bool RoundLevelCorner(Vector2Int g, int pointIndex, Vector3 drawnAt, out bool drawnOn)
    {
        drawnOn = false;
        TwoLevels levels = Levels;
        if (roundingCorner || levels == null || !Passable(g) || blockedFrom >= 0) return false;
        int last = gridPath.Count - 2;                    // the last good cell (g is added already)
        for (int j = last; j >= 0 && j > last - CornerBack; j--)
        {
            // (not back into a way round that is worked out already)
            for (int d = 0; d < detours.Count; d++) if (detourFrom[d] >= j || DetourEnds(d) > j) return false;
            List<Vector2Int> way = LevelWay(levels, gridPath[j], LevelAt(j), g);
            if (way == null) continue;
            int keep = j + 1;
            gridPath.RemoveRange(keep, gridPath.Count - keep);
            cellPoint.RemoveRange(keep, cellPoint.Count - keep);
            if (cellLevel.Count > keep) cellLevel.RemoveRange(keep, cellLevel.Count - keep);
            roundingCorner = true;
            drawnOn = true;
            for (int i = 0; i < way.Count && drawnOn; i++)
                drawnOn = AddCell(way[i], pointIndex, i == way.Count - 1 ? drawnAt : manager.GridToWorldPosition(way[i].y, way[i].x));
            roundingCorner = false;
            return true;
        }
        return false;
    }

    // The shortest way from a cell on a level to another cell a few cells away, by steps the levels and the walls allow
    List<Vector2Int> LevelWay(TwoLevels levels, Vector2Int from, int level, Vector2Int to)
    {
        if (level < 0 || from == to || Mathf.Abs(from.x - to.x) > CornerBack || Mathf.Abs(from.y - to.y) > CornerBack) return null;
        GridSteps steps = Steps;
        var cells = new List<Vector2Int> { from };
        var at = new List<int> { level };
        var before = new List<int> { -1 };
        var depth = new List<int> { 0 };
        for (int k = 0; k < cells.Count; k++)
        {
            if (depth[k] >= CornerSteps) break;
            foreach (Vector2Int dir in cornerDirs)
            {
                Vector2Int n = cells[k] + dir;
                if (Mathf.Abs(n.x - to.x) > CornerBack || Mathf.Abs(n.y - to.y) > CornerBack || !Passable(n)) continue;
                if (steps != null && !StepOk(cells[k], n, steps)) continue;
                if (!levels.Step(cells[k].x, cells[k].y, at[k], n.x, n.y, out int nextLevel)) continue;
                bool seen = false;
                for (int i = 0; i < cells.Count && !seen; i++) seen = cells[i] == n && at[i] == nextLevel;
                if (seen) continue;
                cells.Add(n);
                at.Add(nextLevel);
                before.Add(k);
                depth.Add(depth[k] + 1);
                if (n != to) continue;
                var way = new List<Vector2Int>();
                for (int i = cells.Count - 1; i > 0; i = before[i]) way.Add(cells[i]);
                way.Reverse();
                return way;
            }
        }
        return null;
    }

    int LevelAt(int index) => index >= 0 && index < cellLevel.Count ? cellLevel[index] : -1;

    // Levels kept from one stretch to the next (2026-12-10, Anders: "nu ritar jag in i en undergång ... tar en kontroll
    // i undergången. Sen när jag ritar nästa måste jag fortfarande hålla koll på att jag fortfarande är i undergången,
    // tills jag ritar ut på ett annat ställe med taggar"). A control in a tunnel or an underpass hall, under a street or
    // a deck, stands on two levels. The level the line reached it on is kept, and the next stretch from that control
    // starts on it: from a control taken down in the underpass the line can only go on in it and out through a mouth
    // or an entrance; from one taken on the street above, only on along the street. Before, every stretch started on
    // the street (the level a cell has when nothing else is known), so a line from a control in the underpass was
    // stuck: it could not go down into the tunnel from the street, nor out over the dotted outline.
    int carriedLevel = -1;          // the level the last stretch ended on (-1: none)
    Transform carriedAt;            // at this control
    int routeStartLevel = -1;       // the level the runner's route starts on (for the route search after drawing)

    // The level a stretch's first cell is on
    int LineStartLevel(Vector2Int g)
    {
        TwoLevels levels = Levels;
        if (levels == null) return 0;
        if (carriedLevel >= 0 && carriedAt != null && carriedAt == ThisControll && levels.IsWay(g.x, g.y)) return carriedLevel;
        return levels.StartLevel(g.x, g.y);
    }

    // A new race or leg: nothing is carried over from the last one
    public void ForgetCarriedLevel()
    {
        carriedLevel = -1;
        carriedAt = null;
    }

    // Cuts the line back to just before the closed piece and stops drawing; the player carries on from there
    void StopLine(string message = null)
    {
        int keepCells = Mathf.Max(1, blockedFrom + 1);
        int keepPoints = Mathf.Max(1, cellPoint[keepCells - 1]);
        var removed = smoothPath.GetRange(keepPoints, smoothPath.Count - keepPoints);
        FlashLine(removed, new Color(0.85f, 0.15f, 0.1f), 1.2f);
        TrimTo(keepPoints);
        isDrawing = false;
        UIToast.ShowSide(message ?? "You can't get past there. Carry on drawing from the end of your line, round it.", 4f);
    }

    // Keeps the first count drawn points and the cells and detours that belong to them
    void TrimTo(int count)
    {
        count = Mathf.Clamp(count, 0, smoothPath.Count);
        smoothPath.RemoveRange(count, smoothPath.Count - count);
        int cells = 0;
        while (cells < cellPoint.Count && cellPoint[cells] < count) cells++;
        gridPath.RemoveRange(cells, gridPath.Count - cells);
        cellPoint.RemoveRange(cells, cellPoint.Count - cells);
        if (cellSide.Count > cells) cellSide.RemoveRange(cells, cellSide.Count - cells);
        if (cellNode.Count > cells) cellNode.RemoveRange(cells, cellNode.Count - cells);
        if (cellNodeId.Count > cells) cellNodeId.RemoveRange(cells, cellNodeId.Count - cells);
        if (cellWay.Count > cells) cellWay.RemoveRange(cells, cellWay.Count - cells);
        for (int d = detours.Count - 1; d >= 0; d--)
        {
            if (detourFrom[d] + 1 < cells && DetourEnds(d) < cells) continue;
            detours.RemoveAt(d);
            detourFrom.RemoveAt(d);
        }
        blockedFrom = -1;
        firstOpen = -1;
        if (fenceLine >= 0 && fenceKeep >= count) fenceLine = -1;
        for (int i = 0; i < cells; i++)
        {
            if (OpenAt(i)) { firstOpen = i; break; }
        }
        for (int i = cells - 1; i > firstOpen && firstOpen >= 0; i--)
        {
            if (OpenAt(i)) break;
            blockedFrom = i - 1;
        }
        if (line != null)
        {
            line.positionCount = smoothPath.Count;
            if (smoothPath.Count > 0) line.SetPositions(smoothPath.ToArray());
        }
    }

    // The gridPath index where detour d comes out on good ground again
    int DetourEnds(int d)
    {
        Vector2Int end = detours[d][detours[d].Count - 1];
        for (int i = detourFrom[d] + 1; i < gridPath.Count; i++) if (gridPath[i] == end) return i;
        return int.MaxValue;
    }

    // The fastest way from a to b inside a box round them (margin cells on each side), only over the allowed cells
    // when a set is given. Works on a small copy of that part of the grid, so it is quick even on a 2 m grid.
    List<Vector2Int> SearchInBox(Vector2Int a, Vector2Int b, int margin, HashSet<Vector2Int> allowed)
    {
        return SearchInBox(new List<Vector2Int> { a, b }, a, b, margin, allowed);
    }

    int boxStartLevel = -1;   // the level at a for the next SearchInBox (-1: from the cell)
    int boxGoalLevel = -1;    // the level to reach b on in the next SearchInBox (-1: any that fits, AStarPathfinder)
    bool boxGoalLoose;        // on another level rather than not at all
    int boxStartNode = -1;    // the node at a for the next SearchInBox: a piece's spot (-1: the cell's own)

    int NodeIdAt(int i) => i >= 0 && i < cellNodeId.Count ? cellNodeId[i] : -1;

    List<Vector2Int> SearchInBox(List<Vector2Int> around, Vector2Int a, Vector2Int b, int margin, HashSet<Vector2Int> allowed)
    {
        int rows = manager.speedGrid2D.GetLength(0), cols = manager.speedGrid2D.GetLength(1);
        int x0 = int.MaxValue, y0 = int.MaxValue, x1 = int.MinValue, y1 = int.MinValue;
        foreach (Vector2Int c in around)
        {
            x0 = Mathf.Min(x0, c.x); y0 = Mathf.Min(y0, c.y); x1 = Mathf.Max(x1, c.x); y1 = Mathf.Max(y1, c.y);
        }
        x0 = Mathf.Max(0, x0 - margin); y0 = Mathf.Max(0, y0 - margin);
        x1 = Mathf.Min(cols - 1, x1 + margin); y1 = Mathf.Min(rows - 1, y1 + margin);
        int w = x1 - x0 + 1, h = y1 - y0 + 1;
        var speed = new float[h, w];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                speed[y, x] = allowed == null || allowed.Contains(new Vector2Int(x + x0, y + y0)) ? manager.speedGrid2D[y + y0, x + x0] : 0f;
        Dictionary<string, float[,]> slopes = null;
        if (manager.slopeFactors != null)
        {
            slopes = new Dictionary<string, float[,]>();
            foreach (var pair in manager.slopeFactors)
            {
                if (pair.Value == null) continue;
                var part = new float[h, w];
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                        part[y, x] = pair.Value[y + y0, x + x0];
                slopes[pair.Key] = part;
            }
        }
        var offset = new Vector2Int(x0, y0);
        AStarPathfinder search = new AStarPathfinder(speed, slopes, true);   // a cut-out made for this search
        search.UseLevels(TwoLevels.For(rows, cols), offset);
        search.UseSteps(GridSteps.For(rows, cols), offset);
        search.startLevel = boxStartLevel;
        boxStartLevel = -1;
        search.startNode = boxStartNode;
        boxStartNode = -1;
        int goalLevel = boxGoalLevel;
        boxGoalLevel = -1;
        search.goalLevel = goalLevel;   // (-1: AStarPathfinder's own rule, never "only")
        search.goalLevelOnly = !boxGoalLoose;
        boxGoalLoose = false;
        List<Vector2Int> path = search.FindPath(a - offset, b - offset);
        if (path == null) return null;
        for (int i = 0; i < path.Count; i++) path[i] += offset;
        return path;
    }

    void FlashLine(List<Vector3> points, Color color, float seconds)
    {
        if (line == null || points.Count < 2) return;
        GameObject copy = new GameObject("Route flash");
        LineRenderer flash = copy.AddComponent<LineRenderer>();
        flash.sharedMaterial = line.sharedMaterial;
        flash.widthMultiplier = line.widthMultiplier;
        flash.widthCurve = line.widthCurve;
        flash.startColor = color;
        flash.endColor = color;
        flash.numCapVertices = line.numCapVertices;
        flash.numCornerVertices = line.numCornerVertices;
        flash.sortingLayerID = line.sortingLayerID;
        flash.sortingOrder = line.sortingOrder + 1;
        flash.useWorldSpace = true;
        flash.positionCount = points.Count;
        flash.SetPositions(points.ToArray());
        Destroy(copy, seconds);
    }

    // The fastest route over the whole map from where the line starts to where it ends (the control when that fails)
    List<Vector2Int> WayRound(Vector2Int from, Vector2Int to)
    {
        AStarPathfinder pathfinder = new AStarPathfinder(manager.speedGrid2D, manager.slopeFactors, true);
        List<Vector2Int> way = pathfinder.FindPath(from, to);
        if (way == null || way.Count == 0) way = pathfinder.FindPath(WorldToGrid(ThisControll.position), WorldToGrid(targetControl.position));
        return way != null && way.Count > 0 ? way : new List<Vector2Int>(gridPath);
    }

    Vector2Int WorldToGrid(Vector3 worldPos)
    {
        int j = Mathf.Clamp((int)((worldPos.x + (manager.speedGrid2D.GetLength(1) * manager.cellSize) / 2f) / manager.cellSize),
                            0, manager.speedGrid2D.GetLength(1) - 1);
        int i = Mathf.Clamp((int)((worldPos.y + (manager.speedGrid2D.GetLength(0) * manager.cellSize) / 2f) / manager.cellSize),
                            0, manager.speedGrid2D.GetLength(0) - 1);

        return new Vector2Int(j, i); // x=kolumn=j, y=rad=i
    }


    public void RemoveLastPoints(int count = 5)
    {
        Debug.Log(smoothPath.Count + " gridpath " + line.positionCount + " line.positionCount");
        if (smoothPath.Count == 0 || line.positionCount == 0) return;

        
        TrimTo(smoothPath.Count - Mathf.Min(count, smoothPath.Count));
    }
    // ---- The eraser ----
    // The eraser button switches the left mouse button between drawing and rubbing out. A circle follows the mouse;
    // the line is cut back to the first point the circle touches, and the player carries on from the new end.

    bool erasing;
    float nextStartHint;
    LineRenderer eraserRing;
    static Material ringMaterial;
    const int RingSegments = 40;
    const float RingScreenRadius = 26f;   // pixels

    public bool Erasing => erasing;

    public void ToggleErasing() => SetErasing(!erasing);

    public void SetErasing(bool on)
    {
        erasing = on && timeToDraw;
        isDrawing = false;
        if (!erasing && eraserRing != null) eraserRing.gameObject.SetActive(false);
    }

    float EraserRadius()
    {
        Camera cam = Camera.main;
        if (cam == null || !cam.orthographic) return manager.cellSize * 4f;
        return RingScreenRadius * 2f * cam.orthographicSize / Mathf.Max(1, Screen.height);
    }

    void EraseAt(Vector3 worldPos)
    {
        float r = EraserRadius();
        worldPos.z = 0f;
        for (int i = 0; i < smoothPath.Count; i++)
        {
            Vector3 p = smoothPath[i];
            p.z = 0f;
            if ((p - worldPos).sqrMagnitude > r * r) continue;
            TrimTo(i);
            // Nothing (or only the first point) left: the line starts again from the control
            if (smoothPath.Count <= 1) ClearLine();
            return;
        }
    }

    void ShowEraserRing(Vector3 centre, bool show)
    {
        if (!show || !erasing)
        {
            if (eraserRing != null && eraserRing.gameObject.activeSelf) eraserRing.gameObject.SetActive(false);
            return;
        }
        if (eraserRing == null)
        {
            if (ringMaterial == null) ringMaterial = new Material(Shader.Find("Sprites/Default"));
            var go = new GameObject("Eraser circle");
            eraserRing = go.AddComponent<LineRenderer>();
            eraserRing.sharedMaterial = ringMaterial;
            eraserRing.useWorldSpace = true;
            eraserRing.loop = true;
            eraserRing.positionCount = RingSegments;
            eraserRing.startColor = eraserRing.endColor = new Color(0.12f, 0.24f, 0.17f, 0.9f);
            if (line != null)
            {
                eraserRing.sortingLayerID = line.sortingLayerID;
                eraserRing.sortingOrder = line.sortingOrder + 3;
            }
        }
        if (!eraserRing.gameObject.activeSelf) eraserRing.gameObject.SetActive(true);
        float r = EraserRadius();
        eraserRing.widthMultiplier = r * 0.12f;
        centre.z = -1.5f;
        for (int i = 0; i < RingSegments; i++)
        {
            float a = i * Mathf.PI * 2f / RingSegments;
            eraserRing.SetPosition(i, centre + new Vector3(Mathf.Cos(a) * r, Mathf.Sin(a) * r, 0f));
        }
    }

    // Throws away the line being drawn (e.g. when the control it was heading for is moved)
    public void CancelCurrentLine()
    {
        if (relayMode) return;
        isDrawing = false;
        ClearLine();
    }

    // The fastest way from the first to the last cell that stays within corridorRadius cells of the drawn cells.
    // Only reads the grid, so it can also be run on a background thread.
    public List<Vector2Int> FindOptimizedPathInCorridor(List<Vector2Int> drawnPath, int corridorRadius)
    {
        if (drawnPath == null || drawnPath.Count == 0) return null;
        return CorridorPath(drawnPath, drawnPath[0], drawnPath[drawnPath.Count - 1], corridorRadius);
    }

    // The cells within corridorRadius cells of the drawn cells
    HashSet<Vector2Int> CorridorCells(List<Vector2Int> cells, int corridorRadius)
    {
        int rows = manager.speedGrid2D.GetLength(0);
        int cols = manager.speedGrid2D.GetLength(1);
        var allowed = new HashSet<Vector2Int>();
        foreach (Vector2Int p in cells)
        {
            for (int dy = -corridorRadius; dy <= corridorRadius; dy++)
            {
                for (int dx = -corridorRadius; dx <= corridorRadius; dx++)
                {
                    int nx = p.x + dx, ny = p.y + dy;
                    if (nx >= 0 && nx < cols && ny >= 0 && ny < rows) allowed.Add(new Vector2Int(nx, ny));
                }
            }
        }
        return allowed;
    }

    List<Vector2Int> CorridorPath(List<Vector2Int> cells, Vector2Int start, Vector2Int end, int corridorRadius)
    {
        int rows = manager.speedGrid2D.GetLength(0);
        int cols = manager.speedGrid2D.GetLength(1);
        var allowed = new HashSet<Vector2Int>();
        foreach (Vector2Int p in cells)
        {
            for (int dy = -corridorRadius; dy <= corridorRadius; dy++)
            {
                for (int dx = -corridorRadius; dx <= corridorRadius; dx++)
                {
                    int nx = p.x + dx, ny = p.y + dy;
                    if (nx >= 0 && nx < cols && ny >= 0 && ny < rows) allowed.Add(new Vector2Int(nx, ny));
                }
            }
        }
        var around = new List<Vector2Int>(cells) { start, end };
        boxStartLevel = routeStartLevel;
        boxGoalLevel = LevelAt(gridPath.LastIndexOf(end));   // the level the line got there on
        boxGoalLoose = true;
        return SearchInBox(around, start, end, corridorRadius + 1, allowed);
    }
}
