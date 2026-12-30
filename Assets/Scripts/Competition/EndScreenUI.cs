using System.Collections;
using System.Collections.Generic;
using Fusion;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// The page everyone sees when the competition is over, in 2D, in 3D, after a relay and in a contest (ResultsPage, the same look for every kind
// of game since 2026-12-29): places and times, everybody's prize money, and the ways on to the replay, the route choices and
// the split times, each on a page of its own. In imposter mode also the guessing and the reveal. The host has the button back to the lobby.
public class EndScreenUI : MonoBehaviour
{
    public static EndScreenUI Current;

    static readonly Color ImposterBack = new Color(0.96f, 0.80f, 0.80f, 1f);

    ResultsPage page;
    IRaceStats race;
    List<Standing> standings = new List<Standing>();
    readonly List<Button> voteButtons = new List<Button>();
    GameObject votePanel;
    TextMeshProUGUI voteHint, voteStatus;

    bool imposterMode;
    PlayerRef imposter;
    // Secret task mode: an imposter mode where the others had a task (SecretTasks)
    bool secretTaskMode;
    int secretTask;
    bool voting;
    bool revealed;                  // who it was is known: shown in the table
    bool rewardsGiven;
    bool revealRunning;
    bool caught;
    int votersCount;
    // Secret task mode: the caught imposter guessed the task and wins after all
    bool taskGuessedRight;
    const float TaskGuessSeconds = 30f;

    public static void Show()
    {
        if (Current == null) new GameObject("End screen").AddComponent<EndScreenUI>();
    }

    void Awake()
    {
        Current = this;
        race = RelayRace.Active != null ? RelayRace.Active : (IRaceStats)IndividualRace.Active;
        page = ResultsPage.Create(null, "Results", About());
        page.Mine("Counting the results", -1, null, false);
        RelayStatsUI.HideFinishTexts();
    }

    // "Race in 3D  ·  Illern  ·  4.2 km  ·  14 controls"
    string About()
    {
        MapDefinition map = CourseLoader.LoadedMap;
        RunRelayRace threeD = RunRelayRace.Active;
        if (threeD != null && threeD.LegCount > 0) return RunRelay.Title + "  ·  " + threeD.LegCount + (threeD.LegCount == 1 ? " leg" : " legs") + "  ·  " + threeD.teams.Count + " teams";
        string kind = race == null ? "Race" : race.IsRelay ? "Relay, " + race.LegCount + (race.LegCount == 1 ? " leg" : " legs") : RunSession.Active != null ? "Race in 3D" : "Race";
        if (map != null) kind += "  ·  " + map.displayName;
        if (race != null && !race.IsRelay) kind += "  ·  " + race.Course.LengthText() + "  ·  " + race.Course.controls.Count + (race.Course.controls.Count == 1 ? " control" : " controls");
        if (ContestRun.Active != null) kind += "  ·  " + ContestRun.SpanName(ContestRun.Active);
        return kind;
    }

    // The host's "reveal now" asks first (2026-11-19: the host revealed the imposter before the others had guessed,
    // most likely by pressing this button by mistake)
    void ConfirmRevealNow()
    {
        if (CompetitionFlow.RevealStarted) return;
        int waiting = 0;
        CompetitionFlow.TryGetImposter(out PlayerRef imposter);
        foreach (NetworkPlayer player in NetworkPlayer.All())
        {
            if (!NetworkPlayer.Races(player) || player.Object.StateAuthority == imposter) continue;
            if (!player.hasGuessedImposter) waiting++;
        }
        string hint = waiting == 0 ? "Everyone has guessed." : waiting == 1 ? "1 player has not guessed yet." : waiting + " players have not guessed yet.";
        ChoicePopup.Open("Reveal the imposter now?", new[]
        {
            new ChoicePopup.Option
            {
                id = "reveal",
                title = "Yes, reveal now",
                description = "Nobody can guess after this. Without it the imposter is shown when everyone has guessed or the time is up."
            }
        }, null, id =>
        {
            if (id == "reveal") CompetitionFlow.HostRevealImposter();
        }, hint);
    }

    void OnDestroy()
    {
        if (Current == this) Current = null;
        if (page != null) page.Remove();
    }

    IEnumerator Start()
    {
        // Give the last finish times a moment to arrive from the other players, then lock the standings
        yield return new WaitForSecondsRealtime(0.8f);
        standings = CompetitionFlow.ComputeStandings();
        imposterMode = CompetitionFlow.TryGetImposter(out imposter);
        secretTaskMode = imposterMode && SecretTasks.TryGet(out secretTask);
        if (imposterMode) page.Say("Results", (secretTaskMode ? "Secret task" : "Imposter") + "  ·  " + About());
        FillTable(true);
        AddChoices();

        if (imposterMode)
        {
            ShowVote();
            // The reveal may already have been ordered
            if (CompetitionFlow.RevealStarted) BeginReveal();
        }
        else
        {
            GiveRewards();
            FillTable(true);
        }
    }

    // The Monday relay (MondayRelay) has no host to take everyone back: everyone leaves for the main menu when they like
    // Once known to be the Monday relay it stays so. A "no" is asked again: the first look can come before this
    // game's player is there (2026-11-30, Anders: the host got "Back to lobby" and the others "Main menu").
    bool monday;
    float nextMondayCheck;

    bool Monday
    {
        get
        {
            if (!monday && Time.unscaledTime >= nextMondayCheck)
            {
                nextMondayCheck = Time.unscaledTime + 0.5f;
                NetworkPlayer local = NetworkPlayer.Local;
                monday = MondayRelay.Active || MondayRelay.ActiveEvent.IsValid
                    || (local != null && local.Runner != null && MondayRelay.NamedLikeOne(local.Runner));
            }
            return monday;
        }
    }

    void OnLobbyButton()
    {
        if (Monday)
        {
            NetworkPlayer local = NetworkPlayer.Local;
            SceneLoader.LeaveSession(local != null ? local.Runner : null, "MainMenu");
            return;
        }
        CompetitionFlow.HostReturnToLobby();
    }

    string footer = "";

    void Update()
    {
        bool host = CompetitionFlow.LocalIsHost() || Monday;
        // The host may leave, and somebody else be the host
        string now = rewardsGiven ? (host ? "back" + monday : "wait") : host && voting && !CompetitionFlow.RevealStarted ? "reveal" : "";
        if (now != footer)
        {
            footer = now;
            if (now == "reveal") page.Back("Reveal now", ConfirmRevealNow);
            else if (now.StartsWith("back")) page.Back(monday ? "Main menu" : CompetitionFlow.BackButtonText, OnLobbyButton);
            else page.Back("", null, now == "wait" ? "The host takes everyone back to the lobby" : "");
        }

        if (voting && !CompetitionFlow.RevealStarted && voteStatus != null)
        {
            int guessed = 0;
            int voters = 0;
            foreach (Standing standing in standings)
            {
                if (standing.player == imposter) continue;
                voters++;
                NetworkPlayer player = CompetitionFlow.FindPlayer(standing.player);
                if (player != null && player.hasGuessedImposter) guessed++;
            }
            int secondsLeft = Mathf.Max(0, Mathf.CeilToInt(CompetitionFlow.GuessDeadline - GamePause.PlayClock));
            voteStatus.text = voters > 0
                ? guessed + " of " + voters + " have guessed. Reveal in " + secondsLeft + " s."
                : "The reveal is coming...";
        }
    }

    // ---- The table ----

    // The relay in 3D: a row for each team, with its runners' legs
    void FillTeams(RunRelayRace relay, bool drop)
    {
        var heads = new List<ResultsPage.Column>();
        var fastest = new int[relay.LegCount];
        for (int l = 0; l < relay.LegCount; l++)
        {
            MapDefinition map = MapDefinition.FindExact(relay.CourseOf(l).mapId);
            heads.Add(new ResultsPage.Column { head = "Leg " + (l + 1), under = map != null ? map.displayName : null, width = 170f });
            foreach (RunRelayRace.Team t in relay.teams)
                if (t.legs[l] != null && !t.legs[l].missed && (fastest[l] == 0 || t.legs[l].time < fastest[l])) fastest[l] = t.legs[l].time;
        }
        heads.Add(new ResultsPage.Column { head = "Time", width = 170f, keeps = true });
        if (Prizes) heads.Add(new ResultsPage.Column { head = "Prize each", width = 150f, keeps = true });
        var rows = new List<ResultsPage.Row>();
        List<RunRelayRace.Team> order = relay.Standing();
        RunRelayRace.Team first = order.Find(t => t.Done && !t.Missed);
        foreach (RunRelayRace.Team team in order)
        {
            bool finished = team.Done && !team.Missed;
            string names = string.Join(", ", team.order.ConvertAll(relay.NameOf));
            var row = new ResultsPage.Row
            {
                place = finished ? relay.PlaceOf(team).ToString() : "-", name = team.Name, me = team == relay.Mine, color = team.Colour, tip = names,
                under = GuessPlaceGame.Some(team.order.ConvertAll(relay.NameOf), 34)
            };
            for (int l = 0; l < relay.LegCount; l++)
            {
                RunRelayRace.Leg leg = team.legs[l];
                row.cells.Add(leg == null ? new ResultsPage.Cell { text = "-", color = CourseUI.InkMuted }
                    : new ResultsPage.Cell { text = leg.missed ? "DSQ" : RelayStats.Time(leg.time), color = leg.missed ? CourseUI.Danger : CourseUI.Ink, under = relay.NameOf(leg.runner), good = !leg.missed && leg.time == fastest[l] });
            }
            int behind = finished && first != null ? team.Total - first.Total : 0;
            row.cells.Add(new ResultsPage.Cell
            {
                big = true, text = finished ? CompetitionFlow.FormatTime(team.Total) : team.Missed ? "DSQ" : "DNF", color = finished ? CourseUI.Ink : CourseUI.Danger,
                under = finished ? (behind > 0 ? "+" + RelayStats.Time(behind) : null) : team.Missed ? "missed a control" : "did not finish"
            });
            if (Prizes)
            {
                Standing one = standings.Find(s => team.order.Contains(s.player.PlayerId));
                int money = 0;
                if (one != null) foreach (KeyValuePair<string, int> line in MoneyOf(one)) money += line.Value;
                row.cells.Add(new ResultsPage.Cell { text = one != null ? "+" + MoneyLabel.Format(money) : "-", color = CourseUI.Forest });
            }
            rows.Add(row);
        }
        page.Table(heads, rows, drop, "Team");
    }

    void FillTable(bool drop)
    {
        if (RunRelayRace.Active != null && RunRelayRace.Active.LegCount > 0)
        {
            FillTeams(RunRelayRace.Active, drop);
            return;
        }
        bool alone = standings.Count <= 1;
        var heads = new List<ResultsPage.Column>();
        List<RelayTeamResult> teams = null;
        int legs = race != null && race.IsRelay ? race.LegCount : 0;
        try { if (race != null) teams = race.Results(race.RunLeg); }
        catch (System.Exception e) { Debug.LogWarning("Results: no statistics (" + e.Message + ")"); }
        bool splits = legs == 0 && !alone && teams != null && teams.Exists(t => t.hasSplits);
        for (int l = 0; l < legs; l++) heads.Add(new ResultsPage.Column { head = "Leg " + (l + 1), width = 150f });
        var ofLeg = new List<List<RelayTeamResult>>();
        for (int l = 0; l < legs; l++) ofLeg.Add(race.Results(l));
        if (splits)
        {
            heads.Add(new ResultsPage.Column { head = "Best legs", width = 150f });
            heads.Add(new ResultsPage.Column { head = "Mistakes (est.)", width = 180f });
        }
        heads.Add(new ResultsPage.Column { head = "Time", width = 170f, keeps = true });
        if (Prizes) heads.Add(new ResultsPage.Column { head = "Prize", width = 150f, keeps = true });

        var rows = new List<ResultsPage.Row>();
        int first = standings.Count > 0 && standings[0].finished ? standings[0].seconds : -1;
        for (int i = 0; i < standings.Count; i++)
        {
            Standing s = standings[i];
            NetworkPlayer player = CompetitionFlow.FindPlayer(s.player);
            var row = new ResultsPage.Row
            {
                place = s.finished ? s.place.ToString() : "-", name = s.name, me = s.isLocal, under = s.isLocal ? "You" : null,
                color = player != null ? RouteEntry.ColorOf(player, i) : CourseUI.InkMuted
            };
            if (revealed && s.player == imposter)
            {
                row.tag = "IMPOSTER";
                row.tagColor = CourseUI.Danger;
                row.back = ImposterBack;
            }
            for (int l = 0; l < legs; l++) row.cells.Add(RelayLegPage.LegCell(player != null ? ofLeg[l].Find(x => x.player == player) : null, alone));
            if (splits)
            {
                RelayTeamResult t = teams.Find(x => x.player == player && x.hasSplits);
                int best = 0;
                if (t != null) for (int c = 1; c < t.splitPlace.Length; c++) if (t.splitPlace[c] == 1) best++;
                row.cells.Add(new ResultsPage.Cell { text = t == null ? "-" : best + (best == 1 ? " leg" : " legs"), color = t == null ? CourseUI.InkMuted : CourseUI.Ink });
                row.cells.Add(new ResultsPage.Cell { text = t == null ? "-" : RelayStats.Time(t.totalLoss), color = t == null ? CourseUI.InkMuted : t.totalLoss > 0 ? CourseUI.Danger : CourseUI.Forest });
            }
            row.cells.Add(new ResultsPage.Cell
            {
                big = true, text = s.finished ? CompetitionFlow.FormatTime(s.seconds) : s.disqualified ? "DSQ" : "DNF", color = s.finished ? CourseUI.Ink : CourseUI.Danger,
                under = s.finished ? (s.seconds > first ? "+" + RelayStats.Time(s.seconds - first) : null) : s.disqualified ? "missed a control" : "did not finish"
            });
            if (Prizes)
            {
                int money = 0;
                foreach (KeyValuePair<string, int> line in MoneyOf(s)) money += line.Value;
                row.cells.Add(new ResultsPage.Cell { text = "+" + MoneyLabel.Format(money), color = CourseUI.Forest });
            }
            rows.Add(row);
        }
        page.Table(heads, rows, drop);
    }

    // ---- The ways on ----

    void AddChoices()
    {
        if (race == null) return;
        // Of a relay every leg this game was there for
        var parts = new List<IRaceStats>();
        RelayRace relay = race as RelayRace;
        if (RunRelayRace.Active != null) parts = RunRelayRace.Active.Parts();
        else if (relay == null) parts.Add(race);
        else for (int l = 0; l < relay.LegCount; l++) if (relay.Kept(l) is KeptLeg k) parts.Add(k);
        List<IRaceStats> run = parts.FindAll(p => p.Tracks != null && p.Tracks.Exists(t => t != null && t.positions.Count > 1));
        if (run.Count > 0)
        {
            page.Choice("Replay", () => Which("Replay", run, p => RelayReplayView.Open(p.Tracks, Back, p)), "Everybody running on the map, the whole course or one leg at a time");
            page.Choice("Route choices", () => Which("Route choices", run, p =>
            {
                if (RunRelayRace.Active != null) RunRelayRace.Active.ShowScene(p.RunLeg, true);
                RouteCompareView.Open(p, p.Tracks, 0, Back);
            }), "Everybody's way on the map, the whole course or one leg at a time");
        }
        List<IRaceStats> timed = parts.FindAll(p =>
        {
            try { return p.Results(p.RunLeg).Count > 0; }
            catch (System.Exception e) { Debug.LogWarning("Results: no split times (" + e.Message + ")"); return false; }
        });
        if (timed.Count > 0) page.Choice("Split times", () => Which("Split times", timed, p => RelayStatsUI.Open(p, Back)), "Everybody's time to every control, and where they lost time");
    }

    void Back()
    {
        if (page != null) page.Shown = true;
    }

    // Straight there, or first which leg of the relay
    void Which(string heading, List<IRaceStats> parts, System.Action<IRaceStats> open)
    {
        void Go(IRaceStats part)
        {
            if (page == null) return;
            page.Shown = false;
            if (RunRelayRace.Active != null) RunRelayRace.Active.ShowScene(part.RunLeg);
            if (part is KeptLeg k && RelayRace.Active != null) RelayRace.Active.DrawCourseOf(k);
            open(part);
        }
        if (parts.Count == 1)
        {
            Go(parts[0]);
            return;
        }
        var places = new List<KeyValuePair<string, System.Action>>();
        foreach (IRaceStats part in parts)
        {
            IRaceStats chosen = part;
            places.Add(new KeyValuePair<string, System.Action>("Leg " + (part.RunLeg + 1), () => Go(chosen)));
        }
        // (in 3D every leg can be on a map of its own)
        string on = RunRelayRace.Active == null ? "" : "  " + GuessPlaceGame.Some(parts.ConvertAll(p => (p.RunLeg + 1) + ": " + (MapDefinition.FindExact(p.Course.mapId)?.displayName ?? "?")), 48);
        ResultsPage.Pick(heading, "Which leg of the relay?" + on, places);
    }

    Standing LocalStanding()
    {
        return standings.Find(s => s.isLocal);
    }

    string NameOf(PlayerRef player)
    {
        Standing standing = standings.Find(s => s.player == player);
        return standing != null ? standing.name : "a runner who left";
    }

    // ---- Imposter vote ----

    void ShowVote()
    {
        voting = true;
        votePanel = CourseUI.Rect("Vote", page.Middle).gameObject;
        CourseUI.Stretch((RectTransform)votePanel.transform);
        voteHint = CourseUI.Text("Hint", votePanel.transform, "", 23, CourseUI.InkMuted, FontStyles.Normal, TextAlignmentOptions.TopLeft);
        voteHint.rectTransform.anchorMin = new Vector2(0f, 1f);
        voteHint.rectTransform.anchorMax = Vector2.one;
        voteHint.rectTransform.offsetMin = new Vector2(0f, -96f);
        voteHint.rectTransform.offsetMax = Vector2.zero;
        voteStatus = CourseUI.Text("Status", votePanel.transform, "", 21, CourseUI.InkMuted, FontStyles.Normal, TextAlignmentOptions.MidlineLeft);
        voteStatus.rectTransform.anchorMin = Vector2.zero;
        voteStatus.rectTransform.anchorMax = new Vector2(1f, 0f);
        voteStatus.rectTransform.offsetMin = Vector2.zero;
        voteStatus.rectTransform.offsetMax = new Vector2(0f, 32f);

        Standing me = LocalStanding();
        bool amImposter = me != null && me.player == imposter;
        // Joined in the middle and only watched: nothing to guess
        if (me == null && NetworkPlayer.LocalWatches)
        {
            page.Mine("The others are guessing", -1, null, false);
            voteHint.text = "You watched this race, so you don't guess. You race with them next time.";
            return;
        }
        if (amImposter)
        {
            page.Mine("You were the imposter", -1, null, false);
            // Secret task mode: the task stays hidden, a caught imposter gets to guess it
            voteHint.text = secretTaskMode
                ? "The others are guessing now. Keep a straight face. If they catch you, you get one guess at their task."
                : "The others are guessing now. Keep a straight face.";
            return;
        }

        page.Mine("Who was the imposter?", -1, null, false);
        voteHint.text = (secretTaskMode ? "One runner didn't know the task." : "One runner was trying to finish last.")
            + " Guess right for +" + MoneyLabel.Format(CompetitionRewards.CorrectGuess) + ".";
        RectTransform list = CourseUI.ScrollList("Runners", votePanel.transform, out ScrollRect scroll);
        CourseUI.Stretch((RectTransform)scroll.transform, 0f, 26f, 100f, 40f);
        CourseUI.Column(list.gameObject, 8, new RectOffset(0, 0, 0, 4));
        FastScroll.Add(scroll)?.OnLightCard();
        foreach (Standing standing in standings)
        {
            if (standing.isLocal) continue;
            PlayerRef candidate = standing.player;
            Button button = null;
            button = CourseUI.Button("Runner", list, standing.name, CourseUI.ButtonKind.Light, () => Vote(candidate, button), 24);
            CourseUI.Size(button, 54);
            voteButtons.Add(button);
        }
    }

    void Vote(PlayerRef candidate, Button chosen)
    {
        NetworkPlayer local = NetworkPlayer.Local;
        if (local == null || local.hasGuessedImposter || CompetitionFlow.RevealStarted)
        {
            return;
        }
        local.imposterGuess = candidate;
        local.hasGuessedImposter = true;

        foreach (Button button in voteButtons)
        {
            button.interactable = false;
        }
        CourseUI.SetButtonColor(chosen, CourseUI.ButtonKind.Primary);
        voteHint.text = "You guessed " + NameOf(candidate) + ". Waiting for the others...";
    }

    // ---- Reveal ----

    public void BeginReveal()
    {
        if (revealRunning || !voting)
        {
            return;
        }
        revealRunning = true;
        StartCoroutine(RevealRoutine());
    }

    IEnumerator RevealRoutine()
    {
        foreach (Button button in voteButtons)
        {
            button.interactable = false;
        }

        List<string> names = new List<string>();
        foreach (Standing standing in standings)
        {
            names.Add(standing.name);
        }

        ImposterOverlay overlay = ImposterOverlay.GetOrCreate();
        if (overlay != null)
        {
            yield return overlay.PlayReveal(names, NameOf(imposter), CountVotes);
        }
        else
        {
            CountVotes();
        }

        // Secret task mode: a caught imposter gets one guess at the task, and wins if it is right. Not an imposter who
        // took over when the first one left: they had the task until then, so the guess would be a sure win.
        if (secretTaskMode && caught && !CompetitionFlow.ImposterTookOver)
        {
            votePanel.SetActive(false);
            yield return TaskGuessRoutine(overlay);
        }

        voting = false;
        votePanel.SetActive(false);
        revealed = true;
        GiveRewards();
        FillTable(false);
    }

    ImposterOverlay.RevealResult CountVotes()
    {
        int correct = 0;
        votersCount = 0;
        foreach (Standing standing in standings)
        {
            if (standing.player == imposter)
            {
                continue;
            }
            votersCount++;
            NetworkPlayer player = CompetitionFlow.FindPlayer(standing.player);
            if (player != null && player.hasGuessedImposter && player.imposterGuess == imposter)
            {
                correct++;
            }
        }
        // The imposter is caught when at least half of the other runners point at them
        caught = votersCount > 0 && correct * 2 >= votersCount;

        string detail;
        if (votersCount == 0)
        {
            detail = "Nobody else was there to guess.";
        }
        else if (correct == 1)
        {
            detail = "1 of " + votersCount + " runners guessed right.";
        }
        else
        {
            detail = correct + " of " + votersCount + " runners guessed right.";
        }
        bool tookOver = CompetitionFlow.ImposterTookOver;
        if (secretTaskMode && caught && !tookOver)
        {
            // The task stays secret until the imposter has guessed it
            detail += "\nBut " + NameOf(imposter) + " gets one guess at the task...";
        }
        else if (secretTaskMode)
        {
            detail += "\nThe task was: " + SecretTasks.Short(secretTask);
        }
        // Told only now, after the race (2026-11-26, the user: nobody should know while racing)
        if (tookOver) detail += "\n" + NameOf(imposter) + " took over as imposter when the first one left the race.";
        return new ImposterOverlay.RevealResult { caught = caught, detail = detail };
    }

    // ---- Secret task: the caught imposter guesses the task ----

    IEnumerator TaskGuessRoutine(ImposterOverlay overlay)
    {
        SecretTasks.Task real = SecretTasks.TaskOf(secretTask);
        Standing me = LocalStanding();
        bool amImposter = me != null && me.player == imposter;
        string imposterName = NameOf(imposter);
        NetworkPlayer local = NetworkPlayer.Local;

        TaskGuessPopup popup = TaskGuessPopup.Open(SecretTasks.Possible(secretTask), amImposter, imposterName, task =>
        {
            if (local != null && local.Object != null && local.Object.IsValid && local.secretTaskGuess == 0)
            {
                local.secretTaskGuess = (int)task;
            }
        });

        // The imposter's own guess, from their player. The imposter's game ends the guessing when the time is up;
        // the others wait a little longer for that to arrive, or stop if the imposter has left.
        float deadline = Time.unscaledTime + TaskGuessSeconds;
        bool left = false;
        int guess;
        while (true)
        {
            NetworkPlayer imposterPlayer = CompetitionFlow.FindPlayer(imposter);
            if (imposterPlayer == null)
            {
                left = true;
                guess = -1;
                break;
            }
            guess = imposterPlayer.secretTaskGuess;
            if (guess != 0) break;
            float secondsLeft = deadline - Time.unscaledTime;
            if (amImposter && secondsLeft <= 0f)
            {
                imposterPlayer.secretTaskGuess = -1;
                guess = -1;
                break;
            }
            if (!amImposter && secondsLeft <= -5f)
            {
                guess = -1;
                break;
            }
            int shown = Mathf.Max(0, Mathf.CeilToInt(secondsLeft));
            popup.SetStatus(amImposter ? shown + " s left to guess" : "Waiting for the guess... " + shown + " s");
            yield return null;
        }

        SecretTasks.Task guessed = guess > 0 ? (SecretTasks.Task)guess : SecretTasks.Task.None;
        taskGuessedRight = guessed != SecretTasks.Task.None && guessed == real;
        popup.ShowAnswer(guessed, real);
        string detail;
        if (left) detail = imposterName + " left before guessing.";
        else if (guessed == SecretTasks.Task.None) detail = imposterName + " didn't guess in time.";
        else detail = imposterName + " guessed: " + SecretTasks.Label(guessed) + ".";
        popup.SetStatus(taskGuessedRight ? "Right guess! The imposter wins." : detail);
        yield return new WaitForSecondsRealtime(2.5f);
        popup.Close();

        if (overlay != null)
        {
            yield return overlay.PlayTaskVerdict(SecretTasks.Short(secretTask), taskGuessedRight, detail);
        }
    }

    // ---- Money ----

    // A weekly or daily contest pays its own prizes when it is over (ContestsPage)
    bool Prizes => rewardsGiven && ContestRun.Active == null;

    void GiveRewards()
    {
        if (rewardsGiven) return;
        rewardsGiven = true;
        if (ContestRun.Active != null)
        {
            Standing mine = LocalStanding();
            page.Mine(mine == null ? "" : mine.disqualified ? "You were disqualified" : !mine.finished ? "You did not finish" : "You finished", -1, null, false);
            return;
        }

        Standing me = LocalStanding();
        if (me == null)
        {
            page.Mine("You watched this race", -1, null, false);
            return;
        }
        List<KeyValuePair<string, int>> lines = MoneyOf(me);
        int total = 0;
        foreach (KeyValuePair<string, int> line in lines) total += line.Value;
        if (Money.Instance != null)
        {
            Money.Instance.AddMoney(total);
        }
        GameAnalytics.RecordRace("money_earned", "source", "race", "kr", total);
        page.Mine(me.disqualified ? "You were disqualified" : !me.finished ? "You did not finish" : standings.Count <= 1 ? "You finished"
            : RunRelayRace.Active?.Mine != null ? (RunRelayRace.Active.PlaceOf(RunRelayRace.Active.Mine) == 1 ? "Your team won!" : "Your team came " + CompetitionFlow.Ordinal(RunRelayRace.Active.PlaceOf(RunRelayRace.Active.Mine)) + " of " + RunRelayRace.Active.teams.Count)
            : me.place == 1 && !imposterMode ? "You won!" : "You came " + CompetitionFlow.Ordinal(me.place) + " of " + standings.Count, total, lines, true);
    }

    // What a runner gets and for what. Everybody's is worked out here, the same on every computer
    List<KeyValuePair<string, int>> MoneyOf(Standing who)
    {
        var lines = new List<KeyValuePair<string, int>>();
        void Add(string label, int amount) => lines.Add(new KeyValuePair<string, int>(label, amount));
        int runners = standings.Count;
        bool wasImposter = imposterMode && who.player == imposter;
        RunRelayRace.Team side = RunRelayRace.Active?.TeamOf(who.player.PlayerId);
        string placeLabel = who.finished && side != null ? CompetitionFlow.Ordinal(RunRelayRace.Active.PlaceOf(side)) + " team of " + RunRelayRace.Active.teams.Count
            : who.finished
            ? CompetitionFlow.Ordinal(who.place) + " place of " + runners
            : who.disqualified ? "Disqualified" : "Did not finish";

        // The base money for the time played, for everyone who reached the finish (2026-11-19)
        float played = CompetitionFlow.PlayedSeconds;
        if (who.finished) Add(CompetitionRewards.TimeLabel(played), CompetitionRewards.ForTime(played));
        // Still out when the host ended it (2026-12-08, Anders): half the money for the time, nothing for a place
        else if (!who.disqualified) Add(CompetitionRewards.TimeLabel(played) + ", did not finish (half)", CompetitionRewards.ForTimeNotFinished(played));

        if (wasImposter && secretTaskMode)
        {
            // Without a task, the imposter simply races: a normal place, plus money for getting away
            Add(placeLabel, CompetitionRewards.ForBeaten(CompetitionRewards.Beaten(who, standings), runners, who.finished));
            if (votersCount > 0)
            {
                // Caught, but the right guess at the task wins after all: the same money as getting away
                bool won = !caught || taskGuessedRight;
                Add(!caught ? "Got away with it" : taskGuessedRight ? "Caught, but guessed the task"
                    : CompetitionFlow.ImposterTookOver ? "Caught by the others" : "Caught, and the guess was wrong",
                    won ? CompetitionRewards.ForImposterEscape(votersCount) : 0);
            }
        }
        else if (wasImposter)
        {
            int forPlace = CompetitionRewards.ForImposterPlace(who.place, runners, who.finished);
            Add(who.finished && forPlace == 0 ? placeLabel + ", too far up for an imposter" : placeLabel, forPlace);
            if (votersCount > 0) Add(caught ? "Caught by the others" : "Got away with it", caught ? 0 : CompetitionRewards.ForImposterEscape(votersCount));
            int lastUnseen = CompetitionRewards.ForImposterLastUnseen(who.place, runners, who.finished, caught);
            if (lastUnseen > 0) Add("Last, and nobody saw it", lastUnseen);
        }
        else
        {
            Add(placeLabel, CompetitionRewards.ForBeaten(CompetitionRewards.Beaten(who, standings), runners, who.finished));
            if (imposterMode)
            {
                NetworkPlayer player = CompetitionFlow.FindPlayer(who.player);
                bool guessed = player != null && player.hasGuessedImposter;
                bool right = guessed && player.imposterGuess == imposter;
                // Secret task: the caught imposter guessed the task, so the imposter won after all
                if (right && taskGuessedRight) Add("Found the imposter, but they guessed the task", 0);
                else Add(right ? "Found the imposter" : guessed ? "Wrong guess" : "No guess", right ? CompetitionRewards.CorrectGuess : 0);
            }
        }
        return lines;
    }
}
