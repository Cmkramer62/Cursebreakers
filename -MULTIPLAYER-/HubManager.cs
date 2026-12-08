using System;
using UnityEngine;
using TMPro;
using UnityEngine.UI;

public class HubManager : MonoBehaviour {
    [Header("Party Entry UI — visible when not in a party")]
    [SerializeField] private GameObject createPartyButton;
    [SerializeField] private GameObject joinPartyButton;
    [SerializeField] private TMP_InputField joinCodeInput;

    [Header("Party UI — visible to host and clients")]
    [SerializeField] private TextMeshProUGUI partyRosterText;
    [SerializeField] private GameObject partyRosterBackground;
    [SerializeField] private GameObject readyButton;
    [SerializeField] private TextMeshProUGUI readyButtonText;
    [SerializeField] private GameObject leavePartyButton;

    [Header("Host-only UI")]
    [SerializeField] private GameObject mapSelectionButtons;
    [SerializeField] private GameObject startButton;

    [Serializable]
    public class MapOption {
        [Tooltip("Exact scene name used when loading this map.")]
        public string sceneName;
        [Tooltip("Name shown on the panel. Leave empty to use the scene name.")]
        public string displayName;
        public Sprite photo;
    }

    [Header("Map Carousel")]
    [SerializeField] private MapOption[] maps = new MapOption[0];
    [SerializeField] private UnityEngine.UI.Image mapPhoto;
    [SerializeField] private TextMeshProUGUI mapNameText;
    private int selectedMapIndex = -1;

    [Header("Player Name UI")]
    [SerializeField] private TMP_InputField playerNameInput;
    [SerializeField] private GameObject playerNamePanel;

    [Header("Status and Scene UI")]
    [SerializeField] private SceneLoader loaderScript;
    [SerializeField] private TextMeshProUGUI levelSelectionNotifyText, errorCodeText;

    [SerializeField] private GameObject titleUI, mainSelectionUI;

    private async void Start() {
        if(MultiplayerManager.Instance == null) {
            Debug.LogError("HubManager could not find MultiplayerManager.");
            return;
        }

        MultiplayerManager.Instance.OnStringChanged += OnErrorCodeChanged;
        MultiplayerManager.Instance.OnPartyChanged += RefreshPartyStatus;
        try {
            await MultiplayerManager.Instance.StartLocalHubNetworkAsync();
            if(this != null) RefreshPartyStatus();
        }
        catch(Exception e) {
            if(MultiplayerManager.Instance != null)
                MultiplayerManager.Instance.latestUpdateMessage = $"Could not start the personal hub: {e.Message}";
            Debug.LogException(e);
        }
    }

    private void OnDestroy() {
        if(MultiplayerManager.Instance != null) {
            MultiplayerManager.Instance.OnStringChanged -= OnErrorCodeChanged;
            MultiplayerManager.Instance.OnPartyChanged -= RefreshPartyStatus;
        }
    }

    private void OnErrorCodeChanged(string newCode) {
        RefreshPartyStatus();
    }

    private void RefreshPartyStatus() {
        MultiplayerManager manager = MultiplayerManager.Instance;
        if(manager == null) return;

        bool inParty = manager.HasParty;
        bool isHost = inParty && manager.IsPartyHost;
        RefreshMapSelection(manager);
        bool needsName = string.IsNullOrWhiteSpace(manager.authenticatedPlayerName);

        SetVisible(createPartyButton, !inParty);
        SetVisible(joinPartyButton, !inParty);
        SetVisible(joinCodeInput != null ? joinCodeInput.gameObject : null, !inParty);
        SetVisible(partyRosterText != null ? partyRosterText.gameObject : null, inParty);
        SetVisible(partyRosterBackground != null ? partyRosterBackground : null, inParty);
        SetVisible(readyButton, inParty);
        SetVisible(leavePartyButton, inParty);
        SetVisible(mapSelectionButtons, isHost);
        SetVisible(startButton, isHost);
        SetVisible(playerNamePanel, needsName);

        if(partyRosterText != null) {
            partyRosterText.text = inParty ? manager.GetPartyStatusText() : string.Empty;
        }

        if(readyButtonText != null) {
            readyButtonText.text = manager.IsReady ? "Unready" : "Ready";
        }

        if(startButton != null) {
            Button launchButton = startButton.GetComponent<Button>();
            if(launchButton != null) launchButton.interactable = isHost && manager.CanHostStartMatch;
        }

        if(errorCodeText != null && errorCodeText != partyRosterText)
            errorCodeText.text = manager.latestUpdateMessage;
    }

    private static void SetVisible(GameObject target, bool visible) {
        if(target != null && target.activeSelf != visible) target.SetActive(visible);
    }

    // Hook this to the Hub1 pause-menu ready button.
    public void ToggleReady() {
        if(MultiplayerManager.Instance != null) MultiplayerManager.Instance.ToggleReady();
    }

    // Hook this to the Leave Party button for either the host or a client.
    public async void LeaveParty() {
        MultiplayerManager manager = MultiplayerManager.Instance;
        if(manager == null || !manager.HasParty) return;

        try {
            await manager.LeavePartyAsync();
        }
        catch(Exception e) {
            Debug.LogError(e);
        }
    }

    // Connect the name-entry panel's confirmation button to this method.
    public async void SetPlayerNameFromInput() {
        if(MultiplayerManager.Instance == null || playerNameInput == null) return;
        try {
            await MultiplayerManager.Instance.SetPlayerNameAsync(playerNameInput.text);
        }
        catch(System.Exception e) {
            Debug.LogError(e);
        }
    }

    public void JoinGame() {
        if(MultiplayerManager.Instance != null && joinCodeInput != null)
            MultiplayerManager.Instance.JoinGame(joinCodeInput.text);
    }

    public void CreateGame() {
        MultiplayerManager.Instance.CreateGame();
    }

    public void SetLevel(string levelName) {
        if(MultiplayerManager.Instance == null || !MultiplayerManager.Instance.IsPartyHost ||
                MultiplayerManager.Instance.IsMatchTransitioning || string.IsNullOrWhiteSpace(levelName)) return;

        selectedMapIndex = FindMapIndex(levelName);
        ShowMap(levelName);
        MultiplayerManager.Instance.gameSceneName = levelName;
        MultiplayerManager.Instance.SetSelectedPartyMap(levelName);
        if(levelSelectionNotifyText != null) {
            TextAdder textAdder = levelSelectionNotifyText.GetComponent<TextAdder>();
            if(textAdder != null) {
                textAdder.endWord = levelName;
                textAdder.StartAddingText();
            }
        }
    }

    // Hook the left/right buttons' On Click events to these methods.
    public void CycleMapLeft() {
        CycleMap(-1);
    }

    public void CycleMapRight() {
        CycleMap(1);
    }

    private void CycleMap(int direction) {
        MultiplayerManager manager = MultiplayerManager.Instance;
        if(manager == null || !manager.IsPartyHost || manager.IsMatchTransitioning ||
                maps == null || maps.Length == 0) return;

        int index = selectedMapIndex;
        if(index < 0 || index >= maps.Length)
            index = direction > 0 ? maps.Length - 1 : 0;
        for(int count = 0; count < maps.Length; count++) {
            index = (index + direction + maps.Length) % maps.Length;
            if(!IsConfiguredMap(index)) continue;
            SetLevel(maps[index].sceneName);
            RefreshPartyStatus();
            return;
        }
    }

    private bool IsConfiguredMap(int index) {
        return maps != null && index >= 0 && index < maps.Length &&
            maps[index] != null && !string.IsNullOrWhiteSpace(maps[index].sceneName);
    }

    private int FindMapIndex(string sceneName) {
        if(maps == null) return -1;
        for(int i = 0; i < maps.Length; i++) {
            if(IsConfiguredMap(i) && maps[i].sceneName == sceneName) return i;
        }
        return -1;
    }

    private void RefreshMapSelection(MultiplayerManager manager) {
        string sceneName = manager.SelectedPartyMap;
        selectedMapIndex = FindMapIndex(sceneName);
        if(string.IsNullOrWhiteSpace(sceneName) && manager.IsPartyHost &&
                !manager.IsMatchTransitioning && maps != null) {
            // The first configured map is selected as soon as the host panel opens.
            for(int i = 0; i < maps.Length; i++) {
                if(!IsConfiguredMap(i)) continue;
                SetLevel(maps[i].sceneName);
                return;
            }
        }
        ShowMap(sceneName);
    }

    private void ShowMap(string sceneName) {
        MapOption option = IsConfiguredMap(selectedMapIndex) ? maps[selectedMapIndex] : null;
        if(mapNameText != null)
            mapNameText.text = option != null && !string.IsNullOrWhiteSpace(option.displayName)
                ? option.displayName : (sceneName ?? string.Empty);
        if(mapPhoto != null) {
            mapPhoto.sprite = option != null ? option.photo : null;
            mapPhoto.enabled = mapPhoto.sprite != null;
        }
    }

    // Hook the party launch button to this method after the host has selected a map.
    public void StartPartyMatch() {
        if(MultiplayerManager.Instance != null) MultiplayerManager.Instance.StartPartyMatch();
    }
}
