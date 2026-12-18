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
    // Real-life running speed (m/s) in white forest at the middle of every terrain slider: 3:58 min/km
    // (2026-11-19: was 3.4, then 3.8; Anders's courses still felt slow, he expects about 6 min/km over a whole course)
    public const float ForestSpeed = 4.2f;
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
    public float puppetSpeed;
    public bool puppetFallen;
    // Through the ice (RunSessionIce): held still in the water or climbing out; the eyes lowered (metres), tipped down
    // and rolled (degrees) from outside
    public bool held;
    public float eyeDrop, eyePitch, eyeRoll;

    // Mass start: where the other runners are (map metres), so nobody runs through anyone
    public readonly List<Vector2> others = new List<Vector2>();
    const float BodyReach = 0.32f;

    // Called for every bit of the way the runner moves, so the punching units can be checked along it
    public Action<double, double, double, double> Moved;

    float moveDirX, moveDirZ = 1f;
    // Up on a tunnel's roof (the road over it), not in the tunnel below (2026-11-23, Anders: two levels, the tunnel
    // only straight through, the road over it)
    bool overTunnel;
    // The height of the ground under the runner's feet, on the level it runs on (on a bridge or under it)
    public float FeetY => world.GroundY(e, n, overTunnel);
    // How the runner moves in the scene (scene metres a second, level)
    public Vector3 Velocity => new Vector3(moveDirX, 0f, moveDirZ) * speed * gameSpeed;
    float jumpY, jumpV;
    bool airborne, manualJump;
    float fallTimer, fallLength = 1f;
    float stumbleTimer;
    // After landing from a jump: a moment to find the stride again (slower, no new jump yet)
    float landTimer;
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
        p.PlaceCamera(0f);
        return p;
    }

    // ---- Every frame (RunSession calls it) ----

    public void Tick(float dt)
    {
        dt = Mathf.Min(dt, 0.05f);
        ground = terrain.At(e, n);
        if (world != null && world.PavedAt(e, n)) terrain.OnDrawnPaving(ref ground);
        fatigue = Mathf.Clamp01((raceSeconds / 60f - 6f) / 45f);
        if (puppet)
        {
            speed = puppetSpeed;
            airborne = false;
            jumpY = 0f;
            ShakeAndBreath(dt);
            PlaceCamera(dt);
            world.SetPlayer(e, n);
            return;
        }

        Look();
        Move(dt);
        Vertical(dt);
        Stumbling(dt);
        ShakeAndBreath(dt);
        PlaceCamera(dt);
        world.SetPlayer(e, n);
    }

    void Look()
    {
        if (Cursor.lockState != CursorLockMode.Locked || lookHeld || Fallen) return;
        float s = RunSettings.MouseSpeed;
        yaw = Mathf.Repeat(yaw + Input.GetAxisRaw("Mouse X") * s, 360f);
        pitch = Mathf.Clamp(pitch - Input.GetAxisRaw("Mouse Y") * s, -75f, 80f);
    }

    void Move(float dt)
    {
        int fwd = 0, side = 0;
        bool keys = controlsOn && !Fallen && !inputOff && !held;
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

        // The slope the way the runner goes, over 6 m so bumps and the steps of cliffs don't count
        float y1 = world.GroundY(e + moveDirX * 3.0, n + moveDirZ * 3.0, overTunnel), y0 = world.GroundY(e - moveDirX * 3.0, n - moveDirZ * 3.0, overTunnel);
        gradient = Mathf.Lerp(gradient, Mathf.Clamp((y1 - y0) / 6f / RunSettings.Hills, -1.2f, 1.2f), 0.25f);   // the real slope: the hills are drawn higher (RunSettings.Hills) to be seen

        float target = 0f;
        if (wish)
        {
            float dirFactor = fwd > 0 ? (side != 0 ? 0.95f : 1f) : fwd < 0 ? 0.45f : 0.6f;
            target = ForestSpeed * GroundSpeed(ground, gradient) * dirFactor
                     * (mapUp ? 0.6f : 1f);   // reading the map: you can't run fast and read (Anders, 2026-11-19)
            if (stumbleTimer > 0f) target *= 0.4f;
            target *= slowFactor;
            target = Mathf.Min(target, speedCap);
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
        if (speed < 0.01f) return;

        // The way in small steps, so nothing thin is jumped over between two frames
        float total = speed * gameSpeed * dt;
        int parts = Mathf.Max(1, Mathf.CeilToInt(total / 0.35f));
        float step = total / parts;
        for (int i = 0; i < parts && !Fallen; i++)
        {
            double ne = e + moveDirX * step, nn = n + moveDirZ * step;
            if (terrain.Crosses(e, n, ne, nn, out float hurdle, out bool wall, out bool smallCliff))
            {
                if (smallCliff)
                {
                    // A passable cliff: down it is a jump and a hard landing (fast, you may fall), up it is a slow
                    // climb, safer than going down (2026-11-19, Anders)
                    float drop = world.GroundY(e, n) - world.GroundY(ne + moveDirX * 0.8, nn + moveDirZ * 0.8);
                    if (drop > 0.6f)
                    {
                        Jolt += 1.4f;
                        sounds.Land(ground.surface);
                        if (speed > ForestSpeed * 0.7f && random.NextDouble() < 0.2 + 0.3 * fatigue)
                        {
                            Fall(0.9f);
                            break;
                        }
                        speed *= 0.6f;
                    }
                    else if (drop < -0.6f)
                    {
                        Jolt += 0.5f;
                        speed = Mathf.Min(speed, ForestSpeed * 0.2f);
                    }
                }
                if (wall)
                {
                    speed *= 0.3f;
                    break;
                }
                if (jumpY < hurdle * 0.55f)
                {
                    if (speed > ForestSpeed * 0.35f)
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
                        Jolt += 0.3f;
                        speed = Mathf.Min(speed, ForestSpeed * 0.25f);
                    }
                }
            }
            if (terrain.Blocked(ne, nn, Reach) || TunnelBlocks(e, n, ne, nn))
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
            world.PushOut(ref ne, ref nn, Reach);
            foreach (Vector2 o in others)
            {
                double ox = ne - o.x, oz = nn - o.y, d2 = ox * ox + oz * oz, r = BodyReach * 2f;
                if (d2 >= r * r) continue;
                double d = Math.Sqrt(d2);
                if (d < 1e-4) { ox = moveDirZ; oz = -moveDirX; d = 1; }
                ne = o.x + ox / d * r;
                nn = o.y + oz / d * r;
            }
            if (terrain.Blocked(ne, nn, Reach) || TunnelBlocks(e, n, ne, nn)) break;
            // Into a tunnel's inside from the road over it: up on its roof; from a mouth: in the tunnel
            RunWorld.TunnelSpot was = world.Tunnel(e, n), now = world.Tunnel(ne, nn);
            bool over = overTunnel;
            if (!now.inside) over = false;
            else if (!was.inside)
            {
                // On its roof or in it: whichever the runner's feet are nearer, coming from the ground beside it (from a
                // ramp onto a deck the side is no mouth either, and the runner was taken down into the passage and could
                // not get back to the ramp, 2026-12-04, Anders at Ängaryd)
                float feet = world.GroundY(e, n), floor = world.GroundY(ne, nn, false);
                // Over a deck's passage walls there is only the roof's level (a tie went to the floor, and the runner
                // was trapped on the slope there, 2026-12-04)
                over = (now.deck && now.edge) || Mathf.Abs(feet - now.roof) <= Mathf.Abs(feet - floor);
            }
            // Never through a bridge, down into the way under it or up out of it
            if (ThroughRoof(was, now, ne, nn, ref over))
            {
                speed *= 0.3f;
                break;
            }
            overTunnel = over;
            double de = ne - e, dn = nn - n;
            double pe = e, pn = n;
            e = ne;
            n = nn;
            distance += (float)Math.Sqrt(de * de + dn * dn);
            Moved?.Invoke(pe, pn, e, n);
        }
    }

    // Where the runner was about a metre ago, and how high (ThroughRoof)
    double markE, markN;
    float markY;

    // By a tunnel the runner's height never changes more than a storey's part in a metre: whatever the ground just there
    // looks like (an edge, a corner between two walls, a seam in the grid), someone up on a bridge stays up on it and someone
    // under it stays under it (2026-12-12, Anders: "en gång när jag sprang där uppe så ramlade jag ner i tunneln ... se till
    // till hundra procent att det inte går"). Over a tunnel the level is put right (over); elsewhere the step is not taken.
    // Measured from about a metre back too, so a runner who goes slowly does not slip down bit by bit.
    bool ThroughRoof(RunWorld.TunnelSpot was, RunWorld.TunnelSpot now, double ne, double nn, ref bool over)
    {
        const float InStep = 1.2f, InMetre = 1.7f;
        float feet = world.GroundY(e, n, overTunnel);
        double back = Math.Sqrt((ne - markE) * (ne - markE) + (nn - markN) * (nn - markN));
        if (back > 1.3)
        {
            markE = e; markN = n; markY = feet;
        }
        if (!was.inside && !now.inside && !was.between && !now.between) return false;
        float from = markY;
        bool Far(float y) => Mathf.Abs(y - feet) > InStep || Mathf.Abs(y - from) > InMetre;
        if (!Far(world.GroundY(ne, nn, over))) return false;
        if (!now.inside || Far(world.GroundY(ne, nn, !over))) return true;
        over = !over;
        return false;
    }

    // A free step from (e, n) turned away from the way the runner goes, shorter the more it turns, the smallest turn
    // first. At most 60 degrees: a runner going straight at a wall stops there (or slides north-south/east-west)
    static readonly float[] SlideAngles = { 20f, -20f, 40f, -40f, 60f, -60f };

    bool Slide(ref double ne, ref double nn, float step)
    {
        foreach (float a0 in SlideAngles)
        {
            float a = a0 * Mathf.Deg2Rad, c = Mathf.Cos(a), s = Mathf.Sin(a);
            float dx = moveDirX * c + moveDirZ * s, dz = -moveDirX * s + moveDirZ * c;
            double te = e + dx * step * c, tn = n + dz * step * c;
            if (terrain.Blocked(te, tn, Reach) || TunnelBlocks(e, n, te, tn)) continue;
            if (terrain.Crosses(e, n, te, tn, out _, out bool wall, out _) && wall) continue;
            ne = te;
            nn = tn;
            return true;
        }
        // Straight north-south or east-west, as before
        if (!terrain.Blocked(ne, n, Reach) && !TunnelBlocks(e, n, ne, n)) { nn = n; return true; }
        if (!terrain.Blocked(e, nn, Reach) && !TunnelBlocks(e, n, e, nn)) { ne = e; return true; }
        return false;
    }

    // A tunnel's walls: in the tunnel the runner goes only along it, on its roof not off over a mouth, and from the
    // ground before a mouth not up the wing walls onto the raised road (nor down them)
    bool TunnelBlocks(double ae, double an, double be, double bn)
    {
        RunWorld.TunnelSpot a = world.Tunnel(ae, an), b = world.Tunnel(be, bn);
        // Out of bounds drawn over a hall: never onto it on the street over the hall's roof; its floor under it is open
        // (2026-12-10, Anders on the ML test map). The same over a forest map's tunnel (2026-12-12, Bondberget)
        if (b.inside && (b.hall ? terrain.StreetClosed(be, bn) : terrain.RoofClosed(be, bn)))
        {
            bool onRoof = a.inside ? overTunnel
                : Mathf.Abs(world.GroundY(ae, an) - b.roof) <= Mathf.Abs(world.GroundY(ae, an) - world.GroundY(be, bn));
            if (onRoof) return true;
        }
        // On an underpass hall's floor (or in an entrance's way into it): never up the wall that stands round it, onto
        // the street's level (2026-12-08, Bergen: from the floor a runner walked up the 3 m wall and out over the street)
        // (Over a metre round the step, as below: the 1 m ground grid slopes up the wall's foot, and short steps each
        // rose less than the limit, so a runner climbed 2 m up into the wall)
        if (!overTunnel && a.inside && b.inside && (a.hall || b.hall))
        {
            double se = be - ae, sn = bn - an, sl = Math.Sqrt(se * se + sn * sn);
            if (sl < 1e-6) return false;
            se /= sl; sn /= sl;
            float here = world.GroundY(ae - se * 0.3, an - sn * 0.3), there = world.GroundY(be + se * 0.6, bn + sn * 0.6);
            return there - here > 0.6f || Mathf.Abs(world.GroundY(be, bn) - world.GroundY(ae, an)) > 0.8f;
        }
        // Over a deck's passage walls only at the roof's level: from the deck or the roof, never from the way under
        if (b.inside && b.deck && b.edge)
        {
            float from = a.inside && a.deck ? (overTunnel ? a.roof : world.GroundY(ae, an)) : world.GroundY(ae, an);
            return Mathf.Abs(from - b.roof) > 0.8f;
        }
        // Out of the passage under a deck, or off its roof: anywhere the ground is at the same level (the deck and the
        // ramp from the roof, the way out of a mouth from the floor), never down or up a wall
        if (a.inside && !b.inside && a.deck)
        {
            float level = overTunnel ? a.roof : world.GroundY(ae, an);
            return Mathf.Abs(world.GroundY(be, bn) - level) > 0.8f;
        }
        // Out of an underpass hall: from its roof onto the street at the roof's level, from its floor through an
        // entrance's way at the floor's; never off the roof down into an entrance's way, nor up a wall from the floor
        // (2026-12-10, Bergen: a runner on the street over the hall walked off the roof's edge into the north entrance)
        if (overTunnel && a.hall && b.inside && !b.hall) return true;   // off the roof into an entrance's open way
        if (a.inside && !b.inside && a.hall)
        {
            // (The roof's top where the runner stands: it follows the street, which slopes, so the hall's one roof
            // level was up to a metre off at its edge and stopped runners stepping off it onto the street)
            float level = world.GroundY(ae, an, overTunnel);
            return Mathf.Abs(world.GroundY(be, bn) - level) > 0.8f;
        }
        if (a.inside && !b.inside)
        {
            bool beside = a.BesideThis(be, bn);
            // Off the roof past a mouth onto ground at the roof's own level: the bridge's deck going on beyond a slanted
            // mouth, not a drop (2026-12-18, Anders on the ML test bridge: stuck at an invisible wall where a tunnel
            // under the bridge begins or ends, free again a step to the side)
            if (overTunnel && !beside) return Mathf.Abs(world.GroundY(be, bn) - world.GroundY(ae, an, true)) > 0.8f;
            return overTunnel ? !beside : beside;
        }
        if (!a.inside && !b.inside && a.between != b.between)
        {
            // The heights a metre either side of where the runner crosses the mouth's line, not just the two ends of
            // this one small step: the ground drops there over a metre's slope, and with short steps (running slowly)
            // each step dropped less than the limit, so a runner walked down beside the tags past the fences
            // (2026-11-28, Anders: on two-level maps)
            double de = be - ae, dn = bn - an, dl = Math.Sqrt(de * de + dn * dn);
            if (dl < 1e-6) return false;
            de /= dl; dn /= dl;
            // (each height on the level nearest the runner's feet: on a bridge's deck a point a metre ahead may lie over a
            // tunnel under it, whose floor is far below the deck the runner goes on; 2026-12-18, Anders on ML test)
            float feet = world.GroundY(ae, an, overTunnel);
            float Near(double pe, double pn)
            {
                float lo = world.GroundY(pe, pn), hi = world.GroundY(pe, pn, true);
                return Mathf.Abs(hi - feet) < Mathf.Abs(lo - feet) ? hi : lo;
            }
            float drop = Mathf.Abs(Near(be + de * 1.0, bn + dn * 1.0) - Near(ae - de * 1.0, an - dn * 1.0));
            return drop > 1.6f || Mathf.Abs(Near(be, bn) - Near(ae, an)) > 0.8f;
        }
        // Nobody jumps down off a deck, a ramp or a terrace, or climbs up one: where the ground drops sharply (a wall's
        // height in under a metre) the step is not taken (2026-12-03, Anders: from the ramp over the tunnel at Ängaryd
        // one could jump down on either side of the tags)
        if (!a.inside && !b.inside)
        {
            double se = be - ae, sn = bn - an, sl = Math.Sqrt(se * se + sn * sn);
            if (sl > 1e-6)
            {
                se /= sl; sn /= sl;
                // Just in front of an underpass hall: what lies ahead is its roof (from the street over its walls) or
                // its floor (from an entrance's way), whichever is at the runner's level (2026-12-08, Bergen: with the
                // ground cut clean along the outline, the floor ahead stopped a runner stepping onto the roof)
                // The same before any tunnel's roof, not only a hall's (2026-12-10, Anders: runners stopped on the slab
                // over a tunnel's wall, crossing it on the street: ahead lay its inside, whose ground is the floor)
                // Just off its roof onto the street, the same behind (2026-12-10, Bergen: a step off the roof's edge
                // looked back at the floor under it and was taken for a jump 5 m up)
                // Both measured from the runner's feet, not ahead from behind: on a bridge over the pier between two of
                // its openings both lie over an opening, and ahead was matched to the land 12 m under the bridge behind
                // before behind was put right, so the runner was stopped there for a jump down (2026-12-18, Anders on ML
                // test: stuck on the bridge, "läste tunnelgolvet 10 meter under bron")
                float feet = world.GroundY(ae, an, overTunnel);
                float Level(double pe, double pn)
                {
                    float y = world.GroundY(pe, pn, overTunnel);
                    if (overTunnel) return y;
                    RunWorld.TunnelSpot ts = world.Tunnel(pe, pn);
                    if (!ts.inside || ts.deck) return y;
                    float roof = world.GroundY(pe, pn, true);
                    return Mathf.Abs(roof - feet) < Mathf.Abs(y - feet) ? roof : y;
                }
                float here = Level(ae - se * 0.3, an - sn * 0.3), there = Level(be + se * 0.6, bn + sn * 0.6);
                if (Mathf.Abs(there - here) > 1.8f) return true;
                // By a tunnel the step itself too, as ThroughRoof would see it: off the corner of a bridge's deck the
                // point ahead may lie over the deck again while the step goes over the edge, and ThroughRoof stopped the
                // runner dead there instead of letting it slide along the edge (2026-12-18, ML test: "hackar")
                if ((a.between || b.between) && Mathf.Abs(Level(be, bn) - feet) > 1.2f) return true;
            }
        }
        return false;
    }

    // Speed compared with flat ground on a slope (positive = uphill). Uphill from the energy it costs (Minetti); downhill
    // a little quicker on a gentle slope, then slower the steeper it is, more so in rough ground, but never a crawl:
    // a steep clear-cut slope downhill is still run at more than half speed (2026-11-19, Anders' test).
    // The ground's speed with the slope: on stairs as quick as a road going up, but slow going down
    // (SymbolRules.StairsDownSpeed, whatever the slope; the same rule as the 2D grid's StairsSlopes)
    public static float GroundSpeed(RunTerrain.Ground g, float gradient)
    {
        if (g.stairs && gradient < -0.008f) return g.speed * (MapImport.SymbolRules.StairsDownSpeed / MapImport.SymbolRules.StairsSpeed);
        // (Stairs up keep at least 0.3 of the speed, as before the new uphill table: steps are steep but easy)
        if (g.stairs && gradient > 0f) return g.speed * Mathf.Max(0.3f, SlopeFactor(gradient, g.rough));
        return g.speed * SlopeFactor(gradient, g.rough);
    }

    public static float SlopeFactor(float gradient, float rough)
    {
        // Uphill (2026-12-17, Anders: the steepest hills went too fast, the middle ones too slow, the gentle ones a
        // little too slow too; it was the energy model, 0.3 from 30 % on): by hand, from a jog up a gentle rise to a
        // walk with the hands on the knees up the steepest
        if (gradient >= 0f) return Table(gradient, UpSlope, UpSpeed);
        float down = -gradient;
        if (down <= 0.08f) return 1f + down;                              // up to 8 % quicker
        if (down <= 0.18f) return 1.08f - (down - 0.08f) * 0.8f;          // back to flat speed at 18 %
        // (2026-12-17, Anders: steep downhill a little too slow: 0.8 instead of 1.1 a step, never under 0.55)
        float steep = (down - 0.18f) * (0.8f + 0.5f * Mathf.Max(0f, rough - 1f));
        return Mathf.Max(0.55f, 1f - steep);
    }

    static readonly float[] UpSlope = { 0f, 0.05f, 0.10f, 0.15f, 0.20f, 0.30f, 0.40f, 0.55f, 0.80f };
    static readonly float[] UpSpeed = { 1f, 0.92f, 0.82f, 0.71f, 0.61f, 0.43f, 0.29f, 0.19f, 0.13f };

    static float Table(float x, float[] xs, float[] ys)
    {
        if (x <= xs[0]) return ys[0];
        for (int i = 1; i < xs.Length; i++)
            if (x <= xs[i]) return Mathf.Lerp(ys[i - 1], ys[i], (x - xs[i - 1]) / (xs[i] - xs[i - 1]));
        return ys[ys.Length - 1];
    }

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
        if (controlsOn && !Fallen && !held && !airborne && !inputOff && landTimer <= 0f && KeyBinds.Down(KeyBinds.Act.Jump))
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
            sounds.Land(ground.surface);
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
        if (!controlsOn || Fallen || held || airborne || stumbleTimer > 0f) return;
        float tired = 0.03f + fatigue;
        float down = 1f + Mathf.Clamp(-gradient, 0f, 0.5f) * 10f;
        float rough = ground.rough * ground.rough;
        float fast = Mathf.Pow(Mathf.Clamp01(speed / (ForestSpeed * 1.1f)), 3f);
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

    void ShakeAndBreath(float dt)
    {
        float sf = Mathf.Clamp(speed / (ForestSpeed * 1.25f), 0f, 1.3f);
        float down = 1f + Mathf.Clamp(-gradient, 0f, 0.45f) * 4.5f;
        float up = 1f - Mathf.Clamp(gradient, 0f, 0.3f) * 1.6f;
        float target = speed > 0.2f ? (0.08f + Mathf.Pow(sf, 1.4f)) * down * up * ground.rough * (1f + 0.35f * fatigue) : 0f;   // standing: still hands
        if (airborne) target *= 0.6f;
        Shake = Mathf.Lerp(Shake, target, 1f - Mathf.Exp(-dt * 6f));
        Jolt = Mathf.Max(0f, Jolt - dt * 3f);

        // Steps: quicker the faster the runner goes
        if (!airborne && speed > 0.3f && !Fallen)
        {
            float cadence = (2.3f + 1.2f * Mathf.Clamp01(sf)) * (0.7f + 0.1f * gameSpeed);
            StepPhase += cadence * dt;
            float steps = Mathf.Floor(StepPhase * 2f);
            if (steps != lastStep)
            {
                lastStep = steps;
                sounds.Footstep(ground.surface, sf);
            }
        }

        float moving = speed > 0.3f ? 1f : 0f;
        float effortTarget = 0.18f + moving * (0.3f + 0.45f * sf + 2.5f * Mathf.Max(0f, gradient)) + 0.3f * fatigue;
        Effort = Mathf.MoveTowards(Effort, Mathf.Clamp01(effortTarget), dt * (effortTarget > Effort ? 0.25f : 0.08f));
        // No breathing sounds (2026-11-19, Anders: the breathing sounded like groaning). Effort is still kept.
    }

    // ---- The eyes ----

    void PlaceCamera(float dt)
    {
        float groundY = world.GroundY(e, n, overTunnel);
        float sf = Mathf.Clamp01(speed / (ForestSpeed * 1.25f));
        float bob = airborne ? 0f : (Mathf.Abs(Mathf.Sin(Mathf.PI * StepPhase * 2f)) - 0.5f) * 0.055f * sf;
        float sway = Mathf.Sin(Mathf.PI * StepPhase * 2f) * 0.6f * sf;
        float height = EyeHeight + jumpY + bob, extraPitch = 0f, roll = sway;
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
        transform.position = world.ToScene(e, n, groundY + height);
        cam.transform.localRotation = Quaternion.Euler(Mathf.Clamp(pitch + extraPitch, -80f, 89f), yaw, -roll);
    }
}
