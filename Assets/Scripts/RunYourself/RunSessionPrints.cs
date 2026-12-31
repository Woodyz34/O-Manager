using System.Collections.Generic;
using UnityEngine;

// The runners' footprints (2026-12-17 in the snow; 2026-12-30, Anders: nicer, and in mud too): where each foot is set down,
// and what the ground is like there. Drawn by RunPrints. One's own, and in a mass start the others': their way through a bog
// or the snow is seen, the same on every graphics level.
public partial class RunSession
{
    const float LongStep = 1.15f, ShortStep = 0.75f;    // metres between the feet: running, walking

    class PrintTrail { public Vector2 last; public float done; public bool placed, left; }
    readonly PrintTrail ownTrail = new PrintTrail();
    readonly Dictionary<NetworkPlayer, PrintTrail> trails = new Dictionary<NetworkPlayer, PrintTrail>();
    bool printsTried;

    void PrintTick()
    {
        if (player == null || world == null) return;
        if (!printsTried)
        {
            printsTried = true;
            world.prints = RunPrints.Create();
        }
        if (world.prints == null) return;
        Walk(ownTrail, new Vector2((float)player.e, (float)player.n), player.OverTunnel, player.Airborne || player.Fallen, player.speed < 1.8f ? ShortStep : LongStep);
        if (!Mass) return;
        foreach (Remote r in remotes.Values)
        {
            if (r.player == null || !r.placed) continue;
            if (!trails.TryGetValue(r.player, out PrintTrail t)) trails[r.player] = t = new PrintTrail();
            Walk(t, r.shown, r.over, (r.player.run3dFlags & FlagAir) != 0, LongStep);
        }
    }

    // On to where the runner is now, with a print for every step on the way
    void Walk(PrintTrail t, Vector2 at, bool upper, bool inAir, float step)
    {
        Vector2 d = at - t.last;
        float far = d.magnitude;
        // (30 m at once is a new start, not a step; in the air the feet touch nothing)
        if (!t.placed || far > 30f || inAir)
        {
            t.last = at;
            t.placed = true;
            t.done = 0f;
            return;
        }
        if (far < 0.02f) return;
        Vector2 way = d / far;
        float along = step - t.done;
        for (; along <= far; along += step)
        {
            t.left = !t.left;
            Vector2 foot = t.last + way * along + new Vector2(way.y, -way.x) * ((t.left ? -0.09f : 0.09f) + Random.Range(-0.02f, 0.02f));
            if (PrintOn(foot.x, foot.y, upper, out RunPrints.Ground ground, out float deep)) world.prints.Add(world, foot.x, foot.y, upper, way, t.left, ground, deep);
        }
        t.done = Mathf.Max(0f, far - (along - step));
        t.last = at;
    }

    // Whether a foot leaves a print at a place, in what and how deep (0 .. 1)
    bool PrintOn(float e, float n, bool upper, out RunPrints.Ground ground, out float deep)
    {
        ground = RunPrints.Ground.Snow;
        deep = 0f;
        RunTerrain.Ground g = terrain.At(e, n);
        if (g.stairs) return false;
        RunTerrain.Surface s = g.surface;
        bool hard = upper || s == RunTerrain.Surface.Paved || s == RunTerrain.Surface.Road || world.PavedAt(e, n);
        if (ExtraModes.Snow)
        {
            // Deep in the forest, shallow where it is trodden or driven, or only lies in drifts on the ice
            deep = hard ? 0.30f : s == RunTerrain.Surface.Water ? 0.25f : s == RunTerrain.Surface.Path ? 0.45f : 1f;
            return true;
        }
        if (hard) return false;
        if (world.BeachAt(e, n) || s == RunTerrain.Surface.Sand)
        {
            ground = RunPrints.Ground.Sand;
            deep = 1f;
            return true;
        }
        if (s == RunTerrain.Surface.Marsh)
        {
            ground = RunPrints.Ground.Bog;
            deep = 1f;
            return true;
        }
        if (s != RunTerrain.Surface.Path) return false;
        // A path is dry on some stretches, where a foot hardly leaves a mark, and muddy on others
        ground = RunPrints.Ground.Mud;
        deep = Mathf.Lerp(0.15f, 1f, Mathf.SmoothStep(0f, 1f, (Mathf.PerlinNoise(e * 0.06f + 13f, n * 0.06f + 57f) - 0.35f) / 0.3f));
        return true;
    }
}
