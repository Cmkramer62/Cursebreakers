using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using TMPro;
using UnityEngine.UI;
using UnityEngine.Animations;
using Unity.Netcode;


public class PurificationManager : NetworkBehaviour {

    // 1. The static reference accessible from anywhere
    public static PurificationManager Instance { get; private set; } // Public get, private set prevents overwriting


    public List<GameObject> listOfPlayers = new List<GameObject>();
    public NetworkVariable<int> totalLives = new NetworkVariable<int>(0);
    //  public int totalLives = 0;

    [Header("Successful purification rewards per surviving player")]
    [SerializeField, Min(0)] private int baseGrace = 10;
    [SerializeField, Min(0)] private int gracePerLife = 2;
    [SerializeField, Min(1)] private int secondsPerBonusGrace = 60;
    [SerializeField, Min(0)] private int winXp = 100;
    private string completedRound;

    public void AwardPurification() {
        if(!IsServer || completedRound != null) return;
        completedRound = System.Guid.NewGuid().ToString("N");
        var timer = FindFirstObjectByType<GameTimer>();
        int remainingSeconds = timer == null ? 0 : Mathf.Max(0, timer.timeLeft.Value);
        int timeBonus = remainingSeconds / Mathf.Max(1, secondsPerBonusGrace);

        foreach(var client in NetworkManager.ConnectedClientsList) {
            if(client.PlayerObject == null || !client.PlayerObject.TryGetComponent<Death>(out var death) ||
               death.lives.Value <= 0) continue;
            var recipient = new ClientRpcParams {
                Send = new ClientRpcSendParams { TargetClientIds = new[] { client.ClientId } }
            };
            int grace = baseGrace + gracePerLife * death.lives.Value + timeBonus;
            ReceiveRewardClientRpc(completedRound, grace, winXp, recipient);
        }
    }

    [ClientRpc]
    private void ReceiveRewardClientRpc(string roundId, int grace, int xp, ClientRpcParams recipient = default) {
        MultiplayerManager.Instance.Profile.QueueReward(roundId, grace, 0, xp);
    }

    public override void OnNetworkSpawn() {
        if(Instance == null)
            Instance = this;

        if(!IsServer)
            return;

        NetworkManager.Singleton.OnClientConnectedCallback += OnClientConnected;
        NetworkManager.Singleton.OnClientDisconnectCallback += OnClientDisconnected;

        RefreshPlayerList();
    }

    private void OnDestroy() {
        if(NetworkManager.Singleton != null) {
            NetworkManager.Singleton.OnClientConnectedCallback -= OnClientConnected;
            NetworkManager.Singleton.OnClientDisconnectCallback -= OnClientDisconnected;
        }
    }



    #region LIFE tracking
    void RefreshPlayerList() {
        listOfPlayers.Clear();

        foreach(var client in NetworkManager.Singleton.ConnectedClientsList) {
            if(client.PlayerObject != null) {
                GameObject player = client.PlayerObject.gameObject;
                if(player != null) listOfPlayers.Add(player);
            }
        }
        UpdateCurrentLivesServerRpc();
    }

    private void OnClientConnected(ulong clientId) {
        NetworkObject playerObject = NetworkManager.Singleton.ConnectedClients[clientId].PlayerObject;

        if(playerObject != null && !listOfPlayers.Contains(playerObject.gameObject))
            listOfPlayers.Add(playerObject.gameObject);
        
        Death deathScriptOfNewPlayer = playerObject.gameObject.GetComponent<Death>();
        totalLives.Value += deathScriptOfNewPlayer.lives.Value;
    }

    // When a client disconnects, remove all null entries in listOfPlayers,
    // but also remove any clientID in the list that match whomever disconnected.
    // (Done because their disconnect can fire before player destruction!
    private void OnClientDisconnected(ulong clientId) {
        listOfPlayers.RemoveAll(player => player == null ||
            player.GetComponent<NetworkObject>().OwnerClientId == clientId);

        UpdateCurrentLivesServerRpc();
    }
     
    // Does not need server rpc, only called by server scripts. Upon host/server triggering last IF
    // statement, the client will get kicked along with host.
    [ServerRpc (RequireOwnership = false)]
    public void UpdateCurrentLivesServerRpc() {
        int currentLives = 0;

        foreach(GameObject player in listOfPlayers) {
            currentLives += player.GetComponent<Death>().lives.Value;
        }

        totalLives.Value = currentLives;

        // This is called by life loss and life gain.
        // Life gain does not do anything. But upon life loss, game could end.

        if(totalLives.Value == 0) {
            // This will only be run and called by the Host/server.
            // Will that force everyone out?
            MultiplayerManager.Instance.LeaveGame();
        }
    }
    #endregion
}

