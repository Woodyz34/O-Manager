using Fusion;
using Fusion.Sockets;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.SceneManagement;

public class Spawner : MonoBehaviour, INetworkRunnerCallbacks
{
    public NetworkPlayer playerPrefab;
    private PathfindingManager pathfindingManager;
    SessionListUIHandler sessionListUIHandler;
    [SerializeField] private GameObject loadingScreenPrefab;
    private GameObject loadingScreenInstance;
    private Slider loadingSlider;

    private void Awake()
    {
        sessionListUIHandler = FindObjectOfType<SessionListUIHandler>(true);
    }


    public void OnPlayerJoined(NetworkRunner runner, PlayerRef player)
    {
        Debug.Log($"OnPlayerJoined fired on {(runner.IsServer ? "SERVER" : "CLIENT")}, PlayerRef={player}");
        if (pathfindingManager == null)
        {
            pathfindingManager = FindObjectOfType<PathfindingManager>();
        }
        if (runner.IsServer || player == runner.LocalPlayer)
        {
            SpawnNewPlayer(runner, player);
        }
        else
        {
            Debug.Log("OnPLayerJoined remote");
        }
    }

    private void SpawnNewPlayer(NetworkRunner runner, PlayerRef player)
    {
        bool isLobbyScene = ActiveScene.Name == "Lobby";
        Vector3 spawnPosition;

        if (isLobbyScene)
        {
            spawnPosition = NetworkPlayer.LobbySpot(runner, player);
        }
        else
        {
            // Single player starts straight in the competition scene, which may not have run its Awake yet
            if (pathfindingManager == null) pathfindingManager = FindObjectOfType<PathfindingManager>();
            spawnPosition = pathfindingManager != null ? pathfindingManager.startPoint : Vector3.zero;
        }

        NetworkPlayer spawnedNetworkPlayer = runner.Spawn(playerPrefab, spawnPosition, Quaternion.identity, player);
        spawnedNetworkPlayer.GetComponent<AgentMovement>().SetInitialPosition(spawnPosition);

    }


    public void OnPlayerLeft(NetworkRunner runner, PlayerRef player)
    {
    }



    public void OnInput(NetworkRunner runner, NetworkInput input)
    {

    }

    public void OnConnectedToServer(NetworkRunner runner)
    {
        Debug.Log("OnConnectedToServer");
    }

    public void OnConnectFailed(NetworkRunner runner, NetAddress remoteAddress, NetConnectFailedReason reason)
    {
        Debug.Log("OnConnectFailed");
    }

    public void OnConnectRequest(NetworkRunner runner, NetworkRunnerCallbackArgs.ConnectRequest request, byte[] token)
    {
        Debug.Log("OnConnectRequest");
    }

    public void OnCustomAuthenticationResponse(NetworkRunner runner, Dictionary<string, object> data)
    {
    }

    public void OnDisconnectedFromServer(NetworkRunner runner, NetDisconnectReason reason)
    {
        Debug.Log($"OnDisconnectedFromServer reason={reason}");
    }

    // Not used: the players keep running their own runner when the host leaves (Shared Mode)
    public void OnHostMigration(NetworkRunner runner, HostMigrationToken hostMigrationToken)
    {
    }

    public void OnInputMissing(NetworkRunner runner, PlayerRef player, NetworkInput input)
    {
    }

    public void OnObjectEnterAOI(NetworkRunner runner, NetworkObject obj, PlayerRef player)
    {
    }

    public void OnObjectExitAOI(NetworkRunner runner, NetworkObject obj, PlayerRef player)
    {
    }

    

    // A private map sent straight through the lobby by its owner (PrivateMaps, 2026-12-18)
    public void OnReliableDataProgress(NetworkRunner runner, PlayerRef player, ReliableKey key, float progress)
    {
        PrivateMaps.OnDataProgress(player, key, progress);
        MapGifts.OnDataProgress(player, key, progress);
    }

    public void OnReliableDataReceived(NetworkRunner runner, PlayerRef player, ReliableKey key, ArraySegment<byte> data)
    {
        PrivateMaps.OnDataReceived(player, key, data);
        MapGifts.OnDataReceived(player, key, data);
        RunRelay.OnDataReceived(key, data);
    }

    // True from the start of a network scene change until it is done: the chat and other pages that live on between
    // scenes stay out of sight meanwhile (2026-12-08, Anders: the chat still showed over the loading page)
    public static bool SceneLoading { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetSceneLoading() => SceneLoading = false;

    public void OnSceneLoadDone(NetworkRunner runner)
    {
        SceneLoading = false;
        SceneLoader.HurryLoading(false);
        if (loadingScreenInstance != null)
        {
            StartCoroutine(HideLoadingScreen());
        }
        SceneLoader.HideBusy();
        Debug.Log("OnScenLoadDone happend");
        
    }

    private IEnumerator HideLoadingScreen()
    {
        yield return new WaitForSeconds(0.1f);

        if (loadingScreenInstance != null)
        {
            loadingScreenInstance.SetActive(false);
        }
    }

    public void OnSceneLoadProgress(NetworkRunner runner, float progress)
    {
        if (loadingSlider != null)
        {
            // Smidig progress (kan också dela med 0.9f om Fusion rapporterar 0.9 max)
            float smoothedProgress = Mathf.Clamp01(progress / 0.9f);
            loadingSlider.value = smoothedProgress;
        }
    }
    public void OnSceneLoadStart(NetworkRunner runner)
    {
        SceneLoading = true;
        SceneLoader.HurryLoading(true);
        // Om prefab finns och inte redan är instansierad, skapa en instans
        if (loadingScreenPrefab != null && loadingScreenInstance == null)
        {
            loadingScreenInstance = Instantiate(loadingScreenPrefab);

            // Hitta slider i den instansierade prefab:en
            loadingSlider = loadingScreenInstance.GetComponentInChildren<Slider>(true);
            // Above everything else on the screen (2026-12-08, Anders: bits of the race, such as the leaderboard and
            // the old rub-out arrow, and the lobby chat showed on top of the loading page; it had order 50, the same
            // as the race's own screen)
            Canvas pageCanvas = loadingScreenInstance.GetComponent<Canvas>();
            if (pageCanvas != null) pageCanvas.sortingOrder = 1000;
        }

        if (loadingScreenInstance != null)
        {
            loadingScreenInstance.SetActive(true);
            if (loadingSlider != null)
                loadingSlider.value = 0f;
        }
        else
        {
            // No page of its own here: the game's loading page with its turning ring, so a long scene change
            // (ending a race on a big map) never looks frozen (2026-11-26)
            SceneLoader.ShowBusy("Loading");
        }
    }

    public void OnSessionListUpdated(NetworkRunner runner, List<SessionInfo> sessionList)
    {
        if(sessionListUIHandler == null)
        {
            return;
        }

        // The list has arrived, so a lobby can be created now. (This was only done when the list was empty,
        // so nobody could create a lobby while someone else had one open.)
        sessionListUIHandler.dontCreateGame = false;
        sessionListUIHandler.SetOpenLobbies(sessionList);
        // A lobby made with an older game can still have a name that is not allowed: it is not listed
        sessionList = sessionList.FindAll(s => s != null && !ChatFilter.RudeName(s.Name));

        if(sessionList.Count == 0)
        {
            Debug.Log("Joined lobby no sessions found");

            sessionListUIHandler.OnNoSessionsFound();
        }
        else
        {
            sessionListUIHandler.ClearList();

            foreach(SessionInfo sessionInfo in sessionList)
            {
                sessionListUIHandler.AddToList(sessionInfo);

                Debug.Log($"Found session {sessionInfo.Name} playerCount {sessionInfo.PlayerCount}");
            }
        }
    }

    public void OnShutdown(NetworkRunner runner, ShutdownReason shutdownReason)
    {
        SceneLoading = false;
        SceneLoader.HurryLoading(false);
        Debug.Log("OnShoutDown" + " " + shutdownReason);
        // A lost connection or a lobby that could not be joined: take the player to a page that works
        SessionGuard.OnShutdown(runner, shutdownReason);
    }

    public void OnUserSimulationMessage(NetworkRunner runner, SimulationMessagePtr message)
    {
    }

    // Start is called before the first frame update
    void Start()
    {
        
    }
}
