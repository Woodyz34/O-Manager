using System;
using System.Collections.Generic;
using UnityEngine;

// Sprint AI courses: barriers that close the obvious way straight on, as a course setter closes a passage between
// two houses, so the runners must choose between going round on the left or on the right. Each barrier is an
// uncrossable boundary (the thick purple line, ISSprOM 707) across the passage from wall to wall (2026-12-20, Anders:
// the line instead of an out-of-bounds area, as the other barrier of the course builder).
//
// How many: the player's level on the AI course window (Level, 1 to 4: a few, medium, many, extreme). Level 1 is
// what it always was (about 1.5 per control); each step up asks for that many times more, lets more of them close
// one leg one after the other and the leg get longer round them, and takes more time. Extreme makes the ways very
// winding and may take a few minutes.
//
// Never at random. Only legs with one clearly fastest way get a barrier, and only across a narrow passage that this
// way runs through (between two houses, a gap in a fence, a narrow street): from wall to wall, so it looks like a
// real closed passage. Each place is tried with the same route choice search as the route choice game, and a barrier
// is only kept when afterwards there are two route choices close in time (CloseChoice), one passing the barrier on
// the left and one on the right, and the leg has not become a long detour. When one barrier gives a new way that is
// still clearly fastest, a second barrier can close that one too. A barrier that spoils another leg is left out.
// Plain C# with no Unity objects, so it runs on a background thread.
public class SprintBarriers
{
    public const float MaxGapMeters = 40f;     // only passages this narrow are closed
    const float MinGapMeters = 1.5f;
    // A barrier line reaches this far into the house or fence on each side, so no gap is left beside it: deep enough
    // that rounding the ends to whole metres keeps them in the wall, short enough not to come out of a thin fence on
    // its other side (where the race would see a gap between the line's end and the fence: ForbiddenAreas.OpenGaps)
    const float IntoWallMeters = 1f;
    const float ControlRoomMeters = 25f;       // never this close to a control, the start or the finish
    const float GapSpacingMeters = 10f;        // places tried on one leg at least this far apart
    readonly float MaxSlowdown;                // the leg at most this much slower than its straight way was (1.6 at level 1)
    readonly float MaxMiddleSlowdown;          // the same when an obvious middle or fastest way is closed too
    const float SkirtMeters = 5f;              // the route choices keep this far from a barrier: they go round the houses, not round its end
    const float LineWallMeters = 0.6f;         // a barrier's end past a wall drawn as a line
    const float StripMeters = 5f;              // ground this narrow behind a wall line is closed with it
    const int MinWallCells = 12;               // a barrier ends on something big (a house, a plot, a fence), not a tree or a boulder
    readonly float OtherLegSlack;              // a leg the barrier was not for may get at most this much slower (unless it gets a close choice)
    readonly int MaxPerLeg;                    // barriers that close the fastest way, one after the other, on one leg (4 at level 1)
    readonly int TriesPerRound;
    const int OthersChecked = 4;               // of the best passages for a leg's next barrier, this many are checked against the other legs                // passages tried for each barrier on a leg (8 at level 1)
    const float BarriersPerControl = 1.5f;     // the course gets about this many barriers per control, times the level
    readonly int MaxPlainSteps;                // barriers in a row that leave a leg with no close choice, on the way to one
    readonly int MaxFillTries;                 // passages tried for barriers that only make the map new
    readonly float MinBetweenMeters;           // two barriers at least this far apart (15 m at level 1)
    readonly int MaxMiddle;                    // extra barriers per leg that close routes between the left and the right choice
    public const int MaxLevel = 4;
    const int BarriersPerLevel = 60;           // per course, times the level
    readonly int MaxBarriers;                  // per course (also no more than fit in the course sent to the lobby)
    readonly int level;
    const float TargetSlack = 1.05f;           // a barrier leg counts as even when its two best choices are within close x this

    public class Barrier
    {
        public List<Vector2> corners;   // the line's two ends, grid coordinates (x = column, y = row, cell j spans j to j + 1)
        public int leg;
    }

    // Every barrier is a line (an uncrossable boundary), never an area
    const bool AsLine = true;

    class LegState
    {
        public bool blocked;              // no way through at all
        public float ratio = float.MaxValue;  // second fastest choice / fastest (max: one clear way)
        public float fastest;             // seconds of the fastest way
        public List<RouteChoice> choices = new List<RouteChoice>();
        public List<Vector2Int> fastestCells;
        public bool leftRight;            // the two fastest choices go on different sides of the straight line
        public bool Fun(float close) => !blocked && ratio <= close;
        public bool Balanced(float close) => Fun(close) && leftRight;
    }

    class Gap
    {
        public Vector2 centre, normal, along, a, b;   // a, b: where the passage meets the walls
        public float width;               // cells
        public List<Vector2> corners;     // the line's two ends
        public List<Vector2> corners2;    // a zigzag: the second line, from the other wall a little further on (else null)
        public int leg;
    }

    readonly float[,] speed;
    readonly float[,] original;       // the grid before any barrier, to open one again
    readonly RouteChoiceGenerator generator;
    readonly float cellMeters;
    readonly float close;
    readonly Func<Vector2, Vector2> snap;
    readonly DateTime started = DateTime.UtcNow;
    readonly double budgetSeconds;

    public int FunBefore { get; private set; }
    public int FunAfter { get; private set; }
    public List<string> Log { get; } = new List<string>();
    public bool Verbose;

    // speed: a copy of the grid the generator searches; the kept barriers are left closed in it.
    // snap: moves a corner to where it ends up once saved (whole metres), so the barriers tried are the ones raced.
    // level: 1 to 4 (a few, medium, many, extreme). maxBarriers: the most the course can hold (the lobby's limit).
    public SprintBarriers(float[,] speed, RouteChoiceGenerator generator, float cellMeters, float closeChoice,
                          double budgetSeconds, Func<Vector2, Vector2> snap = null, int level = 1, int maxBarriers = int.MaxValue)
    {
        this.level = Mathf.Clamp(level, 1, MaxLevel);
        int up = this.level - 1;
        MaxSlowdown = MaxMiddleSlowdown = 1.6f + 0.35f * up;
        OtherLegSlack = 1.10f + 0.05f * up;
        MaxPerLeg = 4 + 2 * up;
        MaxPlainSteps = 2 + up;
        MaxFillTries = 40 * this.level;
        MinBetweenMeters = 15f / (1f + 0.3f * up);
        MaxMiddle = 2 + up;
        MaxBarriers = Mathf.Max(0, Mathf.Min(BarriersPerLevel * this.level, maxBarriers));
        this.speed = speed;
        original = (float[,])speed.Clone();
        this.generator = generator;
        this.cellMeters = cellMeters;
        // Every level keeps the legs as even as the route choice game wants them (Anders 2026-12-20: never fewer even
        // choices for more barriers; a looser rule on extreme made legs the route choice game found no choice on)
        close = closeChoice;
        TriesPerRound = 8 + 4 * (this.level - 1);
        this.budgetSeconds = budgetSeconds;
        this.snap = snap;
    }

    // Asked now and then: true stops the planning at once (the player cancelled)
    public Func<bool> Stop;
    // The barriers are placed in the first PlanShare of the time; the rest is for taking away the ones that came to do
    // nothing (Prune). Before, Prune came after the whole time, for up to half as long again (2026-12-21, Anders: the
    // course was still being made after the time shown had run out)
    bool OutOfTime => (Stop != null && Stop()) || (DateTime.UtcNow - started).TotalSeconds > budgetSeconds * PlanShare
                      || DateTime.UtcNow > legStop;
    DateTime legStop = DateTime.MaxValue;     // one leg at a time: the time for this leg's barriers runs out
    const double PlanShare = 0.85;

    // The barriers for a course: points = start, controls and finish as grid cells
    public List<Barrier> Plan(List<Vector2Int> points)
    {
        List<Barrier> kept = new List<Barrier>();
        int legs = points.Count - 1;
        int controls = Mathf.Max(1, points.Count - 2);
        goal = Mathf.Min(MaxBarriers, Wanted(controls, level));
        LegState[] state = new LegState[legs + 1];
        for (int k = 1; k <= legs; k++) state[k] = Measure(points, k);
        for (int k = 1; k <= legs; k++) if (state[k].Fun(close)) FunBefore++;

        // Every leg long enough: first the ones with one clear way, then the ones that already have a close choice
        // (they get barriers too, so the choice is not just round the nearest house); longest first (on a short leg
        // a detour is soon too much)
        List<int> order = new List<int>();
        for (int k = 1; k <= legs; k++)
        {
            if (state[k].blocked) continue;
            if (Vector2.Distance(points[k - 1], points[k]) * cellMeters < 60f) continue;
            order.Add(k);
        }
        order.Sort((a, b) =>
        {
            int funA = state[a].Fun(close) ? 1 : 0, funB = state[b].Fun(close) ? 1 : 0;
            if (funA != funB) return funA.CompareTo(funB);
            return Vector2.Distance(points[b - 1], points[b]).CompareTo(Vector2.Distance(points[a - 1], points[a]));
        });

        DateTime phase = started;
        Phase("first measure", ref phase, 0);
        foreach (int k in order)
        {
            if (OutOfTime || kept.Count >= MaxBarriers) break;
            // Many and extreme: first a labyrinth (two ways far out kept open, every other way in closed), else the
            // usual barriers on the fastest way
            if (level >= 3 && TryLabyrinth(points, k, state, kept)) continue;
            TryLeg(points, k, state, kept);
        }
        // Still short of the number wanted: more barriers that change the map without spoiling any leg
        // Many and extreme: again and again, since every barrier kept sends the runners along new streets with new
        // passages to close, until a round keeps none
        Phase("legs", ref phase, kept.Count);
        // (No Fill any more: barriers only for the count, that make no leg better, are not wanted (2026-12-21, Anders))
        if (UseFill)
            for (int round = 0; round < (level >= 3 ? 3 * level : 1) && kept.Count < goal && !OutOfTime; round++)
            {
                int before = kept.Count;
                Fill(points, state, kept);
                if (kept.Count == before) break;
            }
        // Last: every barrier must still change a way. One placed early can be left doing nothing once later ones
        // closed more (the runners no longer come near it), so each is opened again on its own and taken away
        // when no leg's choices change. On every level: barriers behind barriers that change nothing only clutter the
        // map (Anders 2026-12-20, extreme on ML test: a whole block of them round control 1)
        Phase("fill", ref phase, kept.Count);
        Prune(points, state, kept);
        Phase("prune", ref phase, kept.Count);
        FunAfter = 0;
        for (int k = 1; k <= legs; k++) if (state[k].Fun(close)) FunAfter++;
        return kept;
    }

    int goal;
    const bool UseFill = false;   // extra barriers on the legs' ways that spoil no leg, after the legs' own

    // ---- One leg at a time (2026-12-21, Anders) ----
    // The course is laid and given barriers leg by leg: a control is put out, the new leg gets its barriers, then the
    // next control. Only the legs already done are kept as good as they are; the legs to come do not exist yet, so a
    // barrier may well change where they go. A leg that starts uneven because of the barriers before it is made even
    // with barriers of its own (the slow way made slower too, a labyrinth); when that fails, the control is tried
    // somewhere else (Next returns false and nothing of the try is kept).
    List<Vector2Int> seqPoints;
    LegState[] seqState;
    List<Barrier> seqKept;
    float[,] backup;

    public void Begin(Vector2Int start)
    {
        seqPoints = new List<Vector2Int> { start };
        seqState = new LegState[1];
        seqKept = new List<Barrier>();
        goal = MaxBarriers;
    }

    public int Barriers => seqKept != null ? seqKept.Count : 0;

    // The places for the next control, best first: the legs to them as they are now (with the barriers so far), the
    // even ones first, then the closest to even. Measured once; Next uses the same measure.
    readonly Dictionary<Vector2Int, LegState> measuredNext = new Dictionary<Vector2Int, LegState>();
    public List<int> Order(List<Vector2Int> places)
    {
        measuredNext.Clear();
        var points = new List<Vector2Int>(seqPoints) { default };
        int k = points.Count - 1;
        var ratios = new List<(int index, float ratio)>();
        for (int i = 0; i < places.Count; i++)
        {
            points[k] = places[i];
            LegState s = Measure(points, k);
            measuredNext[places[i]] = s;
            if (!s.blocked) ratios.Add((i, s.ratio));
        }
        ratios.Sort((a, b) => a.ratio.CompareTo(b.ratio));
        var order = new List<int>();
        foreach (var r in ratios) order.Add(r.index);
        return order;
    }

    // Tries next as the next control, with up to seconds for the new leg's barriers. Kept when the new leg ends even, or
    // when keepAnyway (the last place tried) and it can be run; else the grid, the barriers and the legs are as before.
    public bool Next(Vector2Int next, double seconds, bool keepAnyway, out bool even)
    {
        even = false;
        int rows = speed.GetLength(0), cols = speed.GetLength(1);
        if (backup == null) backup = new float[rows, cols];
        Buffer.BlockCopy(speed, 0, backup, 0, rows * cols * sizeof(float));
        int keptBefore = seqKept.Count;
        var points = new List<Vector2Int>(seqPoints) { next };
        int k = points.Count - 1;
        var state = new LegState[k + 1];
        Array.Copy(seqState, state, seqState.Length);
        state[k] = measuredNext.TryGetValue(next, out LegState known) ? known : Measure(points, k);
        measuredNext.Clear();
        if (state[k].blocked) return false;
        bool before = state[k].Fun(close);
        if (Vector2.Distance(points[k - 1], points[k]) * cellMeters >= 60f && seqKept.Count < MaxBarriers && !OutOfTime)
        {
            legStop = DateTime.UtcNow.AddSeconds(seconds);
            try
            {
                if (!(level >= 3 && TryLabyrinth(points, k, state, seqKept))) TryLeg(points, k, state, seqKept);
            }
            finally { legStop = DateTime.MaxValue; }
        }
        even = !state[k].blocked && state[k].Fun(close);
        if (!even && !keepAnyway)
        {
            Buffer.BlockCopy(backup, 0, speed, 0, rows * cols * sizeof(float));
            seqKept.RemoveRange(keptBefore, seqKept.Count - keptBefore);
            Log.Add($"leg {k}: control tried elsewhere ({(before ? "even" : "uneven")} at first, {Describe(state[k])} with barriers)");
            return false;
        }
        if (before) FunBefore++;
        seqPoints = points;
        seqState = state;
        return true;
    }

    // All legs laid: more barriers that spoil no leg, then the ones doing nothing taken away
    public List<Barrier> Finish()
    {
        List<Vector2Int> points = seqPoints;
        LegState[] state = seqState;
        List<Barrier> kept = seqKept;
        goal = Mathf.Min(MaxBarriers, Wanted(Mathf.Max(1, points.Count - 2), level));
        DateTime phase = started;
        Phase("legs one at a time", ref phase, kept.Count);
        if (UseFill)
            for (int round = 0; round < (level >= 3 ? 3 * level : 1) && kept.Count < goal && !OutOfTime; round++)
            {
                int count = kept.Count;
                Fill(points, state, kept);
                if (kept.Count == count) break;
            }
        Phase("fill", ref phase, kept.Count);
        Prune(points, state, kept);
        Phase("prune", ref phase, kept.Count);
        // Extreme: a leg without a choice (or with two that mostly run together) gets one of its controls moved to where
        // both legs at it have one. Before more barriers are tried: it is quicker and helps far more often
        if (level >= MaxLevel && MoveControls(points, state, kept, true) > 0) Phase("controls moved", ref phase, kept.Count);
        // The barriers taken away leave room: every leg still without two even choices is tried again, now with all the
        // legs laid (2026-12-21, Anders: at least 2 choices on every leg; earlier legs' barriers had made it impossible)
        int again = Again(points, state, kept);
        // A leg with both its choices on one side (or none even): an earlier barrier nearby is opened again, which may
        // give a way on the other side, and that way is then made about as long with barriers further on (Anders
        // 2026-12-21: open the barrier at the stairs, then close at the garden and the hedge so the right-hand way
        // winds round at the end)
        int reopened = Reopen(points, state, kept);
        if (reopened > 0) Phase("barriers opened for a choice on the other side", ref phase, kept.Count);
        if (again + reopened > 0)
        {
            Phase("uneven legs again", ref phase, kept.Count);
            Prune(points, state, kept);
            Phase("prune again", ref phase, kept.Count);
        }
        // Extreme, in the time left: once more with the barriers as they are now, then the barriers that the moved
        // controls left doing nothing are taken away
        if (level >= MaxLevel)
        {
            int moved = MoveControls(points, state, kept, true);
            if (moved > 0)
            {
                Phase("controls moved at the end", ref phase, kept.Count);
                Prune(points, state, kept);
                Phase("prune at the end", ref phase, kept.Count);
            }
        }
        FunAfter = 0;
        for (int k = 1; k < state.Length; k++) if (state[k].Fun(close)) FunAfter++;
        return kept;
    }

    // ---- Moving controls (2026-12-22, Anders: on extreme every leg should have a choice; move the control more times,
    // or the one before it, when barriers do not help) ----
    // The course's points as they are after Finish (MoveControls may have moved some)
    public List<Vector2Int> Points => seqPoints;
    // Whether a control (the point with this number) may stand on a cell: set by the course generator. Null: no moving.
    public Func<int, Vector2Int, bool> PlaceOk;

    const float SpotApartMeters = 30f;       // EvenSpots: the two ways run at least this far apart
    const float BesideMeters = 8f;           // places this far beside a spot where two ways are exactly as fast
    const float SpacingMeters = 45f;         // to every other control
    const float MoveBarrierMeters = 12f;     // and to every barrier
    const int MoveTries = 80;                // places measured for one control
    const float AlikeShare = 0.4f;           // two choices on the same side that share this much of the way are dull

    // 0: no choice, 1: two choices about as fast, 2: and they really are different ways
    int Quality(LegState s)
    {
        if (s == null || !s.Fun(close)) return 0;
        return s.leftRight || Together(s) < AlikeShare ? 2 : 1;
    }

    // The share of the second fastest choice that runs where the fastest does
    float Together(LegState s)
    {
        if (s.choices.Count < 2) return 1f;
        var byTime = new List<RouteChoice>(s.choices);
        byTime.Sort((x, y) => x.seconds.CompareTo(y.seconds));
        float near2 = (BesideMeters / cellMeters) * (BesideMeters / cellMeters);
        int shared = 0;
        foreach (Vector2Int c in byTime[1].cells)
            foreach (Vector2Int d in byTime[0].cells)
                if ((c - d).sqrMagnitude <= near2) { shared++; break; }
        return shared / (float)Mathf.Max(1, byTime[1].cells.Count);
    }

    // How good a leg is, to compare places: its quality, a little more for three or four choices
    float Worth(LegState s)
    {
        int quality = Quality(s);
        return quality == 0 ? 0f : quality + 0.15f * (s.choices.Count - 2);
    }

    // Every leg without a choice (dull: also those whose choices are alike) has the control at its end, then the one at
    // its start, tried in other places. Moved only when this leg gets better and no other leg gets worse.
    int MoveControls(List<Vector2Int> points, LegState[] state, List<Barrier> kept, bool dull)
    {
        if (PlaceOk == null) return 0;
        if (laidCells <= 0f) laidCells = TotalCells(points);
        int all = 0;
        // Again while it helps: a control moved for one leg gives the next one new places to try
        for (int round = 0; round < MoveRounds; round++)
        {
            int moved = MoveRound(points, state, kept, 1);
            if (dull) moved += MoveRound(points, state, kept, 2);
            all += moved;
            if (moved == 0 || OutOfTime) break;
        }
        return all;
    }

    // The course keeps about the length it was asked for: at most this much longer once controls are moved, more for a leg
    // without any choice than for one with two dull ones
    const float LongerForChoice = 1.3f, LongerForDull = 1.12f;
    float laidCells;                         // the course's straight length as it was laid
    float mostCells;

    static float TotalCells(List<Vector2Int> points)
    {
        float sum = 0f;
        for (int i = 1; i < points.Count; i++) sum += Vector2.Distance(points[i - 1], points[i]);
        return sum;
    }

    int MoveRound(List<Vector2Int> points, LegState[] state, List<Barrier> kept, int wanted)
    {
        int moved = 0;
        mostCells = laidCells * (wanted > 1 ? LongerForDull : LongerForChoice);
        for (int k = 1; k < state.Length && !OutOfTime; k++)
        {
            if (Quality(state[k]) >= wanted) continue;
            string before = Describe(state[k]);
            // The start stays where it is
            bool ok = MoveOne(points, k, k, state, kept, wanted, MoveChain) || (k > 1 && MoveOne(points, k, k - 1, state, kept, wanted, MoveChain));
            if (ok) moved++;
            Log.Add($"leg {k}: {(ok ? "control moved" : "no better place for its controls")}, {before} -> {Describe(state[k])}");
        }
        return moved;
    }

    // Tries other places for control c, an end of leg k. The barriers stay, so only the legs to and from c change. When
    // every place that helps this leg spoils the other leg at c, the control at that leg's far end is moved too
    // (chain: how many times that may go on), and all of it is kept only when no leg ended worse than it was.
    bool MoveOne(List<Vector2Int> points, int k, int c, LegState[] state, List<Barrier> kept, int wanted, int chain)
    {
        Vector2Int old = points[c];
        int other = c == k ? k + 1 : k - 1;      // the other leg at c (none after the finish)
        if (other >= state.Length) other = 0;
        Vector2Int far = c == k ? points[k - 1] : points[k];
        float meters = Vector2.Distance(far, old) * cellMeters;
        // Where two ways from the leg's other end meet, and just beside: right on such a spot the two are exactly as
        // fast, and choices that cannot be told apart in time are no question
        var places = new List<Vector2Int>();
        int beside = Mathf.Max(1, Mathf.RoundToInt(BesideMeters / cellMeters));
        List<Vector2Int> spots = generator.EvenSpots(far, Mathf.Max(MoveMinMeters, meters * MoveShorter), Mathf.Max(MoveMaxMeters, meters * MoveLonger), SpotApartMeters, MoveSpots);
        // The spots where the two ways run furthest apart (EvenSpots has them first), as many as there is time to measure...
        foreach (Vector2Int spot in spots)
        {
            if (places.Count >= MoveTries) break;
            foreach (Vector2Int step in new[] { new Vector2Int(beside, 0), new Vector2Int(-beside, 0), new Vector2Int(0, beside), new Vector2Int(0, -beside) })
                if (PlaceFits(points, c, spot + step, kept)) places.Add(spot + step);
        }
        // ... and of them the nearest to where the control stood first: the course keeps its shape
        places.Sort((a, b) => (a - old).sqrMagnitude.CompareTo((b - old).sqrMagnitude));

        int otherQuality = other > 0 ? Quality(state[other]) : 0;
        float best = 0f;
        Vector2Int bestPlace = old;
        LegState bestLeg = null, bestOther = null;
        var spoils = new List<(Vector2Int place, LegState leg, LegState next)>();
        int tries = 0;
        foreach (Vector2Int place in places)
        {
            if (OutOfTime) break;
            tries++;
            points[c] = place;
            LegState leg = Measure(points, k);
            if (Quality(leg) < wanted) continue;
            LegState next = other > 0 ? Measure(points, other) : null;
            if (next != null && next.blocked) continue;
            if (next != null && Quality(next) < otherQuality) { spoils.Add((place, leg, next)); continue; }
            float worth = Worth(leg) + (next != null ? Worth(next) : 0f);
            if (worth <= best) continue;
            best = worth;
            bestPlace = place;
            bestLeg = leg;
            bestOther = next;
            // Both legs with really different choices: no need to look further
            if (Quality(leg) == 2 && (next == null || Quality(next) == 2)) break;
        }
        if (Verbose) Log.Add($"   leg {k} control {c}: {spots.Count} spots, {places.Count} places, {tries} tried, {spoils.Count} spoil leg {other}, best {best:0.0}");
        points[c] = bestPlace;
        if (bestLeg != null)
        {
            state[k] = bestLeg;
            if (other > 0) state[other] = bestOther;
            return true;
        }
        int end = other > k ? other : other - 1;  // the far end of the other leg
        if (chain <= 0 || other == 0 || end < 1) return false;
        LegState wasLeg = state[k], wasOther = state[other];
        for (int i = 0; i < spoils.Count && i < ChainTries && !OutOfTime; i++)
        {
            points[c] = spoils[i].place;
            state[k] = spoils[i].leg;
            state[other] = spoils[i].next;
            if (MoveOne(points, other, end, state, kept, otherQuality, chain - 1)) return true;
        }
        points[c] = old;
        state[k] = wasLeg;
        state[other] = wasOther;
        return false;
    }
    const float MoveMinMeters = 60f, MoveMaxMeters = 280f, MoveShorter = 0.4f, MoveLonger = 1.8f;
    const int MoveChain = 2, ChainTries = 3, MoveSpots = 250, MoveRounds = 3;
    const float SharpestDegrees = 15f;       // no sharper turn at a control (out and back the same way)

    bool PlaceFits(List<Vector2Int> points, int c, Vector2Int cell, List<Barrier> kept)
    {
        if (cell.x < 0 || cell.y < 0 || cell.x >= speed.GetLength(1) || cell.y >= speed.GetLength(0) || speed[cell.y, cell.x] <= 0.01f) return false;
        if (!PlaceOk(c, cell)) return false;
        for (int i = 0; i < points.Count; i++)
            if (i != c && Vector2.Distance(points[i], cell) * cellMeters < SpacingMeters) return false;
        Vector2 p = new Vector2(cell.x + 0.5f, cell.y + 0.5f);
        foreach (Barrier b in kept)
            for (int i = 0; i + 1 < b.corners.Count; i++)
            {
                Vector2 a = b.corners[i], ab = b.corners[i + 1] - a;
                float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(1e-6f, ab.sqrMagnitude));
                if (Vector2.Distance(p, a + ab * t) * cellMeters < MoveBarrierMeters) return false;
            }
        // No out and back at the control, unless the course turned as sharply there already
        if (c + 1 < points.Count)
        {
            float now = Vector2.Angle((Vector2)(points[c - 1] - cell), (Vector2)(points[c + 1] - cell));
            if (now < SharpestDegrees && now < Vector2.Angle((Vector2)(points[c - 1] - points[c]), (Vector2)(points[c + 1] - points[c]))) return false;
        }
        float longer = Vector2.Distance(points[c - 1], cell) - Vector2.Distance(points[c - 1], points[c]);
        if (c + 1 < points.Count) longer += Vector2.Distance(points[c + 1], cell) - Vector2.Distance(points[c + 1], points[c]);
        if (longer > 0f && TotalCells(points) + longer > mostCells) return false;
        // The leg on the control's far side not much longer or shorter than it was
        if (c + 1 < points.Count && !LengthOk(Vector2.Distance(points[c + 1], cell), Vector2.Distance(points[c + 1], points[c]))) return false;
        return LengthOk(Vector2.Distance(points[c - 1], cell), Vector2.Distance(points[c - 1], points[c]));
    }

    bool LengthOk(float now, float was) => now * cellMeters >= Mathf.Max(MoveMinMeters, was * cellMeters * MoveShorter)
                                           && now * cellMeters <= Mathf.Max(MoveMaxMeters, was * cellMeters * MoveLonger);

    const int ReopenTries = 3;       // barriers tried for one leg
    const double ReopenLegSeconds = 6.0;
    int Reopen(List<Vector2Int> points, LegState[] state, List<Barrier> kept)
    {
        int rows = speed.GetLength(0), cols = speed.GetLength(1);
        int made = 0;
        if (backup == null) backup = new float[rows, cols];
        for (int k = 1; k < state.Length && !OutOfTime; k++)
        {
            if (state[k].blocked || (state[k].Fun(close) && state[k].leftRight)) continue;
            if (Vector2.Distance(points[k - 1], points[k]) * cellMeters < 60f) continue;
            // The barriers in this leg's search window, nearest the straight line first
            Vector2 a = points[k - 1], b = points[k];
            var near = new List<(Barrier bar, float d)>();
            foreach (Barrier bar in kept)
            {
                Vector2 c = Vector2.zero;
                foreach (Vector2 q in bar.corners) c += q;
                c /= bar.corners.Count;
                if (!InWindow(points, k, c, 0f)) continue;
                Vector2 ab = b - a;
                float t = Mathf.Clamp01(Vector2.Dot(c - a, ab) / Mathf.Max(1e-6f, ab.sqrMagnitude));
                near.Add((bar, Vector2.Distance(c, a + ab * t)));
            }
            near.Sort((x, y) => x.d.CompareTo(y.d));
            for (int n = 0; n < near.Count && n < ReopenTries && !OutOfTime; n++)
            {
                Barrier bar = near[n].bar;
                Buffer.BlockCopy(speed, 0, backup, 0, rows * cols * sizeof(float));
                var keptBefore = new List<Barrier>(kept);
                var saved = (LegState[])state.Clone();
                bool wasFun = state[k].Fun(close);
                // Open it: the grid as it was, with every other barrier
                kept.Remove(bar);
                Buffer.BlockCopy(original, 0, speed, 0, rows * cols * sizeof(float));
                foreach (Barrier other in kept) ForbiddenRaster.Close(speed, other.corners, AsLine);
                // Only worth it if opening it gives this leg a way it did not have
                LegState opened = Measure(points, k);
                bool ok = !opened.blocked && !Same(opened, saved[k]);
                if (!ok) Log.Add($"   leg {k}: opening a barrier by leg {bar.leg} changes nothing for it");
                // The other legs near it: one that is no longer as even as it was gets its own new barriers (the
                // barrier was kept because it mattered to some leg, so that leg must be made even another way)
                var spoilt = new List<int>();
                for (int j = 1; j < state.Length && ok; j++)
                {
                    if (j == k) continue;
                    Vector2 c = Vector2.zero;
                    foreach (Vector2 q in bar.corners) c += q;
                    c /= bar.corners.Count;
                    if (!InWindow(points, j, c, 0f)) continue;
                    LegState now = Measure(points, j);
                    state[j] = now;
                    if (saved[j].Fun(close) && (!now.Fun(close) || (saved[j].leftRight && !now.leftRight))) spoilt.Add(j);
                }
                if (!ok || spoilt.Count > 2) ok = false;
                double each = Math.Max(2.0, Math.Min(ReopenLegSeconds, budgetSeconds * PlanShare - (DateTime.UtcNow - started).TotalSeconds));
                if (ok)
                {
                    state[k] = opened;
                    if (!(state[k].Fun(close) && state[k].leftRight))
                    {
                        legStop = DateTime.UtcNow.AddSeconds(each);
                        try { TryLeg(points, k, state, kept); }
                        finally { legStop = DateTime.MaxValue; }
                    }
                    ok = state[k].Fun(close) && (state[k].leftRight || !wasFun);
                }
                foreach (int j in spoilt)
                {
                    if (!ok || OutOfTime) { ok = false; break; }
                    legStop = DateTime.UtcNow.AddSeconds(each);
                    try { TryLeg(points, j, state, kept); }
                    finally { legStop = DateTime.MaxValue; }
                    ok = state[j].Fun(close) && (state[j].leftRight || !saved[j].leftRight) && state[k].Fun(close);
                }
                if (ok)
                {
                    made++;
                    Log.Add($"leg {k}: a barrier by leg {bar.leg} opened again, now {Describe(state[k])}{(state[k].leftRight ? " left/right" : "")}");
                    break;
                }
                if (Verbose) Log.Add($"   leg {k}: opening a barrier by leg {bar.leg} gave {Describe(state[k])}{(state[k].leftRight ? " L/R" : "")}, others {(ok ? "ok" : "spoilt")}");
                Buffer.BlockCopy(backup, 0, speed, 0, rows * cols * sizeof(float));
                kept.Clear();
                kept.AddRange(keptBefore);
                Array.Copy(saved, state, state.Length);
            }
        }
        return made;
    }

    // Each uneven leg once more, in the time left for planning; a leg that does not get even keeps none of its tries
    int Again(List<Vector2Int> points, LegState[] state, List<Barrier> kept)
    {
        int rows = speed.GetLength(0), cols = speed.GetLength(1);
        var uneven = new List<int>();
        for (int k = 1; k < state.Length; k++)
            if (!state[k].blocked && !state[k].Fun(close) && Vector2.Distance(points[k - 1], points[k]) * cellMeters >= 60f) uneven.Add(k);
        int made = 0;
        if (backup == null) backup = new float[rows, cols];
        for (int i = 0; i < uneven.Count && kept.Count < MaxBarriers && !OutOfTime; i++)
        {
            int k = uneven[i];
            double left = budgetSeconds * PlanShare - (DateTime.UtcNow - started).TotalSeconds;
            if (left <= 1.0) break;
            Buffer.BlockCopy(speed, 0, backup, 0, rows * cols * sizeof(float));
            int keptBefore = kept.Count;
            var saved = (LegState[])state.Clone();
            legStop = DateTime.UtcNow.AddSeconds(left / (uneven.Count - i));
            try
            {
                if (!(level >= 3 && TryLabyrinth(points, k, state, kept))) TryLeg(points, k, state, kept);
            }
            finally { legStop = DateTime.MaxValue; }
            if (state[k].Fun(close))
            {
                made++;
                Log.Add($"leg {k}: even on the second try ({Describe(state[k])})");
                continue;
            }
            Buffer.BlockCopy(backup, 0, speed, 0, rows * cols * sizeof(float));
            kept.RemoveRange(keptBefore, kept.Count - keptBefore);
            Array.Copy(saved, state, state.Length);
        }
        return made;
    }
    // Where the time goes (written to the log): route choice searches of a whole leg, and the time they took
    int measures;
    double measureSeconds;
    void Phase(string name, ref DateTime since, int before)
    {
        DateTime now = DateTime.UtcNow;
        Log.Add($"time: {name} {(now - since).TotalSeconds:0.0} s, {measures} leg searches so far ({measureSeconds:0.0} s), barriers {before}");
        since = now;
    }

    // How many barriers a course with this many controls should get at a level
    public static int Wanted(int controls, int level = 1)
    {
        level = Mathf.Clamp(level, 1, MaxLevel);
        return Mathf.Min(BarriersPerLevel * level, Mathf.RoundToInt(Mathf.Max(1, controls) * BarriersPerControl * level));
    }

    // One leg: closes the way that is fastest now, again and again, while the leg keeps (or gets) a close choice.
    // Each barrier sends the runners further out, so the choice is no longer just left or right round the nearest
    // house but a longer way that is harder to judge. Stops when the leg has LegGoal barriers, or the next one would
    // leave it with one clear way or too long a detour.
    void TryLeg(List<Vector2Int> points, int k, LegState[] state, List<Barrier> kept)
    {
        float target = close * TargetSlack;
        LegState original = state[k];
        LegState current = original;
        List<KeyValuePair<int, float>> changed = new List<KeyValuePair<int, float>>();
        List<Gap> placed = new List<Gap>();
        // The last state where the leg was even, and how much had been closed then (to go back to it); and every even
        // state on the way, to fall back on when the last one spoils another leg
        LegState lastFun = null;
        int lastFunChanged = 0, lastFunPlaced = 0;
        var funStates = new List<(LegState state, int changedCount, int placedCount)>();
        float legCells = Mathf.Max(1f, Vector2.Distance(points[k - 1], points[k]));
        int legGoal = LegGoal(points, k);
        int plainSteps = 0;
        for (int round = 0; round < MaxPerLeg + MaxPlainSteps && kept.Count + placed.Count < MaxBarriers && !OutOfTime; round++)
        {
            if (lastFun != null && lastFunPlaced >= legGoal) break;
            if (placed.Count >= MaxPerLeg) break;
            List<Gap> gaps = FindGaps(current.fastestCells, points);
            // On a wide open street a zigzag too: the fastest way is made a little longer without closing it, so a
            // second way about as fast can be made where nothing can be closed (Anders 2026-12-21)
            if (level >= 2)
            {
                var both = new List<Gap>();
                foreach (Gap g in gaps)
                {
                    both.Add(g);
                    both.AddRange(Zigzags(new List<Gap> { g }));
                }
                gaps = both;
            }
            if (Verbose) Log.Add($"   leg {k} round {round}: {gaps.Count} passages");
            Gap best = null;
            LegState bestState = null;
            float bestScore = float.MinValue;
            var candidates = new List<(Gap gap, LegState state, float score)>();
            int tried = 0;
            foreach (Gap gap in gaps)
            {
                if (tried++ >= TriesPerRound || OutOfTime) break;
                if (TooClose(gap, kept, placed)) continue;
                List<KeyValuePair<int, float>> trial = new List<KeyValuePair<int, float>>();
                CloseGap(gap, trial);
                // A quick look first (one search, not the whole route choice search): a barrier the fastest way just
                // slips past, or one that makes the leg far too long, is no use
                RouteChoice quick = generator.Fastest(points[k - 1], points[k]);
                // (a leg that already has an even choice: closing its fastest way leaves the other one, about as fast,
                // and that is no slip past; it is a slip past only when the fastest way still goes through there)
                if (quick == null || (quick.seconds < current.fastest * 1.01f && PassesNear(quick.cells, gap))
                    || quick.seconds > original.fastest * MaxSlowdown)
                {
                    ForbiddenRaster.Undo(speed, trial);
                    continue;
                }
                LegState after = Measure(points, k);
                ForbiddenRaster.Undo(speed, trial);
                if (after.blocked || after.fastest > original.fastest * MaxSlowdown) continue;
                bool away = KeepsAway(after, gap, placed);
                bool fun = after.Fun(target) && away;
                if (Verbose) Log.Add($"   leg {k} round {round} gap {gap.width * cellMeters:0.0} m at ({gap.centre.x:0},{gap.centre.y:0}): "
                                     + $"{after.fastest / original.fastest:0.00}x slower, {Describe(after)}, away {away}");
                // Even choices first; of those the most even, a little in favour of a longer way round (harder to see)
                // (a step with no close choice: the one that brings the choices closest, else the shortest detour)
                float slower = after.fastest / original.fastest - 1f;
                float score = fun ? 10f - (after.ratio - 1f) * 20f + slower * 2f
                                  : after.ratio < 100f ? -(after.ratio - 1f) * 10f - slower : -5f - slower;
                // Many and extreme: the ways far out from the straight line count more (Anders 2026-12-20: the
                // choices near the line are the ones everybody sees; close the middle and send them out wide)
                if (level >= 3) score += (level - 2) * 3f * Wide(after, legCells);
                // ... and one choice left and one right beats two on the same side (Anders 2026-12-21)
                if (level >= 3 && fun && after.leftRight) score += (level - 2) * 2f;
                // ... and on extreme three or four choices beat two (Anders 2026-12-22: more ways are always more fun)
                if (level >= MaxLevel && fun) score += 1.5f * (after.choices.Count - 2);
                candidates.Add((gap, after, score));
            }
            // The best passage that leaves the other legs as good as they are: one that spoils the next leg is passed
            // over for the next best here, while there is still a choice (before, it was taken and at the end every
            // barrier of the leg was undone for it)
            candidates.Sort((a, b) => b.score.CompareTo(a.score));
            for (int c = 0; c < candidates.Count && c < OthersChecked && best == null && !OutOfTime; c++)
            {
                List<KeyValuePair<int, float>> trial = new List<KeyValuePair<int, float>>();
                CloseGap(candidates[c].gap, trial);
                bool othersOk = true;
                string whyNot = "";
                OthersStillGood(points, k, state, new List<Gap>(placed) { candidates[c].gap }, ref othersOk, ref whyNot);
                ForbiddenRaster.Undo(speed, trial);
                if (othersOk) { best = candidates[c].gap; bestState = candidates[c].state; bestScore = candidates[c].score; }
                else if (Verbose) Log.Add($"   leg {k} round {round}: passage passed over, {whyNot}");
            }
            if (best == null) break;
            bool bestFun = bestState.Fun(target) && KeepsAway(bestState, best, placed);
            // One that leaves no close choice is a step on the way: the next barrier may give one (the way that is
            // fastest now is closed too). At most MaxPlainSteps such steps in a row; the leg goes back to its last
            // even state at the end.
            plainSteps = bestFun ? 0 : plainSteps + 1;
            if (plainSteps > MaxPlainSteps) break;
            CloseGap(best, changed);
            placed.Add(best);
            current = bestState;
            if (bestFun)
            {
                lastFun = current; lastFunChanged = changed.Count; lastFunPlaced = placed.Count;
                funStates.Add((current, changed.Count, placed.Count));
            }
        }
        // Back to the last even state (later steps that did not end even are opened again). When that one spoils
        // another leg, back to the even state before it, and so on: a leg keeps the barriers it can, not none
        // (before, one barrier too many for the next leg undid all of them)
        bool ok = false;
        string why = placed.Count == 0 ? "no passage that keeps it even" : "no even choice";
        List<KeyValuePair<int, LegState>> others = null;
        for (int f = funStates.Count - 1; f >= 0 && !ok; f--)
        {
            (LegState funState, int funChanged, int funPlaced) = funStates[f];
            if (changed.Count > funChanged)
            {
                ForbiddenRaster.Undo(speed, changed.GetRange(funChanged, changed.Count - funChanged));
                changed.RemoveRange(funChanged, changed.Count - funChanged);
            }
            if (placed.Count > funPlaced) placed.RemoveRange(funPlaced, placed.Count - funPlaced);
            current = funState;
            if (placed.Count == 0) break;
            // Tidy up: when the leg has more choices and the slowest is much slower, close the fastest again so they
            // are all about as good
            current = CloseMiddle(points, k, current, placed, changed, target, kept.Count, original);
            ok = true;
            others = OthersStillGood(points, k, state, placed, ref ok, ref why);
            if (!ok && OutOfTime) break;
        }
        if (!ok)
        {
            ForbiddenRaster.Undo(speed, changed);
            Log.Add($"leg {k}: no barrier ({why})");
            return;
        }
        state[k] = current;
        foreach (var pair in others) state[pair.Key] = pair.Value;
        foreach (Gap gap in placed)
        {
            kept.Add(new Barrier { corners = gap.corners, leg = k });
            if (gap.corners2 != null) kept.Add(new Barrier { corners = gap.corners2, leg = k });
        }
        Log.Add($"leg {k}: {placed.Count} barrier(s), {original.fastest:0}s straight -> choices {Describe(current)}");
    }

    // A labyrinth into the control (Anders 2026-12-21): every way in is found (RouteChoiceGenerator.AllWays, the streets
    // and alleys one after the other, not only the good ones); two of them, about as fast and as far apart as can be,
    // are kept open, and every way that is faster than them is closed where it leaves them, one passage after the
    // other, until only the two (or ways close to them) are left. The choices then run far out from the straight line
    // and the way in winds past closed alleys.
    bool TryLabyrinth(List<Vector2Int> points, int k, LegState[] state, List<Barrier> kept)
    {
        Vector2Int a = points[k - 1], b = points[k];
        float legCells = Mathf.Max(1f, Vector2.Distance(a, b));
        if (legCells * cellMeters < 80f) return false;
        LegState original = state[k];
        if (original.blocked) return false;
        List<RouteChoice> ways = generator.AllWays(a, b, MaxWays, MaxSlowdown);
        if (ways.Count < 3) return false;
        float target = close * TargetSlack;
        // Pairs of ways about as fast, the farthest apart first
        var pairs = new List<(RouteChoice p, RouteChoice q, float score)>();
        for (int i = 0; i < ways.Count; i++)
            for (int j = i + 1; j < ways.Count; j++)
            {
                RouteChoice p = ways[i], q = ways[j];
                float ratio = Mathf.Max(p.seconds, q.seconds) / Mathf.Max(0.001f, Mathf.Min(p.seconds, q.seconds));
                if (ratio > close * 0.97f) continue;
                if (Mathf.Max(p.seconds, q.seconds) > original.fastest * MaxSlowdown) continue;
                float spread = Mathf.Abs(p.side - q.side) / legCells;
                float wide = (Mathf.Abs(p.side) + Mathf.Abs(q.side)) / legCells;
                // One left and one right of the straight line first (2026-12-21, Anders: two choices on the same side
                // run close together and it is plain which is faster; left against right is hard to judge)
                float sides = p.side * q.side < 0f ? 1f : 0f;
                pairs.Add((p, q, spread + wide + sides));
            }
        pairs.Sort((x, y) => y.score.CompareTo(x.score));
        for (int t = 0; t < pairs.Count && t < LabyrinthPairs && !OutOfTime; t++)
        {
            (RouteChoice p, RouteChoice q, _) = pairs[t];
            var keep = new HashSet<int>();
            int cols = speed.GetLength(1);
            foreach (RouteChoice r in new[] { p, q })
                foreach (Vector2Int c in r.cells)
                    for (int dy = -2; dy <= 2; dy++)
                        for (int dx = -2; dx <= 2; dx++) keep.Add((c.y + dy) * cols + c.x + dx);
            var changed = new List<KeyValuePair<int, float>>();
            var placed = new List<Gap>();
            var placedChanged = new List<int>();   // changed.Count before each barrier, to open the last ones again
            bool done = false;
            for (int round = 0; round < MaxLabyrinth && kept.Count + placed.Count < MaxBarriers && !OutOfTime; round++)
            {
                RouteChoice fastest = generator.Fastest(a, b);
                if (fastest == null) break;
                // Off the two kept ways: the cells of the fastest way that are not theirs
                int off = 0;
                foreach (Vector2Int c in fastest.cells) if (!keep.Contains(c.y * cols + c.x)) off++;
                if (off <= Mathf.Max(3, fastest.cells.Count / 10)) { done = true; break; }
                // Close it where it leaves the kept ways (a passage away from them)
                Gap pick = null;
                // (the whole way, up to the controls' own room: it may leave the kept ways early)
                foreach (Gap gap in FindGaps(fastest.cells, points, 0f, LabyrinthRoomMeters))
                {
                    int gx = Mathf.FloorToInt(gap.centre.x), gy = Mathf.FloorToInt(gap.centre.y);
                    if (keep.Contains(gy * cols + gx) || TooClose(gap, kept, placed)) continue;
                    pick = gap;
                    break;
                }
                if (pick == null)
                {
                    if (Verbose)
                    {
                        List<Gap> all = FindGaps(fastest.cells, points, 0f, LabyrinthRoomMeters);
                        int inKeep = 0, near = 0;
                        foreach (Gap gap in all)
                        {
                            int gx = Mathf.FloorToInt(gap.centre.x), gy = Mathf.FloorToInt(gap.centre.y);
                            if (keep.Contains(gy * cols + gx)) inKeep++; else if (TooClose(gap, kept, placed)) near++;
                        }
                        Log.Add($"   leg {k} labyrinth: no passage off the kept ways ({all.Count} passages, {inKeep} on them, {near} too close; {off} of {fastest.cells.Count} cells off)");
                    }
                    break;
                }
                placedChanged.Add(changed.Count);
                ForbiddenRaster.Close(speed, pick.corners, AsLine, changed);
                placed.Add(pick);
            }
            // Even with all of them, or with the first so many: the most barriers that leave the leg even (when the
            // kept ways could not be reached, the barriers placed on the way there may still make a good leg)
            LegState after = null;
            bool ok = false;
            string why = "no even choice";
            List<KeyValuePair<int, LegState>> others = null;
            while (placed.Count > 0 && !OutOfTime)
            {
                after = Measure(points, k);
                ok = !after.blocked && after.Fun(target) && after.fastest <= original.fastest * MaxSlowdown;
                if (ok) others = OthersStillGood(points, k, state, placed, ref ok, ref why);
                if (ok) break;
                // Open the last one again
                placed.RemoveAt(placed.Count - 1);
                int from = placedChanged[placed.Count];
                ForbiddenRaster.Undo(speed, changed.GetRange(from, changed.Count - from));
                changed.RemoveRange(from, changed.Count - from);
                placedChanged.RemoveAt(placedChanged.Count - 1);
            }
            if (placed.Count < (done ? 1 : 2)) ok = false;
            if (Verbose) Log.Add($"   leg {k} labyrinth pair {t}: {placed.Count} barriers, done {done}, {(after != null ? Describe(after) : "-")}, {(ok ? "OK" : why)}");
            if (!ok)
            {
                ForbiddenRaster.Undo(speed, changed);
                continue;
            }
            state[k] = after;
            foreach (var pair in others) state[pair.Key] = pair.Value;
            foreach (Gap gap in placed) kept.Add(new Barrier { corners = gap.corners, leg = k });
            Log.Add($"leg {k}: labyrinth, {placed.Count} barrier(s) of {ways.Count} ways in, {original.fastest:0}s straight -> choices {Describe(after)}");
            return true;
        }
        return false;
    }

    const int MaxWays = 20;          // ways into a control looked for (AllWays; Anders 2026-12-21: 20, not 10)
    const int LabyrinthPairs = 8;    // pairs of ways tried as the two kept open
    const float LabyrinthRoomMeters = 12f;   // a labyrinth may close alleys this near a control (the end of a leg too)
    const int MaxLabyrinth = 14;     // barriers for one labyrinth at most

    // How many barriers a leg should get: more on long legs (one per 100 m, at least 1), times the level, at most MaxPerLeg
    int LegGoal(List<Vector2Int> points, int k)
    {
        float meters = Vector2.Distance(points[k - 1], points[k]) * cellMeters;
        return Mathf.Clamp((Mathf.RoundToInt(meters / 100f) + 1) * level, 1, MaxPerLeg);
    }

    // The other legs must not get worse: a leg with close choices keeps them, and every leg can still be run.
    // Null (and ok false) when one does.
    List<KeyValuePair<int, LegState>> OthersStillGood(List<Vector2Int> points, int k, LegState[] state, List<Gap> placed,
                                                      ref bool ok, ref string why)
    {
        List<KeyValuePair<int, LegState>> others = new List<KeyValuePair<int, LegState>>();
        for (int j = 1; j < state.Length && ok; j++)
        {
            if (j == k || !Near(state[j], placed)) continue;
            LegState again = Measure(points, j);
            // Another leg may get close choices from it, but must not lose them, and a leg that stays plain must
            // keep its way (a barrier for one leg should not quietly close the best way of the next)
            bool wasFun = state[j].Fun(close), nowFun = again.Fun(close);
            if (again.blocked || (wasFun && !nowFun) || (!nowFun && again.fastest > state[j].fastest * OtherLegSlack)
                || again.fastest > state[j].fastest * MaxSlowdown)
            {
                ok = false;
                why = "it would spoil leg " + j;
            }
            else others.Add(new KeyValuePair<int, LegState>(j, again));
        }
        return ok ? others : null;
    }

    // More barriers that make the map new without making any leg worse: passages on the ways the legs take now
    // (any of their choices), each kept only when every leg near it keeps a close choice (or, when it had none,
    // is hardly slower). They take away a slower choice, or send a choice round another block.
    void Fill(List<Vector2Int> points, LegState[] state, List<Barrier> kept)
    {
        float target = close * TargetSlack;
        List<Gap> candidates = new List<Gap>();
        for (int k = 1; k < state.Length; k++)
        {
            if (state[k].blocked) continue;
            foreach (RouteChoice c in state[k].choices)
            {
                foreach (Gap g in FindGaps(c.cells, points))
                {
                    bool dup = false;
                    foreach (Gap o in candidates) if (Vector2.Distance(o.centre, g.centre) < GapSpacingMeters / cellMeters) { dup = true; break; }
                    if (!dup) { g.leg = k; candidates.Add(g); }
                }
            }
        }
        // Narrow ones first (they look most like a real closed passage), mixed so they spread over the course
        candidates.Sort((a, b) => a.width.CompareTo(b.width));
        int tries = 0;
        foreach (Gap gap in candidates)
        {
            if (kept.Count >= goal || OutOfTime || tries >= MaxFillTries) break;
            if (TooClose(gap, kept, null)) continue;
            tries++;
            List<KeyValuePair<int, float>> trial = new List<KeyValuePair<int, float>>();
            ForbiddenRaster.Close(speed, gap.corners, AsLine, trial);
            List<Gap> one = new List<Gap> { gap };
            bool ok = true;
            List<KeyValuePair<int, LegState>> again = new List<KeyValuePair<int, LegState>>();
            bool changes = false;
            for (int j = 1; j < state.Length && ok; j++)
            {
                if (!Near(state[j], one)) continue;
                LegState now = Measure(points, j);
                bool wasFun = state[j].Fun(close), nowFun = now.Fun(close);
                if (now.blocked || (wasFun && !nowFun) || (!nowFun && now.fastest > state[j].fastest * OtherLegSlack)
                    || now.fastest > state[j].fastest * MaxSlowdown || (nowFun && !KeepsAway(now, gap, one)))
                {
                    ok = false;
                }
                else
                {
                    again.Add(new KeyValuePair<int, LegState>(j, now));
                    if (!Same(now, state[j])) changes = true;
                }
            }
            // It must change some leg's choices; one that changes nothing is only clutter
            if (!changes) ok = false;
            if (Verbose) Log.Add($"   fill gap {gap.width * cellMeters:0.0} m at ({gap.centre.x:0},{gap.centre.y:0}) near leg {gap.leg}: {(ok ? "KEPT" : "no")}");
            if (!ok || again.Count == 0)
            {
                ForbiddenRaster.Undo(speed, trial);
                continue;
            }
            foreach (var pair in again) state[pair.Key] = pair.Value;
            kept.Add(new Barrier { corners = gap.corners, leg = gap.leg });
            Log.Add($"fill: barrier by leg {gap.leg} ({gap.width * cellMeters:0} m)");
        }
    }

    void Prune(List<Vector2Int> points, LegState[] state, List<Barrier> kept)
    {
        int rows = speed.GetLength(0), cols = speed.GetLength(1);
        float[,] mark = null;
        DateTime pruneStart = DateTime.UtcNow;
        // The oldest first: a barrier laid for an early leg is the one later barriers most often leave doing nothing
        // (2026-12-21, Anders: earlier barriers that once mattered just stood there blocking)
        int checkedCount = 0, total = kept.Count;
        for (int b = 0; b < kept.Count; b++)
        {
            if ((DateTime.UtcNow - started).TotalSeconds > budgetSeconds && (DateTime.UtcNow - pruneStart).TotalSeconds > budgetSeconds * (1.0 - PlanShare))
            {
                Log.Add($"prune: out of time after {checkedCount} of {total} barriers");
                break;
            }
            if (Stop != null && Stop()) break;
            checkedCount++;
            Barrier barrier = kept[b];
            // The cells this barrier closed, opened again (to the speed they had before any barrier)
            if (mark == null)
            {
                mark = new float[rows, cols];
                for (int i = 0; i < rows; i++) for (int j = 0; j < cols; j++) mark[i, j] = 1f;
            }
            List<KeyValuePair<int, float>> cells = new List<KeyValuePair<int, float>>();
            ForbiddenRaster.Close(mark, barrier.corners, AsLine, cells);
            ForbiddenRaster.Undo(mark, new List<KeyValuePair<int, float>>(cells));
            List<KeyValuePair<int, float>> reopened = new List<KeyValuePair<int, float>>();
            foreach (var c in cells)
            {
                int i = c.Key / cols, j = c.Key % cols;
                reopened.Add(new KeyValuePair<int, float>(c.Key, speed[i, j]));
                speed[i, j] = original[i, j];
            }
            // Another barrier over the same cells stays closed
            foreach (Barrier other in kept) if (other != barrier) ForbiddenRaster.Close(speed, other.corners, AsLine);

            Vector2 centre = Vector2.zero;
            foreach (Vector2 c in barrier.corners) centre += c;
            centre /= barrier.corners.Count;
            float reach = 0f;
            foreach (Vector2 c in barrier.corners) reach = Mathf.Max(reach, Vector2.Distance(c, centre));
            bool changes = false;
            // A barrier right beside a route that is shown (a narrow strip closed on the far side of a wall, or a stub at
            // a house corner) looks as if the route ran over it (2026-12-21, Anders); it stays only if a leg needs it to
            // stay even, not merely because the route would take the strip without it
            bool hugs = false;
            for (int k = 1; k < state.Length && !hugs; k++) hugs = Hugs(state[k], barrier.corners);
            List<KeyValuePair<int, LegState>> without = new List<KeyValuePair<int, LegState>>();
            for (int k = 1; k < state.Length && !changes; k++)
            {
                // Opening can give a leg back a way it had before, which its present choices may not pass near, so every
                // leg whose search window (as the route choice search) holds the barrier is looked at
                if (!InWindow(points, k, centre, reach)) continue;
                LegState now = Measure(points, k);
                if (Matters(state[k], now, hugs)) changes = true;
                else without.Add(new KeyValuePair<int, LegState>(k, now));
            }
            if (changes)
            {
                ForbiddenRaster.Undo(speed, reopened);   // closed again
                continue;
            }
            foreach (var pair in without) state[pair.Key] = pair.Value;
            kept.RemoveAt(b);
            b--;
            Log.Add($"pruned a barrier by leg {barrier.leg}: no leg is worse without it");
        }
    }

    // Is a point inside the window the route choice search looks at for a leg (its straight distance round it, at least 80 m)?
    bool InWindow(List<Vector2Int> points, int k, Vector2 p, float reach)
    {
        Vector2Int a = points[k - 1], b = points[k];
        float margin = Mathf.Max(0.6f * Vector2.Distance(a, b) * cellMeters, 80f) / cellMeters + reach;
        return p.x >= Mathf.Min(a.x, b.x) - margin && p.x <= Mathf.Max(a.x, b.x) + margin
            && p.y >= Mathf.Min(a.y, b.y) - margin && p.y <= Mathf.Max(a.y, b.y) + margin;
    }

    // The same choices: as many, and each about as fast
    // Does a barrier really do something for a leg (with: the leg as it is, without: the barrier opened again)?
    // Only if the leg is even with it and taking it away makes it uneven, loses its left/right pair, or gives the
    // runners a clearly quicker way (the barrier is what sends them round). A barrier that only moves slower choices
    // about, or stands on a leg that is uneven anyway, is taken away (2026-12-21, Anders: keep only the barriers that
    // really add something; that also leaves room for later legs' choices)
    bool Matters(LegState with, LegState without, bool hugs)
    {
        if (without.blocked != with.blocked) return true;
        if (!with.Fun(close)) return false;
        if (!without.Fun(close)) return true;
        if (with.leftRight && !without.leftRight) return true;
        return !hugs && without.fastest < with.fastest - Mathf.Max(QuickerSeconds, QuickerShare * with.fastest);
    }
    const float QuickerSeconds = 1f, QuickerShare = 0.02f;
    const float HugMeters = 2.5f;

    // Does a shown choice of the leg pass within HugMeters of the barrier's line?
    bool Hugs(LegState s, List<Vector2> corners)
    {
        if (s == null || s.blocked || corners.Count < 2) return false;
        float hug = HugMeters / cellMeters;
        foreach (RouteChoice c in s.choices)
            foreach (Vector2Int cell in c.cells)
            {
                Vector2 p = new Vector2(cell.x + 0.5f, cell.y + 0.5f);
                for (int i = 0; i + 1 < corners.Count; i++)
                {
                    Vector2 a = corners[i], ab = corners[i + 1] - a;
                    float t = ab.sqrMagnitude > 1e-6f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude) : 0f;
                    if (Vector2.Distance(p, a + ab * t) < hug) return true;
                }
            }
        return false;
    }

    static bool Same(LegState a, LegState b)
    {
        if (a.blocked != b.blocked || a.choices.Count != b.choices.Count) return false;
        List<float> x = new List<float>(), y = new List<float>();
        foreach (RouteChoice c in a.choices) x.Add(c.seconds);
        foreach (RouteChoice c in b.choices) y.Add(c.seconds);
        x.Sort(); y.Sort();
        for (int i = 0; i < x.Count; i++) if (Mathf.Abs(x[i] - y[i]) > Mathf.Max(1f, 0.01f * y[i])) return false;
        return true;
    }

    // Does any choice of a leg pass within reach (cells) of a point?
    static bool NearPoint(LegState s, Vector2 p, float reach)
    {
        if (s.blocked) return false;
        foreach (RouteChoice c in s.choices)
            foreach (Vector2Int cell in c.cells)
                if (Vector2.Distance(new Vector2(cell.x + 0.5f, cell.y + 0.5f), p) < reach) return true;
        return false;
    }

    // Two barriers never right next to each other (it would look like one odd shape)
    bool TooClose(Gap gap, List<Barrier> kept, List<Gap> placed)
    {
        float min = MinBetweenMeters / cellMeters;
        if (placed != null) foreach (Gap g in placed) if (Vector2.Distance(g.centre, gap.centre) < min) return true;
        foreach (Barrier b in kept)
        {
            Vector2 c = Vector2.zero;
            foreach (Vector2 p in b.corners) c += p;
            c /= b.corners.Count;
            if (Vector2.Distance(c, gap.centre) < min) return true;
        }
        return false;
    }

    // Evens out a leg with several choices: while the slowest choice is more than 'target' slower than the fastest,
    // the fastest (the obvious one) is closed, kept only when the rest are then more even. Every other choice
    // stays, so a leg can keep three or four ways as long as they are all about as good.
    LegState CloseMiddle(List<Vector2Int> points, int k, LegState current, List<Gap> placed,
                         List<KeyValuePair<int, float>> changed, float target, int keptCount, LegState start)
    {
        for (int round = 0; round < MaxMiddle && placed.Count < MaxPerLeg + MaxMiddle && keptCount + placed.Count < MaxBarriers && !OutOfTime; round++)
        {
            if (current.choices.Count < 3 || Spread(current) <= target) break;
            List<RouteChoice> byTime = new List<RouteChoice>(current.choices);
            byTime.Sort((x, y) => x.seconds.CompareTo(y.seconds));
            List<RouteChoice[]> tries = new List<RouteChoice[]> { new[] { byTime[0], null, null } };
            bool closed = false;
            foreach (RouteChoice[] t in tries)
            {
                if (closed || OutOfTime) break;
                int tried = 0;
                foreach (Gap gap in FindGaps(t[0].cells, points))
                {
                    if (tried++ >= 4 || OutOfTime) break;
                    if (t[1] != null && (Crosses(t[1].cells, gap) || Crosses(t[2].cells, gap))) continue;
                    List<KeyValuePair<int, float>> trial = new List<KeyValuePair<int, float>>();
                    ForbiddenRaster.Close(speed, gap.corners, AsLine, trial);
                    LegState after = Measure(points, k);
                    List<Gap> with = new List<Gap>(placed) { gap };
                    bool good = !after.blocked && after.Fun(target) && after.fastest <= start.fastest * MaxMiddleSlowdown
                                && after.choices.Count >= 2 && Spread(after) < Spread(current)
                                && KeepsAway(after, gap, with)
                                && (t[1] == null || after.leftRight || BothSides(after, gap, with));
                    if (Verbose) Log.Add($"   leg {k} middle {t[0].seconds:0}s gap {gap.width * cellMeters:0.0} m at ({gap.centre.x:0},{gap.centre.y:0}): "
                                         + (after.blocked ? "blocked" : Describe(after) + (after.leftRight ? " L/R" : "") + (KeepsAway(after, gap, with) ? "" : " near")) + (good ? " KEPT" : ""));
                    if (!good)
                    {
                        ForbiddenRaster.Undo(speed, trial);
                        continue;
                    }
                    changed.AddRange(trial);
                    placed.Add(gap);
                    current = after;
                    closed = true;
                    break;
                }
            }
            if (!closed) break;
        }
        return current;
    }

    // How much slower the slowest choice is than the fastest
    static float Spread(LegState s)
    {
        float min = float.MaxValue, max = 0f;
        foreach (RouteChoice c in s.choices) { min = Mathf.Min(min, (float)c.seconds); max = Mathf.Max(max, (float)c.seconds); }
        return min > 0f && s.choices.Count > 0 ? max / min : float.MaxValue;
    }

    // Does a route run through a barrier's passage?
    bool Crosses(List<Vector2Int> route, Gap gap)
    {
        foreach (Vector2Int c in route)
        {
            Vector2 p = new Vector2(c.x + 0.5f, c.y + 0.5f);
            Vector2 ab = gap.b - gap.a;
            float t = Mathf.Clamp01(Vector2.Dot(p - gap.a, ab) / Mathf.Max(0.001f, ab.sqrMagnitude));
            if (Vector2.Distance(p, gap.a + ab * t) < 3f / cellMeters) return true;
        }
        return false;
    }

    // Whether a route goes through (or right past) the passage
    static bool PassesNear(List<Vector2Int> cells, Gap gap)
    {
        if (cells == null) return true;
        float reach = gap.width * 0.5f + 2f;
        float reach2 = reach * reach;
        foreach (Vector2Int c in cells) if ((new Vector2(c.x, c.y) - gap.centre).sqrMagnitude <= reach2) return true;
        return false;
    }

    // How far out from the straight line the two fastest choices run, on average, as a share of the leg
    static float Wide(LegState s, float legCells)
    {
        if (s == null || s.choices.Count == 0) return 0f;
        List<RouteChoice> sorted = new List<RouteChoice>(s.choices);
        sorted.Sort((a, b) => a.seconds.CompareTo(b.seconds));
        float sum = 0f;
        int n = Mathf.Min(2, sorted.Count);
        for (int i = 0; i < n; i++) sum += Mathf.Abs(sorted[i].side);
        return Mathf.Min(1f, sum / n / legCells);
    }

    static string Describe(LegState s)
    {
        List<string> parts = new List<string>();
        foreach (RouteChoice c in s.choices) parts.Add(c.seconds.ToString("0") + "s");
        return string.Join(" / ", parts) + " (" + ((s.ratio - 1f) * 100f).ToString("0") + " %)";
    }

    LegState Measure(List<Vector2Int> points, int k)
    {
        LegState s = new LegState();
        RouteChoiceLeg made = null;
        DateTime t0 = DateTime.UtcNow;
        try { made = generator.Make(k, points[k - 1], points[k], k * 7919 + points[k - 1].x * 31 + points[k].y); }
        catch (Exception) { made = null; }
        measures++;
        measureSeconds += (DateTime.UtcNow - t0).TotalSeconds;
        if (made != null && made.choices.Count >= 2)
        {
            s.choices = made.choices;
            float fastest = float.MaxValue, second = float.MaxValue;
            foreach (RouteChoice c in made.choices)
            {
                if (c.seconds < fastest) { second = fastest; fastest = c.seconds; s.fastestCells = c.cells; }
                else if (c.seconds < second) second = c.seconds;
            }
            s.fastest = fastest;
            s.ratio = second / Mathf.Max(0.001f, fastest);
            List<RouteChoice> sorted = new List<RouteChoice>(made.choices);
            sorted.Sort((x, y) => x.seconds.CompareTo(y.seconds));
            s.leftRight = sorted[0].side * sorted[1].side < 0f;
            return s;
        }
        RouteChoice only = generator.Fastest(points[k - 1], points[k]);
        if (only == null) { s.blocked = true; return s; }
        s.fastest = only.seconds;
        s.fastestCells = only.cells;
        s.choices.Add(only);
        return s;
    }

    // The two fastest choices pass the barrier on different sides (or round different barriers)
    bool BothSides(LegState s, Gap gap, List<Gap> placed)
    {
        List<RouteChoice> sorted = new List<RouteChoice>(s.choices);
        sorted.Sort((a, b) => a.seconds.CompareTo(b.seconds));
        if (sorted.Count < 2) return false;
        List<Gap> all = new List<Gap>(placed);
        if (!all.Contains(gap)) all.Add(gap);
        foreach (Gap g in all)
        {
            int a = SideOf(sorted[0].cells, g), b = SideOf(sorted[1].cells, g);
            if (a != 0 && b != 0 && a != b) return true;
        }
        return false;
    }

    // The two fastest choices go properly round (the houses beside the barrier), not just round the end of it
    bool KeepsAway(LegState s, Gap gap, List<Gap> placed)
    {
        List<RouteChoice> sorted = new List<RouteChoice>(s.choices);
        sorted.Sort((x, y) => x.seconds.CompareTo(y.seconds));
        float skirt = SkirtMeters / cellMeters;
        List<Gap> all = new List<Gap>(placed);
        if (!all.Contains(gap)) all.Add(gap);
        for (int i = 0; i < Mathf.Min(2, sorted.Count); i++)
        {
            foreach (Vector2Int c in sorted[i].cells)
            {
                Vector2 p = new Vector2(c.x + 0.5f, c.y + 0.5f);
                foreach (Gap g in all)
                {
                    Vector2 ab = g.b - g.a;
                    float t = Mathf.Clamp01(Vector2.Dot(p - g.a, ab) / Mathf.Max(0.001f, ab.sqrMagnitude));
                    if (Vector2.Distance(p, g.a + ab * t) < skirt) return false;
                }
            }
        }
        return true;
    }

    // Is the closed ground at a cell part of something big (at least MinWallCells closed cells joined together)?
    bool BigWall(Vector2 at)
    {
        int rows = speed.GetLength(0), cols = speed.GetLength(1);
        int x0 = Mathf.FloorToInt(at.x), y0 = Mathf.FloorToInt(at.y);
        if (x0 < 0 || y0 < 0 || x0 >= cols || y0 >= rows) return true;   // the map edge
        if (speed[y0, x0] > 0.01f) return false;
        HashSet<int> seen = new HashSet<int> { y0 * cols + x0 };
        Queue<int> queue = new Queue<int>();
        queue.Enqueue(y0 * cols + x0);
        while (queue.Count > 0 && seen.Count < MinWallCells)
        {
            int i = queue.Dequeue(), y = i / cols, x = i % cols;
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int nx = x + dx, ny = y + dy;
                    if (nx < 0 || ny < 0 || nx >= cols || ny >= rows) return true;
                    int n = ny * cols + nx;
                    if (speed[ny, nx] > 0.01f || !seen.Add(n)) continue;
                    queue.Enqueue(n);
                }
        }
        return seen.Count >= MinWallCells;
    }

    // Which side of a barrier a route passes, where it comes closest to it (0 when it is not near)
    int SideOf(List<Vector2Int> route, Gap gap)
    {
        float best = float.MaxValue;
        int side = 0;
        float reach = (gap.width / 2f + 40f / cellMeters);
        foreach (Vector2Int c in route)
        {
            Vector2 v = new Vector2(c.x + 0.5f, c.y + 0.5f) - gap.centre;
            float d = v.magnitude;
            if (d < best && d < reach)
            {
                best = d;
                side = Vector2.Dot(v, gap.normal) >= 0f ? 1 : -1;
            }
        }
        return side;
    }

    // Does any choice of a leg run near one of these barriers?
    bool Near(LegState s, List<Gap> gaps)
    {
        if (s.blocked) return false;
        foreach (RouteChoice c in s.choices)
        {
            foreach (Vector2Int cell in c.cells)
            {
                Vector2 p = new Vector2(cell.x + 0.5f, cell.y + 0.5f);
                foreach (Gap g in gaps)
                {
                    if (Vector2.Distance(p, g.centre) < g.width / 2f + 4f) return true;
                }
            }
        }
        return false;
    }

    // Narrow passages along a route (in its middle part, away from the controls), narrowest first
    List<Gap> FindGaps(List<Vector2Int> route, List<Vector2Int> points, float ends = 0.15f, float roomMeters = ControlRoomMeters)
    {
        List<Gap> found = new List<Gap>();
        if (route == null || route.Count < 8) return found;
        int rows = speed.GetLength(0), cols = speed.GetLength(1);
        int look = Mathf.Max(1, Mathf.RoundToInt(4f / cellMeters));
        int every = Mathf.Max(1, Mathf.RoundToInt(2f / cellMeters));
        float maxCells = MaxGapMeters / cellMeters;
        float controlRoom = roomMeters / cellMeters;
        int first = Mathf.RoundToInt(route.Count * ends), last = Mathf.RoundToInt(route.Count * (1f - ends));
        for (int i = Mathf.Max(first, look); i <= Mathf.Min(last, route.Count - 1 - look); i += every)
        {
            Vector2 p = new Vector2(route[i].x + 0.5f, route[i].y + 0.5f);
            bool nearControl = false;
            foreach (Vector2Int c in points)
            {
                if (Vector2.Distance(p, new Vector2(c.x + 0.5f, c.y + 0.5f)) < controlRoom) { nearControl = true; break; }
            }
            if (nearControl) continue;
            Vector2 along = ((Vector2)(route[i + look] - route[i - look])).normalized;
            if (along.sqrMagnitude < 0.5f) continue;
            Vector2 normal = new Vector2(-along.y, along.x);
            float right = Wall(p, normal, maxCells, out bool rightLine), left = Wall(p, -normal, maxCells, out bool leftLine);
            if (right < 0f || left < 0f) continue;
            // A wall drawn as a line with a strip of ground just behind it (a hedge with a private area a few metres
            // on): the barrier goes on over the strip to what is behind, so it does not look open on the map
            // (2026-12-21, Anders on ML test: a barrier ended at a hedge, the strip behind it looked runnable)
            if (rightLine) Beyond(p, normal, ref right, ref rightLine);
            if (leftLine) Beyond(p, -normal, ref left, ref leftLine);
            float width = right + left;
            if (width > maxCells || width * cellMeters < MinGapMeters) continue;
            // Centred in the passage
            Vector2 a = p + normal * right, b = p - normal * left;
            if ((!rightLine && !BigWall(p + normal * right)) || (!leftLine && !BigWall(p - normal * left))) continue;
            Vector2 centre = (a + b) / 2f;
            float into = IntoWallMeters / cellMeters, onto = LineWallMeters / cellMeters;
            // A line across the passage, from inside one wall to inside the other (just over a wall drawn as a line:
            // the ground behind it may be a street of its own)
            List<Vector2> corners = new List<Vector2> { a + normal * (rightLine ? onto : into), b - normal * (leftLine ? onto : into) };
            if (snap != null) for (int c = 0; c < corners.Count; c++) corners[c] = snap(corners[c]);
            found.Add(new Gap { centre = centre, normal = normal, along = along, width = width, corners = corners, a = a, b = b });
        }
        found.Sort((x, y) => x.width.CompareTo(y.width));
        // Places at least GapSpacingMeters apart: the narrowest of each stretch
        List<Gap> spread = new List<Gap>();
        float spacing = GapSpacingMeters / cellMeters;
        foreach (Gap g in found)
        {
            bool closeBy = false;
            foreach (Gap s in spread) if (Vector2.Distance(s.centre, g.centre) < spacing) { closeBy = true; break; }
            if (!closeBy) spread.Add(g);
        }
        return spread;
    }

    void CloseGap(Gap gap, List<KeyValuePair<int, float>> changed)
    {
        ForbiddenRaster.Close(speed, gap.corners, AsLine, changed);
        if (gap.corners2 != null) ForbiddenRaster.Close(speed, gap.corners2, AsLine, changed);
    }

    // A zigzag across a wide passage: a barrier from one wall ZigShare of the way across, and a little further on one
    // from the other wall, so the runners weave between them (the way stays open, only longer)
    const float ZigMinMeters = 8f, ZigMaxMeters = 30f, ZigShare = 0.62f;
    List<Gap> Zigzags(List<Gap> gaps)
    {
        var made = new List<Gap>();
        float into = IntoWallMeters / cellMeters;
        foreach (Gap g in gaps)
        {
            float width = g.width * cellMeters;
            if (width < ZigMinMeters || width > ZigMaxMeters || g.corners2 != null) continue;
            float step = Mathf.Max(6f, 0.7f * width) / cellMeters;
            Vector2 on = g.centre + g.along * step;
            float right = Wall(on, g.normal, ZigMaxMeters / cellMeters, out _), left = Wall(on, -g.normal, ZigMaxMeters / cellMeters, out _);
            if (right < 0f || left < 0f) continue;
            float width2 = right + left;
            if (Mathf.Abs(width2 - g.width) > 0.35f * g.width) continue;   // not the same street any more
            Vector2 a = g.a, b2 = on - g.normal * left;
            var first = new List<Vector2> { a + g.normal * into, a - g.normal * (ZigShare * g.width) };
            var second = new List<Vector2> { b2 - g.normal * into, b2 + g.normal * (ZigShare * width2) };
            if (snap != null)
            {
                for (int c = 0; c < 2; c++) { first[c] = snap(first[c]); second[c] = snap(second[c]); }
            }
            made.Add(new Gap { centre = (g.centre + on) / 2f, normal = g.normal, along = g.along, width = g.width,
                               a = g.a, b = g.b, corners = first, corners2 = second });
        }
        return made;
    }

    // Past a wall drawn as a line at distance at: when more closed ground (or another line) comes within
    // StripMeters behind it, the wall is that one
    void Beyond(Vector2 p, Vector2 dir, ref float at, ref bool line)
    {
        float skip = 0.3f;
        float more = Wall(p + dir * (at + skip), dir, StripMeters / cellMeters, out bool again);
        if (more < 0f) return;
        at += skip + more;
        line = again;
    }

    // How far (in cells) from p along dir the first closed cell, or wall drawn as a line, is; -1 when there is none
    // within max. Walls, fences and house edges are lines on maps imported since 2026-12-02 (GridSteps), not closed
    // cells: a passage between two of them is a passage too (2026-12-21, Anders on ML test: barriers before the passage
    // instead of in it; the passage itself was not found)
    float Wall(Vector2 p, Vector2 dir, float max, out bool line)
    {
        line = false;
        int rows = speed.GetLength(0), cols = speed.GetLength(1);
        GridSteps steps = GridSteps.For(rows, cols);
        int px = Mathf.FloorToInt(p.x), py = Mathf.FloorToInt(p.y);
        for (float t = 0.25f; t <= max; t += 0.25f)
        {
            Vector2 q = p + dir * t;
            int x = Mathf.FloorToInt(q.x), y = Mathf.FloorToInt(q.y);
            if (x < 0 || y < 0 || x >= cols || y >= rows) return t;
            if (speed[y, x] <= 0.01f) return t;
            if (steps != null && (x != px || y != py))
            {
                if (Mathf.Abs(x - px) <= 1 && Mathf.Abs(y - py) <= 1 && steps.Blocked(px, py, x - px, y - py)) { line = true; return t; }
                px = x; py = y;
            }
        }
        return -1f;
    }
}
