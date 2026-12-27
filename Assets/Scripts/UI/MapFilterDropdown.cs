using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

// A button that keeps its softly rounded corners (ButtonShape makes every other button a round pill)
public class KeepShape : MonoBehaviour { }

// The background of a choice in the course page's left panel: orange when chosen, else nothing until the mouse is over
// it, then a light grey (2026-12-27, Anders)
public class HoverFill : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    static readonly Color None = new Color(1f, 1f, 1f, 0.001f), Over = new Color(0.12f, 0.24f, 0.17f, 0.13f);
    bool chosen, over;
    Image image;

    public static void Paint(Button button, bool chosen)
    {
        HoverFill fill = button.GetComponent<HoverFill>();
        if (fill == null)
        {
            fill = button.gameObject.AddComponent<HoverFill>();
            fill.image = button.GetComponent<Image>();
        }
        fill.chosen = chosen;
        fill.Show();
    }

    public void OnPointerEnter(PointerEventData eventData) { over = true; Show(); }
    public void OnPointerExit(PointerEventData eventData) { over = false; Show(); }
    void OnDisable() { over = false; if (image != null) Show(); }

    void Show() => image.color = chosen ? CourseUI.Accent : over ? Over : None;
}

// The list of maps beside the course page's map filter: every map that has courses, with its picture and how many,
// and a search for its name. One click chooses a map and closes the list.
public class MapFilterDropdown : MonoBehaviour
{
    const float PanelWidth = 440f, RowHeight = 62f, ListHeight = 460f;
    const float Beside = 38f;     // from the button's right edge past the panel that it lies in

    static MapFilterDropdown open;

    RectTransform content;
    readonly List<MapDefinition> maps = new List<MapDefinition>();
    Dictionary<string, int> counts;
    int all;
    string chosen;
    Action<string> choose;
    string search = "";

    // counts: the maps to list and their courses. choose gets the map's id, or null for all maps.
    public static void Open(RectTransform button, Dictionary<string, int> counts, int all, string chosen, Action<string> choose)
    {
        CloseOpen();
        GameObject go = new GameObject("Map filter", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        Canvas canvas = go.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 200;
        ScreenSettings.Fit(go.GetComponent<CanvasScaler>());
        open = go.AddComponent<MapFilterDropdown>();
        open.counts = counts;
        open.all = all;
        open.chosen = chosen;
        open.choose = choose;
        foreach (string id in counts.Keys)
        {
            MapDefinition map = MapDefinition.FindExact(id);
            if (map != null) open.maps.Add(map);
        }
        open.maps.Sort((a, b) => counts[a.id] != counts[b.id] ? counts[b.id].CompareTo(counts[a.id])
            : string.Compare(a.displayName, b.displayName, StringComparison.CurrentCultureIgnoreCase));
        open.Build(button);
    }

    public static void CloseOpen()
    {
        if (open != null) open.Close();
    }

    void Build(RectTransform opener)
    {
        Image outside = CourseUI.Panel("Outside", transform, new Color(0f, 0f, 0f, 0.001f), false);
        CourseUI.Stretch(outside.rectTransform);
        Button outsideButton = outside.gameObject.AddComponent<Button>();
        outsideButton.transition = Selectable.Transition.None;
        outsideButton.onClick.AddListener(Close);

        const float Height = 16f + 54f + 10f + ListHeight + 16f;
        Image card = CourseUI.Panel("Panel", transform, CourseUI.Hex("FFFDF8"));
        card.gameObject.AddComponent<ClickCatcher>();
        Shadow shadow = card.gameObject.AddComponent<Shadow>();
        shadow.effectColor = CourseUI.Hex("1F3D2B", 0.45f);
        shadow.effectDistance = new Vector2(0f, -8f);

        // To the right of the button, over the cards, so all the filters stay in sight (2026-12-27, Anders), and kept
        // inside the screen
        Vector3[] corners = new Vector3[4];
        opener.GetWorldCorners(corners);
        Canvas parentCanvas = opener.GetComponentInParent<Canvas>();
        if (parentCanvas != null) parentCanvas = parentCanvas.rootCanvas;
        Camera cam = parentCanvas != null && parentCanvas.renderMode != RenderMode.ScreenSpaceOverlay ? parentCanvas.worldCamera : null;
        Vector2 local = ScreenSettings.ScreenToFitted(RectTransformUtility.WorldToScreenPoint(cam, corners[2]));
        Rect r = ScreenSettings.FittedRect();
        CourseUI.Place(card.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0f, 1f),
            new Vector2(Mathf.Clamp(local.x + Beside, r.xMin + 10f, r.xMax - PanelWidth - 10f), Mathf.Max(local.y, r.yMin + Height + 10f)), new Vector2(PanelWidth, Height));

        TMP_InputField field = CourseUI.Input("Search", card.transform, "Search maps...", 40, text =>
        {
            search = text == null ? "" : text.Trim();
            Fill();
        });
        CourseUI.Place((RectTransform)field.transform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -16f), new Vector2(PanelWidth - 32f, 54f));

        content = CourseUI.ScrollList("List", card.transform, out ScrollRect scroll);
        CourseUI.Place((RectTransform)scroll.transform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -80f), new Vector2(PanelWidth - 32f, ListHeight));
        CourseUI.Column(content.gameObject, 2, new RectOffset(0, 0, 0, 0));
        FastScroll.Add(scroll)?.OnLightCard().RowsGiveWay();
        Fill();
    }

    void Fill()
    {
        for (int i = content.childCount - 1; i >= 0; i--) Destroy(content.GetChild(i).gameObject);
        int rows = 0;
        if (search.Length == 0) { AddRow(null, "All maps", "", all, null); rows++; }
        foreach (MapDefinition map in maps)
        {
            if (search.Length > 0 && (map.displayName ?? "").IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0) continue;
            AddRow(map.id, map.displayName, map.IsSprint ? "Sprint" : "Forest", counts[map.id], map);
            rows++;
        }
        if (rows > 0) return;
        TextMeshProUGUI none = CourseUI.Text("None", content, "No map with that name has courses", 22, CourseUI.InkMuted, FontStyles.Italic, TextAlignmentOptions.Center);
        CourseUI.Size(none, RowHeight);
    }

    void AddRow(string id, string name, string kind, int count, MapDefinition map)
    {
        Image row = CourseUI.Panel("Row " + name, content, Color.white);
        row.pixelsPerUnitMultiplier = 32f / 12f;
        CourseUI.Size(row, RowHeight);
        Button button = row.gameObject.AddComponent<Button>();
        button.targetGraphic = row;
        ColorBlock colors = button.colors;
        colors.normalColor = id == chosen ? CourseUI.Hex("FBE3D2") : new Color(1f, 1f, 1f, 0.001f);
        colors.highlightedColor = new Color(0.91f, 0.45f, 0.16f, 0.16f);
        colors.pressedColor = new Color(0.91f, 0.45f, 0.16f, 0.3f);
        colors.selectedColor = colors.normalColor;
        button.colors = colors;
        button.onClick.AddListener(() =>
        {
            Action<string> call = choose;
            Close();
            call?.Invoke(id);
        });

        RawImage picture = CourseUI.Rect("Picture", row.transform).gameObject.AddComponent<RawImage>();
        picture.raycastTarget = false;
        picture.texture = map != null ? MapPackages.LoadThumbnail(map.GetBackground(null)) : null;
        if (picture.texture == null) picture.color = CourseUI.Hex("ECE3C9");
        CourseUI.Place(picture.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(10f, 0f), new Vector2(48f, 46f));

        TextMeshProUGUI title = CourseUI.Text("Name", row.transform, name, 23, CourseUI.Ink, FontStyles.Bold, TextAlignmentOptions.MidlineLeft);
        title.enableWordWrapping = false;
        title.overflowMode = TextOverflowModes.Ellipsis;
        CourseUI.Stretch(title.rectTransform, 72f, 64f, kind.Length > 0 ? 5f : 0f, kind.Length > 0 ? 26f : 0f);
        if (kind.Length > 0)
        {
            TextMeshProUGUI under = CourseUI.Text("Kind", row.transform, kind, 17, CourseUI.InkMuted, FontStyles.Normal, TextAlignmentOptions.MidlineLeft);
            CourseUI.Stretch(under.rectTransform, 72f, 64f, 34f, 5f);
        }
        TextMeshProUGUI number = CourseUI.Text("Count", row.transform, count.ToString(), 20, CourseUI.InkMuted, FontStyles.Normal, TextAlignmentOptions.MidlineRight);
        CourseUI.Stretch(number.rectTransform, 310f, 14f);
    }

    public void Close()
    {
        if (open == this) open = null;
        Destroy(gameObject);
    }
}
