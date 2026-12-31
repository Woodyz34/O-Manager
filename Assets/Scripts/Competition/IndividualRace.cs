using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// What the pages after a race (EndScreenUI, RelayReplayView, RouteCompareView, RelayStatsUI) need from it: an individual
// competition, a relay on the leg just run, or a leg of it that is over (KeptLeg)
public interface IRaceStats
{
    CourseData Course { get; }
    bool IsRelay { get; }
    int LegCount { get; }
    int RunLeg { get; }                     // the relay leg the rest is about (0 for an individual race)
    string LegDescription(int leg);
    List<RelayTrack> Tracks { get; }        // everybody's way round
    LegRoute RunRoute { get; }              // the course one ran (a relay: one's own leg, with its forks)
    List<Transform> Points { get; }         // its start, controls and finish on the map
    List<RelayTeamResult> Results(int leg);
}

// A leg of a relay that is over, as it was run: the recorder, the split times on the players and the points on the map are
// used again for the next leg (2026-12-29, Anders: every leg has its replay, route choices and split times, also at the end).
// Also a contest's runners, for their split times (ContestsPage).
public class KeptLeg : IRaceStats
{
    public string about;
    public List<RelayTeamResult> results = new List<RelayTeamResult>();
    public CourseData Course { get; set; }
    public bool IsRelay { get; set; }
    public int LegCount { get; set; } = 1;
    public int RunLeg { get; set; }
    public List<RelayTrack> Tracks { get; set; }
    public LegRoute RunRoute { get; set; }
    public List<Transform> Points { get; set; }
    public string LegDescription(int leg) => about;
    public List<RelayTeamResult> Results(int leg) => results;
    public bool HasTracks => Tracks != null && Tracks.Exists(t => t != null && t.positions.Count > 1);
}

// An individual competition in the competition scene. Created by CourseLoader for courses that are not relays.
// Records every runner's punches (on NetworkPlayer, the same way relays do as "leg 0") and their routes, and when
// everyone is in shows the statistics screen: results, split times with places and estimated mistakes, and a replay
// with all players. The host then shows the results, so the competition never ends by itself.
public class IndividualRace : MonoBehaviour, IRaceStats
{
    public static IndividualRace Active { get; private set; }

    CourseData course;
    RelayReplayRecorder recorder;
    bool started;
    bool statsShown;
    TextMeshProUGUI pickInfo;
    List<RelayTrack> ownTracks;     // routes recorded elsewhere (run it yourself: the 3D run), shown instead of the 2D runners'

    // Run it yourself: RunSession opens the statistics screen itself, when everyone is in and the 3D view is closed
    public bool ManualStats;

    // Run it yourself (2026-11-19): the runner ran in the 3D world, so the replay shows that GPS track
    public void UseTracks(List<RelayTrack> tracks) => ownTracks = tracks;

    // Run it yourself: the statistics screen at once when the runner is in (the 2D race never started for real)
    // valid is false when a control was missed: then nothing goes to a contest's leaderboard
    public void ShowStats(List<RelayTrack> tracks, bool valid = true)
    {
        ownTracks = tracks;
        if (statsShown) return;
        statsShown = true;
        started = true;
        recorder.Stop();
        SendContestResult(valid);
        ToResults();
    }

    // The relay in 3D (RunRelayRace): every team is in
    public void AllowResults()
    {
        if (statsShown) return;
        statsShown = true;
        started = true;
        recorder.Stop();
        ToResults();
    }

    // The common results page opens by itself, with the replay, the route choices and the split times on it (2026-12-29, Anders), in
    // a contest too
    void ToResults()
    {
        FinalResultsAllowed = true;
        CompetitionFlow.HostShowResults();
    }

    public List<RelayTrack> Tracks
    {
        get
        {
            if (recorder != null) recorder.Stop();
            return ownTracks ?? recorder?.Tracks;
        }
    }

    public LegRoute RunRoute => course.Route(0, null);

    public bool FinalResultsAllowed { get; private set; }
    public CourseData Course => course;
    public bool IsRelay => false;
    public int LegCount => 1;
    public int RunLeg => 0;
    public List<RelayTeamResult> Results(int leg) => RelayStats.ForLeg(this, 0);
    public List<Transform> Points
    {
        get
        {
            PathfindingManager manager = FindObjectOfType<PathfindingManager>();
            return manager != null ? manager.controlPoints : null;
        }
    }

    public static IndividualRace Create(CourseData course)
    {
        IndividualRace race = new GameObject("Individual race").AddComponent<IndividualRace>();
        race.course = course;
        race.recorder = race.gameObject.AddComponent<RelayReplayRecorder>();
        Active = race;
        return race;
    }

    void OnDestroy()
    {
        // A contest race left on the way (the 2D race; Run it yourself sends its own from RunSession): the way run so
        // far is kept for the replays as DNF (2026-12-03, the user)
        if (started && !statsShown && ContestRun.InRace && !RunSession.On && recorder != null)
        {
            try
            {
                RelayTrack track = recorder.Tracks.Find(t => t != null && t.isLocal);
                if (track != null && track.positions.Count > 1) ContestRun.OnRaceDidNotFinish(track, null, false);
            }
            catch (System.Exception e) { Debug.LogWarning("Contest: no DNF route (" + e.Message + ")"); }
        }
        if (Active == this) Active = null;
    }

    // "Course: 12 controls, 4.3 km"
    public string LegDescription(int leg)
    {
        return course.name + ": " + course.controls.Count + " controls, " + course.LengthText();
    }

    // The choose-runner screen tells how long the course is
    public void ShowPickInfo(GameObject panel)
    {
        if (panel == null) return;
        if (pickInfo == null)
        {
            Image back = CourseUI.Panel("Course info", panel.transform, CourseUI.Card);
            CourseUI.Place(back.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0, 20), new Vector2(900, 60));
            back.raycastTarget = false;
            pickInfo = CourseUI.Text("Text", back.transform, "", 26, CourseUI.Ink, FontStyles.Bold, TextAlignmentOptions.Center);
            CourseUI.Stretch(pickInfo.rectTransform, 16, 16, 4, 4);

            // The runner list ends above the bar, so the bar does not cover its last row
            RunnerPickerUI picker = panel.GetComponentInChildren<RunnerPickerUI>(true);
            if (picker != null && picker.scroll != null)
            {
                RectTransform list = (RectTransform)picker.scroll.transform;
                list.offsetMin = new Vector2(list.offsetMin.x, Mathf.Max(list.offsetMin.y, 96f));
            }
        }
        // (no max average overall here: it is for relays only)
        pickInfo.text = LegDescription(0);
    }

    // Every runner has drawn the first stretch: the race starts (later stretches are ignored here)
    public void OnRaceStart(AgentMovement agent)
    {
        if (started) return;
        started = true;
        recorder.Begin(0, agent, true);
        OnPunch(agent, 0);
    }

    // The team clock at the start (index 0), at every control and at the finish
    public void OnPunch(AgentMovement agent, int index)
    {
        NetworkPlayer np = agent.GetComponent<NetworkPlayer>();
        if (np == null || np.Object == null || !np.Object.HasStateAuthority || index < 0 || index >= np.relaySplits.Length) return;
        int clock = RelayRace.ClockSeconds(agent);
        np.relaySplits.Set(index, clock);
        np.relaySplitVariants.Set(index, 0);
        np.relaySplitLeg = 0;
        np.relaySplitCount = Mathf.Max(np.relaySplitCount, index + 1);
        if (index == course.controls.Count + 1)
        {
            np.relayLegTimes.Set(0, Mathf.Max(0, clock - np.relaySplits[0]));
            np.relayTotals.Set(0, Mathf.Max(1, clock));
        }
    }

    void Update()
    {
        if (!statsShown && !ManualStats && started && AllFinished())
        {
            statsShown = true;
            recorder.Stop();
            SendContestResult();
            ToResults();
        }
    }

    // A weekly or daily contest (ContestRun): the finish time and the way round go to the leaderboard
    // valid is false when Run it yourself missed a control
    void SendContestResult(bool valid = true)
    {
        if (!ContestRun.InRace) return;
        NetworkPlayer local = NetworkPlayer.Local;
        if (local == null || local.Object == null || !local.Object.IsValid || !local.raceFinished) return;
        int seconds = local.hourCount * 3600 + local.minuterCount * 60 + local.secoundCount;
        RelayTrack track = (ownTracks ?? recorder.Tracks).Find(t => t != null && t.isLocal);
        int[] ends = LegEndsOf(track);
        // Disqualified (a missed control): nothing goes to the leaderboard, no money for the time out; only the way
        // run is saved, so it shows in the replays as DNF (2026-12-03, the user)
        if (!valid || local.raceDisqualified)
        {
            ContestRun.OnRaceDidNotFinish(track, ends, true);
            return;
        }
        ContestRun.OnRaceFinished(seconds, track, ends);
    }

    // Where each control was reached, so the contest replay can show the leg splits (2026-11-24)
    int[] LegEndsOf(RelayTrack track)
    {
        int[] ends = null;
        PathfindingManager manager = FindObjectOfType<PathfindingManager>();
        if (track != null && manager != null && manager.controlPoints != null && manager.controlPoints.Count > 1)
        {
            try
            {
                RelayTeamResult result = RouteCompareView.ResultFor(RelayStats.ForLeg(this, 0), track);
                ends = RouteCompareView.LegEnds(track, result, manager.controlPoints, manager.controlPoints.Count - 1, out bool[] _);
            }
            catch (System.Exception e) { Debug.LogWarning("Contest replay: no leg splits (" + e.Message + ")"); }
        }
        return ends;
    }

    static bool AllFinished()
    {
        int count = 0;
        foreach (NetworkPlayer player in NetworkPlayer.All())
        {
            if (!NetworkPlayer.WaitedFor(player)) continue;
            count++;
            if (!player.raceFinished || player.relayTotals[0] <= 0) return false;
        }
        return count > 0;
    }
}
