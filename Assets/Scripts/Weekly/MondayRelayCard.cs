using System;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// The Monday Relay (MondayRelay) on the main menu: a card in the top left corner with its name and where it is
// (2026-11-29, Anders): before it, when it is ("Mon 7 Dec at 21:00 · in 2 d 4 h"); from 20:55 "Join" to vote; while
// it is run "Running now" and "Watch"; when it is over "Completed" and no way in until next week.
public class MondayRelayCard : MonoBehaviour
{
    TextMeshProUGUI nameText;
    TextMeshProUGUI whenText;
    Button button;
    float nextRefresh;

    public static void Add(Transform home)
    {
        if (home == null || home.Find("Monday relay") != null) return;
        Image card = CourseUI.CardPanel("Monday relay", home);
        CourseUI.Place(card.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(48, -48), new Vector2(440, 150));
        MondayRelayCard view = card.gameObject.AddComponent<MondayRelayCard>();

        view.nameText = CourseUI.Text("Name", card.transform, MondayRelay.Name, 26, CourseUI.Ink, FontStyles.Bold);
        view.nameText.enableWordWrapping = false;
        CourseUI.Place(view.nameText.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(24, -14), new Vector2(392, 36));

        view.whenText = CourseUI.Text("When", card.transform, "", 18, CourseUI.InkMuted);
        view.whenText.enableWordWrapping = false;
        view.whenText.enableAutoSizing = true;
        view.whenText.fontSizeMin = 14;
        view.whenText.fontSizeMax = 18;
        CourseUI.Place(view.whenText.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(24, -50), new Vector2(392, 28));

        view.button = CourseUI.Button("Join", card.transform, "Join", CourseUI.ButtonKind.Primary, view.Join, 22);
        CourseUI.Place((RectTransform)view.button.transform, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(24, 16), new Vector2(392, 50));

        HoverTip.Add(card, "Every Monday at 21:00 (Swedish time) a big relay for everyone. The lobby opens 5 minutes before. "
            + "Vote for one of three relays made by the players; every leg has a class (D18, H20 ...) that only runners of that class may run. "
            + "Everyone can suggest lobby changes, and the lobby votes on them. The result counts in the World ranking.");
        view.Refresh();
    }

    void Update()
    {
        if (Time.unscaledTime < nextRefresh) return;
        nextRefresh = Time.unscaledTime + 0.5f;
        Refresh();
    }

    static string Day(DateTime startUtc) => MondayRelay.SwedishTime(startUtc).ToString("ddd d MMM", CultureInfo.InvariantCulture) + " at 21:00";

    void Refresh()
    {
        MondayRelay.EndFinishedTest();   // a finished test run shows the real Monday again
        DateTime now = MondayRelay.NowUtc;
        MondayRelay.Event e = MondayRelay.Current(now);
        MondayRelay.Phase phase = MondayRelay.PhaseOf(e, now);
        if (phase == MondayRelay.Phase.Running) MondayRelay.RefreshStatus(e);   // has the last team come in?
        bool canJoin = false;
        string label;
        switch (phase)
        {
            case MondayRelay.Phase.Later:
                whenText.text = Day(e.startUtc) + "  ·  in " + MondayRelay.Countdown(e.startUtc - now);
                label = "The lobby opens at 20:55";
                break;
            case MondayRelay.Phase.Open:
                whenText.text = "Starts in " + MondayRelay.Countdown(e.startUtc - now) + "  ·  vote for the relay now";
                label = "Join";
                canJoin = true;
                break;
            case MondayRelay.Phase.Running:
                whenText.text = "<color=#E8742A><b>Running now</b></color>  ·  join to watch";
                label = "Watch";
                canJoin = true;
                break;
            default:
                whenText.text = "Completed  ·  next: " + Day(MondayRelay.Next(now).startUtc);
                label = "Completed";
                break;
        }
        CourseUI.SetButtonText(button, label);
        if (button.interactable != canJoin) button.interactable = canJoin;
        CourseUI.SetButtonColor(button, canJoin ? CourseUI.ButtonKind.Primary : CourseUI.ButtonKind.Light);
    }

    void Join()
    {
        DateTime now = MondayRelay.NowUtc;
        MondayRelay.Event e = MondayRelay.Current(now);
        MondayRelay.Phase phase = MondayRelay.PhaseOf(e, now);
        if (phase != MondayRelay.Phase.Open && phase != MondayRelay.Phase.Running) return;
        MondayRelay.AutoJoin = true;
        SceneLoader.Load("MultiPlayer", (phase == MondayRelay.Phase.Running ? "Watching " : "Joining ") + MondayRelay.Name);
    }
}
