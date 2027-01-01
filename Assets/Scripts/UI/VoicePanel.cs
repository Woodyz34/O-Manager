using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// The voice chat window (VoiceChat.cs, 2027-01-01): the Mic button, everyone in the voice chat with a dot while they talk
// and a Mute button each, and a way to the voice settings. Opened with the Voice button in the lobby's "While you wait"
// card and in the chat window's head (so it can be reached in a race too). Also the small "talking now" list
// (VoiceTalkers) that shows who speaks while this window is closed.
public class VoicePanel : MonoBehaviour
{
    static VoicePanel open;

    public static bool IsOpen => open != null;

    public static void Open()
    {
        if (open != null) return;
        open = new GameObject("Voice chat window").AddComponent<VoicePanel>();
        open.Build();
    }

    // Escape (EscMenu): closes this window instead of opening the menu
    public static bool CloseOnEscape()
    {
        if (open == null) return false;
        open.Close();
        return true;
    }

    public static void Toggle()
    {
        if (open != null) open.Close();
        else Open();
    }

    Button micButton;
    TextMeshProUGUI micText, status, keyText;
    RectTransform list;
    readonly List<Row> rows = new List<Row>();
    string shown = "";
    float nextLook;

    class Row
    {
        public string playerId;
        public Image dot;
        public Button mute;
    }

    void Build()
    {
        Canvas canvas = gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 215;   // a pop-up: the 3D runner lets the mouse go (RunSession.MenuOpen)
        ScreenSettings.Fit(gameObject.AddComponent<CanvasScaler>());
        gameObject.AddComponent<GraphicRaycaster>();

        Image dim = CourseUI.Panel("Dim", transform, new Color(0f, 0f, 0f, 0.35f), false);
        CourseUI.Stretch(dim.rectTransform);
        dim.raycastTarget = true;

        Image card = CourseUI.CardPanel("Card", transform);
        CourseUI.Place(card.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(620, 700));
        card.gameObject.AddComponent<ClickCatcher>();
        OutsideClick.Add(dim.transform, card.rectTransform, Close);

        TextMeshProUGUI title = CourseUI.Text("Title", card.transform, "Voice chat", 38, CourseUI.Ink, FontStyles.Bold);
        CourseUI.Place(title.rectTransform, new Vector2(0, 1), new Vector2(0, 1), new Vector2(32, -22), new Vector2(400, 50));
        Button close = CourseUI.Button("Close", card.transform, "X", CourseUI.ButtonKind.Light, Close, 22);
        CourseUI.Place((RectTransform)close.transform, new Vector2(1, 1), new Vector2(1, 1), new Vector2(-18, -18), new Vector2(48, 48));

        status = CourseUI.Text("Status", card.transform, "", 20, CourseUI.InkMuted, FontStyles.Normal, TextAlignmentOptions.TopLeft);
        status.textWrappingMode = TextWrappingModes.Normal;
        CourseUI.Place(status.rectTransform, new Vector2(0, 1), new Vector2(0, 1), new Vector2(32, -74), new Vector2(556, 56));

        // The big Mic button: off from the start in every lobby
        micButton = CourseUI.Button("Mic", card.transform, "Microphone: off", CourseUI.ButtonKind.Light, VoiceChat.ToggleMic, 26);
        CourseUI.Place((RectTransform)micButton.transform, new Vector2(0, 1), new Vector2(0, 1), new Vector2(32, -136), new Vector2(556, 70));
        micText = micButton.GetComponentInChildren<TextMeshProUGUI>();
        HoverTip.Add(micButton, "On: everyone in the game hears you. Off: nobody does, unless you hold the talk key.");
        keyText = CourseUI.Text("Key", card.transform, "", 19, CourseUI.InkMuted, FontStyles.Normal, TextAlignmentOptions.TopLeft);
        CourseUI.Place(keyText.rectTransform, new Vector2(0, 1), new Vector2(0, 1), new Vector2(32, -214), new Vector2(556, 30));

        TextMeshProUGUI head = CourseUI.Text("People", card.transform, "In the voice chat", 24, CourseUI.Ink, FontStyles.Bold);
        CourseUI.Place(head.rectTransform, new Vector2(0, 1), new Vector2(0, 1), new Vector2(32, -256), new Vector2(556, 34));

        list = CourseUI.ScrollList("List", card.transform, out ScrollRect scroll);
        CourseUI.Stretch((RectTransform)scroll.transform, 24, 24, 296, 100);
        FastScroll.Add(scroll)?.OnLightCard();
        CourseUI.Column(list.gameObject, 8, new RectOffset(8, 8, 4, 4));

        Button settings = CourseUI.Button("Settings", card.transform, "Voice settings", CourseUI.ButtonKind.Secondary, OpenSettings, 22);
        CourseUI.Place((RectTransform)settings.transform, new Vector2(0, 0), new Vector2(0, 0), new Vector2(32, 26), new Vector2(260, 56));
        HoverTip.Add(settings, "Turn voice chat off, and how loud the others and your microphone are. Under Settings > Sound.");
        TextMeshProUGUI note = CourseUI.Text("Note", card.transform, "Mute is only for you: the others still hear them.", 17, CourseUI.InkMuted,
            FontStyles.Normal, TextAlignmentOptions.MidlineLeft);
        note.textWrappingMode = TextWrappingModes.Normal;
        CourseUI.Place(note.rectTransform, new Vector2(0, 0), new Vector2(0, 0), new Vector2(310, 26), new Vector2(280, 56));

        VoiceChat.Changed += Refresh;
        KeyBinds.Changed += Refresh;
        Refresh();
    }

    void OnDestroy()
    {
        VoiceChat.Changed -= Refresh;
        KeyBinds.Changed -= Refresh;
        if (open == this) open = null;
    }

    void Close()
    {
        if (open == this) open = null;
        Destroy(gameObject);
    }

    void OpenSettings()
    {
        Close();
        SettingsWindow.Open(SettingsWindow.Page.Sound);
    }

    void Update()
    {
        // Closed with the game: out of the multiplayer game (back on the main menu)
        if (NetworkPlayer.Local == null) { Close(); return; }
        if (Time.unscaledTime < nextLook) return;
        nextLook = Time.unscaledTime + 0.15f;
        Refresh();
    }

    void Refresh()
    {
        if (micButton == null) return;
        bool ready = VivoxReady();
        micButton.interactable = ready;
        CourseUI.SetButtonColor(micButton, VoiceChat.MicOn ? CourseUI.ButtonKind.Danger : CourseUI.ButtonKind.Light);
        micText.text = VoiceChat.MicOn ? "Microphone: ON  (click to turn off)" : "Microphone: off  (click to turn on)";
        keyText.text = "Or hold " + KeyBinds.Text(KeyBinds.Act.Talk) + " to talk while it is off." + (VoiceChat.Sending ? "   <color=#C0392B><b>You are heard now</b></color>" : "");
        keyText.richText = true;
        status.text = StatusText();

        List<VoiceChat.Person> people = VoiceChat.People();
        var key = new StringBuilder();
        foreach (VoiceChat.Person p in people) key.Append(p.playerId).Append(p.muted ? '1' : '0').Append(';');
        if (key.ToString() != shown)
        {
            shown = key.ToString();
            Rebuild(people);
        }
        for (int i = 0; i < rows.Count && i < people.Count; i++)
        {
            Color on = people[i].muted ? CourseUI.InkMuted : CourseUI.Forest;
            rows[i].dot.color = people[i].speaking ? on : new Color(0f, 0f, 0f, 0.12f);
        }
    }

    static bool VivoxReady() => VoiceChat.Now == VoiceChat.State.Connected;

    static string StatusText()
    {
        if (!VoiceChat.Enabled) return "Voice chat is turned off on this computer. Turn it on under Voice settings.";
        switch (VoiceChat.Now)
        {
            case VoiceChat.State.Connecting: return "Connecting to the voice chat...";
            case VoiceChat.State.Connected: return "Everyone in this game is in the same voice chat. Your microphone starts off in every new lobby.";
            case VoiceChat.State.Failed: return VoiceChat.Problem;
            default: return "Voice chat starts when you are in a multiplayer lobby.";
        }
    }

    void Rebuild(List<VoiceChat.Person> people)
    {
        foreach (Transform child in list) Destroy(child.gameObject);
        rows.Clear();
        if (people.Count == 0)
        {
            TextMeshProUGUI none = CourseUI.Text("None", list, VivoxReady() ? "Nobody yet." : "", 20, CourseUI.InkMuted, FontStyles.Italic);
            CourseUI.Size(none, 40);
            return;
        }
        foreach (VoiceChat.Person p in people)
        {
            Image tile = CourseUI.Panel("Person", list, CourseUI.Soft);
            CourseUI.Size(tile, 58);
            HorizontalLayoutGroup row = CourseUI.Row(tile.gameObject, 14, new RectOffset(16, 10, 6, 6));
            row.childAlignment = TextAnchor.MiddleLeft;
            row.childForceExpandWidth = false;
            row.childControlWidth = true;

            Image dot = CourseUI.Panel("Talking", tile.transform, new Color(0f, 0f, 0f, 0.12f));
            CourseUI.Size(dot, 22, 22);
            dot.raycastTarget = false;
            string name = p.me ? p.name + " (you)" : p.name;
            TextMeshProUGUI label = CourseUI.Text("Name", tile.transform, name, 22, p.muted ? CourseUI.InkMuted : CourseUI.Ink,
                p.me ? FontStyles.Bold : FontStyles.Normal, TextAlignmentOptions.MidlineLeft);
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.overflowMode = TextOverflowModes.Ellipsis;
            CourseUI.Size(label, 46, 300, 1);

            var r = new Row { playerId = p.playerId, dot = dot };
            if (!p.me)
            {
                string id = p.playerId;
                bool muted = p.muted;
                r.mute = CourseUI.Button("Mute", tile.transform, muted ? "Unmute" : "Mute",
                    muted ? CourseUI.ButtonKind.Secondary : CourseUI.ButtonKind.Light, () => VoiceChat.SetMuted(id, !muted), 20);
                CourseUI.Size(r.mute, 46, 130);
                HoverTip.Add(r.mute, muted ? "Hear this player again." : "You stop hearing this player. Only for you, and it is kept for the next game.");
            }
            rows.Add(r);
        }
    }
}

// Who talks right now, in a small card at the left edge, while the voice chat window is closed.
// No buttons, so it never takes a click.
public class VoiceTalkers : MonoBehaviour
{
    static VoiceTalkers instance;
    GameObject root, card;
    TextMeshProUGUI text;
    RectTransform cardRect;
    float nextLook;
    string shown = "";

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Create()
    {
        if (instance != null) return;
        GameObject go = new GameObject("Voice talkers");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<VoiceTalkers>();
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => instance = null;

    void Build()
    {
        root = new GameObject("Voice talkers canvas", typeof(Canvas), typeof(CanvasScaler));
        root.transform.SetParent(transform, false);
        Canvas canvas = root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 149;   // just under the chat
        ScreenSettings.Fit(root.GetComponent<CanvasScaler>());
        Image c = CourseUI.CardPanel("Talking now", root.transform);
        c.raycastTarget = false;
        card = c.gameObject;
        cardRect = c.rectTransform;
        // Left edge, a bit above the middle: clear of the chat (bottom left) and the race's leaderboard and clock
        CourseUI.Place(cardRect, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(12f, 120f), new Vector2(240f, 50f));
        text = CourseUI.Text("Names", card.transform, "", 20, CourseUI.Ink, FontStyles.Normal, TextAlignmentOptions.TopLeft);
        text.richText = true;
        text.raycastTarget = false;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.overflowMode = TextOverflowModes.Ellipsis;
        CourseUI.Stretch(text.rectTransform, 14, 10, 10, 8);
        card.SetActive(false);
    }

    void Update()
    {
        if (Time.unscaledTime < nextLook) return;
        nextLook = Time.unscaledTime + 0.12f;
        var sb = new StringBuilder();
        int count = 0;
        if (VoiceChat.Now == VoiceChat.State.Connected && !VoicePanel.IsOpen && !SceneLoader.Showing && !EscMenu.IsOpen)
        {
            foreach (VoiceChat.Person p in VoiceChat.People())
            {
                if (!p.speaking || count >= 5) continue;
                sb.Append('\n').Append(p.me ? "You" : p.name);
                count++;
            }
        }
        string now = count > 0 ? "<color=#3F7D54><b>Talking</b></color>" + sb : "";
        if (now == shown) return;
        shown = now;
        if (root == null)
        {
            if (count == 0) return;
            Build();
        }
        card.SetActive(count > 0);
        if (count == 0) return;
        text.text = now;
        cardRect.sizeDelta = new Vector2(240f, 46f + 26f * count);
    }
}

// A Voice button (the lobby's card, the chat's head): red with "Mic on" while the mic is on, "Talking" while the talk key is held
public class VoiceButton : MonoBehaviour
{
    Button button;
    TextMeshProUGUI label;
    string text;
    int state = -1;

    public static void Attach(Button button)
    {
        if (button == null) return;
        VoiceButton v = button.gameObject.AddComponent<VoiceButton>();
        v.button = button;
        v.label = button.GetComponentInChildren<TextMeshProUGUI>();
        v.text = v.label != null ? v.label.text : "Voice";
    }

    void Update()
    {
        int now = VoiceChat.MicOn ? 1 : VoiceChat.Sending ? 2 : 0;
        if (now == state) return;
        state = now;
        CourseUI.SetButtonColor(button, now > 0 ? CourseUI.ButtonKind.Danger : CourseUI.ButtonKind.Light);
        if (label != null) label.text = now == 1 ? "Mic on" : now == 2 ? "Talking" : text;
    }
}
