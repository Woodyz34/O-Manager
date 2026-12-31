using System;
using UnityEngine;

// The player's personal money. Saved on this computer, and from there in the cloud (CloudProgress).
public class Money : MonoBehaviour
{
    public static Money Instance;

    // Raised whenever the money changes, so UI can refresh
    public static event Action Changed;

    private int money;

    private void Awake()
    {
        if(Instance == null)
        {
            Instance = this;
        }
        else
        {
            Destroy(gameObject);
            return;
        }

        DontDestroyOnLoad(gameObject);
        Load();
    }

    // In the Editor every project folder gets its own save, so ParrelSync clones on the same computer
    // do not share one wallet while testing multiplayer. A built game uses one save.
    private static string Key(string name)
    {
        string key = "OManager." + name;
        if (Application.isEditor)
        {
            key += "." + Animator.StringToHash(Application.dataPath);
        }
        return key;
    }

    private void Load()
    {
        money = PlayerPrefs.GetInt(Key("Money"), 0);
    }

    private void Save()
    {
        PlayerPrefs.SetInt(Key("Money"), money);
        PlayerPrefs.Save();
        Changed?.Invoke();
    }

    // What is saved, also before the game's Money object is there
    public static int Saved() => Instance != null ? Instance.money : PlayerPrefs.GetInt(Key("Money"), 0);

    // The money from the cloud (CloudProgress)
    public static void Replace(int newMoney)
    {
        if (Instance != null)
        {
            Instance.SetMoney(newMoney);
            return;
        }
        PlayerPrefs.SetInt(Key("Money"), newMoney);
        PlayerPrefs.Save();
    }

    public int GetMoney()
    {
        return money;
    }

    public void AddMoney(int amount)
    {
        money += amount;
        Save();
    }

    public void SetMoney(int amount)
    {
        money = amount;
        Save();
    }

}
