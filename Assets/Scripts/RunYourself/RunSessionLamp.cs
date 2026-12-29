using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// Night-O (2026-12-28, Anders): the player's own lamp (NightLamps). A headlamp is not seen, only its light. The torch, the
// lantern and the match are held in the hand without the map, seen with the runner's own eyes: the runner's real arm
// (TvLampHand) and the lamp (TvLampItem), drawn by the map's hand camera (RunMap.EyeSpace).
//  - The torch shines where the runner looks.
//  - The lantern breaks when the runner falls and lies on the ground: look at it and press R to put it together, then T
//    to light it: the door, a matchbox out of the back pocket, a match, the candle, the match blown out, the lantern up.
//  - The match burns down to the fingers and is blown out; T lights a new one, as many as wanted. It can be done running.
public partial class RunSession
{
    enum LampStep { Held, Broken, Repairing, Dark, Lighting, Striking }
    LampStep lampStep;
    LampKind lampKind;
    bool lampReady, lampBusy, lampFell, lampIce, lampMapBack, lampStepIn, lampHolds, lampRight;
    float lampTimer, lampBefore, lampSince, lampUp, lampLevel;
    double lampE, lampN;                // where the lantern lies
    float lampYaw;                      // the way the runner went when it fell
    Vector2 lampLag;                    // the hand comes a little after the head
    float lampLastYaw, lampLastPitch;
    Vector2 lampLean;                   // how the match's flame is blown over

    Material lampPaint, lampGroundPaint;
    TvLampItem lampItem, lampGround, workMatch;
    Transform lampGrip;                 // the hand with the lamp, 0 where it holds it
    readonly Transform[] workHands = new Transform[2];
    Transform workBox, workBoxHand;     // the matchbox and the hand holding it
    Quaternion workBoxTurn;             // how the box lies in that hand
    readonly List<Mesh> lampMeshes = new List<Mesh>();
    readonly List<Transform> lampShards = new List<Transform>();
    readonly List<Vector3> shardAt = new List<Vector3>();
    GameObject lampPromptRoot;
    TextMeshProUGUI lampPromptText;
    KeyBinds.Act? lampPrompt;
    int lampKeyFrame = -1;

    const float RepairTime = TvLampWork.RepairTime, LightTime = TvLampWork.LightTime, StrikeTime = TvLampWork.StrikeTime, MatchLife = 14f;
    // From this far off the runner goes up to the lantern by itself (2026-12-28, Anders: it stood metres away while its
    // hands flew off to the lantern), and works on it from this close
    const float LampNear = 8f, LampStand = 0.62f;
    bool lampWalks;
    float lampWalked, lampClosest;      // seconds without coming closer, and how close it has been
    const int Shards = TvLampWork.Shards;

    int LampSide => lampRight ? 0 : 1;      // the hand without the map: 0 left, 1 right

    // The key belongs to the lamp's prompt now, not to the chat (both are T)
    public static bool LampWants(KeyBinds.Act act) => Active != null
        && (Active.lampKeyFrame == Time.frameCount || (Active.lampPrompt.HasValue && KeyBinds.SameKey(Active.lampPrompt.Value, act)));

    void LampTick(float dt, bool running)
    {
        if (!ExtraModes.Night || player == null || world == null || handMap == null) return;
        bool others = Watching;
        int flags = others ? watching.run3dFlags : 0;
        LampKind kind = others ? LampOf(flags) : NightLamps.Mine;
        // (the other hand picked in the settings: made anew, when nothing is going on with the lamp)
        bool turned = lampRight != RunSettings.RightHand && lampStep == LampStep.Held && !lampBusy;
        if (!lampReady || kind != lampKind || turned) LampStart(kind);

        bool inIce = iceStep == IceStep.Dropping || iceStep == IceStep.InWater || iceStep == IceStep.Climbing;
        lampBefore = lampTimer;
        lampTimer += dt;
        lampSince += dt;
        if (others) LampWatched(flags);
        else if (lampWatched != null) LampOwnAgain();
        else
        {
            if (inIce && !lampIce) LampInTheIce();
            if (player.Fallen && !lampFell) LampFall();
            lampFell = player.Fallen;
        }
        lampIce = inIce;

        if (lampWalks) WalkToLantern(dt);
        if (lampWalks) { }
        else if (lampStep == LampStep.Repairing) Repairing(dt);
        else if (lampStep == LampStep.Lighting) LightingUp(dt);
        else if (lampStep == LampStep.Striking) Striking();
        else if (lampStep == LampStep.Held && kind == LampKind.Match)
        {
            if (!others) MatchBurns(running, dt);
            else if (lampItem != null) lampItem.Burn(lampTimer / MatchLife);
        }
        LampPrompts(running && !others && !inIce);
        PlaceLamp(dt, inIce);
        LampLight();
    }

    // ---- What happens to it ----

    void LampFall()
    {
        if (lampStep == LampStep.Held && lampKind == LampKind.Lantern) BreakLantern(0.75f);
        else if (lampKind == LampKind.Match && lampStep != LampStep.Dark) MatchOut(false);
    }

    // Through the ice: the lantern is thrown ahead onto it, a match goes out
    void LampInTheIce()
    {
        if (lampStep == LampStep.Repairing || lampStep == LampStep.Lighting)
        {
            // (what is held now is held by the ice)
            LampStep back = lampStep == LampStep.Repairing ? LampStep.Broken : LampStep.Dark;
            EndWork(false);
            lampStep = back;
            GroundLantern(back == LampStep.Broken);
        }
        else if (lampStep == LampStep.Held && lampKind == LampKind.Lantern) BreakLantern(2.1f);
        else if (lampKind == LampKind.Match && lampStep != LampStep.Dark) MatchOut(false);
    }

    void BreakLantern(float ahead)
    {
        lampYaw = player.yaw;
        float a = lampYaw * Mathf.Deg2Rad;
        lampE = player.e;
        lampN = player.n;
        // Ahead of the runner, but never through a wall or into something nobody can reach
        for (float d = ahead; d > 0.2f; d -= 0.15f)
        {
            double e = player.e + Mathf.Sin(a) * d, n = player.n + Mathf.Cos(a) * d;
            if (terrain.Crosses(player.e, player.n, e, n, out _, out bool wall, out bool cliff) && (wall || cliff)) continue;
            if (terrain.Blocked(e, n, 0.15f)) continue;
            lampE = e;
            lampN = n;
            break;
        }
        lampStep = LampStep.Broken;
        lampTimer = lampSince = 0f;
        GroundLantern(true);
        sounds.LampBreak(1f);
    }

    void MatchOut(bool burnt)
    {
        if (lampStep == LampStep.Striking) EndWork(true);
        lampStep = LampStep.Dark;
        lampTimer = lampSince = 0f;
        sounds.Puff();
        // Down to the fingers: a small start as it is blown out (no cry any more: 2026-12-29, Anders: it sounded as if it hurt)
        if (burnt) player.Jolt += 0.35f;
    }

    void MatchBurns(bool running, float dt)
    {
        if (!running) lampTimer -= dt;      // (not before the start)
        if (lampItem != null) lampItem.Burn(lampTimer / MatchLife);
        if (lampTimer >= MatchLife) MatchOut(true);
    }

    // ---- What the player is told and may press ----

    void LampPrompts(bool running)
    {
        lampPrompt = null;
        string text = null;
        bool free = running && !player.Fallen && !player.Airborne && !player.held && ballStep == BallStep.None;
        if (running && lampKind == LampKind.Match && lampStep == LampStep.Dark && !player.Fallen)
        {
            text = "Press " + Key(KeyBinds.Act.LampLight) + " to light a new match";
            if (free) lampPrompt = KeyBinds.Act.LampLight;
        }
        else if (running && lampKind == LampKind.Lantern && !player.Fallen && (lampStep == LampStep.Broken || lampStep == LampStep.Dark))
        {
            bool broken = lampStep == LampStep.Broken;
            float dx = (float)(lampE - player.e), dz = (float)(lampN - player.n), d = Mathf.Sqrt(dx * dx + dz * dz);
            bool reached = d < LampNear && !(terrain.Crosses(player.e, player.n, lampE, lampN, out _, out bool wall, out bool cliff) && (wall || cliff));
            if (reached)
            {
                KeyBinds.Act act = broken ? KeyBinds.Act.LampRepair : KeyBinds.Act.LampLight;
                text = "Press " + Key(act) + (broken ? " to repair your lantern" : " to light your lantern");
                if (free) lampPrompt = act;
            }
            else if (lampSince < 12f || d < 25f)
            {
                float off = Mathf.DeltaAngle(player.yaw, Mathf.Atan2(dx, dz) * Mathf.Rad2Deg);
                string way = Mathf.Abs(off) < 45f ? "ahead" : Mathf.Abs(off) > 135f ? "behind you" : off > 0f ? "to the right" : "to the left";
                text = (broken ? "Your broken lantern lies " : "Your lantern stands ") + Mathf.Max(1, Mathf.RoundToInt(d)) + " m " + way;
            }
        }
        ShowPrompt(text);
        if (!lampPrompt.HasValue || !KeyBinds.Down(lampPrompt.Value)) return;
        lampKeyFrame = Time.frameCount;
        LampStep next = lampPrompt.Value == KeyBinds.Act.LampRepair ? LampStep.Repairing : lampKind == LampKind.Match ? LampStep.Striking : LampStep.Lighting;
        lampPrompt = null;
        ShowPrompt(null);
        StartWork(next);
    }

    static string Key(KeyBinds.Act act) => "<color=#FFB25E>" + KeyBinds.Name(KeyBinds.Get(act, 0) != KeyCode.None ? KeyBinds.Get(act, 0) : KeyBinds.Get(act, 1)) + "</color>";

    void ShowPrompt(string text)
    {
        if (lampPromptRoot == null)
        {
            if (text == null || hud == null) return;
            Image back = CourseUI.Panel("Lamp prompt", hud.transform, new Color(0.06f, 0.08f, 0.1f, 0.78f));
            back.raycastTarget = false;
            lampPromptRoot = back.gameObject;
            CourseUI.Place(back.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 110f), new Vector2(620f, 64f));
            lampPromptText = CourseUI.Text("Text", back.transform, "", 27, Color.white, FontStyles.Bold, TextAlignmentOptions.Center);
            CourseUI.Stretch(lampPromptText.rectTransform, 16, 16, 4, 4);
        }
        if (lampPromptRoot.activeSelf != (text != null)) lampPromptRoot.SetActive(text != null);
        if (text != null && lampPromptText.text != text) lampPromptText.text = text;
    }

    // ---- Down on the knees by the lantern, and the match lit on the move ----

    void StartWork(LampStep step)
    {
        lampStep = step;
        lampTimer = lampBefore = 0f;
        lampBusy = true;
        lampMapBack = player.mapUp;
        workMatch?.Fresh();
        if (player.mapUp) handMap.SetUp(false);
        if (step == LampStep.Striking) return;
        player.eyesHeld = true;
        lampWalks = true;
        lampWalked = 0f;
        lampClosest = float.MaxValue;
        player.led = true;
        player.ledE = lampE;
        player.ledN = lampN;
        player.ledStop = LampStand;
    }

    // Up to the lantern first, on foot, looking at it; then down on the knees
    void WalkToLantern(float dt)
    {
        lampTimer = lampBefore = 0f;
        double de = lampE - player.e, dn = lampN - player.n;
        float d = (float)System.Math.Sqrt(de * de + dn * dn);
        if (d < lampClosest - 0.03f) { lampClosest = d; lampWalked = 0f; }
        else lampWalked += dt;
        bool there = d < LampStand + 0.06f, stuck = lampWalked > 1.2f;
        if (player.Fallen || (stuck && d > 1.1f))
        {
            // Something is in the way (or the runner was knocked over): the keys back, and the lantern as it was
            LampStep back = lampStep == LampStep.Repairing ? LampStep.Broken : LampStep.Dark;
            EndWork(true);
            lampStep = back;
            return;
        }
        LookDown(dt, 0f);
        if (!there && !stuck) return;
        lampWalks = false;
        player.led = false;
        player.held = lampHolds = true;
        lampStepIn = !(terrain.Crosses(player.e, player.n, lampE, lampN, out float height, out bool wall, out bool cliff) && (wall || cliff || height > 0.4f));
    }

    // letGo: the runner may move again (not when the ice holds)
    void EndWork(bool letGo)
    {
        if (!lampBusy) return;
        lampBusy = false;
        lampWalks = false;
        player.led = false;
        if (letGo && lampHolds) player.held = false;
        lampHolds = false;
        player.eyesHeld = false;
        player.crouch = 0f;
        handMap.blockUp = false;
        if (letGo && lampMapBack) handMap.SetUp(true);
        lampMapBack = false;
        foreach (Transform h in workHands) if (h != null) h.gameObject.SetActive(false);
        if (workBox != null) workBox.gameObject.SetActive(false);
        if (workBoxHand != null) workBoxHand.gameObject.SetActive(false);
        if (workMatch != null) workMatch.root.gameObject.SetActive(false);
    }

    // The eyes on the lantern, bent down over it or (0) walking up to it
    void LookDown(float dt, float down)
    {
        handMap.blockUp = true;
        player.crouch = Mathf.Clamp01(down);
        // (the one watched turns its own head and stands where it stands)
        if (Watching) return;
        Vector3 to = LanternSpot() + Vector3.up * 0.17f - player.cam.transform.position;
        float flat = Mathf.Sqrt(to.x * to.x + to.z * to.z), k = 1f - Mathf.Exp(-dt * 9f);
        if (flat > 0.1f) player.yaw = Mathf.LerpAngle(player.yaw, Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg, k);
        float bow = 38f * Mathf.SmoothStep(0f, 1f, player.crouch);      // (RunPlayer.PlaceCamera adds it)
        // (up again: the eyes come up with the back)
        float want = down < 1f && lampTimer > 1f ? 8f : Mathf.Atan2(-to.y, Mathf.Max(0.2f, flat)) * Mathf.Rad2Deg - bow;
        player.pitch = Mathf.Lerp(player.pitch, Mathf.Clamp(want, -30f, 75f), k);
    }

    // The runner bends down to the lantern and looks at it
    void BendOver(float dt, float down)
    {
        LookDown(dt, down);
        if (!lampStepIn || Watching) return;
        double de = lampE - player.e, dn = lampN - player.n, d = System.Math.Sqrt(de * de + dn * dn);
        const double Stand = LampStand;
        double step = System.Math.Min(System.Math.Max(d - Stand, -0.4), 2.6 * dt);
        if (System.Math.Abs(d - Stand) < 0.02 || d < 0.05) return;
        step = System.Math.Max(step, -1.2 * dt);
        double e = player.e + de / d * step, n = player.n + dn / d * step;
        if (terrain.Blocked(e, n, 0.25f)) return;
        player.e = e;
        player.n = n;
    }

    bool LampPassed(float at) => lampBefore < at && lampTimer >= at;

    static float ShardTaken(int k) => TvLampWork.ShardTaken(k);

    static Vector3 V(V3 v) => new Vector3(v.x, v.y, v.z);

    void Repairing(float dt)
    {
        float t = lampTimer;
        BendOver(dt, t < RepairTime - 0.45f ? t / 0.4f : (RepairTime - t) / 0.45f);
        // The pieces of glass picked up, one with each hand in turn; then the lantern set up and pressed straight
        Vector3 mid = LanternSpot() + Vector3.up * 0.13f;
        Transform eye = player.cam.transform;
        const float Set = TvLampWork.SetUp, Whole = TvLampWork.Whole;
        float up = Mathf.SmoothStep(0f, 1f, (t - (Set - 0.1f)) / 0.35f);
        PlaceGround(up);
        for (int i = 0; i < 2; i++)
        {
            float sd = i == 0 ? -1f : 1f;
            Vector3 low = new Vector3(0.22f * sd, -0.6f, 0.15f), at = low;
            float last = 0.25f;
            for (int k = 0; k < Shards; k++)
            {
                if (k % 2 != i) continue;
                float take = ShardTaken(k), leave = take + 0.2f;
                Vector3 there = eye.InverseTransformPoint(LanternSpot() + shardAt[k]), home = eye.InverseTransformPoint(mid);
                at = Glide(at, there, last, take, t);
                at = Glide(at, home, take, leave, t);
                last = leave;
                Transform s = lampShards[k];
                s.gameObject.SetActive(t < leave);
                s.position = t < take ? LanternSpot() + shardAt[k] : eye.TransformPoint(at);
                if (LampPassed(leave)) sounds.GlassClink(0.55f);
            }
            // Both hands on its sides
            Vector3 beside = eye.InverseTransformPoint(LanternSpot() + Vector3.up * 0.2f + Flat(eye.right) * (0.085f * sd));
            at = Glide(at, beside, Mathf.Max(last, Set - 0.25f), Set, t);
            at = Glide(at, low, Whole + 0.1f, Whole + 0.45f, t);
            WorkHand(i, at, t < Whole + 0.45f);
        }
        if (LampPassed(Whole))
        {
            lampGround.SetBroken(false);
            sounds.GlassClink(1f);
            sounds.LampDoor(0.6f);
        }
        if (t < RepairTime) return;
        EndWork(true);
        lampStep = LampStep.Dark;
        lampTimer = lampSince = 0f;
        GroundLantern(false);
    }

    const float StrikeAt = TvLampWork.StrikeAt, CandleAt = TvLampWork.CandleAt, BlowAt = TvLampWork.BlowAt, TakeUp = TvLampWork.TakeUp;

    void LightingUp(float dt)
    {
        float t = lampTimer;
        BendOver(dt, t < TakeUp ? t / 0.4f : (LightTime - t) / (LightTime - TakeUp));
        PlaceGround(1f);
        int a = LampSide, b = 1 - a;
        float sd = a == 0 ? -1f : 1f;
        Transform eye = player.cam.transform, root = lampGround.root;
        lampGround.OpenDoor(TvLampWork.Door(t));
        // (the hand goes with the door's knob)
        Vector3 knob = eye.InverseTransformPoint(lampGround.Knob), pocket = new Vector3(0.34f * sd, -0.5f, -0.12f), pocket2 = new Vector3(-0.34f * sd, -0.5f, -0.12f);
        Vector3 before = StrikeFrom(sd, 0f), struck = StrikeFrom(sd, 1f), box = BoxHeld(sd);
        // The match's head is held at the wick
        Vector3 wick = eye.InverseTransformPoint(root.TransformPoint(TvLampItem.Wick)) - MatchWay(sd, t) * (TvLamps.MatchLength + 0.004f);
        Vector3 blow = new Vector3(0.01f * sd, -0.09f, 0.27f), low = new Vector3(0.24f * sd, -0.6f, 0.15f);
        Vector3 at = Glide(low, knob, 0.1f, 0.42f, t);
        if (t > 0.42f && t < 0.85f) at = knob;
        at = Glide(at, pocket, 0.85f, 1.2f, t);
        at = Glide(at, before, 1.35f, 1.75f, t);
        at = Glide(at, struck, StrikeAt - 0.12f, StrikeAt + 0.06f, t);
        at = Glide(at, wick, StrikeAt + 0.3f, CandleAt - 0.15f, t);
        at = Glide(at, blow, CandleAt + 0.2f, BlowAt - 0.12f, t);
        at = Glide(at, pocket, BlowAt + 0.15f, BlowAt + 0.4f, t);
        at = Glide(at, knob, BlowAt + 0.45f, 4.3f, t);
        if (t > 4.3f && t < 4.55f) at = knob;
        at = Glide(at, eye.InverseTransformPoint(root.position), 4.55f, TakeUp, t);
        bool holds = t > 1.25f && t < BlowAt + 0.4f;
        WorkHand(a, at, t < TakeUp, holds ? MatchWay(sd, t) : (Vector3?)null);
        Vector3 second = Glide(new Vector3(-0.24f * sd, -0.6f, 0.15f), pocket2, 0.7f, 1f, t);
        second = Glide(second, box, 1.3f, 1.7f, t);
        second = Glide(second, new Vector3(-0.17f * sd, -0.2f, 0.42f), StrikeAt + 0.25f, StrikeAt + 0.6f, t);
        second = Glide(second, pocket2, BlowAt + 0.1f, BlowAt + 0.45f, t);
        BoxHand(second, t > 0.6f && t < BlowAt + 0.5f);
        WorkThings(at, second, MatchWay(sd, t), holds, t > 1.25f && t < BlowAt + 0.45f, t >= StrikeAt && t < BlowAt);

        if (LampPassed(0.45f) || LampPassed(4.3f)) sounds.LampDoor(0.8f);
        if (LampPassed(StrikeAt - 0.1f)) sounds.MatchStrike();
        if (LampPassed(CandleAt)) lampGround.SetLit(true);
        if (LampPassed(BlowAt - 0.12f)) sounds.Puff();
        // Taken up by its handle: from here it is in the hand
        if (LampPassed(TakeUp))
        {
            lampGround.root.gameObject.SetActive(false);
            lampUp = 0f;
            sounds.LampDoor(0.35f);
        }
        if (t < LightTime) return;
        EndWork(true);
        lampStep = LampStep.Held;
        lampTimer = 0f;
    }

    // A new match, running or standing
    void Striking()
    {
        float t = lampTimer;
        handMap.blockUp = true;
        int a = LampSide, b = 1 - a;
        float sd = a == 0 ? -1f : 1f;
        const float Lit = TvLampWork.MatchLit;
        Vector3 low = new Vector3(0.2f * sd, -0.5f, 0.2f), low2 = new Vector3(-0.2f * sd, -0.5f, 0.2f);
        Vector3 at = Glide(low, StrikeFrom(sd, 0f), 0f, 0.4f, t);
        at = Glide(at, StrikeFrom(sd, 1f), Lit - 0.12f, Lit + 0.05f, t);
        at = Glide(at, GripOf(LampKind.Match, sd), Lit + 0.15f, StrikeTime, t);
        Vector3 second = Glide(low2, BoxHeld(sd), 0f, 0.4f, t);
        second = Glide(second, low2, Lit + 0.15f, StrikeTime - 0.05f, t);
        Vector3 bob = LampBob(0.6f);
        // (at last it stands as it is held while running)
        Vector3 way = Vector3.Slerp(MatchWay(sd, 0f), HeldMatch(sd), Mathf.SmoothStep(0f, 1f, (t - Lit - 0.15f) / (StrikeTime - Lit - 0.15f)));
        WorkHand(a, at + bob, true, way);
        BoxHand(second + bob, t < StrikeTime - 0.05f);
        WorkThings(at + bob, second + bob, way, true, t < StrikeTime - 0.05f, t >= Lit);
        if (LampPassed(Lit - 0.1f)) sounds.MatchStrike();
        if (t < StrikeTime) return;
        EndWork(true);
        lampStep = LampStep.Held;
        lampTimer = 0f;
        lampUp = 1f;
        if (lampItem != null) lampItem.Burn(0f);
    }

    // From one place to the next between two moments, soft at both ends
    static Vector3 Glide(Vector3 a, Vector3 b, float from, float to, float t) => t <= from ? a : Vector3.Lerp(a, b, Mathf.SmoothStep(0f, 1f, (t - from) / Mathf.Max(0.01f, to - from)));

    static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z).normalized;

    // The match in the hand while running: up out of the fingers, a little in towards the middle of the view
    static Vector3 HeldMatch(float sd) => new Vector3(-0.22f * sd, 0.95f, 0.2f).normalized;

    // The match points up and in; down towards the candle while it is lit
    static Vector3 MatchWay(float sd, float t) => V(TvLampWork.MatchWay(sd, t));

    // Where the middle of the matchbox is held while a match is struck. sd: the side of the hand with the match
    static Vector3 BoxHeld(float sd) => V(TvLampWork.BoxHeld(sd));

    // The fingers round the match while its head is drawn along the box's near side, outwards (0 to 1)
    static Vector3 StrikeFrom(float sd, float way) => V(TvLampWork.StrikeFrom(sd, way));

    static Vector3 WorkShoulder(int i) => new Vector3(i == 0 ? -0.2f : 0.2f, -0.3f, -0.05f);

    // A hand at a place before the eyes, between the tips of the thumb and the first finger. way: how the match in it stands (the
    // hand turns with it); without one the arm comes from the shoulder
    void WorkHand(int i, Vector3 at, bool shown, Vector3? way = null)
    {
        Vector3 Mine(Vector3 v) => i == 0 ? v : new Vector3(-v.x, v.y, v.z);
        Quaternion turn = way.HasValue ? Quaternion.FromToRotation(Mine(RunHand.MatchStands), way.Value)
            : Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(Mine(RunHand.MatchArm), at - WorkShoulder(i)), 0.7f);
        PlaceHand(workHands[i], at, turn, shown);
    }

    // The hand with the matchbox, the thumb on the lid
    void BoxHand(Vector3 at, bool shown) => PlaceHand(workBoxHand, at, Quaternion.identity, shown);

    static void PlaceHand(Transform h, Vector3 at, Quaternion turn, bool shown)
    {
        if (h == null) return;
        if (h.gameObject.activeSelf != shown) h.gameObject.SetActive(shown);
        if (!shown) return;
        h.localPosition = at;
        h.localRotation = turn;
    }

    void WorkThings(Vector3 at, Vector3 second, Vector3 way, bool match, bool box, bool lit)
    {
        GameObject m = workMatch.root.gameObject;
        if (m.activeSelf != match) m.SetActive(match);
        if (match)
        {
            workMatch.root.localPosition = at;
            workMatch.root.localRotation = Quaternion.LookRotation(way, Vector3.back);
            workMatch.SetLit(lit);
            workMatch.Face(handMap.EyeSpace.position, 0f, 0.8f);
        }
        if (workBox.gameObject.activeSelf != box) workBox.gameObject.SetActive(box);
        if (!box) return;
        workBox.localPosition = second;
        workBox.localRotation = workBoxTurn;
    }

    // ---- The lantern on the ground ----

    Vector3 LanternSpot() => world.ToScene(lampE, lampN, world.GroundY(lampE, lampN, player.OverTunnel));

    void GroundLantern(bool broken)
    {
        if (lampGround == null) return;
        lampGround.root.gameObject.SetActive(true);
        lampGround.SetLit(false);
        lampGround.SetBroken(broken);
        for (int k = 0; k < lampShards.Count; k++)
        {
            lampShards[k].gameObject.SetActive(broken);
            lampShards[k].position = LanternSpot() + shardAt[k];
        }
        PlaceGround(broken ? 0f : 1f);
    }

    // up: 0 on its back where it fell, 1 standing with its door to the runner
    void PlaceGround(float up)
    {
        Vector3 spot = LanternSpot();
        float a = lampYaw * Mathf.Deg2Rad;
        Vector3 ahead = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a));
        Quaternion lying = Quaternion.LookRotation(Vector3.up, ahead), standing = Quaternion.LookRotation(-ahead, Vector3.up);
        Vector3 to = Flat(player.cam.transform.position - spot);
        if (up > 0f && up < 1f && to.sqrMagnitude > 0.5f) lampYaw = Mathf.LerpAngle(lampYaw, Mathf.Atan2(-to.x, -to.z) * Mathf.Rad2Deg, up);
        Quaternion turn = Quaternion.Slerp(lying, standing, up);
        lampGround.root.rotation = turn;
        lampGround.root.position = spot + Vector3.up * Mathf.Lerp(0.067f, 0.15f, up) + turn * new Vector3(0f, Mathf.Lerp(0.2f, -TvLamps.LanternFoot - 0.15f, up), 0f);
    }

    // ---- The lamp in the hand ----

    static Vector3 GripOf(LampKind kind, float sd) => kind == LampKind.Torch ? new Vector3(0.16f * sd, -0.15f, 0.42f)
        : kind == LampKind.Lantern ? new Vector3(0.27f * sd, 0.03f, 0.6f) : new Vector3(0.11f * sd, -0.105f, 0.36f);

    // With the map up the match and the lantern are held up beside it, on the free side of the view and a little nearer than the
    // paper, so they light the side one reads (2026-12-29, Anders: they were behind the map and the hand).
    // The lantern so high that its flame is level with the map and the hand above the view (later that day: it hung too low)
    Vector3 GripBy(LampKind kind, float sd)
    {
        Vector3 at = GripOf(kind, sd);
        if (kind == LampKind.Torch || handMap == null) return at;
        // How far out the view goes there: narrow windows have less room beside the paper
        float half = Mathf.Tan(player.cam.fieldOfView * 0.5f * Mathf.Deg2Rad) * player.cam.aspect;
        Vector3 by = kind == LampKind.Match ? new Vector3(0f, -0.035f, 0.262f) : new Vector3(0f, 0.2f, LanternNear);
        // (2026-12-29, Anders: drawn in still nearer. The flame close to the paper's edge; the lantern wholly in front of the
        // map, which is held a little further off (RunMap.Back), only a little of it over the paper's edge in the view)
        if (kind == LampKind.Match) by.x = sd * Mathf.Min(0.156f / 0.285f * by.z + 0.022f, Mathf.Max(0.16f, (0.15f / 0.285f + half) * 0.5f * by.z));
        else by.x = sd * (0.15f / (0.285f + MapBack) * (by.z + TvLamps.LanternHalf) + TvLamps.LanternHalf - 0.02f);
        return Vector3.Lerp(at, by, Mathf.SmoothStep(0f, 1f, handMap.Lifted));
    }

    // How near the lantern is held while the map is read, and how much further off the map is then
    const float LanternNear = 0.245f, MapBack = 0.06f;

    Vector3 LampBob(float much)
    {
        float phase = player.StepPhase * Mathf.PI * 2f, shake = player.Shake + player.Jolt * 0.5f;
        return new Vector3(Mathf.Sin(phase) * 0.008f, Mathf.Abs(Mathf.Cos(phase)) * 0.012f - 0.006f, 0f) * (shake * much);
    }

    void PlaceLamp(float dt, bool inIce)
    {
        // How the head has just turned: only the lantern's swing and the match's flame follow it. The hand itself is fixed in
        // the view (2026-12-29, Anders: the torch swung after the head; it is to sit completely still, with no delay)
        lampLag.x = Mathf.Clamp(lampLag.x + Mathf.DeltaAngle(lampLastYaw, player.yaw), -14f, 14f);
        lampLag.y = Mathf.Clamp(lampLag.y + Mathf.DeltaAngle(lampLastPitch, player.pitch), -10f, 10f);
        lampLastYaw = player.yaw;
        lampLastPitch = player.pitch;
        lampLag *= Mathf.Exp(-dt * 11f);
        if (lampGrip == null) return;
        bool inHand = lampStep == LampStep.Held || (lampStep == LampStep.Lighting && lampTimer >= TakeUp);
        bool free = inHand && !inIce && ballStep == BallStep.None && !player.Fallen;
        lampUp = Mathf.MoveTowards(lampUp, free ? 1f : 0f, dt * (free ? 3f : 6f));
        bool shown = lampUp > 0.01f && (inHand || lampKind == LampKind.Match) && lampStep != LampStep.Striking;
        if (lampGrip.gameObject.activeSelf != shown) lampGrip.gameObject.SetActive(shown);
        if (!shown) return;
        float sd = LampSide == 0 ? -1f : 1f, k = Mathf.SmoothStep(0f, 1f, lampUp);
        lampGrip.localPosition = GripBy(lampKind, sd) + (lampKind == LampKind.Torch ? Vector3.zero : LampBob(lampKind == LampKind.Match ? 1.7f : 1f)) + new Vector3(0.06f * sd, -0.45f, -0.05f) * (1f - k);
        float phase = player.StepPhase * Mathf.PI * 2f;
        lampGrip.localRotation = lampKind != LampKind.Match ? Quaternion.identity : Quaternion.Euler(Mathf.Sin(phase * 2f) * 0.8f * player.Shake, 0f, 0f);
        Transform item = lampItem.root;
        if (lampKind == LampKind.Torch)
        {
            // Aimed at what the eyes look at some way ahead
            Vector3 way = new Vector3(0f, 0f, 14f) - lampGrip.localPosition;
            item.localRotation = Quaternion.LookRotation(way);
        }
        else if (lampKind == LampKind.Lantern)
        {
            // Hangs straight down however the head is held, and swings
            Quaternion level = Quaternion.Inverse(handMap.EyeSpace.rotation) * Quaternion.Euler(0f, player.yaw, 0f);
            // (only part of it: looking up or down the hand goes with the eyes)
            // (and hardly any of it, nor of the swing, by the map: it is never to swing into the paper)
            float calm = 1f - 0.85f * Mathf.SmoothStep(0f, 1f, handMap.Lifted);
            level = Quaternion.Slerp(Quaternion.identity, level, 0.75f * calm);
            float swing = Mathf.Sin(phase) * 5f * Mathf.Clamp01(player.speed / 4f);
            item.localRotation = level * Quaternion.Euler(Mathf.Clamp(lampLag.y * 1.2f, -14f, 14f) * calm, 0f, (swing + Mathf.Clamp(-lampLag.x * 1.4f, -18f, 18f)) * calm);
        }
        else
        {
            // The hand rocks with the steps, and the flame is blown back by the run, to the sides by the steps and by every turn
            float run = Mathf.Clamp01(player.speed / 4f);
            lampGrip.localRotation *= Quaternion.Euler(0f, 0f, Mathf.Sin(phase) * 4.5f * run);
            var want = new Vector2(-34f * run, Mathf.Sin(phase) * 13f * run + Mathf.Clamp(lampLag.x * 2.4f, -30f, 30f));
            lampLean = Vector2.Lerp(lampLean, want, 1f - Mathf.Exp(-dt * 12f));
            lampItem.Lean = lampLean;
            lampItem.LeanYaw = player.yaw;
        }
        lampItem.Order(handMap.Lifted > 0.6f ? 14 : 0);
        lampItem.SetLit(lampStep != LampStep.Dark);
        lampItem.Face(handMap.EyeSpace.position, 0f, lampLevel);
    }

    // ---- Its light on the world (RunWorld.NightBeforeDraw), on the own hands and on the map ----

    void LampLight()
    {
        Transform eye = handMap.EyeSpace;
        LampKind light = lampKind;
        Vector3 at = RunWorld.HeadlampAt, way = Vector3.forward;
        float level = 1f;
        float flicker = NightLamps.Flicker(Time.time);
        if (NightLamps.InHand(lampKind))
        {
            bool inHand = lampStep == LampStep.Held || (lampStep == LampStep.Lighting && lampTimer >= TakeUp);
            if (inHand)
            {
                at = lampItem != null && lampGrip.gameObject.activeSelf ? eye.InverseTransformPoint(lampItem.LightAt) : GripOf(lampKind, LampSide == 0 ? -1f : 1f);
                if (lampKind == LampKind.Torch) way = lampGrip.localRotation * (new Vector3(0f, 0f, 14f) - lampGrip.localPosition).normalized;
                else level = flicker;
                // The match is nearly out at the end
                if (lampKind == LampKind.Match) level *= Mathf.Clamp01((MatchLife - lampTimer) / 1.6f * 0.6f + 0.4f);
            }
            else if (lampStep == LampStep.Lighting && lampTimer >= CandleAt)
            {
                at = player.cam.transform.InverseTransformPoint(lampGround.LightAt);
                level = flicker * Mathf.Clamp01((lampTimer - CandleAt) / 0.5f + 0.25f);
            }
            else if ((lampStep == LampStep.Lighting || lampStep == LampStep.Striking) && workMatch != null && workMatch.Lit && workMatch.root.gameObject.activeSelf)
            {
                light = LampKind.Match;
                at = eye.InverseTransformPoint(workMatch.LightAt);
                level = flicker;
            }
            else level = 0f;
        }
        lampLevel = level;
        world.ownLight = light;
        world.ownLevel = level;
        world.ownLightAt = at;
        world.ownLightWay = way;
        // (without a light the hands and the map are only just seen)
        float seen = level <= 0f ? 0.1f : light == LampKind.Match ? 0.8f * level : light == LampKind.Lantern ? 0.9f * level : 1f;
        if (lampPaint != null) lampPaint.color = light >= LampKind.Lantern && level > 0f ? new Color(seen, seen * 0.86f, seen * 0.66f) : new Color(seen, seen, seen);
        // The hands: a flame lights them from where it burns
        if (light >= LampKind.Lantern && level > 0f) RunHand.Lit(0.1f, at, (light == LampKind.Match ? new Color(1.7f, 1f, 0.48f) : new Color(1.9f, 1.2f, 0.6f)) * level);
        else RunHand.Lit(level <= 0f ? 0.05f : 0.9f, at, Color.black);
        handMap.Light = level <= 0f ? 0.13f : Mathf.Max(0.3f, seen);
        if (lampGround != null && lampGround.Lit && lampGround.root.gameObject.activeSelf) lampGround.Face(player.cam.transform.position, 0f, level);
    }

    // ---- Watching another runner: their lamp as their computer says ----

    static LampKind LampOf(int flags)
    {
        int k = (flags >> LampFlagShift) & 7;
        return k == 0 || k > (int)LampKind.Match ? LampKind.Race : (LampKind)k;
    }

    NetworkPlayer lampWatched;          // whose lamp it is that is seen now
    TvLampWork.Kind lampWatchedWork;

    void LampWatched(int flags)
    {
        ShowPrompt(null);
        lampPrompt = null;
        bool another = lampWatched != watching;
        lampWatched = watching;
        if (another) EndWork(false);
        remotes.TryGetValue(watching, out Remote r);
        TvLampWork.Kind work = r != null ? r.work : TvLampWork.Kind.None;
        bool begun = another || work != lampWatchedWork;
        lampWatchedWork = work;
        bool down = lampKind == LampKind.Lantern && (flags & FlagLampDown) != 0, lit = (flags & FlagLampLit) != 0;
        if (down)
        {
            lampE = watching.run3dLampAt.x;
            lampN = watching.run3dLampAt.y;
        }
        // At work, seen with its own eyes: the same moves as one's own (2026-12-29, Anders), by the clock from when it was told
        if (work == TvLampWork.Kind.Repair || work == TvLampWork.Kind.Light || work == TvLampWork.Kind.Strike)
        {
            if (!begun) return;
            EndWork(false);
            if (workMatch == null || work != TvLampWork.Kind.Strike && lampGround == null) return;
            lampStep = work == TvLampWork.Kind.Repair ? LampStep.Repairing : work == TvLampWork.Kind.Light ? LampStep.Lighting : LampStep.Striking;
            lampTimer = r.workT;
            lampBefore = Mathf.Max(0f, lampTimer - 0.001f);
            lampBusy = true;
            lampMapBack = false;
            workMatch.Fresh();
            if (work != TvLampWork.Kind.Strike)
            {
                if (another) lampYaw = player.yaw;
                bool broken = work == TvLampWork.Kind.Repair && lampTimer < TvLampWork.Whole;
                GroundLantern(broken);
                if (work == TvLampWork.Kind.Light && lampTimer >= CandleAt) lampGround.SetLit(true);
                if (lampTimer >= TakeUp && work == TvLampWork.Kind.Light) lampGround.root.gameObject.SetActive(false);
            }
            return;
        }
        LampStep now = down ? work == TvLampWork.Kind.Standing ? LampStep.Dark : LampStep.Broken : lit ? LampStep.Held : LampStep.Dark;
        if (now == LampStep.Dark && !down && lampKind != LampKind.Match) now = LampStep.Held;
        if (now == lampStep && !another) return;
        LampStep before = lampStep;
        EndWork(false);
        lampStep = now;
        lampTimer = lampSince = 0f;
        if (down)
        {
            if (another || before != LampStep.Repairing) lampYaw = player.yaw;
            GroundLantern(now == LampStep.Broken);
            if (now == LampStep.Broken && !another) sounds.LampBreak(1f);
            return;
        }
        if (now == LampStep.Dark && !another) sounds.Puff();
        if (lampItem != null) lampItem.Burn(0f);
        ClearGroundLantern();
    }

    void ClearGroundLantern()
    {
        if (lampGround != null) lampGround.root.gameObject.SetActive(false);
        foreach (Transform s in lampShards) s.gameObject.SetActive(false);
    }

    // Nobody is watched any more: the lamp is one's own again, whole and lit
    void LampOwnAgain()
    {
        lampWatched = null;
        lampWatchedWork = TvLampWork.Kind.None;
        EndWork(false);
        ClearGroundLantern();
        lampStep = LampStep.Held;
        lampTimer = 0f;
    }

    // What the others are to see (RunSessionNet flags)
    int LampFlags()
    {
        if (!ExtraModes.Night) return 0;
        LampKind kind = Watching ? NightLamps.Mine : lampReady ? lampKind : NightLamps.Mine;
        int f = (int)kind << LampFlagShift;
        if (Watching || !lampReady) return f | FlagLampLit;
        bool down = kind == LampKind.Lantern && lampStep != LampStep.Held && !(lampStep == LampStep.Lighting && lampTimer >= TakeUp);
        if (down) f |= FlagLampDown;
        else if (lampLevel > 0f) f |= FlagLampLit;
        if (down && NetworkPlayer.Local != null) NetworkPlayer.Local.run3dLampAt = new Vector2((float)lampE, (float)lampN);
        // (not while still walking up to it)
        bool stands = kind == LampKind.Lantern && (lampStep == LampStep.Dark || lampStep == LampStep.Lighting && lampWalks);
        TvLampWork.Kind work = stands ? TvLampWork.Kind.Standing : lampWalks ? TvLampWork.Kind.None : lampStep == LampStep.Repairing ? TvLampWork.Kind.Repair
            : lampStep == LampStep.Lighting ? TvLampWork.Kind.Light : lampStep == LampStep.Striking ? TvLampWork.Kind.Strike : TvLampWork.Kind.None;
        f |= (int)work << LampWorkShift;
        if (work == TvLampWork.Kind.Repair || work == TvLampWork.Kind.Light) f |= FlagPack;
        return f;
    }

    // ---- Made once for a race ----

    void LampStart(LampKind kind)
    {
        LampStop();
        lampReady = true;
        lampRight = RunSettings.RightHand;
        lampKind = kind;
        lampStep = LampStep.Held;
        lampTimer = lampBefore = 0f;
        lampUp = 0f;
        lampLastYaw = player.yaw;
        lampLastPitch = player.pitch;
        if (!NightLamps.InHand(kind)) return;
        handMap.OtherHandBusy = true;
        handMap.Back = kind == LampKind.Lantern ? MapBack : 0f;
        lampPaint = TvWorldView.NewMaterial(Color.white);
        lampPaint.SetFloat("_DayAlways", 1f);       // seen as the hand holding the map; dimmed with the lamp (LampLight)
        TvHuman.Look look = OwnLook();
        int side = LampSide;
        lampGrip = new GameObject("Lamp hand").transform;
        lampGrip.SetParent(handMap.EyeSpace, false);
        lampGrip.gameObject.layer = RunMap.HandLayer;
        RunHand.Make("Arm", lampGrip, kind == LampKind.Torch ? RunHand.Grip.Torch : kind == LampKind.Lantern ? RunHand.Grip.Lantern : RunHand.Grip.Match, side == 1, look, RunMap.HandLayer);
        lampItem = new TvLampItem(kind, lampGrip, lampPaint, false, RunMap.HandLayer);
        if (kind == LampKind.Match)
        {
            lampItem.root.localRotation = Quaternion.LookRotation(HeldMatch(side == 0 ? -1f : 1f), Vector3.back);
        }
        lampGrip.gameObject.SetActive(false);
        if (kind == LampKind.Torch) return;
        // The two hands at work, the matchbox and the match
        for (int i = 0; i < 2; i++)
        {
            workHands[i] = RunHand.Make(i == 0 ? "Left hand at work" : "Right hand at work", handMap.EyeSpace, RunHand.Grip.Match, i == 1, look, RunMap.HandLayer);
            workHands[i].gameObject.SetActive(false);
        }
        // (the hand opposite the lamp holds the box)
        int boxSide = 1 - side;
        TvLampHand.BoxLies(boxSide, out V3 boxZ, out V3 boxY);
        workBoxTurn = Quaternion.LookRotation(new Vector3(boxZ.x, boxZ.y, boxZ.z), new Vector3(boxY.x, boxY.y, boxY.z));
        workBoxHand = RunHand.Make("Hand with matchbox", handMap.EyeSpace, RunHand.Grip.Box, boxSide == 1, look, RunMap.HandLayer);
        workBoxHand.gameObject.SetActive(false);
        workBox = LampPart("Matchbox", handMap.EyeSpace, TvLamps.Matchbox(), lampPaint, RunMap.HandLayer);
        workBox.gameObject.SetActive(false);
        workMatch = new TvLampItem(LampKind.Match, handMap.EyeSpace, lampPaint, false, RunMap.HandLayer);
        workMatch.root.gameObject.SetActive(false);
        if (kind != LampKind.Lantern) return;
        // The lantern on the ground and its splinters
        lampGroundPaint = TvWorldView.NewMaterial(Color.white);
        lampGround = new TvLampItem(LampKind.Lantern, world.transform, lampGroundPaint, true, 0);
        lampGround.root.gameObject.SetActive(false);
        shardAt.Clear();
        for (int k = 0; k < Shards; k++)
        {
            shardAt.Add(V(TvLampWork.ShardAt(k)));
            Transform s = LampPart("Splinter", world.transform, TvLamps.Shard(k), lampGroundPaint, 0);
            s.gameObject.SetActive(false);
            lampShards.Add(s);
        }
    }

    Transform LampPart(string name, Transform parent, TvShape shape, Material material, int layer)
    {
        Mesh mesh = TvWorldView.ToMesh(shape, name);
        lampMeshes.Add(mesh);
        var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer)) { layer = layer };
        go.transform.SetParent(parent, false);
        go.GetComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer r = go.GetComponent<MeshRenderer>();
        r.sharedMaterial = material;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        return go.transform;
    }

    void LampStop()
    {
        if (lampBusy && player != null && handMap != null) EndWork(true);
        lampBusy = false;
        lampItem?.Destroy();
        lampGround?.Destroy();
        workMatch?.Destroy();
        lampItem = lampGround = workMatch = null;
        if (lampGrip != null) Destroy(lampGrip.gameObject);
        for (int i = 0; i < 2; i++) if (workHands[i] != null) Destroy(workHands[i].gameObject);
        if (workBox != null) Destroy(workBox.gameObject);
        if (workBoxHand != null) Destroy(workBoxHand.gameObject);
        foreach (Transform s in lampShards) if (s != null) Destroy(s.gameObject);
        lampShards.Clear();
        foreach (Mesh m in lampMeshes) if (m != null) Destroy(m);
        lampMeshes.Clear();
        if (lampPaint != null) Destroy(lampPaint);
        if (lampGroundPaint != null) Destroy(lampGroundPaint);
        if (handMap != null) { handMap.OtherHandBusy = false; handMap.Back = 0f; handMap.Light = 1f; }
        lampPrompt = null;
        lampReady = false;
    }
}
