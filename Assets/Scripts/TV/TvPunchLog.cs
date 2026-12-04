using System.Collections.Generic;

// The real punches of the relay runners, as each runner's own game tells everyone (NetworkPlayer.relayPunches and
// relayPunchedAt). A runner's figure on TV goes up to the flag and punches only when its runner really punched that
// very control, never just because it is near it (2026-12-04, Anders: other players' runners ran past the TV control
// on TV as if they missed it, while their own game had punched it; the own runner always punched). A runner making a
// mistake punches when its game has found the control, not a moment before.
// Plain C# (no Unity), so it can be tried outside the game.
public class TvPunchLog
{
    // Two points this near each other (metres, map east/north) are the same control
    public const double SameControl = 1.5;

    class Entry
    {
        public int count;                 // the runner's punch count the last time it was looked at
        public bool any;                  // a punch has been seen since the runner was first looked at
        public int serial;                // the count at the last punch seen
        public double e, n;               // where that punch was (the control, not the runner)
        public int leg;
    }

    readonly Dictionary<object, Entry> entries = new Dictionary<object, Entry>();

    // Looked at every frame for every runner: true when the runner has punched since the last look. Then Place says
    // where. The first time a runner is looked at its count is only noted: a punch made before that is not shown.
    public bool Observe(object runner, int count)
    {
        if (runner == null) return false;
        if (!entries.TryGetValue(runner, out Entry entry))
        {
            entries[runner] = new Entry { count = count };
            return false;
        }
        if (count == entry.count) return false;
        bool more = count > entry.count;
        entry.count = count;
        // Counted down (a runner's game started again): only noted, it is not a punch
        if (!more)
        {
            entry.any = false;
            return false;
        }
        entry.serial = count;
        entry.any = true;
        entry.e = double.NaN;
        entry.n = double.NaN;
        entry.leg = -1;
        return true;
    }

    // Where the punch that Observe just saw was: the control's map position, and the leg it was on
    public void Place(object runner, double e, double n, int leg)
    {
        if (runner == null || !entries.TryGetValue(runner, out Entry entry) || !entry.any) return;
        entry.e = e;
        entry.n = n;
        entry.leg = leg;
    }

    // The runner's latest punch, if it was at the control (e, n) on the leg: its number (never 0), else 0.
    // Once the runner has punched the next control it is 0 again here.
    public int PunchedHere(object runner, double e, double n, int leg)
    {
        if (runner == null || !entries.TryGetValue(runner, out Entry entry) || !entry.any) return 0;
        if (entry.leg != leg || double.IsNaN(entry.e)) return 0;
        if (System.Math.Abs(entry.e - e) >= SameControl || System.Math.Abs(entry.n - n) >= SameControl) return 0;
        return entry.serial;
    }

    public void Forget(object runner)
    {
        if (runner != null) entries.Remove(runner);
    }

    public void Clear() => entries.Clear();

    // ---- The figure on TV ----

    // How far (metres) the real runner may be from the control when its figure first comes into the picture, for a punch
    // made just before to still be shown. Further off, the punch is long done and the figure just runs on.
    public const float FreshWithin = 25f;

    // A new figure: is the runner's punch here (punch, from PunchedHere) one to show, or long done?
    // Returns the punch number the figure counts as already punched (0 = none).
    public static int DoneWhenSeenFirst(int punch, float runnerToControl)
    {
        return punch != 0 && runnerToControl > FreshWithin ? punch : 0;
    }

    // Should the figure, running on its route now, go up to the flag? Only for a real punch of this control that the
    // figure has not shown yet, or (finishers) the finish punch.
    public static bool GoPunch(int punch, int shown, bool finishing, bool punchedThisPass)
    {
        if (punch != 0 && punch != shown) return true;
        return finishing && !punchedThisPass;
    }
}
