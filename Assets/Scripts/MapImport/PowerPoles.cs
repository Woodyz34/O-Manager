using System;
using System.Collections.Generic;

namespace MapImport
{
    // Where the poles of a power line stand. One rule for the map picture (the short bars across the line, MapPainter),
    // the 3D world (TvWorldBuilder) and the runners' sense of place (MapFeatureIndex), so a pole on the map is a pole in
    // the forest (2026-12-28, Anders on Illern: the picture had bars every 200 m along the line and the 3D poles stood at
    // its corners, so a runner who read the map by the pylons went wrong).
    // A mapper draws a power line from pole to pole: every point of the line is one. Points closer than Closest to the
    // last pole are a curve or a slip of the hand. A stretch longer than Longest cannot hang between two poles, so
    // it gets more of them, evenly spaced.
    public static class PowerPoles
    {
        public const double Closest = 15, Longest = 350, Apart = 180;   // metres

        // xy: the line's points (x, y pairs) in any unit, metres: how many metres one unit is.
        // The poles in order along the line; angle: the line's direction there in radians (between the two stretches at a corner)
        public static List<(double x, double y, double angle)> Along(IReadOnlyList<double> xy, double metres = 1)
        {
            var at = new List<(double x, double y)>();
            int n = xy.Count / 2;
            double close = Closest / metres, far = Longest / metres;
            for (int i = 0; i < n; i++)
            {
                double x = xy[2 * i], y = xy[2 * i + 1];
                if (at.Count > 0 && Dist(at[at.Count - 1], x, y) < close)
                {
                    // The line's end always has its pole, instead of the one just before it
                    if (i < n - 1) continue;
                    if (at.Count == 1) { if (Dist(at[0], x, y) > 0) at.Add((x, y)); continue; }
                    at.RemoveAt(at.Count - 1);
                }
                if (at.Count > 0)
                {
                    (double x, double y) from = at[at.Count - 1];
                    double d = Dist(from, x, y);
                    int parts = d > far ? (int)Math.Ceiling(d * metres / Apart) : 1;
                    for (int k = 1; k < parts; k++) at.Add((from.x + (x - from.x) * k / parts, from.y + (y - from.y) * k / parts));
                }
                at.Add((x, y));
            }
            var poles = new List<(double, double, double)>(at.Count);
            for (int i = 0; i < at.Count; i++)
            {
                double dx = 0, dy = 0;
                if (i > 0) Turn(at[i - 1], at[i], ref dx, ref dy);
                if (i + 1 < at.Count) Turn(at[i], at[i + 1], ref dx, ref dy);
                if (dx * dx + dy * dy < 1e-6 && i > 0) Turn(at[i - 1], at[i], ref dx, ref dy);   // (the line turns right back)
                poles.Add((at[i].x, at[i].y, Math.Atan2(dy, dx)));
            }
            return poles;
        }

        static double Dist((double x, double y) a, double x, double y) => Math.Sqrt((a.x - x) * (a.x - x) + (a.y - y) * (a.y - y));

        static void Turn((double x, double y) a, (double x, double y) b, ref double dx, ref double dy)
        {
            double l = Dist(a, b.x, b.y);
            if (l <= 0) return;
            dx += (b.x - a.x) / l;
            dy += (b.y - a.y) / l;
        }
    }
}
