using System;

// How a runner moves (2026-11-25: moved out of TvStickFigure so the preview can draw it too, and given many more
// running styles). Pose works out where every joint of the runner's body (TvHuman) is in this frame of the run:
// the legs swing and fold with the stride, the pelvis turns with the leading leg and the shoulders turn against it,
// the arms drive with the bent elbows (some close to the body, some flapping, some crossing in front), the feet land
// on the heel or the forefoot and push off from the toes, the head bobs or stays still, the map hand reads now and
// then, and hills, cliffs, trunks to jump, the punch at the control and getting the breath back after the finish
// all change the pose. Each runner gets one of the styles, a little changed, from its seed.
// Plain C# (V3, no Unity).
public class TvRunnerGait
{
    public struct Style
    {
        public string name;
        public float cad, stride, knee, bounce, arm, flare, lean, elbow;
        public float twist;     // shoulders turning against the hips (radians at full stride)
        public float sway;      // pelvis turning with the leading leg (radians)
        public float drop;      // the hip of the swinging leg dropping (metres)
        public float cross;     // hands swinging in across the body (0 straight .. 1 to the middle and past)
        public float kick;      // heels kicking up behind (1 normal)
        public float strike;    // landing on the heel (+) or the forefoot (-)
        public float bob;       // head nodding with each step
        public float carry;     // hands carried high (elbows bent more)
        public float wide;      // feet a little apart
    }

    public static readonly Style[] Styles =
    {
        new Style { name = "smooth elite", cad = 1f, stride = 0.82f, knee = 1.45f, bounce = 0.55f, arm = 0.8f, flare = 0.1f, lean = 0.22f, elbow = 1.6f,
                    twist = 0.18f, sway = 0.12f, drop = 0.012f, cross = 0.3f, kick = 1.25f, strike = -0.1f, bob = 0.25f, carry = 0.3f, wide = 0f },
        new Style { name = "bouncy", cad = 1.1f, stride = 0.62f, knee = 1.1f, bounce = 1.9f, arm = 0.5f, flare = 0.05f, lean = 0.1f, elbow = 1.75f,
                    twist = 0.1f, sway = 0.06f, drop = 0.006f, cross = 0.15f, kick = 0.7f, strike = 0.25f, bob = 1f, carry = 0.5f, wide = 0.01f },
        new Style { name = "flapping arms", cad = 0.93f, stride = 0.86f, knee = 1.5f, bounce = 0.9f, arm = 1.15f, flare = 0.9f, lean = 0.3f, elbow = 1.2f,
                    twist = 0.26f, sway = 0.14f, drop = 0.015f, cross = 0f, kick = 1f, strike = 0f, bob = 0.6f, carry = 0f, wide = 0.015f },
        new Style { name = "neat", cad = 1.04f, stride = 0.7f, knee = 1.25f, bounce = 0.4f, arm = 0.6f, flare = 0.3f, lean = 0.24f, elbow = 1.6f,
                    twist = 0.14f, sway = 0.09f, drop = 0.008f, cross = 0.4f, kick = 0.95f, strike = 0.1f, bob = 0.3f, carry = 0.35f, wide = 0f },
        new Style { name = "high knees", cad = 0.98f, stride = 0.8f, knee = 1.6f, bounce = 0.7f, arm = 0.9f, flare = 0.45f, lean = 0.34f, elbow = 1.4f,
                    twist = 0.2f, sway = 0.12f, drop = 0.01f, cross = 0.2f, kick = 1.3f, strike = -0.15f, bob = 0.5f, carry = 0.2f, wide = 0.01f },
        new Style { name = "shuffle", cad = 1.12f, stride = 0.56f, knee = 0.85f, bounce = 0.3f, arm = 0.45f, flare = 0.15f, lean = 0.18f, elbow = 1.9f,
                    twist = 0.08f, sway = 0.15f, drop = 0.018f, cross = 0.55f, kick = 0.45f, strike = 0.35f, bob = 0.4f, carry = 0.8f, wide = 0.02f },
        new Style { name = "arm pumper", cad = 1.02f, stride = 0.78f, knee = 1.4f, bounce = 0.6f, arm = 1.3f, flare = 0.05f, lean = 0.28f, elbow = 1.5f,
                    twist = 0.3f, sway = 0.1f, drop = 0.01f, cross = 0.05f, kick = 1.15f, strike = -0.05f, bob = 0.35f, carry = 0.15f, wide = 0f },
        new Style { name = "upright", cad = 0.9f, stride = 0.9f, knee = 1.3f, bounce = 0.8f, arm = 0.7f, flare = 0.2f, lean = 0.07f, elbow = 1.35f,
                    twist = 0.15f, sway = 0.13f, drop = 0.012f, cross = 0.25f, kick = 1f, strike = 0.3f, bob = 0.5f, carry = 0.1f, wide = 0.005f },
        new Style { name = "arms across", cad = 1.05f, stride = 0.72f, knee = 1.2f, bounce = 0.7f, arm = 0.85f, flare = -0.1f, lean = 0.2f, elbow = 1.65f,
                    twist = 0.32f, sway = 0.17f, drop = 0.012f, cross = 1f, kick = 1f, strike = 0.1f, bob = 0.45f, carry = 0.4f, wide = 0f },
        new Style { name = "heel kicker", cad = 1f, stride = 0.76f, knee = 1.75f, bounce = 0.65f, arm = 0.75f, flare = 0.2f, lean = 0.26f, elbow = 1.55f,
                    twist = 0.16f, sway = 0.1f, drop = 0.01f, cross = 0.3f, kick = 1.7f, strike = -0.2f, bob = 0.3f, carry = 0.25f, wide = 0f },
        new Style { name = "long and loping", cad = 0.88f, stride = 0.95f, knee = 1.35f, bounce = 1.1f, arm = 0.95f, flare = 0.25f, lean = 0.2f, elbow = 1.3f,
                    twist = 0.22f, sway = 0.14f, drop = 0.014f, cross = 0.2f, kick = 1.2f, strike = 0.15f, bob = 0.7f, carry = 0.05f, wide = 0.008f },
        new Style { name = "stiff arms low", cad = 1.06f, stride = 0.68f, knee = 1.15f, bounce = 0.5f, arm = 0.55f, flare = 0.35f, lean = 0.16f, elbow = 0.95f,
                    twist = 0.12f, sway = 0.11f, drop = 0.01f, cross = 0.1f, kick = 0.85f, strike = 0.2f, bob = 0.4f, carry = 0f, wide = 0.01f }
    };

    readonly TvHuman.Body body;
    public Style style;
    public int styleIndex;
    public readonly TvHuman.Rig rig = new TvHuman.Rig();

    // ---- Set from outside ----
    public V3 forward = V3.Fwd;
    public float tired, walk;
    public int readMode = -1;
    public int mapHand = -1;
    // Whole-body moves on top of the stride (2026-12-18, Anders: what the others see in a mass start should look right):
    public float fall;       // 0..1 down on the ground, face first, caught on the hands (a fall)
    public float sink;       // 0..1 through a hole in the ice: down to the chest in the water, the arms up on the edge
    public float struggle;   // a clock for the arms clawing at the ice edge (radians)
    float deep;              // 0..1 the lower crouch by the lantern
    public float pack;       // 0..1 bent down, the throwing hand scooping up snow
    public float aim;        // 0..1 a snowball held up by the shoulder, ready
    public float throwT = -1f;   // 0..1 through a throw (the arm whips forward), -1 none
    // Night-O (2026-12-28): a lamp in the hand without the map (TvLamps: the torch, the lantern or the match), and where it is
    public LampKind hold;
    public float look;       // how far down the runner looks (radians; the torch points there)
    public V3 holdPos, holdFwd = V3.Fwd, holdUp = V3.Up;
    public bool handsBusy;   // bent down over a lantern, not for snow
    // The work with the lamp (2026-12-29, Anders: everybody sees a match struck and a lantern put together and lit): what is
    // done, for how many seconds, and where on the ground the lantern is
    public TvLampWork.Kind work;
    public float workT;
    public V3 lanternAt;
    // What the hands have meanwhile: the match (where it is held, the way it points), the matchbox, and where the fingers are
    public bool matchShown, boxShown, mapAway;
    public V3 matchPos, matchWay = V3.Up, boxPos, boxFwd = V3.Fwd, boxUp = V3.Up;
    public readonly V3[] fingers = new V3[2];
    float holding;
    public bool ballShown;   // a snowball in the throwing hand (at ballPos)
    public V3 ballPos;

    // ---- The pose this frame ----
    public V3 position;
    // How closed the hands (left, right) are round the map and round the lamp, and which kind of lamp (TvHandGrip)
    public readonly float[] mapGrip = new float[2], lampGrip = new float[2];
    public readonly TvHandGrip.Kind[] gripKind = new TvHandGrip.Kind[2];
    public TvHandGrip.Kind lampKind => hold == LampKind.Lantern ? TvHandGrip.Kind.Lantern : hold == LampKind.Match ? TvHandGrip.Kind.Match : TvHandGrip.Kind.Torch;
    public V3 mapPos, mapFwd = V3.Fwd, mapUp = V3.Up;
    public float phase;
    float pace = 4f;
    public float Pace => pace;

    // Map reading: now and then, and on the way in to a control
    float readEvery, readFor, readClock, read = 1f;
    readonly Random mapRandom;
    bool swapped;
    float still, clock;
    // How it stands when it stands still (at a mass start): 0 the map in both hands, 1 the arms down, 2 a hand on the hip
    readonly int stance;
    readonly int restLeg;    // the leg without the weight: -1 the left, 1 the right


    public TvRunnerGait(TvHuman.Body body, Random random)
    {
        this.body = body;
        rig.tailAt = body.rest.tailAt;
        styleIndex = random.Next(Styles.Length);
        Style s = Styles[styleIndex];
        // A little of each runner's own
        float J() => 0.85f + (float)random.NextDouble() * 0.3f;
        s.cad *= J(); s.stride *= J(); s.knee *= J(); s.arm *= J() * 1.15f; s.lean *= J(); s.flare *= J();
        s.twist *= J(); s.sway *= J(); s.cross *= J(); s.kick *= J(); s.bob *= J();
        style = s;
        readEvery = 3f + (float)random.NextDouble() * 4f;
        readFor = 1.2f + (float)random.NextDouble() * 1.8f;
        readClock = (float)random.NextDouble() * readEvery;
        mapRandom = random;
        mapHand = random.NextDouble() < 0.85 ? -1 : 1;
        phase = (float)random.NextDouble() * 6.28f;
        stance = random.Next(3);
        restLeg = random.Next(2) == 0 ? -1 : 1;
        clock = (float)random.NextDouble() * 30f;
    }


    // ---- The stride (u from 0, the foot landing, round to 1) ----
    // Thigh and knee angles (radians) for running at a steady pace, and how far the toes point down from flat
    static readonly float[] RunThigh = { 0f, 0.36f, 0.1f, 0.2f, 0.2f, 0.02f, 0.3f, -0.24f, 0.38f, -0.42f, 0.48f, -0.44f, 0.58f, -0.18f, 0.68f, 0.26f, 0.78f, 0.6f, 0.88f, 0.66f, 0.95f, 0.5f };
    static readonly float[] RunKnee = { 0f, 0.34f, 0.1f, 0.55f, 0.2f, 0.62f, 0.3f, 0.45f, 0.38f, 0.38f, 0.48f, 0.95f, 0.58f, 1.75f, 0.68f, 1.8f, 0.78f, 1.15f, 0.88f, 0.66f, 0.95f, 0.44f };
    static readonly float[] RunPitch = { 0f, 0f, 0.06f, 0f, 0.2f, 0.02f, 0.3f, 0.3f, 0.38f, 0.72f, 0.48f, 0.85f, 0.6f, 0.6f, 0.75f, 0.25f, 0.88f, 0.05f };
    static readonly float[] WalkThigh = { 0f, 0.3f, 0.15f, 0.18f, 0.3f, 0f, 0.45f, -0.2f, 0.6f, -0.32f, 0.7f, -0.15f, 0.8f, 0.12f, 0.9f, 0.3f };
    static readonly float[] WalkKnee = { 0f, 0.05f, 0.15f, 0.2f, 0.3f, 0.1f, 0.45f, 0.08f, 0.6f, 0.45f, 0.7f, 0.95f, 0.8f, 0.6f, 0.9f, 0.1f };
    static readonly float[] WalkPitch = { 0f, -0.25f, 0.1f, 0f, 0.45f, 0.1f, 0.6f, 0.5f, 0.75f, 0.2f, 0.9f, -0.1f };

    // The pose's own scratch: a hundred runners are posed every frame, and none of them may leave rubbish behind
    readonly float[] kneeF = new float[2], kneeU = new float[2], footF = new float[2], footU = new float[2], shinA = new float[2], legU = new float[2], pitchOff = new float[2];
    readonly TvHuman.Frame[] frames = new TvHuman.Frame[TvHuman.BoneCount];

    // Eased from frame to frame (2026-12-30, smoother moves): the slope, and how fast the runner turns (radians a second)
    float slopeNow, turning, headed;
    bool begun;

    static float Frac(float x) => x - (float)Math.Floor(x);

    // A smooth loop through keyframes (u, value, u, value ...), u from 0 up to below 1
    static float Key(float[] k, float u)
    {
        int n = k.Length / 2;
        u = Frac(u);
        int i = n - 1;
        for (int j = 0; j < n; j++) if (k[j * 2] > u) { i = j - 1; break; }
        if (i < 0) i = n - 1;
        int i0 = (i - 1 + n) % n, i2 = (i + 1) % n, i3 = (i + 2) % n;
        float u1 = k[i * 2], u2 = k[i2 * 2];
        float span = u2 - u1; if (span <= 0f) span += 1f;
        float t = u - u1; if (t < 0f) t += 1f;
        t /= span;
        float p0 = k[i0 * 2 + 1], p1 = k[i * 2 + 1], p2 = k[i2 * 2 + 1], p3 = k[i3 * 2 + 1];
        // The speed through a keyframe is the same from both sides, though the keyframes are not evenly apart (it was not
        // before 2026-12-30: the legs jerked a little at each of them)
        float before = u1 - k[i0 * 2], after = k[i3 * 2] - u2;
        if (before <= 0f) before += 1f;
        if (after <= 0f) after += 1f;
        float m1 = (p2 - p0) / (before + span) * span, m2 = (p3 - p1) / (span + after) * span;
        float t2 = t * t, t3 = t2 * t;
        return p1 * (2f * t3 - 3f * t2 + 1f) + m1 * (t3 - 2f * t2 + t) + p2 * (3f * t2 - 2f * t3) + m2 * (t3 - t2);
    }

    static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;
    static float Clamp(float v, float a, float b) => v < a ? a : v > b ? b : v;
    static float InvLerp(float a, float b, float v) => Math.Abs(b - a) < 1e-9f ? 0f : Clamp01((v - a) / (b - a));
    static float Lerp(float a, float b, float t) => a + (b - a) * Clamp01(t);
    static float SmoothStep01(float t) { t = Clamp01(t); return t * t * (3f - 2f * t); }
    static float MoveTowards(float c, float t, float d) => Math.Abs(t - c) <= d ? t : c + Math.Sign(t - c) * d;
    static float Sin(float a) => (float)Math.Sin(a);
    static float Cos(float a) => (float)Math.Cos(a);

    // Turns v about the axis by a (radians)
    static V3 Turn(V3 v, V3 axis, float a)
    {
        float c = Cos(a), s = Sin(a);
        return v * c + V3.Cross(axis, v) * s + axis * (V3.Dot(axis, v) * (1f - c));
    }

    // An arm towards a hand position, the elbow bent outwards, the arm keeping its length
    static void Reach(V3 shoulder, V3 target, int side, V3 right, float share, float upper, float fore, ref V3 elbow, ref V3 hand)
    {
        V3 d = target - shoulder;
        float dist = Math.Min(d.Length, (upper + fore) * 0.985f);
        d = d.Normalized;
        V3 to = shoulder + d * dist;
        V3 bend = V3.ProjectOnPlane(right * side + V3.Up * -0.3f, d).Normalized;
        // How far out the elbow stands so both bones keep their lengths
        float a = (upper * upper - fore * fore + dist * dist) / (2f * dist);
        float out_ = (float)Math.Sqrt(Math.Max(0f, upper * upper - a * a));
        V3 mid = shoulder + d * a + bend * out_;
        elbow = V3.Lerp(elbow, mid, share);
        hand = V3.Lerp(hand, to, share);
    }

    // Keeps a two-bone limb its own length: the elbow (knee) on the line to it, the wrist (ankle) on from there
    static void Fix(V3 a, ref V3 b, ref V3 c, float l1, float l2)
    {
        V3 nb = a + (b - a).Normalized * l1;
        V3 nc = nb + (c - nb).Normalized * l2;
        b = nb; c = nc;
    }

    // The knee of a leg from the hip to the ankle, bent forward
    static V3 Knee(V3 hip, V3 ankle, float thigh, float shin, V3 fwd)
    {
        V3 d = ankle - hip;
        float dist = Math.Min(d.Length, (thigh + shin) * 0.9995f);
        d = d.Normalized;
        float a = (thigh * thigh - shin * shin + dist * dist) / (2f * dist);
        return hip + d * a + V3.ProjectOnPlane(fwd, d).Normalized * (float)Math.Sqrt(Math.Max(0f, thigh * thigh - a * a));
    }

    // Moves the runner (on the ground at x, z) by the distance it ran since the last frame and poses it.
    // ground: the ground's height there; unit: the punching unit; near: 0 far from the control, 1 at it.
    // slope: how much the ground rises per metre ahead (negative downhill); hop: 0..1 through a jump over a fallen trunk.
    public void Pose(float x, float ground, float z, float moved, V3 unit, float near, float dt, float slope, float hop, float hurdle)
    {
        Style st = style;
        float kb = body.kb, thighL = body.thigh, shinL = body.shin, upperL = body.upper, foreL = body.fore;
        float ankleH = body.rest.ankle[0].y;
        float hipW = Math.Abs(body.rest.hipJ[0].x), shW = Math.Abs(body.rest.shoulder[0].x);
        // Hills: shorter steps with high knees and a forward lean uphill, longer steps leaning back downhill.
        // Steep ground and cliffs: hands to the ground going up, a deep crouch going down.
        // (eased: the ground ahead goes up and down with every stone)
        slopeNow = begun && dt > 0f ? slopeNow + (Clamp(slope, -1.3f, 1.3f) - slopeNow) * (1f - (float)Math.Exp(-dt * 9f)) : Clamp(slope, -1.3f, 1.3f);
        float up = slopeNow;
        float climb = SmoothStep01(InvLerp(0.5f, 0.95f, up));
        float crouch = SmoothStep01(InvLerp(-0.5f, -0.95f, up));
        float uphill = Clamp01(up / 0.45f), downhill = Clamp01(-up / 0.45f);
        st.stride *= 1f - 0.3f * uphill + 0.12f * downhill * (1f - crouch) - 0.3f * climb - 0.45f * crouch;
        st.knee *= 1f + 0.35f * uphill - 0.25f * downhill;
        st.bounce *= 1f - 0.7f * Math.Max(climb, crouch);
        // Stride and rhythm follow the speed, as for a real runner: the rhythm changes only a little and the length
        // of the step makes up the rest (a slow runner takes short choppy steps at nearly the same rhythm)
        if (dt > 1e-5f) pace = Lerp(pace, moved / dt, dt * 9f);
        float cadence = Clamp(1.12f + 0.07f * pace, 1.18f, 1.62f) * st.cad * (1f - 0.22f * walk);
        float cycle = Math.Max(pace, 0.3f) / cadence;
        float stepShare = Clamp(cycle / 2.8f, 0.3f, 1.45f);
        float effort = InvLerp(0.3f, 1.3f, stepShare);
        st.stride = Math.Min(st.stride * stepShare, 1.0f);
        st.knee *= Lerp(0.62f, 1.12f, effort) * (1f - 0.45f * walk);
        st.arm *= Lerp(0.72f, 1.1f, effort) * (1f - 0.45f * walk);
        st.bounce *= Lerp(0.55f, 1.15f, effort) * (1f - 0.85f * walk);
        float run = effort * (1f - walk) * (1f - tired);
        if (dt > 1e-5f && pace > 0.4f) phase += dt * cadence * 6.2831853f;
        else phase += moved / 0.84f * 6.2831853f;
        clock += dt;
        position = new V3(x, ground, z);
        V3 fwd = new V3(forward.x, 0f, forward.z).Normalized;
        V3 right = V3.Cross(V3.Up, fwd);
        float heading = (float)Math.Atan2(fwd.x, fwd.z), swung = heading - headed;
        swung -= (float)Math.Round(swung / 6.2831853f) * 6.2831853f;
        if (!begun) turning = 0f;
        else if (dt > 1e-5f) turning += (Clamp(swung / dt, -5f, 5f) - turning) * (1f - (float)Math.Exp(-dt * 7f));
        headed = heading;
        begun = true;
        V3 P(float f, float u, float s) => position + fwd * f + V3.Up * u + right * s;

        float ph = phase;
        readClock += dt;
        if (readClock > readEvery + readFor)
        {
            readClock = 0f;
            readEvery = 3f + (float)mapRandom.NextDouble() * 5f;
            readFor = 1f + (float)mapRandom.NextDouble() * 2f;
        }
        bool standing = pace < 0.7f && near < 0.05f && tired < 0.05f && walk < 0.05f && hop < 0.05f;
        still = MoveTowards(still, standing ? 1f : 0f, dt * 2.5f);
        bool reading = readMode >= 0 ? readMode == 1 && tired < 0.3f
                     : (readClock > readEvery || near > 0.05f || climb > 0.3f || standing) && tired < 0.3f && walk < 0.5f;
        read = MoveTowards(read, reading ? 1f : 0f, dt * 3f);
        float readNow = SmoothStep01(read);
        float stillNow = SmoothStep01(still);
        float lean = st.lean + near * 0.25f + 0.2f * uphill + 0.5f * climb - 0.16f * downhill * (1f - crouch) + 0.05f * crouch
                     + 0.07f * (1f - effort) * (1f - walk) - 0.12f * walk;
        lean = Lerp(lean, 0.03f + 0.012f * Sin(clock * 1.7f), stillNow);
        lean = Lerp(lean, 0.75f + 0.05f * Sin(clock * 6f), tired);

        // ---- Legs: a stride from keyframes measured on runners (and walkers), angles from straight down ----
        // u: where a leg is in its stride, 0 the foot lands, sf it pushes off, then it swings through
        float sf = Lerp(0.36f, 0.6f, walk);
        float thAmp = st.stride / 0.8f * (1f - near * 0.5f);
        float knAmp = st.knee / 1.4f * (1f + 0.6f * (st.kick - 1f) * run);
        float strikeA = st.strike > 0f ? -0.32f * st.strike : -0.6f * st.strike;   // heel: toes up; forefoot: toes down
        void Leg(float u, float lead, out float kx, out float ky, out float fx, out float fy, out float a2, out float po)
        {
            float rt = Key(RunThigh, u), rk = Key(RunKnee, u);
            rk = Math.Min(rk, 0.62f) + Math.Max(0f, rk - 0.62f) * knAmp;
            float th = Lerp(rt * thAmp, Key(WalkThigh, u) * Math.Min(1f, thAmp * 1.1f), walk);
            float kn = Lerp(rk * Lerp(0.75f, 1f, effort), Key(WalkKnee, u), walk);
            th += 0.55f * crouch + 0.3f * climb + hop * (0.65f * lead + 0.15f);
            kn += 1.05f * crouch + 0.35f * climb + hop * (1.3f - 0.9f * lead);
            kn = Math.Max(0.03f, kn);
            kx = thighL * Sin(th); ky = -thighL * Cos(th); a2 = th - kn;
            fx = kx + shinL * Sin(a2); fy = ky - shinL * Cos(a2);
            po = Lerp(Key(RunPitch, u) + strikeA * Math.Max(0f, 1f - Math.Min(u, 1f - u) / 0.07f), Key(WalkPitch, u), walk) * Lerp(0.6f, 1f, effort);
        }
        float Support(float fx, float fy) => ankleH - fy + up * fx;    // the hip's height that puts this foot on the ground
        for (int k = 0; k < 2; k++)
        {
            // k = 0 the right leg, 1 the left (half a stride later); the leg is furthest forward at sin(p) = 1
            float p = ph + (k == 1 ? (float)Math.PI : 0f);
            float u = Frac((p - 1.5707963f) / 6.2831853f + 0.88f);
            legU[k] = u;
            Leg(u, Sin(p) > 0f ? 1f : 0f, out kneeF[k], out kneeU[k], out footF[k], out footU[k], out shinA[k], out pitchOff[k]);
        }
        // The foot that is lowest carries the body; over from one to the other without a corner in the hips' way
        float one = Support(footF[0], footU[0]), other = Support(footF[1], footU[1]);
        float hipY = 0.5f * (one + other + (float)Math.Sqrt((one - other) * (one - other) + 0.0002f));
        // Both feet off the ground between a push-off and the other foot landing: the body flies a little higher
        if (legU[0] >= sf && legU[1] >= sf)
        {
            float last = legU[0] < legU[1] ? legU[0] : legU[1];
            float t = Clamp01((last - sf) / Math.Max(0.02f, 0.5f - sf));
            hipY += st.bounce * 0.05f * run * 16f * t * t * (1f - t) * (1f - t);
        }
        hipY += Clamp(hurdle * 1.05f, 0.42f, 0.95f) * hop;
        // Standing still (2026-12-27, Anders: the runners of a mass start looked ugly: they were stuck in the middle of a
        // stride, on one leg): both feet on the ground, the weight on one leg and moved a little now and then
        float shift = -restLeg * (0.02f + 0.012f * Sin(clock * 0.6f)) * stillNow * kb;
        hipY = Lerp(hipY, body.rest.hip.y - 0.012f * kb, stillNow);

        // ---- The trunk: the pelvis turns with the leading leg, the shoulders against it ----
        V3 bodyUp = (fwd * Sin(lean) + V3.Up * Cos(lean)).Normalized;
        float swing = Sin(ph);   // + while the right leg is ahead
        float yaw = st.sway * swing * run;
        float twist = st.twist * swing * run;
        V3 hipRight = Turn(right, V3.Up, -yaw);                              // the right hip forward with the right leg
        hipRight = (hipRight + V3.Up * (st.drop / Math.Max(0.05f, hipW) * Cos(2f * ph - 0.6f) * 0.5f * run * Math.Sign(Sin(ph)))).Normalized;
        V3 chestRight = Turn(right, bodyUp, twist);                          // the right shoulder back
        V3 front = V3.Cross(chestRight, bodyUp).Normalized;
        V3 hip = P(0f, hipY, shift);
        float waistUp = (body.rest.waist - body.rest.hip).Length, chestUp = body.rest.chest.y - body.rest.hip.y;
        // The back curves a little: the waist leans less than the chest
        V3 waistDir = (fwd * Sin(lean * 0.7f) + V3.Up * Cos(lean * 0.7f)).Normalized;
        V3 waist = hip + waistDir * waistUp;
        V3 chest = waist + bodyUp * (chestUp - waistUp);
        rig.hip = hip; rig.waist = waist; rig.chest = chest;
        rig.right = hipRight; rig.chestRight = chestRight;
        float neckLen = (body.rest.neckTop - body.rest.chest).Length;
        // The head stays fairly level: the neck leans less than the back, the eyes ahead (or down at the map)
        V3 neckDir = (fwd * Sin(lean * 0.35f + 0.12f) + V3.Up * Cos(lean * 0.35f + 0.12f)).Normalized;
        rig.neckTop = chest + neckDir * neckLen;
        float nod = (14f * readNow + 6f * stillNow * readNow - 30f * tired) * 0.01745f + st.bob * 0.06f * Sin(2f * ph + 0.8f) * run + 0.08f * climb;
        V3 headFwd = (fwd * Cos(nod) - V3.Up * Sin(nod)).Normalized;
        // The head turns a little against the shoulders' turn, to keep looking ahead
        headFwd = Turn(headFwd, V3.Up, twist * 0.25f);
        // Standing: looks about at the others, not while reading
        headFwd = Turn(headFwd, V3.Up, 0.55f * Sin(clock * 0.43f) * Sin(clock * 0.29f + 1f) * stillNow * (1f - readNow));
        rig.headFwd = headFwd;
        rig.headUp = V3.Cross(headFwd, V3.Cross(V3.Up, headFwd)).Normalized;

        for (int k = 0; k < 2; k++)
        {
            float s = k == 0 ? 1f : -1f;          // k 0 right
            int i = k == 0 ? 1 : 0;               // the rig's index: 0 left, 1 right
            V3 hj = hip + hipRight * (hipW * s) + V3.Up * 0f;
            float wide = st.wide * s;
            V3 kn = hj + fwd * kneeF[k] + V3.Up * kneeU[k] + right * (wide * 0.5f - 0.004f * s);
            V3 an = hj + fwd * footF[k] + V3.Up * footU[k] + right * (wide - 0.006f * s);
            Fix(hj, ref kn, ref an, thighL, shinL);
            bool loose = restLeg == (int)s;
            float turned = (loose ? 0.24f : 0.12f) * s * stillNow;       // the toes a little outwards
            if (stillNow > 0f)
            {
                V3 foot = P(body.rest.ankle[i].z - body.rest.hip.z + (loose ? 0.07f * kb : 0f), ankleH, (Math.Abs(body.rest.ankle[i].x) * 1.15f + (loose ? 0.025f * kb : 0f)) * s);
                an = V3.Lerp(an, foot, stillNow);
                kn = V3.Lerp(kn, Knee(hj, an, thighL, shinL, Turn(fwd, V3.Up, turned)), stillNow);
                Fix(hj, ref kn, ref an, thighL, shinL);
            }
            // The foot: flat under the body, the toes up reaching forward to land (on the heel), pointing down to push off
            float pitch = pitchOff[k];
            pitch += 0.5f * crouch;
            float baseA = (float)Math.Atan2(body.rest.ankle[0].y - body.rest.toe[0].y, body.rest.toe[0].z - body.rest.ankle[0].z);
            float fa = baseA + pitch * (1f - stillNow);
            V3 toe = an + (Turn(fwd, V3.Up, turned) * Cos(fa) - V3.Up * Sin(fa)) * body.footLen + right * (0.004f * s);
            rig.hipJ[i] = hj; rig.knee[i] = kn; rig.ankle[i] = an; rig.toe[i] = toe;
        }

        // ---- Arms: one hand reaches for the punching unit near the control, the other holds the map ----
        int unitSide = V3.Dot(unit - position, right) > 0f ? 1 : -1;
        if (near <= 0.001f) swapped = false;
        else if (near > 0.15f && unitSide == mapHand && !swapped) swapped = true;
        int mapSide = swapped ? -mapHand : mapHand;
        int punchSide = -mapSide;
        rig.rollL = rig.rollR = 0f;
        V3 otherWrist = new V3(), otherHand = new V3(), otherPalm = new V3();     // the second hand on the map (both hands)
        // standing with the map held out in both hands (not with a lamp in one of them)
        float bothHands = hold != LampKind.None || handsBusy ? 0f : stillNow * (stance == 0 ? 1f : readNow);
        V3 chestFront = front;
        V3 shoulderUp = bodyUp;
        float shY = body.rest.shoulder[0].y - body.rest.chest.y;
        for (int n = 0; n < 2; n++)
        {
            int side = n == 0 ? mapSide : -mapSide;
            int i = side == 1 ? 1 : 0;
            float p = ph + (side < 0 ? (float)Math.PI : 0f);
            // The arm swings against its leg: forward while that leg is back
            float a = -st.arm * Sin(p) * 0.9f - 0.15f * run, el = st.elbow * 0.9f - 0.28f * Sin(p) * run + st.carry * 0.25f, fl = st.flare * 0.16f * (1f + 0.6f * Sin(p + 1f));
            float handIn = 0.16f + fl * 0.4f - 0.05f;
            // Hands swing in across the body as they come forward
            handIn -= st.cross * 0.11f * Math.Max(0f, -Sin(p)) * run;
            if (side == mapSide)
            {
                a = Lerp(a * 0.8f, 0.35f + 0.08f * Sin(p), readNow);
                el = Lerp(el, 1.55f, readNow);
                fl = Lerp(fl, 0.02f, readNow);
                handIn = Lerp(handIn, 0.15f, readNow);
                a = Lerp(a, 0.3f, bothHands);
                el = Lerp(el, 1.35f, bothHands);
                handIn = Lerp(handIn, 0.135f, bothHands);
            }
            // An arm hanging down, a little bent
            float down = stillNow - bothHands;
            a = Lerp(a, 0.02f + 0.02f * Sin(clock * 1.7f), down);
            el = Lerp(el, 0.28f, down);
            fl = Lerp(fl, 0.045f, down);
            handIn = Lerp(handIn, shW + (side == mapSide ? 0.085f : 0.055f), down);
            V3 shoulder = chest + chestRight * (shW * side) + shoulderUp * shY;
            // The shoulder lifts a little as its arm drives forward
            shoulder = shoulder + V3.Up * (0.012f * Math.Max(0f, -Sin(p)) * run);
            // Arm positions in the body's own directions (forward, up, out)
            V3 Arm(float f, float u, float o) => shoulder + front * f + bodyUp * u + chestRight * (o * side);
            V3 elbow = Arm(upperL * Sin(a), -upperL * Cos(a), 0.01f + fl);
            // (handIn is measured from the middle of the body)
            V3 hand = Arm(upperL * Sin(a) + foreL * Sin(a + el), -upperL * Cos(a) - foreL * Cos(a + el), handIn - shW);
            if (climb > 0f)
            {
                float f = 0.4f + 0.1f * Sin(p), lift = 0.1f * Math.Max(0f, Sin(p));
                Reach(shoulder, P(f, up * f + 0.05f + lift, 0.19f * side), side, right, climb, upperL, foreL, ref elbow, ref hand);
            }
            if (crouch > 0f)
            {
                V3 to = side == mapSide ? P(0.3f, hipY + 0.25f, 0.4f * side) : P(-0.15f, hipY - 0.05f, 0.42f * side);
                Reach(shoulder, to, side, right, crouch * 0.85f, upperL, foreL, ref elbow, ref hand);
            }
            if (hop > 0f)
            {
                hand = hand + (V3.Up * 0.12f + right * (0.08f * side)) * hop;
                elbow = elbow + right * (0.06f * side * hop);
            }
            if (tired > 0f)
                Reach(shoulder, P(0.24f, hipY - 0.2f, 0.11f * side), side, right, tired, upperL, foreL, ref elbow, ref hand);
            if (side != mapSide && bothHands > 0f)
                Reach(shoulder, otherWrist, side, right, bothHands, upperL, foreL, ref elbow, ref hand);
            if (side != mapSide && stance == 2 && down > 0f)
                Reach(shoulder, hip + right * ((hipW + 0.1f * kb) * side) + V3.Up * (0.1f * kb), side, right - fwd * (0.35f * side), down, upperL, foreL, ref elbow, ref hand);
            if (side == punchSide && near > 0f)
            {
                V3 target = unit + V3.Up * 0.05f, d = target - shoulder;
                float dist = Math.Min(d.Length, (upperL + foreL) * 0.97f);
                d = d.Normalized;
                V3 reach = shoulder + d * dist;
                float ah = (upperL * upperL - foreL * foreL + dist * dist) / (2f * dist);
                V3 mid = shoulder + d * ah;
                mid = mid + V3.Up * (-(float)Math.Sqrt(Math.Max(0f, upperL * upperL - ah * ah)) * 0.9f);
                elbow = V3.Lerp(elbow, mid, near);
                hand = V3.Lerp(hand, reach, near);
            }
            // The bones keep their lengths
            Fix(shoulder, ref elbow, ref hand, upperL, foreL);
            V3 foreDir = (hand - elbow).Normalized;
            // The hand goes on from the wrist, bent a little in a loose fist
            V3 tip = hand + (foreDir * 0.9f + front * 0.2f).Normalized * body.handLen;
            rig.shoulder[i] = shoulder; rig.elbow[i] = elbow; rig.wrist[i] = hand; rig.hand[i] = tip;
            if (side == mapSide)
            {
                // The map lies on the palm and the fingers, the thumb on top (TvHandGrip). Reading, the hand is lifted and
                // turned so that the map looks at the face; running, the palm looks up and in; hanging down, at the thigh
                const float ReadTilt = 0.6f;
                float turned = Math.Max(readNow, bothHands);
                V3 inwards = right * -side;
                V3 lift = fwd * Cos(ReadTilt) + V3.Up * Sin(ReadTilt), face = V3.Up * Cos(ReadTilt) - fwd * Sin(ReadTilt);
                V3 running = (foreDir * 0.93f + inwards * 0.3f + front * 0.12f).Normalized;
                V3 along = V3.Lerp(V3.Lerp(running, foreDir, down), TvHandGrip.HandOn(lift, inwards, bothHands), turned).Normalized;
                V3 palm = V3.Lerp(V3.Lerp(V3.Up * 0.86f + inwards * 0.5f - fwd * 0.1f, inwards + front * 0.25f, down), face, turned);
                rig.hand[i] = hand + along * body.handLen;
                PalmTo(i, V3.ProjectOnPlane(palm, along));
                if (bothHands > 0f)
                {
                    // The other hand the same on the other side of the map
                    MapAt(i, bothHands);
                    V3 across = V3.Cross(mapUp, mapFwd).Normalized;
                    V3 Mirror(V3 v) => v - across * (2f * V3.Dot(v, across));
                    otherWrist = mapPos + Mirror(hand - mapPos);
                    otherHand = Mirror(rig.hand[i] - hand);
                    otherPalm = Mirror(mapUp);
                }
            }
            else if (bothHands > 0f)
            {
                rig.hand[i] = hand + V3.Lerp(tip - hand, otherHand, bothHands).Normalized * body.handLen;
                PalmTo(i, V3.ProjectOnPlane(otherPalm, (rig.hand[i] - hand).Normalized), bothHands);
            }
            mapGrip[i] = side == mapSide ? 1f : bothHands;
            lampGrip[i] = side != mapHand && hold != LampKind.None ? 1f : 0f;
            gripKind[i] = lampKind;
            if (lampGrip[i] > 0f) mapGrip[i] = 0f;
        }
        // Into a bend the whole body leans, as a cyclist does
        float bank = Clamp(turning * pace / 9.81f * 0.8f, -0.2f, 0.2f) * (1f - stillNow) * (1f - near) * (1f - Clamp01(Math.Max(fall, Math.Max(sink, pack))));
        if (Math.Abs(bank) > 0.002f) Rotate(position, fwd, -bank);
        Special(fwd, right, mapSide, dt);
        Hair(fwd, right, run);
        MapAt(mapSide == 1 ? 1 : 0, bothHands);
    }

    // A ponytail swings from side to side with the hips, a little after them, flies up with each step, trails behind at speed
    // and out of the bend in a turn; standing, it hangs
    void Hair(V3 fwd, V3 right, float run)
    {
        float share = run * Clamp01(pace / 3.5f);
        float side = 0.42f * share * Sin(phase - 1.1f) - Clamp(turning * 0.16f, -0.4f, 0.4f) * share;
        float back = 0.1f + share * (0.22f + 0.16f * Sin(2f * phase - 0.9f));
        rig.tail = (V3.Up * -1f + right * side - fwd * back).Normalized;
    }

    // Turns a hand about itself until its palm looks the way of `palm`
    void PalmTo(int i, V3 palm, float much = 1f)
    {
        if (i == 0) rig.rollL = 0f; else rig.rollR = 0f;
        TvHuman.Frame h = TvHuman.Frames(rig, frames)[TvHuman.HandL + i];
        palm = palm * (i == 0 ? 1f : -1f);
        float roll = (float)Math.Atan2(V3.Dot(palm, h.z), V3.Dot(palm, h.x)) * much;
        if (i == 0) rig.rollL = roll; else rig.rollR = -roll;
    }

    // Where the map is: it goes with the hand whatever the body does (2026-12-28, Anders: the hand went through it)
    void MapAt(int i, float bothHands) =>
        TvHandGrip.MapIn(TvHuman.Frames(rig, frames)[TvHuman.HandL + i], body.handLen, i, bothHands, out mapPos, out mapFwd, out mapUp);

    // ---- Falls, the ice and snowballs: the whole body moved after the stride is posed ----
    void Special(V3 fwd, V3 right, int mapSide, float dt)
    {
        float upperL = body.upper, foreL = body.fore;
        int side = -mapSide;                      // the throwing hand: the one without the map
        int ti = side == 1 ? 1 : 0;
        ballShown = matchShown = boxShown = mapAway = false;
        float ground = position.y;
        bool atLantern = work == TvLampWork.Kind.Repair || work == TvLampWork.Kind.Light;
        MapAt(mapSide == 1 ? 1 : 0, 0f);
        HoldLamp(fwd, right, dt);

        // Bent down for snow: the back forward from the hips, the knees bent, the hand down to the snow
        if (pack > 0.001f)
        {
            float p = SmoothStep01(pack);
            // (down to the splinters and the wick, and up again the same way when the work is done)
            deep = atLantern && pack < 0.1f ? 1f : MoveTowards(deep, atLantern && !(work == TvLampWork.Kind.Light && workT >= TvLampWork.TakeUp) ? 1f : 0f, dt <= 0f ? 1f : dt * 2f);
            float d = SmoothStep01(deep);
            Bow(rig.hip, right, (0.95f + 0.17f * d) * p);
            Lower((0.3f + 0.23f * d) * p, fwd, right);
            if (!atLantern) Reach(rig.shoulder[ti], position + fwd * 0.42f + right * (0.18f * side) + V3.Up * 0.06f, side, right, p, upperL, foreL, ref rig.elbow[ti], ref rig.wrist[ti]);
            if (!atLantern) Hand(ti, fwd);
            if (pack > 0.6f && hold == LampKind.None && !handsBusy) { ballShown = true; ballPos = rig.hand[ti]; }
        }
        // A ball held up by the shoulder, then thrown: back and up, then a whip forward and down across the body
        float throwNow = throwT >= 0f ? Clamp01(throwT) : -1f;
        if (aim > 0.001f || throwNow >= 0f)
        {
            V3 sh = rig.shoulder[ti];
            V3 back = sh + V3.Up * 0.14f - fwd * 0.28f + right * (0.16f * side);
            V3 target = back;
            float share = SmoothStep01(aim);
            if (throwNow >= 0f)
            {
                float e = SmoothStep01(throwNow / 0.45f);
                V3 through = sh + fwd * 0.62f - V3.Up * 0.3f - right * (0.12f * side);
                target = V3.Lerp(back, through, e);
                share = 1f - SmoothStep01((throwNow - 0.7f) / 0.3f);
                // The shoulders turn into the throw
                float twist = (0.35f * e - 0.2f * (1f - e)) * share * side;
                TurnChest(twist);
                sh = rig.shoulder[ti];
                if (throwNow < 0.3f) ballShown = true;
            }
            else ballShown = true;
            Reach(sh, target, side, right, share, upperL, foreL, ref rig.elbow[ti], ref rig.wrist[ti]);
            Fix(sh, ref rig.elbow[ti], ref rig.wrist[ti], upperL, foreL);
            Hand(ti, fwd);
            if (ballShown) ballPos = rig.hand[ti];
        }
        // Down through the ice: leaning in, sunk to the chest, both forearms up on the ice ahead, clawing
        if (sink > 0.001f)
        {
            float k = SmoothStep01(sink);
            Bow(rig.hip, right, 0.3f * k);
            float drop = (rig.shoulder[0].y + rig.shoulder[1].y) * 0.5f - ground - 0.2f;
            Shift(V3.Up * (-drop * k));
            for (int i = 0; i < 2; i++)
            {
                float sd = i == 1 ? 1f : -1f;
                float claw = 0.07f * Sin(struggle + i * 2.1f);
                V3 to = position + fwd * (0.62f + claw) + right * (0.3f * sd) + V3.Up * 0.05f;
                Reach(rig.shoulder[i], to, (int)sd, right, k, upperL, foreL, ref rig.elbow[i], ref rig.wrist[i]);
                // the elbows up on the ice too, not through it
                if (rig.elbow[i].y < ground + 0.06f) rig.elbow[i] = new V3(rig.elbow[i].x, ground + 0.06f, rig.elbow[i].z);
                Fix(rig.shoulder[i], ref rig.elbow[i], ref rig.wrist[i], upperL, foreL);
                Hand(i, fwd);
            }
            rig.headFwd = (fwd + V3.Up * 0.15f).Normalized;
            rig.headUp = V3.Cross(rig.headFwd, V3.Cross(V3.Up, rig.headFwd)).Normalized;
        }
        // A fall: tipped forward over the feet to the ground, caught on the hands, the head up
        if (fall > 0.001f)
        {
            float k = SmoothStep01(fall);
            // The legs straight under the body first (they lie out behind, not one kicking up)
            for (int i = 0; i < 2; i++)
            {
                V3 kn = rig.hipJ[i] - V3.Up * body.thigh + fwd * 0.03f, an = kn - V3.Up * body.shin;
                rig.knee[i] = V3.Lerp(rig.knee[i], kn, k);
                rig.ankle[i] = V3.Lerp(rig.ankle[i], an, k);
                rig.toe[i] = V3.Lerp(rig.toe[i], an + (fwd * 0.3f - V3.Up * 0.95f).Normalized * body.footLen, k);
                Fix(rig.hipJ[i], ref rig.knee[i], ref rig.ankle[i], body.thigh, body.shin);
            }
            V3 feet = (rig.ankle[0] + rig.ankle[1]) * 0.5f;
            feet = new V3(feet.x, ground, feet.z);
            Rotate(feet, right, 1.42f * k);
            Shift(V3.Up * (0.13f * k));
            for (int i = 0; i < 2; i++)
            {
                float sd = i == 1 ? 1f : -1f;
                V3 sh = rig.shoulder[i];
                V3 to = new V3(sh.x, ground + 0.04f, sh.z) + fwd * 0.12f + right * (0.14f * sd);
                Reach(sh, to, (int)sd, right, k, upperL, foreL, ref rig.elbow[i], ref rig.wrist[i]);
                Fix(sh, ref rig.elbow[i], ref rig.wrist[i], upperL, foreL);
                Hand(i, fwd);
            }
            V3 ahead = V3.Lerp(rig.headFwd, (fwd + V3.Up * -0.3f).Normalized, k);
            rig.headFwd = ahead.Normalized;
            rig.headUp = V3.Cross(rig.headFwd, V3.Cross(V3.Up, rig.headFwd)).Normalized;
        }
        if (hold != LampKind.None) LampAt(mapHand == -1 ? 1 : 0, fwd, right);
        if (work != TvLampWork.Kind.None && fall < 0.05f && sink < 0.05f) LampWork(fwd, right);
    }

    // ---- The work with the lamp, as it is done before the runner's own eyes (RunSessionLamp) ----

    void LampWork(V3 fwd, V3 right)
    {
        float t = workT;
        int side = -mapHand, a = side == 1 ? 1 : 0, b = 1 - a;
        float sd = side;
        if (work == TvLampWork.Kind.Strike)
        {
            // On the move: the box on the map in the hand that has it, the match drawn along it, then up where it is held
            float on = SmoothStep01(t / 0.35f) * (1f - SmoothStep01((t - TvLampWork.MatchLit - 0.12f) / 0.48f));
            if (on <= 0f) return;
            LookAtWork(rig.neckTop + (fwd * 0.8f - V3.Up * 0.62f), 0.8f * on);
            Eyes(fwd * 0.8f - V3.Up * 0.6f, right, out V3 eye, out V3 ex, out V3 ey, out V3 ez);
            V3 To(V3 v) => ex * v.x + ey * v.y + ez * v.z;
            TvLampHand.BoxLies(b, out V3 along, out V3 up);
            boxFwd = To(along); boxUp = To(up);
            V3 under = eye + To(TvLampWork.BoxHeld(sd));
            // (the map's middle is further out towards its hand's side than the box)
            float lie = TvLamps.BoxThick * 0.5f + 0.005f;
            V3 mapFace = V3.ProjectOnPlane(boxUp, right).Normalized, ahead = V3.Cross(right, mapFace).Normalized;
            V3 sheet = under - boxUp * lie - right * (sd * 0.035f) + ahead * 0.03f;
            Put(b, true, TvHandGrip.Kind.Map, sheet, mapFace, TvHandGrip.HandOn(ahead, right * sd, 0f), null, on, right);
            MapAt(b, 0f);
            // the box goes with the map
            V3 across = V3.Cross(mapUp, mapFwd).Normalized;
            if (V3.Dot(across, right) < 0f) across = across * -1f;
            boxPos = V3.Lerp(mapPos + mapUp * lie + across * (sd * 0.035f) - mapFwd * 0.03f, under, on);
            boxShown = t > 0.12f && t < TvLampWork.StrikeTime - 0.12f;
            float drawn = SmoothStep01((t - TvLampWork.MatchLit + 0.12f) / 0.17f);
            WorkHand(a, eye + To(TvLampWork.StrikeFrom(sd, drawn)), To(TvLampWork.MatchWay(sd, 0f)), fwd, right, on);
            LampAt(a, fwd, right);
            return;
        }
        if (work != TvLampWork.Kind.Repair && work != TvLampWork.Kind.Light) return;

        V3 stands = lanternAt + V3.Up * -TvLamps.LanternFoot;
        V3 toMe = new V3(position.x - lanternAt.x, 0f, position.z - lanternAt.z);
        toMe = toMe.Length > 0.05f ? toMe.Normalized : fwd * -1f;
        float up_ = SmoothStep01(pack);
        LookAtWork(lanternAt + V3.Up * 0.17f, up_);
        Eyes(lanternAt + V3.Up * 0.17f - (rig.neckTop + rig.headFwd * 0.09f), right, out V3 eyes, out V3 sx, out V3 sy, out V3 sz);
        V3 Eye(V3 v) => eyes + sx * v.x + sy * v.y + sz * v.z;
        if (work == TvLampWork.Kind.Repair)
        {
            mapAway = t > 0.2f && t < TvLampWork.RepairTime - 0.25f;
            for (int i = 0; i < 2; i++)
            {
                float s = i == 1 ? 1f : -1f, last = 0.25f;
                V3 low = Eye(new V3(0.2f * s, -0.25f, 0.3f)), at = low, home = lanternAt + V3.Up * 0.13f;
                for (int k = i; k < TvLampWork.Shards; k += 2)
                {
                    float take = TvLampWork.ShardTaken(k), leave = take + 0.2f;
                    at = TvLampWork.Glide(at, lanternAt + TvLampWork.ShardAt(k), last, take, t);
                    at = TvLampWork.Glide(at, home, take, leave, t);
                    last = leave;
                }
                V3 beside = lanternAt + V3.Up * 0.2f + right * (0.085f * s);
                at = TvLampWork.Glide(at, beside, Math.Max(last, TvLampWork.SetUp - 0.25f), TvLampWork.SetUp, t);
                float share = SmoothStep01(t / 0.35f) * (1f - SmoothStep01((t - TvLampWork.Whole - 0.1f) / 0.35f));
                WorkHand(i, at, null, fwd, right, share);
                mapGrip[i] = mapAway ? 0f : mapGrip[i];
            }
            return;
        }

        // ---- Lit: the door, a match out of the pocket, struck, the candle, blown out, the lantern up ----
        if (t >= TvLampWork.TakeUp)
        {
            // From the ground up to where it is carried
            float gone = SmoothStep01((t - TvLampWork.TakeUp) / (TvLampWork.LightTime - TvLampWork.TakeUp));
            if (hold == LampKind.Lantern && gone < 1f)
            {
                V3 at = V3.Lerp(stands, holdPos, gone);
                at.y = Math.Max(at.y, stands.y);
                TvHandGrip.HandOnLamp(TvHandGrip.Kind.Lantern, fwd, V3.Up, right * -sd, out V3 palm, out V3 round);
                Put(a, false, TvHandGrip.Kind.Lantern, at, palm, round, null, 1f, right);
                LampAt(a, fwd, right);
            }
            return;
        }
        mapAway = t > 0.2f;
        V3 Knob()
        {
            // The door turns on its left side; the lantern stands with it to the runner
            float open = SmoothStep01(TvLampWork.Door(t)) * 2.007f, w = TvLamps.DoorWide - 0.005f;
            V3 lx = V3.Cross(V3.Up, toMe), hinge = TvLamps.DoorHinge;
            float x = hinge.x + w * Cos(open) - 0.012f * Sin(open), z = hinge.z + w * Sin(open) + 0.012f * Cos(open);
            return stands + lx * x + V3.Up * -0.21f + toMe * z;
        }
        V3 knob = Knob(), wayNow = TvLampWork.MatchWay(sd, t), way = sx * wayNow.x + sy * wayNow.y + sz * wayNow.z;
        V3 pocket = rig.hip + right * (0.2f * sd) - fwd * 0.12f + V3.Up * 0.02f, pocket2 = rig.hip - right * (0.2f * sd) - fwd * 0.12f + V3.Up * 0.02f;
        V3 wick = stands + V3.Up * -0.238f - way * (TvLamps.MatchLength + 0.004f);
        V3 one = Eye(new V3(0.2f * sd, -0.25f, 0.3f));
        one = TvLampWork.Glide(one, knob, 0.1f, 0.42f, t);
        one = TvLampWork.Glide(one, pocket, 0.85f, 1.2f, t);
        one = TvLampWork.Glide(one, Eye(TvLampWork.StrikeFrom(sd, 0f)), 1.35f, 1.75f, t);
        one = TvLampWork.Glide(one, Eye(TvLampWork.StrikeFrom(sd, 1f)), TvLampWork.StrikeAt - 0.12f, TvLampWork.StrikeAt + 0.06f, t);
        one = TvLampWork.Glide(one, wick, TvLampWork.StrikeAt + 0.3f, TvLampWork.CandleAt - 0.15f, t);
        one = TvLampWork.Glide(one, Eye(new V3(0.01f * sd, -0.09f, 0.2f)), TvLampWork.CandleAt + 0.2f, TvLampWork.BlowAt - 0.12f, t);
        one = TvLampWork.Glide(one, pocket, TvLampWork.BlowAt + 0.15f, TvLampWork.BlowAt + 0.4f, t);
        one = TvLampWork.Glide(one, knob, TvLampWork.BlowAt + 0.45f, 4.3f, t);
        one = TvLampWork.Glide(one, stands, 4.55f, TvLampWork.TakeUp, t);
        matchShown = t > 1.2f && t < TvLampWork.BlowAt + 0.4f;
        WorkHand(a, one, matchShown ? way : (V3?)null, fwd, right, SmoothStep01(t / 0.35f));
        TvHandGrip.LampIn(TvHandGrip.Kind.Match, TvHuman.Frames(rig, frames)[TvHuman.HandL + a], body.handLen, a, out matchPos, out matchWay, out _, out _);

        TvLampHand.BoxLies(b, out V3 lies, out V3 lid);
        boxFwd = sx * lies.x + sy * lies.y + sz * lies.z; boxUp = sx * lid.x + sy * lid.y + sz * lid.z;
        // (held by its end, between the thumb and the first finger)
        V3 end = boxFwd * (TvLamps.BoxLong * 0.5f - 0.012f);
        V3 two = TvLampWork.Glide(pocket2, Eye(TvLampWork.BoxHeld(sd)) - end, 1.3f, 1.7f, t);
        two = TvLampWork.Glide(two, Eye(new V3(-0.17f * sd, -0.16f, 0.36f)) - end, TvLampWork.StrikeAt + 0.25f, TvLampWork.StrikeAt + 0.6f, t);
        two = TvLampWork.Glide(two, pocket2, TvLampWork.BlowAt + 0.1f, TvLampWork.BlowAt + 0.45f, t);
        float twoOn = SmoothStep01((t - 0.65f) / 0.35f) * (1f - SmoothStep01((t - TvLampWork.BlowAt - 0.5f) / 0.35f));
        WorkHand(b, two, boxFwd, fwd, right, twoOn);
        boxShown = t > 1.2f && t < TvLampWork.BlowAt + 0.4f;
        boxPos = fingers[b] + end;
        mapGrip[0] = mapAway ? 0f : mapGrip[0];
        mapGrip[1] = mapAway ? 0f : mapGrip[1];
    }

    // The head turned to what the hands do
    void LookAtWork(V3 at, float much)
    {
        V3 want = (at - rig.neckTop).Normalized;
        rig.headFwd = V3.Lerp(rig.headFwd, want, much).Normalized;
        rig.headUp = V3.Cross(rig.headFwd, V3.Cross(V3.Up, rig.headFwd)).Normalized;
    }

    // The eyes, and what is right, up and ahead as they look that way
    void Eyes(V3 look, V3 right, out V3 eye, out V3 x, out V3 y, out V3 z)
    {
        eye = rig.neckTop + rig.headUp * (0.07f * body.kb) + rig.headFwd * (0.09f * body.kb);
        z = look.Normalized;
        x = V3.ProjectOnPlane(right, z).Normalized;
        y = V3.Cross(z, x);
    }

    // A hand at work: its fingertips at a place. way: how the match (or the box) between them points
    void WorkHand(int i, V3 at, V3? way, V3 fwd, V3 right, float share)
    {
        float s = i == 1 ? 1f : -1f;
        V3 palm, along;
        if (way.HasValue) TvHandGrip.HandOnLamp(TvHandGrip.Kind.Match, fwd, V3.Up, right * -s, out palm, out along);
        else
        {
            along = ((at - rig.shoulder[i]).Normalized * 0.8f - right * (0.25f * s)).Normalized;
            palm = right * -s - fwd * 0.35f - V3.Up * 0.2f;
        }
        Put(i, false, TvHandGrip.Kind.Match, at, palm, along, way, share, right);
        if (share < 0.5f) return;
        gripKind[i] = TvHandGrip.Kind.Match;
        lampGrip[i] = 1f;
        mapGrip[i] = 0f;
    }

    // Puts a hand so that what it holds (the map, or a thing gripped as that lamp is) is at a place. palm, along: the ways out of
    // the palm and along the hand; with a way they are turned until the match points there. share: how much of it (0 to 1)
    void Put(int i, bool map, TvHandGrip.Kind kind, V3 at, V3 palm, V3 along, V3? way, float share, V3 right)
    {
        if (share <= 0f) return;
        V3 elbow0 = rig.elbow[i], wrist0 = rig.wrist[i], hand0 = (rig.hand[i] - rig.wrist[i]).Normalized;
        float roll0 = i == 0 ? rig.rollL : rig.rollR, l = body.handLen;
        along = along.Normalized;
        V3 wrist = at - along * (l * 0.6f);
        for (int n = 0; n < 4; n++)
        {
            Reach(rig.shoulder[i], wrist, i == 1 ? 1 : -1, right, 1f, body.upper, body.fore, ref rig.elbow[i], ref rig.wrist[i]);
            Fix(rig.shoulder[i], ref rig.elbow[i], ref rig.wrist[i], body.upper, body.fore);
            rig.hand[i] = rig.wrist[i] + along * l;
            PalmTo(i, V3.ProjectOnPlane(palm, along));
            TvHuman.Frame h = TvHuman.Frames(rig, frames)[TvHuman.HandL + i];
            V3 now, points;
            if (map) TvHandGrip.MapIn(h, l, i, 0f, out now, out points, out _);
            else TvHandGrip.LampIn(kind, h, l, i, out now, out points, out _, out _);
            fingers[i] = now;
            if (n == 3) break;
            if (n == 0 && way.HasValue)
            {
                V3 axis = V3.Cross(points, way.Value);
                float turn = (float)Math.Atan2(axis.Length, V3.Dot(points, way.Value));
                if (axis.Length > 1e-4f)
                {
                    axis = axis.Normalized;
                    along = Turn(along, axis, turn);
                    palm = Turn(palm, axis, turn);
                }
                wrist = at - along * (l * 0.6f);
                continue;
            }
            wrist = rig.wrist[i] + (at - now);
        }
        if (share >= 0.999f) return;
        float roll1 = i == 0 ? rig.rollL : rig.rollR, by = roll1 - roll0;
        by -= (float)Math.Round(by / 6.2831853f) * 6.2831853f;
        V3 hand1 = (rig.hand[i] - rig.wrist[i]).Normalized;
        rig.elbow[i] = V3.Lerp(elbow0, rig.elbow[i], share);
        rig.wrist[i] = V3.Lerp(wrist0, rig.wrist[i], share);
        Fix(rig.shoulder[i], ref rig.elbow[i], ref rig.wrist[i], body.upper, body.fore);
        rig.hand[i] = rig.wrist[i] + V3.Lerp(hand0, hand1, share).Normalized * l;
        if (i == 0) rig.rollL = roll0 + by * share; else rig.rollR = roll0 + by * share;
        TvHuman.Frame f = TvHuman.Frames(rig, frames)[TvHuman.HandL + i];
        if (map) TvHandGrip.MapIn(f, l, i, 0f, out fingers[i], out _, out _);
        else TvHandGrip.LampIn(kind, f, l, i, out fingers[i], out _, out _, out _);
    }

    public void HeldNow() => holding = 1f;

    // The hand without the map holds a lamp out: the torch low and straight ahead, the lantern higher with the hand flat
    // over its handle, the match a little in front of the chest. It swings only a little with the steps.
    void HoldLamp(V3 fwd, V3 right, float dt)
    {
        holding = MoveTowards(holding, hold == LampKind.None ? 0f : 1f, dt <= 0f ? 1f : dt * 3f);
        int side = -mapHand, i = side == 1 ? 1 : 0;
        float k = SmoothStep01(holding) * (1f - Clamp01(Math.Max(fall, sink)));
        if (hold != LampKind.None)
        {
            V3 sh = rig.shoulder[i];
            float step = Sin(2f * phase) * 0.012f * Clamp01(pace / 3f), sway = Sin(phase) * 0.014f * Clamp01(pace / 3f);
            V3 to = hold == LampKind.Torch ? sh + fwd * 0.27f - V3.Up * 0.25f + right * (0.05f * side)
                  : hold == LampKind.Lantern ? sh + fwd * 0.33f - V3.Up * 0.1f + right * (0.1f * side)
                  : sh + fwd * 0.33f - V3.Up * 0.12f - right * (0.05f * side);
            to = to + V3.Up * step + right * sway;
            Reach(sh, to, side, hold == LampKind.Torch ? right * 0.22f : right, k, body.upper, body.fore, ref rig.elbow[i], ref rig.wrist[i]);   // (the torch: the elbow hangs at the side)
            Fix(sh, ref rig.elbow[i], ref rig.wrist[i], body.upper, body.fore);
            V3 fore = (rig.wrist[i] - rig.elbow[i]).Normalized;
            // The torch points the way the runner looks; the lantern and the match are held upright
            V3 aim = hold == LampKind.Torch ? (fwd * Cos(look) - V3.Up * Sin(look)).Normalized : fwd;
            TvHandGrip.HandOnLamp(lampKind, aim, V3.Cross(aim, right).Normalized, right * -side, out V3 palm, out V3 round);
            rig.hand[i] = rig.wrist[i] + V3.Lerp(fore, round, k).Normalized * body.handLen;
            PalmTo(i, V3.ProjectOnPlane(palm, (rig.hand[i] - rig.wrist[i]).Normalized));
            // Reading the map: the match or the lantern is drawn in to its edge, so that it lights it (2026-12-29, Anders)
            float close = SmoothStep01(read) * k;
            if (hold != LampKind.Torch && close > 0f)
            {
                V3 by = hold == LampKind.Match ? mapPos + right * (0.105f * side) + V3.Up * 0.005f : mapPos + right * (0.178f * side) - fwd * 0.02f + V3.Up * 0.25f;
                TvHandGrip.HandOnLamp(lampKind, fwd, V3.Up, right * -side, out palm, out round);
                Put(i, false, lampKind, by, palm, round, null, close, right);
            }
        }
        LampAt(i, fwd, right);
    }

    // Where the lamp is in the hand now (again after the whole body has been moved, by a fall or a bow)
    void LampAt(int i, V3 fwd, V3 right)
    {
        TvHuman.Frame h = TvHuman.Frames(rig, frames)[TvHuman.HandL + i];
        TvHandGrip.LampIn(lampKind, h, body.handLen, i, out holdPos, out holdFwd, out holdUp, out V3 handle);
        if (hold != LampKind.Lantern) return;
        // The handle lies through the hand; the lantern hangs from it and swings a little
        holdUp = V3.Up;
        holdFwd = fwd;
        V3 along = new V3(handle.x, 0f, handle.z);
        if (along.Length > 0.2f) holdFwd = V3.Cross(along.Normalized, V3.Up);
        if (V3.Dot(holdFwd, fwd) < 0f) holdFwd = holdFwd * -1f;
        V3 across = V3.Cross(V3.Up, holdFwd);
        float swing = 0.09f * Sin(phase) * Clamp01(pace / 3f);
        holdUp = Turn(V3.Up, across, swing);
        holdFwd = Turn(holdFwd, across, swing);
    }

    // The hand on from the wrist, along the forearm
    void Hand(int i, V3 fwd)
    {
        V3 d = (rig.wrist[i] - rig.elbow[i]).Normalized;
        rig.hand[i] = rig.wrist[i] + (d * 0.9f + fwd * 0.2f).Normalized * body.handLen;
    }

    // Everything above the hips leans forward about the hip (the back bends at the hips)
    void Bow(V3 pivot, V3 axis, float a)
    {
        V3 R(V3 v) => pivot + Turn(v - pivot, axis, a);
        rig.waist = R(rig.waist); rig.chest = R(rig.chest); rig.neckTop = R(rig.neckTop);
        rig.chestRight = Turn(rig.chestRight, axis, a);
        rig.headFwd = Turn(rig.headFwd, axis, a * 0.6f); rig.headUp = Turn(rig.headUp, axis, a * 0.6f);
        for (int i = 0; i < 2; i++)
        {
            rig.shoulder[i] = R(rig.shoulder[i]); rig.elbow[i] = R(rig.elbow[i]); rig.wrist[i] = R(rig.wrist[i]); rig.hand[i] = R(rig.hand[i]);
        }
        mapPos = R(mapPos); mapFwd = Turn(mapFwd, axis, a); mapUp = Turn(mapUp, axis, a);
    }

    // The shoulders turn about the back (a throw)
    void TurnChest(float a)
    {
        V3 axis = (rig.neckTop - rig.waist).Normalized, pivot = rig.chest;
        V3 R(V3 v) => pivot + Turn(v - pivot, axis, a);
        rig.chestRight = Turn(rig.chestRight, axis, a);
        for (int i = 0; i < 2; i++)
        {
            rig.shoulder[i] = R(rig.shoulder[i]); rig.elbow[i] = R(rig.elbow[i]); rig.wrist[i] = R(rig.wrist[i]); rig.hand[i] = R(rig.hand[i]);
        }
        mapPos = R(mapPos); mapFwd = Turn(mapFwd, axis, a); mapUp = Turn(mapUp, axis, a);
    }

    // The hips go down, the feet stay on the ground: the knees bend forward
    void Lower(float d, V3 fwd, V3 right)
    {
        V3 down = V3.Up * -d;
        V3 an0 = rig.ankle[0], an1 = rig.ankle[1], to0 = rig.toe[0], to1 = rig.toe[1];
        Shift(down);
        rig.ankle[0] = an0; rig.ankle[1] = an1; rig.toe[0] = to0; rig.toe[1] = to1;
        for (int i = 0; i < 2; i++)
        {
            V3 a = rig.hipJ[i], c = rig.ankle[i], dv = c - a;
            float dist = Math.Min(dv.Length, (body.thigh + body.shin) * 0.995f);
            V3 dn = dv.Normalized;
            float along = (body.thigh * body.thigh - body.shin * body.shin + dist * dist) / (2f * dist);
            float out_ = (float)Math.Sqrt(Math.Max(0f, body.thigh * body.thigh - along * along));
            V3 bend = V3.ProjectOnPlane(fwd, dn).Normalized;
            rig.knee[i] = a + dn * along + bend * out_;
        }
    }

    void Shift(V3 by)
    {
        rig.hip = rig.hip + by; rig.waist = rig.waist + by; rig.chest = rig.chest + by; rig.neckTop = rig.neckTop + by;
        for (int i = 0; i < 2; i++)
        {
            rig.hipJ[i] = rig.hipJ[i] + by; rig.knee[i] = rig.knee[i] + by; rig.ankle[i] = rig.ankle[i] + by; rig.toe[i] = rig.toe[i] + by;
            rig.shoulder[i] = rig.shoulder[i] + by; rig.elbow[i] = rig.elbow[i] + by; rig.wrist[i] = rig.wrist[i] + by; rig.hand[i] = rig.hand[i] + by;
        }
        mapPos = mapPos + by;
    }

    // The whole body turned about a pivot
    void Rotate(V3 pivot, V3 axis, float a)
    {
        V3 R(V3 v) => pivot + Turn(v - pivot, axis, a);
        rig.hip = R(rig.hip); rig.waist = R(rig.waist); rig.chest = R(rig.chest); rig.neckTop = R(rig.neckTop);
        rig.right = Turn(rig.right, axis, a); rig.chestRight = Turn(rig.chestRight, axis, a);
        rig.headFwd = Turn(rig.headFwd, axis, a); rig.headUp = Turn(rig.headUp, axis, a);
        for (int i = 0; i < 2; i++)
        {
            rig.hipJ[i] = R(rig.hipJ[i]); rig.knee[i] = R(rig.knee[i]); rig.ankle[i] = R(rig.ankle[i]); rig.toe[i] = R(rig.toe[i]);
            rig.shoulder[i] = R(rig.shoulder[i]); rig.elbow[i] = R(rig.elbow[i]); rig.wrist[i] = R(rig.wrist[i]); rig.hand[i] = R(rig.hand[i]);
        }
        mapPos = R(mapPos); mapFwd = Turn(mapFwd, axis, a); mapUp = Turn(mapUp, axis, a);
    }

    // A turn as Unity's Quaternion.LookRotation(f, up) * Quaternion.Euler(xDeg, 0, zDeg), as forward and up
    static void Euler(V3 f, V3 up, float xDeg, float zDeg, out V3 outF, out V3 outU)
    {
        V3 F = f.Normalized;
        V3 R = V3.Cross(up, F).Normalized;
        if (R.Length < 0.5f) R = V3.Right;
        V3 U = V3.Cross(F, R);
        float x = xDeg * 0.0174533f, zr = zDeg * 0.0174533f;
        // Euler: z first (roll), then x (pitch); +x tips the forward down
        V3 F1 = F * Cos(x) - U * Sin(x);
        V3 U1 = U * Cos(x) + F * Sin(x);
        outF = F1;
        outU = (U1 * Cos(zr) - R * Sin(zr)).Normalized;
    }
}
