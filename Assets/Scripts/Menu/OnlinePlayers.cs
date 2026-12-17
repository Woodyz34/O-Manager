using System;
using System.Collections;
using TMPro;
using UnityEngine;

// How many players have the game running right now, shown small on the main menu's New Competition button
// (2026-12-16, Anders: "5 people online", so you can see at a glance whether anyone else is playing, without going
// into Multiplayer and typing your name). Every game sends a heartbeat to the Cloud Code script "Contests" (action
// "online") once a minute while it runs, from any scene; the answer is how many players sent one in the last 3
// minutes. Nothing is shown until the first answer, nor when the cloud can't be reached.
public class OnlinePlayers : MonoBehaviour
{
    public static int Count { get; private set; } = -1;
    public static event Action Changed;

    const float Every = 60f;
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
        while (true)
        {
            Beat();
            yield return new WaitForSecondsRealtime(Every);
        }
    }

    static async void Beat()
    {
        try
        {
            int n = await ContestCloud.OnlineAsync();
            if (n <= 0) return;
            Count = n;
            Changed?.Invoke();
        }
        catch (Exception e)
        {
            Debug.Log("OnlinePlayers: " + e.Message);
        }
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
        TextMeshProUGUI label = CourseUI.Text("Online", button, "", 20, new Color(0.12f, 0.45f, 0.2f), FontStyles.Bold, TextAlignmentOptions.Center);
        label.raycastTarget = false;
        // Just under the button's own text, inside the button
        CourseUI.Place((RectTransform)label.transform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 6f), new Vector2(320f, 28f));
        label.gameObject.AddComponent<OnlineLabel>().label = label;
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
        public TextMeshProUGUI label;
        void OnEnable() { Changed += Show; Show(); }
        void OnDisable() { Changed -= Show; }
        void Show()
        {
            if (label == null) return;
            int n = Count;
            label.text = n <= 0 ? "" : "<color=#2fa84f>\u25CF</color> " + n + (n == 1 ? " player online" : " players online");
        }
    }
}
