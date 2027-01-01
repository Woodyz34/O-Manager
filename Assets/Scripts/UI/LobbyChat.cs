using System.Collections.Generic;
using System.Text;
using Fusion;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// The chat of a multiplayer game (2026-11-19, test night). In the lobby a Chat button in the "While you wait" card
// opens a small chat window; a red dot on the button tells that someone wrote while the window was closed. The messages
// go to everyone in the session through NetworkPlayer.RPC_Chat and are kept until the player leaves the session, so the
// chat is still there when the players come back to the lobby after a race.
// 2026-12-08 (Anders): also during every multiplayer race and after the finish, in the bottom left corner like in the
// lobby. An arrow tucks it into the left edge and brings it out again (it takes some room); while tucked in, a red dot
// and a short preview show that someone wrote. The text box wraps whole words onto new lines and grows upwards, like a
// real chat, so long messages can be read while writing them. Enter writes (in a race too: Enter starts writing).
// 2026-12-27 (Anders: in 3D there is no mouse to close it with): a key (KeyBinds, T) opens and closes it, Escape while
// writing closes it, and one opened with Enter closes again when the message is sent. While it is closed the newest
// messages, who wrote and what, are shown beside it for a while, in 3D too.
// Where it stands, clear of every button on the page: LobbyChatPlace.cs.
public partial class LobbyChat : MonoBehaviour
{
    // A message is sent in parts of at most PartLength characters (one network message each), so a long one still fits
    public const int MaxLength = 600;
    const int PartLength = 150;
    const int MaxMessages = 80;
    const string TuckedKey = "Chat.RaceTucked";

    struct Line
    {
        public int sender;
        public string name;
        public Color color;
        public string text;
    }

    static readonly List<Line> lines = new List<Line>();
    static LobbyChat instance;
    static bool unread;

    // True while the player writes in the chat: the game's keys (KeyBinds) and the 3D runner leave the keyboard alone
    // (or the reason for a ban)
    public static bool Typing => BanWindow.Typing || instance != null && instance.input != null && instance.root != null && instance.root.activeSelf
        && instance.window != null && instance.window.activeInHierarchy && instance.input.isFocused;

    // Also the frame a message is sent in: the Enter that sent it is not a key press for the game
    public static bool HasKeyboard => Typing || (instance != null && Time.frameCount <= instance.submittedFrame + 1);

    GameObject root;
    GameObject window;
    Image dot;
    TextMeshProUGUI log;
    ScrollRect scroll;
    RectTransform viewport;
    TMP_InputField input;
    RectTransform inputRect;
    TextMeshProUGUI inputText;
    Button tuckButton;
    bool dirty = true;
    int submittedFrame = -1;

    // The race's dock: the tab in the edge while tucked in, and the preview of a new message beside it
    GameObject tab;
    Image tabDot;
    TextMeshProUGUI tabLabel;
    GameObject preview;
    RectTransform previewRect;
    TextMeshProUGUI previewText;
    readonly List<Fresh> fresh = new List<Fresh>();
    bool freshChanged;
    bool raceTucked;
    bool closeWhenSent;          // opened with Enter only to write one message
    bool closeNow;
    int typedFrame = -10;

    // A message that came while the chat was closed, and how much longer it is shown beside it (seconds)
    class Fresh
    {
        public Line line;
        public float left;
    }
    const int MostFresh = 3;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Create()
    {
        if (instance != null) return;
        GameObject go = new GameObject("Lobby chat");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<LobbyChat>();
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        lines.Clear();
        unread = false;
        instance = null;
    }

    // A message, or a part of a long one, from a player (NetworkPlayer.RPC_Chat, on every computer). joinPrevious: it
    // goes on the end of the same player's last message (the next part of a long message)
    public static void Receive(NetworkPlayer from, string text, bool joinPrevious = false)
    {
        text = Clean(text, PartLength);
        if (string.IsNullOrEmpty(text)) return;
        int sender = from != null && from.Object != null && from.Object.IsValid ? from.Object.StateAuthority.PlayerId : -1;
        if (joinPrevious && lines.Count > 0 && lines[lines.Count - 1].sender == sender)
        {
            Line last = lines[lines.Count - 1];
            last.text += " " + text;
            lines[lines.Count - 1] = last;
        }
        else
        {
            string name = from != null ? from.nickName.ToString() : "";
            if (string.IsNullOrEmpty(name)) name = "Player";
            Color color = CourseUI.Forest;
            if (from != null && from.playerColor > 0) color = PlayerColor.Unpack(from.playerColor);
            lines.Add(new Line { sender = sender, name = name, color = color, text = text });
            if (lines.Count > MaxMessages) lines.RemoveAt(0);
        }
        bool mine = from != null && from == NetworkPlayer.Local;
        if (instance != null)
        {
            instance.dirty = true;
            if (!mine && (instance.window == null || !instance.window.activeInHierarchy))
            {
                unread = true;
                instance.ShowPreview(lines[lines.Count - 1], joinPrevious);
            }
        }
    }

    static string Clean(string text, int max)
    {
        if (text == null) return "";
        text = text.Replace("\n", " ").Replace("\r", " ").Replace("\t", " ").Trim();
        if (text.Length > max) text = text.Substring(0, max);
        // No rich text from others: < and > are shown as they are
        return text.Replace("<", "‹").Replace(">", "›");
    }

    // A long message in parts of at most PartLength characters, cut between words where it can be
    static List<string> Split(string text)
    {
        var parts = new List<string>();
        while (text.Length > PartLength)
        {
            int cut = text.LastIndexOf(' ', PartLength);
            if (cut < PartLength / 2) cut = PartLength;
            parts.Add(text.Substring(0, cut).Trim());
            text = text.Substring(cut).Trim();
        }
        if (text.Length > 0) parts.Add(text);
        return parts;
    }

    void Start()
    {
        SceneManager.sceneLoaded += OnSceneLoaded;
        raceTucked = PlayerPrefs.GetInt(TuckedKey, 0) == 1;
    }

    void OnDestroy()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
    }

    void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        // A new game starts from the main menu: the old lobby's chat goes
        if (mode == LoadSceneMode.Single && scene.name == "MainMenu")
        {
            lines.Clear();
            unread = false;
            dirty = true;
            fresh.Clear();
            freshChanged = true;
        }
        // Nothing half-written stays focused over the next page
        if (mode == LoadSceneMode.Single && input != null && input.isFocused) input.DeactivateInputField();
    }

    // Pages that are menus, not a lobby or a race
    static readonly string[] MenuScenes = { "MainMenu", "MultiPlayer", "SingelPlayer", "NewCompetition", "Intro", CourseScenes.Builder };

    static bool InLobby => SceneManager.GetActiveScene().name == "Lobby";

    // A multiplayer race (or its statistics and results after the finish)
    static bool InRace()
    {
        NetworkPlayer local = NetworkPlayer.Local;
        if (local == null || local.Runner == null || local.Runner.GameMode == GameMode.Single) return false;
        string scene = SceneManager.GetActiveScene().name;
        if (scene == "Lobby") return false;
        foreach (string menu in MenuScenes) if (scene == menu) return false;
        return true;
    }

    bool ShouldShow()
    {
        NetworkPlayer local = NetworkPlayer.Local;
        if (local == null || local.Object == null || !local.Object.IsValid) return false;
        if (!InLobby && !InRace()) return false;
        // Not under the voice chat window (2027-01-01, Anders: the two over each other looked odd); back as it was after
        if (VoicePanel.IsOpen) return false;
        if (LobbyVisit.Active || EscMenu.IsOpen) return false;
        // Nothing over the loading pages between the screens (2026-12-08, Anders)
        if (SceneLoader.Showing) return false;
        // Not over the runner picker: its filters and buttons are along the bottom
        if (!InLobby && local.manager != null && local.manager.ChooseRunnerPanel != null && local.manager.ChooseRunnerPanel.activeInHierarchy) return false;
        return true;
    }

    bool placedForRace;

    void Update()
    {
        bool show = ShouldShow();
        if (show && root == null) Build();
        if (root == null) return;
        if (root.activeSelf != show)
        {
            root.SetActive(show);
            if (!show && input != null && input.isFocused) input.DeactivateInputField();
        }
        if (!show) return;
        if (Typing) typedFrame = Time.frameCount;

        bool race = !InLobby;
        if (race != placedForRace)
        {
            placedForRace = race;
            Place(race);
            // In a race the window is out (or tucked in) as the player left it; in the lobby it opens with its button
            window.SetActive(race && !raceTucked);
            closeWhenSent = false;
            if (window.activeSelf) dirty = true;
        }
        if (tabDot.gameObject.activeSelf != unread) tabDot.gameObject.SetActive(unread);
        if (dot != null && dot.gameObject.activeSelf != unread) dot.gameObject.SetActive(unread);
        if (closeNow)
        {
            closeNow = false;
            if (race && !raceTucked) SetTucked(true);
        }
        // The key opens it to read and closes it again
        if (KeyBinds.Down(KeyBinds.Act.Chat) && !AnotherFieldFocused() && !RunSession.LampWants(KeyBinds.Act.Chat))
        {
            if (race) SetTucked(!raceTucked);
            else ShowWindow(!window.activeSelf);
        }
        // After the key: the tab and the window are never out together (2026-12-28: the tab lay on the text box)
        if (tab.activeSelf != (race && !window.activeSelf)) tab.SetActive(race && !window.activeSelf);
        UpdatePreview(race);
        KeepClear(race);

        FitInput();
        if (window.activeSelf)
        {
            unread = false;
            if (dirty) Refresh();
            // Enter starts writing (the message itself is sent by the field's own Enter, OnSubmit)
            if ((Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)) && !input.isFocused
                && Time.frameCount > submittedFrame + 1 && !AnotherFieldFocused() && !RouteChoiceView.UsesEnter)
            {
                Focus();
            }
        }
        else if (race && raceTucked && (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)) && !AnotherFieldFocused() && !RouteChoiceView.UsesEnter)
        {
            // Enter while tucked in: out it comes, ready to write
            SetTucked(false);
            closeWhenSent = true;
            Focus();
        }
    }

    // Escape while writing: the chat closes (true: the Esc menu stays shut). The text box may already have let go of the
    // keyboard this frame
    public static bool CloseOnEscape()
    {
        if (instance == null || instance.window == null || !instance.window.activeInHierarchy || instance.typedFrame < Time.frameCount - 1) return false;
        if (InLobby) instance.ShowWindow(false);
        else instance.SetTucked(true);
        return true;
    }

    // Some other text field (a pop-up, the lobby's settings) has the keyboard: Enter belongs to it
    static bool AnotherFieldFocused()
    {
        GameObject selected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
        if (selected == null) return false;
        TMP_InputField field = selected.GetComponent<TMP_InputField>();
        return field != null && (instance == null || field != instance.input) && field.isFocused;
    }

    void Place(bool race)
    {
        window.GetComponent<RectTransform>().sizeDelta = race ? RaceSize : LobbySize;
        if (keyHint != null) keyHint.gameObject.SetActive(!race);
        if (tuckButton != null) tuckButton.gameObject.SetActive(race);
        placed = false;     // (KeepClear puts it in its place; the newest messages right of the closed chat's tab, or in the lobby where the window opens)
    }

    void Build()
    {
        root = new GameObject("Lobby chat canvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        root.transform.SetParent(transform, false);
        // No "Canvas" tag here (2026-11-19): this canvas lives on between scenes, and the race found it by that tag and
        // put its clock in it, so the race time stayed in the top right corner of the lobby afterwards
        Canvas canvas = root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 150;   // above the lobby and the race, under pop-ups (200+), the Esc menu and loading pages
        ScreenSettings.Fit(root.GetComponent<CanvasScaler>());
        if (FindAnyObjectByType<EventSystem>() == null)
        {
            GameObject events = new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
            events.transform.SetParent(transform, false);
        }

        // The window: in the lobby beside the "While you wait" card that has the Chat button (LobbyVisit.AddButtons),
        // in a race in the bottom left corner
        Image card = CourseUI.CardPanel("Chat window", root.transform);
        window = card.gameObject;
        CourseUI.Place(card.rectTransform, Vector2.zero, Vector2.zero, LobbyHome, LobbySize);

        TextMeshProUGUI heading = CourseUI.Text("Heading", card.transform, "Chat", 28, CourseUI.Ink, FontStyles.Bold);
        CourseUI.Place(heading.rectTransform, new Vector2(0, 1), new Vector2(0, 1), new Vector2(20, -12), new Vector2(240, 40));
        Button close = CourseUI.Button("Close", card.transform, "X", CourseUI.ButtonKind.Light, CloseClicked, 22);
        CourseUI.Place((RectTransform)close.transform, new Vector2(1, 1), new Vector2(1, 1), new Vector2(-12, -10), new Vector2(44, 44));
        // In a race: the arrow tucks the window into the left edge (the X does the same there)
        tuckButton = CourseUI.IconButton("Tuck in", card.transform, CourseUI.Icon.Arrow, CourseUI.ButtonKind.Secondary, () => SetTucked(true));
        CourseUI.PointIcon(tuckButton, false);
        CourseUI.Place((RectTransform)tuckButton.transform, new Vector2(1, 1), new Vector2(1, 1), new Vector2(-62, -10), new Vector2(44, 44));
        HoverTip.Add(tuckButton, "Tuck the chat into the edge of the screen. A red dot shows when someone writes.");
        tuckButton.gameObject.SetActive(false);
        // The keys, in the lobby (in a race the tab says it)
        keyHint = CourseUI.Text("Keys", card.transform, "", 16, CourseUI.InkMuted, FontStyles.Normal, TextAlignmentOptions.MidlineLeft);
        CourseUI.Place(keyHint.rectTransform, new Vector2(0, 1), new Vector2(0, 1), new Vector2(274, -13), new Vector2(144, 40));
        keyHint.enableAutoSizing = true;
        keyHint.fontSizeMin = 11;
        keyHint.fontSizeMax = 16;
        // The voice chat from here too (2027-01-01): the microphone on and off with one click, and the Voice window
        Button mic = CourseUI.Button("Mic", card.transform, "Mic off", CourseUI.ButtonKind.Light, VoiceChat.ToggleMic, 18);
        CourseUI.Place((RectTransform)mic.transform, new Vector2(0, 1), new Vector2(0, 1), new Vector2(98, -10), new Vector2(86, 44));
        VoiceButton.AttachMic(mic);
        Button voice = CourseUI.Button("Voice", card.transform, "Voice", CourseUI.ButtonKind.Light, VoicePanel.Toggle, 18);
        CourseUI.Place((RectTransform)voice.transform, new Vector2(0, 1), new Vector2(0, 1), new Vector2(190, -10), new Vector2(78, 44));
        HoverTip.Add(voice, "Voice chat: who is in it, mute and volume, and which microphone.");

        RectTransform content = CourseUI.ScrollList("Messages", card.transform, out scroll);
        viewport = (RectTransform)scroll.transform;
        CourseUI.Stretch(viewport, 16, 28, 60, 76);
        FastScroll.Add(scroll)?.OnLightCard();
        CourseUI.Column(content.gameObject, 0, new RectOffset(4, 4, 4, 4));
        log = CourseUI.Text("Log", content, "", 22, CourseUI.Ink);
        log.richText = true;
        log.textWrappingMode = TextWrappingModes.Normal;   // whole words go to the next line
        log.overflowMode = TextOverflowModes.Overflow;
        log.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        input = CourseUI.Input("Message", card.transform, "Write a message...", MaxLength, null);
        inputRect = (RectTransform)input.transform;
        // As wide as the window leaves beside the Send button, in the lobby and in a race (the race's window is
        // narrower: the box ran in under the button there, 2026-12-18, Anders)
        CourseUI.Place(inputRect, new Vector2(0, 0), new Vector2(0, 0), new Vector2(16, 14), new Vector2(340, InputMinHeight));
        inputRect.anchorMax = new Vector2(1, 0);
        inputRect.sizeDelta = new Vector2(-(16 + 12 + 100 + 16), InputMinHeight);
        // Long messages wrap onto new lines (whole words) and the box grows upwards; Enter sends (2026-12-08, Anders)
        input.lineType = TMP_InputField.LineType.MultiLineSubmit;
        inputText = input.textComponent as TextMeshProUGUI;
        if (inputText != null)
        {
            inputText.textWrappingMode = TextWrappingModes.Normal;
            inputText.alignment = TextAlignmentOptions.TopLeft;
            inputText.fontSize = 22;
        }
        TextMeshProUGUI hint = input.placeholder as TextMeshProUGUI;
        if (hint != null)
        {
            hint.alignment = TextAlignmentOptions.TopLeft;
            hint.fontSize = 22;
        }
        RectTransform area = input.textViewport;
        if (area != null) CourseUI.Stretch(area, 14, 14, 10, 8);
        input.onSubmit.AddListener(_ => Submit());
        Button send = CourseUI.Button("Send", card.transform, "Send", CourseUI.ButtonKind.Primary, Send, 22);
        CourseUI.Place((RectTransform)send.transform, new Vector2(1, 0), new Vector2(1, 0), new Vector2(-16, 14), new Vector2(100, 52));

        // The race's tab in the left edge, while tucked in: an arrow out, with the red dot for new messages
        Image tabCard = CourseUI.CardPanel("Chat tab", root.transform);
        tab = tabCard.gameObject;
        CourseUI.Place(tabCard.rectTransform, Vector2.zero, Vector2.zero, RaceHome, TabSize);
        tabLabel = CourseUI.Text("Label", tab.transform, "Chat", 22, CourseUI.Ink, FontStyles.Bold, TextAlignmentOptions.MidlineLeft);
        tabLabel.raycastTarget = false;
        tabLabel.richText = true;
        tabLabel.textWrappingMode = TextWrappingModes.NoWrap;
        CourseUI.Place(tabLabel.rectTransform, new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(14, 0), new Vector2(92, 40));
        Button open = CourseUI.IconButton("Open", tab.transform, CourseUI.Icon.Arrow, CourseUI.ButtonKind.Secondary, () => SetTucked(false));
        CourseUI.PointIcon(open, true);
        CourseUI.Place((RectTransform)open.transform, new Vector2(1, 0.5f), new Vector2(1, 0.5f), new Vector2(-8, 0), new Vector2(40, 40));
        HoverTip.Add(open, "Show the chat.");
        // The microphone on and off with one click, always there in a race (2027-01-01, Anders)
        Button tabMic = CourseUI.Button("Mic", tab.transform, "Mic off", CourseUI.ButtonKind.Light, VoiceChat.ToggleMic, 18);
        CourseUI.Place((RectTransform)tabMic.transform, new Vector2(1, 0.5f), new Vector2(1, 0.5f), new Vector2(-56, 0), new Vector2(86, 40));
        VoiceButton.AttachMic(tabMic);
        tabCard.gameObject.AddComponent<Button>().onClick.AddListener(() => SetTucked(false));
        tabDot = CourseUI.Panel("Unread", tab.transform, CourseUI.Danger);
        CourseUI.Place(tabDot.rectTransform, new Vector2(1, 1), new Vector2(0.5f, 0.5f), new Vector2(-6, -6), new Vector2(20, 20));
        tabDot.raycastTarget = false;
        tabDot.gameObject.SetActive(false);
        tab.SetActive(false);

        // The newest messages for a few seconds beside the tab, so a message is seen without opening the chat
        Image previewCard = CourseUI.CardPanel("Chat preview", root.transform);
        previewCard.raycastTarget = false;
        preview = previewCard.gameObject;
        previewRect = previewCard.rectTransform;
        CourseUI.Place(previewRect, Vector2.zero, Vector2.zero, LobbyHome, new Vector2(PreviewWidth, 56));
        previewText = CourseUI.Text("Text", preview.transform, "", 20, CourseUI.Ink, FontStyles.Normal, TextAlignmentOptions.MidlineLeft);
        previewText.richText = true;
        previewText.raycastTarget = false;
        previewText.textWrappingMode = TextWrappingModes.Normal;
        previewText.overflowMode = TextOverflowModes.Ellipsis;
        CourseUI.Stretch(previewText.rectTransform, 14, 14, 8, 8);
        preview.SetActive(false);
        ChatFilter.Changed -= Redraw;
        ChatFilter.Changed += Redraw;
        KeyBinds.Changed -= ShowKeys;
        KeyBinds.Changed += ShowKeys;
        ShowKeys();

        window.SetActive(false);
        placedForRace = false;
        placed = false;
        dirty = true;
    }

    // The filter for rude words was turned on or off: the messages again (ChatFilter)
    void Redraw()
    {
        dirty = true;
        freshChanged = true;
    }

    const float InputMinHeight = 52f;
    const float InputMaxHeight = 136f;   // about four lines; after that the box scrolls inside
    float shownInputHeight = -1f;
    string fittedText;

    // The text box as high as its lines (up to four), growing upwards; the messages above make room for it
    void FitInput()
    {
        if (inputRect == null || inputText == null) return;
        if (input.text == fittedText && shownInputHeight > 0f) return;
        fittedText = input.text;
        float width = Mathf.Max(50f, inputRect.rect.width - 28f);
        string text = string.IsNullOrEmpty(input.text) ? "A" : input.text;
        float height = inputText.GetPreferredValues(text, width, 0f).y + 20f;
        height = Mathf.Clamp(Mathf.Ceil(height), InputMinHeight, InputMaxHeight);
        if (Mathf.Abs(height - shownInputHeight) < 0.5f) return;
        shownInputHeight = height;
        inputRect.sizeDelta = new Vector2(inputRect.sizeDelta.x, height);
        CourseUI.Stretch(viewport, 16, 28, 60, 24 + height);
        if (scroll != null) scroll.verticalNormalizedPosition = 0f;
    }

    const float PreviewWidth = 460f, PreviewMaxHeight = 230f;
    TextMeshProUGUI keyHint;

    // The keys as they are set now
    void ShowKeys()
    {
        string key = KeyBinds.Text(KeyBinds.Act.Chat);
        if (tabLabel != null) tabLabel.text = "Chat <size=75%><color=#5B7563>" + key + "</color></size>";
        if (keyHint != null) keyHint.text = key + ": open / close   Enter: write";
    }

    void ShowPreview(Line line, bool more)
    {
        // The next part of a long message goes on in the same place
        if (more && fresh.Count > 0 && fresh[fresh.Count - 1].line.sender == line.sender) fresh.RemoveAt(fresh.Count - 1);
        // Long enough to look up from the map and read it
        fresh.Add(new Fresh { line = line, left = Mathf.Clamp(6f + line.text.Length * 0.05f, 7f, 15f) });
        while (fresh.Count > MostFresh) fresh.RemoveAt(0);
        freshChanged = true;
    }

    // (only counted down while it can be seen: a message during a loading page is still there after it)
    void UpdatePreview(bool race)
    {
        if (window.activeSelf && fresh.Count > 0)
        {
            fresh.Clear();
            freshChanged = true;
        }
        for (int i = fresh.Count - 1; i >= 0; i--)
        {
            fresh[i].left -= Time.unscaledDeltaTime;
            if (fresh[i].left > 0f) continue;
            fresh.RemoveAt(i);
            freshChanged = true;
        }
        if (preview.activeSelf != fresh.Count > 0) preview.SetActive(fresh.Count > 0);
        if (!freshChanged) return;
        freshChanged = false;
        if (fresh.Count == 0) return;
        var sb = new StringBuilder();
        foreach (Fresh f in fresh)
        {
            if (sb.Length > 0) sb.Append('\n');
            sb.Append("<b><color=#").Append(ColorUtility.ToHtmlStringRGB(Darker(f.line.color))).Append('>').Append(f.line.name).Append(":</color></b> ").Append(ChatFilter.Clean(f.line.text));
        }
        previewText.text = sb.ToString();
        float height = previewText.GetPreferredValues(previewText.text, PreviewWidth - 28f, 0f).y + 18f;
        previewRect.sizeDelta = new Vector2(PreviewWidth, Mathf.Clamp(Mathf.Ceil(height), 56f, PreviewMaxHeight));
    }

    void SetTucked(bool tucked)
    {
        raceTucked = tucked;
        PlayerPrefs.SetInt(TuckedKey, tucked ? 1 : 0);
        PlayerPrefs.Save();
        if (window == null) return;
        if (input != null && input.isFocused) input.DeactivateInputField();
        window.SetActive(!tucked);
        closeWhenSent = false;
        if (!tucked)
        {
            unread = false;
            dirty = true;
        }
    }

    void CloseClicked()
    {
        if (!InLobby) SetTucked(true);
        else Toggle();
    }

    // The Chat button in the "While you wait" card (2026-11-19: a white button like the others there, instead of a
    // green one of its own in the corner). It gets the red dot for unread messages.
    public static void AttachButton(Button button)
    {
        if (button == null) return;
        Image d = CourseUI.Panel("Unread", button.transform, CourseUI.Danger);
        CourseUI.Place(d.rectTransform, new Vector2(1, 1), new Vector2(0.5f, 0.5f), new Vector2(-10, -10), new Vector2(20, 20));
        d.raycastTarget = false;
        d.gameObject.SetActive(unread);
        if (instance != null) instance.dot = d;
    }

    public static void ToggleWindow()
    {
        if (instance == null) return;
        if (instance.root == null && instance.ShouldShow()) instance.Build();
        instance.Toggle();
    }

    void Toggle()
    {
        if (window == null) return;
        ShowWindow(!window.activeSelf);
        if (window.activeSelf) Focus();
    }

    // Opens (without writing: that is Enter) or closes the lobby's window
    void ShowWindow(bool on)
    {
        window.SetActive(on);
        if (on)
        {
            unread = false;
            dirty = true;
        }
        else if (input != null && input.isFocused) input.DeactivateInputField();
    }

    void Focus()
    {
        if (input == null) return;
        input.ActivateInputField();
        input.Select();
    }

    // Enter in the text box
    void Submit()
    {
        submittedFrame = Time.frameCount;
        if (string.IsNullOrWhiteSpace(input.text))
        {
            // An empty Enter in a race gives the keyboard back to the game
            if (!InLobby) DoneWriting();
            return;
        }
        Send();
        // In a race the keyboard goes back to the runner after a message; in the lobby the box stays ready
        if (!InLobby) DoneWriting();
    }

    void DoneWriting()
    {
        input.DeactivateInputField();
        closeNow = closeWhenSent;      // (not in the middle of the text box's own event)
    }

    void Send()
    {
        NetworkPlayer local = NetworkPlayer.Local;
        string text = Clean(input.text, MaxLength);
        input.text = "";
        if (InLobby) Focus();
        if (local == null || string.IsNullOrEmpty(text) || local.Object == null || !local.Object.IsValid) return;
        List<string> parts = Split(text);
        for (int i = 0; i < parts.Count; i++) local.RPC_Chat(parts[i], i > 0);
    }

    void Refresh()
    {
        dirty = false;
        StringBuilder sb = new StringBuilder();
        if (lines.Count == 0) sb.Append("<color=#5B7563><i>No messages yet. Say hi!</i></color>");
        foreach (Line line in lines)
        {
            if (sb.Length > 0) sb.Append('\n');
            sb.Append("<b><color=#").Append(ColorUtility.ToHtmlStringRGB(Darker(line.color))).Append('>')
              .Append(line.name).Append(":</color></b> ").Append(ChatFilter.Clean(line.text));
        }
        log.text = sb.ToString();
        Canvas.ForceUpdateCanvases();
        scroll.verticalNormalizedPosition = 0f;   // the newest at the bottom, in view
    }

    // Player colours can be light; names are drawn a bit darker so they can be read on the cream card
    static Color Darker(Color c)
    {
        Color.RGBToHSV(c, out float h, out float s, out float v);
        return Color.HSVToRGB(h, Mathf.Max(s, 0.45f), Mathf.Min(v, 0.6f));
    }
}
