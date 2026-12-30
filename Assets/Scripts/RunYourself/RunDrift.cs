using System;

// Nobody runs dead straight in a forest (2026-12-06 and 2026-12-30, Anders: harder to hold the direction in 3D, without
// spoiling the running). The runner's heading turns slowly by itself, so one who runs far without looking at the compass
// ends up beside the control, some 10 m after 200 m of white forest, and has to correct now and then.
// It goes by the metres run, never by time, so standing still and the frame rate change nothing. On roads, paths and
// paving there is none; in open land little; in green, on stony ground and in clear-cuts more; more again when tired.
// Two parts: a small lean to one side that each run has, and a slow wandering to either side. On top of that a tree
// trunk or a stone the runner has to go round turns it a few degrees.
// No Unity in here, so it can be run and measured without the game.
public class RunDrift
{
    // Degrees of turn per metre run in white forest
    const float LeanMin = 0.008f, LeanMax = 0.018f;
    const float Wander = 0.06f;
    // How many metres a wandering to one side lasts before the next begins, and how softly one goes over into the next
    const float LegMin = 30f, LegMax = 70f, Ease = 12f;
    // Round a trunk: degrees per metre pushed aside, at most this many degrees for one, and how many metres run free of
    // everything give a degree back (along a wall it must not turn on and on)
    const float NudgePerMetre = 6f, NudgeMost = 3f, FreePerDegree = 5f;
    const float NudgeEase = 8f;          // metres over which a nudge is turned, so the picture never jerks
    const float WhileReading = 0.3f;     // the map held up: one looks at the map and cannot see the turning

    readonly Random random;
    readonly float lean;
    public float scale = 1f;             // more for a runner with low technique (RunSkill.DriftScale)
    float wander, target, left;
    float pending, budget = NudgeMost;

    public RunDrift(int seed)
    {
        random = new Random(seed);
        lean = Between(LeanMin, LeanMax) * (random.Next(2) == 0 ? -1f : 1f);
    }

    float Between(float a, float b) => a + (b - a) * (float)random.NextDouble();

    // How much the ground turns the runner: 0 on a road, 1 in white forest, up to 1.8 in the worst
    public static float Ground(RunTerrain.Surface surface, float rough)
    {
        if (surface == RunTerrain.Surface.Road || surface == RunTerrain.Surface.Path || surface == RunTerrain.Surface.Paved) return 0f;
        return Math.Max(0f, Math.Min(1.8f, (rough - 0.5f) / 0.5f));
    }

    // Pushed aside by something in the way, metres to the right of the way it ran (less than 0: to the left)
    public void Pushed(float right, float ground)
    {
        if (ground <= 0f || Math.Abs(right) < 1e-4f) return;
        float turn = Math.Max(-budget, Math.Min(budget, right * NudgePerMetre));
        budget -= Math.Abs(turn);
        pending += turn;
        pushed = true;
    }
    bool pushed;

    // Degrees to turn (more than 0: to the right) after this many metres run
    public float Turn(float metres, float ground, float fatigue, bool reading)
    {
        if (!pushed) budget = Math.Min(NudgeMost, budget + metres / FreePerDegree);
        pushed = false;
        if (metres <= 0f) return 0f;
        left -= metres;
        if (left <= 0f)
        {
            left = Between(LegMin, LegMax);
            target = Between(-Wander, Wander);
        }
        wander += (target - wander) * (1f - (float)Math.Exp(-metres / Ease));
        float nudge = pending * (1f - (float)Math.Exp(-metres / NudgeEase));
        pending -= nudge;
        float turn = (lean + wander) * scale * metres * ground * (1f + 0.3f * fatigue) + nudge;
        return reading ? turn * WhileReading : turn;
    }
}
