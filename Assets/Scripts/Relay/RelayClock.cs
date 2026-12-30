using Fusion;
using UnityEngine;

// One race clock for the whole relay (2026-11-19). Every team's clock used to tick on its own computer, so after a
// few TV shots (the host slows the race down a moment before the others see it) the teams' clocks were a second or
// two apart although they had started together. Now the host keeps the race clock of the leg, from the moment the
// first team sets off until every team is in, and publishes it with the network tick it was read at
// (NetworkPlayer.relayRaceClock / relayRaceClockTick). A team whose runner is out running sets its clock to it.
// Before the team's own start (waiting for the changeover) its clock stands still as before.
public static class RelayClock
{
    static bool on;
    static double seconds;
    static int leg = -1;

    // Sent about once a second, not every time Fusion sends (2026-12-30): between two of them each game counts on by
    // itself, at its own pace. When the pace of the race changes (TV) it is sent often for a while, as the games change
    // over at slightly different moments.
    const float SendEvery = 1f, SendOften = 0.15f, OftenFor = 1.5f;
    static float sendValue = -1f, sentAt, oftenUntil, lastScale = 1f;

    // On the others: the clock as last heard, counted on since
    static NetworkPlayer heardFrom;
    static int heardStamp;
    static float heardClock;
    static double heard;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void Reset()
    {
        on = false;
        seconds = 0;
        leg = -1;
        sendValue = -1f;
        sentAt = oftenUntil = 0f;
        lastScale = 1f;
        heardFrom = null;
    }

    // Every team has drawn the leg; the first team sets off with its time (the same on every computer)
    public static void LegStarts(int legIndex, int firstTeamSeconds)
    {
        if (on && leg == legIndex) return;
        on = true;
        leg = legIndex;
        seconds = firstTeamSeconds;
    }

    public static void LegOver()
    {
        on = false;
    }

    // RelayRace.Update, every frame
    public static void Tick(float deltaTime, float pace)
    {
        if (on) seconds += deltaTime * PackRunning.GameSecondsPerSecond;
        heard += deltaTime * PackRunning.GameSecondsPerSecond;
        if (Mathf.Abs(pace - lastScale) > 0.01f)
        {
            lastScale = pace;
            oftenUntil = Time.unscaledTime + OftenFor;
        }
    }

    // What the local player publishes: the race clock on the host, -1 on the others or between the legs
    public static float ToPublish
    {
        get
        {
            if (!on || RelayRace.Active == null || !CompetitionFlow.LocalIsHost()) return sendValue = -1f;
            float now = Time.unscaledTime;
            if (sendValue < 0f || now - sentAt >= (now < oftenUntil ? SendOften : SendEvery))
            {
                sendValue = (float)seconds;
                sentAt = now;
            }
            return sendValue;
        }
    }

    // The race clock now, in game seconds, or false when no leg is under way
    public static bool TryNow(out double now)
    {
        now = 0;
        if (RelayRace.Active == null) return false;
        if (CompetitionFlow.LocalIsHost())
        {
            now = seconds;
            return on;
        }
        foreach (NetworkPlayer player in NetworkPlayer.All())
        {
            if (player == null || player.Object == null || !player.Object.IsValid) continue;
            // A host who is not heard any more: its clock has stopped, so everyone's would
            if (LinkWatch.Quiet(player)) continue;
            float clock = player.relayRaceClock;
            if (clock < 0f || string.IsNullOrEmpty(player.hostOptions.ToString())) continue;
            int stamped = player.relayRaceClockTick;
            if (heardFrom != player || heardStamp != stamped || heardClock != clock)
            {
                heardFrom = player;
                heardStamp = stamped;
                heardClock = clock;
                heard = clock;
                // The value is a little old when it gets here: add the time since the host read it. From here on it is
                // counted frame by frame (Tick), so a change of pace in between comes out right.
                NetworkRunner runner = player.Runner;
                if (runner != null && stamped > 0)
                {
                    int ticks = Mathf.Clamp((int)runner.Tick - stamped, 0, 200);
                    heard += ticks * runner.DeltaTime * Time.timeScale * PackRunning.GameSecondsPerSecond;
                }
            }
            now = heard;
            return true;
        }
        return false;
    }
}
