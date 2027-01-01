using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// "Ban Anna from the game": how many days, and why. Only for an admin (PlayerBan)
public class BanWindow : MonoBehaviour
{
    static readonly int[] Days = { 1, 3, 7, 14, 30 };
    static BanWindow open;

    string player, playerName;
    int days = 1;
    bool working;
    Action done;
    Button[] dayButtons;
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
        CourseUI.Size(CourseUI.Text("Text", card.transform, "They can't play O-Manager at all until the days are over. You can let them in again under Settings > Players.", 21, CourseUI.InkMuted), 58);

        RectTransform row = CourseUI.Rect("Days", card.transform);
        CourseUI.Row(row.gameObject, 10, new RectOffset(0, 0, 0, 0));
        CourseUI.Size(row, 62);
        dayButtons = new Button[Days.Length];
        for (int i = 0; i < Days.Length; i++)
        {
            int n = Days[i];
            dayButtons[i] = CourseUI.Button(n + " days", row, n == 1 ? "1 day" : n + " days", CourseUI.ButtonKind.Light, () => Pick(n), 23);
            CourseUI.Size(dayButtons[i], 62, -1, 1);
        }
        Pick(days);

        reason = CourseUI.Input("Reason", card.transform, "Why? The player sees this (may be left empty)", 120, null);
        CourseUI.Size(reason, 60);

        ban = CourseUI.Button("Ban", card.transform, "Ban", CourseUI.ButtonKind.Danger, Ban, 26);
        CourseUI.Size(ban, 64);
        CourseUI.Size(CourseUI.Button("Cancel", card.transform, "Cancel", CourseUI.ButtonKind.Light, Close, 24), 58);
    }

    void Pick(int n)
    {
        if (working) return;
        days = n;
        for (int i = 0; i < Days.Length; i++)
            CourseUI.SetButtonColor(dayButtons[i], Days[i] == n ? CourseUI.ButtonKind.Primary : CourseUI.ButtonKind.Light);
    }

    async void Ban()
    {
        if (working) return;
        working = true;
        CourseUI.SetButtonText(ban, "Wait...");
        string problem = null;
        try { await PlayerBan.BanAsync(player, playerName, days, CourseData.SafeText(reason.text, 120)); }
        catch (Exception e) { problem = e.Message; }
        UIToast.Show(problem ?? playerName + " is banned for " + (days == 1 ? "1 day." : days + " days."), 5f, problem != null ? CourseUI.Danger : CourseUI.Forest);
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
