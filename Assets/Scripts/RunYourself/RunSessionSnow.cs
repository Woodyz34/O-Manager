using System.Collections.Generic;
using UnityEngine;

// Snow (2026-12-17, Anders): run it yourself in a snowy winter (ExtraMode.Snow, chosen on the 3D tile of the game mode
// popup). Light snowfall round the runner, the ground white (TvVertexLit _Snow, with glints in the sun and the headlamps),
// footprints where the runners have run, and snowballs:
//  - press the Snowball key (F): the runner slows to a walk by itself, bends down, packs a ball and stands up with it in
//    the hand (under a second); then F or the left mouse button throws it where the cross in the middle points (the ball
//    keeps the runner's own speed too). The map stays down while a ball is in the hand;
//  - a hit (mass start: the others are in the same forest) makes the runner hit run at half speed for 5 s, with a
//    mumble; the thrower hears the thump and tick of the hit;
//  - a new snowball can be made as soon as the last one has left the hand, never before.
// Online: NetworkPlayer.run3dBall* (each throw, drawn by everyone) and run3dHit* (who was hit; the thrower decides).
public partial class RunSession
{
    bool snowReady;
    GameObject snowRoot;
    ParticleSystem snowfall;
    Material flakeMaterial, snowThingMaterial, printMaterial;
    float printView;
    Texture2D flakeTexture;
    Mesh ballMesh, armMesh, printMesh;

    // ---- Footprints: one mesh, the newest MaxPrints prints, the oldest overwritten ----
    const int MaxPrints = 2400;
    // A shoe sole (2026-12-17, Anders: real footprints, not boxes): heel, the narrow waist on the inner side, the wide
    // ball and the round toe. (along, across) for a right foot, along -1 heel .. 1 toe, across + the outer side; the
    // left foot is the mirror image. Drawn as a fan from the middle (vertex 0).
    static readonly Vector2[] Sole =
    {
        new Vector2(-1f, 0f), new Vector2(-0.93f, 0.5f), new Vector2(-0.72f, 0.72f), new Vector2(-0.36f, 0.62f),
        new Vector2(0.08f, 0.78f), new Vector2(0.52f, 0.84f), new Vector2(0.84f, 0.6f), new Vector2(1f, 0.12f),
        new Vector2(0.93f, -0.38f), new Vector2(0.62f, -0.86f), new Vector2(0.16f, -0.78f), new Vector2(-0.3f, -0.42f),
        new Vector2(-0.7f, -0.66f), new Vector2(-0.93f, -0.48f),
    };
    const int PrintVerts = 15;   // the middle + the 14 edge points of Sole
    const float SoleHalfLength = 0.15f, SoleHalfWidth = 0.055f;
    const float PrintStride = 0.75f;
    Vector3[] printV;
    int printNext;
    bool printDirty;
    float printFlush;
    class PrintTrail { public Vector2 last; public bool placed, left; }
    readonly PrintTrail ownTrail = new PrintTrail();
    readonly Dictionary<NetworkPlayer, PrintTrail> trails = new Dictionary<NetworkPlayer, PrintTrail>();

    // ---- Snowballs ----
    enum BallStep { None, Slowing, Bending, Packing, Rising, Holding, Throwing }
    BallStep ballStep;
    float ballTimer, slowFor;
    bool released;
    GameObject arm, handBall;
    float armWarm = 0.8f;
    class Flying { public Vector3 p, v; public GameObject go; public bool mine; public float age; }
    readonly List<Flying> flying = new List<Flying>();
    readonly Dictionary<NetworkPlayer, int> seenBall = new Dictionary<NetworkPlayer, int>();
    readonly Dictionary<NetworkPlayer, int> seenHit = new Dictionary<NetworkPlayer, int>();

    // Down and up quickly (2026-12-17, Anders: "ner en upp"); the throw a quick wind-up and the ball out of the hand
    // as the arm comes forward
    const float BendTime = 0.22f, PackTime = 0.38f, RiseTime = 0.22f, WindUp = 0.11f, ReleaseAt = 0.2f, ThrowTime = 0.32f;
    // real-life m/s: making a snowball, the runner eases down to a jog and scoops it up on the move (2026-12-17, Anders:
    // no full stop)
    const float MakeSpeed = 2.7f;
    const float BallSpeed = 21f, Gravity = 9.8f, HitReach = 0.55f;

    void SnowTick(float dt, bool running)
    {
        if (player == null || world == null) return;
        if (!snowReady) SnowStart();
        Snowfall();
        Footprints(dt);
        Snowballs(dt, running);
        Balls(dt);
        IceTick(dt, running);
    }

    void SnowStart()
    {
        snowReady = true;
        snowRoot = new GameObject("Snow");
        // The flakes: small soft dots, falling slowly and drifting, round the camera
        flakeTexture = new Texture2D(16, 16, TextureFormat.RGBA32, false) { name = "Snowflake", wrapMode = TextureWrapMode.Clamp };
        var px = new Color32[256];
        for (int j = 0; j < 16; j++)
            for (int i = 0; i < 16; i++)
            {
                float dx = (i - 7.5f) / 7.5f, dy = (j - 7.5f) / 7.5f, soft = Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy));
                px[j * 16 + i] = new Color32(255, 255, 255, (byte)(255 * soft * soft));
            }
        flakeTexture.SetPixels32(px);
        flakeTexture.Apply();
        flakeMaterial = new Material(Shader.Find("Sprites/Default")) { mainTexture = flakeTexture };

        var go = new GameObject("Snowfall");
        go.transform.SetParent(snowRoot.transform, false);
        snowfall = go.AddComponent<ParticleSystem>();
        snowfall.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = snowfall.main;
        main.loop = true;
        main.prewarm = true;
        main.duration = 5f;
        main.startLifetime = 9f;
        main.startSpeed = 0f;
        main.startSize = new ParticleSystem.MinMaxCurve(0.025f, 0.055f);
        main.maxParticles = 2600;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.startColor = ExtraModes.Night ? new Color(0.5f, 0.53f, 0.6f, 0.85f) : new Color(1f, 1f, 1f, 0.9f);
        var emission = snowfall.emission;
        emission.rateOverTime = 270f;
        var shape = snowfall.shape;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.scale = new Vector3(38f, 1f, 38f);
        var velocity = snowfall.velocityOverLifetime;
        velocity.enabled = true;
        velocity.space = ParticleSystemSimulationSpace.World;
        velocity.x = new ParticleSystem.MinMaxCurve(-0.25f, 0.25f);
        velocity.y = new ParticleSystem.MinMaxCurve(-1.1f, -0.7f);
        velocity.z = new ParticleSystem.MinMaxCurve(-0.25f, 0.25f);
        var noise = snowfall.noise;
        noise.enabled = true;
        noise.strength = 0.35f;
        noise.frequency = 0.4f;
        var renderer = go.GetComponent<ParticleSystemRenderer>();
        renderer.material = flakeMaterial;
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        snowfall.Play();

        // The arm, the snowball and the prints: the world's own lit material (vertex colours, fog, night)
        snowThingMaterial = TvWorldView.NewObjectMaterial(0.3f);
        snowThingMaterial.SetFloat("_DayAlways", 1f);   // the own arm is seen, as the hand holding the map
        printMaterial = TvWorldView.NewMaterial(Color.white);
        printView = 0f;

        ballMesh = Sphere("Snowball", new Vector3(0.065f, 0.065f, 0.065f), Vector3.zero, new Color32(238, 242, 248, 255), null);
        // The arm from the shoulder (0) along +z, as the others see the runner's arm (2026-12-18, Anders: the same hand
        // as in a mass start): the suit's sleeve and cuff, a bare hand round the ball (RunSessionIce.OwnArmMesh)
        armMesh = OwnArmMesh(false);
        arm = new GameObject("Snow arm", typeof(MeshFilter), typeof(MeshRenderer));
        arm.GetComponent<MeshFilter>().sharedMesh = armMesh;
        SetupRenderer(arm.GetComponent<MeshRenderer>());
        arm.transform.SetParent(player.cam.transform, false);
        handBall = new GameObject("Snowball in hand", typeof(MeshFilter), typeof(MeshRenderer));
        handBall.GetComponent<MeshFilter>().sharedMesh = ballMesh;
        SetupRenderer(handBall.GetComponent<MeshRenderer>());
        handBall.transform.SetParent(arm.transform, false);
        handBall.transform.localPosition = new Vector3(0f, 0.02f, ArmLength + 0.05f);
        arm.SetActive(false);
        MakeAim();

        // Footprints
        printV = new Vector3[MaxPrints * PrintVerts];
        var colors = new Color32[MaxPrints * PrintVerts];
        var normals = new Vector3[MaxPrints * PrintVerts];
        int edge = PrintVerts - 1;
        var tris = new int[MaxPrints * edge * 3];
        Vector3 away = new Vector3(0f, -100000f, 0f);
        for (int i = 0; i < MaxPrints; i++)
        {
            for (int k = 0; k < PrintVerts; k++)
            {
                printV[i * PrintVerts + k] = away;
                normals[i * PrintVerts + k] = Vector3.up;
                // The middle of the sole pressed a little deeper: darker
                colors[i * PrintVerts + k] = k == 0 ? new Color32(132, 144, 172, 255) : new Color32(156, 166, 190, 255);
            }
            // A fan from the middle round the sole's edge
            for (int k = 0; k < edge; k++)
            {
                int t = (i * edge + k) * 3, b = i * PrintVerts;
                tris[t] = b; tris[t + 1] = b + 1 + (k + 1) % edge; tris[t + 2] = b + 1 + k;
            }
        }
        printMesh = new Mesh { name = "Footprints" };
        printMesh.vertices = printV;
        printMesh.normals = normals;
        printMesh.colors32 = colors;
        printMesh.triangles = tris;
        printMesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1e6f);
        printMesh.MarkDynamic();
        var prints = new GameObject("Footprints", typeof(MeshFilter), typeof(MeshRenderer));
        prints.transform.SetParent(snowRoot.transform, false);
        prints.GetComponent<MeshFilter>().sharedMesh = printMesh;
        MeshRenderer pr = prints.GetComponent<MeshRenderer>();
        pr.sharedMaterial = printMaterial;
        pr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
    }

    const float ArmLength = OwnArmLength;

    // A small round body (radii r, at c) with its own colour, added to the corners of 'with' if given
    static Mesh Sphere(string name, Vector3 r, Vector3 c, Color32 colour, Mesh with)
    {
        var v = new List<Vector3>(); var n = new List<Vector3>(); var col = new List<Color32>(); var t = new List<int>();
        if (with != null)
        {
            v.AddRange(with.vertices); n.AddRange(with.normals);
            Color32[] wc = with.colors32;
            if (wc != null && wc.Length == with.vertexCount) col.AddRange(wc); else for (int i = 0; i < with.vertexCount; i++) col.Add(new Color32(43, 63, 107, 255));
            t.AddRange(with.triangles);
        }
        int first = v.Count;
        const int Rings = 7, Around = 10;
        for (int j = 0; j <= Rings; j++)
        {
            float phi = Mathf.PI * j / Rings;
            for (int i = 0; i <= Around; i++)
            {
                float th = 2f * Mathf.PI * i / Around;
                Vector3 u = new Vector3(Mathf.Sin(phi) * Mathf.Cos(th), Mathf.Cos(phi), Mathf.Sin(phi) * Mathf.Sin(th));
                v.Add(c + Vector3.Scale(u, r));
                n.Add(u);
                col.Add(colour);
            }
        }
        for (int j = 0; j < Rings; j++)
            for (int i = 0; i < Around; i++)
            {
                int a = first + j * (Around + 1) + i, b = a + Around + 1;
                t.Add(a); t.Add(a + 1); t.Add(b);
                t.Add(a + 1); t.Add(b + 1); t.Add(b);
            }
        var m = new Mesh { name = name };
        m.SetVertices(v); m.SetNormals(n); m.SetColors(col); m.SetTriangles(t, 0);
        m.RecalculateBounds();
        return m;
    }

    void SetupRenderer(MeshRenderer r)
    {
        r.sharedMaterial = snowThingMaterial;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
    }

    void SnowStop()
    {
        foreach (Flying f in flying) if (f.go != null) Destroy(f.go);
        flying.Clear();
        if (arm != null) Destroy(arm);
        IceStop();
        if (snowRoot != null) Destroy(snowRoot);
        foreach (Object o in new Object[] { flakeMaterial, snowThingMaterial, printMaterial, flakeTexture, ballMesh, armMesh, printMesh })
            if (o != null) Destroy(o);
        snowReady = false;
    }

    // ---- The snowfall follows the camera ----
    void Snowfall()
    {
        // (the view distance can be changed during the race)
        if (printMaterial != null && world != null && printView != world.ViewDistance)
        {
            printView = world.ViewDistance;
            printMaterial.SetFloat("_FogStart", printView * 0.3f);
            printMaterial.SetFloat("_FogEnd", printView * 0.96f);
        }
        if (snowfall == null) return;
        Transform eye = player.cam.transform;
        snowfall.transform.position = eye.position + Vector3.up * 7.5f + new Vector3(eye.forward.x, 0f, eye.forward.z) * 6f;
    }

    // ---- Footprints: the own runner's, and in a mass start the others' ----
    void Footprints(float dt)
    {
        if (!player.Airborne && !player.Fallen) Step(ownTrail, new Vector2((float)player.e, (float)player.n));
        if (Mass)
            foreach (Remote r in remotes.Values)
            {
                if (r.player == null || !r.placed || (r.player.run3dFlags & FlagAir) != 0) continue;
                if (!trails.TryGetValue(r.player, out PrintTrail t)) trails[r.player] = t = new PrintTrail();
                Step(t, r.shown);
            }
        printFlush -= dt;
        if (printDirty && printFlush <= 0f)
        {
            printFlush = 0.25f;
            printDirty = false;
            printMesh.vertices = printV;
        }
    }

    void Step(PrintTrail t, Vector2 at)
    {
        if (!t.placed) { t.last = at; t.placed = true; return; }
        Vector2 d = at - t.last;
        float len = d.magnitude;
        if (len > 30f) { t.last = at; return; }   // a jump (a new start, a teleport): no prints between
        if (len < PrintStride) return;
        Vector2 dir = d / len, side = new Vector2(dir.y, -dir.x);
        t.left = !t.left;
        Vector2 foot = at + side * (t.left ? -0.12f : 0.12f);
        float y = world.GroundY(foot.x, foot.y) + 0.03f;
        Vector3 c = world.ToScene(foot.x, foot.y, y);
        Vector3 f = new Vector3(dir.x, 0f, dir.y) * SoleHalfLength, s = new Vector3(side.x, 0f, side.y) * SoleHalfWidth;
        int i = printNext * PrintVerts, n = Sole.Length;
        printV[i] = c;
        for (int k = 0; k < n; k++)
        {
            // The left foot: mirrored, and the edge walked the other way round so the sole still faces up
            Vector2 p = t.left ? Sole[(n - k) % n] : Sole[k];
            float across = t.left ? -p.y : p.y;
            printV[i + 1 + k] = c + f * p.x + s * across;
        }
        printNext = (printNext + 1) % MaxPrints;
        printDirty = true;
        t.last = at;
    }

    // ---- Making and throwing a snowball ----
    void Snowballs(float dt, bool running)
    {
        // Hit: half speed for a while
        if (slowFor > 0f) slowFor -= dt;
        player.slowFactor = slowFor > 0f ? 0.5f : 1f;

        bool make = running && KeyBinds.Down(KeyBinds.Act.Snowball);
        // Thrown with its own key (the left mouse button at first; 2026-12-18, Anders: make and throw as two keys). On the
        // map's key too, the map stays down with a ball in the hand; on a key of its own, the map may go up meanwhile.
        bool throwShared = KeyBinds.SameKey(KeyBinds.Act.SnowballThrow, KeyBinds.Act.MapUpDown);
        bool throwKey = running && KeyBinds.Down(KeyBinds.Act.SnowballThrow);
        bool free = ballStep == BallStep.None || (ballStep == BallStep.Throwing && released);
        if (free && make)
        {
            if (player.Airborne || player.Fallen || player.held) { }
            else
            {
                if (player.mapUp) handMap.SetUp(false);
                ballStep = BallStep.Bending;
                ballTimer = 0f;
                released = false;
            }
        }
        else if (ballStep == BallStep.Holding && throwKey)
        {
            ballStep = BallStep.Throwing;
            ballTimer = 0f;
            released = false;
        }
        // Fallen while making it: the ball is lost
        if (player.Fallen && ballStep != BallStep.None && ballStep != BallStep.Holding && !(ballStep == BallStep.Throwing && released))
            ballStep = BallStep.None;
        if (!running && ballStep != BallStep.None && ballStep != BallStep.Holding) ballStep = BallStep.None;
        // Slowing down to bend: the runner eases to a walk by itself
        player.speedCap = ballStep == BallStep.Slowing || ballStep == BallStep.Bending || ballStep == BallStep.Packing || ballStep == BallStep.Rising
            ? MakeSpeed : float.MaxValue;
        handMap.blockUp = ballStep != BallStep.None && !(ballStep == BallStep.Throwing && released)
            && (throwShared || ballStep != BallStep.Holding);

        ballTimer += dt;
        float crouch = 0f;
        // The hand: where it is in front of the eyes (camera space), on the side away from the map
        float side = RunSettings.RightHand ? -1f : 1f;
        Vector3 rest = new Vector3(0.24f * side, -0.3f, 0.5f);
        Vector3 hand = rest;
        bool ballShown = true;
        switch (ballStep)
        {
            case BallStep.Slowing:
                ballShown = false;
                hand = new Vector3(0.3f * side, -0.55f, 0.2f);
                if (player.speed <= MakeSpeed) { ballStep = BallStep.Bending; ballTimer = 0f; }
                break;
            case BallStep.Bending:
                crouch = ballTimer / BendTime;
                hand = Vector3.Lerp(new Vector3(0.3f * side, -0.55f, 0.2f), new Vector3(0.14f * side, -0.6f, 0.42f), crouch);
                ballShown = false;
                if (ballTimer >= BendTime) { ballStep = BallStep.Packing; ballTimer = 0f; sounds.SnowPack(); }
                break;
            case BallStep.Packing:
                crouch = 1f;
                // Round and round, pressing the snow together; the ball grows
                float turn = ballTimer * 22f;
                hand = new Vector3((0.12f + Mathf.Sin(turn) * 0.04f) * side, -0.6f + Mathf.Cos(turn) * 0.03f, 0.42f);
                handBall.transform.localScale = Vector3.one * Mathf.Lerp(0.3f, 1f, ballTimer / PackTime);
                if (ballTimer >= PackTime) { ballStep = BallStep.Rising; ballTimer = 0f; }
                break;
            case BallStep.Rising:
                crouch = 1f - ballTimer / RiseTime;
                handBall.transform.localScale = Vector3.one;
                hand = Vector3.Lerp(new Vector3(0.14f * side, -0.6f, 0.42f), rest, ballTimer / RiseTime);
                if (ballTimer >= RiseTime) { ballStep = BallStep.Holding; ballTimer = 0f; }
                break;
            case BallStep.Holding:
                hand = new Vector3(0.24f * side, -0.3f + Mathf.Sin(Time.time * 6f) * 0.006f, 0.5f);
                break;
            case BallStep.Throwing:
            {
                // A quick wind-up back and up, then the arm comes forward and the ball leaves the hand on the way, where
                // the hand is (2026-12-17, Anders: the ball left before the hand threw)
                Vector3 back = new Vector3(0.34f * side, 0.05f, 0.1f), forward = new Vector3(0.1f * side, -0.12f, 0.8f);
                if (ballTimer < WindUp) hand = Vector3.Lerp(rest, back, Mathf.SmoothStep(0f, 1f, ballTimer / WindUp));
                else hand = Vector3.Lerp(back, forward, Mathf.SmoothStep(0f, 1f, (ballTimer - WindUp) / (ThrowTime - WindUp)));
                if (!released && ballTimer >= ReleaseAt)
                {
                    released = true;
                    Throw(player.cam.transform.TransformPoint(hand + new Vector3(0f, 0.02f, 0.05f)));
                }
                ballShown = !released;
                if (ballTimer >= ThrowTime) ballStep = BallStep.None;
                break;
            }
        }
        player.crouch = Mathf.Clamp01(crouch);
        bool armOn = ballStep != BallStep.None && ballStep != BallStep.Slowing;
        // Drawn once, tiny, in the first moments of the race (2026-12-18, Anders: the arm was blue the first throw: the
        // Editor shows a stand-in until its shader is ready, and that is only started when something is drawn with it)
        bool warming = !armOn && armWarm > 0f;
        if (armWarm > 0f) armWarm -= dt;
        if (arm.activeSelf != (armOn || warming)) arm.SetActive(armOn || warming);
        if (warming)
        {
            arm.transform.localPosition = new Vector3(0f, 0f, 0.6f);
            arm.transform.localScale = Vector3.one * 0.002f;
            handBall.SetActive(true);
        }
        if (armOn)
        {
            Vector3 shoulder = new Vector3(0.3f * side, -0.42f, -0.05f), along = hand - shoulder;
            arm.transform.localPosition = shoulder;
            arm.transform.localRotation = Quaternion.LookRotation(along.normalized, Vector3.up);
            arm.transform.localScale = new Vector3(1f, 1f, along.magnitude / ArmLength);
            handBall.SetActive(ballShown);
        }
        // The cross to aim with, while a ball is in the hand
        if (aim != null)
        {
            bool aimOn = ballStep == BallStep.Holding || (ballStep == BallStep.Throwing && !released);
            if (aim.activeSelf != aimOn)
            {
                aim.SetActive(aimOn);
                if (aimOn) aim.transform.SetAsLastSibling();   // over the rest of the race view
                Debug.Log("[Snow] Aim cross " + (aimOn ? "shown" : "hidden"));
            }
        }
    }

    GameObject aim;

    // A cross in the middle of the screen, where the ball goes (a little over it far off: it falls on the way).
    // 2026-12-18, Anders: he never saw the first one (a small white cross on a canvas of its own). Now it is on the race
    // view's own canvas (the clock's, which shows); white with a dark edge
    void MakeAim()
    {
        aim = new GameObject("Snowball aim", typeof(RectTransform));
        if (hud != null)
        {
            aim.transform.SetParent(hud.transform, false);
        }
        else
        {
            aim.transform.SetParent(snowRoot.transform, false);
            Canvas own = aim.AddComponent<Canvas>();
            own.renderMode = RenderMode.ScreenSpaceOverlay;
            own.sortingOrder = 100;
        }
        var root = (RectTransform)aim.transform;
        root.anchorMin = Vector2.zero;
        root.anchorMax = Vector2.one;
        root.offsetMin = root.offsetMax = Vector2.zero;
        void Bar(float x, float y, float w, float h, Color colour)
        {
            var go = new GameObject("Bar", typeof(RectTransform), typeof(CanvasRenderer), typeof(UnityEngine.UI.Image));
            go.transform.SetParent(aim.transform, false);
            var r = (RectTransform)go.transform;
            r.anchorMin = r.anchorMax = new Vector2(0.5f, 0.5f);
            r.sizeDelta = new Vector2(w, h);
            r.anchoredPosition = new Vector2(x, y);
            var img = go.GetComponent<UnityEngine.UI.Image>();
            img.color = colour;
            img.raycastTarget = false;
        }
        // (2026-12-18, Anders: seen now, but too big; white, as in most games)
        Color dark = new Color(0f, 0f, 0f, 0.6f), white = new Color(1f, 1f, 1f, 0.95f);
        foreach (var (x, y, w, h) in new[] { (-14f, 0f, 14f, 4f), (14f, 0f, 14f, 4f), (0f, -14f, 4f, 14f), (0f, 14f, 4f, 14f) })
        {
            Bar(x, y, w + 3f, h + 3f, dark);
            Bar(x, y, w, h, white);
        }
        Bar(0f, 0f, 6f, 6f, dark);
        Bar(0f, 0f, 3f, 3f, white);
        aim.SetActive(false);
    }

    void Throw(Vector3 from)
    {
        Transform eye = player.cam.transform;
        // Thrown where the cross points, and with the runner's own speed too (2026-12-17, Anders)
        Vector3 v = eye.forward * BallSpeed + Vector3.up * 2.5f + player.Velocity;
        sounds.SnowThrow();
        flying.Add(NewBall(from, v, true));
        NetworkPlayer local = NetworkPlayer.Local;
        if (local != null && local.Object != null && local.Object.HasStateAuthority)
        {
            local.run3dBallFrom = MapOf(from);
            local.run3dBallSpeed = v;
            local.run3dBall = local.run3dBall + 1;
        }
    }

    // A scene point as map metres east, north and the height (as world.GroundY gives it), for the others
    Vector3 MapOf(Vector3 scene)
    {
        Vector3 d = scene - RunWorld.Origin;
        return new Vector3((float)(world.anchorE + d.x), (float)(world.anchorN + d.z), d.y);
    }

    Flying NewBall(Vector3 at, Vector3 v, bool mine)
    {
        var go = new GameObject("Snowball", typeof(MeshFilter), typeof(MeshRenderer));
        go.transform.SetParent(snowRoot.transform, false);
        go.GetComponent<MeshFilter>().sharedMesh = ballMesh;
        SetupRenderer(go.GetComponent<MeshRenderer>());
        go.transform.position = at;
        return new Flying { p = at, v = v, go = go, mine = mine };
    }

    // ---- The balls in the air, the others' throws and hits ----
    void Balls(float dt)
    {
        NetworkPlayer local = NetworkPlayer.Local;
        int me = local != null && local.Object != null && local.Object.IsValid ? local.Object.StateAuthority.PlayerId : -1;
        foreach (Remote r in remotes.Values)
        {
            NetworkPlayer p = r.player;
            if (p == null || p.Object == null || !p.Object.IsValid) continue;
            // A throw: drawn here too (in a mass start, where the thrower is in this forest)
            int ball = p.run3dBall;
            if (!seenBall.TryGetValue(p, out int lastBall)) seenBall[p] = lastBall = ball;
            if (ball != lastBall)
            {
                seenBall[p] = ball;
                r.throwT = 0f;
                if (Mass)
                {
                    Vector3 from = p.run3dBallFrom;
                    flying.Add(NewBall(world.ToScene(from.x, from.y, from.z), p.run3dBallSpeed, false));
                }
            }
            // A hit: this runner, or someone near
            int hit = p.run3dHit;
            if (!seenHit.TryGetValue(p, out int lastHit)) seenHit[p] = lastHit = hit;
            if (hit != lastHit)
            {
                seenHit[p] = hit;
                if (p.run3dHitWho == me && me >= 0) HitByBall();
            }
        }

        for (int i = flying.Count - 1; i >= 0; i--)
        {
            Flying f = flying[i];
            f.age += dt;
            Vector3 a = f.p;
            f.v += Vector3.down * Gravity * dt;
            f.p += f.v * dt;
            bool gone = f.age > 4f;
            Vector3 m = MapOf(f.p);
            float ground = world.GroundY(m.x, m.y);
            if (m.z <= ground) gone = true;
            if (!gone && f.mine && Mass) gone = HitSomeone(a, f.p);
            if (!gone && f.mine && world.People != null && world.People.HitBy(a, f.p, out Vector3 at, out bool child, out bool man, out int voice))
            {
                // One of the town's people (2026-12-18, Anders): "aj!", and then cross
                gone = true;
                if (world.People.Booing == null) world.People.Booing = sounds.Boo;
                sounds.SnowHit(1f);
                sounds.Ouch(Vector3.Distance(at, player.cam.transform.position), child, man, voice);
            }
            if (gone)
            {
                if (f.go != null) Destroy(f.go);
                flying.RemoveAt(i);
                continue;
            }
            f.go.transform.position = f.p;
        }
    }

    // The own ball on its way from a to b: a runner within reach of it is hit (the thrower decides, and says so online)
    bool HitSomeone(Vector3 a, Vector3 b)
    {
        foreach (Remote r in remotes.Values)
        {
            NetworkPlayer p = r.player;
            if (p == null || p.Object == null || !p.Object.IsValid || !r.placed || p.raceFinished) continue;
            float ground = world.GroundY(r.shown.x, r.shown.y);
            Vector3 body = world.ToScene(r.shown.x, r.shown.y, ground + 1.15f);
            Vector3 ab = b - a;
            float t = ab.sqrMagnitude > 1e-6f ? Mathf.Clamp01(Vector3.Dot(body - a, ab) / ab.sqrMagnitude) : 0f;
            Vector3 q = a + ab * t - body;
            if (new Vector2(q.x, q.z).magnitude > HitReach || q.y < -1.2f || q.y > 0.8f) continue;
            sounds.SnowHit(1f);
            NetworkPlayer local = NetworkPlayer.Local;
            if (local != null && local.Object != null && local.Object.HasStateAuthority)
            {
                local.run3dHitWho = p.Object.StateAuthority.PlayerId;
                local.run3dHit = local.run3dHit + 1;
            }
            return true;
        }
        return false;
    }

    void HitByBall()
    {
        slowFor = 5f;   // (2026-12-18, Anders: always 5 s, was 3-5)
        sounds.SnowGotHit();
        sounds.Groan();
        UIToast.Show("Hit by a snowball!", 1.5f, CourseUI.Ink);
    }
}
