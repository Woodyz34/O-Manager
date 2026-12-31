using System;

// What the technique on a runner card does to the one who runs as that card in 3D (2026-12-30, Anders: with 0 in
// technique it must be terribly hard to find the way). 100: everything as when one runs as oneself. The lower:
//   - the map swings and shakes in the hand while running, so much that one has to stand still to read it, and even then
//     it moves a little (Anders, 2026-12-31: extremely much; with good technique it can be read on the run)
//   - the compass needle is dragged along when the runner turns, swings past north and takes its time to settle
//   - the map is a little blurred when it is raised: gone very soon standing still, slowly while running
//     (BlurMost = 0 takes that away)
//   - the runner turns off the line more (RunDrift.scale)
// Only what is in the hand moves, never the whole picture: nobody is to get seasick (Anders).
// No Unity in here, so it can be run and measured without the game.
public class RunSkill
{
    // With technique 0; in between in a straight line
    public const float BlurMost = 7f;                                     // seconds until the map is quite clear, running
    const float BlurRest = 1f;                                            // the same standing still
    const float BlurLeast = 0.35f;                                        // a blur shorter than this is left out
    const float DriftMost = 3.5f;                                         // so much more drift, on top of the usual
    const float SwingX = 0.050f, SwingY = 0.038f, SwingRoll = 13f, SwingTilt = 7f;   // running: metres and degrees
    const float ShakeX = 0.022f, ShakeY = 0.024f, ShakeRoll = 8f, ShakeTilt = 5f;    // on top of it, running: quick jerks
    const float RestX = 0.006f, RestY = 0.005f, RestRoll = 1.6f, RestTilt = 0.8f;    // standing still
    const float NeedleRun = 38f, NeedleRest = 3f;                         // degrees the needle wanders
    const float NeedleDrag = 0.95f;                                       // how much of a turn it is dragged along
    const float NeedleThrown = 140f;                                      // degrees off when the map is raised

    readonly Random random;
    readonly float[] start = new float[18];

    public readonly float clumsy;          // 0: technique 100 .. 1: technique 0
    public float DriftScale => 1f + DriftMost * clumsy;

    // The map in the hand: metres aside and up, degrees rolled and tilted
    public float X { get; private set; }
    public float Y { get; private set; }
    public float Roll { get; private set; }
    public float Tilt { get; private set; }
    // Degrees the needle points beside north (more than 0: to the right, as on a compass)
    public float Needle { get; private set; }
    // 1: the map just raised, as blurred as it gets .. 0: clear
    public float Blur { get; private set; }

    readonly float slow;                   // the needle: felt already a little below 100 (a card of 74 is an ordinary one)
    float time, moving, swing, swingSpeed, heading, blurLeft;   // blurLeft: 1 just raised .. 0 clear
    bool known, wasUp;

    public RunSkill(float technique, int seed)
    {
        clumsy = Math.Max(0f, Math.Min(1f, 1f - technique / 100f));
        slow = (float)Math.Pow(clumsy, 0.6);
        random = new Random(seed);
        for (int i = 0; i < start.Length; i++) start[i] = (float)(random.NextDouble() * Math.PI * 2.0);
    }

    // Until the map is clear for one who runs all the while
    public float BlurSeconds => BlurMost * clumsy < BlurLeast ? 0f : BlurMost * clumsy;

    // Every frame. headingNow: where the eyes look, degrees; running: 0 standing .. 1 as fast as this runner goes with the map up
    public void Step(float dt, float headingNow, float running, bool mapUp)
    {
        if (dt <= 0f || clumsy <= 0f) return;
        dt = Math.Min(dt, 0.1f);
        time += dt;
        running = Math.Max(0f, Math.Min(1f, running));
        // It takes a moment after stopping before the hand is still, longer for the clumsy
        moving += (running - moving) * (1f - (float)Math.Exp(-dt / (running > moving ? 0.25f : 0.25f + 0.3f * clumsy)));

        X = clumsy * ((RestX + (SwingX - RestX) * moving) * Wave(0, 0.62f, 1.13f) + ShakeX * moving * Wave(10, 3.9f, 6.1f));
        Y = clumsy * ((RestY + (SwingY - RestY) * moving) * Wave(2, 0.81f, 1.37f) + ShakeY * moving * Wave(12, 4.6f, 7.0f));
        Roll = clumsy * ((RestRoll + (SwingRoll - RestRoll) * moving) * Wave(4, 0.53f, 0.97f) + ShakeRoll * moving * Wave(14, 3.4f, 5.7f));
        Tilt = clumsy * ((RestTilt + (SwingTilt - RestTilt) * moving) * Wave(6, 0.70f, 1.21f) + ShakeTilt * moving * Wave(16, 4.2f, 6.6f));

        bool raised = mapUp && !wasUp;
        wasUp = mapUp;
        float turned = known ? Turn(headingNow - heading) : 0f;
        heading = headingNow;
        known = true;
        swing += turned * NeedleDrag * slow;
        if (raised)
        {
            swing += slow * NeedleThrown * (0.6f + 0.4f * (float)random.NextDouble()) * (random.Next(2) == 0 ? -1f : 1f);
            blurLeft = BlurSeconds > 0f ? 1f : 0f;
        }
        swing = Turn(swing);
        // A pendulum in its liquid: quick and dead at once for a good runner, slow and swinging past north for a clumsy one
        double w = 2.0 * Math.PI / (0.8 + 2.7 * slow), calm = 1.0 - 0.72 * slow;
        int parts = Math.Max(1, (int)Math.Ceiling(dt / 0.01f));
        float h = dt / parts;
        for (int i = 0; i < parts; i++)
        {
            swingSpeed += (float)(-w * w * swing - 2.0 * calm * w * swingSpeed) * h;
            swing += swingSpeed * h;
        }
        Needle = swing + clumsy * (NeedleRest + (NeedleRun - NeedleRest) * moving) * Wave(8, 0.43f, 0.89f);

        if (mapUp && !raised && blurLeft > 0f)
            blurLeft = Math.Max(0f, blurLeft - dt / (clumsy * (BlurRest + (BlurMost - BlurRest) * moving)));
        if (!mapUp) blurLeft = 0f;
        // As blurred as it gets at first, then clearing evenly over the last two thirds
        Blur = Math.Min(1f, blurLeft * 1.5f);
    }

    static float Turn(float a)
    {
        a %= 360f;
        return a > 180f ? a - 360f : a < -180f ? a + 360f : a;
    }

    // Between -1 and 1, never twice the same: two swings a second that do not go together (f1, f2)
    float Wave(int at, float f1, float f2) =>
        0.6f * (float)Math.Sin(time * f1 * 2.0 * Math.PI + start[at]) + 0.4f * (float)Math.Sin(time * f2 * 2.0 * Math.PI + start[at + 1]);
}
