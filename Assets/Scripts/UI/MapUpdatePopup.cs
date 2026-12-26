using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// Asked when the game starts (2026-12-03, Anders): when maps on this computer were built before the game's latest map
// rules (walls, heights, tunnels, ramps ...), a window says an update has come and the maps should be updated to
// match it, with Update maps and Cancel. Update builds them again one at a time (MapUpdates) in a loading window that
// shows the download and the building, then says when it is done. Cancel: the old maps are used as before, and the
// question comes again at the next start, every start, until the maps are updated.
public class MapUpdatePopup : MonoBehaviour
{
    static bool askedThisRun;

    List<MapUpdates.Outdated> maps;
    bool shown;
    bool updating;
    RectTransform card;
    MapUpdates.Progress progress;
    float startedAt;

    // Progress window parts
    TextMeshProUGUI mapLine, stepLine, timeLine;
    RectTransform fill;

    // Called by the main menu: once per game start
    public static void AskOnce()
    {
        if (askedThisRun) return;
        askedThisRun = true;
        new GameObject("Map update question").AddComponent<MapUpdatePopup>();
    }

    IEnumerator Start()
    {
        // The game's own update first: while it is being looked for (at most a few seconds) nothing is asked, and when
        // a new version is on its way the maps wait for it (it may have newer map rules still)
        float until = Time.unscaledTime + 15f;
        while (GameUpdater.CheckingForUpdate && Time.unscaledTime < until) yield return null;
        if (GameUpdater.GameUpdateComing)
        {
            Destroy(gameObject);
            yield break;
        }
        yield return new WaitForSecondsRealtime(0.5f);   // the main menu shows first
        maps = MapUpdates.Find();
        if (maps.Count == 0)
        {
            Destroy(gameObject);
            yield break;
        }
        Debug.Log("MapUpdatePopup: " + maps.Count + " map(s) built with older map rules than " + MapImport.SymbolRules.RulesVersion);
        BuildWindow();
        ShowQuestion();
        shown = true;
    }

    void OnDestroy()
    {
        // Left the main menu before the question could be shown: ask the next time it opens
        if (!shown) askedThisRun = false;
    }

    // ---- Window ----

    void BuildWindow()
    {
        Canvas canvas = gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 220;   // over the menus, under the game updater's corner (240)
        ScreenSettings.Fit(gameObject.AddComponent<CanvasScaler>());
        gameObject.AddComponent<GraphicRaycaster>();

        Image dim = CourseUI.Panel("Dim", transform, new Color(0f, 0f, 0f, 0.55f), false);
        CourseUI.Stretch(dim.rectTransform);
        dim.raycastTarget = true;   // nothing behind can be clicked while the window is up

        Image panel = CourseUI.CardPanel("Card", transform);
        card = panel.rectTransform;
        CourseUI.Place(card, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(800, 400));
        panel.gameObject.AddComponent<ClickCatcher>();
        OutsideClick.Add(dim.transform, card, () => { if (!updating) Destroy(gameObject); });
        CourseUI.Column(panel.gameObject, 14, new RectOffset(40, 40, 32, 32));
        ContentSizeFitter fitter = panel.gameObject.AddComponent<ContentSizeFitter>();
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
    }

    void Clear()
    {
        mapLine = stepLine = timeLine = null;
        fill = null;
        for (int i = card.childCount - 1; i >= 0; i--) Destroy(card.GetChild(i).gameObject);
    }

    TextMeshProUGUI Line(string name, string text, float size, Color color, FontStyles style = FontStyles.Normal,
        TextAlignmentOptions align = TextAlignmentOptions.TopLeft)
    {
        TextMeshProUGUI t = CourseUI.Text(name, card, text, size, color, style, align);
        t.textWrappingMode = TextWrappingModes.Normal;
        return t;
    }

    RectTransform ButtonRow()
    {
        RectTransform row = CourseUI.Rect("Buttons", card);
        CourseUI.Row(row.gameObject, 16, new RectOffset(0, 0, 14, 0)).childForceExpandWidth = true;
        CourseUI.Size(row, 74);
        return row;
    }

    // ---- 1. The question ----

    void ShowQuestion()
    {
        Clear();
        Line("Title", "Update your maps", 40, CourseUI.Ink, FontStyles.Bold);
        Line("Why", "O-Manager has been updated with new rules for how maps are built: walls and fences, heights, bridges "
                    + "and tunnels in 3D. " + (maps.Count == 1 ? "This map was" : "These " + maps.Count + " maps were")
                    + " built before the update and should be built again so " + (maps.Count == 1 ? "it matches" : "they match") + " it:",
            22, CourseUI.InkMuted);

        var list = new StringBuilder();
        const int Shown = 8;
        for (int i = 0; i < maps.Count && i < Shown; i++)
        {
            if (i > 0) list.Append('\n');
            list.Append("•  ").Append(maps[i].Name);
            if (maps[i].Shared) list.Append("  <color=#5B7563><size=85%>(shared by a player: downloaded again)</size></color>");
        }
        if (maps.Count > Shown) list.Append("\n•  and ").Append(maps.Count - Shown).Append(" more");
        Line("Maps", list.ToString(), 24, CourseUI.Ink, FontStyles.Bold);

        Line("Note", "It takes a little while for each map, a few minutes for a big town. After that a race on them starts quickly. If you "
                     + "cancel, you play with the old maps as before, and the game asks again the next time it starts.", 20, CourseUI.InkMuted);

        RectTransform row = ButtonRow();
        Button cancel = CourseUI.Button("Cancel", row, "Cancel", CourseUI.ButtonKind.Light, () => Destroy(gameObject), 24);
        CourseUI.Size(cancel, -1, -1, 1);
        Button update = CourseUI.Button("Update", row, maps.Count == 1 ? "Update map" : "Update maps", CourseUI.ButtonKind.Primary, StartUpdate, 24);
        CourseUI.Size(update, -1, -1, 1);
    }

    // ---- 2. Updating ----

    async void StartUpdate()
    {
        if (updating) return;
        updating = true;
        DontDestroyOnLoad(gameObject);   // the work goes on even if the scene changes (it cannot be clicked away)
        progress = new MapUpdates.Progress { count = maps.Count };
        startedAt = Time.unscaledTime;
        ShowProgress();
        MapUpdates.Result result;
        try
        {
            result = await MapUpdates.UpdateAsync(maps, progress);
        }
        catch (Exception e)
        {
            Debug.LogError("MapUpdatePopup: " + e);
            result = new MapUpdates.Result();
            result.problems.Add(e.Message);
        }
        updating = false;
        if (this == null) return;
        ShowDone(result);
    }

    void ShowProgress()
    {
        Clear();
        Line("Title", maps.Count == 1 ? "Updating the map" : "Updating the maps", 40, CourseUI.Ink, FontStyles.Bold);

        RectTransform spin = CourseUI.Rect("Spinner holder", card);
        CourseUI.Size(spin, 96);
        LoadingSpinner.Add(spin, new Vector2(0.5f, 0.5f), Vector2.zero, 32f, 11f);

        mapLine = Line("Map", "", 26, CourseUI.Ink, FontStyles.Bold, TextAlignmentOptions.Center);
        stepLine = Line("Step", "", 22, CourseUI.InkMuted, FontStyles.Normal, TextAlignmentOptions.Center);

        // The bar: all the maps together
        RectTransform bar = CourseUI.Rect("Bar", card);
        CourseUI.Size(bar, 26);
        Image back = CourseUI.Panel("Back", bar, CourseUI.FieldBorder);
        CourseUI.Stretch(back.rectTransform);
        Image front = CourseUI.Panel("Fill", bar, CourseUI.Accent);
        fill = front.rectTransform;
        fill.anchorMin = Vector2.zero;
        fill.anchorMax = new Vector2(0f, 1f);
        fill.offsetMin = fill.offsetMax = Vector2.zero;

        timeLine = Line("Time", "", 18, CourseUI.InkMuted, FontStyles.Normal, TextAlignmentOptions.Center);
        Line("Wait", "Please leave the game open until it is done.", 18, CourseUI.InkMuted, FontStyles.Italic, TextAlignmentOptions.Center);
        UpdateProgress();
    }

    void Update()
    {
        if (updating) UpdateProgress();
    }

    void UpdateProgress()
    {
        if (progress == null || mapLine == null) return;
        int index = Mathf.Min(progress.index, progress.count - 1);
        mapLine.text = (progress.count > 1 ? "Map " + (index + 1) + " of " + progress.count + ": " : "") + progress.mapName;
        string step = progress.step;
        stepLine.text = (string.IsNullOrEmpty(step) ? "Working" : step) + " ...  " + Mathf.RoundToInt(Mathf.Clamp01(progress.share) * 100) + " %";
        float overall = progress.Overall;
        fill.anchorMax = new Vector2(Mathf.Max(0.02f, overall), 1f);
        int seconds = Mathf.FloorToInt(Time.unscaledTime - startedAt);
        timeLine.text = Mathf.RoundToInt(overall * 100) + " % of all   ·   "
                        + (seconds < 60 ? seconds + " s" : seconds / 60 + " min " + (seconds % 60).ToString("00") + " s");
    }

    // ---- 3. Done ----

    void ShowDone(MapUpdates.Result result)
    {
        Clear();
        bool allGood = result.problems.Count == 0;
        Line("Title", allGood ? "Your maps are up to date" : "Some maps could not be updated", 40,
            allGood ? CourseUI.Forest : CourseUI.Danger, FontStyles.Bold);

        var text = new StringBuilder();
        if (result.updated > 0)
            text.Append(result.updated == 1 ? "1 map was built again" : result.updated + " maps were built again").Append(" with the new rules.");
        if (result.removed > 0)
            text.Append(text.Length > 0 ? " " : "").Append(result.removed == 1 ? "1 shared map is" : result.removed + " shared maps are")
                .Append(" no longer shared by anyone, so the old copy was removed.");
        if (text.Length == 0 && allGood) text.Append("Nothing needed to be done.");
        Line("Summary", text.ToString(), 24, CourseUI.Ink);

        if (!allGood)
        {
            var problems = new StringBuilder();
            for (int i = 0; i < result.problems.Count && i < 6; i++)
            {
                if (i > 0) problems.Append('\n');
                problems.Append("•  ").Append(result.problems[i]);
            }
            if (result.problems.Count > 6) problems.Append("\n•  and ").Append(result.problems.Count - 6).Append(" more");
            Line("Problems", problems.ToString(), 20, CourseUI.Danger);
            Line("Again", "The game asks about these again the next time it starts. You can also open the map in the course "
                          + "builder (Edit map) and press Save.", 20, CourseUI.InkMuted);
        }
#if UNITY_EDITOR
        // The game's owner builds the maps into the game from these copies
        Line("Editor", "In the Unity Editor: exit Play mode and run Tools > O-Manager > Build imported maps into the game, "
                       + "so the maps built into the game get the new rules too.", 18, CourseUI.InkMuted, FontStyles.Italic);
#endif
        RectTransform row = ButtonRow();
        Button ok = CourseUI.Button("OK", row, "OK", CourseUI.ButtonKind.Primary, () => Destroy(gameObject), 24);
        CourseUI.Size(ok, -1, -1, 1);
        // Lists of maps and courses show the new versions
        MapDefinition.Refresh();
    }
}
