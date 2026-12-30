using System;
using System.Collections.Generic;

// Who in a mass start is drawn how finely (2026-12-30, Anders: a big crowd must run on a weak computer too). Distance alone
// used to decide, so at the start of a big race some thirty runners stood near enough to be drawn as finely as can be.
// Now only the nearest few that the camera sees are, how many depends on the graphics level, the next ones a little simpler,
// and so on; the ones out of the picture (they only throw a shadow into it) are always simple. Far runners are also posed
// fewer times a second. Plain C# (no Unity).
public class TvCrowd
{
    public class Member
    {
        public float distance;       // metres to the eyes, set before Choose
        public bool seen;            // in the picture (or right beside it)
        public int level = -1;       // chosen: 0 close .. 3 crowd
        public float order;
    }

    // How many at most in the first three levels, for the graphics levels Low, Medium, High and Ultra
    static readonly int[,] Most = { { 3, 10, 45 }, { 5, 18, 80 }, { 9, 32, 120 }, { 14, 60, 200 } };
    // Metres to the next level
    static readonly float[] Reach = { 9f, 28f, 48f };
    static readonly Comparison<Member> Nearer = (a, b) => a.order.CompareTo(b.order);

    // members is sorted, the nearest first. reach: the graphics level's own stretch of the distances (1 is the usual)
    public static void Choose(List<Member> members, int quality, float reach = 1f)
    {
        quality = Math.Max(0, Math.Min(3, quality));
        // (one that is drawn finely keeps it until another is clearly nearer, so nobody flickers between two bodies)
        foreach (Member m in members) m.order = m.distance * (m.level < 0 ? 1f : 1f + 0.05f * m.level) + (m.seen ? 0f : 10000f);
        members.Sort(Nearer);
        int ahead = 0;
        foreach (Member m in members)
        {
            int was = m.level, level = 0;
            while (level < 3 && m.distance > Reach[level] * reach * (was >= 0 && was <= level ? 1.12f : 1f)) level++;
            if (m.seen)
            {
                while (level < 3 && ahead >= Most[quality, level]) level++;
                ahead++;
            }
            else level = Math.Max(level, 2);
            m.level = level;
        }
    }

    // Seconds between two poses of a runner: every frame close by
    public static float Every(Member m) => !m.seen ? 0.15f : m.level <= 1 ? 0f : m.level == 2 ? 1f / 40f : 1f / 20f;
}
