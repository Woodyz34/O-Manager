using System.Collections.Generic;
using UnityEngine;

// How often a player's game tells the others where its runner is (2026-12-30, Anders: less traffic for the host and
// everyone else, in every game mode). Fusion sends what has changed 16 times a second, and in a shared game everything
// one player sends goes on to every other player, so with 100 players each of them got 99 runners 16 times a second.
// Now a runner nobody is near is told a few times a second only; NetGlide moves it evenly in between on the others'
// screens. On its way to a TV control, close to others in 3D, or watched by someone, a runner is
// sent as often as before.
public static class NetPace
{
    // Seconds between two sends; 0 = every time Fusion sends
    public const float EveryTime = 0f;

    // 2D: the runners of a race are seen as dots on the map. near: metres on the map to the nearest runner that runs now.
    // (A runner covers about 80 m a real second. One that somebody hangs on to is told every time: AgentMovement.PaceNow.)
    public const float Near2D = 100f;
    public static float For2D(float near) => near > Near2D ? 0.2f : 0.1f;

    // 3D mass start: near in metres, close: how many are within Near3D
    public const float Near3D = 25f;
    public static float For3D(bool othersSeen, float near, int close, float viewDistance)
    {
        if (!othersSeen || near > viewDistance) return 0.25f;   // only for the GPS tracks
        if (near > 80f) return 0.2f;
        if (near > Near3D) return 0.12f;
        return close > 8 ? 0.1f : EveryTime;
    }
}

// Another player's runner on this screen: moves to each new place evenly over the time there usually is between two of
// them, so a runner sent a few times a second does not go in jerks
public class NetGlide
{
    const float OftenEnough = 0.08f;   // sent every time: eased as before
    const float Slack = 1.35f;         // a little longer than the usual time, so a late one does not make the runner stop
    Vector3 from, target;
    float at, span = 0.0625f;
    bool begun;

    public void Reset() => begun = false;

    // The time between two places, as it has been lately
    public float Span => span;
    // How long after the last news the runner is on its way there
    public float Behind => span < OftenEnough ? 0.07f : span * Slack;

    // shown: where the runner is on the screen, sent: the last place told, ease: how fast it follows when told often
    public Vector3 Step(Vector3 shown, Vector3 sent, float now, float dt, float ease)
    {
        if (!begun)
        {
            begun = true;
            from = shown;
            target = sent;
            at = now;
        }
        else if (sent != target)
        {
            float gap = now - at;
            if (gap < 0.6f) span = Mathf.Lerp(span, gap, 0.2f);   // (a longer one: it stood still)
            from = shown;
            target = sent;
            at = now;
        }
        if (span < OftenEnough) return Vector3.Lerp(shown, target, Mathf.Clamp01(ease * dt));
        // (+ dt: it moves in the very frame the new place comes too)
        return Vector3.Lerp(from, target, (now - at + dt) / (span * Slack));
    }
}
