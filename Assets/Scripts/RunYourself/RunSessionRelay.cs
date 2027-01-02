using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// One leg of the relay in 3D (RunRelayRace, 2026-12-30): this player runs it, or sees it through the teammate's eyes. A new RunSession for every leg.
// Those who watch have the list of the teams on the left, but no GPS map while their own team is out: "då kan du hjälpa lite för mycket din
// kompis" (Anders). When it is in they can look at any team, with the GPS map too (2026-12-31, Anders).
public partial class RunSession
{
    RunRelayRace relay;         // null: not a relay
    int relayLeg;               // 0 is the first
    bool relayRuns;             // this player runs it

    public static RunSession OpenLeg(RunRelayRace relay, int leg, bool runs)
    {
        RunSession session = new GameObject("Relay leg " + (leg + 1)).AddComponent<RunSession>();
        session.relay = relay;
        session.relayLeg = leg;
        session.relayRuns = runs;
        return session;
    }

    string RelayHeading => "Leg " + (relayLeg + 1) + " of " + relay.LegCount;

    // The race clock of this player's own run, 0 when it does not run
    public float OwnClock => relayRuns && phase == Phase.Running && player != null ? player.raceSeconds : 0f;

    // The world could not be built: this player cannot run
    public bool Broken => phase == Phase.Failed;

    // In at the finish; in a relay: of the leg shown here
    bool In(NetworkPlayer p) => relay != null ? RunRelayRace.HasRun(p, relayLeg) : p.raceFinished;

    // Those who are in the forest shown here; in a relay the teams can be on different legs
    List<NetworkPlayer> Runners() => relay != null ? Players().FindAll(p => relay.OnLeg(p, relayLeg)) : Players();

    // The world is built and somebody else runs
    void WatchTeammate()
    {
        player.gameSpeed = RunSettings.GameSpeed;
        phase = Phase.Finished;
        player.controlsOn = false;
        bigText.text = "";
        WatchHint();
        OpenWatchList();
    }

    bool toldFree;

    void WatchHint()
    {
        toldFree = relay.Free;
        hintText.text = relay.Free ? !relay.teams.Exists(relay.Runs) ? "All teams are in." : "Your team is in. Click a team to watch it, or press " + KeyBinds.Text(KeyBinds.Act.GpsView) + " for the GPS map."
            : ExtraModes.NearVoice(ExtraModes.Active) ? "You see and hear what your teammate does, but your voice only reaches the others who watch. The GPS map is off until your team is in."
            : "You see what your teammate sees. You may help with words, but the GPS map is off until your team is in.";
    }

    // Another team is shown, and its runner is on this leg too
    public void TeamChanged()
    {
        relaySays = "";
        nextWatchRefresh = 0f;
    }

    // Follows this runner: its team is shown. False: not in a relay
    bool PickTeamOf(NetworkPlayer p)
    {
        if (relay == null) return false;
        if (p != null && p.Object != null && p.Object.IsValid) relay.Pick(relay.TeamOf(p.Object.StateAuthority.PlayerId));
        return true;
    }

    // The GPS map while watching a relay: only when one's own team is in
    void RelayGps(float dt)
    {
        if (!relay.Free) return;
        if (!toldFree)
        {
            WatchHint();
            nextWatchRefresh = 0f;
        }
        if (gpsButtons == null && relay.watchView != 0) SetGpsView((GpsView)relay.watchView);
        GpsTick(dt);
        relay.watchView = (int)gpsView;
        hintText.enabled = gpsView == GpsView.ThreeD;       // (white letters on a map cannot be read)
    }

    // This player's turn, and the world is built: the start comes when the changeover is over
    void WaitForTeammate()
    {
        float left = relay.StartsIn;
        bigText.text = "<size=45%>You run " + RelayHeading.ToLowerInvariant() + " for the " + relay.Shown.Name + "\nThe start is in " + Mathf.CeilToInt(Mathf.Max(0f, left)) + " s</size>";
        if (left > countdown) return;
        phase = Phase.Countdown;
        bigText.text = "";
    }

    string relaySays = "";

    void RelayWatchText()
    {
        if (relay == null || relayRuns) return;
        string say = Watching ? "" : "<size=40%>" + relay.RunnerName(relay.Shown) + " is getting ready for leg " + (relayLeg + 1) + "</size>";
        if (Watching && In(watching)) say = "<size=40%>" + relay.NextText() + "</size>";
        if (say == relaySays) return;
        relaySays = say;
        bigText.text = say;
    }

    void RelayReport(float[] splits)
    {
        int controls = world.FlagCount - 1;
        var clocks = new int[controls + 2];
        for (int i = 0; i < controls; i++) clocks[i + 1] = splits != null ? Mathf.RoundToInt(splits[i]) : PunchedAt(i);
        int total = Mathf.Max(1, Mathf.RoundToInt(resultSeconds));
        clocks[controls + 1] = total;
        relay.OwnLegDone(relayLeg, total, splits == null, clocks, track);
    }

    // The list on the left: how the teams lie, and who runs
    void FillRelayList()
    {
        watchTitle.text = relay.Shown.Name + "\n<size=70%><color=#5B7563>" + (relay.Free && relay.teams.FindAll(relay.Runs).Count > 1 ? "Click a team to watch it" : RelayHeading + "  ·  " + relay.RunnerName(relay.Shown)) + "</color></size>";
        List<RunRelayRace.Team> standing = relay.Standing();
        int place = 0;
        foreach (RunRelayRace.Team team in standing)
        {
            place++;
            string state;
            if (team.Done) state = (team.Missed ? "DSQ  " : "") + RaceTime(team.Total);
            else
            {
                int controls = relay.CourseOf(team.Now).controls.Count, punched = Mathf.Min(relay.Punched(team), controls);
                state = "Leg " + (team.Now + 1) + ", " + relay.RunnerName(team) + "\n" + (punched == 0 ? relay.ClockOf(team) > 0f ? "On the way to control 1" : "Getting ready" : "Control " + punched + " of " + controls)
                    + "  ·  " + RaceTime(team.Total + relay.ClockOf(team)) + (team.Missed ? "  ·  DSQ" : "");
            }
            AddTeamRow(place + ".  " + team.Name, state, team.Colour, team == relay.Shown, team.Done ? 62f : 88f, team != relay.Shown && relay.MayPick(team) ? team : null);
        }
    }

    void AddTeamRow(string name, string state, Color colour, bool on, float height, RunRelayRace.Team pick)
    {
        Image row = CourseUI.Panel("Row", watchList, on ? CourseUI.Forest : CourseUI.Soft);
        CourseUI.Size(row, height);
        if (pick != null)
        {
            Button button = row.gameObject.AddComponent<Button>();
            button.targetGraphic = row;
            button.onClick.AddListener(() => relay.Pick(pick));
            HoverTip.Add(button, "Watch the " + pick.Name);
        }
        Image dot = CourseUI.Panel("Colour", row.transform, colour, false);
        CourseUI.Place(dot.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(10f, 0f), new Vector2(10f, height - 24f));
        dot.raycastTarget = false;
        TextMeshProUGUI text = CourseUI.Text("Name", row.transform, "<b>" + name + "</b>\n<size=80%>" + state + "</size>", 22, on ? Color.white : CourseUI.Ink);
        text.richText = true;
        text.alignment = TextAlignmentOptions.MidlineLeft;
        text.raycastTarget = false;
        CourseUI.Stretch(text.rectTransform, 32, 8, 4, 4);
    }
}
