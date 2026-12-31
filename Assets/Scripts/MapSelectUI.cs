using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// The lobby's course page. Lists the courses that come with the game, the ones this player has made
// and the ones other players have published, with the course name and who made it. The host picks one here.
public class MapSelectUI : MonoBehaviour
{
    public GameObject mapButtonPrefab;      // no longer used; the cards are built in code
    public Transform mapListParent;         // grid the course cards go in
    public MapHandler mapHandler;
    public GameObject mapSelectPanel;

    enum Filter { All, Mine, Community }

    Filter filter = Filter.All;
    readonly Dictionary<Filter, Button> tabs = new Dictionary<Filter, Button>();
    TextMeshProUGUI statusText;
    TMP_InputField searchField;
    // The filters in the panel on the left (2026-12-27, Anders: easier to see what there is to choose between)
    string mapId;                       // only courses on this map; null = every map
    int terrain, race;                  // 0 = all, 1 = forest / individual, 2 = sprint / relay
    readonly Dictionary<Filter, TextMeshProUGUI> tabCounts = new Dictionary<Filter, TextMeshProUGUI>();
    readonly List<Action> paintFilters = new List<Action>();
    TextMeshProUGUI mapName, countText, clearText, heading, legNote;
    Button shareMap;
    GameObject raceChoices;
    string headingText;
    RawImage mapPicture;
    Image mapFrame;
    bool fetching;
    float lastFetch = -999f;
    string fetchError;

    private void Start()
    {
        BuildChrome();
        mapSelectPanel.SetActive(false);
        SharedMaps.Changed += OnSharedMapsChanged;
        MapGifts.Changed += OnSharedMapsChanged;
    }

    void OnDestroy()
    {
        SharedMaps.Changed -= OnSharedMapsChanged;
        MapGifts.Changed -= OnSharedMapsChanged;
    }

    // A map another player shared has been downloaded: its courses can be shown now
    void OnSharedMapsChanged()
    {
        if (this != null && mapSelectPanel != null && mapSelectPanel.activeSelf) PopulateMapList(true);
    }

    // The page (Anders' approved sketch, 2026-12-27): what to list on the left, the search over the cards, and the AI
    // course as a button of its own by Close, since it makes a course and does not filter the list
    const float PageWidth = 1780f, SideWidth = 350f, ListLeft = 424f, SideInside = SideWidth - 48f;

    void BuildChrome()
    {
        // The cards are placed by AddCard, as only those near what is seen are made
        GridLayoutGroup grid = mapListParent.GetComponent<GridLayoutGroup>();
        if (grid != null) grid.enabled = false;
        ContentSizeFitter fitter = mapListParent.GetComponent<ContentSizeFitter>();
        if (fitter != null) fitter.enabled = false;

        // A pop-up card over the lobby, so its Close button doesn't cover "Leave lobby"
        RectTransform list = mapListParent.parent as RectTransform;
        CourseUI.MakePopup(mapSelectPanel, list, 200f);
        if (list != null)
        {
            list.sizeDelta = new Vector2(PageWidth - ListLeft - 30f, list.sizeDelta.y);
            list.anchoredPosition = new Vector2(FromLeft(ListLeft - 10f) + list.sizeDelta.x / 2f, list.anchoredPosition.y);
            RectTransform content = (RectTransform)mapListParent;
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.sizeDelta = Vector2.zero;
            content.anchoredPosition = Vector2.zero;
            // A bar beside the cards to drag, as long as the whole list (2026-12-27, Anders)
            listScroll = mapListParent.GetComponentInParent<ScrollRect>(true);
            FastScroll.Add(listScroll)?.OnLightCard().Wide();
        }
        OutsideClick.Add(mapSelectPanel.transform, (RectTransform)mapSelectPanel.transform, ClosePanel, 200f);
        HeadingAndClose();
        BuildSide();

        // The AI course: an outlined button with a plus, not one of the filters
        Button ai = Shaped("AI course", mapSelectPanel.transform, "Make an AI course", 26, 14f, OpenAICourse);
        ai.GetComponent<Image>().color = CourseUI.Forest;
        CourseUI.Place((RectTransform)ai.transform, Top, new Vector2(1f, 1f), new Vector2(PageWidth / 2f - 214f, -30f), new Vector2(330f, 58f));
        Image inside = CourseUI.Panel("Inside", ai.transform, CourseUI.CardSolid);
        inside.raycastTarget = false;
        inside.pixelsPerUnitMultiplier = 32f / 11f;
        CourseUI.Stretch(inside.rectTransform, 3f, 3f, 3f, 3f);
        inside.transform.SetAsFirstSibling();
        TextMeshProUGUI aiText = ai.GetComponentInChildren<TextMeshProUGUI>();
        aiText.color = CourseUI.Forest;
        CourseUI.Stretch(aiText.rectTransform, 52f, 14f);
        foreach (Vector2 bar in new[] { new Vector2(20f, 4f), new Vector2(4f, 20f) })
        {
            Image plus = CourseUI.Panel("Plus", ai.transform, CourseUI.Forest, false);
            plus.raycastTarget = false;
            CourseUI.Place(plus.rectTransform, new Vector2(0f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(38f, 0f), bar);
        }
        HoverTip.Add(ai, "Let the game lay a new course for you on any map, with the length and type you choose. AI courses are not saved.");

        // Search, how many courses are listed, and the community's newest
        searchField = CourseUI.Input("Search", mapSelectPanel.transform, "Search for a course, a map or a player...", 40, _ => PopulateMapList());
        CourseUI.Place((RectTransform)searchField.transform, Top, new Vector2(0f, 1f), new Vector2(FromLeft(ListLeft), -122f), new Vector2(950f, 56f));
        HoverTip.Add(searchField, "Search for a course by its name, its maker or its map.");
        countText = CourseUI.Text("Course count", mapSelectPanel.transform, "", 22, CourseUI.InkMuted, FontStyles.Normal, TextAlignmentOptions.Center);
        CourseUI.Place(countText.rectTransform, Top, new Vector2(0f, 1f), new Vector2(FromLeft(ListLeft + 960f), -122f), new Vector2(190f, 56f));
        countText.enableWordWrapping = false;
        Button refresh = CourseUI.Button("Refresh", mapSelectPanel.transform, "Refresh", CourseUI.ButtonKind.Light, () => FetchCommunity(true), 24);
        CourseUI.Place((RectTransform)refresh.transform, Top, new Vector2(1f, 1f), new Vector2(PageWidth / 2f - 40f, -122f), new Vector2(150f, 56f));
        HoverTip.Add(refresh, "Fetch the newest community courses again.");

        statusText = CourseUI.Text("Course status", mapSelectPanel.transform, "", 26, CourseUI.InkMuted, FontStyles.Italic, TextAlignmentOptions.Top);
        CourseUI.Place(statusText.rectTransform, Top, new Vector2(0.5f, 1f), new Vector2(FromLeft(ListLeft) + 658f, -250f), new Vector2(1100f, 120f));
        PaintFilters();
    }

    static readonly Vector2 Top = new Vector2(0.5f, 1f);

    // Pixels from the page's left edge to its middle, which everything is placed from: the page is wider on a wide screen
    static float FromLeft(float x) => x - PageWidth / 2f;

    // The lobby's page has its heading and Close button in the scene, single player's in code: both placed the same
    void HeadingAndClose()
    {
        foreach (Transform child in mapSelectPanel.transform)
        {
            Button close = child.GetComponent<Button>();
            if (close != null)
            {
                CourseUI.Place((RectTransform)child, Top, new Vector2(1f, 1f), new Vector2(PageWidth / 2f - 40f, -30f), new Vector2(150f, 58f));
                CourseUI.SetButtonColor(close, CourseUI.ButtonKind.Light);
                continue;
            }
            TextMeshProUGUI found = child.GetComponent<TextMeshProUGUI>();
            if (found == null) continue;
            heading = found;
            headingText = found.text;
            heading.fontSize = 48;
            heading.alignment = TextAlignmentOptions.MidlineLeft;
            CourseUI.Place(heading.rectTransform, Top, new Vector2(0f, 1f), new Vector2(FromLeft(48f), -26f), new Vector2(760f, 66f));
        }
    }

    // The panel on the left: whose courses, what terrain, what kind of race and on which map
    void BuildSide()
    {
        Image side = CourseUI.Panel("Filters", mapSelectPanel.transform, CourseUI.Hex("ECE3C9"));
        side.pixelsPerUnitMultiplier = 32f / 22f;
        RectTransform rect = side.rectTransform;
        rect.anchorMin = new Vector2(0.5f, 0f);
        rect.anchorMax = new Vector2(0.5f, 1f);
        rect.pivot = new Vector2(0f, 0.5f);
        rect.offsetMin = new Vector2(FromLeft(40f), 30f);
        rect.offsetMax = new Vector2(FromLeft(40f) + SideWidth, -122f);

        float y = -24f;
        SideHeading(rect, "COURSES", ref y);
        AddTab(rect, Filter.All, "All", ref y);
        AddTab(rect, Filter.Mine, "My courses", ref y);
        AddTab(rect, Filter.Community, "Community", ref y);
        y -= 18f;

        SideHeading(rect, "TERRAIN", ref y);
        Segments(rect, "TERRAIN", ref y, new[] { "All", "Forest", "Sprint" }, () => terrain, i => terrain = i);
        SideHeading(rect, "RACE", ref y);
        Segments(rect, "RACE", ref y, new[] { "All", "Individual", "Relay" }, () => race, i => race = i);
        // For a leg of the relay in 3D there is nothing to choose here (2026-12-31, Anders: no relay courses there)
        raceChoices = rect.Find("RACE choices").gameObject;
        legNote = CourseUI.Text("Leg note", rect, "Individual only: a leg has no forks", 18, CourseUI.InkMuted, FontStyles.Normal, TextAlignmentOptions.MidlineLeft);
        SidePlace(legNote, y + 50f + 24f, 50f);

        SideHeading(rect, "MAP", ref y);
        Button map = Shaped("Map", rect, "All maps", 23, 14f, OpenMaps);
        mapFrame = map.GetComponent<Image>();
        SidePlace(map, y, 62f);
        Image inside = CourseUI.Panel("Inside", map.transform, Color.white);
        inside.raycastTarget = false;
        inside.pixelsPerUnitMultiplier = 32f / 12f;
        CourseUI.Stretch(inside.rectTransform, 2f, 2f, 2f, 2f);
        inside.transform.SetAsFirstSibling();
        mapPicture = CourseUI.Rect("Picture", map.transform).gameObject.AddComponent<RawImage>();
        mapPicture.raycastTarget = false;
        CourseUI.Place(mapPicture.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(10f, 0f), new Vector2(44f, 44f));
        mapName = map.GetComponentInChildren<TextMeshProUGUI>();
        mapName.alignment = TextAlignmentOptions.MidlineLeft;
        mapName.enableWordWrapping = false;
        foreach (float turn in new[] { 45f, -45f })     // a drawn arrow: the game's font has none
        {
            Image arrow = CourseUI.Panel("Arrow", map.transform, CourseUI.InkMuted, false);
            arrow.raycastTarget = false;
            CourseUI.Place(arrow.rectTransform, new Vector2(1f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-24f + (turn > 0f ? 4.5f : -4.5f), 0f), new Vector2(15f, 3.5f));
            arrow.rectTransform.localRotation = Quaternion.Euler(0f, 0f, turn);
        }
        HoverTip.Add(map, "List only the courses on one map.");
        y -= 62f + 24f;

        Button clear = CourseUI.Button("Clear filters", rect, "Clear filters", CourseUI.ButtonKind.Light, ClearFilters, 22);
        clear.GetComponent<Image>().color = new Color(1f, 1f, 1f, 0.001f);
        SidePlace(clear, y, 48f);
        clearText = clear.GetComponentInChildren<TextMeshProUGUI>();
        HoverTip.Add(clear, "List all courses again.");
        y -= 48f + 30f;

        // Give a private map to players in the lobby to keep (MapGifts, 2026-12-31): only in a lobby, with one to give
        shareMap = Shaped("Share map", rect, "Share a private map", 22, 14f, () => MapSharePopup.Open(mapId));
        SidePlace(shareMap, y, 56f);
        HoverTip.Add(shareMap, "Give one of your private maps to players in this lobby, so they can make courses on it and race it. Locked or Open: you choose.");
        mapSelectPanel.transform.Find("Filters").SetSiblingIndex(1);    // (behind the rest, over the click catcher)
    }

    static void SidePlace(Component what, float y, float height)
        => CourseUI.Place((RectTransform)what.transform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(24f, y), new Vector2(SideInside, height));

    static void SideHeading(Transform parent, string text, ref float y)
    {
        TextMeshProUGUI heading = CourseUI.Text("Heading " + text, parent, text, 18, CourseUI.InkMuted, FontStyles.Bold, TextAlignmentOptions.MidlineLeft);
        heading.characterSpacing = 6f;
        SidePlace(heading, y, 26f);
        y -= 26f + 8f;
    }

    // A button with softly rounded corners instead of the round pill (ButtonShape leaves it as it is)
    static Button Shaped(string name, Transform parent, string text, float fontSize, float radius, UnityEngine.Events.UnityAction onClick)
    {
        Button button = CourseUI.Button(name, parent, text, CourseUI.ButtonKind.Light, onClick, fontSize);
        button.gameObject.AddComponent<KeepShape>();
        Image image = button.GetComponent<Image>();
        if (CourseUI.Skin != null && CourseUI.Skin.rounded != null) image.sprite = CourseUI.Skin.rounded;
        image.pixelsPerUnitMultiplier = 32f / radius;
        return button;
    }

    void AddTab(Transform parent, Filter which, string label, ref float y)
    {
        Button tab = Shaped("Tab " + label, parent, label, 24, 12f, () =>
        {
            filter = which;
            PopulateMapList();
        });
        SidePlace(tab, y, 50f);
        y -= 54f;
        TextMeshProUGUI text = tab.GetComponentInChildren<TextMeshProUGUI>();
        text.alignment = TextAlignmentOptions.MidlineLeft;
        CourseUI.Stretch(text.rectTransform, 18f, 60f);
        TextMeshProUGUI count = CourseUI.Text("Count", tab.transform, "", 20, CourseUI.InkMuted, FontStyles.Normal, TextAlignmentOptions.MidlineRight);
        CourseUI.Stretch(count.rectTransform, 200f, 18f);
        count.enableWordWrapping = false;
        tabCounts[which] = count;
        HoverTip.Add(tab, which == Filter.All ? "Every course: yours and the community's."
            : which == Filter.Mine ? "Only the courses you have made yourself."
            : "Courses that other players have made and shared.");
        tabs[which] = tab;
    }

    // Three choices side by side where one is always chosen
    void Segments(Transform parent, string what, ref float y, string[] names, Func<int> chosen, Action<int> choose)
    {
        Image strip = CourseUI.Panel(what + " choices", parent, Color.white);
        strip.pixelsPerUnitMultiplier = 32f / 14f;
        SidePlace(strip, y, 50f);
        y -= 50f + 24f;
        float[] widths = { 0.25f, 0.43f, 0.32f };
        float x = 4f, room = SideInside - 8f;
        for (int i = 0; i < names.Length; i++)
        {
            int index = i;
            Button button = Shaped(names[i], strip.transform, names[i], 21, 11f, () => { choose(index); PopulateMapList(); });
            CourseUI.Place((RectTransform)button.transform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(x, 0f), new Vector2(room * widths[i], 42f));
            TextMeshProUGUI text = button.GetComponentInChildren<TextMeshProUGUI>();
            CourseUI.Stretch(text.rectTransform);
            x += room * widths[i];
            paintFilters.Add(() =>
            {
                bool on = chosen() == index;
                HoverFill.Paint(button, on);
                text.color = on ? Color.white : CourseUI.Ink;
            });
        }
    }

    bool AnyFilter => filter != Filter.All || mapId != null || terrain != 0 || race != 0 && forLeg == null || (searchField != null && searchField.text.Length > 0);

    void ClearFilters()
    {
        filter = Filter.All;
        mapId = null;
        terrain = race = 0;
        if (searchField != null) searchField.SetTextWithoutNotify("");
        PopulateMapList();
    }

    void PaintFilters()
    {
        foreach (var pair in tabs)
        {
            bool on = pair.Key == filter;
            HoverFill.Paint(pair.Value, on);
            pair.Value.GetComponentInChildren<TextMeshProUGUI>().color = on ? Color.white : CourseUI.Ink;
            tabCounts[pair.Key].color = on ? Color.white : CourseUI.InkMuted;
        }
        foreach (Action paint in paintFilters) paint();
        MapDefinition map = mapId != null ? MapDefinition.FindExact(mapId) : null;
        mapName.text = map != null ? map.displayName : "All maps";
        mapPicture.texture = map != null ? MapPackages.LoadThumbnail(map.GetBackground(null)) : null;
        mapPicture.enabled = mapPicture.texture != null;
        CourseUI.Stretch(mapName.rectTransform, mapPicture.enabled ? 64f : 18f, 44f);
        mapFrame.color = map != null ? CourseUI.Accent : CourseUI.FieldBorder;
        clearText.color = AnyFilter ? CourseUI.Danger : CourseUI.Hex("5B7563", 0.45f);
        if (shareMap != null) shareMap.gameObject.SetActive(forLeg == null && MapGifts.CanGiveNow());
    }

    // The maps that have courses (with the other filters as they are), most courses first
    void OpenMaps()
    {
        var counts = new Dictionary<string, int>();
        int all = 0;
        foreach (var entry in Listed(filter, false))
        {
            all++;
            counts[entry.course.mapId] = (counts.TryGetValue(entry.course.mapId, out int n) ? n : 0) + 1;
        }
        // (the chosen one also when nothing on it is left)
        if (mapId != null && !counts.ContainsKey(mapId)) counts[mapId] = 0;
        MapFilterDropdown.Open((RectTransform)mapFrame.transform, counts, all, mapId, id =>
        {
            mapId = id;
            PopulateMapList();
        });
    }

    // The course pictures are made when their card comes into sight (a long community list made them all at once,
    // which froze the screen), a few each frame. A picture that was thrown out of CourseThumbnail's store to save
    // memory is made again when its card is seen.
    readonly List<(RawImage picture, CourseData course)> pictures = new List<(RawImage, CourseData)>();
    readonly Vector3[] corners = new Vector3[4];
    ScrollRect listScroll;

    void LateUpdate()
    {
        if (waiting.Count == 0 || mapSelectPanel == null || !mapSelectPanel.activeInHierarchy) return;
        if (listScroll == null) listScroll = mapListParent.GetComponentInParent<ScrollRect>(true);
        RectTransform view = listScroll != null && listScroll.viewport != null ? listScroll.viewport
            : listScroll != null ? (RectTransform)listScroll.transform : mapListParent.parent as RectTransform;
        if (view == null) return;
        Rect seen = WorldRect(view);
        MakeCards();
        // Half a screen more above and below, so the pictures are there when they scroll in
        seen.yMin -= seen.height * 0.5f;
        seen.yMax += seen.height * 0.5f;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        foreach (var entry in pictures)
        {
            if (entry.picture == null || entry.picture.texture != null) continue;
            if (!seen.Overlaps(WorldRect(entry.picture.rectTransform))) continue;
            Texture2D thumbnail = CourseThumbnail.Get(entry.course);
            // No picture to be had (the map has none): a stand-in, so it is not tried again every frame
            entry.picture.texture = thumbnail != null ? thumbnail : Texture2D.blackTexture;
            entry.picture.enabled = thumbnail != null;
            if (watch.ElapsedMilliseconds > 8) break;   // the rest next frame
        }
    }

    Rect WorldRect(RectTransform rect)
    {
        rect.GetWorldCorners(corners);
        return Rect.MinMaxRect(corners[0].x, corners[0].y, corners[2].x, corners[2].y);
    }

    void PopulateMapList() => PopulateMapList(false);

    // stay: the list is the same one with news in it, so the player is not thrown back to its top
    void PopulateMapList(bool stay)
    {
        foreach (Transform child in mapListParent)
        {
            Destroy(child.gameObject);
        }
        pictures.Clear();
        if (listScroll == null) listScroll = mapListParent.GetComponentInParent<ScrollRect>(true);

        List<(CourseData course, string tag)> list = Listed(filter, true);
        // Only the cards that are seen are made, the others when the player scrolls to them (2026-12-27, Anders: a click
        // on a filter took long with many courses, as every card was made)
        waiting = list;
        made.Clear();
        RectTransform content = (RectTransform)mapListParent;
        int rows = (list.Count + Columns - 1) / Columns;
        content.sizeDelta = new Vector2(content.sizeDelta.x, rows == 0 ? 0f : Above + rows * RowStep + Below);
        if (listScroll != null) listScroll.StopMovement();
        content.anchoredPosition = new Vector2(0f, stay ? Mathf.Clamp(content.anchoredPosition.y, 0f, Mathf.Max(0f, content.sizeDelta.y - ViewHeight())) : 0f);
        MakeCards();
        foreach (var pair in tabCounts) pair.Value.text = (pair.Key == filter ? list.Count : Listed(pair.Key, true).Count).ToString();
        countText.text = list.Count == 1 ? "1 course" : list.Count + " courses";
        PaintFilters();
        UpdateStatus(list.Count);
    }

    // The cards' places in the list: three beside each other
    const int Columns = 3;
    const float CardWidth = 412f, CardHeight = 572f, ColumnStep = CardWidth + 26f, RowStep = CardHeight + 28f, Above = 10f, Below = 32f;
    List<(CourseData course, string tag)> waiting = new List<(CourseData, string)>();   // all that the list shows
    readonly HashSet<int> made = new HashSet<int>();                                    // which of them have a card

    float ViewHeight()
    {
        RectTransform view = listScroll == null ? null : listScroll.viewport != null ? listScroll.viewport : (RectTransform)listScroll.transform;
        return view != null && view.rect.height > 0f ? view.rect.height : 800f;
    }

    // Cards for the rows that are seen, also when the bar was dragged far down, and one row a frame of those just past
    void MakeCards()
    {
        float top = ((RectTransform)mapListParent).anchoredPosition.y - Above, height = ViewHeight();
        int first = Mathf.FloorToInt(top / RowStep), last = Mathf.FloorToInt((top + height) / RowStep);
        for (int row = first; row <= last; row++) MakeRow(row);
        for (int away = 1; away <= 2; away++)
            if (MakeRow(last + away) || MakeRow(first - away)) return;
    }

    bool MakeRow(int row)
    {
        bool any = false;
        for (int i = Mathf.Max(0, row * Columns); i < (row + 1) * Columns && i < waiting.Count; i++)
        {
            if (!made.Add(i)) continue;
            AddCard(waiting[i].course, waiting[i].tag, i);
            any = true;
        }
        return any;
    }

    // This player's own courses, read from their files when the page opens and when the community's have come
    List<CourseData> mine = new List<CourseData>();

    // The courses of one of the lists that the search and the filters let through (onMap: also the chosen map)
    List<(CourseData course, string tag)> Listed(Filter which, bool onMap)
    {
        string myId = CloudCourses.PlayerId;
        List<(CourseData course, string tag)> list = new List<(CourseData, string)>();
        // A course made by the AI only exists until another one is picked, so it is shown first while chosen
        if (which == Filter.All && IsAICourse(mapHandler.course))
            list.Add((mapHandler.course, "AI"));
        // No built-in courses are listed (the game has none to offer): only the players' own, the community's and AI courses
        if (which == Filter.All || which == Filter.Mine)
            foreach (CourseData course in mine) list.Add((course, "Yours"));
        // A course of your own is only listed as "Yours", also when it comes back from the cloud under another
        // player id (made in the Unity Editor, which signs in as its own anonymous player, or before a reinstall)
        HashSet<string> mineIds = new HashSet<string>();
        foreach (CourseData course in mine) if (!string.IsNullOrEmpty(course.id)) mineIds.Add(course.id);
        if (which == Filter.All || which == Filter.Community)
            foreach (CourseData course in CourseLibrary.Community)
                if (course.authorId != myId && !mineIds.Contains(course.id)) list.Add((course, "Community"));

        string search = searchField != null ? searchField.text : "";
        var types = new HashSet<string>();
        if (terrain != 0) types.Add(terrain == 1 ? "Forest" : "Sprint");
        if (race != 0 && forLeg == null) types.Add(race == 1 ? "Individual" : "Relay");
        list.RemoveAll(entry => onMap && mapId != null && entry.course.mapId != mapId);
        if (forLeg != null) list.RemoveAll(entry => entry.course.IsRelay());
        // Courses on a map this computer does not have (a map someone imported on their own computer)
        list.RemoveAll(entry => !MapDefinition.Exists(entry.course.mapId));
        list.RemoveAll(entry => !CourseFilter.Matches(entry.course, search, types));
        return list;
    }

    void UpdateStatus(int shown)
    {
        if (statusText == null) return;
        // In the middle of the empty page, or as a small line between the search and the cards
        statusText.fontSize = shown > 0 ? 17 : 26;
        statusText.rectTransform.anchoredPosition = new Vector2(statusText.rectTransform.anchoredPosition.x, shown > 0 ? -179f : -250f);
        if (fetching)
            statusText.text = "Looking for courses from other players...";
        else if (!string.IsNullOrEmpty(fetchError) && (filter == Filter.All || filter == Filter.Community))
            statusText.text = fetchError;
        else if (shown == 0 && filter == Filter.Mine && mine.Count == 0)
            statusText.text = "You have not made any courses yet. Make one with the Course builder in the main menu.";
        else if (shown == 0 && AnyFilter)
            statusText.text = "No courses match your choices. Press Clear filters to see them all.";
        else if (shown == 0)
            statusText.text = "No courses here yet.";
        else if (SharedMaps.Downloading != null)
            statusText.text = "Downloading the map " + SharedMaps.Downloading + " that a player shared...";
        else
            statusText.text = "";
    }

    const float PictureWidth = 384f;

    void AddCard(CourseData course, string tag, int index)
    {
        bool selected = mapHandler.course != null && mapHandler.course.id == course.id;
        Image card = CourseUI.CardPanel("Course " + course.name, mapListParent);
        card.color = CourseUI.Hex("FBF7EA");
        CourseUI.Place(card.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(10f + index % Columns * ColumnStep, -(Above + index / Columns * RowStep)), new Vector2(CardWidth, CardHeight));
        if (selected)
        {
            Outline outline = card.gameObject.AddComponent<Outline>();
            outline.effectColor = CourseUI.Accent;
            outline.effectDistance = new Vector2(5, -5);
        }

        // Map picture with the course on it
        Image frame = CourseUI.Panel("Picture", card.transform, CourseUI.CardSolid);
        CourseUI.Place(frame.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0, -14), new Vector2(PictureWidth, PictureWidth / CourseThumbnail.CardAspect));
        frame.gameObject.AddComponent<RectMask2D>();
        // The picture itself is made when the card comes into sight (LateUpdate)
        RawImage picture = CourseUI.Rect("Map", frame.transform).gameObject.AddComponent<RawImage>();
        picture.raycastTarget = false;
        picture.enabled = false;
        CourseUI.Stretch(picture.rectTransform);
        pictures.Add((picture, course));

        Color tagColor = tag == "Built-in" ? CourseUI.Forest : tag == "Yours" ? CourseUI.Accent : tag == "AI" ? (Color)CourseRenderer.CoursePurple : CourseUI.Ink;
        Image tagPill = CourseUI.Panel("Tag", card.transform, tagColor);
        if (CourseUI.Skin != null && CourseUI.Skin.pill != null) tagPill.sprite = CourseUI.Skin.pill;
        CourseUI.Place(tagPill.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(28, -28), new Vector2(150, 40));
        TextMeshProUGUI tagText = CourseUI.Text("Text", tagPill.transform, tag, 20, Color.white, FontStyles.Bold, TextAlignmentOptions.Center);
        CourseUI.Stretch(tagText.rectTransform);

        // Name, maker and map on a line each: the map was the last of a row too long for the card
        const float Left = 20f, Wide = 372f;
        TextMeshProUGUI Line(string name, string text, float size, Color color, FontStyles style, float x, float y, float width)
        {
            TextMeshProUGUI line = CourseUI.Text(name, card.transform, text, size, color, style, TextAlignmentOptions.MidlineLeft);
            CourseUI.Place(line.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(x, y), new Vector2(width, size + 10f));
            line.enableWordWrapping = false;
            return line;
        }
        Line("Name", course.name, 28, CourseUI.Ink, FontStyles.Bold, Left, -336f, Wide);
        Line("Author", "by " + (string.IsNullOrEmpty(course.author) ? "Unknown" : course.author), 21, CourseUI.InkMuted, FontStyles.Normal, Left, -374f, Wide);
        MapDefinition map = MapDefinition.Find(course.mapId);
        Image dot = CourseUI.Panel("Dot", card.transform, CourseUI.Accent);
        if (CourseUI.Skin != null && CourseUI.Skin.pill != null) dot.sprite = CourseUI.Skin.pill;
        dot.type = Image.Type.Simple;
        CourseUI.Place(dot.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(Left + 1f, -418f), new Vector2(13f, 13f));
        Line("Map", map != null ? map.displayName : "", 22, CourseUI.Ink, FontStyles.Bold, Left + 24f, -408f, Wide - 24f);

        float at = Left;
        foreach (string word in new[] { course.IsSprint() ? "Sprint" : "Forest", course.IsRelay() ? course.AnyForks() ? "Forked relay" : "Relay" : "Individual" })
        {
            Image chip = CourseUI.Panel("Chip " + word, card.transform, CourseUI.Hex("E4DDC2"));
            chip.pixelsPerUnitMultiplier = 32f / 9f;
            float width = word.Length * 9.5f + 24f;
            CourseUI.Place(chip.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(at, -450f), new Vector2(width, 32f));
            TextMeshProUGUI chipText = CourseUI.Text("Text", chip.transform, word, 17, CourseUI.Ink, FontStyles.Bold, TextAlignmentOptions.Center);
            CourseUI.Stretch(chipText.rectTransform);
            chipText.enableWordWrapping = false;
            at += width + 8f;
        }
        string facts = (course.IsRelay() ? course.legs + " legs" : course.controls.Count + " controls") + "  ·  " + course.LengthText();
        TextMeshProUGUI details = Line("Details", facts, 18, CourseUI.Ink, FontStyles.Normal, at, -452f, Left + Wide - at);
        details.alignment = TextAlignmentOptions.MidlineRight;
        details.enableAutoSizing = true;
        details.fontSizeMin = 13f;
        details.fontSizeMax = 18f;

        Button choose = CourseUI.Button("Choose", card.transform, selected ? "Chosen" : "Choose",
            selected ? CourseUI.ButtonKind.Secondary : CourseUI.ButtonKind.Primary,
            () => SelectCourse(course), 24);
        CourseUI.Place((RectTransform)choose.transform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0, 16), new Vector2(PictureWidth, 54));
    }

    public static bool IsAICourse(CourseData course)
    {
        return course != null && course.id != null && course.id.StartsWith("ai-");
    }

    void OpenAICourse()
    {
        AICoursePanel.Open(mapSelectPanel.transform, SelectCourse);
    }

    // A course for something else than the lobby's own: a leg of the relay in 3D (RunRelayWindow). then: with the course, or null
    // when the page was closed without one
    System.Action<CourseData> forLeg;
    int legNumber;

    public void OpenForLeg(int leg, System.Action<CourseData> then)
    {
        forLeg = then;
        legNumber = leg + 1;
        ShowPanel();
    }

    public void SelectCourse(CourseData course)
    {
        if (forLeg != null)
        {
            string problem = course.IsRelay() ? "A relay course cannot be a leg. Choose an individual course." : null;
            if (problem != null)
            {
                UIToast.Show(problem);
                return;
            }
            System.Action<CourseData> then = forLeg;
            forLeg = null;
            mapSelectPanel.SetActive(false);
            then(course);
            return;
        }
        mapHandler.Select(course);
        Debug.Log($"Course selected: {course.name} by {course.author}");
        mapSelectPanel.SetActive(false);
    }

    async void FetchCommunity(bool force)
    {
        // At most every 5 minutes unless Refresh is pressed: every fetch counts against Unity Cloud's free reads
        if (fetching || (!force && Time.unscaledTime - lastFetch < 300f))
        {
            return;
        }
        fetching = true;
        fetchError = null;
        UpdateStatus(1);
        try
        {
            CourseLibrary.SetCommunity(await CloudCourses.FetchCommunityAsync());
        }
        catch (Exception e)
        {
            Debug.LogWarning("MapSelectUI: could not fetch community courses: " + e);
            fetchError = CloudCourses.Describe(e);
        }
        fetching = false;
        lastFetch = Time.unscaledTime;
        if (this != null && mapSelectPanel.activeSelf)
        {
            mine = CourseLibrary.Mine();
            PopulateMapList(true);
        }
    }

    // "Where did you start?" has no course: there the maps are chosen instead (2026-12-29). True: that was opened
    public System.Func<bool> instead;

    public void OpenPanel()
    {
        if (instead != null && instead()) return;
        forLeg = null;
        ShowPanel();
    }

    void ShowPanel()
    {
        mapSelectPanel.SetActive(true);
        if (heading != null) heading.text = forLeg != null ? "Choose course for leg " + legNumber : headingText;
        if (raceChoices != null) raceChoices.SetActive(forLeg == null);
        if (legNote != null) legNote.gameObject.SetActive(forLeg != null);
        // (a map that is no longer on this computer is no filter)
        if (mapId != null && !MapDefinition.Exists(mapId)) mapId = null;
        mine = CourseLibrary.Mine();
        PopulateMapList();
        FetchCommunity(false);
    }

    public void ClosePanel()
    {
        MapFilterDropdown.CloseOpen();
        mapSelectPanel.SetActive(false);
        System.Action<CourseData> then = forLeg;
        forLeg = null;
        then?.Invoke(null);
    }
}
