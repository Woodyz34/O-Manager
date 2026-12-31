using System;

// The town's people as real-looking figures (2026-11-20, Anders: more realistic people, more animations, real body
// shapes and faces). A figure is built from a jointed body (hips, knees, shoulders, elbows, the trunk leaning, the
// head turning), so the same person can stand, walk, clap, cheer, wave, look at a phone, sit or jump; each animation
// is a short loop of frames (Animate) that RunYourself/RunPeople.cs shows one after the other.
// Bodies differ by look: men and women, tall and short, slim and broad, children; faces have eyes, brows, nose,
// mouth, ears and a little colour in the cheeks; hair in several styles, some beards, skirts.
// Faces -z, standing on y = 0.
public static partial class TvCityShapes
{
    // How the joints stand (radians). hip/knee: the thigh swung forward and the knee bent; arm: the arm swung forward
    // (pi/2 straight ahead, pi straight up), raise: out to the side (negative: in across the body), elbow: bent
    public struct Joints
    {
        public float hipL, hipR, kneeL, kneeR, armL, armR, raiseL, raiseR, elbowL, elbowR, lean, headYaw, headPitch, rise;
        public float foreInL, foreInR;   // the forearm leaned in toward the body from the upper arm's side (radians)
        public bool sit, phone, flag;

        // (2026-12-23, Anders: more natural clapping, waving, cheering and phones) Standing with the feet planted: the
        // knees follow from where the hips are. sway: the hips to a side (metres), tilt: that side's hip up, twist: the
        // shoulders turned against the hips, side: the trunk leaning over, stride: one foot ahead of the other
        public bool stand;
        public float sway, tilt, twist, side, stride, drop, headTilt;
        // Where a hand is, from the middle between the shoulders (x out to its own side, y up, z ahead; metres for a
        // grown man) and where its elbow points; the arm follows. dir: the way the fingers point; roll: the palm's turn
        public bool reachL, reachR;
        public V3 handL, handR, poleL, poleR, dirL, dirR;
        public float rollL, rollR;
        public bool mouth;               // the hands are measured from the mouth instead, along the head (calling out)
        public bool film;                // the phone held up in front of the face, taking a picture
        public float pitchL, pitchR;     // the foot: toes down (+) or up (-), walking
        public bool ground;              // the body rides as high as the leg that stands on the ground lets it
    }

    public enum Act { Idle, Walk, Clap, Cheer, Wave, Phone, Sit, Jump, Fist, Boo, Photo, SitFist }
    public const int Frames = 8;

    static readonly TvColor[] Skins =
        { TvColor.Hex("#e9be99"), TvColor.Hex("#e6b590"), TvColor.Hex("#d9a37c"), TvColor.Hex("#e6b693"), TvColor.Hex("#c98f68"), TvColor.Hex("#e1b28d"), TvColor.Hex("#a8754f") };
    static readonly TvColor[] Hairs =
        { TvColor.Hex("#3a2a1e"), TvColor.Hex("#b08a4a"), TvColor.Hex("#6b4a2e"), TvColor.Hex("#d8c08a"), TvColor.Hex("#8f8f8a"), TvColor.Hex("#1e1a18"), TvColor.Hex("#8a3f22"), TvColor.Hex("#c9a56a") };
    static readonly TvColor Eye = TvColor.Hex("#f4f1ea"), Iris = TvColor.Hex("#2c2a28"), Lips = TvColor.Hex("#a8545a"), Blush = TvColor.Hex("#e58f86");

    // One frame of an animation (frame 0 .. Frames-1 goes once round the loop)
    public static Joints Animate(Act act, int frame, int look) => Move(act, frame / (float)Frames, look, 0f);

    static float Sin(float a) => (float)Math.Sin(a);
    static float Cos(float a) => (float)Math.Cos(a);
    // 0 at a, 1 at b, soft at both ends
    static float Ease(float a, float b, float v) { float t = Math.Clamp((v - a) / (b - a), 0f, 1f); return t * t * (3f - 2f * t); }
    // Slow wandering between -1 and 1 that never repeats itself in a way anybody sees (t in seconds)
    static float Drift(float t, float n) => t == 0f ? 0f : 0.55f * Sin(t * 0.71f + n * 1.7f) + 0.3f * Sin(t * 1.23f + n * 3.1f) + 0.15f * Sin(t * 2.17f + n * 5.3f);

    // Standing easily: the weight on one leg, breathing, the arms hanging. p: once round per loop (radians)
    static Joints Standing(int look, float p, float t)
    {
        float side = look % 4 < 2 ? 1f : -1f;                     // which leg they like to stand on
        float w = side * (0.75f + 0.25f * Cos(p)) + 0.35f * Drift(t * 0.5f, look);
        float breath = 0.5f + 0.5f * Sin(p + 1f);
        var j = new Joints { stand = true };
        j.sway = 0.030f * w; j.tilt = 0.055f * w; j.side = -0.022f * w;
        j.stride = 0.05f * (look % 3 - 1);
        j.lean = 0.015f + 0.008f * breath;
        j.twist = 0.05f * Drift(t * 0.4f, look + 3);
        j.reachL = j.reachR = true;
        float a = 0.012f * Sin(p) + 0.01f * Drift(t, look + 1);
        j.handL = new V3(0.255f + 0.006f * breath, -0.53f, 0.065f + a); j.handR = new V3(0.255f + 0.006f * breath, -0.53f, 0.055f - a);
        j.poleL = j.poleR = new V3(0.5f, -0.1f, -1f);
        j.dirL = j.dirR = new V3(-0.06f, -1f, 0.18f);
        j.rollL = j.rollR = 0.35f;
        j.headTilt = 0.03f * w;
        return j;
    }

    // The joints at a moment of an animation: cycle in loops (goes on for ever), t in seconds for what never repeats
    // (0: just the loop, for the poses that are made once and kept)
    public static Joints Move(Act act, float cycle, int look, float t)
    {
        float ph = cycle * 6.2831853f, s = Sin(ph), c = Cos(ph);
        float s2 = Sin(2f * ph), c2 = Cos(2f * ph);
        float d1 = Drift(t, look), d2 = Drift(t, look + 7), d3 = Drift(t * 1.6f, look + 13);
        var j = new Joints();
        switch (act)
        {
            case Act.Walk:
            {
                // Heel first, rolling over the foot, the knee giving a little and swinging through; arms against the legs
                float Hip(float p) => 0.40f * Cos(p) + 0.05f * Cos(2f * p) + 0.04f;
                float Knee(float p)
                {
                    float q = p / 6.2831853f; q -= (float)Math.Floor(q);
                    float give = 0.20f * Ease(0f, 0.12f, q) * (1f - Ease(0.14f, 0.36f, q));
                    float swing = 1.02f * Ease(0.42f, 0.68f, q) * (1f - Ease(0.72f, 0.98f, q));
                    return 0.05f + give + swing;
                }
                float Foot(float p)
                {
                    float q = p / 6.2831853f; q -= (float)Math.Floor(q);
                    return -0.26f * (1f - Ease(0f, 0.09f, q)) + 0.75f * Ease(0.40f, 0.60f, q) * (1f - Ease(0.62f, 0.80f, q)) - 0.26f * Ease(0.84f, 1f, q);
                }
                float r = ph + 3.1415927f;
                j.hipL = Hip(ph); j.hipR = Hip(r); j.kneeL = Knee(ph); j.kneeR = Knee(r); j.pitchL = Foot(ph); j.pitchR = Foot(r);
                j.ground = true;
                j.armL = -0.36f * c + 0.02f; j.armR = 0.36f * c + 0.02f;
                j.raiseL = j.raiseR = 0.10f;
                j.elbowL = 0.24f + 0.16f * Math.Max(0f, -c); j.elbowR = 0.24f + 0.16f * Math.Max(0f, c);
                j.foreInL = j.foreInR = 0.12f;
                j.rollL = j.rollR = 0.35f;
                j.twist = 0.10f * c; j.sway = -0.018f * s; j.tilt = -0.045f * s;
                j.lean = 0.035f; j.headYaw = 0.12f * d1; j.headPitch = 0.04f + 0.02f * c2;
                break;
            }
            case Act.Clap:
            {
                // One hand held still, the other claps on it: a quick stroke in, a softer way out (one clap a loop)
                j = Standing(look, ph * 0.25f, t);
                float open = (float)Math.Pow(0.5f + 0.5f * c, 0.75) * (0.85f + 0.15f * d3);
                float high = look % 2 == 0 ? 0f : 0.05f;
                j.handL = new V3(0.050f + 0.045f * open, -0.185f + high, 0.255f);
                j.handR = new V3(0.030f + 0.130f * open, -0.165f + high + 0.035f * open, 0.265f - 0.02f * open);
                j.poleL = new V3(0.75f, -1f, -0.25f); j.poleR = new V3(0.85f + 0.15f * open, -1f, -0.25f);
                j.dirL = new V3(-0.16f, 0.62f, 0.78f); j.dirR = new V3(-0.30f + 0.30f * open, 0.66f, 0.72f);
                j.rollL = -0.30f; j.rollR = 0.18f;
                j.lean += 0.02f + 0.006f * c; j.twist += 0.04f * d2;
                j.headYaw = 0.10f * d1; j.headPitch = 0.02f + 0.02f * d3; j.headTilt += 0.05f * d2;
                break;
            }
            case Act.Cheer:
            {
                // Each their own way: both arms up, a fist pumping, or hands urging the runner on
                j = Standing(look, ph * 0.5f, t);
                j.drop = 0.022f * (0.5f + 0.5f * c2);
                j.lean = 0.01f; j.twist = 0.10f * s + 0.05f * d1; j.sway += 0.015f * s;
                j.headPitch = -0.08f; j.headYaw = -0.5f * j.twist; j.headTilt += 0.04f * s;
                if (look % 12 == 0)
                {
                    // the flag swung over the head in one hand, the other fist up beside it now and then
                    j.flag = true;
                    j.handR = new V3(0.24f + 0.09f * s, 0.36f + 0.02f * c2, 0.14f); j.poleR = new V3(1f, -0.25f, 0.35f); j.dirR = new V3(-0.1f + 0.35f * s, 1f, 0.15f); j.rollR = 0.3f;
                    j.handL = new V3(0.17f, -0.08f + 0.05f * c2, 0.25f); j.poleL = new V3(0.7f, -1f, -0.3f); j.dirL = new V3(-0.15f, 1f, 0.25f); j.rollL = 0.2f;
                }
                else if (look % 4 != 3)
                {
                    // arms up and out in a loose V, shaken from the elbows, not quite together
                    float a = s2, b = Sin(2f * ph - 0.9f);
                    j.handL = new V3(0.31f + 0.035f * a, 0.45f + 0.04f * b, 0.12f); j.handR = new V3(0.33f + 0.035f * b, 0.47f + 0.04f * a, 0.11f);
                    j.poleL = j.poleR = new V3(1f, -0.35f, 0.45f);
                    j.dirL = new V3(-0.05f + 0.22f * a, 1f, 0.12f); j.dirR = new V3(0.02f + 0.22f * b, 1f, 0.10f);
                    j.rollL = j.rollR = 1.1f;
                }
                else
                {
                    // the fist pumping by the shoulder, the other arm bent
                    float pump = 0.5f + 0.5f * c2;
                    j.handR = new V3(0.20f, 0.02f + 0.20f * pump, 0.24f - 0.03f * pump); j.poleR = new V3(0.65f, -1f, 0.15f); j.dirR = new V3(-0.12f, 1f, 0.12f); j.rollR = 0.25f;
                    j.handL = new V3(0.20f, -0.22f + 0.05f * pump, 0.20f); j.poleL = new V3(0.7f, -1f, -0.5f); j.dirL = new V3(-0.35f, 0.75f, 0.7f); j.rollL = 0.2f;
                }
                break;
            }
            case Act.Wave:
            {
                // The upper arm out to the side, the forearm up beside the head and swinging from the elbow, palm to the
                // runner; the hand trails a little behind. The other arm hangs
                j = Standing(look, ph * 0.5f, t);
                float swing = 0.30f * s * (0.85f + 0.15f * d3), trail = 0.26f * Sin(ph - 0.75f);
                float up = look % 2 == 0 ? 0.02f : -0.05f;        // some wave high, some by the shoulder
                j.handR = new V3(0.30f + 0.23f * Sin(swing), 0.16f + up + 0.21f * (Cos(swing) - 1f), 0.17f);
                j.poleR = new V3(0.75f, -1f, -0.05f);
                j.dirR = new V3(0.05f + Sin(swing) + trail, 1f, 0.12f); j.rollR = 1.35f;
                j.twist += 0.05f; j.side += 0.025f; j.headTilt -= 0.05f; j.headPitch = -0.03f; j.headYaw = 0.05f * d1;
                break;
            }
            case Act.Phone:
            {
                // Reading in a phone held low in one hand, the thumb moving; now and then a look up
                j = Standing(look, ph, t);
                float glance = Ease(0.55f, 0.9f, d1);
                j.handR = new V3(0.075f, -0.215f + 0.004f * s2, 0.245f); j.poleR = new V3(0.55f, -1f, -0.45f);
                j.dirR = new V3(-0.42f, 0.55f, 0.72f); j.rollR = -0.75f;
                if (look % 2 == 0)
                {
                    j.handL = new V3(0.085f, -0.235f, 0.235f); j.poleL = new V3(0.6f, -1f, -0.45f);
                    j.dirL = new V3(-0.60f, 0.45f, 0.66f); j.rollL = -0.55f;
                }
                j.headPitch = 0.50f - 0.42f * glance; j.headYaw = -0.06f + 0.35f * glance * (look % 3 - 1);
                j.lean += 0.035f; j.phone = true;
                break;
            }
            case Act.Photo:
            {
                // Filming the runner: the phone in both hands in front of the face, the elbows in, held as still as one can
                j = Standing(look, ph * 0.5f, t);
                float hold = 0.004f * s + 0.005f * d3;
                j.handR = new V3(0.105f, 0.015f + hold, 0.315f); j.handL = new V3(0.105f, 0.010f + hold, 0.315f);
                j.poleR = new V3(0.42f, -1f, -0.05f); j.poleL = new V3(0.50f, -1f, -0.05f);
                j.dirR = new V3(-0.22f, 0.93f, 0.28f); j.dirL = new V3(-0.22f, 0.93f, 0.28f);
                j.rollL = j.rollR = 0.15f;
                j.headPitch = 0.05f; j.headTilt += 0.03f * d2; j.lean += 0.01f;
                j.phone = j.film = true;
                break;
            }
            case Act.Sit:
            case Act.SitFist:
                j.sit = true;
                j.hipL = j.hipR = 1.5f; j.kneeL = j.kneeR = 1.45f;
                // (2026-12-26, Anders: a man on a bench held his hands up in the air) The hands rest: one on each thigh,
                // together in the lap, or one on the seat beside; the elbows hang by the sides
                j.lean = -0.06f + 0.012f * Drift(t * 0.5f, look); j.headYaw = 0.35f * s + 0.3f * d1; j.headPitch = 0.06f + 0.05f * d2;
                j.reachL = j.reachR = true;
                j.handL = j.handR = new V3(0.115f, -0.365f, 0.27f);
                j.poleL = j.poleR = new V3(0.55f, -0.6f, -1f);
                j.dirL = j.dirR = new V3(-0.12f, -0.12f, 1f);
                j.rollL = j.rollR = 1.45f;
                switch (look % 3)
                {
                    case 1:   // the hands in the lap, one over the other
                        j.handL = new V3(0.075f, -0.375f, 0.205f); j.handR = new V3(0.065f, -0.35f, 0.225f);
                        j.dirL = j.dirR = new V3(-0.85f, -0.12f, 0.55f);
                        break;
                    case 2:   // one hand on the seat beside, leaning a little on it
                        j.handL = new V3(0.27f, -0.42f, 0.03f); j.dirL = new V3(0.15f, -0.45f, 1f); j.poleL = new V3(0.5f, 0f, -1f);
                        j.side = -0.03f;
                        break;
                }
                if (act == Act.SitFist)
                {
                    // Hit by a snowball: stays on the bench and shakes a fist
                    j.reachR = false; j.rollR = 0f;
                    j.armR = 1.15f + 0.08f * s2; j.raiseR = 0.28f; j.elbowR = 1.85f + 0.22f * s2; j.foreInR = 0.28f;
                    j.lean = 0.05f; j.headYaw = 0f;
                }
                break;
            case Act.Jump:
                // Jumping up and down with the arms up (the height of the jump is added by RunPeople)
                float crouch = Math.Max(0f, -c);
                j.kneeL = j.kneeR = 0.15f + 0.9f * crouch; j.hipL = j.hipR = 0.08f + 0.5f * crouch;
                j.rise = -0.12f * crouch;
                j.armL = j.armR = 2.6f - 0.6f * crouch; j.raiseL = j.raiseR = 0.4f; j.elbowL = j.elbowR = 0.3f;
                j.lean = 0.15f * crouch; j.headPitch = -0.15f;
                break;
            case Act.Fist:
                // Shaking a fist at someone (a snowball hit them, 2026-12-18, Anders): the upper arm forward and a little
                // out to the side, the elbow bent about a right angle, the forearm straight up, so the fist is in front of
                // the shoulder at the height of the face, jerking; the other arm hanging
                j.armR = 1.15f + 0.08f * s2; j.raiseR = 0.28f; j.elbowR = 1.85f + 0.22f * s2; j.foreInR = 0.28f;
                j.armL = 0.12f; j.raiseL = 0.08f; j.elbowL = 0.3f;
                j.lean = 0.08f; j.headPitch = 0.05f; j.kneeL = 0.08f; j.kneeR = 0.12f;
                break;
            case Act.Boo:
            {
                // Calling through the hands, leaning into a long "Bu!": a hand up along each side of the mouth, the
                // palms towards each other and the fingers ahead of the lips (2026-12-26, Anders: they were folded under the chin)
                j = Standing(look, ph * 0.5f, t);
                j.mouth = true;
                j.handL = new V3(0.080f, -0.108f, -0.010f); j.handR = new V3(0.078f, -0.104f, -0.006f);
                j.poleL = j.poleR = new V3(0.62f, -1f, 0.05f);
                j.dirL = j.dirR = new V3(-0.10f, 1f, 0.46f);
                j.rollL = j.rollR = -0.6f;
                j.lean = 0.05f + 0.035f * s2; j.headPitch = -0.10f + 0.05f * s2; j.headYaw = 0f;
                break;
            }
            default:
            {
                // Standing: the weight going over from one leg to the other, looking about; each with their hands their way
                j = Standing(look, ph, t);
                float over = 0.5f + 0.5f * Cos(ph);
                if (t == 0f) { j.sway *= 2f * over - 1f; j.tilt *= 2f * over - 1f; j.side *= 2f * over - 1f; }
                j.headYaw = 0.30f * s + 0.30f * d1; j.headPitch = 0.03f + 0.05f * d2;
                if (look % 12 == 0)
                {
                    // the ones who swing a flag (Cheer) hold it ready
                    j.flag = true;
                    j.handR = new V3(0.21f, -0.30f, 0.22f); j.poleR = new V3(0.5f, -1f, -0.5f); j.dirR = new V3(-0.05f, 0.95f, 0.30f); j.rollR = 0.3f;
                }
                switch (look % 5)
                {
                    case 1:   // hands held together in front
                        j.handL = new V3(0.045f, -0.43f, 0.165f); j.handR = new V3(0.025f, -0.415f, 0.185f);
                        j.poleL = j.poleR = new V3(1f, -0.25f, -0.55f);
                        j.dirL = new V3(-0.75f, -0.75f, 0.1f); j.dirR = new V3(-0.75f, -0.72f, 0.1f); j.rollL = j.rollR = 0.1f;
                        break;
                    case 3:   // a hand on the hip
                        j.handL = new V3(0.205f, -0.365f, 0.035f); j.poleL = new V3(1f, 0.1f, -0.55f); j.dirL = new V3(-0.55f, -0.35f, 0.7f); j.rollL = 0.9f;
                        break;
                }
                break;
            }
        }
        return j;
    }

    // A person of a look in the given joints. child: a child of about 1.2 m. level: TvHuman.Town near .. TvHuman.Far.
    // (2026-11-25) The body is TvHuman's smooth skinned body, the same kind of person as the runners: the joints
    // below are turned into a pose of its bones and the skin follows. Drawn with TvPeople.shader.
    public static TvPeopleShape Person(TvRandom random, int look, bool child, Joints j, int level = TvHuman.Town, Season season = Season.Any)
    {
        TvHuman.Body body = TownBody(Math.Abs(look), child, j.sit, season);
        TvHuman.Rig rig = TownRig(body, j);
        TvPeopleData.Skin skin = body.Skin(level);
        TvHuman.Posed(body, level, rig, out float[] pos, out float[] nrm);
        var shape = new TvPeopleShape { positions = pos, normals = nrm, colors = skin.col, uvs = skin.uv, tints = skin.tint, triangles = skin.tri };
        if (j.phone || j.flag) shape = shape.With(Held(random, rig, j));
        shape.TurnAround();     // the town's shapes face -z
        return shape;
    }

    // The same person as a plain coloured shape (people who are part of the street: on benches, in crowds)
    public static TvShape Figure(TvRandom random, int look, bool child, Joints j, int level = TvHuman.Mid)
    {
        // (without the game's files, in a tool or a test, the benches are empty)
        if (!TvPeopleData.Ready) return new TvShape { positions = new float[0], normals = new float[0], colors = new byte[0], triangles = new int[0] };
        TvHuman.Body body = TownBody(Math.Abs(look), child, j.sit);
        TvHuman.Rig rig = TownRig(body, j);
        TvPeopleData.Skin skin = body.Skin(level);
        TvHuman.Posed(body, level, rig, out float[] pos, out float[] nrm);
        var shape = new TvShape { positions = pos, normals = nrm, colors = (byte[])skin.plain.Clone(), triangles = (int[])skin.tri.Clone() };
        if (j.phone || j.flag) shape = Join(shape, Held(random, rig, j));
        for (int i = 0; i < pos.Length; i += 3)
        {
            shape.positions[i] = -shape.positions[i]; shape.positions[i + 2] = -shape.positions[i + 2];
            shape.normals[i] = -shape.normals[i]; shape.normals[i + 2] = -shape.normals[i + 2];
        }
        return shape;
    }

    // Dressed for the time of year (TvPeopleSeason), or for any
    public enum Season { Any, Summer, Winter }

    public static TvHuman.Body TownBody(int l, bool child, bool sit, Season season = Season.Any) =>
        TvHuman.Make(TownLook(l, child, sit, season), "town/" + l + "/" + (child ? 1 : 0) + "/" + (sit ? 1 : 0) + "/" + (int)season);

    // Where the thing in the hand is and how it is turned: a phone between the fingers with its screen to the face, a
    // flag's stick through the fist
    public static TvHuman.Frame HeldAt(TvHuman.Rig rig, Joints j)
    {
        V3 h = rig.wrist[1] + (rig.hand[1] - rig.wrist[1]) * 0.75f;
        if (!j.phone)
        {
            V3 up = (rig.hand[1] - rig.wrist[1]).Normalized;
            V3 side = V3.ProjectOnPlane(rig.chestRight, up).Normalized;
            return new TvHuman.Frame { o = h, x = side, y = up, z = V3.Cross(side, up) };
        }
        V3 eyes = rig.neckTop + rig.headUp * 0.13f + rig.headFwd * 0.08f;
        if (j.film) h = (h + rig.wrist[0] + (rig.hand[0] - rig.wrist[0]) * 0.75f) * 0.5f;
        else h += (rig.hand[1] - rig.wrist[1]) * 0.2f;
        V3 away = (h - eyes).Normalized, x = V3.ProjectOnPlane(rig.chestRight, away).Normalized;
        return new TvHuman.Frame { o = h - away * 0.012f, x = x, y = V3.Cross(away, x), z = away };
    }

    // The thing itself round its own middle, the back of a phone along +z
    public static TvShape HeldShape(TvRandom random, bool phone, bool film)
    {
        var b = new TvShapeBuilder(random);
        if (phone)
        {
            float w = film ? 0.076f : 0.037f, h = film ? 0.037f : 0.076f;
            b.Box(-w, -h, -0.004f, w, h, 0.005f, TvColor.Hex("#1c1d22"));
            b.Box(-w + 0.004f, -h + 0.004f, -0.0052f, w - 0.004f, h - 0.004f, -0.004f, TvColor.Hex("#8fb4cc"));
            b.Box(w - 0.030f, h - 0.026f, 0.005f, w - 0.008f, h - 0.006f, 0.0075f, TvColor.Hex("#3a3c44"));
        }
        else
        {
            Beam(b, 0f, -0.09f, 0f, 0f, 0.55f, 0f, 0.014f, 0.014f, Wood);
            SwedishFlag(b, 0f, 0.55f, 0f, 0.4f, 0f);
        }
        return b.Done();
    }

    static TvShape Held(TvRandom random, TvHuman.Rig rig, Joints j)
    {
        TvShape s = HeldShape(random, j.phone, j.film);
        TvHuman.Frame f = HeldAt(rig, j);
        for (int i = 0; i < s.positions.Length; i += 3)
        {
            V3 p = f.o + f.x * s.positions[i] + f.y * s.positions[i + 1] + f.z * s.positions[i + 2];
            V3 n = f.x * s.normals[i] + f.y * s.normals[i + 1] + f.z * s.normals[i + 2];
            s.positions[i] = p.x; s.positions[i + 1] = p.y; s.positions[i + 2] = p.z;
            s.normals[i] = n.x; s.normals[i + 1] = n.y; s.normals[i + 2] = n.z;
        }
        return s;
    }

    // Two shapes as one
    static TvShape Join(TvShape a, TvShape b)
    {
        int va = a.positions.Length / 3;
        var tri = new int[a.triangles.Length + b.triangles.Length];
        Array.Copy(a.triangles, tri, a.triangles.Length);
        for (int i = 0; i < b.triangles.Length; i++) tri[a.triangles.Length + i] = b.triangles[i] + va;
        T[] Cat<T>(T[] x, T[] y) { var r = new T[x.Length + y.Length]; Array.Copy(x, r, x.Length); Array.Copy(y, 0, r, x.Length, y.Length); return r; }
        return new TvShape { positions = Cat(a.positions, b.positions), normals = Cat(a.normals, b.normals), colors = Cat(a.colors, b.colors), triangles = tri };
    }

    // What a person of a look wears and how they are built (the same mapping as the first town people)
    public static TvHuman.Look TownLook(int l, bool child, bool sit, Season season = Season.Any)
    {
        bool female = l % 2 == 1;
        var lk = new TvHuman.Look
        {
            female = female,
            child = child,
            height = child ? 1.12f + 0.08f * (l / 3 % 3) : (female ? 1.64f : 1.78f) + 0.05f * (l * 7 % 5 - 2),
            girth = child ? 0.95f : 0.88f + 0.09f * (l * 5 % 5),
            skin = Skins[l * 3 % Skins.Length == 6 && l % 5 != 0 ? 1 : l * 3 % Skins.Length],
            hair = Hairs[(l / 2 + l * 3) % Hairs.Length],
            top = Clothes[(l * 7 + 1) % Clothes.Length],
            bottom = Trousers[(l / 3) % Trousers.Length],
            shoe = l % 4 == 1 ? TvColor.Hex("#e8e6e0") : l % 4 == 2 ? TvColor.Hex("#5a3a28") : Shoe,
            sole = TvColor.Hex("#3a3532")
        };
        if (child && lk.hair.Equals(Hairs[4])) lk.hair = Hairs[1 + l % 3];
        if (!child && !female && l % 9 == 4) lk.hair = Hairs[4];   // some grey
        var own = new Random(l * 7919 + (child ? 31 : 7));
        lk.sleeves = l % 3 == 2 ? 1 : 2;
        lk.leather = !child && l % 4 == 2;
        // A jacket over a shirt, a striped shirt, a jumper or a plain top with other sleeves; a T-shirt (a jacket does not go with a skirt: they grow into each other)
        bool skirt = female && !sit && !child && l % 3 == 0;
        int kind = own.Next(100);
        lk.topPiece = lk.sleeves == 1 ? "tee" : child || skirt || kind < 45 ? "shirt" : kind < 75 ? "jacket" : "buttoned";
        lk.design = child ? own.Next(5) : own.Next(100) < 60 ? 0 : 4;
        lk.top2 = lk.topPiece == "buttoned" ? lk.top.Lerp(TvColor.Hex("#f2efe8"), 0.6f) : own.Next(2) == 0 ? lk.top.Shade(0.6f) : lk.top.Lerp(TvColor.Hex("#f2efe8"), 0.7f);
        if (lk.topPiece == "jacket") lk.top = new[] { TvColor.Hex("#4a5240"), TvColor.Hex("#2f3a4c"), TvColor.Hex("#5b4b3c"), TvColor.Hex("#6e2f2c"), TvColor.Hex("#3a3b3e") }[own.Next(5)];
        lk.legs = skirt ? 2 : (l % 7 == 3 && !female ? 1 : 0);
        if (lk.legs == 1) lk.leather = false;
        if (skirt) { lk.skirt = Clothes[(l * 3 + 4) % Clothes.Length].Shade(0.9f); lk.bottom = TvColor.Hex("#2a2a30"); }
        lk.sock = own.Next(2) == 0 ? TvColor.Hex("#e8e6e0") : TvColor.Hex("#2b2e36");
        lk.beard = female || child ? 0f : l % 5 == 1 ? 0.7f : own.Next(3) == 0 ? 0.3f : 0f;
        string[] women = { "long", "pony", "bun", "bob", "bangs", "braid", "high", "french", "curly", "braids" }, men = { "short", "messy", "swept", "side", "fade", "crop", "curly" };
        string[] girls = { "long", "pony", "bob", "bangs", "braid" }, boys = { "short", "messy", "swept" };
        string[] hair = child ? (female ? girls : boys) : female ? women : men;
        lk.hairPiece = hair[(l / 2 + own.Next(2)) % hair.Length];
        TvHuman.Own(lk, own);
        // Open hands for those who clap and wave (RunPeople: by l % 3), half closed for the rest
        int open = TvPeopleData.MorphIndex(!child && l % 3 != 0 ? "open" : "loose");
        if (open >= 0) lk.face[open] = l % 12 == 0 ? 0f : 1f;   // (a fist round the flag)
        if (season != Season.Any) TvPeopleSeason.Dress(lk, l, sit, season == Season.Winter);
        return lk;
    }

    // The elbow (or knee) of a limb from a to b with two bones, bent towards pole; b is moved in when it is out of reach
    static V3 Bend(V3 a, ref V3 b, float la, float lb, V3 pole)
    {
        V3 d = b - a;
        float far = d.Length, reach = Math.Clamp(far, Math.Abs(la - lb) * 1.05f + 0.01f, (la + lb) * 0.998f);
        V3 u = d.Normalized;
        b = a + u * reach;
        float along = (la * la - lb * lb + reach * reach) / (2f * reach);
        float off = (float)Math.Sqrt(Math.Max(0f, la * la - along * along));
        return a + u * along + V3.ProjectOnPlane(pole, u).Normalized * off;
    }

    // The bones' pose for a town person's joints (facing +z here; Figure turns the shape round)
    public static TvHuman.Rig TownRig(TvHuman.Body body, Joints j)
    {
        TvHuman.Rig rest = body.rest;
        var r = rest.Copy();
        float kb = body.kb;
        float hipY = (j.sit ? 0.47f + 0.05f * kb : rest.hip.y) + j.rise;
        V3 bodyUp = new V3(j.side, Cos(j.lean), Sin(j.lean)).Normalized;
        r.right = new V3(Cos(j.tilt), Sin(j.tilt), 0f);
        r.hip = new V3(j.sway * kb, hipY, 0f);
        var ankles = new V3[2];
        if (j.stand)
        {
            // The feet stay where they are; the hips sink until both legs reach
            for (int i = 0; i < 2; i++)
            {
                float side = i == 0 ? -1f : 1f;
                ankles[i] = new V3(rest.ankle[i].x * 1.12f, rest.ankle[i].y, rest.ankle[i].z - rest.hip.z + side * j.stride * kb);
            }
            float leg = (body.thigh + body.shin) * 0.996f, top = hipY - j.drop * kb;
            for (int i = 0; i < 2; i++)
            {
                V3 h = r.right * rest.hipJ[i].x;
                float dx = r.hip.x + h.x - ankles[i].x, dz = ankles[i].z;
                float most = ankles[i].y + (float)Math.Sqrt(Math.Max(0.01f, leg * leg - dx * dx - dz * dz)) - h.y;
                bool loose = (j.tilt > 0f) == (i == 0);           // the leg without the weight may bend, it does not pull the hips down
                if (!loose || j.tilt == 0f) top = Math.Min(top, most);
            }
            r.hip.y = top;
        }
        float waistUp = (rest.waist - rest.hip).Length, chestUp = rest.chest.y - rest.hip.y, neckLen = (rest.neckTop - rest.chest).Length;
        r.waist = r.hip + bodyUp * waistUp;
        r.chest = r.hip + bodyUp * chestUp;
        V3 neckDir = new V3(j.side * 0.5f, Cos(j.lean * 0.5f + 0.1f), Sin(j.lean * 0.5f + 0.1f)).Normalized;
        r.neckTop = r.chest + neckDir * neckLen;
        // The shoulders lean the other way than the hips, and turn
        V3 across = new V3(Cos(j.twist) * Cos(j.tilt * 0.5f), -Sin(j.tilt * 0.5f), -Sin(j.twist));
        r.chestRight = V3.ProjectOnPlane(across, bodyUp).Normalized;
        V3 ahead = V3.Cross(r.chestRight, bodyUp);
        // The head: turned by yaw, nodding by pitch (forward is +z), leaning to a side by tilt
        float cy = Cos(j.headYaw), sy = Sin(j.headYaw), cp = Cos(j.headPitch), sp = Sin(j.headPitch);
        r.headFwd = new V3(sy * cp, -sp, cy * cp);
        r.headUp = (new V3(sy * sp, cp, cy * sp) + new V3(cy, 0f, -sy) * j.headTilt).Normalized;
        float lowest = float.MaxValue;
        for (int i = 0; i < 2; i++)
        {
            float side = i == 0 ? -1f : 1f;
            V3 hj = r.hip + r.right * rest.hipJ[i].x;
            V3 kn, an, foot = rest.toe[i] - rest.ankle[i];
            if (j.stand)
            {
                an = ankles[i];
                float turn = 0.13f * side;                         // the toes a little outwards, and the knee over them
                foot = new V3(foot.x + foot.z * Sin(turn), foot.y, foot.z * Cos(turn));
                kn = Bend(hj, ref an, body.thigh, body.shin, new V3(Sin(turn), 0f, 1f));
            }
            else
            {
                float hip = i == 0 ? j.hipL : j.hipR, knee = i == 0 ? j.kneeL : j.kneeR, pitch = i == 0 ? j.pitchL : j.pitchR;
                kn = hj + new V3(rest.knee[i].x - rest.hipJ[i].x, -body.thigh * Cos(hip), body.thigh * Sin(hip));
                float sa = hip - knee;
                an = kn + new V3(rest.ankle[i].x - rest.knee[i].x, -body.shin * Cos(sa), body.shin * Sin(sa));
                if (pitch != 0f) foot = new V3(foot.x, foot.y * Cos(pitch) - foot.z * Sin(pitch), foot.z * Cos(pitch) + foot.y * Sin(pitch));
                // How low the foot reaches: its toes or its heel
                float heel = 0.055f * kb;
                lowest = Math.Min(lowest, Math.Min(an.y + foot.y - rest.toe[i].y, an.y - rest.ankle[i].y * Cos(pitch) - heel * Sin(-pitch)));
                if (!j.sit && !j.ground && an.y < rest.ankle[i].y)
                {
                    // A foot never goes into the ground: the body rises on it
                    float lift = rest.ankle[i].y - an.y;
                    an.y += lift; kn.y += lift * 0.5f;
                }
            }
            r.hipJ[i] = hj; r.knee[i] = kn; r.ankle[i] = an; r.toe[i] = an + foot;

            float arm = i == 0 ? j.armL : j.armR, raise = i == 0 ? j.raiseL : j.raiseR, elbow = i == 0 ? j.elbowL : j.elbowR;
            V3 sh = r.chest + bodyUp * (rest.shoulder[i].y - rest.chest.y) + r.chestRight * rest.shoulder[i].x;
            float roll = i == 0 ? j.rollL : j.rollR;
            if (i == 0) r.rollL = roll; else r.rollR = roll;
            V3 Out(V3 v) => r.chestRight * (side * v.x) + bodyUp * v.y + ahead * v.z;
            if (i == 0 ? j.reachL : j.reachR)
            {
                V3 hand = (i == 0 ? j.handL : j.handR) * kb;
                V3 at = r.chest + Out(hand);
                if (j.mouth)
                {
                    // (a child's head is nearly as big as a grown man's)
                    float head = 0.5f + 0.5f * kb;
                    V3 headRight = V3.Cross(r.headUp, r.headFwd).Normalized;
                    at = r.neckTop + r.headFwd * (0.118f * head) + headRight * (side * hand.x) + r.headUp * hand.y + r.headFwd * hand.z;
                }
                float lifted = Math.Clamp(((at - sh).Normalized.y + 0.25f) / 1.1f, 0f, 1f) * kb;
                sh += new V3(-side * 0.022f * lifted, 0.070f * lifted, 0f);
                V3 bend = Bend(sh, ref at, body.upper, body.fore, Out(i == 0 ? j.poleL : j.poleR));
                r.shoulder[i] = sh; r.elbow[i] = bend; r.wrist[i] = at;
                // The hand bends at the wrist, but never far from the way the forearm goes
                V3 fore = (at - bend).Normalized, finger = Out(i == 0 ? j.dirL : j.dirR).Normalized;
                float same = V3.Dot(fore, finger);
                if (same < 0.45f) finger = V3.Lerp(fore, finger, 0.5f).Normalized;
                r.hand[i] = at + finger * body.handLen;
                continue;
            }
            V3 Dir(float swing, float out_)
            {
                float fy = -Cos(swing + j.lean), fz = Sin(swing + j.lean);
                return (r.chestRight * (side * Math.Abs(fy) * Sin(out_) + side * 0.06f) + new V3(0f, fy * Cos(out_), 0f) + ahead * fz).Normalized;
            }
            // The shoulder follows an arm that is lifted: up and in towards the neck
            V3 ad = Dir(arm, raise);
            float up = Math.Clamp((ad.y + 0.25f) / 1.1f, 0f, 1f) * kb;
            sh += new V3(-side * 0.022f * up, 0.075f * up, 0f);
            V3 el = sh + ad * body.upper;
            V3 fd = Dir(arm + elbow, raise - (i == 0 ? j.foreInL : j.foreInR));
            V3 wr = el + fd * body.fore;
            r.shoulder[i] = sh; r.elbow[i] = el; r.wrist[i] = wr; r.hand[i] = wr + fd * body.handLen;
        }
        if (j.ground) Shift(r, new V3(0f, -lowest, 0f));
        return r;
    }

    static void Shift(TvHuman.Rig r, V3 by)
    {
        r.hip += by; r.waist += by; r.chest += by; r.neckTop += by;
        for (int i = 0; i < 2; i++)
        {
            r.hipJ[i] += by; r.knee[i] += by; r.ankle[i] += by; r.toe[i] += by;
            r.shoulder[i] += by; r.elbow[i] += by; r.wrist[i] += by; r.hand[i] += by;
        }
    }

    // On the way from one pose (k 0) to another (k 1): each bone turned part of the way, none shorter than it is
    public static TvHuman.Rig Between(TvHuman.Rig a, TvHuman.Rig b, float k)
    {
        if (k >= 1f) return b;
        var r = b.Copy();
        V3 Way(V3 from, V3 a0, V3 a1, V3 b0, V3 b1) => from + V3.Lerp((a1 - a0).Normalized, (b1 - b0).Normalized, k).Normalized * (b1 - b0).Length;
        r.hip = V3.Lerp(a.hip, b.hip, k);
        r.right = V3.Lerp(a.right, b.right, k).Normalized; r.chestRight = V3.Lerp(a.chestRight, b.chestRight, k).Normalized;
        r.waist = Way(r.hip, a.hip, a.waist, b.hip, b.waist); r.chest = Way(r.waist, a.waist, a.chest, b.waist, b.chest); r.neckTop = Way(r.chest, a.chest, a.neckTop, b.chest, b.neckTop);
        r.headFwd = V3.Lerp(a.headFwd, b.headFwd, k).Normalized; r.headUp = V3.Lerp(a.headUp, b.headUp, k).Normalized;
        r.rollL = a.rollL + (b.rollL - a.rollL) * k; r.rollR = a.rollR + (b.rollR - a.rollR) * k;
        for (int i = 0; i < 2; i++)
        {
            r.hipJ[i] = V3.Lerp(a.hipJ[i], b.hipJ[i], k); r.ankle[i] = V3.Lerp(a.ankle[i], b.ankle[i], k); r.toe[i] = Way(r.ankle[i], a.ankle[i], a.toe[i], b.ankle[i], b.toe[i]);
            V3 foot = r.ankle[i];
            r.knee[i] = Bend(r.hipJ[i], ref foot, (b.knee[i] - b.hipJ[i]).Length, (b.ankle[i] - b.knee[i]).Length, V3.Lerp(a.knee[i] - a.hipJ[i], b.knee[i] - b.hipJ[i], k) + V3.Fwd * 0.3f);
            r.shoulder[i] = r.chest + V3.Lerp(a.shoulder[i] - a.chest, b.shoulder[i] - b.chest, k);
            r.elbow[i] = Way(r.shoulder[i], a.shoulder[i], a.elbow[i], b.shoulder[i], b.elbow[i]);
            r.wrist[i] = Way(r.elbow[i], a.elbow[i], a.wrist[i], b.elbow[i], b.wrist[i]);
            r.hand[i] = Way(r.wrist[i], a.wrist[i], a.hand[i], b.wrist[i], b.hand[i]);
        }
        return r;
    }
}

// A person as a mesh for TvPeople.shader
public class TvPeopleShape
{
    public float[] positions, normals;
    public byte[] colors;        // r, g, b and the kind (TvPeopleData)
    public float[] uvs;          // u, v in the people's picture
    public float[] tints;        // the second colour
    public int[] triangles;

    // With a plain coloured thing held in the hand
    public TvPeopleShape With(TvShape b)
    {
        int n = tints.Length, m = b.positions.Length / 3;
        T[] Cat<T>(T[] x, T[] y) { var r = new T[x.Length + y.Length]; Array.Copy(x, r, x.Length); Array.Copy(y, 0, r, x.Length, y.Length); return r; }
        var col = new byte[m * 4];
        var uv = new float[m * 2];
        TvPeopleData.Plain(out float pu, out float pv);
        for (int i = 0; i < m; i++)
        {
            col[i * 4] = b.colors[i * 3]; col[i * 4 + 1] = b.colors[i * 3 + 1]; col[i * 4 + 2] = b.colors[i * 3 + 2]; col[i * 4 + 3] = 60;
            uv[i * 2] = pu; uv[i * 2 + 1] = pv;
        }
        var tri = new int[b.triangles.Length];
        for (int i = 0; i < tri.Length; i++) tri[i] = b.triangles[i] + n;
        return new TvPeopleShape
        {
            positions = Cat(positions, b.positions), normals = Cat(normals, b.normals), colors = Cat(colors, col), uvs = Cat(uvs, uv),
            tints = Cat(tints, new float[m]), triangles = Cat(triangles, tri)
        };
    }

    // Half round, to face -z as the town's shapes do
    public void TurnAround()
    {
        for (int i = 0; i < positions.Length; i += 3)
        {
            positions[i] = -positions[i]; positions[i + 2] = -positions[i + 2];
            normals[i] = -normals[i]; normals[i + 2] = -normals[i + 2];
        }
    }
}
