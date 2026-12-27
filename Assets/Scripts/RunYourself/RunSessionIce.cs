using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// Through the ice (2026-12-18, Anders): in Snow the lakes and the broad streams are frozen and can be run on, but the
// ice may give way. First it creaks and cracks under you (cracks run out over the ice round your feet), then it breaks
// with a crash and a splash and you are down in the water to the chest, both arms up on the edge of the hole. A bar at
// the bottom of the screen fills a little for each press of the Jump key (Space) and slowly empties again: press faster
// than it empties, and when it is full you heave yourself up onto the ice and run on, cold and slower for a while.
//  - The risk is very small alone and grows with how long you are on the ice; runners close together on the ice weigh
//    it down: about five within a couple of metres and it breaks at once. When a hole opens, everyone on the ice close
//    round it goes through too.
//  - The holes stay open for the rest of the race, for everyone (NetworkPlayer.run3dHoles): run into one and you are in
//    the water. A new race (the map built again) has whole ice.
//  - The others see it all on the runner (RunSessionNet: the ice flags; TvRunnerGait sink/fall).
public partial class RunSession
{
    // TEST (2026-12-18, Anders: "öka risken nu så jag kan testa det lätt", lower it again when done): the ice breaks
    // after some 15 s of running on it. For the release: false (once in about 50 minutes on the ice alone).
    const bool IceTest = false;   // user tested 2026-12-18: risk lowered
    static float IceRiskAlone => IceTest ? 1f / 15f : 1f / 270f;   // a second, running on the ice alone (2026-12-18, Anders: about 20 % for a minute on a lake)
    const float HoleRadius = 0.9f;
    // The ice works for CrackTime (short crunches), the break's crunch starts so its plunge comes as the eyes hit the
    // water (WaterAt into the drop)
    const float CrackTime = 2.4f, DropTime = 0.45f, ClimbTime = 1.3f, WaterAt = 0.3f;
    bool breakHeard, plungeHeard, splashed;
    const float BarPush = 0.1f, BarDrain = 0.35f;   // a press fills a tenth; it empties in about 3 s
    const float ColdSeconds = 6f, ColdSpeed = 0.8f;
    // Others close on the ice: each within CrowdReach counts up to 1 (more the closer); CrowdBreak of them and the ice
    // goes now
    const float CrowdReach = 3f, CrowdBreak = 3.2f;

    enum IceStep { None, Cracking, Dropping, InWater, Climbing }
    IceStep iceStep;
    float iceTimer, iceBar, iceGrace, coldFor, struggleClock, nextCrackSound, iceSlowBefore = 1f;
    Vector2 iceAt, climbFrom, climbTo;

    class Hole { public Vector2 at; public float radius, born; public GameObject go; public Transform[] bits; public float[] bob; }
    readonly List<Hole> holes = new List<Hole>();
    readonly Dictionary<NetworkPlayer, int> seenHoles = new Dictionary<NetworkPlayer, int>();
    readonly Dictionary<NetworkPlayer, float> remoteCrack = new Dictionary<NetworkPlayer, float>();

    GameObject iceRoot;
    Material iceMaterial;
    ParticleSystem splashFx;
    Mesh crackMesh;
    Transform crackAt;
    readonly Transform[] iceArms = new Transform[2];
    GameObject iceBarRoot;
    RectTransform iceBarFill;
    TextMeshProUGUI iceBarText;
    bool iceReady;

    // ---- Every frame (Snow only) ----
    void IceTick(float dt, bool running)
    {
        if (!iceReady) IceStart();
        SyncHoles();
        BobHoles(dt);
        RemoteCracks(dt);
        if (iceGrace > 0f) iceGrace -= dt;
        if (coldFor > 0f)
        {
            coldFor -= dt;
            // (Snowballs has just set slowFactor for this frame, so the cold must be laid on every frame)
            if (coldFor > 0f) player.slowFactor = Mathf.Min(player.slowFactor, ColdSpeed);
        }

        if (iceStep == IceStep.Dropping || iceStep == IceStep.InWater || iceStep == IceStep.Climbing) handMap.blockUp = true;
        switch (iceStep)
        {
            case IceStep.None: OnTheIce(dt, running); break;
            case IceStep.Cracking: Cracking(dt); break;
            case IceStep.Dropping: Dropping(dt); break;
            case IceStep.InWater: InTheWater(dt, running); break;
            case IceStep.Climbing: Climbing(dt); break;
        }
    }

    bool OnIce(double e, double n) => terrain != null && terrain.At(e, n).surface == RunTerrain.Surface.Water;
    bool OwnOnIce => !player.Airborne && player.ground.surface == RunTerrain.Surface.Water;

    // Running on the ice: into an open hole, or the ice gives way (more likely the more runners stand close)
    void OnTheIce(float dt, bool running)
    {
        if (!running || player.Fallen || !OwnOnIce) return;
        Vector2 me = new Vector2((float)player.e, (float)player.n);
        if (iceGrace <= 0f)
            foreach (Hole h in holes)
                if ((h.at - me).sqrMagnitude < h.radius * h.radius * 0.7f)
                {
                    // Straight in: no warning, the hole was there to be seen
                    StartDrop(h.at, false);
                    return;
                }
        float crowd = Crowd(me);
        if (crowd >= CrowdBreak) { StartCrack(me); return; }
        float moving = player.speed > 0.5f ? 1f : 0.35f;   // standing still weighs less than stamping along
        float risk = IceRiskAlone * moving * (1f + 2.5f * crowd + 3f * crowd * crowd);
        if (Random.value < risk * dt) StartCrack(me);
    }

    // How many others stand close on the ice (each up to 1, more the closer)
    float Crowd(Vector2 at)
    {
        if (!Mass) return 0f;
        float w = 0f;
        foreach (Remote r in remotes.Values)
        {
            if (r.player == null || !r.placed || r.player.raceFinished) continue;
            float d = Vector2.Distance(r.shown, at);
            if (d > CrowdReach || !OnIce(r.shown.x, r.shown.y)) continue;
            float k = 1f - d / CrowdReach;
            w += k * k * 1.6f;
        }
        return w;
    }

    void StartCrack(Vector2 at)
    {
        iceStep = IceStep.Cracking;
        iceTimer = 0f;
        iceAt = at;
        nextCrackSound = 0f;
        breakHeard = false;
        ShowCrack(at, 0f);
    }

    // It creaks and cracks; the cracks run out round the feet; the runner slows, and may just get off the ice
    void Cracking(float dt)
    {
        iceTimer += dt;
        float t = iceTimer / CrackTime;
        if (!breakHeard && iceTimer >= CrackTime + WaterAt - RunSounds.BreakPlunge)
        {
            breakHeard = true;
            sounds.IceBreak(1f);
        }
        if (!breakHeard && iceTimer >= nextCrackSound)
        {
            sounds.IceCrack(0.5f + 0.5f * t);
            nextCrackSound = iceTimer + Mathf.Lerp(0.5f, 0.18f, t) * Random.Range(0.8f, 1.2f);
        }
        player.slowFactor = Mathf.Min(player.slowFactor, Mathf.Lerp(1f, 0.35f, t));
        player.eyeRoll = Mathf.Sin(iceTimer * 40f) * 0.8f * t;
        ShowCrack(iceAt, t);
        Vector2 me = new Vector2((float)player.e, (float)player.n);
        if (!OwnOnIce)
        {
            // Off the ice in time: saved (a lucky one)
            if (breakHeard) sounds.IceHush();
            EndCrack();
            return;
        }
        if (iceTimer >= CrackTime) StartDrop(me, true);
    }

    void EndCrack()
    {
        iceStep = IceStep.None;
        player.slowFactor = coldFor > 0f ? ColdSpeed : 1f;
        player.eyeRoll = 0f;
        if (crackAt != null) crackAt.gameObject.SetActive(false);
    }

    // Through: a crash and a splash, the eyes drop to just over the ice
    void StartDrop(Vector2 at, bool newHole)
    {
        if (crackAt != null) crackAt.gameObject.SetActive(false);
        iceStep = IceStep.Dropping;
        iceTimer = 0f;
        splashed = false;
        iceAt = at;
        player.held = true;
        ballStep = BallStep.None;   // a snowball in the hand is lost: both arms are needed on the edge of the ice
        player.slowFactor = 1f;
        player.eyeRoll = 0f;
        if (player.mapUp) handMap.SetUp(false);
        handMap.blockUp = true;
        handMap.ShowHands(false);
        iceBar = 0f;
        // Without the crunch before it (into a hole, or pulled in by another's): the plunge when the water is reached
        plungeHeard = breakHeard;
        breakHeard = false;
        Hole h = newHole ? AddOwnHole(at) : HoleAt(at);
        // In the hole near its edge ahead, so both arms reach up onto the ice
        float a = player.yaw * Mathf.Deg2Rad;
        Vector2 dir = new Vector2(Mathf.Sin(a), Mathf.Cos(a));
        float r = h != null ? h.radius : HoleRadius;
        Vector2 inHole = at + dir * Mathf.Max(0f, r * 0.85f - 0.48f);
        player.e = inHole.x;
        player.n = inHole.y;
    }

    void Dropping(float dt)
    {
        iceTimer += dt;
        // In the water: the plunge (heard now unless the break's crunch carries it) and the splash
        if (iceTimer >= WaterAt && !splashed)
        {
            splashed = true;
            if (!plungeHeard) sounds.IcePlunge(1f);
            plungeHeard = true;
            Splash(iceAt, 1f);
        }
        float t = Mathf.Clamp01(iceTimer / DropTime);
        // Down fast, a bounce in the water
        float down = t < 0.7f ? Mathf.SmoothStep(0f, 1.15f, t / 0.7f) : Mathf.Lerp(1.15f, 1f, (t - 0.7f) / 0.3f);
        player.eyeDrop = down * 1.25f;
        player.eyePitch = 18f * down;
        player.eyeRoll = Mathf.Sin(iceTimer * 25f) * 6f * (1f - t);
        if (iceTimer >= DropTime)
        {
            iceStep = IceStep.InWater;
            iceTimer = 0f;
            struggleClock = 0f;
            ShowBar(true);
            sounds.InWater(1f);
        }
    }

    // In the water: Space fills the bar, it empties by itself; full = up
    void InTheWater(float dt, bool running)
    {
        iceTimer += dt;
        struggleClock += dt * 3f;
        iceBar = Mathf.Max(0f, iceBar - BarDrain * dt);
        if (running && KeyBinds.Down(KeyBinds.Act.Jump))
        {
            iceBar = Mathf.Min(1f, iceBar + BarPush);
            struggleClock += 1.2f;
            if (Random.value < 0.35f) sounds.IceSplash(0.6f);
            player.Jolt += 0.4f;
        }
        // Bobbing in the water, the head working with the arms
        player.eyeDrop = 1.25f - 0.05f * Mathf.Sin(iceTimer * 2.1f) - 0.08f * iceBar;
        player.eyePitch = 18f - 6f * iceBar;
        player.eyeRoll = Mathf.Sin(iceTimer * 1.7f) * 2f;
        PlaceIceArms(0f);
        UpdateBar();
        if (iceBar >= 1f)
        {
            iceStep = IceStep.Climbing;
            iceTimer = 0f;
            climbFrom = new Vector2((float)player.e, (float)player.n);
            float a = player.yaw * Mathf.Deg2Rad;
            Vector2 dir = new Vector2(Mathf.Sin(a), Mathf.Cos(a));
            Hole h = HoleAt(iceAt);
            climbTo = iceAt + dir * ((h != null ? h.radius : HoleRadius) + 0.55f);
            ShowBar(false);
            sounds.Grunt();
            sounds.IceSplash(1f);
        }
    }

    // Up onto the ice: the arms push, the body slides up and forward on its belly, then onto the feet
    void Climbing(float dt)
    {
        iceTimer += dt;
        float t = Mathf.Clamp01(iceTimer / ClimbTime);
        float slide = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / 0.6f));
        Vector2 at = Vector2.Lerp(climbFrom, climbTo, slide);
        player.e = at.x;
        player.n = at.y;
        // Low over the ice while sliding up, then standing up
        float low = t < 0.6f ? Mathf.Lerp(1.25f, 1.3f, slide) : Mathf.Lerp(1.3f, 0f, Mathf.SmoothStep(0f, 1f, (t - 0.6f) / 0.4f));
        player.eyeDrop = low;
        player.eyePitch = t < 0.6f ? Mathf.Lerp(12f, 30f, slide) : Mathf.Lerp(30f, 0f, (t - 0.6f) / 0.4f);
        player.eyeRoll = Mathf.Sin(iceTimer * 9f) * 3f * (1f - t);
        PlaceIceArms(t);
        if (iceTimer >= ClimbTime)
        {
            iceStep = IceStep.None;
            player.held = false;
            player.eyeDrop = player.eyePitch = player.eyeRoll = 0f;
            for (int i = 0; i < 2; i++) if (iceArms[i] != null) iceArms[i].gameObject.SetActive(false);
            handMap.blockUp = false;
            handMap.ShowHands(true);
            sounds.InWater(0f);
            iceGrace = 2.5f;
            // Wet and cold: slower for a while
            coldFor = ColdSeconds;
            player.slowFactor = ColdSpeed;
        }
    }

    // What the others are to see of this runner (RunSessionNet flags)
    int SnowFlags()
    {
        if (!ExtraModes.Snow) return 0;
        int f = 0;
        if (ballStep == BallStep.Bending || ballStep == BallStep.Packing) f |= FlagPack;
        if (ballStep == BallStep.Rising || ballStep == BallStep.Holding || (ballStep == BallStep.Throwing && !released)) f |= FlagBall;
        if (iceStep == IceStep.Cracking) f |= FlagIceCrack;
        if (iceStep == IceStep.Dropping || iceStep == IceStep.InWater) f |= FlagInIce;
        if (iceStep == IceStep.Climbing) f |= FlagClimb | FlagInIce;
        return f;
    }

    // ---- The holes ----
    Hole HoleAt(Vector2 at)
    {
        Hole best = null;
        float bd = float.MaxValue;
        foreach (Hole h in holes)
        {
            float d = (h.at - at).sqrMagnitude;
            if (d < bd) { bd = d; best = h; }
        }
        return best != null && bd < 4f ? best : null;
    }

    Hole AddOwnHole(Vector2 at)
    {
        NetworkPlayer local = NetworkPlayer.Local;
        if (local != null && local.Object != null && local.Object.HasStateAuthority)
        {
            int n = local.run3dHoleCount;
            local.run3dHoles.Set(n % 8, at);
            local.run3dHoleCount = n + 1;
            seenHoles[local] = n + 1;
        }
        return MakeHole(at);
    }

    // The others' holes: each new one is made here too, and anyone on the ice close round it goes through with it
    void SyncHoles()
    {
        foreach (NetworkPlayer p in NetworkPlayer.All())
        {
            if (p == null || p.Object == null || !p.Object.IsValid || p == NetworkPlayer.Local) continue;
            int count = p.run3dHoleCount;
            if (!seenHoles.TryGetValue(p, out int seen))
            {
                // Holes broken before this computer looked (joined late, or a new race whose count is not reset yet
                // never has more than this race's)
                seen = 0;
            }
            if (count < seen) seen = 0;   // a new race on that computer
            for (int i = Mathf.Max(seen, count - 8); i < count; i++)
            {
                Vector2 at = p.run3dHoles[i % 8];
                if (HoleAt(at) != null && (HoleAt(at).at - at).sqrMagnitude < 0.04f) continue;
                MakeHole(at);
                sounds.IcePlunge(Hear(at));
                Splash(at, 0.8f);
                // Close round it on the ice: in too
                Vector2 me = new Vector2((float)player.e, (float)player.n);
                if (iceStep == IceStep.None || iceStep == IceStep.Cracking)
                    if (phase == Phase.Running && OwnOnIce && Vector2.Distance(me, at) < HoleRadius + 1.7f)
                        StartDrop(at, false);   // into that same hole (2026-12-18 review: a new own hole beside it was sent to the others and pulled in the ones near it in turn, a chain of holes)
            }
            seenHoles[p] = count;
        }
    }

    // How loud something is heard from here (map metres away)
    float Hear(Vector2 at)
    {
        float d = Vector2.Distance(at, new Vector2((float)player.e, (float)player.n));
        float near = Mathf.Clamp01(1f - (d - 4f) / 60f);
        return near * near;
    }

    // A hole: dark water inside a ragged edge of broken ice, slabs of ice floating in it
    Hole MakeHole(Vector2 at)
    {
        var h = new Hole { at = at, radius = HoleRadius * Random.Range(0.9f, 1.15f), born = Time.time };
        float ground = world.GroundY(at.x, at.y);
        var go = new GameObject("Ice hole");
        go.transform.SetParent(iceRoot.transform, false);
        go.transform.position = world.ToScene(at.x, at.y, ground);
        var v = new List<Vector3>(); var c = new List<Color32>(); var t = new List<int>(); var nr = new List<Vector3>();
        const int N = 22;
        var edge = new float[N];
        var rnd = new System.Random(Mathf.RoundToInt(at.x * 7f + at.y * 13f));
        for (int i = 0; i < N; i++) edge[i] = h.radius * (0.9f + 0.2f * (float)rnd.NextDouble());
        // The water: a fan, a little above the ice so it covers it (and what is under it)
        Color32 deep = new Color32(14, 30, 38, 255), shallow = new Color32(36, 62, 74, 255);
        v.Add(new Vector3(0f, 0.012f, 0f)); c.Add(deep); nr.Add(Vector3.up);
        for (int i = 0; i < N; i++)
        {
            float a = i * Mathf.PI * 2f / N;
            v.Add(new Vector3(Mathf.Sin(a) * edge[i], 0.012f, Mathf.Cos(a) * edge[i])); c.Add(shallow); nr.Add(Vector3.up);
        }
        for (int i = 0; i < N; i++) { t.Add(0); t.Add(1 + i); t.Add(1 + (i + 1) % N); }
        // The broken edge: a raised rim of ice, white on top, blue-grey at the break
        int rim = v.Count;
        Color32 top = new Color32(214, 224, 236, 255), side = new Color32(120, 150, 168, 255);
        for (int i = 0; i < N; i++)
        {
            float a = i * Mathf.PI * 2f / N, r0 = edge[i], r1 = edge[i] + 0.22f + 0.15f * (float)rnd.NextDouble();
            float sx = Mathf.Sin(a), sz = Mathf.Cos(a);
            v.Add(new Vector3(sx * r0, 0.012f, sz * r0)); c.Add(side); nr.Add(new Vector3(-sx, 0.3f, -sz).normalized);
            v.Add(new Vector3(sx * r0, 0.07f, sz * r0)); c.Add(top); nr.Add(Vector3.up);
            v.Add(new Vector3(sx * r1, 0.02f, sz * r1)); c.Add(top); nr.Add(Vector3.up);
        }
        for (int i = 0; i < N; i++)
        {
            int a0 = rim + i * 3, b0 = rim + ((i + 1) % N) * 3;
            t.Add(a0); t.Add(a0 + 1); t.Add(b0 + 1); t.Add(a0); t.Add(b0 + 1); t.Add(b0);
            t.Add(a0 + 1); t.Add(a0 + 2); t.Add(b0 + 2); t.Add(a0 + 1); t.Add(b0 + 2); t.Add(b0 + 1);
        }
        var mesh = new Mesh { name = "Ice hole" };
        mesh.SetVertices(v); mesh.SetColors(c); mesh.SetNormals(nr); mesh.SetTriangles(t, 0);
        mesh.RecalculateBounds();
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = iceMaterial;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        // Slabs of the broken ice floating in the water
        int slabs = 5 + rnd.Next(3);
        h.bits = new Transform[slabs];
        h.bob = new float[slabs];
        for (int i = 0; i < slabs; i++)
        {
            var s = new GameObject("Ice slab", typeof(MeshFilter), typeof(MeshRenderer));
            s.transform.SetParent(go.transform, false);
            float a = (float)rnd.NextDouble() * Mathf.PI * 2f, d = h.radius * (0.25f + 0.5f * (float)rnd.NextDouble());
            s.transform.localPosition = new Vector3(Mathf.Sin(a) * d, 0.03f, Mathf.Cos(a) * d);
            s.transform.localRotation = Quaternion.Euler((float)rnd.NextDouble() * 14f - 7f, (float)rnd.NextDouble() * 360f, (float)rnd.NextDouble() * 14f - 7f);
            float size = 0.16f + 0.2f * (float)rnd.NextDouble();
            s.transform.localScale = new Vector3(size, 0.05f, size * (0.6f + 0.6f * (float)rnd.NextDouble()));
            s.GetComponent<MeshFilter>().sharedMesh = SlabMesh();
            var sr = s.GetComponent<MeshRenderer>();
            sr.sharedMaterial = iceMaterial;
            sr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            h.bits[i] = s.transform;
            h.bob[i] = (float)rnd.NextDouble() * 6f;
        }
        h.go = go;
        holes.Add(h);
        return h;
    }

    static Mesh slabMesh;
    static Mesh SlabMesh()
    {
        if (slabMesh != null) return slabMesh;
        // A flat, uneven slab (unit size, scaled where used)
        var b = new TvShapeBuilder(new TvRandom(31));
        b.Blob(1f, 0.5f, 0.5f, 0.5f, 0f, 0f, 0f, 0.25f, 0, true, TvColor.Hex("#c9d8e4"));
        slabMesh = TvWorldView.ToMesh(b.Done(), "Ice slab");
        return slabMesh;
    }

    void BobHoles(float dt)
    {
        float time = Time.time;
        foreach (Hole h in holes)
        {
            if (h.bits == null) continue;
            float calm = Mathf.Clamp01((time - h.born) / 20f);
            for (int i = 0; i < h.bits.Length; i++)
            {
                Vector3 p = h.bits[i].localPosition;
                p.y = 0.03f + Mathf.Sin(time * 1.7f + h.bob[i]) * 0.02f * (1.6f - calm);
                h.bits[i].localPosition = p;
            }
        }
    }

    // ---- Effects ----
    void IceStart()
    {
        iceReady = true;
        iceRoot = new GameObject("Ice");
        iceRoot.transform.SetParent(transform, false);
        iceMaterial = TvWorldView.NewObjectMaterial(0.3f);

        // The splash: water and bits of ice thrown up, falling back
        var go = new GameObject("Ice splash", typeof(ParticleSystem));
        go.transform.SetParent(iceRoot.transform, false);
        splashFx = go.GetComponent<ParticleSystem>();
        splashFx.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = splashFx.main;
        main.playOnAwake = false;
        main.loop = false;
        main.duration = 1f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.6f, 1.3f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(1.5f, 4.5f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.03f, 0.12f);
        main.gravityModifier = 1f;
        main.maxParticles = 600;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.75f, 0.85f, 0.95f, 0.9f), new Color(0.95f, 0.98f, 1f, 1f));
        var emission = splashFx.emission;
        emission.enabled = false;
        var shape = splashFx.shape;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 35f;
        shape.radius = 0.6f;
        shape.rotation = new Vector3(-90f, 0f, 0f);
        var renderer = go.GetComponent<ParticleSystemRenderer>();
        renderer.material = flakeMaterial;
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;

        // The cracks running out over the ice: dark lines in a star, grown from the middle
        crackMesh = new Mesh { name = "Ice cracks" };
        crackMesh.MarkDynamic();
        var cg = new GameObject("Ice cracks", typeof(MeshFilter), typeof(MeshRenderer));
        cg.transform.SetParent(iceRoot.transform, false);
        cg.GetComponent<MeshFilter>().sharedMesh = crackMesh;
        var cr = cg.GetComponent<MeshRenderer>();
        cr.sharedMaterial = iceMaterial;
        cr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        crackAt = cg.transform;
        cg.SetActive(false);

        // The own arms on the edge of the ice, as the others see them (sleeves, cuffs, bare hands)
        for (int i = 0; i < 2; i++)
        {
            var arm = new GameObject(i == 0 ? "Ice arm left" : "Ice arm right", typeof(MeshFilter), typeof(MeshRenderer));
            arm.transform.SetParent(iceRoot.transform, false);
            arm.GetComponent<MeshFilter>().sharedMesh = OwnArmMesh(true, IceArmLength);
            var ar = arm.GetComponent<MeshRenderer>();
            ar.sharedMaterial = snowThingMaterial;   // lit as the map hand, also at night
            ar.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            iceArms[i] = arm.transform;
            arm.SetActive(false);
        }
        BuildBar();
    }

    void IceStop()
    {
        if (iceRoot != null) Destroy(iceRoot);
        if (iceBarRoot != null) Destroy(iceBarRoot);
        if (iceMaterial != null) Destroy(iceMaterial);
        if (crackMesh != null) Destroy(crackMesh);
        holes.Clear();
        iceReady = false;
    }

    void Splash(Vector2 at, float size)
    {
        if (splashFx == null) return;
        float ground = world.GroundY(at.x, at.y);
        splashFx.transform.position = world.ToScene(at.x, at.y, ground + 0.05f);
        splashFx.Emit(Mathf.RoundToInt(220 * size));
    }

    // The cracks at a place, grown to t (0..1): 7 jagged lines from the middle out to 2.6 m, a dark seam each
    void ShowCrack(Vector2 at, float t)
    {
        if (crackAt == null) return;
        crackAt.gameObject.SetActive(true);
        float ground = world.GroundY(at.x, at.y);
        crackAt.position = world.ToScene(at.x, at.y, ground + 0.02f);
        var v = new List<Vector3>(); var c = new List<Color32>(); var n = new List<Vector3>(); var tr = new List<int>();
        var rnd = new System.Random(Mathf.RoundToInt(at.x * 3f + at.y * 5f));
        Color32 seam = new Color32(60, 78, 92, 255);
        float reach = 0.3f + 2.3f * Mathf.Sqrt(t);
        for (int k = 0; k < 7; k++)
        {
            float a = k * Mathf.PI * 2f / 7f + (float)rnd.NextDouble() * 0.6f;
            Vector3 p = Vector3.zero;
            float len = reach * (0.6f + 0.5f * (float)rnd.NextDouble());
            int steps = 6;
            for (int s = 0; s < steps; s++)
            {
                a += ((float)rnd.NextDouble() - 0.5f) * 0.7f;
                Vector3 d = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a));
                Vector3 q = p + d * (len / steps);
                Vector3 side = new Vector3(d.z, 0f, -d.x) * 0.012f * (1f - s / (float)steps);
                int b = v.Count;
                v.Add(p - side); v.Add(p + side); v.Add(q + side); v.Add(q - side);
                for (int j = 0; j < 4; j++) { c.Add(seam); n.Add(Vector3.up); }
                tr.Add(b); tr.Add(b + 1); tr.Add(b + 2); tr.Add(b); tr.Add(b + 2); tr.Add(b + 3);
                p = q;
            }
        }
        crackMesh.Clear();
        crackMesh.SetVertices(v); crackMesh.SetColors(c); crackMesh.SetNormals(n); crackMesh.SetTriangles(tr, 0);
        crackMesh.RecalculateBounds();
    }

    // Another runner's ice cracking: heard and seen round them too
    void RemoteCracks(float dt)
    {
        if (!Mass) return;
        bool any = false;
        foreach (Remote r in remotes.Values)
        {
            if (r.player == null || !r.placed) continue;
            bool cracking = (r.player.run3dFlags & FlagIceCrack) != 0;
            remoteCrack.TryGetValue(r.player, out float next);
            if (!cracking) { if (next != 0f) remoteCrack[r.player] = 0f; continue; }
            next -= dt;
            if (next <= 0f)
            {
                sounds.IceCrack(Hear(r.shown) * 0.8f);
                next = Random.Range(0.2f, 0.45f);
            }
            remoteCrack[r.player] = next;
            if (iceStep == IceStep.None) { ShowCrack(r.shown, 0.6f); any = true; }
        }
        if (!any && iceStep == IceStep.None && crackAt != null && crackAt.gameObject.activeSelf) crackAt.gameObject.SetActive(false);
    }

    // ---- The own arms on the ice ----
    // In the water both arms reach from the shoulders (just under the eyes) to the ice ahead and claw at it; climbing out
    // the hands stay where they pushed off while the body slides up past them
    Vector3 plantL, plantR;
    void PlaceIceArms(float climb)
    {
        Transform eye = player.cam.transform;
        Vector3 flatFwd = new Vector3(eye.forward.x, 0f, eye.forward.z).normalized;
        Vector3 flatRight = new Vector3(flatFwd.z, 0f, -flatFwd.x);
        float ground = world.GroundY(player.e, player.n);
        Vector3 iceY = new Vector3(0f, world.ToScene(player.e, player.n, ground).y + 0.06f, 0f);
        for (int i = 0; i < 2; i++)
        {
            Transform arm = iceArms[i];
            if (arm == null) continue;
            float sd = i == 0 ? -1f : 1f;
            bool show = climb < 0.62f;
            if (arm.gameObject.activeSelf != show) arm.gameObject.SetActive(show);
            if (!show) continue;
            Vector3 shoulder = eye.position - Vector3.up * 0.25f + flatRight * (0.2f * sd) - flatFwd * 0.12f;
            float claw = 0.08f * Mathf.Sin(struggleClock + i * 2.2f);
            Vector3 hand = eye.position + flatFwd * (0.56f + claw) + flatRight * (0.26f * sd);
            hand.y = iceY.y;
            if (climb <= 0f) { if (i == 0) plantL = hand; else plantR = hand; }
            else hand = i == 0 ? plantL : plantR;
            Vector3 d = hand - shoulder;
            arm.position = shoulder;
            arm.rotation = Quaternion.LookRotation(d, Vector3.up);
            arm.localScale = new Vector3(1f, 1f, d.magnitude / IceArmLength);
        }
    }

    // ---- The bar ----
    void BuildBar()
    {
        if (hud == null) return;
        Image back = CourseUI.Panel("Ice bar", hud.transform, new Color(0.06f, 0.1f, 0.14f, 0.82f));
        iceBarRoot = back.gameObject;
        CourseUI.Place(back.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 110f), new Vector2(620f, 108f));
        iceBarText = CourseUI.Text("Ice bar text", back.transform, "", 24, Color.white, FontStyles.Bold, TextAlignmentOptions.Center);
        CourseUI.Place(iceBarText.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -12f), new Vector2(600f, 36f));   // text 60-96 px, bar 16-46 px: never on the bar
        Image slot = CourseUI.Panel("Ice bar slot", back.transform, new Color(0.02f, 0.04f, 0.06f, 0.9f));
        CourseUI.Place(slot.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 16f), new Vector2(580f, 30f));
        Image fill = CourseUI.Panel("Ice bar fill", slot.transform, new Color(0.45f, 0.78f, 0.98f, 1f));
        iceBarFill = fill.rectTransform;
        iceBarFill.anchorMin = new Vector2(0f, 0f);
        iceBarFill.anchorMax = new Vector2(0f, 1f);
        iceBarFill.pivot = new Vector2(0f, 0.5f);
        iceBarFill.anchoredPosition = Vector2.zero;
        iceBarFill.sizeDelta = new Vector2(0f, 0f);
        foreach (Graphic g in back.GetComponentsInChildren<Graphic>(true)) g.raycastTarget = false;
        iceBarRoot.SetActive(false);
    }

    void ShowBar(bool on)
    {
        if (iceBarRoot != null) iceBarRoot.SetActive(on);
        if (on) UpdateBar();
    }

    void UpdateBar()
    {
        if (iceBarFill == null) return;
        iceBarFill.sizeDelta = new Vector2(580f * iceBar, 0f);
        // Warmer as it fills
        iceBarFill.GetComponent<Image>().color = Color.Lerp(new Color(0.45f, 0.78f, 0.98f), new Color(0.55f, 0.95f, 0.6f), iceBar);
        float pulse = 1f + 0.06f * Mathf.Sin(Time.time * 12f);
        iceBarText.text = "Press " + KeyBinds.Text(KeyBinds.Act.Jump) + " fast to climb out!";
        iceBarText.rectTransform.localScale = Vector3.one * pulse;
    }

    // ---- The own runner as the others see it (RunSessionNet.MakeRemote: the same seed and colour) ----
    TvHuman.Look OwnLook()
    {
        NetworkPlayer local = NetworkPlayer.Local;
        int seed = local != null && local.Object != null ? local.Object.StateAuthority.PlayerId * 7919 + 13 : 13;
        Color32 c = ColourOf(local, 0);
        return TvHuman.RunnerLook(new System.Random(seed), new TvColor(c.r, c.g, c.b), RunSettings.Woman);
    }

    static Color Col(TvColor c) => new Color32(c.r, c.g, c.b, 255);

    // The hands holding the map in the same colours (sleeve, cuff, skin)
    void OwnHandColours()
    {
        try
        {
            TvHuman.Look look = OwnLook();
            RunMap.Skin = Col(look.skin);
            RunMap.Sleeve = look.sleeves == 2 ? Col(look.top) : Col(look.skin);
            RunMap.Band = look.sleeves == 2 ? Col(look.top2) : Col(look.skin);
        }
        catch (System.Exception e) { Debug.LogWarning("RunSession: own hand colours: " + e.Message); }
    }

    // An arm from the shoulder (0) along +z: the sleeve (or bare forearm), the cuff, the bare hand at OwnArmLength.
    // flat: the hand flat (on the ice), else a fist round a snowball
    const float OwnArmLength = 0.46f, IceArmLength = 0.66f;
    Mesh OwnArmMesh(bool flat, float L = OwnArmLength)
    {
        TvHuman.Look look = OwnLook();
        TvColor skin = look.skin, sleeve = look.sleeves == 2 ? look.top : look.skin, cuff = look.sleeves == 2 ? look.top2 : look.skin;
        var b = new TvShapeBuilder(new TvRandom(8));
        b.Limb(0f, 0f, 0f, 0f, 0f, L - 0.1f, 0.058f, 0.045f, 10, sleeve);
        b.Limb(0f, 0f, L - 0.1f, 0f, 0f, L - 0.075f, 0.047f, 0.046f, 10, cuff);
        b.Limb(0f, 0f, L - 0.075f, 0f, 0f, L - 0.03f, 0.036f, 0.034f, 10, skin);   // the wrist
        if (flat) b.Blob(1f, 0.05f, 0.022f, 0.06f, 0f, -0.005f, L + 0.02f, 0.05f, 1, false, skin);
        else b.Blob(1f, 0.045f, 0.04f, 0.05f, 0f, 0f, L + 0.01f, 0.05f, 1, false, skin);
        return TvWorldView.ToMesh(b.Done(), flat ? "Own arm (flat hand)" : "Own arm (fist)");
    }
}
