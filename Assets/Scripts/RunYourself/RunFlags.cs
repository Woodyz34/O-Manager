using System;
using System.Collections.Generic;

// Where a control's flag stands in the 3D world.
//
// A control may stand on a wall, a fence, a lake shore or at a house (CourseValidator.PunchReachCells): the 2D runner
// punches it from the nearest cell that can be run on, up to two cells away (over 20 m on a forest map). In 3D the runner
// has to come within 2 m of the flag itself, so such a control could not be punched and the race could never be finished
// (2026-12-31, found by running races outside Unity: one hand-made course in six). The flag now stands as near the
// control as a runner gets from the place the 2D runners punch it from. The circle on the map stays where it was put.
//
// That says nothing of what the 3D world builds there: a control on a wall that a runner came within 1.5 m of stood inside
// the wall, where nobody saw it (2027-01-02, Anders, the day's 3D contest). So RunWorld.PlaceFlags then looks at what is
// really built round each control (TvWorldBuilderFlags) and puts the flag where it is seen.
public static class RunFlags
{
    const float Stand = 0.4f;       // room round a runner standing at a flag
    const double Near = 1.5;        // this close to the control the flag stays on it (RunSession.PunchReach is 2 m)
    const double Step = 0.25;

    public static CoursePoint Spot(RunTerrain terrain, TvPassable passable, CourseData course, CoursePoint control)
        => Spot(terrain, passable, course, control, out _);

    // stand: where a runner can stand by it, on the side it is punched from
    public static CoursePoint Spot(RunTerrain terrain, TvPassable passable, CourseData course, CoursePoint control, out CoursePoint stand)
    {
        CoursePoint flag = PunchSides.FlagPoint(course, control);
        stand = flag;
        if (terrain == null || passable == null) return flag;
        if (!PunchSides.TryGet(course, control, out CoursePoint aim)) aim = control;
        if (!passable.RunSpot(aim.e, aim.n, out double e, out double n, out bool own)) return flag;
        if (own && !terrain.Blocked(flag.e, flag.n, Stand)) return flag;
        if (!Free(terrain, ref e, ref n, 1.6 * passable.CellSize + 3.0)) return flag;

        // From there towards the control, as far as the runner gets
        double de = flag.e - e, dn = flag.n - n, way = Math.Sqrt(de * de + dn * dn);
        for (double at = Step; at <= way; at += Step)
        {
            double te = flag.e - de * (way - at) / way, tn = flag.n - dn * (way - at) / way;
            if (!Goes(terrain, e, n, te, tn)) break;
            e = te;
            n = tn;
        }
        stand = new CoursePoint(e, n);
        de = flag.e - e;
        dn = flag.n - n;
        return de * de + dn * dn <= Near * Near ? flag : new CoursePoint(e, n);
    }

    public static bool Goes(RunTerrain terrain, double ae, double an, double be, double bn)
        => !terrain.Blocked(be, bn, Stand) && !(terrain.Crosses(ae, an, be, bn, out _, out bool wall, out _) && wall);

    // The search for where the flag of a control is seen, in a small piece of the world round it (centre ce, cn in whole
    // metres). flag and stand: from Spot
    public static TvFlagSearch Search(RunTerrain terrain, CoursePoint control, CoursePoint flag, CoursePoint stand, bool onRoof, out double ce, out double cn)
    {
        // Round the control itself, unless a runner only gets near it (the middle of a lake)
        double de = stand.e - control.e, dn = stand.n - control.n;
        CoursePoint at = de * de + dn * dn <= 4.0 * 4.0 ? control : flag;
        double e0 = ce = Math.Floor(at.e), n0 = cn = Math.Floor(at.n);
        return new TvFlagSearch
        {
            x = (float)(at.e - e0), z = (float)(at.n - n0), fromX = (float)(stand.e - e0), fromZ = (float)(stand.n - n0), onRoof = onRoof,
            goes = (ax, az, bx, bz) => Goes(terrain, e0 + ax, n0 + az, e0 + bx, n0 + bz)
        };
    }

    // The nearest spot a runner can stand on that is no walled-in corner
    static bool Free(RunTerrain terrain, ref double e, ref double n, double most)
    {
        for (double r = 0; r <= most; r += 0.5)
        {
            int turns = r == 0 ? 1 : Math.Max(8, (int)(r * 6));
            for (int k = 0; k < turns; k++)
            {
                double a = k * 2.0 * Math.PI / turns, te = e + Math.Sin(a) * r, tn = n + Math.Cos(a) * r;
                if (terrain.Blocked(te, tn, Stand) || !Roomy(terrain, te, tn)) continue;
                e = te;
                n = tn;
                return true;
            }
        }
        return false;
    }

    // One gets at least 15 m away from here, or there is a good deal of ground
    static bool Roomy(RunTerrain terrain, double e, double n)
    {
        var seen = new HashSet<(int, int)> { (0, 0) };
        var next = new Stack<(int x, int y)>();
        next.Push((0, 0));
        while (next.Count > 0)
        {
            var at = next.Pop();
            if (at.x * at.x + at.y * at.y > 30 * 30 || seen.Count > 1200) return true;
            for (int k = 0; k < 4; k++)
            {
                int x = at.x + (k == 0 ? 1 : k == 1 ? -1 : 0), y = at.y + (k == 2 ? 1 : k == 3 ? -1 : 0);
                if (seen.Contains((x, y)) || !Goes(terrain, e + at.x * 0.5, n + at.y * 0.5, e + x * 0.5, n + y * 0.5)) continue;
                seen.Add((x, y));
                next.Push((x, y));
            }
        }
        return false;
    }
}
