using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// The maps for "Where did you start?" when they are chosen and not random (2026-12-28, Anders: "en pop-up där jag kan söka på
// olika kartor jag vill använda"): a card with a search field and every map with its picture. Any number of them can be
// picked; with more than one the rounds go from map to map (GuessPlaceGame).
public class GuessMapPicker : MonoBehaviour
{
    class Row
    {
        public MapDefinition map;
        public Image back;
        public GameObject tick;
        public RawImage picture;
        public AspectRatioFitter fit;
    }

    readonly List<Row> rows = new List<Row>();
    readonly List<string> picked = new List<string>();
    readonly Dictionary<string, Button> filters = new Dictionary<string, Button>();
    string search = "", filter = "all";
    Button done, clear;
    TextMeshProUGUI none, hint;
    int most;                   // so many can be picked at most (0: any number)
    RectTransform list;
    Action<List<string>> chosen;
    Action closed;

    // alone: also this player's own maps (the others in a lobby would not have them). most: as many as there are rounds, 0 when
    // nobody knows how many there will be. chosen: with Use; closed: always, after it
    public static GuessMapPicker Open(Transform parent, bool alone, int most, List<string> now, Action<List<string>> chosen, Action closed)
    {
        RectTransform root = CourseUI.Rect("Choose maps", parent);
        CourseUI.Stretch(root);
        GuessMapPicker p = root.gameObject.AddComponent<GuessMapPicker>();
        p.most = most;
        p.chosen = chosen;
        p.closed = closed;
        p.Build(root, alone, now);
        return p;
    }

    // On its own, from the bar at the top of the lobby or the single player page: "Where did you start?" has no course to choose, only
    // maps. set gets the game modes with the chosen maps in them
    public static void OpenAlone(bool alone, ExtraMode modes, Action<ExtraMode> set)
    {
        GameObject go = new GameObject("Choose maps", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        Canvas canvas = go.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 200;
        ScreenSettings.Fit(go.GetComponent<CanvasScaler>());
        GuessPlaceGame.Setup setup = GuessPlaceGame.Setup.From(modes);
        Open(go.transform, alone, alone || setup.fiveRounds || !GuessPlaceGame.Several ? GuessPlaceGame.Rounds : 0, GuessPlaceGame.Picked, maps =>
        {
            GuessPlaceGame.Picked = maps;
            setup.terrain = GuessPlaceGame.Terrain.Chosen;
            ExtraMode now = setup.Into(modes);
            PlayerPrefs.SetInt(ModesPopup.GuessKey, (int)(now & ExtraModes.GuessBits));
            set(now);
        }, () => Destroy(go));
    }

    void Build(RectTransform root, bool alone, List<string> now)
    {
        Image dim = CourseUI.Panel("Dim", root, new Color(0f, 0f, 0f, 0.45f), false);
        CourseUI.Stretch(dim.rectTransform);
        Button outside = dim.gameObject.AddComponent<Button>();
        outside.transition = Selectable.Transition.None;
        outside.onClick.AddListener(Close);
        Image card = CourseUI.CardPanel("Card", root);
        CourseUI.Place(card.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(900, 940));
        card.gameObject.AddComponent<ClickCatcher>();
        CourseUI.Column(card.gameObject, 12, new RectOffset(40, 40, 30, 30));
        CourseUI.Size(CourseUI.Text("Title", card.transform, "Choose maps", 38, CourseUI.Ink, FontStyles.Bold), 50);
        hint = CourseUI.Text("Hint", card.transform, "", 21, CourseUI.InkMuted);
        CourseUI.Size(hint, 30);
        Hint(false);
        TMP_InputField field = CourseUI.Input("Search", card.transform, "Search for a map", 40, text => { search = text.Trim(); Filter(); });
        CourseUI.Size(field, 56);
        RectTransform line = CourseUI.Rect("Filters", card.transform);
        CourseUI.Size(line, 48);
        CourseUI.Row(line.gameObject, 10, new RectOffset(0, 0, 0, 0)).childForceExpandWidth = true;
        foreach (var f in new[] { ("all", "All maps"), ("forest", "Forest"), ("sprint", "Sprint") })
        {
            string key = f.Item1;
            filters[key] = CourseUI.Button(f.Item2, line, f.Item2, CourseUI.ButtonKind.Light, () => { filter = key; Filter(); }, 22);
            CourseUI.Size(filters[key], 48, 0, 1);
        }

        list = CourseUI.ScrollList("Maps", card.transform, out ScrollRect scroll);
        CourseUI.Column(list.gameObject, 8, new RectOffset(2, 14, 2, 2));
        CourseUI.Size(scroll, 300).flexibleHeight = 1;
        FastScroll.Add(scroll)?.OnLightCard();
        foreach (MapDefinition m in GuessPlaceGame.Offered(alone))
        {
            if (now.Contains(m.id) && (most <= 0 || picked.Count < most)) picked.Add(m.id);
            AddRow(m);
        }
        none = CourseUI.Text("None", list, "No maps match.", 22, CourseUI.InkMuted, FontStyles.Italic);
        CourseUI.Size(none, 44);

        RectTransform buttons = CourseUI.Rect("Buttons", card.transform);
        CourseUI.Size(buttons, 62);
        CourseUI.Row(buttons.gameObject, 12, new RectOffset(0, 0, 0, 0)).childForceExpandWidth = true;
        clear = CourseUI.Button("Clear", buttons, "Clear", CourseUI.ButtonKind.Light, () => { picked.Clear(); Hint(false); Marks(); }, 24);
        CourseUI.Size(clear, 62, 0, 1);
        done = CourseUI.Button("Use", buttons, "", CourseUI.ButtonKind.Primary, () => { chosen?.Invoke(new List<string>(picked)); Close(); }, 24);
        CourseUI.Size(done, 62, 0, 2);
        Filter();
        Marks();
        StartCoroutine(Pictures());
        field.ActivateInputField();
    }

    void AddRow(MapDefinition m)
    {
        Image back = CourseUI.Panel(m.displayName, list, Color.white);
        CourseUI.Size(back, 92);
        Button button = back.gameObject.AddComponent<Button>();
        button.targetGraphic = back;
        ColorBlock colors = button.colors;
        colors.highlightedColor = new Color(0.94f, 0.94f, 0.94f);
        colors.pressedColor = new Color(0.85f, 0.85f, 0.85f);
        button.colors = colors;
        button.onClick.AddListener(() =>
        {
            bool full = false;
            if (!picked.Remove(m.id))
            {
                full = most > 0 && picked.Count >= most;
                if (!full) picked.Add(m.id);
            }
            Hint(full);
            Marks();
        });
        Image frame = CourseUI.Panel("Picture", back.transform, new Color(0f, 0f, 0f, 0.07f), false);
        frame.raycastTarget = false;
        CourseUI.Place(frame.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(10f, 0f), new Vector2(116f, 76f));
        frame.gameObject.AddComponent<RectMask2D>();
        RectTransform inside = CourseUI.Rect("Map", frame.transform);
        CourseUI.Stretch(inside);
        RawImage picture = inside.gameObject.AddComponent<RawImage>();
        picture.raycastTarget = false;
        picture.enabled = false;
        AspectRatioFitter fit = inside.gameObject.AddComponent<AspectRatioFitter>();
        fit.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
        TextMeshProUGUI name = CourseUI.Text("Name", back.transform, m.displayName + "\n<size=80%><color=" + (m.IsSprint ? "#E8742A>Sprint" : "#3F7D54>Forest") + "</color></size>",
            25, CourseUI.Ink, FontStyles.Bold, TextAlignmentOptions.MidlineLeft);
        CourseUI.Stretch(name.rectTransform, 146, 80, 6, 6);
        name.enableWordWrapping = false;
        Image tick = CourseUI.Panel("Picked", back.transform, CourseUI.Forest);
        tick.raycastTarget = false;
        CourseUI.Place(tick.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-22f, 0f), new Vector2(40f, 40f));
        // (the tick is drawn: the game's font has none)
        Stroke(tick.transform, new Vector2(-6.5f, -4f), 15f, -45f);
        Stroke(tick.transform, new Vector2(4f, 0.5f), 25f, 50f);
        rows.Add(new Row { map = m, back = back, tick = tick.gameObject, picture = picture, fit = fit });
    }

    void Hint(bool full)
    {
        hint.text = full ? "There are " + most + " rounds, so " + most + " maps at most. Click a picked map to take it away."
            : most > 0 ? "Pick up to " + most + " maps. Every one of them is played." : "Pick as many as you like. All are played once before any comes again.";
        hint.color = full ? CourseUI.Accent : CourseUI.InkMuted;
    }

    static void Stroke(Transform parent, Vector2 at, float length, float angle)
    {
        Image bar = CourseUI.Panel("Stroke", parent, Color.white, false);
        bar.raycastTarget = false;
        CourseUI.Place(bar.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), at, new Vector2(length, 5f));
        bar.rectTransform.localRotation = Quaternion.Euler(0f, 0f, angle);
    }

    // The rows are made once and only shown or hidden, so that searching is instant
    void Filter()
    {
        int shown = 0;
        foreach (Row r in rows)
        {
            bool on = (filter == "all" || (filter == "sprint" ? r.map.IsSprint : r.map.IsForest))
                && (search.Length == 0 || System.Globalization.CultureInfo.InvariantCulture.CompareInfo.IndexOf(r.map.displayName, search, System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace) >= 0);
            if (r.back.gameObject.activeSelf != on) r.back.gameObject.SetActive(on);
            if (on) shown++;
        }
        if (none != null) none.gameObject.SetActive(shown == 0);
        foreach (KeyValuePair<string, Button> f in filters) CourseUI.SetButtonColor(f.Value, f.Key == filter ? CourseUI.ButtonKind.Secondary : CourseUI.ButtonKind.Light);
    }

    void Marks()
    {
        foreach (Row r in rows)
        {
            bool on = picked.Contains(r.map.id);
            r.tick.SetActive(on);
            r.back.color = on ? CourseUI.Hex("DDEBDD") : Color.white;
        }
        done.interactable = picked.Count > 0;
        clear.interactable = picked.Count > 0;
        CourseUI.SetButtonText(done, picked.Count == 0 ? "Pick a map" : picked.Count == 1 ? "Use this map" : "Use these " + picked.Count + " maps");
    }

    IEnumerator Pictures()
    {
        foreach (Row r in rows)
        {
            Texture2D t = MapPackages.LoadThumbnail(r.map.GetBackground(null));
            if (t == null) continue;
            r.picture.texture = t;
            r.fit.aspectRatio = t.width / Mathf.Max(1f, (float)t.height);
            r.picture.enabled = true;
            yield return null;
        }
    }

    void Close()
    {
        Destroy(gameObject);
        closed?.Invoke();
    }
}
