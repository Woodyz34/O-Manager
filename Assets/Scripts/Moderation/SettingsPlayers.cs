using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// Settings > Players: only an admin has this page (2027-01-01, Anders). Who is banned, and the players one can ban:
// those in the lobby now, those met lately and those in the world ranking.
public partial class SettingsWindow
{
    static List<BanRow> bans;                    // as the cloud told them last
    static List<KeyValuePair<string, string>> found;   // player id, name
    static string lookedFor = "";
    const int MostFound = 20;

    void BuildPlayers()
    {
        Header("Players", "Ban a player who misbehaves from the whole game. Only you have this page.");

        Heading("Banned now", "Banned now");
        int n = 0;
        foreach (BanRow ban in bans ?? new List<BanRow>())
        {
            if (!PlayerBan.Runs(ban)) continue;
            n++;
            BanRow b = ban;
            string text = "Until " + PlayerBan.When(b.until) + ", " + PlayerBan.Left(b.until) + "."
                + (string.IsNullOrEmpty(b.reason) ? "" : " Reason: " + CourseData.SafeText(b.reason, 120))
                + (b.times > 1 ? " Banned " + b.times + " times in all." : "");
            PlayerRow(CourseData.SafeText(b.name, 24), text, "Let in again", CourseUI.ButtonKind.Light,
                () => Ask(async () => bans = await PlayerBan.LiftAsync(b.player), b.name + " can play again."));
        }
        if (n == 0) Note(bans == null ? "Asking the cloud..." : "Nobody.");

        var shown = new HashSet<string>();
        var here = new List<NetworkPlayer>();
        foreach (NetworkPlayer p in NetworkPlayer.All()) if (PlayerBan.CanBan(p)) here.Add(p);
        if (here.Count > 0)
        {
            Heading("With you now", "With you now");
            foreach (NetworkPlayer p in here) if (shown.Add(p.cloudId)) BanRowFor(p.cloudId, BearMode.Name(p), "");
        }

        Heading("Find a player", "Find a player");
        TMP_InputField field = Field("Name", "Looks among those who have run contests the last 30 days.", false);
        field.text = lookedFor;
        PlayerRow("Look for the name", "", "Search", CourseUI.ButtonKind.Primary, () =>
        {
            lookedFor = field.text.Trim();
            Ask(Find, null);
        });
        if (found != null)
        {
            if (found.Count == 0) Note("Nobody with that name.");
            foreach (var pair in found) if (shown.Add(pair.Key)) BanRowFor(pair.Key, pair.Value, "");
        }

        Heading("Met lately", "Met lately");
        int met = 0;
        foreach (PlayerBan.Met m in PlayerBan.LatelyMet)
        {
            if (!shown.Add(m.id)) continue;
            met++;
            BanRowFor(m.id, m.name, "Online with you " + PlayerBan.When(m.at) + ".");
        }
        if (met == 0) Note("Players you have been in a lobby with are listed here.");
    }

    // Opened from the categories: the list of bans is asked for every time
    void AskForBans() => Ask(async () => bans = await PlayerBan.ListAsync(), null);

    void BanRowFor(string id, string name, string text)
    {
        name = CourseData.SafeText(name, 24);
        BanRow before = bans?.Find(b => b.player == id);
        if (before != null && !PlayerBan.Runs(before)) text = (text + " Banned before, until " + PlayerBan.When(before.until) + ".").Trim();
        if (before != null && PlayerBan.Runs(before)) text = (text + " Banned now.").Trim();
        PlayerRow(name, text, "Ban...", CourseUI.ButtonKind.Danger, () => BanWindow.Open(id, name, () =>
        {
            if (open != null && open.page == Page.Players) open.AskForBans();
        }));
    }

    void PlayerRow(string name, string text, string button, CourseUI.ButtonKind kind, UnityEngine.Events.UnityAction click)
    {
        RectTransform row = Row(name, text);
        Button b = CourseUI.Button("Do it", row, button, kind, click, 22);
        CourseUI.Size(b, 52, 200);
        if (kind == CourseUI.ButtonKind.Light) Edge(b);
    }

    static async Task Find()
    {
        var hits = new List<KeyValuePair<string, string>>();
        if (lookedFor.Length > 0)
        {
            RankingData ranking = await ContestCloud.RankingAsync();
            var seen = new HashSet<string>();
            foreach (List<RankRow> rows in ranking.lists.Values)
                foreach (RankRow r in rows)
                    if (hits.Count < MostFound && r.p != null && r.p != CloudCourses.PlayerId && r.n != null
                        && r.n.IndexOf(lookedFor, StringComparison.OrdinalIgnoreCase) >= 0 && seen.Add(r.p))
                        hits.Add(new KeyValuePair<string, string>(r.p, r.n));
        }
        found = hits;
    }

    // Does it in the cloud and shows the page again, where one was in the list
    async void Ask(Func<Task> work, string done)
    {
        if (working) return;
        working = true;
        string problem = null;
        try { await work(); }
        catch (Exception e) { problem = e.Message; }
        if (problem != null) UIToast.Show(problem, 7f);
        else if (done != null) UIToast.Show(done, 4f, CourseUI.Forest);
        if (this == null) return;     // closed meanwhile
        working = false;
        if (open != this || page != Page.Players) return;
        string writing = fields.Count > 0 && fields[0] != null ? fields[0].text : lookedFor;
        float at = list.anchoredPosition.y;
        Show(Page.Players, false);
        if (fields.Count > 0) fields[0].text = writing;
        LayoutRebuilder.ForceRebuildLayoutImmediate(list);
        list.anchoredPosition = new Vector2(list.anchoredPosition.x, Mathf.Clamp(at, 0f, Hidden));
    }
}
