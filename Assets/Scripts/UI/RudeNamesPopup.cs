using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// Asked when the game starts (2027-01-01, Anders): a map or course this player has made has a name with a word that is not
// allowed (RudeNames). One at a time, with room for the new name. Later: it stays hidden for the other players, and the
// question comes again at the next start.
public class RudeNamesPopup : MonoBehaviour
{
    const float Wide = 760f;

    static bool askedThisRun;

    List<RudeNames.Found> found;
    int at;
    bool shown, working;
    RectTransform card;
    TMP_InputField field;
    TextMeshProUGUI status;
    Button later, save;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => askedThisRun = false;

    // Called by the main menu: once per game start
    public static void AskOnce()
    {
        if (askedThisRun) return;
        askedThisRun = true;
        new GameObject("Names question").AddComponent<RudeNamesPopup>();
    }

    IEnumerator Start()
    {
        // After the question about old maps, which may build the same maps again
        yield return new WaitForSecondsRealtime(1f);
        float until = Time.unscaledTime + 15f;
        while (GameUpdater.CheckingForUpdate && Time.unscaledTime < until || FindAnyObjectByType<MapUpdatePopup>() != null) yield return new WaitForSecondsRealtime(0.5f);
        found = RudeNames.Find();
        if (found.Count == 0)
        {
            shown = true;
            Destroy(gameObject);
            yield break;
        }
        BuildWindow();
        ShowNext();
        shown = true;
    }

    void OnDestroy()
    {
        // Left the main menu before the question could be shown: ask the next time it opens
        if (!shown) askedThisRun = false;
    }

    void BuildWindow()
    {
        Canvas canvas = gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 220;   // like MapUpdatePopup, which is gone by now
        ScreenSettings.Fit(gameObject.AddComponent<CanvasScaler>());
        gameObject.AddComponent<GraphicRaycaster>();
        Image dim = CourseUI.Panel("Dim", transform, new Color(0f, 0f, 0f, 0.55f), false);
        CourseUI.Stretch(dim.rectTransform);
        dim.raycastTarget = true;   // nothing behind can be clicked while the window is up
        Image panel = CourseUI.CardPanel("Card", transform);
        card = panel.rectTransform;
        CourseUI.Place(card, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(Wide, 400));
        panel.gameObject.AddComponent<ClickCatcher>();
        CourseUI.Column(panel.gameObject, 14, new RectOffset(40, 40, 32, 32));
        panel.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
    }

    TextMeshProUGUI Line(string name, string text, float size, Color color, FontStyles style = FontStyles.Normal)
    {
        TextMeshProUGUI t = CourseUI.Text(name, card, text, size, color, style, TextAlignmentOptions.TopLeft);
        t.textWrappingMode = TextWrappingModes.Normal;
        t.overflowMode = TextOverflowModes.Overflow;
        return t;
    }

    void ShowNext()
    {
        if (at >= found.Count)
        {
            Destroy(gameObject);
            return;
        }
        for (int i = card.childCount - 1; i >= 0; i--)
        {
            GameObject child = card.GetChild(i).gameObject;
            child.SetActive(false);
            Destroy(child);
        }
        RudeNames.Found one = found[at];
        string kind = one.course != null ? "course" : "map";
        Line("Title", "Change the " + kind + "'s name" + (found.Count > 1 ? "  (" + (at + 1) + " of " + found.Count + ")" : ""), 38, CourseUI.Ink, FontStyles.Bold);
        // (the name is the player's own text: no formatting in it)
        Line("Name", "\"" + CourseData.SafeText(one.Name, 60) + "\"", 26, CourseUI.Accent, FontStyles.Bold);
        bool seen = one.course != null || !one.info.isPrivate;
        Line("Why", "This name has a word in it that is not allowed. "
                    + (seen ? "Until you change it, no other player can see or use the " + kind + "."
                            : "Until you change it, you can't host a race on the map for others.")
                    + " Nothing is deleted: you still have it here.", 22, CourseUI.InkMuted);
        field = CourseUI.Input("New name", card, "New name", CourseData.MaxNameLength, _ => { if (!working) status.text = ""; });
        CourseUI.Size(field, 60);
        status = Line("Status", "", 20, CourseUI.Danger);
        CourseUI.Size(status, 52);

        RectTransform row = CourseUI.Rect("Buttons", card);
        CourseUI.Row(row.gameObject, 16, new RectOffset(0, 0, 6, 0)).childForceExpandWidth = true;
        CourseUI.Size(row, 70);
        later = CourseUI.Button("Later", row, "Later", CourseUI.ButtonKind.Light, () => { if (!working) { at++; ShowNext(); } }, 24);
        CourseUI.Size(later, -1, -1, 1);
        save = CourseUI.Button("Save", row, "Save new name", CourseUI.ButtonKind.Primary, Save, 24);
        CourseUI.Size(save, -1, -1, 1);
        field.onSubmit.AddListener(_ => Save());
        field.ActivateInputField();
    }

    void Say(string text, bool error)
    {
        status.text = text;
        status.color = error ? CourseUI.Danger : CourseUI.Forest;
    }

    async void Save()
    {
        if (working) return;
        string name = CourseData.SafeText(field.text, CourseData.MaxNameLength);
        if (name.Length == 0) { Say("Write a new name first.", true); return; }
        if (ChatFilter.RudeName(name)) { Say(ChatFilter.NameProblem, true); return; }
        working = true;
        later.interactable = save.interactable = field.interactable = false;
        Say("Saving ...", false);
        string done = null, problem = null;
        try { done = await RudeNames.RenameAsync(found[at], name); }
        catch (Exception e)
        {
            Debug.LogWarning("RudeNamesPopup: " + e);
            problem = CloudCourses.Describe(e);
        }
        if (done != null) UIToast.Show(done, 6f);
        if (this == null) return;
        working = false;
        if (done != null)
        {
            at++;
            ShowNext();
            return;
        }
        later.interactable = save.interactable = field.interactable = true;
        Say("Could not change the name: " + problem, true);
    }
}
