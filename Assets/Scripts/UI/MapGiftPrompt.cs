using System;
using System.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// Asks a player in a lobby whether to keep a private map another player gives them (MapGifts), and says what they may
// do with it: Locked or Open.
public class MapGiftPrompt : MonoBehaviour
{
    static volatile int progress;   // 0..100 while the map is saved (set from the build's worker thread)

    public static void SetProgress(float share) => progress = Mathf.Clamp(Mathf.RoundToInt(share * 100f), 0, 100);

    // answer: true = keep it; returns the build (its error, or null), or null when declined
    public static void Show(string from, PrivateMaps.Entry entry, bool open, bool hadIt, Func<bool, Task<string>> answer)
    {
        new GameObject("Map gift").AddComponent<MapGiftPrompt>().Build(from, entry, open, hadIt, answer);
    }

    Func<bool, Task<string>> answer;
    Button keepButton, noButton;
    TextMeshProUGUI note;
    bool saving;

    public static string Explain(bool open) => open
        ? "<b>Open:</b> you can make courses on it, race it alone and host lobby races on it. You can also give it to others, Locked or Open."
        : "<b>Locked:</b> you can make courses on it and race it alone, and race it in lobbies someone else hosts. You can't host a lobby race on it or give it to anyone else.";

    void Build(string from, PrivateMaps.Entry entry, bool open, bool hadIt, Func<bool, Task<string>> then)
    {
        answer = then;
        Canvas canvas = gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 230;
        ScreenSettings.Fit(gameObject.AddComponent<CanvasScaler>());
        gameObject.AddComponent<GraphicRaycaster>();

        Image dim = CourseUI.Panel("Dim", transform, new Color(0f, 0f, 0f, 0.55f), false);
        CourseUI.Stretch(dim.rectTransform);
        dim.raycastTarget = true;

        Image card = CourseUI.CardPanel("Card", transform);
        CourseUI.Place(card.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(820, 420));
        card.gameObject.AddComponent<ClickCatcher>();
        CourseUI.Column(card.gameObject, 14, new RectOffset(40, 40, 32, 32));
        card.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        CourseUI.Text("Title", card.transform, from + " wants to give you a map", 38, CourseUI.Ink, FontStyles.Bold, TextAlignmentOptions.TopLeft);
        string type = entry.mapType == "sprint" ? "Sprint" : entry.mapType == "both" ? "Forest and sprint" : "Forest";
        string owner = !string.IsNullOrEmpty(entry.ownerName) && entry.ownerName != from ? "  ·  imported by " + entry.ownerName : "";
        CourseUI.Text("Map", card.transform, entry.name + "  <size=70%><color=#5B7563>" + type + "  ·  Private" + owner + "</color></size>", 30,
            CourseUI.Ink, FontStyles.Bold, TextAlignmentOptions.TopLeft);
        TextMeshProUGUI rules = CourseUI.Text("Rules", card.transform, Explain(open), 22, CourseUI.Ink, FontStyles.Normal, TextAlignmentOptions.TopLeft);
        rules.textWrappingMode = TextWrappingModes.Normal;
        note = CourseUI.Text("Note", card.transform,
            (hadIt ? "You have this map already: this is a newer version, or gives you more. " : "")
            + "The map is saved on your computer only, never in the cloud. You can remove it in the course builder's map list.",
            20, CourseUI.InkMuted, FontStyles.Normal, TextAlignmentOptions.TopLeft);
        note.textWrappingMode = TextWrappingModes.Normal;

        RectTransform row = CourseUI.Rect("Buttons", card.transform);
        CourseUI.Row(row.gameObject, 16, new RectOffset(0, 0, 14, 0)).childForceExpandWidth = true;
        CourseUI.Size(row, 74);
        noButton = CourseUI.Button("No", row, "No thanks", CourseUI.ButtonKind.Light, () => Answer(false), 24);
        keepButton = CourseUI.Button("Keep", row, "Keep the map", CourseUI.ButtonKind.Primary, () => Answer(true), 24);
    }

    async void Answer(bool keep)
    {
        if (saving) return;
        if (!keep)
        {
            answer(false);
            Destroy(gameObject);
            return;
        }
        saving = true;
        progress = 0;
        keepButton.interactable = noButton.interactable = false;
        string error = null;
        try { error = await answer(true); }
        catch (Exception e) { error = e.Message; }
        if (this == null) return;
        if (error == null)
        {
            Destroy(gameObject);
            return;
        }
        note.text = "Could not save the map: " + error;
        note.color = CourseUI.Danger;
        CourseUI.SetButtonText(noButton, "Close");
        noButton.onClick.RemoveAllListeners();
        noButton.onClick.AddListener(() => Destroy(gameObject));
        noButton.interactable = true;
        CourseUI.SetButtonText(keepButton, "Not saved");
    }

    void Update()
    {
        if (saving && keepButton != null) CourseUI.SetButtonText(keepButton, "Saving the map ... " + progress + " %");
    }
}
