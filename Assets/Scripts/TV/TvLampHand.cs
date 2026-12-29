using System;

// How the matchbox lies in the player's hand (Night-O, 2026-12-28; RunSessionLamp). The hands that hold the lamps: RunHand before
// one's own eyes, TvHandGrip for the runners the others see.
public static class TvLampHand
{
    // How the box lies before the eyes: the lid seen from above and behind, the far end pointing inwards and away
    public static void BoxLies(int i, out V3 along, out V3 up)
    {
        float inward = i == 0 ? 1f : -1f;
        up = new V3(0.05f * inward, 0.82f, -0.55f).Normalized;
        along = V3.ProjectOnPlane(new V3(0.72f * inward, 0.2f, 0.7f), up).Normalized;
    }
}

// The work with a lamp, the same to one's own eyes (RunSessionLamp) and to those of the others (TvRunnerGait.LampWork): what
// happens when, in seconds from its beginning (2026-12-29, Anders: the others only saw the match shine all of a sudden).
public static class TvLampWork
{
    // What is told to the others (RunSessionNet). Standing: a lantern that is whole again, not lit yet
    public enum Kind { None, Repair, Light, Strike, Standing }

    public const float RepairTime = 2.9f, LightTime = 5.1f, StrikeTime = 1.25f;
    // Repairing: the splinters are picked up one by one, the lantern is set up and is whole
    public const float SetUp = 2.0f, Whole = 2.3f;
    // Lighting: the match struck, held at the candle, blown out, and the lantern taken up
    public const float StrikeAt = 1.95f, CandleAt = 2.95f, BlowAt = 3.6f, TakeUp = 4.75f;
    // A new match on the move
    public const float MatchLit = 0.62f;

    public const int Shards = 6;
    public static float ShardTaken(int k) => 0.55f + 0.22f * k;

    // Where the splinters lie round the lantern
    static V3[] shardAt;
    public static V3 ShardAt(int k)
    {
        if (shardAt == null)
        {
            var random = new Random(77);
            var at = new V3[Shards];
            for (int i = 0; i < Shards; i++)
            {
                float a = (i + 0.3f + 0.4f * (float)random.NextDouble()) * 6.2831853f / Shards, d = 0.13f + 0.13f * (float)random.NextDouble();
                at[i] = new V3((float)Math.Sin(a) * d, 0.012f, (float)Math.Cos(a) * d);
            }
            shardAt = at;
        }
        return shardAt[k];
    }

    // How far the lantern's door is open (0 to 1) while it is lit
    public static float Door(float t) => t < 3f ? (t - 0.45f) / 0.35f : 1f - (t - 4.3f) / 0.25f;

    static float Smooth(float t) { t = t < 0f ? 0f : t > 1f ? 1f : t; return t * t * (3f - 2f * t); }

    // From one place to the next between two moments, soft at both ends
    public static V3 Glide(V3 a, V3 b, float from, float to, float t) => t <= from ? a : V3.Lerp(a, b, Smooth((t - from) / Math.Max(0.01f, to - from)));

    // The way the match points before the eyes: up and in; down towards the candle while it is lit. sd: its hand's side
    public static V3 MatchWay(float sd, float t)
    {
        float over = Smooth((t - StrikeAt - 0.3f) / 0.5f) * (1f - Smooth((t - CandleAt - 0.2f) / 0.3f));
        return V3.Lerp(new V3(-0.42f * sd, 0.8f, 0.4f).Normalized, new V3(-0.4f * sd, 0.36f, 0.84f).Normalized, over).Normalized;
    }

    // Where the middle of the matchbox is held before the eyes while a match is struck
    public static V3 BoxHeld(float sd) => new V3(-0.025f * sd, -0.085f, 0.4f);

    // The fingers round the match while its head is drawn along the box's near side, outwards (0 to 1)
    public static V3 StrikeFrom(float sd, float way)
    {
        TvLampHand.BoxLies(sd > 0f ? 0 : 1, out V3 along, out V3 up);
        V3 near = V3.Cross(along, up);
        if (near.z > 0f) near = -near;
        way = way < 0f ? 0f : way > 1f ? 1f : way;
        return BoxHeld(sd) + near * (TvLamps.BoxWide * 0.5f + 0.002f) + along * (0.002f + 0.034f * way) - MatchWay(sd, 0f) * TvLamps.MatchLength;
    }
}
