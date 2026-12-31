using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace MapImport
{
    // The metres between two contours that a map may have (2026-12-31, Anders: 50 m picked by mistake for Skärsjön made
    // its hills ten times too steep; "1 till 5"). It is picked from a list (import, Edit map), and a map that already has
    // another one is built again with the usual one for its scale (SymbolRules.Equidistance, MapUpdates.IsOld).
    public static class ContourIntervals
    {
        public const double Min = 1, Max = 5;

        static readonly double[] Usual = { 1, 1.5, 2, 2.5, 3, 4, 5 };

        public static bool Allowed(double metres) => metres >= Min && metres <= Max;   // (false for NaN)

        // The list to pick from; an allowed one that is not usual (1.25) is in it too when the map has it
        public static List<double> Choices(double current)
        {
            var list = new List<double>(Usual);
            if (Allowed(current) && !list.Exists(v => Same(v, current)))
            {
                list.Add(current);
                list.Sort();
            }
            return list;
        }

        public static bool Same(double a, double b) => System.Math.Abs(a - b) < 0.01;

        public static string Label(double metres) => metres.ToString("0.##", CultureInfo.InvariantCulture) + " m";

        const string Name = @"(?:\bekv\w*|\w*ekvidist\w*|\w*[eé]quidist\w*|\w*quidistanz\w*|\bcontour\s+interval|\bkäyräväli)";
        const string Metres = @"(\d+(?:[.,]\d+)?)\s*m(?:et(?:er|re)s?)?\b";
        static readonly Regex After = new Regex(Name + @"[^\d]{0,12}" + Metres, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static readonly Regex Before = new Regex(Metres + @"\s*" + Name, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        // The contour interval written in a text on the map ("Ekvidistans 5 m"), 0 when there is none or the texts
        // disagree. The map files have no setting for it.
        public static double Written(MapFile map)
        {
            double found = 0;
            foreach (MapObject o in map.objects)
            {
                double here = Read(o.text);
                if (here <= 0) continue;
                if (found > 0 && !Same(found, here)) return 0;
                found = here;
            }
            return found;
        }

        public static double Read(string text)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            Match m = After.Match(text);
            if (!m.Success) m = Before.Match(text);
            return m.Success && double.TryParse(m.Groups[1].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : 0;
        }
    }
}
