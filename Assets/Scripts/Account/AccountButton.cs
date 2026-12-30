using TMPro;
using UnityEngine;
using UnityEngine.UI;

// The button for the account on the home screen, under the Monday relay: "Create account or log in", or who one is.
public class AccountButton : MonoBehaviour
{
    Button button;

    public static void Add(Transform home)
    {
        if (home == null || home.Find("Account") != null) return;
        Button b = CourseUI.Button("Account", home, "", CourseUI.ButtonKind.Light, () => SettingsWindow.Open(SettingsWindow.Page.Account), 20);
        CourseUI.Place((RectTransform)b.transform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(48, -210), new Vector2(440, 48));
        HoverTip.Add(b, "With an account your runners and money follow you to another computer.");
        TextMeshProUGUI label = b.GetComponentInChildren<TextMeshProUGUI>();
        if (label != null) label.enableWordWrapping = false;
        b.gameObject.AddComponent<AccountButton>().button = b;
    }

    void OnEnable() => CloudProgress.Changed += Refresh;
    void OnDisable() => CloudProgress.Changed -= Refresh;
    void Start() => Refresh();

    void Refresh()
    {
        if (button == null) return;
        bool lost = CloudProgress.Now == CloudProgress.State.LoggedOut;
        CourseUI.SetButtonText(button, lost ? "Log in again" : CloudProgress.HasAccount ? "Logged in as " + CloudProgress.Username : "Create account or log in");
        CourseUI.SetButtonColor(button, lost ? CourseUI.ButtonKind.Primary : CourseUI.ButtonKind.Light);
    }
}
