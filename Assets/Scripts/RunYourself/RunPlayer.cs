using System;
using System.Collections.Generic;
using UnityEngine;

// The runner the player is, seen through their own eyes (run-yourself game mode, RunSession).
// W A S D run (always flat out; slower with the map up), the mouse turns the head,
// Space jumps (stone walls, fences and fallen trunks: run into one without jumping and you fall).
// The speed follows the ground (RunTerrain, with the map's own terrain sliders) and the slope (the game's slope model,
// TerrainSpeedModel), and the whole game runs RunSettings.GameSpeed times quicker than real life.
// The map in the hand (RunMap) shakes with Shake: more the quicker the runner goes, downhill and on rough ground,
// less uphill and on a road. A tired runner (later in the race) stumbles more easily, above all fast downhill in
// rough ground or a thicket, and sometimes falls.
public class RunPlayer : MonoBehaviour
{
    // Real-life running speed (m/s) in white forest: the same as a 2D runner with 100 (TerrainSpeedModel), always
    public const float ForestSpeed = TerrainSpeedModel.Speed100;
    const float MapUpSpeed = 0.6f;       // of the speed, with the map held up
    // Half the runner's width: shoulder to shoulder about half a metre (2026-11-27: was 0.3, and with what the walls
    // and fences kept round them a gap between two walls that shows on the map was shut)
    const float Reach = 0.25f;
    const float EyeHeight = 1.68f;

    public RunWorld world;
    public RunTerrain terrain;
    public RunSounds sounds;
    public Camera cam;

    public double e, n;                  // where the runner is, on the map
    public float yaw;                    // degrees; 0 = north, 90 = east
    public float pitch;                  // degrees; positive = looking down
    public float speed;                  // real-life m/s; the runner moves GameSpeed times this
    public float gameSpeed = 3f;
    public bool controlsOn;              // off before the start and after the finish
    public bool mapUp;                   // RunMap: the map is held up (a little slower)
    public bool lookHeld;
    public bool inputOff;                // a menu or window is open: no keys                // RunMap: the mouse moves the map, not the head
    // The heading turns a little by itself (RunDrift); null or driftOn false: the runner holds the way exactly
    public RunDrift drift;
    public bool driftOn = true;
    public float raceSeconds;            // the race clock (real-life seconds), kept by RunSession
    public float distance;               // metres run

    public RunTerrain.Ground ground;
    public float gradient;               // rise per metre in the way the runner moves
    public float fatigue;                // 0 fresh .. 1 tired (late in the race)
    public float Shake { get; private set; }
    public float StepPhase { get; private set; }
    public float Jolt;                   // a knock to the map hand (landing, stumbling); RunMap lets it die away
    public float Effort { get; private set; }
    public bool Fallen => fallTimer > 0f;
    public bool Airborne => airborne;
    // Watching another runner after the finish (RunSpectate): the place and head are set from outside, nothing moves
    // by itself; the eyes bob with the other runner's speed
    public bool puppet;
    // Snow (RunSessionSnow): hit by a snowball, the runner runs at this share of its speed for a few seconds; bent down
    // making a snowball (0..1) it stands still and the eyes go down towards the snow
    public float slowFactor = 1f;
    public float speedCap = float.MaxValue;   // real-life m/s at most (making a snowball slows the runner down to it)
    public float crouch;
    public float lookScale = 1f;         // the mouse turns the head slower when the view is zoomed in (RunSessionGuess)
    public float puppetSpeed;
    public bool puppetFallen;
    // Through the ice (RunSessionIce): held still in the water or climbing out; the eyes lowered (metres), tipped down
    // and rolled (degrees) from outside
    public bool held;
    public bool eyesHeld;                // the lamp being mended (RunSessionLamp): it steers where the eyes look
    public float eyeDrop, eyePitch, eyeRoll;
    // Led to a place (map metres) at a walk, without the keys: to the lantern on the ground (RunSessionLamp). It goes round
    // what is in the way as the runner always does, and slows down as it gets there
    public bool led;
    public double ledE, ledN;
    public float ledStop;                // metres from the place where it stops
    const float LedPace = 0.65f;         // real-life m/s (the race runs gameSpeed times as fast)

    // Mass start: where the other runners are (map metres), so nobody runs through anyone
    public readonly List<Vector2> others = new List<Vector2>();
    const float BodyReach = 0.32f;

    // Called for every bit of the way the runner moves, so the punching units can be checked along it
    public Action<double, double, double, double> Moved;

    // Running as a card (null: as oneself): its speed, how long it lasts, and what its technique does to the map and compass
    public RunCardBody body;
    public RunSkill skill;
    // How fast the runner goes at best in white forest, real-life m/s
    float Top => body != null ? ForestSpeed * body.SpeedOn(1f) : ForestSpeed;

    float moveDirX, moveDirZ = 1f;
    // Up on a tunnel's roof (the road over it), not in the tunnel below (2026-11-23, Anders: two levels, the tunnel
    // only straight through, the road over it)
    bool overTunnel;
    // The height of the ground under the runner's feet, on the level it runs on (on a bridge or under it)
    public bool OverTunnel => overTunnel;
    // Someone else's eyes (puppet), or back at the runner's own place
    public void SetOver(bool over) => overTunnel = over;
    public float FeetY => world.GroundY(e, n, overTunnel);
    // How the runner moves in the scene (scene metres a second, level)
    public Vector3 Velocity => new Vector3(moveDirX, 0f, moveDirZ) * speed * gameSpeed;
    float jumpY, jumpV;
    bool airborne, manualJump;
    float fallTimer, fallLength = 1f;
    float stumbleTimer;
    // After landing from a jump: a moment to find the stride again (slower, no new jump yet)
    float landTimer;
    float cliffTimer;                    // after getting over a small cliff: no new landing for a moment
    float lastStep;
    System.Random random;

    public static RunPlayer Create(RunWorld world, RunTerrain terrain, RunSounds sounds, double e, double n, float yaw, int seed)
    {
        RunPlayer p = new GameObject("Run player").AddComponent<RunPlayer>();
        p.world = world;
        p.terrain = terrain;
        p.sounds = sounds;
        p.e = e;
        p.n = n;
        p.yaw = yaw;
        p.random = new System.Random(seed);
        p.gameSpeed = RunSettings.GameSpeed;

        p.cam = new GameObject("Run camera").AddComponent<Camera>();
        p.cam.transform.SetParent(p.transform, false);
        p.cam.clearFlags = CameraClearFlags.SolidColor;
        p.cam.backgroundColor = RunWorld.SkyColor;
        p.cam.nearClipPlane = 0.12f;
        p.cam.farClipPlane = world.ViewDistance + 20f;
        p.cam.fieldOfView = 62f;
        p.cam.depth = 5;
        p.cam.allowHDR = false;
        p.cam.allowMSAA = world.Msaa > 1;
        p.cam.renderingPath = RenderingPath.Forward;
        p.cam.useOcclusionCulling = false;
        p.overTunnel = world.OnRoof(e, n) && world.Tunnel(e, n).inside;
        p.PlaceCamera(0f);
        return p;
    }

    // Put somewhere else, standing still ("Where did you start?": the round's start, and back to it)
    public void Place(double atE, double atN, float look)
    {
        e = atE;
        n = atN;
        yaw = look;
        pitch = 0f;
        speed = 0f;
        gradient = 0f;
        jumpY = jumpV = 0f;
        airborne = manualJump = false;
        overTunnel = world.OnRoof(e, n) && world.Tunnel(e, n).inside;
        fallTimer = stumbleTimer = landTimer = 0f;
        Jolt = 0f;
        world.SetPlayer(e, n);
        PlaceCamera(0f);
    }

    // ---- Every frame (RunSession calls it) ----

    public void Tick(float dt)
    {
        dt = Mathf.Min(dt, 0.05f);
        ground = terrain.At(e, n);
        if (world != null && world.PavedAt(e, n)) terrain.OnDrawnPaving(ref ground);
        fatigue = Mathf.Clamp01((raceSeconds / 60f / (body != null ? body.Lasts : 1f) - 6f) / 45f);
        if (puppet)
        {
            speed = puppetSpeed;
            airborne = false;
            jumpY = 0f;
            ShakeAndBreath(dt);
            PlaceCamera(dt);
            world.SetPlayer(e, n);
            return;   // (their own technique is not shown to who watches: the skill stands still)
        }

        Look();
        float before = distance;
        Move(dt);
        Drift(distance - before);
        Vertical(dt);
        Stumbling(dt);
        ShakeAndBreath(dt);
        PlaceCamera(dt);
        if (skill != null) skill.Step(dt, yaw, speed / (Top * MapUpSpeed), mapUp);
        world.SetPlayer(e, n);
    }

    void Look()
    {
        if (Cursor.lockState != CursorLockMode.Locked || lookHeld || eyesHeld || Fallen) return;
        float s = RunSettings.MouseSpeed * lookScale;
        yaw = Mathf.Repeat(yaw + Input.GetAxisRaw("Mouse X") * s, 360f);
        pitch = Mathf.Clamp(pitch - Input.GetAxisRaw("Mouse Y") * s, -75f, 80f);
    }

    // Off the way a little, by the metres just run (RunDrift). Not when something else moves the runner or its eyes
    void Drift(float metres)
    {
        if (!Drifts) return;
        yaw = Mathf.Repeat(yaw + drift.Turn(metres, RunDrift.Ground(ground.surface, ground.rough), fatigue, mapUp || lookHeld), 360f);
    }

    bool Drifts => drift != null && driftOn && controlsOn && !led && !held && !eyesHeld && !Fallen && !airborne && !overTunnel;

    void Move(float dt)
    {
        int fwd = 0, side = 0;
        bool keys = controlsOn && !Fallen && !inputOff && !held && !led;
        if (keys)
        {
            if (KeyBinds.Held(KeyBinds.Act.RunForward)) fwd++;
            if (KeyBinds.Held(KeyBinds.Act.RunBack)) fwd--;
            if (KeyBinds.Held(KeyBinds.Act.RunRight)) side++;
            if (KeyBinds.Held(KeyBinds.Act.RunLeft)) side--;
        }
        bool wish = fwd != 0 || side != 0;
        if (wish)
        {
            float a = (yaw + Mathf.Atan2(side, fwd) * Mathf.Rad2Deg) * Mathf.Deg2Rad;
            moveDirX = Mathf.Sin(a);
            moveDirZ = Mathf.Cos(a);
        }
        float ledLeft = 0f;
        if (led && !Fallen && !held)
        {
            double le = ledE - e, ln = ledN - n, ld = Math.Sqrt(le * le + ln * ln);
            ledLeft = (float)ld - ledStop;
            if (ledLeft > 0f)
            {
                wish = true;
                fwd = 1;
                moveDirX = (float)(le / ld);
                moveDirZ = (float)(ln / ld);
            }
        }

        // The slope the way the runner goes, over 6 m so bumps and the steps of cliffs don't count
        float y1 = world.GroundY(e + moveDirX * 3.0, n + moveDirZ * 3.0, overTunnel), y0 = world.GroundY(e - moveDirX * 3.0, n - moveDirZ * 3.0, overTunnel);
        gradient = Mathf.Lerp(gradient, Mathf.Clamp((y1 - y0) / 6f / RunSettings.Hills, -1.2f, 1.2f), 0.25f);   // the real slope: the hills are drawn higher (RunSettings.Hills) to be seen

        float target = 0f;
        if (wish)
        {
            float dirFactor = fwd > 0 ? (side != 0 ? 0.95f : 1f) : fwd < 0 ? 0.45f : 0.6f;
            target = ForestSpeed * GroundSpeed(ground, gradient) * dirFactor
                     * (mapUp ? MapUpSpeed : 1f);   // reading the map: you can't run fast and read (Anders, 2026-11-19)
            if (body != null) target *= body.SpeedOn(ground.speed);
            if (stumbleTimer > 0f) target *= 0.4f;
            target *= slowFactor;
            target = Mathf.Min(target, speedCap);
            if (led) target = Mathf.Min(LedPace, 0.12f + ledLeft * 0.8f);
            // Bent down for a snowball: on the move, a little slower (2026-12-17, Anders: "inte stanna upp helt, utan
            // man ska kunna göra en snöboll i farten")
            if (crouch > 0.05f) target *= 1f - 0.25f * crouch;
            if (landTimer > 0f) target *= LandStride;
        }
        float rate = target > speed ? 6f : 11f;     // real-life m/s gained or lost per (real) second
        // In the air nobody pushes off: no quicker downhill or onto a road, only what the jump began with, slowly
        // lost (2026-12-06, Anders: jumping all the time was quicker downhill, on roads, even uphill)
        if (airborne)
        {
            target = Mathf.Min(target, speed);
            rate = 2f;
        }
        speed = Mathf.MoveTowards(speed, target, rate * dt);
        if (Fallen || held) speed = 0f;
        OutOfHole(wish && target > 0.1f, dt);
        if (speed < 0.01f) return;

        // The way in small steps, so nothing thin is jumped over between two frames
        float total = speed * gameSpeed * dt;
        int parts = Mathf.Max(1, Mathf.CeilToInt(total / 0.35f));
        float step = total / parts;
        for (int i = 0; i < parts && !Fallen; i++)
        {
            double ne = e + moveDirX * step, nn = n + moveDirZ * step;
            if (terrain.Crosses(e, n, ne, nn, out float hurdle, out bool wall, out _))
            {
                if (wall)
                {
                    speed *= 0.3f;
                    break;
                }
                if (jumpY < hurdle * 0.55f)
                {
                    if (speed > Top * 0.35f)
                    {
                        // Without Space the runner jumps by itself, but may catch a foot and fall; Space is always
                        // clean (2026-11-19, Anders: at 4 x speed it was too hard to time)
                        if (!manualJump && random.NextDouble() < 0.1 + 0.15 * fatigue + 0.1 * Mathf.Clamp01(hurdle - 0.6f))
                        {
                            Fall(0.9f);
                            break;
                        }
                        // Without Space the stride breaks before the jump: clearly dearer than a jump on Space
                        // (2026-12-06, Anders: timing Space must pay off)
                        if (!airborne) speed *= AutoHopSpeed;
                        Hop(hurdle);
                    }
                    else
                    {
                        // Slowly: climbs over
                        Jolt = Mathf.Max(Jolt, 0.3f);
                        speed = Mathf.Min(speed, Top * 0.25f);
                    }
                }
            }
            if (MapBlocked(ne, nn) || TunnelBlocks(e, n, ne, nn))
            {
                // Slide along whatever is in the way: first a little to either side of the way the runner goes, then
                // more, so a slanting wall or the corner of a gap's end leads the runner along and into the gap
                // (2026-11-27, Anders: one got stuck at a narrow opening). Only straight north-south or east-west
                // before, which stopped the runner at every wall that is not.
                if (!Slide(ref ne, ref nn, step))
                {
                    speed *= 0.3f;
                    break;
                }
            }
            float feet = world.GroundY(e, n, overTunnel);
            double freeE = ne, freeN = nn;
            float deep = world.PushOut(ref ne, ref nn, Reach, feet);
            // Round a trunk or a stone: the runner comes out of it turned a little to that side
            if (Drifts) drift.Pushed((float)((ne - freeE) * moveDirZ - (nn - freeN) * moveDirX), RunDrift.Ground(ground.surface, ground.rough));
            if (deep > 0.08f)
            {
                // Into a corner too narrow to stand in: no further (one already in it may still get out of it)
                double se = e, sn = n;
                if (world.PushOut(ref se, ref sn, Reach, feet) <= deep)
                {
                    speed *= 0.3f;
                    break;
                }
            }
            foreach (Vector2 o in others)
            {
                double ox = ne - o.x, oz = nn - o.y, d2 = ox * ox + oz * oz, r = BodyReach * 2f;
                if (d2 >= r * r) continue;
                double d = Math.Sqrt(d2);
                if (d < 1e-4) { ox = moveDirZ; oz = -moveDirX; d = 1; }
                ne = o.x + ox / d * r;
                nn = o.y + oz / d * r;
            }
            if (MapBlocked(ne, nn) || TunnelBlocks(e, n, ne, nn)) break;
            // Pushed aside by a wall or another runner: never over a line nobody may cross
            bool crossed = terrain.Crosses(e, n, ne, nn, out _, out bool over, out bool smallCliff);
            if (crossed && over) break;
            if (world.IntoWall(e, n, ne, nn, feet)) break;
            if (crossed && smallCliff && cliffTimer <= 0f)
            {
                // A passable cliff: down it is a jump and a hard landing (fast, you may fall), up it is a slow
                // climb, safer than going down (2026-11-19, Anders). Only when the runner really gets over, and once: a
                // runner held back at its edge got a new jolt every frame, and the hands shook wildly (2026-12-29, Anders)
                float drop = world.GroundY(e, n) - world.GroundY(ne + moveDirX * 0.8, nn + moveDirZ * 0.8);
                if (Mathf.Abs(drop) > 0.6f) cliffTimer = 0.5f;
                if (drop > 0.6f)
                {
                    Jolt += 1.4f;
                    sounds.Land(Heard);
                    if (speed > Top * 0.7f && random.NextDouble() < 0.2 + 0.3 * fatigue) Fall(0.9f);
                    else speed *= 0.6f;
                }
                else if (drop < -0.6f)
                {
                    Jolt += 0.5f;
                    speed = Mathf.Min(speed, Top * 0.2f);
                }
            }
            // On whichever level there is nearest the runner's feet: on a bridge its deck, under it the ground
            LevelAt(ne, nn, world.GroundY(e, n, overTunnel), out overTunnel);
            double de = ne - e, dn = nn - n;
            double pe = e, pn = n;
            e = ne;
            n = nn;
            distance += (float)Math.Sqrt(de * de + dn * dn);
            Moved?.Invoke(pe, pn, e, n);
        }
    }

    // A free step from (e, n) turned away from the way the runner goes, shorter the more it turns, the smallest turn
    // first. At most 60 degrees: a runner going straight at a wall stops there (or slides north-south/east-west)
    // What the map blocks (walls, fences, houses on its cells), where it stands in the 3D world: on the ground there
    // (under a bridge's opening the land, on the deck the deck), as high as it is built. A wall down under a bridge does
    // not reach up to a runner on the deck, so it no longer makes the runner slide aside, slowed, at every one of them
    // (2026-12-18, Anders on ML test: "man puttas åt sidorna ... de murarna ska inte sticka upp och orsaka någonting på
    // toppen av bron"); a wall drawn on the bridge itself stands on the deck and still blocks.
    bool MapBlocked(double te, double tn)
    {
        if (world == null) return terrain.Blocked(te, tn, Reach);
        // (one that stands in the water already may walk out of it)
        if (!overTunnel && world.InLake(te, tn) && !world.InLake(e, n)) return true;
        float feet = world.GroundY(e, n, overTunnel), ground = world.GroundY(te, tn);
        return terrain.Blocked(te, tn, Reach, h => ground + h > feet + 0.3f);
    }

    // ---- Never stuck in a hole (2026-12-27, Anders on the ML test map: "see to it that one can never get stuck") ----
    // The ground has no holes of its own (TvWorldBuilder.FillHoles), but at the foot of high walls, between a wall and a
    // bank, there may be a spot one can drop into and that is too steep to climb out of. A runner who has tried to run
    // for a while and got nowhere, and who really is shut in (no way to anywhere 12 metres off by the runner's own
    // steps), climbs back up to where it came from. Never forward, so nobody gets past a wall that way.
    const float StuckSeconds = 2f, StuckMeters = 1.5f, FreeMeters = 12f;
    readonly List<(double e, double n, bool over)> trail = new List<(double, double, bool)>();
    double stuckE = double.MaxValue, stuckN;
    float stuckFor;

    void OutOfHole(bool trying, float dt)
    {
        if (world == null || airborne || Fallen) return;
        double de = e - stuckE, dn = n - stuckN;
        if (de * de + dn * dn > StuckMeters * StuckMeters)
        {
            stuckE = e;
            stuckN = n;
            stuckFor = 0f;
            trail.Add((e, n, overTunnel));
            if (trail.Count > 60) trail.RemoveRange(0, 20);
            return;
        }
        if (trying) stuckFor += dt;
        if (stuckFor < StuckSeconds) return;
        stuckFor = 0f;
        if (!ShutIn(e, n, overTunnel)) return;
        for (int i = trail.Count - 1; i >= 0; i--)
        {
            var t = trail[i];
            if (ShutIn(t.e, t.n, t.over)) continue;
            trail.RemoveRange(i + 1, trail.Count - i - 1);
            e = t.e;
            n = t.n;
            overTunnel = t.over;
            speed = 0f;
            stuckE = e;
            stuckN = n;
            return;
        }
    }

    // No way from here to anywhere FreeMeters off, by the steps a runner can take
    bool ShutIn(double fromE, double fromN, bool fromOver)
    {
        double keepE = e, keepN = n;
        bool keepOver = overTunnel;
        const float Step = 0.3f;
        const double Cell = 0.25;
        var seen = new HashSet<(int, int, bool)>();
        // (the newest first: on open ground it is 12 m off after a few tries)
        var queue = new Stack<(double e, double n, bool over)>();
        queue.Push((fromE, fromN, fromOver));
        bool shut = true;
        while (queue.Count > 0 && shut)
        {
            var at = queue.Pop();
            for (int d = 0; d < 12; d++)
            {
                double a = d * Math.PI / 6.0, ne = at.e + Math.Sin(a) * Step, nn = at.n + Math.Cos(a) * Step;
                e = at.e;
                n = at.n;
                overTunnel = at.over;
                if (MapBlocked(ne, nn) || TunnelBlocks(e, n, ne, nn)) continue;
                if (terrain.Crosses(e, n, ne, nn, out _, out bool wall, out _) && wall) continue;
                float feet = world.GroundY(e, n, overTunnel);
                // (the same as a step in Move: neither into a corner too narrow to stand in nor through a house's wall. Without
                // it one shut in by a house's walls counted as free and stayed there, 2026-12-31)
                float deep = world.PushOut(ref ne, ref nn, Reach, feet);
                if (deep > 0.08f)
                {
                    double se = e, sn = n;
                    if (world.PushOut(ref se, ref sn, Reach, feet) <= deep) continue;
                }
                if (MapBlocked(ne, nn) || TunnelBlocks(e, n, ne, nn)) continue;
                if (world.IntoWall(e, n, ne, nn, feet)) continue;
                LevelAt(ne, nn, feet, out bool over);
                double fe = ne - fromE, fn = nn - fromN;
                if (fe * fe + fn * fn > FreeMeters * FreeMeters) { shut = false; break; }
                if (seen.Add(((int)Math.Floor(fe / Cell), (int)Math.Floor(fn / Cell), over))) queue.Push((ne, nn, over));
            }
        }
        e = keepE;
        n = keepN;
        overTunnel = keepOver;
        return shut;
    }

    static readonly float[] SlideAngles = { 20f, -20f, 40f, -40f, 60f, -60f };

    bool Slide(ref double ne, ref double nn, float step)
    {
        foreach (float a0 in SlideAngles)
        {
            float a = a0 * Mathf.Deg2Rad, c = Mathf.Cos(a), s = Mathf.Sin(a);
            float dx = moveDirX * c + moveDirZ * s, dz = -moveDirX * s + moveDirZ * c;
            double te = e + dx * step * c, tn = n + dz * step * c;
            if (MapBlocked(te, tn) || TunnelBlocks(e, n, te, tn)) continue;
            if (terrain.Crosses(e, n, te, tn, out _, out bool wall, out _) && wall) continue;
            ne = te;
            nn = tn;
            return true;
        }
        // Straight north-south or east-west, as before
        if (!MapBlocked(ne, n) && !TunnelBlocks(e, n, ne, n)) { nn = n; return true; }
        if (!MapBlocked(e, nn) && !TunnelBlocks(e, n, e, nn)) { ne = e; return true; }
        return false;
    }

    // Two levels, by one rule (2026-12-18, Anders on the ML test bridge: "det ska inte finnas osynliga murar ... ändra
    // från grunden"). Where a tunnel, a bridge's opening or a hall is, a point has two levels one can stand on: the ground
    // (in the tunnel, under the bridge) and the roof (the street or the deck over it). The runner always stands on the
    // one nearest its feet, and a step is taken only if that level goes on smoothly from where it stands. So nobody goes
    // up or down through a bridge, off its edge or up a tunnel's wall, and nothing else stops a runner: no rule about
    // mouths, sides or which tunnel's band a point lies in (before, those rules read the land 12 m under the bridge over
    // the piers between its openings and stopped the runner there, and stopped it dead at every change between them).

    // The level at a point nearest the height y (upper: the roof's)
    public float LevelAt(double pe, double pn, float y, out bool upper)
    {
        upper = false;
        float ground = world.GroundY(pe, pn);
        RunWorld.TunnelSpot s = world.Tunnel(pe, pn);
        if (!s.inside) return ground;
        float roof = world.GroundY(pe, pn, true);
        // Over a deck's passage walls there is only the roof's level (2026-12-04, Ängaryd)
        if ((s.deck && s.edge) || Mathf.Abs(roof - y) < Mathf.Abs(ground - y))
        {
            upper = true;
            return roof;
        }
        return ground;
    }

    // Most the level may change in one step by a tunnel, a bridge or a hall (the way is taken in steps of at most
    // 0.35 m): never a wall nor a bridge's height. (Elsewhere a small cliff is jumped down, RunTerrain.Crosses)
    const float LevelStep = 1.2f;

    bool TunnelBlocks(double ae, double an, double be, double bn)
    {
        float feet = world.GroundY(ae, an, overTunnel);
        float there = LevelAt(be, bn, feet, out bool up);
        RunWorld.TunnelSpot b = world.Tunnel(be, bn);
        // Out of bounds drawn over a hall: never onto it on the street over the hall's roof; its floor under it is open
        // (2026-12-10, Anders on the ML test map). The same over a forest map's tunnel (2026-12-12, Bondberget)
        if (up && b.inside && (b.hall ? terrain.StreetClosed(be, bn) || terrain.HouseOver(be, bn) : terrain.RoofClosed(be, bn))) return true;
        // Off an underpass hall's roof into an entrance's way, which is open to the sky (2026-12-10, Bergen)
        RunWorld.TunnelSpot a = world.Tunnel(ae, an);
        if (overTunnel && a.hall && b.inside && !b.hall) return true;
        // Onto an out-of-bounds area in the strip beside a tunnel (one that stands in it already may walk out)
        if (!b.inside && terrain.ClosedBesideTunnel(be, bn) && !(!a.inside && terrain.ClosedBesideTunnel(ae, an))) return true;
        // The same into the house over the tunnel, beside the way through it
        if (!b.inside && terrain.HouseBesideTunnel(be, bn) && !(!a.inside && terrain.HouseBesideTunnel(ae, an))) return true;
        if ((a.between || b.between || a.inside || b.inside) && Mathf.Abs(there - feet) > LevelStep) return true;
        // A wall's height within a metre ahead, on the level nearest: so short steps (running slowly) never climb a wall
        // bit by bit up the 1 m ground grid's slope at its foot, nor walk down beside a tunnel's tags (2026-11-28,
        // 2026-12-03, 2026-12-08). Only ahead: a drop behind (the deck's edge one turns away from) stops nobody
        double se = be - ae, sn = bn - an, sl = Math.Sqrt(se * se + sn * sn);
        if (sl < 1e-6) return false;
        float ahead = LevelAt(be + se / sl * 0.6, bn + sn / sl * 0.6, there, out _);
        // A passable cliff may be higher than that: the map lets a runner over it (2026-12-29: those over 1.8 m stopped the
        // runner at the edge, both ways)
        if (!a.inside && !a.between && !b.inside && !b.between && terrain.BySmallCliff(be, bn)) return false;
        // On an underpass hall's floor more strictly: never up the wall round it (2026-12-08, Bergen)
        float wall = !up && (a.hall || b.hall) ? 0.6f : 1.8f;
        return Mathf.Abs(ahead - feet) > wall;
    }

    // The ground's speed with the slope: on stairs as quick as a road going up, but slow going down
    // (SymbolRules.StairsDownSpeed, whatever the slope; the same rule as the 2D grid's StairsSlopes)
    public static float GroundSpeed(RunTerrain.Ground g, float gradient)
    {
        if (g.stairs && gradient < -0.008f) return g.speed * (MapImport.SymbolRules.StairsDownSpeed / MapImport.SymbolRules.StairsSpeed);
        // (Stairs up keep at least 0.3 of the speed, as before the new uphill table: steps are steep but easy)
        if (g.stairs && gradient > 0f) return g.speed * Mathf.Max(0.3f, SlopeFactor(gradient, g.rough));
        return g.speed * SlopeFactor(gradient, g.rough);
    }

    // The slope: the same as in 2D
    public static float SlopeFactor(float gradient, float rough) => TerrainSpeedModel.SlopeFactor(gradient, rough);

    // A jump by itself over something in the way: just high enough
    void Hop(float hurdle)
    {
        if (airborne) return;
        airborne = true;
        jumpV = Mathf.Sqrt(2f * 9.81f * Mathf.Max(0.3f, hurdle * 0.6f));
        jumpY = 0.01f;
    }

    // What a jump costs (2026-12-06, Anders: jumping all the time was quicker than running). A jump in running is
    // never free: the push-off breaks the stride, the landing brakes, and it takes a few steps to find the stride
    // again. So jumping only pays to get over something, and jumping all the time is clearly slower than running.
    const float AutoHopSpeed = 0.75f;    // speed kept at a jump by itself (no Space) over a fence, wall or log
    const float TakeOffSpeed = 0.9f;     // speed kept at the push-off of a jump on Space
    const float LandSpeed = 0.88f;       // speed kept at landing (any jump)
    const float LandStride = 0.85f;      // top speed while finding the stride again after landing
    const float LandTime = 0.35f;        // real seconds; no new jump on Space until it is over

    void Vertical(float dt)
    {
        if (landTimer > 0f) landTimer -= dt;
        if (cliffTimer > 0f) cliffTimer -= dt;
        if (controlsOn && !Fallen && !held && !led && !airborne && !inputOff && landTimer <= 0f && KeyBinds.Down(KeyBinds.Act.Jump))
        {
            airborne = true;
            manualJump = true;
            jumpV = 3.7f;
            speed *= TakeOffSpeed;
        }
        if (!airborne) return;
        jumpV -= 9.81f * dt;
        jumpY += jumpV * dt;
        if (jumpY <= 0f)
        {
            jumpY = 0f;
            airborne = false;
            bool wasManual = manualJump;
            manualJump = false;
            Jolt += 0.7f;
            sounds.Land(Heard);
            speed *= LandSpeed;
            landTimer = LandTime;
            // Landing is where a jump goes wrong: downhill, in rough ground and tired far more often. In the air
            // nobody stumbles, so without this a runner who jumped all the time never stumbled at all.
            if (wasManual && controlsOn && stumbleTimer <= 0f)
            {
                float chance = 0.03f + 0.3f * Mathf.Clamp01(-gradient * 3f) + 0.12f * Mathf.Clamp01(ground.rough - 1f) + 0.1f * fatigue;
                if (random.NextDouble() < chance) Stumble();
            }
        }
    }

    public void Fall(float seconds)
    {
        if (Fallen || held) return;
        fallTimer = fallLength = seconds;
        speed = 0f;
        airborne = false;
        manualJump = false;
        jumpY = 0f;
        Jolt += 2.5f;
        sounds.Groan();
    }

    // Stumbling: almost never early in the race; tired, fast, downhill and in rough ground far more often
    void Stumbling(float dt)
    {
        if (fallTimer > 0f) fallTimer -= dt;
        if (stumbleTimer > 0f) stumbleTimer -= dt;
        if (!controlsOn || Fallen || held || led || airborne || stumbleTimer > 0f) return;
        float tired = 0.03f + fatigue;
        float down = 1f + Mathf.Clamp(-gradient, 0f, 0.5f) * 10f;
        float rough = ground.rough * ground.rough;
        float fast = Mathf.Pow(Mathf.Clamp01(speed / (Top * 1.1f)), 3f);
        float perSecond = 0.02f * tired * down * rough * fast;
        if (random.NextDouble() >= perSecond * dt) return;
        Stumble();
    }

    // A stumble (sometimes a fall): while running, or landing from a jump
    void Stumble()
    {
        float fallChance = 0.2f + 0.45f * Mathf.Clamp01(-gradient * 4f) * fatigue + 0.15f * Mathf.Clamp01(ground.rough - 1f);
        if (random.NextDouble() < fallChance)
        {
            Fall(0.8f + (float)random.NextDouble() * 0.3f);   // quick (2026-11-19, Anders: the fall took too long)
            return;
        }
        stumbleTimer = 0.5f;
        speed *= 0.45f;
        Jolt += 1.6f;
        sounds.Grunt();
    }

    // What the feet sound like: a ditch splashes too, but not under a road, a path or a bridge
    RunTerrain.Surface Heard =>
        ground.ditch && !overTunnel && ground.surface != RunTerrain.Surface.Road && ground.surface != RunTerrain.Surface.Path
        && ground.surface != RunTerrain.Surface.Paved ? RunTerrain.Surface.Water : ground.surface;

    void ShakeAndBreath(float dt)
    {
        float sf = Mathf.Clamp(speed / (ForestSpeed * 1.25f), 0f, 1.3f);
        float down = 1f + Mathf.Clamp(-gradient, 0f, 0.45f) * 4.5f;
        float up = 1f - Mathf.Clamp(gradient, 0f, 0.3f) * 1.6f;
        float target = speed > 0.2f ? (0.08f + Mathf.Pow(sf, 1.4f)) * down * up * ground.rough * (1f + 0.35f * fatigue) : 0f;   // standing: still hands
        if (airborne) target *= 0.6f;
        Shake = Mathf.Lerp(Shake, target, 1f - Mathf.Exp(-dt * 6f));
        Jolt = Mathf.Max(0f, Jolt - dt * 3f);

        sounds.Underfoot(Heard, !airborne && speed > 0.3f && !Fallen);
        // Steps: quicker the faster the runner goes
        if (!airborne && speed > 0.3f && !Fallen)
        {
            float cadence = (2.3f + 1.2f * Mathf.Clamp01(sf)) * (0.7f + 0.1f * gameSpeed);
            StepPhase += cadence * dt;
            float steps = Mathf.Floor(StepPhase * 2f);
            if (steps != lastStep)
            {
                lastStep = steps;
                sounds.Footstep(Heard, sf);
            }
        }

        float moving = speed > 0.3f ? 1f : 0f;
        float effortTarget = 0.18f + moving * (0.3f + 0.45f * sf + 2.5f * Mathf.Max(0f, gradient)) + 0.3f * fatigue;
        Effort = Mathf.MoveTowards(Effort, Mathf.Clamp01(effortTarget), dt * (effortTarget > Effort ? 0.25f : 0.08f));
        // No breathing sounds (2026-11-19, Anders: the breathing sounded like groaning). Effort is still kept.
    }

    // ---- The eyes ----

    float eyeGround, eyeLag;

    void PlaceCamera(float dt)
    {
        float groundY = world.GroundY(e, n, overTunnel);
        // Down or up a step in the ground (a cliff's edge) the eyes follow quickly but softly, not in one frame
        float change = groundY - eyeGround;
        if (dt <= 0f || Mathf.Abs(change) > 6f) eyeLag = 0f;
        else if (Mathf.Abs(change) > 0.25f) eyeLag = Mathf.Clamp(eyeLag - change, -1f, 3f);
        eyeGround = groundY;
        eyeLag *= Mathf.Exp(-12f * dt);
        float sf = Mathf.Clamp01(speed / (ForestSpeed * 1.25f));
        float bob = airborne ? 0f : (Mathf.Abs(Mathf.Sin(Mathf.PI * StepPhase * 2f)) - 0.5f) * 0.055f * sf;
        float sway = Mathf.Sin(Mathf.PI * StepPhase * 2f) * 0.6f * sf;
        float height = EyeHeight + jumpY + bob + eyeLag, extraPitch = 0f, roll = sway;
        if (Fallen)
        {
            // Down on the ground, then up again over the last 0.35 s
            float t = 1f - fallTimer / fallLength;
            float down = t < 0.15f ? t / 0.15f : fallTimer < 0.35f ? fallTimer / 0.35f : 1f;
            down = Mathf.SmoothStep(0f, 1f, down);
            height = Mathf.Lerp(EyeHeight, 0.5f, down);
            extraPitch = 50f * down;
            roll = 22f * down;
        }
        else if (puppet && puppetFallen)
        {
            height = 0.5f;
            extraPitch = 50f;
            roll = 22f;
        }
        else if (stumbleTimer > 0f)
        {
            float k = Mathf.Sin(Mathf.PI * (1f - stumbleTimer / 0.5f));
            height -= 0.18f * k;
            extraPitch = 14f * k;
            roll = 6f * k;
        }
        if (crouch > 0f)
        {
            float k = Mathf.SmoothStep(0f, 1f, crouch);
            height -= 0.85f * k;
            extraPitch += 38f * k;
        }
        height -= eyeDrop;
        extraPitch += eyePitch;
        roll += eyeRoll;
        float eye = groundY + height;
        if (!overTunnel) eye = Mathf.Min(eye, Mathf.Max(world.EyeUnder(e, n), groundY + 0.5f));
        transform.position = world.ToScene(e, n, eye);
        cam.transform.localRotation = Quaternion.Euler(Mathf.Clamp(pitch + extraPitch, -80f, 89f), yaw, -roll);
    }
}
