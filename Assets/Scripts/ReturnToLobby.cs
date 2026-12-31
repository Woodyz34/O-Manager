using Fusion;
using UnityEngine;
using UnityEngine.SceneManagement;

public class ReturnToLobby : MonoBehaviour
{
    public void GoToLobby()
    {
        NetworkRunner runner = FindObjectOfType<NetworkRunner>();
        if (runner == null)
        {
            return;
        }

        // Bara värden (master client i Shared Mode) får avsluta tävlingen och ladda lobbyn åt alla
        if (!runner.IsSharedModeMasterClient)
        {
            return;
        }

        // Ending the competition first shows the results to everyone. The results screen has its own
        // button for the host that then loads the lobby.
        if (!CompetitionFlow.ResultsShown)
        {
            CompetitionFlow.HostShowResults();
            return;
        }

        LoadLobby(runner);
    }

    public static void LoadLobby(NetworkRunner runner)
    {
        // Single player has no lobby: back to the single-player page
        if (runner != null && runner.GameMode == GameMode.Single)
        {
            SinglePlayerMenu.EndGame(runner);
            return;
        }
        if (runner == null || !runner.IsSharedModeMasterClient)
        {
            return;
        }

        // Pressed twice: the lobby is already being loaded
        if (Spawner.SceneLoading) return;

        SessionRacing.Set(runner, false);
        // Se till att alla spelare inte förstörs
        GameObject[] players = GameObject.FindGameObjectsWithTag("Player");
        foreach (var player in players)
        {
            var networkPlayer = player.GetComponent<NetworkPlayer>();
            // A player who has just left can still be found for a moment; it has nothing to reset
            if (networkPlayer == null || networkPlayer.Object == null || !networkPlayer.Object.IsValid)
            {
                continue;
            }
            networkPlayer.RPC_ResetTimer();
            DontDestroyOnLoad(player);
        }

        // Ladda lobby-scenen via Fusion
        runner.LoadScene("Lobby");
    }
}
