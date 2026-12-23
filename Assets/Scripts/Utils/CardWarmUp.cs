using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

// Loads the pictures on the runner cards (flags, club badges, portraits) in the background while the main menu is up
// (2026-12-23, Anders: short loading times matter very much). The cards ask for all of them the first time a page shows
// a runner (Emblems, AllCards), which stood still while some 300 pictures were read. Now they are read a few at a time
// before that, and the page finds them ready. A page opened before this is done works as before.
//
// Unity can only load a whole folder all at once, so the build writes down the pictures' names (CardPictureList, editor).
// In the editor there is no list and nothing is loaded early.
public class CardWarmUp : MonoBehaviour
{
    public const string ListName = "CardPictures";
    const int AtOnce = 3;
    const float Wait = 0.75f;       // seconds after the main menu opened

    // Held so Unity does not let them go before the cards have asked for them
    static readonly List<Object> held = new List<Object>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void Listen()
    {
        held.Clear();
        SceneManager.sceneLoaded -= Loaded;
        SceneManager.sceneLoaded += Loaded;
    }

    static void Loaded(Scene scene, LoadSceneMode mode)
    {
        if (scene.name != "MainMenu") return;
        SceneManager.sceneLoaded -= Loaded;
        TextAsset list = Resources.Load<TextAsset>(ListName);
        if (list == null) return;
        var go = new GameObject("Card warm-up");
        DontDestroyOnLoad(go);
        go.AddComponent<CardWarmUp>().StartCoroutine(go.GetComponent<CardWarmUp>().Run(list.text));
    }

    IEnumerator Run(string list)
    {
        yield return new WaitForSecondsRealtime(Wait);
        var loading = new List<ResourceRequest>();
        foreach (string line in list.Split('\n'))
        {
            string path = line.Trim();
            if (path.Length == 0) continue;
            // Never in the way of a scene change: those wait their turn behind these
            while (loading.Count >= AtOnce || SceneLoader.Showing)
            {
                Collect(loading);
                yield return null;
            }
            loading.Add(Resources.LoadAsync<Sprite>(path));
        }
        while (loading.Count > 0)
        {
            Collect(loading);
            yield return null;
        }
        Destroy(gameObject);
    }

    static void Collect(List<ResourceRequest> loading)
    {
        for (int i = loading.Count - 1; i >= 0; i--)
        {
            if (!loading[i].isDone) continue;
            if (loading[i].asset != null) held.Add(loading[i].asset);
            loading.RemoveAt(i);
        }
    }
}
