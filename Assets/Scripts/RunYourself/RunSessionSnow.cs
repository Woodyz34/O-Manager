using System.Collections.Generic;
using UnityEngine;

// Snow (2026-12-17, Anders): run it yourself in a snowy winter (ExtraMode.Snow, chosen on the 3D tile of the game mode
// popup). Light snowfall round the runner, the ground white (TvVertexLit _Snow, with glints in the sun and the headlamps),
// footprints where the runners have run, and snowballs:
//  - press the Snowball key (F) when slow (walking, uphill; not with the map up): the runner bends down, packs a ball
//    and stands up with it in the hand (about 2 s, nothing else meanwhile); press it again to throw where you look;
//  - a hit (mass start: the others are in the same forest) makes the runner hit run at half speed for 3-5 s, with a
//    mumble; the thrower hears the thump and tick of the hit;
//  - a new snowball only when the whole throw is done: no spamming.
// Online: NetworkPlayer.run3dBall* (each throw, drawn by everyone) and run3dHit* (who was hit; the thrower decides).
public partial class RunSession
{
    bool snowReady;
    GameObject snowRoot;
    ParticleSystem snowfall;
    Material flakeMaterial, snowThingMaterial, printMaterial;
    Texture2D flakeTexture;
    Mesh ballMesh, armMesh, printMesh;

    // ---- Footprints: one mesh, the newest MaxPrints prints, the oldest overwritten ----
    const int MaxPrints = 2400;
    const float PrintStride = 0.75f;
    Vector3[] printV;
    int printNext;
    bool printDirty;
    float printFlush;
    class PrintTrail { public Vector2 last; public bool placed, left; }
    readonly PrintTrail ownTrail = new PrintTrail();
    readonly Dictionary<NetworkPlayer, PrintTrail> trails = new Dictionary<NetworkPlayer, PrintTrail>();

    // ---- Snowballs ----
    enum BallStep { None, Bending, Packing, Rising, Holding, Throwing }
    BallStep ballStep;
    float ballTimer, ballCooldown, slowFor, nextTooFast;
    bool released;
    GameObject arm, handBall;
    class Flying { public Vector3 p, v; public GameObject go; public bool mine; public float age; }
    readonly List<Flying> flying = new List<Flying>();
    readonly Dictionary<NetworkPlayer, int> seenBall = new Dictionary<NetworkPlayer, int>();
    readonly Dictionary<NetworkPlayer, int> seenHit = new Dictionary<NetworkPlayer, int>();

    const float BendTime = 0.45f, PackTime = 1.1f, RiseTime = 0.45f, ThrowTime = 0.5f, ReleaseAt = 0.3f;
    const float MakeSpeed = 1.6f;        // real-life m/s: slower than this to bend down (walking, a steep climb)
    const float BallSpeed = 21f, Gravity = 9.8f, HitReach = 0.55f;

    void SnowTick(float dt, bool running)
    {
        if (player == null || world == null) return;
        if (!snowReady) SnowStart();
        Snowfall();
        Footprints(dt);
        Snowballs(dt, running);
        Balls(dt);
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
        printMaterial.SetFloat("_FogStart", world.ViewDistance * 0.3f);
        printMaterial.SetFloat("_FogEnd", world.ViewDistance * 0.96f);

        ballMesh = Sphere("Snowball", new Vector3(0.065f, 0.065f, 0.065f), Vector3.zero, new Color32(238, 242, 248, 255), null);
        // The arm from the shoulder (0) along +z: a sleeve, and a red mitten at ArmLength
        var sleeveShape = new TvShapeBuilder(new TvRandom(8));
        sleeveShape.Limb(0f, 0f, 0f, 0f, 0f, ArmLength - 0.05f, 0.055f, 0.045f, 8, TvColor.Hex("#2b3f6b"));
        Mesh sleeve = TvWorldView.ToMesh(sleeveShape.Done(), "Snow sleeve");
        armMesh = Sphere("Snow arm", new Vector3(0.055f, 0.045f, 0.075f), new Vector3(0f, 0f, ArmLength), new Color32(163, 48, 44, 255), sleeve);
        Destroy(sleeve);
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

        // Footprints
        printV = new Vector3[MaxPrints * 4];
        var colors = new Color32[MaxPrints * 4];
        var normals = new Vector3[MaxPrints * 4];
        var tris = new int[MaxPrints * 6];
        Vector3 away = new Vector3(0f, -100000f, 0f);
        for (int i = 0; i < MaxPrints; i++)
        {
            for (int k = 0; k < 4; k++)
            {
                printV[i * 4 + k] = away;
                normals[i * 4 + k] = Vector3.up;
                colors[i * 4 + k] = new Color32(150, 160, 184, 255);
            }
            tris[i * 6] = i * 4; tris[i * 6 + 1] = i * 4 + 2; tris[i * 6 + 2] = i * 4 + 1;
            tris[i * 6 + 3] = i * 4; tris[i * 6 + 4] = i * 4 + 3; tris[i * 6 + 5] = i * 4 + 2;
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

    const float ArmLength = 0.42f;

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
        if (snowRoot != null) Destroy(snowRoot);
        foreach (Object o in new Object[] { flakeMaterial, snowThingMaterial, printMaterial, flakeTexture, ballMesh, armMesh, printMesh })
            if (o != null) Destroy(o);
        snowReady = false;
    }

    // ---- The snowfall follows the camera ----
    void Snowfall()
    {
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
        Vector3 f = new Vector3(dir.x, 0f, dir.y) * 0.14f, s = new Vector3(side.x, 0f, side.y) * 0.055f;
        int i = printNext * 4;
        printV[i] = c - f - s; printV[i + 1] = c - f + s; printV[i + 2] = c + f + s; printV[i + 3] = c + f - s;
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
        if (ballCooldown > 0f) ballCooldown -= dt;

        bool key = running && KeyBinds.Down(KeyBinds.Act.Snowball);
        if (ballStep == BallStep.None && key && ballCooldown <= 0f)
        {
            if (player.mapUp || player.Airborne || player.Fallen || player.speed > MakeSpeed)
            {
                if (Time.unscaledTime >= nextTooFast)
                {
                    nextTooFast = Time.unscaledTime + 2f;
                    UIToast.Show(player.mapUp ? "Put the map down to make a snowball" : "Too fast to bend down: slow down to make a snowball", 2f, CourseUI.Ink);
                }
            }
            else { ballStep = BallStep.Bending; ballTimer = 0f; }
        }
        else if (ballStep == BallStep.Holding && key)
        {
            ballStep = BallStep.Throwing;
            ballTimer = 0f;
            released = false;
        }
        // Fallen while bending or packing: the ball is lost
        if (player.Fallen && ballStep != BallStep.None && ballStep != BallStep.Holding)
        {
            ballStep = BallStep.None;
            ballCooldown = 0.5f;
        }
        if (!running && ballStep != BallStep.None && ballStep != BallStep.Holding) ballStep = BallStep.None;

        ballTimer += dt;
        float crouch = 0f;
        // The hand: where it is in front of the eyes (camera space), on the side away from the map
        float side = RunSettings.RightHand ? -1f : 1f;
        Vector3 hand = new Vector3(0.24f * side, -0.3f, 0.5f);
        bool ballShown = true;
        switch (ballStep)
        {
            case BallStep.Bending:
                crouch = ballTimer / BendTime;
                hand = Vector3.Lerp(new Vector3(0.3f * side, -0.55f, 0.2f), new Vector3(0.14f * side, -0.6f, 0.42f), crouch);
                ballShown = false;
                if (ballTimer >= BendTime) { ballStep = BallStep.Packing; ballTimer = 0f; sounds.SnowPack(); }
                break;
            case BallStep.Packing:
                crouch = 1f;
                // Round and round, pressing the snow together; the ball grows
                float turn = ballTimer * 11f;
                hand = new Vector3((0.12f + Mathf.Sin(turn) * 0.04f) * side, -0.6f + Mathf.Cos(turn) * 0.03f, 0.42f);
                handBall.transform.localScale = Vector3.one * Mathf.Lerp(0.3f, 1f, ballTimer / PackTime);
                if (ballTimer >= PackTime) { ballStep = BallStep.Rising; ballTimer = 0f; }
                break;
            case BallStep.Rising:
                crouch = 1f - ballTimer / RiseTime;
                handBall.transform.localScale = Vector3.one;
                hand = Vector3.Lerp(new Vector3(0.14f * side, -0.6f, 0.42f), new Vector3(0.24f * side, -0.3f, 0.5f), ballTimer / RiseTime);
                if (ballTimer >= RiseTime) { ballStep = BallStep.Holding; ballTimer = 0f; }
                break;
            case BallStep.Holding:
                hand = new Vector3(0.24f * side, -0.3f + Mathf.Sin(Time.time * 6f) * 0.006f, 0.5f);
                break;
            case BallStep.Throwing:
            {
                float t = ballTimer / ThrowTime;
                // Back and up, then out forward and down: the ball leaves at ReleaseAt
                Vector3 back = new Vector3(0.32f * side, 0.02f, 0.12f), out1 = new Vector3(0.12f * side, -0.08f, 0.75f);
                hand = t < ReleaseAt / ThrowTime ? Vector3.Lerp(new Vector3(0.24f * side, -0.3f, 0.5f), back, t / (ReleaseAt / ThrowTime))
                                                 : Vector3.Lerp(back, out1, (t - ReleaseAt / ThrowTime) / (1f - ReleaseAt / ThrowTime));
                if (!released && ballTimer >= ReleaseAt)
                {
                    released = true;
                    Throw();
                }
                ballShown = !released;
                if (ballTimer >= ThrowTime) { ballStep = BallStep.None; ballCooldown = 0.4f; }
                break;
            }
        }
        player.crouch = Mathf.Clamp01(crouch);
        bool armOn = ballStep != BallStep.None;
        if (arm.activeSelf != armOn) arm.SetActive(armOn);
        if (armOn)
        {
            Vector3 shoulder = new Vector3(0.3f * side, -0.42f, -0.05f), along = hand - shoulder;
            arm.transform.localPosition = shoulder;
            arm.transform.localRotation = Quaternion.LookRotation(along.normalized, Vector3.up);
            arm.transform.localScale = new Vector3(1f, 1f, along.magnitude / ArmLength);
            handBall.SetActive(ballShown);
        }
    }

    void Throw()
    {
        Transform eye = player.cam.transform;
        Vector3 from = eye.TransformPoint(new Vector3(0.15f * (RunSettings.RightHand ? -1f : 1f), -0.05f, 0.5f));
        Vector3 v = eye.forward * BallSpeed + Vector3.up * 2.5f;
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
        slowFor = Random.Range(3f, 5f);
        sounds.SnowHit(0.8f);
        sounds.Groan();
        UIToast.Show("Hit by a snowball!", 1.5f, CourseUI.Ink);
    }
}
