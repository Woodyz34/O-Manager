using System;
using System.Collections;
using Fusion;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// How many players have the game running right now, shown small on the main menu's New Competition button
// (2026-12-16, Anders: "5 people online", so you can see at a glance whether anyone else is playing, without going
// into Multiplayer and typing your name). Every game sends a heartbeat to the Cloud Code script "Contests" (action
// "online"); the answer is how many players sent one in the last 3 minutes. Nothing is shown until the first answer, nor when the cloud can't be reached.
// Since 2026-12-17 (Anders: "players online syns väldigt dålig och jag vill bara se hur många som är inne i en lobby,
// inte totalt online som kör singelplayer eller bara är i main menu"): only the players in a multiplayer lobby or race
// are counted, and the label is white on a dark pill so it reads on the button's picture.
// Since 2026-12-31 only those who matter call the cloud (Unity charges per call): players in a lobby or race say so, and
// a game that shows the main menu asks for the number. Nobody else, so none while playing alone.
public class OnlinePlayers : MonoBehaviour
{
    public static int Count { get; private set; } = -1;
    public static event Action Changed;

    const float InLobbyEvery = 80f;     // two in the cloud's 3 minutes, so one may go missing
    const float OnMenuEvery = 120f;
    static int shown;                   // labels on the screen
    static OnlinePlayers instance;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (instance != null) return;
        var go = new GameObject("OnlinePlayers");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<OnlinePlayers>();
    }

    IEnumerator Start()
    {
        // A moment after start: sign-in and the menu come first
        yield return new WaitForSecondsRealtime(3f);
        // Also at once when this game goes into a lobby or out of one, so the count follows within
        // seconds, not a minute late (2026-12-18, Anders: "No one in a lobby" while three were in one)
        float last = float.NegativeInfinity;
        bool was = false;
        while (true)
        {
            bool now = InLobby();
            float ago = Time.realtimeSinceStartup - last;
            if (now != was || (now ? ago >= InLobbyEvery : shown > 0 && Application.isFocused && ago >= OnMenuEvery))
            {
                was = now;
                last = Time.realtimeSinceStartup;
                Beat(now);
            }
            yield return new WaitForSecondsRealtime(5f);
        }
    }

    static async void Beat(bool inLobby)
    {
        try
        {
            int n = await ContestCloud.OnlineAsync(inLobby);
            if (n < 0) return;
            Count = n;
            Changed?.Invoke();
        }
        catch (Exception e)
        {
            Debug.Log("OnlinePlayers: " + e.Message);
        }
    }

    // In a multiplayer lobby or race: a network game that is not single player
    static bool InLobby()
    {
        try
        {
            foreach (NetworkRunner r in NetworkRunner.Instances)
                if (r != null && r.IsRunning && r.GameMode != GameMode.Single) return true;
        }
        catch (Exception) { }
        return false;
    }

    // ---- The label on the New Competition button ----

    public static void AddLabel(Transform root)
    {
        Transform button = Find(root, "New Competition");
        if (button == null)
        {
            // The button may sit outside the home panel
            foreach (Canvas c in UnityEngine.Object.FindObjectsOfType<Canvas>(true))
            {
                button = Find(c.transform, "New Competition");
                if (button != null) break;
            }
        }
        if (button == null || button.Find("Online") != null) return;
        // A dark pill with white text over the bottom of the button's picture (green text on the green grass could not
        // be read)
        Image pill = CourseUI.Panel("Online", button, new Color(0.08f, 0.16f, 0.1f, 0.82f));
        pill.raycastTarget = false;
        CourseUI.Place((RectTransform)pill.transform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 64f), new Vector2(260f, 34f));
        TextMeshProUGUI label = CourseUI.Text("Text", pill.transform, "", 21, Color.white, FontStyles.Bold, TextAlignmentOptions.Center);
        label.raycastTarget = false;
        CourseUI.Place((RectTransform)label.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(256f, 32f));
        pill.gameObject.SetActive(false);
        button.gameObject.AddComponent<OnlineLabel>().Set(label, pill.gameObject);
    }

    static Transform Find(Transform t, string name)
    {
        if (t == null) return null;
        if (t.name == name) return t;
        for (int i = 0; i < t.childCount; i++)
        {
            Transform f = Find(t.GetChild(i), name);
            if (f != null) return f;
        }
        return null;
    }

    class OnlineLabel : MonoBehaviour
    {
        TextMeshProUGUI label;
        GameObject pill;
        public void Set(TextMeshProUGUI l, GameObject p) { label = l; pill = p; Show(); }
        void OnEnable() { shown++; Changed += Show; Show(); }
        void OnDisable() { shown--; Changed -= Show; }
        void Show()
        {
            if (label == null || pill == null) return;
            int n = Count;
            pill.SetActive(n >= 0);
            if (n < 0) return;
            label.text = "<color=#5ee07f>\u25CF</color> " + (n == 0 ? "No one in a lobby" : n + (n == 1 ? " player in a lobby" : " players in lobbies"));
        }
    }
}
