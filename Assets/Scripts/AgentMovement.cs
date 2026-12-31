using Fusion;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Unity.Mathematics;
using Unity.VisualScripting;
using UnityEngine;
using UnityEngine.SceneManagement;
using static GridData;

public class AgentMovement : NetworkBehaviour
{
    public string runnerName;
    private Camera cam;
    public Camera cameraPrefab;
    // Where the runner is on the map, in whole centimetres (a world unit is 100 m): a small whole number changes less
    // than a float from one place to the next, so it takes less to send (2026-12-30)
    [Networked] int netX { get; set; }
    [Networked] int netY { get; set; }
    [Networked] int netZ { get; set; }
    const float NetSteps = 10000f;
    public Vector3 NetPosition
    {
        get => new Vector3(netX / NetSteps, netY / NetSteps, netZ / NetSteps);
        set
        {
            int x = Mathf.RoundToInt(value.x * NetSteps), y = Mathf.RoundToInt(value.y * NetSteps), z = Mathf.RoundToInt(value.z * NetSteps);
            if (netX != x) netX = x;
            if (netY != y) netY = y;
            if (netZ != z) netZ = z;
        }
    }
    readonly NetGlide glide = new NetGlide();
    // How far behind its clock another player's runner is shown, in real seconds (for the replay)
    public float ShownBehind => glide.Behind;

    // Another player's runner further than this from where it should be is moved there at once
    const float RemoteSnapDistance = 1f;
    [Networked] private Quaternion NetRotation { get; set; }
    public int currentKontroll = 1;
    public float runnerStatTec = 20;  //Detta ska ändras när jag har lagt till löpare
    [HideInInspector]  
    public List<Vector2Int> path;
    public float baseSpeed = 1; //Ska ändras när man väljer en löpare
    public float originalBaseSpeed;
    // Prefabens grundhastighet, innan någon löpares kort har räknats in. Sparas en gång eftersom
    // spelarobjektet lever kvar mellan tävlingarna och baseSpeed annars skulle krympa för varje ny tävling.
    private float unscaledBaseSpeed = -1f;
    // Samma sak för teknik-värdet (0-100) från prefaben, som räknas om till en bom-risk i Awake
    private float unscaledStatTec = -1f;
    public bool hasFinished = false;
    [HideInInspector]
    public int currentTargetIndex = 0;
    private Vector3 currentTargetPosition;
    [HideInInspector]
    public PathfindingManager pathfindingManager;
    public TrailRenderer trailRenderer;
    private Clock clock;
    public ManualPathDrawer manualPathDrawer;
    public CameraController CamController;
   
    [HideInInspector]
    public bool isWaiting = false;
    // Reading the map on the run (forest mistakes): slower for a few seconds instead of standing still
    [System.NonSerialized] public float readingSlowUntil = -1f;
    [System.NonSerialized] public float readingSlowFactor = 1f;
    float ReadingFactor => Time.time < readingSlowUntil ? readingSlowFactor : 1f;
    private bool isInitialized = false;
    private Vector2Int lastGridCell;
    [HideInInspector]
    public float acceleration = 4f; // Enhet: units per second²
    public float currentSpeed = 0f; // Agentens aktuella hastighet

    [HideInInspector]
    public bool canRunNextSegment = false;


    public bool WaitingForAllPlayersToReachKontroll = false;
    public bool WaitingForAllPlayersToDraw = false;
    public bool WaitingForAllPlayersToChooseRunner = false;

    // Relays (RelayRace): the drawn line of every stretch of the leg (stretch s runs from point s to point s + 1),
    // drafting and hanging on (PackRunning), and the wait for the changeover before the leg starts
    [HideInInspector] public List<List<Vector2Int>> relaySegments = new List<List<Vector2Int>>();
    [HideInInspector] public PackRunning packRunning;
    [HideInInspector] public bool relayHold = false;
    // Game modes: the runner stands still for a moment (scared by a bear). The clock keeps running.
    [HideInInspector] public bool modeHold = false;
    public bool IsMissing => forestMistakes != null && forestMistakes.Active;
    // Off the plan for real (not just working out a new path after reading in): the runner does not know where it is
    public bool IsLost => forestMistakes != null && forestMistakes.BlocksPunch;

    // Forest mistakes (Mistakes/ForestMistakes.cs): direction errors, parallel errors and reading in on the map
    [HideInInspector] public ForestMistakes forestMistakes;
    public Vector3 CurrentControlPosition => pathfindingManager.controlPoints[currentKontroll].position;
    public float UnscaledBaseSpeed => unscaledBaseSpeed > 0f ? unscaledBaseSpeed : baseSpeed;
    bool ForestMistakesApply => !(packRunning != null && packRunning.IsHanging);


    private void OnEnable()
    {
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    private void OnDisable()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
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
        if (scene.name != "Lobby" && Object != null && Object.HasStateAuthority)
        {
            StartCoroutine(InitializeGameScene());
        }
        else if (scene.name == "Lobby")
        {
            // Om tävlingen avbryts mitt i ett lopp kan bom-coroutiner och rit-läget annars leva kvar in i lobbyn
            StopAllCoroutines();
            isWaiting = false;
            routeSearchRunning = false;
            findingControl = false;
            readingSlowUntil = -1f;
            if (originalBaseSpeed > 0f)
            {
                // En avbruten bom kan ha lämnat hastigheten sänkt
                baseSpeed = originalBaseSpeed;
            }
            if (manualPathDrawer != null)
            {
                manualPathDrawer.timeToDraw = false;
                manualPathDrawer.isDrawing = false;
            }
        }
    }

    private IEnumerator InitializeGameScene()
    {
        while (pathfindingManager == null)
        {
            pathfindingManager = FindObjectOfType<PathfindingManager>(true);
            yield return null;
        }

        if (manualPathDrawer == null)
        {
            manualPathDrawer = GetComponent<ManualPathDrawer>();
        }
        if (clock == null)
        {
            clock = GetComponent<Clock>();
        }

        SetInitialPosition(pathfindingManager.startPoint);
        InitializeAfterManagerFound();
        Start(); 
    }

    public void Awake()
    {
        if (unscaledBaseSpeed < 0f)
        {
            unscaledBaseSpeed = baseSpeed;
            unscaledStatTec = runnerStatTec;
        }
        WaitingForAllPlayersToDraw = false;
        WaitingForAllPlayersToReachKontroll = false;
        modeHold = false;
        hasFinished  = false;
        isWaiting = false;
        canRunNextSegment = false;
        Debug.Log("agentmovemoen awake " + currentKontroll + " " + currentTargetIndex);
        currentTargetIndex = 0;
        currentKontroll = 1;
        isInitialized = false;
        Debug.Log("position" + transform.position);
        cam = Instantiate(cameraPrefab);
        CamController = GetComponent<CameraController>();
        trailRenderer = GetComponent<TrailRenderer>();
        CamController.cam = cam;
        if (CamController.cam != null)
        {
            Debug.Log("Player has a camera");
        }
        else
        {
            Debug.Log("Player has no camera");
        }
        if(ActiveScene.Name == "Lobby")
        {
            return;
        }
        runnerStatTec = (100 - unscaledStatTec) / 100;
        lastHeading = Vector3.zero;
        baseSpeed = unscaledBaseSpeed; // börja varje tävling från grundhastigheten
        originalBaseSpeed = baseSpeed;
        StartCoroutine(WaitForPathfindingManager());
        clock = GetComponent<Clock>();
        manualPathDrawer = GetComponent<ManualPathDrawer>();
    }

    private IEnumerator WaitForPathfindingManager()
    {
        // Vänta tills PathfindingManager dyker upp i scenen
        while (pathfindingManager == null)
        {
            Debug.Log("WaitingForPathFindingManager");
            if (ActiveScene.Name == "Lobby")
            {
                break;
            }
            pathfindingManager = FindObjectOfType<PathfindingManager>(true);
            yield return null; // vänta en frame
        }

        if (manualPathDrawer == null)
        {
            manualPathDrawer = GetComponent<ManualPathDrawer>();
        }
        if (clock == null)
        {
            clock = GetComponent<Clock>();
        }

        Debug.Log("PathfindingManager hittad! Fortsätter initiering...");
        InitializeAfterManagerFound();
    }

    private void InitializeAfterManagerFound()
    {
        if (currentKontroll == 1)
        {
            startView();
        }
        if (manualPathDrawer == null)
        {
            Debug.LogError("AgentPrefab saknar manualPathDrawer komponent!");
            return;
        }
    }


    public void Start()
    {
        if(pathfindingManager == null)
        {
            pathfindingManager = FindObjectOfType<PathfindingManager>(true);
        }
        if (clock == null)
        {
            clock = GetComponent<Clock>();
        }
        Debug.Log("agentmovemoen awake " + currentKontroll + " " + currentTargetIndex);
        if (ActiveScene.Name == "Lobby")
        {
            return;
        }
        if (!Object.HasStateAuthority)
        {
            return;
        }
        trailRenderer.Clear();
    }

    public void Initialize(List<Vector2Int> newPath)
    {
        path.Clear();
        path = newPath;
        routeSearchRunning = false;   // a search for the old route is no longer wanted
        // A route that starts or ends on ground nobody can run on (the line was started a few metres from the control,
        // inside a building or a plot) would leave the runner standing still for good: its speed there is 0.
        // Those cells are left out; the runner runs straight from the control to the first open cell.
        if (path != null && pathfindingManager != null && pathfindingManager.speedGrid2D != null)
        {
            while (path.Count > 1 && !OpenCell(path[0])) path.RemoveAt(0);
            while (path.Count > 1 && !OpenCell(path[path.Count - 1])) path.RemoveAt(path.Count - 1);
        }
        ComputeTurns();
        currentTargetIndex = 0;
        ApplyTurn(0);   // the turn at a control, from the way the runner came in
        if (path != null && path.Count > 0)
            currentTargetPosition = GridToWorldPosition(path[currentTargetIndex]);
        isInitialized = true;
        if(path == null)
        {
            return;
        }
        lastGridCell = path[0];
        if (forestMistakes == null) forestMistakes = new ForestMistakes(this);
        forestMistakes.StartLeg();
    }

    // A path the forest mistakes picked (wrong direction, searching, back to the control). Keeps the mistake state.
    public void SetMistakePath(List<Vector2Int> newPath)
    {
        if (newPath == null || newPath.Count == 0) return;
        path = newPath;
        while (path.Count > 1 && !OpenCell(path[0])) path.RemoveAt(0);
        ComputeTurns();
        currentTargetIndex = 0;
        currentTargetPosition = GridToWorldPosition(path[0]);
        lastGridCell = path[0];
    }

    public IEnumerator FindPathAsync(Vector2Int start, Vector2Int goal, Action<List<Vector2Int>> onPathReady)
    {
        return CalculatePathAsync(start, goal, onPathReady, false);
    }

    void Update()
    {
        // Timed for the 3D mode's slow-frame log (RunPerf, 2026-11-26)
        long perfStart = System.Diagnostics.Stopwatch.GetTimestamp();
        UpdateTimed();
        RunPerf.Add(RunPerf.Part.Agent2D, System.Diagnostics.Stopwatch.GetTimestamp() - perfStart);
    }

    void UpdateTimed()
    {
        if (ActiveScene.Name == "Lobby")
        {
            // De andra spelarnas objekt ligger annars kvar där de stod när banan tog slut
            if (Object != null && Object.IsValid && StateBufferIsValid && !Object.HasStateAuthority && NetPosition != default)
            {
                transform.position = NetPosition;
            }
            return;
        }
        // A runner Fusion could not make (another build in the lobby) has no state to read
        if (Object == null || !Object.IsValid || !StateBufferIsValid) return;

        // I Shared Mode är det HasStateAuthority som bestämmer ägandeskap, inte HasInputAuthority.
        if (!Object.HasStateAuthority)
        {
            if (NetPosition == default)
                return;
            // Snapping här orsakade det hackiga utseendet. Lerp mjukar upp rörelsen för de andra spelarna.
            // A big gap is not running but a teleport (new scene, start of the course): jump straight there,
            // otherwise the runner slides across the map and drags its trail along.
            if ((NetPosition - transform.position).sqrMagnitude > RemoteSnapDistance * RemoteSnapDistance)
            {
                transform.position = NetPosition;
                glide.Reset();
                return;
            }
            // Real time, not game time (2026-11-30): at TV pace the game runs at a twentieth of its speed, and with
            // Time.deltaTime the other players' runners fell far behind where they really were, then jumped or raced
            // to catch up on TV ("the others run crazy fast at the TV controls")
            transform.position = glide.Step(transform.position, NetPosition, Time.unscaledTime, Time.unscaledDeltaTime, 15f);
            return;
        }

        {
            if (WaitingForAllPlayersToReachKontroll == true)
            {
                return;
            }
            if (hasFinished)
            {
                return;
            }
            if (!isInitialized) return;

            // Vägen är slut men kontrollen är inte tagen. Det händer t.ex. när den ritade linjen slutar några
            // celler från kontrollen (kontrollen tas först inom 0.3 enheter). Lägg då till kontrollens cell
            // sist i vägen så att löparen springer den sista biten i stället för att bli stående.
            if (path != null && path.Count > 0 && currentTargetIndex >= path.Count
                && !isWaiting && !manualPathDrawer.isDrawing && canRunNextSegment
                && !(packRunning != null && packRunning.IsHanging)
                && !(forestMistakes != null && forestMistakes.Blocking))
            {
                FinishRouteToControl();
            }

            if (relayHold || modeHold)
                return;
            bool hanging = packRunning != null && packRunning.IsHanging;
            if (isWaiting || (currentTargetIndex >= path.Count && currentTargetIndex != 0) || manualPathDrawer.isDrawing || !canRunNextSegment)
                return;
            Vector3 pos = transform.position;
            Vector2Int nextGrid = path[currentTargetIndex];

            // Hämta world-position för nästa mål
            Vector3 targetWorld = GridToWorldPosition(nextGrid);
            Vector3 dirVector = (targetWorld - pos);
            float distanceToTarget = dirVector.magnitude;

            // Kontrollera om vi närmar oss en kontrollpunkt
            Vector3 controlPos = pathfindingManager.controlPoints[currentKontroll].position;
            float controlDistance = (controlPos - pos).magnitude;

            // Hanging on to someone in a relay: punch the control on the way through, once the leader has.
            // Right at the flag (15 m) the runner punches anyway, and a runner that came within 30 m punches as soon
            // as the leader's punch is known (it can come late over the network), up to 60 m on.
            if (hanging)
            {
                if (hangControl != currentKontroll) { hangControl = currentKontroll; hangClosest = float.MaxValue; }
                hangClosest = Mathf.Min(hangClosest, controlDistance);
            }
            if (hanging && RelayRace.Active != null
                && (controlDistance <= 0.15f
                    || (packRunning.LeaderPassed(currentKontroll) && (controlDistance <= 0.3f || (hangClosest <= 0.3f && controlDistance <= 0.6f)))))
            {
                if (controlDistance > 0.3f || !packRunning.LeaderPassed(currentKontroll))
                    Debug.Log("PackRunning: punched control " + currentKontroll + " while hanging on, " + Mathf.RoundToInt(controlDistance * 100f) + " m from it");
                RelayRace.Active.OnControlReached(this);
                if (hasFinished || WaitingForAllPlayersToReachKontroll) return;
                controlPos = pathfindingManager.controlPoints[currentKontroll].position;
                controlDistance = (controlPos - pos).magnitude;
            }
            // Om vi nått nästa gridcell (8 m, or less on a map with smaller cells, so a sprint runner keeps to its route)
            // (A route in 2 m cells keeps to its spots, so it follows a path round a bend: 3 m)
            if (distanceToTarget < (Fine != null ? pathfindingManager.cellSize * 0.3f : Mathf.Min(0.08f, pathfindingManager.cellSize * 0.8f)))
            {
                lastGridCell = nextGrid;
                currentTargetIndex++;
                ApplyTurn(currentTargetIndex);
                if (currentTargetIndex < path.Count)
                    nextGrid = path[currentTargetIndex];

                // Off the plan (a forest mistake): no flag here, the mistake logic decides what comes next
                else if (forestMistakes != null && forestMistakes.Blocking)
                {
                    forestMistakes.OnPathEnd();
                    return;
                }
                // Kontrollpunkter
                else if ((controlDistance <= 0.3f))
                {
                    if (RelayRace.Active != null)
                    {
                        // Relays run the whole leg without stopping: next stretch, end of the leg or end of the race
                        RelayRace.Active.OnControlReached(this);
                    }
                    else
                    {
                        // Individual competitions: the split time at this control (or the finish)
                        if (IndividualRace.Active != null)
                        {
                            IndividualRace.Active.OnPunch(this, currentKontroll);
                        }
                        if (currentKontroll == pathfindingManager.controlPoints.Count - 1)
                        {
                            FinishRace();
                        }
                        else
                        {
                            currentKontroll++;
                            GetComponent<NetworkPlayer>().RPC_SetHasReachedControl();
                            WaitingForAllPlayersToReachKontroll = true;
                            if (ActiveScene.Name == "Lobby")
                                return;
                        }
                    }
                }
                // Uppdatera targetWorld och dirVector
                targetWorld = GridToWorldPosition(nextGrid);
                dirVector = (targetWorld - pos);
                distanceToTarget = dirVector.magnitude;
            }

            dirVector.Normalize();

            // Hämta base speed från grid
            // (2026-11-19: an IndexOutOfRangeException here; a cell outside the grid, from a route made on another
            // map or a moved control at the edge, is pulled back onto the grid instead of stopping the runner's Update)
            float[,] speedGrid = pathfindingManager.speedGrid2D;
            lastGridCell = new Vector2Int(Mathf.Clamp(lastGridCell.x, 0, speedGrid.GetLength(1) - 1), Mathf.Clamp(lastGridCell.y, 0, speedGrid.GetLength(0) - 1));
            float cellSpeed = speedGrid[lastGridCell.y, lastGridCell.x];
            // A route made in 2 m cells (FineRoute): the ground's speed on the way to the next spot
            FineRoute.Route fineNow = Fine;
            if (fineNow != null && currentTargetIndex >= 0 && currentTargetIndex < fineNow.speeds.Length) cellSpeed = fineNow.speeds[currentTargetIndex];
            // Never stand still for good on a closed cell (speed 0) that slipped into the route: walk off it slowly
            if (cellSpeed <= 0.01f) cellSpeed = 0.2f;
            // Hämta lutningsfaktor från precomputade slopeFactors
            string dirName = GetDirectionName(lastGridCell, nextGrid);
            float slopeFactor = 1f;
            if (pathfindingManager.slopeFactors != null && pathfindingManager.slopeFactors.TryGetValue(dirName, out float[,] slopeGrid))
            {
                if (lastGridCell.y < slopeGrid.GetLength(0) && lastGridCell.x < slopeGrid.GetLength(1))
                    slopeFactor = slopeGrid[lastGridCell.y, lastGridCell.x]; // OBS: from-cellen
            }

            // Uphill, downhill, too steep and the kind of ground are all in the slope factor now (TerrainSpeedModel)

            // Kombinera bas-hastighet och lutning
            // The scale makes a runner with 100 as quick as the player in 3D (see TerrainSpeedModel)
            float targetSpeed = (baseSpeed * cellSpeed) * slopeFactor * TerrainSpeedModel.RaceSpeedScale * ReadingFactor;
            // On asphalt, gravel and paths the runner's sprint speed counts instead of (or as well as) physics
            targetSpeed *= RunnerRules.SurfaceFactor(cardPhysics, cardSprintSpeed, cellSpeed);
            // Relays: a runner just ahead helps, hanging on sets the pace, and a tired runner is slower
            if (packRunning != null)
            {
                targetSpeed *= packRunning.SpeedMultiplier(targetSpeed);
            }

            // Lerp mot mål-hastighet för mjuk acceleration/deceleration
            // After a sharp turn the runner gets back up to speed more slowly (see ComputeTurns)
            if (turnRecovering && currentSpeed >= targetSpeed - 0.001f) turnRecovering = false;
            float maxDelta = (turnRecovering ? Mathf.Min(acceleration, TurnAcceleration) : acceleration) * Time.deltaTime;
            currentSpeed = Mathf.MoveTowards(currentSpeed, targetSpeed, maxDelta);

            // Flytta agent
            float step = currentSpeed * Time.deltaTime;
            // Small cells (2 m on sprint maps): run on through every cell this frame's step reaches instead of
            // stopping at each one, which would cap the speed at one cell a frame. The last cell of the path is left
            // to the check above, which also handles the controls.
            while (step > distanceToTarget && path != null && currentTargetIndex + 1 < path.Count)
            {
                transform.position = new Vector3(targetWorld.x, targetWorld.y, transform.position.z);
                step -= distanceToTarget;
                lastGridCell = nextGrid;
                currentTargetIndex++;
                ApplyTurn(currentTargetIndex);
                nextGrid = path[currentTargetIndex];
                targetWorld = GridToWorldPosition(nextGrid);
                dirVector = targetWorld - transform.position;
                distanceToTarget = dirVector.magnitude;
                dirVector = distanceToTarget > 0.0001f ? dirVector / distanceToTarget : Vector3.zero;
            }
            if (step > distanceToTarget) step = distanceToTarget;
            transform.position += dirVector * step;
            if (dirVector.sqrMagnitude > 0.001f) lastHeading = dirVector;

            // Fixera Z
            Vector3 posFixed = transform.position;
            posFixed.z = -1f;
            transform.position = posFixed;
            // Rikta agenten i rörelseriktningen
            if (dirVector.sqrMagnitude > 0.001f)
            {
                transform.up = dirVector;   // eller transform.right = dirVector;
            }
            if (forestMistakes != null && ForestMistakesApply)
            {
                forestMistakes.Tick(pos, transform.position);
            }
        }
    }

    public override void FixedUpdateNetwork()
    {
        if (!Object.HasStateAuthority)
        {
            if (NetPosition == default)
                return;
            // Smidigare synk än direkt snapping om vi ändå gör detta manuellt:
            // transform.position = Vector3.Lerp(transform.position, NetPosition, 15f * Runner.DeltaTime);
        }
        
        if (Object.HasStateAuthority)
        {
            // I Shared Mode kan klienten skriva direkt till [Networked] properties på objekt de äger!
            // Vi behöver ingen RPC.
            SendPosition();
            
            if (clock == null)
            {
                clock = GetComponent<Clock>();
            }
        }
    }

    float sentAt, nextPaceLook, sendEvery;
    Vector3 lastTickAt;

    // Tells the others where the runner is: as often as somebody needs it (NetPace). A runner that has stopped, or was
    // moved somewhere else at once, is told right away.
    void SendPosition()
    {
        Vector3 here = transform.position;
        bool stopped = here == lastTickAt, jumped = (here - lastTickAt).sqrMagnitude > RemoteSnapDistance * RemoteSnapDistance;
        lastTickAt = here;
        float now = Time.unscaledTime;
        if (!stopped && !jumped)
        {
            if (now >= nextPaceLook)
            {
                nextPaceLook = now + 0.25f;
                sendEvery = PaceNow(here);
            }
            // (half a tick early rather than a whole one late)
            if (now - sentAt < sendEvery - 0.015f) return;
        }
        sentAt = now;
        NetPosition = here;
    }

    float PaceNow(Vector3 here)
    {
        // Near a TV control the runner is seen in 3D, and the host tells from its place when to go over to it
        if (TvDirector.Active != null && TvDirector.Active.NearSpot(here, 250f)) return NetPace.EveryTime;
        float near = float.MaxValue;
        int me = Object.StateAuthority.PlayerId + 1;
        foreach (IPackRunner other in PackRegistry.All)
        {
            if (!(other is NetworkPlayer p) || !p.IsValidRunner || p.IsLocalRunner || !p.relayRunning) continue;
            if (p.hangsOn == me) return NetPace.EveryTime;   // follows this runner a few metres behind
            near = Mathf.Min(near, Vector2.Distance(here, p.RunnerPosition) * PackRunning.MetersPerUnit);
        }
        return NetPace.For2D(near);
    }

    public void SetInitialPosition(Vector3 pos)
    {
        NetPosition = pos;
        transform.position = pos;
        trailRenderer.Clear();
    }




    // ---- Turning ----
    // Running straight on keeps the speed. A turn costs speed at the corner, and the runner then accelerates again
    // (more slowly than usual): a gentle bend (up to 30 degrees) costs nothing, a right angle brings the speed down to
    // 55 %, and turning right round (180 degrees, back the way you came) to a near stop. With the usual speeds that
    // is about 1 s for a right angle and 4 to 5 s for turning back, in race time.
    const float TurnAcceleration = 2f;   // world units per second², while getting back up to speed after a turn
    const float TurnWindowMeters = 20f;  // the direction in and out of a corner is taken over this distance

    private float[] turnFactor;          // per cell of the path: the share of the speed kept there (1 = no turn)
    private bool turnRecovering;
    private Vector3 lastHeading;

    public static float TurnSpeedShare(float degrees)
    {
        if (degrees <= 30f) return 1f;
        if (degrees <= 90f) return Mathf.Lerp(1f, 0.55f, (degrees - 30f) / 60f);
        return Mathf.Lerp(0.55f, 0.05f, (Mathf.Min(degrees, 180f) - 90f) / 90f);
    }

    bool OpenCell(Vector2Int c)
    {
        float[,] grid = pathfindingManager.speedGrid2D;
        return c.y >= 0 && c.x >= 0 && c.y < grid.GetLength(0) && c.x < grid.GetLength(1) && grid[c.y, c.x] > 0.01f;
    }

    // The open cell nearest c (c itself when it is open), within maxRadius cells; (-1, -1) when there is none
    public Vector2Int NearestOpenCell(Vector2Int c, int maxRadius = 60)
    {
        if (pathfindingManager == null || pathfindingManager.speedGrid2D == null) return new Vector2Int(-1, -1);
        float[,] grid = pathfindingManager.speedGrid2D;
        int rows = grid.GetLength(0), cols = grid.GetLength(1);
        c = new Vector2Int(Mathf.Clamp(c.x, 0, cols - 1), Mathf.Clamp(c.y, 0, rows - 1));
        if (grid[c.y, c.x] > 0.01f) return c;
        Vector2Int best = new Vector2Int(-1, -1);
        int bestDistance = int.MaxValue;
        for (int r = 1; r <= maxRadius; r++)
        {
            // A cell on ring r is at least r cells away: nothing further out can beat what is found by then
            if (bestDistance <= r * r) break;
            for (int dy = -r; dy <= r; dy++)
            {
                int y = c.y + dy;
                if (y < 0 || y >= rows) continue;
                int step = (dy == -r || dy == r) ? 1 : 2 * r;   // the top and bottom rows whole, the sides only at the edge
                for (int dx = -r; dx <= r; dx += step)
                {
                    int x = c.x + dx;
                    if (x < 0 || x >= cols || grid[y, x] <= 0.01f) continue;
                    int d = dx * dx + dy * dy;
                    if (d < bestDistance) { bestDistance = d; best = new Vector2Int(x, y); }
                }
            }
        }
        return best;
    }

    // Is every cell on the straight line from a to b open?
    bool StraightLineOpen(Vector2Int a, Vector2Int b)
    {
        int steps = Mathf.Max(Mathf.Abs(b.x - a.x), Mathf.Abs(b.y - a.y));
        for (int s = 1; s <= steps; s++)
        {
            float t = (float)s / steps;
            Vector2Int cell = new Vector2Int(Mathf.RoundToInt(Mathf.Lerp(a.x, b.x, t)), Mathf.RoundToInt(Mathf.Lerp(a.y, b.y, t)));
            if (!OpenCell(cell)) return false;
        }
        return true;
    }

    // ---- The route ran out before the control (2026-11-22) ----
    // Before, the control's cell was simply added to the route, and the runner ran a straight line to it however far it
    // was: over a lake, through houses, at the speed of the one cell it left from (that is why it was slow). A short
    // open gap (the drawn line ending a few cells from the flag) is still run straight; anything else gets a real route.
    bool routeSearchRunning;

    void FinishRouteToControl()
    {
        if (routeSearchRunning) return;
        Vector2Int controlCell = WorldToGridPositionCentered(pathfindingManager.controlPoints[currentKontroll].position);
        Vector2Int end = path[path.Count - 1];
        if (end == controlCell) return;
        if (Mathf.Max(Mathf.Abs(end.x - controlCell.x), Mathf.Abs(end.y - controlCell.y)) <= 3 && StraightLineOpen(end, controlCell))
        {
            path.Add(controlCell);
            return;
        }
        StartCoroutine(RouteToControlRoutine(currentKontroll));
    }

    IEnumerator RouteToControlRoutine(int control)
    {
        routeSearchRunning = true;
        Vector2Int here = WorldToGridPositionCentered(transform.position);
        Vector2Int controlCell = WorldToGridPositionCentered(pathfindingManager.controlPoints[control].position);
        List<Vector2Int> result = null;
        yield return StartCoroutine(CalculatePathAsync(here, controlCell, r => result = r, true));
        routeSearchRunning = false;
        // Punched, finished or given a new route meanwhile
        if (control != currentKontroll || hasFinished || path == null || currentTargetIndex < path.Count) yield break;
        if (result == null || result.Count == 0)
        {
            // No way there over open ground at all (should not happen on a checked course): the old straight line
            Debug.LogWarning("AgentMovement: no route from " + here + " to control " + control + ", running straight to it");
            result = new List<Vector2Int> { here, controlCell };
        }
        else if (result[result.Count - 1] != controlCell && OpenCell(controlCell))
        {
            result.Add(controlCell);
        }
        path = result;
        ComputeTurns();
        currentTargetIndex = 0;
        currentTargetPosition = GridToWorldPosition(path[0]);
        lastGridCell = OpenCell(here) ? here : path[0];
    }

    // The turns along a new path. The direction in and out of each cell is measured over about 20 m, so the zigzag
    // of a grid path is not a turn, and only the sharpest point of each corner slows the runner down.
    private void ComputeTurns()
    {
        turnRecovering = false;
        if (path == null || path.Count == 0 || pathfindingManager == null)
        {
            turnFactor = null;
            return;
        }
        int n = path.Count;
        float cellMeters = pathfindingManager.cellSize / 0.01f;
        int k = Mathf.Max(1, Mathf.RoundToInt(TurnWindowMeters / Mathf.Max(0.5f, cellMeters)));
        float[] angle = new float[n];
        for (int i = 0; i < n; i++)
        {
            Vector2 into = i > 0 ? (Vector2)(path[i] - path[Mathf.Max(0, i - k)]) : (Vector2)lastHeading;
            Vector2 outOf = (Vector2)(path[Mathf.Min(n - 1, i + k)] - path[i]);
            angle[i] = into.sqrMagnitude > 0.0001f && outOf.sqrMagnitude > 0.0001f ? Vector2.Angle(into, outOf) : 0f;
        }
        turnFactor = new float[n];
        for (int i = 0; i < n; i++)
        {
            turnFactor[i] = 1f;
            if (angle[i] <= 30f) continue;
            bool sharpest = true;
            for (int j = Mathf.Max(0, i - k); j <= Mathf.Min(n - 1, i + k) && sharpest; j++)
            {
                // Ties: the first cell of the corner counts
                if (angle[j] > angle[i] || (angle[j] == angle[i] && j < i)) sharpest = false;
            }
            if (sharpest) turnFactor[i] = TurnSpeedShare(angle[i]);
        }
    }

    // Called as the runner reaches a cell of its path
    private void ApplyTurn(int index)
    {
        if (turnFactor == null || index < 0 || index >= turnFactor.Length || turnFactor[index] >= 1f) return;
        currentSpeed *= turnFactor[index];
        turnRecovering = true;
    }

    private string GetDirectionName(Vector2Int from, Vector2Int to)
    {
        int dx = Mathf.Clamp(to.x - from.x, -1, 1);
        int dy = Mathf.Clamp(to.y - from.y, -1, 1);

        if (dx == 0 && dy > 0) return "N";
        if (dx > 0 && dy > 0) return "NE";
        if (dx > 0 && dy == 0) return "E";
        if (dx > 0 && dy < 0) return "SE";
        if (dx == 0 && dy < 0) return "S";
        if (dx < 0 && dy < 0) return "SW";
        if (dx < 0 && dy == 0) return "W";
        if (dx < 0 && dy > 0) return "NW";
        return "N";
    }




    public Vector3 GridToWorldPosition(Vector2Int gridPos)
    {
        if (pathfindingManager == null)
        {
            Debug.LogError("PathfindingManager är null i GridToWorldPosition!");
            return Vector3.zero;
        }
        // A cell of the path a wall cuts into pieces: the runner goes to the piece the path comes to (2026-12-10, strips
        // between walls narrower than a cell, GridSteps). A route made in 2 m cells (FineRoute, forest maps): the
        // runner goes to where the 2 m line crosses each cell.
        if (path != null && path.Count > 0 && (pathfindingManager.HasPieces || Fine != null))
        {
            int i = currentTargetIndex;
            if (i >= 0 && i < path.Count && path[i] == gridPos) return PathSpot(i);
            if (i - 1 >= 0 && i - 1 < path.Count && path[i - 1] == gridPos) return PathSpot(i - 1);
            if (path[0] == gridPos) return PathSpot(0);
        }
        // gridPos.y = rad i, gridPos.x = kolumn j
        return pathfindingManager.GridToWorldPosition(gridPos.y, gridPos.x);
    }

    // Where the runner stands at each cell of its path (worked out again when the path changes)
    // The route's 2 m spots and speeds (FineRoute), looked up once per route
    List<Vector2Int> finePath;
    FineRoute.Route fineRoute;
    FineRoute.Route Fine
    {
        get
        {
            if (!ReferenceEquals(finePath, path)) { finePath = path; fineRoute = FineRoute.Find(path); }
            return fineRoute != null && path != null && fineRoute.spots.Length == path.Count ? fineRoute : null;
        }
    }

    List<Vector2Int> spotsPath;
    int spotsCount;
    Vector2Int spotsFirst, spotsLast;
    List<Vector3> pathSpots;

    Vector3 PathSpot(int index)
    {
        if (!ReferenceEquals(spotsPath, path) || spotsCount != path.Count || pathSpots == null ||
            spotsFirst != path[0] || spotsLast != path[path.Count - 1])
        {
            pathSpots = pathfindingManager.SpotsAlong(path);
            spotsPath = path;
            spotsCount = path.Count;
            spotsFirst = path[0];
            spotsLast = path[path.Count - 1];
        }
        return pathSpots[index];
    }

    public Vector2Int WorldToGridPosition(Vector3 worldPos)
    {
        int j = Mathf.Clamp((int)(worldPos.x / pathfindingManager.cellSize),
                            0, pathfindingManager.speedGrid2D.GetLength(1) - 1); // kolumn
        int i = Mathf.Clamp((int)(worldPos.y / pathfindingManager.cellSize),
                            0, pathfindingManager.speedGrid2D.GetLength(0) - 1); // rad
        return new Vector2Int(j, i); // x=kolumn, y=rad
    }
    public Vector2Int WorldToGridPositionCentered(Vector3 worldPos)
    {
        if (pathfindingManager.speedGrid2D == null)
        {
            Debug.Log("speedGrid  är null");
            return Vector2Int.zero;
        }
        int rows = pathfindingManager.speedGrid2D.GetLength(0);
        int cols = pathfindingManager.speedGrid2D.GetLength(1);

        float totalWidth = cols * pathfindingManager.cellSize;
        float totalHeight = rows * pathfindingManager.cellSize;

        // Invertera centrerings-offseten (+ half extents), sen dela med cellSize
        int j = Mathf.FloorToInt((worldPos.x + totalWidth / 2f) / pathfindingManager.cellSize); // kolumn
        int i = Mathf.FloorToInt((worldPos.y + totalHeight / 2f) / pathfindingManager.cellSize); // rad

        j = Mathf.Clamp(j, 0, cols - 1);
        i = Mathf.Clamp(i, 0, rows - 1);
        return new Vector2Int(j, i); // x=kolumn=j, y=rad=i
    }


    public void startView()
    {
        if (!Object.HasInputAuthority)
        {
            return;
        }
        Debug.Log("pathfindingManager " + pathfindingManager);
        if(pathfindingManager == null)
        {
            pathfindingManager = FindObjectOfType<PathfindingManager>();
        }
        if (pathfindingManager == null || pathfindingManager.speedGrid2D == null || pathfindingManager.controlPoints == null || pathfindingManager.controlPoints.Count < 2) return;
        Debug.Log("controlPoints " + pathfindingManager.controlPoints[0].position + " " + pathfindingManager.controlPoints[1].position);
        CamController.FocusOnSegment(WorldToGridPositionCentered(pathfindingManager.controlPoints[0].position), WorldToGridPositionCentered(pathfindingManager.controlPoints[1].position));
        Debug.Log("startView has been done");
    }

    private IEnumerator CalculatePathAsync(Vector2Int start, Vector2Int goal, Action<List<Vector2Int>> onPathReady, bool shouldStartBeTherePlayerIs)
    {
        if (shouldStartBeTherePlayerIs)
        {
            start = WorldToGridPositionCentered(transform.position);
        }
        // A search from or to ground nobody can run on (in a lake, on its black shore line) finds nothing: every
        // neighbour is closed. The runner then walked a straight line to the control, slowly, right over the lake
        // (2026-11-22). Search from and to the nearest open cells instead.
        Vector2Int openStart = NearestOpenCell(start);
        Vector2Int openGoal = NearestOpenCell(goal);
        if (openStart.x >= 0) start = openStart;
        if (openGoal.x >= 0) goal = openGoal;
        List<Vector2Int> result = null;
        bool done = false;

        // Kör A* i en bakgrundstråd
        System.Threading.Tasks.Task.Run(() =>
        {
            try
            {
                var astar = new AStarPathfinder(pathfindingManager.speedGrid2D, pathfindingManager.slopeFactors, true);
                result = astar.FindPath(start, goal);
            }
            catch (Exception e)
            {
                Debug.LogError("A* misslyckades: " + e);
            }
            finally
            {
                // Måste alltid sättas, annars väntar coroutinen (och agenten) för alltid
                done = true;
            }
        });

        // Vänta tills klar
        while (!done)
            yield return null;

        onPathReady?.Invoke(result);
    }

    public void RemoveLine()
    {
        if (!Object.HasInputAuthority)
        {
            Debug.Log("Har inte inputAthuority");
            return;
        }
        Debug.Log("HAr inputAthority så remove line");
        manualPathDrawer.RemoveLastPoints();
    }

    // The card's physics (forest) and sprint speed (hard ground, below 0 = none), for RunnerRules.SurfaceFactor
    float cardPhysics;
    // The card itself, for running as it in 3D (RunSession)
    public CardData Card { get; private set; }
    float cardSprintSpeed = CardData.NoValue;

    // The runner's physics, sprint speed (-1 = none) and technique, for the leaderboard (0 before a runner is set)
    public Vector3Int RunnerStats => string.IsNullOrEmpty(runnerName) ? Vector3Int.zero
        : new Vector3Int(Mathf.RoundToInt(cardPhysics), cardSprintSpeed >= 0f ? Mathf.RoundToInt(cardSprintSpeed) : -1,
            Mathf.RoundToInt(100f - runnerStatTec * 100f));

    public void SetRunner(CardDisplay card)
    {
        Card = card.CardData;
        Debug.Log("SetRunner starts");
        cardPhysics = card.CardData != null ? card.CardData.physics : card.speed;
        cardSprintSpeed = card.CardData != null ? card.CardData.sprintSpeed : card.sprintSpeed;
        // Women run with RunnerRules.WomenSpeedFactor of their card speed (the cards' speed is measured within each class)
        float raceSpeed = card.CardData != null ? RunnerRules.RaceSpeed(card.CardData) : card.man ? card.speed : card.speed * RunnerRules.WomenSpeedFactor;
        baseSpeed = unscaledBaseSpeed * raceSpeed / 100;
        runnerStatTec = card.technique;
        runnerName = card.runnerName;

        // The results table after the race shows who ran
        NetworkPlayer np = GetComponent<NetworkPlayer>();
        if (np != null && np.Object != null && np.Object.HasStateAuthority)
        {
            np.relayRunnerName = runnerName ?? "";
        }

        runnerStatTec = (100 - runnerStatTec) / 100;
        originalBaseSpeed = baseSpeed;
    }
    // The runner for a relay leg
    public void SetRunner(CardData card)
    {
        Card = card;
        cardPhysics = card.physics;
        cardSprintSpeed = card.sprintSpeed;
        baseSpeed = unscaledBaseSpeed * RunnerRules.RaceSpeed(card) / 100;
        runnerName = card.RunnerName;
        runnerStatTec = (100 - card.technique) / 100;
        originalBaseSpeed = baseSpeed;
    }

    // Reached the last control: stop the clock and show the finish
    public void FinishRace()
    {
        if (Object.HasStateAuthority)
        {
            clock.PlayMultiPlayerEndScreen();
        }
        hasFinished = true;
        clock.ChangeClockRunning();
        clock.setEndTimeText();
    }

    // Relays: runs the drawn line of stretch s (from point s to point s + 1)
    public void FollowOwnSegment(int segment)
    {
        if (segment < 0 || segment >= relaySegments.Count || relaySegments[segment] == null || relaySegments[segment].Count == 0)
        {
            // Nothing drawn for it: find the way on our own
            FindControlAlone();
            return;
        }
        path = new List<Vector2Int>(relaySegments[segment]);
        ComputeTurns();   // this stretch's own corners (they used to stay those of the leg's first stretch)
        currentTargetIndex = 0;
        ApplyTurn(0);     // the turn at the control, from the way the runner came in
        currentTargetPosition = GridToWorldPosition(path[0]);
        lastGridCell = path[0];
        if (forestMistakes != null) forestMistakes.StartLeg();   // each control has its own mistakes, as in individual races
    }

    // Hanging on to a runner: the path follows the leader, whose pace decides, so no corners of an older path count
    public void FollowLeaderPath(List<Vector2Int> cells)
    {
        path = cells;
        turnFactor = null;
        turnRecovering = false;
        currentTargetIndex = cells.Count > 1 ? 1 : 0;
    }

    // After letting go of a runner: find the control we are heading for with A*, then go on with our own line
    public void FindControlAlone()
    {
        if (findingControl) return;
        StartCoroutine(FindControlAloneRoutine());
    }

    bool findingControl;
    int hangControl = -1;          // the control the closest distance below is for
    float hangClosest = float.MaxValue;   // how close to it the runner has come while hanging on

    IEnumerator FindControlAloneRoutine()
    {
        findingControl = true;
        int control = currentKontroll;
        Vector2Int controlCell = WorldToGridPositionCentered(pathfindingManager.controlPoints[currentKontroll].position);
        List<Vector2Int> newPath = null;
        yield return StartCoroutine(CalculatePathAsync(WorldToGridPositionCentered(transform.position), controlCell, result => newPath = result, true));
        findingControl = false;
        if (packRunning != null && packRunning.IsHanging)
        {
            yield break; // started hanging on to someone else meanwhile
        }
        // Punched it (and went on along the own line) or finished while the way there was worked out: the runner used
        // to turn back to the control it had just taken
        if (control != currentKontroll || hasFinished) yield break;
        if (newPath == null || newPath.Count == 0)
        {
            Debug.LogWarning("AgentMovement: no route to control " + currentKontroll + " after letting go, running straight to it");
            newPath = new List<Vector2Int> { WorldToGridPositionCentered(transform.position), controlCell };
        }
        path = newPath;
        ComputeTurns();
        currentTargetIndex = 0;
        currentTargetPosition = GridToWorldPosition(path[0]);
        lastGridCell = path[0];
    }

    // Puts the runner on the start of a new relay leg, ready to draw
    public void ResetForRelayLeg(Vector3 startPosition)
    {
        StopAllCoroutines();
        findingControl = false;
        routeSearchRunning = false;
        isWaiting = false;
        relayHold = false;
        hasFinished = false;
        canRunNextSegment = false;
        WaitingForAllPlayersToDraw = false;
        WaitingForAllPlayersToReachKontroll = false;
        currentKontroll = 1;
        currentTargetIndex = 0;
        currentSpeed = 0f;
        lastHeading = Vector3.zero;
        relaySegments = new List<List<Vector2Int>>();
        path = new List<Vector2Int>();
        isInitialized = false;
        baseSpeed = originalBaseSpeed;
        SetInitialPosition(startPosition);
        lastGridCell = WorldToGridPositionCentered(startPosition);
    }
}
