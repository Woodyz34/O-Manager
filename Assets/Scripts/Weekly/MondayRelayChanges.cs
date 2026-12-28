using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// Lobby changes in the Monday relay (2026-11-29, Anders): the relay has no host to change the lobby settings (race
// speed on the map, TV speed and shots, HostSettings), so anyone can suggest a change and the lobby votes on it.
//
// "Lobby changes" in the bottom right corner (in the lobby and during the race, and Settings > Lobby in the Esc menu)
// opens the settings window; whoever changes something there and presses "Suggest" puts it to the vote. Everyone gets
// a card with Yes and No; the one who suggested it has voted yes already. After 30 seconds, or when everyone has
// answered, the change is made if MORE than half of those who answered said yes (a tie keeps things as they are, so
// two players can't flip a setting back and forth). Those who don't answer don't count.
//
// The suggestion is published on the suggester's player (NetworkPlayer.changeSuggest, changeSuggestId), the answers
// on every player (changeAnswer = +key for yes, -key for no). The game of the host without a face (Photon's master
// client) counts them, keeps the settings that were agreed and publishes them like a host's settings
// (NetworkPlayer.hostOptions, HostSettings.Current); the outcome is in its changeResult so everyone sees it.
public class MondayRelayChanges : MonoBehaviour
{
    public const float VoteSeconds = 30f;

    static MondayRelayChanges instance;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Create()
    {
        if (instance != null) return;
        GameObject go = new GameObject("Monday relay changes");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<MondayRelayChanges>();
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        instance = null;
        agreed = null;
        agreedKey = null;
        decided.Clear();
        firstSeen.Clear();
        nextSuggestId = 0;
    }

    // ---- The settings the lobby has agreed on ----

    static HostSettings.Values? agreed;
    static string agreedKey;

    // The agreed settings of this week's relay (the normal ones until a change has been voted through)
    public static HostSettings.Values Agreed
    {
        get
        {
            string key = MondayRelay.ActiveEvent.Key;
            if (agreedKey != key)
            {
                agreedKey = key;
                agreed = null;
                decided.Clear();
                firstSeen.Clear();
            }
            return agreed ?? HostSettings.Defaults;
        }
    }

    // What the host's game published (HostSettings.Current reads it): kept, so whoever takes over as host goes on with it
    public static void Seen(HostSettings.Values values)
    {
        _ = Agreed;   // the right week
        agreed = values;
    }

    // ---- Suggestions ----

    // Decided suggestions (by key), on every computer, so a new host never counts one again
    static readonly HashSet<int> decided = new HashSet<int>();
    // When this game first saw a suggestion (Time.unscaledTime)
    static readonly Dictionary<int, float> firstSeen = new Dictionary<int, float>();
    static int nextSuggestId;

    static int KeyOf(NetworkPlayer player)
    {
        if (player == null || player.Object == null || !player.Object.IsValid) return 0;
        int id = player.changeSuggestId;
        if (id <= 0 || player.changeSuggest.ToString().Length == 0) return 0;
        return Mathf.Max(1, player.Object.StateAuthority.PlayerId) * 1000 + id % 1000;
    }

    // The suggestion being voted on now: the oldest one not decided yet (the same on every computer)
    static NetworkPlayer OpenSuggestion(out int key)
    {
        NetworkPlayer best = null;
        key = 0;
        foreach (NetworkPlayer player in NetworkPlayer.All())
        {
            int k = KeyOf(player);
            if (k == 0 || decided.Contains(k)) continue;
            if (!firstSeen.ContainsKey(k)) firstSeen[k] = Time.unscaledTime;
            if (best == null || firstSeen[k] < firstSeen[key] || (firstSeen[k] == firstSeen[key] && k < key))
            {
                best = player;
                key = k;
            }
        }
        return best;
    }

    public static bool VoteGoingOn => OpenSuggestion(out _) != null;

    // "Suggest" in the settings window. Returns why it can't be suggested, or null when it was.
    public static string Suggest(HostSettings.Values values)
    {
        NetworkPlayer local = NetworkPlayer.Local;
        if (local == null || local.Object == null || !local.Object.HasStateAuthority) return "You are not in the lobby.";
        if (HostSettings.Encode(values) == HostSettings.Encode(HostSettings.Current)) return "Change something first.";
        if (VoteGoingOn) return "Wait until the vote on the last change is over.";
        nextSuggestId = Mathf.Max(nextSuggestId, local.changeSuggestId) + 1;
        if (nextSuggestId % 1000 == 0) nextSuggestId++;
        local.changeSuggest = HostSettings.Encode(values);
        local.changeSuggestId = nextSuggestId;
        // The one who suggests it votes yes
        local.changeAnswer = Mathf.Max(1, local.Object.StateAuthority.PlayerId) * 1000 + nextSuggestId % 1000;
        if (instance != null) instance.nextTick = 0f;
        return null;
    }

    static void Answer(int key, bool yes)
    {
        NetworkPlayer local = NetworkPlayer.Local;
        if (local == null || local.Object == null || !local.Object.HasStateAuthority || key == 0) return;
        local.changeAnswer = yes ? key : -key;
        if (instance != null) instance.nextTick = 0f;
    }

    static void Count(int key, out int yes, out int no, out int players)
    {
        yes = no = players = 0;
        foreach (NetworkPlayer player in NetworkPlayer.All())
        {
            if (player == null || player.Object == null || !player.Object.IsValid) continue;
            players++;
            if (player.changeAnswer == key) yes++;
            else if (player.changeAnswer == -key) no++;
        }
    }

    // ---- Every half second ----

    float nextTick;
    int shownKey;
    string resultText;
    float resultUntil;
    readonly HashSet<int> resultsSeen = new HashSet<int>();

    void Update()
    {
        bool active = ShouldShow();
        if (active && root == null) Build();
        if (root != null && root.activeSelf != active) root.SetActive(active);
        if (!active) return;
        if (Time.unscaledTime >= nextTick)
        {
            nextTick = Time.unscaledTime + 0.25f;
            Tick();
        }
    }

    static bool ShouldShow()
    {
        if (!MondayRelay.Active || LobbyVisit.Active) return false;
        string scene = SceneManager.GetActiveScene().name;
        return scene == "Lobby" || scene == CourseScenes.Competition;
    }

    void Tick()
    {
        NetworkPlayer local = NetworkPlayer.Local;
        if (local == null || local.Object == null || !local.Object.IsValid || local.Runner == null) return;
        _ = Agreed;

        // The outcomes the host has published
        foreach (NetworkPlayer player in NetworkPlayer.All())
        {
            if (player == null || player.Object == null || !player.Object.IsValid) continue;
            int result = player.changeResult;
            if (result == 0) continue;
            int key = Mathf.Abs(result);
            decided.Add(key);
            if (!resultsSeen.Add(key)) continue;
            int votes = player.changeResultVotes;
            string count = (votes / 1000) + " yes, " + (votes % 1000) + " no";
            resultText = result > 0 ? "<color=#3F7D54><b>The change was made</b></color> (" + count + ")" : "<color=#C0392B><b>No change</b></color> (" + count + ")";
            resultUntil = Time.unscaledTime + 5f;
        }
        // My own suggestion is decided: take it down
        if (local.changeSuggest.ToString().Length > 0 && decided.Contains(KeyOf(local)))
        {
            local.changeSuggest = "";
        }

        NetworkPlayer open = OpenSuggestion(out int openKey);
        if (local.Runner.IsSharedModeMasterClient) HostTick(local, open, openKey);
        ShowVote(local, open, openKey);
        // Hidden only while the statistics between the legs are up (their Continue corner); the component itself is
        // always there in a relay, so ask whether its screen is open
        bool stats = FindObjectOfType<RelayStatsUI>() is RelayStatsUI ui && ui.IsOpen;
        if (suggestButton != null && suggestButton.gameObject.activeSelf == stats) suggestButton.gameObject.SetActive(!stats);
    }

    // The host's game: count the votes, make the change, publish the outcome
    void HostTick(NetworkPlayer local, NetworkPlayer open, int key)
    {
        if (open == null) return;
        Count(key, out int yes, out int no, out int players);
        bool timeUp = Time.unscaledTime - firstSeen[key] >= VoteSeconds;
        if (!timeUp && yes + no < players) return;
        bool passed = yes > no;   // more than half of those who answered
        if (passed)
        {
            agreed = HostSettings.Decode(open.changeSuggest.ToString());
            agreedKey = MondayRelay.ActiveEvent.Key;
        }
        decided.Add(key);
        local.changeResult = passed ? key : -key;
        local.changeResultVotes = Mathf.Min(yes, 999) * 1000 + Mathf.Min(no, 999);
    }

    // ---- The button and the vote card ----

    GameObject root;
    Button suggestButton;
    GameObject voteCard;
    TextMeshProUGUI voteText;
    TextMeshProUGUI voteCountText;
    Button yesButton;
    Button noButton;

    void Build()
    {
        root = new GameObject("Lobby changes", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        root.transform.SetParent(transform, false);
        Canvas canvas = root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 140;   // above the lobby and the race's HUD, under the chat (150), pop-ups and the Esc menu
        ScreenSettings.Fit(root.GetComponent<CanvasScaler>());

        suggestButton = CourseUI.Button("Lobby changes", root.transform, "Lobby changes", CourseUI.ButtonKind.Light, OpenWindow, 24);
        CourseUI.Place((RectTransform)suggestButton.transform, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-32, 28), new Vector2(260, 60));
        HoverTip.Add(suggestButton, "Suggest a change to the race speed or the TV controls. Everyone votes on it; more than half of those who answer must say yes.");

        Image card = CourseUI.CardPanel("Vote", root.transform);
        voteCard = card.gameObject;
        CourseUI.Place(card.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-32, -60), new Vector2(460, 300));
        card.gameObject.AddComponent<ClickCatcher>();

        voteText = CourseUI.Text("Text", card.transform, "", 21, CourseUI.Ink, FontStyles.Normal, TextAlignmentOptions.TopLeft);
        voteText.enableWordWrapping = true;
        voteText.richText = true;
        CourseUI.Place(voteText.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0, -18), new Vector2(412, 170));

        voteCountText = CourseUI.Text("Count", card.transform, "", 19, CourseUI.InkMuted, FontStyles.Bold, TextAlignmentOptions.Center);
        CourseUI.Place(voteCountText.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0, 84), new Vector2(412, 28));

        yesButton = CourseUI.Button("Yes", card.transform, "Yes", CourseUI.ButtonKind.Secondary, () => Answer(shownKey, true), 24);
        CourseUI.Place((RectTransform)yesButton.transform, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(24, 20), new Vector2(196, 56));
        noButton = CourseUI.Button("No", card.transform, "No", CourseUI.ButtonKind.Light, () => Answer(shownKey, false), 24);
        CourseUI.Place((RectTransform)noButton.transform, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-24, 20), new Vector2(196, 56));
        voteCard.SetActive(false);
    }

    void OpenWindow()
    {
        SettingsWindow.Open(SettingsWindow.Page.Lobby);
    }

    void ShowVote(NetworkPlayer local, NetworkPlayer open, int key)
    {
        if (voteCard == null) return;
        bool showResult = open == null && resultText != null && Time.unscaledTime < resultUntil;
        bool show = open != null || showResult;
        if (voteCard.activeSelf != show) voteCard.SetActive(show);
        if (!show) return;

        if (open == null)
        {
            voteText.text = "<size=115%><b>Lobby change</b></size>\n\n" + resultText;
            voteCountText.text = "";
            if (yesButton.gameObject.activeSelf) yesButton.gameObject.SetActive(false);
            if (noButton.gameObject.activeSelf) noButton.gameObject.SetActive(false);
            return;
        }

        shownKey = key;
        string who = open == local ? "You" : open.nickName.ToString();
        if (string.IsNullOrWhiteSpace(who)) who = "A player";
        HostSettings.Values suggested = HostSettings.Decode(open.changeSuggest.ToString());
        voteText.text = "<size=115%><b>" + who + (open == local ? " suggest" : " suggests") + " a lobby change</b></size>\n<size=95%>"
            + Describe(HostSettings.Current, suggested) + "</size>";
        Count(key, out int yes, out int no, out _);
        int left = Mathf.Max(0, Mathf.CeilToInt(VoteSeconds - (Time.unscaledTime - firstSeen[key])));
        int mine = local.changeAnswer == key ? 1 : local.changeAnswer == -key ? -1 : 0;
        voteCountText.text = yes + " yes  ·  " + no + " no  ·  " + left + " s left" + (mine != 0 ? "  ·  you said " + (mine > 0 ? "yes" : "no") : "");
        if (!yesButton.gameObject.activeSelf) yesButton.gameObject.SetActive(true);
        if (!noButton.gameObject.activeSelf) noButton.gameObject.SetActive(true);
        CourseUI.SetButtonColor(yesButton, mine > 0 ? CourseUI.ButtonKind.Secondary : CourseUI.ButtonKind.Light);
        CourseUI.SetButtonColor(noButton, mine < 0 ? CourseUI.ButtonKind.Danger : CourseUI.ButtonKind.Light);
    }

    // "Race speed on the map: 1.0x -> 1.5x", one line per setting that changes
    public static string Describe(HostSettings.Values from, HostSettings.Values to)
    {
        StringBuilder text = new StringBuilder();
        void Line(string name, string a, string b)
        {
            if (a == b) return;
            if (text.Length > 0) text.Append('\n');
            text.Append(name).Append(":  ").Append(a).Append("  →  <b>").Append(b).Append("</b>");
        }
        Line("Race speed on the map", Times(from.raceSpeedTenths), Times(to.raceSpeedTenths));
        Line("Running speed on TV", Times(from.tvSpeedTenths), Times(to.tvSpeedTenths));
        Line("Length of every TV shot", from.tvShotPercent + " %", to.tvShotPercent + " %");
        Line("Runners shown at every TV control", Shown(from.tvControlShown), Shown(to.tvControlShown));
        Line("Start of every leg on TV", OnOff(from.tvStartEveryLeg), OnOff(to.tvStartEveryLeg));
        Line("Runners shown at the start", Shown(from.tvStartShown), Shown(to.tvStartShown));
        Line("Finish of every leg on TV", OnOff(from.tvFinishEveryLeg), OnOff(to.tvFinishEveryLeg));
        Line("Runners shown at the finish", Shown(from.tvFinishShown), Shown(to.tvFinishShown));
        return text.Length > 0 ? text.ToString() : "Nothing that differs from now.";
    }

    static string Times(int tenths) => (tenths / 10f).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "x";
    static string Shown(int n) => n == 0 ? "All" : "Top " + n;
    static string OnOff(bool on) => on ? "On" : "Off";
}
