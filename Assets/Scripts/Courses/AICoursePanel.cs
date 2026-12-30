using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// The lobby's "AI course" window: choose the map, long, middle or sprint distance, the length and the number of
// controls, and the game lays a course for you. The course is only kept for this lobby; it is never saved or published.
public class AICoursePanel : MonoBehaviour
{
    static AICoursePanel instance;

    // The settings of the AI course in use, so a new course of the same kind, length and number of
    // controls can be laid when the lobby starts again after a race (see ReadyUIHandler.StartGame).
    public static CourseGenerator.Settings LastSettings { get; private set; }
    static MapDefinition lastMap;
    // The AI course that was last raced. Starting again with it gets a fresh course instead.
    public static string RacedCourseId;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        LastSettings = null;
        lastMap = null;
        RacedCourseId = null;
        regions.Clear();
    }

    // True when this course is an AI course that has already been raced and can be remade
    public static bool ShouldRemake(CourseData course)
    {
        return course != null && LastSettings != null && lastMap != null && !string.IsNullOrEmpty(course.id)
               && course.id.StartsWith("ai-") && course.id == RacedCourseId;
    }

    // Lays a new course with the same settings and a new seed. Null and the reason when it fails.
    public static async Task<CourseGenerator.Result> Remake(CourseGenerator.Progress progress = null)
    {
        MapGrid grid = MapGrid.Load(lastMap.gridName);
        CourseGenerator.Settings settings = new CourseGenerator.Settings
        {
            kind = LastSettings.kind,
            lengthKm = LastSettings.lengthKm,
            controls = LastSettings.controls,
            barriers = LastSettings.barriers,
            barrierLevel = LastSettings.barrierLevel,
            onObjects = LastSettings.onObjects,
            region = LastSettings.region,
            seed = Environment.TickCount,
            progress = progress
        };
        MapDefinition map = lastMap;
        return await Task.Run(() => CourseGenerator.Generate(map, grid, settings));
    }

    Action<CourseData> onUse;
    CourseGenerator.Kind kind = CourseGenerator.Kind.Middle;
    float lengthKm = 4f;
    int controls = 12;
    MapDefinition map;
    const string MapPref = "AICourse.Map";
    const string BarriersPref = "AICourse.Barriers";
    bool barriers = true;
    const string BarrierLevelPref = "AICourse.BarrierLevel";
    int barrierLevel = 1;   // 1 a few, 2 medium, 3 many, 4 extreme (SprintBarriers)
    static readonly string[] BarrierLevelNames = { "", "A few", "Medium", "Many", "Extreme" };
    const string ObjectsPref = "AICourse.OnObjects";
    bool onObjects;         // every control at something on the map (MapObjects)
    // The area drawn on each map this session (none: the whole map, the default)
    static readonly Dictionary<string, List<CoursePoint>> regions = new Dictionary<string, List<CoursePoint>>();
    List<CoursePoint> region;
    Button areaButton;
    Button wholeMapButton;
    bool drawingArea;

    TextMeshProUGUI intro;
    Button mapButton;
    GameObject mapPicker;
    RectTransform mapPickerList;
    TMP_InputField mapSearch;
    string mapFilter = "all";
    readonly Dictionary<string, Button> mapFilterButtons = new Dictionary<string, Button>();
    readonly Dictionary<CourseGenerator.Kind, Button> kindButtons = new Dictionary<CourseGenerator.Kind, Button>();
    Slider lengthSlider;
    Slider controlsSlider;
    TextMeshProUGUI lengthLabel;
    TextMeshProUGUI controlsLabel;
    TextMeshProUGUI controlsHint;
    TextMeshProUGUI resultText;
    RawImage preview;
    Button generateButton;
    Button useButton;
    CourseData generated;
    CourseGenerator.Settings generatedWith;
    bool busy;

    public static void Open(Transform parent, Action<CourseData> onUse)
    {
        if (instance == null)
        {
            instance = Build(parent);
        }
        instance.onUse = onUse;
        // Start on the map used last time (2026-12-26, Anders), else the map of the course chosen in the lobby
        MapDefinition start = instance.map != null ? MapDefinition.All.Find(m => m.id == instance.map.id) : null;
        if (start == null) start = MapDefinition.All.Find(m => m.id == PlayerPrefs.GetString(MapPref, ""));
        CourseData current = CourseLibrary.Current;
        if (start == null && current != null && !string.IsNullOrEmpty(current.mapId)) start = MapDefinition.All.Find(m => m.id == current.mapId);
        if (start == null && MapDefinition.All.Count > 0) start = MapDefinition.All[0];
        if (start != instance.map || start == null) instance.SetMap(start);
        instance.gameObject.SetActive(true);
        instance.transform.SetAsLastSibling();
    }

    static AICoursePanel Build(Transform parent)
    {
        // Dim the course list behind the window
        Image shade = CourseUI.Panel("AI course", parent, new Color(0.12f, 0.24f, 0.17f, 0.55f), false);
        CourseUI.Stretch(shade.rectTransform);
        AICoursePanel panel = shade.gameObject.AddComponent<AICoursePanel>();

        Canvas canvas = shade.gameObject.AddComponent<Canvas>();
        canvas.overrideSorting = true;
        canvas.sortingOrder = 100;

        shade.gameObject.AddComponent<GraphicRaycaster>();

        Image card = CourseUI.CardPanel("Window", shade.transform);
        CourseUI.Place(card.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(1240, 1012));
        // Closed with the cross or a click outside. A course being laid then stops too (OnDisable)
        OutsideClick.Add(shade.transform, card.rectTransform, () => shade.gameObject.SetActive(false), 200f);

        // Left: settings
        RectTransform left = CourseUI.Rect("Settings", card.transform);
        CourseUI.Place(left, new Vector2(0, 1), new Vector2(0, 1), new Vector2(40, -36), new Vector2(560, 942));
        CourseUI.Column(left.gameObject, 14, new RectOffset(0, 0, 0, 0));

        TextMeshProUGUI title = CourseUI.Text("Title", left, "AI course", 42, CourseUI.Ink, FontStyles.Bold);
        CourseUI.Size(title, 54);
        panel.intro = CourseUI.Text("Intro", left, "", 21, CourseUI.InkMuted);
        CourseUI.Size(panel.intro, 60);

        // The map: a button showing the chosen map, which opens a list of every map
        RectTransform mapRow = CourseUI.Rect("Map row", left);
        CourseUI.Row(mapRow.gameObject, 12, new RectOffset(0, 0, 0, 0)).childForceExpandWidth = false;
        CourseUI.Size(mapRow, 56);
        TextMeshProUGUI mapLabel = CourseUI.Text("Label", mapRow, "Map:", 26, CourseUI.Ink, FontStyles.Bold);
        mapLabel.alignment = TextAlignmentOptions.MidlineLeft;
        CourseUI.Size(mapLabel, 56).preferredWidth = 80;
        panel.mapButton = CourseUI.Button("Map", mapRow, "Map", CourseUI.ButtonKind.Light, panel.OpenMapPicker, 24);
        CourseUI.Size(panel.mapButton, 56).flexibleWidth = 1;

        // The area: the whole map, or a ring the player draws round the part they want
        RectTransform areaRow = CourseUI.Rect("Area row", left);
        CourseUI.Row(areaRow.gameObject, 12, new RectOffset(0, 0, 0, 0)).childForceExpandWidth = false;
        CourseUI.Size(areaRow, 56);
        TextMeshProUGUI areaLabel = CourseUI.Text("Label", areaRow, "Area:", 26, CourseUI.Ink, FontStyles.Bold);
        areaLabel.alignment = TextAlignmentOptions.MidlineLeft;
        CourseUI.Size(areaLabel, 56).preferredWidth = 80;
        panel.areaButton = CourseUI.Button("Area", areaRow, "Whole map", CourseUI.ButtonKind.Light, panel.OpenAreaDrawer, 24);
        CourseUI.Size(panel.areaButton, 56).flexibleWidth = 1;
        panel.wholeMapButton = CourseUI.Button("Whole map", areaRow, "Whole map", CourseUI.ButtonKind.Light, () => panel.SetRegion(null), 20);
        CourseUI.Size(panel.wholeMapButton, 56, 150);

        RectTransform kindRow = CourseUI.Rect("Kind", left);
        CourseUI.Row(kindRow.gameObject, 12, new RectOffset(0, 0, 0, 0)).childForceExpandWidth = true;
        CourseUI.Size(kindRow, 56);
        panel.kindButtons[CourseGenerator.Kind.Long] = CourseUI.Button("Long", kindRow, "Long distance", CourseUI.ButtonKind.Light, () => panel.ChooseKind(CourseGenerator.Kind.Long), 24);
        panel.kindButtons[CourseGenerator.Kind.Middle] = CourseUI.Button("Middle", kindRow, "Middle distance", CourseUI.ButtonKind.Light, () => panel.ChooseKind(CourseGenerator.Kind.Middle), 24);
        panel.kindButtons[CourseGenerator.Kind.Sprint] = CourseUI.Button("Sprint", kindRow, "Sprint", CourseUI.ButtonKind.Light, () => panel.ChooseKind(CourseGenerator.Kind.Sprint), 24);
        panel.kindHint = CourseUI.Text("Kind hint", left, "", 20, CourseUI.InkMuted);
        CourseUI.Size(panel.kindHint, 52);
        panel.BuildObjectsRow(left);
        panel.BuildBarriersRow(left);

        // The length in steps of 100 m
        panel.lengthLabel = CourseUI.Text("Length label", left, "", 26, CourseUI.Ink, FontStyles.Bold);
        CourseUI.Size(panel.lengthLabel, 34);
        panel.lengthSlider = CourseUI.SliderControl("Length", left, CourseGenerator.MinLengthKm * 10f, CourseGenerator.MaxLengthKm * 10f, panel.lengthKm * 10f, true, v => panel.SetLength(v / 10f));
        CourseUI.Size(panel.lengthSlider, 40);

        panel.controlsLabel = CourseUI.Text("Controls label", left, "", 26, CourseUI.Ink, FontStyles.Bold);
        CourseUI.Size(panel.controlsLabel, 34);
        panel.controlsSlider = CourseUI.SliderControl("Controls", left, CourseGenerator.MinControls, CourseData.MaxControls, panel.controls, true, v => panel.SetControls(Mathf.RoundToInt(v)));
        CourseUI.Size(panel.controlsSlider, 40);
        panel.controlsHint = CourseUI.Text("Controls hint", left, "", 20, CourseUI.InkMuted);
        CourseUI.Size(panel.controlsHint, 78);

        panel.generateButton = CourseUI.Button("Generate", left, "Make course", CourseUI.ButtonKind.Secondary, panel.Generate, 26);
        CourseUI.Size(panel.generateButton, 60);

        // While the course is laid: a bar that fills up and the seconds left at most
        panel.progressRow = CourseUI.Rect("Progress", left);
        CourseUI.Size(panel.progressRow, 34);
        Image track = CourseUI.Panel("Track", panel.progressRow, new Color(0.12f, 0.24f, 0.17f, 0.15f));
        CourseUI.Place(track.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), Vector2.zero, new Vector2(250, 18));
        Image fill = CourseUI.Panel("Fill", track.transform, CourseUI.Accent);
        panel.progressFill = fill.rectTransform;
        panel.progressFill.anchorMin = Vector2.zero;
        panel.progressFill.anchorMax = new Vector2(0f, 1f);
        panel.progressFill.offsetMin = panel.progressFill.offsetMax = Vector2.zero;
        panel.progressText = CourseUI.Text("Seconds", panel.progressRow, "", 20, CourseUI.InkMuted, FontStyles.Bold, TextAlignmentOptions.MidlineRight);
        // The bar is short enough that "At most 12 min 59 s left" fits beside it
        CourseUI.Stretch(panel.progressText.rectTransform, 262, 0, 0, 0);
        panel.progressText.enableWordWrapping = false;
        panel.progressText.overflowMode = TextOverflowModes.Overflow;
        panel.progressRow.gameObject.SetActive(false);

        // Right: preview and the result
        Image frame = CourseUI.Panel("Preview", card.transform, CourseUI.CardSolid);
        CourseUI.Place(frame.rectTransform, new Vector2(1, 1), new Vector2(1, 1), new Vector2(-40, -72), new Vector2(560, 456));
        frame.gameObject.AddComponent<RectMask2D>();
        panel.preview = CourseUI.Rect("Map", frame.transform).gameObject.AddComponent<RawImage>();
        CourseUI.Stretch(panel.preview.rectTransform);
        panel.preview.raycastTarget = false;
        panel.preview.enabled = false;

        panel.resultText = CourseUI.Text("Result", card.transform, "Choose the settings and press Make course.", 22, CourseUI.Ink);
        CourseUI.Place(panel.resultText.rectTransform, new Vector2(1, 1), new Vector2(1, 1), new Vector2(-40, -542), new Vector2(560, 240));

        RectTransform buttons = CourseUI.Rect("Buttons", card.transform);
        CourseUI.Place(buttons, new Vector2(1, 0), new Vector2(1, 0), new Vector2(-40, 36), new Vector2(560, 60));
        CourseUI.Row(buttons.gameObject, 12, new RectOffset(0, 0, 0, 0)).childForceExpandWidth = true;
        panel.useButton = CourseUI.Button("Use", buttons, "Use this course", CourseUI.ButtonKind.Primary, panel.Use, 24);
        panel.useButton.interactable = false;
        // A cross in the corner closes the window. The only Cancel is the one that stops the course being laid: it is the
        // Make course button while that works (2026-12-26, Anders: Cancel shut the whole window)
        Button cross = CourseUI.Button("Close", card.transform, "X", CourseUI.ButtonKind.Light, () => shade.gameObject.SetActive(false), 24);
        CourseUI.Place((RectTransform)cross.transform, new Vector2(1, 1), new Vector2(1, 1), new Vector2(-14, -14), new Vector2(48, 48));

        HoverTip.Add(panel.mapButton, "Choose which map the course is laid on. Click to see all maps.");
        HoverTip.Add(panel.areaButton, "Draw a ring on the map: all controls stay inside it. Handy for racing on just one part of a big map.");
        HoverTip.Add(panel.wholeMapButton, "Remove the ring and use the whole map.");
        HoverTip.Add(panel.kindButtons[CourseGenerator.Kind.Long], "Long legs and big route choices.");
        HoverTip.Add(panel.kindButtons[CourseGenerator.Kind.Middle], "Shorter legs with more navigation in detailed terrain.");
        HoverTip.Add(panel.kindButtons[CourseGenerator.Kind.Sprint], "Short, fast legs through streets and parks, with route choices around buildings and fences.");
        HoverTip.Add(panel.lengthSlider, "How long the whole course is, measured as the straight line between the controls (in kilometres).");
        HoverTip.Add(panel.controlsSlider, "How many controls the course has, not counting start and finish.");
        HoverTip.Add(panel.generateButton, "Lets the game lay a new course with these settings. Press it again for a different one. While it works, press it to stop; your settings stay as they are.");
        HoverTip.Add(panel.useButton, "Race on this course. It is not saved in your course list.");
        HoverTip.Add(cross, "Close this window without a course.");
        return panel;   // (Open chooses the map)
    }

    RectTransform progressRow;
    RectTransform progressFill;
    TextMeshProUGUI progressText;
    CourseGenerator.Progress progress;

    // The loading bar: time so far against the most the generator may take. It is done early when a good course
    // turns up, and the bar then jumps to the end.
    void Update()
    {
        if (!busy || progress == null || progressRow == null) return;
        progressText.text = DescribeProgress(progress, out float share);
        progressFill.anchorMax = new Vector2(share, 1f);
    }

    // How far a course being laid has got: the share of the bar to fill and the text beside it.
    // Also used by the lobby while it lays a new AI course before a race (ReadyUIHandler).
    public static string DescribeProgress(CourseGenerator.Progress progress, out float share)
    {
        share = 0f;
        if (progress == null || !progress.Started) return "Starting...";
        double elapsed = progress.Elapsed, budget = Math.Max(1.0, progress.Budget);
        share = (float)Math.Min(1.0, elapsed / budget);
        // Past the budget the last checks are still running: creep on slowly instead of standing full
        if (elapsed > budget) share = 0.95f + 0.05f * (1f - Mathf.Exp(-(float)(elapsed - budget) / 5f));
        else share *= 0.95f;
        int left = Mathf.CeilToInt((float)(budget - elapsed));
        return left > 0 ? "At most " + Clock(left) + " left" : "Last checks...";
    }

    // 490 -> "8 min 10 s", 45 -> "45 s"
    public static string Clock(int seconds)
    {
        if (seconds < 60) return seconds + " s";
        int s = seconds % 60;
        return seconds / 60 + " min" + (s > 0 ? " " + s + " s" : "");
    }

    TextMeshProUGUI kindHint;
    Button barriersRow;
    Image barriersBox;
    TextMeshProUGUI barriersMark;
    TextMeshProUGUI barriersText;
    TextMeshProUGUI barrierLevelText;
    Slider barrierLevelSlider;

    // The tick box and the text on a clickable tile
    static TextMeshProUGUI TickAndText(Image tile, out Image box, out TextMeshProUGUI mark)
    {
        box = CourseUI.Panel("Tick", tile.transform, Color.white);
        CourseUI.Place(box.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(12, 0), new Vector2(30, 30));
        box.raycastTarget = false;
        Outline outline = box.gameObject.AddComponent<Outline>();
        outline.effectColor = CourseUI.FieldBorder;
        outline.effectDistance = new Vector2(2, -2);
        mark = CourseUI.Text("Mark", box.transform, "", 22, Color.white, FontStyles.Bold, TextAlignmentOptions.Center);
        CourseUI.Stretch(mark.rectTransform);
        TextMeshProUGUI text = CourseUI.Text("Text", tile.transform, "", 22, CourseUI.Ink);
        CourseUI.Stretch(text.rectTransform, 56, 8, 4, 4);
        text.alignment = TextAlignmentOptions.MidlineLeft;
        text.richText = true;
        text.raycastTarget = false;
        return text;
    }

    Image objectsBox;
    TextMeshProUGUI objectsMark;

    // Every kind of course: a tick box for controls at real things on the map, as a course setter puts them, instead of
    // anywhere (2026-12-30, Anders)
    void BuildObjectsRow(RectTransform parent)
    {
        onObjects = PlayerPrefs.GetInt(ObjectsPref, 0) == 1;
        Image tile = CourseUI.Panel("Map objects", parent, CourseUI.Soft);
        CourseUI.Size(tile, 48);
        Button row = tile.gameObject.AddComponent<Button>();
        row.targetGraphic = tile;
        TextMeshProUGUI text = TickAndText(tile, out objectsBox, out objectsMark);
        text.text = "<b>Controls on map objects</b>  <size=18><color=#5B7563>boulders, path junctions, corners...</color></size>";
        row.onClick.AddListener(() =>
        {
            if (busy) return;
            onObjects = !onObjects;
            PlayerPrefs.SetInt(ObjectsPref, onObjects ? 1 : 0);
            ShowObjects();
        });
        HoverTip.Add(row, "Every control, the start and the finish are put at something that is drawn on the map, such as a boulder, a knoll, a cliff, a path junction or a house corner. Unticked they can be anywhere.");
        ShowObjects();
    }

    void ShowObjects()
    {
        objectsBox.color = onObjects ? CourseUI.Forest : Color.white;
        objectsMark.text = onObjects ? "X" : "";
    }

    // Sprint only: a tick box for barrier lines that close the obvious straight way on some legs. Ticked, a slider
    // beside it says how many: a few, medium, many or extreme (2026-12-20, Anders)
    void BuildBarriersRow(RectTransform parent)
    {
        barriers = PlayerPrefs.GetInt(BarriersPref, 1) == 1;
        barrierLevel = Mathf.Clamp(PlayerPrefs.GetInt(BarrierLevelPref, 1), 1, SprintBarriers.MaxLevel);
        Image tile = CourseUI.Panel("Barriers", parent, CourseUI.Soft);
        CourseUI.Size(tile, 48);
        barriersRow = tile.gameObject.AddComponent<Button>();
        barriersRow.targetGraphic = tile;
        barriersRow.onClick.AddListener(() =>
        {
            if (busy) return;
            barriers = !barriers;
            PlayerPrefs.SetInt(BarriersPref, barriers ? 1 : 0);
            ShowBarriers();
        });
        barriersText = TickAndText(tile, out barriersBox, out barriersMark);
        // How many: the name of the level and a slider with four steps, on the right of the tile
        barrierLevelText = CourseUI.Text("Level", tile.transform, "", 20, CourseUI.Ink, FontStyles.Bold, TextAlignmentOptions.MidlineRight);
        CourseUI.Place(barrierLevelText.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-232, 0), new Vector2(100, 40));
        barrierLevelText.raycastTarget = false;
        barrierLevelSlider = CourseUI.SliderControl("How many", tile.transform, 1, SprintBarriers.MaxLevel, barrierLevel, true, v =>
        {
            if (busy) { barrierLevelSlider.SetValueWithoutNotify(barrierLevel); return; }
            barrierLevel = Mathf.Clamp(Mathf.RoundToInt(v), 1, SprintBarriers.MaxLevel);
            PlayerPrefs.SetInt(BarrierLevelPref, barrierLevel);
            ShowBarriers();
        });
        CourseUI.Place((RectTransform)barrierLevelSlider.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-12, 0), new Vector2(200, 40));
        // A click on the slider is the slider's: it must not reach the tile and untick the barriers
        barrierLevelSlider.gameObject.AddComponent<KeepClick>();
        HoverTip.Add(barrierLevelSlider, "How many barriers: a few, medium, many or extreme. More barriers make the ways more winding. Extreme fills the map with them and can take a minute or two to lay.");
        ShowBarriers();
    }

    void ShowBarriers()
    {
        if (barriersRow == null) return;
        barriersRow.gameObject.SetActive(kind == CourseGenerator.Kind.Sprint);
        barriersBox.color = barriers ? CourseUI.Forest : Color.white;
        barriersMark.text = barriers ? "X" : "";
        if (barriersText != null)
        {
            barriersText.text = barriers ? "<b>Barriers</b>"
                                         : "<b>Barriers</b>  <size=18><color=#5B7563>close the obvious straight way on some legs</color></size>";
        }
        if (barrierLevelSlider != null)
        {
            barrierLevelSlider.gameObject.SetActive(barriers);
            barrierLevelText.gameObject.SetActive(barriers);
            barrierLevelSlider.SetValueWithoutNotify(barrierLevel);
            barrierLevelText.text = BarrierLevelNames[Mathf.Clamp(barrierLevel, 1, SprintBarriers.MaxLevel)];
        }
    }

    // A new map: show only the kinds of course it can have, and forget the course made on the old map
    void SetMap(MapDefinition chosen)
    {
        map = chosen;
        if (map != null)
        {
            PlayerPrefs.SetString(MapPref, map.id);
            PlayerPrefs.SetString(Pref(map.IsSprint && !map.IsForest, "Map"), map.id);
        }
        string mapName = map != null ? map.displayName : "No map";
        string type = map == null ? "" : map.mapType == "both" ? "Forest and sprint" : map.IsSprint ? "Sprint" : "Forest";
        CourseUI.SetButtonText(mapButton, mapName + (type.Length > 0 ? "   <size=18><color=#5B7563>" + type + "</color></size>" : ""));
        intro.text = "The game lays a course on " + (map != null ? map.displayName : "the map") + " and checks every control can be reached. Only for this lobby; not saved.";
        region = map != null && regions.TryGetValue(map.id, out List<CoursePoint> drawn) ? drawn : null;
        ShowArea();

        List<CourseGenerator.Kind> kinds = CourseGenerator.KindsFor(map);
        foreach (var pair in kindButtons) pair.Value.gameObject.SetActive(kinds.Contains(pair.Key));
        List<string> hints = new List<string>();
        if (kinds.Contains(CourseGenerator.Kind.Long)) hints.Add("Long: mostly short legs with a few long ones.");
        if (kinds.Contains(CourseGenerator.Kind.Middle)) hints.Add("Middle: only short to medium-short legs.");
        if (kinds.Contains(CourseGenerator.Kind.Sprint)) hints.Add("Sprint: short legs through streets and parks, no mistakes.");
        kindHint.text = string.Join("\n", hints);

        generated = null;
        if (useButton != null) useButton.interactable = false;
        if (preview != null) { preview.texture = null; preview.enabled = false; }
        if (resultText != null) { resultText.color = CourseUI.Ink; resultText.text = "Choose the settings and press Make course."; }
        if (generateButton != null) CourseUI.SetButtonText(generateButton, "Make course");

        if (!settingsRead || !kinds.Contains(kind))
        {
            // A map for both starts on what was laid last
            bool sprint = kinds.Contains(CourseGenerator.Kind.Sprint)
                          && (!kinds.Contains(CourseGenerator.Kind.Middle) || PlayerPrefs.GetInt(LastSprintPref, 0) == 1);
            ReadSettings(sprint);
        }
        SetKind(kind);
        SaveSettings();
    }

    // ---- The settings of last time, one set for sprint and one for the forest (2026-12-26, Anders) ----

    const string LastSprintPref = "AICourse.LastSprint";
    bool settingsRead;
    static string Pref(bool sprint, string what) => "AICourse." + (sprint ? "Sprint." : "Forest.") + what;

    // Kind, length and number of controls as they were last time; the first time a sprint of 3 km or a middle distance
    // of 4 km. (The barriers have their own, for sprint only.)
    void ReadSettings(bool sprint)
    {
        settingsRead = true;
        kind = sprint ? CourseGenerator.Kind.Sprint
             : PlayerPrefs.GetInt(Pref(false, "Long"), 0) == 1 ? CourseGenerator.Kind.Long : CourseGenerator.Kind.Middle;
        lengthKm = PlayerPrefs.GetFloat(Pref(sprint, "Km"), sprint ? 3f : 4f);
        controls = PlayerPrefs.GetInt(Pref(sprint, "Controls"), sprint ? 15 : 12);
    }

    void SaveSettings()
    {
        if (!settingsRead || showing) return;
        bool sprint = kind == CourseGenerator.Kind.Sprint;
        PlayerPrefs.SetInt(LastSprintPref, sprint ? 1 : 0);
        if (!sprint) PlayerPrefs.SetInt(Pref(false, "Long"), kind == CourseGenerator.Kind.Long ? 1 : 0);
        PlayerPrefs.SetFloat(Pref(sprint, "Km"), lengthKm);
        PlayerPrefs.SetInt(Pref(sprint, "Controls"), controls);
    }

    // The player pressed Long, Middle or Sprint: over to the other set of settings when it is the other type
    void ChooseKind(CourseGenerator.Kind chosen)
    {
        bool sprint = chosen == CourseGenerator.Kind.Sprint;
        if (sprint != (kind == CourseGenerator.Kind.Sprint)) ReadSettings(sprint);
        SetKind(chosen);
        SaveSettings();
    }

    // ---- The area: the whole map, or a ring drawn round part of it ----

    void OpenAreaDrawer()
    {
        if (busy || map == null || mapPicker != null || drawingArea) return;
        drawingArea = true;
        AICourseAreaDrawer.Open(transform, map, region, SetRegion, () => { if (this != null) drawingArea = false; });
    }

    void SetRegion(List<CoursePoint> ring)
    {
        if (busy) return;
        region = ring != null && ring.Count >= 3 ? ring : null;
        if (map != null)
        {
            if (region != null) regions[map.id] = region; else regions.Remove(map.id);
        }
        ShowArea();
        // A course made for the old area no longer fits the choice
        generated = null;
        if (useButton != null) useButton.interactable = false;
        if (preview != null) { preview.texture = null; preview.enabled = false; }
        if (resultText != null)
        {
            resultText.color = CourseUI.Ink;
            resultText.text = region != null ? "The course will be laid inside the area you drew. Press Make course." : "Choose the settings and press Make course.";
        }
        if (generateButton != null) CourseUI.SetButtonText(generateButton, "Make course");
    }

    void ShowArea()
    {
        if (areaButton == null) return;
        CourseUI.SetButtonText(areaButton, region != null
            ? "Your area   <size=18><color=#5B7563>about " + AICourseAreaDrawer.AreaText(region) + " · change</color></size>"
            : "Whole map   <size=18><color=#5B7563>draw an area</color></size>");
        wholeMapButton.gameObject.SetActive(region != null);
    }

    void SetKind(CourseGenerator.Kind chosen)
    {
        kind = chosen;
        foreach (var pair in kindButtons)
        {
            CourseUI.SetButtonColor(pair.Value, pair.Key == kind ? CourseUI.ButtonKind.Primary : CourseUI.ButtonKind.Light);
        }
        // Sprint has its own range of lengths
        // (a slider moved by its new ends must not change the settings: showing)
        bool before = showing;
        showing = true;
        lengthSlider.minValue = CourseGenerator.MinLengthFor(kind) * 10f;
        lengthSlider.maxValue = CourseGenerator.MaxLengthFor(kind) * 10f;
        showing = before;
        lengthKm = Mathf.Clamp(lengthKm, CourseGenerator.MinLengthFor(kind), CourseGenerator.MaxLengthFor(kind));
        lengthSlider.SetValueWithoutNotify(Mathf.Round(lengthKm * 10f));
        UpdateLimits();
        ShowBarriers();
    }

    // ---- Choosing a map: a pop-up with a search field and forest/sprint filters ----

    void OpenMapPicker()
    {
        if (busy || mapPicker != null || drawingArea) return;
        Image dim = CourseUI.Panel("Choose a map", transform, new Color(0.08f, 0.14f, 0.1f, 0.55f), false);
        CourseUI.Stretch(dim.rectTransform);
        mapPicker = dim.gameObject;
        Image card = CourseUI.CardPanel("Card", dim.transform);
        CourseUI.Place(card.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(760, 760));
        OutsideClick.Add(dim.transform, card.rectTransform, CloseMapPicker, 200f);
        CourseUI.Column(card.gameObject, 12, new RectOffset(32, 32, 28, 28));
        CourseUI.Size(CourseUI.Text("Title", card.transform, "Choose a map", 34, CourseUI.Ink, FontStyles.Bold), 44);

        mapSearch = CourseUI.Input("Search", card.transform, "Search for a map", 40, _ => FillMapPicker());
        CourseUI.Size(mapSearch, 52);

        RectTransform filters = CourseUI.Rect("Filters", card.transform);
        CourseUI.Row(filters.gameObject, 10, new RectOffset(0, 0, 0, 0)).childForceExpandWidth = true;
        CourseUI.Size(filters, 46);
        mapFilterButtons.Clear();
        foreach (var f in new[] { ("all", "All maps"), ("forest", "Forest"), ("sprint", "Sprint") })
        {
            string key = f.Item1;
            mapFilterButtons[key] = CourseUI.Button(f.Item2, filters, f.Item2, CourseUI.ButtonKind.Light, () => { mapFilter = key; FillMapPicker(); }, 20);
        }

        mapPickerList = CourseUI.ScrollList("Maps", card.transform, out ScrollRect mapScroll);
        CourseUI.Column(mapPickerList.gameObject, 6, new RectOffset(0, 0, 0, 0));
        FastScroll.Add(mapScroll)?.OnLightCard().RowsGiveWay();
        CourseUI.Size(mapPickerList.parent.GetComponent<Image>(), 420).flexibleHeight = 1;

        CourseUI.Size(CourseUI.Button("Close", card.transform, "Cancel", CourseUI.ButtonKind.Light, CloseMapPicker, 22), 52);
        FillMapPicker();
    }

    void FillMapPicker()
    {
        if (mapPickerList == null) return;
        foreach (var pair in mapFilterButtons)
            CourseUI.SetButtonColor(pair.Value, pair.Key == mapFilter ? CourseUI.ButtonKind.Secondary : CourseUI.ButtonKind.Light);
        for (int i = mapPickerList.childCount - 1; i >= 0; i--) Destroy(mapPickerList.GetChild(i).gameObject);
        string search = mapSearch != null ? mapSearch.text.Trim().ToLowerInvariant() : "";
        int shown = 0;
        // The sprint map and the forest map used last come first
        var maps = new List<MapDefinition>();
        string lastSprint = PlayerPrefs.GetString(Pref(true, "Map"), ""), lastForest = PlayerPrefs.GetString(Pref(false, "Map"), "");
        foreach (MapDefinition m in MapDefinition.All) if (m.id == lastSprint || m.id == lastForest) maps.Add(m);
        foreach (MapDefinition m in MapDefinition.All) if (!maps.Contains(m)) maps.Add(m);
        foreach (MapDefinition m in maps)
        {
            if (mapFilter == "forest" && !m.IsForest) continue;
            if (mapFilter == "sprint" && !m.IsSprint) continue;
            string type = m.mapType == "both" ? "Forest and sprint" : m.mapType == "sprint" ? "Sprint" : "Forest";
            if (search.Length > 0 && !(m.displayName + " " + type).ToLowerInvariant().Contains(search)) continue;
            MapDefinition chosen = m;
            string typeColor = m == map ? "#D8E6DC" : "#5B7563";   // readable on the dark green of the chosen map too
            Button button = CourseUI.Button(m.displayName, mapPickerList, m.displayName + "   <size=18><color=" + typeColor + ">" + type + (m.id == lastSprint || m.id == lastForest ? " · last used" : "") + "</color></size>",
                m == map ? CourseUI.ButtonKind.Secondary : CourseUI.ButtonKind.Light, () => { CloseMapPicker(); if (chosen != map) SetMap(chosen); }, 22);
            button.GetComponentInChildren<TextMeshProUGUI>().alignment = TextAlignmentOptions.MidlineLeft;
            CourseUI.Size(button, 52);
            shown++;
        }
        if (shown == 0) CourseUI.Size(CourseUI.Text("None", mapPickerList, "No maps match.", 20, CourseUI.InkMuted, FontStyles.Italic), 40);
    }

    void CloseMapPicker()
    {
        if (mapPicker != null) Destroy(mapPicker);
        mapPicker = null;
        mapPickerList = null;
    }

    bool showing;   // the sliders are being set to the settings, not moved by the player

    void SetLength(float km)
    {
        if (showing) return;
        lengthKm = km;
        UpdateLimits();
        SaveSettings();
    }

    void SetControls(int count)
    {
        if (showing) return;
        controls = count;
        UpdateLabels();
        SaveSettings();
    }

    // The number of controls depends on the length: at most one per 50 m (40 m on a sprint), and at least enough
    // that the average leg is not longer than CourseGenerator allows (1 km middle, 1.6 km long, 500 m sprint)
    void UpdateLimits()
    {
        int min = CourseGenerator.MinControlsFor(kind, lengthKm);
        int max = CourseGenerator.MaxControlsFor(kind, lengthKm);
        bool before = showing;
        showing = true;
        controlsSlider.minValue = min;
        controlsSlider.maxValue = max;
        showing = before;
        controls = Mathf.Clamp(controls, min, max);
        controlsSlider.SetValueWithoutNotify(controls);
        controlsHint.text = $"{min} to {max} controls for this length. At most one control per {Mathf.RoundToInt(CourseGenerator.MinMetersPerControlFor(kind))} m, and never more than {CourseData.MaxControls}."
                            + (kind == CourseGenerator.Kind.Middle ? " Legs average at most 1 km on middle distance."
                               : kind == CourseGenerator.Kind.Sprint ? " Legs average at most 500 m on a sprint."
                               : " Legs average at most 1.6 km on long distance.")
                            + " Very long legs may not fit on a small map or area.";
        UpdateLabels();
    }

    void UpdateLabels()
    {
        lengthLabel.text = "Length: " + lengthKm.ToString("0.0") + " km";
        controlsLabel.text = "Controls: " + controls + "  <size=80%><color=#5B7563>(about " + Mathf.RoundToInt(lengthKm * 1000f / (controls + 1)) + " m per leg)</color></size>";
    }

    async void Generate()
    {
        // While a course is laid the button is the Cancel button
        if (busy) { CancelGenerate(); return; }
        if (map == null || mapPicker != null || drawingArea) return;
        busy = true;
        CourseUI.SetButtonText(generateButton, "Cancel");
        useButton.interactable = false;
        resultText.color = CourseUI.Ink;
        resultText.text = kind == CourseGenerator.Kind.Sprint ? (barriers ? "Laying the course and placing barriers to turn dull legs into good route choices..." + (barrierLevel >= SprintBarriers.MaxLevel ? " Extreme barriers can take a minute or two." : "") : "Laying the course and looking for legs with good route choices...") : "Laying the course and checking every leg...";

        // Show the loading bar at once and let two frames draw it before the heavy loading below starts
        progressFill.anchorMax = new Vector2(0f, 1f);
        progressText.text = "Starting...";
        progressRow.gameObject.SetActive(true);
        await Awaitable.NextFrameAsync();
        await Awaitable.NextFrameAsync();
        if (this == null || !busy) return;   // closed or cancelled already

        MapGrid grid = MapGrid.Load(map.gridName); // Resources has to be used on the main thread
        CourseGenerator.Settings settings = new CourseGenerator.Settings
        {
            kind = kind,
            lengthKm = lengthKm,
            controls = controls,
            barriers = barriers && kind == CourseGenerator.Kind.Sprint,
            barrierLevel = barrierLevel,
            onObjects = onObjects,
            region = region,
            seed = Environment.TickCount,
            progress = new CourseGenerator.Progress()
        };
        progress = settings.progress;
        MapDefinition chosenMap = map;
        CourseGenerator.Result result;
        try
        {
            result = await Task.Run(() => CourseGenerator.Generate(chosenMap, grid, settings));
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            result = new CourseGenerator.Result { error = "Something went wrong while the course was laid. Try again, or change the settings." };
        }
        // Cancelled (the panel is already back to normal), or a newer course is being laid now
        if (this == null || settings.progress.Cancelled || progress != settings.progress) return;

        progressRow.gameObject.SetActive(false);
        progress = null;
        busy = false;
        generateButton.interactable = true;
        CourseUI.SetButtonText(generateButton, "Make another");
        if (result.course == null)
        {
            generated = null;
            resultText.color = CourseUI.Danger;
            resultText.text = result.error;
            return;
        }
        generated = result.course;
        generatedWith = settings;
        preview.texture = CourseThumbnail.Get(generated);
        preview.enabled = preview.texture != null;
        resultText.text = $"<b>{generated.name}</b>\n{generated.controls.Count} controls  ·  {generated.LengthText()}  ·  legs {Mathf.RoundToInt(result.shortestLeg)} to {Mathf.RoundToInt(result.longestLeg)} m\nEvery control can be reached."
                          + (result.routeChoiceLegs >= 0 && !result.barriersLeftOut ? $" {result.routeChoiceLegs} of {result.legCount} legs have a close route choice." : "")
                          + (string.IsNullOrEmpty(result.objects) ? "" : " Controls at: " + result.objects + ".")
                          + (settings.HasRegion ? " All controls are inside your area." : "")
                          + (result.barriers > 0 ? $" {result.barriers} barrier{(result.barriers == 1 ? "" : "s")} close the straight way on some legs." : settings.barriers ? " No leg needed a barrier." : "");
        useButton.interactable = true;
    }

    // Stops the course being laid: the panel is ready again at once, the generator stops at its next check
    void CancelGenerate()
    {
        if (!busy) return;
        progress?.Cancel();
        progress = null;
        busy = false;
        progressRow.gameObject.SetActive(false);
        generateButton.interactable = true;
        CourseUI.SetButtonText(generateButton, generated != null ? "Make another" : "Make course");
        resultText.color = CourseUI.Ink;
        resultText.text = CourseGenerator.CancelledText;
        if (generated != null) useButton.interactable = true;
    }

    void OnDisable()
    {
        CancelGenerate();
        PlayerPrefs.Save();
    }

    void Use()
    {
        if (generated == null) return;
        LastSettings = generatedWith;   // what it was made with, even if a slider was moved after that
        lastMap = map;
        gameObject.SetActive(false);
        onUse?.Invoke(generated);
    }
}

// Takes the click on a control that lies on a clickable tile (the barrier slider on the Barriers tile), so the tile's
// own button does not get it too
public class KeepClick : MonoBehaviour, UnityEngine.EventSystems.IPointerClickHandler
{
    public void OnPointerClick(UnityEngine.EventSystems.PointerEventData eventData) { }
}
