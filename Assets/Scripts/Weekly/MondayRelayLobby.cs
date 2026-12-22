using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// The Monday relay's lobby (MondayRelay): a card in the middle of the lobby with the countdown to 21:00 and the three
// relays to vote on (a piece of the map and the TV controls on each). Everyone clicks the relay they want; the votes are
// counted at 21:00 and the relay with the most votes is run (a tie, or no votes at all, is settled by lot, the same way on every computer).
//
// There is no host to press anything, so the game of whoever is the host now (Photon's master client) does it on the
// clock: it finds the three relays, closes the vote, sets the relay and starts the race at 21:00. What it has done is
// published on its own player (NetworkPlayer.mondayChoices, mondayState, mondayPick); every other game remembers what
// it has seen (MondayRelay.Remember), so whoever takes over when the host leaves carries on from there.
public class MondayRelayLobby : MonoBehaviour
{
    static MondayRelayLobby instance;

    // The relays found by this game (when it was the host), by id, so it can set the one that wins
    static readonly Dictionary<string, CourseData> found = new Dictionary<string, CourseData>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Create()
    {
        if (instance != null) return;
        GameObject go = new GameObject("Monday relay lobby");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<MondayRelayLobby>();
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        instance = null;
        found.Clear();
        fetching = false;
    }

    // ---- The three relays, as sent in NetworkPlayer.mondayChoices ----

    public class Choice
    {
        public string id;
        public string name;
        public string author;
        public string map;
        public bool sprint;
        public List<float> legKm = new List<float>();
        // From mondayChoiceExtra (EncodeExtra)
        public string mapId = "";
        public string background = "";
        public int tvControls;
        public Rect area = new Rect(0, 0, 1, 1);
        public int Legs => legKm.Count;
    }

    const char FieldMark = '\u001f';
    const char EntryMark = '\u001e';

    // Small enough for the 512 characters of NetworkPlayer.mondayChoices: three relays with 10 legs each fit
    public static string Encode(List<CourseData> courses)
    {
        List<string> entries = new List<string>();
        foreach (CourseData course in courses)
        {
            MapDefinition map = MapDefinition.FindExact(course.mapId);
            string mapName = map != null ? map.displayName : SharedMaps.ListedName(course.mapId) ?? "";
            List<string> km = new List<string>();
            for (int leg = 0; leg < course.legs; leg++)
            {
                float meters = course.Route(leg, null).course.LengthMeters();
                km.Add((meters / 1000f).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture));
            }
            entries.Add(string.Join(FieldMark.ToString(), new[]
            {
                CourseData.SafeText(course.id, 16),
                CourseData.SafeText(course.name, 28),
                CourseData.SafeText(course.author, 16),
                CourseData.SafeText(mapName, 20),
                course.IsSprint() ? "s" : "f",
                string.Join(";", km)
            }));
        }
        string text = string.Join(EntryMark.ToString(), entries);
        return text.Length > 510 ? text.Substring(0, 510) : text;
    }

    public static List<Choice> Decode(string text)
    {
        List<Choice> choices = new List<Choice>();
        if (string.IsNullOrEmpty(text)) return choices;
        foreach (string entry in text.Split(EntryMark))
        {
            string[] f = entry.Split(FieldMark);
            if (f.Length < 6 || f[0].Length == 0) continue;
            Choice c = new Choice
            {
                id = f[0],
                name = CourseData.SafeText(f[1], 28),
                author = CourseData.SafeText(f[2], 16),
                map = CourseData.SafeText(f[3], 20),
                sprint = f[4] == "s"
            };
            foreach (string km in f[5].Split(';'))
            {
                if (float.TryParse(km, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float value))
                    c.legKm.Add(Mathf.Clamp(value, 0f, 99f));
            }
            if (c.legKm.Count == 0 || c.legKm.Count > CourseData.MaxLegs) continue;
            choices.Add(c);
            if (choices.Count >= MondayRelay.Candidates) break;
        }
        return choices;
    }

    // The map, the TV controls and the part of the map of every relay, in a second string beside Encode's (the map ids
    // don't fit in the first): "mapId|background|tv|u;v;w;h" per relay
    public const float PictureAspect = 176f / 118f;

    public static string EncodeExtra(List<CourseData> courses)
    {
        List<string> entries = new List<string>();
        System.Globalization.CultureInfo inv = System.Globalization.CultureInfo.InvariantCulture;
        foreach (CourseData course in courses)
        {
            Rect area = new Rect(0, 0, 1, 1);
            try { area = CourseThumbnail.CourseArea(course, PictureAspect); }
            catch (Exception) { }
            entries.Add(string.Join(FieldMark.ToString(), new[]
            {
                CourseData.SafeText(course.mapId, 64),
                CourseData.SafeText(course.background, 64),
                (course.tvControls != null ? course.tvControls.Count : 0).ToString(inv),
                area.x.ToString("0.###", inv) + ";" + area.y.ToString("0.###", inv) + ";" + area.width.ToString("0.###", inv) + ";" + area.height.ToString("0.###", inv)
            }));
        }
        string text = string.Join(EntryMark.ToString(), entries);
        return text.Length > 510 ? text.Substring(0, 510) : text;
    }

    static void DecodeExtra(string text, List<Choice> choices)
    {
        if (string.IsNullOrEmpty(text)) return;
        System.Globalization.CultureInfo inv = System.Globalization.CultureInfo.InvariantCulture;
        string[] entries = text.Split(EntryMark);
        for (int i = 0; i < entries.Length && i < choices.Count; i++)
        {
            string[] f = entries[i].Split(FieldMark);
            if (f.Length < 4) continue;
            choices[i].mapId = f[0];
            choices[i].background = f[1];
            int.TryParse(f[2], System.Globalization.NumberStyles.Integer, inv, out choices[i].tvControls);
            choices[i].tvControls = Mathf.Clamp(choices[i].tvControls, 0, CourseData.MaxTvControls);
            string[] r = f[3].Split(';');
            float[] v = new float[4];
            bool ok = r.Length == 4;
            for (int k = 0; ok && k < 4; k++) ok = float.TryParse(r[k], System.Globalization.NumberStyles.Float, inv, out v[k]);
            if (ok && v[2] > 0.001f && v[3] > 0.001f) choices[i].area = new Rect(v[0], v[1], v[2], v[3]);
        }
    }

    // ---- State seen in the lobby ----

    MondayRelay.Event ev;
    string choicesText = "";
    string extraText = "";
    List<Choice> choices = new List<Choice>();
    int state;
    int pick;
    readonly int[] votes = new int[MondayRelay.Candidates];
    int players;
    string hostNote = "";
    float nextTick;
    float mapWaitSince = -1f;

    void Update()
    {
        // The clock keeps going while a player is in the pack shop, My Runners or the course builder from the lobby
        // (2026-11-30, Anders: the relay did not start while someone was opening packs, because the host's game only
        // did its jobs with the lobby on screen). Starting the race takes everyone out of those into the race.
        bool inLobby = InLobby();
        bool show = inLobby && SceneManager.GetActiveScene().name == "Lobby" && !LobbyVisit.Active;
        if (inLobby && root == null) Build();
        if (root != null && root.activeSelf != show) root.SetActive(show);
        if (!inLobby) return;

        if (Time.unscaledTime >= nextTick)
        {
            nextTick = Time.unscaledTime + 0.5f;
            Tick();
        }
        if (show) Refresh();
    }

    // In the Monday relay's lobby, on screen or away on a visit (LobbyVisit)
    static bool InLobby()
    {
        Scene lobby = SceneManager.GetSceneByName("Lobby");
        return lobby.IsValid() && lobby.isLoaded && MondayRelay.Active;
    }

    void Tick()
    {
        NetworkPlayer local = NetworkPlayer.Local;
        if (local == null || local.Object == null || !local.Object.IsValid || local.Runner == null) return;
        ev = MondayRelay.ActiveEvent;
        if (!ev.IsValid) return;
        bool host = local.Runner.IsSharedModeMasterClient;

        // What the host has published (the host's own values are read from its player too)
        string seenChoices = "", seenExtra = "";
        int seenState = 0, seenPick = 0;
        players = 0;
        for (int i = 0; i < votes.Length; i++) votes[i] = 0;
        foreach (NetworkPlayer player in FindObjectsByType<NetworkPlayer>(FindObjectsSortMode.None))
        {
            if (player == null || player.Object == null || !player.Object.IsValid) continue;
            players++;
            int vote = player.mondayVote;
            if (vote >= 1 && vote <= votes.Length) votes[vote - 1]++;
            if (player.mondayState > seenState)
            {
                seenState = player.mondayState;
                seenChoices = player.mondayChoices.ToString();
                seenExtra = player.mondayChoiceExtra.ToString();
                seenPick = player.mondayPick;
            }
        }
        MondayRelay.Remember(ev.Key, seenChoices, seenExtra, seenState, seenPick);
        MondayRelay.Recall(ev.Key, out choicesText, out extraText, out state, out pick);
        if (choicesText + "|" + extraText != lastDecoded)
        {
            lastDecoded = choicesText + "|" + extraText;
            choices = Decode(choicesText);
            DecodeExtra(extraText, choices);
        }

        if (host) HostTick(local);
        else if (local.mondayState != 0)
        {
            // Was the host before: the new host publishes now
            local.mondayState = 0;
            local.mondayChoices = "";
            local.mondayChoiceExtra = "";
            local.mondayPick = 0;
        }
    }

    string lastDecoded;

    // ---- What the host's game does on the clock ----

    static bool fetching;
    float nextFetch;                 // a fetch that found nothing is not repeated at once (it reads the whole cloud list)
    float chosenMissingSince = -1f;

    void HostTick(NetworkPlayer local)
    {
        DateTime now = MondayRelay.NowUtc;
        ReadyUIHandler ready = FindObjectOfType<ReadyUIHandler>();
        // Nobody was here in time: this week's relay is not run any more
        if (now >= ev.LateStartUtc && state < MondayRelay.StateStarted) return;

        // 1. Find three relays to vote on
        if (state < MondayRelay.StateVoting)
        {
            if (!fetching) FindCandidates();
            hostNote = "Looking for relays...";
        }
        // 2. Close the vote
        else if (state == MondayRelay.StateVoting && now >= ev.VoteClosesUtc)
        {
            if (choices.Count == 0)
            {
                hostNote = "No relay was found for this week.";
            }
            else
            {
                pick = CountVotes() + 1;
                state = MondayRelay.StateChosen;
            }
        }
        // 3. Set the relay that won, and start at 21:00
        if (state == MondayRelay.StateChosen && pick >= 1 && pick <= choices.Count)
        {
            CourseData course = ChosenCourse();
            if (course == null)
            {
                hostNote = "Getting the relay...";
                if (!fetching) FindCandidates();   // this game took over from a host who left: fetch the relays again
                // Not among them after a while (a relay only the old host had): one that can be got is run instead
                if (chosenMissingSince < 0f) chosenMissingSince = Time.unscaledTime;
                else if (Time.unscaledTime - chosenMissingSince > 20f)
                {
                    chosenMissingSince = -1f;
                    for (int i = 0; i < choices.Count; i++)
                        if (found.ContainsKey(choices[i].id)) { pick = i + 1; break; }
                }
            }
            else
            {
                chosenMissingSince = -1f;
                MapHandler mapHandler = FindObjectOfType<MapHandler>();
                if (mapHandler != null && (CourseLibrary.Current == null || CourseLibrary.Current.id != course.id)) mapHandler.Select(course);
                if (now >= ev.startUtc && ready != null) TryStart(ready, course, now);
            }
        }

        // Publish (only what changed: every change is sent to everyone)
        string text = choicesText ?? "";
        if (local.mondayChoices.ToString() != text) local.mondayChoices = text;
        string extra = extraText ?? "";
        if (local.mondayChoiceExtra.ToString() != extra) local.mondayChoiceExtra = extra;
        if (local.mondayState != state) local.mondayState = state;
        if (local.mondayPick != pick) local.mondayPick = pick;
        MondayRelay.Remember(ev.Key, text, extra, state, pick);
    }

    void TryStart(ReadyUIHandler ready, CourseData course, DateTime now)
    {
        // The host's own game needs the map too
        MapDefinition map = MapDefinition.FindExact(course.mapId);
        if (map == null || !MapPackages.GridExists(map.gridName))
        {
            hostNote = "Getting the map...";
            SharedMaps.RefreshForLobby();
            return;
        }
        // Everyone else gets a few minutes to get the map, then the relay starts without waiting any longer
        bool waitedLongEnough = (now - ev.startUtc).TotalSeconds >= MondayRelay.MapWaitSeconds;
        string problem = PrivateMaps.StartProblem(course);
        if (problem != null && !waitedLongEnough)
        {
            hostNote = problem;
            return;
        }
        string waiting = LobbySettingsUI.CourseStartProblem(ready.Runner);
        if (waiting != null && !waitedLongEnough)
        {
            hostNote = waiting;
            return;
        }
        if (ready.StartMondayRelay(course, waitedLongEnough))
        {
            state = MondayRelay.StateStarted;
            hostNote = "";
        }
    }

    // The winner (0-based): the most votes; a tie or no votes at all is settled by lot, the same on every computer
    int CountVotes()
    {
        int best = -1;
        List<int> tied = new List<int>();
        for (int i = 0; i < choices.Count; i++)
        {
            if (votes[i] > best)
            {
                best = votes[i];
                tied.Clear();
            }
            if (votes[i] == best) tied.Add(i);
        }
        if (tied.Count == 0) return 0;
        return tied[(int)(MondayRelay.Hash("tie|" + ev.Key) % (uint)tied.Count)];
    }

    CourseData ChosenCourse()
    {
        if (pick < 1 || pick > choices.Count) return null;
        string id = choices[pick - 1].id;
        if (found.TryGetValue(id, out CourseData course)) return course;
        // The host who left had set it already: every game in the lobby has it then, also a relay that was never published
        CourseData lobby = CourseLibrary.Current;
        return lobby != null && lobby.id == id ? lobby : null;
    }

    async void FindCandidates()
    {
        if (Time.unscaledTime < nextFetch) return;
        nextFetch = Time.unscaledTime + 10f;
        fetching = true;
        string key = ev.Key;
        try
        {
            List<CourseData> all = new List<CourseData>();
            try { all.AddRange(await CloudCourses.FetchCommunityAsync(true)); }
            catch (Exception e) { Debug.LogWarning("Monday relay: could not fetch the players' relays: " + e.Message); }
            // The relays of this computer's player too, published or not (the course goes to the others in the lobby anyway)
            try
            {
                foreach (CourseData course in CourseLibrary.Mine())
                    if (course != null && course.IsRelay() && !all.Exists(c => c != null && c.id == course.id)) all.Add(course);
            }
            catch (Exception e) { Debug.LogWarning("Monday relay: could not read my own relays: " + e.Message); }
            foreach (CourseData course in all) if (course != null && !string.IsNullOrEmpty(course.id)) found[course.id] = course;
            foreach (CourseData course in CourseLibrary.BuiltIn) if (course != null && !string.IsNullOrEmpty(course.id)) found[course.id] = course;

            if (this == null || ev.Key != key) return;
            // Only the first host finds the relays; a host who takes over keeps the ones already shown
            MondayRelay.Recall(key, out _, out _, out int seenState, out _);
            if (seenState >= MondayRelay.StateVoting) return;

            List<CourseData> picked = MondayRelay.PickCandidates(all, key, true);
            // Too few players' relays this week: built-in relays fill up the three
            if (picked.Count < MondayRelay.Candidates)
            {
                List<CourseData> builtIn = MondayRelay.PickCandidates(CourseLibrary.BuiltIn, key, true);
                foreach (CourseData course in builtIn)
                {
                    if (picked.Count >= MondayRelay.Candidates) break;
                    if (!picked.Exists(c => c.id == course.id)) picked.Add(course);
                }
            }
            // Still fewer than three (2026-11-29, Anders: always three to vote on): relays with shorter legs fill up
            if (picked.Count < MondayRelay.Candidates)
            {
                List<CourseData> everything = new List<CourseData>(all);
                everything.AddRange(CourseLibrary.BuiltIn);
                foreach (CourseData course in MondayRelay.PickCandidates(everything, key, false, MondayRelay.Candidates * 3))
                {
                    if (picked.Count >= MondayRelay.Candidates) break;
                    if (!picked.Exists(c => c.id == course.id)) picked.Add(course);
                }
            }
            if (picked.Count == 0)
            {
                hostNote = "No relay with " + MondayRelay.MinLegs + " legs or more was found.";
                return;
            }
            choicesText = Encode(picked);
            extraText = EncodeExtra(picked);
            lastDecoded = null;
            choices = Decode(choicesText);
            DecodeExtra(extraText, choices);
            state = MondayRelay.StateVoting;
            MondayRelay.Remember(key, choicesText, extraText, state, 0);
        }
        finally
        {
            fetching = false;
        }
    }

    // ---- The card ----

    GameObject root;
    TextMeshProUGUI title;
    TextMeshProUGUI clock;
    TextMeshProUGUI status;
    TextMeshProUGUI footer;
    readonly List<Button> rows = new List<Button>();
    readonly List<TextMeshProUGUI> rowTexts = new List<TextMeshProUGUI>();
    readonly List<TextMeshProUGUI> rowVotes = new List<TextMeshProUGUI>();
    readonly List<RawImage> rowPictures = new List<RawImage>();
    readonly List<string> rowPictureMaps = new List<string>();
    readonly List<float> rowPictureRetry = new List<float>();
    readonly List<TextMeshProUGUI> rowNoPicture = new List<TextMeshProUGUI>();

    void Build()
    {
        root = new GameObject("Monday relay card", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        root.transform.SetParent(transform, false);
        Canvas canvas = root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 4;   // above the lobby, under the chat (150), pop-ups and the Esc menu
        ScreenSettings.Fit(root.GetComponent<CanvasScaler>());

        Image card = CourseUI.CardPanel("Card", root.transform);
        CourseUI.Place(card.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0, -40), new Vector2(900, 780));

        TextMeshProUGUI caption = CourseUI.Text("Caption", card.transform, "EVERY MONDAY AT 21:00 (SWEDISH TIME)", 18, CourseUI.InkMuted, FontStyles.Bold, TextAlignmentOptions.Center);
        caption.characterSpacing = 6f;
        CourseUI.Place(caption.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0, -26), new Vector2(840, 30));

        title = CourseUI.Text("Title", card.transform, "", 40, CourseUI.Ink, FontStyles.Bold, TextAlignmentOptions.Center);
        CourseUI.Place(title.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0, -58), new Vector2(840, 54));

        clock = CourseUI.Text("Clock", card.transform, "", 30, CourseUI.Accent, FontStyles.Bold, TextAlignmentOptions.Center);
        CourseUI.Place(clock.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0, -116), new Vector2(840, 40));

        status = CourseUI.Text("Status", card.transform, "", 20, CourseUI.InkMuted, FontStyles.Normal, TextAlignmentOptions.Center);
        CourseUI.Place(status.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0, -160), new Vector2(840, 54));

        for (int i = 0; i < MondayRelay.Candidates; i++)
        {
            int index = i;
            Button row = CourseUI.Button("Relay " + (i + 1), card.transform, "", CourseUI.ButtonKind.Light, () => Vote(index + 1), 20);
            CourseUI.Place((RectTransform)row.transform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0, -228 - i * 150), new Vector2(840, 136));
            // The button's own label is replaced by a left-aligned block of text and the votes on the right
            TextMeshProUGUI own = row.GetComponentInChildren<TextMeshProUGUI>();
            if (own != null) own.gameObject.SetActive(false);
            // A piece of the map where the relay is (2026-11-29, Anders: to see if it is a nice map)
            Image frame = CourseUI.Panel("Map frame", row.transform, CourseUI.Hex("3F7D54", 0.35f), false);
            CourseUI.Place(frame.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(10, 0), new Vector2(180, 122));
            frame.raycastTarget = false;
            GameObject pictureObject = new GameObject("Map", typeof(RectTransform), typeof(CanvasRenderer), typeof(RawImage));
            pictureObject.transform.SetParent(frame.transform, false);
            RawImage picture = pictureObject.GetComponent<RawImage>();
            CourseUI.Stretch(picture.rectTransform, 2, 2, 2, 2);
            picture.raycastTarget = false;
            picture.enabled = false;
            TextMeshProUGUI noPicture = CourseUI.Text("No picture", frame.transform, "Map", 16, Color.white, FontStyles.Bold, TextAlignmentOptions.Center);
            CourseUI.Stretch(noPicture.rectTransform);
            rowPictures.Add(picture);
            rowPictureMaps.Add(null);
            rowPictureRetry.Add(0f);
            rowNoPicture.Add(noPicture);
            TextMeshProUGUI text = CourseUI.Text("Relay text", row.transform, "", 19, CourseUI.Ink, FontStyles.Normal, TextAlignmentOptions.MidlineLeft);
            CourseUI.Stretch(text.rectTransform, 208, 150, 6, 6);
            text.enableWordWrapping = true;
            TextMeshProUGUI voteText = CourseUI.Text("Votes", row.transform, "", 22, CourseUI.Ink, FontStyles.Bold, TextAlignmentOptions.MidlineRight);
            CourseUI.Place(voteText.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-22, 0), new Vector2(130, 110));
            rows.Add(row);
            rowTexts.Add(text);
            rowVotes.Add(voteText);
        }

        footer = CourseUI.Text("Footer", card.transform, "", 18, CourseUI.InkMuted, FontStyles.Italic, TextAlignmentOptions.Center);
        CourseUI.Place(footer.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0, 22), new Vector2(840, 64));
    }

    void Vote(int which)
    {
        NetworkPlayer local = NetworkPlayer.Local;
        if (local == null || local.Object == null || !local.Object.HasStateAuthority) return;
        if (state != MondayRelay.StateVoting || which < 1 || which > choices.Count) return;
        local.mondayVote = local.mondayVote == which ? 0 : which;   // a second click takes the vote back
        nextTick = 0f;
    }

    void Refresh()
    {
        if (!ev.IsValid || title == null) return;
        DateTime now = MondayRelay.NowUtc;
        title.text = ev.FunName;
        NetworkPlayer local = NetworkPlayer.Local;
        int myVote = local != null && local.Object != null && local.Object.IsValid ? local.mondayVote : 0;

        // The clock line and what is going on
        string clockText;
        string statusText;
        if (state >= MondayRelay.StateStarted || now >= ev.LateStartUtc)
        {
            MondayRelay.Event next = MondayRelay.Next(now);
            clockText = "This week's relay is over";
            MondayRelay.MarkDoneOnce(ev);   // the main menu card says Completed from now on
            statusText = "Next: " + MondayRelay.SwedishTime(next.startUtc).ToString("dddd d MMMM", System.Globalization.CultureInfo.InvariantCulture)
                + " at 21:00. Leave the lobby from the top left.";
        }
        else if (now < ev.startUtc)
        {
            clockText = "Starts in " + MondayRelay.Countdown(ev.startUtc - now);
            if (state == MondayRelay.StateVoting)
            {
                statusText = choices.Count == 1
                    ? "Only one relay could be found this week. It starts by itself at 21:00."
                    : "Vote for the relay you want to run. The votes are counted at 21:00, when the relay starts.";
            }
            else if (state == MondayRelay.StateChosen && pick >= 1 && pick <= choices.Count)
            {
                statusText = "<b>" + choices[pick - 1].name + "</b> won the vote! Get ready to pick your runners.";
            }
            else statusText = hostNote.Length > 0 ? hostNote : "Looking for this week's relays...";
        }
        else
        {
            clockText = "Starting now...";
            statusText = hostNote.Length > 0 && CompetitionFlow.LocalIsHost() ? hostNote : "Waiting for everyone to be ready.";
        }
        clock.text = clockText;
        status.text = statusText;

        // The relays
        for (int i = 0; i < rows.Count; i++)
        {
            bool has = i < choices.Count;
            if (rows[i].gameObject.activeSelf != has) rows[i].gameObject.SetActive(has);
            if (!has) continue;
            Choice c = choices[i];
            bool won = state >= MondayRelay.StateChosen && pick == i + 1;
            bool lost = state >= MondayRelay.StateChosen && pick != i + 1;
            List<LegSex> classes = MondayRelay.LegClasses(ev.Key, c.id, c.Legs);
            List<string> legs = new List<string>();
            for (int leg = 0; leg < c.Legs; leg++)
                legs.Add("<b>" + RunnerRules.SexName(classes[leg]) + "</b> " + c.legKm[leg].ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " km");
            string kind = c.sprint ? "<color=#E8742A>Sprint</color>" : "<color=#3F7D54>Forest</color>";
            string by = c.author.Length > 0 ? "  ·  by " + c.author : "";
            string map = c.map.Length > 0 ? "  ·  " + c.map : "";
            string tv = c.tvControls > 0 ? "  ·  <color=#E8742A>" + c.tvControls + (c.tvControls == 1 ? " TV control" : " TV controls") + "</color>" : "  ·  no TV controls";
            rowTexts[i].text = "<size=125%><b>" + c.name + "</b></size>\n<size=90%>" + c.Legs + " legs  ·  " + kind + map + tv + by + "</size>\n<size=90%>" + string.Join("   ", legs) + "</size>";
            ShowPicture(i, c);
            int count = votes[i];
            rowVotes[i].text = (won ? "<color=#E8742A>WINNER</color>\n" : myVote == i + 1 ? "<size=80%>Your vote</size>\n" : "")
                + count + (count == 1 ? " vote" : " votes");
            CourseUI.ButtonKind kindOfRow = won ? CourseUI.ButtonKind.Primary : myVote == i + 1 ? CourseUI.ButtonKind.Secondary : CourseUI.ButtonKind.Light;
            Image image = rows[i].GetComponent<Image>();
            Color back = kindOfRow == CourseUI.ButtonKind.Primary ? CourseUI.Hex("E8742A", 0.22f) : kindOfRow == CourseUI.ButtonKind.Secondary ? CourseUI.Hex("3F7D54", 0.20f) : CourseUI.Soft;
            if (lost) back.a *= 0.45f;
            image.color = back;
            rows[i].interactable = state == MondayRelay.StateVoting && now < ev.VoteClosesUtc;
        }

        footer.text = players + (players == 1 ? " player" : " players") + " in the lobby.  Your runners: every leg has a class (D18, H20 ...) that only runners of that class may run. Missing one? You get one on loan.";
    }

    // The map's small picture, cut to the part the relay uses (the host worked out the part: EncodeExtra). Loaded once
    // per relay; a map this computer doesn't have yet shows no picture until it has it.
    void ShowPicture(int i, Choice c)
    {
        string want = c.mapId + "|" + c.background + "|" + c.area;
        if (rowPictureMaps[i] == want || Time.unscaledTime < rowPictureRetry[i]) return;
        RawImage picture = rowPictures[i];
        MapDefinition map = string.IsNullOrEmpty(c.mapId) ? null : MapDefinition.FindExact(c.mapId);
        Texture2D texture = null;
        if (map != null)
        {
            try { texture = MapPackages.LoadThumbnail(map.GetBackground(c.background)); }
            catch (Exception e) { Debug.LogWarning("Monday relay: no map picture for " + c.mapId + ": " + e.Message); }
        }
        if (texture == null)
        {
            picture.enabled = false;
            rowNoPicture[i].gameObject.SetActive(true);
            rowPictureRetry[i] = Time.unscaledTime + 5f;   // a shared map may arrive in a moment
            return;
        }
        rowPictureMaps[i] = want;
        picture.texture = texture;
        picture.uvRect = c.area;
        picture.enabled = true;
        rowNoPicture[i].gameObject.SetActive(false);
    }

    // The bar at the top of the lobby says the same. After LobbySettingsUI.Update has written it, so it doesn't flicker.
    void LateUpdate()
    {
        if (root == null || !root.activeSelf || !ev.IsValid) return;
        LobbySettingsUI settings = FindObjectOfType<LobbySettingsUI>();
        if (settings != null)
        {
            if (settings.modeText != null) settings.modeText.text = "Your runners";
            if (settings.imposterText != null) settings.imposterText.text = MondayRelay.Name;
            if (settings.mapText != null && state < MondayRelay.StateChosen) settings.mapText.text = "Vote below";
        }
    }
}
