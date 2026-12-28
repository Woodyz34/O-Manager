using System.Collections.Generic;
using Fusion;
using UnityEngine;
using UnityEngine.SceneManagement;

// Who is still in touch with whom during a shared game (2026-12-28, Anders: in the Monday relay one player stood still
// in everyone else's game with a clock that did not move, while in that player's own game it was the others who stood
// still. Nobody could finish until that player was gone.)
//
// The road to Photon's game servers can go dead while the internet still works (the router gives the game a new address,
// the Wi-Fi changes over). Nothing tells the game: it goes on by itself, and Photon waits 50 seconds (ConnectionTimeout,
// which must be long, since loading a big map can take a slow computer that long) before it gives the player up.
//
// So every player's game sends a beat (NetworkPlayer.beat, twice a second), and everyone listens:
//   - a runner not heard for LostAfter seconds is not waited for any more (picking, drawing, the finish of a leg, the
//     results). It is waited for again as soon as it is heard.
//   - when that is the host, the one of the others with the lowest number does the host's work until Photon has moved
//     the host's role (CompetitionFlow.LocalIsHost)
//   - a game that hears nobody at all is the one that has fallen out. The player is told; after GiveUpAfter seconds the
//     game leaves, and into the Monday relay it goes back by itself, to watch.
public class LinkWatch : MonoBehaviour
{
    const float QuietAfter = 4f;
    const float LostAfter = 20f;
    const float TellAfter = 7f;
    const float GiveUpAfter = 35f;
    const float Loading = 90f;          // the first seconds in a new scene: some are still loading the map

    class Heard { public int beat; public float at; }

    static LinkWatch instance;
    static readonly Dictionary<NetworkPlayer, Heard> heard = new Dictionary<NetworkPlayer, Heard>();
    static readonly List<NetworkPlayer> gone = new List<NetworkPlayer>();
    static float now, lastUpdate, sceneAt, heardAnyone, heardServer;
    static int serverTick, others;
    static bool down, leaving;
    float nextTell;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        instance = null;
        heard.Clear();
        now = lastUpdate = sceneAt = heardAnyone = heardServer = 0f;
        serverTick = others = 0;
        down = leaving = false;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Create()
    {
        if (instance != null) return;
        GameObject go = new GameObject("Link watch");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<LinkWatch>();
    }

    void OnEnable() => SceneManager.sceneLoaded += OnSceneLoaded;
    void OnDisable() => SceneManager.sceneLoaded -= OnSceneLoaded;

    void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (mode == LoadSceneMode.Additive) return;
        sceneAt = Time.realtimeSinceStartup;
        leaving = false;
        StartOver();
    }

    static void StartOver()
    {
        heard.Clear();
        heardAnyone = heardServer = Time.realtimeSinceStartup;
        down = false;
    }

    // What the local player's own game sends (NetworkPlayer.FixedUpdateNetwork)
    public static int Beat(NetworkRunner runner) => (int)runner.Tick / 32;

    // Not heard for a few seconds: what this player publishes as the host is old
    public static bool Quiet(NetworkPlayer p) => SilentFor(p) > QuietAfter;

    // Not heard for so long that nobody should wait for it
    public static bool Lost(NetworkPlayer p) => SilentFor(p) > (now - sceneAt < Loading ? Loading : LostAfter);

    static float SilentFor(NetworkPlayer p)
    {
        // While it is this game that has fallen out, nobody else is to blame
        if (down || p == null || !heard.TryGetValue(p, out Heard h)) return 0f;
        return now - h.at;
    }

    // The host is lost and this is the first of the others: this game does the host's work meanwhile
    public static bool StandsInForHost(NetworkPlayer local)
    {
        if (down || local == null || !local.IsLocalRunner || others < 1) return false;
        bool hostLost = false;
        int me = local.Object.StateAuthority.PlayerId;
        foreach (NetworkPlayer p in NetworkPlayer.All())
        {
            if (p == local || !p.IsValidRunner) continue;
            if (Lost(p)) hostLost |= !string.IsNullOrEmpty(p.hostOptions);   // only the host publishes these
            else if (p.Object.StateAuthority.PlayerId < me) return false;
        }
        return hostLost;
    }

    void Update()
    {
        now = Time.realtimeSinceStartup;
        float step = now - lastUpdate;
        lastUpdate = now;
        NetworkPlayer local = NetworkPlayer.Local;
        NetworkRunner runner = local != null && local.IsLocalRunner ? local.Runner : null;
        if (runner == null || !runner.IsRunning || runner.GameMode != GameMode.Shared || Spawner.SceneLoading)
        {
            StartOver();
            return;
        }
        // This computer itself stood still (loading, or its window being dragged): that time says nothing about the others
        if (step > 0.5f)
        {
            foreach (Heard h in heard.Values) h.at += step;
            heardAnyone += step;
            heardServer += step;
        }

        int tick = (int)runner.LatestServerTick;
        if (tick != serverTick) { serverTick = tick; heardServer = now; }
        others = 0;
        foreach (NetworkPlayer p in NetworkPlayer.All())
        {
            if (p == local || !p.IsValidRunner) continue;
            others++;
            int beat = p.beat;
            if (!heard.TryGetValue(p, out Heard h))
            {
                heard[p] = new Heard { beat = beat, at = now };
                heardAnyone = now;
            }
            else if (h.beat != beat)
            {
                if (now - h.at > LostAfter && !down) Debug.Log("LinkWatch: " + p.nickName + " is heard again after " + Mathf.RoundToInt(now - h.at) + " s");
                h.beat = beat;
                h.at = now;
                heardAnyone = now;
            }
        }
        gone.Clear();
        foreach (NetworkPlayer p in heard.Keys) if (p == null) gone.Add(p);
        foreach (NetworkPlayer p in gone) heard.Remove(p);
        if (others == 0) heardAnyone = now;

        // Two or more fall silent together: it is this game that hears nothing. With a single other player it could as
        // well be the other one, so then the game server must be silent too.
        float silent = now - (others >= 2 ? heardAnyone : Mathf.Max(heardAnyone, heardServer));
        Own(runner, silent);
        if (!down) TellLost();
    }

    void Own(NetworkRunner runner, float silent)
    {
        if (now - sceneAt < Loading && silent < Loading) silent = 0f;
        bool isDown = silent > TellAfter;
        if (isDown != down)
        {
            down = isDown;
            nextTell = 0f;
            Debug.LogWarning(down ? "LinkWatch: nothing is heard from the others any more" : "LinkWatch: the others are heard again");
            if (!down && !leaving)
            {
                // Everyone starts from now
                foreach (Heard h in heard.Values) h.at = now;
                UIToast.Show("You are back in touch with the others.", 4f, CourseUI.Ink);
            }
        }
        if (!down || leaving) return;
        if (silent > GiveUpAfter)
        {
            leaving = true;
            bool monday = MondayRelay.NamedLikeOne(runner);
            SessionGuard.ShowOnNextPage(monday
                ? "Your game lost contact with the others. You are on your way back in, to watch the rest of the relay."
                : "Your game lost contact with the others, so they went on without you. You can join the lobby again.");
            if (monday) MondayRelay.AutoJoin = true;
            SceneLoader.LeaveSession(runner, monday ? "MultiPlayer" : "MainMenu", "Contact was lost");
            return;
        }
        if (now < nextTell) return;
        nextTell = now + 5f;
        UIToast.Show("Your game has lost contact with the others, so they stand still. Trying to get it back.", 5.5f);
    }

    static readonly HashSet<NetworkPlayer> told = new HashSet<NetworkPlayer>();

    // The others: who is not waited for, once each time
    void TellLost()
    {
        if (ActiveScene.Name == "Lobby") { told.Clear(); return; }
        foreach (NetworkPlayer p in heard.Keys)
        {
            if (!Lost(p)) { told.Remove(p); continue; }
            if (!told.Add(p) || !NetworkPlayer.Races(p)) continue;
            string name = p.nickName.ToString();
            Debug.LogWarning("LinkWatch: " + name + " has not been heard for " + Mathf.RoundToInt(SilentFor(p)) + " s, not waited for");
            UIToast.Show((name.Length > 0 ? name : "A player") + " has lost contact. The race goes on without waiting.", 6f);
        }
    }
}
