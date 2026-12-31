using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// The courses of the relay in 3D, one for each leg (RunRelay, 2026-12-30). The host chooses them on the lobby's course page; the others can look.
// There is a row for every leg the largest team needs, also for those that have no course yet.
public class RunRelayWindow : MonoBehaviour
{
    static RunRelayWindow open;

    const float Wide = 1000f, RowHeight = 78f, Gap = 10f;

    ExtraMode modes;
    MapHandler first;           // null: only to look at
    Action changed;
    RectTransform list, cardRect;
    TextMeshProUGUI note;
    Button more;
    string shown;
    float next;

    public static void Open(ExtraMode modes, MapHandler first, Action changed)
    {
        if (open != null) open.Close();
        GameObject go = new GameObject("Relay courses", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        Canvas canvas = go.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 188;      // (under "Pick your team", which comes up at the same time)
        ScreenSettings.Fit(go.GetComponent<CanvasScaler>());
        open = go.AddComponent<RunRelayWindow>();
        open.modes = modes;
        open.first = first;
        open.changed = changed;
        open.Build();
    }

    void Build()
    {
        Image dim = CourseUI.Panel("Dim", transform, new Color(0f, 0f, 0f, 0.45f), false);
        CourseUI.Stretch(dim.rectTransform);
        Button outside = dim.gameObject.AddComponent<Button>();
        outside.transition = Selectable.Transition.None;
        outside.onClick.AddListener(Close);
        Image card = CourseUI.CardPanel("Card", transform);
        cardRect = card.rectTransform;
        CourseUI.Place(cardRect, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(Wide, 500f));
        card.gameObject.AddComponent<ClickCatcher>();
        CourseUI.Column(card.gameObject, 12, new RectOffset(40, 40, 30, 30));
        CourseUI.Size(CourseUI.Text("Title", card.transform, "Relay courses", 38, CourseUI.Ink, FontStyles.Bold), 50);
        CourseUI.Size(CourseUI.Text("Hint", card.transform, "One course for each leg. All teams run the same ones, and they can be on different maps.", 21, CourseUI.InkMuted), 30);
        list = CourseUI.ScrollList("Legs", card.transform, out ScrollRect scroll);
        CourseUI.Column(list.gameObject, Gap, new RectOffset(0, 0, 0, 0));
        CourseUI.Size(scroll, 100).flexibleHeight = 1;
        FastScroll.Add(scroll)?.OnLightCard();
        note = CourseUI.Text("Note", card.transform, "", 21, CourseUI.Forest, FontStyles.Bold);
        CourseUI.Size(note, 58);
        RectTransform buttons = CourseUI.Rect("Buttons", card.transform);
        CourseUI.Size(buttons, 62);
        CourseUI.Row(buttons.gameObject, 12, new RectOffset(0, 0, 0, 0)).childForceExpandWidth = true;
        if (first != null)
        {
            more = CourseUI.Button("Add a leg", buttons, "Add a leg", CourseUI.ButtonKind.Light, () => Choose(int.MaxValue), 24);
            CourseUI.Size(more, 62, 0, 1);
            HoverTip.Add(more, "More legs than runners in a team: everybody runs again, in the same order.");
        }
        CourseUI.Size(CourseUI.Button("Done", buttons, "Done", CourseUI.ButtonKind.Primary, Close, 24), 62, 0, 1);
        Fill();
    }

    void Update()
    {
        // Somebody came or left, or picked another team: more or fewer legs are needed
        if (Time.unscaledTime < next) return;
        next = Time.unscaledTime + 0.3f;
        if (RunRelay.In(LobbySettingsUI.Modes)) modes = LobbySettingsUI.Modes;
        if (first != null && !CompetitionFlow.LocalIsHost() || !RunRelay.In(LobbySettingsUI.Modes) && first == null) Close();
        else Fill();
    }

    void Fill()
    {
        List<CourseData> legs = first != null ? RunRelay.Legs(first.course) : RunRelay.Race ?? new List<CourseData>();
        int needed = RunRelay.LegsNeeded(modes), rows = Mathf.Max(needed, legs.Count);
        string text = About(ExtraModes.PlayersInLobby(), RunRelay.TeamsIn(modes), needed, legs.Count);
        string now = rows + "|" + text + "|" + string.Join("|", legs.ConvertAll(c => c.id + c.name + c.mapId));
        if (now == shown) return;
        shown = now;
        foreach (Transform child in list) Destroy(child.gameObject);
        for (int i = 0; i < rows; i++) AddRow(i, i < legs.Count ? legs[i] : null);
        note.text = text;
        note.color = legs.Count < needed ? CourseUI.Danger : CourseUI.Forest;
        if (more != null) more.interactable = legs.Count >= needed && legs.Count < RunRelay.MostLegs;
        cardRect.sizeDelta = new Vector2(Wide, 60 + 50 + 30 + 58 + 62 + 4 * 12 + Mathf.Min(6, rows) * (RowHeight + Gap));
    }

    // "5 players in 2 teams: 3 legs. In the smaller team someone runs twice."
    public static string About(int players, int teams, int needed, int legs)
    {
        string who = players + (players == 1 ? " player" : " players") + " in " + teams + " teams. ";
        if (legs < needed) return who + "The largest team has " + needed + " runners: choose " + (needed - legs) + " more " + (needed - legs == 1 ? "course." : "courses.");
        if (legs > needed) return who + legs + " legs: some run more than once, in the same order as before.";
        return who + (players % teams == 0 ? "Everybody runs one leg." : "In a smaller team someone runs twice.");
    }

    void AddRow(int leg, CourseData course)
    {
        Image row = CourseUI.Panel("Leg " + (leg + 1), list, course != null ? Color.white : new Color(1f, 1f, 1f, 0.45f));
        CourseUI.Size(row, RowHeight);
        Image badge = CourseUI.Panel("Number", row.transform, course != null ? CourseUI.Forest : CourseUI.InkMuted);
        CourseUI.Place(badge.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(16f, 0f), new Vector2(88f, 44f));
        CourseUI.Stretch(CourseUI.Text("Text", badge.transform, "Leg " + (leg + 1), 22, Color.white, FontStyles.Bold, TextAlignmentOptions.Center).rectTransform);
        string text = "<color=#5B7563>No course yet</color>";
        if (course != null)
        {
            MapDefinition map = MapDefinition.FindExact(course.mapId);
            text = "<b>" + course.name + "</b>\n<size=80%><color=#5B7563>" + (map != null ? map.displayName : "A map on its way") + "  ·  " + (course.IsSprint() ? "Sprint" : "Forest")
                + "  ·  " + course.LengthText() + "  ·  " + course.controls.Count + (course.controls.Count == 1 ? " control" : " controls") + "</color></size>";
        }
        TextMeshProUGUI about = CourseUI.Text("Course", row.transform, text, 24, CourseUI.Ink, FontStyles.Normal, TextAlignmentOptions.MidlineLeft);
        about.enableWordWrapping = false;
        about.overflowMode = TextOverflowModes.Ellipsis;
        CourseUI.Stretch(about.rectTransform, 124f, first != null ? 236f : 20f, 6f, 6f);
        if (first == null) return;
        Button choose = CourseUI.Button("Choose", row.transform, course != null ? "Change" : "Choose", course != null ? CourseUI.ButtonKind.Light : CourseUI.ButtonKind.Primary, () => Choose(leg), 22);
        CourseUI.Place((RectTransform)choose.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(course != null ? -74f : -16f, 0f), new Vector2(150f, 52f));
        if (course == null) return;
        Button gone = CourseUI.Button("Remove", row.transform, "X", CourseUI.ButtonKind.Light, () =>
        {
            RunRelay.Remove(leg, first);
            changed?.Invoke();
            Fill();
        }, 22);
        CourseUI.Place((RectTransform)gone.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-16f, 0f), new Vector2(50f, 52f));
        HoverTip.Add(gone, "Remove this leg");
    }

    // On the lobby's course page, which lies under this window: it comes back afterwards
    void Choose(int leg)
    {
        MapSelectUI page = FindFirstObjectByType<MapSelectUI>(FindObjectsInactive.Include);
        if (page == null) return;
        ExtraMode now = modes;
        MapHandler to = first;
        Action tell = changed;
        Close();
        page.OpenForLeg(course =>
        {
            if (course != null)
            {
                string problem = leg == 0 ? RunRelay.LegProblem(course, course) : RunRelay.LegProblem(course, to.course);
                if (problem != null) UIToast.Show(problem, 5f);
                else
                {
                    RunRelay.Put(leg, course, to);
                    tell?.Invoke();
                }
            }
            Open(now, to, tell);
        });
    }

    void Close()
    {
        if (open == this) open = null;
        Destroy(gameObject);
    }

    void OnDestroy()
    {
        if (open == this) open = null;
    }
}
