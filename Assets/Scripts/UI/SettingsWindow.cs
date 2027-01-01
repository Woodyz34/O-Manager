using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

// Esc > Settings: everything one can set in the game, in one window (2026-12-28, Anders approved the sketch). The
// categories are on the left (General, Sound, 3D graphics, Key bindings, Lobby, Account), the chosen one is orange, and the long
// ones have their parts under them, which jump to the right place in the list. Everything counts at once and is saved
// at once, so there is only "Done".
//
// This file is the window and the rows (sliders, choices, keys); what is on each page is in SettingsPages.cs.
// A NEW SETTING goes on one of the pages there.
public partial class SettingsWindow : MonoBehaviour
{
    public enum Page { General, Sound, Graphics, Keys, Lobby, Account, Players }

    static readonly string[] PageNames = { "General", "Sound", "3D graphics", "Key bindings", "Lobby", "Account", "Players" };

    static SettingsWindow open;
    static Page lastPage;           // the page it was left on, until the game is closed

    public static bool IsOpen => open != null;

    static readonly Color Side = CourseUI.Hex("E9E1C5");
    static readonly Color Paper = CourseUI.Hex("F6F0DC");
    static readonly Color RowColour = new Color(1f, 1f, 1f, 0.8f);

    const float SideWidth = 350f, SliderWidth = 400f, ValueWidth = 100f;
    const float RefreshEvery = 0.25f;
    const int ListBottom = 10;      // room under the last row

    Page page;
    Action closed;                  // back to the Esc menu, when it was opened from there

    RectTransform side, content;    // the categories; the page (made again every time it is chosen)
    ScrollRect scroll;
    SmoothWheel wheel;
    RectTransform list;

    // The parts of the page, in the order they come: their heading in the list and their button on the left
    class Part
    {
        public RectTransform heading;
        public Button button;
    }
    readonly List<Part> parts = new List<Part>();
    int chosenPart = -1;            // the one that was clicked, while the list is where that click took it
    float chosenAt;
    int shownPart = -1;

    readonly List<Action> refreshers = new List<Action>();   // show what is set now: F11, F3 or the host may have changed it
    float nextRefresh;

    RectTransform voiceHeading;     // "Voice chat" on the Sound page
    RectTransform startAt;          // the heading the page opens at, and for how many frames more it is put there
    int startFrames;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        open = null;
        lastPage = Page.General;
        bans = null;
        found = null;
        lookedFor = "";
    }

    // closed: what happens when one is done (not when one clicks beside the window, which goes straight to the game)
    public static void Open(Action closed = null) => Open(lastPage, closed);

    public static void Open(Page page, Action closed = null)
    {
        Close();
        GameObject go = new GameObject("Settings", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        DontDestroyOnLoad(go);
        Canvas canvas = go.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 260;   // above the Esc menu
        ScreenSettings.Fit(go.GetComponent<CanvasScaler>());
        open = go.AddComponent<SettingsWindow>();
        open.closed = closed;
        open.Build();
        open.Show(page);
        Cursor.visible = true;
    }

    // The Sound page with the heading "Voice chat" at the top, from the Voice window (2027-01-01, Anders: it was at the
    // bottom, and one had to scroll to see the settings one came for)
    public static void OpenVoice()
    {
        Open(Page.Sound);
        open.startAt = open.voiceHeading;
        open.startFrames = 3;   // (the first frames: the texts may get their final height a frame late)
    }

    void LateUpdate()
    {
        if (startAt == null || open != this) return;
        PutAtTop(startAt);
        if (--startFrames <= 0) startAt = null;
    }

    // At once, without gliding. What comes after the heading may be lower than the window: then there is room left under it
    void PutAtTop(RectTransform heading)
    {
        VerticalLayoutGroup column = list.GetComponent<VerticalLayoutGroup>();
        RectOffset edge = column.padding;
        column.padding = new RectOffset(edge.left, edge.right, edge.top, ListBottom);
        LayoutRebuilder.ForceRebuildLayoutImmediate(list);
        float top = Top(heading);
        float missing = scroll.viewport.rect.height - (list.rect.height - top);
        if (missing > 0f)
        {
            column.padding = new RectOffset(edge.left, edge.right, edge.top, ListBottom + Mathf.CeilToInt(missing));
            LayoutRebuilder.ForceRebuildLayoutImmediate(list);
        }
        scroll.StopMovement();
        list.anchoredPosition = new Vector2(list.anchoredPosition.x, Mathf.Clamp(top, 0f, Hidden));
    }

    public static void Close()
    {
        if (open == null) return;
        GameObject go = open.gameObject;
        open = null;
        go.SetActive(false);
        Destroy(go);
        PlayerPrefs.Save();
    }

    // Esc: first stops waiting for a new key, then the same as Done
    public static void OnEscape()
    {
        if (open == null) return;
        if (open.rebinding != null) open.StopRebind();
        else open.Done();
    }

    void Done()
    {
        Action after = closed;
        Close();
        after?.Invoke();
    }

    void Update()
    {
        if (open != this) return;
        if (rebinding != null) ListenForKey();
        ShowPart();
        if (page == Page.Account) NextField();
        if (Time.unscaledTime < nextRefresh) return;
        nextRefresh = Time.unscaledTime + RefreshEvery;
        // Another host, or the lobby is gone: other rules for who may change the lobby's settings
        if (page == Page.Lobby && LobbyRole() != lobbyRole)
        {
            Show(page);
            return;
        }
        foreach (Action refresh in refreshers) refresh();
    }

    // ---- The window ----

    void Build()
    {
        Image dim = CourseUI.Panel("Dim", transform, CourseUI.Hex("10241A", 0.6f), false);
        CourseUI.Stretch(dim.rectTransform);
        Image window = CourseUI.CardPanel("Window", transform);
        window.color = Paper;
        CourseUI.Place(window.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(1600, 960));
        OutsideClick.Add(dim.transform, window.rectTransform, Close);
        window.gameObject.AddComponent<ClickCatcher>();

        // The left part has the window's round corners on its left side only
        Image left = CourseUI.Panel("Categories", window.transform, Side);
        side = left.rectTransform;
        side.anchorMin = Vector2.zero;
        side.anchorMax = new Vector2(0f, 1f);
        side.pivot = new Vector2(0f, 0.5f);
        side.anchoredPosition = Vector2.zero;
        side.sizeDelta = new Vector2(SideWidth, 0f);
        Image straight = CourseUI.Panel("Straight edge", side, Side, false);
        straight.raycastTarget = false;
        straight.rectTransform.anchorMin = new Vector2(1f, 0f);
        straight.rectTransform.anchorMax = Vector2.one;
        straight.rectTransform.pivot = new Vector2(1f, 0.5f);
        straight.rectTransform.anchoredPosition = Vector2.zero;
        straight.rectTransform.sizeDelta = new Vector2(60f, 0f);

        TextMeshProUGUI title = CourseUI.Text("Title", side, "Settings", 40, CourseUI.Ink, FontStyles.Bold);
        CourseUI.Place(title.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(36, -30), new Vector2(290, 56));
        Button done = CourseUI.Button("Done", side, "Done", CourseUI.ButtonKind.Secondary, Done, 25);
        CourseUI.Place((RectTransform)done.transform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0, 34), new Vector2(SideWidth - 44f, 64));

        content = CourseUI.Rect("Page", window.transform);
        CourseUI.Stretch(content, SideWidth, 0, 0, 0);
    }

    // ask: the page of players asks the cloud for the newest list
    void Show(Page which, bool ask = true)
    {
        if (which == Page.Players && !PlayerBan.Admin) which = Page.General;
        rebinding = null;
        fields.Clear();
        page = lastPage = which;
        parts.Clear();
        keyRows.Clear();
        refreshers.Clear();
        startAt = voiceHeading = null;
        chosenPart = shownPart = -1;
        nextRefresh = Time.unscaledTime + RefreshEvery;
        Clear(content);

        switch (which)
        {
            case Page.General: BuildGeneral(); break;
            case Page.Sound: BuildSound(); break;
            case Page.Graphics: BuildGraphics(); break;
            case Page.Keys: BuildKeys(); break;
            case Page.Lobby: BuildLobby(); break;
            case Page.Account: BuildAccount(); break;
            case Page.Players: BuildPlayers(); break;
        }
        BuildCategories();
        if (which == Page.Players && ask) AskForBans();
    }

    static void Clear(Transform parent)
    {
        for (int i = parent.childCount - 1; i >= 0; i--)
        {
            GameObject child = parent.GetChild(i).gameObject;
            child.SetActive(false);
            Destroy(child);
        }
    }

    RectTransform categories;

    void BuildCategories()
    {
        if (categories != null)
        {
            categories.gameObject.SetActive(false);
            Destroy(categories.gameObject);
        }
        categories = CourseUI.Rect("Buttons", side);
        CourseUI.Stretch(categories, 22, 22, 106, 112);
        CourseUI.Column(categories.gameObject, 6, new RectOffset(0, 0, 0, 0));
        for (int i = 0; i < PageNames.Length; i++)
        {
            Page p = (Page)i;
            if (p == Page.Players && !PlayerBan.Admin) continue;
            bool on = p == page;
            Button b = SideButton(PageNames[i], parts.Count > 6 ? 54 : 62, 24, 25, () => { if (page != p) Show(p); else GoTo(0); });
            Paint(b, on ? CourseUI.Accent : Side, on ? Color.white : CourseUI.Ink);
            if (!on) continue;
            for (int k = 0; k < parts.Count; k++)
            {
                int part = k;
                string name = parts[k].heading.name;
                parts[k].button = SideButton(name, 42, 44, 20, () => GoTo(part));
                parts[k].button.GetComponentInChildren<TextMeshProUGUI>().fontStyle = FontStyles.Normal;
                Paint(parts[k].button, Side, CourseUI.InkMuted);
            }
        }
        shownPart = -1;
    }

    Button SideButton(string text, float height, float indent, float size, UnityEngine.Events.UnityAction click)
    {
        Button b = CourseUI.Button(text, categories, text, CourseUI.ButtonKind.Light, click, size);
        CourseUI.Size(b, height);
        TextMeshProUGUI label = b.GetComponentInChildren<TextMeshProUGUI>();
        label.alignment = TextAlignmentOptions.MidlineLeft;
        CourseUI.Stretch(label.rectTransform, indent, 12, 0, 0);
        return b;
    }

    static void Paint(Button button, Color back, Color letters)
    {
        button.GetComponent<Image>().color = back;
        button.GetComponentInChildren<TextMeshProUGUI>().color = letters;
    }

    // ---- The parts of a long page ----

    static float Top(RectTransform row) => -row.anchoredPosition.y - row.rect.height * (1f - row.pivot.y);

    float Hidden => list == null ? 0f : Mathf.Max(0f, list.rect.height - scroll.viewport.rect.height);

    void GoTo(int part)
    {
        if (part >= parts.Count || wheel == null) return;
        chosenPart = part;
        chosenAt = Mathf.Clamp(part == 0 ? 0f : Top(parts[part].heading), 0f, Hidden);
        wheel.GoTo(chosenAt);
    }

    // Marks the part one is looking at
    void ShowPart()
    {
        if (parts.Count == 0 || list == null) return;
        float at = list.anchoredPosition.y;
        if (chosenPart >= 0 && !wheel.Gliding && Mathf.Abs(at - chosenAt) > 4f) chosenPart = -1;
        int now = chosenPart;
        if (now < 0)
        {
            now = 0;
            for (int i = 1; i < parts.Count; i++) if (Top(parts[i].heading) <= at + 90f) now = i;
        }
        if (now == shownPart) return;
        shownPart = now;
        for (int i = 0; i < parts.Count; i++)
        {
            if (parts[i].button == null) continue;
            Paint(parts[i].button, i == now ? Color.white : Side, i == now ? CourseUI.Ink : CourseUI.InkMuted);
            parts[i].button.GetComponentInChildren<TextMeshProUGUI>().fontStyle = i == now ? FontStyles.Bold : FontStyles.Normal;
        }
    }

    // ---- What the pages are made of ----

    // The page's name, a line under it, and the list everything else goes in. room: free width at the top right, for a button
    void Header(string title, string text, float room = 0f)
    {
        TextMeshProUGUI head = CourseUI.Text("Title", content, title, 38, CourseUI.Ink, FontStyles.Bold);
        head.rectTransform.pivot = new Vector2(0.5f, 1f);
        Top(head.rectTransform, 46, 70 + room, 32, 50);
        TextMeshProUGUI sub = CourseUI.Text("Text", content, text, 21, CourseUI.InkMuted);
        Top(sub.rectTransform, 46, 70 + room, 84, 30);

        list = CourseUI.ScrollList("List", content, out scroll);
        CourseUI.Stretch((RectTransform)scroll.transform, 46, 70, 130, 30);
        CourseUI.Column(list.gameObject, 10, new RectOffset(0, 0, 0, ListBottom));
        FastScroll.Add(scroll)?.OnLightCard();
        wheel = scroll.GetComponent<SmoothWheel>();
    }

    static void Top(RectTransform rect, float left, float right, float top, float height)
    {
        rect.anchorMin = new Vector2(0f, 1f);
        rect.anchorMax = Vector2.one;
        rect.offsetMin = new Vector2(left, -top - height);
        rect.offsetMax = new Vector2(-right, -top);
    }

    Button HeaderButton(string text, CourseUI.ButtonKind kind, UnityEngine.Events.UnityAction click, string tip)
    {
        Button b = CourseUI.Button(text, content, text, kind, click, 22);
        CourseUI.Place((RectTransform)b.transform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-70, -46), new Vector2(230, 56));
        if (kind == CourseUI.ButtonKind.Light) Edge(b);
        HoverTip.Add(b, tip);
        return b;
    }

    // A heading in the list. part: its name on the left (null = it is not there)
    RectTransform Heading(string text, string part = null)
    {
        TextMeshProUGUI heading = CourseUI.Text(part ?? text, list, text, 26, CourseUI.Forest, FontStyles.Bold, TextAlignmentOptions.BottomLeft);
        CourseUI.Size(heading, list.childCount == 1 ? 36 : 48);
        if (part != null) parts.Add(new Part { heading = heading.rectTransform });
        return heading.rectTransform;
    }

    void Note(string text)
    {
        TextMeshProUGUI note = CourseUI.Text("Note", list, text, 16, CourseUI.InkMuted);
        note.overflowMode = TextOverflowModes.Overflow;
    }

    // One setting: its name, a line on what it does, and room for the control on the right. It is as high as its text needs.
    // tip: more to read when the mouse rests on it
    RectTransform Row(string name, string text, string tip = null)
    {
        Image tile = CourseUI.Panel(name, list, RowColour);
        HorizontalLayoutGroup row = CourseUI.Row(tile.gameObject, 26, new RectOffset(24, 24, 12, 12));
        row.childForceExpandHeight = false;
        row.childAlignment = TextAnchor.MiddleLeft;
        tile.gameObject.AddComponent<LayoutElement>().minHeight = string.IsNullOrEmpty(text) ? 70 : 82;
        RectTransform words = CourseUI.Rect("Words", tile.transform);
        CourseUI.Column(words.gameObject, 3, new RectOffset(0, 0, 0, 0));
        CourseUI.Size(words, -1, -1, 1);
        // (their boxes are as high as the text, so they are never cut)
        TextMeshProUGUI label = CourseUI.Text("Name", words, name, 23, CourseUI.Ink, FontStyles.Bold);
        label.overflowMode = TextOverflowModes.Overflow;
        if (!string.IsNullOrEmpty(text))
        {
            TextMeshProUGUI small = CourseUI.Text("Text", words, text, 18.5f, CourseUI.InkMuted);
            small.overflowMode = TextOverflowModes.Overflow;
        }
        if (!string.IsNullOrEmpty(tip)) HoverTip.Add(tile, tip);
        return tile.rectTransform;
    }

    void SliderRow(string name, string text, float min, float max, bool whole, Func<float> get, Action<float> set, Func<float, string> say, string tip = null, bool can = true)
    {
        RectTransform row = Row(name, text, tip);
        TextMeshProUGUI value = null;
        Slider slider = CourseUI.SliderControl("Slider", row, min, max, Mathf.Clamp(get(), min, max), whole, v =>
        {
            set(v);
            value.text = say(v);
        });
        CourseUI.Size(slider, 40, SliderWidth);
        slider.interactable = can;
        value = CourseUI.Text("Value", row, say(get()), 24, CourseUI.Accent, FontStyles.Bold, TextAlignmentOptions.MidlineRight);
        value.enableWordWrapping = false;
        CourseUI.Size(value, 40, ValueWidth);
        float shown = get();
        refreshers.Add(() =>
        {
            float now = get();
            if (now == shown) return;
            shown = now;
            slider.SetValueWithoutNotify(now);
            value.text = say(now);
        });
    }

    void ChoiceRow(string name, string text, string[] choices, Func<int> get, Action<int> set, string tip = null, bool can = true, float width = 128f, bool large = false)
    {
        RectTransform row = Row(name, text, tip);
        RectTransform group = CourseUI.Rect("Choices", row);
        HorizontalLayoutGroup side = CourseUI.Row(group.gameObject, 8, new RectOffset(0, 0, 0, 0));
        side.childForceExpandHeight = false;
        var buttons = new Button[choices.Length];
        int shown = -1;
        void Mark()
        {
            int now = get();
            if (now == shown) return;
            shown = now;
            for (int i = 0; i < buttons.Length; i++)
            {
                bool on = i == now;
                Paint(buttons[i], on ? CourseUI.Accent : Color.white, on ? Color.white : CourseUI.Ink);
                Edge(buttons[i], on);
            }
        }
        for (int i = 0; i < choices.Length; i++)
        {
            int index = i;
            buttons[i] = CourseUI.Button(choices[i], group, choices[i], CourseUI.ButtonKind.Light, () => { set(index); Mark(); }, large ? 26 : 21);
            CourseUI.Size(buttons[i], large ? 74 : 52, width);
            buttons[i].interactable = can;
        }
        Mark();
        refreshers.Add(Mark);
    }

    // The thin line round a white button on a white row
    static void Edge(Button button, bool on = false)
    {
        Outline line = button.GetComponent<Outline>();
        if (line == null) line = button.gameObject.AddComponent<Outline>();
        line.effectColor = on ? CourseUI.Accent : CourseUI.FieldBorder;
        line.effectDistance = new Vector2(1.5f, -1.5f);
        if (!on) button.GetComponent<Image>().color = Color.white;
    }

    // ---- Keys ----

    // One changeable key: the key now and how to change it
    class KeyRow
    {
        public Func<KeyCode> get;
        public Action<KeyCode> set;
        public bool allowMouse;    // a mouse button other than the left one may be chosen too
        public bool leftMouse;     // ... and the left one
        public bool second;        // a second key: Backspace takes it away
        public Button button;
    }

    readonly List<KeyRow> keyRows = new List<KeyRow>();
    KeyRow rebinding;              // the one waiting for a new key, or null
    int rebindFrame;

    void ShowKeys()
    {
        foreach (KeyRow row in keyRows)
        {
            bool waiting = row == rebinding;
            CourseUI.SetButtonText(row.button, waiting ? "Press a key..." : KeyBinds.Name(row.get()));
            Paint(row.button, waiting ? CourseUI.Accent : Color.white, waiting ? Color.white : CourseUI.Ink);
            Edge(row.button, waiting);
        }
    }

    void StartRebind(KeyRow row)
    {
        // A clicked button stays selected, and Enter or Space would press it again
        if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
        rebinding = row;
        rebindFrame = Time.frameCount;
        ShowKeys();
    }

    void StopRebind()
    {
        rebinding = null;
        ShowKeys();
    }

    // Waiting for the new key: the first key pressed is it (Escape keeps the old one, see OnEscape; Backspace takes a
    // second key away)
    void ListenForKey()
    {
        if (!Input.anyKeyDown || Input.GetKeyDown(KeyCode.Escape) || Time.frameCount == rebindFrame) return;
        if (rebinding.second && Input.GetKeyDown(KeyCode.Backspace))
        {
            rebinding.set(KeyCode.None);
            StopRebind();
            return;
        }
        foreach (KeyCode key in Enum.GetValues(typeof(KeyCode)))
        {
            // No joystick buttons; the left mouse button clicks the window, other mouse buttons only where allowed
            bool mouse = key >= KeyCode.Mouse1 && key <= KeyCode.Mouse6 && rebinding.allowMouse;
            if (key == KeyCode.Mouse0 && rebinding.leftMouse) mouse = true;
            if (key == KeyCode.None || key == KeyCode.Escape || (key >= KeyCode.Mouse0 && !mouse)) continue;
            if (!Input.GetKeyDown(key)) continue;
            rebinding.set(key);
            StopRebind();
            return;
        }
    }
}
