using System;
using System.Collections;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

public class GameSpawnManager : NetworkBehaviour {
    public GameObject[] spawnPoints;

    private readonly HashSet<ulong> playersBeingPlaced = new HashSet<ulong>();

    public override void OnNetworkSpawn() {
        if(!IsServer) return;

        PopulateSpawnPoints();
        NetworkManager.SceneManager.OnSynchronizeComplete += OnClientSynchronizationComplete;

        // The host is already in this scene when this scene object spawns. Place
        // the host directly instead of waiting for the global load-complete event.
        StartCoroutine(PlacePlayerWhenReady(NetworkManager.ServerClientId));
    }

    public override void OnNetworkDespawn() {
        UnsubscribeFromSceneEvents();
        StopAllCoroutines();
        playersBeingPlaced.Clear();
    }

    private void OnDestroy() {
        UnsubscribeFromSceneEvents();
    }

    private void UnsubscribeFromSceneEvents() {
        NetworkManager networkManager = NetworkManager.Singleton;
        if(networkManager != null && networkManager.SceneManager != null) {
            networkManager.SceneManager.OnSynchronizeComplete -= OnClientSynchronizationComplete;
        }
    }

    private void OnClientSynchronizationComplete(ulong clientId) {
        PlaceClientAtSpawn(clientId);
    }

    public void PlaceClientAtSpawn(ulong clientId) {
        if(IsServer && IsSpawned) StartCoroutine(PlacePlayerWhenReady(clientId));
    }

    private IEnumerator PlacePlayerWhenReady(ulong clientId) {
        if(!playersBeingPlaced.Add(clientId)) yield break;

        NetworkObject playerObject = null;
        while(IsSpawned && NetworkManager.Singleton != null &&
              NetworkManager.Singleton.ConnectedClients.ContainsKey(clientId) && playerObject == null) {
            playerObject = NetworkManager.Singleton.SpawnManager.GetPlayerNetworkObject(clientId);
            if(playerObject == null) yield return null;
        }

        if(!IsSpawned || NetworkManager.Singleton == null ||
           !NetworkManager.Singleton.ConnectedClients.ContainsKey(clientId)) {
            playersBeingPlaced.Remove(clientId);
            yield break;
        }

        if(playerObject == null || spawnPoints == null || spawnPoints.Length == 0) {
            Debug.LogError($"Cannot place client {clientId}: player object or map spawn points are missing.", this);
            playersBeingPlaced.Remove(clientId);
            yield break;
        }

        Transform spawn = GetSpawnPoint(clientId);
        if(spawn == null) {
            Debug.LogError($"Cannot place client {clientId}: selected spawn point is null.", this);
            playersBeingPlaced.Remove(clientId);
            yield break;
        }

        ClientRpcParams rpcParams = new ClientRpcParams {
            Send = new ClientRpcSendParams { TargetClientIds = new[] { clientId } }
        };
        PlayerHandler playerHandler = playerObject.GetComponent<PlayerHandler>();
        if(playerHandler == null) {
            Debug.LogError($"Cannot place client {clientId}: their player object has no PlayerHandler.", this);
            playersBeingPlaced.Remove(clientId);
            yield break;
        }

        // Player uses owner-authoritative ClientNetworkTransform. Teleport it on
        // its owning client after that client reports this scene loaded.
        playerHandler.SetSpawnPositionClientRpc(spawn.position, spawn.rotation, rpcParams);
        Debug.Log($"Sent client {clientId} to spawn '{spawn.name}' ({spawn.position}).", this);
        playersBeingPlaced.Remove(clientId);
    }

    private void PopulateSpawnPoints() {
        spawnPoints = GameObject.FindGameObjectsWithTag("SpawnPoint");
        Array.Sort(spawnPoints, (a, b) =>
            string.Compare(a.name, b.name, StringComparison.Ordinal)
        );

        if(spawnPoints.Length == 0) {
            Debug.LogError("GameSpawnManager found no active objects tagged 'SpawnPoint' in this map.", this);
        } else {
            Debug.Log($"GameSpawnManager found {spawnPoints.Length} spawn points.", this);
        }
    }

    private Transform GetSpawnPoint(ulong clientId) {
        int index = (int)(clientId % (ulong)spawnPoints.Length);
        return spawnPoints[index].transform;
    }
}
