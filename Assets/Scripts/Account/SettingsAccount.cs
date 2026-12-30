using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

// Settings > Account: a username and a password, so the runners and money follow the player to another computer
// (2026-12-30, Anders). What happens is in CloudProgress.
public partial class SettingsWindow
{
    readonly List<TMP_InputField> fields = new List<TMP_InputField>();
    bool working;                  // waiting for the cloud: the buttons do nothing

    void BuildAccount()
    {
        bool lost = CloudProgress.Now == CloudProgress.State.LoggedOut;
        bool account = CloudProgress.HasAccount;
        Header("Account", account && !lost ? "You are logged in as " + CloudProgress.Username + "." : "Makes your runners and money follow you to another computer.");

        RectTransform state = Row("Your runners and money", "Saved on this computer, and in the cloud when there is internet.");
        TextMeshProUGUI said = CourseUI.Text("State", state, StateText(), 21, CourseUI.Forest, FontStyles.Bold, TextAlignmentOptions.MidlineRight);
        said.enableWordWrapping = false;
        CourseUI.Size(said, 46, 380);
        refreshers.Add(() => said.text = StateText());

        if (lost)
        {
            Heading("Log in again", "Log in again");
            BuildLogIn(CloudProgress.Username);
            Heading("Forgotten the password?", "Forgotten the password?");
            BuildCreate("Make a new account with the runners and money on this computer. Courses and contest results stay with the old one.");
            return;
        }
        if (!account)
        {
            Heading("Create an account", "Create an account");
            BuildCreate("Everything you have comes along. Write the password down: a forgotten one can't be sent to you.");
            Heading("Log in", "Log in");
            BuildLogIn("");
            return;
        }

        Heading("Change password", "Change password");
        TMP_InputField old = Field("Password now", "", true), fresh = Field("New password", "", true), again = Field("New password again", "", true);
        ButtonRow("Change password", "Other computers must log in again with the new one.", CourseUI.ButtonKind.Light, async () =>
        {
            Same(fresh, again);
            await CloudProgress.ChangePasswordAsync(old.text, fresh.text);
        }, "The password is changed.");

        Heading("Log out", "Log out");
        ButtonRow("Log out", "Your runners and money leave this computer and stay in the cloud. Log in to get them back.", CourseUI.ButtonKind.Light,
            CloudProgress.LogOutAsync, "You are logged out.");
    }

    static string StateText()
    {
        switch (CloudProgress.Now)
        {
            case CloudProgress.State.Saved: return "Saved in the cloud";
            case CloudProgress.State.Saving: return "Saving...";
            case CloudProgress.State.Offline: return "No contact with the cloud";
            case CloudProgress.State.LoggedOut: return "Log in to save in the cloud";
            default: return "Waiting for the cloud";
        }
    }

    void BuildCreate(string text)
    {
        TMP_InputField name = Field("Username", "3 to 20 characters: A-Z, numbers and . - @ _", false);
        TMP_InputField password = Field("Password", CloudProgress.PasswordRules + ".", true), again = Field("Password again", "", true);
        ButtonRow("Create account", text, CourseUI.ButtonKind.Primary, async () =>
        {
            Same(password, again);
            await CloudProgress.CreateAsync(name.text.Trim(), password.text);
        }, "Your account is ready.");
    }

    void BuildLogIn(string username)
    {
        TMP_InputField name = Field("Your username", "", false), password = Field("Your password", "", true);
        name.text = username;
        bool bring = true;
        if (CloudProgress.AnythingToBring)
            ChoiceRow("What you have on this computer", "Your runners, money and courses here can be added to the account.", new[] { "Add them", "Leave them" },
                () => bring ? 0 : 1, i => bring = i == 0, "Leave them: for logging in on somebody else's computer. Only what is in the account is used while you are logged in.", true, 170f);
        ButtonRow("Log in", "Fetches the runners and money of the account.", CourseUI.ButtonKind.Primary,
            () => CloudProgress.LogInAsync(name.text.Trim(), password.text, bring), "You are logged in.");
    }

    static void Same(TMP_InputField password, TMP_InputField again)
    {
        if (password.text != again.text) throw new AccountException("The two passwords are not the same.");
    }

    TMP_InputField Field(string name, string text, bool secret)
    {
        RectTransform row = Row(name, text);
        TMP_InputField field = CourseUI.Input("Field", row, "", secret ? 30 : 20, null);
        if (secret) field.contentType = TMP_InputField.ContentType.Password;
        CourseUI.Size(field, 52, 420);
        fields.Add(field);
        return field;
    }

    // A row with a button. work: what it does; an AccountException in it is shown to the player
    void ButtonRow(string name, string text, CourseUI.ButtonKind kind, Func<Task> work, string done)
    {
        RectTransform row = Row(name, text);
        Button button = null;
        button = CourseUI.Button("Do it", row, name, kind, () => Work(button, name, work, done), 22);
        CourseUI.Size(button, 56, 260);
        if (kind == CourseUI.ButtonKind.Light) Edge(button);
    }

    async void Work(Button button, string name, Func<Task> work, string done)
    {
        if (working) return;
        working = true;
        CourseUI.SetButtonText(button, "Wait...");
        string problem = null;
        try { await work(); }
        catch (AccountException e) { problem = e.Message; }
        catch (Exception e)
        {
            Debug.LogWarning("Account: " + e);
            problem = "It did not work: " + e.Message;
        }
        UIToast.Show(problem ?? done, problem != null ? 7f : 4f, problem != null ? CourseUI.Danger : CourseUI.Forest);
        if (this == null) return;     // closed meanwhile
        working = false;
        if (open != this || page != Page.Account) return;
        if (problem == null) Show(Page.Account);
        else if (button != null) CourseUI.SetButtonText(button, name);
    }

    // Tab goes to the next field
    void NextField()
    {
        if (!Input.GetKeyDown(KeyCode.Tab) || fields.Count == 0 || EventSystem.current == null) return;
        int at = fields.FindIndex(f => f != null && f.isFocused);
        TMP_InputField next = fields[(at + 1) % fields.Count];
        EventSystem.current.SetSelectedGameObject(next.gameObject);
        next.ActivateInputField();
    }
}
