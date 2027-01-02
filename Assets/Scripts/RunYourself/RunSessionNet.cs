using System.Collections.Generic;
using UnityEngine;

// Run it yourself online (2026-11-19). Every runner tells the others where it is in the 3D world through its
// NetworkPlayer (run3dAt, run3dYaw, run3dFlags): as often as Fusion sends to those close by, a few times a second when nobody is near
// (NetPace). How it holds its map and head goes only to someone who watches it (run3dWatch).
//   - Individual (ExtraMode.RunYourself): everyone runs in their own forest and sees nobody; the GPS tracks of all
//     are recorded, so the statistics screen and replay afterwards show everyone.
//   - Mass start (ExtraMode.RunMass): everyone starts together, side by side in rows at the start, sees the others as
//     runners (reading their maps when the player holds the map up) and cannot run through them.
// The countdown starts when every computer has built its forest. The results come when everyone is in.
public partial class RunSession
{
    const int FlagMapUp = 1, FlagFallen = 2, FlagAir = 4, FlagReady = 8, FlagRightHand = 16;
    // Snow (2026-12-18): bent down making a snowball, a ball in the hand, the ice cracking, in the water, climbing out
    const int FlagPack = 32, FlagBall = 64, FlagIceCrack = 128, FlagInIce = 256, FlagClimb = 512;
    // Your runner: Woman in the settings. The others see that body (2026-12-27, Anders: one who runs as a man must not be shown as a woman)
    const int FlagWoman = 1024;
    // Night-O: which lamp the runner has (three bits, LampKind), whether it is lit, and a lantern dropped on the ground
    const int LampFlagShift = 11, FlagLampLit = 16384, FlagLampDown = 32768;
    // and what the runner is doing with it (three bits, TvLampWork.Kind)
    const int LampWorkShift = 16;
    // On a bridge or on the road over a tunnel, not down under it
    const int FlagOver = 1 << 19;
    // A relay in 3D: out on the leg, its clock goes (RunRelayRace)
    public const int FlagOut = 1 << 20;

    class Remote
    {
        public NetworkPlayer player;
        public TvStickFigure figure;
        public Vector2 shown;
        public readonly NetGlide glide = new NetGlide();
        public bool trackDone;            // the finish is on its GPS track
        public float yaw;
        public bool placed;
        public bool over;                 // up on a bridge or a tunnel's roof (Level)
        public float feet = float.NaN, levelOff;
        public bool woman;               // the body the figure has
        public bool lampDown;            // the lantern lies on the ground
        // What the runner does with the lamp and for how long, and for how long its match has burnt
        public TvLampWork.Kind work;
        public float workT, workBefore, matchFor;
        public RelayTrack track;
        public float finishedFor = -1f;   // seconds since this runner came in (mass start)
        public Vector2 leave;             // the way it walks off after the finish
        // What the figure shows of falls, the ice and snowballs (eased here, from the runner's flags)
        public float hop;                // into and out of a jump, eased (it came and went in one frame)
        public float fall, sink, climb = -1f, pack, aim, throwT = -1f, struggle;
    }

    // ---- Proximity voice (2027-01-02, VoiceChat): only for a runner who is out, from the countdown until the finish ----

    static bool NearRace => Active != null && Active.Online && Active.player != null && !Active.atResults && ExtraModes.NearVoice(ExtraModes.Active);
    public static bool NearVoice => NearRace && !Active.watchOnly && (Active.phase == Phase.Countdown || Active.phase == Phase.Running);

    // Watches someone who is out: a ghost there, who hears what is said round them but is not heard (Anders). Head is then
    // where the one watched is
    public static bool NearGhost => NearRace && Active.phase == Phase.Finished && Active.Watching;

    // Where this runner's head is and which way it looks, in metres from the map's corner: the same on every computer (the
    // 3D world itself begins at the start, which is not the same place for every leg of a relay)
    public static bool Head(out Vector3 at, out Vector3 ahead)
    {
        at = Vector3.zero;
        ahead = Vector3.forward;
        RunSession s = Active;
        if (s == null || s.player == null || s.world == null || s.mapDef == null) return false;
        at = new Vector3((float)(s.player.e - s.mapDef.minx), s.player.FeetY + s.world.baseHeight + 1.6f, (float)(s.player.n - s.mapDef.miny));
        float yaw = s.player.yaw * Mathf.Deg2Rad;
        ahead = new Vector3(Mathf.Sin(yaw), 0f, Mathf.Cos(yaw));
        return true;
    }

    readonly Dictionary<NetworkPlayer, Remote> remotes = new Dictionary<NetworkPlayer, Remote>();
    float waitingSince;
    float nextPlayerScan;

    // More than one player in the competition, decided when the race is loaded (someone leaving during the race must
    // not change the clock or the game speed for those still running)
    bool online, onlineKnown;
    bool Online
    {
        get
        {
            if (!onlineKnown) { online = relay != null || Players().Count > 1; onlineKnown = true; }
            return online;
        }
    }

    static List<NetworkPlayer> Players()
    {
        var list = new List<NetworkPlayer>();
        foreach (NetworkPlayer p in NetworkPlayer.All())
        {
            // A player who joined in the middle only watches: not one of the runners
            if (NetworkPlayer.Races(p)) list.Add(p);
        }
        list.Sort((a, b) => a.Object.StateAuthority.PlayerId.CompareTo(b.Object.StateAuthority.PlayerId));
        return list;
    }

    // Mass start: rows of six, 1.3 m apart side by side and 1.6 m between rows, across the way to control 1
    void StartSpot(ref double e, ref double n)
    {
        if (!Mass) return;
        // (a relay: one from each team on the first leg, and nobody to line up with on the others)
        if (relay != null && (relayLeg > 0 || !relayRuns)) return;
        List<NetworkPlayer> all = Players();
        int index = relay != null ? relay.teams.IndexOf(relay.Mine) : all.IndexOf(NetworkPlayer.Local), many = relay != null ? relay.teams.Count : all.Count;
        if (index <= 0 && many <= 1) return;
        index = Mathf.Max(0, index);
        int inRow = Mathf.Min(6, many), row = index / 6, col = index % 6;
        float across = (col - (inRow - 1) * 0.5f) * 1.3f, back = row * 1.6f;
        float bearing = Bearing(points[0], points[1]) * Mathf.Deg2Rad;
        double fx = Mathf.Sin(bearing), fz = Mathf.Cos(bearing);   // ahead
        double rx = fz, rz = -fx;                                  // to the right
        e += rx * across - fx * back;
        n += rz * across - fz * back;
    }

    int ReadyCount(out int all)
    {
        List<NetworkPlayer> players = Players();
        all = 0;
        int ready = 0;
        foreach (NetworkPlayer p in players)
        {
            if (LinkWatch.Lost(p)) continue;
            all++;
            if ((p.run3dFlags & FlagReady) != 0) ready++;
        }
        return ready;
    }

    // How often this runner is told (NetPace), and from the last look round: how near the others are
    float placeSentAt = -1f, detailSentAt = -1f;
    float nearestOther = float.MaxValue;
    int closeOthers;
    bool watchedByOthers;
    float nextWatchedLook;

    // Someone looks through this runner's eyes (after their finish, or having joined in the middle of the race)
    bool WatchedByOthers(NetworkPlayer local)
    {
        if (Time.unscaledTime < nextWatchedLook) return watchedByOthers;
        nextWatchedLook = Time.unscaledTime + 0.2f;
        int me = local.Object.StateAuthority.PlayerId + 1;
        watchedByOthers = false;
        foreach (NetworkPlayer p in NetworkPlayer.All())
            if (p != local && p.Object != null && p.Object.IsValid && p.run3dWatch == me) { watchedByOthers = true; break; }
        return watchedByOthers;
    }

    void SendPlace(NetworkPlayer local)
    {
        float now = Time.unscaledTime;
        bool watched = WatchedByOthers(local);
        float every = watched ? NetPace.EveryTime : NetPace.For3D(Mass, nearestOther, closeOthers, world.ViewDistance);
        bool last = phase == Phase.Finished;   // where it came in, whatever was told last
        if (last || placeSentAt < 0f || now - placeSentAt >= every)
        {
            placeSentAt = now;
            local.SetRun3dAt(player.e, player.n);
            local.run3dYaw = Mathf.Round(Mathf.Repeat(player.yaw, 360f) * 4f) / 4f;
        }
        if (watched)
        {
            local.run3dYaw = player.yaw;
            local.run3dPitch = player.pitch;
            local.run3dSpeed = player.speed;
            if (handMap != null)
            {
                local.run3dMapLeg = handMap.Leg;
                local.run3dMapTurn = handMap.Turn;
                local.run3dMapAt = handMap.LookAt;
                local.run3dMapSize = handMap.Size;
            }
        }
        else if (ExtraModes.Night && Mass && now - detailSentAt > 0.25f)
        {
            // Where the lamp on the head points, up and down
            detailSentAt = now;
            local.run3dPitch = Mathf.Round(player.pitch * 0.25f) * 4f;
        }
    }

    // Every frame: tell the others where this runner is, and move the others' runners
    void NetTick(float dt)
    {
        NetworkPlayer local = NetworkPlayer.Local;
        if (local != null && local.Object != null && local.Object.HasStateAuthority)
        {
            // After the finish the camera may be watching someone else: this runner stays where it came in
            // (Finish tells the last place itself)
            if (phase != Phase.Finished) SendPlace(local);
            int watch = watching != null && watching.Object != null && watching.Object.IsValid ? watching.Object.StateAuthority.PlayerId + 1 : 0;
            if (local.run3dWatch != watch) local.run3dWatch = watch;
            if (local.run3dPunched != inOrder) local.run3dPunched = inOrder;
            int told = phase == Phase.Finished ? FlagReady | (RunSettings.RightHand ? FlagRightHand : 0) : FlagReady | (player.mapUp ? FlagMapUp : 0) | (player.Fallen ? FlagFallen : 0) | (player.Airborne ? FlagAir : 0) | (RunSettings.RightHand ? FlagRightHand : 0) | SnowFlags();
            if (RunsAsWoman) told |= FlagWoman;
            told |= LampFlags();
            if (ownSaved ? ownOver : player.OverTunnel) told |= FlagOver;   // (its own place, not the one it watches)
            if (relay != null && phase == Phase.Running) told |= FlagOut;
            if (local.run3dFlags != told) local.run3dFlags = told;
        }

        if (Time.unscaledTime >= nextPlayerScan)
        {
            nextPlayerScan = Time.unscaledTime + 1f;
            var seen = new HashSet<NetworkPlayer>();
            foreach (NetworkPlayer p in Runners())
            {
                if (p == local) continue;
                seen.Add(p);
                if (!remotes.ContainsKey(p)) remotes[p] = MakeRemote(p);
            }
            foreach (NetworkPlayer gone in new List<NetworkPlayer>(remotes.Keys))
            {
                if (seen.Contains(gone)) continue;
                remotes[gone].figure?.Destroy();
                remotes.Remove(gone);
            }
        }

        player.others.Clear();
        Crowd();
        int made = 0;
        nearestOther = float.MaxValue;
        closeOthers = 0;
        foreach (Remote r in remotes.Values)
        {
            if (r.player == null || r.player.Object == null || !r.player.Object.IsValid) continue;
            if ((r.player.run3dFlags & FlagReady) == 0) continue;
            if (Mass && r.figure != null && r.placed && In(r.player))
            {
                PoseFinished(r, dt);
                continue;
            }
            // Told (or changed in Esc) after the figure was made: a new body
            // (a few a frame: a hundred at once stopped the picture)
            if (Mass && world != null && (r.figure == null || r.woman != IsWoman(r.player)) && made++ < 4) MakeFigure(r);
            Vector2 at = r.player.run3dAt;
            if (!r.placed) { r.shown = at; r.yaw = r.player.run3dYaw; r.placed = true; }
            Vector2 before = r.shown;
            float follow = 1f - Mathf.Exp(-dt * 12f);
            if ((r.shown - at).sqrMagnitude > 400f)
            {
                r.shown = at;
                r.feet = float.NaN;
                r.glide.Reset();
            }
            else r.shown = r.glide.Step(r.shown, at, Time.unscaledTime, dt, 12f);
            // (told seldom: turned over the same time as it moves)
            r.yaw = Mathf.LerpAngle(r.yaw, r.player.run3dYaw, Mathf.Min(follow, 1f - Mathf.Exp(-dt * 2f / r.glide.Span)));
            if (Mass && !In(r.player))
            {
                float apart = Vector2.Distance(at, new Vector2((float)player.e, (float)player.n));
                nearestOther = Mathf.Min(nearestOther, apart);
                if (apart < NetPace.Near3D) closeOthers++;
            }
            LampWorkOf(r, dt);
            float ground = Level(r, dt);
            if (!Mass) continue;
            // (one on the bridge does not push one who runs under it)
            if (!In(r.player) && Mathf.Abs(ground - player.FeetY) < 1.8f) player.others.Add(r.shown);
            if (r.figure == null) continue;

            float moved = Vector2.Distance(before, r.shown);
            Vector3 at3 = world.ToScene(r.shown.x, r.shown.y, ground);
            float rad = r.yaw * Mathf.Deg2Rad;
            r.figure.forward = new Vector3(Mathf.Sin(rad), 0f, Mathf.Cos(rad));
            int flags = r.player.run3dFlags;
            r.figure.readMode = (flags & FlagMapUp) != 0 ? 1 : 0;
            r.figure.mapHand = (flags & FlagRightHand) != 0 ? 1 : -1;
            r.figure.tired = 0f;
            SpecialPose(r, flags, dt);
            ShowLamp(r, flags, dt);
            r.hop = Mathf.MoveTowards(r.hop, (flags & FlagAir) != 0 ? 0.6f : 0f, dt * 5f);
            // Far off or out of the picture: posed only now and then, but always where it is
            r.figure.waited += dt;
            r.figure.slid += moved;
            if (r.figure.waited < TvCrowd.Every(r.figure.member) && !r.figure.Busy) r.figure.Slide(at3);
            else
            {
                float ahead = world.GroundY(r.shown.x + Mathf.Sin(rad) * 2f, r.shown.y + Mathf.Cos(rad) * 2f, r.over);
                r.figure.Pose(at3.x, at3.y, at3.z, r.figure.slid, at3 + Vector3.up * 1000f, 0f, r.figure.waited, (ahead - ground) / 2f, r.hop);
            }
            // Far away runners are not drawn (the forest hides them anyway)
            float far = Vector2.Distance(r.shown, new Vector2((float)player.e, (float)player.n));
            // The runner watched is not drawn: the camera is in its head
            r.figure.SetVisible(far < world.ViewDistance && r.player != watching);
        }
    }

    // The height of the ground another runner stands on: on a bridge or a tunnel's roof, or under it. They were all drawn
    // on the ground under the bridge (2026-12-30). As the runner itself (RunPlayer.LevelAt) it stays on the level nearest
    // its feet; where it first stands, and if the two do not agree for a while, what it tells itself.
    float Level(Remote r, float dt)
    {
        bool told = (r.player.run3dFlags & FlagOver) != 0;
        if (float.IsNaN(r.feet)) r.over = told;
        else player.LevelAt(r.shown.x, r.shown.y, r.feet, out r.over);
        r.levelOff = r.over != told ? r.levelOff + dt : 0f;
        if (r.levelOff > 1f && world.Tunnel(r.shown.x, r.shown.y).inside) r.over = told;
        r.feet = world.GroundY(r.shown.x, r.shown.y, r.over);
        return r.feet;
    }

    readonly List<TvCrowd.Member> crowd = new List<TvCrowd.Member>();

    // Mass start: how finely each of the others is drawn now, seen from the camera (TvCrowd)
    void Crowd()
    {
        if (!Mass || world == null) return;
        Camera eye = world.viewCamera != null ? world.viewCamera : player.cam;
        if (eye == null) return;
        Vector3 from = eye.transform.position, look = eye.transform.forward;
        // The widest angle in the picture, corner to corner, and a runner's width more
        float half = Mathf.Tan(eye.fieldOfView * 0.5f * Mathf.Deg2Rad), wide = Mathf.Cos(Mathf.Min(1.5f, Mathf.Atan(half * Mathf.Sqrt(1f + eye.aspect * eye.aspect)) + 0.12f));
        crowd.Clear();
        foreach (Remote r in remotes.Values)
        {
            if (r.figure == null || !r.placed || r.figure.Root == null || r.player == watching) continue;
            Vector3 to = r.figure.Root.position + Vector3.up - from;
            float far = to.magnitude;
            r.figure.member.distance = far;
            r.figure.member.seen = far < 2.5f || Vector3.Dot(to, look) > wide * far;
            crowd.Add(r.figure.member);
        }
        TvCrowd.Choose(crowd, (int)RunSettings.Level, Mathf.Sqrt(Mathf.Max(0.05f, QualitySettings.lodBias)));
        foreach (Remote r in remotes.Values) if (r.figure != null && r.placed) r.figure.Show(r.figure.member.level);
    }

    // Night-O: another runner's lamp as it is now, their torch where they look
    void ShowLamp(Remote r, int flags, float dt)
    {
        if (!ExtraModes.Night) return;
        LampKind lamp = LampOf(flags);
        if (r.figure.Lamp != lamp) r.figure.SetLamp(lamp);
        // (the work goes by the clock here, begun when it was told: the lantern is taken up in the middle of it)
        bool down = lamp == LampKind.Lantern && (r.work == TvLampWork.Kind.Light ? r.workT < TvLampWork.TakeUp : (flags & FlagLampDown) != 0);
        bool lit = r.work == TvLampWork.Kind.Strike ? r.workT >= TvLampWork.MatchLit : (flags & FlagLampLit) != 0 || r.work == TvLampWork.Kind.Light && !down;
        // (the one watched is heard as one's own: LampTick)
        if (r.player != watching)
        {
            float near = Hear(r.shown);
            if (down && !r.lampDown) sounds.LampBreak(near);
            if (near > 0.02f) HearLampWork(r, near);
        }
        r.lampDown = down;
        Vector2 at = r.player.run3dLampAt;
        r.figure.LampWork(r.work, r.workT, down || r.work != TvLampWork.Kind.None ? world.ToScene(at.x, at.y, world.GroundY(at.x, at.y, r.over)) : r.figure.position);
        r.matchFor = lit && r.work != TvLampWork.Kind.Strike ? r.matchFor + dt : 0f;
        if (lamp == LampKind.Match && lit) r.figure.Burn(r.matchFor / MatchLife);
        r.figure.lookDown = r.player.run3dPitch;
        r.figure.LampState(lit, down);
    }

    // What a runner says it does with its lamp, and the clock of it here
    void LampWorkOf(Remote r, float dt)
    {
        if (!ExtraModes.Night) return;
        var now = In(r.player) ? TvLampWork.Kind.None : (TvLampWork.Kind)((r.player.run3dFlags >> LampWorkShift) & 7);
        r.workBefore = r.workT;
        r.workT += dt;
        if (now == r.work) return;
        r.work = now;
        r.workT = 0f;
        r.workBefore = -1f;
    }

    void HearLampWork(Remote r, float near)
    {
        bool Passed(float at) => r.workBefore < at && r.workT >= at;
        if (r.work == TvLampWork.Kind.Strike)
        {
            if (Passed(TvLampWork.MatchLit - 0.1f)) sounds.MatchStrike(near);
        }
        else if (r.work == TvLampWork.Kind.Repair)
        {
            for (int k = 0; k < TvLampWork.Shards; k++) if (Passed(TvLampWork.ShardTaken(k) + 0.2f)) sounds.GlassClink(0.55f * near);
            if (Passed(TvLampWork.Whole)) { sounds.GlassClink(near); sounds.LampDoor(0.6f * near); }
        }
        else if (r.work == TvLampWork.Kind.Light)
        {
            if (Passed(0.45f) || Passed(4.3f)) sounds.LampDoor(0.8f * near);
            if (Passed(TvLampWork.StrikeAt - 0.1f)) sounds.MatchStrike(near);
            if (Passed(TvLampWork.BlowAt - 0.12f)) sounds.Puff(near);
        }
    }

    // Falls, the ice and snowballs on another runner (2026-12-18, Anders: "det ska se snyggt ut i multiplayer")
    void SpecialPose(Remote r, int flags, float dt)
    {
        // A fall: down in a third of a second, up again a little slower when it is over
        bool fallen = (flags & FlagFallen) != 0;
        r.fall = Mathf.MoveTowards(r.fall, fallen ? 1f : 0f, dt * (fallen ? 3.2f : 2.6f));
        // The ice: down fast into the water; climbing out over ClimbTime: up on the belly, then onto the feet
        bool inIce = (flags & FlagInIce) != 0, climbing = (flags & FlagClimb) != 0;
        if (climbing) r.climb = r.climb < 0f ? 0f : Mathf.Min(1f, r.climb + dt / ClimbTime);
        else if (!inIce) r.climb = -1f;
        float sink = inIce ? 1f : 0f, lying = 0f;
        if (r.climb >= 0f)
        {
            float c = r.climb;
            sink = 1f - Mathf.SmoothStep(0f, 1f, c / 0.6f);
            lying = c < 0.6f ? Mathf.SmoothStep(0f, 1f, c / 0.6f) : 1f - Mathf.SmoothStep(0f, 1f, (c - 0.6f) / 0.4f);
            r.sink = sink;
        }
        else r.sink = Mathf.MoveTowards(r.sink, sink, dt * (inIce ? 2.6f : 3f));
        r.struggle += dt * (inIce ? 4f : 0f);
        // Snowballs: bent down for snow, a ball held up, the throw (started when the ball is seen leaving)
        r.pack = Mathf.MoveTowards(r.pack, (flags & FlagPack) != 0 ? 1f : 0f, dt * 5f);
        r.aim = Mathf.MoveTowards(r.aim, (flags & FlagBall) != 0 && r.throwT < 0f ? 1f : 0f, dt * 5f);
        if (r.throwT >= 0f) { r.throwT += dt / 0.4f; if (r.throwT > 1f) r.throwT = -1f; }
        r.figure.fall = Mathf.Max(r.fall, lying);
        r.figure.sink = r.sink;
        r.figure.struggle = r.struggle;
        r.figure.pack = r.pack;
        r.figure.aim = r.aim;
        r.figure.throwT = r.throwT;
        if (r.sink > 0.01f || r.fall > 0.01f || lying > 0.01f) r.figure.readMode = 0;
    }

    // Mass start: a runner who is in punches the finish, stands bent over getting the breath back, walks off and is
    // gone after about 9 s, so nobody can see that a runner stands waiting at the finish (2026-11-19, Anders)
    void PoseFinished(Remote r, float dt)
    {
        if (r.finishedFor < 0f)
        {
            r.finishedFor = 0f;
            float away = (r.yaw + (r.player.Object.StateAuthority.PlayerId % 2 == 0 ? 75f : -75f)) * Mathf.Deg2Rad;
            r.leave = new Vector2(Mathf.Sin(away), Mathf.Cos(away));
        }
        r.finishedFor += dt;
        if (ExtraModes.Night) r.figure.LampWork(TvLampWork.Kind.None, 0f, r.figure.position);
        float t = r.finishedFor;
        if (t > 9f)
        {
            r.figure.SetVisible(false);
            return;
        }
        Vector2 before = r.shown;
        bool walking = t > 4f;
        if (walking) r.shown += r.leave * 1.4f * dt;
        float wantYaw = walking ? Mathf.Atan2(r.leave.x, r.leave.y) * Mathf.Rad2Deg : r.yaw;
        r.yaw = Mathf.MoveTowardsAngle(r.yaw, wantYaw, 120f * dt);
        float rad = r.yaw * Mathf.Deg2Rad;
        r.figure.forward = new Vector3(Mathf.Sin(rad), 0f, Mathf.Cos(rad));
        float ground = Level(r, dt);
        Vector3 at3 = world.ToScene(r.shown.x, r.shown.y, ground);
        world.Flag(world.FlagCount - 1, out double fe, out double fn);
        Vector3 unit = world.ToScene(fe, fn, world.FlagY(world.FlagCount - 1) + 0.9f);
        r.figure.readMode = 0;
        r.figure.tired = Mathf.MoveTowards(r.figure.tired, t > 0.8f && !walking ? 1f : 0f, dt * 2.5f);
        r.figure.walk = Mathf.MoveTowards(r.figure.walk, walking ? 1f : 0f, dt * 2f);
        r.figure.Pose(at3.x, at3.y, at3.z, Vector2.Distance(before, r.shown), unit, Mathf.SmoothStep(0f, 1f, t / 0.3f) * Mathf.SmoothStep(1f, 0f, (t - 0.65f) / 0.35f), dt);
        float far = Vector2.Distance(r.shown, new Vector2((float)player.e, (float)player.n));
        r.figure.SetVisible(far < world.ViewDistance);
    }

    Remote MakeRemote(NetworkPlayer p)
    {
        Color color = relay != null ? relay.ColourOf(p) : ColourOf(p, remotes.Count + 1);
        string name = p.nickName.ToString();
        if (string.IsNullOrWhiteSpace(name)) name = "Player " + p.Object.StateAuthority.PlayerId;
        var r = new Remote { player = p, track = new RelayTrack { label = name, isLocal = false, color = color, runnerClock = true } };
        return r;
    }

    static bool IsWoman(NetworkPlayer p) => (p.run3dFlags & FlagWoman) != 0;

    // The runner's body: a man or a woman as the player chose, the rest of the look by the player's number (OwnLook: the same)
    void MakeFigure(Remote r)
    {
        r.figure?.Destroy();
        r.woman = IsWoman(r.player);
        r.figure = new TvStickFigure(world.transform, r.track.label, r.track.color, r.player.Object.StateAuthority.PlayerId * 7919 + 13, r.woman, true);
        // Night-O: the lamp the player has chosen (its light and glow: RunWorld.NightBeforeDraw)
        if (ExtraModes.Night) r.figure.SetLamp(LampOf(r.player.run3dFlags));
    }

    // The player's colour on the map, never white (it can't be seen on the map); a colour of its own otherwise
    static readonly Color[] Spare =
    {
        new Color(0.91f, 0.45f, 0.16f), new Color(0.13f, 0.47f, 0.85f), new Color(0.20f, 0.62f, 0.33f),
        new Color(0.80f, 0.16f, 0.30f), new Color(0.55f, 0.30f, 0.75f), new Color(0.10f, 0.65f, 0.70f)
    };

    static Color ColourOf(NetworkPlayer p, int index)
    {
        Color c = Spare[index % Spare.Length];
        BodyHandler body = p != null ? p.GetComponent<BodyHandler>() : null;
        if (body != null && body.cirkel != null)
        {
            c = body.cirkel.material != null ? body.cirkel.material.color : body.cirkel.color;
            c.a = 1f;
        }
        float light = 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b;
        Color.RGBToHSV(c, out _, out float saturation, out _);
        if (light > 0.8f || (light > 0.6f && saturation < 0.25f)) c = Spare[index % Spare.Length];
        return c;
    }

    // A GPS point for everyone else too, on this runner's race clock (everyone started together)
    void SampleOthers(float raceSeconds)
    {
        float t = raceSeconds / PackRunning.GameSecondsPerSecond;
        foreach (Remote r in remotes.Values)
        {
            if (r.player == null || r.player.Object == null || !r.player.Object.IsValid || !r.placed) continue;
            if (r.trackDone) continue;
            r.trackDone = In(r.player);
            // Where it is shown, which moves evenly however seldom it is told; at the finish where it came in
            Vector2 at = r.trackDone ? r.player.run3dAt : r.shown;
            r.track.times.Add(t);
            r.track.positions.Add(mapDef.ToWorld(new CoursePoint(at.x, at.y)));
        }
    }

    // The finish was shown: the results when everyone is in, else wait for them
    void AfterFinish()
    {
        if (this == null || atResults || relay != null) return;      // (a relay: RunRelayRace goes on to the next leg)
        int inCount = 0, all = 0;
        foreach (NetworkPlayer p in Players())
        {
            if (LinkWatch.Lost(p) && !p.raceFinished) continue;   // out of touch: not waited for
            all++;
            if (p.raceFinished) inCount++;
        }
        if (inCount >= all)
        {
            ToResults();
            return;
        }
        OpenWatchList();
        bigText.text = Watching ? "" : "<size=40%>Waiting for the others: " + inCount + " of " + all + " in</size>";
        Invoke(nameof(AfterFinish), 0.5f);
    }

    // The replay shows everyone: this runner first, with the dot each one has on the map
    List<RelayTrack> AllTracks()
    {
        NetworkPlayer local = NetworkPlayer.Local;
        if (local != null)
        {
            track.color = ColourOf(local, 0);
            track.look = local.transform;
            track.plainDot = true;
            string name = local.nickName.ToString();
            if (!string.IsNullOrWhiteSpace(name)) track.label = name;
        }
        var list = new List<RelayTrack> { track };
        foreach (Remote r in remotes.Values)
        {
            if (r.track.positions.Count == 0) continue;
            if (r.player != null) r.track.look = r.player.transform;
            r.track.plainDot = true;
            list.Add(r.track);
        }
        return list;
    }
}
