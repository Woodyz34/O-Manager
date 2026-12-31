using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// Says that this player shares as many maps as one can (CloudLimits), why, and what to do: wait for the next update of
// the game, or write to Anders and ask for the maps to be built in (2026-12-31, Anders).
public class MapLimitPopup : MonoBehaviour
{
    public static void Show(string message)
    {
        new GameObject("Map limit").AddComponent<MapLimitPopup>().Build(message);
    }

    void Build(string message)
    {
        Canvas canvas = gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 220;   // as MapUpdatePopup
        ScreenSettings.Fit(gameObject.AddComponent<CanvasScaler>());
        gameObject.AddComponent<GraphicRaycaster>();

        Image dim = CourseUI.Panel("Dim", transform, new Color(0f, 0f, 0f, 0.55f), false);
        CourseUI.Stretch(dim.rectTransform);
        dim.raycastTarget = true;

        Image card = CourseUI.CardPanel("Card", transform);
        CourseUI.Place(card.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(800, 400));
        card.gameObject.AddComponent<ClickCatcher>();
        OutsideClick.Add(dim.transform, card.rectTransform, Close);
        CourseUI.Column(card.gameObject, 14, new RectOffset(40, 40, 32, 32));
        card.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        CourseUI.Text("Title", card.transform, "The map was not shared", 40, CourseUI.Ink, FontStyles.Bold, TextAlignmentOptions.TopLeft);
        TextMeshProUGUI why = CourseUI.Text("Why", card.transform, message + "\n\nYou can still use the map as Private.", 22, CourseUI.InkMuted,
            FontStyles.Normal, TextAlignmentOptions.TopLeft);
        why.textWrappingMode = TextWrappingModes.Normal;

        RectTransform row = CourseUI.Rect("Buttons", card.transform);
        CourseUI.Row(row.gameObject, 16, new RectOffset(0, 0, 14, 0)).childForceExpandWidth = true;
        CourseUI.Size(row, 74);
        CourseUI.Button("Mail", row, "Write an e-mail", CourseUI.ButtonKind.Light, WriteMail, 24);
        Button copy = null;
        copy = CourseUI.Button("Copy", row, "Copy the address", CourseUI.ButtonKind.Light, () =>
        {
            GUIUtility.systemCopyBuffer = CloudLimits.Mail;
            CourseUI.SetButtonText(copy, "Copied");
        }, 24);
        CourseUI.Button("OK", row, "OK", CourseUI.ButtonKind.Primary, Close, 24);
    }

    static void WriteMail()
    {
        Application.OpenURL("mailto:" + CloudLimits.Mail + "?subject=" + Uri.EscapeDataString("O-Manager: build in my maps") +
            "&body=" + Uri.EscapeDataString("Hi! Can you build my shared maps into the game, so I can share new ones?\n\nMy name in the game: " +
                                            PlayerPrefs.GetString(LocalPrefs.Key("PlayerNickName"), "")));
    }

    void Close() => Destroy(gameObject);
}
