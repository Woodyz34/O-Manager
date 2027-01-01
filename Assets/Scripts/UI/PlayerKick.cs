using System.Collections.Generic;
using Fusion;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

// The host takes a player out of the game (2026-11-19 in the race's leaderboard; 2026-12-08, Anders: also by clicking
// the name in the lobby's player list, and from the Esc menu, so it works in every kind of race). The kicked player
// goes back to the main menu and is told why there. The Monday relay has no real host, so nobody can kick there.
public static class PlayerKick
{
    public const string KickedFromLobby = "You were kicked out of the lobby by the host.";
    public const string KickedFromRace = "You were kicked out of the game by the host.";

    static NetworkRunner Runner => NetworkPlayer.Local != null ? NetworkPlayer.Local.Runner : null;

    // The local player is the host of an online game (not the Monday relay)
    public static bool LocalCanKick
    {
        get
        {
            NetworkRunner runner = Runner;
            if (runner == null || runner.GameMode == GameMode.Single || !runner.IsSharedModeMasterClient) return false;
            return !MondayRelay.InSession(runner);
        }
    }

    public static bool CanKick(NetworkPlayer target)
    {
        return LocalCanKick && target != null && target.Object != null && target.Object.IsValid && !target.Object.HasStateAuthority;
    }

    // The other players the host could kick
    public static List<NetworkPlayer> Kickable()
    {
        var list = new List<NetworkPlayer>();
        if (!LocalCanKick) return list;
        foreach (NetworkPlayer p in NetworkPlayer.All())
        {
            if (CanKick(p)) list.Add(p);
        }
        list.Sort((a, b) => a.Object.StateAuthority.PlayerId.CompareTo(b.Object.StateAuthority.PlayerId));
        return list;
    }

    // Something to do with this player when one clicks the name: kick (the host) or ban (an admin, PlayerBan)
    public static bool CanAct(NetworkPlayer target) => CanKick(target) || PlayerBan.CanBan(target);

    // "Kick Anna?" with one button to do it, and one more for an admin: ban from the whole game
    public static void Ask(NetworkPlayer target)
    {
        bool kick = CanKick(target), ban = PlayerBan.CanBan(target);
        if (!kick && !ban) return;
        string name = BearMode.Name(target), cloudId = ban ? target.cloudId : "";
        bool lobby = ActiveScene.Name == "Lobby";
        var options = new List<ChoicePopup.Option>();
        if (kick)
            options.Add(new ChoicePopup.Option
            {
                id = "kick",
                title = "Kick " + name,
                description = lobby
                    ? "They leave the lobby and go back to the main menu."
                    : "They leave the game and go back to the main menu. The race goes on without them."
            });
        if (ban)
            options.Add(new ChoicePopup.Option
            {
                id = "ban",
                title = "Ban " + name + "...",
                description = "From the whole game, for as many days as you pick next."
            });
        ChoicePopup.Open(kick ? "Kick " + name + "?" : "Ban " + name + "?", options.ToArray(), null, id =>
        {
            if (id == "kick") Kick(target);
            else if (id == "ban") BanWindow.Open(cloudId, name);
        }, ban ? "Kicked players can come back at once, banned ones can't." : "Only the host can do this, for example when someone is away from the keyboard.");
    }

    // Every other player to choose from (the Esc menu's "Kick a player")
    public static void Pick()
    {
        List<NetworkPlayer> players = Kickable();
        if (players.Count == 0)
        {
            UIToast.Show("There is nobody else in the game to kick.", 4f, CourseUI.Ink);
            return;
        }
        var options = new ChoicePopup.Option[players.Count];
        for (int i = 0; i < players.Count; i++)
        {
            options[i] = new ChoicePopup.Option
            {
                id = i.ToString(),
                title = BearMode.Name(players[i]),
                description = players[i].raceFinished ? "Finished" : ""
            };
        }
        ChoicePopup.Open("Kick a player", options, null, id =>
        {
            if (int.TryParse(id, out int i) && i >= 0 && i < players.Count) Ask(players[i]);
        }, "Pick who to take out of the game. They go back to the main menu.");
    }

    static void Kick(NetworkPlayer target)
    {
        if (!CanKick(target)) return;
        NetworkPlayer host = NetworkPlayer.Local;
        if (host != null && host.Object != null && host.Object.IsValid) host.RPC_Kick(target.Object.StateAuthority);
        UIToast.Show(BearMode.Name(target) + " was kicked.", 4f, CourseUI.Ink);
    }
}

// A row in the lobby's player list: the host clicks (left or right) another player's name to kick them
public class LobbyKickRow : MonoBehaviour, IPointerClickHandler
{
    public NetworkPlayer player;
    bool tipAdded;

    public void Set(NetworkPlayer who)
    {
        player = who;
        // Something that catches the mouse over the whole row
        if (GetComponent<Graphic>() == null)
        {
            Image catcher = gameObject.AddComponent<Image>();
            catcher.color = new Color(0f, 0f, 0f, 0f);
        }
        else GetComponent<Graphic>().raycastTarget = true;
        if (tipAdded) return;
        tipAdded = true;
        HoverTip.Add(this, () => PlayerKick.CanKick(player) ? "Click to kick this player from the lobby."
            : PlayerKick.CanAct(player) ? "Click to ban this player from the game." : null);
    }

    public void OnPointerClick(PointerEventData eventData)
    {
        if (eventData.button != PointerEventData.InputButton.Left && eventData.button != PointerEventData.InputButton.Right) return;
        if (PlayerKick.CanAct(player)) PlayerKick.Ask(player);
    }
}
