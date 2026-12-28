using System;

// Hands that really hold something (2026-12-28, Anders: the thumb went into the map, only the first finger held it, and the
// torch was in the fingers). The runner's hand hangs on one bone; what it holds decides the shape of its fingers, worked out
// from the open hand and laid into the mesh as a blend shape (TvPeopleMaterial.Skinned), so it costs next to nothing.
//   Map:   the sheet lies on the palm and all four fingers, the thumb on top of it.
//   Torch: the fingers go round it until they touch it, the thumb along its top.
// In a hand's own frame (TvHuman.Frames): y along the hand, x * inward out of the palm, z towards the little finger.
public static class TvHandGrip
{
    public enum Kind { Map, Torch }

    // ---- The map ----

    // The sheet over the palm (hand lengths out of it), the place on the hand it is held at, and how far the fingers point in
    // over the map from its own up-and-down: one hand at its corner, or a hand on each side
    const float Sheet = 0.15f, SheetAt = 0.5f;
    public const float OneHand = 0.5f, EachSide = 0.62f;
    static readonly V3 MapThumb = new V3(0.21f, 0.58f, -0.13f);
    static readonly float[,] MapBend = { { -0.3f, -0.16f, -0.12f }, { -0.3f, -0.18f, -0.14f }, { -0.3f, -0.16f, -0.12f }, { -0.26f, -0.16f, -0.1f } };

    // The map in a hand. both: 0 held at a corner .. 1 at the middle of its side
    public static void MapIn(TvHuman.Frame h, float l, int i, float both, out V3 at, out V3 fwd, out V3 up)
    {
        float a = OneHand + (EachSide - OneHand) * both, c = (float)Math.Cos(a), s = (float)Math.Sin(a);
        up = h.x * (i == 0 ? 1f : -1f);
        fwd = h.y * c - h.z * s;
        V3 inwards = h.y * s + h.z * c;
        at = h.o + up * (Sheet * l) + h.y * (SheetAt * l) + fwd * (0.062f - 0.04f * both) + inwards * (0.036f + 0.022f * both);
    }

    // The way a hand points when it holds a map lying like this
    public static V3 HandOn(V3 fwd, V3 inwards, float both)
    {
        float a = OneHand + (EachSide - OneHand) * both;
        return fwd * (float)Math.Cos(a) + inwards * (float)Math.Sin(a);
    }

    // ---- The torch ----

    const float Askew = 0.88f;          // between the torch and the way from the little finger to the first (radians)
    const float Under = 0.62f;          // the hand turned in under the torch (radians)
    static readonly V3 TorchAt = new V3(0.119f, 0.47f, -0.02f);     // where the torch lies on the palm

    // The hand round a torch that points along fwd: the way out of the palm and the way the hand points
    public static void HandOnTorch(V3 fwd, V3 up, V3 inwards, out V3 palm, out V3 along)
    {
        float c = (float)Math.Cos(Under), s = (float)Math.Sin(Under);
        palm = inwards * c + up * s;
        V3 over = up * c - inwards * s;
        along = fwd * (float)Math.Sin(Askew) - over * (float)Math.Cos(Askew);
    }

    // The torch in a hand
    public static void TorchIn(TvHuman.Frame h, float l, int i, out V3 at, out V3 fwd, out V3 up)
    {
        float c = (float)Math.Cos(Under), s = (float)Math.Sin(Under);
        V3 palm = h.x * (i == 0 ? 1f : -1f);
        fwd = h.y * (float)Math.Sin(Askew) - h.z * (float)Math.Cos(Askew);
        V3 over = h.y * -(float)Math.Cos(Askew) - h.z * (float)Math.Sin(Askew);
        up = palm * s + over * c;
        at = h.o + palm * (TorchAt.x * l + TvLamps.TorchGrip) + h.y * (TorchAt.y * l) + h.z * (TorchAt.z * l);
    }

    // ---- The fingers ----

    // Bends one corner of an open hand (l: the hand's length)
    public static TvLampHand.Moved Fingers(Kind kind, TvHuman.Frame h, float l, int i)
    {
        float inward = i == 0 ? 1f : -1f;
        if (kind == Kind.Map) return (ref V3 p, ref V3 n) => TvLampHand.Bent(ref p, ref n, h, l, inward, MapThumb, MapBend);
        // The torch in the hand's own frame, in hand lengths
        float r = TvLamps.TorchGrip / l;
        V3 on = TorchAt + new V3(r, 0f, 0f), way = new V3(0f, (float)Math.Sin(Askew), -(float)Math.Cos(Askew));
        V3 over = new V3(0f, -(float)Math.Cos(Askew), -(float)Math.Sin(Askew));
        V3 up = new V3((float)Math.Sin(Under), 0f, 0f) + over * (float)Math.Cos(Under);
        float[,] bend = TvLampHand.Round(on, way, r);
        V3 thumb = on + way * 0.3f + up * (r + 0.03f);
        return (ref V3 p, ref V3 n) => TvLampHand.Bent(ref p, ref n, h, l, inward, thumb, bend);
    }

    // How the corners of a level's skin move (in the rest pose) when a hand holds it; null where the hands are too simple
    public static void Shape(TvHuman.Body body, int level, Kind kind, int i, float[] dPos, float[] dNrm)
    {
        TvPeopleData.Skin own = body.Skin(level), open = body.OpenHands(level, out int first);
        if (open == null) return;
        TvHuman.Frame h = body.restFrames[TvHuman.HandL + i];
        TvLampHand.Moved move = Fingers(kind, h, body.handLen, i);
        for (int k = 0; k < open.Corners; k++)
        {
            int v = first + k;
            int bone = own.weight[v] >= 128 ? own.bones[v * 2] : own.bones[v * 2 + 1];
            if (bone != TvHuman.HandL + i) continue;
            V3 p = new V3(open.pos[k * 3], open.pos[k * 3 + 1], open.pos[k * 3 + 2]), n = new V3(open.nrm[k * 3], open.nrm[k * 3 + 1], open.nrm[k * 3 + 2]);
            move(ref p, ref n);
            dPos[v * 3] = p.x - own.pos[v * 3]; dPos[v * 3 + 1] = p.y - own.pos[v * 3 + 1]; dPos[v * 3 + 2] = p.z - own.pos[v * 3 + 2];
            dNrm[v * 3] = n.x - own.nrm[v * 3]; dNrm[v * 3 + 1] = n.y - own.nrm[v * 3 + 1]; dNrm[v * 3 + 2] = n.z - own.nrm[v * 3 + 2];
        }
    }
}
