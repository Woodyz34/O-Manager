using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// "Ban Anna from the game": how long, and why. Only for an admin (PlayerBan)
public class BanWindow : MonoBehaviour
{
    const int Day = 1440;
    // Minutes. The shortest is a warning that shows one can be banned (2027-01-02, Anders)
    static readonly int[] Lengths = { 15, Day, 3 * Day, 7 * Day, 14 * Day, 30 * Day };
    static string Said(int minutes) => minutes < Day ? minutes + " min" : minutes == Day ? "1 day" : minutes / Day + " days";
    static BanWindow open;

    string player, playerName;
    int length = Lengths[0];
    bool working;
    Action done;
    Button[] lengthButtons;
    Button ban;
    TMP_InputField reason;

    public static bool IsOpen => open != null;
    public static bool Typing => open != null && open.reason != null && open.reason.isFocused;

    public static bool CloseOnEscape()
    {
        if (open == null) return false;
        open.Close();
        return true;
    }

    // done: after the player has been banned
    public static void Open(string player, string name, Action done = null)
    {
        if (open != null) open.Close();
        GameObject go = new GameObject("Ban a player", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        Canvas canvas = go.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 270;   // over the settings
        ScreenSettings.Fit(go.GetComponent<CanvasScaler>());
        open = go.AddComponent<BanWindow>();
        open.player = player;
        open.playerName = CourseData.SafeText(name, 24);
        open.done = done;
        open.Build();
    }

    void Build()
    {
        Image dim = CourseUI.Panel("Dim", transform, new Color(0f, 0f, 0f, 0.45f), false);
        CourseUI.Stretch(dim.rectTransform);
        Image card = CourseUI.CardPanel("Card", transform);
        CourseUI.Place(card.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(820, 510));
        card.gameObject.AddComponent<ClickCatcher>();
        OutsideClick.Add(dim.transform, card.rectTransform, Close);
        CourseUI.Column(card.gameObject, 16, new RectOffset(40, 40, 32, 32));

        CourseUI.Size(CourseUI.Text("Title", card.transform, "Ban " + playerName + "?", 38, CourseUI.Ink, FontStyles.Bold), 50);
        CourseUI.Size(CourseUI.Text("Text", card.transform, "They can't play O-Manager at all until the time is over. You can let them in again under Settings > Players.", 21, CourseUI.InkMuted), 58);

        RectTransform row = CourseUI.Rect("Lengths", card.transform);
        CourseUI.Row(row.gameObject, 10, new RectOffset(0, 0, 0, 0));
        CourseUI.Size(row, 62);
        lengthButtons = new Button[Lengths.Length];
        for (int i = 0; i < Lengths.Length; i++)
        {
            int n = Lengths[i];
            lengthButtons[i] = CourseUI.Button(Said(n), row, Said(n), CourseUI.ButtonKind.Light, () => Pick(n), 21);
            CourseUI.Size(lengthButtons[i], 62, -1, 1);
        }
        Pick(length);

        reason = CourseUI.Input("Reason", card.transform, "Why? The player sees this (may be left empty)", 120, null);
        CourseUI.Size(reason, 60);

        ban = CourseUI.Button("Ban", card.transform, "Ban", CourseUI.ButtonKind.Danger, Ban, 26);
        CourseUI.Size(ban, 64);
        CourseUI.Size(CourseUI.Button("Cancel", card.transform, "Cancel", CourseUI.ButtonKind.Light, Close, 24), 58);
    }

    void Pick(int n)
    {
        if (working) return;
        length = n;
        for (int i = 0; i < Lengths.Length; i++)
            CourseUI.SetButtonColor(lengthButtons[i], Lengths[i] == n ? CourseUI.ButtonKind.Primary : CourseUI.ButtonKind.Light);
    }

    async void Ban()
    {
        if (working) return;
        working = true;
        CourseUI.SetButtonText(ban, "Wait...");
        string problem = null;
        try { await PlayerBan.BanAsync(player, playerName, length, CourseData.SafeText(reason.text, 120)); }
        catch (Exception e) { problem = e.Message; }
        UIToast.Show(problem ?? playerName + " is banned for " + Said(length) + ".", 5f, problem != null ? CourseUI.Danger : CourseUI.Forest);
        if (problem == null) done?.Invoke();
        if (this == null) return;     // closed meanwhile
        working = false;
        if (problem == null) Close();
        else CourseUI.SetButtonText(ban, "Ban");
    }

    void Close()
    {
        if (open == this) open = null;
        Destroy(gameObject);
    }
}
