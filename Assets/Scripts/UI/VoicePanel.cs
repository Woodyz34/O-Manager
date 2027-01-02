using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// The voice chat window (VoiceChat.cs, 2027-01-01): the Mic button, the microphone to use, everyone in the voice chat in
// their own colour with a green ring while they talk (like Discord), a volume slider and a Mute button each, and a way to
// the voice settings. Opened with the Voice button in the lobby's "While you wait" card and in the chat window's head (so
// it can be reached in a race too). Also the small "Talking" card (VoiceTalkers) and the Voice buttons (VoiceButton).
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

    const float Wide = 660f;
    Button micButton, deviceButton;
    TextMeshProUGUI micText, status, keyText, deviceText, head;
    RectTransform list;
    readonly List<Row> rows = new List<Row>();
    string shown = "";
    float nextLook;

    class Row
    {
        public string playerId;
        public Image ring, circle;
        public TextMeshProUGUI under;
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
        CourseUI.Place(card.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(Wide, 800));
        card.gameObject.AddComponent<ClickCatcher>();
        OutsideClick.Add(dim.transform, card.rectTransform, Close);
        float inner = Wide - 64f;

        TextMeshProUGUI title = CourseUI.Text("Title", card.transform, "Voice chat", 38, CourseUI.Ink, FontStyles.Bold);
        CourseUI.Place(title.rectTransform, new Vector2(0, 1), new Vector2(0, 1), new Vector2(32, -22), new Vector2(400, 50));
        Button close = CourseUI.Button("Close", card.transform, "X", CourseUI.ButtonKind.Light, Close, 22);
        CourseUI.Place((RectTransform)close.transform, new Vector2(1, 1), new Vector2(1, 1), new Vector2(-18, -18), new Vector2(48, 48));

        status = CourseUI.Text("Status", card.transform, "", 19, CourseUI.InkMuted, FontStyles.Normal, TextAlignmentOptions.TopLeft);
        status.textWrappingMode = TextWrappingModes.Normal;
        CourseUI.Place(status.rectTransform, new Vector2(0, 1), new Vector2(0, 1), new Vector2(32, -74), new Vector2(inner, 52));

        // The big Mic button: off from the start in every lobby
        micButton = CourseUI.Button("Mic", card.transform, "Microphone: off", CourseUI.ButtonKind.Light, VoiceChat.ToggleMic, 26);
        CourseUI.Place((RectTransform)micButton.transform, new Vector2(0, 1), new Vector2(0, 1), new Vector2(32, -132), new Vector2(inner, 68));
        micText = micButton.GetComponentInChildren<TextMeshProUGUI>();
        HoverTip.Add(micButton, "On: everyone in the game hears you. Off: nobody does, unless you hold the talk key.");
        keyText = CourseUI.Text("Key", card.transform, "", 18, CourseUI.InkMuted, FontStyles.Normal, TextAlignmentOptions.MidlineLeft);
        keyText.richText = true;
        CourseUI.Place(keyText.rectTransform, new Vector2(0, 1), new Vector2(0, 1), new Vector2(34, -204), new Vector2(inner, 28));

        // Which microphone: the computer's own choice, or one picked here
        TextMeshProUGUI micLabel = CourseUI.Text("Microphone", card.transform, "Microphone", 20, CourseUI.Ink, FontStyles.Bold, TextAlignmentOptions.MidlineLeft);
        CourseUI.Place(micLabel.rectTransform, new Vector2(0, 1), new Vector2(0, 1), new Vector2(34, -244), new Vector2(150, 48));
        deviceButton = CourseUI.Button("Device", card.transform, "", CourseUI.ButtonKind.Light, () => PickMicrophone((RectTransform)deviceButton.transform), 19);
        CourseUI.Place((RectTransform)deviceButton.transform, new Vector2(0, 1), new Vector2(0, 1), new Vector2(180, -244), new Vector2(inner - 148, 48));
        deviceText = deviceButton.GetComponentInChildren<TextMeshProUGUI>();
        deviceText.textWrappingMode = TextWrappingModes.NoWrap;
        deviceText.richText = true;
        deviceText.overflowMode = TextOverflowModes.Ellipsis;
        CourseUI.Stretch(deviceText.rectTransform, 18, 18, 0, 0);
        HoverTip.Add(deviceButton, "The microphone the others hear you through. Automatic: the one the computer's sound settings use (Windows: Settings > Sound > Input).");

        head = CourseUI.Text("People", card.transform, "In the voice chat", 24, CourseUI.Ink, FontStyles.Bold);
        CourseUI.Place(head.rectTransform, new Vector2(0, 1), new Vector2(0, 1), new Vector2(32, -312), new Vector2(inner, 34));

        list = CourseUI.ScrollList("List", card.transform, out ScrollRect scroll);
        CourseUI.Stretch((RectTransform)scroll.transform, 24, 24, 352, 100);
        FastScroll.Add(scroll)?.OnLightCard();
        CourseUI.Column(list.gameObject, 8, new RectOffset(8, 8, 4, 4));

        Button settings = CourseUI.Button("Settings", card.transform, "Voice settings", CourseUI.ButtonKind.Secondary, OpenSettings, 22);
        CourseUI.Place((RectTransform)settings.transform, new Vector2(0, 0), new Vector2(0, 0), new Vector2(32, 26), new Vector2(240, 56));
        HoverTip.Add(settings, "Turn voice chat off, and how loud the others and your microphone are. Under Settings > Sound.");
        TextMeshProUGUI note = CourseUI.Text("Note", card.transform, "Mute and the sliders are only for you: the others still hear them as before.", 17,
            CourseUI.InkMuted, FontStyles.Normal, TextAlignmentOptions.MidlineLeft);
        note.textWrappingMode = TextWrappingModes.Normal;
        CourseUI.Place(note.rectTransform, new Vector2(0, 0), new Vector2(0, 0), new Vector2(292, 26), new Vector2(Wide - 292 - 32, 56));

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
        SettingsWindow.OpenVoice();
    }

    // A small list under the button (2027-01-01, Anders: the big pop-up was too large for this)
    public static void PickMicrophone(RectTransform below)
    {
        List<string> mics = VoiceChat.Microphones();
        var labels = new string[mics.Count];
        for (int i = 0; i < mics.Count; i++) labels[i] = VoiceChat.MicrophoneName(mics[i]);
        int chosen = Mathf.Max(0, mics.IndexOf(VoiceChat.Microphone));
        ChoiceDropdown.Open(below, labels, chosen, i => VoiceChat.SetMicrophone(mics[i]));
        // Over this window and the Settings window (they are pop-ups too)
        GameObject list = GameObject.Find("Dropdown");
        if (list != null && list.TryGetComponent(out Canvas c)) c.sortingOrder = 300;
    }

    void Update()
    {
        // Closed with the game: out of the multiplayer game (back on the main menu)
        if (NetworkPlayer.Local == null) { Close(); return; }
        if (Time.unscaledTime < nextLook) return;
        nextLook = Time.unscaledTime + 0.1f;
        Refresh();
    }

    void Refresh()
    {
        if (micButton == null) return;
        bool ready = VoiceChat.Now == VoiceChat.State.Connected;
        micButton.interactable = ready;
        CourseUI.SetButtonColor(micButton, VoiceChat.MicOn ? CourseUI.ButtonKind.Danger : CourseUI.ButtonKind.Light);
        micText.text = VoiceChat.MicOn ? "Microphone ON   (click to turn off)" : "Microphone off   (click to turn on)";
        string key = KeyBinds.Text(KeyBinds.Act.Talk);
        keyText.text = VoiceChat.Sending
            ? "<color=#C0392B><b>The others hear you now</b></color>" + (VoiceChat.MicOn ? "" : "  (holding " + key + ")")
            : VoiceChat.KeyHint();
        deviceText.text = VoiceChat.MicrophoneName(VoiceChat.Microphone) + "   <color=#5B7563><size=85%>(change)</size></color>";
        status.text = StatusText();

        List<VoiceChat.Person> people = VoiceChat.People();
        head.text = people.Count > 0 ? "In the voice chat  <color=#5B7563><size=80%>" + people.Count + "</size></color>" : "In the voice chat";
        head.richText = true;
        var sig = new StringBuilder();
        foreach (VoiceChat.Person p in people) sig.Append(p.playerId).Append(p.muted ? '1' : '0').Append(p.runner ? 'r' : ' ').Append(p.player).Append(';');
        if (sig.ToString() != shown)
        {
            shown = sig.ToString();
            Rebuild(people);
        }
        for (int i = 0; i < rows.Count && i < people.Count; i++)
        {
            VoiceChat.Person p = people[i];
            Row r = rows[i];
            r.ring.enabled = p.speaking;
            if (r.under != null) r.under.text = Under(p);
        }
    }

    static string Under(VoiceChat.Person p)
    {
        if (p.muted) return "<color=#C0392B>Muted</color>";
        if (p.speaking) return "<color=#23A55A>Talking</color>";
        if (p.runner) return "Out running, can't hear you";
        if (p.me) return VoiceChat.MicOn ? "You, mic on" : "You, mic off";
        return "";
    }

    static string StatusText()
    {
        if (!VoiceChat.Enabled) return "Voice chat is turned off on this computer. Turn it on under Voice settings.";
        switch (VoiceChat.Now)
        {
            case VoiceChat.State.Connecting: return "Connecting to the voice chat...";
            case VoiceChat.State.Connected when VoiceChat.Near: return "Proximity voice: you hear the runners within " + VoiceChat.NearReach + " m, louder the closer they are. Only they are in the list.";
            case VoiceChat.State.Connected when VoiceChat.Ghost: return "You talk with the others who watch. You also hear the runners near the one you follow, but they can't hear you.";
            case VoiceChat.State.Connected when ExtraModes.NearVoice(LobbySettingsUI.Modes): return "Everyone in this game is in the same voice chat. Out running in 3D you only hear those within " + VoiceChat.NearReach + " m.";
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
            TextMeshProUGUI none = CourseUI.Text("None", list, VoiceChat.Now == VoiceChat.State.Connected ? "Nobody yet." : "", 20, CourseUI.InkMuted, FontStyles.Italic);
            CourseUI.Size(none, 40);
            return;
        }
        foreach (VoiceChat.Person p in people)
        {
            Image tile = CourseUI.Panel("Person", list, CourseUI.Soft);
            CourseUI.Size(tile, 66);
            RectTransform t = tile.rectTransform;
            var r = new Row { playerId = p.playerId };

            // Their colour in a circle, with the green ring round it while they talk
            RectTransform face = CourseUI.Rect("Face", t);
            CourseUI.Place(face, new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(14, 0), new Vector2(44, 44));
            r.ring = VoiceLook.Disc("Talking", face, VoiceLook.Talk, -2f);
            VoiceLook.Disc("Edge", face, CourseUI.Hex("F6F0DC"), 4f);
            r.circle = VoiceLook.Disc("Colour", face, VoiceLook.ColourOf(p.player), 6f);
            if (p.muted) r.circle.color = Color.Lerp(r.circle.color, new Color(0.75f, 0.75f, 0.75f), 0.65f);
            r.ring.enabled = false;

            float right = p.me ? 14f : 14f + 128f + 12f + 150f + 12f;
            TextMeshProUGUI label = CourseUI.Text("Name", t, p.name, 22, p.muted ? CourseUI.InkMuted : CourseUI.Ink,
                FontStyles.Bold, TextAlignmentOptions.BottomLeft);
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.overflowMode = TextOverflowModes.Ellipsis;
            label.richText = false;
            CourseUI.Stretch(label.rectTransform, 74, right, 6, 30);
            r.under = CourseUI.Text("About", t, Under(p), 16, CourseUI.InkMuted, FontStyles.Normal, TextAlignmentOptions.TopLeft);
            r.under.richText = true;
            CourseUI.Stretch(r.under.rectTransform, 74, right, 38, 4);

            if (!p.me)
            {
                string id = p.playerId;
                bool muted = p.muted;
                // How loud you hear this one (only for you)
                Slider volume = CourseUI.SliderControl("Volume", t, 0f, 2f, VoiceChat.PlayerVolume(id), false, v => VoiceChat.SetPlayerVolume(id, v));
                CourseUI.Place((RectTransform)volume.transform, new Vector2(1, 0.5f), new Vector2(1, 0.5f), new Vector2(-(14 + 128 + 12), 0), new Vector2(150, 40));
                volume.interactable = !muted;
                HoverTip.Add(volume, "How loud you hear this player. Only for you, kept for the next game.");
                Button mute = CourseUI.Button("Mute", t, muted ? "Unmute" : "Mute",
                    muted ? CourseUI.ButtonKind.Danger : CourseUI.ButtonKind.Light, () => VoiceChat.SetMuted(id, !muted), 20);
                CourseUI.Place((RectTransform)mute.transform, new Vector2(1, 0.5f), new Vector2(1, 0.5f), new Vector2(-14, 0), new Vector2(128, 46));
                HoverTip.Add(mute, muted ? "Hear this player again." : "You stop hearing this player. Only for you, and it is kept for the next game.");
            }
            rows.Add(r);
        }
    }
}

// The look shared by the voice chat's circles (the window, the lobby's player list and runners, the Talking card)
public static class VoiceLook
{
    // The green of a talking ring, as Discord's
    public static readonly Color Talk = CourseUI.Hex("23A55A");

    // A round disc that fills its parent, inset by the given edge (negative: out past it)
    public static Image Disc(string name, Transform parent, Color colour, float inset)
    {
        Image image = CourseUI.Panel(name, parent, colour, false);
        image.sprite = LobbyCrowd.Circle();
        image.type = Image.Type.Simple;
        image.preserveAspect = true;
        image.raycastTarget = false;
        CourseUI.Stretch(image.rectTransform, inset, inset, inset, inset);
        return image;
    }

    // The colour of a player in the lobby by its Fusion player number
    public static Color ColourOf(int player)
    {
        foreach (NetworkPlayer p in NetworkPlayer.All())
            if (p != null && p.Object != null && p.Object.IsValid && p.Object.StateAuthority.PlayerId == player) return LobbyCrowd.ColourOf(p);
        return CourseUI.Forest;
    }

    // A dot made round and a little larger (the lobby's player list had an oval)
    public static void Round(Image dot)
    {
        dot.sprite = LobbyCrowd.Circle();
        dot.type = Image.Type.Simple;
        dot.preserveAspect = true;
        LayoutElement size = dot.GetComponent<LayoutElement>();
        if (size == null) size = dot.gameObject.AddComponent<LayoutElement>();
        size.minWidth = size.preferredWidth = 22f;
        size.minHeight = size.preferredHeight = 22f;
    }

    // A green ring round a dot while the player talks
    public static void AddTalkRing(Image dot, NetworkPlayer player)
    {
        TalkRing ring = dot.GetComponent<TalkRing>();
        if (ring == null) ring = dot.gameObject.AddComponent<TalkRing>();
        ring.player = player;
    }

    public class TalkRing : MonoBehaviour
    {
        public NetworkPlayer player;
        Image ring;

        void Update()
        {
            bool talking = player != null && player.Object != null && player.Object.IsValid && VoiceChat.Talking(player.Object.StateAuthority.PlayerId);
            if (ring == null)
            {
                if (!talking) return;
                // Behind the dot, a bit larger: a sibling just under it, following its place
                ring = Disc("Talking", transform.parent, Talk, 0f);
                ring.GetComponent<RectTransform>().gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
                ring.transform.SetSiblingIndex(transform.GetSiblingIndex());
            }
            RectTransform own = (RectTransform)transform, r = ring.rectTransform;
            r.anchorMin = own.anchorMin;
            r.anchorMax = own.anchorMax;
            r.pivot = own.pivot;
            r.anchoredPosition = own.anchoredPosition;
            float beat = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 9f);
            r.sizeDelta = own.rect.size + Vector2.one * (9f + 2f * beat);
            if (ring.enabled != talking) ring.enabled = talking;
        }

        void OnDestroy()
        {
            if (ring != null) Destroy(ring.gameObject);
        }
    }
}

// Who talks right now, while the voice chat window is closed (2027-01-01, Anders: small, in the lower left, growing
// upwards; with many talking at once it must never cover the leaderboard). In a race just over the chat; in the lobby
// beside the "While you wait" card (over the chat window while that is open). The ones who have talked longest first,
// at most MostShown lines, the last one "+N more".
public class VoiceTalkers : MonoBehaviour
{
    const int MostShown = 4;
    const float Line = 28f, Pad = 7f;

    static VoiceTalkers instance;
    GameObject root, card;
    RectTransform cardRect;
    float nextLook;
    string shown = "";
    readonly List<VoiceChat.Person> talking = new List<VoiceChat.Person>();
    readonly Dictionary<string, float> since = new Dictionary<string, float>();
    readonly List<string> gone = new List<string>();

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
        CourseUI.Place(cardRect, Vector2.zero, Vector2.zero, new Vector2(12f, 100f), new Vector2(160f, 40f));
        card.SetActive(false);
    }

    static bool InLobby => UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == "Lobby";

    void Place()
    {
        if (cardRect == null) return;
        cardRect.anchorMin = cardRect.anchorMax = cardRect.pivot = Vector2.zero;
        if (InLobby)
        {
            // Right of the "While you wait" card at the bottom; over the chat window when it is open there
            float chatTop = LobbyChat.LobbyWindowTop();
            cardRect.anchoredPosition = new Vector2(484f, chatTop > 0f ? chatTop + 10f : 48f);
        }
        else
        {
            float top = LobbyChat.TopLeftOf(cardRect.sizeDelta.x + 20f);
            cardRect.anchoredPosition = new Vector2(12f, Mathf.Max(top, 24f) + 10f);
        }
    }

    void Update()
    {
        if (card != null && card.activeSelf) Place();
        if (Time.unscaledTime < nextLook) return;
        nextLook = Time.unscaledTime + 0.12f;
        talking.Clear();
        if (VoiceChat.Now == VoiceChat.State.Connected && !VoicePanel.IsOpen && !SceneLoader.Showing && !EscMenu.IsOpen)
            foreach (VoiceChat.Person p in VoiceChat.People())
                if (p.speaking) talking.Add(p);
        // Since when each one talks
        float now = Time.unscaledTime;
        foreach (VoiceChat.Person p in talking) if (!since.ContainsKey(p.playerId)) since[p.playerId] = now;
        gone.Clear();
        foreach (var kv in since)
        {
            bool still = false;
            foreach (VoiceChat.Person p in talking) still |= p.playerId == kv.Key;
            if (!still) gone.Add(kv.Key);
        }
        foreach (string id in gone) since.Remove(id);
        talking.Sort((a, b) => since[a.playerId].CompareTo(since[b.playerId]));

        int names = talking.Count > MostShown ? MostShown - 1 : talking.Count;
        int more = talking.Count - names;
        var sig = new StringBuilder();
        for (int i = 0; i < names; i++) sig.Append(talking[i].playerId).Append(';');
        sig.Append(more);
        if (sig.ToString() == shown) return;
        shown = sig.ToString();
        if (root == null)
        {
            if (talking.Count == 0) return;
            Build();
        }
        card.SetActive(talking.Count > 0);
        foreach (Transform child in card.transform) Destroy(child.gameObject);
        if (talking.Count == 0) return;

        // One small line each: their colour with the green ring, and the name
        float widest = 0f;
        int lines = names + (more > 0 ? 1 : 0);
        var made = new List<RectTransform>();
        for (int i = 0; i < lines; i++)
        {
            bool extra = i == names;
            RectTransform line = CourseUI.Rect("Talker", card.transform);
            line.anchorMin = line.anchorMax = line.pivot = new Vector2(0f, 1f);
            line.anchoredPosition = new Vector2(8f, -Pad - Line * i);
            made.Add(line);
            string text;
            if (extra) text = "+" + more + " more";
            else
            {
                VoiceChat.Person p = talking[i];
                RectTransform face = CourseUI.Rect("Face", line);
                CourseUI.Place(face, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(2f, 0f), new Vector2(20f, 20f));
                VoiceLook.Disc("Talking", face, VoiceLook.Talk, 0f);
                VoiceLook.Disc("Edge", face, CourseUI.Hex("F6F0DC"), 2f);
                VoiceLook.Disc("Colour", face, VoiceLook.ColourOf(p.player), 3.5f);
                text = p.me ? "You" : p.name;
            }
            float left = extra ? 4f : 28f;
            TextMeshProUGUI name = CourseUI.Text("Name", line, text, 17, extra ? CourseUI.InkMuted : CourseUI.Ink,
                extra ? FontStyles.Normal : FontStyles.Bold, TextAlignmentOptions.MidlineLeft);
            name.richText = false;
            name.raycastTarget = false;
            name.textWrappingMode = TextWrappingModes.NoWrap;
            name.overflowMode = TextOverflowModes.Ellipsis;
            CourseUI.Stretch(name.rectTransform, left, 4f, 0f, 0f);
            widest = Mathf.Max(widest, left + name.GetPreferredValues(text).x + 8f);
        }
        float wide = Mathf.Clamp(widest + 16f, 110f, 230f);
        foreach (RectTransform line in made) line.sizeDelta = new Vector2(wide - 16f, Line);
        cardRect.sizeDelta = new Vector2(wide, Pad * 2f + Line * lines);
        Place();
    }
}

// The Mic buttons (the lobby's card, the chat's head and its tab in a race): one click turns the microphone on or off.
// Red with "Mic on" while it is on, "Talking" while the talk key is held; greyed while there is no voice chat.
public class VoiceButton : MonoBehaviour
{
    Button button;
    TextMeshProUGUI label;
    int state = -1;

    public static void AttachMic(Button button)
    {
        if (button == null) return;
        VoiceButton v = button.gameObject.AddComponent<VoiceButton>();
        v.button = button;
        v.label = button.GetComponentInChildren<TextMeshProUGUI>();
        HoverTip.Add(button, () => "Your microphone on or off. Off from the start in every lobby. " + VoiceChat.KeyHint());
    }

    void Update()
    {
        bool ready = VoiceChat.Now == VoiceChat.State.Connected;
        int now = !ready ? 3 : VoiceChat.MicOn ? 1 : VoiceChat.Sending ? 2 : 0;
        if (now == state) return;
        state = now;
        button.interactable = ready;
        CourseUI.SetButtonColor(button, now == 1 || now == 2 ? CourseUI.ButtonKind.Danger : CourseUI.ButtonKind.Light);
        if (label != null) label.text = now == 1 ? "Mic on" : now == 2 ? "Talking" : "Mic off";
    }
}

// A button that shows the microphone in use and picks another (Settings > Sound)
public class MicrophoneLabel : MonoBehaviour
{
    public TextMeshProUGUI label;
    string shown;

    void Update()
    {
        string now = VoiceChat.MicrophoneName(VoiceChat.Microphone);
        if (now == shown || label == null) return;
        shown = now;
        label.text = now;
    }
}
