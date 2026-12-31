using System;
using System.Collections.Generic;

// Where a control's flag stands in the 3D world.
//
// A control may stand on a wall, a fence, a lake shore or at a house (CourseValidator.PunchReachCells): the 2D runner
// punches it from the nearest cell that can be run on, up to two cells away (over 20 m on a forest map). In 3D the runner
// has to come within 2 m of the flag itself, so such a control could not be punched and the race could never be finished
// (2026-12-31, found by running races outside Unity: one hand-made course in six). The flag now stands as near the
// control as a runner gets from the place the 2D runners punch it from. The circle on the map stays where it was put.
public static class RunFlags
{
    const float Stand = 0.4f;       // room round a runner standing at a flag
    const double Near = 1.5;        // this close to the control the flag stays on it (RunSession.PunchReach is 2 m)
    const double Step = 0.25;

    public static CoursePoint Spot(RunTerrain terrain, TvPassable passable, CourseData course, CoursePoint control)
    {
        CoursePoint flag = PunchSides.FlagPoint(course, control);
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
        de = flag.e - e;
        dn = flag.n - n;
        return de * de + dn * dn <= Near * Near ? flag : new CoursePoint(e, n);
    }

    static bool Goes(RunTerrain terrain, double ae, double an, double be, double bn)
        => !terrain.Blocked(be, bn, Stand) && !(terrain.Crosses(ae, an, be, bn, out _, out bool wall, out _) && wall);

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
