using System;

// Hands that really hold something (2026-12-28, Anders: the thumb went into the map, only the first finger held it, and the
// torch was in the fingers; 2026-12-29: everybody the same kind of hands as the player's own). The runner's hand hangs on one
// bone; what it holds decides the shape of its fingers, bent joint by joint by Docs/people/hands.py and kept in People.bytes
// beside the faces. They are laid into the mesh as blend shapes (TvPeopleMaterial.Skinned), so they cost next to nothing.
//   Map:     the sheet lies on the palm and all four fingers, the thumb on top of it.
//   Torch:   the palm against its outer side, the thumb along the top of it.
//   Lantern: the fingers hooked round its handle.
//   Match:   between the thumb and the first finger, the others curled in.
// In a hand's own frame (TvHuman.Frames): y along the hand, x * inward out of the palm, z towards the little finger.
public static class TvHandGrip
{
    public enum Kind { Map, Torch, Lantern, Match }
    static readonly string[] Shapes = { "map", "torch", "lantern", "match" };

    // ---- The map ----

    // The sheet over the palm (hand lengths out of it), the place on the hand it is held at, and how far the fingers point in
    // over the map from its own up-and-down: one hand at its corner, or a hand on each side
    const float Sheet = 0.1353f, SheetAt = 0.5f;
    public const float OneHand = 0.5f, EachSide = 0.62f;

    // The map in a hand. both: 0 held at a corner .. 1 at the middle of its side
    public static void MapIn(TvHuman.Frame h, float l, int i, float both, out V3 at, out V3 fwd, out V3 up)
    {
        float a = OneHand + (EachSide - OneHand) * both, c = (float)Math.Cos(a), s = (float)Math.Sin(a);
        up = h.x * (i == 0 ? 1f : -1f);
        fwd = h.y * c - h.z * s;
        V3 inwards = h.y * s + h.z * c;
        at = h.o + up * (Sheet * l) + h.y * (SheetAt * l) + fwd * (0.075f - 0.04f * both) + inwards * (0.036f + 0.022f * both);
    }

    // The way a hand points when it holds a map lying like this
    public static V3 HandOn(V3 fwd, V3 inwards, float both)
    {
        float a = OneHand + (EachSide - OneHand) * both;
        return fwd * (float)Math.Cos(a) + inwards * (float)Math.Sin(a);
    }

    // ---- The lamps ----

    // Where a lamp is in the hand (hand lengths), and the ways the lamp calls inwards, up and forwards, there
    // (Docs/people/hands3d/holds.py: the player's own grips, RunHand)
    struct Held { public V3 at, inwards, up, fwd; }
    static readonly Held Torch = new Held { at = new V3(0.2507f, 0.4288f, -0.0282f), inwards = new V3(0.9776f, -0.2102f, -0.0129f), up = new V3(-0.0989f, -0.4039f, -0.9094f), fwd = new V3(0.1859f, 0.8903f, -0.4157f) };   // (the thumb on top: 2026-12-29, Anders)
    static readonly Held Lantern = new Held { at = new V3(0.0500f, 0.3499f, -0.0147f), inwards = new V3(-0.0101f, 0.4565f, -0.8897f), up = new V3(-0.9329f, 0.3160f, 0.1727f), fwd = new V3(0.3600f, 0.8317f, 0.4226f) };
    static readonly Held Match = new Held { at = new V3(0.1800f, 0.5013f, -0.1419f), inwards = new V3(0.8291f, -0.0605f, -0.5558f), up = new V3(-0.2119f, 0.8860f, -0.4125f), fwd = new V3(0.5174f, 0.4598f, 0.7217f) };
    static readonly V3 MatchWay = new V3(0.0850f, 0.9245f, -0.3715f);

    static Held Of(Kind k) => k == Kind.Lantern ? Lantern : k == Kind.Match ? Match : Torch;

    // The hand that holds a lamp lying this way: the way out of the palm and the way the hand points
    public static void HandOnLamp(Kind kind, V3 fwd, V3 up, V3 inwards, out V3 palm, out V3 along)
    {
        Held g = Of(kind);
        palm = inwards * g.inwards.x + up * g.up.x + fwd * g.fwd.x;
        along = inwards * g.inwards.y + up * g.up.y + fwd * g.fwd.y;
    }

    // The lamp in a hand
    public static void LampIn(Kind kind, TvHuman.Frame h, float l, int i, out V3 at, out V3 fwd, out V3 up, out V3 inwards)
    {
        Held g = Of(kind);
        V3 palm = h.x * (i == 0 ? 1f : -1f);
        V3 Way(V3 v) => palm * v.x + h.y * v.y + h.z * v.z;
        at = h.o + Way(g.at) * l;
        fwd = Way(kind == Kind.Match ? MatchWay : g.fwd); up = Way(kind == Kind.Match ? g.fwd * -1f : g.up); inwards = Way(g.inwards);
    }

    // ---- The fingers ----

    // How the corners of a level's skin move (in the rest pose) when a hand holds it
    public static void Shape(TvHuman.Body body, int level, Kind kind, int i, float[] dPos, float[] dNrm)
    {
        TvPeopleData.Skin own = body.Skin(level), held = body.Holding(Shapes[(int)kind], level, out int first);
        if (held == null) return;
        for (int k = 0; k < held.Corners; k++)
        {
            if (held.pos[k * 3] < 0f != (i == 0)) continue;      // the other hand's
            int v = first + k;
            for (int c = 0; c < 3; c++)
            {
                dPos[v * 3 + c] = held.pos[k * 3 + c] - own.pos[v * 3 + c];
                dNrm[v * 3 + c] = held.nrm[k * 3 + c] - own.nrm[v * 3 + c];
            }
        }
    }
}
