using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Unity.Netcode;

public class CurseGameManagerClient : MonoBehaviour {

    private CurseGameManager serverCurseManager;

    public Image goalCurseImage;
    public TextMeshProUGUI goalCurseText;
    public Sprite[] curseTypeSprites;
    public ObjectivesUI objectivesScript;

    public List<GameObject> spawnPoints = new();

    // Also a child of this object. Client-side only. Stored here and used as reference. Don't delete.
    public AudioSource musicSource, musicAlternate;

    IEnumerator Start() {

        // Initial replicated state is available once the manager is network-spawned.
        while(serverCurseManager == null || !serverCurseManager.IsSpawned) {
            serverCurseManager = FindFirstObjectByType<CurseGameManager>();
            yield return null;
        }

        serverCurseManager.occupiedCurseIndices.OnListChanged += OnOccupiedCurseIndicesChanged;
        RemoveOccupiedProps();
    }

    private void OnDestroy() {
        if(serverCurseManager != null && serverCurseManager.occupiedCurseIndices != null) {
            serverCurseManager.occupiedCurseIndices.OnListChanged -= OnOccupiedCurseIndicesChanged;
        }
    }

    private void OnOccupiedCurseIndicesChanged(NetworkListEvent<int> changeEvent) {
        if(changeEvent.Type == NetworkListEvent<int>.EventType.Add) {
            // Value is the shelf slot; Index is only its position in the occupied list.
            RemovePropItem(changeEvent.Value);
        }
        else {
            RemoveOccupiedProps();
        }
    }

    private void RemoveOccupiedProps() {
        // Replay the full state if spawning happened before we subscribed.
        foreach(int index in serverCurseManager.occupiedCurseIndices) {
            RemovePropItem(index);
        }
    }

    [ContextMenu("Populate Spawn Points")]
    private void PopulateSpawnPoints() {
        spawnPoints.Clear();

        foreach(GameObject obj in GameObject.FindGameObjectsWithTag("CurseSpawn")) {
            spawnPoints.Add(obj);
        }

    #if UNITY_EDITOR
        UnityEditor.EditorUtility.SetDirty(this);
    #endif
    }

    private void RemovePropItem(int i) {
        if(i < 0 || i >= spawnPoints.Count) {
            Debug.Log("PROP REMOVAL HAD ERROR: " + i);
            return;
        }
        Debug.Log("--Called prop removal. index: " + i + ". spawnpoints[i].name = " + spawnPoints[i].transform.gameObject.name);
        if(spawnPoints[i].transform.gameObject.name == "Spawnpoint A1") {
            spawnPoints[i].transform.parent.transform.Find("Item A1").gameObject.SetActive(false);
        }
        else if(spawnPoints[i].transform.gameObject.name == "Spawnpoint A2") {
            spawnPoints[i].transform.parent.transform.Find("Item A2").gameObject.SetActive(false);
        }
        else if(spawnPoints[i].transform.gameObject.name == "Spawnpoint A3") {
            spawnPoints[i].transform.parent.transform.Find("Item A3").gameObject.SetActive(false);
        }
    }
}

